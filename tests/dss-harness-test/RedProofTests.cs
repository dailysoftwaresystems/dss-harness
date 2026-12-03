using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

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
    /// A leg red at its build - its run named no test and read no report - is proved as one test, its build: not built again
    /// in its tree, built once in the copy without the item's changes, and its own where it builds there.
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
        Assert.Equal((Leg, (string?)null, FlowProofVerdicts.Own, ItemSteps.One), (test.Test, test.Unit, test.Verdict, test.Owner));
        Assert.Equal(new FlowProofRuns(AgainOutcomes.Red, FlowProofOutcomes.NotRun, AgainOutcomes.Passed, AgainOutcomes.Passed), test.Runs);
        Assert.Equal([(kit.Layout.RerunCopy("a1"), true, false)], asked.Select(run => (run.Tree, run.Build, run.SkipBuild)));
    }

    /// <summary>A step of no work item is proved here of nothing, and whatever an earlier attempt kept in its directory is taken away.</summary>
    [Fact]
    public async Task AStepOfNoItem_IsNotProvedHere_AndAnEarlierAttemptsProofGoes()
    {
        using var temp = new TempDirectory();
        var (kit, items, context) = await ReadyAsync(temp);
        var directory = kit.Layout.InstanceDirectory("rounds#1.gate", null);
        OrchestrationKit.Write(directory, OrchestratorLayout.ProofFileName, "{}");
        OrchestrationKit.Write(Path.Combine(directory, OrchestratorLayout.ProofDirectoryName, "1"), "ledger.json", "{}");
        var ask = Ask(kit, items, context, kit.Main, Named(RateTest)) with { Instance = "rounds#1.gate", Agent = null, Directory = directory };

        Assert.Null(await kit.Harness.RedProof.ProveAsync(ask, Runs([], Breaks), Token));
        Assert.False(File.Exists(Path.Combine(directory, OrchestratorLayout.ProofFileName)));
        Assert.False(System.IO.Directory.Exists(Path.Combine(directory, OrchestratorLayout.ProofDirectoryName)));
    }

    /// <summary>
    /// The one table: passed again in its tree, changing; anything but red there, untold; a view that could not be made,
    /// untold; passed twice without the changes, own; red twice, before; once each, changing; anything else there, untold.
    /// </summary>
    [Theory]
    [InlineData("passed", null, null, null, "changing", "it passed when run again in the same tree")]
    [InlineData("skipped", null, null, null, "untold", "run again in the same tree it was skipped: every report that names it says it did not run")]
    [InlineData("stopped", null, null, null, "untold", "run again in the same tree it was stopped: its leg's run ended otherwise than by its tests")]
    [InlineData("red", "a path could not be taken out", null, null, "untold", "a path could not be taken out")]
    [InlineData("red", null, "passed", "passed", "own", "it passed without its changes, twice")]
    [InlineData("notRun", null, "passed", "passed", "own", "it passed without its changes, twice")]
    [InlineData("red", null, "red", "red", "before", "it was red without them, twice")]
    [InlineData("red", null, "passed", "red", "changing", "without the item's own changes it passed once and was red once")]
    [InlineData("red", null, "red", "passed", "changing", "without the item's own changes it passed once and was red once")]
    [InlineData("red", null, "unbuilt", null, "untold", "without the item's own changes it was not built: its leg's build failed")]
    [InlineData("red", null, "absent", null, "untold", "without the item's own changes it was absent: no unit of its leg's listing holds it")]
    [InlineData("red", null, "passed", "skipped", "untold", "without the item's own changes it was skipped: every report that names it says it did not run")]
    [InlineData("red", null, "red", "unreported", "untold", "without the item's own changes it was unreported: no report read whole names it")]
    public void EachRedTest_IsJudgedByTheOneTable(string again, string? untold, string? without, string? withoutAgain, string verdict, string why)
        => Assert.Equal((verdict, why), RedProof.VerdictOf(new FlowProofRuns(AgainOutcomes.Red, again, without, withoutAgain), untold));

    /// <summary>
    /// An owner among the other items is the one that is needed, where exactly one is and all taken out for it is known to
    /// be its own; none where none is, where it may not be named, or where two are - red only with their changes together.
    /// </summary>
    [Fact]
    public void AnotherItemIsNamed_OnlyWhereItAloneIsNeeded_AndKnown()
    {
        static FlowProofCandidate Candidate(string item, string verdict, bool known = true) => new(item, $"work item '{item}'", verdict, "why", known, null, null);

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
    /// How a red test came out of a run's line: stopped with no line or a verdict that proves nothing; a leg's build passed
    /// where it built and red where it did not; a leg's tests by its verdict, not built where its build failed; a named test
    /// as the run again said it, not built where its leg's build failed.
    /// </summary>
    [Fact]
    public void HowARedTestCameOut_IsReadFromItsLegsLine()
    {
        static LedgerLine Line(LegVerdict verdict, IReadOnlyList<LegAgainTest>? again = null, LegRed? red = null)
            => Assert.Single(LedgerReport.From([new LegEntry { Leg = Leg, Verdict = verdict, Again = again, Red = red }], 0).Lines);

        Assert.Equal(FlowProofOutcomes.Stopped, RedProof.Came(null, RateTest, whole: false, build: false));
        Assert.Equal(FlowProofOutcomes.Stopped, RedProof.Came(Line(LegVerdict.Unwitnessed), RateTest, whole: false, build: false));
        Assert.Equal(AgainOutcomes.Red, RedProof.Came(Line(LegVerdict.Failed), Leg, whole: true, build: true));
        Assert.Equal(AgainOutcomes.Passed, RedProof.Came(Line(LegVerdict.Failed, red: new LegRed([])), Leg, whole: true, build: true));
        Assert.Equal(FlowProofOutcomes.Unbuilt, RedProof.Came(Line(LegVerdict.Failed), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Red, RedProof.Came(Line(LegVerdict.Failed, again: []), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Passed, RedProof.Came(Line(LegVerdict.Passed, again: []), Leg, whole: true, build: false));
        Assert.Equal(AgainOutcomes.Absent, RedProof.Came(Line(LegVerdict.Passed, again: [new LegAgainTest(RateTest, null, AgainOutcomes.Absent)]), RateTest, whole: false, build: false));
        Assert.Equal(AgainOutcomes.Unreported, RedProof.Came(Line(LegVerdict.Passed, again: [new LegAgainTest("Other", null, AgainOutcomes.Passed)]), RateTest, whole: false, build: false));
        Assert.Equal(FlowProofOutcomes.Unbuilt, RedProof.Came(Line(LegVerdict.Failed), RateTest, whole: false, build: false));
    }

    /// <summary>
    /// A leg is held only where its proof ended and every red test of it is before: one test of another verdict beside them,
    /// a proof cut off, and a leg the proof does not hold each fail as a red leg does.
    /// </summary>
    [Fact]
    public void ALegIsHeld_OnlyWhereEveryRedTestIsBefore_InAProofThatEnded()
    {
        static FlowProofTest Test(string verdict) => new("t", null, verdict, null, "why", new FlowProofRuns(AgainOutcomes.Red, null, null, null));

        var before = new FlowProof(FlowProof.CurrentSchema, "s", 1, "i", [new FlowProofLeg(Leg, [Test(FlowProofVerdicts.Before), Test(FlowProofVerdicts.Before)], null)]) { Ended = true };

        Assert.True(before.HeldOnly(Leg));
        Assert.False(before.HeldOnly("other"));
        Assert.False((before with { Ended = false }).HeldOnly(Leg));
        Assert.False((before with { Legs = [new FlowProofLeg(Leg, [Test(FlowProofVerdicts.Before), Test(FlowProofVerdicts.Own)], null)] }).HeldOnly(Leg));
        Assert.False((before with { Legs = [new FlowProofLeg(Leg, [], null)] }).HeldOnly(Leg));
    }

    /// <summary>
    /// A test step's output says, under each red entry, each red test with its verdict, owner, why and how the run's red
    /// results say it, and counts each verdict with where the proof is kept; one whose red was not proved says no test and
    /// no proof.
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
        Assert.Equal(["test", "unit", "verdict", "owner", "why", "said"], told.Select(member => member.Key));
        Assert.Equal(
            (RateTest, RateUnit, FlowProofVerdicts.Own, ItemSteps.One, "it passed without its changes, twice", "work item 'one' (rounds#1.items[0])'s own: it passed without its changes, twice"),
            (Text(told, "test"), Text(told, "unit"), Text(told, "verdict"), Text(told, "owner"), Text(told, "why"), Text(told, "said")));
        Assert.Equal("""{"own":1,"before":0,"changing":0,"untold":0,"record":"proof.json"}""", output["proof"]!.ToJsonString());

        var unproved = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = Leg }) };

        RedProof.Tell(unproved, proof: null, record: null);

        Assert.Equal("""{"red":[{"leg":"local","tests":[]}],"proof":null}""", unproved.ToJsonString());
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
        => kit.Harness.OrchestrationStore.WriteAffectedTests(
            kit.Layout,
            new FlowAffectedTestsFile(
                FlowAffectedTestsFile.CurrentSchema,
                OrchestrationKit.Orchestrator,
                DateTimeOffset.UtcNow,
                [
                    .. selectors.Select(selector => new FlowAffectedTests(selector.Item, [], $"{selector.Item}.verify", DateTimeOffset.UtcNow)
                    {
                        Item = selector.Item,
                        Name = selector.Name,
                        Legs = [new AffectedLeg(Leg, 1, [new AffectedUnit(RateUnit, AffectedSources.Changes, [], [], [])], [], Whole: false, [])],
                    }),
                ]));
}
