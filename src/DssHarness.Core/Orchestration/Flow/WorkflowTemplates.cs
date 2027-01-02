using System.Reflection;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What making a shipped workflow whole in a repository did.</summary>
/// <param name="Created">
/// Each file written, relative to the repository's root with forward separators, in the order it was written.
/// </param>
/// <param name="Kept">How many of the workflow's files were there already, each left as it was.</param>
/// <param name="Moved">
/// Each file the repository's own definition names that is not there and this tool ships at that path no more
/// (<see cref="WorkflowTemplates.Moved"/>), relative to the workflow's directory with forward separators: not written,
/// for this build's copy of it is written for another layout, and said, so the person is not left with a definition
/// that names a file init never brings back.
/// </param>
/// <param name="Left">
/// Each file of the old layout (<see cref="WorkflowTemplates.Moved"/>) still there that the repository's own definition
/// names no more, relative to the workflow's directory with forward separators: read by nothing, so a change made to it -
/// a prompt the repository wrote its own - reaches no step, and said, so it is carried over rather than lost unseen.
/// </param>
public sealed record ShippedWorkflowFiles(IReadOnlyList<string> Created, int Kept, IReadOnlyList<string> Moved, IReadOnlyList<string> Left);

/// <summary>
/// The workflows this tool ships: the definition of each, which <c>init</c> writes where a repository's configuration
/// declares it, and every file that definition names, embedded whole under the workflow's own layout. The implementation
/// workflow is the one a config <c>init</c> creates declares. The other builds a way to run a leg's tests in shards
/// (<see cref="UnshardedLegs.Workflow"/>) for a repository that declares it: it uses what the implementation workflow uses
/// for that, so each file of it that the implementation workflow has too is that one file.
/// </summary>
/// <remarks>
/// <para>
/// Embedded so the files travel inside the assembly and can never be missing or out of step with
/// the code that reads them. The set is held to the rules by this build's own tests:
/// <see cref="ShippedDefinition"/> reads it back, parses it and holds it to
/// <see cref="WorkflowValidator"/>'s rules, and the suite every release passes asks it, so a build
/// whose own workflow does not hold fails before it ships, rather than writing a definition it
/// refuses. What <see cref="EnsureShipped"/> asks of the build as it writes is that every file of
/// the set is embedded, before the first is written.
/// </para>
/// <para>
/// Nothing that already exists is ever written over: each file of the workflow
/// that is there is kept, whatever it holds, and only one that is missing is written - so an init
/// that stopped part way is finished by the next, and a file a repository edited stays its own.
/// </para>
/// </remarks>
public static class WorkflowTemplates
{
    /// <summary>The name of the workflow <c>init</c> declares in a config it creates.</summary>
    public const string ShippedWorkflowName = "implementation";

    /// <summary>The name of each workflow this tool ships, the implementation one first.</summary>
    public static IReadOnlyList<string> ShippedWorkflows { get; } = [ShippedWorkflowName, UnshardedLegs.Workflow];

    /// <summary>The name of the agent this tool's own report analyst runs as, shipped beside the reporter it takes after.</summary>
    public const string AnalystAgent = "report-analyst";

    /// <summary>The name of the prompt the report analyst is asked with.</summary>
    public const string AnalystPrompt = "analyze";

    /// <summary>The name of the schema the report analyst's answer is held to.</summary>
    public const string AnalystSchema = "analysis";

    /// <summary>The name of the agent this tool's own reader of a project's build outputs runs as (<see cref="BuildOutputsReader"/>).</summary>
    public const string OutputsAgent = "outputs-reader";

    /// <summary>The name of the prompt that reader is asked with.</summary>
    public const string OutputsPrompt = "outputs";

    /// <summary>
    /// The prefix every embedded file of a shipped workflow carries, exactly as the build embeds it: each workflow's own
    /// directory tree under one root, kept with the separators of the machine that built it.
    /// </summary>
    private const string ResourcePrefix = "DssHarness.Core.WorkflowTemplates/";

    /// <summary>
    /// The embedded set, read once: each file's text, by the name of its workflow and its path in that workflow's
    /// directory, spelt with '/' whatever separator the machine that built this assembly used.
    /// </summary>
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Embedded = Work.Once(ReadEmbedded);

