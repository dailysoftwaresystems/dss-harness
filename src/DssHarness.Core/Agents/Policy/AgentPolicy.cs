using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;
using DssHarness.Core.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The one evaluator of what an agent may do, the same on every client: everything is allowed
/// except the places no agent reaches and the restrictions - which only ever refuse, from every
/// source at once, and never remove one another's.
/// </summary>
/// <remarks>
/// <para>
/// Asked of every action an agent asks for - a read, a search, a write, a page - and answered
/// <see cref="AgentPolicyAnswer.Allow"/> with the input as asked or a denial with the rule and the
/// reason, which the model reads. Where the evaluator cannot decide, it denies: a call this tool
/// cannot decide never runs, so nothing runs while the host that would answer is silent or gone -
/// the client that waits for this answer holds every action behind it.
/// </para>
/// <para>
/// A path is decided as asked and as resolved, each spelled whole first - a home (<c>~</c>,
/// <c>$HOME</c>) expanded, and on Windows a device prefix (<c>\\?\</c>) dropped and a shell's
/// spelling of a drive (<c>/c/x</c>) read as the drive and as the directory it also names, a
/// decision holding for both - and a refusal's places are
/// compared without regard to case on every system, each spelled whole as the runtime spells a
/// full path - on Windows each short name (<c>HARNES~1</c>) given as the long name it stands for -
/// so no spelling a file system finds the place by reaches past one. What a refusal allows - a writable root, the step's <c>writes</c> -
/// compares as the platform compares names.
/// </para>
/// <para>
/// Said in help, and true: this is policy, not a sandbox. It decides what a call names, never what
/// a program the leg tools run reads by itself - the repository's own code, which opens files as the
/// user it runs as; what no file tool of an agent reads or writes is the slot itself, in any root.
/// </para>
/// </remarks>
public sealed partial class AgentPolicy
{
    /// <summary>
    /// Git's state-writing verbs: the verbs that move a worktree's HEAD or write what the repository holds beside it - its
    /// refs and the store that holds them, objects, configuration, remotes and worktrees, its experimental history
    /// rewriters (<c>history</c>, <c>replay</c>) among them - each classed by what it opens among the git verb classes
    /// (<see cref="GitTreeWriters"/>, <see cref="GitTreelessVerbs"/>).
    /// </summary>
    public static IReadOnlyList<string> GitStateVerbs { get; } =
        ["commit", "stash", "reset", "clean", "checkout", "switch", "restore", "rebase", "merge", "cherry-pick", "revert", "pull", "push", "am", "worktree", "branch", "tag", "update-ref", "config", "gc",
         "bisect", "symbolic-ref", "filter-branch", "fast-import", "replace", "notes", "reflog", "remote", "submodule", "sparse-checkout", "read-tree", "prune", "repack", "pack-refs", "maintenance",
         "history", "replay", "refs"];

    /// <summary>
    /// git's own commands, as git 2.55 lists its builtins and its main commands (<c>git --list-cmds=builtins,main</c>) -
    /// its porcelain, its ancillary and interacting commands, its plumbing, its internal helpers and its experimental
    /// commands - with the helpers git runs under its own name: a name git runs as itself, which no alias can stand for
    /// (git passes over an alias of one of its own names); every verb of the git verb classes is one of them. The list is
    /// this tool's own rather than asked of a git: git's listing of its commands is internal to git and no stable
    /// interface. A command a later git adds is none of them until it is named here.
    /// </summary>
    public static IReadOnlyList<string> GitCommands { get; } =
    [
        "add", "am", "annotate", "apply", "archimport", "archive", "backfill", "bisect", "blame", "branch", "bugreport", "bundle",
        "cat-file", "check-attr", "check-ignore", "check-mailmap", "check-ref-format", "checkout", "checkout--worker", "checkout-index",
        "cherry", "cherry-pick", "citool", "clean", "clone", "column", "commit", "commit-graph", "commit-tree", "config",
        "count-objects", "credential", "credential-cache", "credential-cache--daemon", "credential-store", "cvsexportcommit",
        "credential-wincred", "cvsimport", "cvsserver", "daemon", "describe", "diagnose", "diff", "diff-files", "diff-index", "diff-pairs", "diff-tree",
        "difftool", "difftool--helper", "fast-export", "fast-import", "fetch", "fetch-pack", "filter-branch", "fmt-merge-msg",
        "for-each-ref", "for-each-repo", "format-patch", "format-rev", "fsck", "fsck-objects", "fsmonitor--daemon", "gc", "get-tar-commit-id",
        "gitk", "gitweb", "grep", "gui", "gui--askpass", "gui--askyesno", "hash-object", "help", "history", "hook", "http-backend", "http-fetch", "http-push",
        "imap-send", "index-pack", "init", "init-db", "instaweb", "interpret-trailers", "last-modified", "log", "ls-files",
        "ls-remote", "ls-tree", "mailinfo", "mailsplit", "maintenance", "merge", "merge-base", "merge-file", "merge-index",
        "merge-octopus", "merge-one-file", "merge-ours", "merge-recursive", "merge-recursive-ours", "merge-recursive-theirs",
        "merge-resolve", "merge-subtree", "merge-tree", "mergetool", "mergetool--lib", "mktag", "mktree", "multi-pack-index", "mv",
        "name-rev", "notes", "p4", "pack-objects", "pack-redundant", "pack-refs", "patch-id", "pickaxe", "prune", "prune-packed", "pull",
        "push", "quiltimport", "range-diff", "read-tree", "rebase", "receive-pack", "reflog", "refs", "remote", "remote-ext",
        "remote-fd", "remote-ftp", "remote-ftps", "remote-http", "remote-https", "repack", "replace", "replay", "repo",
        "request-pull", "rerere", "reset", "restore", "rev-list", "rev-parse", "revert", "rm", "scalar", "send-email", "send-pack",
        "sh-i18n", "sh-i18n--envsubst", "sh-setup", "shell", "shortlog", "show", "show-branch", "show-index", "show-ref",
        "sparse-checkout", "stage", "stash", "status", "stripspace", "submodule", "submodule--helper", "subtree", "survey", "svn",
        "switch", "symbolic-ref", "tag", "unpack-file", "unpack-objects", "update-index", "update-ref", "update-server-info",
        "upload-archive", "upload-archive--writer", "upload-pack", "url-parse", "var", "verify-commit", "verify-pack", "verify-tag", "version",
        "web--browse", "whatchanged", "worktree", "write-tree",
    ];

    /// <summary>
    /// This tool's verbs that read a credential slot or write the tool's own state or install, refused to every agent by
    /// name - a side-task's as well as a step's: each would read what no agent may, or change what the tool runs by, and
    /// inside the operating system's isolation it would fail part way or answer from what it could not read. The verbs
    /// that only read, and those that write only the tree's own files, stay open (<see cref="Runtime.HarnessReadVerbs.Served"/>
    /// and <see cref="Runtime.HarnessReadVerbs.LeftOut"/>); every verb of the tool's is one or the other, or
    /// <c>run-side-task</c>, its tests holding the lists to the tool's own commands. Each is the command's own name, as the
    /// service that serves it declares it.
    /// </summary>
    public static IReadOnlyList<string> SlotOrStateVerbs { get; } =
    [
        Commands.InitService.CommandName, Worktrees.WorktreeService.CreateCommand, Worktrees.WorktreeService.DeleteCommand,
        OrchestratorService.CreateCommand, OrchestratorService.DeleteCommand, Agents.AgentProvidersService.ListCommand,
        FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand, FlowService.AmendCommand,
        FlowService.PauseCommand, FlowService.StopCommand, FlowService.AskStatusCommand, FlowService.AskCommand,
        FlowService.AnalyzeReportCommand,
        AgentService.CreateCommand, AgentService.SeedCommand, AgentService.RefreshCommand, AgentService.RebaseCommand,
        AgentService.FoldCommand, AgentService.DeleteCommand, Legs.LegsService.CommandName, Tools.ToolProvisionService.CommandName,
        Hosts.ToolUpdateService.CommandName, Sync.SyncService.CommandName, Build.BuildService.CommandName, Testing.TestService.CommandName,
        Runners.RunnerRunService.CommandName, Mutations.MutationService.CommandName, Mutations.AffectedProof.CommandName, RunStopService.CommandName,
        CleanService.CommandName, HostExecService.CommandName, SetUps.SetUpService.UpCommand, SetUps.SetUpService.DownCommand,
        Hosts.HostAgentProtocol.CommandName, Sync.SyncServe.CommandName, Execution.HoldAwakeService.CommandName, Processes.ContainExec.CommandName,
        Processes.MxcProcessContainer.CommandName, WorkflowCacheService.CommandName,
    ];

    /// <summary>
    /// The git verbs that write its index beside its state-writing verbs (<see cref="GitStateVerbs"/>): staging, taking
    /// out, moving and the index's own plumbing - and <c>apply</c>, whose <c>--index</c> and <c>--cached</c> write it
    /// wherever they stand among its words, so the verb is held whole.
    /// </summary>
    public static IReadOnlyList<string> GitIndexVerbs { get; } = ["add", "stage", "rm", "mv", "apply", "update-index"];

    /// <summary>
    /// The git verbs of the tool's own that read the work tree - a file of it, or an ignore or attributes file git looks
    /// for there - and write neither it nor its index: the questions, which a git of the tool's asks over the mirror of a
    /// tree an isolated agent works over, never over the tree (<see cref="Git.GitMirrors"/>), so git opens no name the work
    /// could have written. Each with what it opens. With <see cref="GitTreelessReaders"/>, <see cref="GitTreelessVerbs"/>
    /// and <see cref="GitTreeWriters"/> the one classing of every verb a git of the tool's runs: a verb in none of the four
    /// is refused over such a tree. Some forms of some of them read no name of the work tree (<see cref="GitReadingForms"/>).
    /// </summary>
    public static IReadOnlyList<string> GitTreeQuestions { get; } =
    [
        "status", // every file's state, the ignore and attributes files
        "ls-files", // the tree's directories and ignore files (-o, -i), each file's state (-m)
        "diff", // the files compared, the attributes that name a diff's driver
        "diff-files", // as diff
        "diff-index", // as diff
        "blame", // the file, the attributes
        "annotate", // as blame
        "grep", // every file searched, the attributes
        "check-ignore", // the ignore files
        "check-attr", // the attributes files
        "hash-object", // the files named, from where it runs, and the attributes of a filter
        "cat-file", // the attributes, for --filters and --textconv
        "log", // the attributes a diff's driver is named by, which a rename's detection reads, and the .mailmap it reads by default
    ];

