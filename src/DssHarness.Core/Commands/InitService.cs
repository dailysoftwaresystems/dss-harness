using System.Runtime.ExceptionServices;
using DssHarness.Core.Anchors;
using DssHarness.Core.Application;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Commands;

/// <summary>What <c>init</c> is asked beyond making the tree whole.</summary>
/// <param name="InstallTools">
/// Whether to install what each declared leg's host is missing as well. Off unless asked for: adopting the harness's files is
/// a change to one tree, and an install is a change to machines.
/// </param>
/// <param name="UpdateWorkflows">What to do with the copies of the shipped workflows this version is ahead of; <see langword="null"/> to leave and name them.</param>
/// <param name="DryRun">Whether <c>--dry-run</c> was given.</param>
/// <param name="RemoveRetired">Whether <c>--remove-retired</c> was given.</param>
public sealed record InitRequest(bool InstallTools = false, ShippedUpdateRequest? UpdateWorkflows = null, bool DryRun = false, bool RemoveRetired = false)
{
    /// <summary>The request the command's options make.</summary>
    /// <param name="installTools"><c>--install-tools</c>.</param>
    /// <param name="updateWorkflows"><c>--update-workflows</c>.</param>
    /// <param name="dryRun"><c>--dry-run</c>.</param>
    /// <param name="removeRetired"><c>--remove-retired</c>.</param>
    public static InitRequest Of(bool installTools, bool updateWorkflows, bool dryRun, bool removeRetired)
        => new(installTools, updateWorkflows ? new ShippedUpdateRequest(dryRun, removeRetired) : null, dryRun, removeRetired);
}

