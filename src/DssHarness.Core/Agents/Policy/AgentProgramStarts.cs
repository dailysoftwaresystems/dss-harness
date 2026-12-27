using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Policy;

/// <summary>What a program's words have it start: the word or words that do, and the program with its words where they tell it.</summary>
/// <param name="By">The verb or the option that starts it, as the call gives it.</param>
/// <param name="Program">The program started, its version and scope off where it is a package's; null where the words do not tell it, or it is a script of the project's.</param>
/// <param name="Words">The program's own words, itself first.</param>
/// <param name="KeptIn">The directory of the project the verb looks for the program in before the PATH - an environment's, a package's; null where it looks in none.</param>
internal sealed record ProgramStarted(string By, string? Program, IReadOnlyList<string> Words, string? KeptIn)
{
    /// <summary>Which of the starting program's words the started one begins at: those before it are the starting program's own.</summary>
    public int At { get; init; }
}

/// <summary>How a program that keeps packages is held to run none of their scripts, which a shell reads.</summary>
internal enum PackageManager
{
    /// <summary>It keeps none.</summary>
    None,

    /// <summary>npm, and npx: by its environment (<see cref="AgentProgramStarts.HooksOff"/>), from the version whose sources ask it before each script (<see cref="AgentProgramStarts.NpmSince"/>).</summary>
    Npm,

    /// <summary>composer: by the options every verb of its takes (<see cref="AgentProgramStarts.ComposerOff"/>), from the version that heeds them before any script (<see cref="AgentProgramStarts.ComposerSince"/>).</summary>
    Composer,

    /// <summary>Any other of JavaScript's: by nothing that is proven for every place a package comes from, so by the isolation alone.</summary>
    Unproven,

    /// <summary>deno: what runs a script by the option that has it fetch nothing (<see cref="AgentProgramStarts.DenoOff"/>), what installs by the scripts it runs none of but where a file of its settings names some.</summary>
    Deno,

    /// <summary>uv: its <c>run</c> by its environment (<see cref="AgentProgramStarts.UvOff"/>), which installs nothing first; every other verb as those below.</summary>
    Uv,

    /// <summary>One whose packages run code of their own as they are built or installed - a <c>setup.py</c>, an extension - by the isolation alone, but for the verbs that read (<c>Quiet</c>).</summary>
    Builds,
}

/// <summary>What keeps a program from code of packages no agent wrote, where no isolation holds it.</summary>
/// <param name="Unheld">Why nothing does, as a sentence; null where something does.</param>
/// <param name="Given">The words given it right after its verb; none where its environment does it.</param>
/// <param name="Set">What its environment is set to.</param>
/// <param name="Said">What the answer says of it, after what the program came to.</param>
internal sealed record PackageHooks(string? Unheld, IReadOnlyList<string>? Given = null, IReadOnlyDictionary<string, string>? Set = null, string? Said = null)
{
    /// <summary>Whether <see cref="Given"/> stands before the call's first word, no verb: a script's.</summary>
    public bool First { get; init; }

    /// <summary>Whether <see cref="Unheld"/> is no matter of what holds the program: it is refused with isolation too.</summary>
    public bool Everywhere { get; init; }

    /// <summary>This one with <paramref name="next"/>, what keeps the program this one's starts.</summary>
    /// <param name="next">What keeps the next; null where nothing need.</param>
    public PackageHooks With(PackageHooks? next)
    {
        // A chain that names one program over and over is kept once.
        if (next is null || next == this)
        {
            return this;
        }

        var set = new Dictionary<string, string>(Set ?? new Dictionary<string, string>(), StringComparer.Ordinal);

        foreach (var (name, value) in next.Set ?? new Dictionary<string, string>())
        {
            set[name] = value;
        }

        return new(Unheld ?? next.Unheld, Given ?? next.Given, set, next.Said is not { } said || Said?.Contains(said, StringComparison.Ordinal) == true ? Said : Said + said) { First = First };
    }
}

/// <summary>
/// What a program's words have it start, and which everyday programs do their own work: the one table of the verbs and the
/// options by which a program an agent may run starts another, which the table of programs (<see cref="ProgramTable"/>)
/// reads no place for. Where the verb is followed by a program (<c>uv run pytest</c>, <c>npx eslint</c>) it is told, to be
/// judged as the call's own; where the program cannot be told, or is a script of the project's that a shell reads
/// (<c>npm run</c>), the call is refused.
/// </summary>
internal static class AgentProgramStarts
{
    /// <summary>
    /// A verb after which a program stands - one word, two that follow one another, or none where every word is the
    /// program's (npx) - with the options that may stand between, those that take a value in the next word apart. Any other
    /// option leaves the program untold. It looks for the program in <paramref name="KeptIn"/> of the project first; it starts
    /// a package's, named with a scope and a version (<paramref name="Packages"/>); and on Windows it may hand the words to
    /// cmd.exe (<paramref name="ByCmd"/>), so there it is untold.
    /// </summary>
    private sealed record Launch(string Verb, IReadOnlyList<string> Flags, IReadOnlyList<string> Valued, string? KeptIn = null, bool Packages = false, bool ByCmd = false);

    /// <summary>
    /// How one program starts another: by a verb a program follows (<paramref name="Launches"/>); by a verb whose program its
    /// words do not tell (<paramref name="Verbs"/>); by any verb but those that start nothing (<paramref name="Only"/>), for
    /// one whose every other verb is a script of the project's; by an option (<paramref name="Options"/>), in any
    /// shortening of a long one; or whatever its words (<paramref name="Whole"/>);
    /// by a word that holds one of <paramref name="Holding"/>, or letters in a bundle of options (<paramref name="Bundled"/>).
    /// <paramref name="Files"/>: a verb that is a source file is run as its own code, and starts nothing.
    /// <paramref name="Packages"/>: how it is held to run none of its packages' code, and <paramref name="Quiet"/> its verbs that run
    /// none by themselves; <paramref name="Outside"/>: the verbs that fetch and run a package or install for the machine;
    /// <paramref name="Fetched"/>: the word of an address or a package it would fetch and run, null where its words hold none;
    /// <paramref name="External"/>: how a verb that is none of its own starts another program;
    /// <paramref name="FilesOfWords"/>: one that reads its words of a file named after an <c>@</c>, and the verbs after which such a file is a build's;
    /// <paramref name="Commands"/>: the word that is itself a command, or names a program it starts, null where its words, on Windows or not, hold none;
    /// <paramref name="Another"/>: why any call of it, one that only reads too, may first run another version of itself; null where none does.
    /// </summary>
    private sealed record Starting(
        IReadOnlyList<Launch>? Launches = null,
        IReadOnlyList<string>? Verbs = null,
        IReadOnlyList<string>? Only = null,
        IReadOnlyList<string>? Options = null,
        bool Whole = false,
        IReadOnlyList<string>? Holding = null,
        string? Bundled = null,
        bool Files = false,
        PackageManager Packages = PackageManager.None,
        IReadOnlyList<string>? Quiet = null,
        IReadOnlyList<Outside>? Outside = null,
        Func<IReadOnlyList<string>, string?>? Fetched = null,
        Externals? External = null,
        IReadOnlyList<string>? FilesOfWords = null,
        Func<IReadOnlyList<string>, bool, string?>? Commands = null,
        string? Another = null);

    /// <summary>Verbs of a program that no work of an agent's holds, each alone or with one of <paramref name="Options"/>: <paramref name="Runs"/>, it fetches a package and runs it; <paramref name="Settings"/>, it writes settings of the user's; else it installs for the whole machine.</summary>
    private sealed record Outside(IReadOnlyList<string> Verbs, IReadOnlyList<string>? Options = null, bool Runs = false, bool Settings = false);

    /// <summary>How a program starts another by a verb that is none of its own (<paramref name="Verbs"/>): the one named <paramref name="Prefix"/> and the verb. <paramref name="Valued"/>: the options before a verb that take the next word.</summary>
    private sealed record Externals(string Prefix, IReadOnlyList<string> Verbs, IReadOnlyList<string> Valued);

    /// <summary>Where a Python project keeps its environment, whose programs its tools' verbs start before the PATH's.</summary>
    private const string Environment = ".venv";

    /// <summary>Where a JavaScript project keeps the programs of its packages.</summary>
    private const string Modules = "node_modules/.bin";

