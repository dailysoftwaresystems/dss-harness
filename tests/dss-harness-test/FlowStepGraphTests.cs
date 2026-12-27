using System.Text;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>What a step's graph is keyed and served by (<see cref="FlowStepGraph"/>).</summary>
public sealed class FlowStepGraphTests
{
    /// <summary>
    /// A step's read rules are named by the whole digest of them, sorted and once each - so two sets of rules whose digests
    /// begin alike are two keys, and no step reads a map or a page kept under another's reads - and a step none of whose
    /// rules is a read rule is named by none. Red with the digest cut to its first sixteen characters ([..16]).
    /// </summary>
    [Fact]
    public void FlowStepGraph_KeysReadRulesByTheFullDigest()
    {
        var key = FlowStepGraph.ReadsOf(Ground("Read(secrets/**)", "Read(b/**)", "Read(secrets/**)", "Write(npm/**)"));

        Assert.Equal(FileContentHash.Of(Encoding.UTF8.GetBytes("Read(b/**)\nRead(secrets/**)")), key);
        Assert.Equal(64, key!.Length);
        Assert.Null(FlowStepGraph.ReadsOf(Ground("Write(npm/**)")));
    }

    /// <summary>
    /// Why a launch was given no pack is said by what the step was offered: a pack that held nothing is said so first - a
    /// step at tools that pushes none is then offered no pack to ask, and its line never says it asks the tool for pages
    /// there are none of - a pack that holds pages and is not pushed is asked of the tool, a step that made none asked for
    /// none, and a pushed pack that holds pages is given. Red with "pushed none" decided before "held nothing".
    /// </summary>
    [Fact]
    public void WhyALaunchWasGivenNoPack_SaysAPackThatHeldNothingFirst()
    {
        Assert.Equal(
            [FlowStepGraph.NoPackHeld, FlowStepGraph.NoPackHeld, FlowStepGraph.NoPackPushed, FlowStepGraph.NoPackAsked, FlowStepGraph.NoPackAsked, null],
            [
                FlowStepGraph.NoPackOf(tokens: 3000, pushed: 0, held: false),
                FlowStepGraph.NoPackOf(tokens: 3000, pushed: 3000, held: false),
                FlowStepGraph.NoPackOf(tokens: 3000, pushed: 0, held: true),
                FlowStepGraph.NoPackOf(tokens: 0, pushed: 0, held: false),
                FlowStepGraph.NoPackOf(tokens: 0, pushed: 0, held: true),
                FlowStepGraph.NoPackOf(tokens: 3000, pushed: 3000, held: true),
            ]);
    }

    /// <summary>
    /// A declaration a work item took out is told taken out in a view that holds it still: where no fold took the change yet,
    /// in the main tree's view or another agent's; and where a fold took it, in a worktree older than the fold, for the main
    /// tree's view has it no more. One a fold took that the main tree has was put back since, and is told changed; one the
    /// item changed is told so whatever the fold. In a worktree's view what its own agent did there and no fold took goes before
    /// what another agent of the item did in its own. Red where the view alone says what became of it, and where the last
    /// agent named speaks for each.
    /// </summary>
    [Fact]
    public async Task WhatAnItemTookOut_IsToldTakenOut_ThoughTheViewOfATreeWithoutThatHoldsItStill()
    {
        using var tree = await CodebaseContextPackTests.ShopAsync();
        using var folded = await CodebaseContextPackTests.ShopAsync();
        var view = new CodebaseGraphQueries((await tree.CheckAsync(null, null, [])).Read);
        var card = Assert.IsType<GraphResolve.Found>(view.Resolve("Shop.Pricing.LoyaltyDiscount.Apply")).Card;
        folded.Write(card.Path, "namespace Shop.Pricing;\npublic class LoyaltyDiscount\n{\n}\n");
        var without = new CodebaseGraphQueries((await folded.CheckAsync(null, null, [card.Path])).Read);

        ItemDeclaration Did(string change, string? fold, string agent = "builder")
            => new(card.Id, card.Kind, card.Qualified, change, card.Path, null, agent, fold, Partly: false, OwnerKnown: true);

        string Told(string? worktree, CodebaseGraphQueries? main, params ItemDeclaration[] did)
        {
            var own = new ItemOwnChanges("item", did, [], [], [], []);

            Assert.Equal(main is not null, worktree is not null && FlowStepGraph.HoldsOneAFoldTookOut(own, view, worktree));
            return Assert.Single(FlowStepGraph.ChangedBy(own, view, worktree, main).Nodes).Change;
        }

        // Not folded: the view's own tree is not the one it was taken out of.
        Assert.Equal(CodeChanges.Removed, Told(null, null, Did(CodeChanges.Removed, null)));
        Assert.Equal(CodeChanges.Removed, Told("reviewer", null, Did(CodeChanges.Removed, null)));

        // Folded: the main tree's view that has it, or a worktree's beside a main tree that has it, was given it back.
        Assert.Equal(CodeChanges.Changed, Told(null, null, Did(CodeChanges.Removed, "1")));
        Assert.Equal(CodeChanges.Changed, Told("reviewer", view, Did(CodeChanges.Removed, "1")));
        Assert.Equal(CodeChanges.Removed, Told("reviewer", without, Did(CodeChanges.Removed, "1")));

        Assert.Equal(CodeChanges.Changed, Told(null, null, Did(CodeChanges.Changed, null)));
        Assert.Equal(CodeChanges.Changed, Told("reviewer", null, Did(CodeChanges.Changed, "1")));

        // Two agents of the item, neither folded: each one's own tree is told what it did there.
        Assert.Equal(CodeChanges.Changed, Told("builder", null, Did(CodeChanges.Changed, null), Did(CodeChanges.Removed, null, "mender")));
        Assert.Equal(CodeChanges.Removed, Told("reviewer", null, Did(CodeChanges.Changed, null), Did(CodeChanges.Removed, null, "mender")));
    }

    /// <summary>A ground whose restrictions are <paramref name="rules"/>, each the configuration's.</summary>
    private static AgentPolicyGround Ground(params string[] rules)
    {
        var root = Path.GetFullPath(".");

        return new AgentPolicyGround(root, [root], [root], [], DssHarness.Core.Agents.Isolation.HiddenGround.None, [.. rules.Select(rule => new AgentRestriction(rule, AgentPolicySource.Config))], AgentPolicyGround.EveryCapability, null, null, ReporterRoot: null, WorktreeRules: true, ProtectedPaths: true, []);
    }
}
