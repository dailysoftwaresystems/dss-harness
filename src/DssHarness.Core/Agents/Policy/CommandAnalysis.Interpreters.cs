namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// What a command hands on to run, where a value would be read as what runs rather than as a value
/// (<see cref="CommandAnalysis.Handed"/>): a script a shell reads as commands, code an interpreter runs, or a word that
/// names what runs - the program the command runs, a shell's script file, a variable whose value chooses what runs, and
/// the script, module, package, command, program or loader an interpreter or a package runner runs, installs or loads,
/// or where it takes them from.
/// </summary>
/// <param name="Text">What is handed on, as it stood when it was: the script, the code, or the word.</param>
/// <param name="Interpreter">
/// The interpreter, package runner or shell it is handed, as the command names it; null for a shell's script, for the
/// program a command runs and for a variable.
/// </param>
/// <param name="Names">
/// What the word names, as a refusal says it - <c>the script 'node' runs</c>, <c>what 'node' loads by '--import'</c>;
/// null for a script or code.
/// </param>
public sealed record HandedRun(string Text, string? Interpreter = null, string? Names = null)
{
    /// <summary>
    /// The words after a program the command runs, or a program, a package or a command an interpreter or a package runner
    /// runs by its name, which that one reads by its own grammar - none known where it is a value; empty for anything else.
    /// </summary>
    public IReadOnlyList<string> After { get; init; } = [];

    /// <summary>
    /// Why what the word is to the program that reads it cannot be told, where it names what may choose what runs - a
    /// variable of the names a program reads as its own that the table of the variables that choose what runs does not
    /// name - so a value there may be anything to it; null where it can be.
    /// </summary>
    public string? Unread { get; init; }
}

public static partial class CommandAnalysis
{
    /// <summary>What the word that may be the program a command runs names (<see cref="Handed"/>), as a refusal says it.</summary>
    private const string ProgramNamed = "the program the command runs";

    /// <summary>
    /// Python's own words before its script, as CPython's getopt reads them (<c>bBc:dEhiIm:OPqRsStuvVW:xX:?</c> and its
    /// long options): <c>-c</c>'s and <c>-m</c>'s value ends them. The one owner of Python's options - the row of its
    /// interpreter (<see cref="InterpreterReadings"/>), and what a command that starts one of Python's modules is read past
    /// (<see cref="PythonValued"/>, <see cref="PythonFlags"/>).
    /// </summary>
    private static readonly WrapperReading PythonReading = new(
        "cmWX",
        ["--check-hash-based-pycs"],
        "bBdEhiIOPqRsSuvVx?",
        ["--help", "--help-env", "--help-xoptions", "--help-all", "--version"],
        Ends: "cm");

    /// <summary>
    /// What Python's options name: the module <c>-m</c> runs, the warnings' categories <c>-W</c> imports, and the settings
    /// <c>-X</c> and <c>--check-hash-based-pycs</c> choose its code by - <c>pycache_prefix</c>, the cached code it runs.
    /// </summary>
    private static readonly (string Option, Hands As)[] PythonNamed =
        [("-m", Hands.Module), ("-W", Hands.Loaded), ("-X", Hands.Configured), ("--check-hash-based-pycs", Hands.Configured)];

    /// <summary>The options R's own front end and <c>Rscript</c> both take with no value, by their long names.</summary>
    private static readonly string[] RLongFlags =
    [
        "--version", "--vanilla", "--no-environ", "--no-site-file", "--no-init-file", "--restore", "--no-restore", "--no-restore-data",
        "--no-restore-history", "--save", "--no-save", "--no-readline", "--quiet", "--silent", "--no-echo", "--slave", "--interactive",
        "--verbose", "--help", "--args",
    ];

    /// <summary>The options R's own front end and <c>Rscript</c> both take with a value, by their long names.</summary>
    private static readonly string[] RLongValued = ["--min-vsize", "--max-vsize", "--min-nsize", "--max-nsize", "--max-ppsize", "--max-connections", "--encoding"];

    /// <summary>The options npm and npx take before what they run, by their spelling: npm's own configuration a command line may set.</summary>
    private static readonly string[] NpmLongValued = ["--package", "--call", "--workspace", "--prefix", "--registry", "--cache", "--userconfig", "--loglevel"];

    /// <summary>The options npm and npx take with no value before what they run, by their spelling.</summary>
    private static readonly string[] NpmLongFlags =
    [
        "--yes", "--no", "--silent", "--quiet", "--workspaces", "-ws", "--include-workspace-root", "--prefer-offline", "--prefer-online",
        "--offline", "--ignore-scripts", "--if-present", "--foreground-scripts",
    ];

    /// <summary>The options npm's commands that install a package take with no value, by their spelling (npm 11's install).</summary>
    private static readonly string[] NpmInstallFlags =
    [
        "--save", "--save-dev", "--save-optional", "--save-peer", "--save-exact", "--save-bundle", "--no-save", "--global", "--force",
        "--legacy-peer-deps", "--strict-peer-deps", "--no-audit", "--no-fund", "--dry-run", "--package-lock-only", "--no-package-lock",
        "--prefer-dedupe", "--install-links", "--no-optional",
    ];

    /// <summary>
    /// What npm's and npx's options name: the package they run, and where they take what they run from - the directory of
    /// the project whose scripts run, the registry and the cache its packages come from, the file of its settings, the
    /// workspace whose scripts run.
    /// </summary>
    private static readonly (string Option, Hands As)[] NpmNamed =
    [
        ("--package", Hands.Package), ("--prefix", Hands.Configured), ("--registry", Hands.Configured), ("--cache", Hands.Configured),
        ("--userconfig", Hands.Configured), ("--workspace", Hands.Configured), ("-w", Hands.Configured),
    ];

    /// <summary>
    /// pip's own options and its commands', as pip 25's optparse reads them - getopt's way, a long one by any start of its name
    /// that names it alone - its commands' read among their words too (<see cref="SubcommandReading.Interspersed"/>).
    /// </summary>
    private static readonly WrapperReading PipReading = new(
        "rceiftdw",
        [
            "--requirement", "--constraint", "--editable", "--index-url", "--extra-index-url", "--find-links", "--target", "--prefix", "--root",
            "--src", "--upgrade-strategy", "--python", "--log", "--proxy", "--retries", "--timeout", "--exists-action", "--trusted-host", "--cert",
            "--client-cert", "--cache-dir", "--keyring-provider", "--use-feature", "--use-deprecated", "--root-user-action", "--config-settings",
            "--global-option", "--no-binary", "--only-binary", "--platform", "--python-version", "--implementation", "--abi", "--progress-bar",
            "--report", "--dest", "--wheel-dir", "--group", "--format",
        ],
        "qvUIylou",
        [
            "--upgrade", "--force-reinstall", "--ignore-installed", "--ignore-requires-python", "--no-deps", "--pre", "--user", "--no-index",
            "--no-build-isolation", "--use-pep517", "--no-use-pep517", "--check-build-dependencies", "--break-system-packages", "--require-hashes",
            "--no-clean", "--dry-run", "--no-warn-script-location", "--no-warn-conflicts", "--no-compile", "--compile", "--prefer-binary",
            "--isolated", "--require-virtualenv", "--no-cache-dir", "--disable-pip-version-check", "--no-color", "--no-input",
            "--no-python-version-warning", "--debug", "--quiet", "--verbose", "--yes", "--outdated", "--uptodate", "--local", "--all",
        ],
        Without: "hV",
        LongWithout: ["--help", "--version"]);

    /// <summary>
    /// What pip's options name: the packages it installs, the files that list them and the places it takes them from - an
    /// index, links, a host it trusts, a certificate, a proxy, its cache - where it installs them, the Python it runs as, and
    /// the settings it builds them by.
    /// </summary>
    private static readonly (string Option, Hands As)[] PipNamed =
    [
        ("-r", Hands.Configured), ("--requirement", Hands.Configured), ("-c", Hands.Configured), ("--constraint", Hands.Configured),
        ("-e", Hands.Installed), ("--editable", Hands.Installed), ("-i", Hands.Configured), ("--index-url", Hands.Configured),
        ("--extra-index-url", Hands.Configured), ("-f", Hands.Configured), ("--find-links", Hands.Configured), ("-t", Hands.Configured),
        ("--target", Hands.Configured), ("--prefix", Hands.Configured), ("--root", Hands.Configured), ("--src", Hands.Configured),
        ("--python", Hands.Program), ("--proxy", Hands.Configured), ("--trusted-host", Hands.Configured), ("--cert", Hands.Configured),
        ("--cache-dir", Hands.Configured), ("--keyring-provider", Hands.Configured), ("--config-settings", Hands.Configured),
        ("--global-option", Hands.Configured), ("--no-binary", Hands.Configured), ("--only-binary", Hands.Configured), ("--group", Hands.Configured),
    ];

    /// <summary>uv's own options and its commands', as uv 0.9's help names them, each by its exact spelling, a long one's value after an <c>=</c> too.</summary>
    private static readonly WrapperReading UvReading = new(
        "pwreifCoP",
        [
            "--python", "--with", "--with-editable", "--with-requirements", "--from", "--index", "--default-index", "--index-url", "--extra-index-url",
            "--find-links", "--cache-dir", "--directory", "--project", "--config-file", "--requirements", "--editable", "--constraints", "--overrides",
            "--extra", "--group", "--only-group", "--no-group", "--env-file", "--config-setting", "--upgrade-package", "--reinstall-package",
            "--color", "--output-file", "--target", "--prefix", "--python-platform", "--python-version", "--package", "--index-strategy",
            "--keyring-provider", "--resolution", "--prerelease", "--exclude-newer", "--link-mode",
        ],
        "qvnU",
        [
            "--quiet", "--verbose", "--no-cache", "--offline", "--native-tls", "--no-progress", "--no-config", "--system",
            "--upgrade", "--isolated", "--frozen", "--locked", "--no-sync", "--dev", "--no-dev", "--all-extras", "--all-groups", "--no-project",
            "--active", "--reinstall", "--force", "--no-deps", "--break-system-packages", "--compile-bytecode", "--seed", "--refresh", "--strict",
            "--exact", "--no-build-isolation", "--managed-python", "--no-managed-python", "--preview", "--all-packages", "--no-editable",
        ],
        Without: "hV",
        LongWithout: ["--help", "--version"],
        Exact: true,
        EqualsValue: true);