    private static readonly IReadOnlyList<string> UvFlags =
    [
        "--no-sync", "--frozen", "--locked", "--isolated", "--no-project", "--all-extras", "--all-groups", "--dev", "--no-dev", "--active", "--exact", "-q",
        "--quiet", "-v", "--verbose", "--offline", "--no-progress",
    ];

    private static readonly IReadOnlyList<string> UvValued = ["--with", "--extra", "--group", "--only-group", "--no-group", "-p", "--python", "--package", "--from"];

    /// <summary>The verbs of npm, pnpm and yarn that keep packages; each other but those that start a package's program runs a script of the project's.</summary>
    private static readonly IReadOnlyList<string> KeepsPackages =
    [
        "install", "i", "ci", "add", "remove", "rm", "uninstall", "un", "update", "up", "upgrade", "list", "ls", "ll", "la", "view", "info", "show",
        "why", "explain", "outdated", "audit", "pack", "dedupe", "prune", "ping", "search", "root", "prefix", "fund", "licenses", "help",
    ];

    private static readonly Starting Always = new(Whole: true);
    private static readonly Starting None = new();
    private static readonly Starting Make = new(Commands: AgentCommandWords.OfMake);
    private static readonly Starting Npx = new([Npm(string.Empty)], Packages: PackageManager.Npm, Commands: static (words, _) => AgentCommandWords.OfNpx(words));
    private static readonly Starting Pnpm = new([Npm("exec"), Npm("dlx")], Only: KeepsPackages, Packages: PackageManager.Unproven, Commands: static (words, _) => AgentCommandWords.OfNpmKind(words), Another: "whatever its verb it may first fetch and run the version of itself the project's package.json names");
    private static readonly Starting Yarn = new([Npm("dlx")], Only: KeepsPackages, Packages: PackageManager.Unproven, Commands: static (words, _) => AgentCommandWords.OfNpmKind(words), Another: "whatever its verb it may first run another yarn, the file the project's settings name or the version its package.json does, which it may fetch");
    private static readonly Starting Composer = new(
        Only:
        [
            "install", "update", "upgrade", "require", "remove", "show", "info", "validate", "outdated", "dump-autoload", "dumpautoload", "audit", "licenses",
            "why", "depends", "prohibits", "search", "status", "diagnose", "about", "list", "help", "clear-cache", "clearcache", "check-platform-reqs",
        ],
        Packages: PackageManager.Composer);
    private static readonly Starting Uv = new(
        [new("run", UvFlags, UvValued, Environment), new("tool run", UvFlags, UvValued, Packages: true)],
        Packages: PackageManager.Uv,
        Quiet: ["pip list", "pip show", "pip freeze", "pip check", "pip tree", "python list", "python find", "python dir", "tool list", "tool dir", "cache dir", "venv", "init", "help"],
        Outside: [new(["tool run"], Runs: true), new(["tool install", "tool upgrade", "tool uninstall", "tool update-shell", "python install", "python upgrade", "python uninstall", "python update-shell", "self update"])]);
    private static readonly Starting Conda = new(
        [new("run", ["--no-capture-output", "--live-stream", "-v"], ["-n", "--name", "-p", "--prefix"], ByCmd: true)], Packages: PackageManager.Builds, Quiet: ["run", "list", "info", "search", "env list", "compare", "help"]);
    private static readonly Starting Bundle = new([new("exec", [], [])], ["open"], Commands: static (words, _) => AgentCommandWords.OfBundle(words), Packages: PackageManager.Builds, Quiet: ["exec", "list", "show", "info", "check", "platform", "doctor", "version", "init", "help"]);
    private static readonly Starting Machine = new(Outside: [new([string.Empty])]);
    private static readonly Starting Pip = new(
        Verbs: ["config edit"], Options: ["--editor"], Packages: PackageManager.Builds,
        Quiet: ["list", "show", "freeze", "check", "index", "inspect", "hash", "cache", "config list", "config get", "config debug", "debug", "help"]);
    private static readonly Starting Maven = new(Holding: ["exec:", "exec-maven-plugin"], Commands: static (words, _) => AgentCommandWords.OfMaven(words), Fetched: words => words.Skip(1).FirstOrDefault(word => !word.StartsWith('-') && word.Count(letter => letter == ':') > 1));

    /// <summary>A C or C++ compiler's: a plugin, a wrapper, another place or name of its own tools, and a file its options are read from, which may hold any of them.</summary>
    internal static readonly IReadOnlyList<string> CompilerOptions = ["@", "-fplugin", "-fpass-plugin", "-load", "-B", "-wrapper", "-specs", "--specs", "--ld-path", "-fuse-ld=/", "-fuse-ld=.", "--config", "--prefix", "--gcc-toolchain"];

    /// <summary>rustc's: the program it links with or makes a library's list with, a code generator loaded, rustdoc's runner and builder of tests, and a file its options are read from.</summary>
    internal static readonly IReadOnlyList<string> RustcOptions =
        ["@", "linker=", "-Clinker", "--codegen=linker", "dlltool=", "-Cdlltool", "--codegen=dlltool", "-Zcodegen-backend", "--runtool", "--test-runtool", "--test-builder"];

    private static readonly Starting Compiler = new(Options: CompilerOptions);
    private static readonly Starting Rustc = new(Options: RustcOptions, Commands: static (words, _) => AgentCommandWords.OfRustc(words));

