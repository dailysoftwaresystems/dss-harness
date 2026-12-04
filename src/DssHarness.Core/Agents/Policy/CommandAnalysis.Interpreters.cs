namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// What a command hands on to run, where a value would be read as what runs rather than as a value
/// (<see cref="CommandAnalysis.Handed"/>): a script a shell reads as commands, code an interpreter runs, or a word that
/// names what runs - the program the command runs, a shell's script file, or the script, module, package or loader an
/// interpreter or a package runner runs or loads.
/// </summary>
/// <param name="Text">What is handed on, as it stood when it was: the script, the code, or the word.</param>
/// <param name="Interpreter">
/// The interpreter, package runner or shell it is handed, as the command names it; null for a shell's script and for the
/// program a command runs.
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

    /// <summary>
    /// Every interpreter and package runner whose command line names what it runs, and how it reads its own words up to it -
    /// the one table of them, which <see cref="Handed"/> reads every command by, each grammar whole as a wrapper's is
    /// (<see cref="WrapperReading"/>), each option as the program's own help names it (Python 3.14, Node 24, Perl 5.40,
    /// Ruby 3.4, PHP 8.4, R 4.5, Deno 2.5, Bun 1.3, npm 11, pnpm 10, Yarn 4, uv 0.9, pipx 1.7): the code each runs - Python's
    /// <c>-c</c>, Node's <c>-e</c>, <c>--eval</c>, <c>-p</c>, <c>--print</c> and <c>-pe</c>, Perl's <c>-e</c> and
    /// <c>-E</c>, Ruby's <c>-e</c>, PHP's <c>-r</c>, <c>-B</c>, <c>-R</c> and <c>-E</c>, R's and <c>Rscript</c>'s
    /// <c>-e</c>, <c>deno eval</c>'s and <c>deno repl --eval</c>'s, Bun's <c>-e</c>, <c>--eval</c>, <c>-p</c>,
    /// <c>--print</c> and <c>bun exec</c>'s; the script each runs - its first word that is no option, where no code or
    /// script option stands for it, PHP's <c>-f</c> and <c>-F</c>, R's <c>-f</c>, <c>node --run</c>'s, <c>deno run</c>'s
    /// and <c>serve</c>'s, <c>bun run</c>'s and each package manager's <c>run</c>'s; the module Python's <c>-m</c> runs;
    /// what each loads beside it - Node's <c>-r</c>, <c>--import</c> and <c>--loader</c>, Perl's <c>-M</c>, <c>-m</c>,
    /// <c>-I</c> and <c>-d:</c>, Ruby's <c>-r</c> and <c>-I</c>, PHP's <c>-z</c>, <c>Rscript</c>'s default packages,
    /// Deno's and Bun's preloads, the packages uvx runs with; the program R runs under, by <c>-d</c>, and runs by
    /// <c>R CMD</c>; and the package npx, bunx, <c>bun x</c>, <c>npm exec</c>, <c>pnpm dlx</c>, <c>yarn dlx</c>, uvx and
    /// <c>pipx run</c> run, and the command npm, pnpm and Yarn run, each by its name.
    /// </summary>
    private static readonly InterpreterReading[] InterpreterReadings =
    [
        new(["python", "pythonw", "pypy"], PythonReading, ["-c"], Hands.Script, Named: [("-m", Hands.Module)]),

        // The Windows launcher: its own -3, -3.12, -3.12-64, -V:3.12 and -0 choose or list the Pythons it hands the rest to.
        new(
            ["py"],
            PythonReading with { Optional = "023V", LongFlags = [.. PythonReading.LongFlags, "--list", "--list-paths"] },
            ["-c"],
            Hands.Script,
            Named: [("-m", Hands.Module)]),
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
                ("--experimental-loader", Hands.Loaded), ("--run", Hands.Script),
            ]),
        new(
            ["perl"],
            new("eEI", [], "acfghnpsStTuUvwWX", ["--help", "--version"], Optional: "CdDFiMmVx", Digits: "l0"),
            ["-e", "-E"],
            Hands.Script,
            Named: [("-M", Hands.Loaded), ("-m", Hands.Loaded), ("-I", Hands.Loaded), ("-d", Hands.Loaded)]),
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
            Named: [("-r", Hands.Loaded), ("-I", Hands.Loaded)]),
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
                ("--zend-extension", Hands.Loaded),
            ]),
        new(
            ["Rscript"],
            new("e", [.. RLongValued, "--default-packages"], string.Empty, RLongFlags, Exact: true, EqualsValue: true),
            ["-e"],
            Hands.Script,
            Named: [("--default-packages", Hands.Loaded)]),
        new(
            ["R"],
            new("efdg", [.. RLongValued, "--file", "--debugger", "--debugger-args", "--gui", "--arch"], "qhs", RLongFlags, Exact: true, EqualsValue: true),
            ["-e"],
            null,
            Named: [("-f", Hands.Script), ("--file", Hands.Script), ("-d", Hands.Program), ("--debugger", Hands.Program)],
            Subcommands: [("CMD", Hands.Program)]),
        new(
            ["deno"],
            new(
                "Lc",
                ["--log-level", "--eval", "--eval-file", "--ext", "--import-map", "--config", "--cert", "--location", "--seed", "--conditions", "--preload", "--require", "--v8-flags"],
                "qprhVA",
                [
                    "--quiet", "--print", "--check", "--no-check", "--no-remote", "--no-npm", "--no-config", "--cached-only", "--frozen", "--lock",
                    "--no-lock", "--reload", "--env-file", "--node-modules-dir", "--vendor", "--inspect", "--inspect-brk", "--inspect-wait", "--unstable",
                    "--help", "--version", "--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env", "--allow-run", "--allow-sys",
                    "--allow-ffi", "--allow-import",
                ],
                Exact: true,
                EqualsValue: true),
            ["--eval"],
            Hands.Script,
            Named: [("--preload", Hands.Loaded), ("--require", Hands.Loaded), ("--eval-file", Hands.Loaded)],
            Subcommands: [("eval", Hands.Code), ("repl", null), ("run", Hands.Script), ("serve", Hands.Script), ("task", Hands.Command)]),
        new(
            ["bun"],
            new(
                "eprcdlF",
                [
                    "--eval", "--print", "--preload", "--cwd", "--env-file", "--config", "--tsconfig-override", "--define", "--loader", "--conditions",
                    "--main-fields", "--extension-order", "--port", "--shell", "--elide-lines", "--filter", "--console-depth", "--title",
                    "--unhandled-rejections", "--fetch-preconnect", "--max-http-header-size", "--dns-result-order", "--user-agent", "--jsx-factory",
                    "--jsx-fragment", "--jsx-import-source", "--jsx-runtime", "--install",
                ],
                "bivh",
                [
                    "--bun", "--watch", "--hot", "--no-clear-screen", "--smol", "--silent", "--if-present", "--no-install", "--prefer-offline",
                    "--prefer-latest", "--inspect", "--inspect-wait", "--inspect-brk", "--expose-gc", "--no-deprecation", "--throw-deprecation",
                    "--zero-fill-buffers", "--no-addons", "--revision", "--version", "--help", "--no-env-file", "--no-macros",
                ],
                Exact: true,
                EqualsValue: true),
            ["-e", "--eval", "-p", "--print"],
            Hands.Script,
            Named: [("-r", Hands.Loaded), ("--preload", Hands.Loaded)],
            Subcommands: [("run", Hands.Script), ("x", Hands.Package), ("exec", Hands.Code)]),

        // npx's -c and --call hand a shell their command line, read as the script it is (StringRunners): no package runs then.
        new(
            ["npx"],
            new("pcw", NpmLongValued, "y", NpmLongFlags, Exact: true, EqualsValue: true),
            [],
            Hands.Package,
            Named: [("-p", Hands.Package), ("--package", Hands.Package)],
            Instead: ["-c", "--call"]),
        new(
            ["bunx"],
            new("p", ["--package"], string.Empty, ["--bun", "--silent", "--verbose", "--no-install"], Exact: true, EqualsValue: true),
            [],
            Hands.Package,
            Named: [("-p", Hands.Package), ("--package", Hands.Package)]),
        new(
            ["npm"],
            new("cw", NpmLongValued, "ysq", NpmLongFlags, Exact: true, EqualsValue: true),
            [],
            Hands.Command,
            Named: [("--package", Hands.Package)],
            Subcommands:
            [
                ("exec", Hands.Package), ("x", Hands.Package), ("run", Hands.Script), ("run-script", Hands.Script), ("rum", Hands.Script),
                ("urn", Hands.Script),
            ],
            Instead: ["-c", "--call"]),
        new(
            ["pnpm"],
            new(
                "CF",
                ["--dir", "--filter", "--reporter", "--loglevel", "--package", "--workspace-concurrency"],
                "rwcs",
                [
                    "--recursive", "--workspace-root", "--shell-mode", "--silent", "--parallel", "--stream", "--if-present", "--aggregate-output",
                    "--no-bail", "--sequential", "--reverse",
                ],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Command,
            Named: [("--package", Hands.Package)],
            Subcommands: [("dlx", Hands.Package), ("exec", Hands.Program), ("run", Hands.Script), ("run-script", Hands.Script)]),
        new(
            ["yarn"],
            new("p", ["--cwd", "--package"], "q", ["--quiet", "--silent", "--verbose"], Exact: true, EqualsValue: true),
            [],
            Hands.Command,
            Named: [("-p", Hands.Package), ("--package", Hands.Package)],
            Subcommands: [("dlx", Hands.Package), ("exec", Hands.Program), ("run", Hands.Script)]),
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
                ("--with-requirements", Hands.Loaded), ("-p", Hands.Program), ("--python", Hands.Program),
            ]),
        new(
            ["pipx"],
            new(
                string.Empty,
                ["--spec", "--python", "--index-url", "--pip-args"],
                "qv",
                ["--quiet", "--verbose", "--no-cache", "--pypackages", "--system-site-packages", "--help", "--version"],
                Exact: true,
                EqualsValue: true),
            [],
            Hands.Command,
            Named: [("--spec", Hands.Package), ("--python", Hands.Program)],
            Subcommands: [("run", Hands.Package)]),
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

    /// <summary>
    /// Each word among <paramref name="words"/> that may be the program the command runs (<see cref="ProgramsAt"/>), named so,
    /// with the words after it, which that program reads by its own grammar.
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

        return programs.At.Order().Select(at => new HandedRun(words[at], Names: ProgramNamed) { After = CommandWords.From(words, at + 1) });
    }

    /// <summary>
    /// What each interpreter and package runner among <paramref name="words"/> is handed to run (<see cref="InterpreterReadings"/>),
    /// read at each word that may be a program the command runs (<see cref="ProgramsAt"/>) - and at each program, package or
    /// command one of them runs by its name, where it stands - as that one reads its own words: the value of each of its
    /// options that holds code or names what it runs or loads, before its first word that is no option, or a <c>--</c>, or
    /// before an option whose value ends them (Python's <c>-m</c>); then that word, where no code or script option stands
    /// for it, as what it runs - and past a subcommand of its own that runs something (<c>deno run</c>, <c>npm exec</c>),
    /// its own options again and the word after them. Each word read once: one that may be a program but stands among the
    /// words of one before it already read could be either, so what runs cannot be told.
    /// </summary>
    /// <param name="words">A command's words, its environment before them.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words; null where that was not kept.</param>
    /// <exception cref="NotSupportedException">
    /// An interpreter or a package runner is given an option its grammar does not name, so what follows it cannot be told;
    /// or a word may be what one is given or the program the command runs.
    /// </exception>
    private static List<HandedRun> Interpreted(IReadOnlyList<string> words, IReadOnlyList<string>? quoted)
    {
        var handed = new List<HandedRun>();
        var programs = new SortedSet<int>(ProgramsAt(words, quoted));
        var read = -1;

        while (programs.Count > 0)
        {
            var at = programs.Min;
            programs.Remove(at);

            var name = Name(words[at]);

            if (InterpreterReadings.FirstOrDefault(reading => reading.Programs.Any(program => IsVersionOf(name, program))) is not { } interpreter)
            {
                continue;
            }

            if (at <= read)
            {
                throw new NotSupportedException($"'{words[at]}' stands where it may be the program the command runs or what an interpreter before it is given, so what runs cannot be told, which this does not read");
            }

            read = HandedTo(interpreter, name, words, at, handed, programs);
        }

        return handed;
    }

    /// <summary>
    /// What the interpreter or package runner at <paramref name="at"/> is handed to run, added to <paramref name="handed"/>,
    /// as its own reading reads its words - a program, a package or a command it runs by its name added to
    /// <paramref name="programs"/>, read in turn where it stands; the last of its words read: the first that is no option,
    /// or past a subcommand that runs something, the first after it - the one before that where it runs it by its name.
    /// </summary>
    private static int HandedTo(InterpreterReading interpreter, string name, IReadOnlyList<string> words, int at, List<HandedRun> handed, SortedSet<int> programs)
    {
        var (operand, instead) = OptionsHanded(interpreter, name, words, at, handed);
        var hands = instead ? null : interpreter.Operand;
        var by = name;

        if (!instead && operand < words.Count && interpreter.Subcommand(words[operand]) is { } subcommand)
        {
            by = $"{name} {subcommand.Name}";
            (operand, instead) = OptionsHanded(interpreter, name, words, operand, handed);
            hands = instead ? null : subcommand.Operand;
        }

        if (hands is not { } kind || operand >= words.Count)
        {
            return Math.Min(operand, words.Count - 1);
        }

        if (kind == Hands.Code)
        {
            handed.Add(new HandedRun(words[operand], name));
            return operand;
        }

        // A program, a package or a command it runs by its name is read in turn where it stands - an interpreter it may be -
        // and reads the words after it by a grammar of its own, as a program a command runs does.
        if (kind is Hands.Program or Hands.Package or Hands.Command)
        {
            handed.Add(new HandedRun(words[operand], name, WhatItNames(kind, by, option: null)) { After = CommandWords.From(words, operand + 1) });
            programs.Add(operand);
            return operand - 1;
        }

        handed.Add(new HandedRun(words[operand], name, WhatItNames(kind, by, option: null)));

        return operand;
    }

    /// <summary>
    /// The value of each option the interpreter's words from <paramref name="at"/> give that holds code or names what it
    /// runs or loads, added to <paramref name="handed"/>; where its first word that is no option stands - the words' count
    /// where they end before one - and whether an option stands for it: code, a script, a module, or what runs nothing of it.
    /// </summary>
    private static (int Operand, bool Instead) OptionsHanded(InterpreterReading interpreter, string name, IReadOnlyList<string> words, int at, List<HandedRun> handed)
    {
        var read = interpreter.Reading.Read(CommandWords.From(words, at));
        var instead = false;

        foreach (var (option, value) in read.Given)
        {
            // A short option is given by its letter, a long one - or one read by its exact spelling - as it is spelled.
            var spelled = option.Length == 1 ? $"-{option}" : option;

            if (interpreter.Code.Contains(spelled, StringComparer.Ordinal))
            {
                instead = true;

                if (value is not null)
                {
                    handed.Add(new HandedRun(value, name));
                }
            }
            else if (interpreter.NamedBy(spelled) is { } hands)
            {
                instead |= hands is Hands.Script or Hands.Module;

                if (value is not null)
                {
                    handed.Add(new HandedRun(value, name, WhatItNames(hands, name, spelled)));
                }
            }
            else
            {
                instead |= interpreter.Instead?.Contains(spelled, StringComparer.Ordinal) == true;
            }
        }

        return (read.At is { } first ? at + first : words.Count, instead);
    }

    /// <summary>
    /// What a word <paramref name="hands"/> says names, as a refusal says it: <c>the script 'node' runs</c>,
    /// <c>what 'node' loads by '-r'</c>.
    /// </summary>
    /// <param name="hands">What the word is to the program.</param>
    /// <param name="name">The program, as the command names it - and its subcommand, where one names the word.</param>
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
    /// <param name="Named">Its options whose value names what it runs or loads, each spelled whole, with what that is to it.</param>
    /// <param name="Subcommands">
    /// Its subcommands it reads its own options on past, each with what the first word after them that is no option is to
    /// it - null where it is nothing it runs (<c>deno repl</c>).
    /// </param>
    /// <param name="Instead">Its options with which it runs no first word that is no option, whose value runs elsewhere (npx's <c>-c</c>).</param>
    private sealed record InterpreterReading(
        string[] Programs,
        WrapperReading Reading,
        string[] Code,
        Hands? Operand,
        (string Option, Hands As)[]? Named = null,
        (string Name, Hands? Operand)[]? Subcommands = null,
        string[]? Instead = null)
    {
        /// <summary>
        /// Its names and what its command line names that it runs, as help lists them:
        /// <c>node/nodejs -e/--eval/-p/--print/-pe/-r/--require/--import/--loader/--experimental-loader/--run, its script</c>.
        /// </summary>
        public string Said
        {
            get
            {
                string?[] parts =
                [
                    string.Join('/', Code.Concat((Named ?? []).Select(named => named.Option))),
                    Operand switch
                    {
                        Hands.Script => "its script",
                        Hands.Package => "its package",
                        Hands.Command => "its command",
                        _ => null,
                    },
                    Subcommands is { Length: > 0 } subcommands ? $"{Programs[0]} {string.Join('/', subcommands.Select(subcommand => subcommand.Name))}" : null,
                ];

                return $"{string.Join('/', Programs)} {string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part)))}";
            }
        }

        /// <summary>What the value of <paramref name="option"/>, spelled whole, is to it; null where it names nothing it runs or loads.</summary>
        /// <param name="option">The option.</param>
        public Hands? NamedBy(string option)
        {
            foreach (var (named, hands) in Named ?? [])
            {
                if (named == option)
                {
                    return hands;
                }
            }

            return null;
        }

        /// <summary>Its subcommand <paramref name="word"/> is, with what the first word after its options is to it; null where it is none.</summary>
        /// <param name="word">The first word after its own options that is no option.</param>
        public (string Name, Hands? Operand)? Subcommand(string word)
        {
            foreach (var subcommand in Subcommands ?? [])
            {
                if (subcommand.Name == word)
                {
                    return subcommand;
                }
            }

            return null;
        }
    }
}
