using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>What list-orchestrator says of a run, its text and its document alike, and the files help names of a step.</summary>
public sealed partial class OrchestrationReportsTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 12, 22, 10, 10, 0, TimeSpan.Zero);

    /// <summary>The document holds each plan update of a run as the report's document does, as the text says where each stands.</summary>
    [Fact]
    public void ListOrchestratorJson_HoldsEachUpdate_AsTheTextSaysIt()
    {
        var updates = new FlowUpdatesFile(
            1,
            "r1",
            AsOf,
            [
                new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Done, AsOf, Amendment: "narrow it"),
                new FlowUpdateEntry("u2", FlowUpdateCauses.Amendment, FlowUpdateStates.Refused, AsOf, Amendment: "widen it", Why: "nothing takes it"),
            ]);
        var run = Run([], updates);

        Assert.Equal(
            ["  plan update u1 (amendment): done", "  plan update u2 (amendment): refused - nothing takes it"],
            Listed(run, json: false).Details!.Where(line => line.StartsWith("  plan update ", StringComparison.Ordinal)));

        var ids = FlowInstanceTree.Of(run.Flow, updates);
        Assert.Equal(
            new JsonArray([.. updates.Updates.Select(update => FlowReports.UpdateOf(update, ids))]).ToJsonString(),
            Node(run)["updates"]!.ToJsonString());
        Assert.Equal("[]", Node(Run([], updates: null))["updates"]!.ToJsonString());
    }

    /// <summary>
    /// An instance only a plan update links - an iteration it added that no step record holds yet - is said by its spelling
    /// in the text and in the document alike: both read the run's instances, and what its updates link, as one tree.
    /// </summary>
    [Fact]
    public void AnInstanceOnlyAnUpdateLinks_IsSpeltAlike_InTextAndJson()
    {
        var loop = FlowInstanceTree.KeyUnder(null, "rounds");
        var added = FlowInstanceTree.KeyUnder(loop, "#2");
        var updates = new FlowUpdatesFile(1, "r1", AsOf, [new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Done, AsOf, Amendment: "more", AddedIteration: added)])
        {
            Links = [new FlowInstanceLink(loop, null, "rounds"), new FlowInstanceLink(added, loop, "#2")],
        };
        var run = Run([added], updates);

        Assert.Contains("  runs next: rounds#2", Listed(run, json: false).Details!);
        Assert.Equal("""["rounds#2"]""", Node(run)["next"]!.ToJsonString());
        Assert.Equal("rounds#2", (string?)Node(run)["updates"]![0]!["addedIteration"]);
    }

    /// <summary>Help names each file and directory a step keeps in its own, by the constants that spell them: one added without its row is missed here.</summary>
    [Fact]
    public void TheOrchestratorsTopic_NamesEveryFileAStepKeeps()
    {
        string[] kept =
        [
            .. typeof(OrchestratorLayout).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && StepsOwn().IsMatch(field.Name))
                .Select(field => (string)field.GetRawConstantValue()!),
            OrchestratorLayout.HandoffFileName,
            OrchestratorLayout.PolicyFileName,
            OrchestratorLayout.AffectedAskFileName,
            OrchestratorLayout.ProofFileName,
            OrchestratorLayout.ProofDirectoryName,
            OrchestratorLayout.ChildrenDirectoryName,
            StoredStream.FileName,
            StoredStream.LogIdFileName,
            AgentRunner.ResultFileName,
        ];
        var help = DssHarness.Core.Help.HelpTopics.Render("orchestrators");

        Assert.Equal([], kept.Where(name => !Regex.IsMatch(help, $"(?m)^ +<step>/{Regex.Escape(name)}(/| |$)")));
        Assert.Contains(OrchestratorLayout.StepNotesFileName, kept);
    }

    [GeneratedRegex("^Step[A-Z].*(File|Directory)Name$")]
    private static partial Regex StepsOwn();

    private static FlowRunInventory Run(IReadOnlyList<string> next, FlowUpdatesFile? updates)
        => new(
            new FlowFile(FlowFile.CurrentSchema, "r1", "flow", new string('0', 64), new Dictionary<string, string>(), nameof(FlowRunStatus.Running), new FlowBudgetRecord(0, 0, 0), 0, [], next, AsOf),
            Questions: null,
            FlowEngineState.NoEngine,
            updates);

    private static CommandOutcome Listed(FlowRunInventory run, bool json)
        => OrchestrationReports.List(
            [new OrchestratorInventory(
                new OrchestratorLayout("r1", Path.Combine(Path.GetTempPath(), "r1")),
                new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = AsOf, Parallel = 4 },
                [],
                [],
                [],
                run)],
            questions: false,
            json);

    private static JsonNode Node(FlowRunInventory run) => JsonNode.Parse(Listed(run, json: true).Data[0])!["orchestrators"]![0]!["run"]!;
}
