using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The files a workflow's definition names, relative to its own directory: the one list the check that each is there
/// (<c>validate-workflow</c>), <c>init</c>, which writes the shipped files a definition names and no other, and
/// <c>export-workflow</c>, which copies them, read.
/// </summary>
public static class WorkflowFiles
{
    /// <summary>One file a definition names.</summary>
    /// <param name="File">The file, as the definition names it, relative to the workflow's directory.</param>
    /// <param name="What">What names it, as a problem about it says it: made only where one does.</param>
    /// <param name="IsSchema">Whether it is a step's schema, which is held to the subset the engine reads as well as found.</param>
    public sealed record Named(string File, Said What, bool IsSchema);

    /// <summary>A use whose workflow sits beyond the directory of the workflow that uses it.</summary>
    /// <param name="Step">The use step at its place: its path is made where a refusal says it.</param>
    /// <param name="Source">The use as written.</param>
    /// <param name="Remote">Whether it names a remote workflow; otherwise a local one outside the directory.</param>
    public sealed record Beyond(FlowScope.Placed Step, string Source, bool Remote);

    /// <summary>Every file a resolved definition names under its own directory, and every use whose workflow sits beyond it.</summary>
    /// <param name="Files">Each file, relative to the workflow's directory with '/', once, in the order they are named.</param>
    /// <param name="Beyond">Each use of a workflow outside the directory or of a remote one, in the order the tree declares them.</param>
    public sealed record Placed(IReadOnlyList<string> Files, IReadOnlyList<Beyond> Beyond);

    /// <summary>
    /// Why a schema the definition names is not one the engine reads, each problem the one check of a schema's text
    /// (<see cref="Schemas.JsonSchemaSubset.TextProblems"/>) says on its own line naming the file and what names it; none
    /// where it is one. Said where a repository's workflow is checked and where this build's own is read, so a
    /// definition never holds over a schema no answer could be held to. Where the files beside the schema are read,
    /// the definitions its references share with them are taken into it first (<see cref="Schemas.JsonSchemaSubset.Shared"/>),
    /// so a schema may hold its work-item shape by one shared definition.
    /// </summary>
    /// <param name="named">The schema, as the definition names it.</param>
    /// <param name="text">Its text.</param>
    /// <param name="neighbours">
    /// The parsed root of the schema file a shared reference names, or null where none is read beside the schema;
    /// null where the files beside it are not read at all, and a shared reference stands refused.
    /// </param>
    public static IReadOnlyList<string> SchemaProblems(Named named, string text, Func<string, JsonObject?>? neighbours = null)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(text);

