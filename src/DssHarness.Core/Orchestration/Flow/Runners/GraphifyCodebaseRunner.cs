using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>graphify-codebase</c> step: one sync of the run's one codebase graph, wherever the flow puts it - each instance,
/// visit and retry one more, a sync of a tree that did not change reading nothing - of the base, or with <c>in</c> of that
/// agent's view. Its output is that sync's. A graph is a map, never red over what it holds: the step fails over a file it
/// could not read only where its <c>failOn: incomplete</c> says so (<see cref="HarnessExit.CommandFailed"/>). It is refused
/// (<see cref="HarnessExit.Refused"/>) where the agent it names has no worktree to list; and it fails where git could not be started (<see cref="HarnessExit.ToolMissing"/>) or
/// failed to list the tree (<see cref="Git.GitFailure.Exit"/>). No path of the graph is held to a length: this tool
/// alone writes and reads it, and reaches a path past Windows' 260 characters as any other. What a language's resolver lacked
/// to bind a project of the tree - a tool that is not installed here - is said as the step ends, before an agent spends anything,
/// and stands among its output's notes.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="graph">Syncs the graph.</param>
/// <param name="store">Reads the record of the agent a step names with <c>in</c>.</param>
/// <param name="says">Says what a language's resolver lacked.</param>
public sealed class GraphifyCodebaseRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    ICodebaseGraphService graph,
    OrchestrationStore store,
    IHarnessOutput says) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "graphify-codebase";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);

        // The run's one shape, the same every sync of its graph is made under (FlowUse.GraphOf).
        var request = FlowGraphSyncs.RequestOf(context, place, run.Spelling, rebuild: run.Step.Rebuild == true);

        if (run.Step.In is { } named)
        {
            // The view of the worktree of the agent the step's create-agent made, which the step waited for; an agent that
            // only reads is synced the base here - its own tree's view is its reason step's, synced once that step readied
            // the tree (FlowGraphSyncs.ViewsOwnTree).
            if (run.WorksIn is not { } agent)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' syncs the view of the agent '{named}' makes, and the run has made none for it");
            }

            switch (store.ReadAgent(layout, agent))
            {
                case { State: AgentStates.Live } record when FlowGraphSyncs.WorktreeOf(store.FileSystem, agent, record, context.Layout, run.Step) is { } worktree:
                    request = request with { Worktree = worktree };
                    break;

                case { State: AgentStates.Live, Reads: true }:
                    break;

                default:
                    return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"'{run.Spelling}' syncs the view of agent '{agent}' of '{place.Run}', which has no worktree to list. Nothing was synced.");
            }
        }

        var synced = await graph.SyncAsync(request, cancellationToken).ConfigureAwait(false);

        var lacking = await LackingAsync(layout, synced.View == request.Worktree?.Agent ? synced.View : null, request.AgentsWork, cancellationToken).ConfigureAwait(false);

        foreach (var lack in lacking)
        {
            says.Info("graph", lack);
        }

        var output = Output(synced, lacking);

        if (run.Step.FailOn == WorkflowStepTypes.GraphIncomplete && synced.Unreadable is { Count: > 0 } unreadable)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.CommandFailed,
                $"the graph has {ReportText.Counted(unreadable.Count, "file")} it could not read, and the step says failOn: incomplete: {Names.Line([.. unreadable.Select(file => $"{file.Path} ({file.Why})")], $"the view '{synced.View}', its files of state {CodeFileStates.Unreadable}")}",
                output);
        }

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);
    }

    /// <summary>What a language's resolver lacked to bind each project of the view just synced (<see cref="CodebaseAffectedIndex.Lacking"/>), a sentence each: what of the tree no agent's question and no choice of tests sees the references of.</summary>
    private async Task<IReadOnlyList<string>> LackingAsync(OrchestratorLayout layout, string? agent, GraphAgentsWork? agentsWork, CancellationToken cancellationToken)
    {
        if (await graph.ReadOnlyAsync(layout, agent, agentsWork, cancellationToken).ConfigureAwait(false) is not { } read)
        {
            return [];
        }

        using var holding = read;
        var queries = new CodebaseGraphQueries(read);
        var lacks = new CodebaseAffectedLacks(queries, queries.Affecting, queries.Affecting.Lacking);
        return [.. lacks.Lacking.Zip(lacks.Runs, (lacking, runs) => $"{lacking.Lack.Said}; {runs}")];
    }

    /// <summary>The step's output: the sync's, as its type's built-in schema names it, with what it lacked among its notes.</summary>
    private static JsonObject Output(CodebaseGraphSynced synced, IReadOnlyList<string> lacking)
        => new()
        {
            ["graph"] = synced.Graph,
            ["view"] = synced.View,
            ["commit"] = synced.Commit,
            ["dirty"] = synced.Dirty,
            ["files"] = synced.Files,
            ["extracted"] = synced.Extracted,
            ["reused"] = synced.Reused,
            ["removed"] = synced.Removed,
            ["nodes"] = synced.Nodes,
            ["edges"] = synced.Edges,
            ["edgeKinds"] = new JsonArray([.. synced.EdgeKinds.Select(kind => (JsonNode)new JsonObject
            {
                ["kind"] = kind.Kind,
                ["count"] = kind.Count,
            })]),
            ["languages"] = new JsonArray([.. synced.Languages.Select(language => (JsonNode)new JsonObject
            {
                ["language"] = language.Language,
                ["files"] = language.Files,
                ["nodes"] = language.Nodes,
            })]),
            ["skipped"] = new JsonArray([.. synced.Skipped.Select(file => (JsonNode)new JsonObject
            {
                ["path"] = file.Path,
                ["state"] = file.State,
                ["why"] = file.Why,
            })]),
            ["notes"] = new JsonArray([.. synced.Notes.Concat(lacking).Select(note => (JsonNode)note)]),
            ["seconds"] = synced.Seconds,
        };
}
