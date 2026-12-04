using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// build_leg and run_runner are offered where the run gives them - build_leg with its builds, run_runner with runners to
    /// run, its schema naming each - to a ground that runs alone, each standing alone in its turn and holding a side-task's
    /// lock as measure does. A call is handed its id, what it asks, where its records go - its tool's own folder of the
    /// step's directory, by that id - and what the agent may read; it is answered with what it asked, then the leg step's
    /// own output, kept masked in the call's records: done where every leg passed, failed otherwise, and failed with why
    /// where nothing ran.
    /// </summary>
    [Fact]
    public async Task TheLegTools_AreOfferedWhereTheRunGivesThem_AndEachCallIsAnsweredAsALegStepAnswers()
    {
        AgentBuildCall? built = null;
        AgentRunnerCall? ran = null;
        var legs = new AgentLegs
        {
            Build = (call, _) =>
            {
                built = call;
                return Task.FromResult(new AgentLegRun(new JsonObject { ["passed"] = call.KeepGoing, ["summary"] = "built with s3cr3t-value" }, Refusal: null));
            },
            RunRunner = (call, _) =>
            {
                ran = call;
                return Task.FromResult(call.Runner == "bench" ? new AgentLegRun(new JsonObject { ["passed"] = true }, Refusal: null) : AgentLegRun.Refused("the runner 'lint' writes the tree"));
            },
            Runners = ["bench", "lint"],
        };
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), legs: legs);
        var schema = JsonNode.Parse(runtime.Tools.Single(tool => tool.Name == AgentLegCalls.RunRunnerToolName).Schema)!;

        Assert.Contains(AgentLegCalls.BuildToolName, runtime.Tools.Select(tool => tool.Name));
        Assert.Equal(["bench", "lint"], schema["properties"]!["runner"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()));
        Assert.DoesNotContain(runtime.Tools, tool => tool.Name is AgentLegCalls.BuildToolName or AgentLegCalls.RunRunnerToolName && !tool.Barrier);
        Assert.DoesNotContain(Open(capabilities: [AgentCapability.Read, AgentCapability.Write], legs: legs).Tools, tool => tool.Name is AgentLegCalls.BuildToolName or AgentLegCalls.RunRunnerToolName);
        Assert.DoesNotContain(AgentLegCalls.RunRunnerToolName, Open(legs: legs with { Runners = [] }).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentLegCalls.BuildToolName, Open(legs: legs with { Build = null }).Tools.Select(tool => tool.Name));
        Assert.True(runtime.Alone(new AgentToolCallRequest("call_9", AgentLegCalls.BuildToolName, """{"legs":["windows"]}""")));
        Assert.True(runtime.Alone(new AgentToolCallRequest("call_9", AgentLegCalls.RunRunnerToolName, """{"runner":"bench"}""")));

        // Its legs hold the main tree themselves, once admitted: the call holds none of it as it is served.
        Assert.False(runtime.Locks(new AgentToolCallRequest("call_9", AgentLegCalls.RunRunnerToolName, """{"runner":"bench"}""")));

        var green = await Call(runtime, AgentLegCalls.BuildToolName, "toolu_01:B", ("legs", new[] { "windows" }), ("keep_going", true));
        var records = AgentLegCalls.RecordsOf(_step, AgentLegCalls.BuildToolName, "toolu_01:B");

        Assert.True(green.Ok, green.Text);
        Assert.Equal(("toolu_01:B", "windows", true, records), (built!.Id, Assert.Single(built.Legs), built.KeepGoing, built.Records));
        Assert.Equal(Path.Combine(_step, "builds", AgentCallRecords.NameOf("toolu_01:B")), records);
        Assert.True(built.Reads(Path.Combine(_worktree, "build", "native.build.log")));
        Assert.Equal(
            new JsonObject { ["legs"] = new JsonArray("windows"), ["keepGoing"] = true, ["passed"] = true, ["summary"] = "built with ***", ["records"] = records }.ToJsonString(),
            JsonNode.Parse(green.Text)!.ToJsonString());
        Assert.Equal(JsonNode.Parse(green.Text)!.ToJsonString(), JsonNode.Parse(File.ReadAllText(Path.Combine(records, AgentLegCalls.CallFileName)))!.ToJsonString());

        Assert.False((await Call(runtime, AgentLegCalls.BuildToolName, "call_2", ("legs", new[] { "windows" }))).Ok);

        var bench = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_3", ("runner", "bench"), ("inputs", new[] { new { name = "size", value = "3" }, new { name = "rounds", value = "2" } }));

        Assert.True(bench.Ok, bench.Text);
        Assert.Equal(("bench", 0, AgentLegCalls.RecordsOf(_step, AgentLegCalls.RunRunnerToolName, "call_3")), (ran!.Runner, ran.Legs.Count, ran.Records));
        Assert.Equal(Path.Combine(_step, "runner-runs", AgentCallRecords.NameOf("call_3")), ran.Records);
        Assert.Equal([("rounds", "2"), ("size", "3")], ran.Inputs.OrderBy(input => input.Key, StringComparer.Ordinal).Select(input => (input.Key, input.Value)));
        Assert.Equal("""{"size":"3","rounds":"2"}""", JsonNode.Parse(bench.Text)!["inputs"]!.ToJsonString());

        var refused = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_4", ("runner", "lint"), ("legs", new[] { "windows" }));
        var said = JsonNode.Parse(refused.Text)!;

        Assert.False(refused.Ok);
        Assert.Equal(("windows", false, "the runner 'lint' writes the tree"), (Assert.Single(ran.Legs), said["passed"]!.GetValue<bool>(), said["refused"]!.GetValue<string>()));
    }

    /// <summary>
    /// What no leg tool's call carries is refused before anything runs: an input given twice, and a secret of the run's in
    /// any of its texts - its values reach the command lines its legs run and the run's records. A runner's call hands its
    /// legs what follows its writes of the tree - the run's graph synced by what the tree holds now, by no path - which they
    /// run inside what they hold of the tree where the runner writes it; the runtime follows nothing of a runner's itself.
    /// </summary>
    [Fact]
    public async Task ALegToolsCall_GivingAnInputTwice_OrASecret_RunsNothing_AndARunnerThatWroteIsFollowed()
    {
        var ran = new List<AgentRunnerCall>();
        var followed = new List<AgentGraphWrite>();
        var legs = new AgentLegs
        {
            Measure = (_, _) => throw new InvalidOperationException("nothing is measured"),
            Build = (_, _) => throw new InvalidOperationException("nothing is built"),
            RunRunner = async (call, _) =>
            {
                ran.Add(call);

                // The legs of a runner that writes the tree run what follows its writes as their last in the tree leaves it.
                if (call.Runner == "writer")
                {
                    await call.TreeWritten!();
                }

                return new AgentLegRun(new JsonObject { ["passed"] = false }, Refusal: null);
            },
            Runners = ["bench", "writer"],
        };
        var runtime = Open(
            mask: new Masking("s3cr3t-value", "***"),
            legs: legs,
            graph: new AgentGraphSupport(Tool: null, AfterWriteAsync: (write, _) =>
            {
                followed.Add(write);
                return Task.CompletedTask;
            }));

        var twice = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_1", ("runner", "bench"), ("inputs", new[] { new { name = "size", value = "3" }, new { name = "size", value = "4" } }));

        Assert.False(twice.Ok);
        Assert.Contains("inputs gives 'size' twice: give each input one value", twice.Text, StringComparison.Ordinal);

        (string Tool, (string Name, object? Value)[] Members)[] secrets =
        [
            (AgentLegCalls.RunRunnerToolName, [("runner", "bench"), ("inputs", new[] { new { name = "token", value = "the s3cr3t-value" } })]),
            (AgentLegCalls.BuildToolName, [("legs", new[] { "s3cr3t-value" })]),
            (AgentMeasureSupport.ToolName, [("leg", "windows"), ("variant", "debug"), ("filter", "s3cr3t-value"), ("cell", "x")]),
        ];

        foreach (var (tool, members) in secrets)
        {
            var secret = await Call(runtime, tool, "call_2", members);

            Assert.False(secret.Ok);
            Assert.Contains("the call holds a secret of this run's", secret.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("s3cr3t-value", secret.Text, StringComparison.Ordinal);
        }

        Assert.Empty(ran);

        _ = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_3", ("runner", "bench"));

        Assert.Empty(followed);

        _ = await Call(runtime, AgentLegCalls.RunRunnerToolName, "call_4", ("runner", "writer"));

        Assert.Equal(AgentLegCalls.RunRunnerToolName, Assert.Single(followed).Tool);
        Assert.Null(followed[0].Paths);
    }
}
