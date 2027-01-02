using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using NSubstitute;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// Every tool the runtime offers a step is a row of the one registry, as the row says it - its capability, whether it
    /// stands alone in its turn and whether it is the run's - and a run that gives every tool is offered every row: the
    /// runtime's own by name, then the run's graph, leg tools and issue tools. A tool the runtime offered beside the registry would
    /// be a tool help, the server and docs/tools.md do not say.
    /// </summary>
    [Fact]
    public void EveryToolTheRuntimeOffers_IsARowOfTheRegistry()
    {
        var runtime = Open(
            webSearch: TwoSources(),
            graph: new AgentGraphSupport(Tool: null),
            legs: new AgentLegs
            {
                Measure = (_, _) => Task.FromResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, null)),
                ListTests = (_, _) => Task.FromResult(AgentTestListing.Refused("not listed")),
                Build = (_, _) => Task.FromResult(AgentLegRun.Refused("not built")),
                RunRunner = (_, _) => Task.FromResult(AgentLegRun.Refused("not run")),
                Runners = ["bench"],
                Programs = Programs().Programs,
            },
            issues: (_, _) => Task.FromResult<IReadOnlyList<string>>([]),
            slices: _ => Task.FromResult<IReadOnlyList<string>>([]),
            notes: Substitute.For<IAgentNotes>(),
            keptIssues: Substitute.For<IAgentIssues>(),
            standing: true);

        Assert.Equal(
            [
                AgentTools.CreateDirectory, AgentTools.CreateFile, AgentTools.DeleteDirectory, AgentTools.DeleteFile, AgentTools.FindFiles,
                AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.InsertInFile, AgentTools.MovePath, AgentTools.ReadResult, AgentTools.ReplaceInFile,
                AgentTools.SearchFiles, AgentTools.ViewFile, AgentTools.WebDownload, AgentTools.WebFetch, AgentTools.WebSearch, AgentGraphSupport.ToolName, AgentMeasureSupport.ToolName,
                AgentLegCalls.ListTestsToolName, AgentLegCalls.BuildToolName, AgentLegCalls.RunRunnerToolName, AgentProgramCalls.ToolName, AgentProgramCalls.ListToolName, AgentTools.WaitCall, AgentTools.SearchIssues, AgentTools.ListSlices, AgentTools.NoteSlice, AgentTools.FileIssue, AgentTools.AmendIssue, AgentTools.CloseIssue, AgentTools.KeepStanding,
            ],
            runtime.Tools.Select(tool => tool.Name));
        Assert.All(
            runtime.Tools,
            tool => Assert.Equal(
                AgentTools.Registry.Where(row => row.Name == tool.Name).Select(row => (row.Needs, row.Barrier, row.OfTheRun)).Single(),
                (tool.Needs, tool.Barrier, tool.OfTheRun)));
    }
}
