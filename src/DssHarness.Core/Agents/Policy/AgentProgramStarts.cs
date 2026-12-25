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

/// <summary>Whether a program runs hooks of the packages it keeps, scripts a shell reads, and whether the harness can keep it from that.</summary>
internal enum PackageHooks
{
    /// <summary>It runs none.</summary>
    None,

    /// <summary>It runs none where its environment says so (<see cref="AgentProgramStarts.HooksOff"/>).</summary>
    TurnedOff,

    /// <summary>It runs them, and nothing the harness sets keeps it from it.</summary>
    Run,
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
        PackageHooks Hooks = PackageHooks.None);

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
    private static readonly Starting Npx = new([Npm(string.Empty)], Hooks: PackageHooks.TurnedOff);
    private static readonly Starting Pnpm = new([Npm("exec"), Npm("dlx")], Only: KeepsPackages, Hooks: PackageHooks.Run);
    private static readonly Starting Yarn = new([Npm("dlx")], Only: KeepsPackages, Hooks: PackageHooks.Run);
    private static readonly Starting Composer = new(
        Only:
        [
            "install", "update", "upgrade", "require", "remove", "show", "info", "validate", "outdated", "dump-autoload", "dumpautoload", "audit", "licenses",
            "why", "depends", "prohibits", "search", "status", "diagnose", "about", "list", "help", "clear-cache", "clearcache", "check-platform-reqs",
        ],
        Hooks: PackageHooks.Run);
    private static readonly Starting Uv = new([new("run", UvFlags, UvValued, Environment), new("tool run", UvFlags, UvValued, Packages: true)]);
    private static readonly Starting Conda = new([new("run", ["--no-capture-output", "--live-stream", "-v"], ["-n", "--name", "-p", "--prefix"], ByCmd: true)]);
    private static readonly Starting Bundle = new([new("exec", [], [])]);

    /// <summary>A C or C++ compiler's: a plugin, a wrapper, another place or name of its own tools, and a file its options are read from, which may hold any of them.</summary>
    private static readonly Starting Compiler = new(Options: ["@", "-fplugin", "-fpass-plugin", "-load", "-B", "-wrapper", "-specs", "--specs", "--ld-path", "-fuse-ld=/", "-fuse-ld=.", "--config", "--prefix", "--gcc-toolchain"]);

    private static readonly IReadOnlyDictionary<string, Starting> Programs = new Dictionary<string, Starting>(StringComparer.OrdinalIgnoreCase)
    {
        ["npm"] = new([Npm("exec"), Npm("x")], Only: KeepsPackages, Hooks: PackageHooks.TurnedOff), ["pnpm"] = Pnpm, ["pn"] = Pnpm, ["yarn"] = Yarn, ["yarnpkg"] = Yarn,
        ["npx"] = Npx, ["pnpx"] = Npx with { Hooks = PackageHooks.Run }, ["pnx"] = Npx with { Hooks = PackageHooks.Run }, ["bunx"] = Npx with { Hooks = PackageHooks.Run },
        ["uv"] = Uv, ["uvw"] = Uv, ["uvx"] = new([new(string.Empty, UvFlags, UvValued, Packages: true)]),
        ["poetry"] = new([new("run", [], [], Environment, ByCmd: true)], ["shell"]), ["pipenv"] = new([new("run", [], [], Environment, ByCmd: true)], ["shell"]), ["pipx"] = new([new("run", ["--no-cache"], ["--spec", "--python"], Packages: true)]),
        ["pdm"] = new(Verbs: ["run"]), ["hatch"] = new(Verbs: ["run", "shell", "env run"]), ["bundle"] = Bundle, ["bundler"] = Bundle, ["gem"] = new([new("exec", [], ["-g", "--gem"])]),
        ["conda"] = Conda, ["mamba"] = Conda, ["micromamba"] = Conda, ["pixi"] = new(Verbs: ["run", "exec", "shell"]),
        ["composer"] = Composer, ["composer.phar"] = Composer,
        ["cmake"] = new([new("-E env", [], []), new("-E time", [], [])], ["-E chdir", "-E __run_co_compile"]), ["ctest"] = new(Options: ["--build-and-test", "--test-command"]),
        ["dotnet"] = new([Dnx("dnx"), Dnx("tool exec"), Dnx("tool run")]), ["dnx"] = new([Dnx(string.Empty)]),
        ["go"] = new(Verbs: ["generate"], Options: ["-vettool", "--vettool"]), ["mvn"] = new(Holding: ["exec:", "exec-maven-plugin"]), ["R"] = new([new("CMD", [], [])]), ["nix"] = new(Verbs: ["run", "shell", "develop", "fmt"]),
        ["deno"] = new(Verbs: ["task", "x"]), ["bun"] = new([Npm("x")], Only: ["install", "i", "add", "a", "remove", "rm", "update", "outdated", "pm", "build", "test", "init", "audit", "why", "info"], Files: true, Hooks: PackageHooks.Run),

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
        ["cl"] = new(Options: ["@", "-Bx", "/Bx", "-B1", "/B1", "-B2", "/B2", "-analyze:plugin", "/analyze:plugin"]), ["rustc"] = new(Options: ["@", "linker=", "-Clinker", "--codegen=linker", "-Zcodegen-backend"]),
        ["javac"] = new(Options: ["@", "-J", "-processor", "--processor-path"]), ["tsc"] = None, ["ninja"] = None, ["msbuild"] = None,
        ["meson"] = new(Verbs: ["devenv"], Options: ["--wrapper", "--gdb"]),
        ["jq"] = None, ["unzip"] = None, ["zip"] = new(Options: ["--unzip-command"], Bundled: "TT"), ["cat"] = None, ["head"] = None, ["tail"] = None, ["wc"] = None,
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

    /// <summary>The verbs of the package managers that only read, and run no hook.</summary>
    private static readonly IReadOnlySet<string> ReadsPackages = new HashSet<string>(
    [
        "list", "ls", "ll", "la", "view", "info", "show", "why", "explain", "outdated", "ping", "search", "root", "prefix", "fund", "licenses", "help", "depends",
        "prohibits", "status", "about", "validate",
    ], StringComparer.Ordinal);

    /// <summary>The options npm and npx may be given where their hooks are turned off by the environment: any other might turn them on, for npm reads an option by any beginning that names one alone.</summary>
    private static readonly IReadOnlySet<string> Harmless = new HashSet<string>(
        [.. Alone, "--save-exact", "--save-optional", "--no-save", "--no-audit", "--no-fund", "--legacy-peer-deps", "--omit=dev", "--include=dev", "--workspaces", "--no", "--no-install", "--depth=0", "--dry-run"],
        StringComparer.Ordinal);

    /// <summary>What keeps npm from the hooks of the packages it installs, in the environment it is started with, before any file's setting.</summary>
    public static IReadOnlyDictionary<string, string> HooksOff { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["npm_config_ignore_scripts"] = "true" };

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

    /// <summary>What <paramref name="name"/> does of its packages' hooks with <paramref name="words"/>: none by a verb that only reads or a source file it runs, and npm none where the environment says so and each option it is given is known.</summary>
    /// <param name="name">The program, by its name or a path.</param>
    /// <param name="words">Its name and its words, up to a program they have it start.</param>
    public static PackageHooks HooksOf(string name, IReadOnlyList<string> words)
    {
        if (Programs.GetValueOrDefault(ProgramTable.Name(name)) is not { Hooks: not PackageHooks.None } starts
            || (words.Count > 1 && (ReadsPackages.Contains(words[1]) || (starts.Files && (IsSourceFile(words[1]) || words[1] is "build" or "test")))))
        {
            return PackageHooks.None;
        }

        return words.Skip(1).All(word => !word.StartsWith('-') || Harmless.Contains(word)) ? starts.Hooks : PackageHooks.Run;
    }

    /// <summary>Whether <paramref name="word"/> names a source file a JavaScript runtime runs, by a path or its extension.</summary>
    private static bool IsSourceFile(string word) => SourceFiles.Any(extension => word.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>What <paramref name="words"/> have the program <paramref name="name"/> start; null where they start nothing. Linear in the words up to the program started.</summary>
    /// <param name="name">The program, by its name or a path.</param>
    /// <param name="words">Its name and its words.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    public static ProgramStarted? In(string name, IReadOnlyList<string> words, bool windows)
    {
        if ((Programs.GetValueOrDefault(ProgramTable.Name(name)) ?? EverydayOf(name)) is not { } starts)
        {
            return null;
        }

        if (starts.Whole)
        {
            return Untold(words.Count > 1 ? words[1] : ProgramTable.Name(name));
        }

        if (starts.Options is { } options && words.Skip(1).FirstOrDefault(word => options.Any(option => Gives(word, option))) is { } given)
        {
            return Untold(given);
        }

        if (words.Skip(1).FirstOrDefault(word => (starts.Holding ?? []).Any(held => word.Contains(held, StringComparison.OrdinalIgnoreCase))
                || (starts.Bundled is { } bundled && word is ['-', not '-', ..] && word.Contains(bundled, StringComparison.Ordinal))) is { } holds)
        {
            return Untold(holds);
        }

        if (starts.Launches?.FirstOrDefault(launch => launch.Verb.Length == 0) is { } whole)
        {
            return words.Count > 1 ? After(whole, ProgramTable.Name(name), words, 1, windows) : null;
        }

        // Its verb is its first word that is no option; one after an option may be that option's value, so what follows it is read too.
        string? unsure = null;

        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];

            if (starts.Launches?.FirstOrDefault(launch => Stands(launch.Verb, words, at)) is { } launch)
            {
                // An option before the verb may move where the program is looked for.
                return at == 1 ? After(launch, launch.Verb, words, at + launch.Verb.Split(' ').Length, windows) : Untold(launch.Verb);
            }

            if (starts.Verbs?.FirstOrDefault(verb => Stands(verb, words, at)) is { } verb)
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
    private static ProgramStarted Untold(string by) => new(by, null, [], null);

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
    private static IReadOnlyList<string> Rest(IReadOnlyList<string> words, int from)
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
