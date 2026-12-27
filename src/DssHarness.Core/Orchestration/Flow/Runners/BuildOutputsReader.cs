using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One system a project is built on, and what its build directory held there.</summary>
/// <param name="Name">The operating system.</param>
/// <param name="Files">The files of the build directory one may be taken from (<see cref="BuiltFile.Witnesses"/>), in its list's order; null where no leg of the step ran there.</param>
public sealed record BuildOutputsSystem(string Name, IReadOnlyList<BuiltFile>? Files);

/// <summary>What a model is asked: which file witnesses a project's build on each of these systems.</summary>
/// <param name="Run">The step that asks.</param>
/// <param name="Context">The repository and its configuration.</param>
/// <param name="Layout">The run's layout.</param>
/// <param name="HandoffSeconds">What the run's workflow gives an agent to hand off.</param>
/// <param name="Project">The project.</param>
/// <param name="Systems">The systems asked for.</param>
public sealed record BuildOutputsAsk(FlowStepRun Run, HarnessContext Context, OrchestratorLayout Layout, int? HandoffSeconds, ProjectConfig Project, IReadOnlyList<BuildOutputsSystem> Systems);

/// <summary>One file a model proposes, with the line of the repository it says shows it: nothing of it is checked yet.</summary>
/// <param name="System">The operating system.</param>
/// <param name="Path">The file, by its path in the build directory.</param>
/// <param name="File">The file of the repository, from its root.</param>
/// <param name="Line">The line, from one; 0, which is no line, for a number no line has.</param>
/// <param name="Text">What the model says that line says.</param>
public sealed record BuildOutputsProposed(string System, string Path, string File, int Line, string Text);

/// <summary>What a model answered.</summary>
/// <param name="Entries">Each file it proposes; none where it found none.</param>
/// <param name="Model">The model.</param>
/// <param name="NotObtained">Why there is no answer; null where there is one.</param>
public sealed record BuildOutputsProposal(IReadOnlyList<BuildOutputsProposed> Entries, string? Model = null, string? NotObtained = null);

/// <summary>Asks a model which file witnesses a project's build, out of the files the build left and by what the repository's build files say.</summary>
public interface IBuildOutputsReader
{
    /// <summary>Asks once. Whatever keeps the model from answering is said in the answer; only a stop, a place that could not be looked at and a defect are raised.</summary>
    /// <param name="ask">What is asked.</param>
    /// <param name="cancellationToken">Stops the model.</param>
    Task<BuildOutputsProposal> ReadAsync(BuildOutputsAsk ask, CancellationToken cancellationToken);
}

/// <summary>
/// The one small call behind <see cref="BuildOutputsFill"/>: this build's own agent and prompt
/// (<see cref="WorkflowTemplates.OutputsAgent"/>), on the configuration's <c>fast</c> tier, reading the main checkout and
/// writing nothing, its answer held to a schema whose systems are those asked for. Its records are kept under the asking
/// step's <c>advice/&lt;n&gt;/</c>, as an advice's are, and its turns are charged to that step as they come.
/// </summary>
/// <param name="runner">Works the agent, whatever the client is.</param>
/// <param name="fileSystem">Keeps its records.</param>
/// <param name="store">Keeps the run's refused keys, which its order passes over.</param>
/// <param name="keys">The slot the entry's keys are read from.</param>
/// <param name="isolation">Decides the isolation a client's process is started in.</param>
/// <param name="updates">Finds the Claude Code the order starts; null where nothing does.</param>
public sealed class BuildOutputsReader(IAgentRunner runner, IFileSystem fileSystem, OrchestrationStore store, AgentKeyStore keys, IAgentIsolation isolation, Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null) : IBuildOutputsReader
{
    /// <summary>The tier the call runs on.</summary>
    public const string Tier = "fast";

    /// <summary>How many files of a list the prompt holds; the list's file, which the prompt names, holds every one.</summary>
    private const int Shown = 200;

    /// <inheritdoc/>
    public async Task<BuildOutputsProposal> ReadAsync(BuildOutputsAsk ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ask);