    /// <summary>
    /// Each file of the implementation workflow that is another of its files under a second path, by that path: a schema
    /// takes a definition only from a file beside it, so the plan's schema, whose work item two workflows' schemas share, is
    /// in the directory of each.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> AlsoAt = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [$"{UnshardedLegs.Workflow}/schemas/plan.schema.json"] = "schemas/plan.schema.json",
    };

    /// <summary>The agent files the implementation workflow names at its own levels.</summary>
    private static IReadOnlyList<string> Agents =>
    [
        "prioritizer", "triage", "place-finder", "planner", "plan-auditor",
        "scribe", "auditor", "diagnostician", "pre-existing-triage", "advisor", "reporter",
    ];

    /// <summary>The prompt files the implementation workflow names at its own levels.</summary>
    private static IReadOnlyList<string> Prompts =>
    [
        "priority", "triage", "past-owner", "plan", "replan", "plan-update", "plan-audit", "item-audit",
        "anchors", "deferrals", "handoff",
        "self-audit", "way-on", "pr-body",
        "diagnose", "rediagnose", "redirect", "pre-existing", "fix-plan",
        "recommend", "status", "ask",
    ];

    /// <summary>The schema files the implementation workflow names at its own levels.</summary>
    private static IReadOnlyList<string> Schemas =>
    [
        "priority", "triage", "past-owner", "plan", "plan-audit",
        "self-audit", "summary", "diagnosis", "pre-existing", "fix-plan",
    ];

    /// <summary>
    /// The files this build embeds as its own, apart from the workflow's: the report analyst's agent, prompt and
    /// schema, and the agent and prompt of the reader of a project's build outputs, read from the build alone
    /// (<see cref="TextOf"/>) wherever either runs, never a repository's - so each is the same for every repository, and a copy in a repository is
    /// never read. Embedded beside the workflow's files, but not one of them: <see cref="Files"/> is what a workflow's
    /// definition names, and no export writes them, no init gives them back.
    /// </summary>
    public static IReadOnlyList<string> ToolOwnFiles =>
    [
        $"agents/{AnalystAgent}.md",
        $"prompts/{AnalystPrompt}.md",
        $"schemas/{AnalystSchema}.schema.json",
        $"agents/{OutputsAgent}.md",
        $"prompts/{OutputsPrompt}.md",
    ];

    /// <summary>
    /// The agent files the item pipeline names: the workflow its rounds, its recovery and the one that builds a way to
    /// split tests all use.
    /// </summary>
    private static IReadOnlyList<string> PipelineAgents =>
    [
        "implementer", "review-scope", "reviewer-correctness", "reviewer-errors", "reviewer-tests",
        "reviewer-types", "reviewer-comments", "reviewer-simplicity", "reviewer-closure",
    ];

    /// <summary>The prompt files the item pipeline names, the two its uses hand it among them.</summary>
    private static IReadOnlyList<string> PipelinePrompts =>
    [
        "implement", "remedy", "small-mend", "small-request", "redo", "undo", "unblock", "mend", "reconcile", "anchors",
        "closure-record", "home-audit", "rearm",
        "review-scope", "review", "rework",
    ];

    /// <summary>The schema files the item pipeline names.</summary>
    private static IReadOnlyList<string> PipelineSchemas =>
    [
        "implement", "review-scope", "review",
    ];

    /// <summary>
    /// The item pipeline's own files, under its directory in the implementation workflow's, in the order they are
    /// written: the workflow each use names, its agents, its prompts - the two a use hands it among them - and its
    /// schemas.
    /// </summary>
    private static IReadOnlyList<string> PipelineFiles =>
    [
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/implementer.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/review-scope.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-correctness.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-errors.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-tests.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-types.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-comments.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-simplicity.md",
        $"item-pipeline/{HarnessLayout.WorkflowAgentsDirectoryName}/reviewer-closure.md",
        .. PipelinePrompts.Select(prompt => $"item-pipeline/prompts/{prompt}.md"),
        .. PipelineSchemas.Select(schema => $"item-pipeline/schemas/{schema}.schema.json"),
        $"item-pipeline/item-pipeline{HarnessLayout.WorkflowFileExtension}",
    ];

    /// <summary>
    /// The files of the workflow that builds a way to run a leg's tests in shards, under its directory in the
    /// implementation workflow's, in the order they are written.
    /// </summary>
    private static IReadOnlyList<string> ShardTestsFiles =>
    [
        $"{UnshardedLegs.Workflow}/{HarnessLayout.WorkflowAgentsDirectoryName}/shard-builder.md",
        $"{UnshardedLegs.Workflow}/prompts/find.md",
        $"{UnshardedLegs.Workflow}/prompts/again.md",
        $"{UnshardedLegs.Workflow}/schemas/find.schema.json",
        $"{UnshardedLegs.Workflow}/schemas/plan.schema.json",
        $"{UnshardedLegs.Workflow}/{UnshardedLegs.Workflow}{HarnessLayout.WorkflowFileExtension}",
    ];

    /// <summary>
    /// The files the implementation workflow shipped at its own level before its item pipeline became a workflow of its
    /// own, each with the path this build ships it at now, under the pipeline's directory - read forever and never
    /// written: a repository on the old layout whose definition still names one gets it back from no init, for this
    /// build's copy is the pipeline's, written for the new layout and reading its inputs, and init says so.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Moved =>
        PipelineFiles
            .Where(file => !file.EndsWith(HarnessLayout.WorkflowFileExtension, StringComparison.Ordinal))
            .Select(file => (Old: file[(file.IndexOf('/') + 1)..], New: file))
            .Where(pair => !Files.Contains(pair.Old, StringComparer.Ordinal))
            .ToDictionary(pair => pair.Old, pair => pair.New, StringComparer.Ordinal);

    /// <summary>
    /// What init says of a file of the old layout still there that the repository's own definition names no more
    /// (<see cref="ShippedWorkflowFiles.Left"/>): read by nothing, so a change made to it reaches no step.
    /// </summary>
    /// <param name="file">The file, relative to the workflow's directory.</param>
    public static string LeftNote(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return $"{Shown(file)} is of the layout before the item pipeline became a workflow of its own, and the repository's own definition of the "
            + $"{ShippedWorkflowName} workflow reads it no more - it reads {Shown(Moved[file])} - so a change made to it reaches no step: carry what it says "
            + "over to the file read now, then take it out";
    }

    /// <summary>What init says of a file the repository's own definition names that this tool ships elsewhere now (<see cref="Moved"/>).</summary>
    /// <param name="file">The file as the definition names it, relative to the workflow's directory.</param>
    public static string MovedNote(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return $"{Shown(file)} is named by the repository's own definition of the {ShippedWorkflowName} workflow and is not there, and init brings it "
            + $"back no more: this tool ships it as {Shown(Moved[file])} since the item pipeline became a workflow of its own, written for that layout; "
            + $"'{ToolPackage.Command} {WorkflowExportService.CommandName} {ShippedWorkflowName} --shipped --to <dir>' gives the whole of it to compare with";
    }

    /// <summary>
    /// Every file of the implementation workflow, relative to its directory, in the order they are
    /// written.
    /// </summary>
    public static IReadOnlyList<string> Files =>
    [
        .. Agents.Select(agent => $"{HarnessLayout.WorkflowAgentsDirectoryName}/{agent}.md"),
        .. Prompts.Select(prompt => $"prompts/{prompt}.md"),
        .. Schemas.Select(schema => $"schemas/{schema}.schema.json"),
        "recommendations.md",
        "closure.md",
        "done.md",
        "issues-before.md",
        "fixes.md",
        "baseline.md",
        "affected.md",
        "kind.md",
        "tests-kept.md",
        .. PipelineFiles,
        .. ShardTestsFiles,
        $"{ShippedWorkflowName}{HarnessLayout.WorkflowFileExtension}",
    ];

    /// <summary>
    /// Every file of the shipped workflow <paramref name="workflow"/>, relative to its directory, in the order they are
    /// written, its definition last.
    /// </summary>
    /// <param name="workflow">One of <see cref="ShippedWorkflows"/>.</param>
    /// <exception cref="HarnessException">This build's own embedded set of it is broken: exit 70.</exception>
    public static IReadOnlyList<string> FilesOf(string workflow)
        => string.Equals(workflow, ShippedWorkflowName, StringComparison.Ordinal) ? Files : FilesOfShardTests.Value;

    /// <summary>The files of the workflow that builds a way to run a leg's tests in shards: those its definition names, read once.</summary>
    private static readonly Lazy<IReadOnlyList<string>> FilesOfShardTests = Work.Once<IReadOnlyList<string>>(() =>
    [
        .. WorkflowFiles.AllUnder(ShippedDefinition(UnshardedLegs.Workflow), file => TextOf(file, UnshardedLegs.Workflow)).Files,
        $"{UnshardedLegs.Workflow}{HarnessLayout.WorkflowFileExtension}",
    ]);

    /// <summary>
    /// The texts the implementation workflow declares, by name - each the markdown file a prompt reads as
    /// <c>{text.&lt;name&gt;}</c> - read from this build's own embedded definition by the reader's own rules
    /// (<see cref="WorkflowFileParser.TextsOf"/>), in the order of their names: what help says the shipped flow declares
    /// (<see cref="WorkflowKeys.File"/>), so it names every one, and the one it lacks or adds is never said. Read once,
    /// without the table of a file's keys, which the saying is part of.
    /// </summary>
    /// <exception cref="HarnessException">This build's own embedded definition is missing, or its texts do not read: exit 70.</exception>
    public static IReadOnlyList<(string Name, string File)> ShippedTexts => ShippedTextsRead.Value;

    /// <summary>The texts the implementation workflow declares, read once (<see cref="ShippedTexts"/>).</summary>
    private static readonly Lazy<IReadOnlyList<(string Name, string File)>> ShippedTextsRead = Work.Once<IReadOnlyList<(string Name, string File)>>(() =>
    {
        var file = $"{ShippedWorkflowName}{HarnessLayout.WorkflowFileExtension}";

        if (TextOf(file) is not { } definition)
        {
            throw new HarnessException(HarnessExit.InternalError, $"this build embeds no '{file}'; the implementation workflow is incomplete in it");
        }

        try
        {
            return [.. WorkflowFileParser.TextsOf(file, definition).OrderBy(text => text.Key, StringComparer.Ordinal).Select(text => (text.Key, text.Value))];
        }
        catch (HarnessException exception) when (KnownCauses.Answerable(exception))
        {
            throw new HarnessException(HarnessExit.InternalError, $"this build's own implementation workflow does not read:{Environment.NewLine}{ReportText.Sentence(exception.Message)}", exception);
        }
    });

    /// <summary>
    /// The advisor the implementation workflow names, as one line a workflow's file can hold at its top level - YAML's
    /// flow style, each key the block gives in the order a file writes them: what the refusal of a workflow that names no
    /// advisor gives as its fix, so the block it names is the one init writes, read from this build's own embedded
    /// definition by the reader's own rules. Read once.
    /// </summary>
    /// <exception cref="HarnessException">This build's own embedded definition is missing, does not read, or names no advisor: exit 70.</exception>
    public static string ShippedAdvisor => ShippedAdvisorRead.Value;

    /// <summary>The advisor the implementation workflow names, said once (<see cref="ShippedAdvisor"/>).</summary>
    private static readonly Lazy<string> ShippedAdvisorRead = Work.Once(() =>
    {
        var file = $"{ShippedWorkflowName}{HarnessLayout.WorkflowFileExtension}";

        if (TextOf(file) is not { } definition)
        {
            throw new HarnessException(HarnessExit.InternalError, $"this build embeds no '{file}'; the implementation workflow is incomplete in it");
        }

        FlowAdvisor? advisor;

        try
        {
            advisor = WorkflowFileParser.Parse(file, definition).Advisor;
        }
        catch (HarnessException exception) when (KnownCauses.Answerable(exception))
        {
            throw new HarnessException(HarnessExit.InternalError, $"this build's own implementation workflow does not read:{Environment.NewLine}{ReportText.Sentence(exception.Message)}", exception);
        }

        if (advisor is null)
        {
            throw new HarnessException(HarnessExit.InternalError, "this build's own implementation workflow names no advisor");
        }

        var effort = advisor.EffortByModel is { } byModel
            ? $"{{{string.Join(", ", byModel.Select(entry => $"{entry.Key}: {entry.Value}"))}}}"
            : advisor.Effort;
        string?[] keys =
        [
            $"agent: {advisor.Agent}",
            advisor.Tier is { } tier ? $"tier: {tier}" : null,
            advisor.Model is { } model ? $"model: {model}" : null,
            effort is { } level ? $"effort: {level}" : null,
            advisor.Client is { } client ? $"client: {client}" : null,
            $"prompt: {advisor.Prompt}",
            advisor.Retries is { } retries ? $"retries: {retries.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : null,
            advisor.BackoffSeconds is { } seconds ? $"backoffSeconds: {seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : null,
        ];

        return $"advisor: {{{string.Join(", ", keys.OfType<string>())}}}";
    });

    /// <summary>
    /// A shipped workflow's definition, read back from this build's own embedded set, parsed and held to
    /// <see cref="WorkflowValidator"/>'s rules as for a configuration with no <c>commit.template</c>, each embedded schema
    /// held to the subset the engine reads, its paths typed by those schemas and its prompts' placeholders checked. What only a repository can answer - that its files
    /// are there, its legs and runners - is <c>validate-workflow</c>'s to check there.
    /// </summary>
    /// <param name="workflow">One of <see cref="ShippedWorkflows"/>.</param>
    /// <exception cref="HarnessException">
    /// This build's own embedded set is broken: a file is missing, or the definition does not hold.
    /// A defect of the build, not of any repository; exit 70, the code of the tool failing itself.
    /// </exception>
    public static WorkflowDefinition ShippedDefinition(string workflow = ShippedWorkflowName)
    {
        var file = $"{workflow}{HarnessLayout.WorkflowFileExtension}";

        if (TextOf(file, workflow) is not { } definition)
        {
            throw new HarnessException(HarnessExit.InternalError, $"this build embeds no '{file}'; the {workflow} workflow is incomplete in it");
        }

        WorkflowDefinition parsed;

        try
        {
            parsed = WorkflowFileParser.Parse(file, definition);
        }
        catch (HarnessException exception) when (KnownCauses.Answerable(exception))
        {
            throw new HarnessException(
                HarnessExit.InternalError,
                $"this build's own {workflow} workflow does not read:{Environment.NewLine}{ReportText.Sentence(exception.Message)}",
                exception);
        }

        if (!string.Equals(parsed.Name, workflow, StringComparison.Ordinal))
        {
            throw new HarnessException(
                HarnessExit.InternalError,
                $"this build's {workflow} workflow names itself '{parsed.Name}'; it is '{workflow}'");
        }

        // The definition as a run reads it: every use resolved - the item pipeline placed at each of the places that
        // name it - so that what is held to the rules is the tree the engine runs.
        var (resolved, resolution) = WorkflowResolver.Resolve(parsed, workflow, path => Below(workflow, path) is { } below ? TextOf(below, workflow) : null);

        // As for a config with no commit.template: each commit step writes its message. The files are the build's own,
        // so every schema is held to the subset, every path is typed by the schema that holds it and every prompt's
        // placeholder is checked - each in the directory of the workflow that names it, and each file a use names in
        // the used workflow's directory is one of that directory, found where its use is checked.
        IReadOnlyList<string> problems =
        [
            .. resolution,
            .. WorkflowFiles.Steps(resolved)
                .SelectMany(entry => WorkflowFiles.OfStep(entry.Step, new Said(() => $"step '{entry.Path}'"))
                    .Select(named => (entry.Step.WorkflowOf, Named: named)))
                .Where(schema => schema.Named.IsSchema && OwnedText(workflow, schema.WorkflowOf, schema.Named.File) is not null)
                .SelectMany(schema => WorkflowFiles.SchemaProblems(
                    schema.Named,
                    OwnedText(workflow, schema.WorkflowOf, schema.Named.File)!,
                    beside => WorkflowFiles.RootOf(OwnedText(workflow, schema.WorkflowOf, WorkflowFiles.Beside(schema.Named.File, beside))))),
            .. UseFilesOf(resolved),
            .. WorkflowValidator.Validate(resolved, hasCommitTemplate: false, (named, owner) => OwnedText(workflow, owner, named)),
        ];

        if (problems.Count > 0)
        {
            var detail = string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem));

            throw new HarnessException(
                HarnessExit.InternalError,
                $"this build's own {workflow} workflow does not hold:{Environment.NewLine}{detail}");
        }

        return resolved;
    }

    /// <summary>
    /// Why a file a use of the resolved definition names in the used workflow's directory
    /// (<see cref="WorkflowFiles.OfUse"/>) is not one of this build's embedded set: each such file is a file of that
    /// directory, as every file a step of it names is, and one that is missing makes the build's own set incomplete.
    /// </summary>
    private static IReadOnlyList<string> UseFilesOf(WorkflowDefinition resolved)
        =>
        [
            .. WorkflowFiles.Steps(resolved)
                .SelectMany(entry => WorkflowFiles.OfUse(entry.Step, new Said(() => $"step '{entry.Path}'")).Select(named => (entry.Step.Use!.Name, Named: named)))
                .Where(file => OwnedText(resolved.Name, file.Name, file.Named.File) is null)
                .Select(file => $"'{file.Named.File}', {file.Named.What}, is not in this build's embedded set at that path under '{file.Name}'"),
        ];

    /// <summary>
    /// The text of one embedded file of a shipped workflow's set, named by the workflow that owns it: a file of the
    /// workflow itself is named as it names it, and a file of a workflow it uses - the item pipeline's prompts and
    /// schemas - carries that workflow's own place under this one (<see cref="WorkflowFiles.PlaceOf"/>); none for a
    /// workflow outside it, which this build embeds nothing of.
    /// </summary>
    /// <param name="workflow">The shipped workflow.</param>
    /// <param name="owner">The workflow the file belongs to: its path under the workflows root, or null for the shipped one's own.</param>
    /// <param name="named">The file, as the definition names it, relative to its owner's directory.</param>
    private static string? OwnedText(string workflow, string? owner, string named)
        => WorkflowFiles.PlaceOf(workflow, owner) switch
        {
            null => null,
            "" => TextOf(named, workflow),
            var place => TextOf($"{place}/{named}", workflow),
        };

    /// <summary>
    /// A workflow file's path under the directory of the shipped workflow <paramref name="workflow"/>, as the resolver
    /// names it under the workflows root; null where it is outside that directory, which this build embeds nothing of.
    /// </summary>
    private static string? Below(string workflow, string path)
        => path.StartsWith($"{workflow}/", StringComparison.Ordinal) ? path[(workflow.Length + 1)..] : null;

    /// <summary>
    /// Writes each file of a shipped workflow that is missing from its directory under
    /// <paramref name="workflowsDirectory"/>, and keeps each one that is there, whatever it holds. Where the
    /// repository already has its own definition there, only the missing shipped files that definition names are
    /// written: a file taken out with its step stays out.
    /// </summary>
    /// <param name="workflowsDirectory">The repository's workflows directory, under its harness directory.</param>
    /// <param name="fileSystem">Writes the files.</param>
    /// <param name="pathComparison">How this machine compares paths, by which a use that closes a circle is found.</param>
    /// <param name="workflow">One of <see cref="ShippedWorkflows"/>.</param>
    /// <returns>The files written, in the order they were, and how many were kept.</returns>
    /// <exception cref="HarnessException">
    /// The repository's own definition does not read, or uses a workflow that does not resolve
    /// (<see cref="HarnessExit.ConfigInvalid"/>, naming every problem), or cannot be read, a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>, through <see cref="KnownCauses.UnplacedInOtherWords"/>), so which shipped files
    /// it names cannot be told, and nothing is written. A file could not be written, a file failure the harness met alike
    /// (<see cref="HarnessExit.FileFailed"/>): the failure names it and each file written before it, which stay, and init
    /// run again writes what is still missing. Or this build embeds a file of the set no more
    /// (<see cref="HarnessExit.InternalError"/>), and nothing is written.
    /// </exception>
    public static ShippedWorkflowFiles EnsureShipped(string workflowsDirectory, IFileSystem fileSystem, StringComparison pathComparison, string workflow = ShippedWorkflowName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowsDirectory);
        ArgumentNullException.ThrowIfNull(fileSystem);

        // The workflow's own directory, under the workflows directory: everything the definition
        // names lives beside it.
        var directory = Path.Combine(workflowsDirectory, workflow);
        var files = FilesOf(workflow);
        var kept = files.Count(file => fileSystem.IsFileOrRaise(PathOf(directory, file)));

        // Only the implementation workflow was ever shipped in another layout. A file of it still there is asked of the
        // definition, as is every shipped file's absence: one it names no more is read by nothing, and said.
        var before = string.Equals(workflow, ShippedWorkflowName, StringComparison.Ordinal) ? Moved : new Dictionary<string, string>();
        var stale = before.Keys.Where(file => fileSystem.IsFileOrRaise(PathOf(directory, file))).Order(StringComparer.Ordinal).ToList();

        // Every shipped file there and none of the old layout leaves nothing to write or say, whatever the definition
        // names; only then is the definition not asked.
        if (kept == files.Count && stale.Count == 0)
        {
            return new ShippedWorkflowFiles([], kept, [], []);
        }

        var named = Wanted(workflow, directory, fileSystem, pathComparison);
        var left = stale.Where(file => !named.Contains(file, StringComparer.Ordinal)).ToList();
        var missing = files.Where(file => named.Contains(file, StringComparer.Ordinal) && !fileSystem.IsFileOrRaise(PathOf(directory, file))).ToList();

        // A file the definition names that this tool shipped at that path before and ships elsewhere now is said, never
        // written: this build's copy is written for the new layout.
        var moved = named.Where(file => before.ContainsKey(file) && !fileSystem.IsFileOrRaise(PathOf(directory, file))).ToList();

        if (missing.Count == 0)
        {
            return new ShippedWorkflowFiles([], kept, moved, left);
        }

        if (ShippedCopies.LeadsOut(fileSystem, workflowsDirectory, workflow, missing, pathComparison) is { } outside)
        {
            throw new HarnessException(HarnessExit.Refused, $"{outside}; none of the {workflow} workflow's {ReportText.Counted(missing.Count, "missing file")} was written.");
        }

        // Read whole before anything is written, so a build with a broken set writes nothing rather
        // than part of a workflow.
        var contents = files.Select(file => (File: file, Text: TextOf(file, workflow))).ToList();

        if (contents.Any(entry => entry.Text is null))
        {
            var absent = string.Join(", ", contents.Where(entry => entry.Text is null).Select(entry => $"'{entry.File}'"));

            throw new HarnessException(
                HarnessExit.InternalError,
                $"this build embeds no {absent}; the {workflow} workflow is incomplete in it");
        }

        var created = new List<string>();

        foreach (var (file, text) in contents.Where(entry => missing.Contains(entry.File, StringComparer.Ordinal)))
        {
            var path = PathOf(directory, file);

            try
            {
                fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);
                fileSystem.WriteAllTextAtomic(path, text!, CancellationToken.None);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A file failure the harness met writing a place of its own, in that failure's code (16), never a refusal
                // of what was asked: what was written before it stays, a workflow the next init finishes.
                throw KnownCauses.UnplacedInOtherWords(ex, why => NotWritten(workflow, file, why, created, missing.Count));
            }

            created.Add(Shown(file, workflow));
        }

        return new ShippedWorkflowFiles(created, kept, moved, left);
    }

    /// <summary>
    /// The files the workflow in <paramref name="directory"/> names, which the shipped ones <c>init</c> may write are
    /// taken from: the whole shipped set where the repository has no definition of the workflow yet; where it has one,
    /// every file that definition's tree names, and no other - a file a repository took out with its step is not
    /// written back.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The definition there does not read, or a workflow it uses does not resolve - one the repository has, and no
    /// shipped one stands in for, that is not there, does not read, could not be read or closes a circle
    /// (<see cref="HarnessExit.ConfigInvalid"/>, naming every problem); or the definition could not be read, a file
    /// failure the harness met (<see cref="HarnessExit.FileFailed"/>, through <see cref="KnownCauses.UnplacedInOtherWords"/>):
    /// which files it names cannot be told, and none is written in its place.
    /// </exception>
    private static IReadOnlyList<string> Wanted(string workflow, string directory, IFileSystem fileSystem, StringComparison pathComparison)
    {
        var definition = PathOf(directory, $"{workflow}{HarnessLayout.WorkflowFileExtension}");
        var files = FilesOf(workflow);

        if (!fileSystem.IsFileOrUnlooked(definition))
        {
            return files;
        }

        var unread = $"{Shown($"{workflow}{HarnessLayout.WorkflowFileExtension}", workflow)} is the repository's own definition of the "
            + $"{workflow} workflow, and";
        var after = $"so which shipped files it names cannot be told, and none was written; run '{ToolPackage.Command} init' again once it reads";
        string text;

        try
        {
            text = fileSystem.ReadAllText(definition);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"{unread} could not be read ({why.TrimEnd('.')}), {after}.");
        }

        WorkflowDefinition parsed;

        try
        {
            parsed = WorkflowFileParser.Parse(definition, text);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Read from the text in hand, it does not read for what it says alone, in the code the reader gave that.
            throw new HarnessException(
                ex.ExitCode,
                $"{unread} does not read, {after} ('{ToolPackage.Command} {WorkflowValidationService.CommandName} {workflow}' says the same):{Environment.NewLine}{ReportText.Sentence(ex.Message)}",
                ex);
        }

        // The definition resolved as a run reads it, its uses included: what a repository's own definition names is the
        // whole tree it runs, a used workflow's files among them - read from the repository's own workflows directory
        // as a run resolves them, and where a shipped used workflow's file is not there, from the embedded copy this
        // init is about to write, so a pipeline the repository took out whole is written back whole in one run. A
        // remote use names no file of the repository's, and is left as it is written.
        var workflows = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar))!;
        var named = new WorkflowNamedFiles(fileSystem, pathComparison);

        string? ReadUnder(string relative)
        {
            var path = Path.Combine([workflows, .. relative.Split('/')]);
            var shown = $"{HarnessLayout.WorkflowsDirectoryRelative}/{relative}";

            if (!fileSystem.IsFile(path, out var unlooked))
            {
                return unlooked is not null
                    ? throw KnownCauses.Unwalked(unlooked, HarnessExit.ConfigInvalid, why => $"{shown} could not be looked at: {why.TrimEnd('.')}")
                    : Below(workflow, relative) is { } shipped && files.Contains(shipped, StringComparer.Ordinal) ? TextOf(shipped, workflow) : null;
            }

            try
            {
                return fileSystem.ReadAllText(path);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"{shown} could not be read: {why}");
            }
        }

        // Local reads only: no fetch is awaited, so the task is done where it is made and the wait is only that.
        var (resolved, problems, _) = WorkflowResolver.ResolveAsync(
            parsed,
            workflow,
            new WorkflowResolution(ReadUnder, PathComparison: pathComparison, RemoteLeftAsWritten: true)).GetAwaiter().GetResult();

        if (problems.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"{unread} uses what does not resolve, so which shipped files it names cannot be told, and none was written; run '{ToolPackage.Command} init' again once it does "
                    + $"('{ToolPackage.Command} {WorkflowValidationService.CommandName} {workflow}' says the same):{Environment.NewLine}"
                    + ReportText.Sentence(string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem))));
        }

        return WorkflowFiles.AllUnder(resolved, file => ReadUnder($"{workflow}/{file}")).Files;
    }

    /// <summary>Where <paramref name="file"/> of a shipped workflow is, under its <paramref name="directory"/>.</summary>
    private static string PathOf(string directory, string file)
        => Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar));

    /// <summary><paramref name="file"/> of a shipped workflow, relative to the repository's root with forward separators.</summary>
    private static string Shown(string file, string workflow = ShippedWorkflowName)
        => $"{HarnessLayout.WorkflowsDirectoryRelative}/{workflow}/{file}";

    /// <summary>
    /// Why a shipped workflow was left part written: the file that could not be, and what was written before it, which
    /// stays.
    /// </summary>
    private static string NotWritten(string workflow, string file, string why, IReadOnlyList<string> created, int missing)
    {
        var before = created.Count == 0
            ? $"None of the {workflow} workflow's {ReportText.Counted(missing, "missing file")} was written"
            : $"{created.Count} of the {workflow} workflow's {ReportText.Counted(missing, "missing file")} were written "
                + $"before it, and stay: {Names.Line(created, $"'{HarnessLayout.WorkflowsDirectoryRelative}/{workflow}'")}";

        return $"'{Shown(file, workflow)}' could not be written: {ReportText.Sentence(why)} {before}; run '{ToolPackage.Command} init' again "
            + "once it can be, which writes what is still missing and keeps every file there.";
    }

    /// <summary>
    /// The text of one embedded file of a shipped workflow, or <see langword="null"/> where this build holds none: the
    /// workflow's own file; for the one that is not the implementation workflow, else that one's at the same path; and
    /// for a path another of its files is at too, that file's.
    /// </summary>
    /// <param name="relative">The file's path, relative to the workflow's directory, with forward separators.</param>
    /// <param name="workflow">One of <see cref="ShippedWorkflows"/>.</param>
    public static string? TextOf(string relative, string workflow = ShippedWorkflowName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relative);

        return Embedded.Value.GetValueOrDefault($"{workflow}/{relative}")
            ?? (!string.Equals(workflow, ShippedWorkflowName, StringComparison.Ordinal) ? TextOf(relative)
                : AlsoAt.TryGetValue(relative, out var file) ? TextOf(file)
                : null);
    }

    /// <summary>
    /// Reads the embedded set whole: every resource under the workflows' root, its path taken relative to that root, as
    /// the fixture this tool sweeps is read.
    /// </summary>
    private static IReadOnlyDictionary<string, string> ReadEmbedded()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The resource '{name}' this assembly lists is not in it.");
            using var reader = new StreamReader(stream);

            // Embedded under its workflow's own name, with the separator of the machine that built it: Windows' on Windows.
            files[SpeltPath.WindowsForward(name[ResourcePrefix.Length..])] = reader.ReadToEnd();
        }

        return files;
    }
}