    private static readonly IReadOnlyDictionary<string, Starting> Programs = new Dictionary<string, Starting>(StringComparer.OrdinalIgnoreCase)
    {
        ["npm"] = new([Npm("exec"), Npm("x")], Only: KeepsPackages, Packages: PackageManager.Npm, Commands: static (words, _) => AgentCommandWords.OfNpmKind(words)), ["pnpm"] = Pnpm, ["pn"] = Pnpm, ["yarn"] = Yarn, ["yarnpkg"] = Yarn,
        ["npx"] = Npx, ["pnpx"] = Npx with { Packages = PackageManager.Unproven }, ["pnx"] = Npx with { Packages = PackageManager.Unproven }, ["bunx"] = Npx with { Packages = PackageManager.Unproven },
        ["uv"] = Uv, ["uvw"] = Uv, ["uvx"] = new([new(string.Empty, UvFlags, UvValued, Packages: true)], Outside: [new([string.Empty], Runs: true)]), ["pip"] = Pip,
        ["poetry"] = new([new("run", [], [], Environment, ByCmd: true)], ["shell"], Packages: PackageManager.Builds, Quiet: ["run", "check", "version", "env list", "env info", "env activate", "about", "list", "help"]),
        ["pipenv"] = new([new("run", [], [], Environment, ByCmd: true)], ["shell"], Packages: PackageManager.Builds, Quiet: ["run", "graph", "help"]),
        ["pipx"] = new(
            [new("run", ["--no-cache"], ["--spec", "--python"], Packages: true)], ["runpip"], Packages: PackageManager.Builds, Quiet: ["list", "environment", "help"],
            Outside: [new(["run"], Runs: true), new(["install", "install-all", "inject", "upgrade", "upgrade-all", "upgrade-shared", "reinstall", "reinstall-all", "uninstall", "uninstall-all", "ensurepath"])]),
        ["pdm"] = new(Verbs: ["run"], Packages: PackageManager.Builds, Quiet: ["info", "list", "search", "help"]), ["hatch"] = new(Verbs: ["run", "shell", "env run"], Packages: PackageManager.Builds, Quiet: ["status"]),
        ["bundle"] = Bundle, ["bundler"] = Bundle,
        ["gem"] = new(
            [new("exec", [], ["-g", "--gem"])], ["open"], Packages: PackageManager.Builds, Outside: [new(["exec"], Runs: true)],
            Quiet: ["list", "query", "search", "info", "which", "contents", "environment", "env", "specification", "outdated", "dependency", "build", "check", "stale", "help"]),
        ["conda"] = Conda, ["mamba"] = Conda, ["micromamba"] = Conda, ["pixi"] = new(Verbs: ["run", "exec", "shell"], Packages: PackageManager.Builds, Quiet: ["info", "search", "help"]),
        ["composer"] = Composer, ["composer.phar"] = Composer,
        ["cmake"] = new([new("-E env", [], []), new("-E time", [], [])], ["-E chdir", "-E __run_co_compile"], Commands: AgentCommandWords.OfCmake), ["make"] = Make, ["gmake"] = Make, ["mingw32-make"] = Make, ["nmake"] = new(Commands: AgentCommandWords.OfNmake), ["bmake"] = Make, ["ctest"] = new(Options: ["--build-and-test", "--test-command"]),
        ["dotnet"] = new(
            [Dnx("dnx"), Dnx("tool exec"), Dnx("tool execute"), Dnx("tool run")],
            Outside:
            [
                new(["dnx", "tool exec", "tool execute"], Runs: true), new(["tool install", "tool update", "tool uninstall"], ["-g", "--global", "--tool-path"]),
                new(["workload install", "workload update", "workload restore", "workload repair", "workload uninstall", "workload clean", "workload config", "new install", "new uninstall", "new update"]),
                new(["new"], ["-i", "--install", "-u", "--uninstall", "--update-apply"]),
                new(["nuget add", "nuget update", "nuget remove", "nuget enable", "nuget disable", "nuget config", "nuget trust", "nuget locals", "dev-certs", "user-secrets init", "user-secrets set", "user-secrets remove", "user-secrets clear", "user-jwts create", "user-jwts remove", "user-jwts clear", "user-jwts key"], Settings: true),
            ],
            Holding: ["DotNetHostPath"],
            Commands: static (words, _) => AgentCommandWords.OfDotnet(words),
            External: new(
                "dotnet-",
                [
                    "add", "build", "build-server", "clean", "dev-certs", "dnx", "exec", "format", "fsi", "help", "list", "msbuild", "new", "nuget", "pack", "package", "project", "publish", "reference", "remove", "restore",
                    "run", "sdk", "sln", "solution", "sql-cache", "store", "test", "tool", "user-jwts", "user-secrets", "vstest", "watch", "workload",
                ],
                ["--additionalprobingpath", "--additional-deps", "--fx-version", "--roll-forward", "--depsfile", "--runtimeconfig"]),
            FilesOfWords: ["build", "test", "publish", "pack", "restore", "msbuild", "clean", "run"]),
        ["dnx"] = new([Dnx(string.Empty)], Outside: [new([string.Empty], Runs: true)]),
        ["cargo"] = new(
            Outside: [new(["install", "uninstall"]), new(["login", "logout"], Settings: true)],
            Commands: static (words, _) => AgentCommandWords.OfCargo(words),
            External: new(
                "cargo-",
                [
                    "add", "b", "bench", "build", "c", "check", "clean", "clippy", "config", "d", "doc", "fetch", "fix", "fmt", "generate-lockfile", "help", "info", "init", "install", "locate-project", "login", "logout",
                    "metadata", "new", "owner", "package", "pkgid", "publish", "r", "read-manifest", "remove", "report", "rm", "run", "rustc", "rustdoc", "search", "t", "test", "tree", "uninstall", "update", "vendor",
                    "verify-project", "version", "yank",
                ],
                ["-C", "--config", "--color", "-Z"])),
        ["go"] = new(Verbs: ["generate"], Options: ["-vettool", "--vettool"], Commands: static (words, _) => AgentCommandWords.OfGo(words), Outside: [new(["install"]), new(["env"], ["-w", "--w", "-u", "--u"], Settings: true), new(["telemetry on", "telemetry off", "telemetry local"], Settings: true)], Fetched: words => PackageOf(words, "run", ["-a", "-n", "-v", "-x", "-race", "-msan", "-asan", "-cover", "-work", "-trimpath", "-modcacherw", "-linkshared", "-json"])),
        ["dart"] = new(Outside: [new(["install", "uninstall", "pub global"]), new(["pub token", "pub login", "pub logout"], Settings: true)], Fetched: words => PackageOf(words, "run", ["-v", "--verbose", "--enable-asserts"])),
        ["flutter"] = new(Outside: [new(["pub global", "upgrade", "downgrade", "channel"]), new(["config", "pub token", "pub login", "pub logout"], Settings: true)]), ["mvn"] = Maven, ["mvnDebug"] = Maven, ["mvnw"] = Maven, ["R"] = new([new("CMD", [], [])]), ["nix"] = new(Verbs: ["run", "shell", "develop", "fmt"], Outside: [new(["profile", "upgrade-nix"]), new(["registry"], Settings: true)]), ["nix-env"] = Machine, ["nix-channel"] = Machine,
        ["deno"] = new(
            Verbs: ["task", "x", "create"],
            Outside: [new(["install", "i", "uninstall"], ["-g", "--global"]), new(["upgrade"]), new([string.Empty], ["--allow-scripts"], Runs: true), new(["init"], ["--npm", "--jsr"], Runs: true)], Fetched: Address, Packages: PackageManager.Deno), ["bun"] = new([Npm("x")], Only: ["install", "i", "add", "a", "remove", "rm", "update", "outdated", "pm", "build", "test", "init", "audit", "why", "info"], Files: true, Packages: PackageManager.Unproven, Fetched: Address),

        // Programs that are nothing but a start of another, which the table of programs holds no row of.
        ["arch"] = Always, ["conhost"] = Always, ["toybox"] = Always, ["hyperfine"] = Always, ["socat"] = Always, ["ncat"] = Always, ["nc"] = Always, ["netcat"] = Always,
    };

    /// <summary>
    /// The everyday programs that do their own work and the table of programs holds no row of - compilers, builders, what
    /// reads and sorts text, linters and formatters - each with the options by which it starts another or loads one's code.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Starting> Everyday = new Dictionary<string, Starting>(StringComparer.OrdinalIgnoreCase)
    {
        ["cc"] = Compiler, ["c++"] = Compiler, ["gcc"] = Compiler, ["g++"] = Compiler, ["clang"] = Compiler, ["clang++"] = Compiler, ["clang-cl"] = Compiler,
        ["cl"] = new(Options: ["@", "-Bx", "/Bx", "-B1", "/B1", "-B2", "/B2", "-analyze:plugin", "/analyze:plugin"]), ["rustc"] = Rustc, ["rustdoc"] = Rustc,
        ["javac"] = new(Options: ["@", "-J", "-processor", "--processor-path"]), ["tsc"] = None, ["ninja"] = new(Commands: static (words, _) => AgentCommandWords.OfNinja(words)), ["msbuild"] = new(Commands: static (words, _) => AgentCommandWords.OfMsBuild(words)),
        ["meson"] = new(Verbs: ["devenv", "subprojects foreach"], Options: ["--wrapper", "--gdb", "--ninja-args", "--vs-args"]),
        ["cargo-nextest"] = None, ["jq"] = None, ["unzip"] = None, ["zip"] = new(Options: ["--unzip-command"], Bundled: "TT"), ["cat"] = None, ["head"] = None, ["tail"] = None, ["wc"] = None,
        ["sort"] = new(Options: ["--compress-program"]), ["split"] = new(Options: ["--filter"]), ["diff"] = None, ["grep"] = None, ["ls"] = None,
        ["ruff"] = None, ["black"] = None, ["eslint"] = None, ["prettier"] = None, ["shellcheck"] = None, ["clang-format"] = None,
        ["clang-tidy"] = new(Options: ["-load", "--load", "-extra-arg=-fplugin", "--extra-arg=-fplugin", "-extra-arg-before=-fplugin", "--extra-arg-before=-fplugin"]),
    };

    /// <summary>The options before a package manager's verb that take no value; after any other its verb cannot be told.</summary>
    private static readonly IReadOnlySet<string> Alone = new HashSet<string>(
    [
        "-g", "--global", "-D", "--save-dev", "--dev", "-E", "-O", "-P", "--prod", "--production", "-s", "--silent", "-q", "--quiet", "--verbose", "--json", "-y",
        "--yes", "--offline", "--frozen-lockfile", "--no-interaction", "-n",
    ], StringComparer.Ordinal);

    private static readonly IReadOnlyList<string> SourceFiles = [".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx"];

    /// <summary>The verbs of the package managers that read what is installed or a registry's lists, and run no script: none that takes a package's name to fetch it, as <c>view</c> does one of a git repository, or that starts a browser or a pager.</summary>
    private static readonly IReadOnlySet<string> ReadsPackages = new HashSet<string>(["list", "ls", "ll", "la", "why", "explain", "outdated", "ping", "search", "root", "prefix", "licenses"], StringComparer.Ordinal);

