using DssHarness.Core.Git;

namespace DssHarness.Core.Repository;

/// <summary>
/// Where every piece of harness state lives, derived from one repository.
/// </summary>
/// <param name="RepositoryRoot">
/// Root of the tree the command is acting on. For a linked worktree this is the
/// worktree's own root.
/// </param>
/// <param name="MainCheckoutRoot">
/// Root of the originating checkout. Equals <paramref name="RepositoryRoot"/> unless
/// the command is running inside a worktree.
/// </param>
public sealed record HarnessLayout(string RepositoryRoot, string MainCheckoutRoot)
{
    /// <summary>
    /// Where in the main checkout the directory it was located from stands, as git told it while it placed it (<see cref="RepositoryLocator"/>): null where that is a tree's top, or in
    /// another tree than the main checkout. What <see cref="WorktreeStart"/> decides by, asking git nothing.
    /// </summary>
    internal StartBelow? Start { get; init; }

    /// <summary>A start below the main checkout's top.</summary>
    /// <param name="Names">The names from the top down to it, every link followed, as git tells them.</param>
    /// <param name="Trees">The repository's worktrees, as git lists them.</param>
    internal sealed record StartBelow(string[] Names, GitWorktreeList Trees);

    /// <summary>Name of the harness directory, at the root of a repository.</summary>
    public const string DirectoryName = ".harness-config";

    /// <summary>Name of the worktrees directory inside the harness directory.</summary>
    public const string WorktreesDirectoryName = "worktrees";

    /// <summary>Name of the directory holding one subdirectory per ssh host's connection data.</summary>
    public const string SshItemsDirectoryName = "sshItems";

    /// <summary>Name of the directory holding one subdirectory per WSL distribution's connection data.</summary>
    public const string WslDistrosDirectoryName = "wslDistros";

    /// <summary>Name of the marker a sync leaves in the copy of a tree it makes on a host.</summary>
    public const string SyncedCopyMarkerName = "synced-copy.json";

    /// <summary>
    /// Where that marker is in a copy, relative to the copy's root, with forward separators: the one place it is spelt,
    /// which every path to one (<see cref="SyncedCopyMarkerIn"/>) and every list of what a removal leaves to last reads.
    /// </summary>
    public const string SyncedCopyMarkerRelative = DirectoryName + "/" + SyncedCopyMarkerName;

    /// <summary>Name of the file holding one item's connection settings, as <c>NAME=value</c> lines.</summary>
    public const string ItemEnvFileName = ".env";

    /// <summary>Name of the file holding an ssh item's private key.</summary>
    public const string ItemKeyFileName = ".key";

    /// <summary>Name of the file holding the host keys ssh will accept for an item.</summary>
    public const string ItemKnownHostsFileName = "known_hosts";

    /// <summary>Name of the directory holding runner action files and the values they read.</summary>
    public const string RunnerDirectoryName = "runner";

    /// <summary>
    /// Name of the directory under the harness directory holding one directory of definition files per
    /// workflow. Tracked by git, like the runner's actions directory.
    /// </summary>
    public const string WorkflowsDirectoryName = "workflows";

    /// <summary>The extension a workflow definition file carries.</summary>
    public const string WorkflowFileExtension = ".yml";

    /// <summary>
    /// Name of the directory a workflow's agent definitions live in, inside the workflow's own
    /// directory. Tracked by git.
    /// </summary>
    public const string WorkflowAgentsDirectoryName = "agents";

    /// <summary>
    /// Name of the credential slot inside the workflows directory, beside the workflows' own
    /// directories: a directory of dotenv files holding the agent clients' keys and settings for
    /// every workflow of the repository, whose contents are gitignored and whose placeholder is
    /// tracked.
    /// </summary>
    /// <remarks>
    /// No workflow can be given the slot's name: the name rule refuses it, as it refuses every name
    /// that starts with a dot (<see cref="Orchestration.Flow.WorkflowName.Problem"/>). Nor is the slot
    /// ever read as a workflow, since nothing lists the workflows directory to find one: each is read
    /// by the name <c>config.json</c> declares, from <see cref="WorkflowDirectory"/>. The one listing
    /// of the directory, the files <c>init</c> counts as kept in git, counts the slot's placeholder,
    /// which the harness keeps in git as it keeps every placeholder.
    /// </remarks>
    public const string WorkflowsEnvSlotName = ".env";

    /// <summary>Name of the directory holding runner action files. Tracked by git.</summary>
    public const string RunnerActionsDirectoryName = "actions";

    /// <summary>Name of the directory holding values actions read. Gitignored.</summary>
    public const string RunnerEnvDirectoryName = ".env";

    /// <summary>Name of the directory holding secret values actions read. Gitignored.</summary>
    public const string RunnerSecretsDirectoryName = ".secrets";

    /// <summary>Name of the directory holding one subdirectory per run, with its logs. Gitignored.</summary>
    public const string RunsDirectoryName = "runs";

    /// <summary>
    /// Name of the directory an action's steps write into while they run. Gitignored, and emptied
    /// when the action finishes.
    /// </summary>
    public const string ActionBuildDirectoryName = "build";

    /// <summary>
    /// Name of the directory an action's persisted outputs are kept in. Gitignored, and what
    /// survives a run.
    /// </summary>
    public const string ActionArtifactsDirectoryName = "artifacts";

