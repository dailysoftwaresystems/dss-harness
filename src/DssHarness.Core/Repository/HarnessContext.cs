using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Repository;

/// <summary>Everything a command needs to know about where it is running.</summary>
/// <param name="Layout">Resolved paths for this repository.</param>
/// <param name="Config">Parsed configuration.</param>
public sealed record HarnessContext(HarnessLayout Layout, HarnessConfig Config)
{
    /// <summary>
    /// The file <see cref="Config"/> was read from: the tree's own, or the main checkout's for a
    /// worktree that has none of its own.
    /// </summary>
    /// <remarks>
    /// Recorded because something else has to send the same file: a sync places the configuration
    /// a leg on a host will run with, and placing any file but the one this command read is how a
    /// worktree's remote legs came to run with the main checkout's configuration.
    /// </remarks>
    public string ConfigFile { get; init; } = Layout.ConfigFile;

    /// <summary>
    /// Whether this tree is a copy the harness synced to a host, rather than a checkout somebody works in:
    /// whether it holds the marker a sync leaves (<see cref="HarnessLayout.SyncedCopyMarkerFile"/>).
    /// </summary>
    /// <remarks>
    /// Read once, where the context is, because more than one answer turns on it. A leg naming another
    /// host is placed by the machine that syncs here, not from here; a sync from here reaches nothing,
    /// for want of connection data that is never synced; and the DssHarness running here is updated by
    /// that machine, on its next dispatch, and may trail it until then.
    /// </remarks>
    public bool IsSyncedCopy { get; init; }

    /// <summary>
    /// What the hosts' items declare that is no credential - where each host keeps its copies for this machine, and each
    /// WSL item's distribution - read from this machine's items as first asked, or told by the machine that sent legs here;
    /// nothing for a context made from a configuration alone.
    /// </summary>
    public Secrets.HostItems HostItems { get; init; } = Secrets.HostItems.None;

    /// <summary>
    /// Where work in this context's tree reads the tree's .harness-config from: a leg tool's run's, the commit the tree's
    /// HEAD named as the call began, before its check, as its copy in the run's own place holds it (<see cref="CommittedHarness"/>), whose
    /// configuration <see cref="Config"/> is, read from <see cref="CommittedHarness.ConfigFile"/> and never from the tree's
    /// file (<see cref="IHarnessContextLoader.LoadAtAsync"/>); <see langword="null"/> where the tree's own is read, and for
    /// a copy of the tree, whose .harness-config is the commit's already (<see cref="IHarnessContextLoader.ForCopy"/>).
    /// </summary>
    public CommittedHarness? Committed { get; init; }
}

