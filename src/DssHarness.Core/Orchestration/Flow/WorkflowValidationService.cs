using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Checks the workflows a repository declares: that each definition file reads, holds, and names
/// files that are there - the one command that reads a workflow's whole definition and its files
/// together.
/// </summary>
/// <remarks>
/// The pure rules live in <see cref="WorkflowValidator"/>, the file's shape in
/// <see cref="WorkflowFileParser"/>; this adds what only the repository can answer: that the file
/// is where the configuration says it is, that the workflow's directory, its definition and the
/// files the definition names are the repository's own, inside the workflow's directory, that each
/// schema a step names is one the engine reads, and that
/// what the definition asks of the configuration holds: the legs and runners it names are
/// declared, a runner that writes the tree works in an agent's worktree, a commit step fills the
/// commit template, the agents a run makes are named within the worktrees' bound, and where it runs
/// tests in shards that nothing says how to split, a step of it builds a way.
/// </remarks>
public interface IWorkflowValidationService : DssHarness.Core.Application.IUseCase
{
    /// <summary>
    /// Validates the declared workflow <paramref name="named"/>, or every one the configuration
    /// declares where it names none.
    /// </summary>
    /// <param name="startDirectory">A directory inside the repository.</param>
    /// <param name="named">A workflow's name, as <c>workflows</c> declares it; <see langword="null"/> for every one.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <param name="recorded">
    /// What a run already began with, where the check is one that goes on with it: each remote use its definition
    /// holds is resolved to the commit the run recorded, read from the run's own copy first, so a tag or branch that
    /// moved since, a pruning of the cache or the network not there changes no run already started. Null where no run's
    /// own record stands behind the check.
    /// </param>
    /// <exception cref="HarnessException">
    /// <paramref name="named"/> is a workflow the configuration does not declare
    /// (<see cref="HarnessExit.UsageError"/>); or the configuration does not load, or the tree cannot
    /// be resolved. A workflow with problems is reported, not thrown, and so is a configuration that
    /// declares none.
    /// </exception>
    Task<WorkflowValidationReport> CheckAsync(string startDirectory, string? named, CancellationToken cancellationToken = default, WorkflowRunRecord? recorded = null);

    /// <summary>
    /// Validates the declared workflow <paramref name="named"/> as it would stand with <paramref name="planned"/> written:
    /// what a change of its files is held to before a word of it is written.
    /// </summary>
    /// <param name="startDirectory">A directory inside the repository.</param>
    /// <param name="named">A workflow's name, as <c>workflows</c> declares it.</param>
    /// <param name="planned">The text of each file as it would stand, by its whole path; every other is read where it is.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="HarnessException">As the check of a workflow as it stands.</exception>
    Task<WorkflowValidationReport> CheckAsync(string startDirectory, string named, IReadOnlyDictionary<string, string> planned, CancellationToken cancellationToken = default);
}

/// <summary>
/// What a run already began with, which a check that goes on with it is held to: the definition it froze, each remote
/// use of which names the commit it resolved to, and the copy the run keeps of the remote workflows it began with
/// (<see cref="WorkflowCache.OfRun"/>) - read first for each of those commits, before the user's workflow cache and the
/// forge (<see cref="WorkflowRemoteFetcher.ResolveAsync"/>), so the check reads the very bytes the run's steps read.
/// </summary>
/// <param name="Definition">The definition the run began with, as it froze it.</param>
/// <param name="Kept">The run's own copy of the remote workflows it began with.</param>
public sealed record WorkflowRunRecord(WorkflowDefinition Definition, WorkflowCache Kept);

/// <summary>What checking one declared workflow found.</summary>
/// <param name="Name">The workflow, as <c>workflows</c> declares it.</param>
/// <param name="Lines">
/// One line saying what it is, where it holds, and under it one for each workflow it uses, each test step asking for more
/// shards than may run at once, and each of its agents' models and levels; one line for each problem, where it does not.
/// </param>
public sealed record WorkflowCheck(string Name, IReadOnlyList<string> Lines)
{
    /// <summary>Whether it holds: its first line says so, whatever its agents' models and levels add under it.</summary>
    public bool Holds => Lines is [var line, ..] && WorkflowValidationReport.Holds(line);

    /// <summary>
    /// The definition that held, as it was read and checked; <see langword="null"/> where it does not hold. What a command
    /// that goes on from a check reads, so that what it acts on is what was checked, never the file read a second time.
    /// </summary>
    public WorkflowDefinition? Definition { get; init; }

    /// <summary>
    /// The definition as it was read, each use resolved, where the check went through to its end, whether the workflow
    /// holds or not; <see langword="null"/> where it stopped at what kept the rest from being looked at - a definition that
    /// is not there or does not read, a directory that leads out, a use that does not resolve - so its lines are not all
    /// that may be wrong.
    /// </summary>
    public WorkflowDefinition? Looked { get; init; }

    /// <summary>
    /// The workflow's directory, every link along it followed, which every file the definition names was found inside;
    /// <see langword="null"/> where it does not hold.
    /// </summary>
    public string? Directory { get; init; }

    /// <summary>
    /// Each remote workflow the check resolved, in the order the definition declares its uses, with every file of its
    /// directory as the check read and hashed it - what a run that starts from the check keeps with its frozen definition
    /// and reads as it runs; empty where the definition uses none, or does not hold.
    /// </summary>
    public IReadOnlyList<WorkflowRemoteResolution> Remotes { get; init; } = [];

    /// <summary>Whether the key slot itself has no problem - a name declared twice, a line that defines nothing -, so that what does not hold is the workflow's or the configuration's.</summary>
    public bool KeysHold { get; init; } = true;

    /// <summary>Whether the check went to resolve a remote use, reading the workflow cache and fetching into it, whether or not the workflow holds.</summary>
    public bool ResolvedRemote { get; init; }

    /// <summary>What each agent a run of it can start needs before it begins (<see cref="WorkflowValidator.AgentNeeds"/>); none where the workflow does not hold.</summary>
    internal IReadOnlyList<WorkflowValidator.AgentNeed> Needs { get; init; } = [];
}

/// <summary>What checking a repository's workflows found, workflow by workflow.</summary>
/// <param name="Root">The tree whose workflows were checked.</param>
/// <param name="Workflows">Each workflow checked, in the order it was asked for; none where the configuration declares none.</param>
/// <param name="Cache">
/// The workflow cache's directory, where the remote workflows a definition uses are read from and fetched into - named on
/// every report, whatever its definitions use; null where the check is given no cache, or no directory of this user's own
/// can be named.
/// </param>
public sealed record WorkflowValidationReport(string Root, IReadOnlyList<WorkflowCheck> Workflows, string? Cache = null)
{
    /// <summary>The directory the tree keeps its workflows in.</summary>
    public string WorkflowsDirectory => Path.Combine([Root, .. HarnessLayout.WorkflowsDirectoryRelative.Split('/')]);

