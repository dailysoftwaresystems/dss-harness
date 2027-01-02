using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>
/// The one registry of the tools an agent may be given, and the one place a step's tools are chosen from it: the
/// runtime's own by the step's capabilities, the run's only where the run gives them.
/// </summary>
public sealed class AgentToolRegistryTests
{
    /// <summary>Each tool reads of files run beside says that such a read sees the files as they stand meanwhile, and no other does.</summary>
    [Fact]
    public void EachToolReadsRunBeside_SaysWhatSuchAReadSees()
        => Assert.Equal(
            [.. AgentTools.Registry.Where(tool => AgentTools.LetsReadsBy(tool.Name)).Select(tool => tool.Name)],
            AgentTools.Registry.Where(tool => tool.Description.Contains(AgentLegCalls.ReadBesideTold, StringComparison.Ordinal)).Select(tool => tool.Name));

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
                (AgentTools.DeleteFile, false), (AgentTools.DeleteDirectory, false), (AgentTools.MovePath, false),
                (AgentTools.WebFetch, false), (AgentTools.WebDownload, false), (AgentTools.WebSearch, false), (AgentGraphSupport.ToolName, true), (AgentTools.RequestTestTree, true), (AgentMeasureSupport.ToolName, true),
                (AgentLegCalls.ListTestsToolName, true), (AgentLegCalls.BuildToolName, true), (AgentLegCalls.RunRunnerToolName, true),
                (AgentProgramCalls.ToolName, true), (AgentProgramCalls.ListToolName, true), (AgentTools.WaitCall, true), (AgentTools.SearchIssues, true), (AgentTools.ListSlices, true),
                (AgentTools.NoteSlice, true), (AgentTools.FileIssue, true), (AgentTools.AmendIssue, true), (AgentTools.CloseIssue, true), (AgentTools.KeepStanding, true),
            ],
            AgentTools.Registry.Select(tool => (tool.Name, tool.OfTheRun)));
    }

    /// <summary>
    /// Every whole number a tool takes says its bounds in its schema - its least, and its most: an int's where what the value
    /// goes on to reach holds no more, a run_runner integer input's as its action declares them, a long's for every other - so the runtime's
    /// one schema check holds a call to them before any tool runs and no tool repeats one in a rule of its own: each of
    /// them, by its tool and its place in the tool's schema, and none other - run_runner's as a run whose runners declare
    /// integer inputs offers it, one bounded by its action and one bounded by nothing.
    /// </summary>
    [Fact]
    public void EveryWholeNumberAToolTakes_SaysItsBoundsInItsSchema()
    {
        var said = AgentTools.Registry
            .Append(AgentRunnerInputsTests.ClashingTool)
            .SelectMany(tool => JsonSchemaSubset.SchemasIn(JsonNode.Parse(tool.Schema)!.AsObject())
                .Where(schema => schema["type"] is JsonValue type && type.GetValue<string>() == "integer")
                .Select(schema => $"{tool.Name} {schema.GetPath()} {schema["minimum"]?.ToJsonString() ?? "-"} to {schema["maximum"]?.ToJsonString() ?? "-"}"))
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            new[]
            {
                "view_file $.properties.page 1 to 9223372036854775807",
                "view_file $.properties.start_line 1 to 9223372036854775807",
                "view_file $.properties.end_line 1 to 9223372036854775807",
                "search_files $.properties.context 0 to 9223372036854775807",
                "read_result $.properties.page 1 to 9223372036854775807",
                "git_history $.properties.from.properties.ancestor 0 to 2147483647",
                "git_history $.properties.from.properties.parent 1 to 2147483647",
                "git_history $.properties.to.properties.ancestor 0 to 2147483647",
                "git_history $.properties.to.properties.parent 1 to 2147483647",
                "git_history $.properties.commit.properties.ancestor 0 to 2147483647",
                "git_history $.properties.commit.properties.parent 1 to 2147483647",
                "git_history $.properties.start_line 1 to 9223372036854775807",
                "git_history $.properties.end_line 1 to 9223372036854775807",
                "git_history $.properties.context 0 to 9223372036854775807",
                "harness_read $.properties.top 1 to 2147483647",
                "harness_read $.properties.lines 1 to 2147483647",
                "harness_read $.properties.base.properties.ancestor 0 to 2147483647",
                "harness_read $.properties.base.properties.parent 1 to 2147483647",
                "insert_in_file $.properties.line 1 to 9223372036854775807",
                "web_search $.properties.page 1 to 2147483647",
                "graph $.properties.page 1 to 2147483647",
                "graph $.properties.depth 1 to 2147483647",
                "run_runner $.properties.inputs.properties.count 0 to 9223372036854775807",
                "run_runner $.properties.inputs.properties.size.anyOf[0] 1 to 9",
            }.Order(StringComparer.Ordinal),
            said);
        Assert.All(AgentTools.Registry, tool => Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonNode.Parse(tool.Schema)!)));
    }

    /// <summary>
    /// What a run gives its tools carries the legs its leg tools hold - the legs the repository declares, in the order its
    /// configuration declares them, never sorted - what the leg tools' schemas take a leg from; and none where the run is
    /// given no leg tool.
    /// </summary>
    [Fact]
    public void ARunsToolOffer_CarriesTheLegsItsLegToolsHold_InTheConfigurationsOrder()
    {
        var run = AgentRuns.Of("step", "work");

        Assert.Empty(AgentToolOffer.Of(run).Legs);
        Assert.Equal(["zeta", "alpha"], AgentToolOffer.Of(run with { Legs = new AgentLegs { Legs = ["zeta", "alpha"] } }).Legs);
    }

    /// <summary>
    /// The measure tool takes one of the run's legs - the schema listing them in the configuration's order - the tests to
    /// run by name, which it may leave out, and the cell: no variant and no runner's filter, which an earlier release's took.
    /// </summary>
    [Fact]
    public void TheMeasureTool_TakesOneOfTheRunsLegs_ItsTestsByName_AndTheCell()
    {
        using var root = new TempDirectory();
        var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], []);
        var measure = AgentTools.Offered(ground, new AgentToolOffer { Measure = true, Legs = ["zeta", "alpha"] }).Single(tool => tool.Name == AgentMeasureSupport.ToolName);
        const string Expected = """
            {"type":"object","additionalProperties":false,"required":["leg","cell"],"properties":{
            "leg":{"type":"string","description":"The leg to measure on, one this run's configuration declares; it is built as its configuration declares.","enum":["zeta","alpha"]},
            "tests":{"type":"array","items":{"type":"string"},"description":"The tests to run, each exactly as list_tests gives it: a unit's name runs the unit, a test's name that test alone where the leg's runner can be given one, else the unit that holds it. Absent or empty for every test of the leg."},
            "cell":{"type":"string","description":"The cell of the universe being measured. Where the tests show several, any one of them: this one run shows each."}}}
            """;

        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(Expected), System.Text.Json.Nodes.JsonNode.Parse(measure.Schema)), measure.Schema);
    }

    /// <summary>
    /// measure and list_tests tell the agent both answers of a leg whose runner takes no tests by name: refused before the
    /// build where that is known then - nothing run, the reason alone, no verdict and no red entry - and the leg failed, its
    /// answer holding red, only where that is met after the build; never that such a leg always fails.
    /// </summary>
    [Fact]
    public void TheMeasureAndListTestsTools_SayALegThatTakesNoTestsByName_IsRefusedBeforeTheBuild_AndFailsOnlyWhereMetAfterIt()
    {
        using var root = new TempDirectory();
        var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], []);
        var offered = AgentTools.Offered(ground, new AgentToolOffer { Measure = true, ListTests = true, Legs = ["alpha"] });
        const string Both = "refused before the build where that is known then, nothing run, the answer holding the reason alone; "
            + "where it is met only after the build, it fails the leg, its answer holding red";

        Assert.Contains("a leg whose runner takes no tests by name - " + Both + " - or that could not list its tests to find them",
            offered.Single(tool => tool.Name == AgentMeasureSupport.ToolName).Description, StringComparison.Ordinal);
        Assert.Contains("or whose runner cannot be given a choice of its tests, lists nothing and says why - " + Both + " - and so does one whose build or listing failed",
            offered.Single(tool => tool.Name == AgentLegCalls.ListTestsToolName).Description, StringComparison.Ordinal);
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
            [AgentGraphSupport.ToolName, AgentMeasureSupport.ToolName, AgentTools.WaitCall],
            AgentTools.Offered(ground, every).Where(tool => tool.OfTheRun).Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.Offered(ground, new AgentToolOffer()), tool => tool.OfTheRun);
        Assert.Equal(
            [AgentTools.FindFiles, AgentTools.GitHistory, AgentTools.HarnessRead, AgentTools.ReadResult, AgentTools.SearchFiles, AgentTools.ViewFile, AgentGraphSupport.ToolName],
            AgentTools.Offered(ground with { Capabilities = [AgentCapability.Read] }, every).Select(tool => tool.Name));
    }

    /// <summary>
    /// The run's graph, its search_issues and its keep_standing are each offered wherever the run gives it, whatever the step's capabilities
    /// - the graph's operations chosen by them already, and search_issues reading the run's state, never a file, keep_standing touching nothing, so a
    /// reporter or a triage whose agent names no read still looks up the issues its prompt sends it to - as before there
    /// was one registry; every other tool on a ground of its capability alone.
    /// </summary>
    [Fact]
    public void TheGraphAndTheIssues_AreOfferedWhereverTheRunGivesThem_WhateverTheStepsCapabilities()
    {
        using var root = new TempDirectory();
        var given = new AgentToolOffer { Graph = CodebaseGraphTool.Operations(write: false, narrow: false), Issues = true, Standing = true };

        foreach (var capability in AgentPolicyGround.EveryCapability)
        {
            var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], [], capabilities: [capability]);

            Assert.Equal(
                [AgentGraphSupport.ToolName, AgentTools.SearchIssues, AgentTools.KeepStanding],
                AgentTools.Offered(ground, given).Where(tool => tool.OfTheRun).Select(tool => tool.Name));
            Assert.DoesNotContain(AgentTools.Offered(ground, new AgentToolOffer()), tool => tool.OfTheRun);
            Assert.All(AgentTools.Offered(ground, given).Where(tool => !tool.OfTheRun && tool.Name != AgentTools.ReadResult), tool => Assert.Equal(capability, tool.Needs));
        }
    }

    /// <summary>
    /// Every step is offered read_result, whatever its capabilities and whether it is given any other tool - any answer may
    /// be longer than a page, and any step may be given a compaction's or a continuation's record by the ids of its own
    /// conversation's records - the one row of the registry, the same description and schema for every step. Red where
    /// read_result is offered by the read capability (its row's ByCapability), so a step not given read is told by a record
    /// to read with a tool it does not have.
    /// </summary>
    [Fact]
    public void EveryStep_IsOfferedReadResult_WhateverItsCapabilities_AndWhetherItIsGivenAnyOtherTool()
    {
        using var root = new TempDirectory();
        var issues = new AgentToolOffer { Issues = true };
        var row = Assert.Single(AgentTools.Registry, tool => tool.Name == AgentTools.ReadResult);
        IReadOnlyList<AgentCapability>[] grounds = [[], .. AgentPolicyGround.EveryCapability.Select(IReadOnlyList<AgentCapability> (capability) => [capability]), AgentPolicyGround.EveryCapability];

        Assert.False(row.ByCapability);

        foreach (var capabilities in grounds)
        {
            var ground = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], [], capabilities: capabilities);

            Assert.Equal(row, AgentTools.Offered(ground, issues).Single(tool => tool.Name == AgentTools.ReadResult));
            Assert.Equal(row, AgentTools.Offered(ground, new AgentToolOffer()).Single(tool => tool.Name == AgentTools.ReadResult));
        }

        var none = PolicyGrounds.Of(root.Path, [root.Path], [root.Path], [], [], [], capabilities: []);

        Assert.Equal([AgentTools.ReadResult, AgentTools.SearchIssues], AgentTools.Offered(none, issues).Select(tool => tool.Name));
        Assert.Equal([AgentTools.ReadResult], AgentTools.Offered(none, new AgentToolOffer()).Select(tool => tool.Name));
    }

    /// <summary>
    /// A step whose reads are held to one root - the run's reporter and its report analyst, which build and test nothing -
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
