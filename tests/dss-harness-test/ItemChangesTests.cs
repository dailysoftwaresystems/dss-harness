using System.Text.Json;
using DssHarness.Core.Application;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What a work item changed itself, over a real repository with two items whose agents fold into it: exactly its own
/// work and never what its agent was handed, the same before and after a fold, a refresh, a rebase, a pause and a crash -
/// with each thing that cannot be told a doubt, and each change that may be another's nobody's to blame.
/// </summary>
public sealed class ItemChangesTests : AsTheEngineRuns
{
    private const string Planned = "changed Planner.Plan | src/Planner.cs";

    private const string Ranked = "changed Planner.Rank | src/Planner.cs";

    private const string Priced = "changed Pricer.Price | src/Pricer.cs";

    /// <summary>One edit of <c>Planner.Plan</c>, and <see cref="LastOfPlan"/> another, with lines between that neither changes.</summary>
    private static readonly (string From, string To) FirstOfPlan = ("var first = 1;", "var first = 10;");

    private static readonly (string From, string To) LastOfPlan = ("var fifth = 5;", "var fifth = 50;");

    /// <summary>The one edit of <c>Planner.Rank</c>, and of <c>Pricer.Price</c>.</summary>
    private static readonly (string From, string To) Answer = ("return 1;", "return 2;");

    /// <summary>The whole of <c>Planner.Rank</c>.</summary>
    private const string Rank = """
            public static int Rank()
            {
                return 1;
            }

        """;

    /// <summary>The anchor row an agent files (<see cref="FileRow"/>).</summary>
    private const string Row = "D-TEST-ITEM-ROW";

    private static readonly string Planner = Path.Combine("src", "Planner.cs");

    private static readonly string Pricer = Path.Combine("src", "Pricer.cs");

    private static readonly string Shop = Path.Combine("src", "Shop.cs");

    private static readonly string Shapes = Path.Combine("src", "Shapes.cs");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A seed: an item whose agent is made with what another item folded and nobody committed - a file it changed, and one
    /// it added - owns none of it, and then what it changes alone, folded or not.
    /// </summary>
    [Fact]
    public async Task AnItemSeededWithAnothersUncommittedFold_OwnsWhatItChangedAlone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        string[] others = ["added Added | src/Added.cs", Priced, "added whole | src/Added.cs"];
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(theirs, Pricer, Answer);
        OrchestrationKit.Write(theirs, Path.Combine("src", "Added.cs"), "public static class Added\n{\n}\n");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");

        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        Assert.Equal(OrchestrationKit.Read(kit.Main, Pricer), OrchestrationKit.Read(mine, Pricer));
        Assert.True(File.Exists(Path.Combine(mine, "src", "Added.cs")));
        await EachOwnsAsync(items, [], others);

        Edit(mine, Planner, Answer);
        await EachOwnsAsync(items, [Ranked], others);