    /// <summary>Name of the configuration file.</summary>
    public const string ConfigFileName = "config.json";

    /// <summary>
    /// Where the configuration is relative to a tree's root, with a forward slash: as a copy on another machine is given
    /// it and its index names it, and as a message names it.
    /// </summary>
    public const string ConfigFileRelative = DirectoryName + "/" + ConfigFileName;

    /// <summary>Name of the run lock file.</summary>
    public const string LockFileName = "lock.json";

    /// <summary>Name of the directory holding the record of which hosts hold a copy of which worktree.</summary>
    public const string HostCopiesDirectoryName = "host-copies";

    /// <summary>The directory, in the main checkout's harness directory, that records what agents left there and no commit took (<see cref="Orchestration.AgentsWork"/>).</summary>
    public const string AgentsWorkDirectoryName = "agents-work";

    /// <summary>Name of the directory holding each leg's recorded verdicts of its mutation arms.</summary>
    public const string MutationRecordDirectoryName = "mutation-record";

    /// <summary>
    /// Where a file on its way into this machine's tree is kept in pieces until the whole of it has arrived: a directory for
    /// each file, named by the hash of its path, removed once the file is placed.
    /// </summary>
    public const string SyncPiecesDirectoryName = "sync-pieces";

    /// <summary>
    /// The directory, under <see cref="DirectoryName"/> in every tree, of what each build of a leg there said of what it made
    /// as it ended, by its build directory and its project (<see cref="Build.MSBuildWitness"/>): the tool's own state, which
    /// the leg's isolated work cannot write - never the build directory, which it can - so the tests a build made, the work's
    /// own code, cannot rewrite what they are held to. It ignores itself (<see cref="SelfIgnoreRule"/>).
    /// </summary>
    public const string BuildsSaidDirectoryName = "builds-said";

    /// <summary>
    /// Name of the directory a checkout's own codebase graph is kept in, under <see cref="DirectoryName"/> of the tree it is
    /// of: the graph <c>query-codebase-graph</c> answers from where it is given no run (<see cref="Codebase.CheckoutGraph"/>).
    /// It ignores itself (<see cref="CodebaseGraphIgnoreFile"/>).
    /// </summary>
    public const string CodebaseGraphDirectoryName = Orchestration.OrchestratorLayout.GraphDirectoryName;

    /// <summary>
    /// Name of the directory a mutation worker keeps the dependency sources its leg's own build fetched in, one
    /// directory to each: never carried by a sync, nor deleted by one, nor removed by a build from clean.
    /// </summary>
    public const string DependencySourcesDirectoryName = "deps";

    /// <summary>
    /// Where one run of an action writes while it runs, relative to a tree root.
    /// </summary>
    /// <param name="actionDirectory">The action's own directory, relative to the actions directory.</param>
    /// <param name="runId">The run this work belongs to.</param>
    /// <param name="leg">The leg doing it.</param>
    /// <remarks>
    /// Keyed by the run <em>and the leg</em>, never written into directly, and laid out exactly as
    /// this run's logs are. One run places many legs and they share its id, so keyed by the run
    /// alone two legs running one action on one machine would write into one directory and each
    /// would measure what the other left behind — which is the collision this keying exists to
    /// prevent, not an instance of it.
    /// </remarks>
    public static string ActionBuildRelative(string actionDirectory, string runId, string leg)
        => ActionScratchRelative(actionDirectory, ActionBuildDirectoryName, runId, leg);

    /// <summary>
    /// Where one run of an action's persisted outputs are kept, relative to a tree root.
    /// </summary>
    /// <param name="actionDirectory">The action's own directory, relative to the actions directory.</param>
    /// <param name="runId">The run this work belongs to.</param>
    /// <param name="leg">The leg doing it.</param>
    public static string ActionArtifactsRelative(string actionDirectory, string runId, string leg)
        => ActionScratchRelative(actionDirectory, ActionArtifactsDirectoryName, runId, leg);

    /// <summary>
    /// The ignore rule that keeps every action's <paramref name="kind"/> directory out of git, at
    /// whatever depth the action is grouped.
    /// </summary>
    /// <param name="kind"><see cref="ActionBuildDirectoryName"/> or <see cref="ActionArtifactsDirectoryName"/>.</param>
    /// <remarks>
    /// Spelled here once, for init to write and for a run that finds it missing to quote, so the line
    /// somebody is told to add is exactly the line init would have added.
    /// </remarks>
    public static string ActionScratchIgnoreRule(string kind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        return $"/{RunnerActionsDirectoryRelative}/**/{kind}/";
    }

    /// <summary>One of an action's two run-keyed directories, relative to a tree root.</summary>
    private static string ActionScratchRelative(string actionDirectory, string kind, string runId, string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        return Path.Combine(RunnerActionDirectoryRelative(actionDirectory), kind, runId, leg);
    }

    /// <summary>Placeholder that keeps an otherwise-ignored directory in git.</summary>
    public const string GitKeepFileName = ".gitkeep";

    /// <summary>The directory at the root of a tree where every orchestrator keeps what it holds.</summary>
    public const string OrchestratorsDirectoryName = ".orchestrators";

