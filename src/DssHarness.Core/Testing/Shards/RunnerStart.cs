using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a command starts a runner of JavaScript's, PHP's or Dart's: by its own program, by the language's, by a package or
/// version manager, or by a script of the project's, only where every argument added after its own is known to reach it.
/// The one owner of that rule: any other command starts no runner it knows, and its tests are not split.
/// </summary>
/// <remarks>
/// <para>
/// Read from the documentation of npm, pnpm, yarn and Composer, and from npm 10.9.0's own code; measured of none. npm puts
/// what it is given after <c>--</c> at the end of a script's text, and what is before it may be its own; npx and
/// <c>pnpm exec</c> give a program everything after its name; yarn gives a script's last command what follows its name.
/// What pnpm and yarn do with a <c>--</c> of their own differs from one version to another, so a command that gives them
/// one is not read. Each runs a project's script where its <c>package.json</c> is, so it is read beside where the tests
/// start and nowhere above it. What <c>npm exec</c> is told to run where it is not installed is never installed.
/// </para>
/// <para>
/// A script is known only where its text is one command of plain words: what a shell reads otherwise - an operator, a
/// quote, a variable, a pattern - may change what reaches the runner. One of JavaScript's is started by what its package
/// manager starts that command by, so what it gives its runner can be read and changed as a command's own arguments are.
/// Composer's is started as it is, for it may start PHP itself, and what it gives comes before everything else
/// (<see cref="Scripted"/>).
/// </para>
/// <para>
/// Read from the documentation of <c>dart run</c>, its source in Dart 3.11.1, and the source of fvm 4.3.2; measured of
/// neither. <c>dart run test</c> is to behave as <c>dart test</c>, its source says, and gives the program everything after
/// its name; a file called <c>test</c> would be run in its place. Its own options are known where each is one argument.
/// fvm hands on everything after <c>dart</c> or <c>flutter</c>, and starts that through a shell. The Dart it is written in
/// quotes every argument for a shell of Linux's or macOS's, and on Windows only those that hold a blank or a quote, so
/// there cmd.exe reads the rest again (<see cref="Reread"/>).
/// </para>
/// </remarks>
internal sealed record RunnerStart
{
    /// <summary>A word of a script that every shell reads as it is written.</summary>
    private static readonly Regex PlainWord = LinearRegex.Compile(@"^[A-Za-z0-9_@+=:,./-]+\z");

    /// <summary>The PHPUnit of a project, or one whole in a file of its own, its version in its name or not.</summary>
    private static readonly Regex PhpUnitProgram = LinearRegex.Compile(@"^phpunit(-[0-9.]+)?(\.phar|\.bat)?\z");

    /// <summary>What npx and <c>npm exec</c> take before the program, which takes no value.</summary>
    private static readonly IReadOnlySet<string> ExecFlags = RunnerOptions.Set("-y --yes --no --no-install -q --quiet -s --silent --offline --prefer-offline");

    /// <summary>What Node.js takes before its script, with a value of its own after it.</summary>
    private static readonly IReadOnlySet<string> NodeValued = RunnerOptions.Set(
        "-r --require --import --loader --experimental-loader -C --conditions --env-file --env-file-if-exists --title --icu-data-dir");

    /// <summary>What Node.js takes before its script that has it run something else.</summary>
    private static readonly IReadOnlySet<string> NodeOther = RunnerOptions.Set("-e --eval -p --print -pe -c --check -i --interactive -v --version -h --help --test --watch --run -");

    /// <summary>What <c>dart run</c> takes before what it runs, which takes no value, and with which it waits for no one.</summary>
    private static readonly IReadOnlySet<string> RunFlags = RunnerOptions.Set(
        "-r --resident --quiet --enable-asserts --serve-devtools --warn-on-pause-with-no-debugger --profile-microtasks --profile-startup "
        + "--disable-service-auth-codes --enable-service-port-fallback --trace-loading --dds --no-dds --print-dtd");

    /// <summary>The version manager of Dart's and Flutter's.</summary>
    private const string Fvm = "fvm";

    private const string Test = "test";

    /// <summary>The program that is started.</summary>
    public required string Program { get; init; }

    /// <summary>Its arguments before the runner's.</summary>
    public required IReadOnlyList<string> Before { get; init; }