/// <summary>
/// Resolves the repository and its configuration. Every command begins this way,
/// so the checks and their error messages exist once rather than per command.
/// </summary>
public interface IHarnessContextLoader
{
    /// <summary>
    /// Loads the context for <paramref name="startDirectory"/>.
    /// </summary>
    /// <exception cref="HarnessException">
    /// git is missing, the directory is not a repository, or the repository has not
    /// been initialised.
    /// </exception>
    Task<HarnessContext> LoadAsync(string startDirectory, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the context for <paramref name="startDirectory"/> as a run given <paramref name="committed"/> reads it - a leg
    /// tool's run's, the commit the tree's HEAD named as the call began, before its check, as its copy in the run's own
    /// place holds it: its
    /// configuration the commit's (<see cref="HarnessContext.Committed"/>), the tree's config.json never read, so a file
    /// written there after the check - one no reader takes, or one that would steer the call - changes nothing in it; as
    /// <see cref="LoadAsync"/> loads it where none is given. The one place a run's use cases take a leg tool's call's
    /// configuration.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts in.</param>
    /// <param name="committed">Where the run reads the tree's .harness-config from; null where the tree's own is read.</param>
    /// <param name="cancellationToken">Stops the load.</param>
    /// <exception cref="HarnessException">As <see cref="LoadAsync"/>: git is missing, or the directory is not a repository.</exception>
    Task<HarnessContext> LoadAtAsync(string startDirectory, CommittedHarness? committed, CancellationToken cancellationToken = default);

    /// <summary>
    /// The context for work that happens in <paramref name="copy"/>: <paramref name="of"/>'s layout over the copy, and the
    /// configuration the copy holds - the reading's, which a sync places there as it makes the copy.
    /// </summary>
    /// <param name="of">The context the command loaded, whose machine state the work keeps.</param>
    /// <param name="copy">The copy of the tree the work happens in.</param>
    /// <exception cref="HarnessException">The copy holds no configuration (<see cref="HarnessExit.NotInitialized"/>).</exception>
    HarnessContext ForCopy(HarnessContext of, string copy);

    /// <summary>
    /// The repository <paramref name="context"/>'s tree is of, as its main checkout - or the copy of it a host keeps - is
    /// spelt on this machine, the same whether a command is typed in the tree or a run works in it: what a set-up the
    /// machine shares is shared within.
    /// </summary>
    /// <param name="context">The tree's context, as <see cref="LoadAsync"/> or <see cref="ForCopy"/> made it.</param>
    /// <param name="cancellationToken">Stops the lookup.</param>
    /// <remarks>
    /// A tree git holds names its main checkout. A copy a sync made is a repository of its own to git, so it is told by
    /// where it is kept (<see cref="HostCopies.HolderOf"/>, <see cref="HostCopies.MainCopyOfTree"/>, the rules a host finds
    /// its main copy by): in a tree's <c>.legs</c>, of that tree's repository - a copy made for a run as one typed in;
    /// beside a host's copy of the main checkout as a worktree's copy (<c>repo.worktree-o1--xa</c>), of that copy's;
    /// anywhere else, the copy of the main checkout itself.
    /// </remarks>
    Task<string> RepositoryOfAsync(HarnessContext context, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IHarnessContextLoader"/>
/// <param name="repositoryLocator">Finds the repository a directory is in.</param>
/// <param name="configStore">Reads config.json.</param>
/// <param name="gitClient">Says whether git is there.</param>
/// <param name="fileSystem">Tells which files are there.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Warns of a worktree read with the main checkout's configuration.</param>
/// <param name="copyTool">Tells a command typed in a synced copy whether its DssHarness trails the newest.</param>
/// <param name="secrets">Reads the hosts' items, for what each declares that is no credential.</param>
/// <param name="origin">Who the command runs for: on a host, what the machine that sent its legs told of its items.</param>
/// <param name="repositories">Records that a command ran in the repository, for <c>free-disk</c> to find it; none where it is not kept.</param>
public sealed class HarnessContextLoader(
    IRepositoryLocator repositoryLocator,
    IConfigStore configStore,
    IGitClient gitClient,
    IFileSystem fileSystem,
    Platform.IHostPlatform platform,
    Output.IHarnessOutput output,
    SyncedCopyToolCheck copyTool,
    Secrets.IHostSecretsStore secrets,
    CommandOrigin origin,
    Space.MachineRepositories? repositories = null) : IHarnessContextLoader
{
    private readonly IRepositoryLocator _repositoryLocator = repositoryLocator;
    private readonly IConfigStore _configStore = configStore;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly Platform.IHostPlatform _platform = platform;
    private readonly Output.IHarnessOutput _output = output;
    private readonly SyncedCopyToolCheck _copyTool = copyTool;
    private readonly Secrets.IHostSecretsStore _secrets = secrets;
    private readonly CommandOrigin _origin = origin;

    /// <summary>
    /// What the hosts' items declare for <paramref name="layout"/>'s repository: this machine's own, read as first asked;
    /// or, for legs another machine sent here, what that machine told of its WSL items, since a host's copy holds none.
    /// </summary>
    private Secrets.HostItems ItemsOf(HarnessLayout layout)
        => _origin.Dispatched is { } dispatched
            ? Secrets.HostItems.Told(dispatched.Distributions)
            : Secrets.HostItems.Reading(_secrets, layout);

    public Task<HarnessContext> LoadAsync(
        string startDirectory,
        CancellationToken cancellationToken = default)
        => LoadAtAsync(startDirectory, committed: null, cancellationToken);

    /// <inheritdoc/>
    public async Task<HarnessContext> LoadAtAsync(
        string startDirectory,
        CommittedHarness? committed,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        if (!_gitClient.IsInstalled())
        {
            throw new HarnessException(HarnessExit.ToolMissing, GitClient.Missing(null));
        }

        // git a look could not place is left to its start, and one that start finds none of is missing in the words its
        // client said it in (UnplacedStarts).
        var layout = await UnplacedStarts.OrSaidMissingAsync(
                GitClient.GitExecutable,
                () => _repositoryLocator.LocateAsync(startDirectory, cancellationToken),
                why => throw new HarnessException(HarnessExit.ToolMissing, GitClient.Missing(why)))
            .ConfigureAwait(false);

        if (layout is null)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                GitCeilings.Holds(startDirectory) ? WorktreeStart.Said(startDirectory, mainCheckoutRoot: null) : $"'{startDirectory}' is not inside a git repository.");
        }

        // A leg tool's run reads the configuration its commit holds, never the tree's file: one written there after the
        // call's check is read by no part of the call, so one no reader takes does not end it, and one that would steer it
        // does not.
        if (committed is not null)
        {
            return await CheckedAsync(await MadeAsync(startDirectory, layout, committed.Config, committed.ConfigFile, committed, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }

        // Read from the tree being acted on, which for a worktree is that worktree. config.json
        // is tracked, so a worktree has its own and a branch may legitimately change it: a leg it
        // adds, a runner it declares, a project it renames. Read from the main checkout instead —
        // which is what this did — a worktree could not run anything it had just written, and nothing
        // said so: the tree's own file was read by nobody and no message named the file that was.
        //
        // State stays where it was. Locks and connection data are gitignored and shared, so they
        // resolve against MainCheckoutRoot through the layout and are unaffected by this. The rule is
        // the one the runner directory already follows: what git tracks belongs to the tree, what git
        // ignores belongs to the checkout that owns the repository - with one exception, a run's
        // records, which belong to the tree that ran it (HarnessLayout.RunsDirectory).
        var configFile = layout.ConfigFile;

        if (!_fileSystem.IsFileOrUnlooked(configFile))
        {
            // A worktree of a branch that predates the harness has no tracked copy to read. The
            // main checkout's is then the only configuration there is, and using it silently would
            // be the same silence this rule exists to end.
            var fallback = Path.Combine(layout.MainHarnessDirectory, HarnessLayout.ConfigFileName);

            if (layout.IsWorktree(_platform) && _fileSystem.IsFileOrUnlooked(fallback))
            {
                _output.Warn(
                    "config",
                    $"this worktree has no '{HarnessLayout.ConfigFileRelative}', "
                    + $"so the main checkout's is being used: '{fallback}'. Anything this tree changes "
                    + "about its configuration is not what is running.");

                return await CheckedAsync(await MadeAsync(startDirectory, layout, _configStore.Load(fallback), fallback, committed: null, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            }

            throw new HarnessException(
                HarnessExit.NotInitialized,
                $"No harness configuration at '{configFile}'. Run '{ToolPackage.Command} init' first.");
        }

        return await CheckedAsync(await MadeAsync(startDirectory, layout, _configStore.Load(configFile), configFile, committed: null, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The context of <paramref name="layout"/>'s repository read with <paramref name="config"/>, from
    /// <paramref name="configFile"/> - the tree's own file, the main checkout's for a worktree that has none, or the
    /// commit's copy's (<paramref name="committed"/>) - whether it is a synced copy, and what the hosts' items declare for
    /// it: the one making of a loaded context, whichever way its configuration was read.
    /// </summary>
    private async Task<HarnessContext> MadeAsync(string startDirectory, HarnessLayout layout, HarnessConfig config, string configFile, CommittedHarness? committed, CancellationToken cancellationToken)
    {
        // The first git of the process was asked before the root was known: what it answered is held to it here, and from here every process is
        // (GitCeilings, which finding the root holds).
        WorktreeStart.RequireItsOwnTree(_fileSystem, _output, layout, startDirectory, config.Worktrees.Root);
        WorktreeStart.HoldRoot(_fileSystem, layout, config.Worktrees.Root);

        return new(layout, config)
        {
            ConfigFile = configFile,
            Committed = committed,
            IsSyncedCopy = _fileSystem.IsFileOrRaise(layout.SyncedCopyMarkerFile),
            HostItems = ItemsOf(layout),
        };
    }

    /// <summary>
    /// <paramref name="context"/>, once a command typed in a synced copy has been told whether the
    /// DssHarness running it trails the newest one published.
    /// </summary>
    private async Task<HarnessContext> CheckedAsync(HarnessContext context, CancellationToken cancellationToken)
    {
        repositories?.Seen(context.Layout.MainCheckoutRoot);
        await _copyTool.WarnWhenBehindAsync(context, cancellationToken).ConfigureAwait(false);
        return context;
    }

    /// <inheritdoc/>
    public HarnessContext ForCopy(HarnessContext of, string copy)
    {
        ArgumentNullException.ThrowIfNull(of);
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);

        // The copy keeps the main checkout of the context it was made from, so values, secrets and the lock resolve where
        // this machine keeps them, while the tree the work happens in - the actions it runs, the runs directory its records
        // would take - is the copy's. The tool check is not asked: a run made the copy, and its reading said already.
        var layout = of.Layout with { RepositoryRoot = copy };
        var configFile = layout.ConfigFile;

        return _fileSystem.IsFileOrUnlooked(configFile)
            ? new HarnessContext(layout, _configStore.Load(configFile)) { ConfigFile = configFile, IsSyncedCopy = true, HostItems = of.HostItems }
            : throw new HarnessException(
                HarnessExit.NotInitialized,
                $"'{copy}' holds no harness configuration at '{configFile}', so work cannot run by the reading it was made from. "
                + "Sync it again.");
    }

    /// <inheritdoc/>
    public async Task<string> RepositoryOfAsync(HarnessContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.IsSyncedCopy)
        {
            return Whole(context.Layout.MainCheckoutRoot);
        }

        var root = Whole(context.Layout.RepositoryRoot);

        // A leg's own copy, kept in a tree's .legs, is of that tree's repository: of a tree git holds here, its main checkout.
        if (HostCopies.HolderOf(root, _platform.PathComparison) is { } holder
            && await _repositoryLocator.LocateAsync(holder, cancellationToken).ConfigureAwait(false) is { } held
            && !_fileSystem.IsFileOrRaise(held.SyncedCopyMarkerFile))
        {
            return Whole(held.MainCheckoutRoot);
        }

        // A host's copy of a tree, or a leg's copy kept in one: the host's copy of the main checkout it belongs to, by the
        // one rule a host finds its main copy by (HostCopies.MainCopyOfTree).
        return HostCopies.MainCopyOfTree(root, _platform.PathComparison);
    }

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