    /// <summary>Every line of every workflow checked, in order: one for a workflow that holds, one per problem of one that does not.</summary>
    public IReadOnlyList<string> Lines => [.. Workflows.SelectMany(workflow => workflow.Lines)];

    /// <summary>Whether a workflow was checked and every one holds: none checked is no pass.</summary>
    public bool Passed => Workflows.Count > 0 && Workflows.All(workflow => workflow.Holds);

    /// <summary>Whether one line says its workflow held.</summary>
    public static bool Holds(string line) => line.StartsWith("ok ", StringComparison.Ordinal);
}

/// <inheritdoc cref="IWorkflowValidationService"/>
public sealed class WorkflowValidationService(
    IHarnessContextLoader contextLoader,
    IFileSystem fileSystem,
    IHostPlatform platform,
    DssHarness.Core.Secrets.AgentKeyStore keys,
    Codebase.CodeGraphExtractors extractors,
    WorkflowRemoteFetcher? remotes = null,
    WorkflowCache? cache = null) : IWorkflowValidationService
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "validate-workflow";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly DssHarness.Core.Secrets.AgentKeyStore _keys = keys;

    /// <summary>
    /// Fetches the remote workflows a definition uses, into the cache this reads them from; null where the check
    /// serves a definition whose workflows are local only, and a remote use is refused saying that.
    /// </summary>
    private readonly WorkflowRemoteFetcher? _remotes = remotes;

    /// <summary>
    /// The hash cache of remote workflows, in this user's own directory for this tool; null where the check serves a
    /// definition whose workflows are local only.
    /// </summary>
    private readonly WorkflowCache? _cache = cache;

    /// <summary>The rule every file a definition names is held to, which a run reads its files by too.</summary>
    private WorkflowNamedFiles _named = new(fileSystem, platform.PathComparison);

    /// <summary>The text of each file about to be written, by its path, which stands for what is there; null where the check is of what is.</summary>
    private IReadOnlyDictionary<string, string>? _planned;

    /// <summary>What this check of one workflow read, by path: each file's digest and whether it says the workflow's steps; null where nothing keeps it.</summary>
    private System.Collections.Concurrent.ConcurrentDictionary<string, WorkflowFileRead>? _read;

    /// <summary>The implementations of the codebase graph's contract, whose names V52 holds <c>codebaseGraph.languages</c> to.</summary>
    private readonly Codebase.CodeGraphExtractors _extractors = extractors;

    /// <inheritdoc/>
    public Task<WorkflowValidationReport> CheckAsync(string startDirectory, string named, IReadOnlyDictionary<string, string> planned, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(planned);

        // Each by the path it is given by and by where the links along that lead, for the check reads by either.
        var texts = new Dictionary<string, string>(StringComparer.FromComparison(_platform.PathComparison));

        foreach (var (path, text) in planned)
        {
            var whole = Path.GetFullPath(path);

            texts[whole] = text;
            texts[_fileSystem.ResolveLinks(whole)] = text;
        }

        return new WorkflowValidationService(_contextLoader, _fileSystem, _platform, _keys, _extractors, _remotes, _cache)
        {
            _planned = texts,
            _named = new WorkflowNamedFiles(_fileSystem, _platform.PathComparison, planned: file => texts.ContainsKey(file) && Takes(file)),
        }.CheckAsync(startDirectory, named, cancellationToken);
    }

    /// <summary>Whether <paramref name="file"/> is there, or is about to be written.</summary>
    private bool IsThere(string file, out Exception? unlooked)
    {
        unlooked = null;

        return (_planned?.ContainsKey(file) == true && Takes(file)) || _fileSystem.IsFile(file, out unlooked);
    }

    /// <summary>Whether a file about to be written at <paramref name="file"/> can be: nothing stands there, or a file.</summary>
    private bool Takes(string file) => _fileSystem.KindOf(file) is PathKind.None or PathKind.File;

    /// <summary>The text of <paramref name="file"/> as it stands, or as it is about to be written.</summary>
    /// <param name="file">The file.</param>
    /// <param name="defines">Whether it says a workflow's steps.</param>
    private string TextAt(string file, bool defines = false)
    {
        var text = _planned?.GetValueOrDefault(file) ?? _fileSystem.ReadAllText(file);
        _read?.TryAdd(file, new(file, WorkflowFilesRead.DigestOf(text), defines));

        return text;
    }

    /// <summary>
    /// Checks one declared workflow, and gives the definition that held the files the check read, as they were written, the
    /// configuration's among them - what a run keeps, to tell a changed workflow from one read in another way.
    /// </summary>
    private async Task<WorkflowCheck> CheckKeptAsync(
        HarnessContext context,
        string name,
        WorkflowRunRecord? recorded,
        System.Runtime.CompilerServices.StrongBox<bool> remote,
        CancellationToken cancellationToken)
    {
        // Each workflow's check keeps its own files, so one checked beside others is given none of theirs.
        var alone = new WorkflowValidationService(_contextLoader, _fileSystem, _platform, _keys, _extractors, _remotes, _cache)
        {
            _planned = _planned,
            _named = _named,
            _read = new(StringComparer.FromComparison(_platform.PathComparison)),
        };
        var check = await alone.CheckAsync(context, name, recorded, remote, cancellationToken).ConfigureAwait(false);

        if (check.Definition is not { } definition)
        {
            return check;
        }

        _ = alone.TextAt(context.Layout.ConfigFile);
        var root = context.Layout.RepositoryRoot;
        var real = _fileSystem.ResolveLinks(root);

        // A file is read by where its links lead, so it is told from the repository's own place or from where that leads.
        string Told(string file)
            => PathContainment.Forward(Path.GetRelativePath(PathContainment.IsStrictlyInside(root, file, _platform.PathComparison) ? root : real, file));

        return check with
        {
            Definition = definition with
            {
                FilesRead = [.. alone._read.Values.Select(file => file with { Path = Told(file.Path) }).OrderBy(file => file.Path, StringComparer.Ordinal)],
            },
        };
    }

    /// <inheritdoc/>
    public async Task<WorkflowValidationReport> CheckAsync(
        string startDirectory,
        string? named,
        CancellationToken cancellationToken = default,
        WorkflowRunRecord? recorded = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        var config = context.Config;

        if (named is not null && !(config.Workflows ?? []).Contains(named, StringComparer.Ordinal))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                DeclaredName.NotDeclared(named, "workflows", config.Workflows ?? [])
                    + $" A workflow is defined by '{WorkflowName.Expected(named)}'.");
        }

        var workflows = new List<WorkflowCheck>();
        var remote = new System.Runtime.CompilerServices.StrongBox<bool>();

        try
        {
            foreach (var name in named is null ? config.Workflows ?? [] : [named])
            {
                workflows.Add(await CheckKeptAsync(context, name, recorded, remote, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (Exception failed) when (remote.Value && _cache?.DirectoryIfNamed is { } kept && !KnownCauses.Stopped(failed) && !KnownCauses.Meaning(failed).Defect)
        {
            // Once the check went to resolve a remote use, every end of it names the workflow cache, as its report does: one
            // place for every stop - a fetch that could not run, a file the disk would not give read after it, in this
            // workflow or another - each in its own code, the place it carries carried on. A defect and a stop pass as they came.
            throw KnownCauses.InOtherWords(failed, said => $"{said.TrimEnd('.')}; {CacheSaid(kept)}");
        }

        return new WorkflowValidationReport(context.Layout.RepositoryRoot, workflows, _cache?.DirectoryIfNamed);
    }

    /// <summary>
    /// Resolves one remote use through the fetcher, keeping what it resolved in <paramref name="resolved"/> for the check
    /// to read the workflow's files from: a refusal of the source goes to the resolver as it was raised, to be said as the
    /// use's problem, and a fetch that could not run (<see cref="WorkflowResolution.CouldNotRun"/>) stops the check with
    /// its own code, a place it met with the place's refusal, carried on - said, as every end of a check that went to
    /// resolve a remote use is, naming the workflow cache's directory, where what the check had fetched before it is kept
    /// (<see cref="CheckAsync(string, string?, CancellationToken, WorkflowRunRecord?)"/>).
    /// </summary>
    private async Task<WorkflowRemoteResolution> ResolveRemoteAsync(
        WorkflowRemoteFetcher remotes,
        HarnessContext context,
        string source,
        Func<string, WorkflowRecordedUse?>? recordedUse,
        List<WorkflowRemoteResolution> resolved,
        CancellationToken cancellationToken)
    {
        var resolution = await remotes.ResolveAsync(
            WorkflowRemote.Source(source) ?? throw new HarnessException(HarnessExit.UsageError, $"'{source}' is no remote workflow source"),
            context.Config.WorkflowSources,
            Environment.GetEnvironmentVariable,
            recordedUse?.Invoke(source),
            cancellationToken).ConfigureAwait(false);

        resolved.Add(resolution);

        return resolution;
    }

    /// <summary>What a check that resolved a remote use says of the workflow cache, on whatever exit it ends.</summary>
    /// <param name="directory">The cache's directory.</param>
    internal static string CacheSaid(string directory) => $"remote workflows are read from and fetched into the workflow cache '{directory}'";

    /// <summary>
    /// Checks the declared workflow <paramref name="name"/>, marking <paramref name="remote"/> once it goes to resolve a
    /// remote use, so that every end of the whole check after it names the workflow cache.
    /// </summary>
    private async Task<WorkflowCheck> CheckAsync(
        HarnessContext context,
        string name,
        WorkflowRunRecord? recorded,
        System.Runtime.CompilerServices.StrongBox<bool> remote,
        CancellationToken cancellationToken)
    {
        var file = context.Layout.WorkflowFile(name);

        if (!IsThere(file, out var unlooked))
        {
            // A definition the disk would not let be looked at is no problem of the definition's: raised, in its own code.
            return new WorkflowCheck(name, [unlooked is null
                ? $"{Shown(name)} is not there; a workflow is defined by that file, written by 'dssharness init' where it is one this tool ships ({ReportText.Listed(WorkflowTemplates.ShippedWorkflows, "or")})"
                : KnownCauses.UnwalkedProblem(unlooked, why => $"{Shown(name)} could not be looked at: {why.TrimEnd('.')}")]);
        }

        // Where the workflow's directory and its definition lead, every link along them followed, before a word of it is
        // read: the files a definition names are held to that directory, so it must itself be the repository's own.
        if (Contained(context.Layout, name, $"{name}/{name}{HarnessLayout.WorkflowFileExtension}", Shown(name), out var directory, out _) is { } outside)
        {
            return new WorkflowCheck(name, [outside]);
        }

        // The parser's refusal already names the file and every problem it found in it.
        var refusal = TryParse(name, file, out var definition);

        if (refusal is not null)
        {
            return new WorkflowCheck(name, [refusal]);
        }

        if (!string.Equals(definition!.Name, name, StringComparison.Ordinal))
        {
            return new WorkflowCheck(name, [$"{Shown(name)} names itself '{definition.Name}'; a workflow's name is its directory's and its file's, said again in the file so a copied directory cannot pass as the workflow it was copied from"]);
        }

        // Every use is resolved before the definition is checked: the called workflows are read, parsed and placed, so
        // that the definition under the check is the one a run runs - and what a resume is refused by is what was read.
        // A local one is held to the workflows directory as the run's own is; a remote one is fetched into the workflow
        // cache, or - where the check goes on with a run that began at one - read at the commit this run's own record
        // holds, from the run's own copy first; and a use inside a remote one is read from the same directory as the
        // resolution read it. Every
        // file of a remote workflow is read from what its resolution read and hashed, never from the cache again, which
        // a pruning may change meanwhile.
        var recordedUse = RecordedUses(recorded);
        var fetched = new List<WorkflowRemoteResolution>();
        var asked = false;
        var (withUses, useProblems, remoteResolutions) = await WorkflowResolver.ResolveAsync(
            definition!,
            name,
            new WorkflowResolution(
                relative => ReadWorkflowFile(context.Layout, relative),
                _remotes is not { } remotes
                    ? null
                    : source =>
                    {
                        asked = remote.Value = true;
                        return ResolveRemoteAsync(remotes, context, source, recordedUse, fetched, cancellationToken);
                    },
                (owner, path) => ReadFetched(fetched, owner, path),
                _platform.PathComparison)).ConfigureAwait(false);

        if (useProblems.Count > 0)
        {
            return new WorkflowCheck(name, [.. useProblems.Select(problem => $"{Shown(name)}: {problem}")]) { ResolvedRemote = asked };
        }

        definition = withUses;

        // The configuration's providers, resolved once: the same resolution checks the definition and says each
        // agent's models and levels where it holds.
        var resolved = DssHarness.Core.Agents.AgentProviders.Resolve(context.Config);

        var problems = new List<string>(WorkflowValidator.Validate(
            definition,
            context.Config.Commit.Template is not null,
            (named, owner) => TextOf(named, owner, name, directory, context, fetched),
            resolved.Providers,
            _extractors.Judged,
            Web.Search.WebSearchSources.Of(context.Config, Web.Search.WebSearchKinds.OfThisBuild),
            new AgentSkills(_fileSystem, _platform, context.Layout.RepositoryRoot),
            new ConfiguredRunnerFacts(context.Config)));
        problems.AddRange(Files(definition, directory, name, context, context.Config, fetched));
        problems.AddRange(FlowShards.Problems(definition, context.Config, context.Layout.RepositoryRoot, _fileSystem));

        // The key slot's own problems - a name declared twice, a line that defines nothing - are the configuration's,
        // said where the definition is checked; which names it holds is no problem at all, so a machine that only
        // checks a configuration needs no key, and the steps that would read one it lacks are said under the line that
        // says the definition holds.
        var slot = _keys.Present(context.Layout, resolved.Providers?.Appointed());
        problems.AddRange(slot.Problems);

        if (problems.Count > 0)
        {
            return new WorkflowCheck(name, [.. problems.Select(problem => $"{Shown(name)}: {problem}")]) { ResolvedRemote = asked, Looked = definition, KeysHold = !slot.Problems.Any() };
        }

        // The recovery is counted apart: its steps run only where something failed. Under the one line that says the
        // definition holds, what each use resolved to, each step whose shards its processes hold back, and each agent's
        // models and the level each runs at, resolved the same check resolved them - a
        // step's keys over its agent definition's - the prices of the models a step may run on, and the keys a step's
        // model would read that no file of the slot declares, with the steps that would read them.
        var steps = Count(definition.Steps);
        var recovering = definition.Recover is { } recover ? Count(recover.Steps) : 0;
        var reasons = Count([.. definition.Steps, .. definition.Recover?.Steps ?? []], "reason");
        var recovery = definition.Recover is null ? string.Empty : $", {recovering} recovering";
        IReadOnlyList<string> agents = resolved.Providers is { } providers
            ? [
                .. WorkflowValidator.ModelLevels(definition, providers, (named, owner) => TextOf(named, owner, name, directory, context, fetched)),
                .. Prices(definition, providers, (named, owner) => TextOf(named, owner, name, directory, context, fetched)),
                .. MissingKeys(definition, providers, slot),
            ]
            : [];
        return new WorkflowCheck(
            name,
            [
                $"ok {Shown(name)} ({steps} step{(steps == 1 ? string.Empty : "s")}{recovery}, {reasons} reasoning)",
                .. ResolutionsOf(definition, remoteResolutions),
                .. ShardsHeldBack(definition),
                .. agents,
            ])
        {
            Definition = definition,
            Looked = definition,
            Directory = directory,
            Remotes = remoteResolutions,
            ResolvedRemote = asked,
            Needs = resolved.Providers is { } reached
                ? WorkflowValidator.AgentNeeds(definition, reached, slot, (named, owner) => TextOf(named, owner, name, directory, context, fetched))
                : [],
        };
    }

    /// <summary>
    /// What a run's own record holds for each remote source a use names, where the check goes on with a run that began at
    /// one: the commit the source resolves to again, however its ref has moved, and the run's own copy it is read from
    /// first, so a resume is refused by nothing it cannot help. Null where no run's own record stands behind the check.
    /// </summary>
    /// <param name="recorded">What the run began with.</param>
    private static Func<string, WorkflowRecordedUse?>? RecordedUses(WorkflowRunRecord? recorded)
    {
        if (recorded is null)
        {
            return null;
        }

        // Only a use that names a remote source records the commit it resolved to: a relative use inside a remote
        // workflow is read from that one's entry, at that one's commit.
        var commits = FlowScope.Declared(recorded.Definition)
            .Select(entry => entry.Step.Use)
            .OfType<FlowUse>()
            .Where(use => WorkflowRemote.Is(use.Name) && WorkflowRemote.Source(use.Source) is not null)
            .GroupBy(use => use.Source, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new WorkflowRecordedUse(group.First().Fingerprint, recorded.Kept), StringComparer.Ordinal);

        return commits.Count == 0 ? null : source => commits.GetValueOrDefault(source);
    }

    /// <summary>
    /// One line for each workflow a step of <paramref name="definition"/> uses, in the order the tree declares them:
    /// what it uses, the called workflow's name - a remote one's repository, directory and resolved commit - and its
    /// fingerprint, beside what the called workflow declares that no step applies, so that nothing is applied in
    /// silence and nothing left out in silence either - a use that governs itself saying the keys it applies and,
    /// apart, the ones it carries that nothing applies yet - and beside how a remote one was resolved where that is
    /// worth a word: a moving ref, allowed by the pin, and a resolution the cache stood in for, the network not being
    /// there. The workflow cache a remote one was read from or fetched into is named once, on the line the check ends on
    /// (<see cref="WorkflowValidationReports.Render"/>), whatever it ends with.
    /// </summary>
    private static IReadOnlyList<string> ResolutionsOf(WorkflowDefinition definition, IReadOnlyList<WorkflowRemoteResolution> remotes)
    {
        var lines = new List<string>();

        foreach (var declared in FlowScope.Declared(definition))
        {
            if (declared.Step.Use is not { } use)
            {
                continue;
            }

            var resolution = remotes.FirstOrDefault(resolved => WorkflowRemote.Name(resolved.Source, resolved.Commit) == use.Name);
            // The commit and the fingerprint whole: the line is what --json carries of the resolution, and a cut id names
            // no commit a reader can check out or compare.
            var said = WorkflowRemote.PartsOf(use.Name) is { } parts
                ? $"{parts.Host}/{parts.Owner}/{parts.Repo}/{parts.Directory} at commit {parts.Commit}"
                : use.Name;
            var applied = use.Own?.Declared.Where(key => !use.NotApplied.Contains(key, StringComparer.Ordinal)).ToList();

            lines.Add(
                $"'{declared.Path}' uses {use.Source} -> {said} ({use.Inputs.Count} input{(use.Inputs.Count == 1 ? string.Empty : "s")}, fingerprint {use.Fingerprint})"
                + (applied is null
                    ? string.Empty
                    : applied.Count == 0
                        ? "; useParentLimits: false, and it applies no key of its own, so the calling run's settings hold"
                        : $"; useParentLimits: false, governed by its own {string.Join(", ", applied)}")
                + (use.NotApplied.Count == 0 ? string.Empty : $"; applies none of the {string.Join(", ", use.NotApplied)} it declares")
                + (resolution?.Moving == true ? "; the ref is a branch, which moves - pin it by its commit where what a run ran must be what it said" : string.Empty)
                + (resolution?.FromLastResolved == true ? "; resolved from the workflow cache's last resolution, the network not being there" : string.Empty));
        }

        return lines;
    }

    /// <summary>
    /// One line for each test step of <paramref name="definition"/> that asks for more shards than the parallel processes
    /// it counts against (<see cref="FlowUse.ParallelProcessesOf"/>): so many run beside each other and no more, which
    /// holds and is easily not what was meant.
    /// </summary>
    private static IEnumerable<string> ShardsHeldBack(WorkflowDefinition definition)
        => FlowScope.Declared(definition)
            .Where(declared => declared.Step is { Type: "test", Shards: not null })
            .Select(declared => (declared.Path, Shards: declared.Step.Shards!.Value, Processes: FlowUse.ParallelProcessesOf(definition, declared)))
            .Where(step => step.Shards > step.Processes)
            .Select(step => $"'{step.Path}' asks for {step.Shards} shards, and maxParallelProcesses lets it run no more than {step.Processes} of them at once");

    /// <summary>
    /// One line for each provider whose models a step of the definition may run on: whether each of those models has a
    /// price, and when the provider's numbers were read - by the one line the listing says it in.
    /// </summary>
    private static IEnumerable<string> Prices(WorkflowDefinition definition, DssHarness.Core.Agents.AgentProviders providers, Func<string, string?, string?>? files)
    {
        var models = WorkflowValidator.ModelsRunOn(definition, providers, files);

        foreach (var provider in providers.Providers)
        {
            var runOn = provider.Models.Where(model => models.Any(entry => ReferenceEquals(entry.Model, model))).ToList();

            if (runOn.Count > 0)
            {
                yield return DssHarness.Core.Agents.AgentProviderReports.PriceLine(
                    provider.Name,
                    provider.Currency,
                    provider.ReadOn,
                    [.. runOn.Select(model => (model.Code, DssHarness.Core.Agents.AgentProviders.Priced(model)))],
                    everyModel: runOn.Count == provider.Models.Count);
            }
        }
    }

    /// <summary>
    /// One line for each provider with a key the slot lacks that a step of the definition would read: every such name,
    /// said by the one builder of the missing-key sentence with the steps that would read it, and one for each the slot holds
    /// that cannot be used, with why (<see cref="DssHarness.Core.Secrets.AgentSlotPresent.Unusable"/>) - a report under the line
    /// that says the definition holds, never a problem of it.
    /// </summary>
    private static IEnumerable<string> MissingKeys(
        WorkflowDefinition definition,
        DssHarness.Core.Agents.AgentProviders providers,
        DssHarness.Core.Secrets.AgentSlotPresent slot)
    {
        var appointed = providers.Appointed();

        foreach (var need in WorkflowValidator.MissingKeys(definition, providers, slot))
        {
            IReadOnlyList<string> missing = [.. need.Missing.Where(name => !slot.Holds(name))];

            if (missing.Count > 0)
            {
                yield return DssHarness.Core.Secrets.AgentKeyStore.Missing(
                    slot,
                    appointed,
                    missing,
                    appointed.First(key => string.Equals(key.Name, missing[0], StringComparison.Ordinal)),
                    need.ReadBy);
            }

            foreach (var name in need.Missing.Where(slot.Holds))
            {
                yield return $"'{name}' cannot be used: {slot.Unusable[name]}. The steps that would read it: {string.Join(", ", need.ReadBy)}";
            }
        }
    }

    /// <summary>
    /// Why a workflow is not the repository's own, or <see langword="null"/> where it is: its directory strictly inside
    /// the workflows directory, and its definition strictly inside its directory, each once every link along it is
    /// followed - so that what a reviewer reads there is what the workflow runs, as an action's file is held to the
    /// actions directory (<see cref="Runners.ActionPath.Resolve"/>). The one rule the run's own workflow and every
    /// workflow a use of the repository's names are held to.
    /// </summary>
    /// <param name="layout">The tree's layout.</param>
    /// <param name="relativeDirectory">The workflow's directory under the workflows directory, forward slashes - its name.</param>
    /// <param name="relativeFile">The workflow's file under the workflows directory, forward slashes.</param>
    /// <param name="shown">The workflow's file, as a problem names it.</param>
    /// <param name="directory">The workflow's directory with every link along it followed, which the files it names are held to.</param>
    /// <param name="file">The workflow's file with every link along it followed.</param>
    private string? Contained(HarnessLayout layout, string relativeDirectory, string relativeFile, string shown, out string directory, out string file)
    {
        string workflows;

        try
        {
            // The workflows directory is resolved the same way as the rest, so a repository reached through a link of its
            // own compares against the same real path, as the actions directory is.
            workflows = Path.TrimEndingDirectorySeparator(_fileSystem.ResolveLinks(Path.GetFullPath(layout.WorkflowsDirectory)));
            directory = _named.Directory(layout, relativeDirectory);
            file = _fileSystem.ResolveLinks(Path.GetFullPath(Path.Combine([layout.WorkflowsDirectory, .. relativeFile.Split('/')])));
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception) || exception is ArgumentException)
        {
            // Links that lead round to themselves, or a path this platform cannot express: nothing can say which file the
            // workflow is, and that is its problem; any other failure of the walk is a file failure the harness met, raised
            // in its own code. An untold place - a link that could not be read or followed among them - never comes here:
            // FileFailure lets it through, raised naming the place.
            directory = string.Empty;
            file = string.Empty;
            return KnownCauses.UnwalkedProblem(exception, why => $"{shown} could not be resolved inside '{layout.WorkflowsDirectory}': {why}");
        }

        if (!PathContainment.IsStrictlyInside(workflows, directory, _platform.PathComparison))
        {
            return $"{shown}: its directory leads to '{directory}', which is outside '{workflows}'; a workflow's directory is the repository's own, so that what a reviewer reads there is what the workflow runs";
        }

        return PathContainment.IsStrictlyInside(directory, file, _platform.PathComparison)
            ? null
            : $"{shown} leads to '{file}', which is outside '{directory}'; a workflow's definition is a file of its own directory, so that what a reviewer reads there is what the workflow runs";
    }

    /// <summary>
    /// Reads and parses the definition at <paramref name="file"/>, answering why it does not parse instead of throwing: the
    /// parser's refusal, which names the file and every problem in it - one workflow that does not read is that
    /// workflow's problem, never the end of every other's check. A definition the disk would not give is no problem of the
    /// definition's: raised, in the code of a file failure the harness met.
    /// </summary>
    /// <exception cref="HarnessException">The file could not be read (<see cref="HarnessExit.FileFailed"/>), naming it.</exception>
    private string? TryParse(string name, string file, out WorkflowDefinition? definition)
    {
        definition = null;
        string text;

        try
        {
            text = TextAt(file, defines: true);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            throw KnownCauses.UnplacedInOtherWords(exception, why => $"{Shown(name)} could not be read: {why}");
        }

        try
        {
            definition = WorkflowFileParser.Parse(file, text);
            return null;
        }
        catch (HarnessException exception) when (KnownCauses.Answerable(exception))
        {
            return exception.Message;
        }
    }

    /// <summary>
    /// What only the repository can answer: that the files the definition names are in the
    /// workflow's own directory - a used workflow's in the used one's - that the legs and runners
    /// it names are declared, that a runner that writes the tree works in an agent's worktree,
    /// that its commit steps fill the configuration's commit template, and that the agents it
    /// makes are named within <c>worktrees.maxNameLength</c>.
    /// </summary>
    private IReadOnlyList<string> Files(WorkflowDefinition definition, string directory, string name, HarnessContext context, HarnessConfig config, IReadOnlyList<WorkflowRemoteResolution> fetched)
    {
        var problems = new List<string>();

        foreach (var named in WorkflowFiles.OfDefinition(definition))
        {
            problems.AddRange(Check(named, directory, name));
        }

        // The recovery's steps name files as the flow's do, and are checked the same way, under its own path.
        foreach (var placed in WorkflowFiles.Steps(definition))
        {
            var step = placed.Step;

            // The step's path is made only where a problem says it: it is as long as the step is deep.
            var where = new Said(() => $"step '{placed.Path}'");
            var ownerDirectory = step.WorkflowOf is { } owner && !WorkflowRemote.Is(owner) ? DirectoryOf(context.Layout, owner) : directory;
            var ownerName = step.WorkflowOf ?? name;

            foreach (var named in WorkflowFiles.OfStep(step, where))
            {
                problems.AddRange(step.WorkflowOf is { } ownerOf && WorkflowRemote.Is(ownerOf)
                    ? Remote(named, ownerOf, fetched)
                    : Check(named, ownerDirectory, ownerName));
            }

            if (step.Runner is not null && !config.PredefinedRunners.ContainsKey(step.Runner))
            {
                problems.Add($"{where} runs '{step.Runner}': " + DeclaredName.NotDeclared(step.Runner, "predefinedRunners", config.PredefinedRunners.Keys));
            }

            problems.AddRange(WritesTheMainTree(step, where, config));
            problems.AddRange(CommitVariables(step, where, config.Commit));

            // A leg set is named where a leg is, as --legs takes one.
            foreach (var leg in step.Legs.Where(leg => !config.Legs.ContainsKey(leg) && !config.LegSets.ContainsKey(leg)))
            {
                problems.Add(
                    $"{where} names '{leg}', which is neither a leg nor a leg set: "
                        + DeclaredName.NotDeclared(leg, "legs or legSets", [.. config.Legs.Keys, .. config.LegSets.Keys]));
            }

            // The files a use names in the used workflow's directory - a file it fills an input with, by its with or
            // the input's default, each text of the used workflow, and the advisor's and reporter's files of one that
            // governs itself - are files of that directory, as every file a step of it names is: read there, under the
            // used workflow's own name, the repository's own directory for a local workflow, the cache entry for a
            // remote one.
            if (step.Use is { } use)
            {
                foreach (var named in WorkflowFiles.OfUse(step, where))
                {
                    problems.AddRange(WorkflowRemote.Is(use.Name)
                        ? Remote(named, use.Name, fetched)
                        : Check(named, DirectoryOf(context.Layout, use.Name), use.Name));
                }
            }
        }

        Add(problems, GeneratedAgentNames(definition, config.Worktrees));
        return problems;
    }

    /// <summary>
    /// The problems with one file a remote workflow names: spelt as a path inside the workflow's own directory, as a
    /// local workflow's files are; there in the directory its resolution read and hashed, under the workflow's own
    /// directory in its repository; and, where it is a schema, one the engine reads (<see cref="WorkflowFiles.SchemaProblems"/>)
    /// - the one rule a local workflow's schema is held to (<see cref="Schema"/>), so no run starts over a remote reason
    /// step whose answer could be held to nothing.
    /// </summary>
    /// <param name="named">The file, as the definition names it.</param>
    /// <param name="owner">The remote workflow's name, as the run resolved it.</param>
    /// <param name="fetched">The remote workflows the check resolved.</param>
    private static IReadOnlyList<string> Remote(WorkflowFiles.Named named, string owner, IReadOnlyList<WorkflowRemoteResolution> fetched)
    {
        if (PlatformPaths.IsRootedOnAnyPlatform(named.File) || named.File.Split('/', '\\').Any(segment => segment is ".." or "." or ""))
        {
            return [$"'{named.File}', {named.What}, does not name a file inside the workflow's own directory; every file a workflow names is relative to it, without '.', '..' or an empty part"];
        }

        if (WorkflowRemoteResolution.Holding(fetched, owner) is not { } holding || WorkflowRemote.PartsOf(owner) is not { } parts)
        {
            return [$"'{named.File}', {named.What}, is of the workflow '{owner}', which no remote workflow the check resolved holds"];
        }

        string? text;

        try
        {
            text = holding.Text($"{parts.Directory}/{PathPatterns.Slashed(named.File)}");
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return [refused.Message];
        }

        if (text is null)
        {
            return [$"'{named.File}', {named.What}, is not in the workflow '{owner}': the commit it was fetched at holds no such file in its directory"];
        }

        // The schema files beside it in the remote workflow's directory, read from what the resolution fetched and
        // hashed, as its own text is: the definitions its references share with them are taken in as a local schema's are.
        return named.IsSchema
            ? WorkflowFiles.SchemaProblems(
                named,
                text,
                beside => WorkflowFiles.RootOf(FetchedText(fetched, owner, $"{parts.Directory}/{PathPatterns.Slashed(WorkflowFiles.Beside(named.File, beside))}")))
            : [];
    }

    /// <summary>The text of a file of a remote workflow's directory, or null where the commit holds none or it is refused - a neighbour that answers nothing.</summary>
    private static string? FetchedText(IReadOnlyList<WorkflowRemoteResolution> fetched, string owner, string path)
    {
        try
        {
            return ReadFetched(fetched, owner, path);
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            return null;
        }
    }

    /// <summary>
    /// The directory of a workflow a step uses, under the repository's workflows root and every link along it followed
    /// - the called workflow's files are read there, as the run's own are in its; as spelt where the links along it lead
    /// round to themselves, for each file it names to say its problem under it, but never where it leads past a place the
    /// walk could not see past - a link that could not be read or followed among them - which is raised, naming the place,
    /// nor where the disk would not give the walk, which is raised in the code of a file failure the harness met.
    /// </summary>
    /// <exception cref="HarnessException">The disk would not give the walk (<see cref="HarnessExit.FileFailed"/>).</exception>
    private string DirectoryOf(HarnessLayout layout, string owner)
    {
        try
        {
            return _named.Directory(layout, owner);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            // Raised by its one owner where the walk met anything but links that lead nowhere; those are said of each file.
            _ = KnownCauses.UnwalkedProblem(exception, why => $"The directory of the workflow '{owner}' could not be resolved: {why}");

            return Path.Combine([layout.WorkflowsDirectory, .. owner.Split('/')]);
        }
    }

    /// <summary>
    /// Reads a workflow file a local use names by its path under the repository's workflows root, forward slashes -
    /// the one reader the resolution of a use reads by, holding the called workflow to the rule the run's own is held
    /// to (<see cref="Contained"/>) before a word of it is read: null where it was looked for and is not there.
    /// </summary>
    /// <exception cref="HarnessException">
    /// Its directory or its file leads out of the workflows directory once links are followed, or the links along it lead
    /// nowhere (<see cref="HarnessExit.ConfigInvalid"/>), saying why; or it could not be looked at or read, a file failure
    /// the harness met (<see cref="HarnessExit.FileFailed"/>), saying why - never taken for a file that is not there.
    /// </exception>
    private string? ReadWorkflowFile(HarnessLayout layout, string relative)
    {
        var shown = $"{HarnessLayout.WorkflowsDirectoryRelative}/{relative}";

        if (Contained(layout, relative[..relative.LastIndexOf('/')], relative, shown, out _, out var file) is { } outside)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, outside);
        }

        if (!IsThere(file, out var unlooked))
        {
            return unlooked is null ? null : throw KnownCauses.Unwalked(unlooked, HarnessExit.ConfigInvalid, why => $"{shown} could not be looked at: {why.TrimEnd('.')}");
        }

        try
        {
            return TextAt(file, defines: true);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            throw KnownCauses.UnplacedInOtherWords(exception, why => $"{shown} could not be read: {why}");
        }
    }

    /// <summary>
    /// Reads a file of a remote workflow's directory by its path in the remote repository, from what the resolution of
    /// the remote workflow it was fetched as read and hashed - never from the cache again, which a pruning may have changed
    /// since: null where the directory holds no such file.
    /// </summary>
    /// <exception cref="HarnessException">
    /// No resolution the check made holds the workflow, or the file is not UTF-8 text (<see cref="HarnessExit.ConfigInvalid"/>)
    /// - said as the use's problem, never as a file the commit does not hold.
    /// </exception>
    private static string? ReadFetched(IReadOnlyList<WorkflowRemoteResolution> fetched, string owner, string path)
        => WorkflowRemoteResolution.Holding(fetched, owner) is { } holding
            ? holding.Text(path)
            : throw new HarnessException(HarnessExit.ConfigInvalid, $"no remote workflow the check resolved holds '{owner}', whose use was read from one");

    /// <summary>
    /// V24: a run step whose runner writes the tree (<c>writesTree</c>) - the step's own, or one its run checks name,
    /// which runs within the step's legs - works in an agent's worktree, named with <c>in</c>, and never on the main
    /// tree: the run reads its definition there and folds into it, so what such a step wrote under the other steps would
    /// change what they read. A runner nobody declared is refused beside this, by name.
    /// </summary>
    private static IEnumerable<string> WritesTheMainTree(WorkflowStep step, Said where, HarnessConfig config)
    {
        if (step.Runner is null || step.In is not null)
        {
            yield break;
        }

        const string OnTheMainTree = "on the main tree: the run reads its definition there and folds into it, so a runner "
            + "that writes works in an agent's worktree. Name the create-agent step with 'in'";

        foreach (var (writer, isCheck) in config.WritingRunners(step.Runner))
        {
            yield return isCheck
                ? $"{where} runs '{step.Runner}', whose run check '{writer}' writes the tree (writesTree), {OnTheMainTree}"
                : $"{where} runs '{step.Runner}', which writes the tree (writesTree), {OnTheMainTree}";
        }
    }

    /// <summary>
    /// V30, where config.json declares a <c>commit.template</c>: a commit step gives a value for every variable the
    /// template requires, and none for a variable <c>commit.variables</c> does not declare, which nothing would fill in.
    /// A name is matched as the configuration matches the template's placeholders, whatever its case. Where no template
    /// is declared the validator holds the step to its message and no variables, from what the configuration says.
    /// </summary>
    private static IEnumerable<string> CommitVariables(WorkflowStep step, Said where, CommitConfig commit)
    {
        if (step.Type != "commit" || commit.Template is null)
        {
            yield break;
        }

        foreach (var (name, variable) in commit.Variables.Where(variable => variable.Value.Required))
        {
            if (DeclaredName.In(step.Variables.Keys, name) is null)
            {
                yield return $"{where} is a commit step and {CommitTemplate.NoValue(name, variable)}";
            }
        }

        foreach (var given in step.Variables.Keys.Where(given => DeclaredName.In(commit.Variables.Keys, given) is null))
        {
            yield return $"{where} is a commit step and gives a value for '{given}', which commit.variables does not declare: the template is filled with the variables it declares, and this one would be read by nothing";
        }
    }

    /// <summary>
    /// V27: the names a run gives the agents it makes fit <c>worktrees.maxNameLength</c>, as every agent's name must when
    /// it is made - the letter and a number that grows to the most step instances of the steps that name one, one agent
    /// named by each at the most: what the caps that govern those steps allow together
    /// (<see cref="FlowInstanceCaps.MostAgents"/>), and one more, for a run whose own name is one of those passes over it. A workflow none of whose steps makes an agent names none.
    /// </summary>
    private static string? GeneratedAgentNames(WorkflowDefinition definition, WorktreeSettings worktrees)
    {
        if (new FlowInstanceCaps(definition).MostAgents() is not (> 0 and var most))
        {
            return null;
        }

        var longest = OrchestrationRules.LongestGeneratedAgentName(most);
        var digits = longest - OrchestrationRules.GeneratedAgentPrefix.Length;

        return longest > worktrees.MaxNameLength
            ? $"the workflow creates agents, whose generated names ('{OrchestrationRules.GeneratedAgentPrefix}' and up to {digits} digit{(digits == 1 ? string.Empty : "s")}) "
                + $"are {longest} characters, and worktrees.maxNameLength is {worktrees.MaxNameLength}"
            : null;
    }

    private static void Add(List<string> problems, string? problem)
    {
        if (problem is not null)
        {
            problems.Add(problem);
        }
    }

    /// <summary>The problems of one file the definition names: a schema read as a JSON object, any other found.</summary>
    private IReadOnlyList<string> Check(WorkflowFiles.Named named, string directory, string name)
    {
        if (named.IsSchema)
        {
            return Schema(named, directory, name);
        }

        var problems = new List<string>();
        Add(problems, _named.Problem(named.File, directory, name, named.What, out _));
        return problems;
    }

    /// <summary>
    /// The text of a file the definition names, for the validator to type a schema's paths and check a prompt's
    /// placeholders by, read where the workflow that names it keeps its files: the repository's own directory for a
    /// local workflow, the cache entry a remote one's resolution fetched for a remote one. <see langword="null"/> where
    /// it is not a file of the workflow's own place there to read - or a changed cache file refused to give it, which
    /// the check of its files says - so the problem is said once, where the file is checked.
    /// </summary>
    private string? TextOf(string named, string? owner, string name, string directory, HarnessContext context, IReadOnlyList<WorkflowRemoteResolution> fetched)
    {
        if (owner is null || !WorkflowRemote.Is(owner))
        {
            return Text(named, owner is null ? directory : DirectoryOf(context.Layout, owner), name);
        }

        if (WorkflowRemoteResolution.Holding(fetched, owner) is not { } holding || WorkflowRemote.PartsOf(owner) is not { } parts)
        {
            return null;
        }

        try
        {
            return holding.Text($"{parts.Directory}/{named}");
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            return null;
        }
    }

    /// <summary>
    /// The text of a file the definition names, for the validator to type a schema's paths and check a prompt's
    /// placeholders by; <see langword="null"/> where it is not a file of the workflow's own directory there to read,
    /// which <see cref="Check(WorkflowFiles.Named, string, string)"/> says.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The disk would not give its walk, its look or its read: in the code of a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>), naming the file - never passed over for the run to meet later.
    /// </exception>
    private string? Text(string named, string directory, string name)
    {
        var what = $"a file the workflow '{name}' names";

        if (_named.Problem(named, directory, name, Said.Of(what), out var path) is not null)
        {
            return null;
        }

        try
        {
            return TextAt(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            throw KnownCauses.UnplacedInOtherWords(exception, why => $"'{named}', {what}, could not be read: {why}");
        }
    }

    /// <summary>
    /// That a schema file is there, can be read, and is a schema the engine reads (<see cref="WorkflowFiles.SchemaProblems"/>):
    /// the check a step's schema is held to again before its client is taken, made here so that no run starts over a
    /// schema no answer could be held to. The schema files beside it are read with it, for the definitions its
    /// references share with them to be taken in (<see cref="Schemas.JsonSchemaSubset.Shared"/>).
    /// </summary>
    private IReadOnlyList<string> Schema(WorkflowFiles.Named named, string directory, string name)
    {
        if (_named.Problem(named.File, directory, name, named.What, out var path) is { } problem)
        {
            return [problem];
        }

        string text;

        try
        {
            text = TextAt(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            // A schema the disk would not give is no problem of the definition's: raised, in its own code.
            throw KnownCauses.UnplacedInOtherWords(exception, why => $"'{named.File}', {named.What}, could not be read: {why}");
        }

        return WorkflowFiles.SchemaProblems(named, text, beside => NeighbourRoot(named, beside, directory, name));
    }

    /// <summary>
    /// The root of the schema file a shared reference of <paramref name="named"/> names, read beside it in the
    /// workflow's own directory under the same rule as the schema itself; <see langword="null"/> where none is there
    /// to read - which the sharing of a definition takes for a file that answers nothing.
    /// </summary>
    /// <param name="named">The schema holding the reference.</param>
    /// <param name="beside">The file the reference names, as it writes it.</param>
    /// <param name="directory">The workflow's directory, as the schema's own check reads it in.</param>
    /// <param name="name">The workflow.</param>
    private JsonObject? NeighbourRoot(WorkflowFiles.Named named, string beside, string directory, string name)
        => WorkflowFiles.RootOf(Text(WorkflowFiles.Beside(named.File, beside), directory, name));

    private static string Shown(string name)
        => $"{HarnessLayout.WorkflowsDirectoryRelative}/{name}/{name}{HarnessLayout.WorkflowFileExtension}";

    /// <summary>
    /// How many of <paramref name="steps"/> and of every group's among them are of <paramref name="type"/> - every one
    /// where it is none: on a stack of the lists still to count, so no nesting is recursed through, however deep.
    /// </summary>
    private static int Count(IReadOnlyList<WorkflowStep> steps, string? type = null)
    {
        var count = 0;
        var lists = new Stack<IReadOnlyList<WorkflowStep>>();
        lists.Push(steps);

        while (lists.TryPop(out var list))
        {
            foreach (var step in list)
            {
                count += type is null || step.Type == type ? 1 : 0;

                if (step.Steps.Count > 0)
                {
                    lists.Push(step.Steps);
                }
            }
        }

        return count;
    }
}

/// <summary>Turns a workflow validation report into what validate-workflow prints.</summary>
public static class WorkflowValidationReports
{
    /// <summary>
    /// What validate-workflow says where the configuration declares no workflow: there is nothing
    /// to check, and what declares the one init writes.
    /// </summary>
    public static string NoneDeclared { get; } =
        $"config.json declares no workflow, so there is none to check; \"workflows\": [\"{WorkflowTemplates.ShippedWorkflowName}\"] "
        + $"declares the one '{ToolPackage.Command} init' writes, and init then writes its files. Nothing was run.";

    /// <summary>What validate-workflow reports.</summary>
    /// <param name="report">What was checked.</param>
    /// <param name="json">Whether to write the result as JSON instead of as lines.</param>
    /// <param name="copies">How the files stand of each workflow checked that this tool ships; none where none is.</param>
    /// <remarks>
    /// A workflow that does not hold is configuration that does not, as config.json, an action file
    /// or the mutation registry is - the parser itself refuses a malformed definition as that - so it
    /// is refused <see cref="HarnessExit.ConfigInvalid"/>, the code a run of that workflow would meet.
    /// A configuration that declares none has nothing to fix in a definition and nothing that passed:
    /// the request has no subject, a precondition not met, refused <see cref="HarnessExit.Refused"/>.
    /// Where the check went to resolve a remote use - reading the workflow cache, and fetching into it - the line it ends
    /// on names the cache's directory, whether the workflows hold or not; the document names it on every exit.
    /// </remarks>
    public static CommandOutcome Render(WorkflowValidationReport report, bool json, IReadOnlyList<ShippedTold>? copies = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        IReadOnlyList<string> lines = [.. report.Lines, .. (copies ?? []).Select(of => of.Said).OfType<string>()];
        var data = json ? [Document(report.Cache, report, copies).ToText(ReportJson.Options)] : Array.Empty<string>();

        if (report.Workflows.Count == 0)
        {
            return CommandOutcome.Refused(NoneDeclared) with { Data = data };
        }

        var cached = report.Cache is { } directory && report.Workflows.Any(workflow => workflow.ResolvedRemote)
            ? $"; {WorkflowValidationService.CacheSaid(directory)}"
            : string.Empty;

        if (report.Passed)
        {
            return CommandOutcome.Ok($"{ReportText.Counted(report.Workflows.Count, "workflow")} checked, all valid{cached}") with
            {
                Data = data,
                Quiet = json,
                Details = json ? null : lines,
            };
        }

        var valid = report.Workflows.Count(workflow => workflow.Holds);

        return CommandOutcome.Failed(
            HarnessExit.ConfigInvalid,
            $"{ReportText.Counted(valid, "workflow")} valid, {report.Workflows.Count - valid} with problems{cached}. Nothing was run.") with
        {
            Data = data,
            Details = json ? null : lines,
        };
    }

    /// <summary>
    /// The document validate-workflow answers with where it stops before it has a report - a <c>--directory</c> that is
    /// not there, a configuration that does not load, a workflow nobody declared, a remote use's fetch that could not run:
    /// its own, no workflows and no problems, after the code it exits with and the line it ends on, and the workflow
    /// cache's directory where one can be named.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, Document(WorkflowCache.DefaultDirectoryIfNamed(), report: null, copies: null));

    private static JsonObject Document(string? cache, WorkflowValidationReport? report, IReadOnlyList<ShippedTold>? copies)
        => new()
        {
            ["workflows"] = report is null
                ? null
                : new JsonArray([.. report.Lines.Select(line => (JsonNode)line!)]),
            ["passed"] = report?.Passed,
            ["cache"] = cache,
            ["shipped"] = report is null
                ? null
                : new JsonArray([.. (copies ?? []).Select(of => (JsonNode)new JsonObject { ["workflow"] = of.Workflow, ["older"] = of.Older, ["edited"] = of.Edited, ["writtenBy"] = of.By })]),
        };
}