    /// <summary>
    /// What uv's options name: the Python it runs, the packages it runs with and installs, the files that list them, and
    /// where it takes them from - an index, links, its cache, the project and the file of its settings, a file of variables.
    /// </summary>
    private static readonly (string Option, Hands As)[] UvNamed =
    [
        ("-p", Hands.Program), ("--python", Hands.Program), ("-w", Hands.Loaded), ("--with", Hands.Loaded), ("--with-editable", Hands.Loaded),
        ("--with-requirements", Hands.Loaded), ("--from", Hands.Package), ("--index", Hands.Configured), ("--default-index", Hands.Configured),
        ("-i", Hands.Configured), ("--index-url", Hands.Configured), ("--extra-index-url", Hands.Configured), ("-f", Hands.Configured),
        ("--find-links", Hands.Configured), ("--cache-dir", Hands.Configured), ("--directory", Hands.Configured), ("--project", Hands.Configured),
        ("--config-file", Hands.Configured), ("-r", Hands.Configured), ("--requirements", Hands.Configured), ("-e", Hands.Installed),
        ("--editable", Hands.Installed), ("--constraints", Hands.Configured), ("--overrides", Hands.Configured), ("--extra", Hands.Configured),
        ("--group", Hands.Configured), ("--env-file", Hands.Configured), ("-C", Hands.Configured), ("--config-setting", Hands.Configured),
        ("--target", Hands.Configured), ("--prefix", Hands.Configured), ("--package", Hands.Configured), ("-P", Hands.Installed),
        ("--upgrade-package", Hands.Installed),
    ];

    /// <summary>RubyGems' own options before its command, as RubyGems 3.6 reads them: its help and its version run nothing.</summary>
    private static readonly WrapperReading GemTopReading = new(
        string.Empty,
        ["--config-file"],
        string.Empty,
        ["--backtrace", "--debug", "--norc", "--quiet", "--verbose", "--no-verbose"],
        Without: "hv",
        LongWithout: ["--help", "--version"]);

    /// <summary>RubyGems' commands' options, as RubyGems 3.6's OptionParser reads them - getopt's way, a long one by any start of its name that names it alone.</summary>
    private static readonly WrapperReading GemReading = new(
        "vsinPg",
        ["--version", "--source", "--install-dir", "--bindir", "--file", "--trust-policy", "--platform", "--config-file", "--document", "--build-root", "--target-rbconfig"],
        "fqVhNElra",
        [
            "--force", "--quiet", "--verbose", "--help", "--no-document", "--user-install", "--no-user-install", "--pre", "--prerelease", "--conservative",
            "--minimal-deps", "--ignore-dependencies", "--development", "--development-all", "--clear-sources", "--env-shebang", "--no-env-shebang",
            "--local", "--remote", "--both", "--all", "--backtrace", "--debug", "--norc", "--system", "--lock", "--no-lock", "--suggestions",
            "--no-suggestions", "--default", "--wrappers", "--no-wrappers", "--vendor", "--format-executable", "--no-format-executable",
            "--post-install-message", "--no-post-install-message", "--silent",
        ]);

    /// <summary>
    /// What RubyGems' options name: the version of a gem it installs, the sources and the file it takes them from, where it
    /// installs them, the policy it trusts them by, and the file of its settings.
    /// </summary>
    private static readonly (string Option, Hands As)[] GemNamed =
    [
        ("-v", Hands.Configured), ("--version", Hands.Configured), ("-s", Hands.Configured), ("--source", Hands.Configured), ("-i", Hands.Configured),
        ("--install-dir", Hands.Configured), ("-g", Hands.Configured), ("--file", Hands.Configured), ("-P", Hands.Configured),
        ("--trust-policy", Hands.Configured), ("--config-file", Hands.Configured), ("--build-root", Hands.Configured),
        ("--target-rbconfig", Hands.Configured), ("--platform", Hands.Configured),
    ];

    /// <summary>
    /// cargo's own options before its command, as cargo 1.91's help names them, each by its exact spelling, a long one's value
    /// after an <c>=</c> too: its help, its version, its list and an error's explanation run nothing.
    /// </summary>
    private static readonly WrapperReading CargoTopReading = new(
        "CZ",
        ["--color", "--config"],
        "vq",
        ["--verbose", "--quiet", "--locked", "--offline", "--frozen"],
        Without: "hV",
        LongWithout: ["--help", "--version", "--list", "--explain"],
        Exact: true,
        EqualsValue: true);

    /// <summary>cargo's own options and its commands', as cargo 1.91's help names them, each by its exact spelling, a long one's value after an <c>=</c> too.</summary>
    private static readonly WrapperReading CargoReading = new(
        "CZjpF",
        [
            "--manifest-path", "--package", "--bin", "--example", "--test", "--bench", "--features", "--target", "--target-dir", "--profile", "--jobs",
            "--color", "--config", "--message-format", "--git", "--path", "--branch", "--tag", "--rev", "--registry", "--index", "--version", "--vers",
            "--root", "--exclude", "--lockfile-path", "--rename", "--edition", "--name", "--vcs", "--artifact-dir", "--crate-type", "--depth",
            "--format", "--precise", "--explain",
        ],
        "vqhVrfn",
        [
            "--release", "--all-features", "--no-default-features", "--locked", "--frozen", "--offline", "--verbose", "--quiet", "--help", "--list",
            "--workspace", "--all", "--all-targets", "--lib", "--bins", "--examples", "--tests", "--benches", "--no-run", "--no-fail-fast", "--doc",
            "--force", "--debug", "--keep-going", "--ignore-rust-version", "--dry-run", "--no-deps", "--open", "--dev", "--build", "--optional",
            "--no-optional", "--allow-dirty", "--allow-staged", "--allow-no-vcs", "--broken-code", "--no-verify", "--recursive", "--timings",
        ],
        Exact: true,
        EqualsValue: true);

    /// <summary>
    /// What cargo's options name: the manifest, the directory and the settings it builds by, the package, target and
    /// features whose code it builds and runs, and where it takes a crate from - git, a path, a registry, an index, a version.
    /// </summary>
    private static readonly (string Option, Hands As)[] CargoNamed =
    [
        ("--manifest-path", Hands.Configured), ("-C", Hands.Configured), ("-Z", Hands.Configured), ("--config", Hands.Configured),
        ("-p", Hands.Configured), ("--package", Hands.Configured), ("--bin", Hands.Configured), ("--example", Hands.Configured),
        ("--test", Hands.Configured), ("--bench", Hands.Configured), ("-F", Hands.Configured), ("--features", Hands.Configured),
        ("--target", Hands.Configured), ("--target-dir", Hands.Configured), ("--git", Hands.Configured), ("--path", Hands.Configured),
        ("--branch", Hands.Configured), ("--tag", Hands.Configured), ("--rev", Hands.Configured), ("--registry", Hands.Configured),
        ("--index", Hands.Configured), ("--version", Hands.Configured), ("--vers", Hands.Configured), ("--root", Hands.Configured),
    ];

    /// <summary>
    /// The go command's build and test flags, as Go 1.25's help names them: each by its exact spelling, a long one with one
    /// dash or two and any one's value after an <c>=</c> too, as Go's flag package reads them; <c>-args</c> hands every word
    /// after it to the test binary.
    /// </summary>
    private static readonly WrapperReading GoReading = new(
        "Copf",
        [
            "-asmflags", "-buildmode", "-compiler", "-gccgoflags", "-gcflags", "-installsuffix", "-ldflags", "-mod", "-modfile", "-overlay", "-pgo",
            "-pkgdir", "-tags", "-toolexec", "-coverpkg", "-covermode", "-exec", "-run", "-skip", "-bench", "-benchtime", "-count", "-cpu", "-parallel",
            "-timeout", "-shuffle", "-coverprofile", "-cpuprofile", "-memprofile", "-blockprofile", "-mutexprofile", "-trace", "-outputdir", "-fuzz",
            "-fuzztime", "-fuzzminimizetime", "-list", "-vet", "-vettool",
        ],
        "acdehmntuvx",
        [
            "-race", "-msan", "-asan", "-cover", "-linkshared", "-trimpath", "-work", "-json", "-short", "-failfast", "-benchmem", "-modcacherw",
            "-buildvcs", "-deps", "-test", "-find", "-export", "-compiled", "-retracted", "-versions", "-reuse", "-help",
        ],
        LongWithout: ["-args"],
        Exact: true,
        OneDash: true);

    /// <summary>
    /// What the go command's flags name: the programs it runs its tools and its binaries under, the files that stand in for
    /// a package's own, the module file, the flags and tags its tools build by, and the directory it builds in.
    /// </summary>
    private static readonly (string Option, Hands As)[] GoNamed =
    [
        ("-toolexec", Hands.Program), ("-exec", Hands.Program), ("-vettool", Hands.Program), ("-overlay", Hands.Configured),
        ("-modfile", Hands.Configured), ("-ldflags", Hands.Configured), ("-gcflags", Hands.Configured), ("-asmflags", Hands.Configured),
        ("-gccgoflags", Hands.Configured), ("-tags", Hands.Configured), ("-mod", Hands.Configured), ("-compiler", Hands.Configured),
        ("-C", Hands.Configured), ("-pkgdir", Hands.Configured), ("-pgo", Hands.Configured),
    ];

    /// <summary>
    /// dotnet's own options before its command - the host's - as .NET 10's help names them, each by its exact spelling, a
    /// long one's value after an <c>=</c> too: its help, its information and its lists run nothing.
    /// </summary>
    private static readonly WrapperReading DotnetHostReading = new(
        string.Empty,
        ["--additionalprobingpath", "--depsfile", "--runtimeconfig", "--fx-version", "--roll-forward", "--additional-deps"],
        "d",
        ["--diagnostics"],
        Without: "h",
        LongWithout: ["--help", "--info", "--list-sdks", "--list-runtimes", "--version"],
        Exact: true,
        EqualsValue: true);

