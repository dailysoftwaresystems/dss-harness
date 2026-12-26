using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

public sealed partial class LegStepRunnerTests
{
    /// <summary>
    /// What an agent's program may write is what the agent may: its tree where it writes it, or where the tree is scratch
    /// nothing of which is folded; and never the tree of an agent that does not write, whose writes are narrowed to named
    /// paths, or that works over the main checkout by a copy. Its isolation is asked for that ground, the tree's state sealed.
    /// </summary>
    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(false, false, true, false, true)]
    [InlineData(true, false, false, true, false)]
    public async Task AnAgentsProgram_WritesTheTreeOnlyWhereTheAgentDoes(bool write, bool narrowed, bool scratch, bool localCopy, bool writes)
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var isolation = new TestIsolation();
        var ground = Ground(repository.Path, write ? null : [AgentCapability.Read, AgentCapability.Run], narrowed ? ["src/**"] : null);
        var at = new FlowLegToolsGround(context, repository.Path, localCopy, ground, repository.Combine("step"), repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false) { Scratch = scratch };

        var programs = (await Tools(harness, new FakeLegs(), isolation).OfAsync(at, Token))!.Programs!;
        using var held = await programs.Isolate(Token);

        Assert.Equal((repository.Path, writes), (programs.Tree, programs.WritesTree));

        var asked = Assert.Single(isolation.Executions);
        Assert.Equal(writes ? [repository.Path] : [], asked.WritableRoots);

        // All else is the ground of a leg's work in that tree.
        var leg = DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfLegs(context.Config, context.Layout.MainCheckoutRoot, repository.Path);
        Assert.Equal((leg.Kind, leg.ReachesSshAgent), (asked.Kind, asked.ReachesSshAgent));
        Assert.Equal(leg.Trees, asked.Trees);
        Assert.Equal(leg.SlotDirectories, asked.SlotDirectories);
        Assert.Equal(leg.StateDirectories, asked.StateDirectories);
    }
}
