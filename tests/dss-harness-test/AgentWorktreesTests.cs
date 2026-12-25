using DssHarness.Core.Orchestration;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>How a step of a run finds the worktree of an agent it works in or reads (<see cref="AgentWorktrees.WorkedIn"/>).</summary>
public sealed class AgentWorktreesTests
{
    /// <summary>
    /// A worktree reached through a link - one put at the directory named for its orchestrator, or at the tree's own name,
    /// during a run - is another name's, another orchestrator's agent's tree among it: no step works in it or reads it, and
    /// the rule refuses it (13), naming the link and where it leads, with what the link leads to as it was; what failed, as a
    /// reader that goes on past it says it (its Cause), names the link alone, never that nothing was run in the tree, which
    /// only a step whose own work is there ends on. Where no link stands, the step finds the tree its record places. Red where
    /// the rule lets a link on the tree's way through, or its Cause says more than the link; that every
    /// step finds the tree by this rule is held by <see cref="ArchitectureTests.AnAgentsTree_IsFoundByEveryStepByTheOneRule"/>.
    /// </summary>
    /// <param name="whole">Whether the link stands at the directory named for the orchestrator, rather than at the tree's own name.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATreeReachedThroughALink_IsNeverWorkedIn_ByAnyStep(bool whole)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var record = kit.Record("ag");
        var layout = new Core.Repository.HarnessLayout(kit.Main, kit.Main);
        var tree = record.WorktreePath(layout)!;
        var above = Path.GetDirectoryName(tree)!;

        Assert.Equal(tree, AgentWorktrees.WorkedIn(kit.Harness.FileSystem, record, layout));

        var link = whole ? above : tree;
        var target = elsewhere.Combine("o2");
        Directory.Move(link, target);
        var work = Path.Combine(target, whole ? Path.Combine("ag", "work.txt") : "work.txt");
        File.WriteAllText(work, "a week of work\n");
        TestLinks.DirectoryLink(link, target);
        var said = $"a link to '{kit.Harness.FileSystem.ResolveLinks(link)}'";

        var refused = Assert.Throws<HarnessException>(() => AgentWorktrees.WorkedIn(kit.Harness.FileSystem, record, layout));
        var cause = $"No step works in or reads the worktree of agent 'ag' of 'o1', '{tree}': "
            + (whole
                ? $"'{above}', the directory it would be in, is {said}, and a worktree is never reached through a link"
                : $"it is {said}, and a worktree is never reached through one")
            + ".";

        Assert.Equal((HarnessExit.Refused, $"{cause} Nothing was run in it.", cause), (refused.ExitCode, refused.Message, refused.Cause));
        Assert.Equal("a week of work\n", File.ReadAllText(work));
        Assert.Contains(
            Prose.Words(
                "A step of a run finds the worktree of an agent it works in or reads by one rule "
                + $"(`{nameof(AgentWorktrees)}.{nameof(AgentWorktrees.WorkedIn)}`): where a link stands at the directory named for its "
                + "orchestrator, or at the tree's own name - one put there during a run among them - no step works in it or reads it: "
                + "a step whose own work is in the tree is refused, exit 13, naming the link and where it leads, and a sync of the run's "
                + "graph of its view, what an item changed, the graph served to a reason step and the class-closure check's sync again each "
                + "say why the tree was not read and go on"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        TestLinks.RemoveDirectoryLink(link);
    }
}
