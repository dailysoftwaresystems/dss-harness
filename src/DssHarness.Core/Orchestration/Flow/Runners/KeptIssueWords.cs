using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How a run's agents change the issues the repository keeps for later, told to the steps that are given no tool for it: the
/// short word every reason step's run context holds (<see cref="StepRunContext"/>), and the whole of it, with what each tool
/// takes, which <c>orient</c> answers as <c>issueTools</c> for the prompts that plan such a change and check that plan. The
/// tools' own words are the registry's (<see cref="AgentTools.KeptIssueTools"/>), never written a second time.
/// </summary>
internal static class KeptIssueWords
{
    /// <summary>What the run context adds to where the registry is; empty for a run none of whose steps files issues.</summary>
    /// <param name="definition">The workflow the run runs; null for a run of none.</param>
    public static string Short(WorkflowDefinition? definition)
        => Filing(definition).Count == 0
            ? string.Empty
            : " No agent edits those files: the agent whose work leaves or finishes an issue files, adds to or closes it with tools of its own, and that goes in as its work is folded.";

    /// <summary>Who changes an issue kept for later in the run, when it counts, what that means for a work item, and each tool with what it takes.</summary>
    /// <param name="config">The configuration, as it stands.</param>
    /// <param name="definition">The workflow the run runs.</param>
    public static string Whole(HarnessConfig config, WorkflowDefinition definition)
    {
        if (Anchors.AnchorCitationService.RootsOf(config.Anchors).Count == 0)
        {
            return "This repository keeps no issues for later, and no step of this run is given a tool that files one.";
        }

        if (Filing(definition) is not [_, ..] filing)
        {
            return "This repository keeps issues for later in its anchor registry, and no step of this run is given the tools that change them.";
        }

        var said = new StringBuilder("The issues this repository keeps for later are the rows of its anchor registry, and no agent edits the registry's files. These steps, and those that go on with their work, change the issues with the tools below, and what they change goes in as their work is folded: ")
            .AppendJoin(", ", filing)
            .Append(". So a change of an issue belongs to the work item whose work leaves or finishes it: its instructions name the issue and say what each field has to say, and no item owns the registry's files. The tools, whole:");

        foreach (var tool in AgentTools.KeptIssueTools)
        {
            var schema = JsonDepth.ParseNode(tool.Schema)!;
            var must = schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            var fields = schema["properties"]!.AsObject().Select(field => (Name: Said(field.Key, field.Value!), Must: must.Contains(field.Key))).ToList();

            said.Append($"\n- `{tool.Name}`: {tool.Description} It has to be given ").AppendJoin(", ", fields.Where(field => field.Must).Select(field => field.Name));

            if (fields.Exists(field => !field.Must))
            {
                said.Append(". Where there is something to say, it takes ").AppendJoin(", ", fields.Where(field => !field.Must).Select(field => field.Name));
            }

            said.Append('.');
        }

        return said.ToString();
    }

    /// <summary>A field by its name, with the values it may have where its schema names them.</summary>
    private static string Said(string name, JsonNode schema)
        => schema["enum"] is JsonArray values ? $"{name} ({string.Join(", ", values.Select(value => value!.GetValue<string>()))})" : name;

    /// <summary>The steps of the run that say <c>filesIssues</c>, each name once: a workflow used twice declares its own twice.</summary>
    private static List<string> Filing(WorkflowDefinition? definition)
        => definition is null
            ? []
            : [.. FlowScope.Of(definition).OfType("reason").Where(placed => placed.Step.FilesIssues is true).Select(placed => placed.Step.Name).Distinct(StringComparer.Ordinal)];
}