        // Its fold weighs nothing it was handed as its own, so nothing of that is recorded, or doubted.
        var planned = (await kit.Harness.AgentService.FoldAsync(Request(kit, "a1", apply: false), Token)).Facts!.Planned!;
        Assert.Equal(["src/Planner.cs"], planned.Own!.Select(path => path.Path));

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Ranked], others);
    }

    /// <summary>
    /// A refresh: an item whose agent is handed another item's committed fold owns none of it, before its own fold and
    /// after, and nothing is recorded of a refresh that takes nothing of its own.
    /// </summary>
    [Fact]
    public async Task AnItemHandedAnothersCommittedFold_OwnsWhatItChangedAlone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "the other item's work", Token);

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(OrchestrationKit.Read(kit.Main, Pricer), OrchestrationKit.Read(mine, Pricer));
        Assert.Empty(items.Ledger.Moves);
        await EachOwnsAsync(items, [Ranked], [Priced]);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Ranked], [Priced]);
    }

    /// <summary>
    /// A rebase past the item's own fold: what it folded and committed is in its agent's new base, so its worktree holds
    /// nothing otherwise, and it is the item's still - and what the item changes after adds to it.
    /// </summary>
    [Fact]
    public async Task AnItemWhoseAgentWasRebasedPastItsOwnFold_StillOwnsIt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "both items' work", Token);

        await items.RebaseAsync($"{ItemSteps.One}.rebase", "a1");

        Assert.Equal((await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim(), kit.Record("a1").Base);
        Assert.Empty(items.Ledger.Moves);
        await EachOwnsAsync(items, [Ranked], [Priced]);

        Edit(mine, Planner, FirstOfPlan);
        await EachOwnsAsync(items, [Planned, Ranked], [Priced]);
    }

    /// <summary>
    /// A rebase of work not folded yet: what the item changed is the same before it, after it and after its fold, told by
    /// what the agent still holds - and nothing is recorded of a rebase that takes nothing of its own in.
    /// </summary>
    [Fact]
    public async Task ARebaseOfWorkNotFoldedYet_ChangesNothingOfWhatIsTold()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "the other item's work", Token);

        await items.RebaseAsync($"{ItemSteps.One}.rebase", "a1");

        Assert.Empty(items.Ledger.Moves);
        await EachOwnsAsync(items, [Ranked], [Priced]);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Ranked], [Priced]);
    }

    /// <summary>Two items in one file: each owns the declaration it changed, before either folds and after each does - the second over the first's fold, merged.</summary>
    [Fact]
    public async Task TwoItemsInOneFile_EachOwnWhatEachChanged()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, FirstOfPlan);
        Edit(theirs, Planner, Answer);
        await EachOwnsAsync(items, [Planned], [Ranked]);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Planned], [Ranked]);

        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2", Merging("src/Planner.cs"));
        await EachOwnsAsync(items, [Planned], [Ranked]);

        var main = OrchestrationKit.Read(kit.Main, Planner);
        Assert.Contains(FirstOfPlan.To, main, StringComparison.Ordinal);
        Assert.Contains(Answer.To, main, StringComparison.Ordinal);
        await EachIsKnownAsync(items);
    }

    /// <summary>Two items in one declaration: each owns its own edit of it, which nobody takes for the other's, before either folds and after each does.</summary>
    [Fact]
    public async Task TwoItemsInOneDeclaration_EachOwnTheirOwnEdit()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, FirstOfPlan);
        Edit(theirs, Planner, LastOfPlan);
        await EachOwnsAsync(items, [Planned], [Planned]);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Planned], [Planned]);

        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2", Merging("src/Planner.cs"));
        await EachOwnsAsync(items, [Planned], [Planned]);
        await EachIsKnownAsync(items);
    }

    /// <summary>
    /// A merge: an item whose agent is handed another item's change of a file it changed too, merged with its own, owns
    /// its own side of it alone - told from the main tree's side, which the merge took in - before its fold and after.
    /// </summary>
    [Fact]
    public async Task AnItemHandedAnothersChangeMerged_OwnsItsOwnSideAlone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, FirstOfPlan);
        Edit(theirs, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "the other item's work", Token);

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1", "src/Planner.cs");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Contains(Answer.To, OrchestrationKit.Read(mine, Planner), StringComparison.Ordinal);
        Assert.Contains(FirstOfPlan.To, OrchestrationKit.Read(mine, Planner), StringComparison.Ordinal);
        await EachOwnsAsync(items, [Planned], [Ranked]);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Planned], [Ranked]);

        // What the refresh took in is recorded as nobody's known change, and what was left of it as the item's own.
        Assert.Equal(
            [("Planner.Plan", "m1", false), ("Planner.Plan", "f2", true)],
            (await items.ChangesAsync(ItemSteps.One)).Declarations.Select(node => (node.Name, node.Fold, node.OwnerKnown)));
        await EachIsKnownAsync(items, ItemSteps.Two);
    }

    /// <summary>
    /// A removal, of a run with a graph: what an item's change changed was before it is told with the change, by this build
    /// of the graph - asked of its unfolded work, and kept with its fold for good - so when no tree holds what it took out
    /// any more, the graph still follows it to what reached it: its caller, and the test that calls what it overrode on a value
    /// of its type, which what it overrode answers now - never one that calls that on another value. Red where a fold kept
    /// what it changed and not what was before it. The tree holds the project that compiles its C#, built by the build tool's double (<see cref="MsbuildDouble"/>): what a file no project
    /// compiles calls, no compiler says.
    /// </summary>
    [Fact]
    public async Task WhatAnItemTookOut_IsFollowedPastItsFold_ByWhatItsFoldKeptOfWhatWasBefore()
    {
        using var temp = new TempDirectory();
        using var msbuild = new MsbuildDouble();
        var (kit, items) = await ReadyAsync(temp, inner => new CheckStepRunnerTests.BuildToolDoubled(inner, msbuild));
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Shop.csproj"), CodebaseGraphTree.RepositoryBuild.Text);
        File.AppendAllText(Path.Combine(kit.Main, ".gitignore"), "bin/\nobj/\n");
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "ShapeTests.cs"), """
            public class ShapeTests
            {
                [Fact]
                public void MeasuresASquare()
                {
                    Shape shape = new Square();
                    shape.Size();
                }

                [Fact]
                public void MeasuresAShape()
                {
                    Shape shape = new Shape();
                    shape.Size();
                }
            }

            """);
        await kit.Harness.CommitAllAsync(kit.Main, "what measures the shapes", Token);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        string[] mineSaid = ["changed Shop.Open | src/Shop.cs", "removed Planner.Rank | src/Planner.cs", "removed Square.Size | src/Shapes.cs"];
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, (Rank, string.Empty));
        Edit(mine, Shop, ("Planner.Rank() + ", string.Empty));
        Edit(mine, Shapes, ("    public override int Size() => 2;\n", string.Empty));
        await EachOwnsAsync(items, mineSaid, []);

        var unfolded = await items.ChangesAsync(ItemSteps.One, reach: true);

        Assert.Empty((await items.ChangesAsync(ItemSteps.One)).Before);
        var asked = Assert.Single(unfolded.Before);
        Assert.Equal(((string?)null, (string?)null), (asked.Fold, asked.Unheld));
        Assert.NotNull(asked.Before);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await kit.Harness.CommitAllAsync(kit.Main, "the item's work", Token);
        await items.RebaseAsync($"{ItemSteps.One}.rebase", "a1");
        var folded = await items.ChangesAsync(ItemSteps.One);

        await EachOwnsAsync(items, mineSaid, []);
        var kept = Assert.Single(folded.Before, before => before.Fold == "f1");
        Assert.Null(kept.Unheld);
        Assert.NotNull(kept.Before);
        Assert.Equal(CodeGraphLinker.Revision, kept.Before.Revision);
        Assert.Equal(GraphBefore.ThisBuild, kept.Before.Extractors);

        // The tree holds neither now: what reached them is the record's alone to say.
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        var view = new CodebaseGraphQueries((await kit.Harness.CodebaseGraph.CheckAsync(BaseSync(kit), [], Token)).Read);
        List<GraphAffecting> changes = [.. kept.Before.Changes.Select(was => was.Change)];
        var (rank, size) = (Taken("Planner.Rank"), Taken("Square.Size"));
        var affected = CodebaseAffected.Of(view, changes, [kept.Before]);

        Assert.Null(view.KindOfNode(rank.Id!));
        Assert.Null(view.KindOfNode(size.Id!));
        Assert.Contains("Shop.Open", affected.ReachedBy(rank).Select(step => step.Name));
        Assert.Equal(["ShapeTests.MeasuresASquare"], affected.Tests.Where(test => affected.ChangesOf(test).Contains(size)).Select(test => test.Qualified));
        Assert.DoesNotContain(affected.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.Unheld);

        // With none, what reached what changed is not known: each change is in doubt, and reaches its file's text alone.
        var alone = CodebaseAffected.Of(view, changes, []);
        Assert.Equal(changes.Select(change => change.Id), alone.Doubts.Where(doubt => doubt.Kind == GraphAffectedDoubts.Unheld).Select(doubt => doubt.Id));
        Assert.Equal(["src/Planner.cs"], alone.ReachedBy(rank).Select(step => step.Name));

        GraphAffecting Taken(string name)
        {
            var node = Assert.Single(folded.Declarations, node => node.Name == name && node.Fold == "f1");
            Assert.Equal(CodeChanges.Removed, node.Change);
            return Assert.Single(changes, change => change.Id == node.Id);
        }
    }

    /// <summary>
    /// A removal, of a run with no graph: the fold goes on, its record says why what its change changed was before it could
    /// not be told - which is no doubt of what changed - and no graph is made for it.
    /// </summary>
    [Fact]
    public async Task ARunWithNoGraph_KeepsWhyWhatWasBeforeItsChangeIsNotKnown_AndMakesNone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, (Rank, string.Empty));

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        Assert.Equal(["removed Planner.Rank | src/Planner.cs"], await items.SaidAsync(ItemSteps.One));
        Assert.Equal(new ItemBefore(null, "the run has no codebase graph", "f1"), Assert.Single((await items.ChangesAsync(ItemSteps.One)).Before));
        Assert.False(File.Exists(kit.Layout.GraphManifestFile));
    }

    /// <summary>An undo: work an item folded and took back in a second fold is its change in both, though the main tree holds nothing of it.</summary>
    [Fact]
    public async Task WorkAnItemFoldedAndTookBack_IsItsChangeStill()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var was = OrchestrationKit.Read(kit.Main, Planner);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Edit(mine, Planner, (Answer.To, Answer.From));
        await EachOwnsAsync(items, [Ranked], []);

        await items.FoldAsync($"{ItemSteps.One}.undo-fold", "a1");

        Assert.Equal(was, OrchestrationKit.Read(kit.Main, Planner));
        await EachOwnsAsync(items, [Ranked], []);
        Assert.Equal((string?[])["f1", "f2"], (await items.ChangesAsync(ItemSteps.One)).Declarations.Select(node => node.Fold));
        await EachIsKnownAsync(items);
    }

    /// <summary>A pause: what each item changed, folded and not, is the same where the run stands paused and another process asks.</summary>
    [Fact]
    public async Task APausedRunAnotherProcessAsksOf_TellsTheSame()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, FirstOfPlan);
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Edit(mine, Planner, Answer);
        await EachOwnsAsync(items, [Planned, Ranked], [Priced]);
        var before = JsonSerializer.Serialize(await items.ChangesAsync(ItemSteps.One));

        items.Stand(FlowRunStatus.Paused);
        var resumed = new HarnessFactory();
        var context = await resumed.ContextLoader.LoadAsync(kit.Main, Token);
        var after = await resumed.ItemChanges.OfAsync(items.Place(), context, ItemSteps.One, items.Items, reach: false, sides: false, Token);

        Assert.Equal(before, JsonSerializer.Serialize(after));

        items.Stand(FlowRunStatus.Running);
        await items.FoldAsync($"{ItemSteps.One}.refold", "a1");
        await EachOwnsAsync(items, [Planned, Ranked], [Priced]);
    }

    /// <summary>
    /// A crash before a fold writes: its intent stands with what it would have taken, which the agent holds still and is
    /// told from there alone, once; and the attempt after it settles the intent and folds it, told the same.
    /// </summary>
    [Fact]
    public async Task ACrashBeforeAFoldWrites_LeavesItsChangesInTheAgent()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);

        var (intent, _) = await IntendAsync(kit, items, $"{ItemSteps.One}.fold", "a1");

        Assert.Equal((FlowFoldEntry.Intended, (bool?)true, (bool?)null), (items.Ledger.Of(intent)!.State, items.Ledger.Of(intent)!.Told, items.Ledger.Of(intent)!.Began));
        await EachOwnsAsync(items, [Ranked], []);
        Assert.Null(Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).Fold);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        Assert.Equal([("f1", FlowFoldEntry.Interrupted, (bool?)null), ("f2", FlowFoldEntry.Applied, (bool?)true)], items.Ledger.Folds.Select(fold => (fold.Id, fold.State, fold.Began)));
        await EachOwnsAsync(items, [Ranked], []);
        Assert.Equal(("f2", false), (Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).Fold, Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).Partly));
    }

    /// <summary>
    /// A crash part way through a fold's write, two of its three files written: the item's changes are the same - what the
    /// fold took, said to be part of one cut off, and what the agent has still to fold - and so they are once the next
    /// attempt folds the rest, each and its sides still known as the item's though the main tree held two of them alike
    /// when they were told again: one by its declaration, and one by the file itself. Which fold told each first is
    /// recorded as the next one's write begins, and is told by what each wrote down, however many were cut off.
    /// </summary>
    /// <param name="twice">Whether the attempt after it is cut off too, once it wrote the third.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACrashPartWayThroughAFoldsWrite_LosesAndAddsNothing(bool twice)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        string[] said = [Ranked, Priced, "changed undeclared | a.txt"];
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        Edit(mine, "a.txt", ("one", "two"));

        async Task EachIsTheItemsAsync(int told)
        {
            await EachOwnsAsync(items, said, []);
            await EachIsKnownAsync(items);

            var sides = (await items.ChangesAsync(ItemSteps.One, sides: true)).Sides;
            Assert.Equal(3 * told, sides.Count);
            Assert.All(sides, one => Assert.True(one.OwnerKnown, one.Path));
        }

        FlowToldAgain[] first = [new("a.txt", "f1"), new("src/Planner.cs", "f1")];
        var intent = await CutOffAsync(kit, items, $"{ItemSteps.One}.fold", "a1", "a.txt", "src/Planner.cs");

        await EachIsTheItemsAsync(told: 2);
        Assert.All((await items.ChangesAsync(ItemSteps.One)).Declarations, node => Assert.Equal(node.Fold == intent, node.Partly));

        if (twice)
        {
            _ = await kit.Harness.FoldLedger.SettleInterruptedAsync(kit.Layout, kit.Main, $"{ItemSteps.One}.fold", Token);
            Assert.Equal("f2", await CutOffAsync(kit, items, $"{ItemSteps.One}.fold", "a1", "src/Pricer.cs"));
            Assert.Equal(first, items.Ledger.Of("f2")!.Again);
            await EachIsTheItemsAsync(told: 3);
        }

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        Assert.Equal(
            [.. Enumerable.Repeat((FlowFoldEntry.Interrupted, (bool?)true), twice ? 2 : 1), (FlowFoldEntry.Applied, true)],
            items.Ledger.Folds.Select(fold => (fold.State, fold.Began)));
        Assert.Equal(twice ? [.. first, new("src/Pricer.cs", "f2")] : first, items.Ledger.Folds[^1].Again);
        Assert.Null(items.Ledger.Folds[0].Again);
        await EachIsTheItemsAsync(told: twice ? 3 : 2);
    }

    /// <summary>
    /// A fold's write that ends part way as no failed write does - it throws, past everything that records how it ended - is
    /// one cut off: what it wrote down, of the one file it wrote, is all that is told again of it.
    /// </summary>
    [Fact]
    public async Task AWriteThatEndsPartWay_WroteDownWhatItWrote_WhichIsToldAgainOfIt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, "a.txt", ("one", "two"));
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        var ending = kit.Harness.Agents(new EndingAt(kit.Harness.FileSystem, Path.Combine(kit.Main, Planner)), kit.Harness.AnchorRegistryService);
        var run = items.Run($"{ItemSteps.One}.fold", "a1", new WorkflowStep { Name = "fold", Type = "fold", Of = "made" });

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => items.Folding(ending).RunAsync(run, Token));

        Assert.Equal([new FlowFoldWrite("a.txt", FileContentHash.Of("two\n"u8))], kit.Harness.OrchestrationStore.ReadFoldWrites(kit.Layout, "f1"));
        Assert.Equal(("two\n", "two\n"), (OrchestrationKit.Read(kit.Main, "a.txt"), OrchestrationKit.Read(mine, "a.txt")));
        await EachOwnsAsync(items, [Ranked, Priced, "changed undeclared | a.txt"], []);
        await EachIsKnownAsync(items);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        Assert.Equal([new FlowToldAgain("a.txt", "f1")], items.Ledger.Of("f2")!.Again);
        await EachOwnsAsync(items, [Ranked, Priced, "changed undeclared | a.txt"], []);
        await EachIsKnownAsync(items);
    }

    /// <summary>
    /// A fold's write writes down each path it left otherwise in the main tree, with what it left there - one it removed,
    /// one it wrote, and one it merged by what both trees then hold - and last that it records what both hold as shared.
    /// Where it cannot say so it records none of it, so nothing is shared that it did not say.
    /// </summary>
    [Fact]
    public async Task AFoldsWrite_WritesDownEachPathItLeftOtherwise_ThenThatItSharesThem_OrSharesNone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, "a.txt", ("one", "two"));
        File.Delete(Path.Combine(mine, "b.txt"));
        OrchestrationKit.Write(mine, "added.txt", "added\n");
        Edit(mine, Planner, FirstOfPlan);
        Edit(kit.Main, Planner, LastOfPlan);

        string Digest(string path) => FileContentHash.Of(File.ReadAllBytes(Path.Combine(kit.Main, path)));

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", Merging("src/Planner.cs"));

        Assert.Equal(
            [
                new FlowFoldWrite("b.txt", null),
                new FlowFoldWrite("a.txt", Digest("a.txt")),
                new FlowFoldWrite("added.txt", Digest("added.txt")),
                new FlowFoldWrite("src/Planner.cs", Digest(Planner)),
                new FlowFoldWrite(null, null, Shared: true),
            ],
            kit.Harness.OrchestrationStore.ReadFoldWrites(kit.Layout, "f1"));

        Edit(mine, Pricer, Answer);
        var seed = File.ReadAllText(kit.Layout.SeedFile("a1"));
        var held = new Held(kit.Harness.FileSystem, kit.Layout.FoldWritesFile("f2"));
        var (intent, planned) = await IntendAsync(kit, items, $"{ItemSteps.One}.refold", "a1");

        var stopped = await kit.Harness.AgentService.FoldAsync(
            Request(kit, "a1", apply: true) with
            {
                Expected = planned,
                Intent = new FoldIntent(new FoldLedger(new OrchestrationStore(held, kit.Harness.Output), kit.Harness.FileSystem, TimeProvider.System), kit.Layout, intent),
            },
            Token);

        Assert.False(stopped.Outcome.Succeeded);
        Assert.Contains(Held.Why, OrchestrationKit.Describe(stopped.Outcome), StringComparison.Ordinal);
        Assert.Equal(OrchestrationKit.Read(mine, Pricer), OrchestrationKit.Read(kit.Main, Pricer));
        Assert.Equal(seed, File.ReadAllText(kit.Layout.SeedFile("a1")));
    }

    /// <summary>
    /// What a fold cut off before told and wrote is told again as its change only where every record says it is that very
    /// change. Nobody is said to have made it where that fold never wrote the path - though the main tree holds just what it
    /// would have, for another may have folded the same - or left something else there; where what it wrote down is gone, does
    /// not read, or says it recorded what both trees hold as shared, as one after it may have; where its record is gone, or
    /// told other sides; where the main tree moved on from it; nor where another fold may have changed the path since, a
    /// command run by hand took it, or a step took this agent's change of it. What another agent's refresh takes is none of it,
    /// and neither is another agent's fold of other paths since.
    /// </summary>
    /// <param name="what">What is so of the fold, or came since.</param>
    /// <param name="known">Whether the item is still known to have made what its agent holds.</param>
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("taken by hand before", true)]
    [InlineData("taken from another agent", true)]
    [InlineData("folded elsewhere by another agent", true)]
    [InlineData("never written", false)]
    [InlineData("written otherwise", false)]
    [InlineData("written down no more", false)]
    [InlineData("written down unread", false)]
    [InlineData("written down unread by the next", false)]
    [InlineData("shared", false)]
    [InlineData("shared by the next", false)]
    [InlineData("told nothing", false)]
    [InlineData("told otherwise", false)]
    [InlineData("the main tree moved", false)]
    [InlineData("folded again", false)]
    [InlineData("maybe folded again", false)]
    [InlineData("maybe folded again, then settled", false)]
    [InlineData("taken by hand", false)]
    [InlineData("taken by a step", false)]
    public async Task WhatAFoldCutOffWrote_IsToldAgainAsItsChange_OnlyWhereEveryRecordSaysSo(string what, bool known)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var (store, ledger) = (kit.Harness.OrchestrationStore, kit.Harness.FoldLedger);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, "a.txt", ("one", "two"));
        Edit(mine, Planner, Answer);

        if (what == "taken by hand before")
        {
            _ = ledger.Move(kit.Layout, instance: null, "a1", ["a.txt"], told: null);
        }

        var first = await CutOffAsync(kit, items, $"{ItemSteps.One}.fold", "a1", what == "never written" ? [] : ["a.txt"]);
        var writes = kit.Layout.FoldWritesFile(first);

        switch (what)
        {
            case "never written":
                OrchestrationKit.Write(kit.Main, "a.txt", "two\n");
                break;

            case "written otherwise":
                File.WriteAllText(writes, FlowFoldWrite.LineOf(new FlowFoldWrite("a.txt", FileContentHash.Of("three\n"u8))) + "\n");
                break;

            case "written down no more":
                File.Delete(writes);
                break;

            case "written down unread":
                File.AppendAllText(writes, "{}\n");
                break;

            case "shared":
                File.AppendAllText(writes, FlowFoldWrite.LineOf(new FlowFoldWrite(null, null, Shared: true)) + "\n");
                break;

            case "shared by the next":
                var next = await CutOffAsync(kit, items, $"{ItemSteps.One}.refold", "a1", "src/Planner.cs");
                File.AppendAllText(kit.Layout.FoldWritesFile(next), FlowFoldWrite.LineOf(new FlowFoldWrite(null, null, Shared: true)) + "\n");
                break;

            case "written down unread by the next":
                var unread = await CutOffAsync(kit, items, $"{ItemSteps.One}.refold", "a1", "src/Planner.cs");
                File.AppendAllText(kit.Layout.FoldWritesFile(unread), "{}\n");
                break;

            case "told nothing":
                File.Delete(kit.Layout.OwnChangesFile(first));
                break;

            case "told otherwise":
                var told = store.ReadOwnChanges(kit.Layout, first)!;
                store.WriteOwnChanges(kit.Layout, first, told with { Paths = [.. told.Paths.Select(path => path with { Before = new FlowOwnHeld(new string('1', 40)) })] }, OrchestrationKit.Spelt);
                break;

            case "the main tree moved":
                OrchestrationKit.Write(kit.Main, "a.txt", "three\n");
                break;

            case "folded again" or "maybe folded again" or "maybe folded again, then settled":
                var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
                Assert.Equal("two\n", OrchestrationKit.Read(theirs, "a.txt"));
                Edit(theirs, "a.txt", ("two", "three"));

                if (what != "folded again")
                {
                    _ = await CutOffAsync(kit, items, $"{ItemSteps.Two}.fold", "a2");

                    // Settled from the tree, which holds what it held before: only the tree says the fold did not change it.
                    if (what == "maybe folded again, then settled")
                    {
                        _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, $"{ItemSteps.Two}.fold", Token);
                    }

                    break;
                }

                await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
                Edit(theirs, "a.txt", ("three", "two"));
                await items.FoldAsync($"{ItemSteps.Two}.refold", "a2");
                break;

            case "taken by hand":
                _ = ledger.Move(kit.Layout, instance: null, "a2", ["a.txt"], told: null);
                break;

            case "taken by a step":
                _ = ledger.Move(kit.Layout, $"{ItemSteps.One}.catch-up", "a1", ["a.txt"], told: null);
                break;

            case "taken from another agent":
                _ = ledger.Move(kit.Layout, $"{ItemSteps.Two}.catch-up", "a2", ["a.txt"], told: null);
                break;

            case "folded elsewhere by another agent":
                var elsewhere = await items.AgentAsync(ItemSteps.Two, "a2");
                Edit(elsewhere, "b.txt", ("two", "three"));
                await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
                break;
        }

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal(known, Assert.Single(changes.Files, file => file is { Path: "a.txt", Fold: null }).OwnerKnown);
        Assert.Equal(known, Assert.Single(changes.Sides, sides => sides is { Path: "a.txt", Fold: null }).OwnerKnown);

        // What the main tree does not hold is the agent's alone, whatever became of the fold.
        Assert.True(Assert.Single(changes.Declarations, node => node is { Name: "Planner.Rank", Fold: null }).OwnerKnown || what is "shared by the next" or "written down unread by the next");
        Assert.All(changes.Files.Where(file => file.Fold is not null), file => Assert.True(file.OwnerKnown));
    }

    /// <summary>
    /// A change an item makes again of what another made since is nobody's known, though the item is known to have made
    /// that change of the very same sides before: it may be the other's, which the main tree now holds. So it is of the
    /// sides, which taken out would take the other's with them.
    /// </summary>
    [Fact]
    public async Task AChangeMadeAgainOnceAnotherMadeIt_IsNobodysKnown_ThoughItWasTheItemsBefore()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "flag.txt", "off\n");
        await kit.Harness.CommitAllAsync(kit.Main, "a flag", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, "flag.txt", ("off", "on"));
        Edit(mine, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");

        void Back(string tree)
        {
            Edit(tree, "flag.txt", ("on", "off"));
            Edit(tree, Planner, (Answer.To, Answer.From));
        }

        void On(string tree)
        {
            Edit(tree, "flag.txt", ("off", "on"));
            Edit(tree, Planner, Answer);
        }

        Back(theirs);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");
        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Empty(items.Ledger.Moves);
        On(theirs);
        await items.FoldAsync($"{ItemSteps.Two}.refold", "a2");
        On(mine);

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal([("flag.txt", "f1", true), ("flag.txt", (string?)null, false)], changes.Files.Select(file => (file.Path, file.Fold, file.OwnerKnown)));
        Assert.Equal([("Planner.Rank", "f1", true), ("Planner.Rank", (string?)null, false)], changes.Declarations.Select(node => (node.Name, node.Fold, node.OwnerKnown)));
        Assert.Equal(
            [("flag.txt", "f1", true), ("src/Planner.cs", "f1", true), ("flag.txt", (string?)null, false), ("src/Planner.cs", null, false)],
            changes.Sides.Select(sides => (sides.Path, sides.Fold, sides.OwnerKnown)));
        Assert.Equal(changes.Sides.Take(2).Select(sides => (sides.Before!.Digest, sides.After!.Digest)), changes.Sides.Skip(2).Select(sides => (sides.Before!.Digest, sides.After!.Digest)));
        await EachIsKnownAsync(items, ItemSteps.Two);
    }

    /// <summary>
    /// What an item added, another took out and the item then took out too is nobody's known removal, though the item is
    /// known to have added it: each is a change of its own, in the opposite direction.
    /// </summary>
    [Fact]
    public async Task WhatAnItemAddedAndBothTookOut_IsNobodysKnownRemoval()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        string[] added = ["added.txt", Path.Combine("src", "Added.cs")];
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, added[0], "added\n");
        OrchestrationKit.Write(mine, added[1], "public static class Added\n{\n}\n");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");

        void TakeOut(string tree) => Array.ForEach(added, path => File.Delete(Path.Combine(tree, path)));

        TakeOut(theirs);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        TakeOut(mine);

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);

        Assert.Equal(
            [("added.txt", CodeChanges.Added, true), ("src/Added.cs", CodeChanges.Added, true), ("added.txt", CodeChanges.Removed, false), ("src/Added.cs", CodeChanges.Removed, false)],
            changes.Files.Select(file => (file.Path, file.Change, file.OwnerKnown)));
        Assert.Equal([(CodeChanges.Added, true), (CodeChanges.Removed, false)], changes.Declarations.Select(node => (node.Change, node.OwnerKnown)));
        Assert.Equal(
            [("added.txt", "f1", true), ("src/Added.cs", "f1", true), ("added.txt", (string?)null, false), ("src/Added.cs", null, false)],
            changes.Sides.Select(sides => (sides.Path, sides.Fold, sides.OwnerKnown)));
        await EachIsKnownAsync(items, ItemSteps.Two);
    }

    /// <summary>
    /// A crash after a fold wrote and before anything was settled: the agent shares what it folded by now, so what the
    /// fold recorded before it wrote is all that tells it - and the next attempt, which has nothing to fold, changes
    /// nothing of it.
    /// </summary>
    [Fact]
    public async Task ACrashAfterAFoldWrote_IsToldByWhatItRecordedFirst()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);

        var (intent, planned) = await IntendAsync(kit, items, $"{ItemSteps.One}.fold", "a1");
        var applied = await kit.Harness.AgentService.FoldAsync(
            Request(kit, "a1", apply: true) with { Expected = planned, Intent = new FoldIntent(kit.Harness.FoldLedger, kit.Layout, intent) },
            Token);

        Assert.True(applied.Outcome.Succeeded, OrchestrationKit.Describe(applied.Outcome));
        Assert.Equal(FlowFoldEntry.Written, items.Ledger.Of(intent)!.State);
        Assert.Equal(OrchestrationKit.Read(mine, Planner), OrchestrationKit.Read(kit.Main, Planner));
        await EachOwnsAsync(items, [Ranked], []);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        Assert.Equal((intent, FlowFoldEntry.Interrupted), (Assert.Single(items.Ledger.Folds).Id, items.Ledger.Folds[0].State));
        await EachOwnsAsync(items, [Ranked], []);
        await EachIsKnownAsync(items);
    }

    /// <summary>
    /// A missing copy: where what both trees held when the agent last folded is gone from beside its seed, the content the
    /// run keeps of it stands in; and where neither is there, what the agent changed since cannot be told, and is a doubt
    /// of that file with why, unfolded and folded - beside what its first fold recorded - and never nothing. A copy that no
    /// longer holds it is none.
    /// </summary>
    [Theory]
    [InlineData(true, "no copy of what both trees held was kept")]
    [InlineData(false, "the copy kept of what both trees held no longer holds it")]
    public async Task ACopyOfWhatBothHeldThatIsGoneOrChanged_IsADoubtOfThatFile_WhereTheRunKeepsNoneEither(bool gone, string why)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Edit(mine, Planner, FirstOfPlan);
        var digest = FileContentHash.Of(File.ReadAllBytes(Path.Combine(kit.Main, Planner)));
        string[] said = [Ranked, Priced, $"doubt src/Planner.cs: as it was before the change, {why}"];

        void Lose(string copy)
        {
            Assert.True(File.Exists(copy), copy);

            if (gone)
            {
                File.Delete(copy);
            }
            else
            {
                File.WriteAllText(copy, "something else\n");
            }
        }

        Lose(kit.Layout.SharedFile("a1", digest));
        await EachOwnsAsync(items, [Planned, Ranked, Priced], []);

        Lose(kit.Layout.OwnContentFile(digest));
        await EachOwnsAsync(items, said, []);

        await items.FoldAsync($"{ItemSteps.One}.refold", "a1");
        await EachOwnsAsync(items, said, []);

        // One doubt, though its sides were both compared and kept.
        Assert.Equal("src/Planner.cs", Assert.Single(kit.Harness.OrchestrationStore.ReadOwnChanges(kit.Layout, "f2")!.Doubts).Path);
    }

    /// <summary>
    /// A run an earlier release started and this one goes on with: each path its fold changed is a doubt, never nothing,
    /// and stays one when a later fold is recorded exactly; and an intent it left as it crashed doubts every path it meant
    /// to write, until the next attempt finds it changed none and folds it again, told. Whatever else that release took
    /// of an agent it made, it recorded nowhere: each such agent is a doubt of no one file, and one made since is none.
    /// </summary>
    [Fact]
    public async Task ARunAnEarlierReleaseStarted_IsDoubtedWhereThatReleaseRecordedNothing_AndToldFromThereOn()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        _ = await IntendAsync(kit, items, $"{ItemSteps.Two}.fold", "a2");
        AsAnEarlierReleaseWroteIt(kit);
        const string Doubted = "doubt src/Planner.cs: 'f1' was folded by an earlier release, which kept nothing of what it changed";
        const string Intended = "doubt src/Pricer.cs: 'f2' was folded by an earlier release, which kept nothing of what it changed";

        static string Made(string agent)
            => $"doubt : agent '{agent}' was made by an earlier release, which kept nothing of what a refresh, a rebase, a seed or a fold run by hand took of its changes";

        Assert.All(items.Ledger.Folds, fold => Assert.Equal(((bool?)null, (bool?)null), (fold.Told, fold.Began)));
        await EachOwnsAsync(items, [Made("a1"), Doubted], [Priced, Made("a2"), Intended]);

        Edit(mine, Planner, FirstOfPlan);
        await EachOwnsAsync(items, [Planned, Made("a1"), Doubted], [Priced, Made("a2"), Intended]);

        await items.FoldAsync($"{ItemSteps.One}.refold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await EachOwnsAsync(items, [Planned, Made("a1"), Doubted], [Priced, Made("a2")]);

        var fresh = await items.AgentAsync("rounds#1.items[2]", "a3");
        Edit(fresh, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        Assert.Equal(["changed Shop.Open | src/Shop.cs"], await items.SaidAsync("rounds#1.items[2]"));
    }

    /// <summary>
    /// What a fold recorded and is gone, or does not read - its owner a step of an item rather than the item's own instance
    /// among them, as the run's instances read it - is a doubt of no one file: any may have changed. It is one of that item
    /// alone.
    /// </summary>
    [Theory]
    [InlineData(null, "doubt : what 'f1' took of agent 'a1' is not known: its record is gone")]
    [InlineData("{", "doubt : what 'f1' took of agent 'a1' is not known: its record does not read: ")]
    [InlineData("owned by a step", "doubt : what 'f1' took of agent 'a1' is not known: its record does not read: ")]
    public async Task ARecordThatIsGoneOrDoesNotRead_IsADoubtOfNoOneFile(string? written, string doubt)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        _ = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        if (written is null)
        {
            File.Delete(kit.Layout.OwnChangesFile("f1"));
        }
        else if (written == "owned by a step")
        {
            // Written by hand: the run's store writes no change whose owner is no work item's own instance.
            var store = kit.Harness.OrchestrationStore;
            File.WriteAllText(kit.Layout.OwnChangesFile("f1"), JsonSerializer.Serialize(store.ReadOwnChanges(kit.Layout, "f1")! with { Owner = $"{ItemSteps.One}.fold" }, JsonStateFile.Options) + "\n");
        }
        else
        {
            File.WriteAllText(kit.Layout.OwnChangesFile("f1"), written);
        }

        Assert.StartsWith(doubt, Assert.Single(await items.SaidAsync(ItemSteps.One)), StringComparison.Ordinal);
        Assert.Empty(await items.SaidAsync(ItemSteps.Two));
    }

    /// <summary>
    /// The ledger or the run's record of its steps that does not read, and an agent whose worktree cannot be weighed, is
    /// each a doubt of no one file - and what else is known is told beside it.
    /// </summary>
    [Fact]
    public async Task WhatCannotBeRead_IsADoubt_BesideWhatCan()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Edit(mine, Planner, FirstOfPlan);
        var folds = File.ReadAllText(kit.Layout.FoldsFile);

        File.WriteAllText(kit.Layout.FoldsFile, "{");
        var noLedger = await items.SaidAsync(ItemSteps.One);
        File.WriteAllText(kit.Layout.FoldsFile, folds);

        kit.Harness.FileSystem.DeleteDirectory(mine);
        var noWorktree = await items.SaidAsync(ItemSteps.One);

        Assert.Equal((2, 2), (noLedger.Count, noWorktree.Count));
        Assert.Equal(Planned, noLedger[0]);
        Assert.StartsWith("doubt : the run's ledger of its folds does not read, so what the item folded is not known: ", noLedger[1], StringComparison.Ordinal);

        Assert.Equal(Ranked, noWorktree[0]);
        Assert.StartsWith("doubt : what agent 'a1' changed could not be weighed: ", noWorktree[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A record an item's changes are told from that this process cannot read at all - the disk would not give it - is a
    /// doubt that says it could not be read, in the refusal's own words, never one that says it does not read: the run's
    /// ledger of its folds, a fold's record of what it took, and an agent's record where what it changed is weighed and where
    /// its worktree is placed. Red where any is said not to read.
    /// </summary>
    [Fact]
    public async Task ARecordThisProcessCannotRead_IsADoubtThatSaysSo_NeverOneThatDoesNotRead()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Edit(mine, Planner, FirstOfPlan);
        var agent = kit.Layout.AgentRecordFile("a1");

        static string Refused(string path, string kind) => $"'{path}', {kind}, could not be read: the disk is unreadable";

        async Task<IReadOnlyList<string>> SaidRefusingAsync(OrchestrationStore store)
        {
            items.Reading = store;
            return await items.SaidAsync(ItemSteps.One);
        }

        Assert.Contains(
            $"doubt : the run's ledger of its folds could not be read, so what the item folded is not known: {Refused(kit.Layout.FoldsFile, OrchestrationStore.FoldsKind)}",
            await SaidRefusingAsync(ReasonStepRunnerTests.Refusing(kit, kit.Layout.FoldsFile)));
        Assert.Contains(
            $"doubt : what 'f1' took of agent 'a1' is not known: its record could not be read: {Refused(kit.Layout.OwnChangesFile("f1"), OrchestrationStore.OwnChangesKind)}",
            await SaidRefusingAsync(ReasonStepRunnerTests.Refusing(kit, kit.Layout.OwnChangesFile("f1"))));
        Assert.Contains(
            $"doubt : what agent 'a1' changed is not known: its record could not be read: {Refused(agent, OrchestrationStore.AgentRecordKind)}",
            await SaidRefusingAsync(ReasonStepRunnerTests.Refusing(kit, agent)));

        // Its record read where what it changed is weighed, and refused where its worktree is placed after.
        Assert.Contains(
            await SaidRefusingAsync(ReasonStepRunnerTests.Refusing(kit, 1, agent)),
            said => said.EndsWith($": where agent 'a1' holds it is not known, for its record could not be read: {Refused(agent, OrchestrationStore.AgentRecordKind)}", StringComparison.Ordinal));
    }

    /// <summary>
    /// Which agents the item's steps worked in is what the engine hands the step that asks, so the run's record of its steps
    /// read by no one: gone, or damaged, it leaves the item's changes as they are, with no doubt. Red where a step asks that
    /// record: what its engine holds would then be in doubt for a file the engine writes and never needs back.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    public async Task AnItemsChanges_AreToldFromWhatItsEngineHolds_WhateverTheRunsRecordOfItsStepsReads(string? record)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Planner, Answer);
        var (context, held) = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), items.Items);

        if (record is null)
        {
            File.Delete(kit.Layout.FlowFile);
        }
        else
        {
            File.WriteAllText(kit.Layout.FlowFile, record);
        }

        var own = await kit.Harness.ItemChanges.OfAsync(items.Place(), context, $"{ItemSteps.One}.verify", held, reach: false, sides: false, Token);

        Assert.Equal((ItemSteps.One, ItemSteps.One), (own!.Item, own.Spelling));
        Assert.Equal([("Planner.Rank", "src/Planner.cs")], own.Declarations.Select(node => (node.Name, node.Path)));
        Assert.Empty(own.Files);
        Assert.Empty(own.Doubts);
    }

    /// <summary>
    /// An edit two items made alike: once one folded it, the other's is its change to test and nobody's to blame, for the
    /// main tree holds it as it does - and its fold, which writes nothing, records it all the same before the agent shares
    /// it. The first's is its own all along. Red where a fold that writes nothing records nothing: the second item's
    /// change is then told by nothing at all.
    /// </summary>
    [Fact]
    public async Task AnEditTwoItemsMadeAlike_IsEachsToTest_AndTheSecondsIsNobodysToBlame()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Ranked], [Ranked]);
        Assert.False(Assert.Single((await items.ChangesAsync(ItemSteps.Two)).Declarations).OwnerKnown);

        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");

        var second = Assert.Single(items.Ledger.Folds, fold => fold.Id == "f2");
        Assert.Empty(second.Paths);
        Assert.Equal((FlowFoldEntry.Applied, (bool?)true, (bool?)true), (second.State, second.Told, second.Began));
        await EachOwnsAsync(items, [Ranked], [Ranked]);
        Assert.True(Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).OwnerKnown);
        Assert.Equal(("f2", false), (Assert.Single((await items.ChangesAsync(ItemSteps.Two)).Declarations).Fold, Assert.Single((await items.ChangesAsync(ItemSteps.Two)).Declarations).OwnerKnown));
    }

    /// <summary>
    /// An edit two items made alike is nobody's known still once a third changes the same declaration, and the same file,
    /// elsewhere: that makes the two trees differ there, and proves nothing of the edit both hold. What the item changes
    /// beside it is proved its own, which makes the change of that declaration its own in part, and its sides nobody's
    /// known still.
    /// </summary>
    [Fact]
    public async Task AnEditMadeAlike_IsNobodysKnownStill_OnceAThirdChangesTheSameDeclarationElsewhere()
    {
        const string Three = "rounds#1.items[2]";
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "notes.txt", "first\ntwo\nthree\nfour\nlast\n");
        await kit.Harness.CommitAllAsync(kit.Main, "notes", Token);
        var theirs = await items.AgentAsync(ItemSteps.One, "a1");
        var mine = await items.AgentAsync(ItemSteps.Two, "a2");
        var third = await items.AgentAsync(Three, "a3");

        foreach (var tree in new[] { theirs, mine })
        {
            Edit(tree, Planner, FirstOfPlan);
            Edit(tree, "notes.txt", ("first", "first, by both"));
        }

        Edit(third, Planner, LastOfPlan);
        Edit(third, "notes.txt", ("last", "last, by a third"));

        async Task IsAsync(bool known)
        {
            var changes = await items.ChangesAsync(ItemSteps.Two, sides: true);

            Assert.Equal([("Planner.Plan", known)], changes.Declarations.Select(node => (node.Name, node.OwnerKnown)));
            Assert.Equal([("notes.txt", known)], changes.Files.Select(file => (file.Path, file.OwnerKnown)));
            Assert.Equal([("notes.txt", false), ("src/Planner.cs", false)], changes.Sides.Select(sides => (sides.Path, sides.OwnerKnown)));
        }

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await IsAsync(known: false);

        await items.FoldAsync($"{Three}.fold", "a3", new FlowAllow([], null, [], new FlowList(["notes.txt", "src/Planner.cs"], null), []));
        Assert.Contains(FirstOfPlan.To, OrchestrationKit.Read(kit.Main, Planner), StringComparison.Ordinal);
        Assert.Contains(LastOfPlan.To, OrchestrationKit.Read(kit.Main, Planner), StringComparison.Ordinal);
        Assert.Equal("first, by both\ntwo\nthree\nfour\nlast, by a third\n", OrchestrationKit.Read(kit.Main, "notes.txt"));
        await IsAsync(known: false);

        Edit(mine, Planner, ("var third = 3;", "var third = 30;"));
        Edit(mine, "notes.txt", ("three", "three, alone"));
        await IsAsync(known: true);
    }

    /// <summary>
    /// A refresh takes in what both trees changed alike, which nothing tells from then on: the step records the agent's
    /// own change of it first, so it is the item's after it, and after a fold that finds nothing.
    /// </summary>
    [Fact]
    public async Task ARefreshThatTakesInWhatBothTreesHoldAlike_RecordsItFirst()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        Edit(theirs, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await kit.Harness.CommitAllAsync(kit.Main, "the other item's work", Token);

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        // What the main tree did not move at stays the agent's to tell, and is no part of what is recorded.
        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(["src/Planner.cs"], Assert.Single(items.Ledger.Moves).Paths);
        await EachOwnsAsync(items, [Ranked, Priced], [Ranked]);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Ranked, Priced], [Ranked]);

        var changes = (await items.ChangesAsync(ItemSteps.One)).Declarations;
        Assert.All(changes, node => Assert.Equal(node.Name == "Pricer.Price", node.OwnerKnown));
        Assert.Contains(changes, node => node.Name == "Planner.Rank" && node.Fold == "m1");
    }

    /// <summary>
    /// The same of a file the agent shares, where the main tree moved once it no longer holds what both did, whatever the
    /// base holds: an edit another item folded alike since is nobody's to blame, and a refresh that takes it in records it
    /// first. What the agent folded of that file before is its item's own all along.
    /// </summary>
    [Fact]
    public async Task AnEditMadeAlikeInAFileTheAgentShares_IsNobodysToBlame_AndARefreshRecordsItFirst()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, FirstOfPlan);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");

        async Task SaidAsync(string? fold) => Assert.Equal(
            [("Planner.Plan", "f1", true), ("Planner.Rank", fold, false)],
            (await items.ChangesAsync(ItemSteps.One)).Declarations.Select(node => (node.Name, node.Fold, node.OwnerKnown)));

        await SaidAsync(fold: null);

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(["src/Planner.cs"], Assert.Single(items.Ledger.Moves).Paths);
        await SaidAsync("m1");
        await EachOwnsAsync(items, [Planned, Ranked], [Ranked]);
    }

    /// <summary>A rebase onto a commit that holds what the agent changed alike takes it in the same way, and records it first the same way.</summary>
    [Fact]
    public async Task ARebaseOntoWhatTheAgentHoldsAlike_RecordsItFirst()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Planner, Answer);
        await kit.Harness.CommitAllAsync(kit.Main, "the same edit, by another", Token);

        await items.RebaseAsync($"{ItemSteps.One}.rebase", "a1");

        var change = Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations);
        Assert.Equal(("Planner.Rank", "m1", false), (change.Name, change.Fold, change.OwnerKnown));
        await EachOwnsAsync(items, [Ranked], []);

        var move = Assert.Single(items.Ledger.Moves);
        Assert.Equal((("m1", $"{ItemSteps.One}.rebase"), ("a1", (bool?)true)), ((move.Id, move.Instance), (move.Agent, move.Told)));
        Assert.Equal(["src/Planner.cs"], move.Paths);
    }

    /// <summary>
    /// What a refresh leaves as the agent changed it was never taken in, so nothing of it is recorded: the item's only while
    /// its agent holds it, and not once the agent puts it back.
    /// </summary>
    [Fact]
    public async Task ARefreshThatLeavesWhatTheAgentChanged_RecordsNoneOfIt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Planner, (Answer.From, "return 3;"));
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        // It handed what did not conflict, and asks of what did.
        Assert.False(refreshed.Passed);
        Assert.Equal(OrchestrationKit.Read(kit.Main, Pricer), OrchestrationKit.Read(mine, Pricer));
        Assert.Contains(Answer.To, OrchestrationKit.Read(mine, Planner), StringComparison.Ordinal);
        Assert.Empty(items.Ledger.Moves);
        await EachOwnsAsync(items, [Ranked], [Ranked, Priced]);

        Edit(mine, Planner, (Answer.To, Answer.From));
        await EachOwnsAsync(items, [], [Ranked, Priced]);
    }

    /// <summary>
    /// What the main tree comes to hold alike between a step's weighing of its agent and its apply is never taken in
    /// untold: the apply is refused and weighed again, as often as it moves, and what it takes in is told before it.
    /// </summary>
    /// <param name="rebase">Whether the step moves the agent's base, rather than refreshes the agent.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatTheMainTreeComesToHoldAlike_OnceAStepWeighedItsAgent_IsToldBeforeItIsTakenIn(bool rebase)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        await kit.Harness.CommitAllAsync(kit.Main, "what moves neither", Token);

        async Task AlikeAsync(string path)
        {
            Edit(kit.Main, path, Answer);
            await kit.Harness.CommitAllAsync(kit.Main, "the same edit, by another", Token);
        }

        var agents = Racing(kit, () => AlikeAsync(Planner), () => AlikeAsync(Pricer));

        if (rebase)
        {
            await items.RebaseAsync(agents, $"{ItemSteps.One}.rebase", "a1");
        }
        else
        {
            var refreshed = await items.RefreshAsync(agents, $"{ItemSteps.One}.catch-up", "a1");
            Assert.True(refreshed.Passed, refreshed.Error);
        }

        Assert.Equal(["src/Planner.cs", "src/Pricer.cs"], Assert.Single(items.Ledger.Moves).Paths);
        Assert.Equal(
            [("Planner.Rank", "m1", false), ("Pricer.Price", "m1", false)],
            (await items.ChangesAsync(ItemSteps.One)).Declarations.Select(node => (node.Name, node.Fold, node.OwnerKnown)));
    }

    /// <summary>
    /// What a refresh takes in is told of the agent's worktree alone: the rows its agent filed are its fold's to take, so
    /// neither the registry they change nor a doubt of rows that cannot be applied is recorded with it.
    /// </summary>
    /// <param name="refused">Whether the rows cannot be applied.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatARefreshTakesIn_IsNoneOfTheRowsItsAgentFiled(bool refused)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        FileRow(kit, "a1");
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", new FlowAllow([], new FlowList([Row], null), [], null, []));
        kit.FileRow("a1", refused ? $"{Row}-NEW" : Row, new Dictionary<string, string> { ["trigger"] = "something the agent found, and where" });
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Planner, Answer);

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        var told = kit.Harness.OrchestrationStore.ReadOwnChanges(kit.Layout, "m1")!;
        Assert.Equal("Planner.Rank", Assert.Single(told.Declarations).Name);
        Assert.Equal("src/Planner.cs", Assert.Single(told.Sides).Path);
        Assert.Empty(told.Files);
        Assert.Empty(told.Doubts);
    }

    /// <summary>
    /// Trees that come to hold another change of the agent's alike as each pass applies, and move back before the next,
    /// never read as trees come round: what each apply would take in is part of how its pass found them.
    /// </summary>
    [Fact]
    public async Task TreesThatComeToHoldAnotherChangeAlikeAsEachPassApplies_NeverReadAsComeRound()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));

        // Before each call in turn: the dry run and the apply of each of three passes.
        var calls = new Queue<Action>(
        [
            () => { },
            () => Edit(kit.Main, Planner, Answer),
            () => Edit(kit.Main, Planner, (Answer.To, Answer.From)),
            () => Edit(kit.Main, Pricer, Answer),
            () => Edit(kit.Main, Pricer, (Answer.To, Answer.From)),
            () => { },
        ]);
        var agents = Racing(kit);
        _ = agents.RefreshAsync(Arg.Any<RefreshAgentRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            calls.Dequeue()();
            return kit.Harness.AgentService.RefreshAsync(call.Arg<RefreshAgentRequest>(), call.Arg<CancellationToken>());
        });

        var refreshed = await items.RefreshAsync(agents, $"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Empty(calls);
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));
        await EachOwnsAsync(items, [Ranked, Priced], []);
    }

    /// <summary>
    /// What the main tree no longer holds alike once the step told it is not taken in: the apply is refused and weighed
    /// again, and none of it is recorded.
    /// </summary>
    [Fact]
    public async Task WhatIsNoLongerTakenIn_OnceAStepToldIt_IsNotRecorded()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        var agents = Racing(kit, () =>
        {
            Edit(kit.Main, Planner, (Answer.To, Answer.From));
            return Task.CompletedTask;
        });

        var refreshed = await items.RefreshAsync(agents, $"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));
        await EachOwnsAsync(items, [Ranked], []);
    }

    /// <summary>
    /// Nobody is known to have made what a refresh or a move of its base takes in, though what it is told with is the
    /// agent's alone: what is not told after is what both made, and the rest is told from the agent still, as its item's
    /// own, its sides without what both made - so taking them out of a tree leaves that there. So it is of a file that
    /// declares nothing too.
    /// </summary>
    /// <param name="rebase">Whether the step moves the agent's base, rather than refreshes the agent.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsTakenInOfADeclarationBothChanged_IsNobodysKnownChange_AndWhatIsLeftIsItsItems(bool rebase)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        OrchestrationKit.Write(kit.Main, "notes.txt", "first\ntwo\nthree\nfour\nlast\n");
        await kit.Harness.CommitAllAsync(kit.Main, "notes", Token);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        void Both(string tree)
        {
            Edit(tree, Planner, LastOfPlan);
            Edit(tree, "notes.txt", ("last", "last, by both"));
        }

        Both(mine);
        Edit(mine, Planner, FirstOfPlan);
        Edit(mine, "notes.txt", ("first", "first, by one"));
        Both(kit.Main);
        await kit.Harness.CommitAllAsync(kit.Main, "one edit of each two, by another", Token);

        if (rebase)
        {
            await items.RebaseAsync(kit.Harness.AgentService, $"{ItemSteps.One}.rebase", "a1", "notes.txt", "src/Planner.cs");
        }
        else
        {
            var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1", "notes.txt", "src/Planner.cs");
            Assert.True(refreshed.Passed, refreshed.Error);
        }

        Assert.Equal(["notes.txt", "src/Planner.cs"], Assert.Single(items.Ledger.Moves).Paths);

        var sides = (await items.ChangesAsync(ItemSteps.One, sides: true)).Sides;
        Assert.Equal(
            [("notes.txt", "m1", false), ("src/Planner.cs", "m1", false), ("notes.txt", (string?)null, true), ("src/Planner.cs", null, true)],
            sides.Select(one => (one.Path, one.Fold, one.OwnerKnown)));
        Assert.Equal(
            [false, false, true, true],
            sides.Select(one => File.ReadAllText(one.Before!.File)).Select(before => before.Contains(LastOfPlan.To, StringComparison.Ordinal) || before.Contains("last, by both", StringComparison.Ordinal)));

        // Nor is what was taken in known beside what is left of the same declaration and file, which the item made alone.
        var changes = await items.ChangesAsync(ItemSteps.One);
        Assert.Equal([("Planner.Plan", "m1", false), ("Planner.Plan", (string?)null, true)], changes.Declarations.Select(node => (node.Name, node.Fold, node.OwnerKnown)));
        Assert.Equal([("notes.txt", "m1", false), ("notes.txt", (string?)null, true)], changes.Files.Select(file => (file.Path, file.Fold, file.OwnerKnown)));

        Edit(mine, Planner, (FirstOfPlan.To, FirstOfPlan.From));
        Edit(mine, "notes.txt", ("first, by one", "first"));
        changes = await items.ChangesAsync(ItemSteps.One);
        Assert.Equal([("Planner.Plan", "m1", false)], changes.Declarations.Select(node => (node.Name, node.Fold, node.OwnerKnown)));
        Assert.Equal([("notes.txt", "m1", false)], changes.Files.Select(file => (file.Path, file.Fold, file.OwnerKnown)));
    }

    /// <summary>
    /// A whole file both trees added alike is nobody's known change either once it is taken in, nor is what is taken in of
    /// a path that gives no sides, which is told from no file and held to none: a doubt there, as it was before.
    /// </summary>
    [Fact]
    public async Task WhatIsTakenInOfAFileBothAdded_AndOfAPathThatGivesNoSides_IsNobodysKnownChange()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var head = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        Directory.CreateDirectory(Path.Combine(kit.Main, "sub"));
        await kit.GitAsync(kit.Main, "update-index", "--add", "--cacheinfo", $"160000,{head},sub");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a submodule");
        var mine = await items.AgentAsync(ItemSteps.One, "a1");

        foreach (var tree in new[] { mine, kit.Main })
        {
            if (Directory.Exists(Path.Combine(tree, "sub")))
            {
                Directory.Delete(Path.Combine(tree, "sub"));
            }

            await kit.GitAsync(tree, "rm", "--cached", "--quiet", "sub");
            OrchestrationKit.Write(tree, "sub", "a file\n");
            OrchestrationKit.Write(tree, "added.txt", "added\n");
            await kit.GitAsync(tree, "add", "--all");
        }

        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "two files");

        var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(["added.txt", "sub"], Assert.Single(items.Ledger.Moves).Paths);

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true);
        Assert.Equal([("added.txt", false)], changes.Files.Select(file => (file.Path, file.OwnerKnown)));
        Assert.Equal([("added.txt", false)], changes.Sides.Select(sides => (sides.Path, sides.OwnerKnown)));
        Assert.Equal([("sub", "m1")], changes.Doubts.Select(doubt => (doubt.Path, doubt.Fold)));
    }

    /// <summary>
    /// What the agent's worktree comes to hold between the two is told too: what a refresh merges is the file it was told
    /// from, and where the worktree holds another it is weighed again, as often as it moves.
    /// </summary>
    [Fact]
    public async Task WhatTheWorktreeComesToHold_OnceAStepWeighedIt_IsToldBeforeItIsTakenIn()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, FirstOfPlan);
        Edit(kit.Main, Planner, Answer);

        Task AgainAsync((string From, string To) edit)
        {
            Edit(mine, Planner, edit);
            return Task.CompletedTask;
        }

        var refreshed = await items.RefreshAsync(
            Racing(kit, () => AgainAsync(LastOfPlan), () => AgainAsync((FirstOfPlan.To, "var first = 100;"))),
            $"{ItemSteps.One}.catch-up",
            "a1",
            "src/Planner.cs");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Equal(["src/Planner.cs"], Assert.Single(items.Ledger.Moves).Paths);

        var told = File.ReadAllText(Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides, sides => sides.Fold == "m1").After!.File);
        Assert.Contains("var first = 100;", told, StringComparison.Ordinal);
        Assert.Contains(LastOfPlan.To, told, StringComparison.Ordinal);
        Assert.DoesNotContain(Answer.To, told, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a refresh or a move of its base takes in of an agent that could not be weighed is a doubt at each path, which
    /// stops neither: nothing told it, and it is never taken for nothing.
    /// </summary>
    /// <param name="rebase">Whether the step moves the agent's base, rather than refreshes the agent.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsTakenInOfAnAgentThatCouldNotBeWeighed_IsADoubt(bool rebase)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var step = $"{ItemSteps.One}.{(rebase ? "rebase" : "catch-up")}";
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Planner, Answer);
        await kit.Harness.CommitAllAsync(kit.Main, "the same edit, by another", Token);
        var agents = Racing(kit);
        _ = agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(UseCaseResult<AgentVerbFacts>.From(CommandOutcome.Failed(HarnessExit.CommandFailed, "a file it holds cannot be read"))));

        if (rebase)
        {
            await items.RebaseAsync(agents, step, "a1");
        }
        else
        {
            var refreshed = await items.RefreshAsync(agents, step, "a1");
            Assert.True(refreshed.Passed, refreshed.Error);
        }

        var move = Assert.Single(items.Ledger.Moves);
        Assert.Equal((step, (bool?)null), (move.Instance, move.Told));
        await EachOwnsAsync(items, [$"doubt src/Planner.cs: '{step}' took what agent 'a1' changed there ('m1'), which could not be weighed"], []);
    }

    /// <summary>
    /// A move of an agent's base that stopped part way recorded what it takes in as it began, so what finishes it - a step
    /// or a person - records nothing: what that move wrote reads as the agent's own until it is done.
    /// </summary>
    /// <param name="byHand">Whether a person finishes it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMoveOfAnAgentsBaseThatIsFinished_RecordsNothingMore(bool byHand)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        await kit.Harness.CommitAllAsync(kit.Main, "what the move brings", Token);
        var to = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();

        // Where a move stops once HEAD and the index stand on the new base, and before its record names it.
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "a1", record => record with { Moving = to });
        await kit.GitAsync(mine, "checkout", to, "--", "src/Shop.cs");
        await kit.GitAsync(mine, "reset", "--mixed", "--quiet", to);

        if (byHand)
        {
            var finished = await kit.Harness.AgentService.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new RebaseRequest(), apply: true, Token);
            Assert.True(finished.Succeeded, OrchestrationKit.Describe(finished));
            Assert.DoesNotContain(finished.Details!, line => line.StartsWith("ledger ", StringComparison.Ordinal));
        }
        else
        {
            await items.RebaseAsync($"{ItemSteps.One}.rebase", "a1");
        }

        Assert.Equal((to, (string?)null), (kit.Record("a1").Base, kit.Record("a1").Moving));
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));
        await EachOwnsAsync(items, [Ranked], []);
    }

    /// <summary>
    /// Work the person did in the main tree by hand is theirs, whether an item's agent was made over it or handed it
    /// since: no item owns it.
    /// </summary>
    [Fact]
    public async Task APersonsUncommittedWork_IsNoItems()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(kit.Main, Pricer, Answer);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);

        var refreshed = await items.RefreshAsync($"{ItemSteps.Two}.catch-up", "a2");

        Assert.True(refreshed.Passed, refreshed.Error);
        Assert.Contains(Answer.To, OrchestrationKit.Read(theirs, Pricer), StringComparison.Ordinal);
        await EachOwnsAsync(items, [Ranked], []);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        await EachOwnsAsync(items, [Ranked], []);
    }

    /// <summary>
    /// A command a person runs on a run's agent tells nothing of what it takes: each path whose change of the agent's own
    /// it takes is a doubt of the item it is of, recorded before it writes, and no other path is; its answer names the
    /// ledger it wrote. An orchestrator no run keeps records for gains none.
    /// </summary>
    [Fact]
    public async Task AFoldRunByHand_IsADoubtAtEachPath_OfARunsAgentAlone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var unrun = await kit.CreateAgentAsync("a0");
        Edit(unrun, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        var folded = await kit.FoldAsync("a0", apply: true);
        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.DoesNotContain(folded.Details!, line => line.StartsWith("ledger ", StringComparison.Ordinal));
        Assert.False(File.Exists(kit.Layout.FoldsFile));
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        _ = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);

        var byHand = await kit.FoldAsync("a1", apply: true);

        Assert.True(byHand.Succeeded, OrchestrationKit.Describe(byHand));
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", byHand.Details!);
        Assert.Empty(items.Ledger.Folds);
        var move = Assert.Single(items.Ledger.Moves);
        Assert.Equal(("m1", (string?)null, "a1", (bool?)null), (move.Id, move.Instance, move.Agent, move.Told));
        await EachOwnsAsync(items, [TakenByHand("src/Planner.cs")], []);
    }

    /// <summary>
    /// A link put at the agent's place once its fold wrote the main tree, before its seed is written, stops the fold part way
    /// (21): the answer says what is in the main tree, why the seed could not record it and to run it again, names the records
    /// and the ledger, and is the last line of the agent's log. Red where a line of the answer asks the agent's place again
    /// (AgentService.Records), whose refusal says that nothing was written and stands for all of it.
    /// </summary>
    [Fact]
    public async Task ALinkPutAtTheAgentsPlace_OnceItsFoldWrote_StopsItPartWay_WhatItWroteSaidAndLogged()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        var link = kit.Layout.AgentDirectory("a1");
        var files = new LinkOnceArmed(kit.Harness.FileSystem, link, () => OrchestrationKit.Read(kit.Main, Planner).Contains(Answer.To, StringComparison.Ordinal));
        var agents = kit.Harness.Agents(files, kit.Harness.AnchorRegistryService);

        var stopped = await agents.FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new FoldAllowances(), apply: true, TestContext.Current.CancellationToken);

        var said = "Folding agent 'a1' of 'o1' wrote into the main tree after writing 1 of 1 path(s) and removing 0 of 0, and its seed could not record what it wrote: "
            + $"No agent of 'o1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. Nothing was read, written or run through it; remove the link, or put the agent's directory back in its place. "
            + "Its rows were not applied; run it again once that is dealt with - a fold run again finds what it wrote already in, records it, and measures the rest afresh.";

        Assert.Equal((HarnessExit.Incomplete, said), (stopped.ExitCode, stopped.Message));
        Assert.Contains($"record {kit.Layout.AgentRecordFile("a1")}", stopped.Details ?? []);
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", stopped.Details ?? []);
        Assert.Equal(
            (AgentService.FoldCommand, HarnessExit.Incomplete, said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("a1")) is [.., var last] ? (last.Command, last.ExitCode, last.Message) : default);
        Assert.Contains(
            Prose.Words(
                "A command on an agent that is there asks its place once before it writes anything, and names the agent's records in every line of its answer by that "
                + "(`AgentService.Records`), so a link put there meanwhile never turns the answer of what was written into the refusal of a line of it"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>A fold run by hand that applies rows alone changes their registry, which is a doubt as each path it folds is.</summary>
    [Fact]
    public async Task AFoldRunByHand_IsADoubtAtTheRegistryItsRowsChange()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        FileRow(kit, "a1");

        var byHand = await kit.FoldAsync("a1", apply: true, new FoldAllowances { New = [Row] });

        Assert.True(byHand.Succeeded, OrchestrationKit.Describe(byHand));
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", byHand.Details!);
        await EachOwnsAsync(items, [TakenByHand(AnchorSettings.DefaultPendingAnchorsPath)], []);
    }

    /// <summary>
    /// A refresh run by hand takes in what both trees hold alike, as a step's does, and tells none of it: that path alone
    /// is a doubt, and what the agent still holds is told as ever.
    /// </summary>
    [Fact]
    public async Task ARefreshRunByHand_IsADoubtAtWhatItTakesIn()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));

        var refreshed = await kit.Harness.AgentService.RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new RefreshRequest { All = true }, apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", refreshed.Details!);
        Assert.Equal(["src/Planner.cs"], Assert.Single(items.Ledger.Moves).Paths);
        await EachOwnsAsync(items, [Priced, TakenByHand("src/Planner.cs")], []);
    }

    /// <summary>A refresh run by hand that merges leaves the main tree's what both changed alike, and is a doubt at what it merges.</summary>
    [Fact]
    public async Task ARefreshRunByHandThatMerges_IsADoubtAtWhatItMerges()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, FirstOfPlan);
        Edit(kit.Main, Planner, Answer);

        var refreshed = await kit.Harness.AgentService.RefreshAsync(
            kit.Main, OrchestrationKit.Orchestrator, "a1", new RefreshRequest { All = true, Merge = ["src/Planner.cs"] }, apply: true, Token);

        Assert.True(refreshed.Succeeded, OrchestrationKit.Describe(refreshed));
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", refreshed.Details!);
        await EachOwnsAsync(items, [Planned, TakenByHand("src/Planner.cs")], []);
    }

    /// <summary>
    /// A move of an agent's base run by hand takes in what its new base holds alike, what it merges and what it keeps as
    /// settled, and is a doubt there alone.
    /// </summary>
    [Fact]
    public async Task ARebaseRunByHand_IsADoubtAtWhatItTakesIn()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, FirstOfPlan);
        Edit(mine, Pricer, Answer);
        Edit(mine, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        OrchestrationKit.Write(mine, "a.txt", "mine\n");
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Pricer, Answer);
        OrchestrationKit.Write(kit.Main, "a.txt", "theirs\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "theirs\n");
        await kit.Harness.CommitAllAsync(kit.Main, "an edit the agent made too, two of what it changed, and one of neither", Token);

        var rebased = await kit.Harness.AgentService.RebaseAsync(
            kit.Main, OrchestrationKit.Orchestrator, "a1", new RebaseRequest { Merge = ["src/Planner.cs"], Settled = ["a.txt"] }, apply: true, Token);

        Assert.True(rebased.Succeeded, OrchestrationKit.Describe(rebased));
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", rebased.Details!);
        Assert.Equal(["a.txt", "src/Planner.cs", "src/Pricer.cs"], Assert.Single(items.Ledger.Moves).Paths);
        Assert.Equal(
            [TakenByHand("a.txt"), TakenByHand("src/Planner.cs"), TakenByHand("src/Pricer.cs")],
            (await items.SaidAsync(ItemSteps.One)).Where(said => said.StartsWith("doubt ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// An agent a person seeds again over what it changed is handed each path the main tree moved, the one both hold alike
    /// among them: it is a doubt at each of them it changed, and at none it was only handed.
    /// </summary>
    [Fact]
    public async Task ASeedRunByHand_IsADoubtAtWhatItHandsOver()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(mine, Pricer, Answer);
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", empty: false, force: true, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Contains($"ledger {kit.Layout.FoldsFile}", seeded.Details!);
        Assert.Equal(["src/Planner.cs"], Assert.Single(items.Ledger.Moves).Paths);
        await EachOwnsAsync(items, [Priced, TakenByHand("src/Planner.cs")], []);
    }

    /// <summary>
    /// A seed run by hand whose weighing of what it hands over meets a place the walk cannot see past never hands it all the
    /// same as one that could not be weighed, nor fails as one that could not read: it is refused (13) in seed-agent's own
    /// words, naming the place, carried on, and nothing is handed or taken.
    /// </summary>
    [Fact]
    public async Task ASeedRunByHand_WhoseWeighingMeetsAnUntoldPlace_IsRefusedNamingIt_NeverHandedAsUnweighed()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        var shop = OrchestrationKit.Read(mine, Shop);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        var untold = new UntoldPast(kit.Harness.FileSystem, Path.Combine(main, "src"));
        var agents = kit.Harness.Agents(untold, kit.Harness.AnchorRegistryService);

        var refused = await agents.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", empty: false, force: true, Token);
        var raised = Assert.Single(untold.Raised);

        Assert.Equal(untold.Message(Path.Combine(main, "src/Planner.cs")), raised.Message);
        Assert.Equal(
            (HarnessExit.Refused, $"Agent 'a1' of '{OrchestrationKit.Orchestrator}' was not seeded: {ReportText.Sentence(KnownCauses.Refusal(raised).Message)} Nothing was written."),
            (refused.ExitCode, refused.Message));
        Assert.Same(raised, refused.StoppedPartWay?.Untold);
        Assert.Equal(shop, OrchestrationKit.Read(mine, Shop));
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));
    }

    /// <summary>
    /// A run's ledger of its folds that does not read ends seed-agent and refresh-agent run by hand before they hand anything:
    /// each is the verb's own refusal (13), recorded in the agent's log, and the agent's worktree is as it was. Red where the
    /// command is taken to have written before the ledger took its line (AgentService.SeedLiveAsync, AgentService.TakingInAsync).
    /// </summary>
    /// <param name="verb">The verb.</param>
    [Theory]
    [InlineData("seed")]
    [InlineData("refresh")]
    public async Task ALedgerOfFoldsThatDoesNotRead_EndsASeedOrARefreshByHand_AsItsOwnRefusal_Recorded(string verb)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        File.WriteAllText(kit.Layout.FoldsFile, "no ledger\n");
        var shop = OrchestrationKit.Read(mine, Shop);
        var why = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.UpdateFolds(kit.Layout, _ => null));

        var refused = verb == "seed"
            ? await kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", empty: false, force: true, Token)
            : await kit.Harness.AgentService.RefreshAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", RefreshRequest.Under("src"), apply: true, Token);
        var said = $"Agent 'a1' of '{OrchestrationKit.Orchestrator}' was not {(verb == "seed" ? "seeded" : "refreshed")}: {ReportText.Sentence(why.Message)} Nothing was {(verb == "seed" ? "written" : "copied")}.";

        Assert.Equal((why.ExitCode, said), (refused.ExitCode, refused.Message));
        Assert.Equal(
            (verb == "seed" ? AgentService.SeedCommand : AgentService.RefreshCommand, why.ExitCode, said),
            kit.Harness.OrchestrationLog.Read(kit.Layout.LogFile("a1")) is [.., var last] ? (last.Command, last.ExitCode, last.Message) : default);
        Assert.Equal(shop, OrchestrationKit.Read(mine, Shop));
    }

    /// <summary>
    /// An agent that cannot be weighed, for a name it holds no record can keep, is seeded again all the same where a person
    /// forces it: any path it is handed may be its own change, so each is a doubt.
    /// </summary>
    [Fact]
    public async Task ASeedRunByHand_OfAnAgentThatCannotBeWeighed_IsADoubtAtAllItHandsOver()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        OrchestrationKit.Write(kit.Main, "added.txt", "another\n");
        await kit.Harness.StageAsync(mine, "\"docs/caf\\351.md\"", "bytes\n", Token);

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", empty: false, force: true, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal("another\n", OrchestrationKit.Read(mine, "added.txt"));
        Assert.Equal(["added.txt", "src/Planner.cs", "src/Shop.cs"], Assert.Single(items.Ledger.Moves).Paths);
    }

    /// <summary>
    /// A seed a person runs to finish an agent's making is no doubt at what it hands over: the agent has not worked, so a
    /// path its worktree holds and its seed does not name was handed to it by the making that stopped before it said so.
    /// </summary>
    [Fact]
    public async Task ASeedRunByHand_ThatFinishesAMaking_IsNoDoubt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(kit.Main, Planner, Answer);
        Edit(kit.Main, Pricer, Answer);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var seed = kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "a1")!;
        Assert.Equal(["src/Planner.cs", "src/Pricer.cs"], seed.Paths.Keys.Order(StringComparer.Ordinal));
        kit.Harness.OrchestrationStore.WriteSeed(
            kit.Layout,
            "a1",
            seed with { Paths = new Dictionary<string, string> { ["src/Planner.cs"] = seed.Paths["src/Planner.cs"] }, HandOverStopped = true });

        var seeded = await kit.Harness.AgentService.SeedAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", empty: false, force: true, Token);

        Assert.True(seeded.Succeeded, OrchestrationKit.Describe(seeded));
        Assert.Equal(OrchestrationKit.Read(kit.Main, Pricer), OrchestrationKit.Read(mine, Pricer));
        Assert.Equal(["src/Planner.cs", "src/Pricer.cs"], kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "a1")!.Paths.Keys.Order(StringComparer.Ordinal));
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout));
        await EachOwnsAsync(items, [], []);
    }

    /// <summary>
    /// The record of an agent a step made that is gone is a doubt of no one file, for what the agent changed is not known.
    /// None is one for an agent a step was only given the name of, nor for one that only reads, whether its record is
    /// there or is gone.
    /// </summary>
    [Fact]
    public async Task AnAgentWhoseRecordIsGone_IsADoubt_UnlessItWasNeverMadeOrOnlyReads()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        await kit.CreateReadingAgentAsync("a2");
        items.Record(
            ItemSteps.Making($"{ItemSteps.Two}.agent", "a3") with { State = nameof(FlowInstanceState.Running) },
            ItemSteps.Working($"{ItemSteps.Two}.review", "a2"),
            ItemSteps.Working($"{ItemSteps.Two}.audit", "a4"),
            ItemSteps.Working($"{ItemSteps.Two}.check", "a5") with { Made = "a5" });

        await EachOwnsAsync(items, [], []);

        kit.Harness.FileSystem.DeleteDirectory(kit.Layout.AgentDirectory("a1"));
        await EachOwnsAsync(items, ["doubt : what agent 'a1' changed is not known: its record is gone"], []);
    }

    /// <summary>
    /// An agent the steps of two items worked in, or a step of none, is nobody's to blame: what it holds counts for each
    /// item whose steps worked in it, before its fold and after, and no item is said to have made it.
    /// </summary>
    [Theory]
    [InlineData($"{ItemSteps.Two}.review", true)]
    [InlineData("final-review", false)]
    public async Task AnAgentMoreThanOneItemsStepsWorkedIn_IsNobodysToBlame(string also, bool ofTwo)
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        Assert.True(Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).OwnerKnown);
        items.Record(ItemSteps.Working(also, "a1"));
        string[] two = ofTwo ? [Ranked] : [];

        await EachOwnsAsync(items, [Ranked], two);
        Assert.False(Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).OwnerKnown);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, [Ranked], two);
        Assert.False(Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).OwnerKnown);
    }

    /// <summary>
    /// What an agent folded while its work was one item's is that item's alone, and known to be, though a step of another
    /// item works in the agent after: only what it holds from then on counts for both, and is nobody's to blame.
    /// </summary>
    [Fact]
    public async Task WhatAnAgentFoldedForOneItem_IsThatItems_ThoughAnothersStepWorksInItAfter()
    {
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        items.Record(ItemSteps.Working($"{ItemSteps.Two}.review", "a1"));
        Edit(mine, Pricer, Answer);

        await EachOwnsAsync(items, [Ranked, Priced], [Priced]);
        Assert.Equal([("Planner.Rank", true), ("Pricer.Price", false)], (await items.ChangesAsync(ItemSteps.One)).Declarations.Select(node => (node.Name, node.OwnerKnown)));
    }

    /// <summary>
    /// What leaves its agent while the item's changes are asked for - to a fold, or to a refresh that takes it in - is told
    /// all the same: by what recorded it alone where that went through before the agent was weighed, and by both after.
    /// </summary>
    /// <param name="refresh">Whether a refresh takes it in, rather than a fold.</param>
    /// <param name="weighed">Whether that goes through once the agent was weighed, rather than before.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WhatLeavesItsAgentWhileItIsAskedFor_IsToldAllTheSame(bool refresh, bool weighed)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Planner, Answer);

        if (refresh)
        {
            Edit(kit.Main, Planner, Answer);
        }

        async Task TakeAsync()
        {
            if (refresh)
            {
                var refreshed = await items.RefreshAsync($"{ItemSteps.One}.catch-up", "a1");
                Assert.True(refreshed.Passed, refreshed.Error);
            }
            else
            {
                await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
            }
        }

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true, agents: AsItWeighs(kit, weighed, TakeAsync));

        var taken = refresh ? "m1" : "f1";
        string?[] folds = weighed ? [taken, null] : [taken];
        Assert.Equal(folds.Select(fold => ("Planner.Rank", fold)), changes.Declarations.Select(node => (node.Name, node.Fold)));
        Assert.Equal(folds, changes.Sides.Select(sides => sides.Fold));
        Assert.Empty(changes.Doubts);
    }

    /// <summary>
    /// A step of another item that begins in an agent while what it changed is asked for, before it is weighed, may have
    /// made some of what is weighed: nobody is said to have made it.
    /// </summary>
    [Fact]
    public async Task AStepThatBeginsInAnAgentWhileItsChangeIsAskedFor_LeavesItNobodysToBlame()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Planner, Answer);

        // The engine tells of the step as it starts it; what the one that asks was handed is a reading from before.
        var told = items.Items;

        Task BeginAsync()
        {
            told.Names($"{ItemSteps.Two}.review", "a1", made: null, makes: false);
            return Task.CompletedTask;
        }

        var changes = await items.ChangesAsync(ItemSteps.One, sides: true, agents: AsItWeighs(kit, weighed: false, BeginAsync), told: told.Now());

        Assert.False(Assert.Single(changes.Declarations).OwnerKnown);
        Assert.False(Assert.Single(changes.Sides).OwnerKnown);
    }

    /// <summary>
    /// A redo or an undo of a work item runs in another instance of its group - one that visits the item again in its
    /// place, or a new one, with a new agent, that its record says carries it on - and what it changes is the same item's:
    /// asked by any of the three, all of it is told as the item that first carried it, and as its own. Another item of the
    /// group is no part of it.
    /// </summary>
    [Fact]
    public async Task AnItemCarriedOnByOtherInstances_OwnsAllTheyChanged()
    {
        const string Again = "rounds#2.items[0]";
        const string Piece = "rounds#3.items[1]";
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        items.Record(ItemSteps.Group(ItemSteps.One, "plan"), ItemSteps.Group(ItemSteps.Two, "price"));
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        var theirs = await items.AgentAsync(ItemSteps.Two, "a2");
        Edit(mine, Planner, Answer);
        Edit(theirs, Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");

        items.Record(ItemSteps.Group(Again, "plan", pieceOf: "u1", againOf: ItemSteps.One, carriesOn: ItemSteps.One), ItemSteps.Working($"{Again}.implement", "a1"));
        Edit(mine, Planner, FirstOfPlan);
        await items.FoldAsync($"{Again}.fold", "a1");
        items.Record(ItemSteps.Group(Piece, "plan", pieceOf: "u2", carriesOn: Again));
        var fresh = await items.AgentAsync(Piece, "a3");
        Edit(fresh, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));

        string[] plan = [Planned, Ranked, "changed Shop.Open | src/Shop.cs"];
        await EachOwnsAsync(items, plan, [Priced]);
        Assert.Equal(plan, await items.SaidAsync($"{Again}.implement"));
        Assert.Equal(plan, await items.SaidAsync($"{Piece}.agent"));
        Assert.Equal(ItemSteps.One, (await items.ChangesAsync(Piece)).Item);
        await EachIsKnownAsync(items);

        await items.DeleteAsync($"{Piece}.delete", "a3");
        await EachOwnsAsync(items, plan, [Priced]);
    }

    /// <summary>
    /// Work a plan update adds is an item of its own though one that ended is named alike, and each owns what it changed
    /// alone: the second's agent was handed the first's work, and owns none of it. A redo of the second is the second's,
    /// and no part of the first.
    /// </summary>
    [Fact]
    public async Task WorkAddedUnderAnEndedItemsName_IsAnItemOfItsOwn_AndItsRedoIsThatItems()
    {
        const string Added = "rounds#2.items[0]";
        const string Redone = "rounds#3.items[0]";
        const string Opened = "changed Shop.Open | src/Shop.cs";
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        items.Record(ItemSteps.Group(ItemSteps.One, "plan"));
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        items.Record(ItemSteps.Group(Added, "plan", pieceOf: "u1", carriesOn: Added));
        var added = await items.AgentAsync(Added, "a2");
        Edit(added, Planner, FirstOfPlan);
        await items.FoldAsync($"{Added}.fold", "a2");
        Edit(added, Shop, ("Pricer.Price()", "Pricer.Price() + 1"));

        Assert.Equal([Ranked], await items.SaidAsync(ItemSteps.One));
        Assert.Equal([Planned, Opened], await items.SaidAsync(Added));

        items.Record(ItemSteps.Group(Redone, "plan", pieceOf: "u2", carriesOn: Added));
        Edit(await items.AgentAsync(Redone, "a3"), Pricer, Answer);

        Assert.Equal([Ranked], await items.SaidAsync($"{ItemSteps.One}.fold"));
        Assert.Equal([Planned, Priced, Opened], await items.SaidAsync($"{Added}.fold"));
        Assert.Equal([Planned, Priced, Opened], await items.SaidAsync(Redone));
        Assert.Equal((ItemSteps.One, Added, Added), ((await items.ChangesAsync(ItemSteps.One)).Item, (await items.ChangesAsync(Added)).Item, (await items.ChangesAsync(Redone)).Item));
        Assert.All((await items.ChangesAsync(ItemSteps.One)).Declarations.Concat((await items.ChangesAsync(Added)).Declarations), node => Assert.True(node.OwnerKnown, node.Name));
    }

    /// <summary>
    /// An earlier release did not record whether a piece of an update was work added under a name an item had, or that
    /// item's work done again, and visited that item again for either: the two are one item, so each is tested for what
    /// both changed, and nobody is said to have made any of it - by what a fold recorded before the second began too. One
    /// whose name no other has is its own, and so is one that carries no piece, such as an item of a later round, whatever
    /// its name: what each changed is known to be its own.
    /// </summary>
    /// <param name="againOf">The instance the second visits again; null where it visits none.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(ItemSteps.One)]
    public async Task TwoItemsAnEarlierReleaseDidNotTellApart_AreOne_AndNobodyIsSaidToHaveMadeItsChanges(string? againOf)
    {
        const string Alike = "rounds#2.items[0]";
        const string Fresh = "rounds#2.items[1]";
        const string Later = "rounds#3.items[0]";
        string[] both = [Ranked, "changed Shop.Open | src/Shop.cs"];
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        items.Record(ItemSteps.Group(ItemSteps.One, "plan"), ItemSteps.Group(ItemSteps.Two, "price"));
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Planner, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Assert.True(Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations).OwnerKnown);

        items.Record(ItemSteps.Group(Alike, "plan", pieceOf: "u1", againOf: againOf), ItemSteps.Group(Fresh, "fresh", pieceOf: "u1"));
        Edit(await items.AgentAsync(Alike, "a3"), Shop, ("Pricer.Price()", "Pricer.Price() + 1"));
        Edit(await items.AgentAsync(Fresh, "a4"), Pricer, Answer);
        items.Record(ItemSteps.Group(Later, "price"));
        Edit(await items.AgentAsync(Later, "a2"), Planner, FirstOfPlan);

        await EachOwnsAsync(items, both, []);
        Assert.Equal(both, await items.SaidAsync(Alike));
        Assert.Equal([Priced], await items.SaidAsync(Fresh));
        Assert.True(Assert.Single((await items.ChangesAsync(Fresh)).Declarations).OwnerKnown);
        Assert.Equal([Planned], await items.SaidAsync(Later));
        Assert.True(Assert.Single((await items.ChangesAsync(Later)).Declarations).OwnerKnown);

        var changes = await items.ChangesAsync(Alike, sides: true);
        Assert.Equal(ItemSteps.One, changes.Item);
        Assert.All(changes.Declarations, node => Assert.False(node.OwnerKnown, node.Name));
        Assert.Equal([("src/Planner.cs", false), ("src/Shop.cs", false)], changes.Sides.Select(sides => (sides.Path, sides.OwnerKnown)));
        Assert.Empty(changes.Doubts);
    }

    /// <summary>An agent's deletion folds its work and takes its worktree: what its fold recorded is all that tells it, and tells the same.</summary>
    [Fact]
    public async Task WhatADeletionsFoldTook_IsTold_OnceTheAgentIsGone()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);

        await items.DeleteAsync($"{ItemSteps.One}.delete", "a1");

        Assert.Equal(AgentStates.Deleted, kit.Record("a1").State);
        await EachOwnsAsync(items, [Ranked], []);
        await EachIsKnownAsync(items);
    }

    /// <summary>
    /// What is read to tell an item's changes grows with that item's changes alone: no record of another item's fold is
    /// opened - one of an agent the item's steps worked in too is, whoever folded it. What a fold's write wrote down is not
    /// where none was cut off.
    /// </summary>
    [Fact]
    public async Task AnotherItemsRecords_AreNotRead_ButThoseOfAnAgentTheItemWorkedIn()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Planner, Answer);
        Edit(await items.AgentAsync(ItemSteps.Two, "a2"), Pricer, Answer);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2");
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        string[] records = [kit.Layout.OwnChangesFile("f1"), kit.Layout.OwnChangesFile("f2")];
        Assert.True(File.Exists(kit.Layout.FoldWritesFile("f1")));

        async Task<IEnumerable<string>> ReadAsync()
        {
            var files = new OpenedFileSystem(kit.Harness.FileSystem);
            var changes = new ItemChanges(
                new OrchestrationStore(files, kit.Harness.Output),
                kit.Harness.AgentService,
                kit.Harness.CodebaseGraph,
                kit.Harness.GitClient,
                files,
                kit.Harness.FilePermissions,
                kit.Harness.Output);

            Assert.Equal("Planner.Rank", Assert.Single((await changes.OfAsync(items.Place(), context, ItemSteps.One, items.Items, reach: false, sides: false, Token))!.Declarations).Name);
            Assert.DoesNotContain(files.OpenedFiles, file => file == kit.Layout.FoldWritesFile("f1") || file == kit.Layout.FoldWritesFile("f2"));
            return records.Where(files.OpenedFiles.Contains);
        }

        Assert.Equal([records[0]], await ReadAsync());

        items.Record(ItemSteps.Working($"{ItemSteps.One}.look", "a2"));
        Assert.Equal(records, await ReadAsync());
    }

    /// <summary>
    /// A step of no item has no changes of its own: what it works over is every item's, and it is told nothing rather than
    /// an empty answer; an item, and a step of one, has. Whether a step has any is one rule: what is told of it, what says
    /// beforehand whether any is, and whether a test step under <c>changes</c> asks for them say one thing.
    /// </summary>
    [Theory]
    [InlineData("final-review", false)]
    [InlineData("rounds#1.audit", false)]
    [InlineData(ItemSteps.One, true)]
    [InlineData(ItemSteps.One + ".verify", true)]
    public async Task AStepOfNoItem_HasNoChangesOfItsOwn(string instance, bool has)
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromChanges };
        var run = new FlowStepRun(step, instance, 1, FlowValue.Missing, null, null, [], Substitute.For<IFlowRunEvents>()) { Held = SpeltRun.HeldOf(items.Place()) };

        Assert.Equal(
            (has, has, has),
            (await kit.Harness.ItemChanges.OfAsync(items.Place(), context, instance, run.Items, reach: true, sides: true, Token) is not null, ItemChanges.HasOwn(run.Ids, instance), run.AsksItsChanges));
    }

    /// <summary>
    /// The apply is held to the content its changes were told from, not only to its paths: an agent that goes on changing
    /// a file between the dry run and the apply is weighed again, as often as it does - another content of the same path
    /// never reads as trees come round - and what is recorded is what was folded. Red where the apply is held to the paths
    /// alone: the same one is written, and the last edit is told by nothing.
    /// </summary>
    [Fact]
    public async Task AFoldWhoseAgentChangedTheSamePathAgain_IsWeighedAgain_AndToldWhole()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, Answer);
        var agents = AsItFolds(kit, () => Edit(mine, Planner, FirstOfPlan), () => Edit(mine, Planner, LastOfPlan));

        var folded = await items.Folding(agents).RunAsync(items.Run($"{ItemSteps.One}.fold", "a1", new WorkflowStep { Name = "fold", Type = "fold", Of = "made" }), Token);

        Assert.True(folded.Passed, folded.Error);
        Assert.Equal(
            [("f1", FlowFoldEntry.Refused), ("f2", FlowFoldEntry.Refused), ("f3", FlowFoldEntry.Applied)],
            items.Ledger.Folds.Select(fold => (fold.Id, fold.State)));
        await EachOwnsAsync(items, [Planned, Ranked], []);

        var after = File.ReadAllText(Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides).After!.File);
        Assert.Equal(OrchestrationKit.Read(kit.Main, Planner), after);
        Assert.Contains(LastOfPlan.To, after, StringComparison.Ordinal);
    }

    /// <summary>
    /// The apply is held to what the rows change in a registry too: one that goes on changing between the dry run and the
    /// apply is weighed again, as often as it does, and both its sides are those the rows were applied to.
    /// </summary>
    [Fact]
    public async Task AFoldWhoseRegistryChangedAgain_IsWeighedAgain_AndItsSidesAreThoseItsRowsWereAppliedTo()
    {
        const string Registry = AnchorSettings.DefaultPendingAnchorsPath;
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        FileRow(kit, "a1");

        void Note(string note) => OrchestrationKit.Write(kit.Main, Registry, $"<!-- {note} -->\n{OrchestrationKit.Read(kit.Main, Registry)}");

        var agents = AsItFolds(kit, () => Note("one"), () => Note("two"));
        var step = new WorkflowStep { Name = "fold", Type = "fold", Of = "made", Allow = new FlowAllow([], new FlowList([Row], null), [], null, []) };

        var folded = await items.Folding(agents).RunAsync(items.Run($"{ItemSteps.One}.fold", "a1", step), Token);

        Assert.True(folded.Passed, folded.Error);
        Assert.Equal(
            [("f1", FlowFoldEntry.Refused), ("f2", FlowFoldEntry.Refused), ("f3", FlowFoldEntry.Applied)],
            items.Ledger.Folds.Select(fold => (fold.Id, fold.State)));

        var sides = Assert.Single((await items.ChangesAsync(ItemSteps.One, sides: true)).Sides);
        Assert.StartsWith("<!-- two -->\n<!-- one -->\n", File.ReadAllText(sides.Before!.File), StringComparison.Ordinal);
        Assert.Equal((Registry, OrchestrationKit.Read(kit.Main, Registry)), (sides.Path, File.ReadAllText(sides.After!.File)));
    }

    /// <summary>
    /// A file no declaration tells is told by its path, with why: one that declares nothing, one that is not text, one
    /// added or removed whole, one changed outside every declaration - and the anchor registry the rows the agent filed
    /// change, which its fold writes and no one edits, and whose section the rows go in is told changed, as any file's
    /// declarations are. Each is the same unfolded and folded.
    /// </summary>
    [Fact]
    public async Task AFileNoDeclarationTells_IsToldByItsPath_WithWhy()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, "a.txt", ("one", "two"));
        File.Delete(Path.Combine(mine, "b.txt"));
        File.WriteAllBytes(Path.Combine(mine, "data.bin"), [0, 1, 2, 3, 0, 255]);
        Edit(mine, Planner, ("public static class Planner", "// What plans.\npublic static class Planner"));
        FileRow(kit, "a1");
        (string, string, string, string)[] files =
        [
            ($"{AnchorSettings.DefaultPendingAnchorsPath}", CodeChanges.Changed, FlowOwnFile.Rows, "the rows the agent filed change it"),
            ("a.txt", CodeChanges.Changed, CodeFileChanges.Undeclared, "it declares nothing"),
            ("b.txt", CodeChanges.Removed, CodeFileChanges.Whole, "the whole file was removed"),
            ("data.bin", CodeChanges.Added, CodeFileChanges.Binary, "it is not text"),
            ("src/Planner.cs", CodeChanges.Changed, CodeFileChanges.Outside, "lines no changed declaration holds changed"),
        ];

        async Task<IEnumerable<(string, string, string, string)>> FilesAsync()
            => (await items.ChangesAsync(ItemSteps.One)).Files.Select(file => (file.Path, file.Change, file.Kind, file.Why)).OrderBy(file => file.Path, StringComparer.Ordinal);

        async Task<IEnumerable<(string, string, string, string?)>> DeclaredAsync()
            => (await items.ChangesAsync(ItemSteps.One)).Declarations.Select(node => (node.Path, node.Kind, node.Change, node.Fold));

        Assert.Equal(files, await FilesAsync());
        Assert.Equal([(AnchorSettings.DefaultPendingAnchorsPath, CodeNodeKinds.Section, CodeChanges.Changed, (string?)null)], await DeclaredAsync());

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", new FlowAllow([], new FlowList([Row], null), [], null, []));

        Assert.Equal(files, await FilesAsync());
        Assert.Equal([(AnchorSettings.DefaultPendingAnchorsPath, CodeNodeKinds.Section, CodeChanges.Changed, (string?)"f1")], await DeclaredAsync());
        Assert.All((await items.ChangesAsync(ItemSteps.One)).Files, file => Assert.Equal((true, "f1"), (file.OwnerKnown, file.Fold)));
    }

    /// <summary>
    /// The registry an item's rows change is a change its fold brings into the tree, compared as any file is: the section
    /// the rows go in is told changed, and what the change changed was before it is kept with the fold's, so the graph
    /// follows it past the fold - never a change nothing says the before of. Red where a fold leaves its rows out of the
    /// compare.
    /// </summary>
    [Fact]
    public async Task TheRegistryAnItemsRowsChange_IsComparedAsAnyFile_AndKeptAmongWhatWasBefore()
    {
        const string Registry = AnchorSettings.DefaultPendingAnchorsPath;
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        FileRow(kit, "a1");

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", new FlowAllow([], new FlowList([Row], null), [], null, []));

        var folded = await items.ChangesAsync(ItemSteps.One);
        var section = Assert.Single(folded.Declarations);
        var kept = Assert.Single(folded.Before);
        List<GraphAffecting> changes = [new GraphAffecting(Registry) { Id = section.Id, Part = GraphAffecting.Own }];

        Assert.Equal((Registry, CodeNodeKinds.Section, CodeChanges.Changed, "f1"), (section.Path, section.Kind, section.Change, section.Fold));
        Assert.Equal(("f1", (string?)null), (kept.Fold, kept.Unheld));
        Assert.NotNull(kept.Before);
        Assert.Equal(changes, kept.Before.Changes.Select(was => was.Change));

        var view = new CodebaseGraphQueries((await kit.Harness.CodebaseGraph.CheckAsync(BaseSync(kit), [], Token)).Read);
        Assert.DoesNotContain(CodebaseAffected.Of(view, changes, [kept.Before]).Doubts, doubt => doubt.Kind == GraphAffectedDoubts.Unheld);
    }

    /// <summary>
    /// What the rows an item filed changed was before them is told between the registry as the main tree held it when they
    /// were weighed and as they leave it - never as the agent's worktree holds it, which no row is filed in and which holds
    /// what the agent's base did: here the main tree's registry took a section of its own and another item's row since, and
    /// this item's row changes a cell of it. The section it changes tells no lines, unfolded or folded, for those are the
    /// main tree's file's. Red where the view after the changes is the worktree's, which holds no such section.
    /// </summary>
    [Fact]
    public async Task WhatAnItemsRowsChangedWasBefore_IsToldOfTheRegistryAsTheMainTreeHeldIt_AndAsTheyLeaveIt()
    {
        var (added, changed) = (new FlowAllow([], new FlowList([Row], null), [], null, []), new FlowAllow([], null, [], null, []));
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        _ = await items.AgentAsync(ItemSteps.One, "a1");

        // Since the agent's base, the main tree's registry took a section of its own, which the agent's worktree never holds,
        // and another item's row.
        Edit(kit.Main, AnchorSettings.DefaultPendingAnchorsPath, ("## Anchors", "## Since\n\nWhat the main tree took after the agent's base.\n\n## Anchors"));
        await kit.Harness.CommitAllAsync(kit.Main, "a section since", Token);
        _ = await items.AgentAsync(ItemSteps.Two, "a2");
        FileRow(kit, "a2");
        await items.FoldAsync($"{ItemSteps.Two}.fold", "a2", added);

        // A cell's text kept word for word, and more after it: no stored text is lost.
        kit.FileRow("a1", Row, new Dictionary<string, string>
        {
            ["status"] = "open",
            ["priority"] = "P2",
            ["trigger"] = "something the agent found",
            ["closing"] = "the fix and another one",
            ["cross-refs"] = "a.txt",
        });

        var unfolded = await items.ChangesAsync(ItemSteps.One);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        var then = new CodebaseGraphQueries((await kit.Harness.CodebaseGraph.CheckAsync(BaseSync(kit), [], Token)).Read);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1", changed);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        var now = new CodebaseGraphQueries((await kit.Harness.CodebaseGraph.CheckAsync(BaseSync(kit), [], Token)).Read);
        var folded = await items.ChangesAsync(ItemSteps.One);
        var kept = Assert.Single(folded.Before, before => before.Fold == "f2");

        Assert.Equal([(AnchorSettings.DefaultPendingAnchorsPath, CodeNodeKinds.Section, CodeChanges.Changed)], unfolded.Declarations.Select(node => (node.Path, node.Kind, node.Change)));
        Assert.All(unfolded.Declarations.Concat(folded.Declarations), node => Assert.Empty(node.Lines));
        Assert.NotNull(kept.Before);
        Assert.Equal(Json(CodebaseAffected.Before(then, now, [.. kept.Before.Changes.Select(was => was.Change)])), Json(kept.Before));

        static string Json(GraphBefore made) => System.Text.Json.JsonSerializer.Serialize(made, DssHarness.Core.FileSystem.JsonStateFile.Options);
    }

    /// <summary>
    /// A registry an item's rows change whose sides cannot be compared - the main tree's file moved on once the rows were
    /// weighed against it - is a doubt at its path, with why, as any file of the agent's is: what it changed is not known,
    /// so none of its sections is told, and it is never passed over. Red where a registry not compared is left untold.
    /// </summary>
    [Fact]
    public async Task ARegistryWhoseSidesCannotBeCompared_IsADoubtAtItsPath_WithWhy()
    {
        const string Registry = AnchorSettings.DefaultPendingAnchorsPath;
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        FileRow(kit, "a1");
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var held = OwnContents.In(context.Layout.MainCheckoutRoot, Registry);
        var weighedAs = new List<string>();

        // Each weighing reads the registry as it stands, and the main tree moves it on once it is weighed.
        var agents = Substitute.For<IAgentService>();
        _ = agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            weighedAs.Add(FileContentHash.Of(File.ReadAllBytes(held)));
            var answered = await kit.Harness.AgentService.FoldAsync(call.Arg<FoldAgentRequest>(), call.Arg<CancellationToken>());
            OrchestrationKit.Write(kit.Main, Registry, $"<!-- moved on -->\n{OrchestrationKit.Read(kit.Main, Registry)}");
            return answered;
        });

        var changes = await items.ChangesAsync(ItemSteps.One, agents: agents);
        var now = FileContentHash.Of(File.ReadAllBytes(held));

        Assert.Empty(changes.Declarations);
        Assert.Equal(
            [
                new ItemDoubt(
                    Registry,
                    $"as it was before the change, it could not be read as it was weighed: '{held}' holds other content now than when it was measured - SHA-256 {now}, where it was {weighedAs[^1]} - so it was not copied",
                    null,
                    "a1"),
            ],
            changes.Doubts);
    }

    /// <summary>
    /// What no record could keep is one doubt of all the agent changed, so its fold's record is one that reads and its fold
    /// goes on; and so is a plan that does not say what it weighed as the agent's own, which is never nothing.
    /// </summary>
    [Fact]
    public async Task WhatNoRecordCouldKeep_OrNoPlanSays_IsADoubtOfAllOfIt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await items.AgentAsync(ItemSteps.One, "a1");
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        async Task<FlowOwnChanges> ToldAsync(IReadOnlyList<AgentOwnPath>? own)
            => await kit.Harness.ItemChanges.TellAsync(items.Place(), context, $"{ItemSteps.One}.fold", items.Items, "a1", new AgentPlanned([], [], [], [], null) { Own = own }, Token);

        var unkept = await ToldAsync([AgentOwnPath.NotRead("a.txt", "it is elsewhere"), AgentOwnPath.NotRead("/b.txt", "it is elsewhere")]);

        Assert.Equal(
            [new FlowOwnDoubt(null, "what it changed cannot be kept: a path in doubt, '/b.txt', is not a path relative to the tree, spelt with forward slashes")],
            unkept.Doubts);
        Assert.Equal((null, ItemSteps.One), (unkept.Problem(), unkept.Owner));
        Assert.Equal([new FlowOwnDoubt(null, "its fold did not say what it weighed as the agent's own")], (await ToldAsync(null)).Doubts);
    }

    /// <summary>Whether a file can be run is a change of the file itself, where the platform keeps it.</summary>
    [Fact]
    public async Task WhetherAFileCanBeRun_IsAChangeOfItsOwn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");
        using var temp = new TempDirectory();
        var (_, items) = await ReadyAsync(temp);
        var mine = Path.Combine(await items.AgentAsync(ItemSteps.One, "a1"), "a.txt");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(mine, File.GetUnixFileMode(mine) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }

        await EachOwnsAsync(items, ["changed mode | a.txt"], []);

        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        await EachOwnsAsync(items, ["changed mode | a.txt"], []);
    }

    /// <summary>
    /// A link put on the way to an agent's file after the fold weighed it, as the write copies the file into the main tree,
    /// writes nothing: the file it leads to is never read, though it holds the very same bytes, and the fold says why.
    /// </summary>
    [Fact]
    public async Task ALinkPutOnTheWayToAnAgentsFileAfterItWasWeighed_AsTheWriteCopiesItIn_WritesNothing()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        OrchestrationKit.Write(mine, "docs/new.md", "mine\n");
        outside.WriteFile("new.md", "mine\n");
        var (intent, planned) = await IntendAsync(kit, items, $"{ItemSteps.One}.fold", "a1");

        // The apply weighs the file first; the link stands before the open after that, the one that copies it in.
        var linking = new LinkedAtOpening(kit.Harness.FileSystem, Path.Combine(mine, "docs"), outside.Path, at: 2);
        var applied = await kit.Harness.Agents(linking, kit.Harness.AnchorRegistryService).FoldAsync(
            Request(kit, "a1", apply: true) with { Expected = planned, Intent = new FoldIntent(kit.Harness.FoldLedger, kit.Layout, intent) },
            Token);

        Assert.False(applied.Outcome.Succeeded, OrchestrationKit.Describe(applied.Outcome));
        Assert.Contains("link", OrchestrationKit.Describe(applied.Outcome), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(kit.Main, "docs/new.md")));
    }

    /// <summary>
    /// A declaration's lines are told of what the agent holds unfolded alone, and kept in no record; each of an item's
    /// changes carries its fold, and one changed by two folds is there for each.
    /// </summary>
    [Fact]
    public async Task EachChange_CarriesItsFold_AndItsLinesOnlyWhileItIsUnfolded()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, FirstOfPlan);
        var unfolded = Assert.Single((await items.ChangesAsync(ItemSteps.One)).Declarations);
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        Edit(mine, Planner, LastOfPlan);

        var changes = (await items.ChangesAsync(ItemSteps.One)).Declarations;

        Assert.Equal(((string?)null, "a1"), (unfolded.Fold, unfolded.Agent));
        Assert.Equal([new CodeLineHunk(5, 1, 1, 5)], unfolded.Lines);
        Assert.Equal([((string?)"f1", 0), (null, 1)], changes.Select(node => (node.Fold, node.Lines.Count)));
        Assert.All(changes, node => Assert.Equal((unfolded.Id, CodeNodeKinds.Member, unfolded.Parent), (node.Id, node.Kind, node.Parent)));
        Assert.DoesNotContain("lines", File.ReadAllText(kit.Layout.OwnChangesFile("f1")), StringComparison.Ordinal);
    }

    /// <summary>
    /// An item's ask in a run that graphs no codebase leaves every leg whole, saying why - its units named for it kept - and
    /// reads no view: what its changes changed was before them is not asked either.
    /// </summary>
    [Fact]
    public async Task AnItemsAsk_InARunWithNoGraph_LeavesEveryLegWhole_ReadingNoView()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Pricer, Answer);
        var (graph, affected) = Asking(kit, viewless: false);
        var named = new AffectedNamed("CartTests", AffectedNamers.Plan);
        var own = await items.ChangesAsync(ItemSteps.One);

        var ask = await affected.AskAsync(items.Place(), await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), ItemSteps.One, items.Items, null, "cart", [named], Token);

        Assert.NotNull(ask);
        var doubt = Assert.Single(ask.Answer.Doubts);
        Assert.Equal(
            (own.Item, "cart", named, AffectedDoubtKinds.NoGraph, "the run graphs no codebase, so nothing says which tests its changes reach", true),
            (ask.Item, ask.Name, Assert.Single(ask.Named), doubt.Kind, doubt.Why, doubt.Unbounded));
        Assert.Equal([false], graph.Reach.Distinct());
        Assert.Empty(graph.Viewed);
    }

    /// <summary>Memory that runs out as an item's sides are compared ends its ask with it: never a doubt of each file, which chooses no test.</summary>
    [Fact]
    public async Task AnItemsAsk_WhereMemoryRunsOut_EndsWithIt_AndSaysNoDoubt()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Pricer, Answer);
        var (graph, affected) = Asking(kit, viewless: false);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        graph.Short = true;

        await Assert.ThrowsAsync<OutOfMemoryException>(() => affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, null, "cart", [], Token));
    }

    /// <summary>
    /// An item's ask in a run whose graph holds no view of the tree its tests run in leaves every leg whole, naming that
    /// tree - the main one, or an agent's worktree - and what its changes changed was before them is asked.
    /// </summary>
    [Fact]
    public async Task AnItemsAsk_WithNoViewOfItsTree_LeavesEveryLegWhole_NamingTheTree()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Pricer, Answer);
        var (graph, affected) = Asking(kit, viewless: true);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        var main = await affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, null, "cart", [], Token);
        var agents = await affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, "a1", "cart", [], Token);

        Assert.Equal(
            [
                "noGraph the graph holds no view of the main tree, so nothing says which tests its changes reach True",
                "noGraph the graph holds no view of agent 'a1''s worktree, so nothing says which tests its changes reach True",
            ],
            new[] { main, agents }.Select(ask => Assert.Single(ask!.Answer.Doubts)).Select(doubt => $"{doubt.Kind} {doubt.Why} {doubt.Unbounded}"));
        Assert.Equal([true], graph.Reach.Distinct());
        Assert.Equal([null, "a1"], graph.Viewed);
    }

    /// <summary>
    /// An item's ask in a run with a graph is what its changes reach over the view of its tree, each of its changes asked
    /// of, what each was before them asked too; a part whose record says what it changed was before it could not be told
    /// is said with its fold, and each of that part's changes is held in doubt. The read the answer is made from is let go as
    /// it is given: no hold of the process stays named among the graph's. Red where the ask keeps its read past its answer.
    /// </summary>
    [Fact]
    public async Task AnItemsAsk_InARunWithAGraph_IsWhatItsChangesReach_WithEachPartThatCouldNotSayWhatWasBefore()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        var mine = await items.AgentAsync(ItemSteps.One, "a1");
        Edit(mine, Planner, (Rank, string.Empty));
        await items.FoldAsync($"{ItemSteps.One}.fold", "a1");
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        Edit(mine, Pricer, Answer);
        var (graph, affected) = Asking(kit, viewless: false);
        var own = await items.ChangesAsync(ItemSteps.One);

        var ask = await affected.AskAsync(items.Place(), await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), ItemSteps.One, items.Items, null, "cart", [], Token);

        Assert.NotNull(ask);
        Assert.Equal([new AffectedUnheld("the run has no codebase graph") { Fold = "f1" }], ask.Unheld);
        Assert.Equal(own.Declarations.Select(node => node.Id).Distinct().Order(StringComparer.Ordinal), ask.Answer.Changes.Select(change => change.Id).Order(StringComparer.Ordinal));
        Assert.Equal(
            own.Declarations.Where(node => node.Fold == "f1").Select(node => node.Id).Distinct(),
            ask.Answer.Doubts.Where(doubt => doubt.Kind == GraphAffectedDoubts.Unheld).Select(doubt => doubt.Id));
        Assert.DoesNotContain(ask.Answer.Doubts, doubt => doubt.Kind == AffectedDoubtKinds.NoGraph);
        Assert.Equal([true], graph.Reach.Distinct());
        Assert.Equal([null], graph.Viewed);
        Assert.Empty(Directory.EnumerateFiles(kit.Layout.GraphSyncsDirectory));
    }

    /// <summary>
    /// An item's ask over a view that owes a sync - an agent's write the sync after it could not take, as the run's sync log
    /// says - holds each place the view owes in doubt beside the item's own changes, naming why - a file it owes a change of
    /// the file, as every doubt of a file is, whose before no part told, so held unheld too, and, where no project builds it, a leg of its language whole - and the whole tree after a
    /// runner that writes it as a doubt no project bounds; another view's debts are not its own. Once a whole sync of the
    /// view goes through it owes nothing, and the ask is what it was before.
    /// </summary>
    [Fact]
    public async Task AnItemsAsk_OverAViewThatOwesASync_HoldsWhatItOwesInDoubt_UntilAWholeSyncOfItGoesThrough()
    {
        using var temp = new TempDirectory();
        var (kit, items) = await ReadyAsync(temp);
        Edit(await items.AgentAsync(ItemSteps.One, "a1"), Pricer, Answer);
        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        var (_, affected) = Asking(kit, viewless: false);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        const string Wrote = "create_file wrote 'src/Shop.cs', and the view was not synced after it: the disk is full";
        const string Ran = "run_runner may have written anywhere in the tree, and the view was not synced after it: git could not list the tree";
        static string Said(AffectedDoubt doubt) => $"{doubt.Kind}|{doubt.Path}|{doubt.Why}";

        var before = (await affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, null, "cart", [], Token))!.Answer.Doubts.Select(Said).ToList();
        kit.Harness.OrchestrationStore.AppendGraphSync(kit.Layout, new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, CodebaseGraphService.BaseView, "s1:create_file", 0, 0, 0, 0, 0, 0) { Failed = Wrote, Owed = ["src/Shop.cs"] });
        kit.Harness.OrchestrationStore.AppendGraphSync(kit.Layout, new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, "a2", "s2:create_file", 0, 0, 0, 0, 0, 0) { Failed = "create_file wrote 'src/Planner.cs', and the view was not synced after it: the disk is full", Owed = ["src/Planner.cs"] });
        kit.Harness.OrchestrationStore.AppendGraphSync(kit.Layout, new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, CodebaseGraphService.BaseView, "s1:run_runner", 0, 0, 0, 0, 0, 0) { Failed = Ran, Owed = [] });

        var doubts = (await affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, null, "cart", [], Token))!.Answer.Doubts;
        var owing = doubts.Select(Said).ToList();

        Assert.Equal(
            [
                $"{GraphAffectedDoubts.Lacking}|src/Shop.cs|changed csharp that could not be read is bound to nothing here, it changed, and no project file the graph reads says what is built on it, and nothing here tells what uses it: every test runs of a leg that builds csharp, or whose project's folder holds it, and of no other: what stopped it is said of each file",
                $"{GraphAffectedDoubts.Unheld}|src/Shop.cs|what reached it before is not known",
                $"{GraphAffectedDoubts.Untold}|src/Shop.cs|the view its tests are chosen over may not hold it as the tree does: {Wrote}",
                $"{GraphAffectedDoubts.Untold}||the view its tests are chosen over may hold none of the tree as it is: {Ran}",
            ],
            owing.Except(before, StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Empty(before.Except(owing, StringComparer.Ordinal));

        // The whole tree owed holds every test of every leg in doubt: no project bounds it.
        Assert.True(Assert.Single(doubts, doubt => doubt.Why.EndsWith(Ran, StringComparison.Ordinal)).Unbounded);

        _ = await kit.Harness.CodebaseGraph.SyncAsync(BaseSync(kit), Token);
        var synced = (await affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, null, "cart", [], Token))!.Answer.Doubts.Select(Said).ToList();

        Assert.Equal(before.Order(StringComparer.Ordinal), synced.Order(StringComparer.Ordinal));

        // A sync log that does not read says nothing of what the view holds: every test is in doubt, saying why.
        var lines = File.ReadAllLines(kit.Layout.GraphSyncFile);
        Assert.Contains("\"whole\":true", lines[^1], StringComparison.Ordinal);
        File.AppendAllText(kit.Layout.GraphSyncFile, lines[^1].Replace("\"whole\":true", "\"whole\":false", StringComparison.Ordinal) + "\n");
        var unread = (await affected.AskAsync(items.Place(), context, ItemSteps.One, items.Items, null, "cart", [], Token))!.Answer.Doubts;

        Assert.Equal(
            [$"{GraphAffectedDoubts.Untold}||what the view its tests are chosen over owes a sync cannot be told: '{kit.Layout.GraphSyncFile}' is the lines of the codebase graph's syncs, and does not read as one: line {lines.Length + 1}: it says its sync was not whole, which it says by leaving it out"],
            unread.Select(Said).Except(before, StringComparer.Ordinal));
        Assert.True(Assert.Single(unread, doubt => doubt.Why.StartsWith("what the view", StringComparison.Ordinal)).Unbounded);
    }

    /// <summary>The kit with sources of four files committed, and the steps of its two items.</summary>
    private static async Task<(OrchestrationKit Kit, ItemSteps Items)> ReadyAsync(TempDirectory temp, Func<IProcessRunner, IProcessRunner>? processes = null)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: processes);

        OrchestrationKit.Write(kit.Main, Planner, $$"""
            public static class Planner
            {
                public static int Plan()
                {
                    {{FirstOfPlan.From}}
                    var second = 2;
                    var third = 3;
                    var fourth = 4;
                    {{LastOfPlan.From}}
                    return first + second + third + fourth + fifth;
                }


            """ + Rank + "}\n");
        OrchestrationKit.Write(kit.Main, Pricer, $$"""
            public static class Pricer
            {
                public static int Price()
                {
                    {{Answer.From}}
                }
            }

            """);
        OrchestrationKit.Write(kit.Main, Shop, """
            public static class Shop
            {
                public static int Open() => Planner.Rank() + Pricer.Price();
            }

            """);
        OrchestrationKit.Write(kit.Main, Shapes, "public class Shape\n{\n    public virtual int Size() => 1;\n}\n\npublic class Square : Shape\n{\n    public override int Size() => 2;\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);

        return (kit, new ItemSteps(kit));
    }

    /// <summary>
    /// An item's ask over the kit, through a graph that says what it is asked (<see cref="Told"/>) and, where
    /// <paramref name="viewless"/>, holds no view.
    /// </summary>
    private static (Told Graph, ItemAffected Affected) Asking(OrchestrationKit kit, bool viewless)
    {
        var graph = new Told(kit.Harness.CodebaseGraph) { Viewless = viewless };
        var changes = new ItemChanges(kit.Harness.OrchestrationStore, kit.Harness.AgentService, graph, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Output);

        return (graph, new ItemAffected(changes, graph, kit.Harness.FileSystem, kit.Harness.OrchestrationStore));
    }

    /// <summary>The sync of the kit's base view as the run's steps ask it.</summary>
    private static CodebaseGraphSync BaseSync(OrchestrationKit kit)
        => new(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root, Rebuild: false, "test");

    /// <summary>Makes <paramref name="edit"/> in the file at <paramref name="path"/> of <paramref name="tree"/>, which must hold what it replaces.</summary>
    private static void Edit(string tree, string path, (string From, string To) edit)
    {
        var text = OrchestrationKit.Read(tree, path);

        Assert.Contains(edit.From, text, StringComparison.Ordinal);
        OrchestrationKit.Write(tree, path, text.Replace(edit.From, edit.To, StringComparison.Ordinal));
    }

    /// <summary>Files the row <see cref="Row"/> as agent <paramref name="agent"/>, one no registry holds.</summary>
    private static void FileRow(OrchestrationKit kit, string agent)
        => kit.FileRow(agent, Row, new Dictionary<string, string>
        {
            ["status"] = "open",
            ["priority"] = "P2",
            ["trigger"] = "something the agent found",
            ["closing"] = "the fix",
            ["cross-refs"] = "a.txt",
        });

    /// <summary>
    /// The kit's own weighing of an agent, but that <paramref name="meanwhile"/> is done as it is first asked for: before
    /// the agent is weighed, or after where <paramref name="weighed"/> says so.
    /// </summary>
    private static IAgentService AsItWeighs(OrchestrationKit kit, bool weighed, Func<Task> meanwhile)
    {
        var agents = Substitute.For<IAgentService>();
        var next = new Queue<Func<Task>>([meanwhile]);

        async Task MeanwhileAsync(bool now)
        {
            if (now && next.TryDequeue(out var done))
            {
                await done();
            }
        }

        _ = agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await MeanwhileAsync(!weighed);
            var answered = await kit.Harness.AgentService.FoldAsync(call.Arg<FoldAgentRequest>(), call.Arg<CancellationToken>());
            await MeanwhileAsync(weighed);
            return answered;
        });

        return agents;
    }

    /// <summary>The kit's own folds, but that each of <paramref name="moves"/> is made in its turn right before one applies.</summary>
    private static IAgentService AsItFolds(OrchestrationKit kit, params Action[] moves)
    {
        var agents = Substitute.For<IAgentService>();
        var next = new Queue<Action>(moves);

        _ = agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<FoldAgentRequest>();

            if (request.Apply && next.TryDequeue(out var move))
            {
                move();
            }

            return kit.Harness.AgentService.FoldAsync(request, call.Arg<CancellationToken>());
        });

        return agents;
    }

    /// <summary>
    /// The kit's own verbs, but that each of <paramref name="moves"/> is made in its turn right before a refresh, or a move
    /// of an agent's base, applies: where another moves a tree once a step weighed it.
    /// </summary>
    private static IAgentService Racing(OrchestrationKit kit, params Func<Task>[] moves)
    {
        var agents = Substitute.For<IAgentService>();
        var next = new Queue<Func<Task>>(moves);

        async Task MoveAsync(bool apply)
        {
            if (apply && next.TryDequeue(out var move))
            {
                await move();
            }
        }

        _ = agents.FoldAsync(Arg.Any<FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => kit.Harness.AgentService.FoldAsync(call.Arg<FoldAgentRequest>(), call.Arg<CancellationToken>()));
        _ = agents.RefreshAsync(Arg.Any<RefreshAgentRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await MoveAsync(call.Arg<RefreshAgentRequest>().Apply);
            return await kit.Harness.AgentService.RefreshAsync(call.Arg<RefreshAgentRequest>(), call.Arg<CancellationToken>());
        });
        _ = agents.RebaseAsync(Arg.Any<RebaseAgentRequest>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await MoveAsync(call.Arg<RebaseAgentRequest>().Apply);
            return await kit.Harness.AgentService.RebaseAsync(call.Arg<RebaseAgentRequest>(), call.Arg<CancellationToken>());
        });

        return agents;
    }

    /// <summary>The doubt of <paramref name="path"/>, whose change a command run by hand was the first to take from agent <c>a1</c>.</summary>
    private static string TakenByHand(string path) => $"doubt {path}: a command run by hand took what agent 'a1' changed there ('m1'), and kept nothing of it";

    /// <summary>The consent to merge what both trees changed at <paramref name="path"/>.</summary>
    private static FlowAllow Merging(string path) => new([], null, [], new FlowList([path], null), []);

    /// <summary>Asserts what each item changed is exactly what is given, as <see cref="ItemSteps.SaidAsync"/> says it.</summary>
    private static async Task EachOwnsAsync(ItemSteps items, IReadOnlyList<string> one, IReadOnlyList<string> two)
    {
        Assert.Equal(one, await items.SaidAsync(ItemSteps.One));
        Assert.Equal(two, await items.SaidAsync(ItemSteps.Two));
    }

    /// <summary>Asserts each item, or <paramref name="one"/> alone where given, is known to have made every change of its own.</summary>
    private static async Task EachIsKnownAsync(ItemSteps items, string? one = null)
    {
        foreach (var item in one is null ? [ItemSteps.One, ItemSteps.Two] : new[] { one })
        {
            var changes = await items.ChangesAsync(item);

            Assert.All(changes.Declarations, node => Assert.True(node.OwnerKnown, $"{item}: {node.Name}"));
            Assert.All(changes.Files, file => Assert.True(file.OwnerKnown, $"{item}: {file.Path}"));
        }
    }

    /// <summary>A fold of <paramref name="agent"/> as a step of the run asks it.</summary>
    private static FoldAgentRequest Request(OrchestrationKit kit, string agent, bool apply)
        => new(kit.Main, OrchestrationKit.Orchestrator, agent, new FoldAllowances(), apply) { ByRun = true };

    /// <summary>
    /// The intent of a fold of <paramref name="agent"/> by the step <paramref name="instance"/>, as the step writes it
    /// before it calls the verb - with what the agent changed itself - and the plan its dry run named: where a crash then
    /// leaves the run.
    /// </summary>
    private static async Task<(string Intent, AgentPlanned Planned)> IntendAsync(OrchestrationKit kit, ItemSteps items, string instance, string agent)
    {
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var planned = (await kit.Harness.AgentService.FoldAsync(Request(kit, agent, apply: false), Token)).Facts!.Planned!;
        var told = await kit.Harness.ItemChanges.TellAsync(items.Place(), context, instance, items.Items, agent, planned, Token);

        return (await kit.Harness.FoldLedger.IntendAsync(kit.Layout, kit.Main, instance, 1, "fold", agent, planned, told, OrchestrationKit.Spelt, Token), planned);
    }

    /// <summary>
    /// A fold of <paramref name="agent"/> by the step <paramref name="instance"/>, its intent's id, as a crash part way
    /// through its write leaves it: the write begun, and each of <paramref name="written"/> the agent's in the main tree and
    /// written down, under that tree's lock.
    /// </summary>
    private static async Task<string> CutOffAsync(OrchestrationKit kit, ItemSteps items, string instance, string agent, params string[] written)
    {
        var (id, _) = await IntendAsync(kit, items, instance, agent);
        var intent = new FoldIntent(kit.Harness.FoldLedger, kit.Layout, id);
        using var hold = await MainTreeWriteLock.HoldAsync(kit.Main, Token) ?? throw new OperationCanceledException("the test was stopped while it waited for the main tree");

        intent.Writing(hold);

        using var writes = intent.Writes();

        foreach (var path in written)
        {
            var held = Path.Combine(kit.Worktree(agent), path);

            File.Copy(held, Path.Combine(kit.Main, path), overwrite: true);
            writes.Wrote(path, FileContentHash.Of(File.ReadAllBytes(held)));
        }

        return id;
    }

    /// <summary>
    /// Leaves the run as the release before this one wrote it: in its ledger no entry says what its agent changed was told,
    /// or that its write began, and no move is named, with nothing kept beside it; and no agent's record says its changes
    /// are kept.
    /// </summary>
    private static void AsAnEarlierReleaseWroteIt(OrchestrationKit kit)
    {
        EarlierRelease.KeepWhole(kit.Layout.FoldsFile, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!, ledger =>
        {
            _ = ledger.Remove("moves");

            foreach (var fold in ledger["folds"]!.AsArray())
            {
                _ = fold!.AsObject().Remove("told");
                _ = fold.AsObject().Remove("began");
            }
        });
        Directory.Delete(Path.Combine(kit.Layout.Directory, OrchestratorLayout.OwnChangesDirectoryName), recursive: true);

        foreach (var agent in kit.Harness.OrchestrationStore.Agents(kit.Layout))
        {
            kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, agent.Name, current => current with { ChangesKept = null });
        }
    }

    /// <summary>The real file system, but that what would write <paramref name="file"/> throws as no failed write does, so nothing takes it for one.</summary>
    private sealed class EndingAt(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => make && asked is not null && Path.GetFullPath(asked) == Path.GetFullPath(file)
                ? throw new InvalidOperationException("the write ends here")
                : base.Hold(anchor, directory, make, asked);
    }

    /// <summary>The real file system, which keeps the path of each file opened to be read.</summary>
    private sealed class OpenedFileSystem(IFileSystem inner) : OpeningFileSystem(inner)
    {
        /// <summary>Every file opened.</summary>
        public HashSet<string> OpenedFiles { get; } = new(StringComparer.Ordinal);

        protected override void Opening(string path) => _ = OpenedFiles.Add(path);
    }

    /// <summary>
    /// The kit's graph, saying whether each comparison of a file's sides asked what was before them, and which tree each view
    /// was read of; one that holds no view where <see cref="Viewless"/>.
    /// </summary>
    private sealed class Told(ICodebaseGraphService graph) : ICodebaseGraphService
    {
        /// <summary>Whether it answers that it holds no view.</summary>
        public bool Viewless { get; init; }

        /// <summary>Whether memory runs out in each comparison.</summary>
        public bool Short { get; set; }

        /// <summary>Whether each comparison asked what was before the sides, in order.</summary>
        public List<bool> Reach { get; } = [];

        /// <summary>The agent of each view read, <see langword="null"/> for the main tree's, in order.</summary>
        public List<string?> Viewed { get; } = [];

        public Task<CodebaseGraphSynced> SyncAsync(CodebaseGraphSync request, CancellationToken cancellationToken = default)
            => graph.SyncAsync(request, cancellationToken);

        public Task<CodebaseGraphSynced?> SyncPathsAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => graph.SyncPathsAsync(request, paths, cancellationToken);

        public Task<CodebaseGraphChecked> CheckAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => graph.CheckAsync(request, paths, cancellationToken);

        public Task DropViewAsync(OrchestratorLayout run, string agent, CancellationToken cancellationToken = default)
            => graph.DropViewAsync(run, agent, cancellationToken);

        public Task<CodebaseGraphRead?> ReadOnlyAsync(OrchestratorLayout run, string? agent, DssHarness.Core.Codebase.GraphAgentsWork? agentsWork, CancellationToken cancellationToken = default)
        {
            Viewed.Add(agent);

            return Viewless ? Task.FromResult<CodebaseGraphRead?>(null) : graph.ReadOnlyAsync(run, agent, agentsWork, cancellationToken);
        }

        public Task<IReadOnlyList<string>> DifferingAsync(CodebaseGraphSync request, string baseCommit, CancellationToken cancellationToken = default)
            => graph.DifferingAsync(request, baseCommit, cancellationToken);

        public Task<CodebaseGraphChanges> ChangesAsync(CodebaseGraphSync request, CodebaseGraphRead read, string baseCommit, CancellationToken cancellationToken = default)
            => graph.ChangesAsync(request, read, baseCommit, cancellationToken);

        public Task<CodebaseGraphCompared> CompareAsync(CodebaseGraphSync request, IReadOnlyList<CodeFileSides> files, bool reach, CancellationToken cancellationToken = default)
        {
            Reach.Add(reach);

            return Short ? throw new OutOfMemoryException() : graph.CompareAsync(request, files, reach, cancellationToken);
        }
    }
}