        return [.. Schemas.JsonSchemaSubset.TextProblems(text, neighbours).Select(problem => $"'{named.File}', {named.What}, is not a schema the engine reads: {problem}")];
    }

    /// <summary>
    /// The file a schema file's neighbour names, as a shared reference writes it: the file under the schema's own
    /// directory of the workflow, one name beside the schema - <c>plan.schema.json</c> of
    /// <c>schemas/plan-audit.schema.json</c> is <c>schemas/plan.schema.json</c>.
    /// </summary>
    /// <param name="named">The schema, as the definition names it.</param>
    /// <param name="beside">The neighbour, as a shared reference names it: one file name, no directory.</param>
    public static string Beside(string named, string beside)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(beside);

        var at = named.LastIndexOf('/');

        return at < 0 ? beside : $"{named[..at]}/{beside}";
    }

    /// <summary>
    /// A schema file's text as the root the engine reads, or <see langword="null"/> where it is none to read: not
    /// there, unreadable, not JSON, or no JSON object - the answer the sharing of a definition takes for a file
    /// beside the schema that answers nothing.
    /// </summary>
    /// <param name="text">The file's text, or null where none was read.</param>
    public static JsonObject? RootOf(string? text)
    {
        try
        {
            return text is not null && JsonDepth.ParseNode(text) is JsonObject root ? root : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The files the definition itself names, beside its steps: the bar for recommendations, each text, the advisor's
    /// agent and prompt, and the reporter's agent with each of its two prompts.
    /// </summary>
    /// <param name="definition">A workflow's parsed definition.</param>
    public static IReadOnlyList<Named> OfDefinition(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var named = new List<Named>();

        if (definition.Recommendations is not null)
        {
            named.Add(new Named(definition.Recommendations, Said.Of("the bar for recommendations"), IsSchema: false));
        }

        if (definition.Texts is { } texts)
        {
            foreach (var (name, file) in texts)
            {
                named.Add(new Named(file, Said.Of($"the text '{name}'"), IsSchema: false));
            }
        }

        if (definition.Advisor is { } advisor)
        {
            named.AddRange(AgentAndPrompt(advisor.Agent, advisor.Prompt, "the advisor"));
        }

        if (definition.Reporter is { } reporter)
        {
            named.AddRange(AgentAndPrompt(reporter.Agent, reporter.StatusPrompt, "the reporter's status prompt"));
            named.AddRange(AgentAndPrompt(reporter.Agent, reporter.AskPrompt, "the reporter's ask prompt"));
        }

        return named;
    }

    /// <summary>The files one step names: its agent, its prompt, its resume prompt, its schema and a pull request's body.</summary>
    /// <param name="step">A step of the definition.</param>
    /// <param name="where">The step, as a problem about one of its files names it: made only where a problem says it.</param>
    public static IReadOnlyList<Named> OfStep(WorkflowStep step, Said where)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(where);

        var named = new List<Named>();

        if (step.Agent is not null)
        {
            named.Add(new Named(AgentFile(step.Agent), new Said(() => $"{where}'s agent"), IsSchema: false));
        }

        if (step.Prompt is { } prompt && !prompt.Contains('{'))
        {
            named.Add(new Named(prompt, new Said(() => $"{where}'s prompt"), IsSchema: false));
        }

        if (step.ResumePrompt is { } resumePrompt && !resumePrompt.Contains('{'))
        {
            named.Add(new Named(resumePrompt, new Said(() => $"{where}'s resume prompt"), IsSchema: false));
        }

        if (step.Outputs is not null)
        {
            named.Add(new Named(step.Outputs, new Said(() => $"{where}'s outputs"), IsSchema: true));
        }

        if (step.Body is not null)
        {
            named.Add(new Named(step.Body, new Said(() => $"{where}'s body"), IsSchema: false));
        }

        return named;
    }

    /// <summary>
    /// The files a use step names in the directory of the workflow it uses: each file it fills a file-kind input of that
    /// workflow with - its with value, else the input's default - each text the used workflow declares, and, where the
    /// use governs itself (<c>useParentLimits: false</c>), the agent and prompts of the advisor and of the reporter the
    /// used workflow declares; none for a step that uses nothing.
    /// </summary>
    /// <param name="step">A step of the resolved definition.</param>
    /// <param name="where">The step, as a problem about one of its files names it: made only where a problem says it.</param>
    public static IReadOnlyList<Named> OfUse(WorkflowStep step, Said where)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(where);

        if (step.Use is not { } use)
        {
            return [];
        }

        var named = new List<Named>();

        foreach (var input in use.Inputs.Where(input => input.Kind == FlowInput.FileKind))
        {
            var given = step.With.TryGetValue(input.Name, out var with);

            if ((given ? with : input.Default) is { Length: > 0 } filled)
            {
                named.Add(new Named(
                    filled,
                    given ? new Said(() => $"the input '{input.Name}' of '{use.Name}', as {where} fills it") : Said.Of($"the input '{input.Name}' of '{use.Name}', by its default"),
                    IsSchema: false));
            }
        }

        foreach (var (name, file) in use.Texts ?? new Dictionary<string, string>())
        {
            named.Add(new Named(file, Said.Of($"the text '{name}' of '{use.Name}'"), IsSchema: false));
        }

        if (use.Own?.Advisor is { } advisor)
        {
            named.AddRange(AgentAndPrompt(advisor.Agent, advisor.Prompt, $"the advisor of '{use.Name}'"));
        }

        if (use.Own?.Reporter is { } reporter)
        {
            named.AddRange(AgentAndPrompt(reporter.Agent, reporter.StatusPrompt, $"the reporter of '{use.Name}''s status prompt"));
            named.AddRange(AgentAndPrompt(reporter.Agent, reporter.AskPrompt, $"the reporter of '{use.Name}''s ask prompt"));
        }

        return named;
    }

    /// <summary>
    /// Every step of the definition at its place - its path made where it is asked for - a group before its members: the
    /// flow's, the recovery's under <c>recover</c>, and each used workflow's recovery under the step that uses it: the
    /// steps whose files the definition names, walked by the one owner of every declared step
    /// (<see cref="FlowScope.Declared"/>), so no step a run can reach is left out of a check.
    /// </summary>
    /// <param name="definition">A workflow's parsed definition.</param>
    public static IEnumerable<FlowScope.Placed> Steps(WorkflowDefinition definition)
        => FlowScope.Declared(definition);

    /// <summary>
    /// Every file a resolved definition names, spelt relative to the workflow's own directory, and every use whose
    /// workflow sits beyond it. A file of a used workflow - its yml, each file a step of it names and each file the use
    /// names in it (<see cref="OfUse"/>) - carries that workflow's own place under this one (<see cref="PlaceOf"/>), so
    /// one flat list names every file of the set the way it sits on the disk; a use of a workflow outside the directory,
    /// or of a remote one, is said apart with nothing of it in the list, for no file of it is under the directory. A
    /// schema is followed by each file beside it whose definitions it takes in, so the set holds every file it is read by.
    /// </summary>
    /// <param name="resolved">The definition as the resolver placed every use in.</param>
    /// <param name="textOf">Reads a file of the set, named as the list names it; null where there is none to read.</param>
    /// <param name="under">
    /// The workflow whose directory's files are asked for, where that is another than the definition's own: what a workflow
    /// that uses it, or one in its folder, reads there; null for the definition's own.
    /// </param>
    public static Placed AllUnder(WorkflowDefinition resolved, Func<string, string?> textOf, string? under = null)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(textOf);

        var files = new List<string>();
        var beyond = new List<Beyond>();

        var root = under ?? resolved.Name;

        if (PlaceOf(root, resolved.Name) is { } own)
        {
            files.AddRange(OfDefinition(resolved).Select(named => Joined(own, named.File)));
        }

        foreach (var placed in Steps(resolved))
        {
            var step = placed.Step;

            var where = new Said(() => $"step '{placed.Path}'");

            if (PlaceOf(root, step.WorkflowOf ?? resolved.Name) is { } place)
            {
                files.AddRange(OfStep(step, where).SelectMany(named =>
                    named.IsSchema ? [Joined(place, named.File), .. TakenIn(Joined(place, named.File), textOf)] : new[] { Joined(place, named.File) }));
            }
            else if (under is null)
            {
                // A step of a workflow beyond the directory is none of the set: the use that placed it is said apart.
                continue;
            }

            // A use left as written - a remote one that a resolution of the repository's own files did not fetch -
            // names no file under the directory.
            if (step.UseSource is { } source)
            {
                beyond.Add(new Beyond(placed, source, Remote: !string.IsNullOrWhiteSpace(source) && WorkflowRemote.Source(source) is not null));
            }

            if (step.Use is not { } use)
            {
                continue;
            }

            if (PlaceOf(root, use.Name) is not { } used)
            {
                beyond.Add(new Beyond(placed, use.Source, WorkflowRemote.Is(use.Name)));
                continue;
            }

            // The used workflow's own yml, under its place by the file name its source ends in.
            files.Add(Joined(used, use.Source[(use.Source.LastIndexOf('/') + 1)..]));
            files.AddRange(OfUse(step, where).Select(named => Joined(used, named.File)));
        }

        return new Placed([.. files.Distinct(StringComparer.Ordinal)], beyond);
    }

    /// <summary>
    /// The files beside the schema at <paramref name="schema"/> that it takes definitions in from, and those they take
    /// theirs in from in turn: each one the one rule of sharing a definition asks for (<see cref="Schemas.JsonSchemaSubset.Shared"/>).
    /// </summary>
    private static IReadOnlyList<string> TakenIn(string schema, Func<string, string?> textOf)
    {
        var taken = new List<string>();

        if (RootOf(textOf(schema)) is { } root)
        {
            _ = Schemas.JsonSchemaSubset.Shared(root, beside =>
            {
                var file = Beside(schema, beside);

                taken.Add(file);
                return RootOf(textOf(file));
            });
        }

        return taken;
    }

    /// <summary>
    /// Where the workflow <paramref name="owner"/> sits under the directory of the workflow <paramref name="root"/>,
    /// with forward slashes: empty for the root's own, its path under the root's directory for one inside it, and null
    /// for one outside it or a remote one - the one placing of a used workflow's files under the workflow that uses it.
    /// </summary>
    /// <param name="root">The workflow whose directory the files are placed under, by its name.</param>
    /// <param name="owner">The workflow a file belongs to, as a step's mark names it; null for the root's own.</param>
    public static string? PlaceOf(string root, string? owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        return owner is null || string.Equals(owner, root, StringComparison.Ordinal)
            ? string.Empty
            : !WorkflowRemote.Is(owner) && owner.StartsWith($"{root}/", StringComparison.Ordinal)
                ? owner[(root.Length + 1)..]
                : null;
    }

    /// <summary>A file of a workflow at <paramref name="place"/> under the root's directory, relative to that directory.</summary>
    private static string Joined(string place, string file) => place.Length == 0 ? file : $"{place}/{file}";

    private static IReadOnlyList<Named> AgentAndPrompt(string agent, string prompt, string what)
        => [new Named(AgentFile(agent), Said.Of($"the agent {what} runs"), IsSchema: false), new Named(prompt, Said.Of($"{what}'s prompt"), IsSchema: false)];

    private static string AgentFile(string agent) => $"{HarnessLayout.WorkflowAgentsDirectoryName}/{agent}.md";
}