    /// <summary>
    /// dotnet's own options - the host's - and its commands', as .NET 10's help names them, each by its exact spelling, a long
    /// one's value after an <c>=</c> too, and MSBuild's switches its builds pass on, a value after a <c>:</c>.
    /// </summary>
    private static readonly WrapperReading DotnetReading = new(
        "cfrovasptl",
        [
            "--additionalprobingpath", "--depsfile", "--runtimeconfig", "--fx-version", "--roll-forward", "--additional-deps", "--configuration",
            "--framework", "--runtime", "--output", "--verbosity", "--arch", "--os", "--source", "--configfile", "--version", "--add-source",
            "--tool-path", "--tool-manifest", "--project", "--property", "--target", "--logger", "--test-adapter-path", "--settings", "--collect",
            "--filter", "--results-directory", "--diag", "--launch-profile", "--package-directory", "--blame-hang-timeout", "--blame-crash-dump-type",
            "--blame-hang-dump-type", "--name", "-property", "-restoreProperty", "-target", "-logger", "-distributedLogger", "-verbosity",
            "-maxcpucount", "-consoleLoggerParameters", "-clp", "-warnaserror", "-noWarn", "-getProperty", "-getItem", "-getTargetResult",
        ],
        "hdgm",
        [
            "--info", "--list-sdks", "--list-runtimes", "--help", "--diagnostics", "--no-restore", "--no-build", "--no-dependencies", "--force",
            "--interactive", "--nologo", "--self-contained", "--sc", "--no-self-contained", "--global", "--local", "--prerelease", "--no-cache",
            "--ignore-failed-sources", "--allow-downgrade", "--create-manifest-if-needed", "--disable-parallel", "--no-incremental", "--list-tests",
            "--blame", "--blame-crash", "--blame-hang", "--no-launch-profile", "--use-current-runtime", "--ucr", "--include-symbols", "--include-source",
            "--serviceable", "--verify-no-changes", "-restore", "-graph", "-noLogo", "-nologo", "-interactive", "-tl", "-terminalLogger", "-bl",
            "-binaryLogger", "-nr", "-nodeReuse", "-noConsoleLogger", "-noAutoResponse", "-detailedSummary", "-ds", "-isolateProjects", "-lowPriority",
        ],
        Exact: true,
        EqualsValue: true,
        ColonValue: true);

    /// <summary>
    /// What dotnet's options name: the assemblies and dependencies its host loads and the runtime it starts on; the sources,
    /// the file of NuGet's settings and the version it takes a package from, where it puts a tool; the project, the
    /// properties and the targets a build runs; the loggers, test adapters, settings and collectors it loads; a launch
    /// profile.
    /// </summary>
    private static readonly (string Option, Hands As)[] DotnetNamed =
    [
        ("--additionalprobingpath", Hands.Loaded), ("--depsfile", Hands.Loaded), ("--additional-deps", Hands.Loaded),
        ("--runtimeconfig", Hands.Configured), ("--fx-version", Hands.Configured), ("--roll-forward", Hands.Configured), ("-s", Hands.Configured),
        ("--source", Hands.Configured), ("--add-source", Hands.Configured), ("--configfile", Hands.Configured), ("--version", Hands.Configured),
        ("--tool-path", Hands.Configured), ("--tool-manifest", Hands.Configured), ("-p", Hands.Configured), ("--project", Hands.Configured),
        ("--property", Hands.Configured), ("-property", Hands.Configured), ("-restoreProperty", Hands.Configured), ("-t", Hands.Configured),
        ("--target", Hands.Configured), ("-target", Hands.Configured), ("-l", Hands.Configured), ("--logger", Hands.Configured),
        ("-logger", Hands.Loaded), ("-distributedLogger", Hands.Loaded), ("-a", Hands.Configured), ("--test-adapter-path", Hands.Loaded),
        ("--settings", Hands.Configured), ("--collect", Hands.Configured), ("--launch-profile", Hands.Configured),
        ("--package-directory", Hands.Configured),
    ];

    /// <summary>
    /// The options of <c>dotnet tool exec</c> and <c>dnx</c> that take the next word as their value: the one owner of them,
    /// which the walk of the programs a command runs reads past (<see cref="ToolAt"/>) and dnx's row of the table reads by.
    /// </summary>
    private static readonly string[] ToolRunnerValued = ["--version", "--source", "--add-source", "--configfile", "--verbosity", "-v"];

    /// <summary><c>yarn workspaces foreach</c>'s own options, as Yarn 4's help names them, each by its exact spelling, a long one's value after an <c>=</c> too.</summary>
    private static readonly WrapperReading YarnForeachReading = new(
        "j",
        ["--jobs", "--from", "--include", "--exclude"],
        "ARWvpitn",
        ["--all", "--recursive", "--worktree", "--verbose", "--parallel", "--interlaced", "--topological", "--topological-dev", "--no-private", "--dry-run", "--since"],
        Exact: true,
        EqualsValue: true);

