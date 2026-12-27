using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Processes;

/// <summary>
/// The one table of the programs that run one of their arguments as code or as a command, by the program's name: each row
/// a program that takes code on its command line - a shell's, an interpreter's, an editor's or a debugger's, and
/// cross-env's words, which it rewrites before it runs them (<see cref="ProgramRole.InlineCode"/>, with the options that
/// hand it its code, past the version Windows' Python launcher takes first, <see cref="LaunchesVersion"/>) - one that
/// runs a command, a package
/// or a program its arguments name - a wrapper, a runner of another user, session, machine or container, a package
/// runner or manager (<see cref="ProgramRole.Wrapper"/>, with where the command it runs begins among its words, and the
/// options of its own that hand it code or a command besides: env's <c>-S</c>, flock's <c>-c</c>, sudo's <c>-s</c>; or
/// have it rewrite its command's words by what it reads, which no row models: xargs' <c>-I</c>; or hand them to a shell
/// where no option of it runs them as written: wsl's, but after its <c>-e</c>, its command run on a WSL distribution,
/// <see cref="ProgramRow.Elsewhere"/>) - or
/// one that runs code or a command only where one of its options hands it one, its other words plain
/// (<see cref="ProgramRole.OptionCode"/>: git's <c>-c</c> and the subcommands that run a command, make's <c>SHELL=</c>,
/// tar's <c>--to-command</c>, rsync's <c>-e</c>, scp's and sftp's <c>-S</c>, rg's <c>--pre</c>). A program the table does
/// not hold is plain: none of its arguments is code or a command it runs. Read by the program's name (<see cref="Name"/>),
/// with its version after it (<see cref="IsVersionOf"/>), and never by a grammar: a row says what its program may do with
/// any of its words, and nothing reads past what a row says - where a wrapper's command begins is read by its row's own
/// options alone (<see cref="DirectoryOf"/>, its <c>begins</c>), whether a word hands a program code by its row's options alone
/// (<see cref="HandsCode"/>), and a row that cannot say it answers that it cannot. A batch file is a row of its own, by
/// what it is rather than by its name (<see cref="BatchFile"/>).
/// </summary>
internal static class ProgramTable
{
    /// <summary>
    /// The ends of a Windows program's name folded away where it is read for what it is (<see cref="Name"/>): what Windows
    /// finds a command by, and what may name one - read cautiously, as a name read as one it is not can only make a command
    /// heavier or refused.
    /// </summary>
    internal static readonly IReadOnlyList<string> ProgramEnds = [".exe", ".com", ".cmd", ".bat", ".ps1", ".dll"];

    /// <summary>
    /// The ends of a Windows program's name a step's start reaches a program by (<see cref="Starts"/>): a program's
    /// (<c>.exe</c>, <c>.com</c>) and a batch file's, which cmd runs (<c>.cmd</c>, <c>.bat</c>, <see cref="BatchFiles.Is"/>) -
    /// a name with any other end is looked for as written, as a file nothing starts (<c>cmake.ps1</c>, <c>cmake.dll</c>).
    /// </summary>
    internal static readonly IReadOnlyList<string> StartedEnds = [".exe", ".com", ".cmd", ".bat"];

    /// <summary>
    /// The values of npm's <c>--location</c> that run its command in a place outside the run's own tree: the global
    /// directory, and the user's (npm/cli's config definitions, location).
    /// </summary>
    private static readonly IReadOnlyList<string> GlobalLocations = ["global", "user"];

    /// <summary>
    /// The keywords of an ssh client's configuration, given by its <c>-o</c>, that run a program or code of the machine it
    /// runs on, or read files a glob names (ssh_config(5)): <c>ProxyCommand</c>, <c>LocalCommand</c> and
    /// <c>KnownHostsCommand</c>, run through the user's shell; <c>Match exec</c>, run so too; <c>PKCS11Provider</c> and
    /// <c>SecurityKeyProvider</c>, the libraries it loads; <c>XAuthLocation</c>, the program it runs; and <c>Include</c>,
    /// whose files a glob may name. Read without regard to case, as ssh reads its keywords.
    /// </summary>
    private static readonly IReadOnlyList<string> SshCommandKeys =
        ["ProxyCommand", "LocalCommand", "KnownHostsCommand", "Match", "PKCS11Provider", "SecurityKeyProvider", "XAuthLocation", "Include"];

    /// <summary>
    /// rsync's long options that take a value, by its manual's summary of its options and the other names its text gives
    /// them (<c>--cc</c>, <c>--zc</c>, <c>--zl</c>, <c>--zt</c>, <c>--time-limit</c>): each takes the next word where no
    /// <c>=</c> glues its value, so that word is none of its operands (<see cref="HostedOperands.Of"/>).
    /// </summary>
    private static readonly IReadOnlyList<string> RsyncValued =
    [
        "--info", "--debug", "--stderr", "--checksum-choice", "--cc", "--backup-dir", "--suffix", "--chmod", "--rsh",
        "--rsync-path", "--usermap", "--groupmap", "--chown", "--timeout", "--contimeout", "--block-size", "--max-size",
        "--min-size", "--max-alloc", "--max-delete", "--partial-dir", "--modify-window", "--temp-dir", "--compare-dest",
        "--copy-dest", "--link-dest", "--compress-choice", "--zc", "--compress-level", "--zl", "--compress-threads", "--zt",
        "--skip-compress", "--filter", "--exclude", "--exclude-from", "--include", "--include-from", "--files-from",
        "--copy-as", "--address", "--port", "--sockopts", "--outbuf", "--remote-option", "--out-format", "--log-file",
        "--log-file-format", "--password-file", "--early-input", "--bwlimit", "--stop-after", "--time-limit", "--stop-at",
        "--write-batch", "--only-write-batch", "--read-batch", "--protocol", "--iconv", "--checksum-seed", "--nice",
        "--config", "--dparam",
    ];

    /// <summary>
    /// The options of git's merge, pull and rebase whose value names the merge strategy it runs, by their docs: a strategy git
    /// does not hold is the program <c>git-merge-&lt;strategy&gt;</c> it finds and runs (<see cref="CodeCommand.Choosing"/>).
    /// </summary>
    private static readonly IReadOnlyList<string> GitStrategy = ["-s", "--strategy"];

    /// <summary>The options of git's difftool and mergetool whose value names the tool it runs, by their docs (<see cref="CodeCommand.Choosing"/>).</summary>
    private static readonly IReadOnlyList<string> GitTool = ["-t", "--tool"];

    /// <summary>
    /// Where gem's command stands among its name and its words, as its command_manager.rb's process_args reads them: its
    /// first word, but after <c>-C</c> and the directory after it where that is its first; -1 where none does. Any other
    /// first word with a dash, an invalid option, ends gem: it stands as the command, none of whose words moves it.
    /// </summary>
    /// <param name="words">gem's name and its words, those it takes out first gone (<see cref="DirectoryMoves.TakenOut"/>).</param>
    private static int GemCommandAt(IReadOnlyList<string> words)
        => (words.Count > 1 && words[1] == "-C" ? 3 : 1) is var at && at < words.Count ? at : -1;

    /// <summary>The value an option of node's names a module by, which is code where it is a <c>data:</c> URL, as ECMAScript's modules read one.</summary>
    private static readonly IReadOnlyList<string> DataUrl = ["data:"];

    /// <summary>
    /// The options of pnpm's move that take no value, each set or unset as its parser reads a boolean
    /// (<see cref="ProgramRow.Flags"/>): its <c>-r</c>, <c>-w</c>, <c>-g</c> and their long names, and its
    /// <c>--ignore-workspace</c> (<see cref="WorkspaceRecursion.Ignoring"/>), pnpm 11's universal options (pnpm's
    /// cmd/index.ts GLOBAL_OPTIONS, Boolean) and pnpm 12's clap flags (cli_command.rs, SetTrue) alike.
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmFlags = ["-r", "--recursive", "-w", "--workspace-root", "-g", "--global", "--ignore-workspace"];

    /// <summary>
    /// The variables pnpm reads the directory of its workspace from in the place of its search for one, in the order it
    /// reads them, the first set to any text naming it (pnpm 11's workspace/root-finder WORKSPACE_DIR_ENV_VARS, pnpm 12's
    /// crates/workspace root_finder.rs).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmWorkspaceVariables =
        ["PNPM_CONFIG_WORKSPACE_DIR", "pnpm_config_workspace_dir", "NPM_CONFIG_WORKSPACE_DIR", "npm_config_workspace_dir"];

    /// <summary>
    /// The variables that give npm its options that run its command elsewhere (<see cref="DirectoryMoves.Variables"/>): its
    /// <c>npm_config_</c> and the option's name, in any letter case (npm 11.6.2's workspaces/config/lib/index.js, loadEnv:
    /// <c>/^npm_config_/i</c>, the name after it in lower case), an option a word gives standing over it. Its
    /// <c>npm_config_prefix</c> names the global directory alone: npm takes the project's from its words (loadLocalPrefix:
    /// <c>this.#get('prefix', 'cli')</c>).
    /// </summary>
    private static readonly IReadOnlyList<OptionVariable> NpmVariables =
    [
        new("--workspace", "npm_config_workspace") { AnyCase = true },
        new("--workspaces", "npm_config_workspaces") { AnyCase = true },
        new("--global", "npm_config_global") { AnyCase = true },
        new("--location", "npm_config_location") { AnyCase = true },
        new("--include-workspace-root", "npm_config_include_workspace_root") { AnyCase = true },
    ];

    /// <summary>
    /// The variables that give pnpm its options that run its command elsewhere (<see cref="DirectoryMoves.Variables"/>), each
    /// name whole in capitals or in none (pnpm 11.29.0's config/reader env.ts, getEnvKeySuffix), applied where no word gives
    /// the option (getConfig/envVars.ts, applyEnvVarSettings). Its <c>filter</c>, <c>filter-prod</c> and
    /// <c>workspace-root</c> choose among a recursive run's packages alone and make no run one (selectWorkspaceProjects.ts),
    /// its <c>recursive</c> is no setting (types.ts), and its <c>global-dir</c> names the global directory without running
    /// anything there. pnpm 12 reads none of these from its environment (v12.28.0's crates/config, env_overlay.rs).
    /// </summary>
    private static readonly IReadOnlyList<OptionVariable> PnpmMovingVariables =
        [new("--dir", "PNPM_CONFIG_DIR", "pnpm_config_dir"), new("--global", "PNPM_CONFIG_GLOBAL", "pnpm_config_global")];

    /// <summary>
    /// How pnpm runs <paramref name="commands"/> in each package of the workspace it finds above the directory it reads its
    /// words in, where none of its words asks it to (<see cref="DirectoryMoves.Workspace"/>): by the nearest
    /// <c>pnpm-workspace.yaml</c> (root-finder's findWorkspaceDir, root_finder.rs find_workspace_dir_by_walk) or the
    /// directory its variables name in its place; its list, ls, ll and la only where they read their words in the
    /// workspace's own directory, the nearest project's (pnpm 11's selectWorkspaceProjects.ts staysSingleProjectInSubdirectory,
    /// pnpm 12's options.rs promote_recursive_by_default); never given its <c>--ignore-workspace</c>, which both versions
    /// read as no workspace.
    /// </summary>
    /// <param name="commands">Its commands that do so, each by every name it takes.</param>
    private static WorkspaceRecursion PnpmWorkspace(params IReadOnlyList<string> commands)
        => new("pnpm-workspace.yaml", commands, "in each package of the workspace its nearest pnpm-workspace.yaml above the directory it reads its words in makes")
        {
            AtItsRoot = ["list", "ls", "ll", "la"],
            Project = ProjectWalk.Pnpm,
            Ignoring = ["--ignore-workspace"],
            Variables = PnpmWorkspaceVariables,
        };

    /// <summary>
    /// The words pnpm 11's run and exec expand their <c>--parallel</c> to (run.ts shorthands): its <c>--recursive</c> among
    /// them, so it runs in each workspace package.
    /// </summary>
    private const string PnpmParallel = "--workspace-concurrency=Infinity --no-sort --stream --recursive";

    /// <summary>
    /// pnpm's words that, standing as its command, run the command after them as its <c>-r</c> does, each with that option:
    /// recursive, multi and m (pnpm 11's exploratory.ts RECURSIVE_CMDS, pnpm 12's parse_boundary.rs COMMAND_PREFIXES).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> PnpmRecursive =
        new Dictionary<string, string>(StringComparer.Ordinal) { ["recursive"] = "-r", ["multi"] = "-r", ["m"] = "-r" };

    /// <summary>
    /// pnpm 12's commands as its parse_boundary.rs reads where its own options end (<see cref="ProgramVerbs"/>): run, exec,
    /// dlx and create at the name of what they run (COMMANDS_TAKING_A_FOREIGN_COMMAND_LINE), test, start and stop at
    /// themselves (SCRIPT_SHORTCUTS), and with at its version, after which the next word stands as its command again - the
    /// pnpm it starts given the words after the version (cli_args/with.rs spawn_pnpm), or for <c>with current</c> this one
    /// (PreCommandPrefixes); any other it holds reads its options to its last word. Its <c>pm</c> passed over before its
    /// command, and none read past its separator (command_boundary).
    /// </summary>
    private static readonly ProgramVerbs PnpmTwelveVerbs = new(
        [
            ProgramVerb.Ending(VerbEnds.AtName, "run", "exec", "dlx", "create"),
            ProgramVerb.Ending(VerbEnds.AtCommand, "test", "start", "stop"),
            ProgramVerb.Ending(VerbEnds.Resumes, "with"),
        ],
        PnpmRecursive)
    {
        Prefixes = ["pm"],
    };

    /// <summary>
    /// pnpm 12's reading of its words (pnpm/pnpm's crates/cli at v12.28.0, clap), read beside pnpm 11's
    /// (<see cref="ProgramRow.AlsoReadBy"/>): a long option by its whole name alone - clap takes no abbreviation - its value
    /// after an <c>=</c> or the next word; a word of one dash a cluster of short options, a letter that takes a value
    /// taking the rest of it, its global ones -C and -F (cli_command.rs); a flag set by its name or unset by its
    /// <c>--no-</c> one, either given a boolean after an <c>=</c> (boolean_negations.rs, boolean_values.rs); its options
    /// ended by a <c>--</c> and where its command hands the rest on (<see cref="PnpmTwelveVerbs"/>, read by
    /// <see cref="Commanded"/>); <c>--dir</c> and its
    /// <c>-C</c> the directory, and <c>--prefix</c>, their alias, dropped where they are given (renamed_options.rs
    /// drop_shadowed_aliases), two of them naming different directories untold - it refuses <c>--dir</c> twice; <c>-r</c>,
    /// <c>-F</c>, <c>-w</c> and their long names as pnpm 11's, and its global <c>--parallel</c> flag, which makes any
    /// command recursive (options.rs apply_parallel_run_options); and of the <c>--config.</c> keys only those its tables claim
    /// (config_overrides/tables.rs: <c>global-dir</c>), the rest settings nothing reads. A letter it does not hold read as a
    /// flag, the cautious side: it reads more, never less. Its install, i, dedupe, prune, install-test, it, import, list,
    /// ls, ll, la, why, peers, ci, clean-install, ic and install-clean run in each package of the workspace it finds above
    /// where it reads its words (commands.rs recursive_by_default, its clap names and aliases).
    /// </summary>
    private static readonly VersionReading PnpmTwelve = new(
        new(["--dir", "-C"])
        {
            Yielding = ["--prefix"],
            Agreeing = true,
            Itself = true,
            Untold = DirectoryUntold.After(
                "in the workspace's root its -w finds, in each workspace package its -r, --parallel or --filter chooses, or in the global directory its -g or --global-dir names",
                "-w",
                "--workspace-root",
                "-r",
                "--recursive",
                "--parallel",
                "-F",
                "--filter",
                "--filter-prod",
                "-g",
                "--global",
                "--global-dir",
                "--config.global-dir").Choosing(["global"], "--location"),
            Workspace = PnpmWorkspace(
                "install", "i", "dedupe", "prune", "install-test", "it", "import", "list", "ls", "ll", "la", "why", "peers", "ci", "clean-install", "ic", "install-clean"),
        })
    {
        Abbreviated = false,
        ValuedLetters = "CF",
        Flags = [.. PnpmFlags, "--parallel"],
        Verbs = PnpmTwelveVerbs,
    };

    /// <summary>
    /// The letters of dart's and flutter's short options that take a value, every command's together, for which command a
    /// word's is is not read: a define's <c>-D</c>, a device's <c>-d</c>, an output's <c>-o</c>, and their tests' preset,
    /// names, tags, platform, compiler, concurrency and reporter (Dart 3.10.4's pkg/dartdev, package:test's runner, Flutter
    /// 3.38.5's packages/flutter_tools/lib/src/commands) - so a <c>C</c> in such a value, <c>-DCI=true</c>, moves nothing.
    /// </summary>
    private const string DartLetters = "DdoPNntxpcjr";

    /// <summary>
    /// Maven's options of more than one letter, by each name it reads with one dash or two (Maven 3.10.3's maven-embedder's
    /// CLIManager.java): a word naming one is that option, never a cluster of its letters, an <c>-f</c> among them (its
    /// <c>-fae</c>, its <c>-rf</c>).
    /// </summary>
    private static readonly IReadOnlyList<string> MavenNames =
    [
        "help", "define", "offline", "version", "quiet", "debug", "errors", "non-recursive", "update-snapshots", "UM", "update-metadata", "UA",
        "update-artifacts", "activate-profiles", "batch-mode", "nsu", "no-snapshot-updates", "strict-checksums", "lax-checksums", "settings", "gs",
        "global-settings", "toolchains", "gt", "global-toolchains", "ff", "fail-fast", "fae", "fail-at-end", "fn", "fail-never", "rf", "resume-from",
        "pl", "projects", "am", "also-make", "amd", "also-make-dependents", "log-file", "show-version", "emp", "encrypt-master-password", "ep",
        "encrypt-password", "threads", "builder", "ntp", "no-transfer-progress", "itr", "ignore-transitive-repositories", "artifacts-update-policy",
        "metadata-update-policy", "npr", "no-plugin-registry", "cpu", "check-plugin-updates", "up", "update-plugins", "npu", "no-plugin-updates",
        "llr", "legacy-local-repository", "raw-streams", "color",
    ];

    /// <summary>
    /// Gradle's options by their long names, which it reads with one dash or two (Gradle 9.9.4's command line interface
    /// reference; CommandLineParser.java): a word naming one is that option, never its first letter given the rest (its
    /// <c>-parallel</c>, its <c>-profile</c>).
    /// </summary>
    private static readonly IReadOnlyList<string> GradleNames =
    [
        "help", "version", "show-version", "stacktrace", "full-stacktrace", "quiet", "warn", "info", "debug", "console", "console-unicode",
        "warning-mode", "gradle-user-home", "project-cache-dir", "init-script", "include-build", "dry-run", "task-graph", "write-verification-metadata",
        "dependency-verification", "export-keys", "refresh-keys", "refresh-dependencies", "write-locks", "update-locks", "continue", "no-rebuild",
        "rerun", "rerun-tasks", "exclude-task", "offline", "build-cache", "no-build-cache", "configuration-cache", "no-configuration-cache",
        "configuration-cache-problems", "configure-on-demand", "no-configure-on-demand", "daemon", "no-daemon", "foreground", "stop", "status",
        "priority", "max-workers", "parallel", "no-parallel", "problems-report", "no-problems-report", "scan", "no-scan", "watch-fs", "no-watch-fs",
        "profile", "continuous", "non-interactive", "settings-file", "build-file", "system-prop", "project-prop", "isolated-projects",
        "no-isolated-projects", "property-upgrade-report",
    ];

    /// <summary>
    /// How yarn 1 hands words of its command on to what its command runs (yarn 1.22.22's src/cli/index.js): its command the
    /// first word that is no option nor follows one of its own that takes a value (firstNonFlagIndex, commander.optionFor
    /// over the options it declares there, a value required or optional); its run, create, node, workspaces and workspace
    /// keep that many words right after it as its own (PROXY_COMMANDS: 1, 1, 0, 1, 2, args.splice), and an <c>--into</c>
    /// right after them with its value, and hand the rest on; a word none of its commands is (src/cli/commands/index.js and
    /// src/cli/aliases.js) it puts back before those words and runs as its run (<c>args.unshift(commandName); commandName =
    /// 'run'</c>, before PROXY_COMMANDS is asked), so that word is its run's script's name, its own as the one word run keeps
    /// is, and an <c>--into</c> right after it its own with its value - its <c>set version</c>, its policies' command, read
    /// so too, the cautious side; and given a <c>--</c> anywhere it hands nothing on so.
    /// </summary>
    internal static readonly ProxiedWords YarnProxied = new(
        new Dictionary<string, int>(StringComparer.Ordinal) { ["run"] = 1, ["create"] = 1, ["node"] = 0, ["workspaces"] = 1, ["workspace"] = 2 },
        new HashSet<string>(StringComparer.Ordinal)
        {
            "access", "add", "audit", "autoclean", "bin", "cache", "check", "config", "create", "dedupe", "exec", "generateLockEntry",
            "generate-lock-entry", "global", "help", "import", "info", "init", "install", "licenses", "link", "lockfile", "login",
            "logout", "list", "node", "outdated", "owner", "pack", "policies", "prune", "publish", "remove", "run", "tag", "team",
            "unplug", "unlink", "upgrade", "upgradeInteractive", "upgrade-interactive", "version", "versions", "why", "workspaces",
            "workspace",
        },
        "run",
        [
            "--use-yarnrc", "--prod", "--production", "--link-folder", "--global-folder", "--modules-folder", "--preferred-cache-folder",
            "--cache-folder", "--mutex", "--emoji", "--cwd", "--proxy", "--https-proxy", "--registry", "--network-concurrency",
            "--network-timeout", "--scripts-prepend-node-path", "--otp",
        ],
        "--into");

    /// <summary>
    /// The rows: each program that runs one of its arguments as code or as a command, by every name its packages install it
    /// under - a package manager's or a package runner's each written beside its row from the package's own list, a name that
    /// is the program's with its version after it read as the program's (<see cref="IsVersionOf"/>: pip3.13 pip's), and checked
    /// against that list in its tests, so a name it is installed under is never read as a program the table does not know.
    /// A name stands in one row alone, and each row is written out again in its tests as its programs' docs read it - its
    /// names, role, words, code options and start - so a row changed here is changed there too (<c>ProgramTableTests</c>).
    /// A launcher that runs a program its words name by commands of its own is a row: corepack, a wrapper whose first word
    /// names the package manager it runs, read as that manager's command - its use that manager's install, its up code, for
    /// none of its words names the manager it installs with, and its other commands none; rustup, pyenv, rbenv, nodenv, goenv,
    /// jenv, plenv, phpenv, luaenv, scalaenv, sbtenv, crenv, exenv, swiftenv, nvs, n, nave, vfox, zvm, dvm, hermit, puro,
    /// nodebrew, fvm, elan, swiftly and rye, each by
    /// the commands of its own that run one or the project's code - any word of them the program it may run - and its others
    /// none (<see cref="RunsByCommand"/>); and volta, mise, fnm, asdf, proto, pkgx, direnv, devbox, chruby-exec, rvm, ghcup,
    /// aqua and opam, whose commands this table does not read, rows of code - each word may be the program they run - so a
    /// command that runs a program through one is refused where what it reads matters, and heavy by the launcher's name, never
    /// read as light.
    /// </summary>
    internal static readonly IReadOnlyList<ProgramRow> Rows =
    [
        // Shells, each reading its -c's word as a script.
        Code(
            ["sh", "bash", "rbash", "bash-static", "zsh", "rzsh", "zsh-static", "dash", "ash", "hush", "ksh", "rksh", "mksh", "lksh",
             "mksh-static", "pdksh", "oksh", "posh", "yash", "csh", "tcsh", "xonsh", "elvish"],
            ["-c"],
            "its script, its first word that is no option", optionsOnly: true),
        Code(["fish"], ["-c", "--command", "-C", "--init-command"], "its script, its first word that is no option", optionsOnly: true),
        Code(["nu"], ["-c", "--commands", "-e", "--execute"], "its script, its first word that is no option", optionsOnly: true),
        Code(["cmd"], ["/c", "/k", "/r"]),
        Code(
            ["pwsh", "pwsh-preview", "powershell"],
            ["-Command", "-c", "-CommandWithArgs", "-cwa", "-EncodedCommand", "-e", "-ec"],
            "its first word that is no option: a script, or Windows PowerShell's code"),

        // Interpreters, each with the options that hand it code and the script its first word that is no option names.
        Code(["python", "pythonw", "pypy", "ipython"], ["-c"], "its script, its first word that is no option, or the module its -m runs", optionsOnly: true) with
        {
            ValuedLetters = Testing.Shards.PythonStart.ShortValued,
        },
        Code(
            ["py", "pyw"],
            ["-c"],
            "past the version its launcher takes as its first word, its script, its first word that is no option, or the module its -m runs",
            optionsOnly: true) with
        {
            Leading = LaunchesVersion,
            ValuedLetters = Testing.Shards.PythonStart.ShortValued,
        },
        Code(
            ["node", "nodejs", "tsx", "ts-node"],
            ["-e", "--eval", "-p", "--print", "-pe", "--import", "--loader", "--experimental-loader"],
            "its script, its first word that is no option",
            optionsOnly: true) with
        {
            CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["--import"] = DataUrl, ["--loader"] = DataUrl, ["--experimental-loader"] = DataUrl },
        },
        Code(["deno"], ["eval", "--eval"], "the script its run, serve, test or task runs", optionsOnly: true) with { Moves = new(["--cwd"]) },
        // bun's package installs it as bun, and its x as bunx (the bun package's bin), a runner of a package below. Its --cwd
        // "only changes the process' cwd", from which it resolves its files and entry points (bun's run docs), so it reads its
        // words there alone (DirectoryMoves.Itself).
        Code(["bun"], ["-e", "--eval", "-p", "--print", "exec"], "the script or package its run or x runs", optionsOnly: true) with { Moves = new(["--cwd"]) { Itself = true } },
        Code(["perl", "raku"], ["-e", "-E", "-M", "-m", "-d"], "its script, its first word that is no option", optionsOnly: true) with { ValuedLetters = "FIix" },
        Code(["ruby", "rubyw", "jruby"], ["-e"], "its script, its first word that is no option", optionsOnly: true) with { ValuedLetters = "CEFIirXx", Moves = new(["-C"]) },
        Code(
            ["php"],
            ["-r", "-B", "-R", "-E", "--run", "--process-begin", "--process-code", "--process-end"],
            "its script, its first word that is no option or its -f's",
            optionsOnly: true) with
        {
            ValuedLetters = "BcdEFfRrStz",
        },
        Code(["R", "Rscript"], ["-e"], "its script, its first word that is no option or its -f's", optionsOnly: true),
        Code(["lua", "luajit"], ["-e"], "its script, its first word that is no option", optionsOnly: true) with { ValuedLetters = "l" },
        Code(
            ["julia"],
            ["-e", "--eval", "-E", "--print", "-L", "--load", "-J", "--sysimage", "-H", "--home", "-m", "--module", "--machine-file", "--bug-report"],
            "its script, its first word that is no option",
            optionsOnly: true) with
        {
            ValuedLetters = "HeELJmpCtOgP",
            LongValued =
            [
                "--eval", "--print", "--load", "--sysimage", "--home", "--module", "--machine-file", "--cpu-target", "--threads", "--procs",
                "--bind-to", "--trace-compile",
                "--banner", "--bug-report", "--sysimage-native-code", "--compiled-modules", "--pkgimages", "--gcthreads", "--color",
                "--history-file", "--startup-file", "--compile", "--code-coverage-mode", "--check-bounds", "--output-bc",
                "--output-unopt-bc", "--output-o", "--output-asm", "--output-ji", "--output-incremental", "--depwarn",
                "--warn-overwrite", "--warn-scope", "--inline", "--polly", "--timeout-for-safepoint-straggler", "--trace-dispatch",
                "--task-metrics", "--math-mode", "--handle-signals", "--permalloc-pkgimg", "--heap-size-hint", "--hard-heap-limit",
                "--heap-target-increment", "--compress-sysimage", "--target-sanitize",
            ],
            EndsOptions = ["--"],
        },
        Code(["osascript"], ["-e"], "its script, its first word that is no option", optionsOnly: true) with { ValuedLetters = "ls" },
        Code(["tclsh", "wish"], [], "its script, its first word that is no option", optionsOnly: true),
        Code(["expect"], ["-c"], "its script, its first word that is no option", optionsOnly: true),
        Code(["awk", "gawk", "mawk", "nawk"], ["-e", "--source"], "its program, its first word that is no option"),
        Code(["sed", "gsed"], ["-e", "--expression"], "its script, its first word that is no option, whose e command runs a command"),
        Code(["groovy", "scala", "kotlinc", "kotlin"], ["-e"], "its script, its first word that is no option", optionsOnly: true),
        Code(["elixir", "iex"], ["-e", "--eval"], "its script, its first word that is no option", optionsOnly: true),
        Code(["erl"], ["-eval", "-s", "-S", "-run", "-args_file", "-boot", "-make", "-loader", "-rsh"], "its script, its first word that is no option", optionsOnly: true) with
        {
            OneDash = OneDashWord.Whole,
            EndsOptions = ["-extra"],
        },
        Code(["escript"], ["-eval"], "its script, its first word that is no option", optionsOnly: true),
        Code(
            ["ghc", "ghci", "runghc", "runhaskell"],
            ["-e", "--run", "--frontend", "-pgm*", "-F", "-fplugin=", "-fplugin-library="],
            "its script, its first word that is no option",
            optionsOnly: true) with { OneDash = OneDashWord.Whole },
        Code(["racket"], ["-e", "--eval"], "its script, its first word that is no option", optionsOnly: true),
        Code(["guile"], ["-c"], "its script, its first word that is no option", optionsOnly: true),
        Code(["sbcl", "clisp"], ["--eval", "-x"], "its script, its first word that is no option", optionsOnly: true),

