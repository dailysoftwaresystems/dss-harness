using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Who broke a red test, proved with no model: each red test run again in its tree, then twice in a copy of that tree with
/// the work item's own changes taken out, over the run's real records and a real copy; each verdict by the one table, an
/// owner only where it is proved, and another work item named only where its folded changes alone are needed.
/// </summary>
public sealed class RedProofTests
{
    private const string Leg = "local";

    private const string RateTest = "Shop.RateTests.Holds";

    private const string RateUnit = "Shop.RateTests";

    private const string Gate = "rounds#1.gate";

    private const string Three = "rounds#1.items[2]";

    private const string Four = "rounds#1.items[3]";

    private const string Five = "rounds#1.items[4]";

    private static readonly string Rate = Path.Combine("src", "rate.txt");

    private static readonly string Price = Path.Combine("src", "price.txt");

    private static readonly string Own = Path.Combine("src", "one.txt");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A test the item's own change breaks is red again in its tree, and passes twice in the copy without that change: it is
    /// the item's own, and the item its owner, for all that was taken out is known to be its. The runs are the step's legs:
    /// in its tree on its build, then in the copy built, then on that build; the proof is kept whole in the step's directory.
    /// </summary>
    [Fact]
    public async Task ATestTheItemsOwnChangeBreaks_PassesWithoutItTwice_AndTheItemIsItsOwner()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((RateTest, RateUnit, FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice"), (test.Test, test.Unit, test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed), test.Runs);
        Assert.True(proof.Ended);
        Assert.False(proof.HeldOnly(Leg));

        var copy = kit.Layout.RerunCopy("a1");
        Assert.Equal([(mine, false, true), (copy, false, false), (copy, false, true)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
        Assert.All(asked, run => Assert.Equal([RateTest], Assert.Single(run.Asks).Value.Tests.Select(red => red.Name)));
        Assert.Equal(["src/rate.txt"], Assert.Single(proof.Views).TakenOut);

        var kept = JsonStateFile.Read<FlowProof>(kit.Harness.FileSystem, Path.Combine(Directory(kit), OrchestratorLayout.ProofFileName))!;
        Assert.Equal((true, FlowProofVerdicts.Own, ItemSteps.One, 3), (kept.Ended, kept.Legs[0].Tests[0].Verdict, kept.Legs[0].Tests[0].Owner, kept.Runs.Count));
        Assert.Equal(
            [Path.Combine(Directory(kit), OrchestratorLayout.ProofDirectoryName, "1"), Path.Combine(Directory(kit), OrchestratorLayout.ProofDirectoryName, "2"), Path.Combine(Directory(kit), OrchestratorLayout.ProofDirectoryName, "3")],
            asked.Select(run => run.Records));
    }

    /// <summary>
    /// A doubt of what another agent of the item holds unfolded - its worktree gone, so what it changed cannot be weighed - is
    /// of no tree but that agent's, as what it holds is: this agent's view is decided all the same, and the test the item's
    /// own change breaks is its own. Red where doubts are kept by no rule of whose tree they are in, and the view is untold
    /// for what is in another's.
    /// </summary>
    [Fact]
    public async Task ADoubtOfWhatAnotherAgentOfTheItemHoldsUnfolded_LeavesThisAgentsViewDecided()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var other = await kit.CreateAgentAsync("a2");
        items.Record(ItemSteps.Making($"{ItemSteps.One}.second", "a2"));
        kit.Harness.FileSystem.DeleteDirectory(other);

        var doubt = Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Doubts);
        Assert.Equal(("<none>", "<none>", "a2"), (doubt.Path ?? "<none>", doubt.Fold ?? "<none>", doubt.Agent));
        Assert.StartsWith("what agent 'a2' changed could not be weighed: ", doubt.Why, StringComparison.Ordinal);

        var asked = new List<RedRun>();
        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice"), (test.Verdict, test.Owner, test.Why));
        Assert.Equal(3, asked.Count);
        var view = Assert.Single(proof.Views);
        Assert.Equal(["src/rate.txt"], view.TakenOut);
        Assert.Null(view.Untold);
    }

    /// <summary>
    /// A leg whose one red test is the leg itself - which of its tests are red is not known whole - runs again as the step's
    /// run ran it, never more: the units it chose for the item, or under the filter the step gave it. An older red elsewhere
    /// in the leg, in a unit that run did not run, so never makes the item's own red before: it passed without the item's
    /// changes, twice.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegWhoseOneRedTestIsItself_RunsAgainAsItsRunRanIt_SoAnOlderRedElsewhereInItIsNotBefore(bool chose)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var asked = new List<RedRun>();
        var line = new LegEntry
        {
            Leg = Leg,
            Verdict = LegVerdict.Failed,
            Red = new LegRed([], "a hook threw"),
            Affected = chose ? new AffectedLeg(Leg, 2, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false, []) : null,
        };

        // Red where it runs the price unit, whose test was red before any item, or the rate unit of a broken rate.
        bool Red(string tree, AgainAsk ask)
        {
            IReadOnlyList<string> units = ask.Ran?.Units ?? (ask.Filters.Count > 0 ? ask.Filters : [RateUnit, "Shop.PriceTests"]);

            return units.Contains("Shop.PriceTests") || (units.Contains(RateUnit) && Broken(tree, Rate));
        }

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, line) with { Filters = chose ? [] : [RateUnit] },
            (run, _) =>
            {
                asked.Add(run);
                var ask = Assert.Single(run.Asks);
                var entry = new LegEntry { Leg = ask.Key, Verdict = Red(run.Tree, ask.Value) ? LegVerdict.Failed : LegVerdict.Passed, Again = [] };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((Leg, FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice"), (test.Test, test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed), test.Runs);
        Assert.Equal(3, asked.Count);

        IReadOnlyList<string>? units = chose ? [RateUnit] : null;
        IReadOnlyList<string> filters = chose ? [] : [RateUnit];

        Assert.All(asked, run =>
        {
            var each = Assert.Single(run.Asks).Value;

            Assert.Equal(units, each.Ran?.Units);
            Assert.Equal(filters, each.Filters);
        });
    }

    /// <summary>
    /// A leg whose one red test is the leg itself - a hook its item's change broke threw, so which tests are red is not
    /// known - beside an older red test in the unit it ran: without the item's changes the hook is fine and the leg fails
    /// by that older test alone, its reports read whole and naming it - though, as Mocha says of every run, it may have
    /// failed beyond it, which is a doubt and no evidence that it failed as the step's run did. That is another failure
    /// than the step's run's, so the leg came out there as neither red nor passed: untold, never before, and never held.
    /// Red where any failed line stands for the leg as one test, or one that may have failed beyond its named tests does,
    /// so the older red masks the item's own broken hook.
    /// </summary>
    [Fact]
    public async Task ALegWhoseOneRedTestIsItself_FailingWithoutTheChangesByNamedRedsAlone_IsUntold_NeverBefore()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");

        // What a failed Mocha run whose reports name its red tests says of whether it failed beyond them: Mocha's own reason.
        var beyond = new LegRedBeyond(null, (await ((ITestShardStrategy)new MochaShards()).BeyondAsync(Shards.Ended(1), Token))!);
        var line = new LegEntry
        {
            Leg = Leg,
            Verdict = LegVerdict.Failed,
            Red = new LegRed([new LegRedTest("Shop.RateTests.Rounds", RateUnit)], "its report names a failure by no test its runner can be given, 'before all' of 'rates.test.js', so which of its tests are red is not known"),
            Affected = new AffectedLeg(Leg, 1, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false, []),
        };

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, line),
            (run, _) =>
            {
                // The older red test fails wherever the unit runs; the broken rate makes its hook throw as well.
                var red = Broken(run.Tree, Rate) ? line.Red : new LegRed([new LegRedTest("Shop.RateTests.Rounds", RateUnit)]) { Beyond = beyond };
                var entry = new LegEntry { Leg = Assert.Single(run.Asks).Key, Verdict = LegVerdict.Failed, Again = [], Red = red };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(
            (Leg, FlowProofVerdicts.Untold, (string?)null, "without the item's own changes it was red only by tests its run named, where the step's run was not"),
            (test.Test, test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, FlowProofOutcomes.NamedOnly, FlowProofOutcomes.NamedOnly), test.Runs);
        Assert.False(proof.HeldOnly(Leg));
    }

    /// <summary>
    /// A test another item's fold broke, handed to this item's agent, is red without this item's changes too: before, never
    /// its own. The other item, whose record selected it and whose folded change the tree holds, is tried once - the tree
    /// without its fold, built and run twice - and named, for the test passed without it alone; an item whose record
    /// selected it and whose changes the tree does not hold is evidence and is never tried.
    /// </summary>
    [Fact]
    public async Task ATestAnotherItemsFoldBroke_IsRedBeforeThisItemsChanges_AndThatItemIsNamed()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(theirs, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        Selected(kit, (ItemSteps.Two, "two"), ("rounds#1.items[3]", "four"));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        Assert.Equal(
            (FlowProofVerdicts.Before, ItemSteps.Two, $"it was red without them, twice; {Two} broke it: it passed without {Two}'s changes, twice"),
            (test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red), test.Runs);
        Assert.Equal(
            [new FlowProofCandidate(ItemSteps.Two, Two, FlowProofCandidateVerdicts.Needed, $"it passed without {Two}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed)],
            test.Candidates);
        Assert.Equal([(ItemSteps.Two, AffectedSources.Changes), ("rounds#1.items[3]", AffectedSources.Changes)], test.Evidence.Select(reach => (reach.Item, reach.Source)));
        Assert.True(proof.HeldOnly(Leg));

        // Again in its tree, twice without its own change, twice without the other's fold: never a run for the item whose
        // changes the tree does not hold.
        Assert.Equal(5, asked.Count);
        Assert.Equal(
            $"red without work item 'one' ({ItemSteps.One})'s own changes too: it was red without them, twice; {Two} broke it: it passed without {Two}'s changes, twice; also selected by {Two} (changes), work item 'four' (rounds#1.items[3]) (changes)",
            test.Said($"work item 'one' ({ItemSteps.One})"));
    }

    /// <summary>
    /// A test red only with two other items' folds together: each one's taken out alone makes it pass, so both are needed
    /// and neither is named - it is red only with their changes together.
    /// </summary>
    [Fact]
    public async Task ATestRedOnlyWithTwoOtherItemsTogether_NamesNeither()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var three = await items.AgentAsync("rounds#1.items[2]", "a3");
        OrchestrationKit.Write(three, Price, "broken\n");
        await items.FoldAsync("rounds#1.items[2].fold", "a3");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        Selected(kit, (ItemSteps.Two, "two"), ("rounds#1.items[2]", "three"));

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs([], (tree, _) => Broken(tree, Rate) && Broken(tree, Price) ? AgainOutcomes.Red : AgainOutcomes.Passed), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(
            (FlowProofVerdicts.Before, (string?)null, "it was red without them, twice; it is red only with work item 'two' (rounds#1.items[1])'s and work item 'three' (rounds#1.items[2])'s changes together: taking out either made it pass, so neither is blamed alone"),
            (test.Verdict, test.Owner, test.Why));
        Assert.Equal([FlowProofCandidateVerdicts.Needed, FlowProofCandidateVerdicts.Needed], test.Candidates.Select(candidate => candidate.Verdict));
    }

    /// <summary>
    /// A test another item's fold breaks only beside a third item's is never put on that item alone: taking out its fold
    /// alone makes the test pass, but with its changes alone - every other item's folded changes taken out, this item's own
    /// too - it passes as well, so the third item, whose record selected nothing, is tried and found needed too, and both
    /// are named together, neither alone. Where the third item's fold is not needed, the test is red with the breaker's
    /// changes alone, and the breaker is named; the third item is tried only for a test the breaker alone does not make red.
    /// </summary>
    /// <param name="needsThird">Whether the test is red only beside the third item's fold.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATestAnotherItemsFoldBreaksOnlyBesideAThirds_IsNeverPutOnThatItemAlone(bool needsThird)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var three = await items.AgentAsync(Three, "a3");
        OrchestrationKit.Write(three, Price, "broken\n");
        await items.FoldAsync($"{Three}.fold", "a3");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        Selected(kit, (ItemSteps.Two, "two"));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, (tree, _) => Broken(tree, Rate) && (!needsThird || Broken(tree, Price)) ? AgainOutcomes.Red : AgainOutcomes.Passed), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        const string ThreeSaid = $"work item '{Three}'";
        var needed = new FlowProofCandidate(ItemSteps.Two, Two, FlowProofCandidateVerdicts.Needed, $"it passed without {Two}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed);

        if (needsThird)
        {
            Assert.Equal(
                (FlowProofVerdicts.Before, (string?)null, $"it was red without them, twice; it is red only with {Two}'s and {ThreeSaid}'s changes together: taking out either made it pass, so neither is blamed alone"),
                (test.Verdict, test.Owner, test.Why));
            Assert.Equal([needed, new FlowProofCandidate(Three, ThreeSaid, FlowProofCandidateVerdicts.Needed, $"it passed without {ThreeSaid}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed)], test.Candidates);
            Assert.Equal([ItemSteps.Two], Assert.IsType<FlowProofAlone>(test.Alone).Items);
            Assert.Equal((AgainOutcomes.Passed, AgainOutcomes.Passed, (string?)null), (test.Alone!.Without, test.Alone.WithoutAgain, test.Alone.Untold));
        }
        else
        {
            Assert.Equal((FlowProofVerdicts.Before, ItemSteps.Two, $"it was red without them, twice; {Two} broke it: it passed without {Two}'s changes, twice"), (test.Verdict, test.Owner, test.Why));
            Assert.Equal([needed], test.Candidates);
            Assert.Equal((AgainOutcomes.Red, AgainOutcomes.Red, (string?)null), (test.Alone!.Without, test.Alone.WithoutAgain, test.Alone.Untold));
        }

        // Again in its tree; twice without its own changes, twice without the breaker's fold, twice with the breaker's
        // changes alone - its own and the third item's taken out in one view - and, where that passed, twice without the
        // third item's fold.
        List<(string Without, string Also)> views = [(ItemSteps.One, string.Empty), (ItemSteps.Two, string.Empty), (ItemSteps.One, Three)];

        if (needsThird)
        {
            views.Add((Three, string.Empty));
        }

        Assert.Equal(needsThird ? 9 : 7, asked.Count);
        Assert.Equal(views, proof.Views.Select(view => (view.Without, string.Join(", ", view.Also))));
        Assert.Equal(["src/one.txt", "src/price.txt"], proof.Views[2].TakenOut);
        Assert.Equal(
            [$"with {Two}'s changes alone, every other work item's taken out, built there", $"with {Two}'s changes alone, every other work item's taken out, once more on that build"],
            proof.Runs.Skip(5).Take(2).Select(run => run.Why));
    }

    /// <summary>
    /// A test the item's own change breaks, where another item folded the very same edit first: it passes without the
    /// item's changes twice, so it is the item's to mend, but nobody is named, for what was taken out may be the other's.
    /// </summary>
    [Fact]
    public async Task AnOwnChangeAnotherItemMadeAlike_IsTheItemsToMend_ButNamesNoOwner()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var first = await items.AgentAsync(ItemSteps.One, "a1");
        var second = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(first, Rate, "broken\n");
        OrchestrationKit.Write(second, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, second, Named(RateTest), ItemSteps.Two, "a2"), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(
            (FlowProofVerdicts.Own, (string?)null, "it passed without its changes, twice; some of what was taken out may be another's, so who broke it is not known"),
            (test.Verdict, test.Owner, test.Why));
    }

    /// <summary>A test that passes when run again in its own tree changes from run to run: nothing more is run for it, and it has no owner.</summary>
    [Fact]
    public async Task ATestThatPassesRunAgainInItsTree_ChangesFromRunToRun()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, (_, _) => AgainOutcomes.Passed), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Changing, (string?)null, "it passed when run again in the same tree"), (test.Verdict, test.Owner, test.Why));
        Assert.Single(asked);
        Assert.Empty(proof.Views);
    }

    /// <summary>
    /// A test whose tree without the item's changes cannot be made - what its fold took is not known, its record gone - could
    /// not be told, saying why; nothing is run without the changes, and it is never taken for red before them.
    /// </summary>
    [Fact]
    public async Task ATestWhoseTreeWithoutTheChangesCannotBeMade_CouldNotBeTold()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        File.Delete(kit.Layout.OwnChangesFile("f1"));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(FlowProofVerdicts.Untold, test.Verdict);
        Assert.StartsWith("the tree without its changes could not be made: what 'f1' took of agent 'a1' is not known: its record is gone", test.Why, StringComparison.Ordinal);
        Assert.Null(test.Owner);
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, null, null), test.Runs);
        Assert.Single(asked);
    }

    /// <summary>
    /// Nothing of the item's changes in its tree - its agent changed nothing - tells nothing: a test red there and green in
    /// the copy is untold, saying so, never the item's own, and nothing is run without changes that are not there.
    /// </summary>
    [Fact]
    public async Task ATestRedWhereNothingOfTheItemsChangesIsInTheTree_CouldNotBeTold_AndNamesNoOne()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, (tree, _) => tree == mine ? AgainOutcomes.Red : AgainOutcomes.Passed), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Untold, (string?)null, "nothing of the item's own changes is in this tree, so taking them out tells nothing"), (test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, null, null), test.Runs);
        Assert.Single(asked);
        Assert.Empty(Assert.Single(proof.Views).TakenOut);
    }

    /// <summary>
    /// Another item nothing of whose fold is in the tree - folded after this item's tree was made - is tried by the same
    /// rule and told nothing: untold for the test, saying so, never needed and never named; nothing is run without it.
    /// </summary>
    [Fact]
    public async Task AnotherItemNothingOfWhoseFoldIsInTheTree_IsUntoldForTheTest_AndNeverNamed()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Price, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Selected(kit, (ItemSteps.Two, "two"));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs(asked, (_, _) => AgainOutcomes.Red), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        Assert.Equal(
            [new FlowProofCandidate(ItemSteps.Two, Two, FlowProofVerdicts.Untold, $"nothing of {Two}'s changes is in this tree, so taking them out tells nothing", Known: false, null, null)],
            test.Candidates);
        Assert.Equal((FlowProofVerdicts.Before, (string?)null), (test.Verdict, test.Owner));
        Assert.Equal(3, asked.Count);
    }

    /// <summary>
    /// A leg red at its build - its run named no test and read no report - is proved as one test, its build: not built again
    /// in its tree, built once in the copy without the item's changes - its second run there not run, and never said to be -
    /// and its own where it builds there.
    /// </summary>
    [Fact]
    public async Task ALegRedAtItsBuild_IsProvedAsOneTest_BuiltOnceWithoutTheChanges()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var asked = new List<RedRun>();
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build" };

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, line), Runs(asked, Breaks), Token))!;

        var proved = Assert.Single(proof.Legs);
        var test = Assert.Single(proved.Tests);
        Assert.Equal("its run named no test red and read no report: it was red at build, so its build is its one red test", proved.Whole);
        Assert.Equal((Leg, (string?)null, FlowProofVerdicts.Own, ItemSteps.One, "it built without its changes"), (test.Test, test.Unit, test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, FlowProofOutcomes.NotRun, AgainOutcomes.Passed, FlowProofOutcomes.NotRun), test.Runs);
        Assert.Equal([(kit.Layout.RerunCopy("a1"), true, false)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>
    /// A leg red at its build whose build fails in the copy without the item's changes too was red before them only where
    /// that build failed with the same first error - its code in its file - as in the step's tree; with another, it could
    /// not be told, both errors named, for the copy's build may fail for a reason of its own. Built there once.
    /// </summary>
    /// <param name="code">The code of the copy's build's first error.</param>
    /// <param name="path">The file it names.</param>
    [Theory]
    [InlineData("CS0103", "src/rate.cs")]
    [InlineData("CS0246", "src/rate.cs")]
    [InlineData("CS0103", "src/other.cs")]
    public async Task ALegRedAtItsBuild_WhoseCopyFailsToo_IsBeforeOnlyWithTheSameFirstError(string code, string path)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        static ResultDigest Failing(string code, string path) => ResultDigest.Of([new Diagnostic("csc", "error", code, "it does not build", path)], [], []);
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = Failing("CS0103", "src/rate.cs") };
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, line),
            (run, _) =>
            {
                asked.Add(run);
                var entry = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = Failing(code, path) };

                return Task.FromResult<LegRunResult?>(new LegRunResult("build", RunId.New(), null, LedgerReport.From([entry], 0), 1, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, FlowProofOutcomes.NotRun, AgainOutcomes.Red, FlowProofOutcomes.NotRun), test.Runs);
        Assert.Equal(
            code == "CS0103" && path == "src/rate.cs"
                ? (FlowProofVerdicts.Before, "its build failed without them too; no other work item whose folded changes this tree holds selected it, so who broke it is not known")
                : (FlowProofVerdicts.Untold, $"its build failed without the item's own changes too, but there its first error is {code} in '{path}', and in the step's tree CS0103 in 'src/rate.cs': the copy's build may fail for a reason of its own"),
            (test.Verdict, test.Why));
        Assert.Equal([(kit.Layout.RerunCopy("a1"), true)], asked.Select(run => (run.Tree, run.Build)));
    }

    /// <summary>A step with no red leg proves nothing, and whatever an earlier attempt kept in its directory is taken away.</summary>
    [Fact]
    public async Task AStepWithNoRedLeg_ProvesNothing_AndAnEarlierAttemptsProofGoes()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var directory = kit.Layout.InstanceDirectory(Gate, null);
        OrchestrationKit.Write(directory, OrchestratorLayout.ProofFileName, "{}");
        OrchestrationKit.Write(Path.Combine(directory, OrchestratorLayout.ProofDirectoryName, "1"), "ledger.json", "{}");
        var asked = new List<RedRun>();

        Assert.Null(await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, new LegEntry { Leg = Leg, Verdict = LegVerdict.Passed }), Runs(asked, Breaks), Token));
        Assert.False(File.Exists(Path.Combine(directory, OrchestratorLayout.ProofFileName)));
        Assert.False(System.IO.Directory.Exists(Path.Combine(directory, OrchestratorLayout.ProofDirectoryName)));
        Assert.Empty(asked);
    }

    /// <summary>
    /// At the gate - a step of no work item - a test red again in the main tree names every work item that selected it,
    /// with what selected it and how the test came out in that item's own run, or nothing where none of its test steps
    /// kept how; and the item whose folded change the tree holds is tried without it, in the main tree's copy, and named,
    /// for the test passed without it twice. An item whose changes the tree does not hold is never tried.
    /// </summary>
    [Fact]
    public async Task AGateRedTest_NamesEveryItemThatSelectedIt_WithItsOwnResult_AndTheOneThatBrokeIt()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Record(
            kit,
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Red, ItemSteps.Two, (RateTest, FlowProofVerdicts.Own))),
            Entry(Four, "four", OwnRun(AgainOutcomes.Passed, Four)),
            Entry(Five, "five"));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        Assert.Equal(
            (FlowProofVerdicts.Red, ItemSteps.Two, $"it was red when run again in the same tree; {Two} broke it: it passed without {Two}'s changes, twice", false),
            (test.Verdict, test.Owner, test.Why, test.CombinedOnly));
        Assert.Equal(
            [(ItemSteps.Two, (string?)AgainOutcomes.Red, (string?)FlowProofVerdicts.Own, (string?)$"{ItemSteps.Two}.verify"), (Four, AgainOutcomes.Passed, null, $"{Four}.verify"), (Five, null, null, null)],
            test.Evidence.Select(reach => (reach.Item, reach.Came, reach.Verdict, reach.By)));
        Assert.Equal(
            $"red: it was red when run again in the same tree; {Two} broke it: it passed without {Two}'s changes, twice; selected by {Two} (changes; red in its own run (own)), work item 'four' ({Four}) (changes; passed in its own run), work item 'five' ({Five}) (changes)",
            test.Said(proof.ItemSaid));
        Assert.Equal(((string?)null, (string?)null, false), (proof.Item, proof.ItemSaid, proof.HeldOnly(Leg)));

        // Again in the main tree on its build, then twice in its copy without the one item's fold.
        var copy = kit.Layout.RerunCopy(null);
        Assert.Equal([(kit.Main, false, true), (copy, false, false), (copy, false, true)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>
    /// At the gate, the units a work item's step kept under the key it filled - its name, the item kept on the entry - select
    /// a test as the item's choice does: an item with both entries is one selector, its choice read first and its own
    /// result from whichever entry keeps one, and an item that kept units alone is a selector by them, named by the key it
    /// kept them under.
    /// </summary>
    [Fact]
    public async Task AGateRedTest_IsSelectedOnceByEachItem_ByItsChoiceOrTheUnitsItKeptUnderItsName()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        Record(
            kit,
            new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            new FlowAffectedTests("three", [RateUnit], $"{Three}.verify", DateTimeOffset.UtcNow) { Item = Three });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(
            [(ItemSteps.Two, AffectedSources.Changes, (string?)AgainOutcomes.Passed), (Three, AffectedSources.Named, null)],
            test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
        Assert.EndsWith(
            $"selected by work item 'two' ({ItemSteps.Two}) (changes; passed in its own run), work item 'three' ({Three}) (named)",
            test.Said(proof.ItemSaid),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// At the gate, a test every item that selected it passed in its own run is red only in the combined code; where taking
    /// out either item's folded change alone makes it pass, both are needed and neither is named.
    /// </summary>
    [Fact]
    public async Task AGateRedTestEachSelectorPassed_IsRedOnlyInTheCombinedCode_AndTwoNeededNameNeither()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var three = await items.AgentAsync(Three, "a3");
        OrchestrationKit.Write(three, Price, "broken\n");
        await items.FoldAsync($"{Three}.fold", "a3");
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)), Entry(Three, "three", OwnRun(AgainOutcomes.Passed, Three)));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], (tree, _) => Broken(tree, Rate) && Broken(tree, Price) ? AgainOutcomes.Red : AgainOutcomes.Passed), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        const string ThreeSaid = "work item 'three' (rounds#1.items[2])";
        const string Why = $"it was red when run again in the same tree; it is red only with {Two}'s and {ThreeSaid}'s changes together: taking out either made it pass, so neither is blamed alone";
        Assert.Equal((FlowProofVerdicts.Red, (string?)null, Why, true), (test.Verdict, test.Owner, test.Why, test.CombinedOnly));
        Assert.Equal($"red only in the combined code: {Two} (changes), {ThreeSaid} (changes), each green in its own run; {Why}", test.Said(proof.ItemSaid));
    }

    /// <summary>
    /// At the gate, a test no work item selected says so, and nothing is tried without anyone's changes; a test one item
    /// selected and passed in its own run, beside one red there, is not red only in the combined code.
    /// </summary>
    [Fact]
    public async Task AGateRedTestNoItemSelected_SaysSo_AndOneSelectorRedInItsOwnRunIsNotCombinedOnly()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(
            "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
            test.Said(proof.ItemSaid));
        Assert.False(test.CombinedOnly);
        Assert.Single(asked);

        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)), Entry(Three, "three", OwnRun(AgainOutcomes.Red, Three, (RateTest, FlowProofVerdicts.Before))));

        var again = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        Assert.False(Assert.Single(Assert.Single(again.Legs).Tests).CombinedOnly);
    }

    /// <summary>
    /// At the gate, an item whose view of the main tree without its fold cannot be made - what its fold took is not known -
    /// could not be told for the test, and is never named.
    /// </summary>
    [Fact]
    public async Task AGateCandidateWhoseViewCannotBeMade_CouldNotBeTold_AndIsNeverNamed()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        File.Delete(kit.Layout.OwnChangesFile("f1"));
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        var candidate = Assert.Single(test.Candidates);
        Assert.Equal((FlowProofVerdicts.Untold, false), (candidate.Verdict, candidate.Known));
        Assert.StartsWith("the tree without those changes could not be made: ", candidate.Why, StringComparison.Ordinal);
        Assert.Equal(
            (FlowProofVerdicts.Red, (string?)null, "it was red when run again in the same tree; taking out no work item's changes alone made it pass, so who broke it is not known"),
            (test.Verdict, test.Owner, test.Why));
    }

    /// <summary>
    /// At the gate, a test red only with two items' folds together, one of whose fold record is gone: taking out the other's
    /// fold alone makes it pass, but the gone record's item - its own try untold, for what its fold took is not known - may
    /// hold changes the tree keeps, so it is taken out where the needed item's changes are weighed alone, and that could not
    /// be told either: nobody is named. Red where an untold try's item is left in the tree that stands for the needed item's
    /// changes alone, and the needed item named alone on a doubt.
    /// </summary>
    [Fact]
    public async Task AGateTestNeedingAnItemBesideOneWhoseFoldRecordIsGone_NamesNobody()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var three = await items.AgentAsync(Three, "a3");
        OrchestrationKit.Write(three, Price, "broken\n");
        await items.FoldAsync($"{Three}.fold", "a3");
        File.Delete(kit.Layout.OwnChangesFile("f2"));
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)), Entry(Three, "three", OwnRun(AgainOutcomes.Passed, Three)));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], (tree, _) => Broken(tree, Rate) && Broken(tree, Price) ? AgainOutcomes.Red : AgainOutcomes.Passed), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        Assert.Equal(
            [(ItemSteps.Two, FlowProofCandidateVerdicts.Needed), (Three, FlowProofVerdicts.Untold)],
            test.Candidates.Select(candidate => (candidate.Item, candidate.Verdict)));
        var alone = Assert.IsType<FlowProofAlone>(test.Alone);
        Assert.Equal([ItemSteps.Two], alone.Items);
        Assert.Equal(((string?)null, (string?)null), (alone.Without, alone.WithoutAgain));
        Assert.StartsWith("the tree without every other work item's changes could not be made: what 'f2' took of agent 'a3' is not known: its record is gone", alone.Untold, StringComparison.Ordinal);
        Assert.Equal(
            (FlowProofVerdicts.Red, (string?)null, $"it was red when run again in the same tree; it passed without {Two}'s changes, twice, but whether {Two}'s changes alone make it red could not be told: {alone.Untold}"),
            (test.Verdict, test.Owner, test.Why));
        Assert.Equal([(ItemSteps.Two, string.Empty), (Three, string.Empty), (Three, string.Empty)], proof.Views.Select(view => (view.Without, string.Join(", ", view.Also))));
    }

    /// <summary>
    /// At the gate, an item whose fold broke a test and filed an anchor row is named though another item's fold filed its own
    /// row right after it since: the item's rows are taken out of the registry by row, each by its id, never merged as text -
    /// which conflicts there, the other's row next to its own - so each view is whole, and the test passed without the item
    /// alone. Red where an anchor registry's change is taken out as any file's is: its view is untaken, and nobody is named.
    /// </summary>
    [Fact]
    public async Task AGateRedTest_NamesTheItemThatBrokeIt_ThoughAnotherFiledAnAnchorRowRightAfterItsOwn()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);

        async Task FoldWithRowAsync(string item, string agent, string id, bool breaks)
        {
            var tree = await items.AgentAsync(item, agent);

            if (breaks)
            {
                OrchestrationKit.Write(tree, Rate, "broken\n");
            }

            kit.FileRow(agent, id, new Dictionary<string, string>
            {
                ["status"] = "open",
                ["priority"] = "P2",
                ["trigger"] = $"what {agent} found",
                ["closing"] = "the fix",
                ["cross-refs"] = "src/rate.txt",
            });
            await items.FoldAsync($"{item}.fold", agent, new FlowAllow([], new FlowList([id], null), [], null, []));
        }

        await FoldWithRowAsync(ItemSteps.Two, "a2", "D-TEST-TWO-ROW", breaks: true);
        await FoldWithRowAsync(Three, "a3", "D-TEST-THREE-ROW", breaks: false);
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Red, ItemSteps.Two, (RateTest, FlowProofVerdicts.Own))));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        Assert.Equal(
            (FlowProofVerdicts.Red, (string?)ItemSteps.Two, $"it was red when run again in the same tree; {Two} broke it: it passed without {Two}'s changes, twice"),
            (test.Verdict, test.Owner, test.Why));
        Assert.Contains(Core.Configuration.AnchorSettings.DefaultPendingAnchorsPath, proof.Views[0].TakenOut);
        Assert.All(proof.Views, view => Assert.Equal((0, (string?)null), (view.Untaken.Count, view.Untold)));
    }

    /// <summary>
    /// At the gate, a leg red at its build is its one red test: not built again in the main tree, and every item that ran
    /// units of the leg selected it - each tried without its fold, built once, and the one whose fold alone breaks the
    /// build named.
    /// </summary>
    [Fact]
    public async Task AGateLegRedAtItsBuild_IsSelectedByEveryItemThatRanUnitsOfIt_AndTheOneThatBrokeItIsNamed()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build" }), Runs(asked, Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        Assert.Equal(
            (Leg, FlowProofVerdicts.Red, ItemSteps.Two, $"its build failed, and a build reads the same inputs in the same tree; {Two} broke it: it built without {Two}'s changes"),
            (test.Test, test.Verdict, test.Owner, test.Why));
        Assert.Equal(
            [new FlowProofCandidate(ItemSteps.Two, Two, FlowProofCandidateVerdicts.Needed, $"it built without {Two}'s changes", Known: true, AgainOutcomes.Passed, FlowProofOutcomes.NotRun)],
            test.Candidates);
        Assert.Equal([(RedProof.UnitsSource, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Source, reach.Came)));
        Assert.True(test.CombinedOnly);
        Assert.Equal([(kit.Layout.RerunCopy(null), true, false)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>
    /// A red test whose run named no unit takes the unit the run again's listing gives it, and is matched by it to the item
    /// whose record chose that unit; where no listing gives one, it says whose choices of the leg's units could not be
    /// matched to it - never that no work item selected it.
    /// </summary>
    /// <param name="listed">Whether the run again's listing gives the test its unit.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGateRedTestWithNoUnit_TakesItsUnitFromTheListing_OrSaysWhoseChoicesCouldNotBeMatched(bool listed)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, Red = new LegRed([new LegRedTest(RateTest, null)]) };

        var proof = (await kit.Harness.RedProof.ProveAsync(
            GateAsk(kit, items, context, line),
            (run, _) =>
            {
                IReadOnlyList<LegEntry> entries =
                [
                    .. run.Asks.Select(ask =>
                    {
                        IReadOnlyList<LegAgainTest> tests = [.. ask.Value.Tests.Select(test => new LegAgainTest(test.Name, listed ? RateUnit : null, Breaks(run.Tree, test.Name)))];

                        return new LegEntry { Leg = ask.Key, Verdict = tests.Any(test => test.Came == AgainOutcomes.Red) ? LegVerdict.Failed : LegVerdict.Passed, Again = tests };
                    }),
                ];

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From(entries, 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";

        if (listed)
        {
            Assert.Equal(((string?)RateUnit, (string?)ItemSteps.Two, $"it was red when run again in the same tree; {Two} broke it: it passed without {Two}'s changes, twice"), (test.Unit, test.Owner, test.Why));
            Assert.Equal([ItemSteps.Two], test.Evidence.Select(reach => reach.Item));
        }
        else
        {
            Assert.Equal(
                ((string?)null, (string?)null, $"it was red when run again in the same tree; no listing of its leg named the unit that holds it, so whether {Two}'s choice of the leg's units selected it is not known, and who broke it is not told"),
                (test.Unit, test.Owner, test.Why));
            Assert.Empty(test.Evidence);
            Assert.Empty(test.Candidates);
        }
    }

    /// <summary>
    /// At the gate, an item that keeps its own results in two entries - its choice's, and the units a later step of it kept
    /// under its name - is read by the newest of them by the record's own order, whichever entry keeps it, whatever the
    /// clock said: an older red in its choice never stands for a newer pass, kept in the same second or after the clock was
    /// set back.
    /// </summary>
    /// <param name="later">How many minutes after the older result the clock said the newer one was kept: none, or fewer.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AGateRedTest_ReadsAnItemsNewestOwnResult_WhicheverEntryKeepsIt_ByTheRecordsOrder(int later)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        var at = DateTimeOffset.UtcNow;
        Record(
            kit,
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Red, ItemSteps.Two, (RateTest, FlowProofVerdicts.Own)) with { At = at }),
            new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.reverify", at)
            {
                Item = ItemSteps.Two,
                Ran = [new FlowAffectedRan(Leg, RateUnit, AgainOutcomes.Passed, [], $"{ItemSteps.Two}.reverify", at.AddMinutes(later)) { Order = 2 }],
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var reach = Assert.Single(Assert.Single(Assert.Single(proof.Legs).Tests).Evidence);
        Assert.Equal((ItemSteps.Two, (string?)AgainOutcomes.Passed, (string?)null, (string?)$"{ItemSteps.Two}.reverify"), (reach.Item, reach.Came, reach.Verdict, reach.By));
    }

    /// <summary>
    /// The one table: passed again in its tree, changing; anything but red there, untold; a view that could not be made,
    /// untold; passed twice without the changes - or a build built once there - own; red twice, or that build failed,
    /// before; once each, changing; anything else there, untold.
    /// </summary>
    [Theory]
    [InlineData("passed", null, null, null, "changing", "it passed when run again in the same tree")]
    [InlineData("skipped", null, null, null, "untold", "run again in the same tree it was skipped: every report that names it says it did not run")]
    [InlineData("stopped", null, null, null, "untold", "run again in the same tree it was stopped: its leg's run ended otherwise than by its tests")]
    [InlineData("red", "a path could not be taken out", null, null, "untold", "a path could not be taken out")]
    [InlineData("red", null, "passed", "passed", "own", "it passed without its changes, twice")]
    [InlineData("notRun", null, "passed", "notRun", "own", "it built without its changes")]
    [InlineData("notRun", null, "red", "notRun", "before", "its build failed without them too")]
    [InlineData("red", null, "red", "red", "before", "it was red without them, twice")]
    [InlineData("red", null, "passed", "red", "changing", "without the item's own changes it passed once and was red once")]
    [InlineData("red", null, "red", "passed", "changing", "without the item's own changes it passed once and was red once")]
    [InlineData("red", null, "unbuilt", null, "untold", "without the item's own changes it was not built: its leg's build failed")]
    [InlineData("red", null, "absent", null, "untold", "the test is not there without the item's own changes: no unit of its leg's listing holds it")]
    [InlineData("red", null, "unreported", "unreported", "untold", "the test is not there without the item's own changes: no report of what ran of its leg names it")]
    [InlineData("red", null, "passed", "skipped", "untold", "without the item's own changes it was skipped: every report that names it says it did not run")]
    [InlineData("red", null, "red", "unreported", "untold", "without the item's own changes it was unreported: no report read whole names it")]
    [InlineData("red", null, "namedOnly", "namedOnly", "untold", "without the item's own changes it was red only by tests its run named, where the step's run was not")]
    [InlineData("red", null, "red", "namedOnly", "untold", "without the item's own changes it was red only by tests its run named, where the step's run was not")]
    public void EachRedTest_IsJudgedByTheOneTable(string again, string? untold, string? without, string? withoutAgain, string verdict, string why)
        => Assert.Equal((verdict, why), RedProof.VerdictOf(new FlowProofRuns(AgainOutcomes.Red, again, without, withoutAgain), untold));

    /// <summary>
    /// At a step of no work item there are no own changes to take out: a test red again in its tree - or a build red there,
    /// not built again - is red there, and one that passed again or came out otherwise is judged as the table says.
    /// </summary>
    [Fact]
    public void AtAStepOfNoItem_ATestRedAgainInItsTree_IsRedThere()
    {
        static (string, string) Of(string again) => RedProof.VerdictOf(new FlowProofRuns(AgainOutcomes.Red, again, null, null), untold: null, ofItem: false);

        Assert.Equal((FlowProofVerdicts.Red, "it was red when run again in the same tree"), Of(AgainOutcomes.Red));
        Assert.Equal((FlowProofVerdicts.Red, "its build failed, and a build reads the same inputs in the same tree"), Of(FlowProofOutcomes.NotRun));
        Assert.Equal((FlowProofVerdicts.Changing, "it passed when run again in the same tree"), Of(AgainOutcomes.Passed));
        Assert.Equal((FlowProofVerdicts.Untold, "run again in the same tree it was absent: no unit of its leg's listing holds it"), Of(AgainOutcomes.Absent));
        Assert.Equal((null, "no work item whose folded changes this tree holds selected it, so who broke it is not known"), RedProof.OwnerOf([], other: false));
    }

    /// <summary>
    /// An owner among the other items is the one that is needed, where exactly one is and all taken out for it is known to
    /// be its own; none where none is, where it may not be named, or where two are - red only with their changes together.
    /// </summary>
    [Fact]
    public void AnotherItemIsNamed_OnlyWhereItAloneIsNeeded_AndKnown()
    {
        static FlowProofCandidate Candidate(string item, string verdict, bool known = true)
            => new(item, $"work item '{item}'", verdict, verdict == FlowProofCandidateVerdicts.Needed ? $"it passed without work item '{item}''s changes, twice" : "why", known, null, null);

        Assert.Equal((null, "no other work item whose folded changes this tree holds selected it, so who broke it is not known"), RedProof.OwnerOf([]));
        Assert.Equal((null, "taking out no other work item's changes alone made it pass, so who broke it is not known"), RedProof.OwnerOf([Candidate("b", FlowProofCandidateVerdicts.NotNeeded), Candidate("c", FlowProofVerdicts.Untold)]));
        Assert.Equal(("b", "work item 'b' broke it: it passed without work item 'b''s changes, twice"), RedProof.OwnerOf([Candidate("b", FlowProofCandidateVerdicts.Needed), Candidate("c", FlowProofCandidateVerdicts.NotNeeded)]));
        Assert.Equal(
            (null, "it passed without work item 'b''s changes, twice, but some of what was taken out for it may be another's, so it is not named"),
            RedProof.OwnerOf([Candidate("b", FlowProofCandidateVerdicts.Needed, known: false)]));
        Assert.Equal(
            (null, "it is red only with work item 'b''s and work item 'c''s changes together: taking out either made it pass, so neither is blamed alone"),
            RedProof.OwnerOf([Candidate("b", FlowProofCandidateVerdicts.Needed), Candidate("c", FlowProofCandidateVerdicts.Needed)]));
    }

    /// <summary>
    /// Needing an item is not being red with it alone: one needed item is named only where the test was red twice with its
    /// changes alone, every other item's taken out; where it passed there too and no other was found needed, nobody is
    /// named; where another was found needed with it, both are said together; where it changed or could not be told,
    /// nobody is named, saying why; and three needed are said together, none alone.
    /// </summary>
    [Fact]
    public void ANeededItemIsNamed_OnlyWhereItsChangesAloneMakeTheTestRed()
    {
        static FlowProofCandidate Needed(string item) => new(item, $"work item '{item}'", FlowProofCandidateVerdicts.Needed, $"it passed without work item '{item}''s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed);
        static FlowProofAlone Alone(string? first, string? second, string? untold = null, params string[] items) => new(items.Length == 0 ? ["b"] : items, first, second, untold);

        Assert.Equal(("b", "work item 'b' broke it: it passed without work item 'b''s changes, twice"), RedProof.OwnerOf([Needed("b")], alone: Alone(AgainOutcomes.Red, AgainOutcomes.Red)));
        Assert.Equal(
            (null, "it passed without work item 'b''s changes, twice, but it passed with work item 'b''s changes alone too, every other work item's taken out: it is red only with another's changes as well, and taking out no other's alone made it pass, so who broke it is not known"),
            RedProof.OwnerOf([Needed("b")], alone: Alone(AgainOutcomes.Passed, AgainOutcomes.Passed)));
        Assert.Equal(
            (null, "it is red only with work item 'b''s and work item 'c''s changes together: taking out either made it pass, so neither is blamed alone"),
            RedProof.OwnerOf([Needed("b"), Needed("c")], alone: Alone(AgainOutcomes.Passed, AgainOutcomes.Passed)));
        Assert.Equal(
            (null, "taking out each of work item 'b''s and work item 'c''s changes alone made it pass, but it passed with work item 'b''s and work item 'c''s changes alone too, every other work item's taken out: it is red only with another's changes as well, and taking out no other's alone made it pass, so who broke it is not known"),
            RedProof.OwnerOf([Needed("b"), Needed("c")], alone: Alone(AgainOutcomes.Passed, AgainOutcomes.Passed, null, "b", "c")));
        Assert.Equal(
            (null, "it passed without work item 'b''s changes, twice, but whether work item 'b''s changes alone make it red could not be told: without every other work item's changes it passed once and was red once"),
            RedProof.OwnerOf([Needed("b")], alone: Alone(AgainOutcomes.Passed, AgainOutcomes.Red)));
        Assert.Equal(
            (null, "it passed without work item 'b''s changes, twice, but whether work item 'b''s changes alone make it red could not be told: the tree could not be made"),
            RedProof.OwnerOf([Needed("b")], alone: Alone(null, null, "the tree could not be made")));
        Assert.Equal(
            (null, "it is red only with work item 'b''s and work item 'c''s and work item 'd''s changes together: taking out any one of them made it pass, so none is blamed alone"),
            RedProof.OwnerOf([Needed("b"), Needed("c"), Needed("d")]));
    }

    /// <summary>
    /// How a red test came out of a run's line: absent where the run again found no unit of its leg's listing that holds it,
    /// or none of the units the run that found its leg red chose, whatever its leg came to - never stopped; stopped with no
    /// line or a verdict that proves nothing; a leg's build passed where it built and red where it did not; a leg's tests by
    /// its verdict, not built where its build failed, and neither red nor passed where its reports, read whole, name its red
    /// tests, whether or not it may have failed beyond them; a named test as the run again said it, not built where its
    /// leg's build failed.
    /// </summary>
    [Fact]
    public void HowARedTestCameOut_IsReadFromItsLegsLine()
    {
        static LedgerLine Line(LegVerdict verdict, IReadOnlyList<LegAgainTest>? again = null, LegRed? red = null, AffectedLeg? affected = null)
            => Assert.Single(LedgerReport.From([new LegEntry { Leg = Leg, Verdict = verdict, Again = again, Red = red, Affected = affected }], 0).Lines);

        var gone = new AffectedLeg(Leg, 1, [], [], Whole: false, []) { Again = true, AsRan = true, Gone = [RateUnit] };

        Assert.Equal(AgainOutcomes.Absent, RedProof.Came(Line(LegVerdict.SkippedNotSelected, again: [new LegAgainTest(RateTest, null, AgainOutcomes.Absent)]), RateTest, whole: false, build: false));
        Assert.Equal(AgainOutcomes.Absent, RedProof.Came(Line(LegVerdict.SkippedNotSelected, again: [], affected: gone), Leg, whole: true, build: false));
        Assert.Equal(FlowProofOutcomes.Stopped, RedProof.Came(Line(LegVerdict.SkippedNotSelected, again: [new LegAgainTest(RateTest, "R", AgainOutcomes.Unreported)]), RateTest, whole: false, build: false));

        Assert.Equal(FlowProofOutcomes.Stopped, RedProof.Came(null, RateTest, whole: false, build: false));
        Assert.Equal(FlowProofOutcomes.Stopped, RedProof.Came(Line(LegVerdict.Unwitnessed), RateTest, whole: false, build: false));
        Assert.Equal(AgainOutcomes.Red, RedProof.Came(Line(LegVerdict.Failed), Leg, whole: true, build: true));
        Assert.Equal(AgainOutcomes.Passed, RedProof.Came(Line(LegVerdict.Failed, red: new LegRed([])), Leg, whole: true, build: true));
        Assert.Equal(FlowProofOutcomes.Unbuilt, RedProof.Came(Line(LegVerdict.Failed), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Red, RedProof.Came(Line(LegVerdict.Failed, again: []), Leg, whole: true, build: false));
        Assert.Equal(FlowProofOutcomes.NamedOnly, RedProof.Came(Line(LegVerdict.Failed, again: [], red: new LegRed([new LegRedTest(RateTest, RateUnit)])), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Red, RedProof.Came(Line(LegVerdict.Failed, again: [], red: new LegRed([new LegRedTest(RateTest, RateUnit)], LegRed.NoReport)), Leg, whole: true, build: false));
        Assert.Equal(FlowProofOutcomes.NamedOnly, RedProof.Came(Line(LegVerdict.Failed, again: [], red: new LegRed([new LegRedTest(RateTest, RateUnit)]) { Beyond = new LegRedBeyond(null, "it ended 1") }), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Red, RedProof.Came(Line(LegVerdict.Failed, again: [], red: new LegRed([], "a hook threw")), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Passed, RedProof.Came(Line(LegVerdict.Passed, again: []), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Absent, RedProof.Came(Line(LegVerdict.Passed, again: [new LegAgainTest(RateTest, null, AgainOutcomes.Absent)]), RateTest, whole: false, build: false));
        Assert.Equal(AgainOutcomes.Unreported, RedProof.Came(Line(LegVerdict.Passed, again: [new LegAgainTest("Other", null, AgainOutcomes.Passed)]), RateTest, whole: false, build: false));
        Assert.Equal(FlowProofOutcomes.Unbuilt, RedProof.Came(Line(LegVerdict.Failed), RateTest, whole: false, build: false));
    }

    /// <summary>
    /// A leg is held only where its proof ended and every red test of it is before, and the record says it was told whether
    /// its run failed beyond them: one test of another verdict beside them, a proof cut off, a leg the proof does not hold,
    /// and a leg whose record does not say it was told - an earlier release's, read back - each fail as a red leg does.
    /// </summary>
    [Fact]
    public void ALegIsHeld_OnlyWhereEveryRedTestIsBefore_InAProofThatEnded()
    {
        static FlowProofTest Test(string verdict) => new("t", null, verdict, null, "why", new FlowProofRuns(AgainOutcomes.Red, null, null, null));

        var before = new FlowProof(FlowProof.CurrentSchema, "s", 1, "i", [new FlowProofLeg(Leg, [Test(FlowProofVerdicts.Before), Test(FlowProofVerdicts.Before)], null) { Told = true }]) { Ended = true };

        Assert.True(before.HeldOnly(Leg));
        Assert.False(before.HeldOnly("other"));
        Assert.False((before with { Ended = false }).HeldOnly(Leg));
        Assert.False((before with { Legs = [new FlowProofLeg(Leg, [Test(FlowProofVerdicts.Before), Test(FlowProofVerdicts.Own)], null) { Told = true }] }).HeldOnly(Leg));
        Assert.False((before with { Legs = [new FlowProofLeg(Leg, [], null) { Told = true }] }).HeldOnly(Leg));
        Assert.False((before with { Legs = [new FlowProofLeg(Leg, [Test(FlowProofVerdicts.Before), Test(FlowProofVerdicts.Before)], null)] }).HeldOnly(Leg));

        // The record as the store writes it and reads it back: one without told, as an earlier release wrote it, reads as untold.
        var written = System.Text.Json.JsonSerializer.SerializeToNode(before, JsonStateFile.Options)!.AsObject();
        var leg = written["legs"]![0]!.AsObject();

        Assert.True(System.Text.Json.JsonSerializer.Deserialize<FlowProof>(written.ToJsonString(), JsonStateFile.Options)!.HeldOnly(Leg));
        Assert.True(leg.Remove("told"), "the record said it was told before that was taken out");

        var earlier = System.Text.Json.JsonSerializer.Deserialize<FlowProof>(written.ToJsonString(), JsonStateFile.Options)!;

        Assert.False(earlier.HeldOnly(Leg));
        Assert.Equal(LegRed.Unsaid, Assert.Single(earlier.Legs).Said);
    }

    /// <summary>
    /// A leg whose every red test is red before the item's changes is held - unless its run may have failed beyond the tests
    /// it named, as its line says: then the proof keeps why, the leg fails the step whatever its tests were proved, and the
    /// step's output says why under its entry.
    /// </summary>
    /// <param name="beyond">Whether the leg's line says its run may have failed beyond its red tests.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegRedBefore_IsHeld_OnlyWhereItsRunsFailureIsKnownToBeItsRedTestsAlone(bool beyond)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a broken rate", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        var line = new LegEntry
        {
            Leg = Leg,
            Verdict = LegVerdict.Failed,
            Red = new LegRed([new LegRedTest(RateTest, RateUnit)]) { Beyond = beyond ? new LegRedBeyond("s1of2", "it ended 1") : null },
        };

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, line), Runs([], Breaks), Token))!;

        var leg = Assert.Single(proof.Legs);
        string? why = beyond ? "s1of2 may have failed beyond the tests its reports name red: it ended 1" : null;
        Assert.Equal((FlowProofVerdicts.Before, why, !beyond), (Assert.Single(leg.Tests).Verdict, leg.Beyond, proof.HeldOnly(Leg)));

        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(output, proof, "proof.json");

        Assert.Equal(why, output["red"]![0]!["beyond"]?.GetValue<string>());
    }

    /// <summary>
    /// A test step's output says, under each red entry, each red test with its verdict, owner, why and how the run's red
    /// results say it, and counts each verdict with where the proof is kept - and why the leg's run may have failed beyond
    /// them as the record is read, a leg whose record does not say it was told, an earlier release's, as one that may have;
    /// one whose red was not proved says no test and no proof.
    /// </summary>
    [Fact]
    public void TheStepsOutput_SaysEachRedTestsVerdict_AndCountsThem()
    {
        var proof = new FlowProof(
            FlowProof.CurrentSchema,
            "rounds#1.items[0].verify",
            1,
            ItemSteps.One,
            [new FlowProofLeg(Leg, [new FlowProofTest(RateTest, RateUnit, FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice", new FlowProofRuns("red", "red", "passed", "passed"))], null)])
        {
            ItemSaid = "work item 'one' (rounds#1.items[0])",
            Ended = true,
        };
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(output, proof, "proof.json");

        var told = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(output["red"]![0]!["tests"])));
        Assert.Equal(["test", "unit", "verdict", "owner", "why", "combinedOnly", "selectedBy", "said"], told.Select(member => member.Key));
        Assert.Equal(
            (RateTest, RateUnit, FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice", "work item 'one' (rounds#1.items[0])'s own: it passed without its changes, twice"),
            (Text(told, "test"), Text(told, "unit"), Text(told, "verdict"), Text(told, "owner"), Text(told, "why"), Text(told, "said")));
        Assert.Equal(LegRed.Unsaid, output["red"]![0]!["beyond"]?.GetValue<string>());
        Assert.Equal("""{"own":1,"before":0,"changing":0,"untold":0,"red":0,"record":"proof.json"}""", output["proof"]!.ToJsonString());

        var unproved = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(unproved, proof: null, record: null);

        Assert.Equal("""{"red":[{"leg":"local","beyond":null,"tests":[]}],"proof":null}""", unproved.ToJsonString());
    }

    /// <summary>The text <paramref name="entry"/> holds under <paramref name="name"/>.</summary>
    private static string Text(JsonObject entry, string name) => entry[name]?.GetValue<string>() ?? "<none>";

    /// <summary>The kit with a file a test reads, its rate, committed, and the repository's context.</summary>
    private static async Task<(OrchestrationKit Kit, ItemSteps Items, HarnessContext Context)> ReadyAsync(TempDirectory temp)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);

        OrchestrationKit.Write(kit.Main, Rate, "rate\n");
        OrchestrationKit.Write(kit.Main, Price, "price\n");
        await kit.Harness.CommitAllAsync(kit.Main, "rates", Token);

        return (kit, new ItemSteps(kit), await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token));
    }

    /// <summary>The directory of <paramref name="item"/>'s verify step in agent <paramref name="agent"/>.</summary>
    private static string Directory(OrchestrationKit kit, string item = ItemSteps.One, string agent = "a1") => kit.Layout.InstanceDirectory($"{item}.verify", agent);

    /// <summary>
    /// <paramref name="item"/>'s verify step - the first item's by default - in <paramref name="tree"/>, agent
    /// <paramref name="agent"/>'s, whose one leg's line is <paramref name="line"/>.
    /// </summary>
    private static RedProofAsk Ask(OrchestrationKit kit, ItemSteps items, HarnessContext context, string tree, LegEntry line, string item = ItemSteps.One, string agent = "a1")
        => new(items.Place(), context, $"{item}.verify", 1, agent, item == ItemSteps.One ? "one" : "two", tree, Directory(kit, item, agent), LedgerReport.From([line], 0).Lines);

    /// <summary>A red line of the one leg that names <paramref name="test"/> red, in its unit.</summary>
    private static LegEntry Named(string test) => new() { Leg = Leg, Verdict = LegVerdict.Failed, Red = new LegRed([new LegRedTest(test, RateUnit)]) };

    /// <summary>Whether <paramref name="tree"/>'s file at <paramref name="path"/> is broken.</summary>
    private static bool Broken(string tree, string path) => File.ReadAllText(Path.Combine(tree, path)).Contains("broken", StringComparison.Ordinal);

    /// <summary>The rate test, red where the tree's rate is broken.</summary>
    private static string Breaks(string tree, string test) => Broken(tree, Rate) ? AgainOutcomes.Red : AgainOutcomes.Passed;

    /// <summary>
    /// Runs the proof's legs as a fake: each run kept in <paramref name="asked"/>, a build passing where the tree is not
    /// broken, and each named test as <paramref name="came"/> says of the tree it runs in.
    /// </summary>
    private static Func<RedRun, CancellationToken, Task<LegRunResult?>> Runs(List<RedRun> asked, Func<string, string, string> came)
        => (run, _) =>
        {
            asked.Add(run);

            IReadOnlyList<LegEntry> entries =
            [
                .. run.Asks.Select(ask =>
                {
                    if (run.Build)
                    {
                        return new LegEntry { Leg = ask.Key, Verdict = came(run.Tree, ask.Key) == AgainOutcomes.Red ? LegVerdict.Failed : LegVerdict.Passed };
                    }

                    IReadOnlyList<LegAgainTest> tests = [.. ask.Value.Tests.Select(test => new LegAgainTest(test.Name, test.Unit, came(run.Tree, test.Name)))];

                    return new LegEntry { Leg = ask.Key, Verdict = tests.Any(test => test.Came == AgainOutcomes.Red) ? LegVerdict.Failed : LegVerdict.Passed, Again = tests };
                }),
            ];

            return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From(entries, 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
        };

    /// <summary>The run's record of affected tests, each of <paramref name="selectors"/> having chosen the rate test's unit on the leg for its changes.</summary>
    private static void Selected(OrchestrationKit kit, params (string Item, string Name)[] selectors)
        => Record(kit, [.. selectors.Select(selector => Entry(selector.Item, selector.Name))]);

    /// <summary>The run's record of affected tests, holding <paramref name="entries"/>.</summary>
    private static void Record(OrchestrationKit kit, params FlowAffectedTests[] entries)
        => kit.Harness.OrchestrationStore.WriteAffectedTests(kit.Layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, OrchestrationKit.Orchestrator, DateTimeOffset.UtcNow, entries));

    /// <summary><paramref name="item"/>'s entry, having chosen the rate test's unit on the leg for its changes, with how its own test steps found it.</summary>
    private static FlowAffectedTests Entry(string item, string name, params FlowAffectedRan[] ran)
        => new(item, [], $"{item}.verify", DateTimeOffset.UtcNow)
        {
            Item = item,
            Name = name,
            Legs = [new AffectedLeg(Leg, 1, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false, [])],
            Ran = ran,
        };

    /// <summary>How <paramref name="item"/>'s verify found the rate test's unit: <paramref name="came"/>, with each of <paramref name="red"/> red.</summary>
    private static FlowAffectedRan OwnRun(string came, string item, params (string Test, string? Verdict)[] red)
        => new(Leg, RateUnit, came, [.. red.Select(test => new FlowAffectedRanTest(test.Test, test.Verdict))], $"{item}.verify", DateTimeOffset.UtcNow) { Order = 1 };

    /// <summary>The gate's ask - a step of no work item in the main tree - whose one leg's line is <paramref name="line"/>.</summary>
    private static RedProofAsk GateAsk(OrchestrationKit kit, ItemSteps items, HarnessContext context, LegEntry line)
        => new(items.Place(), context, Gate, 1, null, null, kit.Main, kit.Layout.InstanceDirectory(Gate, null), LedgerReport.From([line], 0).Lines);
}