    /// <summary>The options npm and npx may be given where their environment keeps them from their packages' scripts: any other might take that back, for npm reads an option by any beginning that names one alone, and <c>-g</c> installs outside the agent's tree, where the PATH's programs are.</summary>
    private static readonly IReadOnlySet<string> Harmless = new HashSet<string>(
        [
            .. Alone.Except(["-g", "--global"]), "--save-exact", "--save-optional", "--save-prod", "--save-peer", "--no-save", "--no-audit", "--no-fund", "--no-progress", "--prefer-offline", "--legacy-peer-deps", "--omit=dev",
            "--include=dev", "--no", "--no-install", "--depth=0", "--dry-run",
        ],
        StringComparer.Ordinal);

    /// <summary>
    /// The options by which npm, and composer, work in another folder than the one they start in, which a call names in its <c>directory</c> alone: npm on Windows takes the folder of either option of its
    /// for its global one too, and a plain install there installs where npm was started, into that folder.
    /// </summary>
    private static readonly IReadOnlyList<string> NpmFolder = ["--prefix", "-C"], ComposerFolder = ["--working-dir", "-d"];

    /// <summary>The verbs of npm's that only ask - a registry, the person's account, what stands there - and are let by wherever they start: none that writes a project or its settings.</summary>
    private static readonly IReadOnlySet<string> AsksNpm = new HashSet<string>(["view", "v", "info", "show", "help", "help-search", "whoami", "doctor", "diff", "query", "sbom", "stars", "get"], StringComparer.Ordinal);

    /// <summary>What has npm stay in the folder it starts in though it is a workspace of one above.</summary>
    internal const string NpmApart = "--no-workspaces";

    /// <summary>
    /// The first npm that runs no script of a package where <see cref="HooksOff"/> says so, whatever the package comes from: read in its
    /// sources, which ask the setting before each script of a package installed, linked or packed from its directory, and hand it to
    /// the npm they start within the clone of one of a git repository. npm 10 runs the <c>prepare</c> of those two all the same.
    /// </summary>
    public static Version NpmSince { get; } = new(11, 0, 0);

    /// <summary>Where npm keeps its cache by itself, as npm reads it.</summary>
    private static string NpmCache => OperatingSystem.IsWindows() ? "${LOCALAPPDATA}/npm-cache" : "~/.npm";

