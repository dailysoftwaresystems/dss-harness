using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Which legs a workflow runs the tests of in shards, and what it has to hold where nothing says how some are split.</summary>
public sealed class FlowShardsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each step that tests in shards is read wherever the workflow holds it - in a group and in the recovery too: the legs
    /// it names, those of a leg set among them, or every leg where it names none. A name that is neither, a step of one
    /// shard and one of none ask for nothing.
    /// </summary>
    [Fact]
    public void Every_step_that_tests_in_shards_is_read()
        => Assert.Equal(
            ["debug in 3", "release in 3", "debug in 4", "debug in 2", "release in 2", "known in 2", "silent in 2"],
            FlowShards.Asked(
                Parse("""
                    name: flow
                    steps:
                      - name: set
                        type: test
                        legs: [both, nothing]
                        shards: 3
                      - name: group
                        steps:
                          - name: named
                            type: test
                            legs: [debug]
                            shards: 4
                          - name: one
                            type: test
                            shards: 1
                          - name: whole
                            type: test
                    recover:
                      onSuccess: failed-step
                      onFailure: pause
                      steps:
                        - name: every
                          type: test
                          shards: 2
                    """),
                Config).Select(asked => $"{asked.Leg} in {asked.Shards}"));

    /// <summary>A step of automatic shards asks for as many as the run's parallel processes, and for nothing where the run lets one run.</summary>
    [Theory]
    [InlineData("maxParallelProcesses: 4", "debug in 4")]
    [InlineData("maxParallelProcesses: 1", null)]
    public void A_step_of_automatic_shards_asks_for_the_processes_of_its_run(string limit, string? asked)
        => Assert.Equal(
            asked is null ? [] : [asked],
            FlowShards.Asked(Parse($"name: flow\n{limit}\nsteps:\n  - name: named\n    type: test\n    legs: [debug]\n    shards: auto\n"), Config).Select(each => $"{each.Leg} in {each.Shards}"));

    /// <summary>
    /// The legs a way for one leg is for are those it is alike with, in the most shards that was asked for it or the
    /// workflow asks of any of them. A name that is no leg, and a leg that runs no tests, have none.
    /// </summary>
    [Theory]
    [InlineData("DEBUG", 2, "release, debug in 5")]
    [InlineData("debug", 8, "release, debug in 8")]
    [InlineData("silent", 2, null)]
    [InlineData("both", 2, null)]
    public void A_way_for_a_leg_is_for_those_alike_in_the_most_shards_asked_of_any(string leg, int shards, string? expected)
    {
        var flow = Parse("""
            name: flow
            steps:
              - name: tests
                type: test
                legs: [release]
                shards: 5
            """);

        var alike = FlowShards.AlikeTo(flow, Config, _temp.Path, Files, leg, shards);

        Assert.Equal(expected, alike is null ? null : $"{string.Join(", ", alike.Legs.Select(each => each.Name))} in {alike.Shards}");
    }

    /// <summary>A count is a whole number, or a text of one, from 2 to 64: what a run's input gives is always a text.</summary>
    [Fact]
    public void A_count_is_a_whole_number_of_shards_that_split_anything()
    {
        object?[] counts = [2L, 64L, "2", "64", 1L, 65L, 0L, -2L, 2.5, "1", "65", "", " 2", "+2", "two", true, null];

        Assert.Equal(
            [2, 64, 2, 64, null, null, null, null, null, null, null, null, null, null, null, null, null],
            counts.Select(count => FlowShards.CountOf(FlowValue.Of(count))));
        Assert.Null(FlowShards.CountOf(FlowValue.Missing));
    }

    /// <summary>
    /// A workflow that tests in shards legs nothing says how to split, and holds no step that would write a way, is told
    /// of each way it lacks, the legs it is for and the step to add. One that holds such a step is told nothing, and nor is
    /// one whose legs have a way or that tests each in one process.
    /// </summary>
    [Fact]
    public void A_workflow_that_lacks_a_way_is_told_the_step_to_add()
    {
        const string Testing = """
            name: flow
            steps:
              - name: tests
                type: test
                legs: [debug, known]
                shards: 4
            """;

        Assert.Equal(
            [
                "it runs the tests of 'debug', 'release' in 4 shard(s), nothing says how those of 'ownrunner' are split, and no step of it builds a way: "
                    + "take shards out of each step that runs them, or add before them the step the implementation workflow has for that, with the files it names - "
                    + "which 'dssharness init' writes for that workflow, and 'dssharness export-workflow implementation --shipped --to <dir>' for any other: "
                    + FlowShards.WaysStep,
            ],
            Problems(Testing));
        Assert.Empty(Problems($$"""
            {{Testing}}
              - name: agent
                type: create-agent
                agent: agents/worker.md
              - name: keep
                type: shard-form
                in: agent
                leg: 'input.leg'
                shards: '4'
                form: 'input.form'
            """));
        Assert.Empty(Problems(Testing.Replace("[debug, known]", "[known]", StringComparison.Ordinal)));
        Assert.Empty(Problems(Testing.Replace("shards: 4", "shards: 1", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The step that is named is one a workflow's steps can take as it is written, and the one the shipped workflow holds:
    /// what it waits for, when it runs, over what, and what it hands the workflow it uses.
    /// </summary>
    [Fact]
    public void The_step_to_add_is_the_shipped_workflows()
    {
        var named = Assert.Single(Parse($"name: flow\nsteps:\n  {FlowShards.WaysStep}\n").Steps);
        var shipped = WorkflowFileParser.Parse("implementation.yml", WorkflowTemplates.TextOf("implementation.yml")!).Steps.Single(step => step.Name == "shard-ways");

        Assert.Equal(Said(shipped), Said(named));
        Assert.Equal(
            "shard-ways after codebase when !empty(orient.unsharded) over orient.unsharded, recover, ./shard-tests/shard-tests.yml: leg=item.leg, orient=orient, shards=item.shards",
            Said(named));
        Assert.Equal(UnshardedLegs.Workflow, WorkflowTemplates.ShippedWorkflows[1]);

        static string Said(WorkflowStep step)
            => $"{step.Name} after {string.Join(", ", step.DependsOn)} when {step.When} over {step.ForEach}, {step.OnFailure}, {step.UseSource}: "
                + string.Join(", ", step.With.OrderBy(with => with.Key, StringComparer.Ordinal).Select(with => $"{with.Key}={with.Value}"));
    }

    private IEnumerable<string> Problems(string flow) => FlowShards.Problems(Parse(flow), Config, _temp.Path, Files);

    private static WorkflowDefinition Parse(string flow) => WorkflowFileParser.Parse("workflows/flow/flow.yml", flow);

    private static PhysicalFileSystem Files => new(FilePermissionsFactory.Create());

    private static HarnessConfig Config => JsonSerializer.Deserialize<HarnessConfig>("""
        {
          "projects": [
            { "name": "app", "type": "dotnet", "path": "app.csproj", "test": { "all": { "runner": "ownrunner", "successPattern": "ok" } } },
            { "name": "tool", "type": "dotnet", "path": "tool.csproj" }
          ],
          "legs": {
            "debug": { "os": "linux", "processor": "x86_64", "config": "debug", "project": "app" },
            "release": { "os": "linux", "processor": "x86_64", "config": "release", "project": "app" },
            "known": {
              "os": "linux", "processor": "x86_64", "config": "debug", "project": "tool",
              "test": { "all": { "runner": "ctest", "args": ["--test-dir", "{buildDir}"], "successPattern": "passed" } }
            },
            "silent": { "os": "linux", "processor": "x86_64", "config": "debug", "project": "tool" }
          },
          "legSets": { "both": ["debug", "release"] }
        }
        """, JsonConfigOptions.Default)!;
}