    /// <summary>
    /// Every interpreter and package runner whose command line names what it runs, and how it reads its own words up to it -
    /// the one table of them, which <see cref="Handed"/> reads every command by, each grammar whole as a wrapper's is
    /// (<see cref="WrapperReading"/>), each option as the program's own help names it (Python 3.14, Node 24, Perl 5.40,
    /// Ruby 3.4, PHP 8.4, R 4.5, Deno 2.5, Bun 1.3, npm 11, pnpm 10, Yarn 4, uv 0.9, pipx 1.7, pip 25, RubyGems 3.6,
    /// cargo 1.91, Go 1.25, .NET 10): the code each runs - Python's <c>-c</c>, Node's <c>-e</c>, <c>--eval</c>, <c>-p</c>,
    /// <c>--print</c> and <c>-pe</c>, Perl's <c>-e</c>, <c>-E</c> and <c>-F</c>'s pattern, Ruby's <c>-e</c>, PHP's
    /// <c>-r</c>, <c>-B</c>, <c>-R</c> and <c>-E</c>, R's and <c>Rscript</c>'s <c>-e</c>, <c>deno eval</c>'s and
    /// <c>deno repl --eval</c>'s, Bun's <c>-e</c>, <c>--eval</c>, <c>-p</c>, <c>--print</c>, <c>--define</c> and JSX
    /// factories, <c>bun exec</c>'s and the command <c>npm explore</c> runs; the script each runs - its first word that is
    /// no option, where no code or script option stands for it, PHP's <c>-f</c> and <c>-F</c>, R's <c>-f</c>,
    /// <c>node --run</c>'s, <c>deno run</c>'s and <c>serve</c>'s, <c>bun run</c>'s and each package manager's
    /// <c>run</c>'s - and each test file a test runner runs (<c>deno test</c>, <c>node --test</c>, <c>bun test</c>,
    /// <c>go test</c>); the module Python's <c>-m</c> runs, read in turn where the table reads it (<c>python -m pip</c>);
    /// what each loads beside it - Node's <c>-r</c>, <c>--import</c> and <c>--loader</c>, Perl's <c>-M</c>, <c>-m</c>,
    /// <c>-I</c> and <c>-d:</c>, Ruby's <c>-r</c> and <c>-I</c>, PHP's <c>-z</c>, Python's <c>-W</c> categories,
    /// <c>Rscript</c>'s default packages, Deno's and Bun's preloads, the packages uvx runs with; each package an install
    /// takes, whose code runs as it installs it or after - npm's, pnpm's, Yarn's, Bun's, Deno's, pip's, uv's, pipx's,
    /// RubyGems', cargo's, go's and dotnet's; where each takes what it runs from - a file of its settings (<c>php -c</c>,
    /// <c>-d</c>, <c>node --env-file</c>, <c>deno --config</c>, <c>--import-map</c>), a registry, an index, a project, a
    /// directory, a condition; the program R runs under, by <c>-d</c>, and runs by <c>R CMD</c>; and the package npx,
    /// bunx, <c>bun x</c>, <c>npm exec</c>, <c>pnpm dlx</c>, <c>yarn dlx</c>, uvx, dnx and <c>pipx run</c> run, and the
    /// command npm, pnpm, Yarn, <c>uv run</c>, cargo and dotnet run, each by its name, which is read in turn as the program
    /// it is, the wrappers it runs through and the shells it starts among it (<see cref="WalkedFrom"/>).
    /// </summary>
    private static readonly InterpreterReading[] InterpreterReadings =
    [
        new(["python", "pythonw", "pypy"], PythonReading, ["-c"], Hands.Script, Named: PythonNamed),

        // The Windows launcher: its own -3, -3.12, -3.12-64, -V:3.12 and -0 choose or list the Pythons it hands the rest to.
        new(
            ["py"],
            PythonReading with { Optional = "023V", LongFlags = [.. PythonReading.LongFlags, "--list", "--list-paths"] },
            ["-c"],
            Hands.Script,
            Named: [.. PythonNamed, ("-V", Hands.Configured), ("-2", Hands.Configured), ("-3", Hands.Configured)]),
        new(
            ["node", "nodejs"],
            new(
                "eprC",
                [
                    "--eval", "--print", "-pe", "--import", "--loader", "--experimental-loader", "--require", "--conditions", "--input-type",
                    "--experimental-default-type", "--env-file", "--env-file-if-exists", "--title", "--inspect-port", "--debug-port", "--redirect-warnings",
                    "--report-dir", "--report-directory", "--report-filename", "--report-signal", "--heapsnapshot-signal", "--heapsnapshot-near-heap-limit",
                    "--diagnostic-dir", "--dns-result-order", "--icu-data-dir", "--openssl-config", "--tls-cipher-list", "--tls-keylog",
                    "--unhandled-rejections", "--watch-path", "--disable-warning", "--test-reporter", "--test-reporter-destination", "--test-name-pattern",
                    "--test-skip-pattern", "--test-concurrency", "--test-timeout", "--test-shard", "--test-isolation", "--secure-heap", "--secure-heap-min",
                    "--max-http-header-size", "--cpu-prof-dir", "--cpu-prof-name", "--cpu-prof-interval", "--heap-prof-dir", "--heap-prof-name",
                    "--heap-prof-interval", "--trace-event-categories", "--trace-event-file-pattern", "--snapshot-blob", "--run", "--max-old-space-size",
                    "--max-semi-space-size", "--stack-size", "--stack-trace-limit", "--allow-fs-read", "--allow-fs-write", "--localstorage-file",
                    "--experimental-config-file", "--experimental-sea-config", "--build-snapshot-config", "--use-largepages",
                ],
                "civh",
                [
                    "--check", "--interactive", "--version", "--help", "--inspect", "--inspect-brk", "--inspect-wait", "--enable-source-maps",
                    "--no-warnings", "--no-deprecation", "--trace-warnings", "--trace-deprecation", "--trace-uncaught", "--throw-deprecation",
                    "--pending-deprecation", "--abort-on-uncaught-exception", "--preserve-symlinks", "--preserve-symlinks-main",
                    "--experimental-vm-modules", "--experimental-strip-types", "--no-experimental-strip-types", "--experimental-transform-types",
                    "--experimental-test-coverage", "--experimental-detect-module", "--no-experimental-detect-module", "--experimental-require-module",
                    "--no-experimental-require-module", "--experimental-sqlite", "--experimental-websocket", "--experimental-wasm-modules",
                    "--experimental-permission", "--permission", "--allow-child-process", "--allow-worker", "--allow-addons", "--allow-wasi", "--expose-gc",
                    "--frozen-intrinsics", "--jitless", "--test", "--test-only", "--test-force-exit", "--test-update-snapshots", "--watch",
                    "--watch-preserve-output", "--no-addons", "--no-global-search-paths", "--zero-fill-buffers", "--force-fips", "--enable-fips",
                    "--use-openssl-ca", "--use-bundled-ca", "--use-system-ca", "--cpu-prof", "--heap-prof", "--prof", "--prof-process",
                    "--report-on-fatalerror", "--report-on-signal", "--report-uncaught-exception", "--report-compact", "--trace-sync-io", "--trace-exit",
                    "--trace-sigint", "--trace-tls", "--v8-options", "--completion-bash", "--insecure-http-parser", "--experimental-eventsource",
                    "--experimental-network-inspection", "--no-experimental-fetch", "--no-experimental-global-navigator", "--build-snapshot",
                    "--entry-url", "--experimental-addon-modules", "--experimental-import-meta-resolve", "--experimental-print-required-tla",
                    "--experimental-shadow-realm", "--experimental-test-module-mocks", "--experimental-test-snapshots",
                    "--experimental-worker-inspection", "--node-memory-debug", "--openssl-legacy-provider", "--openssl-shared-config",
                    "--force-context-aware", "--force-node-api-uncaught-exceptions-policy", "--no-extra-info-on-fatal-exception",
                    "--no-force-async-hooks-checks", "--trace-env", "--trace-promises", "--trace-require-module", "--verify-base-objects",
                ],
                Exact: true,
                EqualsValue: true),
            ["-e", "--eval", "-p", "--print", "-pe"],
            Hands.Script,
            Named:
            [
                ("-r", Hands.Loaded), ("--require", Hands.Loaded), ("--import", Hands.Loaded), ("--loader", Hands.Loaded),
                ("--experimental-loader", Hands.Loaded), ("--run", Hands.Script), ("--env-file", Hands.Configured),
                ("--env-file-if-exists", Hands.Configured), ("--experimental-config-file", Hands.Configured), ("--snapshot-blob", Hands.Loaded),
                ("--openssl-config", Hands.Configured), ("-C", Hands.Configured), ("--conditions", Hands.Configured), ("--test-reporter", Hands.Loaded),
                ("--experimental-sea-config", Hands.Configured), ("--build-snapshot-config", Hands.Configured),
            ],
            Every: ["--test"]),
        new(
            ["perl"],
            new("eEI", [], "acfghnpsStTuUvwWX", ["--help", "--version"], Optional: "CdDFiMmVx", Digits: "l0"),
            ["-e", "-E"],
            Hands.Script,
            Named: [("-M", Hands.Loaded), ("-m", Hands.Loaded), ("-I", Hands.Loaded), ("-d", Hands.Loaded), ("-F", Hands.Code), ("-x", Hands.Configured)]),
        new(
            ["ruby"],
            new(
                "eCEIr",
                ["--dump", "--encoding", "--external-encoding", "--internal-encoding", "--enable", "--disable"],
                "acdhlnpsSvwy",
                [
                    "--copyright", "--version", "--verbose", "--help", "--debug", "--jit", "--yjit", "--rjit", "--disable-gems", "--disable-did_you_mean",
                    "--disable-error_highlight", "--disable-syntax_suggest", "--disable-frozen-string-literal", "--enable-frozen-string-literal",
                    "--disable-all", "--enable-all",
                ],
                Optional: "FiKTWx",
                Digits: "0"),
            ["-e"],
            Hands.Script,
            Named: [("-r", Hands.Loaded), ("-I", Hands.Loaded), ("-C", Hands.Configured), ("-x", Hands.Configured)]),
        new(
            ["php"],
            new(
                "rBREcdfFStz",
                [
                    "--run", "--process-begin", "--process-code", "--process-end", "--php-ini", "--define", "--file", "--process-file", "--server",
                    "--docroot", "--zend-extension", "--rf", "--rfunction", "--rc", "--rclass", "--re", "--rextension", "--rz", "--rzendextension", "--ri",
                    "--rextinfo",
                ],
                "aCehHilmnqsvw?",
                [
                    "--interactive", "--no-chdir", "--profile-info", "--help", "--info", "--syntax-check", "--modules", "--no-php-ini", "--no-header",
                    "--hide-args", "--syntax-highlight", "--syntax-highlighting", "--strip", "--usage", "--version",
                ],
                LongOptional: ["--ini"]),
            ["-r", "-B", "-R", "-E", "--run", "--process-begin", "--process-code", "--process-end"],
            Hands.Script,
            Named:
            [
                ("-f", Hands.Script), ("--file", Hands.Script), ("-F", Hands.Script), ("--process-file", Hands.Script), ("-z", Hands.Loaded),
                ("--zend-extension", Hands.Loaded), ("-c", Hands.Configured), ("--php-ini", Hands.Configured), ("-d", Hands.Configured),
                ("--define", Hands.Configured), ("-t", Hands.Configured), ("--docroot", Hands.Configured),
            ]),
        new(
            ["Rscript"],
            new("e", [.. RLongValued, "--default-packages"], string.Empty, RLongFlags, Exact: true, EqualsValue: true),
            ["-e"],
            Hands.Script,
            Named: [("--default-packages", Hands.Loaded)]),

        // R CMD runs one of R's own tools - INSTALL a package, BATCH and Sweave a script, build and check a package's tests -
        // or any program with R's environment.
        new(
            ["R"],
            new("efdg", [.. RLongValued, "--file", "--debugger", "--debugger-args", "--gui", "--arch"], "qhs", RLongFlags, Exact: true, EqualsValue: true),
            ["-e"],
            null,
            Named:
            [
                ("-f", Hands.Script), ("--file", Hands.Script), ("-d", Hands.Program), ("--debugger", Hands.Program), ("-g", Hands.Configured),
                ("--gui", Hands.Configured), ("--arch", Hands.Configured), ("--debugger-args", Hands.Configured),
            ],
            Subcommands:
            [
                new(
                    "CMD",
                    Hands.Program,
                    Subcommands:
                    [
                        new("INSTALL", Hands.Installed, Hands.Installed), new("BATCH/Sweave/Stangle", Hands.Script),
                        new("build/check", Hands.Configured, Hands.Configured),
                    ]),
            ]),
        new(
            ["deno"],
            new(
                "Lcno",
                [
                    "--log-level", "--eval", "--eval-file", "--ext", "--import-map", "--config", "--cert", "--location", "--seed", "--conditions", "--preload",
                    "--require", "--v8-flags", "--filter", "--root", "--entrypoint", "--name", "--output", "--include", "--target", "--port", "--host",
                ],
                "qprhVAgf",
                [
                    "--quiet", "--print", "--check", "--no-check", "--no-remote", "--no-npm", "--no-config", "--cached-only", "--frozen", "--lock",
                    "--no-lock", "--reload", "--env-file", "--node-modules-dir", "--vendor", "--inspect", "--inspect-brk", "--inspect-wait", "--unstable",
                    "--help", "--version", "--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env", "--allow-run", "--allow-sys",
                    "--allow-ffi", "--allow-import", "--global", "--force", "--watch", "--parallel", "--doc", "--fail-fast", "--npm", "--jsr", "--lib",
                    "--serve", "--update", "--latest", "--recursive", "--dev",
                ],
                Exact: true,
                EqualsValue: true),
            ["--eval"],
            Hands.Script,
            Named:
            [
                ("--preload", Hands.Loaded), ("--require", Hands.Loaded), ("--eval-file", Hands.Loaded), ("-c", Hands.Configured),
                ("--config", Hands.Configured), ("--import-map", Hands.Configured), ("--conditions", Hands.Configured), ("--env-file", Hands.Configured),
                ("--cert", Hands.Configured), ("--v8-flags", Hands.Configured), ("--lock", Hands.Configured), ("--root", Hands.Configured),
                ("--entrypoint", Hands.Installed), ("--include", Hands.Loaded),
            ],
            Subcommands:
            [
                new("eval", Hands.Code), new("repl", null), new("run/serve", Hands.Script), new("task", Hands.Command), new("test/bench", Hands.Script, Hands.Script),
                new("install/i/add/cache/upgrade/outdated", Hands.Installed, Hands.Installed), new("compile", Hands.Script), new("init", Hands.Configured),
            ]),
        new(
            ["bun"],
            new(
                "eprcdlFt",
                [
                    "--eval", "--print", "--preload", "--cwd", "--env-file", "--config", "--tsconfig-override", "--define", "--loader", "--conditions",
                    "--main-fields", "--extension-order", "--port", "--shell", "--elide-lines", "--filter", "--console-depth", "--title",
                    "--unhandled-rejections", "--fetch-preconnect", "--max-http-header-size", "--dns-result-order", "--user-agent", "--jsx-factory",
                    "--jsx-fragment", "--jsx-import-source", "--jsx-runtime", "--install", "--registry", "--ca", "--cafile", "--outdir", "--outfile",
                    "--target", "--format", "--test-name-pattern", "--timeout", "--rerun-each", "--backend", "--omit",
                ],
                "bivhDEgf",
                [
                    "--bun", "--watch", "--hot", "--no-clear-screen", "--smol", "--silent", "--if-present", "--no-install", "--prefer-offline",
                    "--prefer-latest", "--inspect", "--inspect-wait", "--inspect-brk", "--expose-gc", "--no-deprecation", "--throw-deprecation",
                    "--zero-fill-buffers", "--no-addons", "--revision", "--version", "--help", "--no-env-file", "--no-macros", "--dev", "--optional", "--peer",
                    "--exact", "--global", "--frozen-lockfile", "--dry-run", "--force", "--no-save", "--save", "--trust", "--production", "--minify",
                    "--splitting", "--compile", "--only", "--todo", "--coverage",
                ],
                Exact: true,
                EqualsValue: true),
            ["-e", "--eval", "-p", "--print"],
            Hands.Script,
            Named:
            [
                ("-r", Hands.Loaded), ("--preload", Hands.Loaded), ("-c", Hands.Configured), ("--config", Hands.Configured), ("--cwd", Hands.Configured),
                ("--env-file", Hands.Configured), ("--tsconfig-override", Hands.Configured), ("-d", Hands.Code), ("--define", Hands.Code),
                ("-l", Hands.Configured), ("--loader", Hands.Configured), ("--conditions", Hands.Configured), ("--main-fields", Hands.Configured),
                ("--extension-order", Hands.Configured), ("-F", Hands.Configured), ("--filter", Hands.Configured), ("--shell", Hands.Configured),
                ("--jsx-factory", Hands.Code), ("--jsx-fragment", Hands.Code), ("--jsx-import-source", Hands.Loaded), ("--install", Hands.Configured),
                ("--registry", Hands.Configured), ("--ca", Hands.Configured), ("--cafile", Hands.Configured),
            ],
            Subcommands:
            [
                new("run", Hands.Script), new("x", Hands.Package), new("exec", Hands.Code), new("test/build", Hands.Script, Hands.Script),
                new("add/a/install/i/update/link", Hands.Installed, Hands.Installed), new("create/c", Hands.Package),
                new("publish", Hands.Configured, Hands.Configured),
                new(
                    "pm",
                    null,
                    Subcommands:
                    [
                        new("trust", Hands.Installed, Hands.Installed),
                        new("ls/bin/cache/hash/hash-string/hash-print/migrate/untrusted/default-trusted/whoami/pack/version/pkg", null),
                    ],
                    Closed: true),
                new("remove/rm/outdated/unlink/audit/info/why/init/upgrade/patch/patch-commit", null),
            ]),

        // npx's -c and --call hand a shell their command line, read as the script it is (StringRunners): no package runs then.
        new(
            ["npx"],
            new("pcw", NpmLongValued, "y", NpmLongFlags, Exact: true, EqualsValue: true),
            [],
            Hands.Package,
            Named: [("-p", Hands.Package), .. NpmNamed],
            Instead: ["-c", "--call"]),
        new(
            ["bunx"],
            new("p", ["--package"], string.Empty, ["--bun", "--silent", "--verbose", "--no-install"], Exact: true, EqualsValue: true),
            [],
            Hands.Package,
            Named: [("-p", Hands.Package), ("--package", Hands.Package)]),

        // npm explore runs a command in the directory of the package it names, through a shell: each word after it is code.
        new(
            ["npm"],
            new(
                "cw",
                [.. NpmLongValued, "--omit", "--include", "--install-strategy"],
                "ysqSDOEBgf",
                [.. NpmLongFlags, .. NpmInstallFlags],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Command,
            Named: NpmNamed,
            Subcommands:
            [
                new("exec/x", Hands.Package), new("run/run-script/rum/urn", Hands.Script),
                new(
                    "install/i/in/ins/inst/insta/instal/isnt/isnta/isntal/isntall/add/update/up/upgrade/udpate/link/ln/rebuild/rb/install-test/it",
                    Hands.Installed,
                    Hands.Installed),
                new("pack/publish", Hands.Configured, Hands.Configured), new("init/create", Hands.Package), new("explore", Hands.Configured, Hands.Code),
                new("config/c", null, Subcommands: [new("set", Hands.Configured, Hands.Configured), new("get/delete/list/ls/edit/fix", null)], Closed: true),
                new("set", Hands.Configured, Hands.Configured),
            ],
            Instead: ["-c", "--call"]),
        new(
            ["pnpm"],
            new(
                "CF",
                ["--dir", "--filter", "--reporter", "--loglevel", "--package", "--workspace-concurrency", "--registry"],
                "rwcsDPOEg",
                [
                    "--recursive", "--workspace-root", "--shell-mode", "--silent", "--parallel", "--stream", "--if-present", "--aggregate-output",
                    "--no-bail", "--sequential", "--reverse", "--save-dev", "--save-prod", "--save-optional", "--save-exact", "--save-peer", "--global",
                    "--frozen-lockfile", "--prefer-offline", "--offline", "--ignore-scripts", "--prod", "--dev", "--force", "--latest",
                ],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Command,
            Named:
            [
                ("--package", Hands.Package), ("-C", Hands.Configured), ("--dir", Hands.Configured), ("-F", Hands.Configured), ("--filter", Hands.Configured),
                ("--registry", Hands.Configured),
            ],
            Subcommands:
            [
                new("dlx", Hands.Package), new("exec", Hands.Program), new("run/run-script", Hands.Script),
                new("add/install/i/update/up/upgrade/link/ln/rebuild/rb/self-update", Hands.Installed, Hands.Installed),
                new("pack/publish", Hands.Configured, Hands.Configured), new("create", Hands.Package),
                new("env", null, Subcommands: [new("use/add", Hands.Installed, Hands.Installed), new("remove/rm/list/ls", null)], Closed: true),
                new("config/c", null, Subcommands: [new("set", Hands.Configured, Hands.Configured), new("get/delete/list", null)], Closed: true),
            ]),

        // yarn workspace names the workspace whose command the words after it are, read as Yarn's own again; workspaces foreach
        // runs one in each it chooses.
        new(
            ["yarn"],
            new(
                "p",
                ["--cwd", "--package", "--mode"],
                "qDPOETRiC",
                [
                    "--quiet", "--silent", "--verbose", "--dev", "--peer", "--optional", "--exact", "--tilde", "--caret", "--recursive", "--interactive",
                    "--cached", "--immutable", "--frozen-lockfile", "--production",
                ],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Command,
            Named: [("-p", Hands.Package), ("--package", Hands.Package), ("--cwd", Hands.Configured)],
            Subcommands:
            [
                new("dlx", Hands.Package), new("exec", Hands.Program), new("run", Hands.Script), new("add/up/upgrade/link", Hands.Installed, Hands.Installed),
                new("create", Hands.Package), new("workspace", Hands.Configured, Again: true),
                new(
                    "workspaces",
                    null,
                    Subcommands:
                    [
                        new(
                            "foreach",
                            null,
                            Reading: YarnForeachReading,
                            Named: [("--from", Hands.Configured), ("--include", Hands.Configured), ("--exclude", Hands.Configured)],
                            Again: true),
                        new("focus", Hands.Installed, Hands.Installed), new("list", null),
                    ],
                    Closed: true),
                new("global", null, Subcommands: [new("add/upgrade", Hands.Installed, Hands.Installed), new("remove/list/bin/dir", null)], Closed: true),
                new("plugin", null, Subcommands: [new("import", Hands.Installed), new("list/runtime/remove/check", null)], Closed: true),
                new("set", null, Subcommands: [new("version", Hands.Installed), new("resolution", null)], Closed: true),
                new("policies", null, Subcommands: [new("set-version", Hands.Installed)], Closed: true),
                new("config", null, Subcommands: [new("set", Hands.Configured, Hands.Configured), new("get/unset/delete/list", null)], Closed: true),
            ]),
        new(
            ["uvx"],
            new(
                "pw",
                [
                    "--from", "--with", "--with-editable", "--with-requirements", "--python", "--index", "--default-index", "--index-url",
                    "--extra-index-url", "--cache-dir", "--directory", "--project", "--config-file",
                ],
                "qvn",
                ["--quiet", "--verbose", "--isolated", "--offline", "--no-cache", "--refresh", "--help", "--version"],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Package,
            Named:
            [
                ("--from", Hands.Package), ("--with", Hands.Loaded), ("-w", Hands.Loaded), ("--with-editable", Hands.Loaded),
                ("--with-requirements", Hands.Loaded), ("-p", Hands.Program), ("--python", Hands.Program), ("--index", Hands.Configured),
                ("--default-index", Hands.Configured), ("--index-url", Hands.Configured), ("--extra-index-url", Hands.Configured),
                ("--cache-dir", Hands.Configured), ("--directory", Hands.Configured), ("--project", Hands.Configured), ("--config-file", Hands.Configured),
            ]),

        // pipx runpip runs pip in the environment it names, with the words after it.
        new(
            ["pipx"],
            new(
                string.Empty,
                ["--spec", "--python", "--index-url", "--pip-args", "--preinstall", "--suffix"],
                "qv",
                ["--quiet", "--verbose", "--no-cache", "--pypackages", "--system-site-packages", "--help", "--version", "--include-deps", "--force", "--global"],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Command,
            Named:
            [
                ("--spec", Hands.Package), ("--python", Hands.Program), ("--index-url", Hands.Configured), ("--pip-args", Hands.Configured),
                ("--preinstall", Hands.Installed),
            ],
            Subcommands: [new("run", Hands.Package), new("install/inject/upgrade", Hands.Installed, Hands.Installed), new("runpip", Hands.Configured, Hands.Installed)]),
        new(
            ["pip"],
            PipReading,
            [],
            null,
            Named: PipNamed,
            Subcommands:
            [
                new("install/download/wheel", Hands.Installed, Hands.Installed),
                new("config", null, Subcommands: [new("set", Hands.Configured, Hands.Configured), new("get/list/edit/unset/debug", null)], Closed: true),
                new("uninstall/list/show/freeze/check/search/cache/index/inspect/hash/completion/debug/help/lock", null),
            ],
            Closed: true),
        new(
            ["uv"],
            UvReading,
            [],
            null,
            Named: UvNamed,
            Subcommands:
            [
                new(
                    "pip",
                    null,
                    Subcommands: [new("install/sync", Hands.Installed, Hands.Installed), new("uninstall/list/show/freeze/check/tree/compile", null)],
                    Closed: true),
                new("add", Hands.Installed, Hands.Installed),
                new("run", Hands.Command),
                new(
                    "tool",
                    null,
                    Subcommands: [new("install/upgrade", Hands.Installed, Hands.Installed), new("run", Hands.Package), new("uninstall/list/dir/update-shell", null)],
                    Closed: true),
                new("python", null, Subcommands: [new("install", Hands.Installed, Hands.Installed), new("list/find/pin/dir/uninstall", null)], Closed: true),
                new("build", Hands.Configured),
                new("self", null, Subcommands: [new("update", Hands.Installed), new("version", null)], Closed: true),
                new("remove/sync/lock/export/tree/venv/publish/init/version/cache/help/format", null),
            ],
            Closed: true),

        // gem build runs the gemspec it is given, Ruby's code; pristine and rebuild build a gem's own again.
        new(
            ["gem"],
            GemTopReading,
            [],
            null,
            Named: GemNamed,
            Subcommands:
            [
                new("install/update/pristine/rebuild", Hands.Installed, Hands.Installed, GemReading), new("exec", Hands.Package, Reading: GemReading),
                new("build", Hands.Script, Reading: GemReading),
                new(
                    "sources",
                    null,
                    Reading: new("ar", ["--add", "--remove"], "lcufqVh", ["--list", "--clear-all", "--update", "--force", "--quiet", "--verbose", "--help"]),
                    Named: [("-a", Hands.Configured), ("--add", Hands.Configured)]),
                new(
                    "cert",
                    null,
                    Reading: new(
                        "abCKrsd",
                        ["--add", "--build", "--certificate", "--private-key", "--remove", "--sign", "--days"],
                        "lqVh",
                        ["--list", "--re-sign", "--quiet", "--verbose", "--help"]),
                    Named: [("-a", Hands.Configured), ("--add", Hands.Configured)]),
                new(
                    "uninstall/list/search/info/specification/environment/query/outdated/cleanup/contents/dependency/help/which/fetch/lock/"
                        + "owner/push/rdoc/signin/signout/stale/unpack/yank/check/open",
                    null,
                    Reading: GemReading),
            ],
            Closed: true),

        // cargo's +toolchain chooses the toolchain rustup runs it from; any command it does not name is a cargo-<name> program it
        // finds, or an alias its settings give.
        new(
            ["cargo"],
            CargoTopReading,
            [],
            Hands.Command,
            Named: CargoNamed,
            Subcommands:
            [
                new("+*", null, Again: true, Word: Hands.Configured),
                new("install/add", Hands.Installed, Hands.Installed, CargoReading),
                new(
                    "run/r/build/b/check/c/test/t/bench/doc/d/clippy/fmt/fix/rustc/rustdoc/fetch/vendor/package/publish/update/metadata/tree/clean/"
                        + "remove/rm/new/init/search/uninstall/login/logout/owner/yank/locate-project/generate-lockfile/pkgid/verify-project/version/help/"
                        + "report/info",
                    null,
                    Reading: CargoReading),
            ]),

        // go run hands every word after its package to the program it builds; go test reads its own flags among its packages.
        new(
            ["go"],
            new(string.Empty, [], "h", ["-help"], Exact: true, OneDash: true),
            [],
            null,
            Subcommands:
            [
                new("run", Hands.Script, Hands.Script, GoReading, GoNamed, Interspersed: false),
                new("test/generate", Hands.Script, Hands.Script, GoReading, GoNamed),
                new("install/get", Hands.Installed, Hands.Installed, GoReading, GoNamed),
                new("tool", Hands.Command, Reading: GoReading, Named: GoNamed),
                new(
                    "mod",
                    null,
                    Reading: GoReading,
                    Subcommands: [new("download", Hands.Installed, Hands.Installed), new("tidy/init/edit/graph/vendor/verify/why", null)],
                    Closed: true),
                new("work", null, Reading: GoReading, Subcommands: [new("use/init", Hands.Configured, Hands.Configured), new("edit/sync/vendor", null)], Closed: true),
                new("build/vet/list/clean/fix/fmt/doc/env/version/bug/telemetry/help", null, Reading: GoReading, Named: GoNamed),
            ],
            Closed: true),

        // dotnet runs an application by its file, or a dotnet-<name> program or a local tool by its name; its builds take
        // the project they build, whose targets run; dotnet watch runs one of its own commands.
        new(
            ["dotnet"],
            DotnetHostReading,
            [],
            Hands.Command,
            Named: DotnetNamed,
            Subcommands:
            [
                new(
                    "tool",
                    null,
                    Reading: DotnetReading,
                    Subcommands:
                    [
                        new("install/update", Hands.Installed, Hands.Installed), new("run", Hands.Command), new("exec", Hands.Package),
                        new("uninstall/list/restore/search", null),
                    ],
                    Closed: true),
                new("exec", Hands.Program, Reading: DotnetReading),
                new("build/test/publish/pack/restore/clean/msbuild/format/vstest/build-server/store", Hands.Configured, Hands.Configured, DotnetReading),
                new("run", Hands.Script, Reading: DotnetReading),
                new("watch", null, Reading: DotnetReading, Again: true),
                new("add", Hands.Configured, Reading: DotnetReading, Subcommands: [new("package/reference", Hands.Installed, Hands.Installed)], Stays: true),
                new("sln/solution", Hands.Configured, Hands.Configured, DotnetReading),
                new(
                    "nuget",
                    null,
                    Reading: DotnetReading,
                    Subcommands:
                    [
                        new("add/update", null, Subcommands: [new("source", Hands.Configured, Hands.Configured), new("client-cert", null)], Closed: true),
                        new("trust", Hands.Configured, Hands.Configured),
                        new("config", null, Subcommands: [new("set", Hands.Configured, Hands.Configured), new("get/unset/paths", null)], Closed: true),
                        new("delete/disable/enable/list/locals/push/remove/sign/verify/why", null),
                    ],
                    Closed: true),
                new(
                    "package/reference",
                    null,
                    Reading: DotnetReading,
                    Subcommands: [new("add/update", Hands.Installed, Hands.Installed), new("remove/list/search", null)],
                    Closed: true),
                new("new", Hands.Configured, Reading: DotnetReading, Subcommands: [new("install/update", Hands.Installed, Hands.Installed), new("uninstall/list/search/details", null)]),
                new(
                    "workload",
                    null,
                    Reading: DotnetReading,
                    Subcommands:
                    [
                        new("install/update/restore/repair", Hands.Installed, Hands.Installed), new("list/search/uninstall/clean/config/history", null),
                    ],
                    Closed: true),
                new("remove/list/sdk/dev-certs/user-secrets/user-jwts/help/completions", null, Reading: DotnetReading),
            ]),
        new(
            ["dnx"],
            new(
                "v",
                [.. ToolRunnerValued.Where(option => option.StartsWith("--", StringComparison.Ordinal))],
                "y",
                ["--yes", "--interactive", "--prerelease", "--allow-roll-forward"],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Package,
            Named: [("--version", Hands.Configured), ("--source", Hands.Configured), ("--add-source", Hands.Configured), ("--configfile", Hands.Configured)]),
    ];

    /// <summary>What a word an interpreter or a package runner is handed is to it (<see cref="InterpreterReadings"/>).</summary>
    private enum Hands
    {
        /// <summary>Code it runs, in place of a script.</summary>
        Code,

        /// <summary>A script it runs, in place of its first word that is no option: a file, or a project's script by its name.</summary>
        Script,

        /// <summary>A module it runs as its program, in place of a script: Python's <c>-m</c>.</summary>
        Module,

        /// <summary>A package it runs, by its name.</summary>
        Package,

        /// <summary>A command of its own it runs, by its name, which may be a project's script or a program it finds.</summary>
        Command,

        /// <summary>A program it runs.</summary>
        Program,

        /// <summary>What it loads beside what it runs: a module, a library, a loader, the place it loads them from.</summary>
        Loaded,

        /// <summary>A package it installs, by its name, a file or a place: code that runs as it installs it, or after.</summary>
        Installed,

        /// <summary>
        /// Where it takes the code it runs from, or what chooses that code: a file of its settings, a registry, an index, a
        /// project, a directory, a condition, a version.
        /// </summary>
        Configured,
    }

    /// <summary>Python's own options that take a value, each spelled whole (<c>-W</c>, <c>--check-hash-based-pycs</c>), as its one owner reads them (<see cref="PythonReading"/>).</summary>
    internal static IReadOnlyList<string> PythonValued => [.. PythonReading.Valued.Select(letter => $"-{letter}"), .. PythonReading.LongValued];

    /// <summary>Python's own options that take none, each spelled whole (<c>-B</c>, <c>--version</c>), as its one owner reads them (<see cref="PythonReading"/>).</summary>
    internal static IReadOnlyList<string> PythonFlags => [.. PythonReading.Flags.Select(letter => $"-{letter}"), .. PythonReading.LongFlags];

    /// <summary>Every row of the one table of interpreters and package runners (<see cref="InterpreterReadings"/>), as help lists them.</summary>
    internal static string InterpretersSaid => string.Join("; ", InterpreterReadings.Select(reading => reading.Said));

    /// <summary>
    /// Whether <paramref name="name"/>, a program's name (<see cref="Name"/>), is <paramref name="program"/>'s without regard
    /// to case, or that name with its version after it - digits, parted by dots (<c>python3.12</c>, <c>php8.4</c>): the one
    /// reading of a program named with its version.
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

        // Nothing after it, or digits parted by dots: no dot first, last or beside another.
        var digit = name.Length == program.Length;

        foreach (var character in name.AsSpan(program.Length))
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

    /// <summary>The row of the one table of interpreters and package runners that reads the program <paramref name="name"/> (<see cref="Name"/>) names, or null.</summary>
    private static InterpreterReading? Row(string name)
        => InterpreterReadings.FirstOrDefault(reading => reading.Programs.Any(program => IsVersionOf(name, program)));

    /// <summary>
    /// Each word among <paramref name="words"/> that may be the program the command runs (<see cref="ProgramsAt"/>), named so,
    /// with the words after it, which that program reads by its own grammar - and each variable a wrapper among them gives
    /// the command it runs (<see cref="PairsHanded"/>): <c>stdbuf env FOO=1 x</c>.
    /// </summary>
    /// <param name="words">A command's words, its environment before them.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words; null where that was not kept.</param>
    /// <exception cref="NotSupportedException">
    /// A wrapper's or a runner's own words this cannot read, named as the one reading of them names it: any word after it
    /// may be the program it runs.
    /// </exception>
    private static IEnumerable<HandedRun> ProgramsHanded(IReadOnlyList<string> words, IReadOnlyList<string>? quoted)
    {
        var programs = Programs(words, quoted);

        if (programs.Why is { } why)
        {
            throw new NotSupportedException(why);
        }

        return programs.At.Order().SelectMany(at => PairsHanded(CommandWords.From(words, at))
            .Prepend(new HandedRun(words[at], Names: ProgramNamed) { After = CommandWords.From(words, at + 1) }));
    }

    /// <summary>
    /// What each interpreter and package runner among <paramref name="command"/>'s words is handed to run
    /// (<see cref="InterpreterReadings"/>), read at each word that may be a program the command runs (<see cref="ProgramsAt"/>)
    /// - and at each program, package, command or module one of them runs by its name, where it stands - as that one reads
    /// its own words: the value of each of its options that holds code or names what it runs, installs or loads, or where it
    /// takes that from, before its first word that is no option, or a <c>--</c>, or before an option whose value ends them
    /// (Python's <c>-m</c>); then that word, where no code or script option stands for it, as what it runs - and past a
    /// subcommand of its own (<c>deno run</c>, <c>npm exec</c>, <c>uv pip install</c>), its options again and the word after
    /// them, and each word after that one where it names more of the same (<c>npm install a b</c>). Each word read once: one
    /// that may be a program but stands among the words of one before it already read could be either, so what runs cannot
    /// be told.
    /// </summary>
    /// <param name="command">A command read: its words, its environment before them, how each stands to the shell, its redirects.</param>
    /// <exception cref="NotSupportedException">
    /// An interpreter or a package runner is given an option its grammar does not name, or a command a closed one does not
    /// name, so what follows it cannot be told; or a word may be what one is given or the program the command runs.
    /// </exception>
    private static List<HandedRun> Interpreted(AnalyzedCommand command)
    {
        var words = command.Words;
        var handed = new List<HandedRun>();
        var programs = new SortedSet<int>(ProgramsAt(words, command.Quoted));
        var walked = new HashSet<int>(programs);
        var read = -1;

        while (programs.Count > 0)
        {
            var at = programs.Min;
            programs.Remove(at);

            var name = Name(words[at]);

            if (Row(name) is not { } interpreter)
            {
                continue;
            }

            if (at <= read)
            {
                throw new NotSupportedException($"'{words[at]}' stands where it may be the program the command runs or what an interpreter before it is given, so what runs cannot be told, which this does not read");
            }

            read = HandedTo(interpreter, name, command, at, handed, programs, walked);
        }

        return handed;
    }

    /// <summary>
    /// What the interpreter or package runner at <paramref name="at"/> is handed to run, added to <paramref name="handed"/>,
    /// as its own reading reads its words, level by level - its own, then each subcommand's past it - a program, a package,
    /// a command or a module it runs by its name added to <paramref name="programs"/>, read in turn where it stands; the
    /// last of its words read: the first that is no option, or past a subcommand, the first after it - the one before that
    /// where it runs it by its name - or the last where each word after it is read.
    /// </summary>
    private static int HandedTo(InterpreterReading interpreter, string name, AnalyzedCommand command, int at, List<HandedRun> handed, SortedSet<int> programs, HashSet<int> walked)
    {
        var words = command.Words;
        var top = new Level(interpreter.Reading, interpreter.Named, interpreter.Operand, null, interpreter.Subcommands, interpreter.Closed, Again: false, Stays: false, Interspersed: true, name);
        var level = top;

        while (true)
        {
            var read = OptionsHanded(interpreter, level, name, words, at, handed);

            // A module it runs that the table reads as a program of its own, read in turn where it stands: python -m pip install x.
            if (read.Module is { } module)
            {
                programs.Add(module);
                return module - 1;
            }

            var operand = read.Operand;

            if (read.Stands || operand >= words.Count)
            {
                return Math.Min(operand, words.Count - 1);
            }

            if (level.Subcommands?.FirstOrDefault(subcommand => subcommand.Matches(words[operand])) is { } subcommand)
            {
                if (subcommand.Word is { } itself)
                {
                    handed.Add(Hand(itself, words[operand], name, level.By));
                }

                level = new Level(
                    subcommand.Reading ?? level.Reading,
                    subcommand.Named ?? level.Named,
                    subcommand.Operand,
                    subcommand.Rest,
                    subcommand.Subcommands,
                    subcommand.Closed,
                    subcommand.Again,
                    subcommand.Stays,
                    subcommand.Interspersed,
                    $"{level.By} {words[operand]}");
                at = operand;
                continue;
            }

            if (level.Closed)
            {
                throw new NotSupportedException($"'{words[operand]}' is no command of {level.By}'s this reads, which {level.By} refuses or another version of it may run, which this does not read");
            }

            if (level.Operand is not { } kind)
            {
                if (!level.Again)
                {
                    return Math.Min(operand, words.Count - 1);
                }

                // Past its own options, the words are its program's own again: yarn workspaces foreach run build.
                (level, at) = (top, operand - 1);
                continue;
            }

            // A program, a package or a command it runs by its name is read in turn where it stands - an interpreter it may be,
            // a wrapper, a shell - and reads the words after it by a grammar of its own, as a program a command runs does.
            if (kind is Hands.Program or Hands.Package or Hands.Command)
            {
                handed.Add(new HandedRun(words[operand], name, WhatItNames(kind, level.By, option: null)) { After = CommandWords.From(words, operand + 1) });
                programs.Add(operand);
                WalkedFrom(command, operand, handed, programs, walked);
                return operand - 1;
            }

            handed.Add(Hand(kind, words[operand], name, level.By));

            // Past what it names, the words are its program's own again (yarn workspace x run build), or its own still
            // (dotnet add x.csproj package y).
            if (level.Again || level.Stays)
            {
                (level, at) = (level.Again ? top : level, operand);
                continue;
            }

            if ((read.Every ? kind : level.Rest) is { } rest)
            {
                RestHanded(interpreter, level, rest, name, words, operand, handed);
                return words.Count - 1;
            }

            return operand;
        }
    }

    /// <summary>
    /// The value of each option the words from <paramref name="at"/> give, as <paramref name="level"/> reads them, that holds
    /// code or names what the interpreter runs, installs or loads, or where it takes that from, added to
    /// <paramref name="handed"/>; where its first word that is no option stands - the words' count where they end before
    /// one - whether an option stands for it (code, a script, a module, or what runs nothing of it), whether one makes every
    /// word after it what it is (<c>node --test</c>), and where a module it runs stands that the table reads in turn.
    /// </summary>
    /// <exception cref="NotSupportedException">The table reads a program of the module's name, given in its option's own word (<see cref="ModuleAt"/>).</exception>
    private static OptionsRead OptionsHanded(InterpreterReading interpreter, Level level, string name, IReadOnlyList<string> words, int at, List<HandedRun> handed)
    {
        var read = level.Reading.Read(CommandWords.From(words, at), level.By);
        var stands = false;
        var every = false;
        string? module = null;

        foreach (var (option, value) in read.Given)
        {
            // A short option is given by its letter, a long one - or one read by its exact spelling - as it is spelled.
            var spelled = option.Length == 1 ? $"-{option}" : option;

            if (interpreter.Code.Contains(spelled, StringComparer.Ordinal))
            {
                stands = true;

                if (value is not null)
                {
                    handed.Add(new HandedRun(value, name));
                }
            }
            else if (NamedBy(level.Named, spelled) is { } hands)
            {
                stands |= hands is Hands.Script or Hands.Module;

                if (value is not null)
                {
                    handed.Add(hands == Hands.Code ? new HandedRun(value, name) : new HandedRun(value, name, WhatItNames(hands, name, spelled)));
                    module = hands == Hands.Module ? value : module;
                }
            }
            else
            {
                stands |= interpreter.Instead?.Contains(spelled, StringComparer.Ordinal) == true;
            }

            every |= interpreter.Every?.Contains(spelled, StringComparer.Ordinal) == true;
        }

        var operand = read.At is { } first ? at + first : words.Count;

        return new OptionsRead(operand, stands, every, module is null ? null : ModuleAt(name, module, words, at, operand));
    }

    /// <summary>
    /// Where the module <paramref name="module"/> an option of the interpreter at <paramref name="at"/> names stands, where
    /// the table reads a program of its name (<c>python -m pip</c>), so it is read in turn as that program: the word its
    /// options end after, Python's <c>-m</c> ending them; null where the table reads none of its name.
    /// </summary>
    /// <exception cref="NotSupportedException">The module is given in its option's own word (<c>-mpip</c>), where no word of it stands to be read in turn.</exception>
    private static int? ModuleAt(string name, string module, IReadOnlyList<string> words, int at, int operand)
    {
        if (Row(Name(module)) is null)
        {
            return null;
        }

        return operand - 1 > at && words[operand - 1] == module
            ? operand - 1
            : throw new NotSupportedException($"'{module}' is a module {name} runs, given in its option's own word, whose own words after it this does not read");
    }

    /// <summary>
    /// Each word after <paramref name="operand"/> that is no option, what <paramref name="rest"/> says it is - each package
    /// <c>npm install</c> installs, each file <c>deno test</c> runs - added to <paramref name="handed"/>: the level's options
    /// read among them where it reads them so, each with the value it takes, and every word past a <c>--</c>, or past the
    /// first where it reads none among them (<c>go run</c>).
    /// </summary>
    private static void RestHanded(InterpreterReading interpreter, Level level, Hands rest, string name, IReadOnlyList<string> words, int operand, List<HandedRun> handed)
    {
        var dashed = !level.Interspersed;

        for (var next = operand + 1; next < words.Count; next++)
        {
            if (!dashed && words[next] == "--")
            {
                dashed = true;
            }
            else if (!dashed && words[next].Length > 1 && words[next][0] == '-')
            {
                // Its options from this word on, read as before its first: the loop goes on at the word they end before.
                next = OptionsHanded(interpreter, level, name, words, next - 1, handed).Operand - 1;
            }
            else
            {
                handed.Add(Hand(rest, words[next], name, level.By));
            }
        }
    }

    /// <summary>
    /// What the program, package or command an interpreter or a package runner runs by its name at <paramref name="at"/>
    /// runs in turn, as the one walk of the programs a command runs reads them (<see cref="Programs"/>) - <c>npx env FOO=1
    /// node x.js</c> runs node - each named so and read in turn where it stands; each variable a wrapper among them gives
    /// (<see cref="PairsHanded"/>); and each script a shell among them runs and each script file it runs by its name
    /// (<see cref="ShellHanded"/>). Walked once from each word: one the command's own walk reached was read so already.
    /// </summary>
    /// <exception cref="NotSupportedException">A wrapper's or a runner's own words among them this cannot read, named as the walk names them.</exception>
    private static void WalkedFrom(AnalyzedCommand command, int at, List<HandedRun> handed, SortedSet<int> programs, HashSet<int> walked)
    {
        if (!walked.Add(at))
        {
            return;
        }

        var words = CommandWords.From(command.Words, at);
        var walk = Programs(words, command.Quoted is { } quoted ? CommandWords.From(quoted, at) : null);

        if (walk.Why is { } why)
        {
            throw new NotSupportedException(why);
        }

        foreach (var program in walk.At.Order())
        {
            walked.Add(at + program);
            programs.Add(at + program);

            if (program > 0)
            {
                handed.Add(new HandedRun(words[program], Names: ProgramNamed) { After = CommandWords.From(words, program + 1) });
            }

            handed.AddRange(PairsHanded(CommandWords.From(words, program)));
            handed.AddRange(ShellHanded(command, at + program));
        }
    }

    /// <summary>
    /// What the shell at <paramref name="at"/> among <paramref name="command"/>'s words is handed, by the one reader of
    /// shells (<see cref="Into"/>) - each script it runs, whole, and each script file it runs by its name; where it runs a
    /// script by a grammar this does not read, each place its words name (<see cref="GrammarUnreadException"/>). None where
    /// the word names no shell.
    /// </summary>
    /// <exception cref="NotSupportedException">The shell's words hold what the reader of shells does not read, named.</exception>
    private static IEnumerable<HandedRun> ShellHanded(AnalyzedCommand command, int at)
    {
        var words = CommandWords.From(command.Words, at);
        var name = Name(words[0]);
        var files = new List<string>();
        IReadOnlyList<string>? scripts;

        try
        {
            scripts = Into(name, words, CommandWords.From(command.Quoted ?? [], at), command.Redirects, program: true, inputGiven: command.InputGiven, files);
        }
        catch (GrammarUnreadException unread)
        {
            return unread.Places;
        }

        return [.. files.Select(file => new HandedRun(file, name, $"the script '{name}' runs")), .. (scripts ?? []).Select(script => new HandedRun(script))];
    }

    /// <summary>
    /// Each variable a wrapper at the start of <paramref name="words"/> gives the command it runs, read as every variable a
    /// command is given is (<see cref="VariablesHanded"/>): env's pairs, cross-env's and cmake <c>-E env</c>'s; none for any
    /// other program.
    /// </summary>
    private static IEnumerable<HandedRun> PairsHanded(IReadOnlyList<string> words)
    {
        var name = Name(words[0]);
        IReadOnlyList<string> pairs = Is(name, "env") ? EnvWords(words).Pairs
            : Is(name, "cross-env", "cross-env-shell") ? CrossEnvSetters(words).Pairs
            : Is(name, "cmake") && CMakeRuns(words) is { } cmake ? cmake.Pairs
            : [];

        return VariablesHanded(pairs);
    }

    /// <summary>What <paramref name="word"/> is to the program <paramref name="name"/>, <paramref name="hands"/> saying it, as it is handed: code it runs, or a word that names what runs, as <paramref name="by"/> names it.</summary>
    private static HandedRun Hand(Hands hands, string word, string name, string by)
        => hands == Hands.Code ? new HandedRun(word, name) : new HandedRun(word, name, WhatItNames(hands, by, option: null));

    /// <summary>What the value of <paramref name="option"/>, spelled whole, is to the level whose options <paramref name="named"/> are; null where it names nothing it runs or loads.</summary>
    private static Hands? NamedBy((string Option, Hands As)[]? named, string option)
    {
        foreach (var (spelled, hands) in named ?? [])
        {
            if (spelled == option)
            {
                return hands;
            }
        }

        return null;
    }

    /// <summary>
    /// What a word <paramref name="hands"/> says names, as a refusal says it: <c>the script 'node' runs</c>,
    /// <c>what 'node' loads by '-r'</c>, <c>the package 'npm install' installs</c>,
    /// <c>where 'php' takes the code it runs from by '-c'</c>.
    /// </summary>
    /// <param name="hands">What the word is to the program.</param>
    /// <param name="name">The program, as the command names it - and its subcommands, where one names the word.</param>
    /// <param name="option">The option whose value the word is; null for a word that is no option's.</param>
    private static string WhatItNames(Hands hands, string name, string? option)
    {
        var by = option is null ? string.Empty : $" by '{option}'";

        return hands switch
        {
            Hands.Script => $"the script '{name}' runs{by}",
            Hands.Module => $"the module '{name}' runs{by}",
            Hands.Package => $"the package '{name}' runs{by}",
            Hands.Command => $"the command '{name}' runs{by}",
            Hands.Program => $"the program '{name}' runs{by}",
            Hands.Installed => $"the package '{name}' installs{by}",
            Hands.Configured => $"where '{name}' takes the code it runs from{by}",
            _ => $"what '{name}' loads{by}",
        };
    }

    /// <summary>
    /// One interpreter or package runner whose command line names what it runs - a row of the one table of them
    /// (<see cref="InterpreterReadings"/>).
    /// </summary>
    /// <param name="Programs">Its names, each also with its version after it (<see cref="IsVersionOf"/>).</param>
    /// <param name="Reading">How it reads its own words before what it runs (<see cref="WrapperReading.Read"/>).</param>
    /// <param name="Code">Its options whose value is code it runs, each spelled whole: <c>-e</c>, <c>--eval</c>.</param>
    /// <param name="Operand">What its first word that is no option is to it, where no option stands for it; null where it is nothing it runs.</param>
    /// <param name="Named">
    /// Its options whose value names what it runs, installs or loads, or where it takes that from, each spelled whole, with
    /// what that is to it.
    /// </param>
    /// <param name="Subcommands">Its subcommands it reads its own options on past, each with what the words after them are to it.</param>
    /// <param name="Instead">Its options with which it runs no first word that is no option, whose value runs elsewhere (npx's <c>-c</c>).</param>
    /// <param name="Every">Its options with which each word that is no option is what its first is (<c>node --test</c>'s files).</param>
    /// <param name="Closed">Whether a first word that names none of its subcommands is one this cannot read: refused, as an option its grammar does not name is.</param>
    private sealed record InterpreterReading(
        string[] Programs,
        WrapperReading Reading,
        string[] Code,
        Hands? Operand,
        (string Option, Hands As)[]? Named = null,
        SubcommandReading[]? Subcommands = null,
        string[]? Instead = null,
        string[]? Every = null,
        bool Closed = false)
    {
        /// <summary>
        /// Its names and what its command line names that it runs, as help lists them, its options apart:
        /// <c>node/nodejs -e --eval -p --print -pe -r --require --import ..., its script, each word after --test</c>, each
        /// subcommand by its names, its own subcommands after them in parentheses: <c>uv pip (install/sync ...) add run</c>.
        /// </summary>
        public string Said
        {
            get
            {
                string?[] parts =
                [
                    string.Join(' ', Code.Concat((Named ?? []).Select(named => named.Option))),
                    Operand switch
                    {
                        Hands.Script => "its script",
                        Hands.Package => "its package",
                        Hands.Command => "its command",
                        _ => null,
                    },
                    Every is { Length: > 0 } every ? $"each word after {string.Join(' ', every)}" : null,
                    Subcommands is { Length: > 0 } subcommands ? $"{Programs[0]} {string.Join(' ', subcommands.Select(subcommand => subcommand.Said))}" : null,
                ];

                return $"{string.Join('/', Programs)} {string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part)))}";
            }
        }
    }

    /// <summary>
    /// A subcommand of an interpreter's or a package runner's (<see cref="InterpreterReading.Subcommands"/>), read past its
    /// name as the level it stands at reads its words - by its own grammar where it has one - with what the words after it
    /// are to it.
    /// </summary>
    /// <param name="Names">
    /// Its names, parted by <c>/</c> - its aliases, <c>install/i/add</c> - a name ending in <c>*</c> any word that begins with
    /// what stands before it: cargo's <c>+toolchain</c>.
    /// </param>
    /// <param name="Operand">What its first word that is no option is to it; null where it is nothing it runs.</param>
    /// <param name="Rest">What each word after that one that is no option is to it - each package <c>npm install</c> installs; null where they are data.</param>
    /// <param name="Reading">How it reads its own words; the level's it stands at where null.</param>
    /// <param name="Named">Its options whose value names what it runs, installs or loads, or where it takes that from; the level's where null.</param>
    /// <param name="Subcommands">Its own subcommands, read past it as it is read past its program.</param>
    /// <param name="Closed">Whether a first word that names none of its subcommands is one this cannot read: refused, as an option its grammar does not name is.</param>
    /// <param name="Again">
    /// Whether, past the first word that is no option - past its own options where it names nothing - its words are its
    /// program's own again: <c>yarn workspace x run build</c>, <c>yarn workspaces foreach run build</c>.
    /// </param>
    /// <param name="Word">What its own word is to its program, where a value in it would choose what runs: cargo's <c>+toolchain</c>; null where it is its name alone.</param>
    /// <param name="Interspersed">Whether it reads its options among the words after its first that is no option, as most do; <c>go run</c> hands them all to what it runs.</param>
    /// <param name="Stays">
    /// Whether, past a first word that names none of its subcommands, its words are its own still, read as before it:
    /// <c>dotnet add x.csproj package y</c>.
    /// </param>
    private sealed record SubcommandReading(
        string Names,
        Hands? Operand,
        Hands? Rest = null,
        WrapperReading? Reading = null,
        (string Option, Hands As)[]? Named = null,
        SubcommandReading[]? Subcommands = null,
        bool Closed = false,
        bool Again = false,
        Hands? Word = null,
        bool Interspersed = true,
        bool Stays = false)
    {
        /// <summary>Its names, and its own subcommands' after them in parentheses, apart, as help lists them.</summary>
        public string Said => Subcommands is { Length: > 0 } subcommands ? $"{Names} ({string.Join(' ', subcommands.Select(subcommand => subcommand.Said))})" : Names;

        /// <summary>Whether <paramref name="word"/> names it: one of its names, or begins with what one ending in <c>*</c> holds before it.</summary>
        /// <param name="word">The first word after its level's own options that is no option.</param>
        public bool Matches(string word)
            => Names.Split('/').Any(name => name.EndsWith('*')
                ? word.Length >= name.Length && word.StartsWith(name[..^1], StringComparison.Ordinal)
                : name == word);
    }

    /// <summary>
    /// The level an interpreter's or a package runner's words are read at (<see cref="HandedTo"/>): how it reads its own -
    /// its program's, or a subcommand's past it, what a subcommand leaves out taken from the level it stands at - and what
    /// the words after them are to it, and what it is called, its subcommands after its name.
    /// </summary>
    /// <param name="Reading">How it reads its own words.</param>
    /// <param name="Named">Its options whose value names what it runs, installs or loads, or where it takes that from.</param>
    /// <param name="Operand">What its first word that is no option is to it.</param>
    /// <param name="Rest">What each word after that one that is no option is to it.</param>
    /// <param name="Subcommands">Its subcommands.</param>
    /// <param name="Closed">Whether a first word that names none of its subcommands is refused.</param>
    /// <param name="Again">Whether its words past that one are its program's own again.</param>
    /// <param name="Stays">Whether its words past that one are its own still.</param>
    /// <param name="Interspersed">Whether it reads its options among the words after that one.</param>
    /// <param name="By">What it is called: its program, as the command names it, and its subcommands after it.</param>
    private readonly record struct Level(
        WrapperReading Reading,
        (string Option, Hands As)[]? Named,
        Hands? Operand,
        Hands? Rest,
        SubcommandReading[]? Subcommands,
        bool Closed,
        bool Again,
        bool Stays,
        bool Interspersed,
        string By);

    /// <summary>What a level's options say (<see cref="OptionsHanded"/>).</summary>
    /// <param name="Operand">Where its first word that is no option stands - the words' count where they end before one.</param>
    /// <param name="Stands">Whether an option stands for that word: code, a script, a module, or what runs nothing of it.</param>
    /// <param name="Every">Whether an option makes each word that is no option what its first is.</param>
    /// <param name="Module">Where a module it runs stands that the table reads in turn as a program; null where none does.</param>
    private readonly record struct OptionsRead(int Operand, bool Stands, bool Every, int? Module);
}