        // Editors and debuggers that run their own commands, and the programs that hand a shell their words.
        Code(
            ["gdb"],
            ["-ex", "--eval-command", "-iex", "--init-eval-command", "-eiex", "--early-init-eval-command", "-x", "--command", "-ix", "--init-command", "-eix", "--early-init-command"],
            "the program its first word that is no option names",
            optionsOnly: true) with
        {
            OneDash = OneDashWord.LongFirst,
            LongNames =
            [
                "symbols", "exec", "se", "core", "pid", "directory", "readnow", "readnever", "nx", "nh", "quiet", "silent", "batch",
                "batch-silent", "return-child-result", "nowindows", "nw", "windows", "cd", "data-directory", "binary-output",
                "fullname", "annotate", "args", "no-escape-args", "baud", "tty", "tui", "interpreter", "write", "statistics",
                "version", "configuration",
            ],
            ValuedLetters = "secpdDblti",
            LongValued =
            [
                "--symbols", "--exec", "--se", "--core", "--pid", "--directory", "--cd", "--data-directory", "--baud", "--tty",
                "--interpreter", "--ui", "--annotate", "--command", "--eval-command", "--init-command", "--init-eval-command",
                "--early-init-command", "--early-init-eval-command",
            ],
            Moves = new(["--cd"]),
            EndsOptions = ["--args", "-args", "--no-escape-args", "-no-escape-args"],
        },
        Code(["lldb"], ["-o", "--one-line", "-O", "--one-line-before-file", "-s", "--source"], "the program its first word that is no option names", optionsOnly: true),
        Code(["vim", "vi", "nvim", "ex", "view", "gvim", "vimdiff"], ["-c", "--cmd", "-S"], "a word of its own that starts with '+'"),
        Code(["emacs"], ["--eval", "-eval", "--execute", "--load", "-l", "--funcall", "-f", "--script", "-x", "--user", "-u", "--init-directory", "-e", "-funcall", "-load", "-execute", "-scriptload", "-scripteval", "-script", "-user", "-init-directory", "--dump-file", "-dump-file"], optionsOnly: true) with
        {
            OneDash = OneDashWord.Whole,
            LongValued =
            [
                "--chdir", "-chdir", "--file", "--find-file", "--visit", "-l", "--load", "-L", "--directory", "-f", "--funcall", "--eval",
                "--execute", "--insert", "-t", "--terminal", "-d", "--display", "--script", "-u", "--user", "--init-directory",
                "--dump-file", "--seccomp", "-name", "--name", "-T", "--title", "-fn", "--font", "-fg", "--foreground-color", "-bg",
                "--background-color", "-bd", "--border-color", "-cr", "--cursor-color", "-ms", "--mouse-color", "-g", "--geometry",
                "-ib", "--internal-border", "-bw", "--border-width", "-lsp", "--line-spacing", "-xrm", "--parent-id",
                "-script", "-display", "-init-directory", "-user", "-background", "-foreground", "-font", "-geometry", "-title",
                "--xrm", "-parent-id", "-temacs", "--temacs", "-dump-file", "-seccomp", "-directory", "-load", "-scriptload",
                "-scripteval", "-funcall", "-e", "-eval", "-execute", "-find-file", "-visit", "-file", "-insert", "-NSAutoLaunch",
                "-NXAutoLaunch", "-_NSMachLaunch", "-MachLaunch", "-NSHost", "-NXOpen", "-NXOpenTemp", "-NSOpen", "-NSOpenTemp",
                "-GSFilePath",
            ],
            EndsOptions = ["--"],
            Moves = new(["--chdir", "-chdir"]),
        },
        Code(["script"], ["-c", "--command"], optionsOnly: true),
        Code(["watch"], [], "its command, which it runs through 'sh -c'"),
        Code(["parallel"], [], "its command, which it runs through a shell"),
        Code(["ssh", "slogin"], ["-o"], "its command after its destination, which the remote host's shell reads") with
        {
            CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["-o"] = SshCommandKeys },
        },
        Code(["su", "sg"], ["-c", "--command", "--session-command"], "the shell it starts"),
        Code(["tmux"], [], "the command its new-session, new-window or split-window runs through its shell"),
        Code(["capsh"], [], "the words after its '--', which it hands its shell"),
        Code(["nix-shell"], ["--run", "--command"], "the shell it starts"),
        Code(["cross-env-shell"], [], "its words after its variables, which it hands a shell as one command line"),
        Code(["cross-env"], [], "its words after its variables, whose variables and escapes it rewrites before it runs them"),
        Code(["concurrently"], [], "each of its words that is no option, which it runs through a shell"),
        Code(["nodemon"], ["-x", "--exec"], "its script, its first word that is no option", optionsOnly: true) with { Moves = new(["--cwd"]) },
        Code(["watchexec"], ["-s", "--shell"], "its command, the words after its options, which it runs through a shell"),
        Code(["cargo-watch"], ["-x", "--exec", "-s", "--shell"], optionsOnly: true) with { ValuePastEquals = true, Moves = new(["-C", "--workdir"]) },
        Code(["at", "batch"], ["-f"], "the commands it reads, which it runs through a shell"),
        Code(["pydoc"], [], "the module its first word that is no option names, which it imports", optionsOnly: true),

        // Programs that run code or a command only where one of their options hands it them: their other words plain. git's
        // -C runs it "as if git was started in <path>", each later one from the one before, its options naming paths read
        // there too (git(1)): its words read there alone (DirectoryMoves.Itself).
        Option(["git"], ["-c", "--config-env", "--exec-path="], GitGlobalOptions.ValuedLetters) with
        {
            Hosted = new HostedReading(HostForm.Git),
            LongValued = GitGlobalOptions.LongValued,
            EndsOptions = ["--"],
            Moves = new(["-C"]) { Joined = true, Itself = true },
            Commands = new(
                words => GitGlobalOptions.SubcommandAt(words, 1),
                [
                    // Swept from git's list of its commands, each by its manual: those that run a command, and those whose words choose one.
                    new("rebase", ["-x", "--exec"]) { Choosing = GitStrategy },
                    new("difftool", ["-x", "--extcmd"]) { Choosing = GitTool },
                    new("clone", ["-u", "--upload-pack", "-c", "--config", "--template"]),
                    new("fetch", ["--upload-pack"]),
                    new("fetch-pack", ["--upload-pack", "--exec"]),
                    new("pull", ["--upload-pack"]) { Choosing = GitStrategy },
                    new("ls-remote", ["--upload-pack"]),
                    new("push", ["--receive-pack", "--exec"]),
                    new("send-pack", ["--receive-pack", "--exec"]),
                    new("archive", ["--exec"]),
                    new("send-email", ["--sendmail-cmd", "--smtp-server", "--to-cmd", "--cc-cmd", "--header-cmd"]),
                    new("grep", ["-O", "--open-files-in-pager"]),
                    new("daemon", ["--access-hook"]),
                    new("svn", ["--authors-prog"]),
                    new("shell", ["-c"]),
                    new("submodule", ["foreach"]) { Words = CommandWords.Action },
                    new("submodule--helper", ["foreach"]) { Words = CommandWords.Action },
                    new("bisect", ["run"]) { Words = CommandWords.Action },
                    new("hook", ["run"]) { Words = CommandWords.Action },
                    new("config", []) { Words = CommandWords.Chosen },
                    new("merge", []) { Choosing = GitStrategy },
                    new("cherry-pick", []) { Choosing = ["--strategy"] },
                    new("revert", []) { Choosing = ["--strategy"] },
                    new("mergetool", []) { Choosing = GitTool },
                    new("web--browse", []) { Choosing = ["-b", "--browser", "-t", "--tool", "-c", "--config"] },
                    new("filter-branch", null),
                    new("instaweb", null),
                    new("merge-index", null),
                    new("for-each-repo", null),
                    new("remote-ext", null),
                ]),
            LongNames = ["to", "cc"],
        },
        // make's -C changes to its directory "before reading the makefiles or doing anything else", each later one from the one
        // before (make(1)): its words read there alone (DirectoryMoves.Itself).
        Option(["make", "gmake", "mingw32-make"], ["-E", "--eval", "SHELL=", "MAKESHELL=", ".SHELLFLAGS=", "!="], "CEfIOoW") with
        {
            Exports = true,
            Moves = new(["-C", "--directory"]) { Joined = true, Itself = true },
        },
        Option(
            ["tar", "gtar", "bsdtar"],
            ["-I", "--use-compress-program", "--to-command", "-F", "--info-script", "--new-volume-script", "--rmt-command", "--rsh-command", "--checkpoint-action"],
            "bCfFgHIKLNTVX") with
        {
            CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["--checkpoint-action"] = ["exec"] },
            Bundled = true,
            Moves = new(["-C", "--directory"]) { Joined = true },
        },
        Option(["rsync"], ["-e", "--rsh", "--rsync-path", "-M", "--remote-option", "--dparam"], "BefMT@") with
        {
            Hosted = new HostedReading(HostForm.Rsync, ["--files-from"]),
            LongValued = RsyncValued,
            EndsOptions = ["--"],
        },
        Option(["scp"], ["-S", "-D", "-o"], "cDFiJloPSX") with
        {
            CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["-o"] = SshCommandKeys },
            Hosted = new HostedReading(HostForm.Scp),
            EndsOptions = ["--"],
        },
        Option(["sftp"], ["-S", "-D", "-o"], "BbcDFiJloPRSsX") with
        {
            CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["-o"] = SshCommandKeys },
            Hosted = new HostedReading(HostForm.Sftp),
            EndsOptions = ["--"],
        },
        Option(["rg"], ["--pre", "--hostname-bin"], string.Empty),
        Option(["java", "javaw"], ["-XX:OnError=", "-XX:OnOutOfMemoryError=", "-javaagent:*", "-agentlib:*", "-agentpath:*", "@*"], string.Empty) with
        {
            OneDash = OneDashWord.Whole,
        },

        // Wrappers whose command begins where their own options end, read by their row. nohup, nice, timeout and time hand
        // their command the environment they are given (coreutils 9.7's src/nohup.c, nice.c, timeout.c, GNU time's src/time.c
        // and the BSDs' usr.bin/time/time.c, Apple's among them: no variable set or unset before their execvp).
        Wrapper(["nohup"], new(string.Empty, [], string.Empty, [])) with { HandsOn = EnvironmentHanding.Kept },
        Wrapper(["nice"], new("n", ["--adjustment"], string.Empty, [])) with { HandsOn = EnvironmentHanding.Kept },
        Wrapper(["time"], new("fo", ["--format", "--output"], "apqv", ["--append", "--portability", "--quiet", "--verbose"])) with
        {
            HandsOn = EnvironmentHanding.Kept,
        },
        Wrapper(["timeout"], new("ks", ["--kill-after", "--signal"], "fpv", ["--foreground", "--preserve-status", "--verbose"], Operands: 1)) with
        {
            HandsOn = EnvironmentHanding.Kept,
        },
        Wrapper(["exec"], new("a", [], "cl", [])),
        Wrapper(["command"], new(string.Empty, [], "p", [])),
        Wrapper(["builtin"], new(string.Empty, [], string.Empty, [])),

        // busybox runs the applet its first word names, one compiled into it, and no file of that name (busybox 1.38's
        // libbb/appletlib.c: run_applet_and_exit finds it by its own table, or ends "applet not found").
        Wrapper(["busybox"], new(string.Empty, [], string.Empty, [], DoubleDash: false)) with { RunsItsOwn = true },
        Wrapper(
            ["xargs"],
            new(
                "adEILnPs",
                ["--arg-file", "--delimiter", "--max-args", "--max-procs", "--max-chars", "--process-slot-var"],
                "0oprtx",
                ["--null", "--open-tty", "--interactive", "--no-run-if-empty", "--verbose", "--exit"],
                LongGlued: ["--eof", "--replace", "--max-lines"])) with
        {
            CodeOptions = ["-I", "-i", "--replace"],
            CodePlace = "rewrites that command's words by what it reads where these options say so",
        },
        // setsid, ionice, taskset and flock hand their command the environment they are given (util-linux 2.41.2's
        // sys-utils/setsid.c, schedutils/ionice.c, schedutils/taskset.c, sys-utils/flock.c: no variable set or unset before
        // their execvp); stdbuf sets LD_PRELOAD and its _STDBUF_ variables (coreutils 9.7's src/stdbuf.c), read past it unread.
        Wrapper(["setsid"], new(string.Empty, [], "cfw", ["--ctty", "--fork", "--wait"])) with { HandsOn = EnvironmentHanding.Kept },
        Wrapper(["stdbuf"], new("ioe", ["--input", "--output", "--error"], string.Empty, [])),
        Wrapper(["ionice"], new("cn", ["--class", "--classdata"], "t", ["--ignore"])) with { HandsOn = EnvironmentHanding.Kept },
        Wrapper(["taskset"], new(string.Empty, [], "ac", ["--all-tasks", "--cpu-list"], Operands: 1)) with { HandsOn = EnvironmentHanding.Kept },
        Wrapper(
            ["flock"],
            new(
                "wE",
                ["--timeout", "--wait", "--conflict-exit-code", "--start", "--length"],
                "sexnoFu",
                ["--shared", "--exclusive", "--unlock", "--nonblock", "--nb", "--close", "--no-fork", "--fcntl", "--verbose"],
                Operands: 1)) with
        {
            CodeOptions = ["-c", "--command"],
            HandsOn = EnvironmentHanding.Kept,
        },

        // chroot hands its command the environment it is given (coreutils 9.7's src/chroot.c: no variable set or unset).
        Wrapper(["chroot"], new(string.Empty, ["--userspec", "--groups"], string.Empty, ["--skip-chdir"], Operands: 1)) with
        {
            Moves = new([]) { Untold = DirectoryUntold.Always("under the root its operand names, which names this machine's files under names of its own") },
            HandsOn = EnvironmentHanding.KeptByAnyAccount,
        },

        // sudo resets the environment it hands on by default, keeping what its policy and its words keep (sudo 1.9.17p2's
        // plugins/sudoers/def_data.in env_reset, defaults.c); doas builds a new one (OpenBSD's usr.bin/doas/env.c
        // createenv, prepenv); pkexec clears it but for a list it keeps (polkit 126's src/programs/pkexec.c clearenv,
        // environment_variables_to_save); envdir sets one variable for each file of its directory, chpst's -e alike: each
        // variable read past any of them unread (HandsOn).
        Wrapper(
            ["sudo"],
            new(
                "aCcDgpRrTtUu",
                ["--auth-type", "--close-from", "--login-class", "--chdir", "--group", "--host", "--prompt", "--chroot", "--role", "--type", "--command-timeout", "--other-user", "--user"],
                "ABbEHknNPS",
                ["--askpass", "--bell", "--background", "--set-home", "--reset-timestamp", "--no-update", "--non-interactive", "--preserve-groups", "--stdin", "--preserve-env"],
                LongGlued: ["--preserve-env"],
                Pairs: true)) with
        {
            CodeOptions = ["-s", "--shell", "-i", "--login"],
            Moves = new(["-D", "--chdir"]) { Untold = DirectoryUntold.After("under another root, which names this machine's files under names of its own", "-R", "--chroot") },
        },
        Wrapper(["doas"], new("au", [], "n", [])),
        Wrapper(["pkexec"], new(string.Empty, ["--user"], string.Empty, ["--disable-internal-agent", "--keep-cwd"], DoubleDash: false)) with
        {
            Moves = new([]) { Untold = DirectoryUntold.Always("in the home of the user it runs it as", "--keep-cwd") },
        },
        Wrapper(["gosu", "su-exec", "envuidgid", "setuidgid", "envdir"], new(string.Empty, [], string.Empty, [], Operands: 1, DoubleDash: false)),
        Wrapper(["eatmydata"], new(string.Empty, [], string.Empty, [])),
        Wrapper(["caffeinate"], new("tw", [], "disum", [])),
        Wrapper(["unbuffer"], new(string.Empty, [], "p", [], DoubleDash: false)),
        Wrapper(["chronic"], new(string.Empty, [], "ev", [])),
        Wrapper(["dumb-init"], new("r", ["--rewrite"], "cv", ["--single-child", "--verbose"])),
        Wrapper(["pgrphack", "call"], new(string.Empty, [], string.Empty, [], DoubleDash: false)),
        Wrapper(["setlock"], new(string.Empty, [], "nNxX", [], Operands: 1)),
        Wrapper(["softlimit"], new("acdflmoprst", [], string.Empty, [])),
        Wrapper(["proxychains"], new("f", [], "q", [], DoubleDash: false)),
        // env hands its command the environment it is given as its words change it: cleared where -i, --ignore-environment or
        // a lone '-' is given, else without each variable -u or --unset names, then each NAME=value set in its order
        // (coreutils 9.7's src/env.c main, :833-860; FreeBSD 14.3's usr.bin/env/env.c, -i, -u and setenv alike). The lone '-'
        // ends coreutils' options, which then takes an option after it for its command and finds no such program, and is an
        // option among the others to the BSD env (its env.c's case '-' beside 'i'), so the words after it are read as the BSD
        // env reads them, which reads each command either runs. The BSD env's -P, macOS's and FreeBSD's, names the PATH it
        // looks its command's program up on, the last given, its command's own PATH left as the rest of its words make it
        // (Apple's shell_cmds env/env.c, FreeBSD's envopts.c search_paths); coreutils' has no such option, and runs nothing
        // given it. FreeBSD's -L and -U, which hand its command variables its system's login classes name and no word of it
        // does, are words its row does not read, its command unread there.
        Wrapper(
            ["env"],
            new(
                "uCaP",
                ["--unset", "--chdir", "--argv0"],
                "i0v",
                ["-", "--ignore-environment", "--null", "--debug", "--list-signal-handling"],
                LongGlued: ["--block-signal", "--default-signal", "--ignore-signal"],
                Pairs: true)) with
        {
            CodeOptions = ["-S", "--split-string"],
            Moves = new(["-C", "--chdir"]),
            HandsOn = new EnvironmentHanding(["-", "-i", "--ignore-environment"], ["-u", "--unset"], Assigning: true) { Searching = ["-P"] },
        },
        Wrapper(["find"], new(string.Empty, [], string.Empty, [], Markers: ["-exec", "-execdir", "-ok", "-okdir"])) with
        {
            Moves = new([]) { Untold = DirectoryUntold.After("in the directory of each file it finds", "-execdir", "-okdir") },
        },
        Wrapper(["fd", "fdfind"], new("dteEcjSCo", [], string.Empty, [], Markers: ["-x", "--exec", "-X", "--exec-batch"])) with
        {
            Moves = new(["--base-directory"]),
        },

        // WSL's own (wsl --help): its options for a run, then the command its -e runs as written, or the words its
        // distribution's default shell reads as one command line, '--' handing it the rest as they are; a command of its own
        // standing first runs none.
        Wrapper(
            ["wsl"],
            new(
                "du",
                ["--distribution", "--distribution-id", "--user", "--cd", "--shell-type"],
                string.Empty,
                ["--system"],
                DoubleDash: false,
                Exec: ["-e", "--exec"],
                Shell: true,
                Alone:
                [
                    "--help", "--debug-shell", "--install", "--manage", "--mount", "--set-default-version", "--shutdown", "--status", "--unmount",
                    "--uninstall", "--update", "--version", "-v", "--export", "--import", "--import-in-place", "--list", "-l", "--set-default", "-s",
                    "--set-version", "--terminate", "-t", "--unregister",
                ])) with
        {
            CodePlace = "hands the words after its options to its distribution's default shell as one command line, but those after its -e or --exec",
            Elsewhere = "on a WSL distribution, which reaches this machine's drives under names of its own (/mnt)",
        },

        // Wrappers whose own words this table does not read: where their command begins is not told.
        // chrt, whose words this table does not read either, hands its command the environment it is given (util-linux
        // 2.41.2's schedutils/chrt.c: no variable set or unset before its execvp).
        Wrapper(["chrt"], null) with { HandsOn = EnvironmentHanding.Kept },
        Wrapper(
            ["prlimit", "numactl", "cpulimit", "torsocks", "faketime", "ltrace", "valgrind",
             "dtach", "abduco", "setpriv", "setarch", "linux32", "linux64", "uname26", "i386", "x86_64", "xvfb-run", "dbus-run-session",
             "dbus-launch", "systemd-inhibit", "ssh-agent", "start", "screen", "fakeroot", "fakeroot-sysv", "fakeroot-tcp",
             "tini", "ifne", "sandbox-exec", "mono", "wine"],
            null),
        Wrapper(["firejail"], null) with
        {
            // Its --private-cwd takes its directory glued alone; given none, the home. Its --private=dir makes dir its
            // command's home, the last given (firejail's main.c), a place the command writes; its --private alone, an empty
            // home thrown away, names no place, nor is it a start of --private-cwd. Its overlays - --overlay, --overlay-named=,
            // --overlay-tmpfs, firejail(1) of 0.9.62, gone from it since 0.9.78 - keep what the command writes where none of
            // its words names. Its --join=, --join-or-start= and --join-filesystem= run the command in a sandbox already made,
            // and its --bind= mounts a file over another (firejail(1)): what its words name there cannot be told.
            Moves = new(["--private-cwd="])
            {
                Homes = ["--private="],
                Untold = DirectoryUntold.After(
                    "in the home of the user it runs it as, under another root, in a sandbox it joins or with files bound over others, which "
                        + "names this machine's files under names of its own, or over an overlay of them, which keeps what it writes where none "
                        + "of its words names",
                    "--private-cwd",
                    "--chroot=",
                    "--overlay",
                    "--overlay-named=",
                    "--overlay-tmpfs",
                    "--join=",
                    "--join-or-start=",
                    "--join-filesystem=",
                    "--bind="),
            },
        },

        // Those of them that run their command in another directory, by their docs: one their words name, or one none does.
        // unshare hands its command the environment it is given (util-linux 2.41.2's sys-utils/unshare.c: no variable set or unset).
        Wrapper(["unshare"], null) with
        {
            Moves = new(["-w", "--wd"]) { Untold = DirectoryUntold.After("under another root, which names this machine's files under names of its own", "-R", "--root") },
            HandsOn = EnvironmentHanding.KeptByAnyAccount,
        },
        // nsenter(1): its -w/--wd, -r/--root and -W/--wdns and its namespaces' options take their value glued alone; -w
        // given none runs its command in the working directory of the process it enters, -r in its root, -W in a directory
        // read in the namespaces it enters, and -m/--mount (and -a/--all among them) in its mount namespace. Its --wd whole is
        // --wd, never a start of --wdns: getopt_long takes an exact name first.
        Wrapper(["nsenter"], null) with
        {
            ValuedLetters = "tSG",
            Optional = ["-w", "--wd", "-r", "--root", "-W", "--wdns", "-m", "--mount", "-u", "--uts", "-i", "--ipc", "-n", "--net", "-p", "--pid", "-C", "--cgroup", "-U", "--user", "-T", "--time"],
            Moves = new(["-w", "--wd"])
            {
                Untold = DirectoryUntold.After(
                    "in the working directory, under the root or in the mount namespace of the process it enters, which names this machine's files under names of its own",
                    "-w",
                    "--wd",
                    "-r",
                    "--root",
                    "-W",
                    "--wdns",
                    "-m",
                    "--mount",
                    "-a",
                    "--all"),
            },
        },

        // daemonize(1): -c names the directory it runs its program in, "/" where none does.
        Wrapper(["daemonize"], null) with { ValuedLetters = "ceopluE", Moves = new(["-c"]) { Default = "/" } },
        Wrapper(["systemd-run"], null) with { Moves = new(["--working-directory"]) { Untold = DirectoryUntold.Always("in the working directory its service manager gives its unit") } },
        // run0(1): -D/--chdir names the directory; -u/--user and -i (--via-shell --chdir='~') - and --login, -i's own long name
        // (systemd's run.c) - run its command in the home of the user it runs it as, --machine= in a container; --empower and
        // --area= in the home of the account that starts it; --property= sets its unit's own (systemd.exec(5)):
        // WorkingDirectory= the directory, those that put other files at a path or another root where none of its words
        // names; --via-shell hands its words to a shell's -c (systemd.service(5)).
        Wrapper(["run0"], null) with
        {
            CodeOptions = ["--via-shell", "-i", "--login"],
            Moves = new(["--chdir", "-D"])
            {
                InAccountHome = ["--empower", "--area"],
                Untold = DirectoryUntold.After(
                    "in the home of the user it runs it as, in a container, or under another root or with files its unit's settings put in place, "
                        + "which names this machine's files under names of its own",
                    "-u",
                    "--user",
                    "-i",
                    "--login",
                    "--machine").Setting("--property"),
            },
        },
        Wrapper(["bwrap"], null) with { Moves = new(["--chdir"]) { Untold = DirectoryUntold.Always("in the file system its options build, which names this machine's files under names of its own") } },
        Wrapper(["chpst"], null) with { Moves = new([]) { Untold = DirectoryUntold.After("under another root, which names this machine's files under names of its own", "-/") } },
        Wrapper(["runuser"], null) with { CodeOptions = ["-c", "--command", "--session-command"] },
        Wrapper(["entr"], null) with { CodeOptions = ["-s"] },
        Wrapper(["strace"], null) with
        {
            CodeOptions = ["-o", "--output"],
            CodeValues = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["-o"] = ["|", "!"], ["--output"] = ["|", "!"] },
        },

        // Runners of a container, a package or a project's command, each naming what it runs by an argument.
        Wrapper(["docker", "podman", "nerdctl", "kubectl", "lxc", "incus", "distrobox", "toolbox"], null),
        // nix's package installs it as nix and, as links to it, by each name of nix_symlinks, the command of its own it runs
        // by the name it is started under (nix 2.36.0's src/nix/meson.build nix_symlinks; src/nix/main.cc runs the legacy
        // command its program's name registers): each read as nix is, its words unread - but nix-shell, which runs the
        // shell command its --run or --command hands it, a row of its own (above), a name standing in one row alone.
        Wrapper(
            ["nix", "nix-build", "nix-channel", "nix-collect-garbage", "nix-copy-closure", "nix-daemon", "nix-env", "nix-hash",
             "nix-instantiate", "nix-prefetch-url", "nix-store"],
            null),
        // Each by every name its package installs it under: bun's x as bunx (bun's row, above); pipx's package as pipx
        // (pipx 1.8.0's pyproject.toml scripts), pdm's as pdm (pdm 2.26.1's), pipenv's as pipenv and its resolver as
        // pipenv-resolver (pipenv 2025.0.4's), hatch's as hatch (hatch 1.14.2's); pip's as pip and pip3, and, as pip writes
        // its own scripts, pip3.X too, the Python it runs under's version (pip 25.3's pyproject.toml scripts; its
        // operations/install/wheel.py) - pip3 and pip3.X read as pip by the version after its name; the bundler gem's as
        // bundle and bundler (RubyGems 3.7.2's bundler/bundler.gemspec executables); and the .NET SDK's dnx, a runner of a
        // tool package of its own: the dnx.cmd beside dotnet.exe that starts it with dnx and its words (dotnet/sdk
        // v10.0.100's src/Layout/redist/dnx.cmd), dotnet its own row, below.
        Wrapper(
            ["bunx", "pipx", "dnx", "pdm", "pipenv", "pipenv-resolver", "hatch", "bundle", "bundler", "pip"],
            null),
        // The dotnet command's SDK options --info, --list-sdks and --list-runtimes only say what is installed (dotnet(1)).
        Wrapper(["dotnet"], null) with { Questions = ["--info", "--list-sdks", "--list-runtimes"] },
        // uv's package installs it as uv, its tool run as uvx, and as uvw on Windows, which starts the uv beside it with its
        // words (uv's crates/uv/src/bin: uv.rs, uvx.rs, uvw.rs). Its --directory changes to it "prior to running the command",
        // relative paths resolved from there (uv's CLI reference): its words read there alone (DirectoryMoves.Itself), and its
        // UV_WORKING_DIR, "equivalent to the --directory command-line argument", or UV_WORKING_DIRECTORY, "also supported for
        // backwards compatibility" after it (uv's environment variables reference), gives it the same where no --directory
        // is given (DirectoryMoves.Variables). Its --project moves no
        // word: the project is sought from there, every other path read from where it starts.
        Wrapper(["uv", "uvx", "uvw"], null) with
        {
            Moves = new(["--directory"]) { Agreeing = true, Itself = true, Variables = [new("--directory", "UV_WORKING_DIR", "UV_WORKING_DIRECTORY")] },
        },
        // poetry's package installs it as poetry alone (poetry 2.2.1's pyproject.toml scripts). Its -C, --directory, is its
        // working directory, "all command-line arguments" resolved from there (poetry's CLI docs): its words read there alone
        // (DirectoryMoves.Itself). Its -P, --project, moves no word: they are read from its working directory.
        Wrapper(["poetry"], null) with { Moves = new(["-C", "--directory"]) { Agreeing = true, Itself = true } },
        // conda's package installs it as conda alone (conda 25.9.1's pyproject.toml scripts); mamba's sources build one
        // program as mamba and as micromamba (mamba 2.3.2's micromamba/CMakeLists.txt), read as conda is. Its run's --cwd is
        // the directory of the command it runs alone (conda's run docs), not its own: its words read there and where it
        // starts (no DirectoryMoves.Itself).
        Wrapper(["conda", "mamba", "micromamba"], null) with { Moves = new(["--cwd"]) { Agreeing = true } },
        // RubyGems installs it as gem (RubyGems 3.7.2's lib/rubygems/commands/setup_command.rb). Its -C, its first word, runs
        // its command in that directory (command_manager.rb's process_args: "-C" first, the next word the directory, then
        // Dir.chdir), and its build's and rebuild's run it "as if gem build was started in" that directory (RubyGems'
        // command reference, rebuild_command.rb): its words read there alone (DirectoryMoves.Itself). Its command the word
        // after those (GemCommandAt), so a -C past it is that command's own - cert's --certificate, never a move - but where
        // the command is build or rebuild (DirectoryMoves.PastCommands), whose -C is read from where the global one moved it
        // (build_command.rb's Dir.chdir), the last of its own standing. Its --debug, --backtrace and --traceback are out of its
        // words before any of those is read, wherever they stand (config_file.rb's handle_arguments), and so is every word
        // from the first -- on, which it hands a gem's own build (gem_runner.rb's extract_build_args).
        Wrapper(["gem"], null) with
        {
            Commands = new(GemCommandAt, []),
            Moves = new(["-C"]) { Itself = true, PastCommands = ["build", "rebuild"], TakenOut = ["--debug", "--backtrace", "--traceback"], Cut = "--" },
        },
        // Composer's installer writes composer.phar, which a global install moves to composer, a composer.bat beside it on
        // Windows (getcomposer.org/doc/00-intro.md). Its -d, --working-dir, is the working directory it uses (its
        // doc/03-cli.md): its words read there alone (DirectoryMoves.Itself).
        Wrapper(["composer", "composer.phar"], null) with { Moves = new(["-d", "--working-dir"]) { Agreeing = true, Itself = true } },
        Wrapper(["cmake"], null) with { Moves = new([]) { Untold = DirectoryUntold.After("in the directory its -E chdir names", "chdir") } },
        Wrapper(["ctest"], null) with { Moves = new(["--test-dir"]) },
        // The Dart SDK's dart runs the Dart program or the package's target its words name, its run's
        // "[<dart-file|package-target> [args]]" (Dart 3.10.4's pkg/dartdev/lib/src/commands/run.dart), and flutter an
        // executable from a package by its pub run, and the packages its pub global runs (Flutter 3.38.5's
        // packages/flutter_tools/lib/src/commands/packages.dart); the Flutter SDK installs both, each with a batch file on
        // Windows (Flutter 3.38.5's bin: dart, dart.bat, flutter, flutter.bat). pub's -C and --directory name the directory
        // it runs its command in (dart-lang/pub's lib/src/pub_embeddable_command.dart), and flutter's pub reads the project
        // there (its packages.dart's _permissiveArgParser).
        Wrapper(["dart"], null) with { ValuedLetters = DartLetters, Moves = new(["-C", "--directory"]) { Agreeing = true } },
        Wrapper(["flutter"], null) with { ValuedLetters = DartLetters, Moves = new(["-C", "--directory"]) { Agreeing = true } },
        // jest, vitest and pytest run the test files and the packages their words name - jest's --reporters, --testRunner and
        // --testEnvironment (jest 30.5.2's packages/jest-cli/src/args.ts), vitest's --reporter and --environment (vitest
        // 5.1.2's packages/vitest/src/node/cli/cli-config.ts), pytest's -p plugin (pytest 9.2.0's src/_pytest/helpconfig.py);
        // each package installs its runner by its own name, and pytest's as py.test too (jest 30.5.2's
        // packages/jest/package.json bin, vitest 5.1.2's packages/vitest/package.json bin, pytest 9.2.0's pyproject.toml
        // scripts). jest seeks the code its words name - its --globalSetup, --setupFiles, --resolver - from its --rootDir, else
        // from the directory of the configuration its --config names, or where that one, given as JSON, says, else from that of
        // the one it finds above where it starts (resolveConfigPath.ts), and reads its
        // words in each project its --projects names (jest 30.5.2's packages/jest-config/src/index.ts readInitialOptions and
        // readConfigs, normalize.ts setFromArgv and normalizeRootDir; a name of two words read with its dashes too, yargs'
        // camel-case expansion). vitest seeks its --config, its setup files and its runner from its --root, its -r
        // (cli-config.ts, config/resolveConfig.ts resolve(options.root || process.cwd())). pytest reads its words where it
        // starts, its --rootdir moving none of them.
        Wrapper(["jest"], null) with
        {
            ValuedLetters = "ctw",
            ValuePastEquals = true,
            Moves = new(["--rootDir", "--root-dir"])
            {
                Agreeing = true,
                Files = ["-c", "--config"],
                Found = ProjectWalk.Jest,
                Untold = DirectoryUntold.After("in each project its --projects names, or where a configuration given it as JSON says", "--projects")
                    .Choosing(["{*"], "-c", "--config"),
            },
        },
        Wrapper(["vitest"], null) with { ValuedLetters = "ct", ValuePastEquals = true, Moves = new(["-r", "--root"]) { Agreeing = true } },
        Wrapper(["pytest", "py.test"], null),
        // Maven runs the plugin its words name, by its group, artifact and version too, which it fetches (Maven 3.10.3's
        // maven-core/src/main/java/org/apache/maven/lifecycle/internal/MojoDescriptorCreator.java); it installs mvn and
        // mvnDebug, which starts mvn with its words (apache-maven/src/bin), and its wrapper mvnw and mvnwDebug, which starts
        // mvnw so (Maven Wrapper 3.3.4's maven-wrapper-distribution/src/resources). Gradle runs the initialization script its
        // -I names (Gradle 9.9.4's command line interface reference), installed as gradle (its installation guide) and its
        // wrapper as gradlew (its repository's gradlew and gradlew.bat). A project's directory is the one of the pom mvn's -f
        // names, or the one it names itself, which a plugin's parameter naming a file is read from (Maven 3.10.3's
        // maven-embedder's MavenCli.java: setBaseDirectory), its options spelt with one dash or two, by a long name too
        // (CLIManager.java, commons-cli's GnuParser); Gradle's -p names its start directory, its options read so (its
        // CommandLineParser.java), a long name whole.
        Wrapper(["mvn", "mvnDebug", "mvnw", "mvnwDebug"], null) with
        {
            ValuedLetters = "DPstlTb",
            ValuePastEquals = true,
            OneDash = OneDashWord.LongFirst,
            LongNames = MavenNames,
            Moves = new([]) { Files = ["-f", "--file"] },
        },
        Wrapper(["gradle", "gradlew"], null) with
        {
            ValuedLetters = "DPxIgMFcb",
            ValuePastEquals = true,
            OneDash = OneDashWord.LongFirst,
            Abbreviated = false,
            LongNames = GradleNames,
            Moves = new(["-p", "--project-dir"]) { Agreeing = true },
        },
        // corepack runs the package manager its first word names, its version after it too, with the words after it
        // (corepack 0.37.0's README, "corepack <binary name>[@<version>] [... args]", and its sources/main.ts), and hands
        // any other first word to its command line's parser, clipanion 3.2.1, which passes a -- standing first over with its
        // options ended and reads the word after it as one of its own commands (Separated). Read here so: a first word that
        // starts with a dash, but such a --, unread, and so is a word after that -- that names none of its commands; a plain
        // first word that names none of them read as the program it names, the heavier or equal side; its use the manager
        // its one operand names with that manager's install, which it runs in the project after setting it as the project's
        // manager (commands/Use.ts, Base.ts setAndInstallLocalPackageManager; config.json's commands.use, npm's, pnpm's and
        // yarn's install), and nothing where its parser refuses its words - an option before a --, or an operand more - or
        // finds no operand; its up the install of the manager the project names, which none of its words names
        // (commands/Up.ts): code no reading tells; and its other commands - cache, disable, enable, install, pack, and the
        // deprecated hydrate and prepare, which set up shims, the cache or a manager's own files, and its help and version -
        // none (its README; main.ts registers no other). The manager it runs is the one it installed, its file taken from its
        // own directory (sources/corepackUtils.ts's runVersion), never the PATH's (RunsItsOwn). Its package installs
        // corepack, and pnpm, pnpx, yarn and yarnpkg, each that manager's row's (corepack 0.37.0's package.json bin).
        Wrapper(
            ["corepack"],
            new(
                string.Empty,
                [],
                string.Empty,
                [],
                DoubleDash: false,
                Alone: ["cache", "disable", "enable", "install", "pack", "hydrate", "prepare", "-h", "--help", "-v", "--version"],
                Instead: new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["use"] = ["install"] },
                Unnamed: ["up"],
                Separated: true)) with
        {
            CodePlace = "runs by its up the install of the package manager its project names, which none of its words names",
            RunsItsOwn = true,
        },

        // Launchers that run a program by commands of their own - volta's run, mise's exec and x, fnm's exec, asdf's exec -
        // which this table does not read: rows of code, each word the program they may run.
        Code(["volta"], [], "the program its run starts, which this table does not read"),
        Code(["mise"], [], "the program its exec or x starts, which this table does not read"),
        Code(["fnm"], [], "the program its exec starts, which this table does not read"),
        Code(["asdf"], [], "the program its exec starts, which this table does not read"),

        // Launchers that run a program its words name, or the project's code, by commands of their own, and whose other
        // commands run neither (RunsByCommand): rustup's run (the rustup book's concepts/toolchains, "rustup run my-toolchain
        // rustc"), pyenv's exec and do (its COMMANDS.md); the exec of rbenv, nodenv, goenv and jenv, and of their kin plenv
        // (plenv 2.2.0), phpenv (v1.1.0), luaenv, scalaenv (0.1.14), sbtenv (0.0.24), crenv (v1.1.0), exenv (v0.1.0) and
        // swiftenv (1.5.0) - each one's libexec/<name>-exec usage, "<name> exec <command> [args]" - a command of theirs a
        // plugin's, found on the PATH as <name>-<command> (rbenv v1.3.2's libexec/rbenv), read as that program, one this table
        // holds no row of; nvs' run and exec (its README); n's run, its use and as, and exec, past the value of its -a and
        // --arch (its bin/n); nave's use, auto and exit, each of which starts the program its words name - or, with none, a
        // shell - in a shell nave starts (nave v3.5.6's nave.sh usage), its named, which execs the command after a named
        // environment's name and version (nave_named), its test, which builds a Node release's source and runs its make
        // test-all (nave_test), its install and usemain, which run that source's configure and make where no binary of it
        // serves (its build), and its cache ls, which hands its words to find (its nave_cache); vfox's exec and its alias x,
        // which run the command after the tools they name, and its plugin test and plugin run, which run a plugin's Lua tests
        // and one of its hooks (vfox v1.1.1's cmd/commands/exec.go, plugin.go); zvm's run and its alias exec, past the value of
        // its --color, spelt with one dash too (zvm v0.9.7's main.go; urfave/cli v3.14.0's parseFlags); dvm's exec, which runs
        // deno with its words (dvm v1.11.7's
        // src/cli.rs); hermit's exec, which runs a package's binary, and its test, which runs a package's tests, past the
        // values of its --env, --cpu-profile, --mem-profile, --level, --lock-timeout and --user-config (hermit v0.56.1's
        // app/commands.go, exec_cmd.go, test_cmd.go); puro's flutter, dart, pub, run, eval, repl and build-shell - its build-env
        // and buildenv too, and its engine's build-shell by each of those names - each of which
        // runs Flutter's or Dart's tools, Dart code or a command (puro 1.5.0's puro/lib/src/commands), past the values of its
        // options (its cli.dart addOption), and its --git-executable, the program it starts for each git command it runs (its
        // git/git.dart); nodebrew's exec, which hands the command after a version to a shell, its
        // compile, which runs a Node release's configure and make, and its migrate-package, which runs npm's install of each
        // package of a version, its commands' dashes read as underscores (nodebrew v1.2.0's nodebrew _cmd_exec, _cmd_compile,
        // _cmd_migrate_package); fvm's flutter, dart, exec and spawn (fvm.app's basic
        // commands); elan's run (elan v4.5.0's src/elan-cli/elan_mode.rs); swiftly's run (swiftly 1.2.0's
        // Sources/Swiftly/Run.swift); and rye's (rye 0.44.0's rye/src/cli): its run; its test, which runs pytest on the
        // project's tests (test.rs); its build, which runs the project's build backend (build.rs); its sync, and its add,
        // remove and test, which sync the project (sync::autosync), installing it by its build backend; its lock, which
        // resolves the project's dependencies, its own among them, through its build backend's metadata (lock.rs); its
        // install and tools install, which install a package, one in the tree by its build backend (install.rs); its init,
        // which runs a setup.py it finds to import what it says (init.rs import_setup_py); its self, whose update builds rye
        // with cargo install and runs the rye it installs (rye.rs update); its toolchain register, which runs the interpreter
        // its word names (toolchain.rs); and its --env-file before its command, a file of variables it loads into its own
        // environment and every program it runs - variables that may choose what runs, which this table does not read
        // (mod.rs Args, dotenvy). Its config, fetch, fmt and format, lint and check (ruff, a program of its own), make-req,
        // pin, publish (twine, of its own), show, uninstall, version and list run neither.
        RunsByCommand(["rustup"], ["run"]),
        RunsByCommand(["pyenv"], ["exec", "do"]),
        RunsByCommand(["rbenv"], ["exec"]),
        RunsByCommand(["nodenv"], ["exec"]),
        RunsByCommand(["goenv"], ["exec"]),
        RunsByCommand(["jenv"], ["exec"]),
        RunsByCommand(["plenv"], ["exec"]),
        RunsByCommand(["phpenv"], ["exec"]),
        RunsByCommand(["luaenv"], ["exec"]),
        RunsByCommand(["scalaenv"], ["exec"]),
        RunsByCommand(["sbtenv"], ["exec"]),
        RunsByCommand(["crenv"], ["exec"]),
        RunsByCommand(["exenv"], ["exec"]),
        RunsByCommand(["swiftenv"], ["exec"]),
        RunsByCommand(["nvs"], ["run", "exec"]),
        RunsByCommand(["n"], ["run", "use", "as", "exec"], ["-a", "--arch"]),
        RunsByCommand(
            ["nave"],
            ["use", "auto", "exit", "named", "test", "install", "usemain"],
            actions: [new("cache", ["ls"]) { Words = CommandWords.Action }]),
        RunsByCommand(["vfox"], ["exec", "x"], actions: [new("plugin", ["test", "run"]) { Words = CommandWords.Action }]),
        RunsByCommand(["zvm"], ["run", "exec"], ["--color", "-color"]),
        // Beside another word, its --version is exec's, which takes in the next the version of the deno it runs (dvm v1.11.7's
        // src/cli.rs: Exec's disable_version_flag and its option long = "version").
        RunsByCommand(["dvm"], ["exec"]),
        RunsByCommand(["hermit"], ["exec", "test"], ["--env", "--cpu-profile", "--mem-profile", "--level", "--lock-timeout", "--user-config"]),
        RunsByCommand(
            ["puro"],
            ["flutter", "dart", "pub", "run", "eval", "repl", "build-shell", "build-env", "buildenv"],
            ["--pub-cache-dir", "--git-executable", "--root", "--dir", "--project", "-p", "--env", "-e", "--flutter-git-url", "--engine-git-url",
             "--dart-sdk-git-url", "--releases-json-url", "--flutter-storage-base-url", "--log-level"],
            ["--git-executable"],
            [new("engine", ["build-shell", "build-env", "buildenv"]) { Words = CommandWords.Action }]),
        RunsByCommand(["nodebrew"], ["exec", "compile", "migrate-package", "migrate_package"]),
        RunsByCommand(["fvm"], ["flutter", "dart", "exec", "spawn"]),
        RunsByCommand(["elan"], ["run"]),
        RunsByCommand(["swiftly"], ["run"]),
        RunsByCommand(
            ["rye"],
            ["run", "test", "build", "sync", "add", "remove", "lock", "install", "init", "self"],
            ["--env-file"],
            ["--env-file"],
            [new("tools", ["install"]) { Words = CommandWords.Action }, new("toolchain", ["register"]) { Words = CommandWords.Action }]),

        // Launchers whose every command may run code this table does not read: proto's run and exec, past global options of
        // its own that take values (moonrepo.dev's proto commands), pkgx's program its first word names (its README),
        // direnv's exec, export and reload, which evaluate the .envrc of a directory (its man page), devbox's run of a
        // script or a command (its CLI reference), chruby-exec's command after its '--', which it hands a login shell as a
        // line (chruby v0.3.9's bin/chruby-exec), rvm's do and exec, past words of its own that choose rubies and directories
        // (rvm 1.29.12's scripts/cli), ghcup's run, past global options of its own that take values (ghcup v0.1.50.2's
        // lib-opt/GHCup/OptParse/Run.hs), aqua's exec, past its own (aqua v2.66.1's pkg/cli/exec), and opam's exec, past
        // its own (opam 2.6.1's src/client/opamCommands.ml) - rows of code, as volta's.
        Code(["proto"], [], "the tool its run or exec starts, which this table does not read"),
        Code(["pkgx"], [], "the program its words name, which this table does not read"),
        Code(["direnv"], [], "the .envrc its exec, export and reload evaluate, and the command its exec starts"),
        Code(["devbox"], [], "the script or the command its run starts, which this table does not read"),
        Code(["chruby-exec"], [], "the command after its '--', which it hands a login shell as a line"),
        Code(["rvm"], [], "the command its do or exec starts, which this table does not read"),
        Code(["ghcup"], [], "the command its run starts, which this table does not read"),
        Code(["aqua"], [], "the command its exec starts, which this table does not read"),
        Code(["opam"], [], "the command its exec starts, which this table does not read"),
        // npm's options as nopt reads them: its dashes, any count, taken off - a name one of its options spells whole, a
        // shorthand of its by its name or a cluster of its single letters (--C as -C, --wC as -w -C), a long option's name
        // or a start of it (-prefix, -prefi), any count of no- before it reading it as a boolean (--no-global=false) - so any
        // such word is read as each option it may be. Its shorthands: each definition's short letter and its own
        // (npm/cli's workspaces/config/lib/definitions, definitions.js and index.js), each with the words it expands to;
        // its -g, --global and --workspaces booleans (definitions.js). Its package installs it as npm and npx (npm/cli's
        // package.json bin). Its --prefix, -C, "forces non-global commands to run in the specified folder" (npm's config docs)
        // and moves npm itself nowhere, so its words are read there and where it starts (no DirectoryMoves.Itself). Its
        // --workspace (-w), --workspaces (-ws) and --include-workspace-root (-iwr), "run a command in the context of the
        // configured workspaces" (npm's config docs, workspace): which they choose read by DirectoryMoves.Selecting. Its -w is
        // its shorthand of --workspace, as nopt reads it (npm's config definitions, shorthands), so no list spells it whole:
        // one that did would have nopt's reading take -w for an option of that name, which no other list holds.
        Wrapper(["npx", "npm"], null) with
        {
            OneDash = OneDashWord.AnyDashes,
            CodeOptions = ["-c", "--call"],
            LongNames = ["ca"],
            Shorthands = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["a"] = "--all", ["c"] = "--call", ["f"] = "--force", ["g"] = "--global", ["L"] = "--location", ["l"] = "--long",
                ["m"] = "--message", ["p"] = "--parseable", ["C"] = "--prefix", ["S"] = "--save", ["B"] = "--save-bundle",
                ["D"] = "--save-dev", ["E"] = "--save-exact", ["O"] = "--save-optional", ["P"] = "--save-prod", ["?"] = "--usage",
                ["H"] = "--usage", ["h"] = "--usage", ["v"] = "--version", ["w"] = "--workspace", ["y"] = "--yes",
                ["d"] = "--loglevel info", ["dd"] = "--loglevel verbose", ["ddd"] = "--loglevel silly", ["q"] = "--loglevel warn",
                ["quiet"] = "--loglevel warn", ["s"] = "--loglevel silent", ["silent"] = "--loglevel silent", ["verbose"] = "--loglevel verbose",
                ["n"] = "--no-yes", ["no"] = "--no-yes", ["enjoy-by"] = "--before", ["desc"] = "--description", ["help"] = "--usage",
                ["local"] = "--no-global", ["porcelain"] = "--parseable", ["readonly"] = "--read-only", ["reg"] = "--registry",
                ["iwr"] = "--include-workspace-root", ["ws"] = "--workspaces",
            },
            Flags = ["-g", "--global", "--workspaces", "--include-workspace-root"],
            Moves = new(["--prefix", "-C"])
            {
                Selecting = WorkspaceSelection.Npm,
                Untold = DirectoryUntold.After(
                    "in each workspace its -w or --workspaces names, or in the global directory its -g or --location=global|user names",
                    "--workspace",
                    "--workspaces",
                    "-g",
                    "--global").Choosing(GlobalLocations, "--location", "-L"),
                Variables = NpmVariables,
                Settings = SettingsFiles.Npm,
            },
        },
        // pnpm's options as its parse-cli-args reads them, by its own nopt (@pnpm/nopt), as npm's are read: any count of
        // dashes, a name one of its options spells whole, a shorthand of its by its name or a cluster of its single letters, a
        // long option's name or a start of it, any count of no- before it reading it as a boolean. Its shorthands: its
        // universal ones (pnpm's src/shorthands.ts), each with the words it expands to. --dir names the
        // directory, and --prefix - npm's name for it, renamed --dir where no --dir is given, whatever their order (pnpm 11's
        // parseCliArgs.ts RENAMED_OPTIONS and parse-cli-args' applyRenamedOptions; pnpm 12's renamed_options.rs
        // drop_shadowed_aliases), pnpm moving itself there before it reads any other word - run as if pnpm was started there -
        // so its words, its settings and its check are read there alone (DirectoryMoves.Itself); two of them naming different
        // directories untold, for pnpm 11 picks one by the order of its
        // options' first words, not of its words; --workspace-root runs it in the workspace's root, which pnpm finds above
        // where it starts, --recursive, --filter and --filter-prod in each workspace package they choose, -g/--global,
        // --global-dir and --location=global in the global directory (parse-cli-args' isGlobalScope); and a
        // --config.<option> is that option to pnpm 11, whose normalizeOptions takes --config.dir as dir after the rename
        // (so --config.prefix as nothing that moves it). pnpm 12 reads its words beside (PnpmTwelve), a move either reads
        // a move, two moves apart untold. Its command, the first word no option takes after its pm (parseCliArgs.ts
        // stripPreCommandPrefixes), reads shorthands and long options of its own over the universal ones (add.ts: d, e, o,
        // p and --workspace; update/index.ts: D, P and --workspace; packApp.ts: t, o; exec.ts and dlx.ts: c, its
        // --shell-mode, which hands it code wherever it stands, its command untold (ProgramRow.Readings); run.ts and exec.ts:
        // --parallel, its --recursive among the words it expands to, and run's s) - any other's change no word's move, its
        // letters the universal ones (install.ts, outdated.ts: D, P); its recursive, multi and m run the
        // command after them as its -r does (exploratory.ts RECURSIVE_CMDS, stripRecursivePrefix), the first word after its
        // separator too (index.ts resolveCommand, remain[0]); and its own options end at create, exec and test (parseCliArgs.ts
        // escapeArgs), at the name of what run and dlx run (getEscapeArgs, SPECIALLY_ESCAPED_CMDS) and at its separator; with's
        // version has the next word stand as its command again, for with hands the words after it to the pnpm of that version
        // it starts where this one started, which reads them as its own, and with current is stripped before its words are
        // read (stripPreCommandPrefixes) - the words before with read too where they read heavier, the cautious side, though
        // the pnpm it starts never reads them: pnpm 11.29.0's with hands it the words after its version alone, in an
        // environment of this one's with its PATH, COREPACK_ROOT and pnpm_config_pm_on_fail set
        // (pnpm11/engine/pm/commands/src/with/with.ts handler, createChildEnv; spawnPnpm.ts), so an --ignore-workspace
        // before with is not credited to it (MovesRead.Command). Its commands marked recursiveByDefault
        // (install.ts, dedupe.ts, prune.ts, import/index.ts, cleanInstall.ts, list.ts, ll.ts, why.ts, peers.ts, audit.ts,
        // sbom.ts, approveBuilds.ts, patch.ts, patchCommit.ts, patchRemove.ts, change/index.ts; cmd/index.ts
        // recursiveByDefaultCommands, each by every name it takes) run in each package of the workspace it finds above where
        // it reads its words (WorkspaceRecursion), which only the tree tells (CommandPlace.Sought). Its package installs it as
        // pn too, and as pnpx and pnx, which run its dlx (pnpm11/pnpm/package.json's bin, bin/pnpx.mjs; pnpm 12's
        // pnpm/npm/pnpm/package.json's bin and its pn, pnpx and pnx launchers).
        Wrapper(["pnpm", "pn", "pnpx", "pnx"], null) with
        {
            NamedCommands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["pnpx"] = "dlx", ["pnx"] = "dlx" },
            OneDash = OneDashWord.AnyDashes,
            CodeOptions = ["-c", "--shell-mode"],
            Shorthands = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["s"] = "--reporter=silent", ["d"] = "--loglevel=info", ["dd"] = "--loglevel=verbose", ["ddd"] = "--loglevel=silly",
                ["L"] = "--latest", ["r"] = "--recursive", ["silent"] = "--reporter=silent", ["verbose"] = "--loglevel=verbose",
                ["quiet"] = "--loglevel=warn", ["q"] = "--loglevel=warn", ["h"] = "--help", ["H"] = "--help", ["?"] = "--help",
                ["usage"] = "--help", ["v"] = "--version", ["f"] = "--force", ["local"] = "--no-global", ["l"] = "--long",
                ["p"] = "--parseable", ["porcelain"] = "--parseable", ["prod"] = "--production", ["development"] = "--dev",
                ["g"] = "--global", ["S"] = "--save", ["D"] = "--save-dev", ["P"] = "--save-prod", ["E"] = "--save-exact",
                ["O"] = "--save-optional", ["C"] = "--dir", ["w"] = "--workspace-root", ["i"] = "--interactive", ["F"] = "--filter",
                ["y"] = "--yes",
            },
            Flags = PnpmFlags,
            Verbs = new(
                [
                    new(["add"], new Dictionary<string, string>(StringComparer.Ordinal) { ["d"] = "--save-dev", ["e"] = "--save-exact", ["o"] = "--save-optional", ["p"] = "--save-prod" }, ["workspace"]),
                    new(["update", "up", "upgrade"], new Dictionary<string, string>(StringComparer.Ordinal) { ["D"] = "--dev", ["P"] = "--production" }, ["workspace"]),
                    new(["pack-app"], new Dictionary<string, string>(StringComparer.Ordinal) { ["t"] = "--target", ["o"] = "--output-dir" }, []),
                    new(["exec"], new Dictionary<string, string>(StringComparer.Ordinal) { ["parallel"] = PnpmParallel, ["c"] = "--shell-mode" }, []) { Ends = VerbEnds.AtCommand },
                    ProgramVerb.Ending(VerbEnds.AtCommand, "create", "test"),
                    // Its run by either name (exec/commands/src/run.ts' commandNames), each with run's shorthands
                    // (cmd/index.ts' shorthandsByCommandName) and read as run (getCommandFullName).
                    new(["run", "run-script"], new Dictionary<string, string>(StringComparer.Ordinal) { ["parallel"] = PnpmParallel, ["s"] = "--sequential --workspace-concurrency=1" }, []) { Ends = VerbEnds.AtName },
                    new(["dlx"], new Dictionary<string, string>(StringComparer.Ordinal) { ["c"] = "--shell-mode" }, []) { Ends = VerbEnds.AtName },
                    ProgramVerb.Ending(VerbEnds.Resumes, "with"),
                ],
                PnpmRecursive)
            {
                Prefixes = ["pm"],
                PastSeparator = true,
            },
            AlsoReadBy = PnpmTwelve,
            Moves = new(["--dir", "-C"])
            {
                Yielding = ["--prefix"],
                Agreeing = true,
                Itself = true,
                SpeltAsSettings = "--config.",
                Untold = DirectoryUntold.After(
                    "in the workspace's root its -w finds, in each workspace package its -r, recursive, --parallel or --filter chooses, or in the global directory its -g, "
                        + "--global-dir or --location=global names",
                    "-w",
                    "--workspace-root",
                    "-r",
                    "--recursive",
                    "-F",
                    "--filter",
                    "--filter-prod",
                    "-g",
                    "--global",
                    "--global-dir").Choosing(["global"], "--location"),
                Workspace = PnpmWorkspace(
                    "install", "i", "dedupe", "prune", "import", "ci", "clean-install", "ic", "install-clean", "list", "ls", "ll", "la", "why", "peers",
                    "audit", "sbom", "approve-builds", "patch", "patch-commit", "patch-remove", "change"),
                Variables = PnpmMovingVariables,
                Settings = SettingsFiles.Pnpm,
            },
        },
        // yarn's package installs it as yarn and yarnpkg, yarn 1's and yarn 4's alike (yarn 1.22.22's package.json bin;
        // @yarnpkg/cli-dist 4.9.2's). Its own options end at its first '--': yarn 1.22.22 parses the words before it alone
        // (src/cli/index.js, doubleDashIndex), and yarn 4.9.2 reads its --cwd before its command (its cli's lib.ts). No
        // variable moves it: yarn 1 takes its --cwd from its words and its .yarnrc alone (src/rc.js, getRcArgs), the words'
        // own after the file's, which stand over it (src/cli/index.js) - those it keeps as its own alone, the words it hands
        // its run's script on none of them (YarnProxied) - and yarn 4 from its words (lib.ts, checkCwd).
        Wrapper(["yarn", "yarnpkg"], null) with
        {
            CodeOptions = ["exec"],
            EndsOptions = ["--"],
            Moves = new(["--cwd"]) { Agreeing = true, Settings = SettingsFiles.Yarn },
            Proxied = YarnProxied,
        },
        // pixi's crate builds it as pixi alone, its one binary (pixi 0.58.0's crates/pixi/Cargo.toml).
        Wrapper(["pixi"], null) with { CodeOptions = ["run"] },
        // go's -C, with one dash or two, its directory the next word or after an = (go 1.25.3's src/cmd/go/main.go
        // handleChdirFlag), changes to it "before running the command", the files its words name read after
        // (cmd/go's build flags): its words read there alone (DirectoryMoves.Itself).
        Wrapper(["go"], null) with
        {
            CodeOptions = ["-exec", "--exec", "-toolexec", "--toolexec"],
            ValuePastEquals = true,
            Moves = new(["-C", "--C"]) { Agreeing = true, Itself = true },
        },
        // cargo's crate builds it as cargo alone, its one binary (cargo 0.99.0's Cargo.toml [[bin]]). Its -C changes the
        // working directory "before executing any specified operations", its manifest and its .cargo/config.toml sought from
        // there (cargo(1)): its words read there alone (DirectoryMoves.Itself).
        Wrapper(["cargo"], null) with { CodeOptions = ["--config"], ValuePastEquals = true, Moves = new(["-C"]) { Agreeing = true, Itself = true } },
    ];

    /// <summary>
    /// The variables some row's program reads in any letter case (<see cref="OptionVariable.AnyCase"/>: npm's), each by its
    /// name in any case with whether what one of its casings holds runs that program's command elsewhere
    /// (<see cref="ProgramRow.MovedBy"/>): what tells which casing of it a place keeps
    /// (<see cref="Execution.CommandPlace.Placed"/>). Taken from <see cref="Rows"/> alone, so a variable added to a row is
    /// kept so with it; no two rows read one so, which its making holds.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Func<string, bool>> MovingInAnyCase =
        (from row in Rows
         from variable in row.Moves?.Variables ?? []
         where variable.AnyCase
         from name in variable.Names
         select (name, moves: (Func<string, bool>)(value => row.MovedBy(variable.Option, value))))
        .ToDictionary(each => each.name, each => each.moves, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The row of a batch file (<see cref="BatchFiles.Is"/>), whatever its name: cmd runs it, reading each of its words
    /// again as code where the file names it - <c>%1</c>, <c>%~1</c>, <c>%*</c> - as cmd itself, its own row, reads its
    /// <c>/c</c>'s.
    /// </summary>
    internal static readonly ProgramRow BatchFile = Code([], [], "each of its words, which cmd reads again as code where the file names it: %1, %~1 or %*");

    /// <summary>
    /// The row of a package's spec whose program's name cannot be read (<see cref="SpecName"/>): no name before its version, a
    /// scope's package with none - which may be any program, so a command naming one is never read as light.
    /// </summary>
    internal static readonly ProgramRow UnreadSpec = Code([], [], "a package's spec that names no program, which may start any");

    /// <summary>
    /// The row of a WSL distribution's own launcher - <c>ubuntu</c>, <c>ubuntu2204.exe</c>, <c>debian</c>, <c>kali</c>,
    /// <c>opensuse-*</c>, <c>sles-*</c> and their kind - by what its name is (<see cref="Launcher"/>): it hands its words to
    /// the distribution's shell, as wsl does.
    /// </summary>
    internal static readonly ProgramRow Launchers = Code([], ["-c"], "the command its run hands the distribution's shell");

    /// <summary>The names a WSL distribution's own launcher goes by (<see cref="Launchers"/>), read of a program's name (<see cref="Name"/>).</summary>
    internal static readonly System.Text.RegularExpressions.Regex Launcher = Text.LinearRegex.Compile(
        @"^(?:ubuntu[0-9.]*|debian|kali(?:-linux)?|opensuse[\w.-]*|sles[\w.-]*|oraclelinux[\w.]*|fedoraremix|almalinux[\w.-]*|pengwin)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Whether <paramref name="word"/>, the first word of Windows' Python launcher (<c>py</c>, <c>pyw</c>), is the version of
    /// Python it runs, which it takes as its own and never hands Python: a <c>-</c> and a digit - a core release's tag,
    /// <c>-3</c>, <c>-3.12</c>, <c>-3.7-32</c>, <c>-3.7-64</c> - or <c>-V:</c> and any runtime's (<c>-V:Company/Tag</c>).
    /// Python takes no option that starts so. Read as the launcher's first word alone.
    /// </summary>
    /// <param name="word">The launcher's first word.</param>
    internal static bool LaunchesVersion(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return word.Length > 1 && word[0] == '-' && (char.IsAsciiDigit(word[1]) || word.StartsWith("-V:", StringComparison.Ordinal));
    }

    /// <summary>
    /// The word as a program's name, as Windows reaches a program by it: its last segment read as Windows reads a name
    /// along a path - its trailing dots and spaces and an NTFS stream's suffix gone (<see cref="WindowsNames.Trimmed"/>), so
    /// <c>git.exe.</c> and <c>"git.exe "</c> are the git they run - with a Windows program's end folded away
    /// (<see cref="ProgramEnds"/>). Read so on every system, as both separators are: a Windows spelling is read on Linux
    /// too, and a name read as one it is not can only make it heavier or refused. A short name Windows gives a program
    /// (<c>TERRAF~1</c>) is read as the long name the machine it runs on gives it where a program is found by its file
    /// (<see cref="ProgramFiles.LongName"/>).
    /// </summary>
    /// <param name="word">The word that names the program.</param>
    internal static string Name(string word)
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            return word;
        }

        return WindowsName(LastSegment(word), ProgramEnds);
    }

    /// <summary>
    /// The program's name <paramref name="word"/> names, read as a package runner reads a package's spec too (<see cref="Spec"/>):
    /// its name (<see cref="Name"/>) without the version a runner is told after it (<c>pnpm@9</c>, <c>DssHarness@0.7.2</c>,
    /// a scope's package <c>@scope/pkg@1</c> by its own name, <c>pkg</c>), or a path's last segment (<c>tools@2/pnpm</c>).
    /// The one reading of a program's name from a package spec: its row's (<see cref="RowOf"/>), so a program a package
    /// runner starts by its spec - npx's, pnpm's dlx's, any wrapper's word - is read as that program, and this tool's
    /// (<c>ToolRunners.NamesThisTool</c>). A word read so as a program it is not can only make a command heavier or refused.
    /// Where no name can be read - a spec that names none: no name before its version, a scope's package with none - the
    /// word itself, which names no program the table or this tool's name reads, and which <see cref="RowOf"/> reads as any
    /// (<see cref="UnreadSpec"/>).
    /// </summary>
    /// <param name="word">The word that names the program, a path to it, its name or a package's spec.</param>
    internal static string SpecName(string word) => Spec(word) ?? word;

    /// <summary>
    /// The program's name <paramref name="word"/> names (<see cref="SpecName"/>), read both ways it may be meant: as a path,
    /// where a separator stands in it past a scope's (<c>tools@2/pnpm</c>, <c>/usr/local/bin/pnpm@9</c>), by its last
    /// segment without a version after it; and as a package's spec, where no separator stands before its version's
    /// <c>@</c> (<see cref="SpecParts"/>) - for a version may hold one (<c>pnpm@https://host/pnpm-9.0.0.tgz</c>,
    /// <c>pnpm@file:../pnpm.tgz</c>) - by its own name before that <c>@</c>. The path's where a row reads it; else the
    /// spec's, null where it names none - no name before its version, a scope's package with none; else the path's: so a
    /// word read both ways is read by a row over none, the heavier.
    /// </summary>
    /// <param name="word">The word that names the program, a path to it, its name or a package's spec.</param>
    private static string? Spec(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var (begin, version) = SpecParts(word);
        var separator = word.IndexOfAny(SpecSeparators, begin);
        var path = separator < 0 ? null : Unversioned(Name(word));

        if (path is not null && RowNamed(path) is not null)
        {
            return path;
        }

        if (separator < 0 || (version >= 0 && version < separator))
        {
            var name = Name(word[begin..(version < 0 ? word.Length : version)]);

            return name.Length == 0 ? null : name;
        }

        return path;
    }

    /// <summary>The separators a package's spec and a path are read by, either on every system (<see cref="LastSegment"/>).</summary>
    private static readonly char[] SpecSeparators = ['/', '\\'];

    /// <summary>
    /// Where a package's spec's own name begins - past a scope's slash in a scope's package (<c>@scope/pkg@1</c>), else at its
    /// start - and where its version's <c>@</c> stands: the first from there that is not the spec's first character, which
    /// is a scope's, or the one cmd reads as keeping a command from being echoed; -1 where none stands. The one reading of
    /// where a spec's version starts, for its name (<see cref="Spec"/>) and for the spec without it
    /// (<see cref="Unversioned"/>).
    /// </summary>
    /// <param name="spec">The spec.</param>
    private static (int Begin, int Version) SpecParts(string spec)
    {
        var begin = spec.StartsWith('@') && spec.IndexOfAny(SpecSeparators) is > 1 and var slash ? slash + 1 : 0;
        var from = Math.Max(begin, 1);

        return (begin, from < spec.Length ? spec.IndexOf('@', from) : -1);
    }

    /// <summary>
    /// <paramref name="spec"/>, a package's spec as a package runner is told it, without its version (<see cref="SpecParts"/>):
    /// what stands before the first <c>@</c> of its own name that is not its first character (<c>jest@29</c> is <c>jest</c>,
    /// <c>@scope/pkg@1</c> <c>@scope/pkg</c>); the whole where none stands. Read by every reader of a spec's program
    /// (<see cref="SpecName"/>, a runner's start in a test command).
    /// </summary>
    /// <param name="spec">The spec.</param>
    internal static string Unversioned(string spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var version = SpecParts(spec).Version;

        return version > 0 ? spec[..version] : spec;
    }

    /// <summary>
    /// <paramref name="name"/> as Windows reaches a file by it - its trailing dots and spaces and an NTFS stream's suffix gone
    /// (<see cref="WindowsNames.Trimmed"/>) - with the first of <paramref name="ends"/> it ends with folded away, a name that
    /// is that end alone kept: the one reading of a program's name on Windows, for what it is (<see cref="Name"/>) and for
    /// what a step's start reaches (<see cref="Starts"/>).
    /// </summary>
    /// <param name="name">The name, no path.</param>
    /// <param name="ends">The ends folded away.</param>
    private static string WindowsName(string name, IReadOnlyList<string> ends)
    {
        var trimmed = WindowsNames.Trimmed(name);

        return ends.FirstOrDefault(end => trimmed.Length > end.Length && trimmed.EndsWith(end, StringComparison.OrdinalIgnoreCase)) is { } folded
            ? trimmed[..^folded.Length]
            : trimmed;
    }

    /// <summary>
    /// Whether <paramref name="word"/> names <paramref name="program"/>: its name as a program's is read (<see cref="Name"/>)
    /// is the program's, without regard to case, as Windows reaches a program - the one reading of the program a test
    /// command starts by its name, where it is read for what it is rather than for what it runs (<c>npm.cmd</c> and
    /// <c>NODE.EXE.</c> are npm and node; <c>dart.sh</c> is a script of its own, no dart).
    /// </summary>
    /// <param name="word">The word that names the program, by its name or its path.</param>
    /// <param name="program">The program, as its own name spells it.</param>
    internal static bool IsNamed(string word, string program)
    {
        ArgumentNullException.ThrowIfNull(word);

        return string.Equals(Name(word), program, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a step that starts <paramref name="word"/>, a bare name, starts the program <paramref name="program"/> names
    /// on the system it runs on - the exact reading an allow-list needs, where a word read as a name it is not lets an
    /// undeclared program run, so nothing is folded that the system starting it does not fold (<see cref="Name"/>'s cautious
    /// folds, read on every system, can only make a command heavier or refused). No <c>@</c> is taken off: cmd reads one
    /// only at the start of a line it parses, and the line this tool hands cmd for a batch file begins with the file's whole
    /// path (<see cref="BatchFiles.Line"/>), never the step's word. On Windows each name is read as Windows reaches a file by
    /// it - its trailing dots and spaces and an NTFS stream's suffix gone - and an end a step's start reaches a program by
    /// folded away (<see cref="WindowsName"/>, <see cref="StartedEnds"/>; the runner reaches the file so too,
    /// <c>ProcessRunner.WithWindowsExtension</c>); elsewhere each is the file's name as written. The two compared as the
    /// system the step runs on compares names (<paramref name="comparison"/>).
    /// </summary>
    /// <param name="word">The bare name the step starts.</param>
    /// <param name="program">The program's name, as declared, read the same way.</param>
    /// <param name="windows">Whether the step runs on Windows.</param>
    /// <param name="comparison">How the system the step runs on compares names.</param>
    internal static bool Starts(string word, string program, bool windows, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(program);

        return windows
            ? string.Equals(WindowsName(word, StartedEnds), WindowsName(program, StartedEnds), comparison)
            : string.Equals(word, program, comparison);
    }

    /// <summary>
    /// Whether <paramref name="name"/>, a program's name (<see cref="Name"/>), is <paramref name="program"/>'s without regard
    /// to case, or that name with its version after it - digits, parted by dots (<c>python3.12</c>, <c>php8.4</c>) - and,
    /// for a program whose builds name it so (<see cref="AbiLetters"/>), the letters of its build after the version
    /// (<c>python3.13t</c>, <c>python3.12d</c>) and a Windows debug build's <c>_d</c> after all of it (<c>python_d</c>,
    /// <c>python3.13t_d</c>): the one reading of a program named with its version.
    /// </summary>
    /// <param name="name">The program's name.</param>
    /// <param name="program">The program, as its own name spells it.</param>
    internal static bool IsVersionOf(string name, string program)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(program);

        if (!name.StartsWith(program, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = name.AsSpan(program.Length);

        if (AbiLetters(program) is { } abi)
        {
            // A Windows debug build's _d after all of it; then the build's letters, after a version alone.
            rest = rest.EndsWith("_d", StringComparison.OrdinalIgnoreCase) ? rest[..^2] : rest;

            var letters = rest.Length;

            while (letters > 0 && abi.Contains(char.ToLowerInvariant(rest[letters - 1]), StringComparison.Ordinal))
            {
                letters--;
            }

            if (letters < rest.Length && (letters == 0 || !char.IsAsciiDigit(rest[letters - 1])))
            {
                return false;
            }

            rest = rest[..letters];
        }

        // Nothing after it, or digits parted by dots: no dot first, last or beside another.
        var digit = rest.Length == 0;

        foreach (var character in rest)
        {
            if (char.IsAsciiDigit(character))
            {
                digit = true;
            }
            else if (character == '.' && digit)
            {
                digit = false;
            }
            else
            {
                return false;
            }
        }

        return digit;
    }

    /// <summary>
    /// The row of the program <paramref name="word"/> names: a batch file's, whatever its name (<see cref="BatchFile"/>);
    /// else its name's, read as a package's spec too (<see cref="SpecName"/>: <c>pnpm@9</c> is pnpm), by any of its row's
    /// names with its version after it or none (<see cref="IsVersionOf"/>), or a WSL distribution's launcher's by what its
    /// name is (<see cref="Launchers"/>); a spec that names no program the row that reads it as any
    /// (<see cref="UnreadSpec"/>); null where the program is plain.
    /// </summary>
    /// <param name="word">The word that names the program, a path to it, its name or a package's spec.</param>
    internal static ProgramRow? RowOf(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        if (string.IsNullOrWhiteSpace(word))
        {
            return null;
        }

        if (Spec(word) is not { } name)
        {
            return UnreadSpec;
        }

        return BatchFiles.Is(WindowsNames.Trimmed(LastSegment(word))) ? BatchFile : RowNamed(name);
    }

    /// <summary>The first name of the row <paramref name="word"/> has, by which its kind is told (<c>python</c>, of <c>pypy</c>); null where it has none, and where its row names no program: a batch file's, a spec's that names none.</summary>
    /// <param name="word">The word that names the program, a path to it, its name or a package's spec.</param>
    internal static string? KindOf(string word) => RowOf(word)?.Names is [var first, ..] ? first : null;

    /// <summary>
    /// The row of the program <paramref name="word"/> names as <see cref="RowOf"/> reads it, but a batch file's by the program
    /// it launches - its name, its end folded away (<see cref="Name"/>: <c>npx.cmd</c> is npm's npx, <c>pn.cmd</c> pnpm,
    /// <c>yarnpkg.cmd</c> yarn) - for whoever asks which program it is, never what cmd reads of its words: what that program
    /// prints (<see cref="Results.PhaseParsers.ForTests"/>), and where it reads its project from
    /// (<see cref="Testing.Shards.RunnerStart"/>: composer's).
    /// </summary>
    /// <param name="word">The word that names the program, a path to it, its name or a package's spec.</param>
    internal static ProgramRow? RowOfProgram(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var row = RowOf(word);

        return ReferenceEquals(row, BatchFile) && Spec(word) is { } name ? RowNamed(name) : row;
    }

    /// <summary>
    /// The row of the program named <paramref name="name"/> (<see cref="RowOf"/>): by any of its row's names with its version
    /// after it or none (<see cref="IsVersionOf"/>), or a WSL distribution's launcher's by what its name is
    /// (<see cref="Launchers"/>); null where none reads it.
    /// </summary>
    /// <param name="name">The program's name, read from a word (<see cref="Spec"/>).</param>
    private static ProgramRow? RowNamed(string name)
        => Rows.FirstOrDefault(row => row.Names.Any(program => IsVersionOf(name, program))) ?? (Launcher.IsMatch(name) ? Launchers : null);

    /// <summary>
    /// Whether <paramref name="word"/> names a program by a Windows short name (<see cref="WindowsNames.IsShortName"/>): its
    /// last segment, read as Windows reads a name (<see cref="WindowsNames.Trimmed"/>), a stem, a <c>~</c> and its number -
    /// which names the program only as the long name the machine it runs on gives it (<see cref="ProgramFiles.LongName"/>).
    /// </summary>
    /// <param name="word">The word that names the program.</param>
    internal static bool ShortNamed(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return WindowsNames.IsShortName(WindowsNames.Trimmed(LastSegment(word)));
    }

    /// <summary>
    /// How a refusal names the program <paramref name="word"/> names: a batch file as the file it is - its name is none the
    /// table reads it by - and any other by its name (<see cref="Name"/>).
    /// </summary>
    /// <param name="word">The word that names the program.</param>
    internal static string Called(string word)
        => ReferenceEquals(RowOf(word), BatchFile) ? $"the batch file '{WindowsNames.Trimmed(LastSegment(word))}'" : Name(word);

    /// <summary>
    /// Where the command a wrapper runs begins among <paramref name="words"/>, its own name first, read by its row
    /// (<see cref="WrappedStart"/>): the first word of that command, or none where it runs no command; code, where a word of
    /// its own is one of its options that hands it code or a command (<see cref="ProgramRow.CodeOptions"/>: env's
    /// <c>-S</c>, flock's <c>-c</c>, sudo's <c>-s</c>) - among its options, or where its command would begin, as flock takes
    /// its <c>-c</c> after its file - whose command cannot be told either, and where the words after its options are a
    /// command line its shell reads (<see cref="WrappedStart.Shell"/>: wsl's, but those after its <c>-e</c>, which it runs as
    /// written, <see cref="WrappedStart.Exec"/>); none where a command of its own that runs none stands first
    /// (<see cref="WrappedStart.Alone"/>, wsl's <c>--shutdown</c>); unread where its words hold one its row does not name,
    /// or the word where its command would begin is an option - one it took after its operands, as a wrapper that reorders its words does (<c>flock /tmp/l -x make</c>),
    /// which its row does not read - the cautious answer, for what it runs cannot be told. A command read to begin carries
    /// the directory the wrapper's own words move it to, where its row moves one (<see cref="CommandStart.Moved"/>,
    /// <see cref="ProgramRow.Moves"/>: env's <c>-C</c>, sudo's <c>-D</c>, pkexec's run in its user's home, find's
    /// <c>-execdir</c>). Each word looked at once. The one reading of it, which every reader asks through
    /// <see cref="DirectoryOf"/> (its <c>begins</c>) or <see cref="HandsCode"/>. A command of its own standing first that
    /// runs a program none of its words names is code (<see cref="WrappedStart.Unnamed"/>: corepack's <c>up</c>), and one
    /// that runs the program its one operand names begins there, given the row's words in the place of those after it
    /// (<see cref="WrappedStart.Instead"/>, <see cref="CommandBegin.Then"/>: corepack's <c>use</c>), its words read as its
    /// parser reads them (<see cref="InsteadOperand"/>): none where it runs nothing so.
    /// </summary>
    /// <param name="row">The wrapper's row, one whose start it reads.</param>
    /// <param name="words">The wrapper's name and its words.</param>
    /// <param name="byName">Whether a variable its words give its command hands it code by its name alone (<see cref="HandsCodeByName"/>).</param>
    private static CommandStart Begins(ProgramRow row, IReadOnlyList<string> words, bool byName)
    {
        var start = row.Start!;

        if (start.Markers is { } markers)
        {
            var marked = AfterMarker(row, words, markers);
            var moving = row.Moves is { } marking ? new MovesRead(row, marking) : null;

            // Its options before its marker, each word of them read by its row's spelling, whose words it does not walk
            // (fd's --base-directory); then the marker, which may move its command (find's -execdir).
            for (var own = 1; moving is not null && marked.Index is { } after && own < after - 1; own++)
            {
                Work.Step();

                moving.Read(words[own], own, OptionsNamed(row, row.Moves!, words, own));
            }

            if (moving is not null && marked.Index is { } begun)
            {
                moving.Read(words[begun - 1], begun - 1, [new OptionRead(words[begun - 1], null, begun - 1)]);
            }

            return Begun(row, words, marked, moving);
        }

        // A '--' standing first, which its parser passes over with its options ended (WrappedStart.Separated: corepack's):
        // the word after it read as a command of its own, and anything else after it unread.
        var separated = start.Separated && words.Count > 1 && words[1] == "--";
        var first = separated ? 2 : 1;

        // A command of its own standing first, which runs none (wsl's --shutdown, --list).
        if (words.Count > first && start.Alone.Contains(words[first], StringComparer.Ordinal))
        {
            return CommandStart.None;
        }

        // One that runs a program none of its words names (corepack's up): code no reading tells.
        if (words.Count > first && start.Unnamed.Contains(words[first], StringComparer.Ordinal))
        {
            return CommandStart.Code(words[first]);
        }

        // One that runs the program its one operand names, given words of the row's in the place of those after it
        // (corepack's use: the manager's install): none where its parser runs nothing for its words, unread where its operand
        // is a word no program is named by.
        if (words.Count > first && start.Instead.TryGetValue(words[first], out var instead))
        {
            return InsteadOperand(words, first + 1, separated) is not { } operand ? CommandStart.None
                : words[operand].StartsWith('-') ? CommandStart.Unread
                : CommandStart.At(operand, instead);
        }

        if (separated)
        {
            return CommandStart.Unread;
        }

        var at = 1;
        var moved = row.Moves is { } moves ? new MovesRead(row, moves) : null;
        var handed = row.HandsOn is { Keeps: false } handing ? new EnvironmentRead(handing) : null;

        while (at < words.Count)
        {
            Work.Step();

            var word = words[at];

            if (word == "--" && start.DoubleDash)
            {
                at++;
                break;
            }

            // The rest handed its shell as it is (wsl's '--'): a command line no row reads.
            if (word == "--" && start.Shell)
            {
                return CommandStart.Code(word);
            }

            // An option after which its command begins, run as written (wsl's -e).
            if (start.Exec.Contains(word, StringComparer.Ordinal))
            {
                return Begun(row, words, at + 1 < words.Count ? CommandStart.At(at + 1) : CommandStart.Unread, moved, handed);
            }

            // A lone '-' among them: an operand some wrappers read as an option of their own, read where their row names it one
            // (env's), not told where it does not.
            if (!word.StartsWith('-'))
            {
                break;
            }

            if (Hands(row, row.CodeOptions, word, Next(words, at)))
            {
                return CommandStart.Code(word);
            }

            if (OptionWords(start, words, at) is not { } taken)
            {
                return CommandStart.Unread;
            }

            moved?.Read(word, at, taken.Named);
            handed?.Read(taken.Named);
            at += taken.Words;
        }

        // Its variables, each read as the table of variables that choose what runs reads it: one that hands its command code
        // hands it code.
        while (start.Pairs && at < words.Count && words[at].IndexOf('=', StringComparison.Ordinal) is var equals and > 0)
        {
            Work.Step();

            if (ProgramVariables.Assigned(words[at][..equals], words[at][(equals + 1)..], byName))
            {
                return CommandStart.Code(words[at]);
            }

            handed?.Assign(words[at], equals);
            at++;
        }

        at += start.Operands;

        // Words after its options that no option of it runs as written: a command line its shell reads (wsl's).
        if (start.Shell && at < words.Count)
        {
            return CommandStart.Code(words[at]);
        }

        return Begun(row, words, at < words.Count ? CommandStart.At(at) : CommandStart.None, moved, handed);
    }

    /// <summary>
    /// Where a wrapper's command begins as its row read it, <paramref name="start"/>, in the directory its own words move it
    /// to (<paramref name="moved"/>), with the environment they hand it (<paramref name="handed"/>), but where that word is
    /// an option - no program is named so, and a wrapper that reorders its words took it as its own after its operands -
    /// code where it is one of the wrapper's that hands it code or a command (flock's <c>file -c command</c>), and unread
    /// otherwise.
    /// </summary>
    /// <param name="row">The wrapper's row.</param>
    /// <param name="words">The wrapper's name and its words.</param>
    /// <param name="start">Where its row read its command to begin.</param>
    /// <param name="moved">What its own words said of the directory it runs its command in, where its row moves it.</param>
    /// <param name="handed">What its own words said of the environment it hands its command, where its row reads them so (<see cref="ProgramRow.HandsOn"/>).</param>
    private static CommandStart Begun(ProgramRow row, IReadOnlyList<string> words, CommandStart start, MovesRead? moved = null, EnvironmentRead? handed = null)
        => start.Index is not { } index ? start
            : !words[index].StartsWith('-') ? start.Moving(Moving(moved, index), handed?.Handed)
            : Hands(row, row.CodeOptions, words[index], Next(words, index)) ? CommandStart.Code(words[index])
            : CommandStart.Unread;

    /// <summary>
    /// The directory a wrapper's own words, read by <paramref name="moved"/>, move its command beginning at
    /// <paramref name="index"/> to (<see cref="CommandStart.Moved"/>): none where its row moves none or its words moved it
    /// nowhere (<see cref="DirectoryMoved.Moves"/>) - its command run in its own directory, as <c>env -i A=1 make</c> runs it.
    /// </summary>
    /// <param name="moved">What its own words said of the directory, where its row moves it.</param>
    /// <param name="index">Where its command begins.</param>
    private static DirectoryMoved? Moving(MovesRead? moved, int index)
        => moved?.Moved(index) is { Moves: true } read ? read : null;

    /// <summary>
    /// The environment a wrapper's own words hand its command, read as its row says they change it
    /// (<see cref="ProgramRow.HandsOn"/>: env's), word by word as the reader of where its command begins walks them
    /// (<see cref="Begins"/>) - each option that clears it, unsets a variable or names the PATH its command's program is looked
    /// up on, then each word that assigns one - each word read once.
    /// </summary>
    /// <param name="handing">How its words change it.</param>
    private sealed class EnvironmentRead(EnvironmentHanding handing)
    {
        private readonly List<string> _unset = [];
        private readonly List<KeyValuePair<string, string>> _set = [];
        private bool _cleared;
        private string? _searched;

        /// <summary>The environment its words read so far hand its command.</summary>
        public HandedEnvironment Handed => new(_cleared, _unset, _set) { Searched = _searched };

        /// <summary>
        /// Reads the options a word of the wrapper's names (<see cref="OptionWords"/>): one that clears it, one that unsets the
        /// variable its value names, one whose value is the PATH its command's program is looked up on, the last winning.
        /// </summary>
        /// <param name="named">Each option the word names, with its value.</param>
        public void Read(IReadOnlyList<OptionRead> named)
        {
            foreach (var option in named)
            {
                if (handing.Clearing.Contains(option.Option, StringComparer.Ordinal))
                {
                    _cleared = true;
                }
                else if (option.Value is { } name && handing.Unsetting.Contains(option.Option, StringComparer.Ordinal))
                {
                    _unset.Add(name);
                }
                else if (option.Value is { } path && handing.Searching.Contains(option.Option, StringComparer.Ordinal))
                {
                    _searched = path;
                }
            }
        }

        /// <summary>Reads <paramref name="word"/>, a word of the wrapper's that assigns a variable before its command, its <c>=</c> at <paramref name="equals"/>.</summary>
        /// <param name="word">The word.</param>
        /// <param name="equals">Where its first <c>=</c> stands, past its name.</param>
        public void Assign(string word, int equals)
        {
            if (handing.Assigning)
            {
                _set.Add(new(word[..equals], word[(equals + 1)..]));
            }
        }
    }

    /// <summary>
    /// The command a program that runs one after a marker word of its own runs (<see cref="WrappedStart.Markers"/>, find's
    /// <c>-exec</c>, fd's <c>-x</c>): the word after its one marker, none where it holds no marker, and unread where it holds
    /// more than one or one with nothing after it, or a word that holds a marker with more - glued to its command's first
    /// word after an <c>=</c> or in a cluster, or a long one's start (<see cref="Hands"/>) - where its command begins
    /// cannot be told.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    /// <param name="markers">The words after which its command begins.</param>
    private static CommandStart AfterMarker(ProgramRow row, IReadOnlyList<string> words, IReadOnlyList<string> markers)
    {
        var found = CommandStart.None;

        for (var at = 1; at < words.Count; at++)
        {
            Work.Step();

            if (!markers.Contains(words[at], StringComparer.Ordinal))
            {
                if (Hands(row, markers, words[at], null))
                {
                    return CommandStart.Unread;
                }

                continue;
            }

            if (found.Index is not null || at + 1 >= words.Count)
            {
                return CommandStart.Unread;
            }

            found = CommandStart.At(at + 1);
        }

        return found;
    }

    /// <summary>
    /// Where the one operand of a wrapper's command of its own that runs the program it names stands among
    /// <paramref name="words"/> (<see cref="WrappedStart.Instead"/>: corepack's <c>use</c>), as corepack 0.37.0's parser reads
    /// the words after that command - clipanion 3.2.1's state machine for a command of one positional and no option of its
    /// own (its sources/core.ts): a <c>--</c> ends its options once - or one before the command did already
    /// (<see cref="WrappedStart.Separated"/>) - every word after it an operand; before it, a word that starts with a dash - a
    /// lone <c>-</c> apart - is its help or an option it does not take, and an operand after the first is one too many,
    /// either way a usage it prints, running nothing. None where it runs nothing so, or no operand stands. Each word looked
    /// at once.
    /// </summary>
    /// <param name="words">The wrapper's name, its words before its command, its command and the words after it.</param>
    /// <param name="from">Where the first word after its command stands.</param>
    /// <param name="ended">Whether a <c>--</c> before its command ended its options already.</param>
    private static int? InsteadOperand(IReadOnlyList<string> words, int from, bool ended)
    {
        int? operand = null;

        for (var at = from; at < words.Count; at++)
        {
            Work.Step();

            var word = words[at];

            if (!ended && word == "--")
            {
                ended = true;
                continue;
            }

            if ((!ended && word.Length > 1 && word[0] == '-') || operand is not null)
            {
                return null;
            }

            operand = at;
        }

        return operand;
    }

    /// <summary>The word after the one at <paramref name="at"/> among <paramref name="words"/>, where an option's value may stand; none past the last.</summary>
    private static string? Next(IReadOnlyList<string> words, int at) => at + 1 < words.Count ? words[at + 1] : null;

    /// <summary>
    /// What the option the word at <paramref name="at"/> among a wrapper's <paramref name="words"/> starts is, by its row's
    /// reading of its options before its command (<see cref="WrappedStart"/>): how many words it takes, itself and its
    /// value - a long option whole or with its value after an <c>=</c>, a lone <c>-</c> as one, a cluster of short ones with
    /// a value glued to the last or in the next word - and each option it names, with its value and the index of the word holding it: none
    /// where it takes none, or where its value would be the next word and no word follows, so its words end there and it
    /// runs no command; null where it names one the row does not. The one reading of the options of a wrapper whose row
    /// reads its command's start by them, for where its command begins as for where it moves it
    /// (<see cref="ProgramRow.Moves"/>); the options of one whose command follows a marker of its own (find's, fd's) are
    /// read by its row's spelling (<see cref="Named"/>).
    /// </summary>
    /// <param name="start">The row's reading.</param>
    /// <param name="words">The wrapper's name and its words.</param>
    /// <param name="at">The index of the word, which starts with a <c>-</c>.</param>
    private static WrappedOption? OptionWords(WrappedStart start, IReadOnlyList<string> words, int at)
    {
        var word = words[at];
        var next = Next(words, at);

        if (word == "-" || word.StartsWith("--", StringComparison.Ordinal))
        {
            var equals = word.IndexOf('=', StringComparison.Ordinal);
            var option = equals < 0 ? word : word[..equals];

            return equals >= 0
                ? start.LongValued.Contains(option, StringComparer.Ordinal) || start.LongGlued.Contains(option, StringComparer.Ordinal) ? new(1, [new(option, word[(equals + 1)..], at)]) : null
                : start.LongValued.Contains(option, StringComparer.Ordinal) ? new(2, [new(option, next, at + 1)])
                : start.LongFlags.Contains(option, StringComparer.Ordinal) ? new(1, [new(option, null, at)])
                : null;
        }

        var named = new List<OptionRead>();

        for (var letter = 1; letter < word.Length; letter++)
        {
            var option = $"-{word[letter]}";

            if (start.ShortValued.Contains(word[letter], StringComparison.Ordinal))
            {
                named.Add(letter + 1 < word.Length ? new(option, word[(letter + 1)..], at) : new(option, next, at + 1));
                return new(letter + 1 < word.Length ? 1 : 2, named);
            }

            if (!start.ShortFlags.Contains(word[letter], StringComparison.Ordinal))
            {
                return null;
            }

            named.Add(new(option, null, at));
        }

        return new(1, named);
    }

    /// <summary>
    /// What a wrapper's own option is, by its row (<see cref="OptionWords"/>): how many words it takes, itself and its value,
    /// and each option it names.
    /// </summary>
    /// <param name="Words">How many words it takes: 1, or 2 where its value is the next word.</param>
    /// <param name="Named">Each option it names, in order: one, or each of a cluster's letters.</param>
    private sealed record WrappedOption(int Words, IReadOnlyList<OptionRead> Named);

    /// <summary>An option a word of a program names, as a reader of its words read it (<see cref="MovesRead.Read"/>).</summary>
    /// <param name="Option">The option, as its row spells it (<c>-C</c>, <c>--chdir</c>, firejail's <c>--private-cwd=</c>).</param>
    /// <param name="Value">Its value; none where it takes none, or its value would be the next word and none follows.</param>
    /// <param name="At">The index among the program's words of the word holding its value: its own where glued or it takes none.</param>
    private readonly record struct OptionRead(string Option, string? Value, int At);

    /// <summary>
    /// The options of a program's row that move its command (<see cref="ProgramRow.Moves"/>) the word at
    /// <paramref name="at"/> among its <paramref name="words"/> names, by its row's spelling of them (<see cref="Named"/>),
    /// each with its value - glued, or the next word - and the index of the word holding it: of every list of them its
    /// moves hold (<see cref="DirectoryMoves.Lists"/>), so no list is read by <see cref="MovesRead.Read"/> alone.
    /// </summary>
    private static IEnumerable<OptionRead> OptionsNamed(ProgramRow row, DirectoryMoves moves, IReadOnlyList<string> words, int at)
    {
        var next = Next(words, at);

        return moves.Lists
            .Where(list => list.Count > 0)
            .SelectMany(list => Named(row, list, words[at], next))
            .Select(named => new OptionRead(named.Option, named.Next ? next : named.Value, named.Next ? at + 1 : at));
    }

    /// <summary>
    /// The directory the program <paramref name="words"/> - its name and its words - runs its command in, or reads its words
    /// from, where its row moves it (<see cref="ProgramRow.Moves"/>), from where it starts: for a wrapper whose row reads
    /// where its command begins (<paramref name="begins"/>, <see cref="Begins"/>), as its own words
    /// before it name it, its command's words read there alone; for any other, as any word of it naming one of the options that move it names it - by its row's
    /// spelling of them (<see cref="Named"/>), up to its subcommand (<see cref="ProgramRow.Commands"/>), where it ends its
    /// own options at its command (<see cref="Commanded"/>: pnpm's at the script it runs) and a word after which its options
    /// end (<see cref="OptionsEnd"/>) - each such word read so, a word of a command it hands on among them where the row
    /// cannot tell where its own end, so its words are read where it starts too, the cautious side - but for a program that
    /// moves itself there before it reads any other word (<see cref="DirectoryMoves.Itself"/>: pnpm's, git's, make's), whose words after its
    /// name are read there alone (<see cref="DirectoryMoved.Command"/> 1) - and two of its values
    /// naming different directories untold where its program picks one otherwise than by their order
    /// (<see cref="DirectoryMoves.Agreeing"/>); untold where its docs say it runs its
    /// command where none of its words names (<see cref="DirectoryMoves.Untold"/>); and with the home an option of it gives
    /// its command, read alike, the last naming it (<see cref="DirectoryMoves.Homes"/>, <see cref="DirectoryMoved.Home"/>);
    /// read by each version of it
    /// the harness may meet where another reads its words otherwise, a move either reads a move, two apart untold
    /// (<see cref="ProgramRow.AlsoReadBy"/>, <see cref="Agreed"/>: pnpm 12 beside pnpm 11); and, where a word that may stand
    /// as its command names one it runs in each package of a workspace it finds above where it reads its words, none of its
    /// words asking it to (<see cref="DirectoryMoves.Workspace"/>: pnpm's install), that workspace sought
    /// (<see cref="DirectoryMoved.Workspace"/>) - but where a word of it makes it run elsewhere already (pnpm's <c>-r</c>,
    /// <c>--filter</c>, <c>-w</c>, <c>-g</c>, each its own rule) or sets one that runs it outside any workspace
    /// (<see cref="WorkspaceRecursion.Ignoring"/>), which only the tree tells (<see cref="Execution.CommandPlace.Sought"/>).
    /// None where its row moves none, or no word of it does. Each word looked at a fixed number of times, by a fixed count of
    /// options: linear in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    /// <param name="begins">
    /// Where its command begins, where it is a wrapper whose row reads that (<see cref="Begins"/>); unread for any other.
    /// </param>
    internal static DirectoryMoved DirectoryOf(ProgramRow row, IReadOnlyList<string> words, out CommandStart begins)
    {
        var moved = DirectoryRead(row, words, out begins);

        return row.AlsoReadBy is { } other ? Agreed(moved, DirectoryRead(other.Of(row), words, out _)) : moved;
    }

    /// <summary>
    /// The directory two versions of a program read its words to move its command to, as one (<see cref="ProgramRow.AlsoReadBy"/>):
    /// where one moves it nowhere, the other's move - its words read there and where it starts, so a version that moves it
    /// nowhere is read too; where both move it, the program's own, untold where either cannot tell, or where they move it
    /// to different places (<see cref="DirectoryMoved.SamePlace"/>: its values, the home it gives its command, the
    /// account's home); and none where neither moves it (<see cref="DirectoryMoved.Moves"/>). The words that move it, either
    /// version's; the workspace either seeks, sought (<see cref="DirectoryMoved.Workspace"/>) - where it runs in each
    /// package of it wherever it reads its words as one version reads them, so (<see cref="WorkspaceSought.AtItsRoot"/>).
    /// </summary>
    /// <param name="first">The program's own reading.</param>
    /// <param name="other">The other version's.</param>
    private static DirectoryMoved Agreed(DirectoryMoved first, DirectoryMoved other)
    {
        if (!other.Moves)
        {
            return first;
        }

        if (!first.Moves)
        {
            return other with { Alone = first.Alone };
        }

        var untold = first.Untold ?? other.Untold
            ?? (first.SamePlace(other) ? null : $"in {first.Place} as one of its versions reads its words and in {other.Place} as another does");
        var workspace = first.Workspace is not { } own ? other.Workspace
            : other.Workspace is not { } theirs ? own
            : own with { AtItsRoot = own.AtItsRoot && theirs.AtItsRoot };

        return first with { Untold = untold, Moving = [.. first.Moving.Union(other.Moving)], Workspace = workspace };
    }

    /// <summary>
    /// The words a program reads of those it is handed, where it takes some out before it reads any
    /// (<see cref="DirectoryMoves.TakenOut"/>, <see cref="DirectoryMoves.Cut"/>: gem's <c>--debug</c>, and all from its
    /// <c>--</c> on), and where each stands among all of them: the one
    /// reading of it, through which whoever reads where its command stands, or which word follows an option, reads the words
    /// as the program does, and says each by the place it was handed in.
    /// </summary>
    /// <param name="Row">The program's row, taking none out of these.</param>
    /// <param name="Words">The program's name and the words it reads.</param>
    /// <param name="At">Where each of those stands among all the words, in turn.</param>
    private sealed record WordsLeft(ProgramRow Row, IReadOnlyList<string> Words, IReadOnlyList<int> At)
    {
        /// <summary>The words the program <paramref name="row"/> holds reads of <paramref name="words"/>; null where it takes none of them out. Linear in the words.</summary>
        /// <param name="row">The program's row.</param>
        /// <param name="words">The program's name and its words.</param>
        public static WordsLeft? Of(ProgramRow row, IReadOnlyList<string> words)
        {
            if (row.Moves is not { } moves || (moves.TakenOut.Count == 0 && moves.Cut is null))
            {
                return null;
            }

            int[] left =
            [
                .. Work.Each(words).Index()
                    .TakeWhile(word => word.Index == 0 || word.Item != moves.Cut)
                    .Where(word => word.Index == 0 || !moves.TakenOut.Contains(word.Item, StringComparer.Ordinal))
                    .Select(word => word.Index),
            ];

            return left.Length == words.Count ? null : new WordsLeft(row with { Moves = moves with { TakenOut = [], Cut = null } }, [.. left.Select(at => words[at])], left);
        }
    }

    /// <summary>The directory one version of a program reads its words to move its command to (<see cref="DirectoryOf"/>).</summary>
    private static DirectoryMoved DirectoryRead(ProgramRow row, IReadOnlyList<string> words, out CommandStart begins)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);

        begins = row is { Role: ProgramRole.Wrapper, Start: not null } ? Begins(row, words, byName: false) : CommandStart.Unread;

        if (row.Moves is not { } moves)
        {
            return DirectoryMoved.None;
        }

        if (begins.Index is not null)
        {
            return begins.Moved ?? DirectoryMoved.None;
        }

        // Read without the words its program takes out before it reads any, each word it names said by where it stands among all.
        if (WordsLeft.Of(row, words) is { } left)
        {
            return DirectoryRead(left.Row, left.Words, out _).Among(left.At);
        }

        var read = new MovesRead(row, moves);
        var (reading, standing, own, commanding, _) = Commanded(row, words);

        // Each word that may stand as its command, one it runs in each package of a workspace among them (pnpm's install).
        foreach (var stands in commanding)
        {
            read.Command(words[stands], stands);
        }

        // Past the words it hands on to what its command runs (yarn's after its run's script's name), none is its own; nor
        // past its subcommand, whose options are its own, but one whose own options move it too (gem's rebuild -C).
        var end = Math.Min(
            Math.Min(own, row.Commands?.At(words) is { } command and >= 0 && !moves.PastCommands.Contains(words[command], StringComparer.Ordinal) ? command : words.Count),
            row.Proxied?.OwnUntil(words) ?? words.Count);

        // A first word read as a cluster of its short options (tar's 'xCf out x.tar'): each letter that takes a value takes
        // the next word after it in turn.
        if (row.Bundled && words.Count > 1 && !words[1].StartsWith('-'))
        {
            var taken = 2;
            var letters = new List<OptionRead>();

            foreach (var letter in words[1])
            {
                var valued = row.ValuedLetters.Contains(letter, StringComparison.Ordinal);

                letters.Add(new OptionRead($"-{letter}", valued && taken < end ? words[taken] : null, valued ? taken : 1));
                taken += valued ? 1 : 0;
            }

            read.Read(words[1], 1, letters);
        }

        var ends = new OptionsEnd(row, -1);
        var reach = standing.Count == 0 ? end : Math.Max(end, standing.Keys.Max() + 1);
        var ended = false;

        // Where each option that moves it begins with a dash, no word without one says anything here, nor ends its options:
        // on from one that does to the next, so the words a command hands on cost nothing where none does (WordsAfter).
        var dashed = standing.Count == 0 && moves.Lists.All(list => list.All(option => option[0] == '-'));

        for (var at = dashed ? words.Dashed(1) : 1; at < reach && !(dashed && ended); at = dashed ? words.Dashed(at + 1) : at + 1)
        {
            Work.Step();

            // A word standing as its command that its program reads as one of its options (pnpm's m, its -r), past where its
            // own options end too (pnpm 11's after its separator).
            if (standing.TryGetValue(at, out var alias))
            {
                read.Read(words[at], at, [new OptionRead(alias, null, at)]);
                continue;
            }

            ended = ended || at >= end || ends.At(words, at);

            if (!ended)
            {
                read.Read(words[at], at, OptionsNamed(reading, moves, words, at));
            }
        }

        // A program that moves itself there first reads every word after its name there alone (DirectoryMoves.Itself); the
        // subcommand whose own options move it too, where one stands (DirectoryMoves.PastCommands).
        return read.Moved(moves.Itself ? 1 : null, moves.PastCommands.Count > 0 ? row.Commands?.At(words) : null);
    }

    /// <summary>
    /// <paramref name="row"/> as its program reads <paramref name="words"/> - its name and its words - where it names its
    /// command by the first word no option takes (<see cref="ProgramRow.Verbs"/>: pnpm 11's parse-cli-args, pnpm 12's
    /// parse_boundary.rs): the row with the shorthands and long names of each command a word that may stand there names
    /// over its own; each such word read as one of its options (<see cref="ProgramVerbs.Aliases"/>: pnpm's <c>m</c>, its
    /// <c>-r</c>) with that option; and where its own options end, its words from there on its command's
    /// (<see cref="ProgramVerb.Ends"/>) - the latest any reading of where its command stands ends them. A name of it that
    /// runs one of its commands (<see cref="ProgramRow.NamedCommands"/>: pnpm's <c>pnpx</c>, its <c>dlx</c>) has that
    /// command stand at the name, its words read as that command reads them (<see cref="ProgramVerb.Ends"/>) - none of them
    /// standing there where its options end at the name of what it runs (pnpx's dlx), the word after that name where it
    /// resumes - by the one reading of where a standing command ends them (its <c>Stands</c>). A word of its
    /// <see cref="ProgramVerbs.Prefixes"/> standing there is passed over (pnpm's <c>pm</c>), and the name of what a command
    /// that resumes runs has the word after it stand there (<see cref="VerbEnds.Resumes"/>: pnpm's <c>with</c>, whatever
    /// its version) - that name too where the command, or a word between them, may be an option's value, its options then
    /// read to the last word but where it is a command that ends them at itself. A word that is no
    /// option may stand there where every word before it that is no option may be an option's value - one after a word
    /// naming an option of the row's moves or code options that takes the next word, or one the row does not know with no
    /// <c>=</c> (<see cref="ValueTaken"/>) - so a value of an option the row does not know never hides the command, the
    /// cautious side; and a command the row does not hold - one of the program's own, or a script it runs as its fallback,
    /// which the row cannot tell apart - reads its options to the last word, the cautious side. Its separator, a word of
    /// dashes alone (<c>^-{2,}$</c>, OPTION_SEPARATOR_RE), ends its options, and no word after it stands there but where its
    /// program reads the first word after one as its command (<see cref="ProgramVerbs.PastSeparator"/>: pnpm 11's
    /// remain[0]). With it, the index of each word that may stand as its command, in turn - a word an option may take as its
    /// value among them, the cautious side - so a reader of which command it runs reads every one it may run
    /// (<see cref="MovesRead.Command"/>); and the one that surely stands there - the last such, past every name a command
    /// that resumes runs - where no word an option may take, nor one read either way, stands before it, none where any
    /// does (<see cref="CommandOf"/>). The row itself, none standing, no word its command and its options read to its
    /// last word, for any other program. Each word looked at twice at most, by a fixed count of commands and options:
    /// linear in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    internal static (ProgramRow Reading, IReadOnlyDictionary<int, string> Standing, int End, IReadOnlyList<int> Commanding, int? Sure) Commanded(ProgramRow row, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);

        var standing = new Dictionary<int, string>();
        var commanding = new List<int>();

        if (row.Verbs is not { } verbs)
        {
            return (row, standing, words.Count, commanding, null);
        }

        IReadOnlyList<string> known = [.. row.CodeOptions, .. row.Moves?.Lists.SelectMany(list => list) ?? []];
        var reading = row;
        var value = ValueTaking.None;
        var found = false;
        ProgramVerb? awaiting = null;
        var resumable = false;
        int? sure = null;
        var unsure = false;
        var end = 0;
        var at = 1;

        // A name of it that runs one of its commands (pnpm's pnpx, its dlx): that command stands at the name, its words read
        // as that command reads them (Stands).
        if (words.Count > 0 && NamedCommand(row, words[0]) is { } called && verbs.Named(called) is { } named)
        {
            found = true;
            Stands(named, 0);
        }

        for (; at < words.Count && !Separates(words[at]); at++)
        {
            Work.Step();

            var word = words[at];

            if (word.Length > 1 && word[0] == '-')
            {
                value = ValueTaken(reading, known, word, Next(words, at));
                continue;
            }

            var maybe = value == ValueTaking.Maybe;
            var taken = value == ValueTaking.Sure;

            value = ValueTaking.None;

            if (taken)
            {
                continue;
            }

            // The name of what a command runs, where its options end - or, for one that resumes, the word after it its command.
            // Where the command itself may have been an option's value, or a word between them that an option may have taken
            // may have been that name, this one may stand as its command too: read so, its options read where that command's
            // end - to the last word but at one that ends them at itself, the cautious side.
            if (awaiting is { } naming && !maybe)
            {
                awaiting = null;

                if (naming.Ends == VerbEnds.Resumes)
                {
                    if (resumable || !found)
                    {
                        commanding.Add(at);
                        end = Math.Max(end, verbs.Named(word)?.Ends == VerbEnds.AtCommand ? at : words.Count);
                        unsure = true;
                    }

                    resumable = false;
                    found = false;
                    sure = null;
                    continue;
                }

                end = Math.Max(end, at);
            }

            if (found)
            {
                if (awaiting is null)
                {
                    break;
                }

                resumable |= maybe && awaiting.Ends == VerbEnds.Resumes;
                continue;
            }

            if (verbs.Prefixes.Contains(word, StringComparer.Ordinal))
            {
                continue;
            }

            if (verbs.Aliases.TryGetValue(word, out var option))
            {
                standing[at] = option;
                continue;
            }

            commanding.Add(at);
            sure = at;
            unsure |= maybe;
            Stands(verbs.Named(word), at);

            // No option may take it: its command.
            found = !maybe;

            if (found && awaiting is null)
            {
                break;
            }
        }

        // A reading in which no word stands as its command, or its command's name stands nowhere, reads its options to the last.
        if (!found || awaiting is not null)
        {
            end = words.Count;
        }

        // No word without a dash is one.
        var separator = words.Dashed(at);

        while (separator < words.Count && !Separates(words[separator]))
        {
            separator = words.Dashed(separator + 1);
        }

        if (separator < words.Count && !found && verbs.PastSeparator && separator + 1 < words.Count)
        {
            if (verbs.Aliases.TryGetValue(words[separator + 1], out var after))
            {
                standing[separator + 1] = after;
            }
            else
            {
                commanding.Add(separator + 1);
                sure = separator + 1;
            }
        }

        return (reading, standing, Math.Min(end, separator), commanding, unsure ? null : sure);

        // The one reading of where a command standing at 'stands' - one the row holds, or none it does - ends the program's
        // options, for a word standing there and a name that runs it alike: its own options read over the program's; at
        // itself for one that ends them there; the name of what it runs awaited for one that ends them there or resumes;
        // and the last word for every other, one the row does not hold or an end this reading does not name - the
        // cautious side.
        void Stands(ProgramVerb? verb, int stands)
        {
            if (verb is { Shorthands.Count: > 0 } or { LongNames.Count: > 0 })
            {
                reading = verb.Of(reading);
            }

            switch (verb?.Ends)
            {
                case VerbEnds.AtCommand:
                    end = Math.Max(end, stands);
                    break;
                case VerbEnds.AtName or VerbEnds.Resumes:
                    awaiting = verb;
                    break;
                default:
                    end = words.Count;
                    break;
            }
        }
    }

    /// <summary>
    /// The index among <paramref name="words"/> - a program's name and its words - of the word that surely stands as its
    /// command, where its row names its command by the first word no option takes (<see cref="ProgramRow.Verbs"/>): past
    /// its prefixes (pnpm's <c>pm</c>) and past the name of what a command that resumes runs (pnpm's <c>with</c>'s
    /// version, whose words the pnpm it starts reads as its own), as every reading of its words (<see cref="ProgramRow.AlsoReadBy"/>)
    /// reads it (<see cref="Commanded"/>). None where it names no command so, where none stands - its name runs one whose
    /// options end at the name of what it runs (pnpm's <c>pnpx</c>, its <c>dlx</c>) - where a word an option may take or a word read as one of its options (pnpm's
    /// <c>m</c>) stands before it, or where its readings name different words. Linear in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    internal static int? CommandOf(ProgramRow row, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(row);

        var own = Sure(row);

        return row.AlsoReadBy is not { } other || Sure(other.Of(row)) == own ? own : null;

        int? Sure(ProgramRow reading) => Commanded(reading, words) is (_, { Count: 0 }, _, _, { } at) ? at : null;
    }

    /// <summary>
    /// The command the name <paramref name="word"/> gives the program <paramref name="row"/> holds runs
    /// (<see cref="ProgramRow.NamedCommands"/>: pnpm's pnpx, its dlx), the word read as a package's spec is
    /// (<see cref="SpecName"/>) and each such name with its version after it or none (<see cref="IsVersionOf"/>); none where
    /// it names the program itself.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="word">The word that names the program.</param>
    private static string? NamedCommand(ProgramRow row, string word)
    {
        if (row.NamedCommands.Count == 0)
        {
            return null;
        }

        var name = SpecName(word);

        return row.NamedCommands.FirstOrDefault(each => IsVersionOf(name, each.Key)).Value;
    }

    /// <summary>Whether <paramref name="word"/> is a separator of a program that names its command (<see cref="Commanded"/>): dashes alone, two or more (<c>^-{2,}$</c>).</summary>
    private static bool Separates(string word) => word.Length > 1 && word.All(character => character == '-');

    /// <summary>Whether a word naming an option takes the word after it as that option's value (<see cref="ValueTaken"/>).</summary>
    private enum ValueTaking
    {
        /// <summary>It takes none.</summary>
        None,

        /// <summary>It may: the row reads it so or not, or does not know it.</summary>
        Maybe,

        /// <summary>It does, in every reading of it.</summary>
        Sure,
    }

    /// <summary>
    /// Whether <paramref name="word"/> - with <paramref name="next"/>, the word after it - takes the next word as a value, as
    /// the row <paramref name="reading"/> reads the options of <paramref name="known"/>, whose arity it holds (its moves'
    /// lists and code options, its flags among them, <see cref="ProgramRow.Flags"/>): where every option it may name does,
    /// it does; where some do, it may; where it names one and none does, it does not; and where it names none of them, it
    /// may unless it gives its value after an <c>=</c>. A fixed count of options: constant in the words.
    /// </summary>
    private static ValueTaking ValueTaken(ProgramRow reading, IReadOnlyList<string> known, string word, string? next)
    {
        var named = Named(reading, known, word, next).ToList();

        return named.Count == 0 ? (word.Contains('=', StringComparison.Ordinal) ? ValueTaking.None : ValueTaking.Maybe)
            : named.TrueForAll(option => option.Next) ? ValueTaking.Sure
            : named.Exists(option => option.Next) ? ValueTaking.Maybe
            : ValueTaking.None;
    }

    /// <summary>
    /// What the words of a program its row moves (<see cref="ProgramRow.Moves"/>) say of the directory it runs its command
    /// in, read one at a time (<see cref="DirectoryOf"/>).
    /// </summary>
    /// <param name="row">The program's row, whose reader read each word's options.</param>
    /// <param name="moves">How its row moves it.</param>
    private sealed class MovesRead(ProgramRow row, DirectoryMoves moves)
    {
        private ProgramRow? _whole;
        private readonly List<string> _values = [];
        private readonly List<int> _words = [];
        private readonly List<int> _moving = [];
        private readonly IReadOnlyDictionary<string, string> _asSettings = moves.AsSettings();
        private (string Value, int At)? _yielded;
        private (string Value, int At)? _file;
        private string? _otherFile;
        private string? _first;
        private string? _apart;
        private string? _by;
        private bool _kept;
        private bool _accountHome;
        private (string Value, int At)? _home;
        private bool _ignoring;
        private int _resumed = -1;
        private string? _recursing;
        private bool _anywhere;
        private readonly List<string> _named = [];
        private readonly List<int> _selecting = [];
        private bool? _all;
        private bool? _withRoot;
        private string? _unsure;
        private bool _other;

        /// <summary>
        /// Reads <paramref name="word"/>, a word that may stand as its command (<see cref="Commanded"/>), at
        /// <paramref name="at"/>: one it runs in each package of a workspace it finds above where it reads its words
        /// (<see cref="WorkspaceRecursion.Commands"/>) makes it seek that workspace - the first such word named - wherever it
        /// reads them where one is not of those it runs so only in the workspace's own directory
        /// (<see cref="WorkspaceRecursion.AtItsRoot"/>); and one that resumes, its command run by another of the program it
        /// starts (<see cref="VerbEnds.Resumes"/>: pnpm's <c>with</c>), leaves each word before it that runs it outside any
        /// workspace uncredited, for the program it starts is never handed it.
        /// </summary>
        /// <param name="word">The word.</param>
        /// <param name="at">Where it stands among the program's words.</param>
        public void Command(string word, int at)
        {
            if (row.Verbs?.Named(word)?.Ends == VerbEnds.Resumes)
            {
                _resumed = Math.Max(_resumed, at);
            }

            if (moves.Workspace is { } workspace && workspace.Commands.Contains(word, StringComparer.Ordinal))
            {
                _recursing ??= word;
                _anywhere |= !workspace.AtItsRoot.Contains(word, StringComparer.Ordinal);
            }
        }

        /// <summary>
        /// Whether <paramref name="word"/> names <paramref name="option"/> by its whole name: as its row's own reader reads
        /// it, taking no start of a name for an option (<see cref="ProgramRow.Abbreviated"/>, <see cref="Named"/>) - the
        /// one reader of a word's options, never a second parse beside it: never by a start of it, which nopt takes for it
        /// only where no other option of its program starts so (abbrev) - pnpm's <c>--ignore-works</c>, which its
        /// <c>--ignore-workspace-root-check</c> starts too - so a word that may name another is no word that keeps it out of
        /// a workspace, the cautious side.
        /// </summary>
        private bool Whole(string word, string option)
            => Named(_whole ??= row with { Abbreviated = false }, [option], word, null).Any(named => named.Option == option);

        /// <summary>
        /// Reads its word <paramref name="word"/> by the options a reader of its words read it to name
        /// (<paramref name="named"/>), each with its value: the one place what each entry of its row's moves says is decided.
        /// Each option of its <see cref="DirectoryMoves.Options"/> given a value names the directory, after the one before
        /// where its values join, else in its place; one of its <see cref="DirectoryMoves.Yielding"/> given a value names it
        /// where none of those does, the last of them - where its words must name one alone, any two of either naming
        /// different ones untold (<see cref="DirectoryMoves.Agreeing"/>); one of its <see cref="DirectoryMoves.Files"/> given a value names a
        /// file in it, or itself, where none of those does, any two naming different ones untold; one of its <see cref="DirectoryMoves.Homes"/> given a value names the
        /// home it gives its command, in the place of one before; one that makes it run its command where none of its words
        /// names (<see cref="DirectoryUntold.By"/>) makes it so - but where the same word gives that option, spelt with an
        /// <c>=</c>, its directory glued, which is that directory (firejail's <c>--private-cwd=dir</c>, beside its
        /// <c>--private-cwd</c>, the home) - as one of its <see cref="DirectoryUntold.Chosen"/> given a value that makes it
        /// so does - each spelt as a setting of its name read as itself (<see cref="DirectoryMoves.AsSettings()"/>); one that keeps it in its own
        /// (<see cref="DirectoryUntold.Kept"/>) keeps it.
        /// </summary>
        /// <param name="word">The word, as given.</param>
        /// <param name="at">Its index among the program's words.</param>
        /// <param name="named">The options it names, as its reader read them.</param>
        public void Read(string word, int at, IEnumerable<OptionRead> named)
        {
            // An option spelt as a setting of its name is that option (pnpm's --config.dir, its --dir).
            var read = named.Select(option => _asSettings.TryGetValue(option.Option, out var plain) ? option with { Option = plain } : option).ToList();
            var glued = new List<string>();
            var settled = false;

            // A word that sets one of its options that run it outside any workspace, by its whole name (pnpm's
            // --ignore-workspace): a flag is named only where the word sets it. Its place read, it does nothing else, so it
            // is a word of the move (DirectoryMoved.Moving) - its command read without it, not as a word it may run on.
            if (moves.Workspace is { } workspace
                && read.Any(option => workspace.Ignoring.Contains(option.Option, StringComparer.Ordinal) && Whole(word, option.Option)))
            {
                _ignoring |= at > _resumed;
                _moving.Add(at);
            }

            foreach (var option in read)
            {
                if (option.Value is { } value && moves.Options.Contains(option.Option, StringComparer.Ordinal))
                {
                    Value(value, option.At, at);
                    glued.Add(option.Option);
                }

                // A name its parser yields to the directory's own: the last of them, read where none of those names one;
                // its words do nothing else, so they are dropped there too.
                if (option.Value is { } yielded && moves.Yielding.Contains(option.Option, StringComparer.Ordinal))
                {
                    _yielded = (yielded, option.At);
                    _moving.Add(at);
                    _moving.Add(option.At);
                    Agree(yielded);
                }

                // A file in the directory, or the directory itself (mvn's -f): its word does something else too, names the
                // project it reads, so it is no word of the move alone (DirectoryMoved.Moving).
                if (option.Value is { } file && moves.Files.Contains(option.Option, StringComparer.Ordinal))
                {
                    _file ??= (file, option.At);
                    _otherFile ??= file == _file.Value.Value ? null : file;
                }

                if (option.Value is { } home && moves.Homes.Contains(option.Option, StringComparer.Ordinal))
                {
                    _home = (home, option.At);
                }

                _accountHome |= moves.InAccountHome.Contains(option.Option, StringComparer.Ordinal);

                // A setting of the unit it runs its command as: WorkingDirectory= names the directory; one that puts other
                // files at a path or another root - or a directory read otherwise than as a path - makes it run where none of
                // its words names.
                if (option.Value is { } assigned && moves.Untold?.Settings.Contains(option.Option, StringComparer.Ordinal) == true)
                {
                    var equals = assigned.IndexOf('=', StringComparison.Ordinal);
                    var setting = equals < 0 ? assigned : assigned[..equals];

                    if (setting == DirectoryMoves.WorkingDirectory && equals >= 0 && assigned[(equals + 1)..] is { Length: > 0 } directory && directory[0] != '-')
                    {
                        Value(directory, option.At, at);
                    }
                    else
                    {
                        settled |= setting == DirectoryMoves.WorkingDirectory || DirectoryMoves.UnitPlaces.Contains(setting, StringComparer.Ordinal);
                    }
                }
            }

            if (moves.Selecting is { } selecting)
            {
                Select(selecting, word, at, read);
            }

            if (moves.Untold is not { } untold)
            {
                return;
            }

            // A word that gives one of its options its directory - glued, or spelt with an '=' - is that directory, not the
            // same option given none, which moves it where none of its words names (nsenter's -w/x and -w, firejail's
            // --private-cwd=dir and --private-cwd). One of those that choose its workspace's packages (Selecting) moves it
            // so too, for what they choose only the tree tells; any other makes it so whatever they choose.
            var by = read.Where(option => untold.By.Contains(option.Option, StringComparer.Ordinal)
                && !glued.Contains(option.Option, StringComparer.Ordinal) && !glued.Contains($"{option.Option}=", StringComparer.Ordinal)).ToList();

            if (settled || by.Count > 0)
            {
                _by ??= word;
                _other |= settled || by.Exists(option => moves.Selecting?.Options.Contains(option.Option, StringComparer.Ordinal) != true);
            }

            // A value of its own that makes it so (npm's --location=global), whatever its option's spelling.
            if (read.Any(option => option.Value is { } chosen && untold.Chosen.Contains(option.Option, StringComparer.Ordinal)
                && untold.Chooses(chosen)))
            {
                _by ??= word;
                _other = true;
            }

            _kept |= read.Any(option => untold.Kept.Contains(option.Option, StringComparer.Ordinal));
        }

        /// <summary>
        /// Reads what its word <paramref name="word"/>, at <paramref name="at"/>, gives the options that choose its workspace's
        /// packages (<see cref="DirectoryMoves.Selecting"/>), by the options its reader read it to name (<paramref name="read"/>):
        /// each value of <see cref="WorkspaceSelection.Named"/> in turn, as npm's nopt gathers a list; each flag set, and so,
        /// where the word names it whole by its long name yet does not set it (<c>--no-workspaces</c>, <c>--workspaces=false</c>),
        /// unset - the last word naming it saying it. A word whose name is a start of one of their names and none whole
        /// (<c>--works</c>), which its reader reads as each it may be and npm's abbreviation as one or none, leaves what they
        /// choose untold.
        /// </summary>
        private void Select(WorkspaceSelection selecting, string word, int at, List<OptionRead> read)
        {
            var gives = false;

            foreach (var option in read)
            {
                if (option.Option == selecting.Named && option.Value is { } value)
                {
                    _named.Add(value);
                    _selecting.Add(option.At);
                    gives = true;
                }
                else if (option.Option == selecting.All || option.Option == selecting.WithRoot)
                {
                    Set(option.Option, true);
                    gives = true;
                }
            }

            if (NoptLongName(row, word) is { Length: > 0 } name)
            {
                var whole = selecting.Options.FirstOrDefault(option => option[2..] == name);

                if (whole is null && selecting.Options.Any(option => option[2..].StartsWith(name, StringComparison.Ordinal)))
                {
                    _unsure ??= word;
                }
                else if (whole is not null && whole != selecting.Named && !read.Exists(option => option.Option == whole))
                {
                    Set(whole, false);
                    gives = true;
                }
            }

            if (gives)
            {
                _selecting.Add(at);
            }

            void Set(string option, bool value)
            {
                if (option == selecting.All)
                {
                    _all = value;
                }
                else
                {
                    _withRoot = value;
                }
            }
        }

        /// <summary>
        /// A word of it, at <paramref name="at"/>, holds <paramref name="value"/>, naming the directory: after the one before
        /// where its values join, else in its place; the word at <paramref name="read"/> gave it, the option's own or the same.
        /// Both moved it, one in place of another's too.
        /// </summary>
        private void Value(string value, int at, int read)
        {
            _moving.Add(read);
            _moving.Add(at);
            Agree(value);

            if (!moves.Joined && moves.PastCommands.Count == 0)
            {
                _values.Clear();
                _words.Clear();
            }

            _values.Add(value);
            _words.Add(at);
        }

        /// <summary>
        /// A value naming the directory, by an option of its <see cref="DirectoryMoves.Options"/> or its
        /// <see cref="DirectoryMoves.Yielding"/>: where its words must name one alone (<see cref="DirectoryMoves.Agreeing"/>),
        /// the first kept, and the first naming another beside it.
        /// </summary>
        private void Agree(string value)
        {
            if (!moves.Agreeing)
            {
                return;
            }

            if (_first is null)
            {
                _first = value;
            }
            else if (!string.Equals(value, _first, StringComparison.Ordinal))
            {
                _apart ??= value;
            }
        }

        /// <summary>
        /// The last value naming the directory before <paramref name="command"/>, then the last past it, each where one is:
        /// the one its command's own options give read from where the one before it names (<see cref="DirectoryMoves.PastCommands"/>).
        /// </summary>
        private (IReadOnlyList<string> Values, IReadOnlyList<int> Words) LastOnEachSide(int command)
        {
            int? before = null;
            int? past = null;

            for (var index = 0; index < _words.Count; index++)
            {
                Work.Step();

                if (_words[index] > command)
                {
                    past = index;
                }
                else
                {
                    before = index;
                }
            }

            int[] kept = [.. new[] { before, past }.OfType<int>()];
            return ([.. kept.Select(index => _values[index])], [.. kept.Select(index => _words[index])]);
        }

        /// <summary>
        /// The directory, its command beginning at <paramref name="command"/> where its row reads that, its subcommand at
        /// <paramref name="subcommand"/> where one whose own options move it too stands.
        /// </summary>
        public DirectoryMoved Moved(int? command, int? subcommand = null)
        {
            // A name its parser yields to the directory's own names it where none of those does, and a file in it where none
            // of either does.
            var last = _values.Count > 0 ? null : _yielded ?? _file;
            var byFile = last is not null && _yielded is null;
            IReadOnlyList<string> named = last is { } one ? [one.Value] : [.. _values];
            IReadOnlyList<int> naming = last is { } its ? [its.At] : [.. _words];

            // Where its command's own options move it too (gem's build -C), the last before the command, then the last past it,
            // read from where that one names.
            if (last is null && !moves.Joined && moves.PastCommands.Count > 0)
            {
                (named, naming) = LastOnEachSide(subcommand is >= 0 and var past ? past : int.MaxValue);
            }

            var untold = (moves.Untold is not { } told ? null
                : _by is { } by ? $"{told.Said}, given '{by}'"
                : told.By.Count == 0 && !(_kept && command is not null) ? told.Said
                : null)
                ?? (_apart is { } apart ? $"in '{_first}' or in '{apart}', both of which its words name" : null)
                ?? (byFile && _otherFile is { } other ? $"in the directory of '{_file?.Value}' or of '{other}', both of which its words name" : null);

            // Where the options that choose its workspace's packages alone make where it runs its command untold, what they
            // choose tells it: their own reason (WorkspacesSelected.Said), never the move's, which says another cause alone.
            var chooses = _selecting.Count > 0 || _unsure is not null;
            var said = chooses && !_other && _apart is null ? untold : null;
            untold = said is null ? untold : null;

            // Where none of its words names a directory: the account's home after a word that runs it there, else the one its
            // docs say it runs its command in, held by its own name's word.
            var accountHome = _accountHome && named.Count == 0;
            IReadOnlyList<string> values = named.Count == 0 && !accountHome && moves.Default is { } given ? [given] : named;
            IReadOnlyList<int> words = named.Count == 0 && !accountHome && moves.Default is not null ? [0] : naming;

            // The workspace it runs its command in each package of, where none of its words already runs it elsewhere or
            // outside any workspace: sought, which only the tree tells (CommandPlace.Sought).
            var workspace = untold is null && !_ignoring && _recursing is { } recursing && moves.Workspace is { } recursion
                ? new WorkspaceSought(recursion, recursing, AtItsRoot: !_anywhere)
                : null;

            // What its words give the options that choose its workspace's packages, and where they run its command by them.
            var selected = !chooses ? null
                : new WorkspacesSelected
                {
                    Named = [.. _named],
                    All = _all,
                    WithRoot = _withRoot,
                    Words = [.. _selecting.Distinct()],
                    Untold = _unsure is { } unsure ? $"'{unsure}' may give any of the options that choose them" : null,
                    Said = said,
                };

            // Moved nowhere: none - but the words its place was read from, where any was (pnpm's --ignore-workspace).
            return untold is null && values.Count == 0 && _home is null && !accountHome && workspace is null
                ? _moving.Count == 0 && selected is null ? DirectoryMoved.None : DirectoryMoved.None with { Moving = [.. _moving.Distinct()], Alone = _ignoring, Selected = selected }
                : new DirectoryMoved(values, words, command, untold)
                {
                    ByFile = byFile,
                    Home = _home,
                    AccountHome = accountHome,
                    Moving = [.. _moving.Distinct()],
                    Workspace = workspace,
                    Alone = _ignoring,
                    Selected = selected,
                };
        }
    }

    /// <summary>The last segment of <paramref name="word"/>, as a program's name is read from it (<see cref="Name"/>): either separator
    /// ends a directory, whichever system this runs on - a Windows path is read on Linux too - and an '@' before it only keeps
    /// cmd from echoing the command - wherever cmd reads one, after an if's condition too - and is no part of the name.
    /// </summary>
    /// <param name="word">The word.</param>
    internal static string LastSegment(string word) => PathPatterns.Slashed(word.TrimStart('@').TrimEnd('/', '\\')).Split('/')[^1];

    /// <summary>
    /// The letters a program's builds put after its version in the name of the program they install, by the program:
    /// CPython's ABI flags (<c>sys.abiflags</c>) - <c>t</c> its free-threaded build (What's New in Python 3.13, Free-threaded
    /// CPython), <c>d</c> its debug build, and <c>m</c> and <c>u</c> of its builds before 3.8 and 3.3 (PEP 3149) - which
    /// installs <c>python3.13t</c> beside <c>python3.13</c>, and whose Windows debug build, built from its sources'
    /// <c>PCbuild</c>, names its program with <c>_d</c> after all of it (<c>python_d.exe</c>).
    /// </summary>
    /// <param name="program">The program, as its own name spells it.</param>
    private static string? AbiLetters(string program)
        => program.Equals("python", StringComparison.OrdinalIgnoreCase) || program.Equals("pythonw", StringComparison.OrdinalIgnoreCase) ? "dmtu" : null;

    /// <summary>A row of programs that take code on their command line.</summary>
    /// <param name="names">The program's names.</param>
    /// <param name="options">The options that hand it code.</param>
    /// <param name="place">Where else it takes code from its words, said; none where only its options hand it code.</param>
    /// <param name="optionsOnly">
    /// Whether only its options hand it code: its first word that is no option names a file it runs - a script, a program, a
    /// module - and no other word of it is code (<see cref="ProgramRow.OptionsOnly"/>).
    /// </param>
    private static ProgramRow Code(IReadOnlyList<string> names, IReadOnlyList<string> options, string? place = null, bool optionsOnly = false)
        => new(ProgramRole.InlineCode, names, options, place, null) { OptionsOnly = optionsOnly };

    /// <summary>
    /// A row of a launcher that runs a program its words name, or the project's code - its build, its tests, a script of it
    /// - by commands of its own (<paramref name="commands"/>, any word of one the program it may run; and
    /// <paramref name="actions"/>, one whose action does: rye's toolchain register), or by an option of its own before its
    /// command (<paramref name="codeOptions"/>: rye's --env-file); and whose other commands run neither, each read against
    /// the launcher's own source: its command the first word its own options leave (<see cref="LauncherCommandAt"/>).
    /// </summary>
    /// <param name="names">The launcher's names.</param>
    /// <param name="commands">Its commands that run a program its words name or the project's code.</param>
    /// <param name="valued">Its options before its command that take a value in the next word, by its docs; none where none does.</param>
    /// <param name="codeOptions">Its options before its command that hand it code or what chooses what runs; none where none does.</param>
    /// <param name="actions">Its commands whose action, the first of their words that is no option, runs one (<see cref="CommandWords.Action"/>); none where none does.</param>
    private static ProgramRow RunsByCommand(
        IReadOnlyList<string> names,
        IReadOnlyList<string> commands,
        IReadOnlyList<string>? valued = null,
        IReadOnlyList<string>? codeOptions = null,
        IReadOnlyList<CodeCommand>? actions = null)
        => Option(names, codeOptions ?? [], string.Empty) with
        {
            Commands = new(
                words => LauncherCommandAt(words, valued ?? []),
                [.. commands.Select(command => new CodeCommand(command, null)), .. actions ?? []]),
        };

    /// <summary>
    /// Where a launcher's command stands among its name and its words (<see cref="RunsByCommand"/>): its first word that is no
    /// option - begins with no <c>-</c>, nor with the <c>+</c> of rustup's toolchain - past the value each of its options
    /// <paramref name="valued"/> names takes in the next word; -1 where none stands. Each word looked at once.
    /// </summary>
    /// <param name="words">The launcher's name and its words.</param>
    /// <param name="valued">Its options before its command that take a value in the next word.</param>
    private static int LauncherCommandAt(IReadOnlyList<string> words, IReadOnlyList<string> valued)
    {
        for (var at = 1; at < words.Count; at++)
        {
            Work.Step();

            if (valued.Contains(words[at], StringComparer.Ordinal))
            {
                at++;
            }
            else if (!words[at].StartsWith('-') && !words[at].StartsWith('+'))
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>A row of programs that run code or a command only where one of their options hands it them.</summary>
    /// <param name="names">The program's names.</param>
    /// <param name="options">The options that hand it code or a command (<see cref="ProgramRow.CodeOptions"/>).</param>
    /// <param name="valued">The letters of its short options that take a value (<see cref="ProgramRow.ValuedLetters"/>).</param>
    private static ProgramRow Option(IReadOnlyList<string> names, IReadOnlyList<string> options, string valued)
        => new(ProgramRole.OptionCode, names, options, null, null) { ValuedLetters = valued };

    /// <summary>
    /// The word of <paramref name="words"/> - a program's name and its words - that hands the program <paramref name="row"/>
    /// holds code or a command: the program's own where any word of it may be code (<see cref="ProgramRow.OptionsOnly"/>
    /// false); for a wrapper whose row reads where its command begins, the word of its own that hands it one
    /// (<see cref="Begins"/>); else the first of its words that is one of its code options
    /// (<see cref="ProgramRow.CodeOptions"/>), as <see cref="Hands"/> reads one - past a first word its program takes as its
    /// own (<see cref="ProgramRow.Leading"/>, the Python launcher's <c>-V:Company/Tag</c>), after its first word where that
    /// is a cluster of its short options holding one (<see cref="ProgramRow.Bundled"/>, tar's <c>xIf</c>), and past its
    /// subcommand by that subcommand's own (<see cref="ProgramRow.Commands"/>: git's <c>rebase -x</c>, any word of its
    /// <c>filter-branch</c>) - or none where no word is. Every word is read so, an option's value among them, the cautious
    /// side - but past a word after which its docs say its options end (<see cref="ProgramRow.EndsOptions"/>: emacs' and
    /// julia's <c>--</c>, gdb's <c>--args</c>), every word after which is an operand, where it stands as an option would and
    /// is no value of the option before it (<see cref="OptionsEnd"/>: <c>gdb -d --args -ex</c> runs <c>-ex</c>). A word that
    /// assigns a variable its program expands and gives every command it runs (<see cref="ProgramRow.Exports"/>, make's) is
    /// read as the table of variables reads that variable's value (<see cref="Exported"/>). Each word looked at once, by a
    /// fixed count of options: linear in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    internal static string? HandsCode(ProgramRow row, IReadOnlyList<string> words) => CodeIn(row, words, byName: false);

    /// <summary>
    /// The word of <paramref name="words"/> that hands the program <paramref name="row"/> holds code or a command, as
    /// <see cref="HandsCode"/> reads it, but a variable its words assign or give its command read by its name alone: any the
    /// table of variables holds hands code, its value unread - as the words a variable's own value gives a program are read
    /// (<see cref="ProgramVariables.Hands(VariableRow, string?)"/>), so that reading goes one level deep, linear in the value.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    internal static string? HandsCodeByName(ProgramRow row, IReadOnlyList<string> words) => CodeIn(row, words, byName: true);

    /// <summary>The word of <paramref name="words"/> that hands the program <paramref name="row"/> holds code or a command (<see cref="HandsCode"/>, <see cref="HandsCodeByName"/>).</summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    /// <param name="byName">Whether a variable its words assign or give its command hands code by its name alone, its value unread.</param>
    private static string? CodeIn(ProgramRow row, IReadOnlyList<string> words, bool byName)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);

        if (WordsLeft.Of(row, words) is { } left)
        {
            return CodeIn(left.Row, left.Words, byName);
        }

        if (row.Role == ProgramRole.InlineCode && !row.OptionsOnly)
        {
            return words.Count > 0 ? words[0] : string.Empty;
        }

        if (row is { Role: ProgramRole.Wrapper, Start: not null })
        {
            return Begins(row, words, byName).Handing;
        }

        var at = 1;

        if (row.Leading is { } leading && at < words.Count && leading(words[at]))
        {
            // A first word its program takes as its own: the Python launcher's version, which it never hands Python.
            at++;
        }

        if (row.Bundled && at < words.Count && !words[at].StartsWith('-'))
        {
            if (Bundles(row, words[at]))
            {
                return words[at];
            }

            at++;
        }

        var command = row.Commands?.At(words) ?? -1;
        var options = row.CodeOptions;
        var ends = new OptionsEnd(row, command);

        for (; at < words.Count; at++)
        {
            Work.Step();

            var word = words[at];

            if (ends.At(words, at))
            {
                // Its options end here, by its docs: every word after is an operand, none an option that hands it code.
                return null;
            }

            if (at == command)
            {
                // Past its subcommand only that subcommand's own options hand it code: none past one the row does not name.
                if (row.Commands!.Named(word) is not { } named)
                {
                    return null;
                }

                if (named.Options is not { } own)
                {
                    return word;
                }

                options = own;
                continue;
            }

            if ((row.Exports && Exported(word, byName)) || Hands(row, options, word, Next(words, at)))
            {
                return word;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="word"/> - with <paramref name="next"/>, the word after it - hands the program
    /// <paramref name="row"/> holds code or a command wherever it stands among its words: an assignment of its own that hands
    /// code (<see cref="Exported"/>), one of its own code options or one of any of its subcommands'
    /// (<see cref="ProgramRow.Commands"/>), or such a subcommand any word of which is code - the
    /// reading of a program a wrapper whose own words the table does not read may run with any of its words, which no
    /// place among them can be told for. A fixed count of options: constant in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="word">The word.</param>
    /// <param name="next">The word after it; none past the last.</param>
    internal static bool HandsAnywhere(ProgramRow row, string word, string? next)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(word);

        return (row.Exports && Exported(word, byName: false))
            || Hands(row, row.CodeOptions, word, next)
            || (row.Commands?.Each.Any(command => command.Options is { } own ? Hands(row, own, word, next) : command.Name == word) ?? false);
    }

    /// <summary>
    /// Where among <paramref name="words"/> - the name of the program <paramref name="row"/> holds and words that may be its
    /// own - stands the word by which it may look its command's program up on a PATH that word names
    /// (<see cref="EnvironmentHanding.Searching"/>: the BSD env's <c>-P</c>), each such option spelt as the program spells it
    /// - apart, glued to its value or in a cluster (<see cref="Named"/>): among its own words alone where its row reads where
    /// its command begins (<see cref="Begins"/>), and any of the words, the cautious side, where it does not. Null where none
    /// does, as for every program whose row names no such option. Each word looked at a fixed number of times: linear in the
    /// words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and the words that may be its own.</param>
    internal static int? SearchingAt(ProgramRow row, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);

        if (row is not { Start: not null, HandsOn.Searching: { Count: > 0 } searching })
        {
            return null;
        }

        var begins = Begins(row, words, byName: false);

        if (begins is { Read: true, Handed.Searched: null })
        {
            return null;
        }

        var end = begins.Index ?? words.Count;

        for (var at = 1; at < end; at++)
        {
            Work.Step();

            if (Named(row, searching, words[at], Next(words, at)).Any())
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="word"/>, standing as the first word of the program <paramref name="row"/> holds, hands it code
    /// as a cluster of its short options (<see cref="ProgramRow.Bundled"/>): tar's old style, whose first word, no <c>-</c>
    /// before it, is its options' letters, each taking its value from the words after it in turn - one of them a code
    /// option's letter (<c>xIf</c>).
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="word">Its first word.</param>
    internal static bool Bundles(ProgramRow row, string word)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(word);

        return row.Bundled && !word.StartsWith('-') && word.Any(letter => row.CodeOptions.Contains($"-{letter}", StringComparer.Ordinal));
    }

    /// <summary>
    /// The places among <paramref name="words"/> - a program's name and its words - where the program <paramref name="row"/>
    /// holds reads a word as its own syntax, which chooses what it does, rather than as an operand
    /// (<see cref="SyntaxPlaces"/>): its first word, where that is a cluster of its options (<see cref="ProgramRow.Bundled"/>),
    /// a code option's letter among it running code; its subcommand (<see cref="ProgramRow.Commands"/>), one the row names
    /// running code or choosing what runs; past a subcommand that reads an action of its own (<see cref="CommandWords.Action"/>:
    /// git's <c>submodule</c>, <c>bisect</c>, <c>hook</c>), its first word that is no option, one of that subcommand's code
    /// options running code there (<c>foreach</c>, <c>run</c>); past one any word of which may choose what runs
    /// (<see cref="CommandWords.Chosen"/>: git's <c>config</c>, whose key names a setting, some of them commands git runs), each
    /// of its words; the next word after one of a subcommand's options that names what it runs (<see cref="CodeCommand.Choosing"/>:
    /// git's <c>merge</c>, <c>pull</c> and <c>rebase</c> <c>-s</c>, <c>cherry-pick</c> and <c>revert</c> <c>--strategy</c>,
    /// <c>difftool</c> and <c>mergetool</c> <c>--tool</c>, <c>web--browse</c> <c>--browser</c>); and the next word after an
    /// option that hands code with some values
    /// alone (<see cref="ProgramRow.CodeValues"/>), any word there choosing what it does - each read among the words its
    /// program leaves there (<see cref="WordsLeft"/>). Each word looked at a fixed number of times.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The program's name and its words.</param>
    internal static SyntaxPlaces SyntaxAt(ProgramRow row, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(words);

        if (WordsLeft.Of(row, words) is { } left)
        {
            return SyntaxAt(left.Row, left.Words).Among(left.At);
        }

        var places = new SyntaxPlaces();

        if (row.Bundled && words.Count > 1 && !words[1].StartsWith('-'))
        {
            places.Add(1, word => Bundles(row, word));
        }

        var at = row.Commands?.At(words) ?? -1;
        var command = at >= 0 ? row.Commands!.Named(words[at]) : null;
        var action = command?.Words == CommandWords.Action;

        if (at >= 0)
        {
            places.Add(at, word => row.Commands!.Named(word) is not null);
        }

        IReadOnlyList<string> valued = [.. row.CodeValues.Keys];

        for (var index = 1; index < words.Count; index++)
        {
            Work.Step();

            var word = words[index];
            var next = index + 1 < words.Count;

            if (command is not null && index > at)
            {
                if (command.Words == CommandWords.Chosen)
                {
                    places.Add(index, _ => false);
                }
                else if (action && !word.StartsWith('-'))
                {
                    // Its action: the first of its words that is no option, which one of its code options runs code as.
                    var own = command.Options ?? [];

                    places.Add(index, chosen => Hands(row, own, chosen, null));
                    action = false;
                }

                if (next && ValueNext(row, command.Choosing, word) is not null)
                {
                    places.Add(index + 1, _ => false);
                }
            }

            if (next && ValueNext(row, valued, word) is not null)
            {
                // Whatever stands there chooses what the option does: no input's value is read there, the person's words too.
                places.Add(index + 1, _ => true);
            }
        }

        return places;
    }

    /// <summary>
    /// The one of <paramref name="options"/> - options of the program <paramref name="row"/> holds - that
    /// <paramref name="word"/> names with its value in the word after it, read by the one reading of how an option is spelt
    /// (<see cref="Named"/>): the option whole, a start of a long one's name, one of a single letter ending a cluster, one
    /// of its long options first where its program reads a word of one dash so. None where it names none so.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="options">The options read.</param>
    /// <param name="word">The word before the value.</param>
    private static string? ValueNext(ProgramRow row, IReadOnlyList<string> options, string word)
        => Named(row, options, word, null).FirstOrDefault(named => named.Next).Option;

    /// <summary>
    /// Whether <paramref name="word"/> - with <paramref name="next"/>, the word after it, where an option's value may stand -
    /// is one of <paramref name="options"/>, options of the program <paramref name="row"/> holds that hand it code or a
    /// command, handing it one, by how each is spelt:
    /// <list type="bullet">
    /// <item>a family, spelt ending in <c>*</c> (ghc's <c>-pgm*</c>, java's <c>-javaagent:*</c> and <c>@*</c>): any word that
    /// starts with what comes before the <c>*</c> and goes on;</item>
    /// <item>a word of its own, no <c>-</c> before it (git's <c>submodule foreach</c>, yarn's <c>exec</c>): that word alone;</item>
    /// <item>an assignment its words take (make's <c>SHELL=</c>): that variable assigned by any of its operators, and
    /// <c>!=</c> any variable assigned by the operator that runs a shell command;</item>
    /// <item>an option taken with its value glued alone (git's <c>--exec-path=</c>): the word that starts so;</item>
    /// <item>any other, by its program's own grammar alone (<see cref="ProgramRow.OneDash"/>, <see cref="Named"/>): the
    /// option whole, its value the next word; a long one with its value after an <c>=</c>, or a start of its name after
    /// <c>--</c> - as a program that reads an abbreviated long option takes it - but a name the row spells whole
    /// (<see cref="ProgramRow.SpellsWhole"/>); and one of a single letter in a cluster of short ones, its value the rest of
    /// the cluster or the next word, a cluster ending at a letter that takes the rest as its value
    /// (<see cref="ProgramRow.ValuedLetters"/>) - where its program reads a word of one dash as a cluster at all, as its
    /// docs say (<see cref="OneDash"/>).</item>
    /// </list>
    /// An option that hands code with some values alone (<see cref="ProgramRow.CodeValues"/>) hands it where its value starts
    /// with one of them, in any case, after any blanks.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="options">The options read.</param>
    /// <param name="word">The word.</param>
    /// <param name="next">The word after it; none past the last.</param>
    private static bool Hands(ProgramRow row, IReadOnlyList<string> options, string word, string? next)
        => row.Readings.Any(reading => Named(reading, options, word, next).Any(named => CodeBy(row, named.Option, named.Value)));

    /// <summary>
    /// The options of <paramref name="options"/> - options of the program <paramref name="row"/> holds - that
    /// <paramref name="word"/> names, each with the value it gives it and whether that value is the next word,
    /// <paramref name="next"/>: the one reading of how an option is spelt, which whether a word hands code
    /// (<see cref="Hands"/>) and where an option's value stands (<see cref="ValueNext"/>) both read. A family, spelt ending
    /// in <c>*</c>, any word starting so; a word of its own, no <c>-</c> before it, that word, or an assignment of the
    /// variable it names; an option taken with its value glued alone, spelt ending in <c>=</c>, the word starting so. Any
    /// other is read by its program's own grammar alone (<see cref="ProgramRow.OneDash"/>), once: where it reads a word of
    /// one dash as a cluster or as one option whole, the option whole, its value the next word, or with its value after an
    /// <c>=</c>, or a start of a long one's name (<see cref="Abbreviates"/>) - but a single letter where it reads a cluster,
    /// which its cluster reads (<see cref="Clustered"/>); where it reads one as a long option first, or its options as nopt
    /// does, by that reading (<see cref="OneDash"/>, <see cref="AnyDashes"/>), a single letter of the first by its cluster.
    /// A fixed count of options: constant in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="options">The options read.</param>
    /// <param name="word">The word.</param>
    /// <param name="next">The word after it; none past the last.</param>
    internal static IEnumerable<(string Option, string? Value, bool Next)> Named(ProgramRow row, IReadOnlyList<string> options, string word, string? next)
    {
        foreach (var option in options)
        {
            if (option[^1] == '*')
            {
                // A family of options, each a word that starts so, its value glued or the next word: ghc's -pgmL, -pgmc;
                // java's -javaagent:, its @argfile.
                if (word.Length >= option.Length && word.AsSpan().StartsWith(option.AsSpan(0, option.Length - 1), StringComparison.Ordinal))
                {
                    yield return (option, null, false);
                }

                continue;
            }

            if (option[0] != '-')
            {
                if (option[^1] != '=' ? word == option : Assigns(word, option))
                {
                    yield return (option, null, false);
                }

                continue;
            }

            if (option[^1] == '=')
            {
                if (word.StartsWith(option, StringComparison.Ordinal))
                {
                    yield return (option, word[option.Length..], false);
                }

                continue;
            }

            // Its dashed words are read by its own grammar alone, each once: a program that reads a word of one dash as a
            // long option first, and one that reads its options as nopt does, by theirs (OneDash); a single letter of one
            // that reads a word of one dash as a cluster, by its cluster (Clustered).
            if (row.OneDash is OneDashWord.LongFirst or OneDashWord.AnyDashes || (row.OneDash == OneDashWord.Cluster && option.Length == 2))
            {
                continue;
            }

            // A flag as clap reads one (pnpm 12): named only where the word sets it (Clapped).
            if (row.IsFlag(option) && Clapped(option, word) is { } set)
            {
                if (set)
                {
                    yield return (option, null, false);
                }

                continue;
            }

            if (word == option)
            {
                yield return ValueOf(row, option, null, next);
                continue;
            }

            if (option.Length > 2 && word.Length > option.Length && word[option.Length] == '=' && word.StartsWith(option, StringComparison.Ordinal))
            {
                yield return ValueOf(row, option, word[(option.Length + 1)..], next);
                continue;
            }

            if (option.StartsWith("--", StringComparison.Ordinal) && word.Length > 2 && word.StartsWith("--", StringComparison.Ordinal))
            {
                var equals = word.IndexOf('=', StringComparison.Ordinal);

                if (Abbreviates(row, option, equals < 0 ? word : word[..equals]))
                {
                    yield return ValueOf(row, option, equals < 0 ? null : word[(equals + 1)..], next);
                }
            }
        }

        foreach (var named in OneDash(row, options, word, next) ?? Clustered(row, options, word, next))
        {
            yield return named;
        }
    }

    /// <summary>
    /// <paramref name="option"/>, as a word names it, with its value and whether that is the next word: the one reading of
    /// where an option's value stands, every spelling's (<see cref="Named"/>, <see cref="OneDash"/>, <see cref="Nopt"/>,
    /// <see cref="Clustered"/>). A flag (<see cref="ProgramRow.Flags"/>) takes none, whatever follows its letter; a value
    /// the word gives it - glued after its letter, after an <c>=</c>, or the word a nopt shorthand's expansion holds after
    /// it - is that value; else an option whose value is optional (<see cref="ProgramRow.Optional"/>) takes none, and any
    /// other the next word, <paramref name="next"/>.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="option">The option named.</param>
    /// <param name="given">The value the word itself gives it; none where it gives none.</param>
    /// <param name="next">The word after it; none past the last.</param>
    private static (string Option, string? Value, bool Next) ValueOf(ProgramRow row, string option, string? given, string? next)
        => row.IsFlag(option) ? (option, null, false)
            : given is not null ? (option, given, false)
            : row.Optional.Contains(option, StringComparer.Ordinal) ? (option, null, false)
            : (option, next, true);

    /// <summary>
    /// Whether <paramref name="word"/> sets the flag <paramref name="flag"/> (<c>--name</c>) as clap reads pnpm 12's
    /// (boolean_negations.rs, boolean_values.rs): its name sets it and its <c>--no-</c> one unsets it, either given a value
    /// after an <c>=</c> read as parse_bool reads one (config_overrides/tokens.rs: true or 1, false or 0, in any case) -
    /// false unsetting a name, setting a <c>--no-</c> one; a value it does not read stops pnpm before it runs, read as set,
    /// the cautious side. None where the word names neither.
    /// </summary>
    private static bool? Clapped(string flag, string word)
    {
        var name = flag.AsSpan(2);
        var negated = word.StartsWith("--no-", StringComparison.Ordinal);
        var spelt = word.AsSpan(negated ? 5 : Math.Min(2, word.Length));

        if (!word.StartsWith("--", StringComparison.Ordinal) || !flag.StartsWith("--", StringComparison.Ordinal) || !spelt.StartsWith(name, StringComparison.Ordinal))
        {
            return null;
        }

        if (spelt.Length == name.Length)
        {
            return !negated;
        }

        if (spelt[name.Length] != '=')
        {
            return null;
        }

        var value = spelt[(name.Length + 1)..];
        bool? read = value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.SequenceEqual("1") ? true
            : value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.SequenceEqual("0") ? false
            : null;

        return read is not { } given || given != negated;
    }

    /// <summary>
    /// The long options of <paramref name="options"/>, whatever their dashes, that <paramref name="spelt"/> - a name read as
    /// two dashes spell it - names or starts (<see cref="Abbreviates"/>), each it may be: the one reading of a long name of
    /// a program that takes one with one dash or any count (<see cref="OneDash"/>, <see cref="AnyDashes"/>).
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="options">The options read.</param>
    /// <param name="spelt">The name the word spells, two dashes before it, no <c>=</c> or value after it.</param>
    private static IEnumerable<string> LongNamed(ProgramRow row, IReadOnlyList<string> options, string spelt)
        => options.Where(option => option.Length > 2 && option[0] == '-' && option[^1] is not '=' and not '*' && Abbreviates(row, "--" + option.TrimStart('-'), spelt));

    /// <summary>
    /// Whether <paramref name="spelt"/>, a long option's name as a word spells it, names <paramref name="option"/>: the name
    /// whole, or a start of it after <c>--</c> - as a program that reads an abbreviated long option takes it - but a name
    /// the row spells whole, which every parser here takes as itself before any abbreviation (getopt_long, nopt, git's
    /// parse-options; <see cref="ProgramRow.SpellsWhole"/>). The one check of an abbreviation, every reading's.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="option">The option, its dashes before it.</param>
    /// <param name="spelt">The name the word spells, its dashes before it, no <c>=</c> or value after it.</param>
    private static bool Abbreviates(ProgramRow row, string option, string spelt)
        => spelt == option
            || (row.Abbreviated && spelt.Length > 2 && spelt.Length < option.Length && option.StartsWith(spelt, StringComparison.Ordinal) && !row.SpellsWhole(spelt));

    /// <summary>
    /// How <paramref name="word"/> - with <paramref name="next"/>, the word after it - reads where the program
    /// <paramref name="row"/> holds reads a word of one dash otherwise than as a cluster of its short options
    /// (<see cref="ProgramRow.OneDash"/>): the options of <paramref name="options"/> it names, each with its value and whether
    /// that is the next word, or none where it is read as a cluster. One option, whole (<see cref="OneDashWord.Whole"/>),
    /// names none past the spellings of <paramref name="options"/> read before it. One of its long options first
    /// (<see cref="OneDashWord.LongFirst"/>), spelt with one dash or two, named or started (<see cref="Abbreviates"/>, read
    /// as two dashes spell it), its value after an <c>=</c> or the next word, names each of <paramref name="options"/>' long
    /// ones it names or starts, any of them it may be the cautious side; none where it names or starts another of its long
    /// options (<see cref="ProgramRow.LongNames"/>); and is a cluster where it names none, or is one dash and a single
    /// letter. A fixed count of options: constant in the words.
    /// </summary>
    private static List<(string Option, string? Value, bool Next)>? OneDash(ProgramRow row, IReadOnlyList<string> options, string word, string? next)
    {
        if (row.OneDash == OneDashWord.Cluster || word.Length < 2 || word[0] != '-')
        {
            return null;
        }

        if (row.OneDash == OneDashWord.AnyDashes)
        {
            return AnyDashes(row, options, word, next);
        }

        if (row.OneDash == OneDashWord.Whole)
        {
            return [];
        }

        var dashes = word[1] == '-' ? 2 : 1;

        if (dashes == 1 && word.Length == 2)
        {
            return null;
        }

        var equals = word.IndexOf('=', StringComparison.Ordinal);
        var name = word[dashes..(equals < 0 ? word.Length : equals)];
        var found = new List<(string Option, string? Value, bool Next)>();
        var named = false;

        if (name.Length == 0)
        {
            return found;
        }

        // Read with two dashes, as a long option is, one dash or two before it.
        var spelt = "--" + name;

        foreach (var option in LongNamed(row, options, spelt))
        {
            found.Add(ValueOf(row, option, equals < 0 ? null : word[(equals + 1)..], next));
            named = true;
        }

        foreach (var other in row.LongNames)
        {
            named |= Abbreviates(row, "--" + other, spelt);
        }

        return named || dashes == 2 ? found : null;
    }

    /// <summary>
    /// How <paramref name="word"/> - with <paramref name="next"/>, the word after it - reads where its program reads its
    /// options as nopt does (<see cref="OneDashWord.AnyDashes"/>; @pnpm/nopt's lib/nopt.js and npm/nopt's lib/nopt-lib.js,
    /// their parse and resolveShort): its dashes, any count, taken off, and the name left before an <c>=</c> - its value
    /// after it - read in nopt's order. A name one of the row's options spells whole (<see cref="ProgramRow.SpellsWhole"/>)
    /// is that option, each of <paramref name="options"/> it is. A name of one of the row's shorthands
    /// (<see cref="ProgramRow.Shorthands"/>), or every letter of which is a single-letter one, a cluster, is the words they
    /// expand to (<see cref="Expanded"/>). Any other is each shorthand whose name it starts, where its program takes a start
    /// of a name (<see cref="ProgramRow.Abbreviated"/>) - where it starts no option nopt holds, which the row cannot tell - and each of <paramref name="options"/>' long ones it names or starts after any
    /// count of <c>no-</c> (<see cref="Long"/>), any of them it may be, the cautious side. None where it names none - never
    /// a cluster read by getopt's rule, whose letter takes the rest of the word as its value, which nopt reads as no option
    /// of these. A fixed count of shorthands and options: constant in the words.
    /// </summary>
    private static List<(string Option, string? Value, bool Next)> AnyDashes(ProgramRow row, IReadOnlyList<string> options, string word, string? next)
    {
        var (name, given) = NoptSpelt(word);

        if (name.Length == 0)
        {
            return [];
        }

        if (row.SpellsWhole(name))
        {
            return [.. Long(row, options, name, given, next)];
        }

        if (row.Shorthands.TryGetValue(name, out var expansion))
        {
            return Expanded(row, options, expansion, given, next);
        }

        if (name.All(letter => row.Shorthands.ContainsKey(letter.ToString())))
        {
            return Expanded(row, options, string.Join(' ', name.Select(letter => row.Shorthands[letter.ToString()])), given, next);
        }

        var found = new List<(string Option, string? Value, bool Next)>();

        // A start of a shorthand's name, which nopt's abbrev takes for it: where its program takes a start of a name at all.
        foreach (var (shorthand, expanded) in row.Shorthands)
        {
            if (row.Abbreviated && shorthand.Length > name.Length && shorthand.StartsWith(name, StringComparison.Ordinal))
            {
                found.AddRange(Expanded(row, options, expanded, given, next));
            }
        }

        found.AddRange(Long(row, options, name, given, next));

        return found;
    }

    /// <summary>
    /// What a word of dashes nopt reads names (@pnpm/nopt's lib/nopt.js parse): its dashes, any count, taken off, the name
    /// before an <c>=</c>, and the value after it; none where it gives none.
    /// </summary>
    /// <param name="word">The word.</param>
    private static (string Name, string? Given) NoptSpelt(string word)
    {
        var dashes = word.Length - word.TrimStart('-').Length;
        var equals = word.IndexOf('=', StringComparison.Ordinal);

        return (word[dashes..(equals < 0 ? word.Length : equals)], equals < 0 ? null : word[(equals + 1)..]);
    }

    /// <summary>
    /// A long option's name as nopt reads it past every <c>no-</c> before it, in any case (its parse lowercases the name to
    /// find each), and how many it took off - an odd count negates it.
    /// </summary>
    /// <param name="name">The name, its dashes taken off.</param>
    private static (string Left, int Count) NoptNegations(string name)
    {
        var rest = name;
        var count = 0;

        while (rest.StartsWith("no-", StringComparison.OrdinalIgnoreCase))
        {
            rest = rest[3..];
            count++;
        }

        return (rest, count);
    }

    /// <summary>
    /// The long option's name <paramref name="word"/> gives where <paramref name="row"/> reads its options as nopt does
    /// (<see cref="OneDashWord.AnyDashes"/>), read as <see cref="AnyDashes"/> reads it: its dashes, any count, taken off, the
    /// name before an <c>=</c>, every <c>no-</c> before it in any case - the one reading of such a word for a reader that
    /// seeks a setting of the program by its own spelling of the name nopt hands on (pnpm's check before a script,
    /// <c>RunnerStart.PnpmCheckOption</c>). Null where it names no long option: no dash before it, no name, a shorthand of
    /// the row's or a cluster of them, or a row that does not read its options so.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="word">The word.</param>
    internal static string? NoptLongName(ProgramRow row, string word)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(word);

        if (row.OneDash != OneDashWord.AnyDashes || word.Length < 2 || word[0] != '-')
        {
            return null;
        }

        var (name, _) = NoptSpelt(word);

        return name.Length == 0 || row.Shorthands.ContainsKey(name) || name.All(letter => row.Shorthands.ContainsKey(letter.ToString()))
            ? null
            : NoptNegations(name).Left;
    }

    /// <summary>
    /// The options of <paramref name="options"/> that the words a shorthand expands to - <paramref name="expansion"/>, its
    /// words split at its blanks, and <paramref name="given"/>, the value after the shorthand's <c>=</c>, after them - name,
    /// read in turn as nopt reads them in its place (<see cref="Long"/>): each word of a dash an option, its value the word
    /// after it in the expansion or, for the last, <paramref name="next"/>; any other a value. A fixed count of words:
    /// constant in the words.
    /// </summary>
    private static List<(string Option, string? Value, bool Next)> Expanded(ProgramRow row, IReadOnlyList<string> options, string expansion, string? given, string? next)
    {
        string[] read = [.. expansion.Split(' '), .. given is null ? Array.Empty<string>() : [given]];
        var found = new List<(string Option, string? Value, bool Next)>();

        for (var at = 0; at < read.Length; at++)
        {
            var word = read[at];

            if (word.Length < 2 || word[0] != '-')
            {
                continue;
            }

            var last = at + 1 == read.Length;
            var (name, value) = NoptSpelt(word);

            foreach (var named in Long(row, options, name, value, last ? next : read[at + 1]))
            {
                found.Add(last || !named.Next ? named : (named.Option, read[at + 1], false));
            }
        }

        return found;
    }

    /// <summary>
    /// The options of <paramref name="options"/> a name nopt reads as no shorthand names - its dashes taken off, its value
    /// <paramref name="given"/> after an <c>=</c>, else <paramref name="next"/>: one of the row's options spells whole, each
    /// it is; else, any count of <c>no-</c> taken off in any case, each of their long ones it names or starts
    /// (<see cref="LongNamed"/>; nopt reads a short one only as a shorthand), negated where the count is odd - each read as
    /// nopt reads its value (<see cref="Nopt"/>). A fixed count of options: constant in the words.
    /// </summary>
    private static IEnumerable<(string Option, string? Value, bool Next)> Long(ProgramRow row, IReadOnlyList<string> options, string name, string? given, string? next)
    {
        if (row.SpellsWhole(name))
        {
            return options.Where(option => row.Spells(option, name)).SelectMany(option => Nopt(row, option, null, given, next));
        }

        var (rest, count) = NoptNegations(name);
        bool? negated = count == 0 ? null : count % 2 == 1;

        return LongNamed(row, options, "--" + rest).SelectMany(option => Nopt(row, option, negated, given, next));
    }

    /// <summary>
    /// <paramref name="option"/>, named by a word, read as nopt reads its value (its parse: isBool, <c>la</c>): a flag
    /// (<see cref="ProgramRow.Flags"/>), or any option read after a <c>no-</c> (<paramref name="negated"/>), as a boolean -
    /// true, or false where negated, but where the value after its <c>=</c> or, taken with it, the next word is
    /// <c>true</c> or <c>false</c>, that, flipped where negated; a flag named only where that sets it, any other given
    /// that boolean as its value, as nopt's clean writes it (<c>--no-dir</c>, a directory named <c>false</c>). Any other
    /// option as every spelling's (<see cref="ValueOf"/>).
    /// </summary>
    private static IEnumerable<(string Option, string? Value, bool Next)> Nopt(ProgramRow row, string option, bool? negated, string? given, string? next)
    {
        var flag = row.IsFlag(option);

        if (!flag && negated is null)
        {
            yield return ValueOf(row, option, given, next);
            yield break;
        }

        var told = given ?? next;
        var taken = told is "true" or "false";
        var set = (!taken || told == "true") != (negated ?? false);

        if (!flag)
        {
            yield return (option, set ? "true" : "false", false);
        }
        else if (set)
        {
            yield return (option, null, taken && given is null);
        }
    }

    /// <summary>
    /// The one of <paramref name="options"/>' of a single letter that <paramref name="word"/>, a cluster of short options,
    /// names: its letters walked in turn, such an option's letter found before any letter that takes the rest of the
    /// cluster as its value (<see cref="ProgramRow.ValuedLetters"/>, a wrapper's <see cref="WrappedStart.ShortValued"/>, or
    /// one whose value is optional, <see cref="ProgramRow.Optional"/>), its own value the rest of the cluster - past an
    /// <c>=</c> its program takes off (<see cref="ProgramRow.ValuePastEquals"/>) - or, where it
    /// ends it, <paramref name="next"/> - none, for one whose value is optional. Each letter looked at once.
    /// </summary>
    private static IEnumerable<(string Option, string? Value, bool Next)> Clustered(ProgramRow row, IReadOnlyList<string> options, string word, string? next)
    {
        if (word.Length < 2 || word[0] != '-' || word[1] == '-')
        {
            yield break;
        }

        var valued = Valued(row);

        for (var at = 1; at < word.Length; at++)
        {
            var letter = word[at];

            foreach (var option in options)
            {
                if (option.Length == 2 && option[0] == '-' && option[1] == letter)
                {
                    var glued = at + (row.ValuePastEquals && at + 1 < word.Length && word[at + 1] == '=' ? 2 : 1);

                    yield return ValueOf(row, option, at + 1 < word.Length ? word[glued..] : null, next);
                    yield break;
                }
            }

            if (valued.Contains(letter, StringComparison.Ordinal) || row.Optional.Any(option => option.Length == 2 && option[1] == letter))
            {
                yield break;
            }
        }
    }

    /// <summary>The letters of the short options of the program <paramref name="row"/> holds that take a value: a wrapper's, by where its command begins; any other's, by its row.</summary>
    private static string Valued(ProgramRow row) => row.Start?.ShortValued ?? row.ValuedLetters;

    /// <summary>
    /// The operands among <paramref name="words"/> - a program's name and its words - of the program <paramref name="row"/>
    /// holds, and the values its options of <paramref name="read"/> are given, by its row's reading of its options: a word
    /// of a <c>-</c> and more an option, the word after it its value where its row reads it taking one
    /// (<see cref="ProgramRow.ValuedLetters"/>, <see cref="ProgramRow.LongValued"/>, spelt as <see cref="Named"/> reads them);
    /// every word after one that ends its options an operand (<see cref="OptionsEnd"/>); any other word an operand. Each word
    /// looked at a fixed number of times: linear in the words.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="read">Its options whose values are wanted (rsync's <c>--files-from</c>); none where empty.</param>
    /// <param name="words">The program's name and its words.</param>
    internal static ProgramOperands Operands(ProgramRow row, IReadOnlyList<string> read, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(words);

        if (WordsLeft.Of(row, words) is { } left)
        {
            var (indexes, given) = Operands(left.Row, read, left.Words);

            return new ProgramOperands([.. indexes.Select(at => left.At[at])], [.. given.Select(value => (left.At[value.Index], value.Value))]);
        }

        var ends = new OptionsEnd(row, row.Commands?.At(words) ?? -1);
        var operands = new List<int>();
        var values = new List<(int Index, string Value)>();
        var ended = false;

        for (var at = 1; at < words.Count; at++)
        {
            Work.Step();

            var word = words[at];

            if (ended || word.Length < 2 || word[0] != '-')
            {
                operands.Add(at);
                continue;
            }

            if (ends.At(words, at))
            {
                ended = true;
                continue;
            }

            if (Named(row, read, word, Next(words, at)).FirstOrDefault(named => named.Value is not null) is { Value: { } value } option)
            {
                values.Add((option.Next ? at + 1 : at, value));
            }

            if (ends.TakesNext(word, past: false))
            {
                at++;
            }
        }

        return new ProgramOperands(operands, values);
    }

    /// <summary>
    /// Where the options of the program <paramref name="row"/> holds end among its words, asked of each in their order from
    /// its first: at a word after which its docs say they end (<see cref="ProgramRow.EndsOptions"/>), or a separator of a
    /// program that reads its options as nopt does (<see cref="OneDashWord.AnyDashes"/>: dashes alone, two or more, nopt's
    /// <c>^-{2,}$</c>), that stands as an option would - never the value of the option before it, which takes it where its row reads that option taking its value from
    /// the next word (<see cref="ProgramRow.ValuedLetters"/>, <see cref="ProgramRow.LongValued"/>, spelt as
    /// <see cref="Named"/> reads them: <c>gdb -d --args</c>, <c>gdb -cd --args</c>, <c>emacs --chdir --</c>), and past
    /// <paramref name="command"/>, its subcommand, whose own options the row does not read, where it is any option bar a
    /// long one its value glued to, the cautious side (<c>git rebase -X --</c>). A program's with a subcommand end there,
    /// such a word ending its subcommand's (git's <c>--</c>), never its own before it. A value is no option, so the word
    /// after one ends them where it would. The one reading of where a program's options end, every walk of its words'.
    /// Each word looked at once, by a fixed count of options.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="command">Where its subcommand stands among its words (<see cref="ProgramRow.Commands"/>); -1 where none does or it is not read.</param>
    private sealed class OptionsEnd(ProgramRow row, int command)
    {
        private readonly IReadOnlyList<string> _valued = [.. Valued(row).Select(letter => $"-{letter}"), .. row.LongValued];
        private int _value = -1;

        /// <summary>Whether the word at <paramref name="at"/> among <paramref name="words"/> ends its options; asked of each word in turn.</summary>
        public bool At(IReadOnlyList<string> words, int at)
        {
            if (at == _value)
            {
                return false;
            }

            var word = words[at];

            if ((row.EndsOptions.Contains(word, StringComparer.Ordinal) || (row.OneDash == OneDashWord.AnyDashes && Separates(word))) && (command < 0 || at > command))
            {
                return true;
            }

            if (TakesNext(word, command >= 0 && at > command))
            {
                _value = at + 1;
            }

            return false;
        }

        /// <summary>
        /// Whether <paramref name="word"/> is an option that takes its value from the word after it: by the row's reading of
        /// its options; <paramref name="past"/> its subcommand, any option bar a long one its value glued to.
        /// </summary>
        public bool TakesNext(string word, bool past)
            => past
                ? word.Length > 1 && word[0] == '-' && !(word.StartsWith("--", StringComparison.Ordinal) && word.Contains('=', StringComparison.Ordinal))
                : Named(row, _valued, word, null).Any(named => named.Next);
    }

    /// <summary>
    /// Whether <paramref name="option"/>, given <paramref name="value"/>, hands the program <paramref name="row"/> holds code:
    /// whatever its value, but for an option that hands it code with some values alone (<see cref="ProgramRow.CodeValues"/>),
    /// whose value - after any blanks, in any case - starts with one of them; none, where it is given none.
    /// </summary>
    private static bool CodeBy(ProgramRow row, string option, string? value)
        => !row.CodeValues.TryGetValue(option, out var starts)
            || (value is not null && starts.Any(start => value.TrimStart().StartsWith(start, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Where <paramref name="word"/> is an assignment as make reads one among its words - the name, any blanks, any of its
    /// operators' characters (<c>:</c>, <c>::</c>, <c>+</c>, <c>?</c>, <c>!</c>), then <c>=</c> - its <c>=</c>, and the name
    /// it assigns, its blanks and operator taken off (<paramref name="name"/>); -1 where it is none. No word that starts with
    /// <c>-</c> - an option's - is one. The one reading of make's assignments, <see cref="Assigns"/>' and <see cref="Exported"/>'.
    /// </summary>
    private static int Assignment(string word, out ReadOnlySpan<char> name)
    {
        var equals = word.IndexOf('=', StringComparison.Ordinal);

        if (equals <= 0 || word[0] == '-')
        {
            name = default;
            return -1;
        }

        name = word.AsSpan(0, equals).TrimEnd(":+?!").Trim(" \t");
        return equals;
    }

    /// <summary>
    /// Whether <paramref name="word"/> assigns the variable <paramref name="assignment"/> names - <c>NAME=</c> - as make reads
    /// an assignment among its words (<see cref="Assignment"/>); and <c>!=</c>, any variable assigned by the operator that
    /// runs a shell command for its value.
    /// </summary>
    private static bool Assigns(string word, string assignment)
    {
        var equals = Assignment(word, out var name);

        return equals > 0
            && (assignment == "!=" ? word[equals - 1] == '!' : name.SequenceEqual(assignment.AsSpan(0, assignment.Length - 1)));
    }

    /// <summary>
    /// Whether <paramref name="word"/> is an assignment make reads among its words (<see cref="Assignment"/>, any variable)
    /// that hands it or a command it runs code (<see cref="ProgramRow.Exports"/>): its value make's own text, which it
    /// expands, where it holds a <c>$</c> - its <c>$(shell)</c> runs a command - or a variable it gives every command it
    /// runs, read as the table of variables that choose what runs reads it (<see cref="ProgramVariables.Assigned"/>) - by its
    /// name alone where <paramref name="byName"/> says so.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="byName">Whether a variable it assigns hands code by its name alone, its value unread.</param>
    private static bool Exported(string word, bool byName)
    {
        var equals = Assignment(word, out var name);

        return equals > 0
            && (word.AsSpan(equals + 1).Contains('$') || ProgramVariables.Assigned(name.ToString(), word[(equals + 1)..], byName));
    }

    /// <summary>A row of programs that run a command, a package or a program their words name.</summary>
    /// <param name="names">The program's names.</param>
    /// <param name="start">Where its command begins among its words, by its row; none where this table does not read it.</param>
    private static ProgramRow Wrapper(IReadOnlyList<string> names, WrappedStart? start)
        => new(ProgramRole.Wrapper, names, [], null, start);
}

/// <summary>How a program reads a word of one dash and more than one letter (<see cref="ProgramRow.OneDash"/>), by its docs.</summary>
internal enum OneDashWord
{
    /// <summary>As a cluster of its short options, a letter that takes a value taking the rest of it: getopt's reading.</summary>
    Cluster,

    /// <summary>As one option, whole, never a cluster: ghc's <c>-package</c>, emacs' <c>-nw</c>, java's <c>-jar</c>, erl's <c>-noshell</c>.</summary>
    Whole,

    /// <summary>
    /// As one of its long options, spelt with one dash or two, by its name or a start of it, where it names or starts one;
    /// else - and where it is one dash and a single letter - as a cluster of its short options: getopt_long_only's
    /// reading, gdb's.
    /// </summary>
    LongFirst,

    /// <summary>
    /// As nopt reads one, npm's and pnpm's (npm/nopt's lib/nopt-lib.js, @pnpm/nopt's lib/nopt.js, their resolveShort and
    /// parse): its dashes, any count, taken off - a name one of its options spells whole that option, a shorthand's name or
    /// one all of whose letters are its single-letter shorthands the words they expand to (<see cref="ProgramRow.Shorthands"/>:
    /// <c>--C</c> as <c>-C</c>, <c>--wC</c> as <c>-w -C</c>, <c>--local</c> as <c>--no-global</c>), any other a long
    /// option's name or a start of it (<c>-prefix</c>, <c>-prefi</c>) after any count of <c>no-</c>, which reads it as a
    /// boolean (<c>--no-global=false</c>).
    /// </summary>
    AnyDashes,
}

/// <summary>What a row of the table of programs that run an argument as code or as a command says its program does (<see cref="ProgramTable"/>).</summary>
internal enum ProgramRole
{
    /// <summary>It takes code on its command line - a shell's script, an interpreter's code, an editor's commands - by an option or by where a word stands.</summary>
    InlineCode,

    /// <summary>It runs a command, a package or a program one of its words names.</summary>
    Wrapper,

    /// <summary>
    /// It runs code or a command only where one of its options hands it one - git's <c>-c</c>, make's <c>SHELL=</c>, tar's
    /// <c>--to-command</c> - and its other words are plain (<see cref="ProgramTable.HandsCode"/>).
    /// </summary>
    OptionCode,
}

/// <summary>
/// A row of the table of programs that run an argument as code or as a command (<see cref="ProgramTable"/>).
/// </summary>
/// <param name="Role">What the program does with its words.</param>
/// <param name="Names">The names it is installed under, each read with its version after it too.</param>
/// <param name="CodeOptions">
/// The options that hand it code or a command (<see cref="ProgramTable.HandsCode"/>): a program's that takes code, one's
/// that runs code only by them, a wrapper's own besides its command - or with which a wrapper rewrites its command's
/// words, which no row models, so what it runs cannot be told (xargs' <c>-I</c>); none where none does.
/// </param>
/// <param name="CodePlace">
/// Where else it takes code from its words, said; none where only its options hand it code. A wrapper's, what its code
/// options have it do, said in place of handing it code or a command (xargs' <c>-I</c>), or where its words are code
/// besides (wsl's, which its distribution's shell reads but after its <c>-e</c>); none where they hand it one.
/// </param>
/// <param name="Start">Where a wrapper's command begins among its words; none where the table does not read it.</param>
internal sealed record ProgramRow(ProgramRole Role, IReadOnlyList<string> Names, IReadOnlyList<string> CodeOptions, string? CodePlace, WrappedStart? Start)
{
    /// <summary>
    /// Whether only its code options hand a program that takes code its code (<see cref="CodeOptions"/>): its first word
    /// that is no option names a file it runs - a shell's or an interpreter's script, a debugger's program, a module -
    /// and no other word of it is code; false where a word of it may be code wherever it stands - awk's program, sed's
    /// script, the command watch, ssh or concurrently runs, PowerShell's, cmd's - which no grammar here reads
    /// (<see cref="ProgramTable.HandsCode"/>).
    /// </summary>
    public bool OptionsOnly { get; init; }

    /// <summary>
    /// The options among its code options that hand it code with some values alone, each with the starts of those values,
    /// read in any case: tar's <c>--checkpoint-action</c>'s <c>exec</c>, an ssh client's <c>-o</c>'s <c>ProxyCommand</c>,
    /// node's <c>--import</c>'s <c>data:</c>. An option not among them hands it code whatever its value.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> CodeValues { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>
    /// The letters of its short options that take a value, glued to the letter or in the next word: a cluster of its
    /// options ends at one, the rest of it that option's value (<c>git -C/src</c>, <c>python -Wonce</c>, <c>php -dX</c>,
    /// <c>perl -I/lib</c>), so no letter after it is read as an option - each a letter its program takes the whole rest of
    /// the cluster after, none that reads a part of it and goes on (perl's <c>-d</c>, ruby's <c>-K</c>), which would hide a
    /// code option after it. A wrapper's are those its start reads (<see cref="WrappedStart.ShortValued"/>).
    /// </summary>
    public string ValuedLetters { get; init; } = string.Empty;

    /// <summary>
    /// Whether it takes an <c>=</c> between a short option's letter and the value glued to it off (<c>-C=web</c>, web), as
    /// its parser's sources say: clap's parse_short_arg (cargo), go's own flags, mri (vitest), yargs (jest), commons-cli's
    /// GnuParser (mvn), Gradle's CommandLineParser. False where the <c>=</c> is the value's own first letter, as getopt,
    /// Ruby's optparse and package:args read it.
    /// </summary>
    public bool ValuePastEquals { get; init; }

    /// <summary>Whether its first word, where no <c>-</c> begins it, is a cluster of its short options: tar's old style (<c>tar xIf</c>).</summary>
    public bool Bundled { get; init; }

    /// <summary>
    /// Whether its first word is one its program takes as its own before the words its row reads, and never hands on: the
    /// Python launcher's version (<see cref="ProgramTable.LaunchesVersion"/>); none where it takes none.
    /// </summary>
    public Func<string, bool>? Leading { get; init; }

    /// <summary>
    /// Where its command stands among its words, and its subcommands that run code or a command, each with its own options
    /// that hand it one, or none where any word of it may be code: git's <c>rebase -x</c>, <c>submodule foreach</c>,
    /// <c>filter-branch</c>; and those whose words choose what runs (<see cref="CodeCommand.Words"/>,
    /// <see cref="CodeCommand.Choosing"/>: git's <c>config</c>, <c>merge -s</c>). Its own code options are read before its
    /// subcommand alone, and past a subcommand none names, none hands it code. Where it names none, where its command
    /// stands alone: gem's, past which a word that moves it is its command's own (<see cref="DirectoryMoves.PastCommands"/>).
    /// </summary>
    public CodeCommands? Commands { get; init; }

    /// <summary>
    /// For a program that reads its options as nopt does (<see cref="OneDashWord.AnyDashes"/>), each of its shorthands by its
    /// name - a single letter or more - and the words nopt expands it to, split at their blanks, so a name of one, a start of
    /// one's, or one all of whose letters are single-letter ones - a cluster - is read as nopt reads it: as those words, each
    /// option among them before another handed the word after it as its value. Every short option of such a row's lists
    /// stands here or among one of its commands' shorthands (<see cref="Readings"/>, <see cref="ProgramVerb.Of"/>: pnpm's
    /// <c>-c</c>, its exec's and dlx's alone), expanded to the long one beside it in that list.
    /// </summary>
    public IReadOnlyDictionary<string, string> Shorthands { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Its options among its move's lists (<see cref="Moves"/>) that take no value, each set or unset as its parser reads a
    /// boolean: where it reads its options as nopt does (<see cref="OneDashWord.AnyDashes"/>), set, but unset after an odd
    /// count of <c>no-</c>, either flipped by a <c>true</c> or <c>false</c> after its <c>=</c> or in the next word, which it
    /// takes (<see cref="ProgramTable.Nopt"/>); else as clap reads pnpm 12's, its <c>--no-</c> name unsetting it and either
    /// given a boolean after an <c>=</c> (<see cref="ProgramTable.Clapped"/>). A word naming one is read as naming it only
    /// where it sets it, and never takes the next word as a value but nopt's <c>true</c> or <c>false</c>. Each spelt as a
    /// setting of its name (<see cref="DirectoryMoves.SpeltAsSettings"/>) is one too (<see cref="IsFlag"/>). None where
    /// none is.
    /// </summary>
    public IReadOnlyList<string> Flags { get; init; } = [];

    /// <summary>
    /// Whether <paramref name="option"/>, as a list of the row spells it, is one of its <see cref="Flags"/>, or one of them
    /// spelt as a setting of its name (pnpm's <c>--config.global</c>).
    /// </summary>
    /// <param name="option">The option.</param>
    internal bool IsFlag(string option)
        => Flags.Contains(option, StringComparer.Ordinal)
            || (Moves?.SpeltAsSettings is { } spelling && option.StartsWith(spelling, StringComparison.Ordinal)
                && Flags.Contains("--" + option[spelling.Length..], StringComparer.Ordinal));

    /// <summary>
    /// Whether <paramref name="option"/> given <paramref name="value"/> beside its words - by a variable of its environment
    /// (<see cref="DirectoryMoves.Variables"/>) - runs its command elsewhere, as a word giving it so does
    /// (<see cref="DirectoryMoves.MovedBy"/>): never where the value is empty, which gives the option to none of them.
    /// </summary>
    /// <param name="option">The option, as its move names it.</param>
    /// <param name="value">What it is given.</param>
    internal bool MovedBy(string option, string value)
        => value.Length > 0 && Moves is { } moves && moves.MovedBy(option, value, Flags.Contains(option, StringComparer.Ordinal));

    /// <summary>
    /// Every option the row's lists spell, as each list writes it: the options that hand it code, its optional-valued and
    /// long-valued ones, its other long names (with two dashes), its code values' options, its commands' options and
    /// choosing ones, its start's long options, commands and markers (<see cref="WrappedStart"/>) and every list of its
    /// move (<see cref="DirectoryMoves.Lists"/>). The names a word may spell whole, which every reading of its words takes
    /// as themselves before anything else (<see cref="SpellsWhole"/>).
    /// </summary>
    internal IEnumerable<string> Spellings
        => CodeOptions
            .Concat(Optional)
            .Concat(LongValued)
            .Concat(LongNames.Select(name => $"--{name}"))
            .Concat(CodeValues.Keys)
            .Concat(Commands?.Each.SelectMany(command => (command.Options ?? []).Concat(command.Choosing)) ?? [])
            .Concat(Start is { } start
                ? start.LongValued.Concat(start.LongFlags).Concat(start.LongGlued).Concat(start.Markers ?? []).Concat(start.Exec ?? []).Concat(start.Alone ?? [])
                    .Concat(start.Instead.Keys).Concat(start.Unnamed)
                : [])
            .Concat(Moves?.Lists.SelectMany(list => list) ?? []);

    /// <summary>
    /// Whether <paramref name="spelt"/> - an option's name as a word spells it, its dashes before it, no <c>=</c> or value
    /// after it - names one of the options the row's lists spell whole (<see cref="Spellings"/>), which a program takes as
    /// itself before any start of a longer one (getopt_long, nopt, git's parse-options take an exact name first): nsenter's
    /// <c>--wd</c> beside its <c>--wdns</c>, firejail's <c>--private</c> (its <c>--private=</c>) beside its
    /// <c>--private-cwd</c>, gdb's <c>-ex</c> beside its <c>-exec</c>, npm's <c>--workspace</c> beside its
    /// <c>--workspaces</c>. Derived from its lists alone, so an option added to a list is read whole with it
    /// (<see cref="Spells"/>). A fixed count of options: constant in the words.
    /// </summary>
    /// <param name="spelt">The name the word spells.</param>
    internal bool SpellsWhole(string spelt) => Spellings.Any(option => Spells(option, spelt));

    /// <summary>
    /// Whether <paramref name="spelt"/> - an option's name as a word spells it, its dashes before it, no <c>=</c> or value
    /// after it - names <paramref name="option"/>, as its row writes it, whole, as the row's program reads its dashes
    /// (<see cref="OneDash"/>): any count of them where it reads its options as nopt does; else as written, a long one of
    /// one dash read with two where it reads one as a long option first, as a word naming it is read
    /// (<see cref="OneDashWord.LongFirst"/>). An option taken with its value glued alone (spelt ending in <c>=</c>) is
    /// spelt by its name before the <c>=</c>; a family (ending in <c>*</c>) or a word of its own (no <c>-</c> before it)
    /// by none.
    /// </summary>
    /// <param name="option">The option, as the row's list writes it.</param>
    /// <param name="spelt">The name the word spells.</param>
    internal bool Spells(string option, string spelt)
    {
        if (option.Length < 2 || option[0] != '-' || option[^1] == '*')
        {
            return false;
        }

        var name = option[^1] == '=' ? option[..^1] : option;

        return OneDash switch
        {
            OneDashWord.AnyDashes => name.AsSpan().TrimStart('-').SequenceEqual(spelt.AsSpan().TrimStart('-')),
            OneDashWord.LongFirst when name.Length > 2 && name[1] != '-' => spelt.Length == name.Length + 1 && spelt[0] == '-' && spelt.AsSpan(1).SequenceEqual(name),
            _ => name == spelt,
        };
    }

    /// <summary>
    /// Where a wrapper runs the command its words name, said, where that is another system than this one which reaches this
    /// machine's files under names of its own, so no place one of that command's words names is told by this machine's
    /// reading of it: wsl's, on a WSL distribution, under <c>/mnt</c>. None where it runs its command here.
    /// </summary>
    public string? Elsewhere { get; init; }

    /// <summary>
    /// Whether the program a wrapper's words name is one of its own - busybox's applet, the package manager corepack
    /// installed - which it runs itself, never a file it finds by that name on its PATH; false where it starts its command
    /// as any process starts one.
    /// </summary>
    public bool RunsItsOwn { get; init; }

    /// <summary>
    /// How it runs its command, or reads the words it is handed, in another directory than the one it starts in, by its docs
    /// (<see cref="ProgramTable.DirectoryOf"/>): env's and git's <c>-C</c>, sudo's <c>-D</c>, pkexec's run in its user's
    /// home. None where it never does.
    /// </summary>
    public DirectoryMoves? Moves { get; init; }

    /// <summary>
    /// How a wrapper hands its command the environment it is given, by its source (<see cref="EnvironmentHanding"/>), read
    /// past it by the one carrying of a place past a wrapper (<see cref="Execution.CommandPlace.Past"/>): kept as it is
    /// given (nohup's, chroot's, <see cref="EnvironmentHanding.Kept"/>), or changed as its own words say (env's <c>-i</c>,
    /// <c>-u</c>, <c>NAME=value</c>). None where it may change it otherwise - sudo's, doas's and pkexec's resets, envdir's
    /// and chpst's files, a package manager's own variables, corepack's <c>.corepack.env</c> - or its source is not read
    /// for it: each variable read past it unread (<see cref="Execution.CommandPlace.Unheard"/>), the cautious side.
    /// </summary>
    public EnvironmentHanding? HandsOn { get; init; }

    /// <summary>
    /// Its options whose value is optional, taken glued alone - after a long one's <c>=</c>, after a short one's letter -
    /// never the next word (getopt's <c>::</c>): nsenter's <c>--wd[=dir]</c>, <c>-w[dir]</c>. None where none is.
    /// </summary>
    public IReadOnlyList<string> Optional { get; init; } = [];

    /// <summary>
    /// Whether its words that assign a variable are its own text, which it expands - a value holding a <c>$</c> code - and
    /// give that variable to every command it runs, read as the table of variables that choose what runs reads it
    /// (<see cref="ProgramVariables"/>): make's <c>NAME=value</c>, so <c>MAKEFLAGS=</c> is read as make reads its options.
    /// </summary>
    public bool Exports { get; init; }

    /// <summary>
    /// How it reads a word of one dash and more than one letter, by its docs (<see cref="OneDashWord"/>): a cluster of its
    /// short options where they say nothing else; one option, whole (ghc's <c>-package</c>, emacs' <c>-nw</c>); or one of its
    /// long options first, spelt with one dash or two and started, else a cluster (gdb's).
    /// </summary>
    public OneDashWord OneDash { get; init; }

    /// <summary>
    /// Its long options that hand it no code and stand in none of its other lists, by its docs, each without its dashes: a
    /// word naming one whole is that option, never a start of another (<see cref="SpellsWhole"/>: git send-email's
    /// <c>--to</c> beside its <c>--to-cmd</c>, npm's <c>--ca</c> beside its <c>--call</c>); and, where it reads a word of
    /// one dash as one of its long options first (<see cref="OneDashWord.LongFirst"/>), a word naming or starting one is
    /// that option, never a cluster of its short options (gdb's <c>-nx</c>, never <c>-n -x</c>).
    /// </summary>
    public IReadOnlyList<string> LongNames { get; init; } = [];

    /// <summary>
    /// For a program that names its command by the first word no option takes (pnpm 11's parse-cli-args, pnpm 12's
    /// parse_boundary.rs), its commands that read options of their own over its universal ones or end its own options, and
    /// its words that, standing there, are read as one of its options or passed over (<see cref="ProgramVerbs"/>, read by
    /// <see cref="ProgramTable.Commanded"/>). None where it names no such command.
    /// </summary>
    public ProgramVerbs? Verbs { get; init; }

    /// <summary>
    /// Its names that run one of its commands (<see cref="Verbs"/>), each with that command, which stands at the name, before
    /// every word of it (<see cref="ProgramTable.Commanded"/>): pnpm's <c>pnpx</c> and <c>pnx</c>, its <c>dlx</c> - pnpm
    /// 11's package installs both as <c>bin/pnpx.mjs</c>, which puts <c>dlx</c> before its words, and pnpm 12's as
    /// launchers that are <c>pnpm dlx</c> (pnpm11/pnpm/package.json and pnpm/npm/pnpm/package.json, <c>bin</c>). Read by any
    /// of them with its version after it or none (<see cref="ProgramTable.IsVersionOf"/>), in any case. None where every
    /// name of it is the program itself.
    /// </summary>
    public IReadOnlyDictionary<string, string> NamedCommands { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Its own options that only ask it what it is, beside the version and the help every program is asked by
    /// (<see cref="Execution.HeavyCommands.OnlyAsks"/>), each by its exact spelling: dotnet's <c>--info</c>, <c>--list-sdks</c> and
    /// <c>--list-runtimes</c>, which say what is installed and run nothing. Each asks the program itself, never one of its
    /// commands, so it is one only where every word the program is given is such a question. None where it has none.
    /// </summary>
    public IReadOnlyList<string> Questions { get; init; } = [];

    /// <summary>
    /// The readings of its words by which a word that hands it code is read wherever it stands, its command untold: its own,
    /// and for each of its commands with shorthands or long names of their own its own with those (<see cref="Verbs"/>,
    /// <see cref="ProgramVerb.Of"/>) - any may be the one, the cautious side: pnpm's <c>-c</c>, its exec's and dlx's alone,
    /// read in every reading. A fixed count: constant in the words.
    /// </summary>
    internal IEnumerable<ProgramRow> Readings
        => Verbs is { } verbs
            ? verbs.Each.Where(verb => verb.Shorthands.Count > 0 || verb.LongNames.Count > 0).Select(verb => verb.Of(this)).Prepend(this)
            : [this];

    /// <summary>
    /// Whether it takes a start of a long option's name as that option (getopt_long, nopt, git's parse-options), or of a
    /// shorthand's (nopt); false for a program that takes a long option by its whole name alone (clap: pnpm 12). Read by
    /// the one check of an abbreviation (<see cref="ProgramTable.Abbreviates"/>) and nopt's reading of a shorthand, and -
    /// read with it false - by whether a word names an option by its whole name.
    /// </summary>
    public bool Abbreviated { get; init; } = true;

    /// <summary>
    /// How another version of the program the harness may meet reads its words, where it reads them otherwise, read beside it
    /// where its words move its command (<see cref="ProgramTable.DirectoryOf"/>): a move either reads is a move, two moves
    /// to different places cannot be told. pnpm 12's reading beside pnpm 11's (<see cref="ProgramTable.PnpmTwelve"/>). None
    /// where every version reads them alike.
    /// </summary>
    public VersionReading? AlsoReadBy { get; init; }

    /// <summary>
    /// The words after which its options end, by its docs, every word after one an operand, none an option that hands it
    /// code: <c>--</c> where its docs say it ends them (emacs', julia's), gdb's <c>--args</c>, erl's <c>-extra</c>. None
    /// where its docs say none: every word read, the cautious side.
    /// </summary>
    public IReadOnlyList<string> EndsOptions { get; init; } = [];

    /// <summary>
    /// How it hands words of its command on to what that command runs, so none of them is its own
    /// (<see cref="ProxiedWords"/>: yarn 1's after its run's script's name), read where its words move its command
    /// (<see cref="ProgramTable.DirectoryOf"/>); none where every word before its options end is its own.
    /// </summary>
    public ProxiedWords? Proxied { get; init; }

    /// <summary>
    /// Its long options that take a value, glued after an <c>=</c> or in the next word, by its docs, each spelt with the dashes
    /// its program reads it with (emacs' <c>-chdir</c> and <c>--chdir</c>), beside the letters of its short ones
    /// (<see cref="ValuedLetters"/>); any other read as taking none. Read where whether a word is the value of the option
    /// before it matters: a word after which its options end ends none where it is one (<see cref="ProgramTable.HandsCode"/>),
    /// and is no operand of a program that reads places by their hosts (<see cref="HostedOperands"/>).
    /// </summary>
    public IReadOnlyList<string> LongValued { get; init; } = [];

    /// <summary>
    /// How it reads its words that name a place on a machine by its host, by its docs (<see cref="HostedOperands"/>): scp's
    /// <c>[user@]host:path</c>, sftp's destination, rsync's <c>host:path</c>, <c>host::module</c> and <c>rsync://</c>, git's
    /// remote addresses (<c>host:repo</c>, <c>ssh://</c>, <c>git://</c>, <c>https://</c>) - a
    /// place on another machine, which names none here and runs nothing here; one whose host is this machine
    /// (<see cref="Platform.MachineNames.Tell(string)"/>), the place its path names here. None where it reads none so: every word
    /// of it a local one.
    /// </summary>
    public HostedReading? Hosted { get; init; }

    /// <summary>
    /// Whether any of its options or subcommands hands it code or a command (<see cref="CodeOptions"/>, <see cref="Commands"/>):
    /// a row whose subcommands are read only for where they stand (gem's) hands none by them.
    /// </summary>
    public bool Coded => CodeOptions.Count > 0 || Commands is { Each.Count: > 0 };

    /// <summary>
    /// What it does with its words, as a refusal says it: the code an inline-code program takes - its options, and the place
    /// it reads code from besides; that a wrapper runs a command its words name, and the code or command its options hand it
    /// besides - or what else they have it do, its code place (xargs' <c>-I</c>), or where else its words are code (wsl's
    /// shell); or the code or command a program that runs one only by its options is handed by them.
    /// </summary>
    public string Said => Role switch
    {
        ProgramRole.Wrapper when Coded => $"runs a command, a package or a program its words name, and {CodePlace ?? "code or a command its options hand it"} ({CodeSaid})",
        ProgramRole.Wrapper when CodePlace is not null => $"runs a command, a package or a program its words name, and {CodePlace}",
        ProgramRole.Wrapper => "runs a command, a package or a program its words name",
        ProgramRole.OptionCode => $"runs code or a command its options hand it ({CodeSaid})",
        _ => "runs code its words hand it (" + string.Join("; ", new[] { Coded ? CodeSaid : null, CodePlace }.OfType<string>()) + ")",
    } + (Exports ? ", or a variable its words assign, which it expands and gives every command it runs"
        : Start is { Pairs: true } ? ", or a variable its words give that command which chooses what it runs"
        : string.Empty);

    /// <summary>
    /// Its code options as said: each as spelt, one that hands code with some values alone with them after it
    /// (<c>--checkpoint-action=exec</c>, <c>-o ProxyCommand|LocalCommand</c>); then each subcommand with its own, or alone
    /// where any word of it may be code - none whose words alone choose what runs, for no option of it hands code.
    /// </summary>
    private string CodeSaid => string.Join(
        ", ",
        new[] { CodeOptions.Count == 0 ? null : string.Join(' ', CodeOptions.Select(Spelt)) }
            .Concat(Commands?.Each.Select(command => command.Options switch
            {
                null => command.Name,
                { Count: 0 } => null,
                { } own => $"{command.Name} {string.Join('|', own.Select(Spelt))}",
            }) ?? [])
            .OfType<string>());

    /// <summary>A code option as said: with the starts of the values alone with which it hands code after it, where it has them.</summary>
    private string Spelt(string option)
        => CodeValues.TryGetValue(option, out var values) ? $"{option}{(option.StartsWith("--", StringComparison.Ordinal) ? '=' : ' ')}{string.Join('|', values)}" : option;
}

/// <summary>
/// The subcommands of a program that run code or a command (<see cref="ProgramRow.Commands"/>), and where its subcommand
/// stands among its words.
/// </summary>
/// <param name="At">Where its subcommand stands among its name and its words, by the one grammar of its own options; -1 where none does.</param>
/// <param name="Each">Its subcommands that run code or a command.</param>
internal sealed record CodeCommands(Func<IReadOnlyList<string>, int> At, IReadOnlyList<CodeCommand> Each)
{
    /// <summary>The subcommand named <paramref name="word"/>; none where it names none of them.</summary>
    /// <param name="word">The word that stands as the subcommand.</param>
    public CodeCommand? Named(string word) => Each.FirstOrDefault(command => command.Name == word);
}

/// <summary>A subcommand that runs code or a command, or whose words choose what runs (<see cref="CodeCommands"/>).</summary>
/// <param name="Name">The subcommand's name.</param>
/// <param name="Options">
/// Its options that hand it code or a command - a word of its own with no <c>-</c> before it among them, an action it runs
/// code as (<c>submodule foreach</c>); none where any word of it may be code; empty where none does, its words choosing what
/// runs alone (<see cref="Words"/>, <see cref="Choosing"/>).
/// </param>
internal sealed record CodeCommand(string Name, IReadOnlyList<string>? Options)
{
    /// <summary>How it reads its words that are no option (<see cref="CommandWords"/>): as operands, or as what chooses what it runs.</summary>
    public CommandWords Words { get; init; }

    /// <summary>
    /// Its options whose value, in the next word, names what it runs, by its docs: git's merge strategy, whose
    /// <c>git-merge-&lt;strategy&gt;</c> it finds and runs where it holds none of that name, and its difftool's and
    /// mergetool's tool. A person's value there is the person's choice; nobody else's stands there (<see cref="ProgramTable.SyntaxAt"/>).
    /// </summary>
    public IReadOnlyList<string> Choosing { get; init; } = [];
}

/// <summary>
/// The commands of a program that names its command by the first word no option takes (<see cref="ProgramRow.Verbs"/>,
/// read by <see cref="ProgramTable.Commanded"/>: pnpm 11's parse-cli-args, which reads a command's words with
/// <c>{ ...universalShorthands, ...shorthandsByCommandName[command] }</c> and its types over the universal ones, and pnpm
/// 12's parse_boundary.rs).
/// </summary>
/// <param name="Each">Its commands that read options of their own or end its own options.</param>
/// <param name="Aliases">
/// Its words that, standing as its command, are read as one of its options, each with that option, the word after them its
/// command: pnpm's <c>recursive</c>, <c>multi</c> and <c>m</c>, its <c>-r</c> (RECURSIVE_CMDS, COMMAND_PREFIXES).
/// </param>
internal sealed record ProgramVerbs(IReadOnlyList<ProgramVerb> Each, IReadOnlyDictionary<string, string> Aliases)
{
    /// <summary>
    /// Its words that, standing as its command, it passes over, the word after them its command: pnpm's <c>pm</c>
    /// (pnpm 11's parseCliArgs.ts stripPreCommandPrefixes, pnpm 12's PreCommandPrefixes). None where none does.
    /// </summary>
    public IReadOnlyList<string> Prefixes { get; init; } = [];

    /// <summary>
    /// Whether, where no word before its separator stands as its command, it reads the first word after one there - its
    /// options ended - as nopt's remain[0] is (pnpm 11's index.ts resolveCommand): <c>pnpm -- recursive test</c> runs its
    /// test in each workspace package. False where no command is read past it (pnpm 12's command_boundary).
    /// </summary>
    public bool PastSeparator { get; init; }

    /// <summary>The command <paramref name="word"/> names, standing as its command; none where it names none of them, read to its last word.</summary>
    /// <param name="word">The word standing as its command.</param>
    internal ProgramVerb? Named(string word) => Each.FirstOrDefault(verb => verb.Names.Contains(word, StringComparer.Ordinal));
}

/// <summary>A command of a program that names its command by the first word no option takes (<see cref="ProgramVerbs"/>).</summary>
/// <param name="Names">The words naming it (its commandNames).</param>
/// <param name="Shorthands">Its own shorthands, each with the words nopt expands it to, over the program's.</param>
/// <param name="LongNames">Its own long options, each without its dashes, read whole before a start of the program's (add's <c>--workspace</c>, never <c>--workspace-root</c>).</param>
internal sealed record ProgramVerb(IReadOnlyList<string> Names, IReadOnlyDictionary<string, string> Shorthands, IReadOnlyList<string> LongNames)
{
    /// <summary>Where the program's own options end when it stands as its command (<see cref="VerbEnds"/>); read to its last word by default.</summary>
    public VerbEnds Ends { get; init; }

    /// <summary>A command named <paramref name="names"/> with no options of its own, ending the program's at <paramref name="ends"/>.</summary>
    /// <param name="ends">Where the program's own options end.</param>
    /// <param name="names">The words naming it.</param>
    public static ProgramVerb Ending(VerbEnds ends, params IReadOnlyList<string> names)
        => new(names, new Dictionary<string, string>(StringComparer.Ordinal), []) { Ends = ends };

    /// <summary>
    /// <paramref name="reading"/>, a reading of the program's words, with this command's shorthands over its own and this
    /// command's long names beside its own, as the command reads the program's words. A fixed count: constant in the words.
    /// </summary>
    /// <param name="reading">The reading the command's own are read over.</param>
    internal ProgramRow Of(ProgramRow reading)
    {
        var shorthands = new Dictionary<string, string>(reading.Shorthands, StringComparer.Ordinal);

        foreach (var (name, expanded) in Shorthands)
        {
            shorthands[name] = expanded;
        }

        return reading with { Shorthands = shorthands, LongNames = [.. reading.LongNames, .. LongNames] };
    }
}

/// <summary>Where a program's own options end when a command stands as its command (<see cref="ProgramVerb.Ends"/>), every word from there on the command's.</summary>
internal enum VerbEnds
{
    /// <summary>Nowhere before its last word: the command reads the program's options among its own (pnpm's add, install).</summary>
    OptionsRead,

    /// <summary>At the command: pnpm 11's create, exec and test (escapeArgs), pnpm 12's test, start and stop (SCRIPT_SHORTCUTS).</summary>
    AtCommand,

    /// <summary>
    /// At the name of what it runs, the first word after it no option takes: pnpm's run and dlx (pnpm 11's getEscapeArgs,
    /// SPECIALLY_ESCAPED_CMDS), pnpm 12's run, exec, dlx and create (COMMANDS_TAKING_A_FOREIGN_COMMAND_LINE).
    /// </summary>
    AtName,

    /// <summary>
    /// Nowhere: the name of what it runs, the first word after it no option takes, is passed over, and the word after that
    /// stands as the program's command again, its words the program's own - pnpm's with, whose version names the pnpm it
    /// starts, given the words after the version, which reads them as its own (pnpm 11's with.ts spawnPnpm, pnpm 12's
    /// cli_args/with.rs spawn_pnpm), and whose <c>current</c> runs them in this one (stripPreCommandPrefixes,
    /// PreCommandPrefixes).
    /// </summary>
    Resumes,
}

/// <summary>
/// How a program hands words of its command on to what its command runs, as the words of that, never its own
/// (<see cref="ProgramRow.Proxied"/>): yarn 1's run, whose words after its script's name are the script's.
/// </summary>
/// <param name="Kept">
/// Its commands that hand on their words, each with how many of the words right after it stay its own, whatever they are -
/// the script's name of its run.
/// </param>
/// <param name="Commands">Its own commands.</param>
/// <param name="Otherwise">
/// The command of <paramref name="Kept"/> it runs a word none of <paramref name="Commands"/> is as, that word put back as the
/// first of the words that command keeps: yarn 1's run, whose script's name it then is.
/// </param>
/// <param name="Binding">Its own options that take the word after them for their value, read where it finds its command.</param>
/// <param name="Into">Its option that, right after the words its command keeps, stays its own with its value.</param>
/// <exception cref="ArgumentException">Where <paramref name="Otherwise"/> is no command of <paramref name="Kept"/>.</exception>
internal sealed record ProxiedWords(IReadOnlyDictionary<string, int> Kept, IReadOnlySet<string> Commands, string Otherwise, IReadOnlyList<string> Binding, string Into)
{
    /// <summary>
    /// Its commands that hand on their words, each with how many of the words right after it stay its own; set where it is
    /// made alone, so <see cref="Otherwise"/> stays one of them.
    /// </summary>
    public IReadOnlyDictionary<string, int> Kept { get; } = Kept;

    /// <summary>
    /// The command of <see cref="Kept"/> it runs a word none of <see cref="Commands"/> is as, held to be one of them where it
    /// is made, so <see cref="OwnUntil"/> finds how many words it keeps for any word; set there alone.
    /// </summary>
    public string Otherwise { get; } = Kept.ContainsKey(Otherwise)
        ? Otherwise
        : throw new ArgumentException(
            $"'{Otherwise}', the command a word none of its own commands is runs as, is none of those that hand words on: "
                + $"{string.Join(", ", Kept.Keys.Select(command => $"'{command}'"))}.",
            nameof(Otherwise));

    /// <summary>
    /// The index among <paramref name="words"/> - the program's name and its words - of the first that is surely not its
    /// own, for it hands it on: its count where every one is - given a <c>--</c>, or no command, or a command of its own
    /// that hands nothing on. A word read so is the cautious side: a setting of its files that moves it stands over it
    /// (<see cref="Execution.CommandPlace.Configured"/>), and its script reads it among its words. Each word up to its
    /// command looked at once, and a <c>--</c> told by the list that holds them (<see cref="WordsAfter.Ended"/>), so the words
    /// a line of scripts hands on, each handed the last's and more, cost nothing here.
    /// </summary>
    /// <param name="words">The program's name and its words.</param>
    public int OwnUntil(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        if (words.Ended(1) < words.Count)
        {
            return words.Count;
        }

        var command = -1;

        for (var at = 1; at < words.Count && command < 0; at++)
        {
            Work.Step();

            if (Free(at))
            {
                command = at;
            }
        }

        if (command < 0)
        {
            return words.Count;
        }

        // A word none of its commands is is put back as the first of the words the command it runs it as keeps.
        var (from, left) = Kept.TryGetValue(words[command], out var kept) ? (command + 1, kept)
            : Commands.Contains(words[command]) ? (words.Count, 0)
            : (command, Kept[Otherwise]);

        var until = Math.Min(from + left, words.Count);

        return until < words.Count && words[until] == Into ? Math.Min(until + 2, words.Count) : until;

        // A word that is no option, nor the value of an option of its own before it.
        bool Free(int at) => !words[at].StartsWith('-') && !Binding.Contains(words[at - 1], StringComparer.Ordinal);
    }
}

/// <summary>
/// How another version of a program reads its words, where it reads them otherwise than the program's row does
/// (<see cref="ProgramRow.AlsoReadBy"/>, read by <see cref="ProgramTable.DirectoryOf"/> alone): what reads where its
/// words move its command - its grammar of options and its move - over the row's own names and lists of options.
/// </summary>
/// <param name="Moves">How it moves its command (<see cref="ProgramRow.Moves"/>).</param>
internal sealed record VersionReading(DirectoryMoves Moves)
{
    /// <summary>How it reads a word of one dash (<see cref="ProgramRow.OneDash"/>).</summary>
    public OneDashWord OneDash { get; init; }

    /// <summary>Whether it takes a start of a long option's name as that option (<see cref="ProgramRow.Abbreviated"/>).</summary>
    public bool Abbreviated { get; init; } = true;

    /// <summary>The letters of its short options that take a value (<see cref="ProgramRow.ValuedLetters"/>).</summary>
    public string ValuedLetters { get; init; } = string.Empty;

    /// <summary>Its options among its move's lists that take no value (<see cref="ProgramRow.Flags"/>).</summary>
    public IReadOnlyList<string> Flags { get; init; } = [];

    /// <summary>Its shorthands, where it reads its options as nopt does (<see cref="ProgramRow.Shorthands"/>).</summary>
    public IReadOnlyDictionary<string, string> Shorthands { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Its commands, where it names one by the first word no option takes (<see cref="ProgramRow.Verbs"/>).</summary>
    public ProgramVerbs? Verbs { get; init; }

    /// <summary><paramref name="row"/> as this version reads its words: its own grammar and move over the row's names and lists.</summary>
    /// <param name="row">The program's row.</param>
    internal ProgramRow Of(ProgramRow row)
        => row with
        {
            OneDash = OneDash,
            Abbreviated = Abbreviated,
            ValuedLetters = ValuedLetters,
            Flags = Flags,
            Shorthands = Shorthands,
            Verbs = Verbs,
            Moves = Moves,
            AlsoReadBy = null,
        };
}

/// <summary>How a subcommand reads its words that are no option (<see cref="CodeCommand.Words"/>), by its docs.</summary>
internal enum CommandWords
{
    /// <summary>As operands: none chooses what it runs.</summary>
    Operands,

    /// <summary>
    /// Its first word that is no option names an action of its own, each of its code options with no <c>-</c> before it one
    /// it runs code as: git's <c>submodule</c> (<c>foreach</c>), <c>bisect</c> (<c>run</c>) and <c>hook</c> (<c>run</c>).
    /// </summary>
    Action,

    /// <summary>
    /// Any of its words may choose what runs, where its own options and actions leave it, which no row reads: git's
    /// <c>config</c>, whose key names a setting, some of them commands git runs later (<c>core.sshCommand</c>,
    /// <c>core.fsmonitor</c>, <c>alias.*</c>).
    /// </summary>
    Chosen,
}

/// <summary>
/// The places among a program's words where it reads a word as its own syntax, which chooses what it does
/// (<see cref="ProgramTable.SyntaxAt"/>): a value standing at one chooses it, and a person's word there runs code where
/// the place's reading says so.
/// </summary>
internal sealed class SyntaxPlaces
{
    /// <summary>Each place, by its index, with whether a word standing there runs code or a command.</summary>
    private readonly Dictionary<int, Func<string, bool>> _places = [];

    /// <summary>The index of the last of them; -1 where there is none.</summary>
    public int Last { get; private set; } = -1;

    /// <summary>Whether the word at <paramref name="index"/> stands at one of them.</summary>
    /// <param name="index">The word's index among the program's name and its words.</param>
    public bool At(int index) => _places.ContainsKey(index);

    /// <summary>Whether <paramref name="word"/>, standing at <paramref name="index"/>, runs code or a command by what it chooses there.</summary>
    /// <param name="index">The word's index among the program's name and its words.</param>
    /// <param name="word">The word that stands there.</param>
    public bool RunsCodeAt(int index, string word) => _places.TryGetValue(index, out var runs) && runs(word);

    /// <summary>The same places, read from some of the program's words alone, each said by where it stands among all of them.</summary>
    /// <param name="left">The index among all the program's words of each word they were read from, in turn.</param>
    internal SyntaxPlaces Among(IReadOnlyList<int> left)
    {
        ArgumentNullException.ThrowIfNull(left);

        var places = new SyntaxPlaces();

        foreach (var (index, runs) in _places)
        {
            places.Add(left[index], runs);
        }

        return places;
    }

    /// <summary>Holds the place at <paramref name="index"/>, with whether a word standing there runs code.</summary>
    internal void Add(int index, Func<string, bool> runs)
    {
        _places[index] = runs;
        Last = Math.Max(Last, index);
    }
}

/// <summary>
/// Where a wrapper's command begins among its words, by its row alone: its options, each by its exact spelling - a cluster
/// of short ones, the last of which may take a value glued to it or the next word; a long one whole, its value after an
/// <c>=</c> or the next word, or, for one that takes a value only glued, after an <c>=</c> alone - then a <c>--</c> where it
/// reads one, then its variables (<c>NAME=value</c>) where it takes them, then its operands, then its command; or, where it
/// names marker words, its command begins after its one marker. A word it does not name leaves where its command begins
/// untold.
/// </summary>
/// <param name="ShortValued">The letters of its short options that take a value.</param>
/// <param name="LongValued">Its long options that take a value, glued after an <c>=</c> or the next word.</param>
/// <param name="ShortFlags">The letters of its short options that take none.</param>
/// <param name="LongFlags">Its long options that take none, a lone <c>-</c> among them where it reads that as an option of its own (env's).</param>
/// <param name="LongGlued">Its long options that take a value after an <c>=</c> alone; a word of one of these whole is a flag only where it is among <paramref name="LongFlags"/>.</param>
/// <param name="Operands">How many words that are no option stand between its options and its command: timeout's duration, chroot's root.</param>
/// <param name="Pairs">
/// Whether the <c>NAME=value</c> words after its options are the variables it gives its command, each read as the table of
/// variables that choose what runs reads it (<see cref="ProgramVariables"/>).
/// </param>
/// <param name="Markers">The words after which its command begins, where it runs one there alone (find's <c>-exec</c>); none where its options end where it begins.</param>
/// <param name="DoubleDash">Whether a <c>--</c> ends its options.</param>
/// <param name="Exec">Its options after which its command begins at once, run as written, with no shell (wsl's <c>-e</c>, <c>--exec</c>); none where it takes none.</param>
/// <param name="Shell">
/// Whether the words after its options, where none of <paramref name="Exec"/> stands before them, are one command line its
/// shell reads (wsl's distribution's default shell), a <c>--</c> handing that shell the rest as it is - code no row reads.
/// </param>
/// <param name="Alone">Its commands of its own that, standing first, run no command (wsl's <c>--shutdown</c>, <c>--list</c>); none where it has none.</param>
/// <param name="Instead">
/// Its commands of its own that, standing first, run the program their one operand names given the words here in the
/// place of those after it (corepack's <c>use</c>: the package manager it names, with its <c>install</c>), its words read as
/// its parser reads them (<see cref="ProgramTable.DirectoryOf"/>); none where it has none.
/// </param>
/// <param name="Unnamed">
/// Its commands of its own that, standing first, run a program none of its words names (corepack's <c>up</c>: the
/// install of the manager its project names) - code no reading tells; none where it has none.
/// </param>
/// <param name="Separated">
/// Whether its parser passes a <c>--</c> standing first over, its options ended, and reads the word after it as a command
/// of its own (<see cref="Alone"/>, <see cref="Unnamed"/>, <see cref="Instead"/>), anything else after it unread: corepack's
/// clipanion 3.2.1, by its state machine (sources/core.ts).
/// </param>
internal sealed record WrappedStart(
    string ShortValued,
    IReadOnlyList<string> LongValued,
    string ShortFlags,
    IReadOnlyList<string> LongFlags,
    IReadOnlyList<string>? LongGlued = null,
    int Operands = 0,
    bool Pairs = false,
    IReadOnlyList<string>? Markers = null,
    bool DoubleDash = true,
    IReadOnlyList<string>? Exec = null,
    bool Shell = false,
    IReadOnlyList<string>? Alone = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Instead = null,
    IReadOnlyList<string>? Unnamed = null,
    bool Separated = false)
{
    /// <summary>Its long options that take a value after an <c>=</c> alone.</summary>
    public IReadOnlyList<string> LongGlued { get; } = LongGlued ?? [];

    /// <summary>Its options after which its command begins at once, run as written.</summary>
    public IReadOnlyList<string> Exec { get; } = Exec ?? [];

    /// <summary>Its commands of its own that, standing first, run no command.</summary>
    public IReadOnlyList<string> Alone { get; } = Alone ?? [];

    /// <summary>Its commands of its own that, standing first, run the program their one operand names given these words in the place of those after it.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Instead { get; } = Instead ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>Its commands of its own that, standing first, run a program none of its words names.</summary>
    public IReadOnlyList<string> Unnamed { get; } = Unnamed ?? [];
}

/// <summary>
/// Where a wrapper's command begins (<see cref="ProgramTable.DirectoryOf"/>, its <c>begins</c>): read, at a word or at none
/// where it runs no command; or unread, where what it runs cannot be told - code, where a word of its own hands it code or
/// a command. Made by its makers alone - <see cref="Unread"/>, <see cref="Code"/>, <see cref="None"/>, <see cref="At"/>,
/// then <see cref="Moving"/> - so a start that is unread, or runs no command, never carries a begin, a move or an
/// environment.
/// </summary>
internal readonly record struct CommandStart
{
    private CommandStart(bool read, CommandBegin? begin, string? handing)
    {
        Read = read;
        Begin = begin;
        Handing = handing;
    }

    /// <summary>Whether its row read where its command begins.</summary>
    public bool Read { get; }

    /// <summary>Where its command begins among its words, and the words it is given there; none where it runs no command or this is unread.</summary>
    public CommandBegin? Begin { get; }

    /// <summary>The word of its own that hands it code or a command (env's <c>-S</c>); none where none does.</summary>
    public string? Handing { get; }

    /// <summary>
    /// The directory its command runs in, where the wrapper's own words move it (<see cref="ProgramRow.Moves"/>); none where
    /// it runs it in its own.
    /// </summary>
    public DirectoryMoved? Moved { get; private init; }

    /// <summary>
    /// The environment the wrapper's own words hand its command, where its row reads them so (<see cref="ProgramRow.HandsOn"/>:
    /// env's); none where its row does not (<see cref="Execution.CommandPlace.Past"/>).
    /// </summary>
    public HandedEnvironment? Handed { get; private init; }

    /// <summary>The index of its command's first word among its words; none where it runs no command or this is unread.</summary>
    public int? Index => Begin?.Index;

    /// <summary>
    /// Whether its command is given words of the wrapper's own (<see cref="CommandBegin.Then"/>: corepack's <c>use</c>), so
    /// no word written on the line reaches it.
    /// </summary>
    public bool Worded => Begin is { Then: not null };

    /// <summary>Where its command begins cannot be told.</summary>
    public static CommandStart Unread => new(false, null, null);

    /// <summary>A word of its own, <paramref name="word"/>, hands it code or a command, which cannot be told.</summary>
    /// <param name="word">The word that hands it.</param>
    public static CommandStart Code(string word) => new(false, null, word);

    /// <summary>It runs no command.</summary>
    public static CommandStart None => new(true, null, null);

    /// <summary>Its command begins at the word <paramref name="index"/>, given <paramref name="then"/> in the place of the words after it where any is.</summary>
    /// <param name="index">The index of its command's first word.</param>
    /// <param name="then">The words its command is given after its first in the place of those after it (<see cref="CommandBegin.Then"/>); none where it is given those.</param>
    public static CommandStart At(int index, IReadOnlyList<string>? then = null) => new(true, new CommandBegin(index, then), null);

    /// <summary>
    /// This start with the directory its command runs in, <paramref name="moved"/>, and the environment it is handed,
    /// <paramref name="handed"/>, as the wrapper's own words say them; as it is where its command begins at no word.
    /// </summary>
    /// <param name="moved">The directory the wrapper's words move its command to; none where they move it nowhere.</param>
    /// <param name="handed">The environment the wrapper's words hand its command; none where its row does not read them so.</param>
    public CommandStart Moving(DirectoryMoved? moved, HandedEnvironment? handed)
        => Begin is null ? this : this with { Moved = moved, Handed = handed };

    /// <summary>
    /// The words of <paramref name="line"/>, where the wrapper stands at <paramref name="at"/>, as its command is run: those
    /// up to its command's first, then the words it is given in the place of those after it (<see cref="CommandBegin.Then"/>);
    /// the line as it is where it is given its own. The one splicing of them, which every reader of the command reads.
    /// </summary>
    /// <param name="line">The words the wrapper stands among.</param>
    /// <param name="at">Where the wrapper's name stands among them.</param>
    public IReadOnlyList<string> Line(IReadOnlyList<string> line, int at)
        => Begin is { Then: { } then } begin ? [.. line.Take(at + begin.Index + 1), .. then] : line;
}

/// <summary>
/// Where a wrapper's command begins among its words (<see cref="CommandStart.Begin"/>), with the words it is given in the
/// place of those after its first where its wrapper gives them - carried by where it begins alone, so a start that runs no
/// command, or is unread, carries none.
/// </summary>
/// <param name="Index">The index of its command's first word among the wrapper's name and its words.</param>
/// <param name="Then">
/// The words its command is given after its first in the place of those the wrapper's words hold after it
/// (<see cref="WrappedStart.Instead"/>: corepack's <c>use pnpm</c> runs <c>pnpm install</c>), which every reader of the
/// command reads in their place (<see cref="CommandStart.Line"/>); none where it is given those words.
/// </param>
internal readonly record struct CommandBegin(int Index, IReadOnlyList<string>? Then = null);

/// <summary>
/// How a wrapper changes the environment it hands its command by its own words, by its source
/// (<see cref="ProgramRow.HandsOn"/>): its options that clear it, those that unset the variable their value names, and
/// whether its words that assign a variable before its command set it - env's, as coreutils' and FreeBSD's env apply them.
/// <see cref="Kept"/> where none does, so it hands on the one it is given.
/// </summary>
/// <param name="Clearing">Its options that clear it, so its command starts with the variables its words assign alone (env's <c>-i</c> and its lone <c>-</c>).</param>
/// <param name="Unsetting">Its options whose value names a variable its command starts without (env's <c>-u</c>).</param>
/// <param name="Assigning">Whether each of its words that assigns a variable before its command sets it for its command (<see cref="WrappedStart.Pairs"/>: env's <c>NAME=value</c>).</param>
internal sealed record EnvironmentHanding(IReadOnlyList<string> Clearing, IReadOnlyList<string> Unsetting, bool Assigning)
{
    /// <summary>It hands its command the environment it is given, whatever its words.</summary>
    public static EnvironmentHanding Kept { get; } = new([], [], Assigning: false);

    /// <summary>
    /// The same, where a word of it may start its command as another account than its own (chroot's <c>--userspec</c>,
    /// unshare's <c>--map-root-user</c> and <c>--setuid</c>), whose home no reading here tells
    /// (<see cref="Execution.CommandPlace.AccountHome"/>).
    /// </summary>
    public static EnvironmentHanding KeptByAnyAccount { get; } = Kept with { AnyAccount = true };

    /// <summary>Whether a word of it may start its command as another account, though it hands it the environment it is given.</summary>
    public bool AnyAccount { get; private init; }

    /// <summary>
    /// Its options whose value is the PATH it looks its command's program up on by its name (the BSD env's <c>-P</c>), in the
    /// place of the one it hands its command, which what that program starts by a name is looked up on all the same; none
    /// where none does.
    /// </summary>
    public IReadOnlyList<string> Searching { get; init; } = [];

    /// <summary>Whether none of its words changes the environment it hands on.</summary>
    public bool Keeps => Clearing.Count == 0 && Unsetting.Count == 0 && !Assigning;
}

/// <summary>
/// The environment a wrapper's own words hand its command (<see cref="CommandStart.Handed"/>), by its row's reading of them
/// (<see cref="EnvironmentHanding"/>), applied as env applies them (<see cref="Execution.CommandPlace.Past"/>): cleared
/// where one of them clears it, else each variable they unset removed, then each they assign set in their order, the last
/// of a name winning.
/// </summary>
/// <param name="Cleared">Whether its words clear the environment it is given.</param>
/// <param name="Unset">The variables its words unset.</param>
/// <param name="Set">The variables its words assign, in their order, with their values.</param>
internal sealed record HandedEnvironment(bool Cleared, IReadOnlyList<string> Unset, IReadOnlyList<KeyValuePair<string, string>> Set)
{
    /// <summary>
    /// The PATH its words have its command's program looked up on by its name, in the place of the one they hand it
    /// (<see cref="EnvironmentHanding.Searching"/>); none where they name none.
    /// </summary>
    public string? Searched { get; init; }
}

/// <summary>
/// The operands of a program's words, and the values the options read are given, by its row's reading of its options
/// (<see cref="ProgramTable.Operands"/>).
/// </summary>
/// <param name="Indexes">Where each operand stands among the program's name and its words.</param>
/// <param name="Values">Each value an option read is given, with where it stands: the option's own word where glued to it.</param>
internal sealed record ProgramOperands(IReadOnlyList<int> Indexes, IReadOnlyList<(int Index, string Value)> Values);

/// <summary>
/// How a program runs its command, or reads the words it is handed, in another directory than the one it starts in, by its
/// docs (<see cref="ProgramRow.Moves"/>, read by <see cref="ProgramTable.DirectoryOf"/>).
/// </summary>
/// <param name="Options">
/// Its options whose value names that directory, read from the one it starts in (env's <c>-C</c> and <c>--chdir</c>, sudo's
/// <c>-D</c>, git's <c>-C</c>); none where none does.
/// </param>
internal sealed record DirectoryMoves(IReadOnlyList<string> Options)
{
    /// <summary>
    /// Whether each value of its options is read from the directory the one before names, as each moves it in turn (git's,
    /// make's and tar's <c>-C</c>); else the last names it, each read from where it starts (env's, sudo's).
    /// </summary>
    public bool Joined { get; init; }

    /// <summary>
    /// Where it runs its command in a directory none of its words names, or in one a word names that its row does not read
    /// (cmake's <c>-E chdir</c>, npm's <c>-g</c>), which cannot be told (<see cref="DirectoryUntold"/>): whatever its words
    /// but one keeping it, pkexec's in the home of the user it runs it as; or after one of its words that makes it so,
    /// sudo's <c>-R</c>, find's <c>-execdir</c>. None where it never does.
    /// </summary>
    public DirectoryUntold? Untold { get; init; }

    /// <summary>
    /// Its options whose value names the directory under a name its parser yields to one of <see cref="Options"/>: read
    /// where none of those gives one, whatever their order - pnpm's <c>--prefix</c>, npm's name for its <c>--dir</c>, which
    /// pnpm renames <c>--dir</c> only where no <c>--dir</c> is given. The last of them names it. None where none does.
    /// </summary>
    public IReadOnlyList<string> Yielding { get; init; } = [];

    /// <summary>
    /// Whether its words must name one directory alone where they name any, by <see cref="Options"/>, their spellings as
    /// settings (<see cref="SpeltAsSettings"/>) and <see cref="Yielding"/>: any two values naming different directories,
    /// whatever their options or order, make where it runs its command untold - pnpm, whose options name it under keys
    /// (<c>dir</c>, <c>config.dir</c>, <c>prefix</c>) pnpm 11 picks among by the order of each key's first word, not of its
    /// words (parse-cli-args' normalizeOptions and applyRenamedOptions), and pnpm 12 refuses twice; and a program that hands
    /// the rest of its words to what it runs, from a place its row does not read, so the last may be that one's (uv's
    /// <c>--directory a run x --directory b</c>). False where the last value names it.
    /// </summary>
    public bool Agreeing { get; init; }

    /// <summary>
    /// Its options whose value names a file in the directory, which is that file's, or the directory itself: read where none
    /// of <see cref="Options"/> and <see cref="Yielding"/> gives one, whatever their order, any two naming different ones
    /// untold - mvn's <c>-f</c>, its project's pom or that one's directory, and jest's <c>--config</c>, beside its
    /// <c>--rootDir</c>. Which of the two it names only what stands there tells (<see cref="DirectoryMoved.ByFile"/>). None
    /// where none does.
    /// </summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>
    /// How it finds the directory it reads its words in where none of them names it, from where it starts up (jest's, by its
    /// configuration): read there and where it starts (<see cref="Execution.CommandPlace.PlacedFrom"/>).
    /// None where it reads them where it starts.
    /// </summary>
    public ProjectWalk? Found { get; init; }

    /// <summary>
    /// Whether the program moves itself to the directory its values name before it reads any other word of its own, so each
    /// of its words - but those values, each read from the directory before it - is read there alone, as the program reads
    /// it (pnpm's <c>--dir</c>: run as if pnpm was started there), its settings and the check of its project read there
    /// alone too (<see cref="DirectoryMoved.Command"/>) - as its docs say of each: git's, make's, go's, cargo's, gem's and
    /// bun's <c>-C</c> or <c>--cwd</c>, uv's <c>--directory</c>, poetry's <c>-C</c> and composer's <c>-d</c>. False where
    /// its docs say no such thing - npm's <c>--prefix</c>, yarn's <c>--cwd</c>, whose <c>.yarnrc</c> it reads where it
    /// starts, tar's <c>-C</c>, which moves only the words after it - or where the row cannot tell its own words from those
    /// of a command it hands on: its words read there and where it starts, the cautious side.
    /// </summary>
    public bool Itself { get; init; }

    /// <summary>
    /// The subcommands of its row's (<see cref="ProgramRow.Commands"/>) whose own options move it as these do, read past
    /// them too - gem's build and rebuild, whose <c>-C</c> its global one is too (RubyGems' command reference); before its
    /// subcommand alone where it is none of them, and wherever where the row names no subcommand. Where some are named, the
    /// value past the subcommand is read from the directory the value before it names, the last on each side standing, as
    /// gem's build changes directory from where its global <c>-C</c> moved it (build_command.rb).
    /// </summary>
    public IReadOnlyList<string> PastCommands { get; init; } = [];

    /// <summary>
    /// The words its program takes out of its own, wherever they stand, before it reads any of them, so none is its command
    /// nor an option's value: gem's <c>--debug</c>, <c>--backtrace</c> and <c>--traceback</c>. None where it takes none out.
    /// </summary>
    public IReadOnlyList<string> TakenOut { get; init; } = [];

    /// <summary>The word from the first of which on its program takes every word out so: gem's <c>--</c>. None where it has none.</summary>
    public string? Cut { get; init; }

    /// <summary>
    /// The spelling under which the program reads a long option of its move as a setting of that name, which is that
    /// option: pnpm 11's <c>--config.</c> - its parse-cli-args turns <c>--config.dir</c> into <c>dir</c> after renaming
    /// <c>prefix</c> (normalizeOptions), so <c>--config.prefix</c> into nothing that moves it (<see cref="AsSettings()"/>).
    /// None where none does.
    /// </summary>
    public string? SpeltAsSettings { get; init; }

    /// <summary>
    /// Its long options - of <see cref="Options"/> and of its <see cref="Untold"/>'s <see cref="DirectoryUntold.By"/> and
    /// <see cref="DirectoryUntold.Chosen"/>, not of <see cref="Yielding"/>, which its parser renames before - as
    /// <see cref="SpeltAsSettings"/> spells them, each with the option it is (pnpm's <c>--config.dir</c>, its <c>--dir</c>).
    /// Derived from those lists alone, so an option added to one is read so with it. None where it has no such spelling.
    /// </summary>
    public IReadOnlyDictionary<string, string> AsSettings()
        => SpeltAsSettings is { } spelling
            ? Options.Concat(Untold?.By ?? []).Concat(Untold?.Chosen ?? [])
                .Where(option => option.Length > 2 && option.StartsWith("--", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(option => spelling + option[2..], option => option, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Its options whose value names a directory it makes its command's home - a place the command writes, and runs in
    /// where its start lies under the home that one hides - read as its other options are, the last naming it, from where
    /// it starts whatever its other words move (firejail's <c>--private=dir</c>). None where none does.
    /// </summary>
    public IReadOnlyList<string> Homes { get; init; } = [];

    /// <summary>
    /// Its options after which it runs its command in the home of the account that starts it, where none of its options
    /// names the directory (run0's <c>--empower</c> and <c>--area=</c>, run0(1)). None where none does.
    /// </summary>
    public IReadOnlyList<string> InAccountHome { get; init; } = [];

    /// <summary>
    /// The directory its docs say it runs its command in where none of its options names one (daemonize's <c>/</c>,
    /// daemonize(1)), read as a value naming it; none where it runs it where it starts.
    /// </summary>
    public string? Default { get; init; }

    /// <summary>
    /// How it runs some of its commands in each package of a workspace it finds above the directory it reads its words in,
    /// where none of its words asks it to (pnpm's install, <see cref="WorkspaceRecursion"/>): which only the tree tells
    /// (<see cref="Execution.CommandPlace.Sought"/>). None where it never does.
    /// </summary>
    public WorkspaceRecursion? Workspace { get; init; }

    /// <summary>
    /// Its options of these that the environment gives it too, by the variables that do, beside its words (npm's
    /// <c>npm_config_global</c>, pnpm's <c>PNPM_CONFIG_DIR</c>, uv's <c>UV_WORKING_DIR</c> and <c>UV_WORKING_DIRECTORY</c>): one that says it as its option would moves it
    /// (<see cref="MovedBy"/>), which only where it starts tells (<see cref="Execution.CommandPlace.Placed"/>) - but one
    /// of the options that choose its workspace's packages (<see cref="Selecting"/>: npm's <c>npm_config_workspaces</c>),
    /// read into what chooses them. None where no variable moves it.
    /// </summary>
    public IReadOnlyList<OptionVariable> Variables { get; init; } = [];

    /// <summary>
    /// The settings files of its project that give it some of its options too, after its words and its variables (npm's
    /// <c>.npmrc</c>, yarn 1's <c>.yarnrc</c>, pnpm's <c>pnpm-workspace.yaml</c>): what one there says of its move only where
    /// it starts tells (<see cref="Execution.CommandPlace.Configured"/>). None where no file moves it.
    /// </summary>
    public SettingsFiles? Settings { get; init; }

    /// <summary>
    /// Its options that choose the packages of the workspace it runs its command in (<see cref="WorkspaceSelection"/>: npm's
    /// <c>--workspace</c>, <c>--workspaces</c> and <c>--include-workspace-root</c>), read where any word, variable or
    /// setting gives one (<see cref="DirectoryMoved.Selected"/>) and chosen by the one reading of which packages they are,
    /// where the tree tells it (<see cref="Testing.Shards.NpmWorkspaces"/>). None where it has none.
    /// </summary>
    public WorkspaceSelection? Selecting { get; init; }

    /// <summary>
    /// Whether <paramref name="option"/> given <paramref name="value"/> by a variable (<see cref="Variables"/>) or by a
    /// setting of its project's files (<see cref="Settings"/>) runs its
    /// command elsewhere, as a word giving it so does: one of <see cref="Options"/>, whose value names the directory; one
    /// that makes it run where none of its words names (<see cref="DirectoryUntold.By"/>) - a flag by any value but
    /// <c>false</c>, the cautious side - one of its <see cref="DirectoryUntold.Chosen"/> given a value that makes it so; and
    /// one of <see cref="Selecting"/>'s alike, whose value is read beside the others' (<see cref="Execution.CommandPlace.Placed"/>).
    /// </summary>
    /// <param name="option">The option.</param>
    /// <param name="value">What its variable holds, some text, or what its file gives it.</param>
    /// <param name="flag">Whether the option takes no value (<see cref="ProgramRow.Flags"/>).</param>
    public bool MovedBy(string option, string value, bool flag)
        => Options.Contains(option, StringComparer.Ordinal)
            || (Selecting?.Options.Contains(option, StringComparer.Ordinal) == true && !(flag && value.Trim() == "false"))
            || (Untold is { } untold
                && ((untold.By.Contains(option, StringComparer.Ordinal) && !(flag && value.Trim() == "false"))
                    || (untold.Chosen.Contains(option, StringComparer.Ordinal) && untold.Chooses(value.Trim()))));

    /// <summary>
    /// Every list of options it holds - <see cref="Options"/>, <see cref="Yielding"/>, <see cref="Files"/>, <see cref="Homes"/>,
    /// <see cref="InAccountHome"/>, the spellings of <see cref="AsSettings()"/>, its <see cref="Untold"/>'s (<see cref="DirectoryUntold.Lists"/>),
    /// its <see cref="Workspace"/>'s (<see cref="WorkspaceRecursion.Ignoring"/>) and <see cref="Selecting"/>'s - the one list of them a reader of a
    /// program's words asks its row's spelling of, so each option any of them holds is read wherever one is, never by the
    /// reading of what it says alone.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Lists
        => [Options, Yielding, Files, Homes, InAccountHome, [.. AsSettings().Keys], .. Untold?.Lists ?? [], Workspace?.Ignoring ?? [], Selecting?.Options ?? []];

    /// <summary>The setting of a unit (<see cref="DirectoryUntold.Settings"/>) that names the directory it runs its command in (systemd.exec(5)).</summary>
    internal const string WorkingDirectory = "WorkingDirectory";

    /// <summary>
    /// The settings of a unit (<see cref="DirectoryUntold.Settings"/>) that put other files at a path or another root under
    /// what it runs, by systemd.exec(5)'s paths and sandboxing: its root, an image or a stack as its root, paths bound over
    /// others, images and extensions mounted, a file system of its own on a path, its own /tmp and its home hidden or
    /// replaced - each making it run its command where none of its words names.
    /// </summary>
    internal static readonly IReadOnlyList<string> UnitPlaces =
    [
        "RootDirectory", "RootImage", "RootEphemeral", "RootMStack", "BindPaths", "BindReadOnlyPaths", "MountImages", "ExtensionImages",
        "ExtensionDirectories", "TemporaryFileSystem", "PrivateTmp", "ProtectHome",
    ];
}

/// <summary>The settings files of a project a package manager reads some of its options from (<see cref="DirectoryMoves.Settings"/>), each read by <see cref="Testing.Shards.ManagerSettings"/>.</summary>
internal enum SettingsFiles
{
    /// <summary>npm's <c>.npmrc</c>, in its root: the project it runs in, or the one above whose workspaces hold it (<see cref="Testing.Shards.NpmWorkspaces.RootOf"/>).</summary>
    Npm,

    /// <summary>yarn 1's <c>.yarnrc</c>, in each directory from where it starts up.</summary>
    Yarn,

    /// <summary>pnpm's <c>pnpm-workspace.yaml</c>, the one it finds.</summary>
    Pnpm,
}

/// <summary>
/// An option of a program's move that its environment gives it too (<see cref="DirectoryMoves.Variables"/>).
/// </summary>
/// <param name="Option">The option, as its move names it.</param>
/// <param name="Names">The variables that give it, each by its name; an empty one gives none.</param>
internal sealed record OptionVariable(string Option, params IReadOnlyList<string> Names)
{
    /// <summary>
    /// Whether the program reads its variables' names in any letter case, on every system (npm's): each one variable to it,
    /// whatever casings of it its environment holds (<see cref="ProgramTable.MovingInAnyCase"/>); else each as
    /// <see cref="Names"/> spells it, by the system's rule for names.
    /// </summary>
    public bool AnyCase { get; init; }
}

/// <summary>
/// A package manager's options that choose the packages of its workspace it runs its command in, by its docs
/// (<see cref="DirectoryMoves.Selecting"/>): npm's (its config docs: workspace, workspaces, include-workspace-root).
/// </summary>
/// <param name="Named">The option each value of which names a workspace, by its name or its path, or a directory above some: npm's <c>--workspace</c>.</param>
/// <param name="All">The flag that chooses every workspace its project names: npm's <c>--workspaces</c>.</param>
/// <param name="WithRoot">The flag that runs its command in the workspace's own project too: npm's <c>--include-workspace-root</c>.</param>
internal sealed record WorkspaceSelection(string Named, string All, string WithRoot)
{
    /// <summary>npm's.</summary>
    public static WorkspaceSelection Npm { get; } = new("--workspace", "--workspaces", "--include-workspace-root");

    /// <summary>Its three options.</summary>
    public IReadOnlyList<string> Options => [Named, All, WithRoot];
}

/// <summary>
/// What the words, the environment and the settings files of one command give its program's options that choose the
/// packages of its workspace (<see cref="DirectoryMoves.Selecting"/>, <see cref="DirectoryMoved.Selected"/>), each read by
/// its one reader: a word by <see cref="ProgramTable.DirectoryOf"/>, a variable by <see cref="Execution.CommandPlace.Placed"/>,
/// a setting by <see cref="Execution.CommandPlace.Configured"/> - a word standing over a variable of its option, and both over
/// a file, as npm takes its settings (its config docs).
/// </summary>
internal sealed record WorkspacesSelected
{
    /// <summary>The values given its <see cref="WorkspaceSelection.Named"/>, in order; none where none is given.</summary>
    public IReadOnlyList<string> Named { get; init; } = [];

    /// <summary>What its <see cref="WorkspaceSelection.All"/> is set to; <see langword="null"/> where nothing gives it.</summary>
    public bool? All { get; init; }

    /// <summary>What its <see cref="WorkspaceSelection.WithRoot"/> is set to; <see langword="null"/> where nothing gives it.</summary>
    public bool? WithRoot { get; init; }

    /// <summary>The indexes among the program's words of every word that gives one of them, its value's among them: what it reads in each package it chooses leaves these out (<see cref="DirectoryMoved.Moving"/>).</summary>
    public IReadOnlyList<int> Words { get; init; } = [];

    /// <summary>
    /// Why what they choose cannot be told from what gives them, to end a sentence after "and": a word that may give any of
    /// them, a value of a variable held in more than one letter case, a settings file outside the tree; <see langword="null"/>
    /// where it can be.
    /// </summary>
    public string? Untold { get; init; }

    /// <summary>
    /// Where its program runs its command by what gives them, said as a move's place untold is
    /// (<see cref="DirectoryMoved.Untold"/>), naming the first word, variable or setting that chooses some - the reason
    /// its reader says where which packages they choose is untold (<see cref="Execution.CommandPlace.Chosen"/>), and a
    /// set-up's confinement says (<see cref="Execution.CommandPlace.PlacedFrom"/>); none where none chooses any (npm's
    /// <c>--include-workspace-root</c> alone). Kept here and never in the move's own <see cref="DirectoryMoved.Untold"/>,
    /// which says another cause alone.
    /// </summary>
    public string? Said { get; init; }

    /// <summary>Whether a word or a variable gives <paramref name="option"/>, one of <paramref name="selecting"/>'s, which stands over a later place's.</summary>
    /// <param name="selecting">The options.</param>
    /// <param name="option">The option.</param>
    public bool Gives(WorkspaceSelection selecting, string option)
        => option == selecting.Named ? Named.Count > 0 : option == selecting.All ? All is not null : option == selecting.WithRoot && WithRoot is not null;
}

/// <summary>
/// Where a program runs its command in a directory none of its words names, or in one a word names that its row does not
/// read (cmake's <c>-E chdir</c>, npm's <c>-g</c>), by its docs (<see cref="DirectoryMoves.Untold"/>):
/// said, and the words of its own that make it so or keep it in its own - made only whatever its words but those keeping it
/// (<see cref="Always"/>), or after one of its words that makes it so (<see cref="After"/>), so none holds the words that
/// make it so beside words that keep it, nor either without where it runs it said.
/// </summary>
internal sealed record DirectoryUntold
{
    private DirectoryUntold(string said, IReadOnlyList<string> by, IReadOnlyList<string> kept)
    {
        Said = said;
        By = by;
        Kept = kept;
    }

    /// <summary>
    /// Where it runs its command, said as a refusal says it: pkexec's, in the home of the user it runs it as; find's, in the
    /// directory of each file it finds.
    /// </summary>
    public string Said { get; }

    /// <summary>
    /// Its words of its own after which it runs its command where none of its words names, or where one names that its row
    /// does not read: sudo's <c>-R</c>, find's <c>-execdir</c>, npm's <c>-g</c>. None where it does so whatever its words.
    /// </summary>
    public IReadOnlyList<string> By { get; }

    /// <summary>
    /// Its words of its own that keep its command in its own directory where it would run it elsewhere whatever its words
    /// (pkexec's <c>--keep-cwd</c>) - read only where its row reads its own words, so a word of the command it runs is none.
    /// </summary>
    public IReadOnlyList<string> Kept { get; }

    /// <summary>
    /// Its options whose value assigns a setting of the unit it runs its command as (run0's <c>--property=</c>), read by the
    /// setting's name: <see cref="DirectoryMoves.WorkingDirectory"/> names the directory, read as its options' values are -
    /// but one read otherwise than as a path (a leading <c>-</c>) - and one of <see cref="DirectoryMoves.UnitPlaces"/> makes
    /// it run its command where none of its words names, as its words that make it so do. None where none does.
    /// </summary>
    public IReadOnlyList<string> Settings { get; private init; } = [];

    /// <summary>
    /// Its options that make it run its command where none of its words names given one of <see cref="ChosenBy"/> as their
    /// value, whatever their spelling (npm's <c>--location=global</c> and <c>-L user</c>); any other value keeps it where it
    /// is. None where none does.
    /// </summary>
    public IReadOnlyList<string> Chosen { get; private init; } = [];

    /// <summary>
    /// The values of <see cref="Chosen"/>'s options that make it so, as the program reads them: each whole, or, ending in
    /// <c>*</c>, every one that starts so (<c>{*</c>, the JSON jest's <c>--config</c> takes in a file's place).
    /// </summary>
    public IReadOnlyList<string> ChosenBy { get; private init; } = [];

    /// <summary>Whether <paramref name="value"/>, one of <see cref="Chosen"/>'s options' own, makes it so (<see cref="ChosenBy"/>).</summary>
    /// <param name="value">The value.</param>
    public bool Chooses(string value)
        => ChosenBy.Any(by => by[^1] == '*' ? value.AsSpan().StartsWith(by.AsSpan(0, by.Length - 1), StringComparison.Ordinal) : value == by);

    /// <summary>
    /// Every list of options it holds - <see cref="By"/>, <see cref="Kept"/>, <see cref="Settings"/> and
    /// <see cref="Chosen"/> - read as its move's (<see cref="DirectoryMoves.Lists"/>).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Lists => [By, Kept, Settings, Chosen];

    /// <summary>The same, and its options that make it so given one of <paramref name="values"/> (<see cref="Chosen"/>).</summary>
    /// <param name="values">The values that make it so (<see cref="ChosenBy"/>).</param>
    /// <param name="options">The options, each spelling.</param>
    public DirectoryUntold Choosing(IReadOnlyList<string> values, params IReadOnlyList<string> options)
        => this with { Chosen = options, ChosenBy = values };

    /// <summary>The same, and its options whose value assigns a setting of the unit it runs its command as (<see cref="Settings"/>).</summary>
    /// <param name="options">The options.</param>
    public DirectoryUntold Setting(params IReadOnlyList<string> options) => this with { Settings = options };

    /// <summary>It runs its command where none of its words names whatever its words, but those of <paramref name="kept"/>.</summary>
    /// <param name="said">Where it runs it, said.</param>
    /// <param name="kept">Its words that keep it in its own directory; none where none does.</param>
    public static DirectoryUntold Always(string said, params IReadOnlyList<string> kept) => new(said, [], kept);

    /// <summary>It runs its command where none of its words names after one of <paramref name="by"/>, its words that make it so.</summary>
    /// <param name="said">Where it runs it, said.</param>
    /// <param name="by">Its words that make it so: one at least.</param>
    public static DirectoryUntold After(string said, params IReadOnlyList<string> by)
        => by.Count > 0 ? new(said, by, []) : throw new ArgumentException("A move after a word names one word at least.", nameof(by));
}

/// <summary>
/// The directory a program runs its command in, or reads its words from, as its words move it (<see cref="ProgramTable.DirectoryOf"/>).
/// </summary>
/// <param name="Values">
/// The values naming it, in order, each read from the directory the one before names - the first from where the program
/// starts; none where none does.
/// </param>
/// <param name="Words">The indexes among the program's words of those holding each value, in the same order.</param>
/// <param name="Command">
/// Where the command it runs there begins, from which its words are read there alone - its own before it where it starts;
/// 1 for a program that moves itself there before it reads any other word (<see cref="DirectoryMoves.Itself"/>), every word
/// after its name read there alone, each value naming the directory from the one before it; none where its row does not
/// read that, so every word of it may be read there or where it starts.
/// </param>
/// <param name="Untold">Where it runs its command in a directory none of its words names, said; none where its words name it.</param>
internal sealed record DirectoryMoved(IReadOnlyList<string> Values, IReadOnlyList<int> Words, int? Command, string? Untold)
{
    /// <summary>It runs its command, and reads its words, where it starts.</summary>
    public static DirectoryMoved None { get; } = new([], [], null, null);

    /// <summary>
    /// Whether what stands beside its words makes it <see cref="Untold"/>, which they do not show, so its reader says why: a
    /// variable of its environment (<see cref="Execution.CommandPlace.Placed"/>, <see cref="DirectoryMoves.Variables"/>) or a
    /// setting of its project's files (<see cref="Execution.CommandPlace.Configured"/>, <see cref="DirectoryMoves.Settings"/>).
    /// </summary>
    public bool BesideWords { get; init; }

    /// <summary>
    /// Whether its one value may name a file in the directory, which is that file's, in the directory's own place
    /// (<see cref="DirectoryMoves.Files"/>: mvn's <c>-f</c>): which, only what stands there tells, so a reader that judges a
    /// word by where it is read asks it (<see cref="SetUps.SetUpConfinement"/>).
    /// </summary>
    public bool ByFile { get; init; }

    /// <summary>
    /// The home it gives its command, read from where it starts (<see cref="DirectoryMoves.Homes"/>), with the index among
    /// the program's words of the word holding it: a place the command writes, and may run in. None where it gives none.
    /// </summary>
    public (string Value, int At)? Home { get; init; }

    /// <summary>
    /// Whether it runs its command in the home of the account that starts it, where none of its words names the directory
    /// (<see cref="DirectoryMoves.InAccountHome"/>): read as a value naming it is, from that home as the system keeps it.
    /// </summary>
    public bool AccountHome { get; init; }

    /// <summary>
    /// The indexes among the program's words of every word its place was read from, each of which does nothing else: a
    /// value naming the directory - the option and its value, one word where they are glued - one a later value took the
    /// place of too, and a word that runs it outside any workspace (<see cref="WorkspaceRecursion.Ignoring"/>: pnpm's
    /// <c>--ignore-workspace</c>), which may stand where it moves nowhere.
    /// </summary>
    public IReadOnlyList<int> Moving { get; init; } = [];

    /// <summary>
    /// <paramref name="words"/>, the program's own, as it reads them where it runs them: without every word its place was
    /// read from (<see cref="Moving"/>), which does nothing else - npm's <c>--prefix web test</c> is its <c>test</c> read
    /// in web, pnpm's <c>install --ignore-workspace</c> its <c>install</c> read where it starts.
    /// </summary>
    /// <param name="words">The program's words.</param>
    public IReadOnlyList<string> There(IReadOnlyList<string> words) => words.Without(Moving);

    /// <summary>
    /// The same move, read from some of the program's words alone (<see cref="DirectoryMoves.TakenOut"/>), each word it names
    /// said by where it stands among all of them: the one mapping of every index it holds - the values' (<see cref="Words"/>),
    /// the words its place was read from (<see cref="Moving"/>), the home's (<see cref="Home"/>) and those that choose the
    /// packages of its workspace (<see cref="WorkspacesSelected.Words"/>) - so whoever reads a word by its index, a set-up's
    /// confinement among them, reads the word it names. Only where its words are read from on
    /// (<see cref="Command"/>) stays: the word after the program's name, whichever that is.
    /// </summary>
    /// <param name="left">The index among all the program's words of each word it was read from, in turn.</param>
    public DirectoryMoved Among(IReadOnlyList<int> left)
    {
        ArgumentNullException.ThrowIfNull(left);

        return this with
        {
            Words = [.. Words.Select(at => left[at])],
            Moving = [.. Moving.Select(at => left[at])],
            Home = Home is { } home ? (home.Value, left[home.At]) : null,
            Selected = Selected is { } selected ? selected with { Words = [.. selected.Words.Select(at => left[at])] } : null,
        };
    }

    /// <summary>
    /// The workspace it runs its command in each package of, where none of its words names it (<see cref="DirectoryMoves.Workspace"/>:
    /// pnpm's install), sought from the directory it reads its words in - found where the tree tells it
    /// (<see cref="WorkspaceSought.Found"/>, <see cref="Execution.CommandPlace.Sought"/>), else <see cref="Untold"/> says
    /// why. None where it seeks none.
    /// </summary>
    public WorkspaceSought? Workspace { get; init; }

    /// <summary>
    /// Whether a word of its own runs it outside any workspace (<see cref="WorkspaceRecursion.Ignoring"/>: pnpm's
    /// <c>--ignore-workspace</c>), so it looks for none and reads nothing of one - the settings its file holds among it
    /// (<see cref="Testing.Shards.RunnerStart.PnpmChecked"/>) - as the program's own reading of its words says, whose
    /// settings are read, where another version's reads them otherwise (<see cref="ProgramRow.AlsoReadBy"/>).
    /// </summary>
    public bool Alone { get; init; }

    /// <summary>
    /// What its words, its environment and its settings files give its options that choose the packages of its workspace
    /// (<see cref="DirectoryMoves.Selecting"/>: npm's <c>-w</c>); none where nothing gives any.
    /// </summary>
    public WorkspacesSelected? Selected { get; init; }

    /// <summary>
    /// The packages those options choose, or, where nothing gives them any, those its root's name of its project does, that
    /// project among them, each its directory, whole, where the tree tells them
    /// (<see cref="Testing.Shards.NpmWorkspaces"/>): where it runs its command, each alone, in the place of where it starts;
    /// none where none is chosen but the project it starts in.
    /// </summary>
    public IReadOnlyList<string> Chosen { get; init; } = [];

    /// <summary>Whether it runs its command, reads its words or gives it a home elsewhere than where it starts, or in each package of a workspace.</summary>
    public bool Moves => Values.Count > 0 || Untold is not null || Home is not null || AccountHome || Workspace is not null || Chosen.Count > 0;

    /// <summary>
    /// Where it moves its command, said: each value naming the directory in turn, each package of the workspace it seeks
    /// from there - or from where it starts, none naming one - the home it gives its command, the home of the account that
    /// starts it.
    /// </summary>
    public string Place
        => ReportText.Listed(new[]
            {
                Values.Count == 0 ? null : string.Join(" then ", Values.Select(value => $"'{value}'")),
                Workspace is { } sought ? $"each package of the workspace its {sought.Command} seeks from {(Values.Count == 0 ? "where it starts" : "there")}" : null,
                Home is { } home ? $"the home '{home.Value}'" : null,
                AccountHome ? "the home of the account that starts it" : null,
            }.OfType<string>(), "and");

    /// <summary>
    /// Whether <paramref name="other"/> moves its command to the same place as this does: the same values naming the
    /// directory, in turn, the same home given it and the account's home alike.
    /// </summary>
    /// <param name="other">The other move.</param>
    public bool SamePlace(DirectoryMoved other)
        => Values.SequenceEqual(other.Values, StringComparer.Ordinal)
            && string.Equals(Home?.Value, other.Home?.Value, StringComparison.Ordinal)
            && AccountHome == other.AccountHome;
}

/// <summary>
/// How a program runs some of its commands in each package of a workspace it finds by a file above the directory it reads
/// its words in, where none of its words asks it to, by its sources (<see cref="DirectoryMoves.Workspace"/>, read by
/// <see cref="ProgramTable.DirectoryOf"/>): pnpm's install, list and their kind, by the nearest <c>pnpm-workspace.yaml</c>.
/// </summary>
/// <param name="File">The file whose directory is the workspace's: pnpm's <c>pnpm-workspace.yaml</c>.</param>
/// <param name="Commands">Its commands that do so, each by every name it takes.</param>
/// <param name="Said">Where it runs them, said as a refusal says it.</param>
internal sealed record WorkspaceRecursion(string File, IReadOnlyList<string> Commands, string Said)
{
    /// <summary>
    /// Its commands among <see cref="Commands"/> that do so only where the nearest project at or above where they read their
    /// words is the workspace itself, and run in that project alone anywhere else (pnpm's list, ls, ll and la). None where
    /// each does so wherever it reads its words.
    /// </summary>
    public IReadOnlyList<string> AtItsRoot { get; init; } = [];

    /// <summary>
    /// How it finds the project it reads from where it reads its words, in which a command of <see cref="AtItsRoot"/> runs:
    /// the workspace's own where that project holds <see cref="File"/>, which makes a directory a project too
    /// (<see cref="ProjectWalk.Pnpm"/>). None where it has no such command.
    /// </summary>
    public ProjectWalk? Project { get; init; }

    /// <summary>
    /// Its options that run it outside any workspace, read only where a word sets one by its whole name
    /// (<see cref="ProgramRow.Flags"/>): pnpm's <c>--ignore-workspace</c>. None where none does.
    /// </summary>
    public IReadOnlyList<string> Ignoring { get; init; } = [];

    /// <summary>
    /// The variables of the environment it reads the workspace's directory from in the place of its search, in the order it
    /// reads them, the first set to any text naming it, read from where it starts (pnpm's <c>PNPM_CONFIG_WORKSPACE_DIR</c>).
    /// None where none does.
    /// </summary>
    public IReadOnlyList<string> Variables { get; init; } = [];
}

/// <summary>
/// How a program finds the project it reads - a package manager its <c>package.json</c>, the scripts there, jest the
/// directory its words are read in - from the directory it
/// reads its words in: the nearest directory at or above it that holds one of these, by each program's own source, and the
/// directory itself where none does (<see cref="Execution.CommandPlace.Project"/>).
/// </summary>
/// <param name="Files">The names of the files that make a directory a project.</param>
/// <param name="Directories">The names of the directories that do.</param>
internal sealed record ProjectWalk(IReadOnlyList<string> Files, IReadOnlyList<string> Directories)
{
    /// <summary>
    /// pnpm's: what its findLocalPrefix.ts' PREFIX_MARKER_FILES names, a file or a directory alike, for it reads each
    /// directory's entries by name - those every version reads so, the cautious side: pnpm 12's prefix.rs PROJECT_MARKERS,
    /// read for its list, adds Cargo.toml and pyproject.toml; a run of <c>node_modules</c> at the end of where it starts read
    /// as the project above them, and never the root of the file system (its isFilesystemRoot).
    /// </summary>
    public static ProjectWalk Pnpm { get; } = PnpmMarked("node_modules", "package.json", "package.json5", "package.yaml", "pnpm-workspace.yaml");

    /// <summary>
    /// npm's: a <c>package.json</c> or a <c>node_modules</c> directory (npm 11.6.2's workspaces/config/lib/index.js,
    /// loadLocalPrefix: <c>hasPackageJson || await dirExists(p, 'node_modules')</c>), the root of the file system looked at
    /// too. Above it npm looks on for a project whose <c>workspaces</c> hold this one, where it installs
    /// (<see cref="Testing.Shards.PackageLifecycle.Installs"/>); a script it runs in this one either way.
    /// </summary>
    public static ProjectWalk Npm { get; } = new(["package.json"], ["node_modules"]) { AtRoot = true, AsStarted = true };

    /// <summary>
    /// yarn's, yarn 1's and yarn 4's alike: a <c>package.json</c> (yarn 1.22.22's src/cli/index.js, findProjectRoot; yarn
    /// 4.19.0's yarnpkg-core/sources/Project.ts, find), the root of the file system looked at too.
    /// </summary>
    public static ProjectWalk Yarn { get; } = new(["package.json"], []) { AtRoot = true, AsStarted = true };

    /// <summary>
    /// jest's: a configuration of its own or a <c>package.json</c>, whether or not that one configures it (jest 30.5.2's
    /// packages/jest-config/src/resolveConfigPath.ts, resolveConfigPathByTraversing, its names constants.ts'
    /// JEST_CONFIG_EXT_ORDER), the root of the file system looked at too; none found, jest ends and reads nothing. That
    /// file's directory is the one its words are read in (readConfigFileAndSetRootDir.ts) but where it says another itself,
    /// which no reading here reads.
    /// </summary>
    public static ProjectWalk Jest { get; } = new(
        ["jest.config.js", "jest.config.ts", "jest.config.mjs", "jest.config.mts", "jest.config.cjs", "jest.config.cts", "jest.config.json", "package.json"],
        []) { AtRoot = true };

    /// <summary>
    /// The name of the directory it installs packages into, a run of which at the end of where it reads its words is read as
    /// the project above them, whatever that holds (pnpm's <c>node_modules</c>). None where it reads no such run.
    /// </summary>
    public string? Installed { get; init; }

    /// <summary>Whether it looks at the root of the file system too; where not, none found below it reads as none (pnpm).</summary>
    public bool AtRoot { get; init; }

    /// <summary>
    /// Whether it walks up from the directory its process finds itself in, as its system gives that
    /// (<see cref="FileSystem.LinkPaths.StartedIn(IFileSystem, string, bool)"/>): npm's and yarn's, whose
    /// <c>process.cwd()</c> Windows answers with every link as it is spelt. Where not, from where that leads, every link
    /// followed, which its program takes on every system: pnpm's <c>realpath</c> of it, jest's <c>tryRealpath</c>.
    /// </summary>
    public bool AsStarted { get; init; }

    /// <summary>Whether <paramref name="directory"/> holds one of the names that make it a project.</summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="directory">The directory, whole.</param>
    public bool Marks(IFileSystem files, string directory)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(directory);

        return Files.Any(name => files.FileExists(Path.Combine(directory, name))) || Directories.Any(name => files.DirectoryExists(Path.Combine(directory, name)));
    }

    /// <summary>pnpm's walk, by each of <paramref name="names"/> a directory holds, a file or a directory.</summary>
    private static ProjectWalk PnpmMarked(params IReadOnlyList<string> names) => new(names, names) { Installed = "node_modules" };
}

/// <summary>
/// The workspace a program runs its command in each package of, where none of its words names it
/// (<see cref="DirectoryMoved.Workspace"/>): sought from the directory it reads its words in, up to the root of the tree it
/// starts in, by the one reading of a configured command's place (<see cref="Execution.CommandPlace.Sought"/>).
/// </summary>
/// <param name="Recursion">How its program seeks it (<see cref="DirectoryMoves.Workspace"/>).</param>
/// <param name="Command">The word naming the command that runs so, as its words give it (pnpm's <c>install</c>).</param>
/// <param name="AtItsRoot">
/// Whether it runs so only where the nearest project at or above where it reads its words is the workspace itself
/// (<see cref="WorkspaceRecursion.AtItsRoot"/>): false where any reading of its words runs it so wherever it reads them.
/// </param>
internal sealed record WorkspaceSought(WorkspaceRecursion Recursion, string Command, bool AtItsRoot)
{
    /// <summary>The workspace's directory, whole, where the tree tells it (<see cref="Execution.CommandPlace.Sought"/>); none until it does.</summary>
    public string? Found { get; init; }
}
