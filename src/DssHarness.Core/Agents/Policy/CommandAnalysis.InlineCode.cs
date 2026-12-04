namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// A script a command hands a program to run (<see cref="CommandAnalysis.Scripts"/>): a shell's, which it reads as
/// commands, or an interpreter's inline code, which it runs as code.
/// </summary>
/// <param name="Text">The script as it stood when it was handed on.</param>
/// <param name="Interpreter">The interpreter whose inline code it is, as the command names it; null for a shell's script.</param>
public sealed record HandedScript(string Text, string? Interpreter = null);

public static partial class CommandAnalysis
{
    /// <summary>
    /// Python's own words before its script, as CPython's getopt reads them (<c>bBc:dEhiIm:OPqRsStuvVW:xX:?</c> and its
    /// long options): <c>-c</c>'s and <c>-m</c>'s value ends them. The one owner of Python's options - the row of its inline
    /// code (<see cref="InlineCodeReadings"/>), and what a command that starts one of Python's modules is read past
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

    /// <summary>
    /// Every interpreter whose command line may hold code it runs, and how it reads its own words up to that code - the one
    /// table of an interpreter's inline code, which <see cref="Scripts"/> reads every command by, each grammar whole as a
    /// wrapper's is (<see cref="WrapperReading"/>), each option as the interpreter's own help names it (Python 3.14, Node 24,
    /// Perl 5.40, Ruby 3.4, PHP 8.4, R 4.5, Deno 2.5, Bun 1.3): Python's <c>-c</c>, the Windows launcher's alike; Node's
    /// <c>-e</c>, <c>--eval</c>, <c>-p</c>, <c>--print</c>, <c>-pe</c> and the modules <c>--import</c> and
    /// <c>--loader</c> load, a <c>data:</c> address holding code among them; Perl's <c>-e</c> and <c>-E</c>; Ruby's
    /// <c>-e</c>; PHP's <c>-r</c>, <c>-B</c>, <c>-R</c> and <c>-E</c>; R's and <c>Rscript</c>'s <c>-e</c>;
    /// <c>deno eval</c>'s code and <c>deno repl --eval</c>'s; and Bun's <c>-e</c>, <c>--eval</c>, <c>-p</c> and
    /// <c>--print</c>.
    /// </summary>
    private static readonly InlineCodeReading[] InlineCodeReadings =
    [
        new(["python", "pythonw", "pypy"], ["-c"], PythonReading),

        // The Windows launcher: its own -3, -3.12, -3.12-64, -V:3.12 and -0 choose or list the Pythons it hands the rest to.
        new(["py"], ["-c"], PythonReading with { Optional = "023V", LongFlags = [.. PythonReading.LongFlags, "--list", "--list-paths"] }),
        new(
            ["node", "nodejs"],
            ["-e", "--eval", "-p", "--print", "-pe", "--import", "--loader", "--experimental-loader"],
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
                EqualsValue: true)),
        new(
            ["perl"],
            ["-e", "-E"],
            new("eEI", [], "acfghnpsStTuUvwWX", ["--help", "--version"], Optional: "CdDFiMmVx", Digits: "l0")),
        new(
            ["ruby"],
            ["-e"],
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
                Digits: "0")),
        new(
            ["php"],
            ["-r", "-B", "-R", "-E", "--run", "--process-begin", "--process-code", "--process-end"],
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
                LongOptional: ["--ini"])),
        new(
            ["Rscript"],
            ["-e"],
            new("e", [.. RLongValued, "--default-packages"], string.Empty, RLongFlags, Exact: true, EqualsValue: true)),
        new(
            ["R"],
            ["-e"],
            new("efdg", [.. RLongValued, "--file", "--debugger", "--debugger-args", "--gui", "--arch"], "qhs", RLongFlags, Exact: true, EqualsValue: true)),
        new(
            ["deno"],
            ["--eval"],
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
            Subcommands: ["eval", "repl"],
            CodeSubcommand: "eval"),
        new(
            ["bun"],
            ["-e", "--eval", "-p", "--print"],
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
            Subcommands: ["run"]),
    ];

    /// <summary>Python's own options that take a value, each spelled whole (<c>-W</c>, <c>--check-hash-based-pycs</c>), as its one owner reads them (<see cref="PythonReading"/>).</summary>
    internal static IReadOnlyList<string> PythonValued => [.. PythonReading.Valued.Select(letter => $"-{letter}"), .. PythonReading.LongValued];

    /// <summary>Python's own options that take none, each spelled whole (<c>-B</c>, <c>--version</c>), as its one owner reads them (<see cref="PythonReading"/>).</summary>
    internal static IReadOnlyList<string> PythonFlags => [.. PythonReading.Flags.Select(letter => $"-{letter}"), .. PythonReading.LongFlags];

    /// <summary>Every row of the one table of an interpreter's inline code (<see cref="InlineCodeReadings"/>), as help lists them.</summary>
    internal static string InlineCodeSaid => string.Join(", ", InlineCodeReadings.Select(reading => reading.Said));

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
    /// The inline code each interpreter among <paramref name="words"/> runs (<see cref="InlineCodeReadings"/>), read at each
    /// word that may be a program the command runs (<see cref="ProgramsAt"/>) as that interpreter reads its own words: the
    /// value of each of its code options before its first operand - its script, <c>-</c> for its input - or a <c>--</c>, or
    /// before an option whose value ends them (Python's <c>-m</c>); and, past a subcommand that reads on (<c>deno eval</c>),
    /// its own options' and the first operand after it where that is the code. Each word read once: one that may be a
    /// program but stands among the words of an interpreter before it already read could be either, so what runs cannot be
    /// told.
    /// </summary>
    /// <param name="words">A command's words, its environment before them.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words; null where that was not kept.</param>
    /// <exception cref="NotSupportedException">
    /// An interpreter is given an option its grammar does not name, so whether code follows it cannot be told; or a word may
    /// be what an interpreter is given or the program the command runs.
    /// </exception>
    private static List<HandedScript> InlineCode(IReadOnlyList<string> words, IReadOnlyList<string>? quoted)
    {
        var code = new List<HandedScript>();
        var read = -1;

        foreach (var at in ProgramsAt(words, quoted).Order())
        {
            var name = Name(words[at]);

            if (InlineCodeReadings.FirstOrDefault(reading => reading.Programs.Any(program => IsVersionOf(name, program))) is not { } interpreter)
            {
                continue;
            }

            if (at <= read)
            {
                throw new NotSupportedException($"'{words[at]}' stands where it may be the program the command runs or what an interpreter before it is given, so what runs cannot be told, which this does not read");
            }

            read = InlineCodeOf(interpreter, name, words, at, code);
        }

        return code;
    }

    /// <summary>
    /// The inline code the interpreter at <paramref name="at"/> runs, added to <paramref name="code"/>, as its own reading
    /// reads its words; the last of them read - its first operand, or past a subcommand that reads on, the first after it.
    /// </summary>
    private static int InlineCodeOf(InlineCodeReading interpreter, string name, IReadOnlyList<string> words, int at, List<HandedScript> code)
    {
        var operand = CodeGiven(interpreter, name, words, at, code);

        if (operand < words.Count && interpreter.Subcommands?.Contains(words[operand], StringComparer.Ordinal) == true)
        {
            var subcommand = words[operand];

            operand = CodeGiven(interpreter, name, words, operand, code);

            if (subcommand == interpreter.CodeSubcommand && operand < words.Count)
            {
                code.Add(new HandedScript(words[operand], name));
            }
        }

        return Math.Min(operand, words.Count - 1);
    }

    /// <summary>
    /// The value of each code option the interpreter's words from <paramref name="at"/> give, added to
    /// <paramref name="code"/>; where its first operand stands, the words' count where they end before one.
    /// </summary>
    private static int CodeGiven(InlineCodeReading interpreter, string name, IReadOnlyList<string> words, int at, List<HandedScript> code)
    {
        var read = interpreter.Reading.Read(CommandWords.From(words, at));

        foreach (var (option, value) in read.Given)
        {
            // A short option is given by its letter, a long one - or one read by its exact spelling - as it is spelled.
            if (value is not null && interpreter.Code.Contains(option.Length == 1 ? $"-{option}" : option, StringComparer.Ordinal))
            {
                code.Add(new HandedScript(value, name));
            }
        }

        return read.At is { } first ? at + first : words.Count;
    }

    /// <summary>
    /// One interpreter whose command line may hold code it runs - a row of the one table of an interpreter's inline code
    /// (<see cref="InlineCodeReadings"/>).
    /// </summary>
    /// <param name="Programs">Its names, each also with its version after it (<see cref="IsVersionOf"/>).</param>
    /// <param name="Code">Its options whose value is code it runs, each spelled whole: <c>-e</c>, <c>--eval</c>.</param>
    /// <param name="Reading">How it reads its own words before its script (<see cref="WrapperReading.Read"/>).</param>
    /// <param name="Subcommands">The words its first operand may be for it to read its options on (<c>deno repl</c>); none where null.</param>
    /// <param name="CodeSubcommand">The one of <paramref name="Subcommands"/> after which its first operand is the code it runs (<c>deno eval</c>); null where none is.</param>
    private sealed record InlineCodeReading(string[] Programs, string[] Code, WrapperReading Reading, string[]? Subcommands = null, string? CodeSubcommand = null)
    {
        /// <summary>Its names and the ways its command line holds code, as help lists them: <c>perl -e/-E</c>.</summary>
        public string Said => $"{string.Join('/', Programs)} {string.Join('/', CodeSubcommand is null ? Code : Code.Prepend(CodeSubcommand))}";
    }
}