    /// <summary>
    /// The forms of a question (<see cref="GitTreeQuestions"/>) that read no name of the work tree, each verb with every
    /// option such a form is made of - besides what it names, an object, a type or a path of the index: <c>cat-file</c> with
    /// no filter, no text conversion and no mailmap, and <c>ls-files</c> listing the index alone - never by a format, whose
    /// <c>%(eolinfo:worktree)</c> opens the work tree's file. A form whose every option is
    /// among its verb's here is asked as <see cref="GitTreelessReaders"/> are; any other form is a question. An option ending
    /// in <c>=</c> stands for each that starts with it; one of those named is told by its whole word, a cluster of short
    /// options among the rest.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> GitReadingForms { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["cat-file"] =
        [
            "-t", "-s", "-e", "-p", "--batch", "--batch=", "--batch-check", "--batch-check=", "--batch-command", "--batch-command=",
            "--batch-all-objects", "--buffer", "--unordered", "-z", "-Z", "--allow-unknown-type",
        ],
        ["ls-files"] = ["-s", "--stage", "-c", "--cached", "-z", "-t", "--full-name", "--abbrev", "--abbrev=", "--deduplicate", "--sparse", "--error-unmatch"],
    };

    /// <summary>
    /// The forms of a question (<see cref="GitTreeQuestions"/>) that write objects into the repository's store, each verb
    /// with the short option that makes it write - <c>hash-object</c>'s <c>-w</c> - given whole or in a cluster of short
    /// options (where it may be another option's value, which costs only a way back that carries nothing). Over a tree an
    /// isolated agent works over such a form runs as a writer does, what it wrote carried back (<see cref="Git.GitMirrors"/>);
    /// one whose objects go to a store of the question's own writes nothing of the repository's, and is a question still.
    /// </summary>
    public static IReadOnlyDictionary<string, char> GitWritingForms { get; } = new Dictionary<string, char>(StringComparer.Ordinal)
    {
        ["hash-object"] = 'w',
    };

    /// <summary>
    /// The git verbs that open no name of the work tree and write nothing: the git directory - its objects, refs,
    /// configuration and remotes - read alone. Over a tree an isolated agent works over each is asked over the mirror of the
    /// tree's git directory (<see cref="Git.GitMirrors"/>), synced before it, and nothing is carried back. Each with what it
    /// opens.
    /// </summary>
    public static IReadOnlyList<string> GitTreelessReaders { get; } =
    [
        "version", // nothing
        "rev-parse", // the git directory, its refs
        "ls-tree", // objects
        "merge-base", // objects, refs
        "rev-list", // objects, refs
        "for-each-ref", // refs
        "count-objects", // the object store
        "ls-remote", // a remote
    ];

    /// <summary>
    /// The git verbs that open no name of the work tree of their own and may write the git directory - its objects, refs,
    /// configuration, remotes, the records of its worktrees - or what their command line names. Over a tree an isolated
    /// agent works over each runs over the mirror of the tree and its git directory as a writer does, what it did there
    /// carried back once it has run (<see cref="Git.GitMirrors"/>) - but a verb of worktrees that writes their records, run
    /// where it is asked with the tree's pinned git directories, whose records the isolation seals; <c>init</c> runs in the
    /// mirror with no git directory given, which it would take for the one it makes, the repository it made carried into the
    /// tree. Each with what it opens;
    /// every state-writing verb (<see cref="GitStateVerbs"/>) is here or among <see cref="GitTreeWriters"/>.
    /// </summary>
    public static IReadOnlyList<string> GitTreelessVerbs { get; } =
    [
        "config", // the configuration files
        "symbolic-ref", // refs
        "update-ref", // refs
        "index-pack", // the object store, the pack it is handed
        "pack-objects", // the object store
        "mktree", // objects, from its input
        "credential", // the configuration's helper, from its input
        "remote", // the configuration
        "fetch", // remotes, refs, objects
        "push", // refs, objects, a remote
        "init", // the repository it makes, where it is asked
        "worktree", // the records of the worktrees, and a tree its command line names
        "merge-file", // the three files its command line names
        "unpack-file", // objects, and a file of its own where it runs
        "branch", // refs
        "tag", // refs
        "gc", // the object store, refs
        "maintenance", // the object store, refs
        "prune", // the object store
        "repack", // the object store
        "pack-refs", // refs
        "reflog", // the logs of refs
        "refs", // refs
        "replace", // refs
        "notes", // refs, objects
        "fast-import", // objects, refs, from its input
        "replay", // objects, refs: it touches no work tree
    ];

    /// <summary>
    /// What the command line of each verb that opens no name of the work tree of its own (<see cref="GitTreelessReaders"/>,
    /// <see cref="GitTreelessVerbs"/>) names for it to open - a file it reads or writes, a repository it reaches at a path on
    /// this machine - by its forms (<see cref="GitNamedForm"/>); every other such verb names nothing it opens. A form that
    /// names nothing opens no name of the work tree, and meets the mirror of the git directories alone; one that names
    /// anything meets the sync its names need (<see cref="Git.GitMirrors"/>) - a name of the work tree met over the mirror's
    /// work tree, synced and listed as a writer's is, and one that leads out of the tree from where it is asked, or names
    /// whole a place the work writes, refused - and a verb whose every form opens a name of the work tree or makes a work tree
    /// meets it whatever it names. Each with what it names.
    /// </summary>
    public static IReadOnlyDictionary<string, GitNamedForm> GitNamingForms { get; } = new Dictionary<string, GitNamedForm>(StringComparer.Ordinal)
    {
        ["rev-parse"] = new(["--resolve-git-dir"]), // a directory it reads as a git directory
        ["ls-remote"] = new([], Operands: true, Repositories: true), // a repository at a path
        ["config"] = new(["--file", "-f"]), // the file it reads or writes
        ["index-pack"] = new(["-o"], Operands: true), // the pack it is handed, the index it writes
        ["pack-objects"] = new([], Operands: true), // the base of the names of the packs it writes
        ["remote"] = new([], Operands: true, Repositories: true), // a repository at a path, which it adds or reaches
        ["fetch"] = new([], Operands: true, Repositories: true), // a repository at a path
        ["push"] = new(["--repo"], Operands: true, Repositories: true), // a repository at a path
        ["init"] = new([], Always: true), // the repository it makes, where it is asked
        ["worktree"] = new([], Always: true), // a tree its command line names
        ["merge-file"] = new([], Operands: true), // the three files it merges, the first written
        ["unpack-file"] = new([], Always: true), // a file of its own where it runs
        ["maintenance"] = new(["--config-file"]), // the configuration it registers the repository in
        ["tag"] = new(["--file", "-F"]), // the file of the message
        ["notes"] = new(["--file", "-F"]), // the file of the note
        ["fast-import"] = new(["--import-marks", "--import-marks-if-exists", "--export-marks", "--export-pack-edges"], Unweighed: ["--allow-unsafe-features"]), // the files of the marks, which that option lets its input name
    };

    /// <summary>
    /// The git verbs that write the work tree, or the index from it: the verbs that write the index
    /// (<see cref="GitIndexVerbs"/>), and the state-writing verbs that move the work tree's files. Each with what it opens
    /// beyond the index.
    /// </summary>
    public static IReadOnlyList<string> GitTreeWriters { get; } =
    [
        .. GitIndexVerbs, // the files staged, taken out, moved or applied, and the attributes
        "commit", // the files, as its refresh of the index reads them; with -a or paths, the files it stages
        "checkout", // the files it writes and removes
        "checkout-index", // the files it writes, where its prefix names
        "switch", // as checkout
        "restore", // as checkout
        "reset", // the files, as its refresh of the index reads them; with --hard or --merge, the files it writes
        "clean", // the files it removes, the ignore files
        "stash", // the files it saves and writes back
        "merge", // the files it writes
        "rebase", // the files it writes
        "cherry-pick", // the files it writes
        "revert", // the files it writes
        "pull", // as merge or rebase
        "am", // the files it writes
        "bisect", // the files of each commit it checks out
        "submodule", // a submodule's files, which it checks out
        "sparse-checkout", // the files it writes and removes
        "read-tree", // the files it writes with -u
        "filter-branch", // the files it writes back at its end
        "history", // the files a rewrite of the commit checked out moves
    ];

    /// <summary>
    /// The rule git's own files are refused by as writes under the worktree rules, whatever
    /// <c>protectedPaths</c> says: a <c>.git</c>, file or directory, at any depth beneath a root and
    /// in any case - a nested repository's and a submodule's as well as the root's own.
    /// </summary>
    public const string GitsOwnRule = "Write(**/.git/**)";

    /// <summary>
    /// The files that hold the tool's own policy and what the next launch loads, refused as writes
    /// by the worktree rules: an agent does not edit its own policy or what the next launch loads.
    /// The skills directory's exception - a step whose <c>writes</c> names one skill's own directory
    /// by name - is read where the rule is matched, not written here.
    /// </summary>
    public static IReadOnlyList<string> WorktreePolicyWrites { get; } =
        [".harness-config/config.json", ".harness-config/orchestrators/**", ".harness-config/skills/**", ".harness-config/runner/**", ".claude/settings*.json", ".mcp.json"];

    /// <summary>
    /// Claude Code's protected paths as its documentation gives them for the oldest version this
    /// tool takes, written out once as rules: the directories and files it guards, refused on every
    /// client, so a role is not stopped on one where it passes on another. Printed by
    /// <c>help agent-clients</c> and pinned by a test, so a change in it is a change someone made.
    /// <c>agentPolicy.protectedPaths: false</c> takes this tool's refusal away; Claude Code's own
    /// guard stays Claude Code's.
    /// </summary>
    public static IReadOnlyList<string> ProtectedPathRules { get; } =
        [
            ".git/**", ".config/git/**", ".claude/**", ".vscode/**", ".idea/**", ".husky/**", ".cargo/**",
            ".devcontainer/**", ".yarn/**", ".mvn/**", ".ssh/**", ".mcp.json", ".claude.json",
            ".bashrc", ".bash_profile", ".profile", ".zshrc", ".zprofile", ".zshenv", ".config/fish/config.fish",
            "package.json", "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb",
            "Cargo.toml", "Cargo.lock", "go.mod", "go.sum", "pom.xml", "requirements.txt", "pyproject.toml",
            "Gemfile", "Gemfile.lock", "composer.json", "composer.lock",
        ];

    /// <summary>
    /// How a refusal's places compare: without regard to case on every system, for a file system
    /// that folds case - Windows', macOS's by default, a folded directory on Linux - finds the place
    /// by any spelling, and a refusal that misses one is no refusal.
    /// </summary>
    private const StringComparison Refusals = StringComparison.OrdinalIgnoreCase;

    private readonly IFileSystem _fileSystem;
    private readonly IHostPlatform _platform;
    private readonly AgentPolicyGround _ground;
    private readonly IReadOnlyList<string> _readRoots;
    private readonly IReadOnlyList<string> _writableRoots;
    private readonly IReadOnlyList<string> _refusalReadRoots;
    private readonly IReadOnlyList<string> _allRoots;
    private readonly IReadOnlyList<Unreachable> _unreachable;
    private readonly IReadOnlyList<string> _state;
    private readonly IReadOnlyList<(AgentRule Rule, AgentRestriction Declared)> _rules;
    private readonly IReadOnlyList<string> _webDomains;
    private readonly IReadOnlyList<(GlobPattern Pattern, string Text)> _writes;
    private readonly IReadOnlyList<(GlobPattern Pattern, string Text)> _worktreePolicyWrites;
    private readonly IReadOnlyList<(GlobPattern Pattern, string Text)> _protectedPaths;
    private readonly string _workingRoot;
    private readonly string? _reporterRoot;
    private readonly string? _resolvedReporterRoot;
    private readonly IReadOnlyList<string> _gitTrees;
    private readonly IReadOnlyCollection<string> _guardedNames;

    /// <summary>
    /// Reads the ground once: its roots and the places no action reaches resolved, its restrictions
    /// parsed - a restriction that does not read refuses the agent the policy is for, where it is
    /// built, not the action that first met it, and so does a root or a place that cannot be
    /// resolved.
    /// </summary>
    public AgentPolicy(IFileSystem fileSystem, IHostPlatform platform, AgentPolicyGround ground)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(ground);

        _fileSystem = fileSystem;
        _platform = platform;
        _ground = ground;
        _readRoots = Resolve([ground.WorkingDirectory, .. ground.ReadRoots]);
        _writableRoots = Resolve(ground.WritableRoots);

        // The places a refusal names, one by any case of its spelling, as every path asked is compared.
        _refusalReadRoots = [.. _readRoots.Distinct(StringComparer.OrdinalIgnoreCase)];
        _allRoots = [.. Resolve(ground.Roots(platform.PathComparison)).Distinct(StringComparer.OrdinalIgnoreCase)];
        _unreachable =
        [
            new(Resolve(ground.SlotDirectories), "the credential slots", "is a credential slot of this tool"),
            new(Resolve(ground.ClaudeCodeDirectories), "the Claude Code directories", "lies in a Claude Code directory this run reads"),
            new(Resolve([.. ground.CredentialPlaces.Select(place => place.Path)]), "the user's credentials", "lies in a place the user keeps credentials in"),
        ];
        _state = Resolve(ground.StateDirectories);
        _rules = [.. ground.Restrictions.Select(declared => (AgentRule.Parse(declared.Text), declared))];

        // A domain is held as the configuration's check reads it: trimmed, its root dot gone, as a
        // host is.
        _webDomains = [.. (ground.WebDomains ?? []).Select(domain => domain.Trim().TrimEnd('.'))];
        // The step's writes are a list of its tree's own paths - a work item's owned paths flow into them - so each is
        // read from the worktree's root, as the plan's check read it: a path names a directory's contents only where the
        // run's start tree holds that directory, the one tree the check, the holds and the folds ask too.
        _writes = ground.Writes is { } writes
            ? ground.WritesTree is { } tree
                ? [.. writes.Select(pattern => (tree.ForWriting(pattern), pattern))]
                : throw new ArgumentException("the ground names writes and no tree they are read against", nameof(ground))
            : [];
        _worktreePolicyWrites = [.. WorktreePolicyWrites.Select(pattern => (GlobPattern.Parse(pattern), pattern))];
        _protectedPaths = [.. ProtectedPathRules.Select(pattern => (GlobPattern.Parse(pattern), pattern))];
        _workingRoot = Resolved(Whole(ground.WorkingDirectory));

        // The record of the step's start names its paths relative to the worktree it was taken of, which is where the
        // agent works: read against any other tree, its paths would name other places.
        if (ground.StepStart is { } start && !PathContainment.AreSame(Resolved(Whole(start.Worktree)), _workingRoot, Refusals))
        {
            throw new ArgumentException($"the record of the step's start is of '{start.Worktree}', and the agent works in '{ground.WorkingDirectory}'", nameof(ground));
        }

        // The reporter's root as it was given, and where it resolves: a path asked is asked by one of
        // its names, and lands where the other says.
        _reporterRoot = ground.ReporterRoot is { } root ? Whole(Plain(root, ground.WorkingDirectory)) : null;
        _resolvedReporterRoot = ground.ReporterRoot is { } given ? Resolved(Whole(given)) : null;

        // Every tree whose git's own files no write reaches: the agent's roots, and the trees it touches beyond them.
        _gitTrees = [.. _allRoots.Concat(Resolve(ground.Trees ?? [])).Distinct(StringComparer.OrdinalIgnoreCase)];

        // Every name a guard holds - each segment of a place no agent reaches and of git's own directory of each tree,
        // and each literal segment of a path rule - which a short name may stand for on Windows.
        _guardedNames = [.. _unreachable.SelectMany(kind => kind.Places).Concat(_state).Concat(_gitTrees.Select(tree => Path.Combine(tree, ".git")))
            .Concat(_rules.Where(pair => pair.Rule.Verb is AgentRuleVerb.Read or AgentRuleVerb.Write).Select(pair => pair.Rule.Pattern))
            .Concat(_protectedPaths.Select(pair => pair.Text))
            .Concat(_worktreePolicyWrites.Select(pair => pair.Text))
            .SelectMany(place => place.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
            .Where(name => !name.EndsWith(':') && name.IndexOfAny(['*', '?', '[']) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The answer where the tool itself runs elevated (as root or an administrator): no agent starts
    /// while it does, whatever the configuration says, for every rule here assumes a user's powers.
    /// </summary>
    public static AgentPolicyAnswer RefusedWhileElevated()
        => new AgentPolicyAnswer.Denied(
            "running elevated",
            AgentPolicySource.Builtin,
            "this tool itself is running elevated, as root or an administrator: no agent starts while it does");

    /// <summary>
    /// Every problem the configuration's <c>agentPolicy</c> section holds, said with each rule's own
    /// words: a rule that loads is a rule this tool reads.
    /// </summary>
    /// <param name="config">The configuration, as it was read.</param>
    public static IReadOnlyList<string> RuleProblems(HarnessConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return
        [
            .. (config.AgentPolicy?.Restrictions ?? []).Select((rule, at) => AgentRule.Problem(rule) is { } problem
                ? $"agentPolicy.restrictions[{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}] {problem}"
                : null)
                .OfType<string>(),
            .. (config.AgentPolicy?.WebDomains ?? []).Select((domain, at) => AgentRule.DomainProblem(domain) is { } wrong
                ? $"agentPolicy.webDomains[{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}] {wrong}"
                : null)
                .OfType<string>(),
            .. config.AgentPolicy?.WebDomains is { Count: 0 }
                ? (IReadOnlyList<string>)["agentPolicy.webDomains is given empty: leave the key out to allow any address, or name the domains an agent may reach"]
                : [],
            .. AgentChildEnvironment.Problems(
                config.AgentPolicy,
                AgentProviders.Resolve(config).Providers?.Appointed().Select(key => key.Name).ToList() ?? []),
            .. Isolation.AgentIsolationMode.Problem(config.AgentPolicy) is { } isolation ? (IReadOnlyList<string>)[isolation] : [],
            .. Isolation.UserCredentials.Problems(config.AgentPolicy),
        ];
    }

    /// <summary>
    /// Whether an address an agent would ask the web for may be asked: no web at all where the step
    /// has none, then each <c>Web(...)</c> rule against the address's host, then
    /// <c>agentPolicy.webDomains</c>. A page, a redirect and a result a search gives are each decided
    /// here, one address at a time.
    /// </summary>
    /// <param name="address">The address as the agent's tool asks it.</param>
    public AgentPolicyAnswer Web(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        try
        {
            return WebDecided(address, domains: true, agentRules: true);
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Undecided(address, exception);
        }
    }

    /// <summary>
    /// Whether an address a search's source asks for this step may be asked - its endpoint, a lookup, the site of a sitemap
    /// source's index, each redirect of them: no web where the step has none, then each <c>Web(...)</c> rule against the
    /// address's host. <c>agentPolicy.webDomains</c>, the list of the pages an agent may read, does not hold one back: the
    /// source is the configuration's, asked by the harness, and the results it gives are held to the list.
    /// </summary>
    /// <param name="address">The address the source asks.</param>
    public AgentPolicyAnswer WebSource(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        try
        {
            return WebDecided(address, domains: false, agentRules: true);
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Undecided(address, exception);
        }
    }

    /// <summary>
    /// Whether a page a sitemap source's index reads may be asked, and each redirect of it: no web where the step that
    /// began the fill has none, then each <c>Web(...)</c> rule of the configuration's - the run's, which every step of it
    /// holds - against the address's host; never an agent's own list, nor <c>webDomains</c>. The index is the repository's,
    /// filled for every run that searches it long after the step that began it, so no one step's rules stop it short: a
    /// step searches only the index of a site its own rules let it ask (<see cref="WebSource"/>).
    /// </summary>
    /// <param name="address">The address the fill asks.</param>
    public AgentPolicyAnswer WebFill(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        try
        {
            return WebDecided(address, domains: false, agentRules: false);
        }
        catch (Exception exception) when (Undecidable(exception))
        {
            return Undecided(address, exception);
        }
    }

    /// <summary>
    /// Whether a path an agent would read may be read: a credential slot, a Claude Code directory
    /// and a place the user keeps credentials in never, a <c>Read</c> rule where one matches;
    /// everything else is allowed, for reading is what an agent is for.
    /// </summary>
    /// <param name="path">The path as the agent's tool asks it, relative to its working directory or absolute.</param>
    public AgentPolicyAnswer Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Decide(path, ReadMatchers, ReadDecision);
    }

    /// <summary>
    /// Whether a path an agent would write may be written: a credential slot, a Claude Code
    /// directory and a place the user keeps credentials in never, a path under no writable root
    /// never, a <c>Write</c> rule where one matches.
    /// </summary>
    /// <param name="path">The path as the agent's tool asks it, relative to its working directory or absolute.</param>
    public AgentPolicyAnswer Write(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Decide(path, WriteMatchers, (asked, resolved) => WriteDecision(asked, resolved, untracked: null));
    }

    /// <summary>
    /// What a refusal of a delete outside the step's <c>writes</c> says a step may take back there - the rule
    /// <see cref="Delete"/> holds, said in the denial's own words so the agent reading it knows what it may delete.
    /// </summary>
    public const string OwnMakingSaid = "outside them a step takes back only what it made itself - a path of its worktree git does not track that was not there when the step's run began";

    /// <summary>
    /// Whether a path an agent would take away - a file deleted, a directory deleted with what it holds, the source of a
    /// move - may be: as a write of it is (<see cref="Write"/>), save that the step's <c>writes</c> hold back no path the
    /// step made itself - one of its worktree git does not track (<paramref name="untracked"/>) that its worktree did not
    /// hold, nor hold anything beneath, as the step's run began (<see cref="AgentPolicyGround.StepStart"/>): what the step
    /// made - its leg tools' runs among it, which may write anywhere in its worktree - it may take back. Every other refusal of a write holds
    /// a delete as it holds the write - the places no action reaches, git's own files, the tool's state and policy, the
    /// protected paths, the writable roots and every <c>Write</c> rule - and so do the step's writes for a ground that holds
    /// no record of the step's start, and for a path the record holds or git tracks or ignores. A write that would replace
    /// such a path is no taking back: it leaves a path standing outside the writes, and stays narrowed.
    /// </summary>
    /// <param name="path">The path as the agent's tool asks it, relative to its working directory or absolute.</param>
    /// <param name="untracked">
    /// Whether git tracks nothing at the path as the caller asked git just before: a file git lists untracked - never one
    /// it tracks or ignores - or a directory, every path of which the caller takes away and decides as a delete of its own,
    /// for git records no directory and a directory holds only what the step made where each path in it is that.
    /// </param>
    public AgentPolicyAnswer Delete(string path, bool untracked)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Decide(path, WriteMatchers, (asked, resolved) => WriteDecision(asked, resolved, untracked));
    }

    /// <summary>
    /// The path of <paramref name="path"/> beneath <paramref name="root"/>, with forward separators;
    /// null where it is not beneath it, and for the root itself, which no pattern of a path beneath
    /// it names.
    /// </summary>
    /// <param name="root">The directory.</param>
    /// <param name="path">The path.</param>
    /// <param name="comparison">How the two compare.</param>
    internal static string? Beneath(string root, string path, StringComparison comparison)
    {
        var whole = Whole(root);
        var candidate = Whole(path);

        if (!PathContainment.IsStrictlyInside(whole, candidate, comparison))
        {
            return null;
        }

        return candidate[whole.Length..].TrimStart('/', '\\').Replace('\\', '/');
    }

    /// <summary>
    /// <see cref="Beneath"/> as the policy reads it within a decision: each path's whole - made as the runtime makes one, on
    /// Windows each short name along it given as its long name, a read of the disk - kept for the decision, so a path asked
    /// of each rule and root is made whole once, however many ask.
    /// </summary>
    private string? BeneathOf(string root, string path, StringComparison comparison)
    {
        var whole = WholeOf(root);
        var candidate = WholeOf(path);

        if (!StrictlyInside(whole, candidate, comparison))
        {
            return null;
        }

        return candidate[whole.Length..].TrimStart('/', '\\').Replace('\\', '/');
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> lies strictly beneath <paramref name="whole"/>, as
    /// <see cref="PathContainment.IsStrictlyInside"/> decides it, asked here of paths the decision already made whole
    /// (<see cref="WholeOf"/>) so neither is read on the disk again: the containment of a path the policy asks at each
    /// place, rule and root of a decision is decided once, on the wholes it holds.
    /// </summary>
    private static bool StrictlyInside(string whole, string candidate, StringComparison comparison)
        => candidate.Length > whole.Length
            && candidate.StartsWith(whole, comparison)
            && (IsSeparator(whole[^1]) || IsSeparator(candidate[whole.Length]));

    /// <summary>
    /// Whether <paramref name="candidate"/> is <paramref name="root"/> itself or lies beneath it, as
    /// <see cref="PathContainment.IsInsideOrSame"/> decides it (<see cref="StrictlyInside"/>'s question with the same
    /// path), asked of the wholes this decision made.
    /// </summary>
    private bool InsideOrSameOf(string root, string candidate, StringComparison comparison)
        => string.Equals(WholeOf(root), WholeOf(candidate), comparison) || StrictlyInside(WholeOf(root), WholeOf(candidate), comparison);

    /// <summary><paramref name="path"/> made whole (<see cref="Whole"/>), kept for the decision being made: one disk, read once a path.</summary>
    private string WholeOf(string path)
    {
        var wholes = _wholes.Value;

        if (wholes is not null && wholes.TryGetValue(path, out var whole))
        {
            return whole;
        }

        // A path already spelled as the runtime spells one, beneath a directory this decision found nothing at, is its own
        // whole: no short name below a directory that is not on the disk expands, so the runtime's reading of it changes
        // nothing. Each directory along it is asked of the disk once a decision (KindAt), shared by every path through it.
        var made = wholes is not null && SpelledWhole(path) ? path : Whole(path);

        wholes?.Add(path, made);

        return made;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is its own whole (<see cref="Whole"/>): already spelled as the runtime spells one -
    /// rooted, each separator single, no segment <c>.</c> or <c>..</c> or empty, none at its end - no short name along the
    /// part of it that is on the disk (no <c>~</c> before the first directory this decision found nothing at), and nothing
    /// at some directory along it (<see cref="KindAt"/>), so no segment the runtime would expand or fold stands in it.
    /// </summary>
    private bool SpelledWhole(string path)
    {
        if (!Path.IsPathRooted(path) || path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return false;
        }

        var root = Path.GetPathRoot(path)!.Length;

        for (var at = root; at < path.Length;)
        {
            var end = path.IndexOfAny(['/', '\\'], at);

            if (end < 0)
            {
                end = path.Length;
            }

            var segment = path[at..end];

            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }

            var kind = KindAt(path[..end]);

            // Nothing at the segment: no name it may shorten to, and none beneath it either.
            if (kind is PathKind.None)
            {
                return true;
            }

            // A short name the disk holds: only the runtime's own reading of the path says the name it expands to.
            if (segment.Contains('~'))
            {
                return false;
            }

            // Nothing below a file: no name beneath it is found to expand.
            if (kind is PathKind.File)
            {
                return true;
            }

            at = end + 1;
        }

        // Every directory along it on the disk: the runtime may still expand a short name at any of them.
        return false;
    }

    /// <summary>
    /// Each path made whole this decision, by its spelling: the short names a whole expands are the disk's, read once a
    /// path a decision. Held per decision by the decision's own asynchronous flow, for the calls of a turn are decided
    /// at once, each its own decision: as a field of the policy itself they would be one dictionary shared by decisions
    /// running together.
    /// </summary>
    private readonly AsyncLocal<Dictionary<string, string>?> _wholes = new();

    /// <summary>A read, decided: a place no action reaches never (<see cref="Unreached"/>), then the reporter's one root, then the <c>Read</c> rules on the path as asked and as resolved.</summary>
    private AgentPolicyAnswer ReadDecision(string asked, string resolved)
    {
        if (Unreached(asked, resolved) is { } unreached)
        {
            return unreached;
        }

        if (OutsideReporterRoot(asked, resolved) is { } outside)
        {
            return outside;
        }

        return Matched(AgentRuleVerb.Read, asked, resolved);
    }

    /// <summary>
    /// A write, decided: a place no action reaches never (<see cref="Unreached"/>), then the worktree rules, protected paths
    /// and the tool's own state, then the step's <c>writes</c> - which a delete of what the step made itself passes
    /// (<see cref="Delete"/>) - the writable roots and the <c>Write</c> rules.
    /// </summary>
    /// <param name="asked">The path as asked, spelled whole.</param>
    /// <param name="resolved">Where it resolves.</param>
    /// <param name="untracked">For a delete, whether git tracks nothing at the path (<see cref="Delete"/>); null for a write.</param>
    private AgentPolicyAnswer WriteDecision(string asked, string resolved, bool? untracked)
    {
        if (Unreached(asked, resolved) is { } unreached)
        {
            return unreached;
        }

        if (_reporterRoot is not null)
        {
            return new AgentPolicyAnswer.Denied(
                "the reporter's reads",
                AgentPolicySource.Builtin,
                "this agent reads and nothing else: it is the run's reporter, offered the tools that read and no other");
        }

        if (BuiltinWriteRefusal(asked, resolved) is { } refused)
        {
            return refused;
        }

        if (OutsideStepWrites(asked, resolved, untracked) is { } outside)
        {
            return outside;
        }

        if (!_writableRoots.Any(root => InsideOrSameOf(root, resolved, _platform.PathComparison)))
        {
            return new AgentPolicyAnswer.Denied(
                "the writable roots",
                AgentPolicySource.Builtin,
                $"'{resolved}' is outside the writable roots of this agent: {string.Join(", ", _writableRoots)}");
        }

        return Matched(AgentRuleVerb.Write, asked, resolved);
    }

    /// <summary>
    /// The built-in write refusals: git's own files and the tool's own state (<see cref="KeptWriteRefusal"/>), then the
    /// tool's policy under the worktree rules and the protected paths under their own switch.
    /// </summary>
    private AgentPolicyAnswer.Denied? BuiltinWriteRefusal(string asked, string resolved)
    {
        if (KeptWriteRefusal(asked, resolved) is { } kept)
        {
            return kept;
        }

        foreach (var root in _allRoots)
        {
            foreach (var form in new[] { asked, resolved })
            {
                if (BeneathOf(root, form, Refusals) is not { } relative)
                {
                    continue;
                }

                if (_ground.WorktreeRules)
                {
                    foreach (var (pattern, policyText) in _worktreePolicyWrites)
                    {
                        if (pattern.Matches(relative, Refusals) && !SkillsException(relative, _platform.PathComparison))
                        {
                            return new AgentPolicyAnswer.Denied(
                                $"Write({policyText})",
                                AgentPolicySource.Builtin,
                                $"'{form}' is denied by Write({policyText}), a worktree rule of this tool: an agent does not edit its own policy or what the next launch loads");
                        }
                    }
                }

                if (_ground.ProtectedPaths && _protectedPaths.FirstOrDefault(pair => pair.Pattern.Matches(relative, Refusals)) is { Text: { } text })
                {
                    return new AgentPolicyAnswer.Denied(
                        $"Write({text})",
                        AgentPolicySource.Builtin,
                        $"'{form}' is denied by Write({text}), a protected path of this tool: the writes Claude Code guards, refused on every client, so a role is not stopped on one where it passes on another");
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The write refusals every ground keeps for a file tool's write:
    /// git's own files beneath every tree the agent touches - its roots and the main checkout (<see cref="AgentPolicyGround.Trees"/>)
    /// - for a step's ground under the worktree rules, and for a side-task's, which holds them off; and the tool's own state
    /// wherever the ground names it, whatever the switches say, a place of the agent's own within it excepted: a root of
    /// its own that stands inside the state, as its worktree does inside the worktrees root and its work directory inside
    /// the run's.
    /// </summary>
    private AgentPolicyAnswer.Denied? KeptWriteRefusal(string asked, string resolved)
    {
        if (_ground.WorktreeRules || _ground.SideTask)
        {
            foreach (var root in _gitTrees)
            {
                foreach (var form in new[] { asked, resolved })
                {
                    // Git's own at any depth, as Claude Code's own guard holds it: a nested repository's or a
                    // submodule's .git runs its hooks as surely as the root's. Whatever protectedPaths says, and for a
                    // step's ground under the worktree rules - which a side-task's ground holds off, keeping this one
                    // alone of them, for git's own files are written by git's verbs and this tool's.
                    if (BeneathOf(root, form, Refusals) is { } relative && relative.Split('/').Any(segment => segment.Equals(".git", Refusals)))
                    {
                        return new AgentPolicyAnswer.Denied(
                            GitsOwnRule,
                            AgentPolicySource.Builtin,
                            $"'{form}' is git's own: written by git's verbs and this tool's, never by an agent's file tool, whatever protectedPaths says");
                    }
                }
            }
        }

        // The tool's own state, wherever the ground names it, whatever the switches say: written by its verbs alone.
        // A root of the agent's that stands inside the state is its own place there - its worktree under the worktrees
        // root, its work directory under the run's - and is not refused; state that stands inside a root is, for the root
        // was given for the agent's work, not the tool's records. Asked of the path as it resolves, so no link inside a
        // root reaches the state by its other name.
        foreach (var state in _state)
        {
            if (!new[] { asked, resolved }.Any(form => PathContainment.IsInsideOrSame(state, form, Refusals)))
            {
                continue;
            }

            if (_allRoots.Any(root => PathContainment.IsInsideOrSame(root, resolved, _platform.PathComparison)
                && PathContainment.IsStrictlyInside(state, root, _platform.PathComparison)))
            {
                continue;
            }

            return new AgentPolicyAnswer.Denied(
                "the tool's own state",
                AgentPolicySource.Builtin,
                $"'{resolved}' is the tool's own state: written by its verbs alone, never by an agent's - its own place within it alone excepted");
        }

        return null;
    }

    /// <summary>What is at <paramref name="path"/>, as the walk would find it; nothing where that cannot be asked.</summary>
    /// <remarks>What the decision being made found at each path, it keeps (<see cref="_kinds"/>): one decision reads one disk, so a path asked again is given the kind it was found to have.</remarks>
    private PathKind KindAt(string path)
    {
        var kinds = _kinds.Value;

        if (kinds is not null && kinds.TryGetValue(path, out var kind))
        {
            return kind;
        }

        var found = KindOnDisk(path);
        kinds?.Add(path, found);

        return found;
    }

    /// <summary><see cref="KindAt"/> asked of the disk itself.</summary>
    private PathKind KindOnDisk(string path)
    {
        try
        {
            return _fileSystem.KindOf(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return PathKind.None;
        }
    }

    /// <summary>
    /// What the decision being made found at each path it asked, by its spelling: one decision reads one disk, so its
    /// paths' kinds are its own to keep. Null outside a decision, where every ask reads the disk. Held per decision by
    /// the decision's own asynchronous flow, as <see cref="_wholes"/> is.
    /// </summary>
    private readonly AsyncLocal<Dictionary<string, PathKind>?> _kinds = new();

    /// <summary>
    /// Whether the path, as asked or as resolved, falls under the worktree rules' skills directory
    /// through a step whose <c>writes</c> names one skill's own directory by name
    /// (<c>.harness-config/skills/&lt;name&gt;/...</c>): the one thing that opens it, for that skill
    /// alone. A broader pattern that merely covers it - <c>**</c>, <c>.harness-config/**</c>,
    /// <c>.harness-config/skills/**</c> - does not, for who may write a skill is something a person
    /// reads in the definition, not something an output's pattern decides.
    /// </summary>
    private bool SkillsException(string relative, StringComparison comparison)
        => _writes.Any(write
            => write.Text.Replace('\\', '/').StartsWith(".harness-config/skills/", StringComparison.Ordinal)
                && write.Text.Replace('\\', '/').Split('/') is { Length: > 2 } segments
                && segments[2].Length > 0
                && !segments[2].Contains('*', StringComparison.Ordinal)
                && !segments[2].Contains('?', StringComparison.Ordinal)
                && write.Pattern.Matches(relative, comparison));

    /// <summary>
    /// Whether the step's <c>writes</c> names <paramref name="relative"/> - a path relative to its worktree - as the platform
    /// compares names; false where the step names no writes. What a step's context pack seeds the declarations of.
    /// </summary>
    /// <param name="relative">A path relative to the step's worktree, with forward separators.</param>
    public bool StepWrites(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return Covers(relative);
    }

    /// <summary>Whether one of the step's <c>writes</c> patterns names <paramref name="relative"/>, as the platform compares names.</summary>
    private bool Covers(string relative) => _writes.Any(write => write.Pattern.Matches(relative, _platform.PathComparison));

    /// <summary>
    /// The step's <c>writes</c>, the one source that narrows: where a step has them, a write under
    /// its worktree that matches none of their patterns is denied - and so is a delete, but of what
    /// the step made itself (<see cref="Delete"/>). What a run of a leg tool writes is not seen
    /// here, and is measured where it cannot be missed: at the fold; what it made, the step may take
    /// back.
    /// </summary>
    /// <param name="asked">The path as asked, spelled whole.</param>
    /// <param name="resolved">Where it resolves.</param>
    /// <param name="untracked">For a delete, whether git tracks nothing at the path (<see cref="Delete"/>); null for a write.</param>
    private AgentPolicyAnswer.Denied? OutsideStepWrites(string asked, string resolved, bool? untracked)
    {
        if (_writes.Count == 0)
        {
            return null;
        }

        foreach (var form in new[] { asked, resolved })
        {
            // Beneath the worktree by any spelling its file system folds to it: the narrowing holds
            // for each, and a pattern allows only the spelling it names as the platform compares.
            if (BeneathOf(_workingRoot, form, Refusals) is not { } relative || Covers(relative))
            {
                continue;
            }

            var said = $"'{resolved}' is outside the paths this step may write: {string.Join(", ", _writes.Select(write => write.Text))}";

            // An entry the reading from the root changed the meaning of says how to write what it meant.
            if (GlobPattern.WrittenFor(_writes, [relative], _platform.PathComparison) is { } written)
            {
                said += $"; {written}";
            }

            // A delete of what the step made itself passes, by every spelling of it: a path git does not track that the
            // record of the step's start holds by none of them - which it holds in any case, so no spelling a file
            // system folds to a path that was there makes it one the step made.
            if (untracked is { } taken && _ground.StepStart is { } start)
            {
                if (taken && !start.Holds(relative))
                {
                    continue;
                }

                said += $"; {OwnMakingSaid} - and {(taken ? "this one, or a path in it, was there untracked when the step's run began" : "git tracks this one, or ignores it")}";
            }

            return new AgentPolicyAnswer.Denied("the step's writes", AgentPolicySource.Builtin, said);
        }

        return null;
    }

    /// <summary>Whether the path stands inside the reporter's one root, where this agent is the run's reporter.</summary>
    private AgentPolicyAnswer.Denied? OutsideReporterRoot(string asked, string resolved)
    {
        if (_reporterRoot is not { } root || _resolvedReporterRoot is not { } resolvedRoot)
        {
            return null;
        }

        var comparison = _platform.PathComparison;

        // Both of its forms must stand inside, each in the root as it is spelled: the path as asked
        // inside the root by either of its names - as given, a link it is reached through kept, or
        // where that resolves - and where it resolves inside where the root resolves, for a link
        // inside the root that resolves outside it is a read of what it points at, which is outside
        // what the reporter may read.
        if ((PathContainment.IsInsideOrSame(root, asked, comparison) || PathContainment.IsInsideOrSame(resolvedRoot, asked, comparison))
            && PathContainment.IsInsideOrSame(resolvedRoot, resolved, comparison))
        {
            return null;
        }

        return new AgentPolicyAnswer.Denied(
            "the reporter's reads",
            AgentPolicySource.Builtin,
            $"'{asked}' is outside what this agent may read: {root.Replace('\\', '/')}/**");
    }

    /// <summary>
    /// Whether the pattern's segment <paramref name="segment"/> may match <paramref name="name"/> for what each begins
    /// with: a name beginning with a dot is matched only by a segment beginning with a dot itself - bash, zsh and sh never
    /// match one by a star, a question mark or a bracket - but where <paramref name="dotNames"/> says the patterns match
    /// dot-names too.
    /// </summary>
    private static bool DotNamed(string segment, string name, bool dotNames)
        => dotNames || segment.StartsWith('.') || !name.StartsWith('.');

    /// <summary>Whether <paramref name="word"/>'s last name is one a Windows may read as its device's, with any extension (<see cref="Runtime.ConfinedPaths.DeviceNames"/>).</summary>
    private static bool IsDevice(string word)
        => Runtime.ConfinedPaths.DeviceNames.Contains(
            Path.GetFileName(word.TrimEnd(':', ' ', '.').Replace('\\', '/')).Split('.')[0].TrimEnd(' '),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// One segment of a shell pattern as the expression it matches a whole name by, in any case where
    /// <paramref name="ignoreCase"/> says so: a bracket's members each the character it is, a range kept; one the shell
    /// would not read as a bracket - a <c>]</c> right after its <c>[</c> or <c>[!</c> is a member, and one that does not
    /// close or holds a reversed range is the characters it is - read as those characters.
    /// </summary>
    /// <remarks>
    /// The expression a segment spells is a fact of its text: kept by the policy, so a segment - a name asked of each
    /// reading it stands in, a pattern asked of each place it is held against - is compiled once, however often it is read.
    /// </remarks>
    private System.Text.RegularExpressions.Regex SegmentPattern(string segment, bool ignoreCase = true)
        => _segments.TryGetValue((segment, ignoreCase), out var spelled) ? spelled : _segments[(segment, ignoreCase)] = Segmented(segment, ignoreCase);

    /// <summary>The expression each segment spells, by its text and case (<see cref="SegmentPattern"/>): each compiled once.</summary>
    private readonly Dictionary<(string Segment, bool IgnoreCase), System.Text.RegularExpressions.Regex> _segments = [];

    /// <summary><see cref="SegmentPattern"/> asked of the segment's text itself.</summary>
    private static System.Text.RegularExpressions.Regex Segmented(string segment, bool ignoreCase)
    {
        var expression = new System.Text.StringBuilder("^");

        for (var at = 0; at < segment.Length; at++)
        {
            var character = segment[at];

            if (character == '*')
            {
                expression.Append(".*");
            }
            else if (character == '?')
            {
                expression.Append('.');
            }
            else if (character == '[' && Bracket(segment, at) is var (closing, members) && closing > 0)
            {
                expression.Append(members);
                at = closing;
            }
            else
            {
                expression.Append(System.Text.RegularExpressions.Regex.Escape(character.ToString()));
            }
        }

        // Matched in time linear in the name, however its stars and classes nest (LinearRegex): no match is cut short.
        return LinearRegex.Compile(expression.Append('$').ToString(), ignoreCase ? System.Text.RegularExpressions.RegexOptions.IgnoreCase : System.Text.RegularExpressions.RegexOptions.None);
    }

    /// <summary>
    /// The bracket a pattern opens at <paramref name="at"/>, as the shell reads one: where it closes and the class it is,
    /// each member escaped, a range kept where it runs forward - or -1 where it is no bracket, its '[' a character.
    /// </summary>
    private static (int Closing, string Members) Bracket(string segment, int at)
    {
        var negated = at + 1 < segment.Length && segment[at + 1] is '!' or '^';
        var first = at + (negated ? 2 : 1);

        // A ']' right after the opening is a member, never the close.
        var closing = first < segment.Length ? segment.IndexOf(']', first + 1) : -1;

        if (closing < 0)
        {
            return (-1, string.Empty);
        }

        var members = new System.Text.StringBuilder(negated ? "[^" : "[");

        for (var member = first; member < closing; member++)
        {
            if (member + 2 < closing && segment[member + 1] == '-')
            {
                if (segment[member] > segment[member + 2])
                {
                    return (-1, string.Empty);
                }

                members.Append(Member(segment[member])).Append('-').Append(Member(segment[member + 2]));
                member += 2;
            }
            else
            {
                members.Append(Member(segment[member]));
            }
        }

        return (closing, members.Append(']').ToString());

        static string Member(char character) => character is '\\' or ']' or '[' or '^' or '-' ? "\\" + character : character.ToString();
    }


    /// <summary>One web request, decided: no web where the step has none, then the <c>Web</c> rules, then <c>webDomains</c> where <paramref name="domains"/>.</summary>
    /// <param name="address">The address as it was named.</param>
    /// <param name="domains">Whether <c>webDomains</c> holds the address: a page's, never a search source's.</param>
    /// <param name="agentRules">Whether an agent's own <c>Web</c> rules hold it beside the configuration's: every request's but an index's fill.</param>
    private AgentPolicyAnswer WebDecided(string address, bool domains, bool agentRules)
    {
        if (_reporterRoot is not null)
        {
            return new AgentPolicyAnswer.Denied(
                "the reporter's reads",
                AgentPolicySource.Builtin,
                "this agent reads and nothing else: it is the run's reporter, offered the tools that read and no other");
        }

        if (!_ground.Web)
        {
            return new AgentPolicyAnswer.Denied(
                "the web capability",
                AgentPolicySource.Builtin,
                $"'{address}' is on the web, and this step has no web");
        }

        var host = HostOf(address);

        foreach (var (rule, declared) in _rules.Where(pair => pair.Rule.Verb is AgentRuleVerb.Web && (agentRules || pair.Declared.Source != AgentPolicySource.Agent)))
        {
            if (rule.MatchesHost(host))
            {
                return DeniedBy(declared, host);
            }
        }

        if (domains && _webDomains.Count > 0 && !_webDomains.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
        {
            return new AgentPolicyAnswer.Denied(
                "agentPolicy.webDomains",
                AgentPolicySource.Config,
                $"'{host}' is outside webDomains of agentPolicy: {string.Join(", ", _webDomains)}");
        }

        return AgentPolicyAnswer.Allow;
    }

    /// <summary>
    /// The host an address names: a URL's own host, whatever its scheme, or the first stretch of a
    /// bare <c>host[:port][/path]</c>, as a fetcher command names it. An address that names no host
    /// at all cannot be decided, so it is denied by the caller that catches.
    /// </summary>
    private static string HostOf(string address)
    {
        var text = address.Trim();

        if (SlashedApart(text))
        {
            throw new ArgumentException($"'{address}' spells the slashes after its scheme as readers of an address read apart, so its host is not one this can name", nameof(address));
        }

        foreach (var candidate in text.Contains("://", StringComparison.Ordinal) ? [text] : new[] { "https://" + text })
        {
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Host.Length > 0)
            {
                // A host spelled beyond ASCII reaches the one IDNA maps it to, which readers map
                // each their own way - a browser's and curl's fold full-width letters and drop a
                // soft hyphen, this tool's .NET, reading without a culture, neither - so the host
                // one of them reaches is not one this can name. Its ASCII form ('xn--') is.
                if (!System.Text.Ascii.IsValid(uri.Host))
                {
                    throw new ArgumentException($"'{address}' spells its host beyond ASCII, which readers of an address map each their own way, so its host is not one this can name: spell it as its xn-- form", nameof(address));
                }

                // A host may be spelled with its root dot ('pastebin.com.'), which is the same
                // host: trimmed here, so a rule written without it meets it.
                return uri.Host.Trim('[', ']').TrimEnd('.');
            }
        }

        throw new ArgumentException($"'{address}' names no host", nameof(address));
    }

    /// <summary>
    /// Whether <paramref name="text"/> spells the slashes after its scheme other than as two and a host after them, where a
    /// reader of addresses finds a host all the same: any scheme followed by a slash or a backslash - <c>http:/\host</c>,
    /// <c>gopher:/host</c>, <c>http:///host</c>, for curl takes the host past one to three slashes whatever the scheme -
    /// and one of <see cref="SlashedSchemes"/> followed by none (<c>https:host</c>). A browser's reader, .NET's and curl's
    /// each skip such slashes their own way, so the host one of them reaches is not the one a reading of the text would
    /// name.
    /// </summary>
    private static bool SlashedApart(string text)
    {
        var colon = text.IndexOf(':', StringComparison.Ordinal);

        if (colon <= 0 || !char.IsAsciiLetter(text[0]) || !text[..colon].All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '.' or '-'))
        {
            return false;
        }

        var rest = text.AsSpan(colon + 1);

        if (rest.Length == 0 || rest[0] is not ('/' or '\\'))
        {
            return SlashedSchemes.Contains(text[..colon], StringComparer.OrdinalIgnoreCase);
        }

        return !(rest.Length > 2 && rest[0] == '/' && rest[1] == '/' && rest[2] is not ('/' or '\\'));
    }

    /// <summary>The schemes whose host a reader of addresses finds even with no slash after them (<c>https:host</c>).</summary>
    public static IReadOnlyList<string> SlashedSchemes { get; } = ["http", "https", "ws", "wss", "ftp"];

    /// <summary>
    /// Whether the path, as asked or as resolved, lies in a place no action reaches (<see cref="Unreachable"/>) - a
    /// credential slot of this tool, a Claude Code directory, a place the user keeps credentials in: no file tool of an
    /// agent reads or writes one.
    /// </summary>
    private AgentPolicyAnswer.Denied? Unreached(string asked, string resolved)
    {
        foreach (var form in new[] { asked, resolved })
        {
            foreach (var kind in _unreachable)
            {
                if (kind.Places.Any(place => InsideOrSameOf(place, form, Refusals)))
                {
                    return new AgentPolicyAnswer.Denied(kind.Rule, AgentPolicySource.Builtin, $"'{form}' {kind.Is}: no file tool of an agent reads or writes one");
                }
            }
        }

        return null;
    }

    /// <summary>
    /// One kind of place no action of any agent reaches, as every refusal of one names it - the one list each such refusal
    /// is read from: the credential slots of this tool, the Claude Code directories, the places the user keeps credentials
    /// in.
    /// </summary>
    /// <param name="Places">Its places, resolved.</param>
    /// <param name="Rule">The rule a refusal names.</param>
    /// <param name="Is">What a path inside one is, as a file tool's refusal says it.</param>
    private sealed record Unreachable(IReadOnlyList<string> Places, string Rule, string Is);

    /// <summary>
    /// The commands that move the commands after them to another directory, by their names in any case: the shell's
    /// <c>cd</c>, <c>pushd</c> and <c>chdir</c>, and PowerShell's <c>Set-Location</c> and <c>Push-Location</c> with their
    /// aliases - <c>sl</c>, and the shell's three names, which PowerShell gives them too. A program that starts what it
    /// runs elsewhere - env's <c>-C</c>, pwsh's <c>-WorkingDirectory</c> - is read as a <c>cd</c> before it by
    /// <see cref="CommandAnalysis"/>, so this is the one reader of every move.
    /// </summary>
    public static IReadOnlyList<string> Movers { get; } = ["cd", "pushd", "chdir", "Set-Location", "sl", "Push-Location"];

    /// <summary>
    /// One path decision, made on the path as asked and as resolved, each spelled whole: a
    /// restriction is tried on both, so no path reaches through a link past a rule that was written
    /// for where it lands - and on each place a spelling of it may reach, allowed only where every
    /// one of them is. A path this cannot read, or one blank, is undecided.
    /// </summary>
    /// <param name="path">The path as the tool asks it.</param>
    /// <param name="matchers">The patterns the decision matches a path by, which tell its readings apart (<see cref="ReadMatchers"/>, <see cref="WriteMatchers"/>).</param>
    /// <param name="decide">The decision of one spelling of the path, asked and resolved.</param>
    private AgentPolicyAnswer Decide(string path, IReadOnlyList<(DssHarness.Core.Repository.GlobPattern Pattern, string Root, StringComparison Comparison)>? matchers, Func<string, string, AgentPolicyAnswer> decide)
    {
        // What each path this decision asks resolves to, kept for the decision: one disk, read once a path.
        var outerResolutions = _resolutions.Value;
        _resolutions.Value = [];

        // What each path this decision asks is, kept for the decision as well.
        var outerKinds = _kinds.Value;
        _kinds.Value = [];

        // Each path this decision makes whole, kept for the decision as well.
        var outerWholes = _wholes.Value;
        _wholes.Value = [];

        try
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new ArgumentException("it names no path");
                }

                foreach (var asked in Spelled(path, _ground.WorkingDirectory, matchers: matchers))
                {
                    if (decide(asked, Resolved(asked)).Refusal() is { } denied)
                    {
                        return denied;
                    }
                }

                return AgentPolicyAnswer.Allow;
            }
            catch (Exception exception) when (Undecidable(exception))
            {
                return Undecided(path, exception);
            }
        }
        finally
        {
            _resolutions.Value = outerResolutions;
            _kinds.Value = outerKinds;
            _wholes.Value = outerWholes;
        }
    }

    /// <summary>
    /// Every place <paramref name="path"/> may reach, each spelled whole as the system would reach
    /// it: a home expanded (<c>~</c>, <c>$HOME</c>, <c>$USERPROFILE</c>, <c>%USERPROFILE%</c>), made
    /// absolute against <paramref name="directory"/> as <see cref="Plain"/> makes one. On Windows a
    /// shell's spelling of a drive - <c>/c/x</c> as Git Bash spells <c>C:\x</c>, <c>/cygdrive/c/x</c>,
    /// <c>/mnt/c/x</c> - reaches the drive in the shell that spells it so and <c>\c\x</c> on the
    /// current drive in one that does not: both places are given, the drive's first, and a refusal
    /// holds where it holds for either. On Windows a segment spelled as a short name the system gave no
    /// long name - its path is not there when this reads it, and the place may be made after the path
    /// is read - is read as each name of a guarded place it could shorten as well
    /// (<see cref="WindowsNames.Lengthened"/>).
    /// </summary>
    /// <param name="path">The path, as a file tool asks it.</param>
    /// <param name="directory">Where it is read from.</param>
    /// <param name="matchers">The patterns the decision asking matches a path by, each of which tells two readings apart (<see cref="Lengthenings"/>); null where none does.</param>
    private IReadOnlyList<string> Spelled(string path, string directory, IReadOnlyList<(DssHarness.Core.Repository.GlobPattern Pattern, string Root, StringComparison Comparison)>? matchers = null)
    {
        var text = HomeExpanded(path.Trim(), _platform.HomeDirectory);
        IReadOnlyList<string> readings = OnWindows && DriveSpelled(text) is { } drive ? [drive, text] : [text];

        // A short name the system gave no long one - its path is not there yet - may be any guarded name it could shorten:
        // read one of each way its readings stand to the decisions (Lengthenings), never every one of them.
        return [.. readings.Select(reading => Plain(reading, directory))
            .SelectMany(whole => OnWindows ? Lengthenings(whole, matchers) : [whole])
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// <paramref name="path"/> made absolute against <paramref name="directory"/> as the runtime makes
    /// it - on Windows each segment read as Windows reads it, its trailing dots and spaces and an NTFS
    /// stream's or attribute's suffix gone (<see cref="WindowsNames.Trimmed"/>), and each short name along
    /// it given as its long name, as far as it exists - and on
    /// Windows with no device prefix left (<see cref="Undeviced"/>): dropped from the text, and from
    /// what the runtime makes of it, which turns a prefix spelled with mixed separators
    /// (<c>\/?/C:/x</c>) into one of its own (<c>\\?\C:\x</c>). The one spelling of every place this
    /// compares: a path asked, where it resolves, and the ground's own.
    /// </summary>
    private string Plain(string path, string directory)
    {
        // A name one Windows reads as its device (NUL, COM1.txt) is to another Windows, and to the shells on it, the
        // file of that name: read as that file - the device reaches nothing to decide, the file may lie anywhere. Each
        // segment is read as Windows reads it, its trailing dots and spaces and a stream's suffix gone (WindowsNames).
        var prefixless = Undeviced(path);
        var device = OnWindows && ReferenceEquals(prefixless, path) && IsDevice(path);
        var named = OnWindows ? WindowsNames.Trimmed(prefixless) : prefixless;
        var whole = device
            ? Path.Join(Path.GetFullPath(Path.GetDirectoryName(named) is { Length: > 0 } parent ? parent : ".", directory), Path.GetFileName(named))
            : Path.GetFullPath(named, directory);

        // Each prefix dropped shortens the path, so the runtime's spelling of it is plain in a few turns.
        for (var undeviced = Undeviced(whole); !ReferenceEquals(undeviced, whole); undeviced = Undeviced(whole))
        {
            whole = Path.GetFullPath(undeviced, directory);
        }

        return whole;
    }

    /// <summary>
    /// A path as it resolves, its links followed, spelled as <see cref="Plain"/> spells it: a link's target may name its
    /// place with a device prefix. A device-named file this Windows resolves to the device is the file in its directory's
    /// place, that directory's links followed, as <see cref="Plain"/> reads it.
    /// </summary>
    /// <remarks>
    /// The one decision of a path holds what each path it asked resolved to (<see cref="_resolutions"/>): a decision reads
    /// one disk, so a path asked again - each spelling of it, read against the same places - is given what it resolved to,
    /// never walked on the disk twice.
    /// </remarks>
    private string Resolved(string path)
    {
        var known = _resolutions.Value;

        if (known is not null && known.TryGetValue(path, out var resolved))
        {
            return resolved;
        }

        // A path no link stands along resolves to itself: read of the kinds this decision already found at each of its
        // directories, so a path beneath a directory the decision found empty on the disk is not walked again.
        var answer = known is not null && ResolvesToItself(path) ? path : ResolvedOnDisk(path);

        // Set by place, never added: the path may have been resolved at the boundary another resolution confirmed.
        if (known is not null)
        {
            known[path] = answer;
        }

        return answer;
    }

    /// <summary>
    /// Whether <paramref name="path"/> resolves to itself: every directory along it one the decision found on the disk
    /// and none a link, and no separator at its end - so the walk that follows links reads the path it is given. Each
    /// directory's kind is asked once a decision (<see cref="KindAt"/>), shared by every path that passes through it; and
    /// where the walk stops, at a name that is no directory, the disk's own resolver is asked once at the boundary it
    /// stops on (<see cref="ResolvedOnce"/>), for a file system may refuse to resolve a name whose kind it reads fine -
    /// a refusal is the caller's to see, as the walk's own would be.
    /// </summary>
    private bool ResolvesToItself(string path)    {
        if (!Path.IsPathRooted(path) || path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return false;
        }

        var root = Path.GetPathRoot(path)!.Length;

        for (var at = root; at < path.Length;)
        {
            var end = path.IndexOfAny(['/', '\\'], at);

            if (end < 0)
            {
                end = path.Length;
            }

            if (end == at)
            {
                return false;
            }

            switch (KindAt(path[..end]))
            {
                case PathKind.Link:
                    return false;
                case PathKind.None or PathKind.File:
                    // The walk that follows links stops at this name, probing nothing beneath it: what it does probe - the
                    // directories above, and this name - the resolver is asked of at the first name past it, or the path
                    // itself where the name is the path's last.
                    return ResolvedOnce(Boundary(path, end + 1)) == Boundary(path, end + 1);
            }

            at = end + 1;
        }

        // Every directory along it is on the disk and none a link: the walk that follows them reads the path it is given.
        return true;
    }

    /// <summary><paramref name="path"/> to its first separator past <paramref name="from"/> - the whole of it where the separator does not stand: the first name past a missing directory, as the walk that follows links stops at it.</summary>
    private static string Boundary(string path, int from)
    {
        var end = from >= path.Length ? path.Length : path.IndexOfAny(['/', '\\'], from);

        return path[..(end < 0 ? path.Length : end)];
    }

    /// <summary>
    /// <see cref="ResolvedOnDisk"/> kept for the decision (<see cref="_resolutions"/>): a path the decision asks to resolve
    /// again is given what it resolved to, and a disk that refuses to resolve it refuses to the caller as it did before.
    /// </summary>
    private string ResolvedOnce(string path)
    {
        var known = _resolutions.Value;

        if (known is not null && known.TryGetValue(path, out var resolved))
        {
            return resolved;
        }

        var answer = ResolvedOnDisk(path);

        // Set by place, never added: the path may be the very boundary another resolution is confirming.
        if (known is not null)
        {
            known[path] = answer;
        }

        return answer;
    }

    /// <summary><see cref="Resolved"/> asked of the disk itself.</summary>
    private string ResolvedOnDisk(string path)
    {
        var resolved = _fileSystem.ResolveLinks(path);

        try
        {
            return Plain(resolved, _ground.WorkingDirectory);
        }
        catch (NotSupportedException) when (OnWindows && IsDevice(path) && Path.GetDirectoryName(path) is { Length: > 0 } parent)
        {
            return Path.Join(Resolved(parent), Path.GetFileName(path));
        }
    }

    /// <summary>
    /// Where each path the decision being made resolved to, by its spelling: one decision reads one disk, so its paths'
    /// resolutions are its own to keep. Null outside a decision, where every ask walks the disk. Held per decision by
    /// the decision's own asynchronous flow, as <see cref="_wholes"/> is.
    /// </summary>
    private readonly AsyncLocal<Dictionary<string, string>?> _resolutions = new();

    /// <summary>
    /// <paramref name="path"/> without the device prefix at its start, on Windows - <c>\\?\</c>,
    /// <c>\\.\</c> and <c>\??\</c>, in either separator, <c>UNC\</c> after one given as the
    /// <c>\\</c> of the share it names - and the path itself where it has none, or where the
    /// platform is another, whose system reads no prefix and where the runtime spells the path as
    /// that system reaches it.
    /// </summary>
    /// <exception cref="NotSupportedException">The prefix names a device that is no drive and no share - a volume by its id, a pipe - whose place this cannot tell, so no decision is made on it.</exception>
    private string Undeviced(string path)
    {
        if (!OnWindows
            || path.Length < 4
            || !IsSeparator(path[0])
            || !IsSeparator(path[3])
            || !((IsSeparator(path[1]) && path[2] is '?' or '.') || (path[1] == '?' && path[2] == '?')))
        {
            return path;
        }

        var rest = path[4..];

        if (rest.Length >= 4 && rest.StartsWith("UNC", StringComparison.OrdinalIgnoreCase) && IsSeparator(rest[3]))
        {
            return @"\\" + rest[4..];
        }

        return rest.Length >= 2 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && (rest.Length == 2 || IsSeparator(rest[2]))
            ? rest
            : throw new NotSupportedException($"'{path}' names a device that is no drive and no share, whose place this cannot tell");
    }

    /// <summary>
    /// The drive a shell's POSIX spelling of one names - <c>/c/x</c> as Git Bash and MSYS spell
    /// <c>C:\x</c>, <c>/cygdrive/c/x</c> as Cygwin does, <c>/mnt/c/x</c> as WSL does - as Windows
    /// spells it; null where the path spells no drive so.
    /// </summary>
    private static string? DriveSpelled(string path)
    {
        foreach (var mount in new[] { "/", "/cygdrive/", "/mnt/" })
        {
            if (path.StartsWith(mount, StringComparison.OrdinalIgnoreCase)
                && path.Length > mount.Length
                && char.IsAsciiLetter(path[mount.Length])
                && (path.Length == mount.Length + 1 || path[mount.Length + 1] == '/'))
            {
                return $"{char.ToUpperInvariant(path[mount.Length])}:\\{path[(mount.Length + 1)..].TrimStart('/')}";
            }
        }

        return null;
    }

    /// <summary>Whether the platform is Windows, whose paths take a device prefix and a shell's spelling of a drive.</summary>
    private bool OnWindows => _platform.Current is PlatformId.Windows;

    /// <summary>Whether <paramref name="character"/> separates a path on Windows, either way it is written.</summary>
    private static bool IsSeparator(char character) => character is '\\' or '/';

    /// <summary>
    /// A tilde's prefix the shell expands, before a separator or the path's end: <c>~+</c>, <c>~-</c>, the directory
    /// stack's <c>~N</c>, <c>~+N</c> and <c>~-N</c>, or <c>~name</c> - the separator after the name, where one stands,
    /// matched too, so what follows the prefix is read from the name's end.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex TildeName = LinearRegex.Compile(@"^~(?<name>[+-]?[0-9]+|[+-]|[A-Za-z0-9._][A-Za-z0-9._-]*)(?:$|[/\\])");

    /// <summary>
    /// <paramref name="path"/> with a home at its start expanded to <paramref name="home"/>: <c>~</c>, <c>$HOME</c>,
    /// <c>${HOME}</c>, <c>$env:HOME</c>, <c>$USERPROFILE</c>, <c>${USERPROFILE}</c>, <c>$env:USERPROFILE</c> and
    /// <c>%USERPROFILE%</c> - and the shell's other tildes: <c>~+</c> where it stands, <c>~name</c> that user's home beside
    /// <paramref name="home"/>. The one reading of a home a path names: a file tool's, and a word of every line the tool
    /// reads as a command (a set-up's).
    /// </summary>
    /// <param name="path">The path, as a file tool asks it or a word of a command spells it.</param>
    /// <param name="home">The user's home.</param>
    /// <param name="tildeExpands">
    /// Whether the shell expands a tilde at the path's start (<see cref="NamedPath.TildeExpands"/>): where it does not - a
    /// value a program reads out of its word (<c>git log @~1</c>), a quoted word - its tilde of a variable, <c>~+</c>,
    /// <c>~-</c> or the stack's, is the text it spells, read where the path is; a home is read as one still, as a program
    /// that reads one itself reads it.
    /// </param>
    /// <exception cref="NotSupportedException">
    /// It begins with <c>~-</c>, where the shell stood before, or with the directory stack's <c>~N</c>, <c>~+N</c> or
    /// <c>~-N</c>, which this does not know, and the shell expands it.
    /// </exception>
    internal static string HomeExpanded(string path, string home, bool tildeExpands = true)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(home);

        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal))
        {
            return home + path[1..];
        }

        if (!tildeExpands && CommandAnalysis.VariableTilde(path, quoted: null) > 0)
        {
            return path;
        }

        // bash's ~+ is where the shell stands, the path after it read there - and every value the string gives PWD, read
        // beside it (CommandAnalysis.Substituted); its ~- is where the shell stood before, and ~N, ~+N and ~-N a directory of
        // the stack pushd keeps, which this does not know; and ~name is that user's home, read beside the user's own, where
        // homes stand together.
        if (TildeName.Match(path) is { Success: true } tilde)
        {
            var named = tilde.Groups["name"];
            var name = named.Value;
            var rest = path[(named.Index + named.Length)..];

            return name switch
            {
                "+" => rest.Length > 0 ? rest[1..] : ".",
                "-" => throw new NotSupportedException($"'{path}' names where the shell stood before this command, which this does not know"),
                _ when name.TrimStart('+', '-') is { Length: > 0 } stack && stack.All(char.IsAsciiDigit)
                    => throw new NotSupportedException($"'{path}' names a directory of the stack pushd keeps, which this does not know"),
                _ when Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(home)) is { } homes => Path.Join(homes, name) + rest,
                _ => path,
            };
        }

        foreach (var named in new[] { "${HOME}", "$HOME", "$env:HOME", "${USERPROFILE}", "$USERPROFILE", "$env:USERPROFILE", "%USERPROFILE%" })
        {
            if (path.StartsWith(named, StringComparison.OrdinalIgnoreCase)
                && (path.Length == named.Length || path[named.Length] is '/' or '\\'))
            {
                return home + path[named.Length..];
            }
        }

        return path;
    }

    /// <summary>The rule a call is denied by where it cannot be decided: by this policy, or by the engine whose deciding of it failed.</summary>
    public const string UndecidedRule = "undecided";

    /// <summary>Whether <paramref name="exception"/> is one a decision this cannot make throws: the path or the command is one it cannot read, or the file system would not answer.</summary>
    private static bool Undecidable(Exception exception)
        => exception is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or System.Security.SecurityException;

    /// <summary>
    /// The answer where this tool cannot decide: denied, never allowed, for nothing runs while the
    /// tool that would answer cannot - with why, so the fault is not lost in the refusal.
    /// </summary>
    private static AgentPolicyAnswer Undecided(string subject, Exception exception)
        => new AgentPolicyAnswer.Denied(
            UndecidedRule,
            AgentPolicySource.Builtin,
            $"this tool could not decide '{subject}' ({exception.Message}): it denies what it cannot decide");

    /// <summary>
    /// The first path rule of <paramref name="verb"/> that matches the path, as asked or as
    /// resolved, against any of the agent's roots - the read roots, and for a write the writable
    /// roots beside them, for a write may fall in a root no read names - or allow where none does.
    /// </summary>
    private AgentPolicyAnswer Matched(AgentRuleVerb verb, string asked, string resolved)
    {
        var roots = verb is AgentRuleVerb.Write ? _allRoots : _refusalReadRoots;

        foreach (var (rule, declared) in _rules.Where(pair => pair.Rule.Verb == verb))
        {
            foreach (var root in roots)
            {
                foreach (var form in new[] { asked, resolved })
                {
                    if (BeneathOf(root, form, Refusals) is { } relative && rule.Matches(relative, Refusals))
                    {
                        return DeniedBy(declared, form);
                    }
                }
            }
        }

        return AgentPolicyAnswer.Allow;
    }

    /// <summary>The denial a restriction refuses with: its rule, and where the rule stands, and the action's own path.</summary>
    private static AgentPolicyAnswer.Denied DeniedBy(AgentRestriction declared, string subject)
    {
        var source = declared.Source is AgentPolicySource.Config ? "agentPolicy.restrictions" : "this agent";

        return new AgentPolicyAnswer.Denied(
            declared.Text,
            declared.Source,
            $"'{subject}' is denied by {declared.Text}, a restriction of {source}");
    }

    /// <summary>The path made absolute as the runtime makes it - on Windows each short name along it given as its long name, as far as it exists - its trailing separator gone.</summary>
    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Every directory of the ground, resolved once and spelled as every path asked is, its duplicates gone.</summary>
    private IReadOnlyList<string> Resolve(IReadOnlyList<string> directories)
        => [.. directories
            .Select(directory => Resolved(Whole(directory)))
            .Distinct(StringComparer.FromComparison(_platform.PathComparison))];
}
