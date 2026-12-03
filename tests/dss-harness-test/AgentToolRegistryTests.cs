using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary>
/// The one registry of the tools an agent may be given, and the one place a step's tools are chosen from it: the
/// runtime's own by the step's capabilities, the run's only where the run gives them.
/// </summary>
public sealed class AgentToolRegistryTests
{
    /// <summary>
    /// The registry names each tool once, in its fixed order: the runtime's own as their table says them, then the run's
    /// graph and leg tools - the order help and docs/tools.md say them in.
    /// </summary>
    [Fact]
    public void TheRegistry_NamesEachToolOnce_TheRuntimesOwnThenTheRuns()
    {
        Assert.Equal(
            [
                (AgentTools.ViewFile, false), (AgentTools.FindFiles, false), (AgentTools.SearchFiles, false), (AgentTools.ReadResult, false), (AgentTools.GitHistory, false), (AgentTools.HarnessRead, false),
                (AgentTools.CreateFile, false), (AgentTools.ReplaceInFile, false), (AgentTools.InsertInFile, false), (AgentTools.CreateDirectory, false),
                (AgentTools.DeleteFile, false), (AgentTools.DeleteDirectory, false), (AgentTools.MovePath, false), (AgentTools.RunCommand, false),
                (AgentTools.WebFetch, false), (AgentTools.WebSearch, false), (AgentGraphSupport.ToolName, true), (AgentMeasureSupport.ToolName, true),
                (AgentLegCalls.BuildToolName, true), (AgentLegCalls.RunRunnerToolName, true),
            ],
            AgentTools.Registry.Select(tool => (tool.Name, tool.OfTheRun)));
    }

    /// <summary>
    /// The run's tools are offered only where the run gives them, and each only on a ground of its capability: a run that
    /// gives no graph and does not measure is offered neither, and a ground that may not run is offered no measure tool
    /// though its run measures - so no client serves a tool its runtime would refuse.
    /// </summary>
    [Fact]
    public void TheRunsTools_AreOfferedOnlyWhereTheRunGivesThem_OnAGroundOfTheirCapability()
    {
        using var root = new TempDirectory();
        var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], []);
        var every = new AgentToolOffer { Graph = CodebaseGraphTool.Operations(write: true, narrow: false), Measure = true };

        Assert.Equal(
            [AgentGraphSupport.ToolName, AgentMeasureSupport.ToolName],
            AgentTools.Offered(ground, every).Where(tool => tool.OfTheRun).Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.Offered(ground, new AgentToolOffer()), tool => tool.OfTheRun);
        Assert.Equal(
            [AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile, AgentGraphSupport.ToolName],
            AgentTools.Offered(ground with { Capabilities = [AgentCapability.Read] }, every).Select(tool => tool.Name));
    }

    /// <summary>
    /// The run's graph is offered wherever the run gives it, whatever the step's capabilities - the operations it is given
    /// chosen by them already - as before there was one registry; every other tool on a ground of its capability alone.
    /// </summary>
    [Fact]
    public void TheGraph_IsOfferedWhereverTheRunGivesIt_WhateverTheStepsCapabilities()
    {
        using var root = new TempDirectory();
        var graph = new AgentToolOffer { Graph = CodebaseGraphTool.Operations(write: false, narrow: false) };

        foreach (var capability in AgentPolicyGround.EveryCapability)
        {
            var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], [], capabilities: [capability]);

            Assert.Contains(AgentGraphSupport.ToolName, AgentTools.Offered(ground, graph).Select(tool => tool.Name));
            Assert.DoesNotContain(AgentGraphSupport.ToolName, AgentTools.Offered(ground, new AgentToolOffer()).Select(tool => tool.Name));
            Assert.All(AgentTools.Offered(ground, graph).Where(tool => !tool.OfTheRun), tool => Assert.Equal(capability, tool.Needs));
        }
    }

    /// <summary>
    /// A step whose reads are held to one root - the run's reporter and its report analyst, which run no command at all -
    /// is offered the reads a decision of a path holds alone: never git_history nor harness_read, which read a repository's
    /// history and this tool's own state past that root.
    /// </summary>
    [Fact]
    public void AStepHeldToOneRoot_IsOfferedNoToolThatReadsPastIt()
    {
        using var root = new TempDirectory();
        var reporter = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], [], reporterRoot: root.Path);

        Assert.Equal(
            [AgentTools.FindFiles, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile],
            AgentTools.Offered(reporter, new AgentToolOffer()).Select(tool => tool.Name));
    }

    /// <summary>
    /// A run whose graph was built is offered reads that say how the graph is in their answers, its narrowed reads saying
    /// a whole read is answered with the file's outline - the one place a step's tools are chosen says it, for every client.
    /// </summary>
    [Fact]
    public void ARunWhoseGraphWasBuilt_IsOfferedReadsThatSayTheGraph()
    {
        using var root = new TempDirectory();
        var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], [], capabilities: [AgentCapability.Read]);
        var plain = AgentTools.Registry.Single(tool => tool.Name == AgentTools.ViewFile).Description;
        var graph = CodebaseGraphTool.Operations(write: false, narrow: true);

        string ViewFileOf(AgentToolOffer offer) => AgentTools.Offered(ground, offer).Single(tool => tool.Name == AgentTools.ViewFile).Description;

        Assert.Equal(plain, ViewFileOf(new AgentToolOffer { Graph = graph }));
        Assert.Equal($"{plain} {AgentTools.ViewFileInAGraphStep}", ViewFileOf(new AgentToolOffer { Graph = graph, GraphBuilt = true }));
        Assert.Equal($"{plain} {AgentTools.ViewFileInAGraphStep} {AgentTools.ViewFileNarrowed}", ViewFileOf(new AgentToolOffer { Graph = graph, GraphBuilt = true, NarrowReads = true }));
    }
}
