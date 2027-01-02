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
public sealed class RedProofTests : AsTheEngineRuns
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

    /// <summary>A file git ignores in a kit <see cref="IgnoreAsync"/> made so.</summary>
    private static readonly string Ignored = Path.Combine("src", "left.local");

    /// <summary>What a copy that is not trusted says of a named test, after how it came out there.</summary>
    private const string UntrustedWhy = ", so the copy is not trusted to tell who broke it and nobody is blamed: it may need a file git ignores, of which the copy holds none, or it does not fail every time - it was red a second time in its own tree, which speaks for the ignored file";

    /// <summary>What a named test that passed in the copy with every change still in it is said to be.</summary>
    private const string Untrusted = $"in a copy of this tree with every change still in it, it passed{UntrustedWhy}";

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
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed) { InCopy = AgainOutcomes.Red }, test.Runs);
        Assert.True(proof.Ended);
        Assert.False(proof.HeldOnly(Leg));

        var copy = kit.Layout.RerunCopy("a1");
        Assert.Equal([(mine, false, true), (copy, false, false), (copy, false, false), (copy, false, true)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
        Assert.All(asked, run => Assert.Equal([RateTest], Assert.Single(run.Asks).Value.Tests.Select(red => red.Name)));
        Assert.Equal([string.Empty, "src/rate.txt"], proof.Views.Select(view => string.Join(", ", view.TakenOut)));

        var kept = JsonStateFile.Read<FlowProof>(kit.Harness.FileSystem, Path.Combine(Directory(kit), OrchestratorLayout.ProofFileName))!;
        Assert.Equal((true, FlowProofVerdicts.Own, ItemSteps.One, 4), (kept.Ended, kept.Legs[0].Tests[0].Verdict, kept.Legs[0].Tests[0].Owner, kept.Runs.Count));
        Assert.Equal(
            Enumerable.Range(1, 4).Select(number => Path.Combine(Directory(kit), OrchestratorLayout.ProofDirectoryName, $"{number}")),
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
        Assert.Equal(4, asked.Count);
        var view = Assert.Single(proof.Views, view => view.Without is not null);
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
            Affected = chose ? new AffectedLeg(Leg, 2, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false) : null,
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
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed) { InCopy = AgainOutcomes.Red }, test.Runs);
        Assert.Equal(4, asked.Count);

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
            Affected = new AffectedLeg(Leg, 1, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false),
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
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, FlowProofOutcomes.NamedOnly, FlowProofOutcomes.NamedOnly) { InCopy = AgainOutcomes.Red }, test.Runs);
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
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red) { InCopy = AgainOutcomes.Red }, test.Runs);
        Assert.Equal(
            [new FlowProofCandidate(ItemSteps.Two, Two, FlowProofCandidateVerdicts.Needed, $"it passed without {Two}'s changes, twice", Known: true, AgainOutcomes.Passed, AgainOutcomes.Passed)],
            test.Candidates);
        Assert.Equal([(ItemSteps.Two, AffectedSources.Changes), ("rounds#1.items[3]", AffectedSources.Changes)], test.Evidence.Select(reach => (reach.Item, reach.Source)));
        Assert.True(proof.HeldOnly(Leg));

        // Again in its tree, twice without its own change, twice without the other's fold: never a run for the item whose
        // changes the tree does not hold.
        Assert.Equal(6, asked.Count);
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
        List<(string? Without, string Also)> views = [(null, string.Empty), (ItemSteps.One, string.Empty), (ItemSteps.Two, string.Empty), (ItemSteps.One, Three)];

        if (needsThird)
        {
            views.Add((Three, string.Empty));
        }

        Assert.Equal(needsThird ? 10 : 8, asked.Count);
        Assert.Equal(views, proof.Views.Select(view => (view.Without, string.Join(", ", view.Also))));
        Assert.Equal(["src/one.txt", "src/price.txt"], proof.Views[3].TakenOut);
        Assert.Equal(
            [$"with {Two}'s changes alone, every other work item's taken out, built there", $"with {Two}'s changes alone, every other work item's taken out, once more on that build"],
            proof.Runs.Skip(6).Take(2).Select(run => run.Why));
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
    /// A test whose leg told nothing in the copy without the item's changes - the machine that runs it was lost, on its line or
    /// before it had one - could not be told, in the words that end: never its own, nor red before.
    /// </summary>
    [Theory]
    [InlineData(true, "stopped: its leg's run ended otherwise than by its tests - skipped-unavailable: ssh pi: the host was lost 4 times")]
    [InlineData(false, "stopped: its leg's run ended otherwise than by its tests - ssh pi: the host was lost 4 times")]
    public async Task ATestWhoseLegIsLostWithoutTheChanges_CouldNotBeTold_SayingWhatEndedIt(bool onItsLine, string said)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var here = Runs([], Breaks);

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, Named(RateTest)),
            (run, token) => Broken(run.Tree, Rate) ? here(run, token)
                : onItsLine ? Task.FromResult<LegRunResult?>(new LegRunResult(
                    "test",
                    RunId.New(),
                    null,
                    LedgerReport.From([new LegEntry { Leg = Leg, Verdict = LegVerdict.SkippedUnavailable, Detail = "ssh pi: the host was lost 4 times." }], 0),
                    HarnessExit.Incomplete,
                    "incomplete",
                    Cancelled: false,
                    Unfinished: [],
                    Details: []))
                : throw new HarnessException(HarnessExit.HostUnavailable, "ssh pi: the host was lost 4 times."),
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Untold, (string?)null, $"without the item's own changes it was {said}"), (test.Verdict, test.Owner, test.Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, FlowProofOutcomes.Stopped, FlowProofOutcomes.Stopped) { InCopy = AgainOutcomes.Red }, test.Runs);
        Assert.True(proof.Ended);
    }

    /// <summary>
    /// The host lost, or the leg's copy too deep for this machine by then, with no line of the leg, as the test is run again in the step's own tree leaves it untold too, saying
    /// what stopped it, and nothing is run without the changes; whatever else that run raises ends the step, as it did.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.HostUnavailable, true)]
    [InlineData(HarnessExit.CommandFailed, false)]
    [InlineData(HarnessExit.Refused, true, true)]
    [InlineData(HarnessExit.Refused, false)]
    public async Task ARunAgainInTheStepsTreeThatRaises_LeavesTheTestUntold_WhereItsHostIsLost(int code, bool untold, bool deep = false)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var raised = new HarnessException(code, "ssh pi: the host was lost 4 times.") { PathTooLong = deep };
        var ran = new List<string>();

        var proving = kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, Named(RateTest)),
            (run, _) =>
            {
                ran.Add(run.Tree);
                throw raised;
            },
            Token);

        if (!untold)
        {
            Assert.Same(raised, await Assert.ThrowsAsync<HarnessException>(() => proving));
            return;
        }

        var test = Assert.Single(Assert.Single((await proving)!.Legs).Tests);
        Assert.Equal(
            (FlowProofVerdicts.Untold, (string?)null, "run again in the same tree it was stopped: its leg's run ended otherwise than by its tests - ssh pi: the host was lost 4 times"),
            (test.Verdict, test.Owner, test.Why));
        Assert.Equal([mine], ran);
    }

    /// <summary>
    /// A refusal of the run met by the legs run without the item's changes - a host's copy another tree holds - is the harness
    /// unable to prove: it ends the step, as one met in making the copy does, never a test untold.
    /// </summary>
    [Fact]
    public async Task ARefusalOfTheRunWithoutTheChanges_EndsTheStep()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var here = Runs([], Breaks);
        var refusal = new HarnessException(HarnessExit.Refused, "it is the copy of another tree");

        Assert.Same(refusal, await Assert.ThrowsAsync<HarnessException>(() => kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, Named(RateTest)),
            (run, token) => Broken(run.Tree, Rate) ? here(run, token) : throw refusal,
            Token)));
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
        Assert.Equal(4, asked.Count);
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
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, FlowProofOutcomes.NotRun, AgainOutcomes.Passed, FlowProofOutcomes.NotRun) { InCopy = AgainOutcomes.Red }, test.Runs);
        Assert.Equal([(kit.Layout.RerunCopy("a1"), true, false), (kit.Layout.RerunCopy("a1"), true, false)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>
    /// A test red because of a file git ignores passes in the copy with every change still in it, which holds no such file:
    /// the copy is not trusted, nobody is blamed - neither the item, whose change it would have passed without, nor another -
    /// and the why says it may need such a file or not fail every time, and that it was red twice in its own tree. A test
    /// beside it that is red in that copy too is proved as ever, both asked of the copy in one run.
    /// </summary>
    [Fact]
    public async Task ATestRedByAFileGitIgnores_IsNobodysToBlame_AndTheTestBesideItIsProvedStill()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        await IgnoreAsync(kit);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        OrchestrationKit.Write(mine, Ignored, "left over\n");
        const string PriceTest = "Shop.PriceTests.Holds";
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, Red = new LegRed([new LegRedTest(PriceTest, "Shop.PriceTests"), new LegRedTest(RateTest, RateUnit)]) };
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, line),
            Runs(asked, (tree, test) => test == PriceTest ? File.Exists(Path.Combine(tree, Ignored)) ? AgainOutcomes.Red : AgainOutcomes.Passed : Breaks(tree, test)),
            Token))!;

        var tests = Assert.Single(proof.Legs).Tests;
        Assert.Equal((FlowProofVerdicts.Untold, (string?)null, Untrusted), (tests[0].Verdict, tests[0].Owner, tests[0].Why));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, null, null) { InCopy = AgainOutcomes.Passed }, tests[0].Runs);
        Assert.Equal((FlowProofVerdicts.Own, (string?)ItemSteps.One), (tests[1].Verdict, tests[1].Owner));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Passed, AgainOutcomes.Passed) { InCopy = AgainOutcomes.Red }, tests[1].Runs);

        var copy = kit.Layout.RerunCopy("a1");
        Assert.Equal(
            [(mine, 2, true), (copy, 2, false), (copy, 1, false), (copy, 1, true)],
            asked.Select(run => (run.Tree, run.Asks[Leg].Tests.Count, run.SkipBuild)));
        Assert.Equal([null, ItemSteps.One], proof.Views.Select(view => view.Without));
        Assert.False(File.Exists(Path.Combine(copy, Ignored)));
    }

    /// <summary>
    /// At the gate, a test the copy with every change still in it cannot be trusted for is red there and names nobody: none
    /// of the items that selected it is tried, though it passes in the copy without any one's fold, and each is said still.
    /// </summary>
    [Fact]
    public async Task AGateTestRedByAFileGitIgnores_NamesNobody_AndNoItemIsTriedForIt()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        await IgnoreAsync(kit);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "two's\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        OrchestrationKit.Write(kit.Main, Ignored, "left over\n");
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));
        var asked = new List<RedRun>();

        var proof = (await kit.Harness.RedProof.ProveAsync(
            GateAsk(kit, items, context, Named(RateTest)),
            Runs(asked, (tree, _) => File.Exists(Path.Combine(tree, Ignored)) ? AgainOutcomes.Red : AgainOutcomes.Passed),
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Red, (string?)null, $"it was red when run again in the same tree; {Untrusted}"), (test.Verdict, test.Owner, test.Why));
        Assert.Empty(test.Candidates);
        Assert.Equal([ItemSteps.Two], test.Evidence.Select(reach => reach.Item));
        Assert.Equal([(kit.Main, true), (kit.Layout.RerunCopy(null), false)], asked.Select(run => (run.Tree, run.SkipBuild)));
    }

    /// <summary>
    /// A test red in the copy with every change still in it is trusted where it failed as it did in its tree - the same
    /// outcome, the same thrown type, the same place, whatever its message says - and not where it failed otherwise, both
    /// ways said; where the copy's run says nothing of how, red alone is enough.
    /// </summary>
    /// <param name="thrown">What it threw in the copy; null where the copy's run does not say how it failed.</param>
    /// <param name="line">Where.</param>
    /// <param name="trusted">Whether the copy is trusted.</param>
    [Theory]
    [InlineData("System.InvalidOperationException", 7, true)]
    [InlineData(null, 7, true)]
    [InlineData("System.IO.FileNotFoundException", 7, false)]
    [InlineData("System.InvalidOperationException", 9, false)]
    public async Task ATestRedInTheCopy_IsTrustedOnlyWhereItFailedAsInItsTree(string? thrown, int line, bool trusted)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        static ResultDigest Failed(string type, int line, string tree)
            => ResultDigest.Of([], [new TestFailure("xunit", RateTest, File: "src/rate.cs", Line: line, Message: $"in {tree}", Exception: new ExceptionRecord(type, $"in {tree}", [], []))], []);
        var step = Named(RateTest) with { Digest = Failed("System.InvalidOperationException", 7, mine) };

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, step),
            (run, _) =>
            {
                var came = Breaks(run.Tree, RateTest);
                var entry = new LegEntry
                {
                    Leg = Leg,
                    Verdict = came == AgainOutcomes.Red ? LegVerdict.Failed : LegVerdict.Passed,
                    Again = [new LegAgainTest(RateTest, RateUnit, came)],
                    Digest = came != AgainOutcomes.Red ? null
                        : run.Tree == mine ? Failed("System.InvalidOperationException", 7, run.Tree)
                        : thrown is null ? null
                        : Failed(thrown, line, run.Tree),
                };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(AgainOutcomes.Red, test.Runs.InCopy);
        Assert.Equal(
            trusted
                ? (FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice")
                : (FlowProofVerdicts.Untold, (string?)null, $"in a copy of this tree with every change still in it, it failed otherwise - failed by {thrown} at 'src/rate.cs' line {line}, and in its own tree failed by System.InvalidOperationException at 'src/rate.cs' line 7{UntrustedWhy}"),
            (test.Verdict, test.Owner, test.Why));
    }

    /// <summary>
    /// A leg red at its build is proved by the copy only where the copy, every change still in it, fails to build too: one that
    /// builds there, or fails there with another first error, is nobody's to blame - said without a second red in its own
    /// tree, for a build is not run again there.
    /// </summary>
    /// <param name="code">The code of the first error of the whole copy's build; null where it builds.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("CS0246")]
    public async Task ALegRedAtItsBuild_ThatIsNotSoInTheWholeCopy_IsNobodysToBlame(string? code)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        static ResultDigest Failing(string code) => ResultDigest.Of([new Diagnostic("csc", "error", code, "it does not build", "src/rate.cs")], [], []);
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = Failing("CS0103") };
        var asked = new List<string>();

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, line),
            (run, _) =>
            {
                asked.Add(run.Tree);
                var entry = code is null ? new LegEntry { Leg = Leg, Verdict = LegVerdict.Passed } : new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = Failing(code) };

                return Task.FromResult<LegRunResult?>(new LegRunResult("build", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(
            (FlowProofVerdicts.Untold, (string?)null, code is null
                ? "in a copy of this tree with every change still in it, it built, so the copy is not trusted to tell who broke it and nobody is blamed: it may need a file git ignores, of which the copy holds none, or it does not fail every time"
                : "its build failed in a copy of this tree with every change still in it too, but there its first error is CS0246 in 'src/rate.cs', and in the step's tree CS0103 in 'src/rate.cs': the copy's build may fail for a reason of its own, so the copy is not trusted to tell who broke it and nobody is blamed: it may need a file git ignores, of which the copy holds none"),
            (test.Verdict, test.Owner, test.Why));
        Assert.Equal([kit.Layout.RerunCopy("a1")], asked);
    }

    /// <summary>
    /// A copy with every change still in it that did not build, or whose run stopped, says nothing of the test: it is told as
    /// that, never as a copy that is not trusted, and nobody is blamed.
    /// </summary>
    [Theory]
    [InlineData(LegVerdict.Failed, "its leg did not build, its first error CS0006 in 'src/shop.csproj'")]
    [InlineData(LegVerdict.SkippedUnavailable, "its run told nothing of it - skipped-unavailable: no room")]
    public async Task ACopyThatDidNotBuildOrRun_IsSaidAsThat_NeverAsNotTrusted(LegVerdict verdict, string said)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Rate, "broken\n");
        var here = Runs([], Breaks);

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, Named(RateTest)),
            (run, token) => run.Tree == mine ? here(run, token) : Task.FromResult<LegRunResult?>(new LegRunResult(
                "test",
                RunId.New(),
                null,
                LedgerReport.From([new LegEntry
                {
                    Leg = Leg,
                    Verdict = verdict,
                    Detail = verdict == LegVerdict.Failed ? string.Empty : "no room.",
                    Digest = verdict == LegVerdict.Failed ? ResultDigest.Of([new Diagnostic("csc", "error", "CS0006", "a file is not found", "src/shop.csproj")], [], []) : null,
                }], 0),
                1,
                "ran",
                Cancelled: false,
                Unfinished: [],
                Details: [])),
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Untold, (string?)null, $"in a copy of this tree with every change still in it, {said}, so no copy tells who broke it"), (test.Verdict, test.Owner, test.Why));
        Assert.Equal((string?)null, test.Runs.Without);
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
                var whole = File.Exists(Path.Combine(run.Tree, Own));
                var entry = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = whole ? Failing("CS0103", "src/rate.cs") : Failing(code, path) };

                return Task.FromResult<LegRunResult?>(new LegRunResult("build", RunId.New(), null, LedgerReport.From([entry], 0), 1, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, FlowProofOutcomes.NotRun, AgainOutcomes.Red, FlowProofOutcomes.NotRun) { InCopy = AgainOutcomes.Red }, test.Runs);
        Assert.Equal(
            code == "CS0103" && path == "src/rate.cs"
                ? (FlowProofVerdicts.Before, "its build failed without them too; no other work item whose folded changes this tree holds selected it, so who broke it is not known")
                : (FlowProofVerdicts.Untold, $"its build failed without the item's own changes too, but there its first error is {code} in '{path}', and in the step's tree CS0103 in 'src/rate.cs': the copy's build may fail for a reason of its own"),
            (test.Verdict, test.Why));

        // What the build shows without the item's changes is kept where it is another error, and told beside what it shows with them.
        Assert.Equal(test.Verdict == FlowProofVerdicts.Before ? null : new FlowProofError(code, path, "it does not build"), test.ErrorWithout);
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };
        RedProof.Tell(output, proof, "proof.json", new FlowInstanceTree(keyed: false));
        Assert.Equal(
            new(Leg, "The build is broken: CS0103 in src/rate.cs", "src/rate.cs", test.Verdict == FlowProofVerdicts.Before ? null : $"The build is broken: {code} in {path}", null),
            Assert.Single(FlowOlderFailure.FailuresIn(output)));
        Assert.Equal([(kit.Layout.RerunCopy("a1"), true), (kit.Layout.RerunCopy("a1"), true)], asked.Select(run => (run.Tree, run.Build)));
    }

    /// <summary>
    /// The first error of a tool that gives none a code - a restore that could not lock a file - is the same one only where it
    /// says the same: two failures of one targets file are else taken for one, and the build for red before the item.
    /// </summary>
    /// <param name="message">What the copy's build says without the item's changes.</param>
    /// <param name="verdict">What the build is proved.</param>
    [Theory]
    [InlineData("the lock is held", FlowProofVerdicts.Before)]
    [InlineData("the package is not there", FlowProofVerdicts.Untold)]
    public async Task ALegRedAtItsBuild_ByAnErrorOfNoCode_IsBeforeOnlyWhereItSaysTheSame(string message, string verdict)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        static ResultDigest Failing(string said) => ResultDigest.Of([new Diagnostic("msbuild", "error", null, said, "NuGet.targets")], [], []);
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = Failing("the lock is held") };

        var proof = (await kit.Harness.RedProof.ProveAsync(
            Ask(kit, items, context, mine, line),
            (run, _) => Task.FromResult<LegRunResult?>(new LegRunResult(
                "build",
                RunId.New(),
                null,
                LedgerReport.From([new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build", Digest = Failing(File.Exists(Path.Combine(run.Tree, Own)) ? "the lock is held" : message) }], 0),
                1,
                "ran",
                Cancelled: false,
                Unfinished: [],
                Details: [])),
            Token))!;

        Assert.Equal(verdict, Assert.Single(Assert.Single(proof.Legs).Tests).Verdict);
    }

    /// <summary>
    /// An older failure that blocks the item is never held: a build red before it, whoever broke it, nor a test red before it that its
    /// step names. Each is told once, in words that say nothing of who met it nor on which leg, with whose folded changes broke it - never
    /// one of whom that is not known for sure, for some of what was taken out may be another's; and
    /// they are all that fails the step only where nothing else does. A test the item's changes alone chose is held, and told as none.
    /// </summary>
    /// <param name="legs">What the red legs are, by kind, a comma between.</param>
    /// <param name="older">Each older failure told: its title, its place and who broke it, a bar between.</param>
    /// <param name="only">Whether they are all that fails the step.</param>
    [Theory]
    [InlineData("broken", "The build is broken: CS1 in src/a.cs|src/a.cs|work item 'two'", true)]
    [InlineData("broken,tests", "The build is broken: CS1 in src/a.cs|src/a.cs|work item 'two'", true)]
    [InlineData("broken,own", "The build is broken: CS1 in src/a.cs|src/a.cs|work item 'two'", false)]
    [InlineData("broken,older,again", "The build is broken: CS1 in src/a.cs|src/a.cs|work item 'two';The build is broken: no room on the disk|the build|", true)]
    [InlineData("named,tests", "The test 'RateTests.Holds' is red|RateTests.Holds|", true)]
    [InlineData("tests", "", false)]
    [InlineData("own", "", false)]
    public void AnOlderFailureThatBlocksTheItem_IsNeverHeld_AndIsToldOnce_WithWhoBrokeIt(string legs, string older, bool only)
    {
        var built = new FlowProofRuns("red", "notRun", "red", "notRun") { InCopy = "red" };
        var tested = new FlowProofRuns("red", "red", "red", "red");
        FlowProofTest Proved(string kind) => kind switch
        {
            "broken" => new(kind, null, FlowProofVerdicts.Before, null, "why", built) { Error = new("CS1", "src/a.cs", "it is not there"), Candidates = [new("i2", "work item 'two'", FlowProofCandidateVerdicts.Needed, "why", Known: true, "passed", "notRun"), new("i4", "work item 'four'", FlowProofCandidateVerdicts.Needed, "why", Known: false, "passed", "notRun"), new("i3", "work item 'three'", FlowProofCandidateVerdicts.NotNeeded, "why", Known: true, "red", "notRun")] },
            "older" or "again" => new(kind, null, FlowProofVerdicts.Before, null, "why", built) { Error = new(null, null, "no room on the disk"), Candidates = [new("i3", "work item 'three'", FlowProofCandidateVerdicts.NotNeeded, "why", Known: true, "red", "notRun")] },
            "tests" => new("Other.Holds", "Other", FlowProofVerdicts.Before, null, "why", tested),
            "named" => new("RateTests.Holds", "RateTests", FlowProofVerdicts.Before, null, "why", tested) { Named = true },
            _ => new("RateTests.Holds", "RateTests", FlowProofVerdicts.Own, null, "why", new FlowProofRuns("red", "red", "passed", "passed")),
        };
        var names = legs.Split(',');
        var proof = new FlowProof(FlowProof.CurrentSchema, "verify", 1, "i1", [.. names.Select(kind => new FlowProofLeg(kind, [Proved(kind)], null) { Told = true })]) { Ended = true };
        var output = new JsonObject { ["red"] = new JsonArray([.. names.Select(kind => (JsonNode)new JsonObject { ["leg"] = kind })]) };

        RedProof.Tell(output, proof, "proof.json", new FlowInstanceTree(keyed: false));

        Assert.Equal(names.Where(kind => kind == "tests"), names.Where(proof.HeldOnly));
        Assert.Equal(older, string.Join(';', output["older"]!.AsArray().Select(told => $"{told!["title"]}|{told["where"]}|{string.Join(", ", told["brokenBy"]!.AsArray().Select(item => (string?)item))}")));
        Assert.Equal(only, output["onlyOlder"]!.GetValue<bool>());
        Assert.Equal((0, false), ((proof with { Ended = false }).Older().Count, (proof with { Ended = false }).OnlyOlder));
    }

    /// <summary>
    /// A red test is the step's own names' where one spells it as the leg's runner lists it, however its report names it: Boost.Test's
    /// by its path, a .NET runner's by the name its report gives alone; never by a name of another test of its unit.
    /// </summary>
    /// <param name="runner">The runner that listed the leg's tests.</param>
    /// <param name="type">The class its report names it of.</param>
    /// <param name="test">The test as its report names it.</param>
    /// <param name="unit">The unit that holds it.</param>
    /// <param name="given">The name given for the step.</param>
    /// <param name="named">Whether it is the test's.</param>
    [Theory]
    [InlineData("Boost.Test", "rates.table", "holds", "rates/table/holds", "rates/table/holds", true)]
    [InlineData("dotnet test on VSTest", "Shop.Rates", "Shop.RateTests.Holds", "Shop.RateTests", "Shop.RateTests.Holds", true)]
    [InlineData("dotnet test on VSTest", "Shop.Rates", "Shop.RateTests.Holds", "Shop.RateTests", "Shop.RateTests.Loads", false)]
    public async Task ARedTestTheStepNames_IsKnownByTheNameItsRunnerListsItBy(string runner, string type, string test, string unit, string given, bool named)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var red = new LegRedTest($"{type}.{test}", unit) { Class = type };
        var line = new LegEntry
        {
            Leg = Leg,
            Verdict = LegVerdict.Failed,
            Red = new LegRed([red]),
            Affected = new AffectedLeg(Leg, 1, [], [], Whole: false) { Runner = runner, NamedUnits = [new AffectedNamedUnits(given, [unit])] },
        };

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, line), Runs([], (_, _) => AgainOutcomes.Red), Token))!;

        Assert.Equal((red.Name, named), (Assert.Single(Assert.Single(proof.Legs).Tests).Test, proof.Legs[0].Tests[0].Named));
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

        // Again in the main tree on its build, then once in its copy whole, then twice there without the one item's fold.
        var copy = kit.Layout.RerunCopy(null);
        Assert.Equal([(kit.Main, false, true), (copy, false, false), (copy, false, false), (copy, false, true)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>
    /// At the gate, the units a work item's step kept under the key it filled - its name, the item kept on the entry - select
    /// a test as the item's choice does: an item with both entries is one selector, its choice read first and its own
    /// result from whichever entry keeps one, and an item that kept units alone is a selector by them, named by the key it
    /// kept them under - names an expression read. A filter a person wrote, given its runner as written on the test's leg
    /// with no listing kept there and no test its run reported kept either, selects nothing known, even where its text is
    /// the test's unit as it is written - it is never matched to a unit as text - so a test only it may have selected says
    /// that whether it did is not known, and why, never that no work item selected it.
    /// </summary>
    /// <param name="kept">
    /// What item three kept under its name: <c>names</c>, the test's unit as an expression read it; <c>filter</c>, a filter
    /// a person wrote whose text is the test's unit, run under on the leg, its run passed keeping no reports, beside item
    /// two's entries;
    /// <c>filterStopped</c>, that filter's run stopped; <c>alone</c>, that filter with no other entry; <c>elsewhere</c>, that
    /// filter alone, run under on another leg only - nothing of it is said of the test's leg, which it never ran.
    /// </param>
    [Theory]
    [InlineData("names")]
    [InlineData("filter")]
    [InlineData("filterStopped")]
    [InlineData("alone")]
    [InlineData("elsewhere")]
    public async Task AGateRedTest_IsSelectedOnceByEachItem_ByItsChoiceOrTheUnitsItKeptUnderItsName(string kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");

        var three = kept == "names"
            ? new FlowAffectedTests("three", [RateUnit], $"{Three}.verify", DateTimeOffset.UtcNow) { Item = Three }
            : new FlowAffectedTests("three", [], $"{Three}.verify", DateTimeOffset.UtcNow) { Item = Three, Filters = [RateUnit], Ran = [UnderFilter(kept == "filterStopped" ? FlowProofOutcomes.Stopped : AgainOutcomes.Passed, kept == "elsewhere" ? "other" : Leg)] };

        if (kept is "alone" or "elsewhere")
        {
            Record(kit, three);
        }
        else
        {
            Record(
                kit,
                new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
                Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
                three);
        }

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);

        if (kept == "elsewhere")
        {
            Assert.Empty(test.Evidence);
            Assert.Equal(
                "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
                test.Said(proof.ItemSaid));
            return;
        }

        if (kept == "alone")
        {
            Assert.Empty(test.Evidence);
            Assert.EndsWith(
                $"whether work item 'three' ({Three})'s filter as a person wrote it, given its runner as written, selected it is not known - {FlowAffectedResults.NoneKept} - and who broke it is not told",
                test.Why,
                StringComparison.Ordinal);
            return;
        }

        if (kept is "filter" or "filterStopped")
        {
            // Its one known selector passed it in its own run; whether three's filter selected it too is not known, said last in
            // its why. Its run kept no reports, so how the test came out there is not known either, though the run passed - not
            // known is no pass - and it is never red only in the combined code: one rule for every unknown selection.
            const string Beside = $"whether work item 'three' ({Three})'s filter as a person wrote it, given its runner as written, selected it too is not known - {FlowAffectedResults.NoneKept} - nor how it came out there";
            Assert.Equal([(ItemSteps.Two, AffectedSources.Changes, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
            Assert.Equal((false, true), (test.CombinedOnly, test.SelectedUnknown));
            Assert.EndsWith(Beside, test.Why, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(
            [(ItemSteps.Two, AffectedSources.Changes, (string?)AgainOutcomes.Passed), (Three, AffectedSources.Named, null)],
            test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
        Assert.EndsWith(
            $"selected by work item 'two' ({ItemSteps.Two}) (changes; passed in its own run), work item 'three' ({Three}) (named)",
            test.Said(proof.ItemSaid),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// At the gate, a step given names beside a filter as a person wrote it keeps each leg's listing of both, as a choice is
    /// kept, so a test only that filter could have selected is judged from that listing - even where an earlier visit of the
    /// step ran the leg under the filter alone: selected where it holds the test's unit under the filter, with how the test
    /// came out in the item's own run; not selected where it does not - and in neither case is whether the filter selected
    /// it said to be not known. Beside the item's own choice, which holds the unit too, the choice is read first.
    /// </summary>
    /// <param name="kept">
    /// <c>holds</c>: the leg's listing under the filter holds the test's unit; <c>misses</c>: it holds another; <c>beside</c>:
    /// it holds the unit, and the item's choice, kept after it, holds it by its changes.
    /// </param>
    [Theory]
    [InlineData("holds")]
    [InlineData("misses")]
    [InlineData("beside")]
    public async Task AGateRedTestOnlyAPersonsFilterCouldSelect_IsJudgedFromTheListingItsStepKept_NeverAsNotKnown(string kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        var unit = kept == "misses" ? "Shop.PriceTests" : RateUnit;
        var step = new FlowAffectedTests("three", ["Plan.1"], $"{Three}.verify", DateTimeOffset.UtcNow)
        {
            Item = Three,
            Filters = ["Shop.*"],
            Legs = [new AffectedLeg(Leg, 3, [new AffectedUnit("Plan.Tests", AffectedSources.Named, [], [], []), new AffectedUnit(unit, AffectedSources.Filter, [], [], [])], [], Whole: false) { Filters = ["Shop.*"] }],
            Ran = [UnderFilter(AgainOutcomes.Passed), new FlowAffectedRan(Leg, unit, AgainOutcomes.Passed, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = 2 }],
            Reported = [ReportsSaid([RateTest]) with { Order = 2 }],
        };

        if (kept == "beside")
        {
            Record(kit, step, Entry(Three, "three"));
        }
        else
        {
            Record(kit, step);
        }

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);

        if (kept != "misses")
        {
            var source = kept == "beside" ? AffectedSources.Changes : AffectedSources.Filter;

            // Its one selector passed it in its own run, so it is red only in the combined code.
            Assert.Equal([(Three, source, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
            Assert.True(test.CombinedOnly);
            Assert.Equal($"red only in the combined code: work item 'three' ({Three}) ({source}), each green in its own run; {test.Why}", test.Said(proof.ItemSaid));
            return;
        }

        Assert.Empty(test.Evidence);
        Assert.Equal(
            "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
            test.Said(proof.ItemSaid));
    }

    /// <summary>
    /// At the gate, a test only a filter as a person wrote it could have selected - its step given it alone, its runner as
    /// written, no listing kept - is judged from the tests that step's run on the leg reported: selected where they name it,
    /// with how it came out in the item's own run; selected by no work item where they do not and are every test it ran;
    /// and only where they may not be every one - its runner writes no report the harness reads, or a bound stopped its run
    /// after it reported another test - is whether the filter selected it said to be not known, saying why.
    /// </summary>
    /// <param name="kept">
    /// What the step's run reported: <c>reported</c>, the test beside another; <c>skipped</c>, the test skipped beside another,
    /// so it did not pass there and is not red only in the combined code; <c>other</c>, only another, every test it ran;
    /// <c>noReport</c>, nothing, its tests writing no report the harness reads; <c>otherStopped</c>, only another, its run
    /// stopped by the silence bound, the one bound a phase of tests is held to.
    /// </param>
    [Theory]
    [InlineData("reported")]
    [InlineData("skipped")]
    [InlineData("other")]
    [InlineData("noReport")]
    [InlineData("otherStopped")]
    public async Task AGateRedTestOnlyAFilterAsWrittenCouldSelect_IsJudgedFromTheTestsItsRunReported(string kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        var reported = ReportsSaid(
            kept switch
            {
                "reported" or "skipped" => ["Shop.PriceTests.Holds", RateTest],
                "other" or "otherStopped" => ["Shop.PriceTests.Holds"],
                _ => [],
            },
            kept switch
            {
                "noReport" => LegReported.NoReport,
                "otherStopped" => Stopped,
                _ => null,
            },
            kept == "skipped" ? [RateTest] : null);
        Record(kit, new FlowAffectedTests("three", [], $"{Three}.verify", DateTimeOffset.UtcNow) { Item = Three, Filters = ["Shop.*"], Ran = [UnderFilter(AgainOutcomes.Passed)], Reported = [reported] });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);

        if (kept == "reported")
        {
            // Its one selector passed it in its own run, so it is red only in the combined code.
            Assert.Equal([(Three, AffectedSources.Filter, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
            Assert.True(test.CombinedOnly);
            Assert.Equal($"red only in the combined code: work item 'three' ({Three}) ({AffectedSources.Filter}), each green in its own run; {test.Why}", test.Said(proof.ItemSaid));
            return;
        }

        if (kept == "skipped")
        {
            // Its one selector skipped it in its own run, so nothing says it passed anywhere but in the combined code.
            Assert.Equal([(Three, AffectedSources.Filter, (string?)AgainOutcomes.Skipped)], test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
            Assert.False(test.CombinedOnly);
            Assert.EndsWith($"; selected by work item 'three' ({Three}) ({AffectedSources.Filter}; skipped in its own run)", test.Said(proof.ItemSaid), StringComparison.Ordinal);
            return;
        }

        Assert.Empty(test.Evidence);

        if (kept == "other")
        {
            Assert.Equal(
                "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
                test.Said(proof.ItemSaid));
            return;
        }

        Assert.EndsWith(
            $"whether work item 'three' ({Three})'s filter as a person wrote it, given its runner as written, selected it is not known - {(kept == "otherStopped" ? Stopped : LegReported.NoReport)} - and who broke it is not told",
            test.Why,
            StringComparison.Ordinal);
        // Whether it selected the test is not known, so it is never said selected by no work item.
        Assert.Equal((true, $"red: {test.Why}"), (test.SelectedUnknown, test.Said(proof.ItemSaid)));
    }

    /// <summary>Why the tests a run under a filter reported may not be every one, where the silence bound stopped it.</summary>
    private const string Stopped = "test hung: no output for 1s, so its reports may not name every test it was to run";

    /// <summary>
    /// At the gate, a leg whose one red test is the leg itself - its tests writing no report the harness reads - that only a
    /// filter as a person wrote it could have selected, its step given it alone, its runner as written, no listing kept, is
    /// judged from whether that step's run on the leg reported any test: selected, as running units of the leg, where it
    /// reported one, with how the leg came out in the item's own run; selected by no work item where it reported none and
    /// that is every test it ran; and only where its reports may not name every one is whether the filter selected it said
    /// to be not known, saying why.
    /// </summary>
    /// <param name="kept">
    /// What the step's run reported: <c>reported</c>, a test, the leg red in that run; <c>none</c>, no test, every test it
    /// ran; <c>noReport</c>, nothing, its tests writing no report the harness reads.
    /// </param>
    [Theory]
    [InlineData("reported")]
    [InlineData("none")]
    [InlineData("noReport")]
    public async Task AGateLegWhoseOneRedTestIsItself_OnlyAFilterAsWrittenCouldSelect_IsJudgedFromWhetherItsRunReportedAnyTest(string kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        var under = UnderFilter(kept == "reported" ? AgainOutcomes.Red : AgainOutcomes.Passed) with
        {
            Red = kept == "reported" ? [new FlowAffectedRanTest(Leg, null)] : [],
        };
        var reported = ReportsSaid(kept == "reported" ? ["Shop.PriceTests.Holds"] : [], kept == "noReport" ? LegReported.NoReport : null);
        Record(kit, new FlowAffectedTests("three", [], $"{Three}.verify", DateTimeOffset.UtcNow) { Item = Three, Filters = ["Shop.*"], Ran = [under], Reported = [reported] });
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, Red = new LegRed([], LegRed.NoReport) };

        // The leg red wherever the tree's rate is broken.
        var proof = (await kit.Harness.RedProof.ProveAsync(
            GateAsk(kit, items, context, line),
            (run, _) =>
            {
                var entry = new LegEntry { Leg = Assert.Single(run.Asks).Key, Verdict = Broken(run.Tree, Rate) ? LegVerdict.Failed : LegVerdict.Passed, Again = [] };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal((Leg, FlowProofVerdicts.Red), (test.Test, test.Verdict));

        if (kept == "reported")
        {
            Assert.Equal([(Three, RedProof.UnitsSource, (string?)AgainOutcomes.Red)], test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came)));
            Assert.False(test.CombinedOnly);
            Assert.Equal($"red: {test.Why}; selected by work item 'three' ({Three}) (it ran units of the leg; red in its own run)", test.Said(proof.ItemSaid));
            return;
        }

        Assert.Empty(test.Evidence);

        if (kept == "none")
        {
            Assert.Equal(
                "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
                test.Said(proof.ItemSaid));
            return;
        }

        Assert.Equal(
            $"it was red when run again in the same tree; whether work item 'three' ({Three})'s filter as a person wrote it, given its runner as written, selected it is not known - {LegReported.NoReport} - and who broke it is not told",
            test.Why);
    }

    /// <summary>
    /// At the gate, a leg whose one red test is the leg itself is selected by no work item whose own listing of that leg, kept
    /// as its choice, held none of the names it gives every leg, and whose changes chose no unit of it: those names select a
    /// unit of a leg only where its listing holds one, and that item's listing of this leg holds none - so it is never said
    /// that whether its choice of the leg's units selected it is not known, as it is of a test of an unknown unit.
    /// </summary>
    [Fact]
    public async Task AGateLegWhoseOneRedTestIsItself_IsSelectedByNoItemWhoseListingOfItHeldNoneOfTheNamesItGivesEveryLeg()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        Record(kit, new FlowAffectedTests(Three, [], $"{Three}.verify", DateTimeOffset.UtcNow)
        {
            Item = Three,
            Name = "three",
            Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
            Legs = [new AffectedLeg(Leg, 1, [], [], Whole: false) { Unlisted = ["Plan.Tests"] }],
        });
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, Red = new LegRed([], LegRed.NoReport) };

        // The leg red wherever the tree's rate is broken.
        var proof = (await kit.Harness.RedProof.ProveAsync(
            GateAsk(kit, items, context, line),
            (run, _) =>
            {
                var entry = new LegEntry { Leg = Assert.Single(run.Asks).Key, Verdict = Broken(run.Tree, Rate) ? LegVerdict.Failed : LegVerdict.Passed, Again = [] };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);

        Assert.Equal((Leg, FlowProofVerdicts.Red), (test.Test, test.Verdict));
        Assert.Empty(test.Evidence);
        Assert.Equal(
            "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
            test.Said(proof.ItemSaid));
    }

    /// <summary>
    /// At the gate, a red test no listing named the unit of - or a leg whose one red test is itself - is matched to the names
    /// a work item gives every leg by that item's own listing of the leg: where it kept one that held none of them and its
    /// changes chose no unit of the leg, it selected nothing of the leg, so the test is selected by no work item; where it
    /// kept none, those names may be units of the leg, so whether its choice of the leg's units selected the test is not
    /// known - for a test, as no listing named the unit that holds it; for the leg itself, as no listing says which of its
    /// units those names are.
    /// </summary>
    /// <param name="whole">Whether the leg's one red test is the leg itself, its tests writing no report the harness reads.</param>
    /// <param name="listed">Whether the item kept its own listing of the leg, holding none of the names it gives every leg.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AGateRedTestNoListingNamedTheUnitOf_IsMatchedToTheNamesAnItemGivesEveryLeg_ByThatItemsOwnListingOfTheLeg(bool whole, bool listed)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        Record(kit, new FlowAffectedTests(Three, [], $"{Three}.verify", DateTimeOffset.UtcNow)
        {
            Item = Three,
            Name = "three",
            Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
            Legs = listed ? [new AffectedLeg(Leg, 1, [], [], Whole: false) { Unlisted = ["Plan.Tests"] }] : null,
        });
        var line = new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, Red = whole ? new LegRed([], LegRed.NoReport) : new LegRed([new LegRedTest(RateTest, null)]) };

        // The leg red wherever the tree's rate is broken, and the rate test with it; no listing names its unit.
        var proof = (await kit.Harness.RedProof.ProveAsync(
            GateAsk(kit, items, context, line),
            (run, _) =>
            {
                var ask = Assert.Single(run.Asks);
                var entry = new LegEntry
                {
                    Leg = ask.Key,
                    Verdict = Broken(run.Tree, Rate) ? LegVerdict.Failed : LegVerdict.Passed,
                    Again = [.. ask.Value.Tests.Select(asked => new LegAgainTest(asked.Name, null, Breaks(run.Tree, asked.Name)))],
                };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);

        Assert.Equal((whole ? Leg : RateTest, (string?)null, FlowProofVerdicts.Red), (test.Test, test.Unit, test.Verdict));
        Assert.Empty(test.Evidence);
        Assert.Empty(test.Candidates);

        if (listed)
        {
            Assert.Equal(
                "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
                test.Said(proof.ItemSaid));
            return;
        }

        var unknown = whole ? "no listing of the leg says which of its units the names given every leg are" : "no listing of its leg named the unit that holds it";

        Assert.Equal(
            $"it was red when run again in the same tree; {unknown}, so whether work item 'three' ({Three})'s choice of the leg's units selected it is not known, and who broke it is not told",
            test.Why);
        // Whether it selected the test is not known, so it is never said selected by no work item.
        Assert.Equal((true, $"red: {test.Why}"), (test.SelectedUnknown, test.Said(proof.ItemSaid)));
    }

    /// <summary>
    /// At the gate, a name an item gives every leg - a test's name, as list_tests gives it, or a unit's - selects what a
    /// listing of the leg found it to be: on a leg the item's own step did not run, so its entry kept no listing of it, the
    /// gate's own listing of the leg says which unit each such name chose there, and in it a name that is the red test's
    /// unit's own is that unit; where it listed nothing for the name, or the gate's line says nothing of a name, whether
    /// the item selected the test is not known all the same - its choice keeps none on the leg, which the gate ran whole for
    /// it - never that no work item selected it. A leg whose one red test is itself is selected by names that chose units
    /// of it there. Where the item's entry kept its own listing of the leg, that listing alone says what its names chose:
    /// another unit, and the test is selected by no work item.
    /// </summary>
    /// <param name="how">
    /// What ties the name to the red test: the gate's listing found it (tied), it is the unit's own name (unit), the gate
    /// listed nothing for it (unlisted), nothing (untold), or the gate's listing found it and the leg is its one red test
    /// (whole); or the item's own listing of the leg found it in another unit (other).
    /// </param>
    [Theory]
    [InlineData("tied")]
    [InlineData("unit")]
    [InlineData("unlisted")]
    [InlineData("untold")]
    [InlineData("whole")]
    [InlineData("other")]
    public async Task AGateRedTestANameAnItemGaveEveryLegSelected_OnALegItsStepDidNotRun_IsMatchedByTheGatesOwnListing(string how)
    {
        const string Unit = "Shop.RateTests";
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var name = how == "unit" ? Unit : RateTest;
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        Record(kit, new FlowAffectedTests(Three, [], $"{Three}.verify", DateTimeOffset.UtcNow)
        {
            Item = Three,
            Name = "three",
            Named = [new AffectedNamed(name, AffectedNamers.Plan)],
            Legs = how == "other"
                ? [new AffectedLeg(Leg, 2, [new AffectedUnit("Shop.OtherTests", AffectedSources.Named, [name], [], [])], [], Whole: false) { NamedUnits = [new AffectedNamedUnits(name, ["Shop.OtherTests"])] }]
                : [new AffectedLeg("linux", 1, [new AffectedUnit(Unit, AffectedSources.Named, [name], [], [])], [], Whole: false) { NamedUnits = [new AffectedNamedUnits(name, [Unit])] }],
        });
        var gate = how == "unlisted"
            ? new AffectedLeg(Leg, 2, [], [], Whole: false) { ByItems = true, Unlisted = [name] }
            : new AffectedLeg(Leg, 2, [new AffectedUnit(Unit, AffectedSources.Named, [], [], [])], [], Whole: false) { ByItems = true, NamedUnits = [new AffectedNamedUnits(name, [Unit])] };
        var line = new LegEntry
        {
            Leg = Leg,
            Verdict = LegVerdict.Failed,
            Red = how == "whole" ? new LegRed([], LegRed.NoReport) : new LegRed([new LegRedTest(RateTest, Unit)]),
            Affected = how is "tied" or "unlisted" or "whole" ? gate : null,
        };

        // The leg red wherever the tree's rate is broken; the item's step ran its tests on linux alone.
        var proof = (await kit.Harness.RedProof.ProveAsync(
            GateAsk(kit, items, context, line),
            (run, _) =>
            {
                var ask = Assert.Single(run.Asks);
                var entry = new LegEntry
                {
                    Leg = ask.Key,
                    Verdict = Broken(run.Tree, Rate) ? LegVerdict.Failed : LegVerdict.Passed,
                    Again = [.. ask.Value.Tests.Select(asked => new LegAgainTest(asked.Name, Unit, Breaks(run.Tree, asked.Name)))],
                };

                return Task.FromResult<LegRunResult?>(new LegRunResult("test", RunId.New(), null, LedgerReport.From([entry], 0), 0, "ran", Cancelled: false, Unfinished: [], Details: []));
            },
            Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);

        if (how == "whole")
        {
            Assert.Equal((Leg, (string?)null), (test.Test, test.Unit));
            Assert.Equal([(Three, RedProof.UnitsSource)], test.Evidence.Select(reach => (reach.Item, reach.Source)));
            return;
        }

        Assert.Equal((RateTest, Unit), (test.Test, test.Unit));

        if (how == "other")
        {
            Assert.Empty(test.Evidence);
            Assert.Equal(
                "red, and selected by no work item: it was red when run again in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known",
                test.Said(proof.ItemSaid));
            return;
        }

        if (how is "unlisted" or "untold")
        {
            Assert.Empty(test.Evidence);
            Assert.Equal(
                ($"it was red when run again in the same tree; whether work item 'three' ({Three}) selected it is not known - work item 'three' ({Three}) kept no choice of units on the leg, so what it needs there is not known - and who broke it is not told", true),
                (test.Why, test.SelectedUnknown));
            return;
        }

        Assert.Equal([(Three, AffectedSources.Named)], test.Evidence.Select(reach => (reach.Item, reach.Source)));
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
    /// At the gate, a red test of a leg a work item's step ran whole - given no filter, as its filterWhen read false - is
    /// selected by that item, for its step kept each leg it ran as that leg's whole choice: named with how the test came out
    /// in the item's own run of the leg, and tried without the item's changes, which it broke. Where its step ended before it
    /// kept any leg, the gate ran the leg whole for the item all the same, so whether it selected the test is not known -
    /// saying why in the entry's own words, that its step ran every test of its legs - never said selected by no work item.
    /// </summary>
    /// <param name="kept">Whether the item's step kept the leg it ran as its whole choice; else it ended before it kept any.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGateRedTestOfALegAnItemsStepRanWhole_IsSelectedByThatItem_AndNotKnownToBeWhereItKeptNoLeg(bool kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Record(
            kit,
            new FlowAffectedTests("two", [], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow)
            {
                Item = ItemSteps.Two,
                Unfiltered = FlowAffectedTests.FilterWhenFalse,
                Legs = kept ? [new AffectedLeg(Leg, 0, [], [], Whole: true) { WholeBecause = TestStepRunner.GivenNoFilter }] : null,
                Ran = kept ? [new FlowAffectedRan(Leg, null, AgainOutcomes.Red, [new FlowAffectedRanTest(RateTest, FlowProofVerdicts.Own)], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Order = 1 }] : [],
                Reported = kept ? [new FlowAffectedReported(Leg, new LegReported([RateTest])) { Order = 1 }] : [],
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";

        if (!kept)
        {
            const string Unknown = $"it was red when run again in the same tree; whether {Two} selected it is not known - 'two' ran every test of its legs: its filterWhen read false - and who broke it is not told";

            Assert.Equal((FlowProofVerdicts.Red, (string?)null, Unknown, false, true), (test.Verdict, test.Owner, test.Why, test.CombinedOnly, test.SelectedUnknown));
            Assert.Empty(test.Evidence);
            Assert.Equal($"red: {Unknown}", test.Said(proof.ItemSaid));
            return;
        }

        const string Why = $"it was red when run again in the same tree; {Two} broke it: it passed without {Two}'s changes, twice";

        Assert.Equal((FlowProofVerdicts.Red, (string?)ItemSteps.Two, Why, false, false), (test.Verdict, test.Owner, test.Why, test.CombinedOnly, test.SelectedUnknown));
        Assert.Equal(
            [(ItemSteps.Two, RedProof.WholeSource, (string?)AgainOutcomes.Red, (string?)FlowProofVerdicts.Own)],
            test.Evidence.Select(reach => (reach.Item, reach.Source, reach.Came, reach.Verdict)));
        Assert.Equal($"red: {Why}; selected by {Two} (it ran the leg whole; red in its own run (own))", test.Said(proof.ItemSaid));
    }

    /// <summary>
    /// At the gate, a red test a work item selected and passed in its own run is never held red only in the combined code
    /// beside another item for which the gate ran the test's leg whole, though it did not select the test - its step ran
    /// every test of its legs - given no filter, as its filterWhen read false - and kept no choice of the leg, as it ended
    /// before it kept any, or ran another leg alone; or its choice keeps none on the leg, or owes it one, whose earlier units
    /// hold another: whether it selected the test is not known, said last in the test's why with the entry's own reason,
    /// beside the item that selected it, and said once for that item, though names it gives every leg or its filter's run
    /// could have selected it too.
    /// </summary>
    /// <param name="kept">
    /// What the other item's step kept: <c>ended</c>, nothing of any leg; <c>elsewhere</c>, another leg it ran whole;
    /// <c>named</c>, nothing of any leg, beside names a later visit gives every leg; <c>filtered</c>, nothing of any leg,
    /// beside a run of the test's leg a later visit made under a filter as a person wrote it, which kept no reports;
    /// <c>unanswered</c>, its choice, owed on every leg as its step started and never answered; <c>owed</c>, its choice of
    /// the leg owed again, its earlier units another's.
    /// </param>
    [Theory]
    [InlineData("ended")]
    [InlineData("elsewhere")]
    [InlineData("named")]
    [InlineData("filtered")]
    [InlineData("unanswered")]
    [InlineData("owed")]
    public async Task AGateRedTestAnItemSelectedAndPassed_BesideAnItemWhoseStepRanWholeAndKeptNoChoiceOfItsLeg_IsNeverRedOnlyInTheCombinedCode(string kept)
    {
        var choice = kept is "unanswered" or "owed";
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Record(
            kit,
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            new FlowAffectedTests(choice ? Three : "three", kept == "named" ? ["Other.Tests"] : [], $"{Three}.verify", DateTimeOffset.UtcNow)
            {
                Item = Three,
                Name = choice ? "three" : null,
                Unfiltered = choice ? null : FlowAffectedTests.FilterWhenFalse,
                Filters = kept == "filtered" ? ["Shop.*"] : [],
                Legs = kept switch
                {
                    "elsewhere" => [new AffectedLeg("other", 0, [], [], Whole: true) { WholeBecause = TestStepRunner.GivenNoFilter }],
                    "unanswered" => [],
                    "owed" => [new AffectedLeg(Leg, 1, [new AffectedUnit("Other.Tests", AffectedSources.Changes, [], [], [])], [], Whole: false) { Owed = true }],
                    _ => null,
                },
                Ran = kept switch
                {
                    "elsewhere" => [new FlowAffectedRan("other", null, AgainOutcomes.Passed, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = 1 }],
                    "filtered" => [UnderFilter(AgainOutcomes.Passed)],
                    _ => [],
                },
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = "work item 'two' (rounds#1.items[1])";
        var because = kept switch
        {
            "unanswered" => $"work item 'three' ({Three}) kept no choice of units on the leg, so what it needs there is not known",
            "owed" => $"work item 'three' ({Three}) owes the leg a choice for its newest changes, so what it needs there now is not known",
            _ => "'three' ran every test of its legs: its filterWhen read false",
        };
        var why = $"it was red when run again in the same tree; {Two} broke it: it passed without {Two}'s changes, twice; whether work item 'three' ({Three}) selected it too is not known - {because} - nor how it came out there";

        Assert.Equal((FlowProofVerdicts.Red, (string?)ItemSteps.Two, why, false, true), (test.Verdict, test.Owner, test.Why, test.CombinedOnly, test.SelectedUnknown));
        Assert.Equal([(ItemSteps.Two, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Came)));
        Assert.Equal($"red: {why}; selected by {Two} (changes; passed in its own run)", test.Said(proof.ItemSaid));
    }

    /// <summary>
    /// At the gate, a red test one item selected and passed in its own run, beside another item whose choice of the leg's
    /// units no listing ties it to - a name it gives every leg the gate's own listing of the leg did not say the units of - is
    /// red only in the combined code only where that other item kept runs of the leg that each passed, or were red by other
    /// tests alone, and of which the test itself passed in each that ran it, some run naming it, which tell how it came out
    /// there if it selected it: whether it
    /// did is said last in its why, beside the item that selected it - the one rule of every unknown selection, as for units
    /// of no known giver and a filter's run. By the one rule of a test's own outcome in a run, not known is no pass: a run
    /// that passed whose reports said the red test itself did not run, that kept no reports, or whose reports may not name
    /// every test and do not name it, is no pass of it; one whose reports name every test it ran and not the red one did not
    /// run it, so leaves it to the runs that did.
    /// </summary>
    /// <param name="kept">
    /// What the other item kept of the leg: <c>none</c>, no run; <c>passed</c>, a run that passed whose reports named the red
    /// test; <c>stopped</c>, one that stopped; <c>skipped</c>, one that passed whose reports said the red test did not run;
    /// <c>mixed</c>, a run of one unit that was red and a later one of another that passed naming it - every run, never the
    /// last; <c>mixedPassedFirst</c>, the one that passed naming it first and the red one later - never the first;
    /// <c>unreported</c>, a run that passed naming it and a later one that passed keeping no reports; <c>unnamed</c>, a
    /// run that passed naming it and a later one that passed whose reports name every test it ran and not the red one;
    /// <c>unnamedOnly</c>, that later run alone; <c>partial</c>, a run that passed naming it and a later one that passed whose
    /// reports may not name every test and do not name it; <c>redByOthers</c>, a run red by another test alone, which it named
    /// red, whose reports named the red test as one that ran - a pass of it, as in a run that passed; <c>redNamed</c>, a run
    /// that named the red test itself red; <c>redUnplaced</c>, a run red by another test of the unit it ran that named the
    /// red test red too, no unit it ran holding it - kept once for the run, red there, never a pass from its reports.
    /// </param>
    [Theory]
    [InlineData("none")]
    [InlineData("passed")]
    [InlineData("stopped")]
    [InlineData("skipped")]
    [InlineData("mixed")]
    [InlineData("mixedPassedFirst")]
    [InlineData("unreported")]
    [InlineData("unnamed")]
    [InlineData("unnamedOnly")]
    [InlineData("partial")]
    [InlineData("redByOthers")]
    [InlineData("redNamed")]
    [InlineData("redUnplaced")]
    public async Task AGateRedTestAnItemSelectedAndPassed_BesideAChoiceNoListingTiesItTo_IsRedOnlyInTheCombinedCodeOnlyWhereThatChoicesRunsPassed(string kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        FlowAffectedRan ThreeRan(string unit, string came, long order) => new(Leg, unit, came, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = order };
        Record(
            kit,
            new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            new FlowAffectedTests(Three, [], $"{Three}.verify", DateTimeOffset.UtcNow)
            {
                Item = Three,
                Name = "three",
                Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
                Ran = kept switch
                {
                    "none" => [],
                    "stopped" => [ThreeRan("Shop.OtherTests", FlowProofOutcomes.Stopped, 1)],
                    "passed" or "skipped" or "unnamedOnly" => [ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 1)],
                    "mixed" => [ThreeRan("Shop.ThirdTests", AgainOutcomes.Red, 1), ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 2)],
                    "mixedPassedFirst" => [ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 1), ThreeRan("Shop.ThirdTests", AgainOutcomes.Red, 2)],
                    "redByOthers" or "redUnplaced" => [ThreeRan("Shop.OtherTests", AgainOutcomes.Red, 1) with { Red = [new FlowAffectedRanTest("Shop.OtherTests.Holds", FlowProofVerdicts.Before)] }],
                    "redNamed" => [ThreeRan("Shop.OtherTests", AgainOutcomes.Red, 1) with { Red = [new FlowAffectedRanTest(RateTest, FlowProofVerdicts.Own)] }],
                    _ => [ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 1), ThreeRan("Shop.ThirdTests", AgainOutcomes.Passed, 2)],
                },
                Reported = kept switch
                {
                    "none" or "stopped" => [],
                    "skipped" => [ReportsSaid([RateTest], skipped: [RateTest])],
                    "unnamedOnly" => [ReportsSaid(["Shop.OtherTests.Holds"])],
                    "mixed" => [ReportsSaid([RateTest]) with { Order = 2 }],
                    "unnamed" => [ReportsSaid([RateTest]), ReportsSaid(["Shop.ThirdTests.Holds"]) with { Order = 2 }],
                    "partial" => [ReportsSaid([RateTest]), ReportsSaid(["Shop.ThirdTests.Holds"], LegReported.NoReport) with { Order = 2 }],
                    "redByOthers" or "redNamed" or "redUnplaced" => [ReportsSaid([RateTest, "Shop.OtherTests.Holds"])],
                    _ => [ReportsSaid([RateTest])],
                },
                Unplaced = kept == "redUnplaced" ? [new FlowAffectedUnplaced(Leg, [new FlowAffectedRanTest(RateTest, FlowProofVerdicts.Own)]) { Order = 1 }] : [],
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Beside = $"no listing of the leg says which of its units the names given every leg are, so whether work item 'three' ({Three})'s choice of the leg's units selected it too is not known, ";
        var passed = kept is "passed" or "unnamed" or "redByOthers";

        Assert.Equal([(ItemSteps.Two, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Came)));
        Assert.Equal((passed, true), (test.CombinedOnly, test.SelectedUnknown));
        Assert.EndsWith(Beside + (passed ? "but it passed in every run of the leg they kept that ran it" : "nor how it came out there"), test.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// At the gate, a red test one item selected and passed, beside another item whose choice of the leg's units no listing
    /// ties it to and which kept two entries - one whose run of the leg passed, its reports naming the red test, and one
    /// whose run was red, in either order - is never red only in the combined code: every entry of the item whose selection
    /// is not known is read, never the first or the last alone.
    /// </summary>
    /// <param name="passedFirst">Whether the entry whose run passed is the first kept.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGateRedTestBesideAChoiceKeptInTwoEntries_OnePassedOneRed_IsNeverRedOnlyInTheCombinedCode(bool passedFirst)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        FlowAffectedTests ThreeKept(string key, string came, long order) => new(key, [], $"{Three}.verify", DateTimeOffset.UtcNow)
        {
            Item = Three,
            Name = "three",
            Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
            Ran = [new FlowAffectedRan(Leg, "Shop.OtherTests", came, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = order }],
            Reported = came == AgainOutcomes.Passed ? [ReportsSaid([RateTest]) with { Order = order }] : [],
        };
        FlowAffectedTests[] three = passedFirst
            ? [ThreeKept(Three, AgainOutcomes.Passed, 1), ThreeKept("three-later", AgainOutcomes.Red, 2)]
            : [ThreeKept(Three, AgainOutcomes.Red, 1), ThreeKept("three-later", AgainOutcomes.Passed, 2)];
        Record(
            kit,
            [
                new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
                Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
                .. three,
            ]);

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Beside = $"no listing of the leg says which of its units the names given every leg are, so whether work item 'three' ({Three})'s choice of the leg's units selected it too is not known, nor how it came out there";

        Assert.Equal([(ItemSteps.Two, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Came)));
        Assert.Equal((false, true), (test.CombinedOnly, test.SelectedUnknown));
        Assert.EndsWith(Beside, test.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// At the gate, a red test one item selected and passed, beside two other items whose choices of the leg's units no
    /// listing ties it to - one whose run of the leg passed, its reports naming the red test, and one whose run was red,
    /// whichever of the two it is - is never red only in the combined code: every item of one kind of unknown selection is
    /// read, never the first or the last alone, and both are named in its one sentence.
    /// </summary>
    /// <param name="threePassed">Whether item three's run passed, item four's being red; otherwise the other way round.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGateRedTestBesideTwoChoicesNoListingTiesItTo_OnePassedOneRed_IsNeverRedOnlyInTheCombinedCode(bool threePassed)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        FlowAffectedTests Chose(string item, string name, bool passed) => new(item, [], $"{item}.verify", DateTimeOffset.UtcNow)
        {
            Item = item,
            Name = name,
            Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
            Ran = [new FlowAffectedRan(Leg, "Shop.OtherTests", passed ? AgainOutcomes.Passed : AgainOutcomes.Red, [], $"{item}.verify", DateTimeOffset.UtcNow) { Order = 1 }],
            Reported = passed ? [ReportsSaid([RateTest])] : [],
        };
        Record(
            kit,
            new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            Chose(Three, "three", threePassed),
            Chose(Four, "four", !threePassed));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Beside = $"no listing of the leg says which of its units the names given every leg are, so whether work item 'three' ({Three})'s or work item 'four' ({Four})'s choice of the leg's units selected it too is not known, nor how it came out there";

        Assert.Equal([(ItemSteps.Two, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Came)));
        Assert.Equal((false, true), (test.CombinedOnly, test.SelectedUnknown));
        Assert.EndsWith(Beside, test.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// At the gate, the choices of two instances the run's steps read as one work item since - the later carries on the
    /// earlier's work item - are that one item's selection, said once as that item: never two items' each. Red where an
    /// entry's owner is read as the item it was kept for: the sentence names both instances as two items. So it is where
    /// the later is made while the proof runs its legs: red where the items are read as the step was handed them.
    /// </summary>
    /// <param name="meanwhile">Whether the later is made while the proof runs, rather than before the step.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGateRedTestBesideTwoChoicesOfOneItem_IsSaidAsThatItemsChoiceAlone(bool meanwhile)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        items.Record([ItemSteps.Group(Three, "three"), .. meanwhile ? Array.Empty<FlowStepRecord>() : [ItemSteps.Group(Four, "four", carriesOn: Three)]]);
        FlowAffectedTests Chose(string item, string name, bool passed) => new(item, [], $"{item}.verify", DateTimeOffset.UtcNow)
        {
            Item = item,
            Name = name,
            Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
            Ran = [new FlowAffectedRan(Leg, "Shop.OtherTests", passed ? AgainOutcomes.Passed : AgainOutcomes.Red, [], $"{item}.verify", DateTimeOffset.UtcNow) { Order = 1 }],
            Reported = passed ? [ReportsSaid([RateTest])] : [],
        };
        Record(
            kit,
            new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            Chose(Three, "three", passed: true),
            Chose(Four, "four", passed: false));
        var told = items.Held;

        string BreaksOnceMade(string tree, string test)
        {
            told.Items.Take(new FlowItemStep(Four) { CarriesOn = Three });
            told.Keeps(told.Affected);
            return Breaks(tree, test);
        }

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)) with { Held = told.Now() }, Runs([], BreaksOnceMade), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Beside = $"no listing of the leg says which of its units the names given every leg are, so whether work item 'three' ({Three})'s choice of the leg's units selected it too is not known, nor how it came out there";

        Assert.Equal([(ItemSteps.Two, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Came)));
        Assert.Equal((false, true), (test.CombinedOnly, test.SelectedUnknown));
        Assert.EndsWith(Beside, test.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// At the gate, the work items whose entries selected a red test are named in the order the run's record first holds an
    /// entry of each - an item's first entry counted though it chose another unit, and its later one that selected the test
    /// kept by an instance that carries the item on - never in the order of the entries that selected it. Red where the
    /// items are ordered by the entries the proof found alone.
    /// </summary>
    [Fact]
    public async Task AGateRedTestsSelectors_AreNamedInTheOrderTheRecordFirstHoldsAnEntryOfEach()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        items.Record([ItemSteps.Group(Three, "three"), ItemSteps.Group(Four, "four", carriesOn: Three)]);
        Record(
            kit,
            Entry(Three, "three") with { Legs = [new AffectedLeg(Leg, 1, [new AffectedUnit("Shop.OtherTests", AffectedSources.Changes, [], [], [])], [], Whole: false)] },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            Entry(Four, "four", OwnRun(AgainOutcomes.Passed, Four)));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal([Three, ItemSteps.Two], test.Evidence.Select(reach => reach.Item));
    }

    /// <summary>
    /// At the gate, an item that ran the red test's unit in part, and not that test, selected it no more than one that chose
    /// another unit: it is no evidence of it. One that ran that test of it is.
    /// </summary>
    [Theory]
    [InlineData("Shop.RateTests.Rounds", false)]
    [InlineData(RateTest, true)]
    public async Task AGateRedTest_IsSelectedByAUnitRunInPart_OnlyWhereThatTestIsOfThePart(string only, bool selected)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        items.Record([ItemSteps.Group(Three, "three")]);
        Record(
            kit,
            Entry(Three, "three") with { Legs = [new AffectedLeg(Leg, 1, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], []) { Holds = 2, Only = [only], Runs = 1 }], [], Whole: false)] },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        Assert.Equal(selected ? [Three, ItemSteps.Two] : [ItemSteps.Two], Assert.Single(Assert.Single(proof.Legs).Tests).Evidence.Select(reach => reach.Item));
    }

    /// <summary>
    /// At the gate, a red test one item selected and passed, beside two unknown selections and no units of no known giver -
    /// another item's choice no listing ties it to, whose run of the leg passed it, and a third item's filter as a person
    /// wrote it, whose run kept no reports - is never red only in the combined code: every unknown is read, never the first
    /// alone, and each is said, in that order, last in its why.
    /// </summary>
    [Fact]
    public async Task AGateRedTestBesideAPassedChoiceAndAFilterNotKnownToHaveSelectedIt_IsNeverRedOnlyInTheCombinedCode()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        Record(
            kit,
            new FlowAffectedTests("two", [RateUnit], $"{ItemSteps.Two}.verify", DateTimeOffset.UtcNow) { Item = ItemSteps.Two },
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            new FlowAffectedTests(Three, [], $"{Three}.verify", DateTimeOffset.UtcNow)
            {
                Item = Three,
                Name = "three",
                Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
                Ran = [new FlowAffectedRan(Leg, "Shop.OtherTests", AgainOutcomes.Passed, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = 1 }],
                Reported = [ReportsSaid([RateTest])],
            },
            new FlowAffectedTests("four", [], $"{Four}.verify", DateTimeOffset.UtcNow)
            {
                Item = Four,
                Filters = [RateUnit],
                Ran = [new FlowAffectedRan(Leg, null, AgainOutcomes.Passed, [], $"{Four}.verify", DateTimeOffset.UtcNow) { Order = 1, Filtered = true }],
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Choice = $"no listing of the leg says which of its units the names given every leg are, so whether work item 'three' ({Three})'s choice of the leg's units selected it too is not known, but it passed in every run of the leg they kept that ran it";
        const string Filter = $"whether work item 'four' ({Four})'s filter as a person wrote it, given its runner as written, selected it too is not known - {FlowAffectedResults.NoneKept} - nor how it came out there";

        Assert.Equal([(ItemSteps.Two, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Came)));
        Assert.Equal((false, true), (test.CombinedOnly, test.SelectedUnknown));
        Assert.EndsWith($"; {Choice}; {Filter}", test.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// At a work item's step, a red test that is red without the item's changes too, of a leg another item's entry leaves
    /// whole - its choice, owed on every leg as its step started and never answered, keeps none on the leg - is one whether
    /// that item selected is not known, said in the entry's own words, true wherever it is said: never that the gate ran
    /// the leg whole, for no gate ran, and never selected by no other work item. Red where the proof says the gate's words.
    /// </summary>
    [Fact]
    public async Task AnItemsStepRedTest_OfALegAnotherItemsEntryLeavesWhole_SaysWhyInThatEntrysOwnWords()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, Own, "one's\n");
        Record(kit, Entry(ItemSteps.Two, "two") with { Legs = [] });

        var proof = (await kit.Harness.RedProof.ProveAsync(Ask(kit, items, context, mine, Named(RateTest)), Runs([], (_, _) => AgainOutcomes.Red), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Two = $"work item 'two' ({ItemSteps.Two})";
        const string Why = $"it was red without them, twice; whether {Two} selected it is not known - {Two} kept no choice of units on the leg, so what it needs there is not known - and who broke it is not told";

        Assert.Equal((FlowProofVerdicts.Before, (string?)null, Why, true), (test.Verdict, test.Owner, test.Why, test.SelectedUnknown));
        Assert.Empty(test.Evidence);
    }

    /// <summary>
    /// Who selected a red test is told by the entries its step was handed, as the run holds them, and never by the run's
    /// record of affected tests: one damaged since leaves the item that selected the test named as it was. Red where the
    /// proof reads the record.
    /// </summary>
    [Fact]
    public async Task WhoSelectedARedTest_IsToldByWhatItsStepIsHanded_WhateverTheRecordOnDiskSays()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));
        var ask = GateAsk(kit, items, context, Named(RateTest));
        File.WriteAllText(kit.Layout.AffectedTestsFile, "{");
        _ = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAffectedTests(kit.Layout, ask.Items));

        var proof = (await kit.Harness.RedProof.ProveAsync(ask, Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal([(ItemSteps.Two, $"work item 'two' ({ItemSteps.Two})", (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Item, reach.Name, reach.Came)));
        Assert.Equal((true, false), (test.CombinedOnly, test.SelectedUnknown));
    }

    /// <summary>
    /// A view whose copy's making a place the walk cannot see past stopped part way ends the proof refused (13), the place
    /// kept as the cause - the harness unable to prove, never a candidate that could not be told while the step goes on.
    /// </summary>
    [Fact]
    public async Task AViewWhoseCopysMakingAnUntoldPlaceStops_EndsTheProofRefused_NeverAnUntoldCandidate()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)));
        var copy = kit.Layout.RerunCopy(null);
        var untold = new UntoldPathException(copy, Path.GetDirectoryName(copy)!, "this user may not look into");
        var worktrees = NSubstitute.Substitute.For<Core.Worktrees.IWorktreeService>();
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.FindCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<CancellationToken>()),
            Task.FromResult<Core.Git.GitWorktree?>(null));
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.CreateCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<CancellationToken>()),
            Task.FromResult(Core.Worktrees.WorktreeOutcome.Failed(KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped part way"))));
        var copies = new RerunTree(worktrees, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform, kit.Harness.Output, kit.Harness.OwnTakeOut);
        var proof = new RedProof(kit.Harness.ItemChanges, copies, kit.Harness.GitClient, kit.Harness.OrchestrationStore, kit.Harness.FileSystem);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => proof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("The copy red tests are run again in could not be made of commit ", refused.Message, StringComparison.Ordinal);
        Assert.Same(untold, refused.InnerException);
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
        Assert.Equal([((string?)null, string.Empty), (ItemSteps.Two, string.Empty), (Three, string.Empty), (Three, string.Empty)], proof.Views.Select(view => (view.Without, string.Join(", ", view.Also))));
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
        Assert.Contains(Core.Configuration.AnchorSettings.DefaultPendingAnchorsPath, proof.Views[1].TakenOut);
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
        Assert.Equal([(kit.Layout.RerunCopy(null), true, false), (kit.Layout.RerunCopy(null), true, false)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>
    /// At the gate, a leg red at its build - its one red test, itself - that one item ran units of and passed in its own run,
    /// beside another item whose choice of the leg's units no listing ties it to - names it gives every leg, which no listing
    /// of a leg whose build broke says the units of - is red only in the combined code only where that other item kept runs
    /// of the leg that each came out passed: by the one rule of a test's own outcome in a run, the leg itself comes out as its
    /// run came out, whatever the run's reports name, for none names a test by the leg's name - never "not known" for want of
    /// a report naming it.
    /// </summary>
    /// <param name="kept">
    /// What the other item kept of the leg: <c>passed</c>, a run that passed whose reports name every test it ran, none by the
    /// leg's name; <c>unreported</c>, a run that passed keeping no reports; <c>twoPassed</c>, runs of two units that each
    /// passed; <c>mixed</c>, a run that passed and a later one of another unit that was red - every run, never the first;
    /// <c>none</c>, no run.
    /// </param>
    [Theory]
    [InlineData("passed")]
    [InlineData("unreported")]
    [InlineData("twoPassed")]
    [InlineData("mixed")]
    [InlineData("none")]
    public async Task AGateLegRedAtItsBuild_BesideAChoiceNoListingTiesItTo_IsRedOnlyInTheCombinedCodeOnlyWhereThatChoicesRunsOfTheLegPassed(string kept)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var two = await items.AgentAsync(ItemSteps.Two, "a2");
        OrchestrationKit.Write(two, Rate, "broken\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        FlowAffectedRan ThreeRan(string unit, string came, long order) => new(Leg, unit, came, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = order };
        Record(
            kit,
            Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)),
            new FlowAffectedTests(Three, [], $"{Three}.verify", DateTimeOffset.UtcNow)
            {
                Item = Three,
                Name = "three",
                Named = [new AffectedNamed("Plan.Tests", AffectedNamers.Plan)],
                Ran = kept switch
                {
                    "none" => [],
                    "passed" or "unreported" => [ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 1)],
                    "twoPassed" => [ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 1), ThreeRan("Shop.ThirdTests", AgainOutcomes.Passed, 2)],
                    _ => [ThreeRan("Shop.OtherTests", AgainOutcomes.Passed, 1), ThreeRan("Shop.ThirdTests", AgainOutcomes.Red, 2)],
                },
                Reported = kept switch
                {
                    "passed" or "mixed" => [ReportsSaid(["Shop.OtherTests.Holds"])],
                    "twoPassed" => [ReportsSaid(["Shop.OtherTests.Holds"]), ReportsSaid(["Shop.ThirdTests.Holds"]) with { Order = 2 }],
                    _ => [],
                },
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, new LegEntry { Leg = Leg, Verdict = LegVerdict.Failed, TailPhase = "build" }), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        const string Beside = $"no listing of the leg says which of its units the names given every leg are, so whether work item 'three' ({Three})'s choice of the leg's units selected it too is not known, ";
        var passed = kept is "passed" or "unreported" or "twoPassed";

        Assert.Equal((Leg, (string?)ItemSteps.Two), (test.Test, test.Owner));
        Assert.Equal([(RedProof.UnitsSource, (string?)AgainOutcomes.Passed)], test.Evidence.Select(reach => (reach.Source, reach.Came)));
        Assert.Equal((passed, true), (test.CombinedOnly, test.SelectedUnknown));
        Assert.EndsWith(Beside + (passed ? "but it passed in every run of the leg they kept that ran it" : "nor how it came out there"), test.Why, StringComparison.Ordinal);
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
                Reported = [ReportsSaid([RateTest]) with { Order = 2 }],
            });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var reach = Assert.Single(Assert.Single(Assert.Single(proof.Legs).Tests).Evidence);
        Assert.Equal((ItemSteps.Two, (string?)AgainOutcomes.Passed, (string?)null, (string?)$"{ItemSteps.Two}.reverify"), (reach.Item, reach.Came, reach.Verdict, reach.By));
    }

    /// <summary>
    /// At the gate, a red test whose unit passed in its item's own run is judged by how the test itself came out there, as
    /// that run's reports said it: passed where they said it ran, skipped where they said it did not run, and not known -
    /// saying why - where its run kept no outcome of each test, its reports may not name every test it ran, or they named
    /// every one and not it. Never passed from its unit's pass.
    /// </summary>
    /// <param name="reports">
    /// What the reports of the item's run of the unit said: <c>ran</c>, the test beside another; <c>skipped</c>, the test
    /// skipped; <c>none</c>, nothing kept; <c>noReport</c>, its tests writing no report the harness reads; <c>other</c>,
    /// only another, every test it ran.
    /// </param>
    /// <param name="came">How the test came out in the item's own run, as the gate tells it.</param>
    /// <param name="why">Why that is not known, where it is not.</param>
    [Theory]
    [InlineData("ran", AgainOutcomes.Passed, null)]
    [InlineData("skipped", AgainOutcomes.Skipped, null)]
    [InlineData("none", FlowProofOutcomes.Unknown, FlowAffectedResults.NoneKept)]
    [InlineData("noReport", FlowProofOutcomes.Unknown, LegReported.NoReport)]
    [InlineData("other", FlowProofOutcomes.Unknown, FlowAffectedResults.Unnamed)]
    public async Task AGateRedTestWhoseUnitPassedInItsItemsOwnRun_IsJudgedByHowTheTestItselfCameOutThere(string reports, string came, string? why)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        IReadOnlyList<FlowAffectedReported> reported = reports switch
        {
            "ran" => [ReportsSaid([RateTest, "Shop.PriceTests.Holds"])],
            "skipped" => [ReportsSaid([RateTest, "Shop.PriceTests.Holds"], skipped: [RateTest])],
            "noReport" => [ReportsSaid([], LegReported.NoReport)],
            "other" => [ReportsSaid(["Shop.PriceTests.Holds"])],
            _ => [],
        };

        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Passed, ItemSteps.Two)) with { Reported = reported });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var reach = Assert.Single(Assert.Single(Assert.Single(proof.Legs).Tests).Evidence);
        Assert.Equal((ItemSteps.Two, (string?)came, (string?)why, (string?)$"{ItemSteps.Two}.verify"), (reach.Item, reach.Came, reach.Why, reach.By));

        // The step's output says it of the item, as selectedBy's came and why.
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(output, proof, "proof.json", OrchestrationKit.Spelt);

        var by = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(output["red"]![0]!["tests"]![0]!["selectedBy"])));
        Assert.Equal(((string?)came, why), (by["came"]?.GetValue<string>(), by["why"]?.GetValue<string>()));
    }

    /// <summary>
    /// At the gate, a red test whose unit came out red in its item's own run by another test of it - which that run named
    /// red, its reports read whole, so naming every test red in it - is judged by how the test itself came out there, as
    /// that run's reports said it, as where its unit passed: passed where they said it ran, so red only in the combined code
    /// where that item is its one selector; skipped where they said it did not run; not known - saying why - where its run
    /// kept no outcome of each test, its reports may not name every test it ran, or they named every one and not it; and red,
    /// with its verdict, only where its run named it so. Never red from its unit's red.
    /// </summary>
    /// <param name="reports">
    /// What the reports of the item's run of the unit said: <c>ran</c>, the test beside the red one; <c>skipped</c>, the
    /// test skipped; <c>none</c>, nothing kept; <c>noReport</c>, its tests writing no report the harness reads; <c>other</c>,
    /// only the red one, every test it ran; <c>named</c>, the test beside the red one, the run naming both red.
    /// </param>
    /// <param name="came">How the test came out in the item's own run, as the gate tells it.</param>
    /// <param name="verdict">What the item's proof made of it, where its run named it red.</param>
    /// <param name="why">Why how it came out is not known, where it is not.</param>
    [Theory]
    [InlineData("ran", AgainOutcomes.Passed, null, null)]
    [InlineData("skipped", AgainOutcomes.Skipped, null, null)]
    [InlineData("none", FlowProofOutcomes.Unknown, null, FlowAffectedResults.NoneKept)]
    [InlineData("noReport", FlowProofOutcomes.Unknown, null, LegReported.NoReport)]
    [InlineData("other", FlowProofOutcomes.Unknown, null, FlowAffectedResults.Unnamed)]
    [InlineData("named", AgainOutcomes.Red, FlowProofVerdicts.Own, null)]
    public async Task AGateRedTestWhoseUnitWasRedInItsItemsOwnRunByAnotherTest_IsJudgedByHowTheTestItselfCameOutThere(string reports, string came, string? verdict, string? why)
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, Rate, "broken\n");
        const string Other = "Shop.RateTests.Rounds";
        IReadOnlyList<FlowAffectedReported> reported = reports switch
        {
            "ran" or "named" => [ReportsSaid([Other, RateTest])],
            "skipped" => [ReportsSaid([Other, RateTest], skipped: [RateTest])],
            "noReport" => [ReportsSaid([Other], LegReported.NoReport)],
            "other" => [ReportsSaid([Other])],
            _ => [],
        };
        (string Test, string? Verdict)[] red = reports == "named" ? [(Other, FlowProofVerdicts.Before), (RateTest, FlowProofVerdicts.Own)] : [(Other, FlowProofVerdicts.Before)];

        Record(kit, Entry(ItemSteps.Two, "two", OwnRun(AgainOutcomes.Red, ItemSteps.Two, red)) with { Reported = reported });

        var proof = (await kit.Harness.RedProof.ProveAsync(GateAsk(kit, items, context, Named(RateTest)), Runs([], Breaks), Token))!;

        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        var reach = Assert.Single(test.Evidence);

        Assert.Equal((ItemSteps.Two, (string?)came, verdict, why, (string?)$"{ItemSteps.Two}.verify"), (reach.Item, reach.Came, reach.Verdict, reach.Why, reach.By));
        Assert.Equal(reports == "ran", test.CombinedOnly);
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
    /// A test red by its time limit alone counts only once it was red with less beside it: passed with the red tests alone, or
    /// with none but those that were red by theirs twice, it is no finding, at an item's step and at the gate; red there too it is
    /// judged as any other, and one that was red otherwise is never excused so.
    /// </summary>
    [Fact]
    public void ATestRedByItsTimeLimit_CountsOnlyOnceItWasRedWithLessBesideIt()
    {
        static string Of(string again, string? quiet, bool timedOut, bool ofItem) => RedProof.VerdictOf(
            new FlowProofRuns(AgainOutcomes.Red, again, AgainOutcomes.Red, AgainOutcomes.Red) { Quiet = quiet }, untold: null, ofItem, timedOut).Verdict;

        foreach (var ofItem in new[] { true, false })
        {
            Assert.Equal(FlowProofVerdicts.Load, Of(AgainOutcomes.Passed, null, timedOut: true, ofItem));
            Assert.Equal(FlowProofVerdicts.Load, Of(AgainOutcomes.Red, AgainOutcomes.Passed, timedOut: true, ofItem));
            Assert.Equal(ofItem ? FlowProofVerdicts.Before : FlowProofVerdicts.Red, Of(AgainOutcomes.Red, AgainOutcomes.Red, timedOut: true, ofItem));
            Assert.Equal(FlowProofVerdicts.Changing, Of(AgainOutcomes.Passed, null, timedOut: false, ofItem));
        }
    }

    /// <summary>
    /// Who mends a work item's reds is handed those alone: a test red without the item's changes too is in no row of the
    /// entry, is not the first problem it starts from and is not among its tests, and is counted once, its item read by the id it
    /// always had. At a step of no work item, and in a proof that did not end, nothing is set aside.
    /// </summary>
    [Fact]
    public void AMendIsHandedTheItemsOwnReds_AndOneCountOfTheOlder()
    {
        static FlowProofTest Test(string name, string verdict) => new(name, null, verdict, null, "why", new FlowProofRuns(AgainOutcomes.Red, null, null, null));

        var line = Assert.Single(LedgerReport.From([new LegEntry
        {
            Leg = Leg,
            Verdict = LegVerdict.Failed,
            Digest = ResultDigest.Of([], [new TestFailure("xunit", "Shop.Old", Message: "old"), new TestFailure("xunit", "Shop.Mine", Message: "mine"), new TestFailure("xunit", "Shop.Older", Message: "older")], []),
        }], 0).Lines);
        var proof = new FlowProof(FlowProof.CurrentSchema, "s", 1, ItemSteps.One, [new FlowProofLeg(Leg, [Test("Shop.Old", FlowProofVerdicts.Before), Test("Shop.Mine", FlowProofVerdicts.Own), Test("Shop.Older", FlowProofVerdicts.Before)], null) { Told = true }]) { Ended = true };

        var digest = RedProof.WithOlder(line, proof).Digest!;
        var root = ResultDigest.Handed(digest, [], text => text, log: null).Digest!;

        Assert.Equal((1, 2, "f2", "Shop.Mine"), (root["failed"]!.GetValue<int>(), root["older"]!.GetValue<int>(), root["first"]!["item"]!.GetValue<string>(), root["first"]!["id"]!.GetValue<string>()));
        Assert.Null(root["items"]);
        Assert.Equal("Shop.Older", digest.Item("f3")!["id"]!.GetValue<string>());

        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };
        RedProof.Tell(output, proof, "proof.json", new FlowInstanceTree(keyed: false));

        Assert.Equal(2, output["red"]![0]!["olderTests"]!.GetValue<int>());
        Assert.Equal("Shop.Mine", Text(Assert.IsType<JsonObject>(Assert.Single(output["red"]![0]!["tests"]!.AsArray())), "test"));

        Assert.Same(line, RedProof.WithOlder(line, proof with { Item = null }));
        Assert.Same(line, RedProof.WithOlder(line, proof with { Ended = false }));
    }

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
            (null, "it is red only with work item 'b''s, work item 'c''s and work item 'd''s changes together: taking out any one of them made it pass, so none is blamed alone"),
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

        var gone = new AffectedLeg(Leg, 1, [], [], Whole: false) { Again = true, AsRan = true, Gone = [RateUnit] };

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
    /// What the names a work item gives every leg chose of a leg's units is told once for each line's choice, however many of
    /// the leg's red tests ask - linear in the names, the units they chose and the tests asking - and by that choice itself:
    /// two lines of one leg each answer by their own, never the first's; a name a line's choice did not find is one of which
    /// it is not known, beside the units the rest chose; and a line that kept no choice says each name is such a one.
    /// </summary>
    [Fact]
    public void TheNamesAnItemGivesEveryLeg_AreToldOnceForEachLinesChoice_Linearly()
    {
        LinearWork.Holds(
            count =>
            {
                var given = new RedProof.NamesGivenEveryLeg(Enumerable.Range(0, count).Select(at => $"N{at}").ToHashSet(StringComparer.Ordinal));
                var chose = Enumerable.Range(0, count).ToDictionary(at => $"N{at}", at => (IReadOnlyList<string>)[$"U{at}"], StringComparer.Ordinal);

                return () =>
                {
                    for (var at = 0; at < count; at++)
                    {
                        var (units, unknown) = given.On(chose);

                        Assert.Equal((count, false), (units.Count, unknown));
                    }
                };
            },
            16,
            "the names given every leg, told for many red tests of one leg");

        var names = new RedProof.NamesGivenEveryLeg(new HashSet<string>(["N", "M"], StringComparer.Ordinal));
        var (firstUnits, firstUnknown) = names.On(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["N"] = ["A"], ["M"] = [] });
        var (secondUnits, secondUnknown) = names.On(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["N"] = ["B"] });
        var (noneUnits, noneUnknown) = names.On(null);

        Assert.Equal(["A"], firstUnits);
        Assert.False(firstUnknown);
        Assert.Equal(["B"], secondUnits);
        Assert.True(secondUnknown);
        Assert.Empty(noneUnits);
        Assert.True(noneUnknown);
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
        Assert.True((before with { Legs = [new FlowProofLeg(Leg, [Test(FlowProofVerdicts.Before), Test(FlowProofVerdicts.Load)], null) { Told = true }] }).HeldOnly(Leg));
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

        RedProof.Tell(output, proof, "proof.json", OrchestrationKit.Spelt);

        Assert.Equal(why, output["red"]![0]!["beyond"]?.GetValue<string>());
    }

    /// <summary>
    /// A test step's output says, under each red entry, each red test with its verdict, owner, why and how the run's red
    /// results say it, and counts each verdict with where the proof is kept - and why the leg's run may have failed beyond
    /// them as the record is read, a leg whose record does not say it was told, an earlier release's, as one that may have;
    /// one whose red was not proved says no test and no proof. Each work item is named by its spelling, whichever way the
    /// run's record of the proof names it: the key of a run this build began, or an earlier release's dotted id.
    /// </summary>
    /// <param name="keyed">Whether the run names its instances by keys.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheStepsOutput_SaysEachRedTestsVerdict_AndCountsThem(bool keyed)
    {
        var ids = new FlowInstanceTree(keyed);
        var item = ids.Named(ItemSteps.One);
        var proof = new FlowProof(
            FlowProof.CurrentSchema,
            ids.Named("rounds#1.items[0].verify"),
            1,
            item,
            [new FlowProofLeg(Leg, [new FlowProofTest(RateTest, RateUnit, FlowProofVerdicts.Own, item, "it passed without its changes, twice", new FlowProofRuns("red", "red", "passed", "passed")) { Evidence = [new FlowProofReach(ids.Named(ItemSteps.Two), FlowAffectedTests.ItemSaid(ids.Said(ids.Named(ItemSteps.Two)), "two"), "changes", [])] }], null)])
        {
            ItemSaid = "work item 'one' (rounds#1.items[0])",
            Ended = true,
        };
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(output, proof, "proof.json", ids);

        var told = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(output["red"]![0]!["tests"])));
        Assert.Equal(["test", "unit", "verdict", "owner", "why", "combinedOnly", "blocks", "failure", "selectedBy", "said"], told.Select(member => member.Key));
        Assert.Equal(
            (RateTest, RateUnit, FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice",
                "work item 'one' (rounds#1.items[0])'s own: it passed without its changes, twice; also selected by work item 'two' (rounds#1.items[1]) (changes)"),
            (Text(told, "test"), Text(told, "unit"), Text(told, "verdict"), Text(told, "owner"), Text(told, "why"), Text(told, "said")));
        Assert.Equal(ItemSteps.Two, Text(Assert.IsType<JsonObject>(Assert.Single(told["selectedBy"]!.AsArray())), "item"));
        Assert.Equal(LegRed.Unsaid, output["red"]![0]!["beyond"]?.GetValue<string>());
        Assert.Equal("""{"own":1,"before":0,"changing":0,"load":0,"untold":0,"red":0,"record":"proof.json"}""", output["proof"]!.ToJsonString());

        var unproved = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(unproved, proof: null, record: null, ids);

        Assert.Equal("""{"red":[{"leg":"local","beyond":null,"olderTests":0,"tests":[]}],"older":[],"onlyOlder":false,"proof":null}""", unproved.ToJsonString());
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

    /// <summary>Has git ignore every <c>.local</c> file of the repository, committed.</summary>
    private static async Task IgnoreAsync(OrchestrationKit kit)
    {
        File.AppendAllText(Path.Combine(kit.Main, ".gitignore"), "\n*.local\n");
        await kit.Harness.CommitAllAsync(kit.Main, "ignore local files", Token);
    }

    /// <summary>The directory of <paramref name="item"/>'s verify step in agent <paramref name="agent"/>.</summary>
    private static string Directory(OrchestrationKit kit, string item = ItemSteps.One, string agent = "a1") => kit.Layout.InstanceDirectory($"{item}.verify", agent);

    /// <summary>
    /// <paramref name="item"/>'s verify step - the first item's by default - in <paramref name="tree"/>, agent
    /// <paramref name="agent"/>'s, whose one leg's line is <paramref name="line"/>.
    /// </summary>
    private static RedProofAsk Ask(OrchestrationKit kit, ItemSteps items, HarnessContext context, string tree, LegEntry line, string item = ItemSteps.One, string agent = "a1")
        => new(items.Place(), context, $"{item}.verify", 1, agent, item == ItemSteps.One ? "one" : "two", tree, Directory(kit, item, agent), LedgerReport.From([line], 0).Lines) { Held = items.Held };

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
        => kit.Harness.OrchestrationStore.WriteAffectedTests(kit.Layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, OrchestrationKit.Orchestrator, DateTimeOffset.UtcNow, entries), FlowInstanceTree.Of(null));

    /// <summary>
    /// <paramref name="item"/>'s entry, having chosen the rate test's unit on the leg for its changes, with how its own test
    /// steps found it - each of their runs of a unit, its reports naming the rate test as one that ran.
    /// </summary>
    private static FlowAffectedTests Entry(string item, string name, params FlowAffectedRan[] ran)
        => new(item, [], $"{item}.verify", DateTimeOffset.UtcNow)
        {
            Item = item,
            Name = name,
            Legs = [new AffectedLeg(Leg, 1, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false)],
            Ran = ran,
            Reported = [.. ran.Where(one => !one.Filtered).DistinctBy(one => (one.Leg, one.Order)).Select(one => new FlowAffectedReported(one.Leg, new LegReported([RateTest])) { Order = one.Order })],
        };

    /// <summary>
    /// What the reports of a run of the leg kept in place 1 said, as its line keeps it: each of <paramref name="tests"/>, why
    /// they may not be every one - <paramref name="unknown"/> - and those of them <paramref name="skipped"/> says did not run.
    /// </summary>
    private static FlowAffectedReported ReportsSaid(IReadOnlyList<string> tests, string? unknown = null, IReadOnlyList<string>? skipped = null)
        => new(Leg, new LegReported(tests, unknown, skipped)) { Order = 1 };

    /// <summary>How item three's verify came out on <paramref name="leg"/> run under a filter as a person wrote it, given its runner as written: <paramref name="came"/>.</summary>
    private static FlowAffectedRan UnderFilter(string came, string leg = Leg)
        => new(leg, null, came, [], $"{Three}.verify", DateTimeOffset.UtcNow) { Order = 1, Filtered = true };

    /// <summary>How <paramref name="item"/>'s verify found the rate test's unit: <paramref name="came"/>, with each of <paramref name="red"/> red.</summary>
    private static FlowAffectedRan OwnRun(string came, string item, params (string Test, string? Verdict)[] red)
        => new(Leg, RateUnit, came, [.. red.Select(test => new FlowAffectedRanTest(test.Test, test.Verdict))], $"{item}.verify", DateTimeOffset.UtcNow) { Order = 1 };

    /// <summary>The gate's ask - a step of no work item in the main tree - whose one leg's line is <paramref name="line"/>.</summary>
    private static RedProofAsk GateAsk(OrchestrationKit kit, ItemSteps items, HarnessContext context, LegEntry line)
        => new(items.Place(), context, Gate, 1, null, null, kit.Main, kit.Layout.InstanceDirectory(Gate, null), LedgerReport.From([line], 0).Lines) { Held = items.Held };
}