        try
        {
            return await AskedAsync(ask, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (!cancellationToken.IsCancellationRequested && FlowAdvice.OfFailure(failed, directory: null) is { Untold: null } failing)
        {
            return new([], NotObtained: failing.NotObtained);
        }
    }

    private async Task<BuildOutputsProposal> AskedAsync(BuildOutputsAsk ask, CancellationToken cancellationToken)
    {
        var (context, layout) = (ask.Context, ask.Layout);
        var (definition, problems) = AgentDefinitionParser.Parse(Shipped($"agents/{WorkflowTemplates.OutputsAgent}.md"), WorkflowTemplates.OutputsAgent);

        if (definition is null || problems.Count > 0)
        {
            throw new HarnessException(HarnessExit.InternalError, $"this build's own agents/{WorkflowTemplates.OutputsAgent}.md does not read: {string.Join("; ", problems)}");
        }

        if (AgentProviders.Resolve(context.Config) is not { Providers: { } providers })
        {
            return new([], NotObtained: "the configuration's agent providers do not resolve, so there is no model to ask");
        }

        if (AgentResolution.Of(providers, Tier, model: null, effort: null, effortByModel: null, client: null, definition) is not { } resolution)
        {
            return new([], NotObtained: $"tierConfig names no '{Tier}' tier, so there is no model to ask");
        }

        var launch = new ReasonLaunch(fileSystem, keys, updates, isolation);
        var refusedKeys = new FlowRefusedKeys(fileSystem, store, TimeProvider.System);
        var session = store.ReadOwner(layout);
        var order = launch.Order(providers, resolution, context.Layout, refusedKeys: refusedKeys.Of(layout, session));
        var program = await launch.ProgramAsync(context.Layout, providers, order, Agents.ClaudeCode.ClaudeCodeAsker.Run($" ({ask.Run.Spelling})"), change: false, cancellationToken).ConfigureAwait(false);

        if (program.Refusal is { } notFound)
        {
            return new([], NotObtained: notFound.Message);
        }

        order = program.Order;

        var directory = AdvisorRunner.NextAdviceDirectory(fileSystem, layout, ask.Run.Instance, ask.Run.WorksIn);
        var workspace = launch.Workspace(record: null, context.Layout, Path.Combine(directory, OrchestratorLayout.WorkDirectoryName), layout, store.MadeAt(layout));
        var ground = AgentStepGround.Of(
            context.Config,
            definition,
            new WorkflowStep { Name = WorkflowTemplates.OutputsAgent, Type = "reason" },
            workspace,
            webSearchGiven: false,
            await launch.HiddenAsync(context.Config, context.Layout, cancellationToken).ConfigureAwait(false),
            readsOnly: true);
        using var isolated = await launch.IsolationAsync(context.Config, ground, context.Layout, directory, order, cancellationToken).ConfigureAwait(false);

        // One answer is all it is asked for: one that does not read is no proposal, and a person is asked.
        var request = new AgentStepRequest(
            layout.Name,
            WorkflowTemplates.OutputsAgent,
            $"{ask.Run.Instance}/{AdvisorRunner.AdviceDirectoryName}/{Path.GetFileName(directory)}",
            Attempt: 1,
            WorkflowTemplates.OutputsAgent,
            Provider: null,
            resolution.Serving.Client,
            Tier,
            resolution.Serving.Model,
            Effort: null,
            Fallback: null,
            definition.Prompt,
            PromptOf(ask, workspace.WorkDirectory),
            ResumeTemplate: null,
            workspace,
            new AgentOutput(WorkflowTemplates.OutputsAgent, SchemaOf(ask), MaxRepairs: 0),
            Conversation: null,
            new AgentLimits(definition.MaxTurns, definition.MaxBudgetUsd, definition.MaxMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null, definition.StallSeconds, ask.HandoffSeconds),
            Mask: launch.Mask(context.Layout, providers))
        {
            Ground = ground,
            Isolation = isolated,
            Credential = order.FirstOrDefault(entry => entry.Usable)?.Credential,
            Withheld = [.. providers.Appointed().Select(appointed => appointed.Name)],
            Order = order,
            RefusedKeys = refusedKeys.RecordingIn(layout, session),
            Program = program.Program,
            ProgramVersion = program.Version,
            RecordDirectory = directory,
            SessionsDirectory = Path.Combine(directory, OrchestratorLayout.SessionsDirectoryName),
        };
        var result = await runner.RunAsync(request, new AgentRunSpend(providers, resolution.Serving.Model, ask.Run.Events), cancellationToken).ConfigureAwait(false);

        return result.Status == AgentRunStatus.Completed && result.StructuredOutput is { Length: > 0 } json && JsonDepth.ParseNode(json)?["entries"] is JsonArray entries
            ? new([.. entries.OfType<JsonObject>().Select(entry => new BuildOutputsProposed(Text(entry, "system"), Text(entry, "path"), Text(entry, "file"), Schemas.JsonSchemaSubset.Integer(entry["line"]) ?? 0, Text(entry, "text")))], result.Model)
            : new([], result.Model, result.Error ?? "its run ended without an answer");

        static string Text(JsonObject entry, string member) => entry[member]!.GetValue<string>();
    }

    /// <summary>The schema of the answer: entries of the systems asked for alone, each with the line that shows it.</summary>
    private static string SchemaOf(BuildOutputsAsk ask)
    {
        static JsonObject Of(string type, string description) => new() { ["type"] = type, ["description"] = description };

        var system = Of("string", "The operating system the file is made on.");
        system["enum"] = new JsonArray([.. ask.Systems.Select(system => (JsonNode?)system.Name)]);

        var properties = new JsonObject
        {
            ["system"] = system,
            ["path"] = Of("string", "The file, by its path from the build directory, as the list has it."),
            ["file"] = Of("string", "The committed file of the repository that shows the build makes it, from the repository's root."),
            ["line"] = Of("integer", "The line of that file, from 1."),
            ["text"] = Of("string", "What that line says, copied."),
        };

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["entries"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "At most one for each system; none for a system nothing in the repository shows.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["required"] = new JsonArray([.. properties.Select(property => (JsonNode?)property.Key)]),
                        ["properties"] = properties,
                        ["additionalProperties"] = false,
                    },
                },
            },
            ["required"] = new JsonArray("entries"),
            ["additionalProperties"] = false,
        }.ToText(JsonStateFile.LineOptions);
    }

    /// <summary>The prompt: the project, where the repository is, and each system with the files its build left, a longer list whole in the agent's own work directory.</summary>
    private string PromptOf(BuildOutputsAsk ask, string workDirectory)
    {
        var systems = ask.Systems.Select(system =>
        {
            if (system.Files is not { } files)
            {
                return $"### {system.Name}\n\nNo build ran there in this step, so there is no list.";
            }

            var shown = string.Join('\n', files.Take(Shown).Select(file => file.Path));

            if (files.Count <= Shown)
            {
                return $"### {system.Name}\n\n{shown}";
            }

            var copy = Path.Combine(workDirectory, $"{system.Name}.txt");
            fileSystem.WriteAllTextAtomic(copy, string.Concat(files.Select(file => $"{file.Path}\n")), CancellationToken.None);

            return $"### {system.Name}\n\n{shown}\n\nThese are the first {Shown.ToString(CultureInfo.InvariantCulture)} of {files.Count.ToString(CultureInfo.InvariantCulture)}; every one is in '{copy}'.";
        });
        var given = new JsonObject
        {
            ["project"] = ask.Project.Name,
            ["type"] = ask.Project.Type,
            ["path"] = ask.Project.Path,
            ["root"] = ask.Context.Layout.MainCheckoutRoot,
            ["systems"] = string.Join("\n\n", systems),
        };

        return FlowTemplate.Fill(
            Shipped($"prompts/{WorkflowTemplates.OutputsPrompt}.md"),
            path => path.Root == "outputs" ? new(FlowValue.Of(given), 0) : new(FlowValue.Missing, 0),
            out var problem)
            ?? throw new HarnessException(HarnessExit.InternalError, problem!);
    }

    private static string Shipped(string file)
        => WorkflowTemplates.TextOf(file) ?? throw new HarnessException(HarnessExit.InternalError, $"this build ships no {file}: it is incomplete");
}