    /// <summary>
    /// What keeps npm from the scripts of the packages it installs, in the environment it is started with, which goes before every
    /// file's setting, a package's own among them: that it runs none, that what it starts itself is git, man and no browser, and
    /// that it installs in the project; and where it writes, which a project's <c>.npmrc</c> could else name: a package it packs where it works, and
    /// no workspace asked for. Its cache and its logs stay where the person's own settings put them, unless a file of the tree names either (<see cref="HooksOffHere"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> HooksOff { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["npm_config_ignore_scripts"] = "true", ["npm_config_git"] = "git", ["npm_config_viewer"] = "man", ["npm_config_browser"] = "false",
        ["npm_config_global"] = "false", ["npm_config_location"] = "user",
        ["npm_config_pack_destination"] = ".", ["npm_config_workspaces"] = "null",
    };

    /// <summary>
    /// <see cref="HooksOff"/> where an <c>.npmrc</c> of the tree names npm's cache or its logs, which goes before the person's own file and may name a place outside: both where npm keeps them by itself, or where the
    /// environment says (<see cref="Persons"/>). npm reads the <c>${NAME}</c> and the <c>~</c> itself.
    /// </summary>
    public static IReadOnlyDictionary<string, string> HooksOffHere { get; } = new Dictionary<string, string>(HooksOff, StringComparer.Ordinal) { ["npm_config_cache"] = NpmCache, ["npm_config_logs_dir"] = NpmCache + "/_logs" };

    /// <summary>Those of <see cref="HooksOffHere"/> that keep what the environment the program starts with says already, by the name or by its other usual spelling, for npm reads either: the person's own choice, which no agent makes.</summary>
    public static IReadOnlyDictionary<string, string> Persons { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["npm_config_cache"] = "NPM_CONFIG_CACHE", ["npm_config_logs_dir"] = "NPM_CONFIG_LOGS_DIR" };

    /// <summary>The words that have npm work in a workspace of the project's, which may be a folder outside the agent's tree.</summary>
    private static readonly IReadOnlyList<string> Workspaces = ["-w", "--workspace", "-ws", "--workspaces", "-iwr", "--include-workspace-root"];

    /// <summary>
    /// What keeps uv's <c>run</c> from installing before it runs, in the environment it is started with: the environment is taken as it stands, nothing is
    /// fetched - no package, no Python - and none is built, for a script that names its packages in its own first lines has them installed all the same.
    /// </summary>
    public static IReadOnlyDictionary<string, string> UvOff { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["UV_NO_SYNC"] = "1", ["UV_OFFLINE"] = "1", ["UV_NO_BUILD"] = "1", ["UV_PYTHON_DOWNLOADS"] = "never",
    };

    /// <summary>What keeps bundler from installing what is missing as it runs a program or reads, by its environment; a project's own setting goes before it (<c>AgentProgramRule</c> reads that).</summary>
    public static IReadOnlyDictionary<string, string> BundleOff { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["BUNDLE_AUTO_INSTALL"] = "false" };

    /// <summary>What has bun fetch no package a script imports, right after its name: its source asks this one before every other word and setting on it. Its <c>build</c>, which runs nothing, fetches none.</summary>
    public const string BunOff = "--no-install";

    /// <summary>What has deno fetch nothing a script imports, after the verb: its source takes this one before <c>--reload</c>, and asks it before the network for a module, a package's listing and its tarball.</summary>
    public const string DenoOff = "--cached-only";

    /// <summary>What has deno set no package up as it runs a script, given where its settings name packages whose scripts it runs as it does.</summary>
    private const string DenoAsItStands = "--node-modules-dir=manual";

    /// <summary>deno's verbs that run a script, a test or a line, each of which takes <see cref="DenoOff"/>.</summary>
    private static readonly HashSet<string> DenoRuns = new(["run", "serve", "test", "bench", "repl", "eval"], StringComparer.Ordinal);

    /// <summary>deno's options whose value, the next word, is a source file that is not the script.</summary>
    private static readonly HashSet<string> DenoLoads = new(["--preload", "--import", "--require"], StringComparer.Ordinal);

    /// <summary>deno's options of no value, behind which the word that has it fetch nothing is still deno's own.</summary>
    private static readonly HashSet<string> DenoFlags = new(["-A", "--allow-all", "-q", "--quiet", "--no-prompt", "--no-check", "--no-lock", "--no-config", "--no-remote", "--no-npm"], StringComparer.Ordinal);

    /// <summary>
    /// deno's verbs that set packages up, or read a script's imports, for which deno sets them up first where its settings say so: each runs the scripts of those its
    /// settings name. Any verb that is in none of these lists - <c>bundle</c>, which fetches the program that does it, <c>approve-scripts</c> - may run code it fetches.
    /// </summary>
    private static readonly HashSet<string> DenoInstalls = new(
        [
            "install", "i", "add", "cache", "ci", "update", "outdated", "remove", "rm", "uninstall", "init", "check", "compile", "doc", "info", "lint", "transpile", "why", "list", "audit", "bump-version",
            "pack", "publish", "link", "unlink",
        ],
        StringComparer.Ordinal);

    /// <summary>deno's verbs that read no import and set no package up.</summary>
    private static readonly HashSet<string> DenoReads = new(["fmt", "types", "completions", "clean", "coverage", "help", "upgrade", "--version", "-V", "--help", "-h"], StringComparer.Ordinal);

    /// <summary>What an answer says of a package manager kept from its packages' scripts.</summary>
    private const string NoScript =
        "; no script of a package was run, for this machine has no isolation to hold one: a package that builds or fetches a part of itself as it is installed lacks it";

    /// <summary>The package managers' own programs an interpreter may be given in their place, each with the name to call it by: a guard against a mistake, for a copy by another name is not told.</summary>
    private static readonly IReadOnlyDictionary<string, string> Managers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["npm-cli.js"] = "npm", ["npx-cli.js"] = "npx", ["pnpm.cjs"] = "pnpm", ["pnpm.mjs"] = "pnpm", ["pnpx.cjs"] = "pnpx", ["yarn.js"] = "yarn", ["yarn.cjs"] = "yarn", ["corepack.js"] = "corepack", ["corepack.cjs"] = "corepack",
        ["composer.phar"] = "composer", ["composer"] = "composer", ["pip"] = "pip", ["gem"] = "gem", ["bundle"] = "bundle", ["cpan"] = "cpan", ["cpanm"] = "cpanm", ["get-pip.py"] = "pip",
    };

    /// <summary>The interpreters that may be given one of <see cref="Managers"/>, each by its row's first name.</summary>
    private static readonly IReadOnlyList<string> Interpreters = ["node", "php", "python", "py", "ruby", "perl", "deno", "bun"];

    /// <summary>What keeps composer from the project's scripts and from loading a package's code as a plugin: options every verb of its takes, and nothing takes back. It runs no script of a package.</summary>
    public static IReadOnlyList<string> ComposerOff { get; } = ["--no-scripts", "--no-plugins"];

    /// <summary>The project's file composer reads, whatever file the person's environment names in its place: the one looked at.</summary>
    public static IReadOnlyDictionary<string, string> ComposerFile { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["COMPOSER"] = "composer.json" };

    /// <summary>The first composer that heeds <see cref="ComposerOff"/> before it runs any script: an older one has run those of <c>init</c> and <c>pre-command-run</c> by then.</summary>
    public static Version ComposerSince { get; } = new(2, 2, 0);

    /// <summary>GNU's programs as macOS' package managers name them, a <c>g</c> before the name: each read as the program it is.</summary>
    private static readonly IReadOnlySet<string> Gnu = new HashSet<string>(
        ["env", "nice", "nohup", "timeout", "stdbuf", "xargs", "time", "chroot", "find", "split", "sort", "cat", "head", "tail", "wc", "ls"], StringComparer.OrdinalIgnoreCase);

    private static Launch Npm(string verb) => new(verb, ["-y", "--yes", "--no", "--no-install", "-q", "--quiet", "--silent", "--bun"], ["-p", "--package"], Modules, Packages: true, ByCmd: true);

    private static Launch Dnx(string verb) => new(verb, ["-y", "--yes", "--allow-roll-forward"], ["--version", "--source", "--add-source"], Packages: true);

    /// <summary><paramref name="name"/>, a program's or a path to it, as the program it is: GNU's without the <c>g</c> a package manager puts before it.</summary>
    /// <param name="name">The program.</param>
    public static string Plain(string name) => ProgramTable.Name(name) is ['g' or 'G', .. var plain] && Gnu.Contains(plain) ? plain : name;

    /// <summary>Every program this table holds, by its name.</summary>
    internal static IEnumerable<string> Named => Programs.Keys.Concat(Everyday.Keys);

    /// <summary>Whether <paramref name="name"/> is an everyday program that does its own work (<see cref="Everyday"/>).</summary>
    /// <param name="name">The program, by its name or a path.</param>
    public static bool IsEveryday(string name) => EverydayOf(name) is not null;

    /// <summary>
    /// What keeps <paramref name="name"/>, given <paramref name="words"/>, from the scripts of the packages it installs where no
    /// isolation holds them; null where it installs none - a program that keeps none, a verb that only reads, a source file it runs.
    /// </summary>
    /// <param name="name">The program, by its name or a path.</param>
    /// <param name="words">Its name and its words, up to a program they have it start.</param>
    /// <param name="called">Whether it is the call's own program, which alone may be given words.</param>
    /// <param name="version">Reads the version of the npm or the composer that is started; null where it cannot be told.</param>
    /// <param name="settings">Finds the file of deno's settings, above where it starts or what its words name, that holds a text; null where none does.</param>
    /// <param name="npms">Where npm works by itself, started where the program is (<see cref="AgentProgramRule.NpmsPlace"/>).</param>
    /// <param name="npmrc">The setting by which an <c>.npmrc</c> of where npm works may have it write outside the agent's tree; null where none does.</param>
    /// <param name="keeps">Whether an <c>.npmrc</c> of where npm works names where it keeps its cache or its logs; none does where null.</param>
    /// <param name="composers">Why composer may write outside the agent's tree by what its project's file names; null where it does not.</param>
    public static PackageHooks? HooksOf(
        string name,
        IReadOnlyList<string> words,
        bool called,
        Func<string?> version,
        Func<string, string?>? settings = null,
        Func<(string? Above, bool Apart)>? npms = null,
        Func<string?>? npmrc = null,
        Func<bool>? keeps = null,
        Func<string?>? composers = null)
    {
        if (Interpreted(name, words, called, version) is { } given)
        {
            return given;
        }

        if (Of(name) is not { } starts)
        {
            return null;
        }

        if (starts.Fetched?.Invoke(words) is { } fetched)
        {
            return new($"it fetches '{fetched}' and runs it");
        }

        foreach (var outside in starts.Outside ?? [])
        {
            if (Given(outside.Verbs, words) is { } by && (outside.Options is not { } options || words.Any(word => options.Any(option => word == option || word.StartsWith(option + "=", StringComparison.Ordinal) || word.StartsWith(option + ":", StringComparison.Ordinal)))))
            {
                return new(outside.Runs ? "it fetches a package and runs code of it, whichever its word names"
                    : outside.Settings ? $"by '{by}' it may write settings of the user's, outside what your work may write" : $"{(by.Length == 0 ? string.Empty : $"by '{by}' ")}it installs for the whole machine, outside what your work may write");
            }
        }

        if (starts.Packages == PackageManager.None)
        {
            return null;
        }

        var verb = words.Count > 1 ? words[1] : null;

        if (starts.Packages is PackageManager.Uv or PackageManager.Builds)
        {
            if (starts.Packages == PackageManager.Uv && verb == "run")
            {
                return words.Any(word => word == "--with" || word.StartsWith("--with=", StringComparison.Ordinal))
                    ? new("by '--with' it fetches a package and runs code of it")
                    : new(null, Set: UvOff, Said: "; uv fetched and installed nothing first, for this machine has no isolation to hold a package: what is not installed yet is missing");
            }

            return (verb is not null && starts.Quiet!.Any(quiet => Stands(quiet, words, 1))) || (words.Count == 2 && verb is "--version" or "-V")
                ? ReferenceEquals(starts, Bundle) ? new(null, Set: BundleOff) : starts.Packages == PackageManager.Uv ? new(null, Set: UvOff) : null
                : new($"{(verb is null ? string.Empty : $"by '{verb}' ")}it may run code of packages as it builds or installs them, and nothing it can be told is proven to keep it from that");
        }

        if (starts.Packages == PackageManager.Deno)
        {
            return HooksOfDeno(words, called, settings);
        }

        if (starts.Packages == PackageManager.Composer)
        {
            const string Older = "a composer before 2.2.0 runs scripts of the project, which a shell reads, whatever it is told";

            // Another program's composer is given no words, and refused below whatever its folder.
            if (called && (Elsewhere(words, ComposerFolder) ?? (composers?.Invoke() is { } leads ? new PackageHooks(leads) : null)) is { } folder)
            {
                return folder;
            }

            return called && verb is [not '-', ..]
                ? version() is not { } composer ? new($"its version could not be read in its file, and {Older}")
                    : Since(composer, ComposerSince) ? new(null, ComposerOff, ComposerFile, Said: $"{NoScript} ({string.Join(' ', ComposerOff)}, which this tool gave it)") : new($"it is composer {composer}, and {Older}")
                : new($"it may run scripts of the project and load code of its packages, and is given {string.Join(' ', ComposerOff)} only as the call's own program with its verb as the first word");
        }

        if (verb is not null && (ReadsPackages.Contains(verb) || (words.Count == 2 && verb is "--version" or "-v") || (starts.Files && verb == "build")))
        {
            // One that is no npm's own file is a version manager's or corepack's, which picks one as it runs.
            return starts.Another is { } another ? new(another)
                : starts.Packages == PackageManager.Npm && version() is null ? new("its version could not be read beside its file, so whatever its verb it may first fetch and run the npm the project names")
                : null;
        }

        if (starts.Files && verb is not null && (verb == "test" || IsSourceFile(verb)))
        {
            return called ? FetchesNothing("bun", [BunOff], first: true) : new($"{ScriptsImports}{BunOff} only as the call's own program: name bun itself, with the script among its words");
        }

        if (starts.Launches?.Any(launch => launch.KeptIn == Modules && (launch.Verb.Length == 0 || launch.Verb == verb)) == true)
        {
            return new($"it runs a program of a package it may fetch, whichever its word or a file's setting names: name the program itself, {Modules}/<program>, once it is installed");
        }

        if (starts.Packages == PackageManager.Unproven)
        {
            return new("it may run scripts of the packages it installs, which a shell reads, and nothing it can be told is proven to keep it from them");
        }

        if (Elsewhere(words, NpmFolder) is { } elsewhere)
        {
            return elsewhere with { Everywhere = called };
        }

        if (words.Skip(1).FirstOrDefault(word => word.StartsWith('-') && !Harmless.Contains(word)) is { } unknown)
        {
            return new(Workspaces.Contains(unknown.Split('=')[0]) ? $"by '{unknown}' it may install in a workspace outside your tree: {InItsFolder}"
                : unknown is "-g" or "--global" || unknown.StartsWith("--location", StringComparison.Ordinal)
                ? $"by '{unknown}' it may install for the whole machine, outside what your work may write: install in the project"
                : $"'{unknown}' is not known to leave the scripts of the packages it installs off, which a shell reads");
        }

        if (npmrc?.Invoke() is { } setting)
        {
            return new($"{setting}, by which it may write outside what your work may write: take it out, and {InItsFolder}");
        }

        var place = verb is not null && AsksNpm.Contains(verb) ? default : npms?.Invoke() ?? default;

        if (!called && place is not (null, false))
        {
            return new("where it starts has no package.json, or is a workspace of a folder above, so it may install above your tree: make a package.json in your tree, and name npm as the call's own program");
        }

        if (place.Above is { } above)
        {
            return new($"the folder it starts in has no package.json, so it would install in '{above}', the nearest above it that has one: make a package.json there first, holding {{}} at the least") { Everywhere = true };
        }

        // Before every other word, for one of them may take the next for its value.
        return version() is not { } npm ? new($"its version could not be read beside its file, and an npm before {NpmSince.Major} runs scripts of packages, which a shell reads, whatever it is told")
            : Since(npm, NpmSince) ? new(null, place.Apart ? [NpmApart] : null, keeps?.Invoke() == true ? HooksOffHere : HooksOff, place.Apart ? $"{NoScript} ({NpmApart}, which this tool gave it, for as a workspace of a folder above your tree it would have installed there)" : NoScript) { First = place.Apart }
            : new($"it is npm {npm}, and an npm before {NpmSince.Major} runs scripts of packages, which a shell reads, whatever it is told");
    }

    private const string InItsFolder = "install in the workspace's own folder, named in the call's directory";

    /// <summary>
    /// Why a package manager is not given one of <paramref name="options"/> among <paramref name="words"/>, by which it works in another folder than the one it starts in: the call's <c>directory</c> names it.
    /// Null where none is given. A long one is found by any beginning that may name it, a letter among others behind one dash; npm takes every dash off a name before it reads it.
    /// </summary>
    /// <param name="words">Its name and its words.</param>
    /// <param name="options">The options: the long one, and its letter.</param>
    private static PackageHooks? Elsewhere(IReadOnlyList<string> words, IReadOnlyList<string> options)
        => words.Skip(1).FirstOrDefault(word => word.StartsWith('-') && word.TrimStart('-').Split('=')[0] is var name
            && (((options == NpmFolder || word.StartsWith("--", StringComparison.Ordinal)) && (name.Length > 1 ? options[0].AsSpan(2).StartsWith(name, StringComparison.Ordinal) : name == options[1][1..]))
                || (word is [_, not '-', ..] && word.Contains(options[1][1], StringComparison.Ordinal)))) is { } by
            ? new($"by '{by}' it works in another folder than the one it starts in{(options == NpmFolder ? ", and npm on Windows then installs there the folder it was started in" : string.Empty)}: leave the option out, and name the folder in the call's directory") { Everywhere = true }
            : null;

    /// <summary>
    /// The module Python, <paramref name="name"/>, is given to run by <c>-m</c> - alone or in a bundle, its name glued or next - with its words, the module first,
    /// and where among <paramref name="words"/> that name stands; no words where it is given code, whose own the rest are; null where it is another program, or is given a script or none.
    /// </summary>
    private static (int At, IReadOnlyList<string> Words)? ModuleOf(string name, IReadOnlyList<string> words)
    {
        if (ProgramTable.KindOf(name) is not ("python" or "py"))
        {
            return null;
        }

        for (var at = 1; at < words.Count && words[at] is ['-', _, ..] option && option != "--"; at++)
        {
            if (option[1] == '-')
            {
                at += option == "--check-hash-based-pycs" ? 1 : 0;
                continue;
            }

            // The first letter of a bundle that takes a value has the rest of the word for it, or the next word.
            if (option.AsSpan(1).IndexOfAny("cmWX") is var takes && takes < 0)
            {
                continue;
            }

            var glued = option[(takes + 2)..];

            if (option[takes + 1] == 'm')
            {
                // A package is run by its own name or by a module of its: python -m pip.__main__ is pip.
                return glued.Length > 0 ? (at, Packaged(glued, [glued, .. words.Skip(at + 1)])) : at + 1 < words.Count ? (at + 1, Packaged(words[at + 1], Rest(words, at + 1))) : null;
            }

            if (option[takes + 1] == 'c')
            {
                return (at, []);
            }

            at += glued.Length > 0 ? 0 : 1;
        }

        return null;

        static IReadOnlyList<string> Packaged(string module, IReadOnlyList<string> all)
            => module.IndexOf('.', StringComparison.Ordinal) is var part and > 0 ? [module[..part], .. all.Skip(1)] : all;
    }

    /// <summary>
    /// What keeps an interpreter <paramref name="name"/> given a package manager's own program (<see cref="Managers"/>) or, Python's, its module: as that manager's, where a module
    /// is; nothing where a file is, for it is named itself. Null where it is given none.
    /// </summary>
    private static PackageHooks? Interpreted(string name, IReadOnlyList<string> words, bool called, Func<string?> version)
    {
        if (ProgramTable.KindOf(name) is not { } kind || !Interpreters.Contains(kind))
        {
            return null;
        }

        if (ModuleOf(name, words) is { } module)
        {
            return module.Words.Count == 0 ? null
                : module.Words[0] is "ensurepip" or "build" or "easy_install" ? new($"by '{module.Words[0]}' it may run code of the packages it installs")
                : Of(module.Words[0]) is { Packages: PackageManager.Builds or PackageManager.Uv } ? HooksOf(module.Words[0], module.Words, called, version)
                : null;
        }

        if (VerbsAt(words).Where(at => kind != "deno" || at > 1).Select(at => words[at]).FirstOrDefault(word => Managers.ContainsKey(ProgramTable.LastSegment(word))) is { } script)
        {
            return new($"'{script}' is the package manager {Managers[ProgramTable.LastSegment(script)]}'s own program: name {Managers[ProgramTable.LastSegment(script)]} itself");
        }

        if (kind == "perl" && words.Skip(1).FirstOrDefault(word => word.StartsWith("-M", StringComparison.Ordinal) && word.Contains("CPAN", StringComparison.Ordinal)) is { } cpan)
        {
            return new($"by '{cpan}' it may run code of the packages it installs");
        }

        return null;
    }

    private const string ScriptsImports = "it fetches what a script imports and has not, and runs it, and is given ";

    /// <summary>What keeps <paramref name="runtime"/> from fetching what a script imports: <paramref name="given"/>.</summary>
    private static PackageHooks FetchesNothing(string runtime, IReadOnlyList<string> given, bool first)
        => new(null, given, Said: $"; {runtime} fetched nothing a script imports, for this machine has no isolation to hold it: what is not there yet is missing ({string.Join(' ', given)}, which this tool gave it)") { First = first };

    /// <summary>
    /// What keeps deno, given <paramref name="words"/>, from code no agent wrote: it runs no script of a package but one its settings or an option name, and what a script
    /// imports it is told not to fetch. Null where nothing need: a verb that runs nothing, or a call that says so itself.
    /// </summary>
    private static PackageHooks? HooksOfDeno(IReadOnlyList<string> words, bool called, Func<string, string?>? settings)
    {
        if (words.Count < 2 || DenoReads.Contains(words[1]))
        {
            return null;
        }

        var verb = words[1];

        var option = verb.StartsWith('-');
        var script = !option && IsSourceFile(verb);

        if (!script && !option && !DenoRuns.Contains(verb) && !DenoInstalls.Contains(verb))
        {
            return new($"by '{verb}' it may run code it fetches");
        }

        // What stands behind the script run and serve start is the script's; any other verb takes its options behind its files too.
        var starting = verb is "run" or "serve";
        var own = script ? [] : words.Skip(2).TakeWhile(word => word != "--");

        if (own.TakeWhile((word, at) => !starting || !IsSourceFile(word) || DenoLoads.Contains(words[at + 1])).FirstOrDefault(NamesSettings) is { } named)
        {
            return new($"by '{named}' it reads its settings from a file the call names, which may have it run scripts of packages: let it find deno.json itself");
        }

        if (verb == "lint" && settings?.Invoke("\"plugins\"") is { } linting)
        {
            return new($"'{linting}' names plugins, which lint may fetch, and runs");
        }

        var allowing = settings?.Invoke("allowScripts");

        if (DenoInstalls.Contains(verb))
        {
            return allowing is null ? null : new($"'{allowing}' names packages whose scripts it runs, which a shell reads");
        }

        if (!called || option)
        {
            return new($"{ScriptsImports}{DenoOff} only as the call's own program with its verb as the first word: deno run <options> <script>");
        }

        // Behind any other word it may be an option's value, or the script's: given again, deno refuses the second where it is not.
        IReadOnlyList<string> given = [.. own.SkipWhile(DenoFlags.Contains).FirstOrDefault() == DenoOff ? Array.Empty<string>() : [DenoOff], .. allowing is null ? Array.Empty<string>() : [DenoAsItStands]];

        return given.Count == 0 ? null : FetchesNothing("deno", given, first: script);

        static bool NamesSettings(string word)
            => word == "--config" || word.StartsWith("--config=", StringComparison.Ordinal) || (word is ['-', not '-', ..] && word.Split('=')[0].Contains('c', StringComparison.Ordinal));
    }

    /// <summary>Whether <paramref name="version"/>, as a package says it, is <paramref name="first"/> or a later one: a release before <paramref name="first"/> itself, a mark after a dash, is not.</summary>
    private static bool Since(string version, Version first)
        => version.IndexOf('-', StringComparison.Ordinal) is var mark && Version.TryParse(mark < 0 ? version : version[..mark], out var read) && (read > first || (read == first && mark < 0));

    /// <summary>Whether <paramref name="word"/> names a source file a JavaScript runtime runs, by a path or its extension.</summary>
    private static bool IsSourceFile(string word) => SourceFiles.Any(extension => word.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>The row of the program <paramref name="name"/> names, a language's version after it taken off (<c>pip3.12</c>); null where none is held.</summary>
    private static Starting? Of(string name)
        => ProgramTable.Name(name) is var plain ? Programs.GetValueOrDefault(plain) ?? Programs.GetValueOrDefault(plain.TrimEnd([.. "0123456789."])) : null;

    /// <summary>
    /// Where a program's verb may stand among <paramref name="words"/>: the first that is no option, and each that follows an option, whose value it may be,
    /// up to it; none past a <c>--</c>. A toolchain's name before it (<c>+nightly</c>) is an option.
    /// </summary>
    internal static IEnumerable<int> VerbsAt(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count && words[at] != "--"; at++)
        {
            if (words[at].StartsWith('-') || words[at].StartsWith('+'))
            {
                continue;
            }

            yield return at;

            if (!words[at - 1].StartsWith('-') || at == 1)
            {
                yield break;
            }
        }
    }

    /// <summary>Which of <paramref name="verbs"/> the words give; null where none. An empty one is given whatever they are.</summary>
    private static string? Given(IReadOnlyList<string> verbs, IReadOnlyList<string> words)
        => new Standing(words) is var standing ? verbs.FirstOrDefault(verb => verb.Length == 0 || VerbsAt(words).Any(at => standing.Past(verb, at))) : null;

    /// <summary>
    /// Where a verb of one word or two stands among <paramref name="words"/>, its second word looked for past the options between as the first is. A look for a second
    /// word that found none ends where every look from a word before that end does, so none of those is made: each verb's looks are one pass over the words.
    /// </summary>
    private sealed class Standing(IReadOnlyList<string> words)
    {
        private readonly Dictionary<string, int> _none = new(StringComparer.Ordinal);

        /// <summary>Whether <paramref name="verb"/> stands at <paramref name="at"/>, asked of the words in their order.</summary>
        public bool Past(string verb, int at)
        {
            var part = verb.IndexOf(' ', StringComparison.Ordinal);

            if (part < 0)
            {
                return words[at] == verb;
            }

            if (!words[at].AsSpan().SequenceEqual(verb.AsSpan(0, part)) || at < _none.GetValueOrDefault(verb))
            {
                return false;
            }

            var next = at + 1;

            for (; next < words.Count && words[next] != "--"; next++)
            {
                if (words[next].StartsWith('-') || words[next].StartsWith('+'))
                {
                    continue;
                }

                if (words[next].AsSpan().SequenceEqual(verb.AsSpan(part + 1)))
                {
                    return true;
                }

                if (next == at + 1 || !words[next - 1].StartsWith('-'))
                {
                    break;
                }
            }

            _none[verb] = next;
            return false;
        }
    }

    /// <summary>
    /// The package after <paramref name="verb"/> that is named with the version to fetch (<c>go run x@latest</c>), past the options: any but
    /// <paramref name="flags"/> may take the next word, so the word after it is read, and the one after that; null where the program is the project's.
    /// </summary>
    private static string? PackageOf(IReadOnlyList<string> words, string verb, IReadOnlyList<string> flags)
    {
        if (VerbsAt(words).Where(at => words[at] == verb).Cast<int?>().FirstOrDefault() is not { } from)
        {
            return null;
        }

        for (var at = from + 1; at < words.Count; at++)
        {
            if (words[at].StartsWith('-'))
            {
                continue;
            }

            if (words[at].Contains('@', StringComparison.Ordinal))
            {
                return words[at];
            }

            var before = words[at - 1];

            if (at == from + 1 || !before.StartsWith('-') || before.Contains('=', StringComparison.Ordinal) || flags.Contains(before))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The address or the package of a registry a JavaScript runtime would fetch and run: the first such word before a source file of the project's; null where there is none.</summary>
    private static string? Address(IReadOnlyList<string> words)
        => words.Count > 1 && words[1] is "add" or "cache" or "install" or "i" or "remove" or "uninstall" or "info" or "doc" or "outdated" or "why" ? null
            : words.Skip(1).TakeWhile(word => word.StartsWith('-') || IsAddress(word) || !IsSourceFile(word)).FirstOrDefault(IsAddress);

    private static bool IsAddress(string word)
        => word.Contains("://", StringComparison.Ordinal) || word.StartsWith("npm:", StringComparison.Ordinal) || word.StartsWith("jsr:", StringComparison.Ordinal) || word.StartsWith("data:", StringComparison.Ordinal);

    /// <summary>The program a verb that is none of the program's own starts, by its name after the prefix (<c>cargo foo</c>, <c>dotnet foo</c>); null where the verb is its own, or a path to what it runs.</summary>
    private static ProgramStarted? Externally(Externals external, IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count; at++)
        {
            if (words[at].StartsWith('-') || words[at].StartsWith('+'))
            {
                at += external.Valued.Contains(words[at]) ? 1 : 0;
                continue;
            }

            return external.Verbs.Contains(words[at]) || words[at].AsSpan().ContainsAny("./\\") || words[at].Length == 0
                ? null
                : new(words[at], external.Prefix + words[at], Rest(words, at), null) { At = at };
        }

        return null;
    }

    /// <summary>
    /// The first word of bun's, the program <paramref name="name"/>, that is a script of package.json, which a shell reads, unless it is a file that stands: a source file's name that begins
    /// neither as a path from a directory nor from a root, where bun looks for no script. Null where there is none.
    /// </summary>
    /// <param name="name">The program, by its name or a path.</param>
    /// <param name="words">Its name and its words.</param>
    public static string? FileOrScript(string name, IReadOnlyList<string> words)
        => ProgramTable.IsNamed(name, "bun") && words.Count > 1 && words[1] is [not ('.' or '/' or '-'), ..] word && IsSourceFile(word) && !Path.IsPathFullyQualified(word) ? word : null;

    /// <summary>What <paramref name="words"/> have the program <paramref name="name"/> start; null where they start nothing. Linear in the words up to the program started.</summary>
    /// <param name="name">The program, by its name or a path.</param>
    /// <param name="words">Its name and its words.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    public static ProgramStarted? In(string name, IReadOnlyList<string> words, bool windows)
    {
        if (ModuleOf(name, words) is { Words.Count: > 0 } module && Of(module.Words[0]) is not null)
        {
            return In(module.Words[0], module.Words, windows) is { } inner ? inner with { At = inner.At == 0 ? 0 : module.At + inner.At } : null;
        }

        if ((Of(name) ?? EverydayOf(name)) is not { } starts)
        {
            return null;
        }

        // The words of the program a verb starts are that one's, read as its own: a chain of them is read once.
        var own = words.Skip(1);

        if ((starts.FilesOfWords ?? starts.Options ?? starts.Holding) is not null && words.Count > 1
            && starts.Launches?.FirstOrDefault(launch => launch.Verb.Length > 0 && Stands(launch.Verb, words, 1)) is { } told
            && After(told, told.Verb, words, 1 + told.Verb.Split(' ').Length, windows) is { Program: not null, At: var ends })
        {
            own = words.Take(ends).Skip(1);
        }

        if (starts.FilesOfWords is { } build && own.TakeWhile(word => word != "--").FirstOrDefault(word => word.StartsWith('@')) is { } file
            && !(VerbsAt(words).Cast<int?>().FirstOrDefault() is { } first && build.Contains(words[first])))
        {
            return Untold(file);
        }

        if (starts.Whole)
        {
            return Untold(words.Count > 1 ? words[1] : ProgramTable.Name(name));
        }

        if (starts.Options is { } options && own.FirstOrDefault(word => options.Any(option => Gives(word, option))) is { } given)
        {
            return Untold(given);
        }

        if (own.FirstOrDefault(word => (starts.Holding ?? []).Any(held => word.Contains(held, StringComparison.OrdinalIgnoreCase))
                || (starts.Bundled is { } bundled && word is ['-', not '-', ..] && word.Contains(bundled, StringComparison.Ordinal))) is { } holds)
        {
            return Untold(holds);
        }

        if (starts.Commands?.Invoke(words, windows) is { } command)
        {
            return Untold(command);
        }

        if (starts.Launches?.FirstOrDefault(launch => launch.Verb.Length == 0) is { } whole)
        {
            // With no word of the call's it may take a command of a file's setting, as npx does its call of an .npmrc.
            return After(whole, ProgramTable.Name(name), words, 1, windows);
        }

        if (starts.External is { } external && Externally(external, words) is { } apart)
        {
            return apart;
        }

        // Its verb is its first word that is no option; one after an option may be that option's value, so what follows it is read too.
        string? unsure = null;
        var standing = new Standing(words);

        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];

            if (starts.Launches?.FirstOrDefault(launch => Stands(launch.Verb, words, at)) is { } launch)
            {
                // An option before the verb may move where the program is looked for.
                return at == 1 ? After(launch, launch.Verb, words, at + launch.Verb.Split(' ').Length, windows) : Untold(launch.Verb);
            }

            if (starts.Verbs?.FirstOrDefault(verb => standing.Past(verb, at)) is { } verb)
            {
                return Untold(verb);
            }

            if (word.StartsWith('-'))
            {
                unsure ??= Alone.Contains(word) || word.Contains('=', StringComparison.Ordinal) ? null : word;
                continue;
            }

            if (starts.Only is { } only)
            {
                // After an option that may take a value, this word may be that value and the verb the next.
                return unsure is not null ? Untold(unsure) : only.Contains(word) || (starts.Files && IsSourceFile(word)) ? null : Untold(word);
            }

            if (at == 1 || !words[at - 1].StartsWith('-'))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>A start by <paramref name="by"/> of a program the words do not tell.</summary>
    internal static ProgramStarted Untold(string by) => new(by, null, [], null);

    /// <summary>The everyday program <paramref name="name"/> names, a version after it taken off (<c>gcc-13</c>, <c>clang-tidy-18</c>); null where it names none.</summary>
    private static Starting? EverydayOf(string name)
    {
        var plain = ProgramTable.Name(name);
        var version = plain.LastIndexOf('-');

        return Everyday.GetValueOrDefault(plain)
            ?? (version > 0 && plain[(version + 1)..].All(letter => char.IsAsciiDigit(letter) || letter == '.') ? Everyday.GetValueOrDefault(plain[..version]) : null);
    }

    /// <summary>Whether <paramref name="verb"/>, of one word or two, stands at <paramref name="at"/>.</summary>
    private static bool Stands(string verb, IReadOnlyList<string> words, int at)
        => verb.IndexOf(' ', StringComparison.Ordinal) is var part && part < 0
            ? words[at] == verb
            : words[at] == verb[..part] && at + 1 < words.Count && words[at + 1] == verb[(part + 1)..];

    /// <summary>
    /// The program that stands after a verb, with its words, past the options of the verb's own: a module or a Python script
    /// as Python's, for that is what runs it. Untold where an option not known stands before it, a variable is set for it,
    /// none does, or the word is no plain name or path - an address, or text a shell would read.
    /// </summary>
    private static ProgramStarted After(Launch launch, string by, IReadOnlyList<string> words, int from, bool windows)
    {
        if (windows && launch.ByCmd)
        {
            return Untold(by);
        }

        var python = launch.KeptIn == Environment || ReferenceEquals(launch.Valued, UvValued);

        for (var at = from; at < words.Count; at++)
        {
            var word = words[at];
            var name = word.StartsWith('-') && word.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 ? word[..equals] : word;

            if (python && launch.Valued.Count > 0 && word is "-m" or "--module")
            {
                return new(by, "python", ["python", "-m", .. words.Skip(at + 1)], launch.KeptIn) { At = at };
            }

            if (launch.Valued.Contains(name))
            {
                at += name.Length == word.Length ? 1 : 0;
                continue;
            }

            if (launch.Flags.Contains(word))
            {
                continue;
            }

            var program = word == "--" ? at + 1 : at;

            if (program >= words.Count || !IsPlain(words[program]))
            {
                return Untold(by);
            }

            var started = words[program];

            return python && !launch.Packages && started.EndsWith(".py", StringComparison.OrdinalIgnoreCase)
                ? new(by, "python", ["python", .. words.Skip(program)], launch.KeptIn) { At = program }
                : new(by, launch.Packages ? Package(started) : started, Rest(words, program), launch.KeptIn) { At = program };
        }

        return Untold(by);
    }

    /// <summary>Whether <paramref name="word"/> is a program's plain name, a package's or a path: no option, no variable set, no address and nothing a shell reads.</summary>
    private static bool IsPlain(string word)
        => word.Length > 0 && word[0] != '-' && !word.Contains("://", StringComparison.Ordinal)
            && word.All(letter => char.IsLetterOrDigit(letter) || letter is '.' or '_' or '-' or '/' or '\\' or ':' or '@' or '+');

    /// <summary>The program a package's word names: without its scope and its version (<c>@scope/tool@1.2</c>).</summary>
    private static string Package(string word)
    {
        var name = word.StartsWith('@') ? word[(word.IndexOf('/', StringComparison.Ordinal) + 1)..] : word;

        return name.IndexOf('@', StringComparison.Ordinal) is var version and > 0 ? name[..version] : name;
    }

    /// <summary>The words from <paramref name="from"/> on, a view of the same words, so a chain of programs that start one another costs no more than its words.</summary>
    internal static IReadOnlyList<string> Rest(IReadOnlyList<string> words, int from)
        => words switch
        {
            string[] all => new ArraySegment<string>(all, from, all.Length - from),
            ArraySegment<string> part => part[from..],
            _ => new ArraySegment<string>([.. words], from, words.Count - from),
        };

    /// <summary>Whether <paramref name="word"/> gives <paramref name="option"/>: itself, with its value glued, or a long one shortened as GNU's getopt reads it.</summary>
    internal static bool Gives(string word, string option)
    {
        if (word.StartsWith(option, StringComparison.Ordinal))
        {
            return true;
        }

        var name = word.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 ? word[..equals] : word;

        return option.StartsWith("--", StringComparison.Ordinal) && name.Length > 2 && option.StartsWith(name, StringComparison.Ordinal);
    }
}