    /// <summary>
    /// The directory, in each orchestrator's under the orchestrators', where every temporary directory a run's step launches
    /// and their children keep is put away with its records - a reporter's or an analyst's, whose ground names no run's
    /// directory, lies in its call's own directory instead: one directory for each launch, made with it and held for the
    /// run's life, and taken away whole with the run's directory - so a run's temp never lands in the user's own places,
    /// and all of it is there to be looked at for as long as the run is.
    /// </summary>
    public const string OrchestratorTempDirectoryName = "temp";

    /// <summary>
    /// The directory, in each orchestrator's under the orchestrators', where a run's artifacts are kept: made with the
    /// run, held for its life - read and copied wherever they are asked for while it runs - and taken away with the
    /// run's directory, which is the whole of the mechanism: what a run keeps as artifacts is in its directory until it
    /// goes, so copying them elsewhere is copying a directory that is there.
    /// </summary>
    public const string OrchestratorArtifactsDirectoryName = "artifacts";

    /// <summary>
    /// The directory, in each orchestrator's under the orchestrators', where a run keeps the files its own inputs of the
    /// kind <c>file</c> were given: made with the run, each file copied there as the run starts and kept for its life - so
    /// every step of every session reads what the run was started with, whatever became of the person's file since, and
    /// every agent of the run reads it, wherever its own tree was cut from - and taken away with the run's directory.
    /// </summary>
    public const string OrchestratorInputsDirectoryName = "inputs";

    /// <summary>
    /// The directory at the root of a tree where its mutation workers are kept: each a copy of the tree a sweep of one of
    /// its legs made, <c>&lt;tree&gt;/.m/&lt;key&gt;&lt;mark&gt;-&lt;n&gt;</c>, which goes with the tree.
    /// </summary>
    /// <remarks>
    /// Two characters: a worker is a second tree, built as deep as the first, so on a machine whose paths are bounded
    /// every character its path adds is one the tree's own path must leave free. A consumer's mutant path, kept under
    /// <see cref="FormerMutationsDirectoryName"/> and built in a directory named by the variant, came to 277 characters.
    /// </remarks>
    public const string MutationsDirectoryName = ".m";

    /// <summary>
    /// The directory at the root of a tree where an earlier version of this tool kept the tree's mutation workers,
    /// <c>&lt;tree&gt;/.mutations/&lt;key&gt;&lt;mark&gt;-&lt;n&gt;</c>: read for ever, and never made. What that version left
    /// there are former workers, each a repository of its own: <c>init</c> keeps the directory out of git whole, so none
    /// reads as untracked work; no sync carries it or deletes it in a copy; no agent writes there; and
    /// <c>clean --former-workers</c>, and whatever removes a tree, removes the workers in it, a claim that version's sweep
    /// still holds keeping one.
    /// </summary>
    public const string FormerMutationsDirectoryName = ".mutations";

    /// <summary>
    /// The directory at the root of a tree where the tree's own copies are kept,
    /// <c>&lt;tree&gt;/.legs/&lt;key&gt;</c>, which goes with the tree.
    /// </summary>
    public const string LegsDirectoryName = ".legs";

    /// <summary>
    /// The directory at the root of a tree where its side-tasks are kept, one directory each: an agent outside every
    /// workflow, a conversation between a person and one agent over the main tree (<c>&lt;tree&gt;/.side-tasks/&lt;task&gt;</c>),
    /// which goes with the tree.
    /// </summary>
    public const string SideTasksDirectoryName = ".side-tasks";

    /// <summary>
    /// The directory at the root of the main checkout where every file an agent downloads is kept, a directory for each run
    /// and each side-task (<see cref="RunDownloads"/>). It outlives the worktree of the agent that asked, and the
    /// run: deleting a run leaves its downloads, which a person may want.
    /// </summary>
    public const string DownloadsDirectoryName = ".downloads";