/// <summary>Creates the harness directory, its configuration, its ignore rules, and the anchor registries.</summary>
public sealed class InitService(
    IFileSystem fileSystem,
    IRepositoryLocator repositoryLocator,
    IConfigStore configStore,
    IGitIgnoreManager gitIgnoreManager,
    IProjectDetector projectDetector,
    VerifyGitService verifyGitService,
    IAnchorRegistryLocator anchorRegistryLocator,
    IToolProvisionService toolProvisionService,
    IGitClient gitClient,
    ManagedIgnoreCheck managedIgnoreCheck,
    IHostPlatform platform,
    IPathBudget pathBudget,
    ShippedCopiesUpdate shippedCopies,
    CodeGraphResolvers resolvers,
    IHarnessOutput? output = null,
    TimeProvider? clock = null) : IUseCase
{
    /// <summary>The command's name, as it is typed.</summary>
    public const string CommandName = "init";

    /// <summary>
    /// Builds the ignore rules the harness owns, from the layout constants rather than by repeating
    /// the literals. A renamed directory would otherwise leave the rules pointing at the old path,
    /// and for the directories holding connection data that means committing a private key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One shape for every directory the harness keeps in git while ignoring what is made in it: its
    /// <em>contents</em> are excluded and a placeholder is kept, which is the only way to do both, as git
    /// cannot re-include a file whose parent directory is itself excluded. The five credential slots under
    /// the harness's directory (<see cref="HarnessLayout.SecretSlots"/>) - <c>sshItems</c>, <c>wslDistros</c>,
    /// <c>runner/.env</c>, <c>runner/.secrets</c> and the agent clients' <c>workflows/.env</c> - are small
    /// directories a person fills by hand, and keeping each one in the repository tells that person where
    /// the file goes. Those at the root of the tree (<see cref="HarnessLayout.RootSlots"/>) - the
    /// worktrees root, the directory orchestrators keep what they hold in, the one side-tasks keep their
    /// records in, the one what agents download is kept in, the one for the packages a project needs, and the
    /// two a tree keeps its own copies in - are kept so a clone arrives with each in place, and what is made in
    /// each is made there.
    /// </para>
    /// <para>
    /// The worktrees root was excluded whole, with no placeholder, and the costs of this shape are
    /// accepted with it, as measured in a throwaway repository:
    /// </para>
    /// <code>
    /// query                          /wt/          /wt           /wt/* + !/wt/.gitkeep
    /// check-ignore 'wt/'  absent     IGNORED       IGNORED       IGNORED
    /// check-ignore 'wt'   absent     NOT-IGNORED   IGNORED       NOT-IGNORED
    /// check-ignore 'wt/'  present    IGNORED       IGNORED       IGNORED, and NOT-IGNORED once .gitkeep is committed
    /// check-ignore 'wt'   present    IGNORED       IGNORED       NOT-IGNORED
    /// git status 'wt'     a link     UNTRACKED     IGNORED       UNTRACKED
    /// </code>
    /// <para>
    /// A directory holding a tracked file never reads as ignored itself, under either spelling, so a tool
    /// asking git whether the root is ignored is told it is not, while everything made in it is. Sync does
    /// not ask: it withholds the configured root by name, whatever git answers, and its guard against a
    /// withheld path that stopped being ignored takes the placeholder as the harness's own. And the root
    /// can no longer be a link to another disk: the link would read as an untracked entry, and git could
    /// not keep the placeholder behind it; init names one it finds, and writes nothing through it.
    /// </para>
    /// <para>
    /// The root is taken from the configuration, because a configured root that nothing ignores puts whole
    /// checkouts into <c>git status</c>. So are the legs: each builds in the tree itself, under a name its processor begins,
    /// and what one build makes there was some hundred files <c>git add -A</c> took.
    /// </para>
    /// </remarks>
    /// <param name="worktrees">The worktree settings, whose root is ignored.</param>
    /// <param name="legs">The declared legs, whose build directories are ignored; none where none are given.</param>
    internal static IReadOnlyList<ManagedIgnoreRule> BuildIgnoreRules(WorktreeSettings worktrees, IEnumerable<LegConfig>? legs = null)
    {
        var root = HarnessLayout.DirectoryName;
        var keep = HarnessLayout.GitKeepFileName;
        var any = ManagedIgnoreRule.AnyName;
        var folder = ManagedIgnoreRule.AnyDirectoryName;

        return
        [
            // The files the tool keeps in its directory itself, from the layout's one list of them: the run lock and a host
            // copy's marker - so a run leaves no file git lists, and a file the layout gains there is ignored the day it is
            // added. What this build keeps beside either lies in the sync pieces directory, ignored below by every release's block.
            .. HarnessLayout.StateFileNames.Select(name => new ManagedIgnoreRule($"/{root}/{name}", [$"{root}/{name}"], Ignores: true)),

            // Run logs, which exist to be read after a run and never to be committed. By name, so a
            // link to where they are kept is ignored as surely as the directory: see the remarks above.
            new($"/{HarnessLayout.RunsDirectoryRelative}", [$"{HarnessLayout.RunsDirectoryRelative}/{any}"], Ignores: true),

            // The pieces of a file a sync is bringing in, kept until the whole of it has arrived: only a process ended
            // mid-pull leaves any, and they are never the tree's.
            new($"/{HarnessLayout.SyncPiecesDirectoryRelative}", [$"{HarnessLayout.SyncPiecesDirectoryRelative}/{any}"], Ignores: true),

            // Where worktrees are made and where orchestrators keep what they hold: their contents ignored, and a
            // placeholder kept in each (see the remarks above).
            .. HarnessLayout.RootSlots(worktrees.Root).SelectMany(slot => Slot(slot, keep)),

            // Where each leg builds in the tree itself, and what the tool keeps beside such a directory, by the processors the
            // legs are of: a build's output is remade, never tracked. A leg another machine runs builds in a host's copy, whose
            // .gitignore is this one.
            .. (legs ?? [])
                .Select(leg => leg.Processor)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .SelectMany(VariantKey.IgnoreRulesOf)
                .Select(rule => new ManagedIgnoreRule(rule, [$"{rule[1..^1]}{any}/{any}"], Ignores: true)),

            // The credential slots, from the layout's one list of them: one directory per host, each
            // holding an address, a user and a key; the values actions read, beside the tracked action
            // files; and the agent clients' keys, beside the tracked workflows. Nothing under any may
            // ever be tracked.
            .. HarnessLayout.SecretSlots.SelectMany(slot => Slot(slot, keep)),

            // What an action's steps write, and what they asked to keep. Both sit beside the
            // action's own tracked files, at whatever depth the author grouped it to, so these are
            // matched at any depth rather than rooted. Neither is ever tracked: one is this run's
            // working space and the other is output, and output committed beside the thing that
            // produced it is how a repository comes to hold a measurement nobody can reproduce.
            new(
                HarnessLayout.ActionScratchIgnoreRule(HarnessLayout.ActionBuildDirectoryName),
                [$"{HarnessLayout.RunnerActionsDirectoryRelative}/{folder}/{HarnessLayout.ActionBuildDirectoryName}/{any}"],
                Ignores: true),
            new(
                HarnessLayout.ActionScratchIgnoreRule(HarnessLayout.ActionArtifactsDirectoryName),
                [$"{HarnessLayout.RunnerActionsDirectoryRelative}/{folder}/{HarnessLayout.ActionArtifactsDirectoryName}/{any}"],
                Ignores: true),

            // The temporary each whole write of the tool makes beside the file it writes, wherever in the tree that is - a
            // registry, this very file, what a fold brings -, there for a moment, or left by a process that was killed.
            new(TemporaryBeside.IgnoreRule, [TemporaryBeside.For(any, []), TemporaryBeside.For($"{folder}/{any}", [])], Ignores: true),
        ];

        // A slot's contents ignored, and its placeholder kept. Asked about a file there and a file in a
        // directory there - one per host: a rule re-including those directories leaves the first to
        // the block and puts every key the second stands for back in reach of git add.
        static ManagedIgnoreRule[] Slot(string directory, string keep) =>
        [
            new(
                $"/{directory}/*",
                [$"{directory}/{ManagedIgnoreRule.AnyName}", $"{directory}/{ManagedIgnoreRule.AnyDirectoryName}/{ManagedIgnoreRule.AnyName}"],
                Ignores: true),
            new($"!/{directory}/{keep}", [$"{directory}/{keep}"], Ignores: false),
        ];
    }

    /// <summary>
    /// The files the harness keeps in git, relative to the tree's root with forward separators: its
    /// configuration, each placeholder, an action's own files - each of <paramref name="actionFiles"/>,
    /// and a name in an action's directory for any action's - each workflow's own files, and each anchor
    /// registry git tracks. No rule one of them rests on is told it does nothing.
    /// </summary>
    /// <param name="registries">The anchor registries, as located: one git ignores is kept in no git.</param>
    /// <param name="actionFiles">
    /// The files git keeps under the actions directory now. A rule an action's file rests on can rest on
    /// how it is named - a re-include of the actions directory after a rule ignoring <c>bin/</c> or
    /// <c>*.sh</c>, as an action's helper may be - which no name made up for any action's file shows.
    /// </param>
    /// <param name="worktrees">The worktree settings, whose root holds a placeholder; the defaults where none are given.</param>
    /// <param name="workflowFiles">
    /// The files git keeps under the workflows directory now, for the same reason
    /// <paramref name="actionFiles"/> is given: a workflow's files are the definition a repository
    /// runs, and a hand-written rule that drops one is a workflow that no longer is.
    /// </param>
    /// <param name="skillFiles">
    /// The files git keeps under the skills directory now, for the same reason
    /// <paramref name="actionFiles"/> is given: a skill is text a step's prompt is told, and one a
    /// hand-written rule drops is a workflow whose prompt names what is no longer there.
    /// </param>
    internal static IReadOnlyList<string> KeptInGit(
        IEnumerable<AnchorRegistry> registries,
        IEnumerable<string> actionFiles,
        WorktreeSettings? worktrees = null,
        IEnumerable<string>? workflowFiles = null,
        IEnumerable<string>? skillFiles = null)
    {
        var root = HarnessLayout.DirectoryName;

        return
        [
            $"{root}/{HarnessLayout.ConfigFileName}",
            .. HarnessLayout.PlaceholderDirectories.Select(directory => $"{root}/{PathContainment.Forward(directory)}/{HarnessLayout.GitKeepFileName}"),
            .. HarnessLayout.RootSlots((worktrees ?? new WorktreeSettings()).Root).Select(slot => $"{slot}/{HarnessLayout.GitKeepFileName}"),
            $"{HarnessLayout.RunnerActionsDirectoryRelative}/{ManagedIgnoreRule.AnyDirectoryName}/{ManagedIgnoreRule.AnyName}",
            $"{HarnessLayout.WorkflowsDirectoryRelative}/{ManagedIgnoreRule.AnyDirectoryName}/{ManagedIgnoreRule.AnyName}",
            .. actionFiles,
            .. workflowFiles ?? [],
            .. skillFiles ?? [],
            .. registries.Where(registry => !registry.IsIgnored).Select(registry => PathPatterns.Slashed(registry.RelativePath)),
        ];
    }

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IRepositoryLocator _repositoryLocator = repositoryLocator;
    private readonly IConfigStore _configStore = configStore;
    private readonly IGitIgnoreManager _gitIgnoreManager = gitIgnoreManager;
    private readonly IProjectDetector _projectDetector = projectDetector;
    private readonly VerifyGitService _verifyGitService = verifyGitService;
    private readonly IAnchorRegistryLocator _anchorRegistryLocator = anchorRegistryLocator;
    private readonly IToolProvisionService _toolProvisionService = toolProvisionService;
    private readonly IGitClient _gitClient = gitClient;
    private readonly ManagedIgnoreCheck _managedIgnoreCheck = managedIgnoreCheck;
    private readonly IHostPlatform _platform = platform;
    private readonly IPathBudget _pathBudget = pathBudget;
    private readonly ShippedCopiesUpdate _shippedCopies = shippedCopies;

    /// <summary>Initialises the tree containing <paramref name="startDirectory"/>, installing nothing.</summary>
    /// <param name="startDirectory">A directory in the tree.</param>
    /// <param name="cancellationToken">Stops the run; what was already created stays.</param>
    public Task<CommandOutcome> InitializeAsync(string startDirectory, CancellationToken cancellationToken = default)
        => InitializeAsync(startDirectory, new InitRequest(), cancellationToken);

    /// <summary>
    /// Initialises the tree containing <paramref name="startDirectory"/> - the worktree it is in, or
    /// the main checkout. Safe to re-run: missing pieces are created and existing ones are left alone,
    /// so this also repairs a partially initialised tree.
    /// </summary>
    /// <param name="startDirectory">A directory in the tree.</param>
    /// <param name="request">What is asked beyond that.</param>
    /// <param name="cancellationToken">Stops the run; what was already created stays.</param>
    /// <remarks>
    /// Everything git tracks is written in the tree it runs in, a worktree's included: its
    /// configuration, its <c>.gitignore</c> and the placeholders that keep each directory in git. A
    /// worktree adopting the harness adopts it on its own branch; written into the main checkout,
    /// the worktree's own <c>.gitignore</c> never changed and main's did. What git ignores - connection data,
    /// runner values and secrets, the lock - is read from the main checkout whichever tree asks, and
    /// init in a worktree says so rather than creating any of it there.
    /// </remarks>
    public async Task<CommandOutcome> InitializeAsync(
        string startDirectory,
        InitRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentNullException.ThrowIfNull(request);

        if (request.UpdateWorkflows is null && (request.DryRun || request.RemoveRetired))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"'--{(request.DryRun ? ShippedCopiesUpdate.DryRunOption : ShippedCopiesUpdate.RemoveRetiredOption)}' goes with '--{ShippedCopiesUpdate.UpdateOption}'. Nothing was done.");
        }

        var git = await _verifyGitService
            .VerifyAsync(startDirectory, cancellationToken)
            .ConfigureAwait(false);

        // Whose repository this is could not be told: nothing is written into what may be the main checkout around a broken worktree. Raised as it came, so it is said, and ends the
        // command, as it does wherever else it is met.
        if (git is GitVerification.Undecided undecided)
        {
            ExceptionDispatchInfo.Throw(undecided.Cause);
        }

        if (git.Status != VerifyGitStatus.Success)
        {
            return git is GitVerification.NotInstalled missing
                ? CommandOutcome.Failed(HarnessExit.ToolMissing, missing.Said)
                : CommandOutcome.Failed(
                    HarnessExit.Refused,
                    git is GitVerification.NoTreeOfItsOwn broken ? broken.Said : $"'{startDirectory}' is not inside a git repository. Run 'git init' first.");
        }

        var layout = await _repositoryLocator
            .LocateAsync(startDirectory, cancellationToken)
            .ConfigureAwait(false);

        if (layout is null)
        {
            return CommandOutcome.Failed(HarnessExit.Refused, "Could not resolve the repository root.");
        }

        var root = layout.RepositoryRoot;
        var worktree = layout.IsWorktree(_platform);
        var actions = new List<string>();

        if (request.UpdateWorkflows is { DryRun: true } asked)
        {
            return await WouldUpdateAsync(layout, asked, cancellationToken).ConfigureAwait(false);
        }

        EnsureDirectory(root, layout.HarnessDirectory, actions);
        EnsureConfiguration(layout, worktree, actions);

        // Read back rather than assumed, so a configuration that already existed names the
        // registries, the worktrees root and the hosts it declares, not the defaults. Read before
        // the ignore rules are written, because the rules depend on the configured worktrees root.
        var config = _configStore.Load(layout.ConfigFile);

        // Each holds a placeholder, because git tracks no empty directory: without one a fresh
        // clone of this branch would arrive without the directory at all. Whether the rest of each
        // is ignored is the block's to say, below.
        foreach (var directory in HarnessLayout.PlaceholderDirectories)
        {
            EnsurePlaceholderDirectory(root, Path.Combine(layout.HarnessDirectory, directory), actions);
        }

        // Some repositories' own builds restore into a directory of this name, which git often ignores: looked at before the
        // placeholder makes it the tool's.
        var packages = Path.Combine(root, HarnessLayout.PackagesDirectoryName);
        var packagesHeld = !_fileSystem.IsLink(packages) && _fileSystem.IsDirectoryOrUnlooked(packages)
            && !_fileSystem.IsFileOrRaise(Path.Combine(packages, HarnessLayout.GitKeepFileName)) && _fileSystem.EnumerateNames(packages).Any();

        // The worktrees root and the orchestrators directory too, at the top of the tree. One kept on another disk
        // through a link is named and left: git keeps nothing behind a link, and a placeholder written through one
        // would be written to that disk, where no clone would find it.
        foreach (var slot in HarnessLayout.RootSlots(config.Worktrees.Root))
        {
            var directory = Path.Combine(root, slot);

            if (_fileSystem.IsLink(directory))
            {
                actions.Add($"note    '{slot}' is a link, and git keeps nothing behind one: no placeholder was written through it");
                continue;
            }

            EnsurePlaceholderDirectory(root, directory, actions);
        }

        if (packagesHeld)
        {
            actions.Add(
                $"note    '{HarnessLayout.PackagesDirectoryName}' held files before: left as they are, but the tool keeps the packages a project needs there now, and "
                + "no agent writes there, so a build of this repository's own that restores into it is refused in an agent's worktree; have it restore into another directory");
        }

        await SayOwnFilesAsync(root, actions, cancellationToken).ConfigureAwait(false);

        // The own files of each shipped workflow the configuration declares - one init creates declares the implementation
        // workflow: the whole set where the repository has no definition of it yet, and where it has one, only the missing
        // shipped files that definition names; each one there is kept, whatever it holds, so an init that stopped part way
        // is finished by this one. Nothing is written for one the configuration does not declare.
        foreach (var name in WorkflowTemplates.ShippedWorkflows.Where(name => (config.Workflows ?? []).Contains(name, StringComparer.Ordinal)))
        {
            try
            {
                if (request.UpdateWorkflows is { } update)
                {
                    // Before what is missing is written, for that is what the definition names once it is updated.
                    if (await _shippedCopies.UpdateAsync(layout, name, config.Workflows ?? [], update, actions, cancellationToken).ConfigureAwait(false) is { } refusal)
                    {
                        return CommandOutcome.Failed(HarnessExit.Refused, refusal, actions);
                    }
                }

                var workflow = WorkflowTemplates.EnsureShipped(layout.WorkflowsDirectory, _fileSystem, _platform.PathComparison, name);

                actions.AddRange(workflow.Created.Select(file => $"created {file}"));
                actions.AddRange(workflow.Moved.Select(file => $"note    {WorkflowTemplates.MovedNote(file)}"));
                actions.AddRange(workflow.Left.Select(file => $"note    {WorkflowTemplates.LeftNote(file)}"));

                if (workflow.Kept > 0)
                {
                    actions.Add(
                        $"kept    {HarnessLayout.WorkflowsDirectoryRelative}/{name}/ "
                        + $"({ReportText.Counted(workflow.Kept, "file")} already present)");
                }

                _shippedCopies.Record(layout, name, actions);

                if (_shippedCopies.Told(layout.WorkflowsDirectory, name).Said is { } behind)
                {
                    actions.Add($"note    {behind}");
                }
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // Ended with every line of what init had done by then: the end names what it wrote of the workflow, or the
                // repository's own definition that says nothing init can go by, or the file the disk would not give, or the
                // remote workflow the update could not reach.
                return CommandOutcome.Failed(ex.ExitCode, ex.Message, actions);
            }
            catch (OperationCanceledException stopped) when (KnownCauses.Stop(stopped))
            {
                var left = stopped is StoppedLeavingException { Said: { } said } ? $" ({said})" : string.Empty;

                return CommandOutcome.Failed(HarnessExit.Cancelled, $"stopped at the {name} workflow{left}: what was written before it, each named above, stays, and the same command does the rest", actions);
            }
        }

        var gitIgnorePath = Path.Combine(root, ".gitignore");
        var ignoreRules = BuildIgnoreRules(config.Worktrees, config.Legs.Values);

        actions.Add(_gitIgnoreManager.Update(gitIgnorePath, [.. ignoreRules.Select(rule => rule.Rule)]) switch
        {
            GitIgnoreUpdate.Unchanged => $"kept    {Describe(root, gitIgnorePath)} (rules already current)",
            GitIgnoreUpdate.MovedFromRetiredMarkers => $"updated {Describe(root, gitIgnorePath)} (its managed block moved from the markers of the tool's former name)",
            _ => $"updated {Describe(root, gitIgnorePath)}",
        });

        // Located before the rules are judged: a rule a registry git tracks rests on is never told it
        // does nothing.
        var registries = await _anchorRegistryLocator
            .LocateAsync(new HarnessContext(layout, config), cancellationToken)
            .ConfigureAwait(false);

        await ReportConflictsAsync(root, gitIgnorePath, ignoreRules, registries.All, config.Worktrees, actions, cancellationToken)
            .ConfigureAwait(false);

        foreach (var registry in registries.All)
        {
            EnsureAnchorRegistry(root, registry, config.Anchors, actions);
        }

        if (await IgnoredRegistriesAsync(root, registries, cancellationToken).ConfigureAwait(false) is { } unkept)
        {
            actions.Add($"note    {unkept}");
        }

        if (await TooDeepAsync(new HarnessContext(layout, config), actions, cancellationToken).ConfigureAwait(false) is { } tooDeep)
        {
            actions.Add($"note    {tooDeep}");
        }

        actions.AddRange((await LackingAsync(root, cancellationToken).ConfigureAwait(false)).Select(lack => $"note    {lack}"));

        if (worktree)
        {
            actions.Add(
                $"note    this is a worktree: what git ignores - connection data, runner values and secrets, "
                + $"the lock - is read from the main checkout's '{layout.MainHarnessDirectory}', which init "
                + "leaves as it is");
        }

        var interrupted = request.InstallTools
            ? await ProvisionAsync(root, config, actions, cancellationToken).ConfigureAwait(false)
            : Unprovisioned(config, actions);

        // The tree is initialised either way, and the list below says everything that was done. Only
        // the exit code reports that the last step was stopped rather than that it finished.
        return interrupted
            ? CommandOutcome.Failed(
                HarnessExit.Cancelled,
                $"initialised {root}, and the tool check was interrupted",
                actions)
            : CommandOutcome.Ok($"initialised {root}", actions);
    }

    /// <summary>What an update of the shipped workflows would do in a tree, and nothing done there: not even what init writes else.</summary>
    private async Task<CommandOutcome> WouldUpdateAsync(HarnessLayout layout, ShippedUpdateRequest asked, CancellationToken cancellationToken)
    {
        const string Nothing = "nothing was written";

        if (!_fileSystem.IsFileOrRaise(layout.ConfigFile))
        {
            return CommandOutcome.Failed(HarnessExit.NotInitialized, $"'{layout.ConfigFile}' is not there, so the tree has no workflow to update; {Nothing}");
        }

        var declared = _configStore.Load(layout.ConfigFile).Workflows ?? [];
        var lines = new List<string>();

        foreach (var name in WorkflowTemplates.ShippedWorkflows.Where(name => declared.Contains(name, StringComparer.Ordinal)))
        {
            if (await _shippedCopies.UpdateAsync(layout, name, declared, asked, lines, cancellationToken).ConfigureAwait(false) is { } refusal)
            {
                return CommandOutcome.Failed(HarnessExit.Refused, $"{Nothing}, for this was a dry run, and without it this would be refused: {refusal}", lines);
            }
        }

        return CommandOutcome.Ok($"{Nothing}: a dry run", lines);
    }

    /// <summary>
    /// Creates the tree's configuration when it has none: a copy of the main checkout's, for a
    /// worktree running on it, and one seeded from the projects detected here otherwise.
    /// </summary>
    /// <remarks>
    /// A worktree of a branch that predates the harness runs with the main checkout's configuration
    /// until it has its own, and is warned on every command that it does. Adopting the harness there
    /// keeps what it was running with, now tracked on its branch: a default in its place would drop
    /// every leg, host and runner main declares, and say nothing.
    /// </remarks>
    private void EnsureConfiguration(HarnessLayout layout, bool worktree, List<string> actions)
    {
        var root = layout.RepositoryRoot;
        var configFile = layout.ConfigFile;
        var mainConfig = Path.Combine(layout.MainHarnessDirectory, HarnessLayout.ConfigFileName);

        if (_fileSystem.IsFileOrRaise(configFile))
        {
            actions.Add($"kept    {Describe(root, configFile)} (already present)");
            return;
        }

        if (worktree && _fileSystem.IsFileOrUnlooked(mainConfig))
        {
            _fileSystem.WriteAllTextAtomic(configFile, _fileSystem.ReadAllText(mainConfig), CancellationToken.None);
            actions.Add($"created {Describe(root, configFile)} (copied from the main checkout's, which this worktree was running with)");
            return;
        }

        var detection = _projectDetector.Detect(root, _platform.PlatformKey);
        var detected = detection.Projects;

        // Looked at before anything is written: a look that fails ends init with no configuration of its own left behind, which the next one would keep.
        var above = detected.Any(project => project.TestSettings is not null) && !_fileSystem.IsFileOrRaise(Path.Combine(root, UpwardLookups.GlobalJson));
        _configStore.Save(configFile, DefaultConfigFactory.Create(detected, _platform.PlatformKey, _platform.Processor));

        actions.Add(detected.Count == 0
            ? $"created {Describe(root, configFile)} (no legs: none of {ProjectDetector.Looked} is at the tree's root, so no project was detected; declare one under \"projects\" and what builds it under \"legs\")"
            : $"created {Describe(root, configFile)} (detected {string.Join(", ", detected.Select(d => d.Type))}; legs for {_platform.PlatformKey} {_platform.Processor})");

        // A solution in another letter case is said, never seeded: MSBuild on the legs' system would build it as a project.
        actions.AddRange(detection.Misread.Select(misread => $"note    {misread}"));

        // Which file chose the platform dotnet test is seeded for: dotnet reads one above the tree as it reads the tree's own,
        // and a machine that has no such file there chooses otherwise.
        foreach (var project in detected.Where(project => project.TestSettings is not null))
        {
            actions.Add(
                $"note    dotnet test is seeded for {(project.TestingPlatform ? "Microsoft.Testing.Platform, which" : "VSTest, for no test.runner of Microsoft.Testing.Platform is in")} '{project.TestSettings}'"
                + (project.TestingPlatform ? " names as test.runner" : string.Empty)
                + (above ? "; that file is above the tree, so another machine may read another: a global.json at the tree's root decides for every one" : string.Empty));
        }
    }

    /// <summary>
    /// What this machine's path limit refuses of the repository where it stands: a run of a workflow it declares, else a
    /// worktree of the shortest name; null where both fit, and where no limit holds a path.
    /// </summary>
    /// <remarks>
    /// Told by what the refusal itself is told by (<see cref="FlowRunPaths.TooLongAtStart"/>, <see cref="WorktreeRoom"/>), so
    /// init never warns of what would run, and what it says is what the refusal will. A workflow whose definition does not
    /// read, or that uses one init would have to fetch, is passed over: <c>validate-workflow</c> says what is wrong with it.
    /// </remarks>
    private async Task<string?> TooDeepAsync(HarnessContext context, List<string> actions, CancellationToken cancellationToken)
    {
        var settings = context.Config.Worktrees;

        if (!_pathBudget.Bounds(settings.PathLimit))
        {
            return null;
        }

        var checkout = context.Layout.MainCheckoutRoot;
        var files = await _gitClient.ResolveCommitAsync(checkout, "HEAD", cancellationToken).ConfigureAwait(false) is { } head
            ? await WorktreeRoom.ForFilesAsync(_gitClient, _fileSystem, checkout, head, cancellationToken).ConfigureAwait(false)
            : TreePathLengths.None;
        var reserves = await PathReserves.ReadAsync(context, _gitClient, _fileSystem, _platform, line => actions.Add($"note    {line}"), cancellationToken).ConfigureAwait(false);

        foreach (var name in context.Config.Workflows ?? [])
        {
            if (DefinitionOf(context.Layout, name) is { } definition
                && FlowRunPaths.TooLongAtStart(_pathBudget, context, "r1", definition, _platform.PlatformKey, reserves, files.Longest, files.Submodule) is { } over)
            {
                return $"the repository's path leaves a run of '{name}' too little room on this machine, and its start is refused: {over.Why}";
            }
        }

        var shortest = WorktreeAddress.Plain("a").PathUnder(context.Layout.WorktreesDirectoryUnder(settings.Root));

        return WorktreeRoom.TooLong(_pathBudget, context.Config, _platform.PlatformKey, shortest, files.Longest, reserves) is { } tooLong
            ? $"the repository's path leaves a worktree too little room on this machine, whatever its name, and create-worktree refuses: {tooLong}"
            : null;
    }

    /// <summary>The definition of the workflow <paramref name="name"/> as the repository's files hold it, its local uses resolved; null where they do not say.</summary>
    private WorkflowDefinition? DefinitionOf(HarnessLayout layout, string name)
    {
        try
        {
            var file = $"{name}/{name[(name.LastIndexOf('/') + 1)..]}{HarnessLayout.WorkflowFileExtension}";

            if (Text(file) is not { } text)
            {
                return null;
            }

            var (definition, problems) = WorkflowResolver.Resolve(WorkflowFileParser.Parse(file, text), name, Text);

            return problems.Count == 0 ? definition : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || (ex is HarnessException refused && KnownCauses.Answerable(refused)))
        {
            return null;
        }

        string? Text(string path)
        {
            var whole = Path.Combine(layout.WorkflowsDirectory, path);

            return _fileSystem.IsFileOrUnlooked(whole) ? _fileSystem.ReadAllText(whole) : null;
        }
    }

    /// <summary>
    /// Creates a missing anchor registry from the skeleton. An existing registry is never touched,
    /// whatever it holds: it is somebody's record of deferred work.
    /// </summary>
    private void EnsureAnchorRegistry(
        string root,
        AnchorRegistry registry,
        AnchorSettings settings,
        List<string> actions)
    {
        var shown = Describe(root, registry.FullPath);

        if (registry.Exists(_fileSystem))
        {
            actions.Add($"kept    {shown} (already present)");
            return;
        }

        _fileSystem.WriteAllTextAtomic(registry.FullPath, AnchorRegistrySkeleton.Render(registry.Kind, settings), CancellationToken.None);
        actions.Add($"created {shown}");
    }

    /// <summary>
    /// What a repository whose anchor registries git ignores is told of them: that no commit holds what is recorded there, and
    /// the settings that move them, with a place git keeps beside config.json where it would keep one there; null where git
    /// ignores neither. A registry kept out of git is a choice a repository may make, so it is said and nothing is moved.
    /// </summary>
    private async Task<string?> IgnoredRegistriesAsync(string root, AnchorRegistries registries, CancellationToken cancellationToken)
    {
        var ignored = registries.All.Where(registry => registry.IsIgnored).ToList();

        if (ignored.Count == 0)
        {
            return null;
        }

        var places = new List<string>();

        foreach (var registry in ignored)
        {
            var kept = $"{HarnessLayout.DirectoryName}/{Path.GetFileName(registry.RelativePath)}";

            if (!await _gitClient.IsIgnoredAsync(root, kept, cancellationToken).ConfigureAwait(false))
            {
                places.Add($"{(registry.Kind == AnchorRegistryKind.Pending ? "anchors.pendingAnchorsPath" : "anchors.doneAnchorsPath")} '{kept}'");
            }
        }

        return $"git ignores {ReportText.Listed(ignored.Select(registry => $"'{registry.RelativePath}'"), "and")}, so the deferred work recorded there is in no commit "
            + "and no clone: it stands on this machine alone, in the main checkout. "
            + (places.Count > 0 ? $"To keep it in git, set in config.json {ReportText.Listed(places, "and")}, and move there what is recorded" : "To keep it in git, name in config.json's anchors a place git does not ignore");
    }

    /// <summary>
    /// Names each rule that turns a path the managed block rules on the other way, as git itself
    /// decides those paths.
    /// </summary>
    /// <remarks>
    /// Reported and never removed: hand-written rules are the repository's own. A rule that git
    /// follows undoes the block there - a re-include putting a secret back in reach of <c>git add</c>,
    /// or a whole-directory rule no placeholder can be re-included from. One the block overrules does
    /// nothing there, which is worth knowing when somebody wrote it meaning something. A rule that
    /// agrees with the block changes nothing and is not named. A path git would not answer about -
    /// one beyond a symbolic link - is named with git's reason, and the rest are still reported. Where
    /// git could not be asked at all, that is said instead: the tree is initialised either way.
    /// </remarks>
    private async Task ReportConflictsAsync(
        string root,
        string gitIgnorePath,
        IReadOnlyList<ManagedIgnoreRule> rules,
        IReadOnlyList<AnchorRegistry> registries,
        WorktreeSettings worktrees,
        List<string> actions,
        CancellationToken cancellationToken)
    {
        ManagedIgnoreFindings findings;

        try
        {
            var kept = KeptInGit(
                registries,
                await ActionFilesAsync(root, cancellationToken).ConfigureAwait(false),
                worktrees,
                await WorkflowFilesAsync(root, cancellationToken).ConfigureAwait(false),
                await SkillFilesAsync(root, cancellationToken).ConfigureAwait(false));

            findings = await _managedIgnoreCheck
                .FindAsync(root, _fileSystem.ReadAllText(gitIgnorePath), rules, kept, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            actions.Add($"note    could not ask git which rules decide the paths the managed block keeps: {ex.Message}");
            return;
        }

        foreach (var conflict in findings.Conflicts)
        {
            var paths = Listed(conflict.Paths);
            var managed = conflict.Ignores ? "keeps in git" : "ignores";
            var where = $"note    {conflict.Source} line {conflict.Line} ('{conflict.Pattern}')";
            var what = conflict.Ignores ? "ignores" : "re-includes";

            actions.Add(conflict.Wins
                ? $"{where} {what} {paths}, which the managed block {managed}; git follows that rule"
                : $"{where} {what} {paths}, which the managed block {managed}; another rule decides them, so this one does nothing there");
        }

        if (findings.Unruled.Count > 0)
        {
            actions.Add(
                $"note    git does not ignore {Listed(findings.Unruled)}, which the managed block ignores, and names no rule "
                + "that decides that");
        }

        foreach (var unanswered in findings.Unanswered)
        {
            actions.Add($"note    git would not say which rule decides '{unanswered.Path}': {unanswered.Why}");
        }

        static string Listed(IEnumerable<string> paths) => string.Join(", ", paths.Select(path => $"'{path}'"));
    }

    /// <summary>
    /// The files git keeps under the actions directory of the tree at <paramref name="root"/> - those it
    /// tracks, and those it would add - relative to the root with forward separators, as git lists them.
    /// Each is asked about by its text, which a name that is not UTF-8 is too: the rules match that where
    /// the name lies, and it is only asked about, never opened.
    /// </summary>
    /// <exception cref="HarnessException">git could not list them.</exception>
    private async Task<IReadOnlyList<string>> ActionFilesAsync(string root, CancellationToken cancellationToken)
        => [.. (await _gitClient
                .ListTreeFilesAsync(root, HarnessLayout.RunnerActionsDirectoryRelative, cancellationToken)
                .ConfigureAwait(false))
            .Select(name => name.Text)];

    /// <summary>
    /// What this machine lacks for the codebase graph to bind a language the tree at <paramref name="root"/> holds code of, a
    /// sentence each, told by looking at the machine (<see cref="ICodeGraphResolver.LackingAsync"/>), each waited for to its end and told while it lasts (<see cref="ProgramWait"/>): said here, before a run spends
    /// anything, though nothing of init needs it.
    /// </summary>
    /// <exception cref="HarnessException">git could not list the tree.</exception>
    private async Task<IReadOnlyList<string>> LackingAsync(string root, CancellationToken cancellationToken)
    {
        var files = new Lazy<Task<IReadOnlyList<string>>>(async () => [.. (await _gitClient.ListTreeFilesAsync(root, ".", cancellationToken).ConfigureAwait(false)).Select(name => name.Text)]);
        var said = new List<string>();

        foreach (var resolver in resolvers.All)
        {
            var listed = await files.Value.ConfigureAwait(false);
            var lacks = await ProgramWait
                .ToItsEndAsync(token => resolver.LackingAsync(root, listed, token), $"what binds {resolver.Language} on this machine to be looked at", ProgramWait.Told(output, CommandName), clock, cancellationToken)
                .ConfigureAwait(false);
            said.AddRange(lacks
                .Select(lack => $"{lack.Said}; the codebase graph follows none of its code: in a run's test step {CodebaseAffectedLacks.OfProjects}, and {CodebaseAffectedLacks.OfNoProject}"));
        }

        return said;
    }

    /// <summary>
    /// The files git keeps under the workflows directory of the tree at <paramref name="root"/>, as
    /// <see cref="ActionFilesAsync"/> lists the actions': a workflow's files are the definition a
    /// repository runs, and one a hand-written rule drops is a workflow that no longer is.
    /// </summary>
    /// <exception cref="HarnessException">git could not list them.</exception>
    private async Task<IReadOnlyList<string>> WorkflowFilesAsync(string root, CancellationToken cancellationToken)
        => [.. (await _gitClient
                .ListTreeFilesAsync(root, HarnessLayout.WorkflowsDirectoryRelative, cancellationToken)
                .ConfigureAwait(false))
            .Select(name => name.Text)];

    /// <summary>
    /// The files git keeps under the skills directory of the tree at <paramref name="root"/>, as
    /// <see cref="ActionFilesAsync"/> lists the actions': a skill is text a step's prompt is told, and one a
    /// hand-written rule drops is a workflow whose prompt names what is no longer there. The directory itself is
    /// not one init creates: no shipped file goes there.
    /// </summary>
    /// <exception cref="HarnessException">git could not list them.</exception>
    private async Task<IReadOnlyList<string>> SkillFilesAsync(string root, CancellationToken cancellationToken)
        => [.. (await _gitClient
                .ListTreeFilesAsync(root, AgentSkills.HarnessPlace, cancellationToken)
                .ConfigureAwait(false))
            .Select(name => name.Text)];

    private void EnsureDirectory(string root, string path, List<string> actions)
    {
        if (_fileSystem.DirectoryExists(path))
        {
            return;
        }

        _fileSystem.CreateDirectory(path);
        actions.Add($"created {Describe(root, path)}/");
    }

    /// <summary>
    /// Says each root slot the layout names (<see cref="HarnessLayout.NamedRootSlots"/>) that held files of the repository's own before the tool took its name:
    /// git goes on keeping each, but no sync carries it to a host's copy and no change an agent makes to it is folded, so a build
    /// that reads one finds it here alone. Every one of them is left as it is.
    /// </summary>
    private async Task SayOwnFilesAsync(string root, List<string> actions, CancellationToken cancellationToken)
    {
        ILookup<string, string> own;

        try
        {
            own = (await _gitClient.ListNamesAsync(root, ["ls-files", "-z", "--cached", "--", .. HarnessLayout.NamedRootSlots], cancellationToken).ConfigureAwait(false))
                .Select(name => (name.Text, Slot: name.Text.Split('/')[0]))
                .Where(file => file.Text != $"{file.Slot}/{HarnessLayout.GitKeepFileName}")
                .ToLookup(file => file.Slot, file => file.Text, StringComparer.Ordinal);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            actions.Add($"note    could not ask git which files of the repository's own the tool's directories hold: {ex.Message}");
            return;
        }

        foreach (var held in own)
        {
            var files = held.Order(StringComparer.Ordinal).ToList();

            actions.Add(
                $"note    '{held.Key}' holds {ReportText.Counted(files.Count, "file")} git keeps, '{files[0]}' the first: left as "
                + $"{(files.Count == 1 ? "it is" : "they are")}, but the tool keeps its own there, so no sync carries what it holds to a host and no change "
                + "an agent makes there is folded; move what a build reads to another directory");
        }
    }

    /// <summary>
    /// Creates a directory plus the placeholder that keeps the directory itself in the repository,
    /// whether its contents are ignored or tracked: git records no empty directory either way.
    /// </summary>
    private void EnsurePlaceholderDirectory(string root, string path, List<string> actions)
    {
        _fileSystem.CreateDirectory(path);

        var placeholder = Path.Combine(path, HarnessLayout.GitKeepFileName);
        if (_fileSystem.FileExists(placeholder))
        {
            return;
        }

        _fileSystem.WriteAllTextAtomic(placeholder, string.Empty, CancellationToken.None);
        actions.Add($"created {Describe(root, placeholder)}");
    }

    /// <summary>
    /// Installs or updates what each declared leg's host is missing, so a fresh clone is ready to run
    /// rather than ready to be told what is missing.
    /// </summary>
    /// <remarks>
    /// Only with <c>--install-tools</c>, and nothing happens where no leg is declared, as after a first
    /// <c>init</c> that detected no project. Where legs are declared, a failure here is reported and
    /// never fatal - the harness directory exists either way, and a host that is switched off is a
    /// normal state that must not leave a repository half-initialised. Being interrupted is not a
    /// failure of this step and is reported apart from one, because a privileged install can stop here
    /// to ask for a password and Ctrl+C is how somebody who has not got one answers.
    /// </remarks>
    /// <returns>Whether the run was interrupted rather than finishing, however it ended otherwise.</returns>
    private async Task<bool> ProvisionAsync(
        string root,
        HarnessConfig config,
        List<string> actions,
        CancellationToken cancellationToken)
    {
        if (config.Legs.Count == 0)
        {
            return false;
        }

        try
        {
            var report = await _toolProvisionService
                .ProvisionAsync(root, legNames: null, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            foreach (var leg in report.Legs)
            {
                actions.Add(leg.Unreachable is { } reason
                    ? $"tools   {leg.Leg} on {leg.Host}: not checked, {reason}"
                    : $"tools   {leg.Leg} on {leg.Host}: "
                        + string.Join(", ", leg.Tools.Select(tool => $"{tool.Tool} {tool.StateName}")));
            }

            if (!report.Passed)
            {
                actions.Add(
                    $"tools   some legs are missing tools; run '{ToolPackage.Command} install-missing-tools' for the detail");
            }

            return false;
        }
        catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
        {
            // Told apart from the failures below: nothing went wrong, somebody stopped it. Reported
            // rather than thrown so the list of what was created survives, and reported as an
            // interruption rather than as success so a script that reads the exit code is not told
            // the tools were checked when they were not - what the stop left of the check's making said
            // after it, never dropped with the stop. Guarded on the run's own token, because a
            // budget inside provisioning cancels its own work and is a failure like any other.
            actions.Add(StoppedLeavingException.Told("tools   could not be checked: interrupted before finishing", stopped));
            return true;
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ConfigException or Processes.ProgramStartException)
        {
            actions.Add($"tools   could not be checked: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Says how to install what each declared leg's host is missing, where init was not asked to.
    /// </summary>
    /// <returns>Never interrupted: nothing ran.</returns>
    private static bool Unprovisioned(HarnessConfig config, List<string> actions)
    {
        if (config.Legs.Count > 0)
        {
            actions.Add(
                $"tools   not checked; '{ToolPackage.Command} {ToolProvisionService.CommandName} --dry-run' lists what each leg's "
                + $"host is missing, and '{ToolPackage.Command} {ToolProvisionService.CommandName}' or '{ToolPackage.Command} init "
                + "--install-tools' installs it");
        }

        return false;
    }

    /// <summary>
    /// A path as the list of what was done shows it: from the tree's root, or whole where it lies
    /// outside the tree, as an ignored registry kept in the main checkout does.
    /// </summary>
    private static string Describe(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);

        return relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? path
            : PathContainment.Forward(relative);
    }
}