    /// <summary>The runner's arguments, which can be read and changed.</summary>
    public required IReadOnlyList<string> Own { get; init; }

    /// <summary>What a script gives the runner before those, which cannot be changed.</summary>
    public IReadOnlyList<string> Scripted { get; init; } = [];

    /// <summary>Whether the runner may be started through a shell.</summary>
    public bool ByShell { get; init; }

    /// <summary>Why the leg's tests cannot be split as it starts them, to end a sentence that names them; null where they can.</summary>
    public string? Problem { get; init; }

    /// <summary><paramref name="command"/> starting the runner with the arguments given, in place of its own.</summary>
    /// <param name="command">The command this was read of.</param>
    /// <param name="own">The runner's arguments.</param>
    public TestCommand Giving(TestCommand command, IReadOnlyList<string> own)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command with { Program = Program, Arguments = [.. Before, .. own] };
    }

    /// <summary>
    /// The first argument of <paramref name="command"/> that cmd.exe would read again as its own, and so run or change: one of
    /// a batch file's, or on Windows of what fvm hands on. <see langword="null"/> where there is none.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="platform">The operating system it starts on, as a configuration names it.</param>
    public static string? Reread(TestCommand command, string platform)
    {
        ArgumentNullException.ThrowIfNull(command);

        return BatchFiles.Is(command.Program) || (platform == PlatformNames.Windows && Is(command.Program, Fvm)) ? BatchFiles.Reread(command.Arguments) : null;
    }

    /// <summary>
    /// Refuses <paramref name="command"/> where cmd.exe would read one of its arguments again as its own
    /// (<see cref="Reread"/>), with <paramref name="code"/>: no test runner, its listing and its shards among them, is ever
    /// started with one, which would run or change another command than the one asked.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="platform">The operating system it starts on, as a configuration names it.</param>
    /// <param name="code">What the refusal exits with: a usage error before the leg is built, its leg's failure after.</param>
    /// <exception cref="HarnessException">An argument holds what cmd.exe reads as its own.</exception>
    public static void RefuseReread(TestCommand command, string platform, int code)
    {
        if (Reread(command, platform) is { } reread)
        {
            throw new HarnessException(
                code,
                $"cmd.exe reads again what '{command.Program}' is given, and one argument of it - '{reread}' - holds what cmd reads as its own: "
                + $"one of {BatchFiles.Said}. No test was run. Start the program that '{command.Program}' starts instead.");
        }
    }

    /// <summary>
    /// How <paramref name="command"/> starts the tests of <paramref name="program"/>'s: its <c>test</c> command, <c>dart
    /// run</c> of what that runs, or either by fvm; null where it does not, or not so that it is known.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="command">The command: theirs, or a shard's.</param>
    /// <param name="program">The program: <c>dart</c> or <c>flutter</c>.</param>
    public static RunnerStart? OfDart(SplitTests tests, TestCommand command, string program)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OfDart(TreeOf(tests), command, program);
    }

    /// <summary>
    /// How <paramref name="command"/> starts the tests of <paramref name="program"/>'s, read in <paramref name="tree"/>: as
    /// <see cref="OfDart(SplitTests, TestCommand, string)"/> says. Where the tree is not known - a configuration read before
    /// any leg is placed - no file there is taken to stand in the runner's place.
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    /// <param name="program">The program: <c>dart</c> or <c>flutter</c>.</param>
    public static RunnerStart? OfDart(RunnerTree? tree, TestCommand command, string program)
    {
        ArgumentNullException.ThrowIfNull(command);

        var arguments = command.Arguments;
        var byFvm = Is(command.Program, Fvm);
        var at = byFvm ? arguments.TakeWhile(argument => argument == "--verbose").Count() + 1 : 0;

        if (byFvm ? at > arguments.Count || arguments[at - 1] != program : !Is(command.Program, program))
        {
            return null;
        }

        at += arguments.Skip(at).TakeWhile(argument => argument.StartsWith('-')).Count();

        var run = program == "dart" && at < arguments.Count && arguments[at] == "run";

        if (run)
        {
            at++;
            at += arguments.Skip(at).TakeWhile(argument => RunFlags.Contains(argument) || (argument.StartsWith('-') && argument.Contains('=', StringComparison.Ordinal))).Count();
        }

        // 'dart run' runs a file of that name before anything else called so.
        return at < arguments.Count
            && (arguments[at] == Test ? !run || tree is null || !tree.Files.FileExists(Path.Combine(tree.Start, Test)) : run && arguments[at] == $"{Test}:{Test}")
                ? new RunnerStart { Program = command.Program, Before = [.. arguments.Take(at + 1)], Own = [.. arguments.Skip(at + 1)], ByShell = byFvm }
                : null;
    }

    /// <summary>How <paramref name="command"/> starts a runner of JavaScript's; null where it does not, or not so that it is known.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="command">The command: theirs, or a shard's.</param>
    /// <param name="name">The runner's program, as a project's dependency installs it.</param>
    /// <param name="modules">The ends of the paths of the files Node.js starts it by, with <c>/</c> between.</param>
    public static RunnerStart? OfNode(SplitTests tests, TestCommand command, string name, params IReadOnlyList<string> modules)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OfNode(TreeOf(tests), command, name, modules);
    }

    /// <summary>
    /// How <paramref name="command"/> starts a runner of JavaScript's, read in <paramref name="tree"/>: as
    /// <see cref="OfNode(SplitTests, TestCommand, string, IReadOnlyList{string})"/> says. Where the tree is not known, no
    /// script of a project is: a command that starts the runner by one is not known to.
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    /// <param name="name">The runner's program, as a project's dependency installs it.</param>
    /// <param name="modules">The ends of the paths of the files Node.js starts it by, with <c>/</c> between.</param>
    public static RunnerStart? OfNode(RunnerTree? tree, TestCommand command, string name, params IReadOnlyList<string> modules)
    {
        ArgumentNullException.ThrowIfNull(command);

        var arguments = command.Arguments;

        return NameOf(command.Program) switch
        {
            "npx" => Executed(0),
            "npm" => Npm(),
            "pnpm" => Managed("pnpm"),
            "yarn" => Managed("yarn"),
            _ => Started(command.Program, arguments, name, modules),
        };

        RunnerStart? Npm()
        {
            var at = Quiet(arguments);

            if (at >= arguments.Count)
            {
                return null;
            }

            switch (arguments[at])
            {
                case "exec" or "x":
                    return Executed(at + 1, mustEnd: true);

                case "run" or "run-script":
                    at++;
                    break;

                case "test" or "t":
                    return Script("test", at + 1);

                default:
                    return null;
            }

            return at < arguments.Count ? Script(arguments[at], at + 1) : null;

            // Everything npm is to hand on follows a '--': what stands before one may be read as its own.
            RunnerStart? Script(string script, int after)
                => after < arguments.Count && arguments[after] != RunnerOptions.Ends
                    ? null
                    : OfScript(script, [.. arguments.Skip(after + 1)], ["exec", "--no", RunnerOptions.Ends, name]);
        }

        // npx's command line, or npm exec's after its name, where the arguments of the program follow a '--'.
        RunnerStart? Executed(int from, bool mustEnd = false)
        {
            var at = from;

            while (at < arguments.Count && ExecFlags.Contains(arguments[at]))
            {
                at++;
            }

            var ended = at < arguments.Count && arguments[at] == RunnerOptions.Ends;

            at += ended ? 1 : 0;

            if (at >= arguments.Count || !IsOf(arguments[at], name))
            {
                return null;
            }

            at++;

            if (mustEnd && !ended)
            {
                if (at < arguments.Count && arguments[at] != RunnerOptions.Ends)
                {
                    return null;
                }

                return new RunnerStart { Program = command.Program, Before = [.. arguments.Take(at), RunnerOptions.Ends], Own = [.. arguments.Skip(at + 1)], ByShell = true };
            }

            return new RunnerStart { Program = command.Program, Before = [.. arguments.Take(at)], Own = [.. arguments.Skip(at)], ByShell = true };
        }

        RunnerStart? Managed(string manager)
        {
            var at = Quiet(arguments);
            var run = at < arguments.Count && arguments[at] == "run";

            if (manager == "pnpm" && at < arguments.Count && arguments[at] == "exec")
            {
                return Binary(at + 1);
            }

            at += run ? 1 : 0;

            if (at >= arguments.Count)
            {
                return null;
            }

            // A script goes before a program of its name.
            return OfScript(
                    !run && manager == "pnpm" && arguments[at] == "t" ? "test" : arguments[at],
                    [.. arguments.Skip(at + 1)],
                    manager == "pnpm" ? ["exec", name] : ["run", name])
                ?? (manager == "yarn" || !run ? Binary(at) : null);

            RunnerStart? Binary(int named)
                => named < arguments.Count && IsOf(arguments[named], name) && !Scripts(tree).ContainsKey(name) && !Ends(named + 1)
                    ? new RunnerStart { Program = command.Program, Before = [.. arguments.Take(named + 1)], Own = [.. arguments.Skip(named + 1)], ByShell = true }
                    : null;
        }

        // A '--' a manager may take away or hand on, as its version does.
        bool Ends(int from) => from < arguments.Count && arguments[from] == RunnerOptions.Ends;

        // The runner started as 'before' starts it, with what the script gives it ahead of what the command does.
        RunnerStart? OfScript(string script, IReadOnlyList<string> own, IReadOnlyList<string> before)
        {
            var scripts = Scripts(tree);

            // A script of the runner's own name would be what starts it in place of the runner.
            if (scripts.ContainsKey(name) || own.FirstOrDefault() == RunnerOptions.Ends || WordsOf(scripts.GetValueOrDefault(script)) is not (var program, var words))
            {
                return null;
            }

            var started = program == "npx" ? Plain(words) : Started(program, words, name, modules);

            if (started is null)
            {
                return null;
            }

            var around = new[] { $"pre{script}", $"post{script}" }.FirstOrDefault(scripts.ContainsKey);

            return started with
            {
                Program = NameOf(program) == "node" ? program : command.Program,
                Before = NameOf(program) == "node" ? started.Before : before,
                Own = [.. started.Own, .. own],
                ByShell = true,
                Problem = around is null
                    ? null
                    : $"its package.json script '{script}' may run '{around}' too, which each shard would run beside the others: start {name} itself",
            };
        }

        // What npx is told to run in a script, with nothing before its name that a package manager would not know.
        RunnerStart? Plain(IReadOnlyList<string> words)
            => words.Count > 0 && words[0] == name ? new RunnerStart { Program = name, Before = [], Own = [.. words.Skip(1)] } : null;
    }

    /// <summary>
    /// The scripts of the project's <c>package.json</c> beside <paramref name="tree"/>'s start that <paramref name="program"/>
    /// given <paramref name="arguments"/> has its package manager run, in the order it runs them, each by its name with the
    /// text it hands its shell: npm's <c>run</c> (<c>run-script</c>, <c>rum</c>, <c>urn</c>), <c>test</c> (<c>t</c>,
    /// <c>tst</c>), <c>start</c>, <c>stop</c> and <c>restart</c> (its stop and its start too); pnpm's and yarn's <c>run</c>,
    /// pnpm's <c>test</c> and <c>t</c>, and a script either names as its command; each with the scripts run before and after
    /// it (<c>pre</c>, <c>post</c>), whether the manager runs them or not, and what the command hands on - after a <c>--</c>,
    /// or plain words - put after the script's text, each word quoted as the shell reads it back. npm's <c>start</c> with no
    /// such script runs <c>node server.js</c>. Unread where the manager may read a word of the command as a setting of its
    /// own, which may name another project: an option before its command, or one after the script's name with no
    /// <c>--</c> before it. Null where the command runs no script of the project's: another program, another of the
    /// manager's commands, or a script the project does not have, which the manager refuses - a <c>package.json</c> that does
    /// not read has none.
    /// </summary>
    /// <param name="tree">Where the command starts, and its files.</param>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    public static PackageScripts? ScriptsRun(RunnerTree tree, string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);

        var manager = NameOf(program).ToLowerInvariant();

        if (manager is not ("npm" or "pnpm" or "yarn"))
        {
            return null;
        }

        var at = Quiet(arguments);

        if (at >= arguments.Count)
        {
            return null;
        }

        if (arguments[at].StartsWith('-'))
        {
            return new PackageScripts([], Unread: true);
        }

        var scripts = Scripts(tree);
        var command = arguments[at];
        var script = command switch
        {
            "run" => Named(),
            "run-script" or "rum" or "urn" when manager == "npm" => Named(),
            "test" => "test",
            "t" when manager != "yarn" => "test",
            "tst" when manager == "npm" => "test",
            "start" or "stop" or "restart" when manager == "npm" => command,
            _ when manager != "npm" && scripts.ContainsKey(command) => command,
            _ => null,
        };

        if (script is null)
        {
            return null;
        }

        List<string> rest = [.. arguments.Skip(at + 1)];
        var ended = rest.Count > 0 && rest[0] == RunnerOptions.Ends;

        if (script.StartsWith('-') || (!ended && rest.Any(word => word.StartsWith('-'))))
        {
            return new PackageScripts([], Unread: true);
        }

        var handed = ended ? rest.GetRange(1, rest.Count - 1) : rest;
        var run = new List<(string Name, string Text)>();

        foreach (var each in manager == "npm" && script == "restart" && !scripts.ContainsKey(script) ? new[] { "stop", "start" } : [script])
        {
            var text = scripts.TryGetValue(each, out var given) ? given : manager == "npm" && each == "start" ? "node server.js" : null;

            if (text is null)
            {
                continue;
            }

            if (scripts.TryGetValue($"pre{each}", out var before))
            {
                run.Add(($"pre{each}", before));
            }

            run.Add((each, handed.Count == 0 ? text : $"{text} {string.Join(' ', handed.Select(ShellQuoted))}"));

            if (scripts.TryGetValue($"post{each}", out var after))
            {
                run.Add(($"post{each}", after));
            }
        }

        return run.Count == 0 ? null : new PackageScripts(run, Unread: false);

        // The script a command names after itself; none where it names none, and the manager lists its scripts.
        string? Named() => ++at < arguments.Count ? arguments[at] : null;
    }

    /// <summary><paramref name="word"/> in single quotes, each of its own a quote of its own, as a POSIX shell reads it back as it is.</summary>
    private static string ShellQuoted(string word) => $"'{word.Replace("'", "'\\''", StringComparison.Ordinal)}'";

    /// <summary>How <paramref name="command"/> starts PHPUnit; null where it does not, or not so that it is known.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="command">The command: theirs, or a shard's.</param>
    public static RunnerStart? OfPhpUnit(SplitTests tests, TestCommand command)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OfPhpUnit(TreeOf(tests), command);
    }

    /// <summary>
    /// How <paramref name="command"/> starts PHPUnit, read in <paramref name="tree"/>: as
    /// <see cref="OfPhpUnit(SplitTests, TestCommand)"/> says. Where the tree is not known, no Composer script is: a command
    /// that starts PHPUnit by one is not known to.
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    public static RunnerStart? OfPhpUnit(RunnerTree? tree, TestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var arguments = command.Arguments;

        if (!IsComposer(command.Program))
        {
            return OfPhp(command.Program, arguments, IsPhpUnit);
        }

        var at = 0;

        while (at < arguments.Count && arguments[at] is "-n" or "--no-interaction" or "-q" or "--quiet" or "--no-ansi")
        {
            at++;
        }

        if (at >= arguments.Count)
        {
            return null;
        }

        if (arguments[at] == "exec")
        {
            // The program's arguments follow a '--', before its name or after it.
            return arguments.Skip(at + 1).ToList() switch
            {
                [RunnerOptions.Ends, "phpunit", ..] => Composed(at + 3),
                ["phpunit", RunnerOptions.Ends, ..] => Composed(at + 3),
                ["phpunit"] => Composed(at + 2, ends: true),
                _ => null,
            };
        }

        if (arguments[at] is "run" or "run-script")
        {
            at++;

            if (at < arguments.Count && arguments[at].StartsWith("--timeout=", StringComparison.Ordinal))
            {
                at++;
            }
        }

        if (at >= arguments.Count
            || (at + 1 < arguments.Count && arguments[at + 1] != RunnerOptions.Ends)
            || WordsOf(Scripts(tree, "composer.json").GetValueOrDefault(arguments[at])) is not (var program, var words)
            || words.Any(word => word.StartsWith('@'))
            || OfPhp(program == "@php" ? "php" : program, words, IsPhpUnit) is not { } started)
        {
            return null;
        }

        return Composed(Math.Min(at + 2, arguments.Count), ends: at + 1 == arguments.Count) with { Scripted = started.Own };

        RunnerStart Composed(int from, bool ends = false)
            => new()
            {
                Program = command.Program,
                Before = [.. arguments.Take(from), .. ends ? [RunnerOptions.Ends] : Array.Empty<string>()],
                Own = [.. arguments.Skip(from)],
                ByShell = true,
            };
    }

    /// <summary>
    /// How <paramref name="command"/> starts a PHP script that <paramref name="isScript"/> knows by its path: the script as its
    /// own program, or PHP given it after PHP's own <c>-d</c>, <c>-c</c> and <c>-n</c>; null where it does not.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="isScript">Whether a path is the script's.</param>
    public static RunnerStart? OfPhp(TestCommand command, Func<string, bool> isScript)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(isScript);

        return OfPhp(command.Program, command.Arguments, isScript);
    }

    /// <summary>How <paramref name="program"/> given <paramref name="arguments"/> starts a PHP script (<see cref="OfPhp(TestCommand, Func{string, bool})"/>).</summary>
    private static RunnerStart? OfPhp(string program, IReadOnlyList<string> arguments, Func<string, bool> isScript)
    {
        if (isScript(program))
        {
            return new RunnerStart { Program = program, Before = [], Own = arguments };
        }

        if (!IsPhp(program))
        {
            return null;
        }

        var at = 0;

        while (at < arguments.Count && arguments[at].StartsWith('-'))
        {
            if (arguments[at] is "-d" or "-c")
            {
                at++;
            }
            else if (arguments[at] != "-n" && !arguments[at].StartsWith("-d", StringComparison.Ordinal))
            {
                return null;
            }

            at++;
        }

        return at < arguments.Count && isScript(arguments[at])
            ? new RunnerStart { Program = program, Before = [.. arguments.Take(at + 1)], Own = [.. arguments.Skip(at + 1)] }
            : null;
    }

    /// <summary>
    /// Whether <paramref name="program"/>, by its name, is one <see cref="OfDart(RunnerTree?, TestCommand, string)"/> reads
    /// the words of for <paramref name="runner"/>'s tests: it, or fvm, which starts it.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="runner">The runner's program: <c>dart</c> or <c>flutter</c>.</param>
    public static bool ReadsDart(string program, string runner) => Is(program, runner) || Is(program, Fvm);

    /// <summary>
    /// Whether <paramref name="program"/>, by its name, is one <see cref="OfNode(RunnerTree?, TestCommand, string, IReadOnlyList{string})"/>
    /// reads the words of for <paramref name="name"/>'s tests: a package manager that runs a project's scripts or packages
    /// (npx, npm, pnpm, yarn), Node.js, or the runner's own program.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="name">The runner's program, as a project's dependency installs it.</param>
    public static bool ReadsNode(string program, string name)
        => NameOf(program).ToLowerInvariant() is "npx" or "npm" or "pnpm" or "yarn" or "node" || Is(program, name);

    /// <summary>
    /// Whether <paramref name="program"/>, by its name, is one <see cref="OfPhpUnit(RunnerTree?, TestCommand)"/> reads the
    /// words of: Composer, PHP, or PHPUnit's own program.
    /// </summary>
    /// <param name="program">The program.</param>
    public static bool ReadsPhpUnit(string program) => IsComposer(program) || ReadsPhp(program, IsPhpUnit);

    /// <summary>
    /// Whether <paramref name="program"/>, by its name, is one <see cref="OfPhp(TestCommand, Func{string, bool})"/> reads the
    /// words of for the script <paramref name="isScript"/> knows: PHP, or the script itself.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="isScript">Whether a path is the script's.</param>
    public static bool ReadsPhp(string program, Func<string, bool> isScript)
    {
        ArgumentNullException.ThrowIfNull(isScript);

        return IsPhp(program) || isScript(program);
    }

    /// <summary>Whether <paramref name="program"/> is Composer, by any of the names it is started by.</summary>
    private static bool IsComposer(string program) => Path.GetFileName(program.Replace('\\', '/')) is "composer" or "composer.phar" or "composer.bat";

    /// <summary>Whether <paramref name="program"/> is PHP: php, or php with its version after it.</summary>
    private static bool IsPhp(string program)
        => NameOf(program) is { } php && php.StartsWith("php", StringComparison.Ordinal) && !php.AsSpan(3).ContainsAnyExcept("0123456789.");

    /// <summary>Whether <paramref name="path"/> names PHPUnit's own program, at a version or as its archive.</summary>
    private static bool IsPhpUnit(string path) => PhpUnitProgram.IsMatch(Path.GetFileName(path.Replace('\\', '/')));

    /// <summary>A command that starts a runner by its own program, or by Node.js: its own arguments and what comes before them.</summary>
    private static RunnerStart? Started(string program, IReadOnlyList<string> arguments, string name, IReadOnlyList<string> modules)
    {
        if (NameOf(program) == name)
        {
            return new RunnerStart { Program = program, Before = [], Own = arguments };
        }

        if (NameOf(program) != "node")
        {
            return null;
        }

        var at = 0;

        while (at < arguments.Count && arguments[at].StartsWith('-'))
        {
            if (NodeOther.Contains(arguments[at]))
            {
                return null;
            }

            at += NodeValued.Contains(arguments[at]) ? 2 : 1;
        }

        return at < arguments.Count && $"/{arguments[at].Replace('\\', '/')}" is var path && modules.Any(module => path.EndsWith($"/{module}", StringComparison.Ordinal))
            ? new RunnerStart { Program = program, Before = [.. arguments.Take(at + 1)], Own = [.. arguments.Skip(at + 1)] }
            : null;
    }

    /// <summary>The first of a package manager's arguments that is not an option that only keeps it quiet.</summary>
    private static int Quiet(IReadOnlyList<string> arguments) => arguments.TakeWhile(argument => argument is "-s" or "--silent").Count();

    /// <summary>Whether <paramref name="named"/> is what npx is told to run for <paramref name="name"/>: it, or it at a version.</summary>
    private static bool IsOf(string named, string name) => named == name || named.StartsWith($"{name}@", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="program"/> is <paramref name="name"/>, however its path is spelled (<see cref="ResolvedTestInvocation.RunsTestsOf"/>).</summary>
    private static bool Is(string program, string name) => string.Equals(Path.GetFileNameWithoutExtension(program), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>A program's name, without its directory, or the ending Windows starts one by.</summary>
    private static string NameOf(string program)
    {
        var file = Path.GetFileName(program.Replace('\\', '/'));

        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }

    /// <summary>The program <paramref name="script"/> starts and its other words, where every one is plain; null where one is not, or there is none.</summary>
    private static (string Program, IReadOnlyList<string> Words)? WordsOf(string? script)
        => script?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } words && words.All(word => PlainWord.IsMatch(word)) ? (words[0], words[1..]) : null;

    /// <summary>
    /// The scripts of the project whose file is beside where the tests start, by name, each its text; a list of one is that
    /// one, and any other is none. None where <paramref name="tree"/> is not known.
    /// </summary>
    private static IReadOnlyDictionary<string, string> Scripts(RunnerTree? tree, string file = "package.json")
    {
        var scripts = new Dictionary<string, string>(StringComparer.Ordinal);

        if (tree is null)
        {
            return scripts;
        }

        var path = Path.Combine(tree.Start, file);

        try
        {
            if (tree.Files.FileExists(path)
                && JsonDepth.ParseNode(tree.Files.ReadAllText(path)) is JsonObject project
                && project.TryGetPropertyValue("scripts", out var held)
                && held is JsonObject named)
            {
                foreach (var (name, script) in named)
                {
                    scripts[name] = ResultFiles.TextOf(script is JsonArray { Count: 1 } one ? one[0] : script) ?? string.Empty;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // What cannot be read starts nothing known, and the command is refused as any other such.
        }

        return scripts;
    }

    /// <summary>Where <paramref name="tests"/> start, and their files.</summary>
    private static RunnerTree TreeOf(SplitTests tests) => new(tests.Files, tests.Start);
}

/// <summary>The scripts of a project's <c>package.json</c> a command has its package manager run (<see cref="RunnerStart.ScriptsRun"/>).</summary>
/// <param name="Run">Each script, by its name, with the text the manager hands its shell, in the order it runs them.</param>
/// <param name="Unread">Whether the manager may read a word of the command as a setting of its own, which may name another project.</param>
internal sealed record PackageScripts(IReadOnlyList<(string Name, string Text)> Run, bool Unread);

/// <summary>Where a runner's command starts, and the files there: what tells how a command starts its runner, beside the command.</summary>
/// <param name="Files">The file system the tree is on.</param>
/// <param name="Start">Where the command starts, whole.</param>
internal sealed record RunnerTree(IFileSystem Files, string Start);