    /// <summary>
    /// The directories at the root of a tree whose contents git ignores while a <see cref="GitKeepFileName"/> keeps
    /// each in git, relative to the root with forward separators: where worktrees are made, where orchestrators keep
    /// what they hold, where its side-tasks keep their records, where what agents download is kept, and where the tree's own
    /// copies are kept - its mutation workers, and the copies its legs work in. A clone then arrives with each in place, and nothing made in them is
    /// ever committed.
    /// </summary>
    /// <param name="worktreesRoot">The configured worktrees root.</param>
    public static IReadOnlyList<string> RootSlots(string worktreesRoot)
    {
        ArgumentNullException.ThrowIfNull(worktreesRoot);

        return [.. new[] { PathPatterns.Normalize(worktreesRoot) }.Concat(NamedRootSlots).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The root slots (<see cref="RootSlots"/>) the layout names itself - every one but the worktrees root, which the
    /// configuration places: what orchestrators and side-tasks keep, what agents download, and the tree's own copies. The one list each reader
    /// of them is made from, so a slot the layout gains joins every one of them - the never-transfer floor among them -
    /// the day it is added.
    /// </summary>
    public static IReadOnlyList<string> NamedRootSlots { get; } = [OrchestratorsDirectoryName, MutationsDirectoryName, LegsDirectoryName, SideTasksDirectoryName, DownloadsDirectoryName];

    /// <summary>
    /// The directories at the root of a tree an earlier version of this tool kept copies in, under a name the layout no
    /// longer makes (<see cref="FormerMutationsDirectoryName"/>): never a root slot - no placeholder, nothing made there -
    /// and still the tool's own wherever a tree holds one. <c>init</c> keeps each out of git whole, the never-transfer
    /// floor holds each, and each is among the tool's state (<see cref="StatePaths"/>).
    /// </summary>
    public static IReadOnlyList<string> FormerRootSlots { get; } = [FormerMutationsDirectoryName];

    /// <summary>
    /// The credential slots that hold connection data, relative to the harness directory: one
    /// directory per ssh host and one per WSL distribution. With <see cref="ValueSlots"/>, the one
    /// list of the credential slots, which every list naming them is made from.
    /// </summary>
    private static readonly string[] ConnectionDataSlots = [SshItemsDirectoryName, WslDistrosDirectoryName];

    /// <summary>
    /// The credential slots that hold values, relative to the harness directory with forward
    /// separators: the runner's two, and the agent clients' key slot.
    /// </summary>
    private static readonly string[] ValueSlots =
    [
        RunnerDirectoryName + "/" + RunnerEnvDirectoryName,
        RunnerDirectoryName + "/" + RunnerSecretsDirectoryName,
        WorkflowsDirectoryName + "/" + WorkflowsEnvSlotName,
    ];

    /// <summary>
    /// The credential slots, relative to a tree's root with forward separators: the two
    /// connection-data slots, the runner's two value slots, and the agent clients' key slot. What
    /// each holds is gitignored, so a worktree holds none of it and each slot is named as a path
    /// the tree's movers never take: the ignore block is a rule a repository can edit away, and a
    /// planted <c>.env</c> folded back could redirect a key. <c>init</c> writes its ignore rules from
    /// this list, and its placeholders are among <see cref="PlaceholderDirectories"/>.
    /// </summary>
    public static IReadOnlyList<string> SecretSlots { get; } =
        [.. ConnectionDataSlots.Concat(ValueSlots).Select(slot => DirectoryName + "/" + slot)];

    /// <summary>
    /// Every credential slot (<see cref="SecretSlots"/>) as an absolute directory of <paramref name="mainCheckout"/>, where
    /// what each holds is read from whichever tree asks: the places no action of any agent reaches. The one list an
    /// agent's ground is given, so a slot the layout gains is guarded the day it is added.
    /// </summary>
    /// <param name="mainCheckout">The main checkout's root.</param>
    public static IReadOnlyList<string> SecretSlotDirectoriesUnder(string mainCheckout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        return [.. SecretSlots.Select(slot => Path.Combine(mainCheckout, slot.Replace('/', Path.DirectorySeparatorChar)))];
    }

    /// <summary>
    /// Where the tool's own state is, relative to a tree's root with forward separators: the root
    /// slots (<see cref="RootSlots"/>), the former ones (<see cref="FormerRootSlots"/>), and what it keeps under the
    /// harness directory - its runs,
    /// its hosts' copies record, its mutation record, a worker's dependency sources, the pieces of a
    /// file a sync is bringing in, what its builds said, the checkout's own codebase graph, the run lock and a synced copy's marker. One list, from the names this layout already holds, so whatever
    /// refuses a write to the tool's own state reads the layout and not a list of its own: a place
    /// the layout gains joins this the day it is added.
    /// </summary>
    /// <param name="worktreesRoot">The configured worktrees root.</param>
    /// <seealso cref="StatePathsUnder"/>
    public static IReadOnlyList<string> StatePaths(string worktreesRoot)
    {
        ArgumentNullException.ThrowIfNull(worktreesRoot);

        return
        [
            .. RootSlots(worktreesRoot),
            .. FormerRootSlots,
            RunsDirectoryRelative,
            HostCopiesDirectoryRelative,
            AgentsWorkDirectoryRelative,
            MutationRecordDirectoryRelative,
            DependencySourcesDirectoryRelative,
            SyncPiecesDirectoryRelative,
            BuildsSaidDirectoryRelative,
            CodebaseGraphDirectoryRelative,
            .. StateFileNames.Select(name => DirectoryName + "/" + name),
        ];
    }

    /// <summary>
    /// The state paths (<see cref="StatePaths"/>) that are files, by their names: the run lock and a synced copy's
    /// marker, the files the tool keeps in its directory itself. What this build keeps beside each, which a released build
    /// never reads - the systems of the lock's holders, the origin of the marker's tree - lies in the sync pieces directory
    /// (<see cref="Execution.BesideRecord.FileOf"/>), a state path whose whole every release's managed block ignores. Every
    /// other state path is a directory.
    /// </summary>
    public static IReadOnlyList<string> StateFileNames { get; } = [LockFileName, SyncedCopyMarkerName];

    /// <summary>
    /// The tool's own state (<see cref="StatePaths"/>) under one tree an agent works over: each place joined to
    /// <paramref name="tree"/> - a worktrees root configured outside it standing as configured - each once, by the one rule
    /// of whether two paths are one place (<see cref="FileSystem.PathCase.Comparer"/>), so a configured root spelt
    /// as a slot in another case is a place of its own where the system tells the two apart. The one list a step's ground
    /// and a side-task's guard, so neither reads the tree itself as state.
    /// </summary>
    /// <param name="tree">The tree's root.</param>
    /// <param name="worktreesRoot">The configured worktrees root.</param>
    public static IReadOnlyList<string> StatePathsUnder(string tree, string worktreesRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return [.. StatePaths(worktreesRoot).Select(path => Path.Combine(tree, path)).Distinct(FileSystem.PathCase.Comparer)];
    }

    /// <summary>
    /// Where the copy kept under <paramref name="name"/> in the slot <paramref name="slot"/> of <paramref name="tree"/>
    /// is: <c>&lt;tree&gt;/&lt;slot&gt;/&lt;name&gt;</c>, joined by the separator the tree's own path is spelt with, so a
    /// tree another machine keeps names its copies as that machine spells a path.
    /// </summary>
    /// <param name="tree">The tree, as the machine that keeps it spells it.</param>
    /// <param name="slot">
    /// The slot: <see cref="MutationsDirectoryName"/> or <see cref="LegsDirectoryName"/> - or the build root of a mutation
    /// worker, whose build directory is joined as a copy in a slot is (<see cref="Mutations.WorkerFamily.BuildDirectoryOf"/>).
    /// </param>
    /// <param name="name">The name the copy is kept under there.</param>
    public static string InSlot(string tree, string slot, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(slot);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var root = tree.TrimEnd('/', '\\');
        var separator = root.Contains('/', StringComparison.Ordinal) ? '/'
            : root.Contains('\\', StringComparison.Ordinal) ? '\\'
            : Path.DirectorySeparatorChar;

        return root + separator + slot + separator + name;
    }

    /// <summary>
    /// The directories under <see cref="DirectoryName"/> that carry a <see cref="GitKeepFileName"/>,
    /// relative to it with this machine's separator: the two connection-data slots, the actions,
    /// the two value slots and the agent clients' key slot - every credential slot of
    /// <see cref="SecretSlots"/>, and the actions directory among them.
    /// </summary>
    /// <remarks>
    /// Every tree tracks them, a worktree's included, so a clone of any branch arrives with each
    /// directory in place. What the ignored ones hold is read from the main checkout whichever tree
    /// asks: <see cref="SshItemsDirectory"/> and the others resolve there.
    /// </remarks>
    public static IReadOnlyList<string> PlaceholderDirectories { get; } =
    [
        .. ConnectionDataSlots,
        Path.Combine(RunnerDirectoryName, RunnerActionsDirectoryName),
        .. ValueSlots.Select(slot => slot.Replace('/', Path.DirectorySeparatorChar)),
    ];

    /// <summary>
    /// Whether the command is running inside a linked worktree.
    /// </summary>
    /// <param name="platform">
    /// Supplies how paths compare. Hardcoding case-insensitivity here would report
    /// two genuinely different directories on Linux as the same tree.
    /// </param>
    public bool IsWorktree(Platform.IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);

        return !string.Equals(
            Path.TrimEndingDirectorySeparator(RepositoryRoot),
            Path.TrimEndingDirectorySeparator(MainCheckoutRoot),
            platform.PathComparison);
    }

    /// <summary>The harness directory of the tree being acted on.</summary>
    public string HarnessDirectory => Path.Combine(RepositoryRoot, DirectoryName);

    /// <summary>
    /// Configuration file of the tree being acted on. Tracked by git.
    /// </summary>
    /// <remarks>
    /// The one every command reads, a worktree's included: a branch may change its own
    /// configuration, and each runs what its own tree says. Only a worktree whose branch has none
    /// falls back to the main checkout's, and is warned that it does.
    /// </remarks>
    public string ConfigFile => Path.Combine(HarnessDirectory, ConfigFileName);

    /// <summary>
    /// The harness directory of the main checkout. Gitignored state lives here and
    /// nowhere else: a worktree's checkout contains the tracked parts of
    /// <c>.harness-config</c> but never the ignored ones.
    /// </summary>
    public string MainHarnessDirectory => Path.Combine(MainCheckoutRoot, DirectoryName);

    /// <summary>
    /// Where every orchestrator keeps what it holds: in the main checkout, whichever tree asks, as the worktrees its
    /// agents work in belong to the main checkout.
    /// </summary>
    public string OrchestratorsDirectory => Path.Combine(MainCheckoutRoot, OrchestratorsDirectoryName);

    /// <summary>
    /// Where the repository's side-tasks keep their records: in the main checkout, whichever tree asks, as a side-task
    /// works over the main tree itself.
    /// </summary>
    public string SideTasksDirectory => Path.Combine(MainCheckoutRoot, SideTasksDirectoryName);

    /// <summary>
    /// Worktrees live under the main checkout, never under another worktree, so
    /// running <c>create-worktree</c> from inside a worktree cannot nest them.
    /// </summary>
    /// <remarks>
    /// The default root. A configuration naming its own is resolved by
    /// <see cref="WorktreesDirectoryUnder"/>, which every command uses: the root spends path budget
    /// before a worktree's own name, and on Windows the difference decides whether any name fits.
    /// </remarks>
    public string WorktreesDirectory => Path.Combine(MainHarnessDirectory, WorktreesDirectoryName);

    /// <summary>
    /// The worktrees root a configuration declares, resolved against the main checkout, and held as a ceiling git never looks above from
    /// a tree beneath it (<see cref="Git.GitCeilings"/>): whoever finds a worktree's place finds it here.
    /// </summary>
    /// <param name="root">The configured root, relative to the main checkout.</param>
    public string WorktreesDirectoryUnder(string root) => Git.GitCeilings.Holding(WorktreesRootAt(root));

    /// <summary>Where <paramref name="root"/> is, as <see cref="WorktreesDirectoryUnder"/> resolves it, and nothing held: for the one look that decides whether a start may stand there (<see cref="WorktreeStart"/>).</summary>
    /// <param name="root">The configured root, relative to the main checkout.</param>
    internal string WorktreesRootAt(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        // Read as the configuration reads every path it writes (PathPatterns.Slashed), as the check of it at load and the
        // floor a tree never moves read it.
        return Path.GetFullPath(Path.Combine(MainCheckoutRoot, PathPatterns.Slashed(root)));
    }

    /// <summary>
    /// The ssh items directory, resolved against the main checkout because the connection data it
    /// holds is gitignored and therefore absent from every worktree's checkout.
    /// </summary>
    public string SshItemsDirectory => Path.Combine(MainHarnessDirectory, SshItemsDirectoryName);

    /// <summary>
    /// The marker a sync leaves here when this tree is the copy of one it made on a host, rather than a
    /// checkout somebody works in.
    /// </summary>
    /// <remarks>
    /// Read to tell the two apart where what is missing from a tree is missing by design. Connection data is
    /// gitignored and never synced, so a copy on a host holds none: what reads as a setup step left undone in a
    /// checkout is the arrangement working as intended in a copy.
    /// </remarks>
    public string SyncedCopyMarkerFile => SyncedCopyMarkerIn(MainCheckoutRoot);

    /// <summary>The marker a sync leaves in the copy at <paramref name="root"/>, where it is (<see cref="SyncedCopyMarkerRelative"/>).</summary>
    /// <param name="root">The copy's root, as this machine spells it.</param>
    public static string SyncedCopyMarkerIn(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        return Path.Combine([root, .. SyncedCopyMarkerRelative.Split('/')]);
    }

    /// <summary>
    /// Whether <paramref name="directory"/>, held, carries the marker a sync leaves in a copy (<see cref="SyncedCopyMarkerRelative"/>),
    /// each name on the way to it asked of the directory that holds it, so none is gone through that is a link by then.
    /// </summary>
    /// <param name="directory">The directory, held as itself.</param>
    internal static bool HoldsACopysMarker(FileSystem.HeldDirectory directory)
    {
        ArgumentNullException.ThrowIfNull(directory);

        if (directory.KindOf(DirectoryName) != FileSystem.PathKind.Directory)
        {
            return false;
        }

        using var own = directory.Below(DirectoryName, make: false);

        return own.KindOf(SyncedCopyMarkerName) != FileSystem.PathKind.None;
    }

    /// <summary>The WSL distributions directory, resolved against the main checkout for the same reason.</summary>
    public string WslDistrosDirectory => Path.Combine(MainHarnessDirectory, WslDistrosDirectoryName);

    /// <summary>
    /// The agent clients' credential slot, resolved against the main checkout: its contents are
    /// gitignored, so a worktree holds none of them, and a key a machine is given is one every tree
    /// of that repository on it can use.
    /// </summary>
    public string WorkflowsEnvSlot => Path.Combine(
        MainHarnessDirectory,
        WorkflowsDirectoryName,
        WorkflowsEnvSlotName);

    /// <summary>One ssh host's directory, holding its <c>.env</c>, its key and its known hosts.</summary>
    /// <param name="item">The item name, as <c>sshItems</c> declares it.</param>
    public string SshItemDirectory(string item) => Path.Combine(SshItemsDirectory, item);

    /// <summary>One WSL distribution's directory, holding its <c>.env</c>.</summary>
    /// <param name="item">The distribution name, as <c>wslDistros</c> declares it.</param>
    public string WslDistroDirectory(string item) => Path.Combine(WslDistrosDirectory, item);

    /// <summary>The runner directory of the tree being acted on: action files, and the values they read.</summary>
    /// <remarks>
    /// Resolved against the tree rather than the main checkout: action files are tracked, so a
    /// worktree has its own, and a runner must act on the tree it was asked about.
    /// </remarks>
    public string RunnerDirectory => Path.Combine(HarnessDirectory, RunnerDirectoryName);

    /// <summary>Where a runner's action directories live. Tracked by git.</summary>
    public string RunnerActionsDirectory => Path.Combine(RunnerDirectory, RunnerActionsDirectoryName);

    /// <summary>
    /// Where the workflow definition directories live, in the tree being acted on. Tracked by git, so
    /// a worktree has its own, as it has its own configuration.
    /// </summary>
    public string WorkflowsDirectory => Path.Combine(HarnessDirectory, WorkflowsDirectoryName);

    /// <summary>
    /// One workflow's own directory, holding its definition file and everything that file names -
    /// its agent files, its prompts, its schemas, its bar.
    /// </summary>
    /// <param name="name">The workflow's name, as <c>workflows</c> declares it.</param>
    public string WorkflowDirectory(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return Path.Combine(WorkflowsDirectory, name);
    }

    /// <summary>One workflow's definition file, inside its own directory and named after it.</summary>
    /// <param name="name">The workflow's name, as <c>workflows</c> declares it.</param>
    public string WorkflowFile(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return Path.Combine(WorkflowDirectory(name), name + WorkflowFileExtension);
    }

    /// <summary>
    /// One workflow's directory, relative to a tree root, with forward separators: the form a message
    /// names it in and a definition's paths are checked against.
    /// </summary>
    /// <param name="name">The workflow's name, as <c>workflows</c> declares it.</param>
    public static string WorkflowDirectoryRelative(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return $"{WorkflowsDirectoryRelative}/{name}";
    }

    /// <summary>
    /// One action's own directory, holding its file and everything that file runs, relative to a
    /// tree root.
    /// </summary>
    /// <remarks>
    /// Relative on purpose. A step that runs in its action's directory is resolved against the leg's
    /// own tree, which is a worktree whenever the leg names one; an absolute path built here would
    /// be the tree the command was typed in, and every leg on a worktree would run the wrong copy.
    /// </remarks>
    /// <param name="name">The action's directory name.</param>
    public static string RunnerActionDirectoryRelative(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return Path.Combine(DirectoryName, RunnerDirectoryName, RunnerActionsDirectoryName, name);
    }

    /// <summary>The harness directory, relative to a tree root.</summary>
    public static string HarnessDirectoryRelative => DirectoryName;

    /// <summary>The runner directory, relative to a tree root, with forward separators.</summary>
    public const string RunnerDirectoryRelative = DirectoryName + "/" + RunnerDirectoryName;

    /// <summary>
    /// The actions directory, relative to a tree root, with forward separators: how a sync, an ignore
    /// rule and a message name it, whichever machine reads it.
    /// </summary>
    public const string RunnerActionsDirectoryRelative = RunnerDirectoryRelative + "/" + RunnerActionsDirectoryName;

    /// <summary>The runs directory, relative to a tree root, with forward separators.</summary>
    public const string RunsDirectoryRelative = DirectoryName + "/" + RunsDirectoryName;

    /// <summary>
    /// The workflows directory, relative to a tree root, with forward separators: how a message and a
    /// refusal name it, whichever machine reads it.
    /// </summary>
    public const string WorkflowsDirectoryRelative = DirectoryName + "/" + WorkflowsDirectoryName;

    /// <summary>
    /// The agent clients' credential slot, relative to a tree root, with forward separators: how the
    /// layout topic spells it, whichever machine reads it.
    /// </summary>
    public const string WorkflowsEnvSlotRelative = WorkflowsDirectoryRelative + "/" + WorkflowsEnvSlotName;

    /// <summary>The host copies' record directory, relative to the main checkout's root, with forward separators.</summary>
    public const string HostCopiesDirectoryRelative = DirectoryName + "/" + HostCopiesDirectoryName;

    /// <summary>The records of agents' work in the main checkout, relative to its root, with forward separators.</summary>
    public const string AgentsWorkDirectoryRelative = DirectoryName + "/" + AgentsWorkDirectoryName;

    /// <summary>The record of mutation verdicts, relative to the main checkout's root, with forward separators.</summary>
    public const string MutationRecordDirectoryRelative = DirectoryName + "/" + MutationRecordDirectoryName;

    /// <summary>A mutation worker's dependency sources directory, relative to the worker's root, with forward separators.</summary>
    public const string DependencySourcesDirectoryRelative = DirectoryName + "/" + DependencySourcesDirectoryName;

    /// <summary>Where a file on its way into a tree is kept in pieces, relative to the tree's root, with forward separators.</summary>
    public const string SyncPiecesDirectoryRelative = DirectoryName + "/" + SyncPiecesDirectoryName;

    /// <summary>The directory of what each build of a leg said as it ended (<see cref="BuildsSaidDirectoryName"/>), relative to its tree.</summary>
    public const string BuildsSaidDirectoryRelative = DirectoryName + "/" + BuildsSaidDirectoryName;

    /// <summary>The directory of a checkout's own codebase graph (<see cref="CodebaseGraphDirectoryName"/>), relative to its tree, with forward separators.</summary>
    public const string CodebaseGraphDirectoryRelative = DirectoryName + "/" + CodebaseGraphDirectoryName;

    /// <summary>
    /// Where the values actions read live, resolved against the main checkout because they are
    /// gitignored and therefore absent from a worktree's checkout.
    /// </summary>
    public string RunnerEnvDirectory
        => Path.Combine(MainHarnessDirectory, RunnerDirectoryName, RunnerEnvDirectoryName);

    /// <summary>Where the secret values actions read live, resolved against the main checkout.</summary>
    public string RunnerSecretsDirectory
        => Path.Combine(MainHarnessDirectory, RunnerDirectoryName, RunnerSecretsDirectoryName);

    /// <summary>
    /// Where a run's records live: in the tree that ran it, a worktree's own included, so a worktree
    /// reads what it judged without leaving it.
    /// </summary>
    /// <remarks>
    /// Resolved against the main checkout instead, a worktree's runs landed beside the main
    /// checkout's, where a caller confined to the worktree could not reach them. Nothing is shared
    /// across runs here: each writes only a directory named by its own id, which no other run can
    /// hold. What two runs from different trees do contend over is the lock, which stays in the main
    /// checkout (<see cref="LockFile"/>). It ignores itself (<see cref="RunsIgnoreFile"/>), so its
    /// records never show in git status, whatever the tree's own .gitignore says; no sync carries it,
    /// as none carries any of the harness's own state; and deleting a worktree deletes its records
    /// with it.
    /// </remarks>
    public string RunsDirectory => Path.Combine(HarnessDirectory, RunsDirectoryName);

    /// <summary>
    /// The ignore file the runs directory holds for itself, whose one rule, <see cref="SelfIgnoreRule"/>,
    /// keeps everything in that directory - itself included - out of git.
    /// </summary>
    /// <remarks>
    /// Written by the run about to write there, rather than left to the tree's .gitignore: a worktree
    /// of a branch that predates the harness runs on the main checkout's configuration and holds no
    /// rule for the directory, so its records showed in git status, would be committed by the next
    /// 'git add -A', and made delete-worktree refuse over the harness's own logs.
    /// </remarks>
    public string RunsIgnoreFile => Path.Combine(RunsDirectory, ".gitignore");

    /// <summary>
    /// What a directory of the harness's own state holds in its ignore file - <see cref="RunsIgnoreFile"/>,
    /// <see cref="HostCopiesIgnoreFile"/>, <see cref="MutationRecordIgnoreFile"/> or <see cref="CodebaseGraphIgnoreFile"/> - so that it keeps itself, and all it
    /// holds, out of git.
    /// </summary>
    public const string SelfIgnoreRule = "*\n";

    /// <summary>One run's directory, named by its id.</summary>
    /// <param name="runId">The run's id.</param>
    public string RunDirectory(string runId) => Path.Combine(RunsDirectory, runId);

    /// <summary>
    /// The run lock, resolved against the main checkout so that a run started from
    /// inside a worktree and one started from the root contend over the same file.
    /// </summary>
    public string LockFile => Path.Combine(MainHarnessDirectory, LockFileName);

    /// <summary>
    /// Where this machine records which hosts hold a copy of which worktree: in the main checkout, as the lock is.
    /// </summary>
    /// <remarks>
    /// One record for every tree, because a worktree's syncs write it and the command that deletes the worktree -
    /// run from any tree - reads it; and at a place no configuration moves, where the worktrees root is wherever a
    /// branch's configuration puts it, so a record kept there by one branch's sync would be missed by another's
    /// deletion. It ignores itself (<see cref="HostCopiesIgnoreFile"/>), as the runs directory does, so it never
    /// shows in git status whatever the tree's own .gitignore says, and no sync carries it.
    /// </remarks>
    public string HostCopiesDirectory => Path.Combine(MainHarnessDirectory, HostCopiesDirectoryName);

    /// <summary>The ignore file <see cref="HostCopiesDirectory"/> holds for itself: <see cref="SelfIgnoreRule"/>.</summary>
    public string HostCopiesIgnoreFile => Path.Combine(HostCopiesDirectory, ".gitignore");

    /// <summary>Where what agents left in the main checkout is recorded until a commit takes it (<see cref="Orchestration.AgentsWork"/>): in that checkout, ignoring itself, and never synced.</summary>
    public string AgentsWorkDirectory => Path.Combine(MainHarnessDirectory, AgentsWorkDirectoryName);

    /// <summary>The ignore file <see cref="AgentsWorkDirectory"/> holds for itself: <see cref="SelfIgnoreRule"/>.</summary>
    public string AgentsWorkIgnoreFile => Path.Combine(AgentsWorkDirectory, ".gitignore");

    /// <summary>
    /// Where each leg's verdicts of its mutation arms are recorded, with what each was judged on: in the main checkout, as
    /// the lock is, whichever tree swept.
    /// </summary>
    /// <remarks>
    /// One record for every tree of the repository, so an agent's sweep of its own worktree counts for the main checkout
    /// wherever nothing an arm was judged on differs, and a deleted worktree takes none of its verdicts with it. Outside
    /// every build directory, worker and host copy, so a clean, a deleted worktree and a removed copy leave it as it was.
    /// It ignores itself (<see cref="MutationRecordIgnoreFile"/>), as the runs directory does, and no sync carries it.
    /// </remarks>
    public string MutationRecordDirectory => Path.Combine(MainHarnessDirectory, MutationRecordDirectoryName);

    /// <summary>The ignore file <see cref="MutationRecordDirectory"/> holds for itself: <see cref="SelfIgnoreRule"/>.</summary>
    public string MutationRecordIgnoreFile => Path.Combine(MutationRecordDirectory, ".gitignore");

    /// <summary>
    /// The ignore file the checkout's own codebase graph's directory holds for itself: <see cref="SelfIgnoreRule"/>. The graph
    /// is the acted-on tree's, a worktree's its own, as each checkout holds files of its own; it goes with the tree.
    /// </summary>
    public string CodebaseGraphIgnoreFile => Path.Combine(HarnessDirectory, CodebaseGraphDirectoryName, ".gitignore");

    /// <summary>
    /// Directory of one named worktree under the default root. Callers validate the name first; the
    /// worktree service also checks containment before it deletes anything beneath this path.
    /// </summary>
    public string WorktreePath(string name) => Path.Combine(WorktreesDirectory, name);

    /// <summary>Directory of one named worktree under a configured root.</summary>
    /// <param name="root">The configured worktrees root, relative to the main checkout.</param>
    /// <param name="name">The worktree's name, already validated by the caller.</param>
    public string WorktreePathUnder(string root, string name)
        => Path.Combine(WorktreesDirectoryUnder(root), name);
}
