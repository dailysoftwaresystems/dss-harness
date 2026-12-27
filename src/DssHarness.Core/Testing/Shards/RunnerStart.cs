using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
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
    /// The first argument of <paramref name="command"/> cmd.exe would read again as its own, and so run or change: of a batch
    /// file's, one no line carries to it as it is (<see cref="BatchFiles.Unsaid"/>); on Windows of what fvm hands cmd.exe
    /// unquoted, one holding anything cmd reads as its own (<see cref="BatchFiles.Reread"/>). <see langword="null"/> where
    /// there is none.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="platform">The operating system it starts on, as a configuration names it.</param>
    public static string? Reread(TestCommand command, string platform)
    {
        ArgumentNullException.ThrowIfNull(command);

        return BatchFiles.Is(command.Program) ? BatchFiles.Unsaid(command.Arguments)
            : PlatformNames.Same(platform, PlatformNames.Windows) && ProgramTable.IsNamed(command.Program, Fvm) ? BatchFiles.Reread(command.Arguments)
            : null;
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
                $"cmd.exe reads again what '{command.Program}' is given, and one argument of it - '{reread}' - holds "
                + (BatchFiles.Is(command.Program)
                    ? $"{BatchFiles.UnsaidSaid}, which no line carries to it as it is"
                    : $"what cmd reads as its own: one of {BatchFiles.Said}")
                + $". No test was run. Start the program that '{command.Program}' starts instead.");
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
        var byFvm = ProgramTable.IsNamed(command.Program, Fvm);
        var at = byFvm ? arguments.TakeWhile(argument => argument == "--verbose").Count() + 1 : 0;

        if (byFvm ? at > arguments.Count || arguments[at - 1] != program : !ProgramTable.IsNamed(command.Program, program))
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

    /// <summary>
    /// How <paramref name="command"/> starts a runner of JavaScript's - itself, by Node.js, by npx, or by a package manager
    /// as its row in the table of programs names it (<see cref="Manager"/>), its command where its readings say it stands
    /// (<see cref="CommandAt"/>); null where it does not, or not so that it is known.
    /// </summary>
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

        return ProgramTable.IsNamed(command.Program, "npx") ? Executed(0)
            : Manager(command.Program) switch
            {
                "npm" => Npm(),
                { } manager => Managed(manager),
                null => Started(command.Program, arguments, name, modules),
            };

        RunnerStart? Npm()
        {
            var at = Quiet(arguments);

            if (at >= arguments.Count)
            {
                return null;
            }

            // npm's command, as npm resolves the word - its other names and the start of one alone among them.
            switch (NpmCommandNames.Of(arguments[at]))
            {
                case "exec":
                    return Executed(at + 1, mustEnd: true);

                case "run-script":
                    at++;
                    break;

                case "test":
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
            if (manager == "yarn" && tree is not null)
            {
                ServedYarn(tree, tree.Start);
            }

            // Its command where its readings say it stands (pnpm's past its pm and with's version): none known where none
            // surely does - its m, read as its -r, before it, its name running one itself, an option before it.
            if (CommandAt(command.Program, arguments, Quiet(arguments)) is not { } at || at >= arguments.Count)
            {
                return null;
            }

            // pnpm's word as pnpm reads it, the scripts it runs read so too (PnpmCommandOf: its run by either name, a word
            // its fallback takes the script it runs, t and tst test), the runner read only where it runs one script alone
            // (PnpmWord.RunsAScriptAlone) - never where it runs a command of its own, which a script of that name is read
            // beside (PnpmWord.BothWays) or among others; yarn's as it stands.
            var word = arguments[at];

            if (manager == "pnpm")
            {
                var read = PnpmCommandOf(word);

                if (read.Command == "exec")
                {
                    return Binary(at + 1);
                }

                if (!read.RunsAScriptAlone)
                {
                    return null;
                }

                word = read.Command;
            }

            var run = word == "run";

            at += run ? 1 : 0;

            if (at >= arguments.Count)
            {
                return null;
            }

            // A script goes before a program of its name.
            return OfScript(
                    run ? arguments[at] : word,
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

            var started = ProgramTable.IsNamed(program, "npx") ? Plain(words) : Started(program, words, name, modules);

            if (started is null)
            {
                return null;
            }

            var around = new[] { $"pre{script}", $"post{script}" }.FirstOrDefault(scripts.ContainsKey);

            return started with
            {
                Program = ProgramTable.IsNamed(program, "node") ? program : command.Program,
                Before = ProgramTable.IsNamed(program, "node") ? started.Before : before,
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
    /// The scripts of the project's <c>package.json</c> that
    /// <paramref name="program"/> given <paramref name="arguments"/> has its package manager run - the project the manager
    /// finds from <paramref name="tree"/>'s start, at or above it, as its own source finds it (<see cref="ProjectOf"/>),
    /// each script with that project's directory, where the manager starts it - the manager its row
    /// in the table of programs names, by any name its package installs it under and with its version after it
    /// (<see cref="Manager"/>: <c>pn</c>, <c>pnpm@9</c>) - in the order it runs them, each by its name with the text it
    /// hands its shell: npm's <c>run-script</c>, <c>test</c>, <c>start</c>, <c>stop</c> and <c>restart</c> (its stop
    /// and its start too), each word read as npm resolves it to its command - <c>run</c>, <c>rum</c>, <c>t</c>,
    /// <c>tes</c> - by the one reading of them (<see cref="NpmCommandNames.Of"/>); pnpm's and yarn's <c>run</c>, pnpm's
    /// <c>run-script</c>, <c>test</c>, <c>t</c> and <c>tst</c>, <c>start</c> and <c>restart</c> (its stop, its restart
    /// and its start), a name pnpm's run is given written as a regular expression every script whose name it matches
    /// (<see cref="PnpmSelected"/>), and a script either names as its command - pnpm's command the word its readings
    /// say stands so (<see cref="CommandAt"/>), past its <c>pm</c> and past <c>with</c>'s version, whose words the pnpm
    /// it starts reads as its own; each with the scripts run before and after it (<c>pre</c>, <c>post</c>), whether the
    /// manager runs them or not, and what the command hands on - after a <c>--</c>, or plain words - put after the
    /// script's text as the words they are, which every manager writes as themselves and every shell reads so where
    /// each is plain (<see cref="PlainWords.Is"/>), the one reading of them (<see cref="Execution.HeavyCommands"/>)
    /// reading them with the script's own. npm's and pnpm's <c>start</c> with no such script runs <c>node
    /// server.js</c>. npm's lifecycle commands - <c>install</c>, <c>ci</c>, <c>install-test</c> (<c>it</c>),
    /// <c>install-ci-test</c> (<c>cit</c>), <c>rebuild</c>, <c>pack</c>, <c>publish</c>, <c>version</c> and the other
    /// names npm gives them - run the lifecycle scripts npm names for each (<see cref="NpmLifecycles"/>); yarn's
    /// installs, pack, publish and version theirs, given no command an install
    /// (<see cref="YarnLifecycles"/>); pnpm's every command (<see cref="PnpmCommands"/>) but a script's run and those
    /// that run a program its words name every lifecycle script the project defines, which of them install not read
    /// from pnpm's code (<see cref="PnpmLifecycle"/>) - one the project gives a script's name that is no lifecycle
    /// script, which pnpm 11 runs as its own command and an older pnpm ran as that script, both, every script either
    /// runs; and before what pnpm's run's handler runs - its run given a script's name or none, its restart, a word its
    /// fallback takes - pnpm's install, as a command of its own (<see cref="PackageScripts.First"/>), where its check
    /// of the project's dependencies may run one (<see cref="PnpmChecked"/>). Unread where the manager may read a word
    /// of the command as a setting of its own, which may name another project: an option before its command, or a word
    /// that may be read as one (pnpm's <c>m</c>), or one after the script's name with no <c>--</c> before it; and where
    /// it hands a script a word that is not plain, which it writes in its own shell's quoting; and where the project's file
    /// does not tell the scripts it holds (<see cref="ProjectFile.Unread"/>, its causes), saying why
    /// (<see cref="PackageScripts.Why"/>). An install of a project in an npm or
    /// yarn workspace, or of the workspace's own root, runs its packages' scripts too, which are not read and are said
    /// (<see cref="PackageScripts.Packages"/>). None run where the command is one
    /// of these and runs no script of the project's: a script the project does not have, which npm and pnpm refuse, a
    /// lifecycle it defines no script of, a package named - a project with no <c>package.json</c> has none; and unread
    /// where no word of the command surely stands as its command - its name runs one itself (pnpm's <c>pnpx</c>, its
    /// <c>dlx</c>). Null where the command is none of these, so what it runs is not read here: another program, another
    /// of the manager's commands - pnpm's <c>exec</c>, <c>dlx</c> and <c>create</c>, which run a program its words name
    /// - a word npm reads as no command of its own or as two, a word pnpm takes as none of its commands that names
    /// no script of the project's, which pnpm runs as a program (its fallback, <see cref="PnpmCommands"/>), or a name yarn
    /// is given to run that names none, by which it runs a program the project's dependencies install (yarn 4.9.2's plugin-essentials run.ts, getPackageAccessibleBinaries) or,
    /// where it holds a colon, the script of that name another workspace gives (run.ts).
    /// </summary>
    /// <param name="tree">Where the command starts, its files, and its environment and workspace where they are known.</param>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    public static PackageScripts? ScriptsRun(RunnerTree tree, string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);

        if (Manager(program) is not { } manager)
        {
            return null;
        }

        if (manager == "yarn" && (tree.Project is { } walk ? walk(ProjectWalk.Yarn).Path : tree.Start) is { } yarns)
        {
            ServedYarn(tree, yarns);
        }

        var at = Quiet(arguments);

        // yarn given no command installs (its default command); npm and pnpm given none print their help.
        if (at >= arguments.Count)
        {
            if (manager != "yarn")
            {
                return new PackageScripts([], Unread: false);
            }

            var installed = ProjectOf(tree, manager);

            return installed.Unread is { } why ? new PackageScripts([], Unread: true, why) : Lifecycle(tree, installed, YarnLifecycles[0], []);
        }

        // Its command (pnpm's past its pm and with's version, every word before it no option); unread where none surely stands.
        if (CommandAt(program, arguments, at) is not { } stands)
        {
            return Optioned();
        }

        at = stands;

        if (arguments[at].StartsWith('-'))
        {
            return Optioned();
        }

        // npm's command, as npm resolves the word; pnpm's as pnpm reads it, a word its fallback takes the script that runs
        // (PnpmCommandOf), the runner it starts read so too; none that npm runs, where it resolves to none.
        var pnpm = manager == "pnpm" ? PnpmCommandOf(arguments[at]) : (PnpmWord?)null;
        (string? Command, bool Fallback) read = pnpm is { } taken ? (taken.Command, taken.Fallback)
            : manager == "npm" ? (NpmCommandNames.Of(arguments[at]), false)
            : (arguments[at], false);

        if (read.Command is not { } command)
        {
            return null;
        }

        var fallback = read.Fallback;

        // A project whose scripts cannot be told (ProjectFile.Unread) tells nothing of those the command runs, which may be any.
        var project = ProjectOf(tree, manager);

        if (project.Unread is { } unread)
        {
            return new PackageScripts([], Unread: true, unread);
        }

        var scripts = project.Scripts;

        // A command of the manager's own that runs the project's lifecycle scripts - by its name, or its name and the word
        // after it (yarn's set resolution) - before any script of the project's that shares its name.
        var second = at + 1 < arguments.Count ? $"{command} {arguments[at + 1]}" : null;

        PackageLifecycle[] lifecycles = manager == "npm" ? NpmLifecycles : manager == "yarn" ? YarnLifecycles : [];

        if (second is not null && lifecycles.FirstOrDefault(each => each.Names.Contains(second, StringComparer.Ordinal)) is { } paired)
        {
            return Lifecycle(tree, project, paired, arguments.After(at + 2));
        }

        if (lifecycles.FirstOrDefault(each => each.Names.Contains(command, StringComparer.Ordinal)) is { } lifecycle)
        {
            return Lifecycle(tree, project, lifecycle, arguments.After(at + 1));
        }

        // pnpm's commands that run a program its words name - exec, dlx and create (pnpm 11's exec/commands' exec.ts, dlx.ts,
        // create.ts) - run what that program runs, which is not read here, as npm's exec is not.
        if (manager == "pnpm" && command is "exec" or "dlx" or "create")
        {
            return null;
        }

        // A word none of pnpm's commands is, pnpm runs as its run of that script (PnpmCommandOf) - and where the project
        // selects no script by it, but for start, a program by that name (run.ts' handleMissingScript hands the command to
        // exec), which is not read here, as exec's is not.
        if (fallback && command is not "start" && PnpmSelected(scripts, command) is { Count: 0 })
        {
            return null;
        }

        // Which of pnpm's commands install cannot be told here: every one but a script's run (run, run-script, restart) is
        // read as an install that runs every lifecycle script the project defines, the safe side; and one the project gives
        // a script's name that is no lifecycle script (PnpmWord.BothWays) both ways, the script's run beside the
        // install's, the heavier of the two (below).
        var install = pnpm is { RunHandled: false } ? Lifecycle(tree, project, PnpmLifecycle, arguments.After(at + 1)) : null;

        if (install is not null && pnpm is { } own && !own.BothWays(scripts))
        {
            return install;
        }

        // pnpm's run's handler - its run, run-script and restart, and each word it takes through its fallback, t, tst and
        // start among them, or that the project overrides - checks the project's dependencies before it selects any script,
        // and may install them first.
        var check = pnpm is { RunHandled: true } || (manager == "pnpm" && PnpmOverridable(arguments, at) is { } overridable && PnpmOverridden(project, overridable)) ? PnpmChecked(tree) : null;
        var first = check is { Installs: true } ? PnpmInstallBefore(arguments, at, tree.Alone) : null;

        var script = command switch
        {
            "run" => Named(),
            "run-script" when manager == "npm" => Named(),
            "test" => "test",
            "start" or "stop" or "restart" when manager == "npm" => command,
            "restart" when manager == "pnpm" => command,
            _ when manager == "pnpm" && fallback => command,
            _ when manager != "npm" && scripts.ContainsKey(command) => command,
            _ => null,
        };

        if (script is null)
        {
            // npm's and pnpm's run given no script's name list the scripts, running none; any other command is not read here.
            return command is "run" or "run-script" && at >= arguments.Count ? new PackageScripts([], Unread: false) { First = first, FirstWhy = check?.Why } : null;
        }

        // The words after the script's name, the command's own, never copied: what the script is handed is theirs (SharedWords).
        var rest = arguments.After(at + 1);
        var ended = rest.Count > 0 && rest[0] == RunnerOptions.Ends;

        if (script.StartsWith('-') || (!ended && rest.Dashed(0) < rest.Count))
        {
            return Optioned();
        }

        // A name the project gives no script, yarn runs as a program its dependencies install, or as another workspace's
        // script, neither read here - as what pnpm runs so through its fallback is not (above).
        if (manager == "yarn" && !scripts.ContainsKey(script))
        {
            return null;
        }

        var handed = ended ? rest.After(1) : rest;
        var run = new List<PackageScript>();

        // The scripts the name runs: npm's restart with no script of its own its stop and its start; pnpm's restart its stop,
        // its restart and its start (pnpm 11.29.0's exec/commands/src/restart.ts); pnpm's run of a name each script it
        // selects (PnpmSelected), unread where which cannot be told.
        IReadOnlyList<string>? named = manager == "npm" && script == "restart" && !scripts.ContainsKey(script) ? ["stop", "start"]
            : manager == "pnpm" && command == "restart" ? ["stop", "restart", "start"]
            : manager == "pnpm" && script != "start" ? PnpmSelected(scripts, script)
            : [script];

        if (named is null)
        {
            return new PackageScripts([], Unread: true);
        }

        foreach (var each in named)
        {
            var text = scripts.TryGetValue(each, out var given) ? given : manager is "npm" or "pnpm" && each == "start" ? "node server.js" : null;

            if (text is null)
            {
                continue;
            }

            // A word handed on that is not plain the manager writes in its own shell's quoting, which no reading takes.
            if (!handed.Plain())
            {
                return new PackageScripts([], Unread: true);
            }

            if (scripts.TryGetValue($"pre{each}", out var before))
            {
                run.Add(new(project.Directory, $"pre{each}", before, []));
            }

            run.Add(new(project.Directory, each, text, handed));

            if (scripts.TryGetValue($"post{each}", out var after))
            {
                run.Add(new(project.Directory, $"post{each}", after, []));
            }
        }

        var ran = new PackageScripts(run, Unread: false) { First = first, FirstWhy = check?.Why };

        // A command of pnpm's the project gives a script's name, read both ways (above): unread where its install's reading
        // is, else every script either runs.
        return install switch
        {
            null => ran,
            { Unread: true } => install,
            _ => ran with { Run = [.. install.Run, .. ran.Run] },
        };

        // The script a command names after itself; none where it names none, and the manager lists its scripts.
        string? Named() => ++at < arguments.Count ? arguments[at] : null;

        // An option among the command's words leaves what it runs unread - said where it is pnpm's that may set its check
        // before a script.
        PackageScripts Optioned() => new([], Unread: true, manager == "pnpm" ? PnpmCheckOption(arguments) : null);
    }

    /// <summary>The lifecycle scripts npm's <c>install</c> and <c>ci</c> run in the project, in order (npm 11's using-npm/scripts.md, "Life Cycle Operation Order").</summary>
    private static readonly string[] NpmInstallScripts = ["preinstall", "install", "postinstall", "prepublish", "preprepare", "prepare", "postprepare"];

    /// <summary>The scripts npm's <c>test</c> runs, in order - after an install by <c>install-test</c> and <c>install-ci-test</c>.</summary>
    private static readonly string[] NpmTestScripts = ["pretest", "test", "posttest"];

    /// <summary>
    /// npm's commands that run the project's lifecycle scripts (npm 11's using-npm/scripts.md, "Life Cycle Operation Order";
    /// its lib/commands/install.js and ci.js run the project's own only with no package named), each by its own name: a
    /// command's word is read as npm resolves it - <c>i</c>, <c>isntall</c>, <c>cit</c> - by the one reading of them
    /// (<see cref="NpmCommandNames.Of"/>).
    /// </summary>
    private static readonly PackageLifecycle[] NpmLifecycles =
    [
        new(["install"], NpmInstallScripts, [], Installs: true),
        new(["ci"], NpmInstallScripts, [], Installs: true),
        new(["install-test"], NpmInstallScripts, NpmTestScripts, Installs: true),
        new(["install-ci-test"], NpmInstallScripts, NpmTestScripts, Installs: true),
        new(["rebuild"], ["preinstall", "install", "postinstall", "prepare"], [], Installs: true),
        new(["pack"], ["prepack", "prepare", "postpack"], [], Dot: true),
        new(["publish"], ["prepublishOnly", "prepack", "prepare", "postpack", "publish", "postpublish"], [], Dot: true),
        new(["version"], ["preversion", "version", "postversion"], [], Operand: true),
    ];

    /// <summary>The lifecycle scripts yarn's installs run in the project, in order (yarn 4.19.0's bin/yarn.js, a workspace's own).</summary>
    private static readonly string[] YarnInstallScripts = ["preinstall", "install", "postinstall"];

    /// <summary>
    /// yarn's commands that run the project's lifecycle scripts, yarn 4.19.0's: an install - given no command, install, and
    /// each command it installs after (add, dedupe, link, rebuild, remove, set resolution, unlink, unplug, up,
    /// upgrade-interactive, version, workspaces focus) - runs the install's (<see cref="YarnInstallScripts"/>) whatever it
    /// is given; pack its prepack and postpack; npm publish prepublish, prepack and postpack. The install first, which the
    /// default command is. yarn 1 is not served (<see cref="ServedYarn"/>).
    /// </summary>
    private static readonly PackageLifecycle[] YarnLifecycles =
    [
        new(["install", "add", "dedupe", "link", "rebuild", "remove", "set resolution", "unlink", "unplug", "up", "upgrade-interactive", "version", "workspaces focus"], [], YarnInstallScripts, Installs: true),
        new(["pack"], [], ["prepack", "postpack"]),
        new(["npm publish"], [], ["prepublish", "prepack", "postpack"]),
    ];

    /// <summary>
    /// Refuses a command of yarn's in a project of yarn 1's, which is not served, in the words that say what tells it and what to use instead (<see cref="ProjectScripts.FirstYarn"/>). Nothing where the tree the command starts
    /// in is not known.
    /// </summary>
    /// <param name="tree">Where the command starts.</param>
    /// <param name="directory">The project's directory.</param>
    /// <exception cref="HarnessException">The project is one of yarn 1's (<see cref="HarnessExit.Refused"/>).</exception>
    private static void ServedYarn(RunnerTree tree, string directory)
    {
        if (tree.Root is { } root && (tree.Scripts ?? new ProjectScripts()).FirstYarn(tree.Files, directory, root) is { } told)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"{told}, and yarn 1 is not served: move the project to yarn {YarnServed} ('corepack use yarn@{YarnServed}' in its root), npm or pnpm.");
        }
    }

    /// <summary>The yarn a project of yarn 1's is told to move to.</summary>
    internal const string YarnServed = "4";

    /// <summary>
    /// pnpm's commands, each by every name it takes, as pnpm 11.29.0's own source names them: the commands its
    /// pnpm/src/cmd/index.ts lists, each by its <c>commandNames</c> (its help's in pnpm/src/cmd/help.ts). A word none of
    /// these is pnpm runs as its run of the project's script by that name, and, where the project selects none, as a
    /// program (<see cref="ScriptsRun"/>). A name an older pnpm took as none of its commands is read as this one's.
    /// </summary>
    private static readonly HashSet<string> PnpmCommands = new(StringComparer.Ordinal)
    {
        "access", "add", "adduser", "approve-builds", "audit", "bin", "bugs", "c", "cache", "cat-file", "cat-index", "change",
        "ci", "clean", "clean-install", "completion", "config", "create", "dedupe", "deploy", "deprecate", "dislink",
        "dist-tag", "dist-tags", "dlx", "docs", "doctor", "env", "exec", "fetch", "find", "find-hash", "get", "help", "home",
        "i", "ic", "ignored-builds", "import", "info", "init", "install", "install-clean", "install-test", "issues", "it",
        "la", "lane", "licenses", "link", "list", "ll", "ln", "login", "logout", "ls", "m", "multi", "outdated", "owner",
        "owners", "pack", "pack-app", "patch", "patch-commit", "patch-remove", "peers", "ping", "pkg", "prefix", "prune",
        "publish", "purge", "rb", "rebuild", "recursive", "remove", "repo", "restart", "rm", "root", "rt", "run",
        "run-script", "runtime", "s", "sbom", "se", "search", "self-update", "set", "set-script", "setup", "show", "ss",
        "stage", "star", "stars", "store", "team", "un", "undeprecate", "uni", "uninstall", "unlink", "unpublish", "unstar",
        "up", "update", "upgrade", "v", "version", "view", "whoami", "why", "with",
    };

    /// <summary>
    /// pnpm's commands that its run takes in their place where the project gives a script the word's name, each by every name
    /// it takes: the ones whose modules pnpm 11.29.0 marks overridableByScript (pnpm/src/cmd/index.ts), its clean
    /// (clean.ts), its rebuild (rebuild.ts), its setup (setup.ts) and its deploy (deploy.ts).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmOverridables = ["clean", "purge", "rebuild", "rb", "setup", "deploy"];

    /// <summary>
    /// The word at <paramref name="at"/> among pnpm's <paramref name="arguments"/> where it is a command its run takes in its
    /// place where the project gives a script that name (<see cref="PnpmOverridden"/>): pnpm 11.29.0's main.ts
    /// redirectToOverridingScript, which its <c>pm</c> before the command keeps from it - read so where that stands first
    /// and the command right after it, where no option can take it for a value; null for any other word, and after that
    /// <c>pm</c>. Its <c>--global</c>, which keeps it too, is not read: the cautious side.
    /// </summary>
    private static string? PnpmOverridable(IReadOnlyList<string> arguments, int at)
        => PnpmOverridables.Contains(arguments[at], StringComparer.Ordinal) && !(at == 1 && arguments[0] == "pm") ? arguments[at] : null;

    /// <summary>
    /// Whether <paramref name="project"/> gives <paramref name="word"/> a script, with text, that pnpm's run runs in the
    /// place of its own command (<see cref="PnpmOverridable"/>) - where its file does not read, as if it did.
    /// </summary>
    private static bool PnpmOverridden(ProjectFile project, string word)
        => project.Unread is not null || (project.Scripts.TryGetValue(word, out var text) && text.Length > 0);

    /// <summary>
    /// The command pnpm runs given <paramref name="word"/> as its command word, as pnpm 11.29.0 reads it - the one reading of
    /// it, by the scripts a command runs (<see cref="ScriptsRun"/>) and the runner it starts
    /// (<see cref="OfNode(SplitTests, TestCommand, string, IReadOnlyList{string})"/>) alike:
    /// its run by either name (exec/commands/src/run.ts' commandNames, run and run-script) as <c>run</c>; another of its
    /// commands (<see cref="PnpmCommands"/>) as the word it is; and a word none of them is the script its fallback runs
    /// (pnpm/src/parseCliArgs.ts' fallbackCommand <c>run</c>), its <c>t</c> and <c>tst</c> <c>test</c> (run.ts'
    /// expandTestShorthand, which reads them so only where the fallback took them), with <c>Fallback</c> true.
    /// </summary>
    /// <param name="word">pnpm's command word, where its readings say it stands (<see cref="CommandAt"/>).</param>
    private static PnpmWord PnpmCommandOf(string word)
        => PnpmCommands.Contains(word) ? new(word == "run-script" ? "run" : word, false) : new(word is "t" or "tst" ? "test" : word, true);

    /// <summary>
    /// pnpm's command word as pnpm 11.29.0 reads it (<see cref="PnpmCommandOf"/>), the one reading of what it runs, by the
    /// scripts a command runs (<see cref="ScriptsRun"/>) and the runner it starts alike.
    /// </summary>
    /// <param name="Command">The command it runs: its run by either name as <c>run</c>, another of its commands as the word, or the script its fallback runs.</param>
    /// <param name="Fallback">Whether its fallback took the word: none of its commands is it.</param>
    private readonly record struct PnpmWord(string Command, bool Fallback)
    {
        /// <summary>
        /// Whether pnpm runs one script of the project's alone for the word, which the runner it starts is read from: its run
        /// of the script named after it, or the script its fallback takes the word for. Any other command runs one of its own:
        /// a script of that name is read beside it where the project gives it one (<see cref="BothWays"/>) - pnpm 11 runs
        /// its own command, an older pnpm ran the script - and its install's and its restart's are among others, so no
        /// reading of a script alone tells what the command starts. The words its run's handler takes but its restart, which
        /// runs three (<see cref="RunHandled"/>).
        /// </summary>
        public bool RunsAScriptAlone => RunHandled && Command != "restart";

        /// <summary>
        /// Whether pnpm's run's handler takes the word - its run by either name, its restart, and each word its fallback
        /// takes - which checks the project's dependencies before it selects any script (<see cref="PnpmChecked"/>). Of its
        /// other commands, exec, dlx and create run a program their words name, which <see cref="ScriptsRun"/> does not
        /// read, and the rest of pnpm's own are read as an install (<see cref="ScriptsRun"/>). The one set of the words it
        /// takes, which the install's reading, the check, <see cref="Checked"/> and <see cref="RunsAScriptAlone"/> read.
        /// </summary>
        public bool RunHandled => Fallback || Command is "run" or "restart";

        /// <summary>
        /// Whether pnpm checks the project's dependencies before the command, and may install them first: its run's
        /// handler's words (<see cref="RunHandled"/>) and its exec (pnpm 11.29.0's exec/commands' run.ts and exec.ts, each
        /// calling runDepsStatusCheck where verifyDepsBeforeRun is set).
        /// </summary>
        public bool Checked => RunHandled || Command == "exec";

        /// <summary>
        /// Whether the word, a command of pnpm's own none its run's handler takes (<see cref="RunHandled"/>, which
        /// <see cref="ScriptsRun"/> asks first: it reads this of its install alone), is one the project gives a script's name
        /// that is no lifecycle script (<see cref="PnpmLifecycle"/>): pnpm 11.29.0 runs its own
        /// command (pnpm/src/cmd/index.ts lists it) - but for those that script overrides (<see cref="PnpmOverridden"/>),
        /// which an older pnpm ran as its own - and an older pnpm, where it was none of its commands, ran that script
        /// (pnpm v10.20.0's lists no sbom), and which pnpm runs is not told by the command - read both ways.
        /// </summary>
        /// <param name="scripts">The project's scripts, by name.</param>
        public bool BothWays(IReadOnlyDictionary<string, string> scripts)
            => scripts.ContainsKey(Command) && !PnpmLifecycle.Always.Contains(Command, StringComparer.Ordinal);
    }

    /// <summary>
    /// The scripts of <paramref name="scripts"/> pnpm's run of <paramref name="name"/> runs, as pnpm 11.29.0 selects them
    /// (its exec/commands/src/runRecursive.ts' getSpecifiedScripts, regexpCommand.ts' tryBuildRegExpFromCommand): the
    /// script by that name, where the project defines one with text - one with none it selects by no name; else, a name written as a regular expression - between
    /// slashes, each slash inside it after a backslash - every script with text whose name it matches, in the order the
    /// project defines them, and none where flags follow it, which pnpm refuses; else none. The expression read as pnpm's
    /// <c>new RegExp</c> reads it, with no flags, by the one reading of an ECMA-262 pattern (<see cref="EcmaPattern.Read"/>);
    /// null where that reading refuses it - one .NET and ECMA-262 read apart, one the linear engine lacks - so which
    /// scripts it selects cannot be told.
    /// </summary>
    private static IReadOnlyList<string>? PnpmSelected(IReadOnlyDictionary<string, string> scripts, string name)
    {
        // A script by that name where it has text (getSpecifiedScripts' `if (scripts[scriptName])`); one with none read on.
        if (scripts.TryGetValue(name, out var named) && named.Length > 0)
        {
            return [name];
        }

        var end = name.LastIndexOf('/');

        if (name.Length < 3 || name[0] != '/' || end < 2)
        {
            return [];
        }

        var pattern = name[1..end];

        for (var at = 0; at < pattern.Length; at++)
        {
            if (pattern[at] == '/' && (at == 0 || pattern[at - 1] != '\\'))
            {
                return [];
            }
        }

        if (end + 1 < name.Length)
        {
            return [];
        }

        return EcmaPattern.Read(pattern, out _) is { } selector
            ? [.. scripts.Where(script => script.Value.Length > 0 && selector.IsMatch(script.Key)).Select(script => script.Key)]
            : null;
    }

    /// <summary>
    /// The variables that set whether pnpm's check of the project's dependencies installs before its run's handler runs a
    /// script, by the names pnpm 11.29.0 reads them by (config/reader's env.ts getEnvKeySuffix: its prefix and the setting's
    /// name, both in one case).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmCheckVariables = PnpmVariables(PnpmCheckKey);

    /// <summary>
    /// The values pnpm takes from a variable of it (<see cref="PnpmCheckVariables"/>): those its schema, types.ts'
    /// <c>[Boolean, 'install', 'warn', 'error', 'prompt']</c>, parses (env.ts parseValueByTypeUnion, its Boolean the words
    /// true and false alone); a variable holding any other is passed over (envVars.ts applyEnvVarSettings: "undefined means
    /// that the env key was defined, but its value couldn't be parsed").
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmCheckVariableValues = ["true", "false", "install", "warn", "error", "prompt"];

    /// <summary>
    /// The key of pnpm's YAML settings files that sets it: its camelCase name alone, for pnpm 11.29.0 applies a setting of
    /// its <c>pnpm-workspace.yaml</c> and of its global <c>config.yaml</c> only where its key is written in camelCase
    /// (config/reader's getConfig/workspaceManifestSettings.ts addSettingsFromWorkspaceManifestToConfig:
    /// <c>if (!isCamelCase(key)) continue</c>; localSettings.ts and globalConfigYaml.ts say such a key "ignored because they
    /// are not written in camelCase"), so <c>verify-deps-before-run</c> there names nothing pnpm reads.
    /// </summary>
    private const string PnpmCheckKey = "verifyDepsBeforeRun";

    /// <summary>
    /// An option's or a setting's name as pnpm 11.29.0 folds it to its key - camelCased (config/reader's loadConfigSources,
    /// its dashes, underscores and dots apart) - in one case, so that each spelling of a key folds to the key's own.
    /// </summary>
    /// <param name="name">The name.</param>
    private static string PnpmFolded(string name) => string.Concat(name.Where(letter => letter is not ('-' or '_' or '.'))).ToLowerInvariant();

    /// <summary>
    /// The values of that setting under which the check installs: install, and prompt, which asks and installs where it is
    /// told yes - pnpm 11.29.0's exec/commands/src/runDepsStatusCheck.ts switches on the value and installs on these two
    /// strings alone, so every other value - false, true, warn, error, a null, any other string, a list or a mapping -
    /// installs nothing, however its file spells it.
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmChecksInstalling = ["install", "prompt"];

    /// <summary>
    /// The values pnpm takes from a variable of its check (<see cref="PnpmCheckVariableValues"/>) but those under which the
    /// check installs (<see cref="PnpmChecksInstalling"/>).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmChecksQuiet = [.. PnpmCheckVariableValues.Except(PnpmChecksInstalling, StringComparer.Ordinal)];

    /// <summary>
    /// The variables that may set pnpm's check to install nothing, each a way a remedy may say, the shortest first: its
    /// upper-case one alone, then both (<see cref="PnpmCheckVariables"/>), where the other is set to a value under which it
    /// installs. Whether one lifts a refusal is told by reading the check again so set (<see cref="PnpmQuieted"/>).
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<string>> PnpmCheckQuieting { get; } = [[PnpmCheckVariables[0]], PnpmCheckVariables];

    /// <summary>
    /// <paramref name="tree"/> as pnpm would be started with each of <paramref name="names"/> set to a value under which its
    /// check installs nothing (<see cref="PnpmChecksQuiet"/>), each name by the system's rule for names; as it is where what
    /// its environment holds is not told, which a variable set for the line does not change.
    /// </summary>
    /// <param name="tree">Where the command reads its words, its files and environment.</param>
    /// <param name="names">The variables (<see cref="PnpmCheckQuieting"/>); none set where it is empty.</param>
    internal static RunnerTree PnpmQuieted(RunnerTree tree, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(names);

        return tree is { Variable: { } variable, Platform: { } platform }
            ? tree with { Variable = name => names.Any(quieted => string.Equals(quieted, name, EnvironmentVariables.NamesOnNamed(platform))) ? PnpmChecksQuiet[0] : variable(name) }
            : tree;
    }

    /// <summary>
    /// The setting of pnpm's check of the project's dependencies under which it installs nothing, as a remedy says it:
    /// <paramref name="names"/> (<see cref="PnpmCheckQuieting"/>) set to any of <see cref="PnpmChecksQuiet"/>.
    /// </summary>
    /// <param name="names">The variables.</param>
    internal static string PnpmCheckQuiet(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return $"{ReportText.Listed(names, "and")}{(names.Count > 1 ? " each" : string.Empty)} set to {ReportText.Listed(PnpmChecksQuiet, "or")}, "
            + "under which pnpm 11.29.0's check installs nothing";
    }

    /// <summary>
    /// Whether pnpm's check of the project's dependencies may install them before what its run's handler runs - its
    /// install, as a command of its own (<see cref="PnpmInstallBefore"/>), run where the command runs, in the workspace it
    /// finds there as each install is: pnpm 11.29.0's run handler (exec/commands/src/run.ts prepareRun) checks them before it
    /// selects any script - its restart's three runs (restart.ts) and its fallback's (parseCliArgs.ts fallbackCommand run)
    /// alike - and installs where they are out of sync, running the install's lifecycle scripts (runDepsStatusCheck.ts), by
    /// its setting's default, install (config/reader's getConfig/defaultOptions.ts verify-deps-before-run). Whether they are
    /// cannot be told here, so the safe side. Not where the run would take a command of pnpm's own by a script the project
    /// does not give (<paramref name="overriding"/>); nor where the setting, read from every place pnpm's getConfig reads it from
    /// and in its order, holds a value under which it installs nothing (<see cref="PnpmChecksInstalling"/>): its variables,
    /// which outrank every file (envVars.ts applyEnvVarSettings runs after the files), each that holds a value pnpm takes
    /// (<see cref="PnpmCheckVariableValues"/>), every one of them - but one Windows holds in another letter case, which pnpm's
    /// walk of its names as they are spelt passes over (env.ts parseEnvVars, getEnvKeySuffix) and its applying of a settings
    /// file reads over what that file sets (getConfig/workspaceManifestSettings.ts:
    /// <c>process.env.pnpm_config_verify_deps_before_run</c>, which Windows answers in any case), so it stands over a file
    /// pnpm applies (<see cref="PnpmSettings.Applied"/>) and sets nothing where there is none; else the
    /// <c>pnpm-workspace.yaml</c> of the workspace pnpm finds on this machine, in the tree or above it (<see cref="RunnerTree.Workspace"/>), which outranks the global
    /// <c>config.yaml</c> (getConfig applies applyGlobalYamlConfig before applyLocalSettings) - none where its words run it
    /// outside any workspace, for it reads that file only of a workspace it found (localSettings.ts: <c>if
    /// (pnpmConfig.workspaceDir != null)</c>; parse-cli-args' getWorkspaceDir finds none given <c>--ignore-workspace</c>), and
    /// none, as no file was applied, of what would have it install nothing where the project is none of that workspace, or is
    /// not told to be (<see cref="PnpmBelongs"/>), for pnpm finds no workspace there then - a value that has it install, and a
    /// setting by which it may load a pnpmfile, read of it all the same, the safe side, for an older pnpm has no such test;
    /// else that global file (<see cref="PnpmGlobalConfig"/>); else the default. Each file's key read as pnpm's reader reads
    /// it (<see cref="PnpmSetting"/>). A pnpmfile's hooks, which pnpm applies after all of these, may set it whatever they
    /// set, so where pnpm may load one the check is read as one that may install, saying why: a variable of a setting that
    /// names one or moves where pnpm looks for one (<see cref="PnpmHookKeys"/>), set to anything; such a setting either file
    /// gives a value, or a file that cannot be read, does not parse or holds what cannot be told
    /// (<see cref="PnpmSettings.Hooks"/>); a default pnpmfile
    /// (<see cref="PnpmDefaultPnpmfiles"/>) in the directory of the workspace it finds or of the project it reads from where
    /// the command starts (<see cref="RunnerTree.Project"/>); and a place that cannot be told - the way to the workspace or
    /// to the project, the home its global file lies below - which may hold any of these: each place read, or said, whichever
    /// sets the check, so a value set by a variable or a file passes over no hook. No other place sets it: pnpm takes no
    /// setting but auth, registry and network ones from a <c>.npmrc</c> (config/reader's loadNpmrcFiles.ts
    /// pickNpmrcReadableKeys by localConfig.ts isNpmrcReadableKey); an option the command gives it leaves the command
    /// unread, heavy by pnpm's name and said, as any option among its words does (<see cref="ScriptsRun"/>). Its
    /// ignorePnpmfile is not read: a pnpmfile is read as loaded wherever one may be. The version the tree pins
    /// (<c>packageManager</c>, <c>devEngines</c>) is not read: pnpm 10 defaulted the setting to false
    /// (pnpm.io/10.x/settings), but a pin does not tell which pnpm runs - pnpm 11 runs on as itself where its pm-on-fail is
    /// ignore (engine/pm/commands/src/pinDecision.ts), a setting a variable or the global config.yaml may give - so its
    /// default is read as pnpm 11's.
    /// </summary>
    /// <param name="tree">Where the command reads its words, its files and environment.</param>
    /// <param name="overriding">
    /// The name of the script in whose stead pnpm runs a command of its own, with no check, where the project it reads from
    /// there gives none (<see cref="PnpmInstallFirst.Overriding"/>); none where its run's handler takes the command's word
    /// whatever the project gives.
    /// </param>
    /// <exception cref="FileSystem.UntoldPathException">
    /// Where the way to the workspace pnpm finds cannot be told past a place (<see cref="RunnerTree.Workspace"/>): raised as
    /// it came, for its reader to refuse naming the place.
    /// </exception>
    internal static PnpmCheck PnpmChecked(RunnerTree tree, string? overriding = null)
    {
        ArgumentNullException.ThrowIfNull(tree);

        if (overriding is not null && !PnpmOverridden(ProjectOf(tree, "pnpm"), overriding))
        {
            return PnpmCheck.Off;
        }

        if (tree is not { Variable: { } variable, Spelling: { } spelling, Workspace: { } workspaceOf, Project: { } projectOf, Platform: { } platform }
            || ProgramTable.RowOf("pnpm")?.Moves?.Workspace is not { } recursion)
        {
            return PnpmCheck.InstallingFor(tree.Unheard is { } wrapper
                ? $"'{wrapper}' hands it an environment no reading tells, whose {PnpmCheckVariables[0]} may set it"
                : "where it runs and what its environment holds are not told");
        }

        PnpmCheck? set = null;
        PnpmCheck? overFiles = null;

        foreach (var name in PnpmCheckVariables)
        {
            if (variable(name) is not { } value || !PnpmCheckVariableValues.Contains(value, StringComparer.Ordinal))
            {
                continue;
            }

            // Said as the environment spells it, which on Windows may be another letter case than the one asked.
            var held = spelling(name);
            var given = PnpmChecksInstalling.Contains(value, StringComparer.Ordinal) ? PnpmCheck.InstallingBy($"its {held ?? name} is '{value}'") : PnpmCheck.Off;

            // One held in another letter case, which Windows alone finds by this name: set by a settings file's applying alone.
            if (held is null || !PnpmCheckVariables.Contains(held, StringComparer.Ordinal))
            {
                overFiles = given;
                continue;
            }

            if (given.Installs)
            {
                return given;
            }

            set = given;
        }

        // A pnpmfile's hooks apply after every place that sets the check: a variable that names one, or where pnpm looks for one.
        if (PnpmHookKeys.Where(key => key != PnpmConfigDependencies).SelectMany(PnpmVariables).FirstOrDefault(name => variable(name) is not null) is { } hooking)
        {
            return PnpmCheck.InstallingFor($"its {spelling(hooking) ?? hooking} is set, by which pnpm may load a pnpmfile, {PnpmHooksSaid}");
        }

        var workspace = workspaceOf(recursion);
        string? passed = null;

        foreach (var place in new[]
            {
                workspace.Path is { } directory ? workspace with { Path = Path.Combine(directory, recursion.File) } : workspace,
                PnpmGlobalConfig(platform, tree.AccountHome, variable),
            })
        {
            // A place that cannot be told may have pnpm load a pnpmfile, whose hooks win whatever sets the check.
            if (place.Untold is { } lost)
            {
                return PnpmCheck.InstallingFor(lost);
            }

            if (place.Path is not { } file)
            {
                continue;
            }

            var read = PnpmSettingsAt(tree, file);

            if (read.Hooks is { } why)
            {
                return PnpmCheck.InstallingFor(why);
            }

            var given = set is null ? (read.Applied ? overFiles : null) ?? read.Set : null;

            // What a workspace's file would set off is taken for a project of that workspace alone.
            if (given is { Installs: false } && place.From is { } from && !(tree.Scripts is { } told ? told.Belongs(file, from, Belongs) : Belongs()))
            {
                passed = file;
                continue;
            }

            set ??= given;

            if (set is { Installs: true })
            {
                return set;
            }

            bool Belongs() => PnpmBelongs(tree.Files, Path.GetDirectoryName(file)!, from, read.Packages);
        }

        if (set is null)
        {
            return PnpmCheck.InstallingBy(passed is null
                ? "it does so by default, and nothing sets it otherwise"
                : $"it does so by default, and '{passed}', by which it would not, is read for the projects its packages name alone, which '{workspace.From}' is not told to be");
        }

        // A pnpmfile pnpm loads by default, beside its lockfile: in the workspace's directory, or in the project's where it
        // finds no workspace or keeps a lockfile in each project.
        var project = projectOf(ProjectWalk.Pnpm);

        if (project.Untold is { } unread)
        {
            return PnpmCheck.InstallingFor(unread);
        }

        foreach (var directory in new[] { workspace.Path, project.Path }.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            foreach (var name in PnpmDefaultPnpmfiles)
            {
                var path = Path.Combine(directory, name);

                if (tree.Files.IsFileOrUnlooked(path))
                {
                    return PnpmCheck.InstallingFor($"'{path}' is a pnpmfile pnpm loads by default, {PnpmHooksSaid}");
                }
            }
        }

        return set;
    }

    /// <summary>
    /// The directories a workspace's walk for its packages never goes into, at any depth (pnpm 11.29.0's
    /// workspace/package-patterns, WORKSPACE_IGNORED_DIRS): no project in one is the workspace's (<see cref="PnpmBelongs"/>).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmUnwalked = ["node_modules", "bower_components"];

    /// <summary>
    /// Whether the directory <paramref name="from"/> is told to be of the workspace in <paramref name="workspace"/>, found at
    /// or above it, by pnpm 11.29.0's own test (workspace/root-finder's belongsToWorkspace, workspace/package-patterns'
    /// isWorkspaceProjectDir), by which it finds no workspace for a project of its own below another's: the workspace's own
    /// directory; one with no manifest of its own - a <c>package.json</c> or any of <see cref="PnpmManifests"/>, a file or a
    /// directory of that name - some place inside the workspace; or one that some pattern of its <paramref name="packages"/>
    /// names and none that begins with a <c>!</c> leaves out, outside <see cref="PnpmUnwalked"/>. Each pattern read as pnpm
    /// gives it to micromatch (<see cref="PnpmPackages"/>), so far as it means there what it means here: a directory below a
    /// name that begins with a dot, which a wildcard of micromatch passes over where it names and not where it leaves out, is
    /// named by a pattern with no wildcard alone; a pattern in more of micromatch's grammar than this reads names nothing, and
    /// may leave out anything. So a project read as the workspace's is one pnpm reads so, and one that is may be read as
    /// none, the safe side. A workspace a variable named is not asked: pnpm takes it whatever it holds
    /// (<see cref="ReadPlace.From"/>). Each pattern looked at once.
    /// </summary>
    /// <param name="files">The file system they are on.</param>
    /// <param name="workspace">The directory of the workspace's file, whole, every link followed.</param>
    /// <param name="from">The directory pnpm starts in, so too: the workspace's own, or below it.</param>
    /// <param name="packages">The patterns the workspace's file names its packages by (<see cref="PnpmSettings.Packages"/>).</param>
    private static bool PnpmBelongs(IFileSystem files, string workspace, string from, IReadOnlyList<string> packages)
    {
        if (from == workspace
            || !PnpmManifests.Prepend("package.json").Select(name => Path.Combine(from, name)).Any(path => files.FileExists(path) || files.DirectoryExists(path)))
        {
            return true;
        }

        var names = PathContainment.Forward(Path.GetRelativePath(workspace, from)).Split('/');
        var manifest = string.Join('/', [.. names, "package.json"]);

        if (names.Any(PnpmUnwalked.Contains) || !GlobPattern.Reads(manifest))
        {
            return false;
        }

        var dotted = names.Any(name => name.StartsWith('.'));
        var named = false;

        foreach (var pattern in packages)
        {
            Work.Step();

            var leavesOut = pattern.StartsWith('!');
            var body = leavesOut ? pattern[1..] : pattern;

            // One led by a separator is matched against paths that never are: it names nothing, and leaves nothing out.
            if (body.StartsWith('/'))
            {
                continue;
            }

            var read = PnpmPackages(body);

            if (leavesOut && (read is null || read.Matches(manifest)))
            {
                return false;
            }

            named |= !leavesOut && read is not null && !(dotted && GlobPattern.IsPattern(body)) && read.Matches(manifest);
        }

        return named;
    }

    /// <summary>
    /// The files of the packages <paramref name="pattern"/> names, a pattern of a workspace's packages with no <c>!</c>
    /// before it, read as pnpm 11.29.0 gives it to micromatch (workspace/package-patterns' normalizePatterns over
    /// <c>path.posix.normalize</c>): its <c>.</c> names and doubled separators passed over, each <c>..</c> with the name
    /// before it, and the manifest's name after it - the one pattern language of a tree's own paths
    /// (<see cref="GlobPattern.OfFiles"/>), for the <c>*</c>, the <c>?</c> and the <c>**</c> a whole name is mean the same in both. Null
    /// where it holds what micromatch may read otherwise - a brace, a bracket, a parenthesis, a <c>!</c>, an escape, a
    /// quote - or names what that language does not: a place above the workspace, a <c>**</c> within a name.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    private static GlobPattern? PnpmPackages(string pattern)
    {
        if (!pattern.All(letter => char.IsLetterOrDigit(letter) || "/*?._-@+~ ".Contains(letter, StringComparison.Ordinal)))
        {
            return null;
        }

        var names = new List<string>();

        foreach (var name in pattern.Split('/'))
        {
            if (name == ".." && names is [.., not ".."])
            {
                names.RemoveAt(names.Count - 1);
            }
            else if (name is not ("" or "."))
            {
                names.Add(name);
            }
        }

        var manifest = string.Join('/', [.. names, "package.json"]);

        return GlobPattern.ProblemOfFiles(manifest) is null ? GlobPattern.OfFiles(manifest) : null;
    }

    /// <summary>
    /// The arguments of the install pnpm's check of the project's dependencies may run (<see cref="PnpmChecked"/>) before
    /// the command <paramref name="arguments"/> name at <paramref name="at"/>: pnpm's words before its command, which that
    /// install is given or reads alike - pnpm 11.29.0 runs it in the directory the command resolved, given the command's
    /// install options, its <c>--ignore-workspace</c> and its <c>--filter</c> among them (exec/commands'
    /// runDepsStatusCheck.ts: runInstall, createFilterArgs, createCliConfigArgs) - then <c>install</c>, after the word that
    /// runs it outside any workspace where the command's words do so (<see cref="WorkspaceRecursion.Ignoring"/>), wherever
    /// among them that word stood. The one writing of them, for the scripts a run runs (<see cref="PackageScripts.First"/>)
    /// and a set-up's confinement (<see cref="PnpmCheckInstall"/>) alike.
    /// </summary>
    /// <param name="arguments">pnpm's arguments.</param>
    /// <param name="at">Where its command stands among them.</param>
    /// <param name="alone">Whether its words run it outside any workspace (<see cref="DirectoryMoved.Alone"/>).</param>
    private static IReadOnlyList<string> PnpmInstallBefore(IReadOnlyList<string> arguments, int at, bool alone)
        => [.. arguments.Take(at), .. alone ? ProgramTable.RowOf("pnpm")?.Moves?.Workspace?.Ignoring.Take(1) ?? [] : [], "install"];

    /// <summary>
    /// The install pnpm's check of the project's dependencies runs before the command <paramref name="program"/> runs given
    /// <paramref name="arguments"/>, where the check may install (<see cref="PnpmChecked"/>, asked by its reader of where
    /// the command reads its words): for a command the check comes before (<see cref="PnpmWord.Checked"/>: its run's
    /// handler's words, its exec; and one its run takes where the project gives a script that name,
    /// <see cref="PnpmOverridable"/>, said as <see cref="PnpmInstallFirst.Overriding"/>) standing at the word that surely stands as its command by every reading of its words
    /// (<see cref="ProgramTable.CommandOf"/>), that install's arguments (<see cref="PnpmInstallBefore"/>) with the
    /// command's word. Where no word surely stands so but one that may stand so by either reading (pnpm 11's, pnpm 12's:
    /// <see cref="ProgramTable.Commanded"/>) is such a command, that word and no arguments - which words the install is
    /// given cannot be told. Null where the program is no pnpm, or no command the check comes before may stand. pnpm's
    /// command read as it is for the scripts it runs (<see cref="PnpmCommandOf"/>). Linear in the words.
    /// </summary>
    /// <param name="program">The program the command starts.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="alone">Whether its words run it outside any workspace (<see cref="DirectoryMoved.Alone"/>).</param>
    internal static PnpmInstallFirst? PnpmCheckInstall(string program, IReadOnlyList<string> arguments, bool alone)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);

        if (Manager(program) != "pnpm" || ProgramTable.RowOf(ProgramTable.SpecName(program)) is not { } row)
        {
            return null;
        }

        IReadOnlyList<string> words = [program, .. arguments];

        if (ProgramTable.CommandOf(row, words) is { } stands)
        {
            return First(stands, PnpmInstallBefore(arguments, stands - 1, alone));
        }

        IEnumerable<ProgramRow> readings = row.AlsoReadBy is { } other ? [row, other.Of(row)] : [row];
        var may = readings.SelectMany(reading => ProgramTable.Commanded(reading, words).Commanding).Select(at => First(at, null)).OfType<PnpmInstallFirst>().ToList();

        // One the check comes before whatever the project gives, before one it comes before where the project overrides it.
        return may.Find(each => each.Overriding is null) ?? may.FirstOrDefault();

        PnpmInstallFirst? First(int at, IReadOnlyList<string>? install)
            => PnpmCommandOf(words[at]).Checked ? new PnpmInstallFirst(install, words[at])
                : PnpmOverridable(arguments, at - 1) is { } word ? new PnpmInstallFirst(install, word) { Overriding = word }
                : null;
    }

    /// <summary>
    /// Why a pnpm command among whose <paramref name="arguments"/> - before an end of its options (<c>--</c>) - stands an
    /// option that may set its check of the project's dependencies before a script (<see cref="PnpmChecked"/>) is unread,
    /// to end a sentence after "for": each word read as pnpm's row reads its options, as nopt does - any count of dashes,
    /// any count of <c>no-</c> in any case, which negates it (<see cref="ProgramTable.NoptLongName"/>) - and pnpm 11.29.0
    /// takes an option's name with <c>config.</c> before it as the setting's (cli/parse-cli-args' normalizeOptions; the
    /// row's <see cref="DirectoryMoves.SpeltAsSettings"/>), each name camelCased (config/reader's loadConfigSources), so
    /// every spelling that folds to <see cref="PnpmCheckKey"/> sets it, and a long option's first letters as it, where
    /// they name no other (nopt's abbreviations); its value is not read here. Null where none stands so.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    private static string? PnpmCheckOption(IReadOnlyList<string> arguments)
    {
        if (ProgramTable.RowOf("pnpm") is not { } row)
        {
            return null;
        }

        var settings = row.Moves?.SpeltAsSettings?.TrimStart('-');
        var key = PnpmFolded(PnpmCheckKey);

        foreach (var word in arguments)
        {
            Work.Step();

            if (word == RunnerOptions.Ends)
            {
                return null;
            }

            var name = ProgramTable.NoptLongName(row, word);

            // A setting's name after its prefix, read again as nopt reads a name: its own no- negates it too.
            while (name is not null && settings is not null && name.StartsWith(settings, StringComparison.Ordinal))
            {
                name = ProgramTable.NoptLongName(row, "--" + name[settings.Length..]);
            }

            if (name is not null && PnpmFolded(name) is { Length: > 0 } folded && key.StartsWith(folded, StringComparison.Ordinal))
            {
                return $"its option '{word}' may set its check of the project's dependencies before a script, which installs them "
                    + "first by its default, and is not read here";
            }
        }

        return null;
    }

    /// <summary>
    /// Where pnpm 11.29.0 reads its global <c>config.yaml</c> from on <paramref name="platform"/>, in the environment
    /// <paramref name="variable"/> reads (config/reader's dirs.ts getConfigDir, getGlobalConfigPath): below the directory
    /// XDG_CONFIG_HOME names, on every system; else below the home's <c>Library/Preferences/pnpm</c> on macOS,
    /// <c>.config/pnpm</c> on Linux; on Windows below LOCALAPPDATA's <c>pnpm/config</c>, else the home's
    /// <c>.config/pnpm</c> - a variable that is empty naming none (dirs.ts pathFromEnv), the home Node's
    /// <c>os.homedir()</c> names (nodejs.org/api/os.html: HOME on POSIX, USERPROFILE on Windows, where it is set; else the
    /// home the system keeps for the account). Untold, saying why, where no reading here names it: no variable names the
    /// home and the account's is not told, a value that is no whole path, or one Windows would expand a variable in
    /// (dirs.ts expandWindowsDirEnv).
    /// </summary>
    /// <param name="platform">The operating system the command starts on, as a configuration names it.</param>
    /// <param name="accountHome">The home the system keeps for the account it starts as, asked where no variable names one; none where that is not told.</param>
    /// <param name="variable">What a variable of its environment holds.</param>
    private static ReadPlace PnpmGlobalConfig(string platform, Func<string?>? accountHome, Func<string, string?> variable)
    {
        var windows = PlatformNames.Same(platform, PlatformNames.Windows);
        var homed = windows ? "USERPROFILE" : "HOME";

        ReadPlace Below(string name, string? place, params string[] names)
            => place is null ? new(null, $"no {name} names the home pnpm reads its global config.yaml below, and the one its account's is cannot be told")
                : !PlatformPaths.IsAbsolute(place, windows) ? new(null, $"its {name}, which pnpm reads its global config.yaml below, names no whole path")
                : windows && place.Contains('%', StringComparison.Ordinal) ? new(null, $"its {name}, which pnpm reads its global config.yaml below, holds a variable Windows would fill")
                : new(PlatformPaths.Joined(windows, place, [.. names, "config.yaml"]), null);

        ReadPlace Home(params string[] names) => Below(homed, variable(homed) ?? accountHome?.Invoke(), names);

        string? Named(string name) => variable(name) is { Length: > 0 } value ? value : null;

        return Named("XDG_CONFIG_HOME") is { } configs ? Below("XDG_CONFIG_HOME", configs, "pnpm")
            : PlatformNames.Same(platform, PlatformNames.MacOs) ? Home("Library", "Preferences", "pnpm")
            : windows && Named("LOCALAPPDATA") is { } local ? Below("LOCALAPPDATA", local, "pnpm", "config")
            : Home(".config", "pnpm");
    }

    /// <summary>
    /// What pnpm's YAML settings file at <paramref name="file"/> - a <c>pnpm-workspace.yaml</c>, or the global
    /// <c>config.yaml</c> - tells of its check (<see cref="PnpmChecked"/>), read as pnpm 11.29.0 reads it
    /// (workspace/workspace-manifest-reader through read-yaml-file 3, which loads by js-yaml's default schema). What it sets
    /// (<see cref="PnpmSettings.Set"/>): a check that installs nothing where its value is one under which it installs nothing
    /// (<see cref="PnpmCheck.Off"/>); one that may install where it sets a value that installs
    /// (<see cref="PnpmChecksInstalling"/>), and, saying why, where its value holds a <c>${...}</c> pnpm fills from a variable
    /// (getOptionsFromRootManifest.ts replaceEnvInSettings); none where it names nothing of it. Its key is
    /// <see cref="PnpmCheckKey"/> alone, written at the top or brought in by a merge (<see cref="PnpmKeyed"/>). Why pnpm may
    /// load a pnpmfile's hooks by it, said (<see cref="PnpmSettings.Hooks"/>): a key of <see cref="PnpmHookKeys"/> it gives a
    /// value; a document pnpm's reading of which cannot be told anywhere in it (<see cref="PnpmUnread"/>: a tag or a merge
    /// that fails it, a key it reads otherwise than written), a file that is there but cannot be read or does not parse,
    /// each of which may hold anything - never a fall-back to another place. Nothing where it is not there, or holds nothing
    /// (<see cref="Yaml.YamlStop.Empty"/>: no document, or a null), which pnpm applies as no file at all
    /// (workspace-manifest-reader's validateWorkspaceManifest: "Empty or null manifest is ok"; config/reader's
    /// localSettings.ts and globalConfigYaml.ts apply none). With the patterns it names its workspace's packages by
    /// (<see cref="PnpmSettings.Packages"/>), read as its settings are, and what it sets of pnpm's <c>--global</c>
    /// (<see cref="PnpmSettings.Global"/>) as it is written, read too where which keys its document gives cannot be told,
    /// said with why (<see cref="PnpmSettings.Untold"/>) - but where pnpm's reading fails on it, with which pnpm ends.
    /// </summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="file">The file, whole.</param>
    private static PnpmSettings PnpmSetting(IFileSystem files, string file)
    {
        YamlDotNet.RepresentationModel.YamlMappingNode root;

        try
        {
            if (!files.IsFileOrUnlooked(file))
            {
                return PnpmSettings.None;
            }

            using var reader = new StreamReader(files.OpenRead(file));

            if (Yaml.YamlReading.Load(reader, "pnpm reads one", rules: null, out var stop) is not { } read)
            {
                return stop is null or { Empty: true }
                    ? PnpmSettings.None
                    : new PnpmSettings(null, $"'{file}' does not parse{(stop.Place is { } place ? $" at its {place}" : string.Empty)}: {stop.Why.TrimEnd('.')}");
            }

            root = read;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new PnpmSettings(null, $"'{file}' is there but cannot be read: {ex.Message.TrimEnd('.')}");
        }

        var unread = PnpmUnread(root);

        if (unread is { Ends: true } ends)
        {
            return new PnpmSettings(null, $"'{file}' {ends.Why}");
        }

        // Its global as it is written, before what its untold keys may give: one that sets it moves pnpm, said so.
        var global = PnpmGlobal(root);

        if (unread is { } untold)
        {
            return new PnpmSettings(null, $"'{file}' {untold.Why}") { Global = global, Untold = untold.Why };
        }

        foreach (var key in PnpmHookKeys)
        {
            if (PnpmKeyed(root, key) is { } hooking && !Yaml.YamlReading.IsNull(hooking))
            {
                return new PnpmSettings(null, $"'{file}' gives its {key} a value, by which pnpm may load a pnpmfile, {PnpmHooksSaid}") { Global = global };
            }
        }

        var packages = PnpmKeyed(root, "packages") is YamlDotNet.RepresentationModel.YamlSequenceNode named
            ? named.Children.OfType<YamlDotNet.RepresentationModel.YamlScalarNode>().Select(each => each.Value).OfType<string>().ToList()
            : [];

        return PnpmSet(root, file) with { Packages = packages, Global = global };
    }

    /// <summary>What pnpm's YAML settings file at <paramref name="file"/> tells (<see cref="PnpmSetting"/>), read once for what <paramref name="tree"/> is read for (<see cref="ProjectScripts.Settled"/>).</summary>
    /// <param name="tree">Where pnpm reads its words, and its files.</param>
    /// <param name="file">The file, whole.</param>
    internal static PnpmSettings PnpmSettingsAt(RunnerTree tree, string file)
        => tree.Scripts is { } settled ? settled.Settled(file, () => PnpmSetting(tree.Files, file)) : PnpmSetting(tree.Files, file);

    /// <summary>
    /// What a settings file's <c>global</c> is, where it sets pnpm's <c>--global</c>, or may: any value but a null or a false
    /// as js-yaml's default schema reads them (its lib/type/null.js, bool.js), for pnpm asks no more than whether it is set
    /// (<c>opts.global</c>). None where it sets none.
    /// </summary>
    /// <param name="root">The document's root, one pnpm reads.</param>
    private static string? PnpmGlobal(YamlDotNet.RepresentationModel.YamlMappingNode root)
        => PnpmKeyed(root, "global") is not { } value || Yaml.YamlReading.IsNull(value) ? null
            : value is not YamlDotNet.RepresentationModel.YamlScalarNode scalar ? "..."
            : scalar is { Style: YamlDotNet.Core.ScalarStyle.Plain, Value: "false" or "False" or "FALSE" } ? null
            : scalar.Value;

    /// <summary>What the document of pnpm's settings file at <paramref name="file"/> sets of its check (<see cref="PnpmSetting"/>).</summary>
    /// <param name="root">The document's root, one pnpm reads.</param>
    /// <param name="file">The file, whole.</param>
    private static PnpmSettings PnpmSet(YamlDotNet.RepresentationModel.YamlMappingNode root, string file)
    {
        if (PnpmKeyed(root, PnpmCheckKey) is not { } value)
        {
            return PnpmSettings.Unset;
        }

        if (value is not YamlDotNet.RepresentationModel.YamlScalarNode scalar)
        {
            return new PnpmSettings(PnpmCheck.Off, null);
        }

        if (scalar.Value is { } given && given.Contains("${", StringComparison.Ordinal))
        {
            return new PnpmSettings(PnpmCheck.InstallingFor($"'{file}' gives its {PnpmCheckKey} '{given}', which pnpm fills from a variable"), null);
        }

        return new PnpmSettings(
            scalar.Value is not { } named || PnpmChecksInstalling.Contains(named, StringComparer.Ordinal)
                ? PnpmCheck.InstallingBy($"'{file}' gives its {PnpmCheckKey} '{scalar.Value}'")
                : PnpmCheck.Off,
            null);
    }

    /// <summary>
    /// The settings by which pnpm 11.29.0 loads a pnpmfile, whose <c>updateConfig</c> hooks it applies after every place that
    /// sets its check (pnpm/src/getConfig.ts installConfigDepsAndLoadHooks, loadPnpmfileHooks, applyUpdateConfigHooks;
    /// hooks/pnpmfile/src/requireHooks.ts), so a hook may set the check whatever they set: the pnpmfiles its
    /// <c>pnpmfile</c> names, the one its <c>globalPnpmfile</c> names, those of the plugins its
    /// <see cref="PnpmConfigDependencies"/> lists (calcPnpmfilePathsOfPluginDeps), and its <c>lockfileDir</c>, which moves
    /// where it looks for its default pnpmfile (<see cref="PnpmDefaultPnpmfiles"/>) and those plugins - each by its camelCase
    /// key in a settings file (<see cref="PnpmCheckKey"/>), each but the plugins' list by its variables too
    /// (<see cref="PnpmVariables"/>; config/reader's types.ts types none of that list).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmHookKeys = ["pnpmfile", "globalPnpmfile", "lockfileDir", PnpmConfigDependencies];

    /// <summary>The key of pnpm's config dependencies, whose plugins' pnpmfiles it loads (<see cref="PnpmHookKeys"/>).</summary>
    private const string PnpmConfigDependencies = "configDependencies";

    /// <summary>
    /// The pnpmfiles pnpm 11.29.0 loads by default where none is named, in this order (hooks/pnpmfile's requireHooks.ts
    /// buildPnpmfileEntries), from its lockfileDir, else its dir (pnpm/src/getConfig.ts loadPnpmfileHooks:
    /// <c>config.lockfileDir ?? config.dir</c>): the directory of the workspace it finds (<see cref="RunnerTree.Workspace"/>),
    /// where its sharedWorkspaceLockfile - on by its default - keeps one lockfile for the workspace (config/reader's
    /// getConfig/derivedSettings.ts), and the project's it reads from where the command starts
    /// (<see cref="RunnerTree.Project"/>: its dir) where it finds none or that setting is off, which no reading here asks,
    /// so each is read for both. Where its lockfileDir is set itself is read by its key (<see cref="PnpmHookKeys"/>).
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmDefaultPnpmfiles = [".pnpmfile.mjs", ".pnpmfile.cjs"];

    /// <summary>What a reading of pnpm's check that a pnpmfile's hooks make one that may install says after what makes it so.</summary>
    private const string PnpmHooksSaid = "whose hooks it applies after every place that sets its check";

    /// <summary>
    /// The variables pnpm 11.29.0 reads its setting <paramref name="key"/> from (config/reader's env.ts parseEnvVars,
    /// getEnvKeySuffix): its prefix and the setting's name in snake case, both in one case, the upper-case one first.
    /// </summary>
    /// <param name="key">The setting's camelCase key.</param>
    private static IReadOnlyList<string> PnpmVariables(string key)
    {
        var snake = new System.Text.StringBuilder();

        foreach (var letter in key)
        {
            snake.Append(char.IsUpper(letter) ? "_" : string.Empty).Append(char.ToLowerInvariant(letter));
        }

        return [$"PNPM_CONFIG_{snake.ToString().ToUpperInvariant()}", $"pnpm_config_{snake}"];
    }

    /// <summary>
    /// The tags js-yaml's default schema reads, which pnpm's reader loads by (js-yaml 4's lib/schema/default.js over core.js,
    /// json.js and failsafe.js): the non-specific one, the failsafe, JSON and core schemas' and the default's own - a node
    /// with any other fails the reading.
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmReadTags =
    [
        "!", "tag:yaml.org,2002:str", "tag:yaml.org,2002:seq", "tag:yaml.org,2002:map", "tag:yaml.org,2002:null", "tag:yaml.org,2002:bool",
        "tag:yaml.org,2002:int", "tag:yaml.org,2002:float", "tag:yaml.org,2002:timestamp", "tag:yaml.org,2002:merge", "tag:yaml.org,2002:binary",
        "tag:yaml.org,2002:omap", "tag:yaml.org,2002:pairs", "tag:yaml.org,2002:set",
    ];

    /// <summary>
    /// Why what pnpm's reading of a settings file's document gives cannot be told from its text, anywhere in it - not only
    /// along the way to the setting, for a part that fails the reading fails the whole file, and a key read otherwise than
    /// written may be the setting's: a tag js-yaml's default schema does not read (<see cref="PnpmReadTags"/>); a merge of
    /// what is no mapping (js-yaml's lib/loader.js mergeMappings throws); a key that is no text, which js-yaml turns into a
    /// name of its own; a key holding a <c>${...}</c>, which pnpm fills from a variable (getOptionsFromRootManifest.ts
    /// replaceEnvInSettings fills a setting's keys as its values); a merge's key quoted or tagged, which a reading may take
    /// for a merge or for a key of its own. The first two end pnpm's reading, and pnpm with it, wherever they stand, so one
    /// of them is said over any of the others (<see cref="PnpmUnreadDocument.Ends"/>), with which pnpm reads on, which keys
    /// it gives untold. Each node read once - an alias's node is the node its anchor names - so the reading is linear in the
    /// document. Null where none stands so.
    /// </summary>
    /// <param name="root">The document's root.</param>
    private static PnpmUnreadDocument? PnpmUnread(YamlDotNet.RepresentationModel.YamlNode root)
    {
        var read = new HashSet<YamlDotNet.RepresentationModel.YamlNode>(ReferenceEqualityComparer.Instance);
        var left = new Stack<YamlDotNet.RepresentationModel.YamlNode>([root]);
        string? untold = null;

        while (left.TryPop(out var node))
        {
            if (!read.Add(node))
            {
                continue;
            }

            Work.Step();

            if (!node.Tag.IsEmpty && !PnpmReadTags.Contains(node.Tag.Value, StringComparer.Ordinal))
            {
                return new($"holds a tag pnpm's reading fails on, '{node.Tag.Value}'", Ends: true);
            }

            if (node is YamlDotNet.RepresentationModel.YamlSequenceNode sequence)
            {
                foreach (var each in sequence.Children)
                {
                    left.Push(each);
                }
            }

            if (node is not YamlDotNet.RepresentationModel.YamlMappingNode mapping)
            {
                continue;
            }

            foreach (var (key, value) in mapping.Children)
            {
                if (key is not YamlDotNet.RepresentationModel.YamlScalarNode { Value: { } name } scalar)
                {
                    untold ??= "writes a key that is no text, which pnpm's reading turns into a name of its own";
                }
                else if (name.Contains("${", StringComparison.Ordinal))
                {
                    untold ??= $"writes a key pnpm fills from a variable, '{name}'";
                }
                else if (name == PnpmMergeKey && !PnpmMerges(scalar))
                {
                    untold ??= $"writes a merge's key '{PnpmMergeKey}' quoted or tagged, which a reading may take for a merge or for a key of its own";
                }
                else if (PnpmMerges(scalar) && !(value is YamlDotNet.RepresentationModel.YamlMappingNode || (value is YamlDotNet.RepresentationModel.YamlSequenceNode merged && merged.Children.All(source => source is YamlDotNet.RepresentationModel.YamlMappingNode))))
                {
                    return new("merges what is no mapping, which fails pnpm's reading of it", Ends: true);
                }

                left.Push(key);
                left.Push(value);
            }
        }

        return untold is null ? null : new(untold, Ends: false);
    }

    /// <summary>Why pnpm's reading of a settings file's document cannot be told from its text (<see cref="PnpmUnread"/>).</summary>
    /// <param name="Why">Why, said.</param>
    /// <param name="Ends">
    /// Whether its reading fails on it, so pnpm ends, the file applying nothing; false where it reads on, which keys the
    /// document gives untold.
    /// </param>
    private readonly record struct PnpmUnreadDocument(string Why, bool Ends);

    /// <summary>A merge's key (<see cref="PnpmMerges"/>).</summary>
    private const string PnpmMergeKey = "<<";

    /// <summary>
    /// Whether <paramref name="key"/> is a merge's, as js-yaml reads one: <c>&lt;&lt;</c>, plain and untagged, which its
    /// default schema resolves as a merge (lib/type/merge.js) - the one test of it, for what the file brings in
    /// (<see cref="PnpmKeyed"/>) and what it may not be read by (<see cref="PnpmUnread"/>) alike.
    /// </summary>
    /// <param name="key">The key.</param>
    private static bool PnpmMerges(YamlDotNet.RepresentationModel.YamlScalarNode key) => key.Value == PnpmMergeKey && key.Style == YamlDotNet.Core.ScalarStyle.Plain && key.Tag.IsEmpty;

    /// <summary>
    /// The value the document's <paramref name="root"/> gives pnpm's setting <paramref name="key"/> (<see cref="PnpmCheckKey"/>,
    /// <see cref="PnpmHookKeys"/>), as js-yaml builds the object
    /// it reads (lib/loader.js storeMappingPair, mergeMappings): its own key, wherever it stands among the pairs, before any
    /// merge's; else the first merge (<see cref="PnpmMerges"/>) that brings one, each of a merge's mappings in turn, read so
    /// themselves - each a mapping, for a document that merges what is none is unread first (<see cref="PnpmUnread"/>). The
    /// mappings left to read stand in one list, the next first, never a call inside another, so no line of merges, however
    /// long, ends the process on its stack; each is read once, for one merged into itself, or again, adds nothing it did
    /// not: linear in the document.
    /// </summary>
    /// <param name="root">The document's root.</param>
    /// <param name="key">The setting's camelCase key.</param>
    private static YamlDotNet.RepresentationModel.YamlNode? PnpmKeyed(YamlDotNet.RepresentationModel.YamlMappingNode root, string key)
    {
        var read = new HashSet<YamlDotNet.RepresentationModel.YamlNode>(ReferenceEqualityComparer.Instance);
        var left = new Stack<YamlDotNet.RepresentationModel.YamlMappingNode>([root]);

        while (left.TryPop(out var mapping))
        {
            if (!read.Add(mapping))
            {
                continue;
            }

            List<YamlDotNet.RepresentationModel.YamlMappingNode> merged = [];

            foreach (var (written, value) in mapping.Children)
            {
                Work.Step();

                if (written is not YamlDotNet.RepresentationModel.YamlScalarNode { Value: { } name } scalar)
                {
                    continue;
                }

                if (name == key)
                {
                    return value;
                }

                if (PnpmMerges(scalar))
                {
                    merged.AddRange((value is YamlDotNet.RepresentationModel.YamlSequenceNode list ? list.Children : [value]).OfType<YamlDotNet.RepresentationModel.YamlMappingNode>());
                }
            }

            // The first merge's first mapping is read next, and what that one merges before its other ones.
            for (var at = merged.Count - 1; at >= 0; at--)
            {
                left.Push(merged[at]);
            }
        }

        return null;
    }

    /// <summary>
    /// Every lifecycle script a project may define, in npm's order - pnpm's own <c>pnpm:devPreinstall</c> (its changelog)
    /// first: what pnpm's commands (<see cref="PnpmCommands"/>) but a script's run and those that run a program its words
    /// name are read as running (<see cref="ScriptsRun"/>), which of them install not told here, the safe side.
    /// </summary>
    private static readonly PackageLifecycle PnpmLifecycle = new(
        [],
        [],
        ["pnpm:devPreinstall", .. NpmLifecycles.SelectMany(lifecycle => lifecycle.Own.Concat(lifecycle.Always)).Distinct(StringComparer.Ordinal)]);

    /// <summary>
    /// The scripts of <paramref name="project"/> a lifecycle command (<see cref="NpmLifecycles"/>, <see cref="YarnLifecycles"/>, <see cref="PnpmLifecycle"/>) given
    /// <paramref name="rest"/> runs, in order: its own where the command is the project's, then those it always runs - an
    /// <c>install</c> the project lacks with no <c>preinstall</c> either run as <c>node-gyp rebuild</c> where a
    /// <c>binding.gyp</c> stands beside its <c>package.json</c>, as npm defaults it and yarn 4 does for a package - read so for
    /// every manager, the safe side; and an install of npm's or yarn's in a workspace (<see cref="WorkspaceAt"/>) its
    /// packages' scripts too, said as not read (<see cref="PackageScripts.Packages"/>). Unread where an option among the
    /// words may be a setting of the manager's own, which may name another project or run none of them; none run where it
    /// runs none.
    /// </summary>
    private static PackageScripts Lifecycle(RunnerTree tree, ProjectFile project, PackageLifecycle lifecycle, IReadOnlyList<string> rest)
    {
        var scripts = project.Scripts;

        if (rest.Dashed(0) < rest.Count)
        {
            return new PackageScripts([], Unread: true);
        }

        var own = lifecycle.Operand ? rest.Count > 0 : rest.All(word => lifecycle.Dot && word == ".");
        var run = new List<PackageScript>();

        foreach (var name in own ? [.. lifecycle.Own, .. lifecycle.Always] : lifecycle.Always)
        {
            if (scripts.TryGetValue(name, out var text))
            {
                run.Add(new(project.Directory, name, text, []));
            }
            else if (name == "install" && !scripts.ContainsKey("preinstall") && tree.Files.FileExists(Path.Combine(project.Directory, "binding.gyp")))
            {
                run.Add(new(project.Directory, name, "node-gyp rebuild", []));
            }
        }

        // The project's own install: npm's given a package to install runs that package's, yarn's whatever it is given.
        return new PackageScripts(run, Unread: false)
        {
            Packages = lifecycle.Installs && (own || lifecycle.Own.Length == 0) && WorkspaceAt(tree, project, lifecycle) is { } workspace
                ? $"its install runs the scripts of each package of the workspace '{workspace}' names, which are not read"
                : null,
        };
    }

    /// <summary>
    /// The <c>package.json</c> of the npm or yarn workspace an install of <paramref name="project"/> installs in, whole, none
    /// where none does. npm's: the root npm takes for the command, by the one reading of it (<see cref="NpmWorkspaces.RootOf"/>:
    /// the directory its words name, else the first project above its project whose workspaces hold it, else the project),
    /// where its <c>workspaces</c> name packages - or the nearest above whose packages cannot be told, the cautious side; for npm
    /// installs at its root, whichever packages its options choose, and runs that root's lifecycle scripts and its packages'
    /// (npm 11.6.2's workspaces/config/lib/index.js,
    /// loadLocalPrefix; lib/commands/install.js, whose scripts run in <c>this.npm.prefix</c>; arborist's rebuild.js, which
    /// builds each package it links). yarn's: the nearest at or above it whose <c>workspaces</c> name packages, for yarn 4
    /// builds each workspace of the project wherever it is run - whether its names hold the project not read, nor one whose
    /// file does not read: the cautious side. Each directory above looked at once.
    /// </summary>
    private static string? WorkspaceAt(RunnerTree tree, ProjectFile project, PackageLifecycle lifecycle)
    {
        // npm's: the root of the workspace npm takes, by the one reading of it - or the nearest project above whose packages
        // cannot be told, the cautious side.
        if (NpmLifecycles.Contains(lifecycle))
        {
            var root = NpmWorkspaces.RootOf(tree);

            return root.Untold is not null ? null
                : root.Unsure is { } above ? Path.Combine(above, "package.json")
                : ProjectIn(tree, root.Root).Workspaces ? Path.Combine(root.Root, "package.json")
                : null;
        }

        for (var at = project.Directory; ;)
        {
            Work.Step();

            if (ProjectIn(tree, at).Workspaces)
            {
                return Path.Combine(at, "package.json");
            }

            // Where nothing tells the walk of the machine the command runs on, the project alone.
            if (tree.Project is null || PlatformPaths.DirectoryAbove(at) is not { } above)
            {
                return null;
            }

            at = above;
        }
    }

    /// <summary>
    /// The project <paramref name="manager"/> reads from where <paramref name="tree"/>'s command starts - the directory it
    /// finds at or above it (<see cref="RunnerTree.Project"/>, by the manager's own walk: <see cref="ProjectWalk"/>), and its
    /// <c>package.json</c> there - unread where the way to it cannot be read, or where pnpm reads its manifest from another
    /// file, saying why. The one where the command starts where nothing tells that walk.
    /// </summary>
    private static ProjectFile ProjectOf(RunnerTree tree, string manager)
    {
        var place = tree.Project is { } found
            ? found(manager switch { "npm" => ProjectWalk.Npm, "pnpm" => ProjectWalk.Pnpm, _ => ProjectWalk.Yarn })
            : new ReadPlace(tree.Start, null);

        if (place.Path is not { } directory)
        {
            return new ProjectFile(tree.Start, ProjectScripts.None, place.Untold);
        }

        return manager == "pnpm"
            && !tree.Files.IsFileOrUnlooked(Path.Combine(directory, "package.json"))
            && PnpmManifests.Select(name => Path.Combine(directory, name)).FirstOrDefault(tree.Files.IsFileOrUnlooked) is { } manifest
                ? new ProjectFile(directory, ProjectScripts.None, $"'{manifest}' holds its project's scripts, which are read from a package.json alone")
                : ProjectIn(tree, directory);
    }

    /// <summary>
    /// The files pnpm reads a project's manifest from where it holds no <c>package.json</c> (pnpm 11.29.0's
    /// workspace/project-manifest-reader, tryReadProjectManifest), none of them read here.
    /// </summary>
    private static readonly IReadOnlyList<string> PnpmManifests = ["package.json5", "package.yaml"];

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
    /// Whether <paramref name="program"/> is Composer, by any name its row in the table of programs holds - its own, and its
    /// installer's archive's, <c>composer.phar</c> - and by Windows' <c>composer.bat</c> that launches it
    /// (<see cref="ProgramTable.RowOfProgram"/>): the one owner of Composer's names.
    /// </summary>
    private static bool IsComposer(string program) => ReferenceEquals(ProgramTable.RowOfProgram(program), ProgramTable.RowOf("composer"));

    /// <summary>
    /// Whether <paramref name="program"/> is PHP: php, or php with its version after it, as the one reading of a program
    /// named with its version reads it (<see cref="ProgramTable.IsVersionOf"/>).
    /// </summary>
    private static bool IsPhp(string program) => ProgramTable.IsVersionOf(ProgramTable.Name(program), "php");

    /// <summary>Whether <paramref name="path"/> names PHPUnit's own program, at a version or as its archive.</summary>
    private static bool IsPhpUnit(string path) => PhpUnitProgram.IsMatch(Path.GetFileName(PathPatterns.Slashed(path)));

    /// <summary>A command that starts a runner by its own program, or by Node.js: its own arguments and what comes before them.</summary>
    private static RunnerStart? Started(string program, IReadOnlyList<string> arguments, string name, IReadOnlyList<string> modules)
    {
        if (ProgramTable.IsNamed(program, name))
        {
            return new RunnerStart { Program = program, Before = [], Own = arguments };
        }

        if (!ProgramTable.IsNamed(program, "node"))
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

        return at < arguments.Count && $"/{PathPatterns.Slashed(arguments[at])}" is var path && modules.Any(module => path.EndsWith($"/{module}", StringComparison.Ordinal))
            ? new RunnerStart { Program = program, Before = [.. arguments.Take(at + 1)], Own = [.. arguments.Skip(at + 1)] }
            : null;
    }

    /// <summary>The first of a package manager's arguments that is not an option that only keeps it quiet.</summary>
    private static int Quiet(IReadOnlyList<string> arguments) => arguments.TakeWhile(argument => argument is "-s" or "--silent").Count();

    /// <summary>
    /// Whether <paramref name="named"/> is what npx is told to run for <paramref name="name"/>: it, or it at a version, read
    /// by the one reading of a spec's version (<see cref="ProgramTable.Unversioned"/>).
    /// </summary>
    private static bool IsOf(string named, string name) => ProgramTable.Unversioned(named) == name;

    /// <summary>
    /// The package manager <paramref name="program"/> starts - npm, pnpm or yarn - by the row of the program it names in the
    /// table of programs, its name read as a package's spec is (<see cref="ProgramTable.SpecName"/>: by any path, in any case,
    /// with Windows' end, with its version after it, <c>pnpm@9</c>): pnpm by every name its package installs it under, its
    /// <c>pn</c>, and its <c>pnpx</c> and <c>pnx</c>, which run its <c>dlx</c> (<see cref="ProgramRow.NamedCommands"/>, read
    /// where its command stands, <see cref="CommandAt"/>); npm by its own name alone, for npx, the other its package installs,
    /// runs a package, never a script. None for any other program.
    /// </summary>
    /// <param name="program">The program the command starts.</param>
    private static string? Manager(string program)
    {
        var name = ProgramTable.SpecName(program);

        return ProgramTable.RowOf(name) is not { } row ? null
            : new[] { "pnpm", "yarn" }.FirstOrDefault(each => row.Names.Contains(each, StringComparer.Ordinal))
                ?? (ProgramTable.IsVersionOf(name, "npm") ? "npm" : null);
    }

    /// <summary>
    /// The index among <paramref name="arguments"/> of the command <paramref name="program"/>, a package manager, runs, from
    /// <paramref name="at"/>, the first past its options that only keep it quiet (<see cref="Quiet"/>): for one that names its
    /// command by the first word no option takes (<see cref="ProgramRow.Verbs"/>: pnpm), the word its readings say stands
    /// so (<see cref="ProgramTable.CommandOf"/>) - past its <c>pm</c> and past <c>with</c>'s version, whose words the pnpm
    /// it starts reads as its own - none where none surely stands - its <c>m</c>, read as its <c>-r</c>, before it, or its
    /// name runs one itself (pnpx's dlx) - or where a word before it is an option, which may be a setting of its own naming
    /// another project; <paramref name="at"/> itself for any other. The one reading of where a package manager's command
    /// stands, for the scripts it runs (<see cref="ScriptsRun"/>) and the runner it starts (<see cref="OfNode(RunnerTree, TestCommand, string, IReadOnlyList{string})"/>).
    /// </summary>
    /// <param name="program">The program the command starts.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="at">The index of the first that does more than keep it quiet.</param>
    private static int? CommandAt(string program, IReadOnlyList<string> arguments, int at)
    {
        if (ProgramTable.RowOf(ProgramTable.SpecName(program)) is not { Verbs: not null } row)
        {
            return at;
        }

        return ProgramTable.CommandOf(row, arguments.After(at).Led(program)) is { } stands && arguments.Dashed(at) >= at + stands - 1
            ? at + stands - 1
            : null;
    }

    /// <summary>The program <paramref name="script"/> starts and its other words, where every one is read as it is written (<see cref="PlainWords.Of"/>); null where one is not, or there is none.</summary>
    private static (string Program, IReadOnlyList<string> Words)? WordsOf(string? script)
        => script is not null && PlainWords.Of(script) is { } words ? (words[0], [.. words.Skip(1)]) : null;

    /// <summary>
    /// The scripts of the project whose file is beside where the tests start, by name, each its text; a list of one is that
    /// one, and any other is none. None where <paramref name="tree"/> is not known. Read once for the check
    /// <paramref name="tree"/> is of, where it keeps what it read (<see cref="ProjectScripts"/>).
    /// </summary>
    private static IReadOnlyDictionary<string, string> Scripts(RunnerTree? tree, string file = "package.json") => Project(tree, file).Scripts;

    /// <summary>
    /// The project file beside where the tests start, as <see cref="Scripts"/> reads it - its scripts, and why they cannot be
    /// told where they cannot (<see cref="ProjectFile.Unread"/>). None where <paramref name="tree"/> is not known.
    /// </summary>
    private static ProjectFile Project(RunnerTree? tree, string file = "package.json") => tree is null ? ProjectFile.None : ProjectIn(tree, tree.Start, file);

    /// <summary>The project file <paramref name="file"/> in <paramref name="directory"/>, as <see cref="Project"/> reads one.</summary>
    internal static ProjectFile ProjectIn(RunnerTree tree, string directory, string file = "package.json")
    {
        var path = Path.Combine(directory, file);

        return tree.Scripts is { } read ? read.Of(tree.Files, path) : ProjectScripts.Read(tree.Files, path);
    }

    /// <summary>Where <paramref name="tests"/> start, and their files.</summary>
    private static RunnerTree TreeOf(SplitTests tests) => new(tests.Files, tests.Start, tests.ProjectScripts) { Root = tests.Tree };
}

/// <summary>
/// The scripts of each project file one check of a command reads (<see cref="RunnerStart"/>: a <c>package.json</c>, a
/// <c>composer.json</c>), by its path: each file read once however often the check asks of it - by every strategy asked
/// whether it serves the command, and again for every script the command runs that is followed
/// (<see cref="Execution.HeavyCommands.Read"/>) - so what the check reads is linear in the files it names. Kept for that
/// one check alone: the next reads each file anew.
/// </summary>
public sealed class ProjectScripts
{
    /// <summary>No scripts: what a project whose file is not known, or does not read, holds.</summary>
    internal static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>What each file the check read holds, by its path.</summary>
    private readonly Dictionary<string, ProjectFile> _read = new(StringComparer.Ordinal);

    /// <summary>
    /// The roots npm takes above the projects the check read (<see cref="NpmWorkspaces.RootOf"/>): each directory above them
    /// looked at once, each project there that names packages mapped once, however many projects npm starts in.
    /// </summary>
    internal NpmRoots NpmRoots { get; } = new();

    /// <summary>What each settings file the check read tells of a manager's install before its run, by its path (<see cref="Settled"/>).</summary>
    private readonly Dictionary<string, PnpmSettings> _settled = new(StringComparer.Ordinal);

    /// <summary>Whether each directory pnpm started in is of the workspace it found, by the workspace's file and that directory (<see cref="Belongs"/>).</summary>
    private readonly Dictionary<(string File, string From), bool> _belongs = [];

    /// <summary>The project each walk the check made found, by the walk and the directory it began at (<see cref="Found"/>).</summary>
    private readonly Dictionary<(ProjectWalk Walk, string Reads), ReadPlace> _found = [];

    /// <summary>What each directory a yarn project was looked for from tells of a yarn that is not served, by that directory (<see cref="FirstYarn"/>).</summary>
    private readonly Dictionary<string, string?> _yarns = new(StringComparer.Ordinal);

    /// <summary>What each of npm's settings files the check read says of where it runs its command, by its path (<see cref="Says"/>).</summary>
    private readonly Dictionary<string, IReadOnlyList<MovingSetting>> _says = new(StringComparer.Ordinal);

    /// <summary>What the way up from each directory the check walked from found, by the files and that directory (<see cref="WayUp"/>).</summary>
    private readonly Dictionary<(SettingsFiles Files, string Directory), SettingsFound> _ways = [];

    /// <summary>Where each directory the check asked of leads, by the directory as it was spelt (<see cref="Leads"/>).</summary>
    private readonly Dictionary<string, string> _leads = new(StringComparer.Ordinal);

    /// <summary>
    /// Where <paramref name="directory"/> leads, whole, every link on the way followed, asked of the file system once for the
    /// check - and of one below a directory asked of before, from where that one leads, so no link before it is followed
    /// again, though each name on the way is looked at: a command
    /// of a script that starts the next by a link spells its directory with every link before it, on Windows, where a
    /// process keeps them (<see cref="FileSystem.LinkPaths.StartedIn(IFileSystem, string, bool)"/>), each followed once.
    /// </summary>
    /// <param name="files">What tells where a link leads.</param>
    /// <param name="directory">The directory, from a root.</param>
    /// <exception cref="UntoldPathException">Where a link on the way leads cannot be told past a place (<see cref="IFileSystem.ResolveLinks(string)"/>).</exception>
    /// <exception cref="NoPathException">Its text is no path the system takes (<see cref="FileSystem.LinkPaths.Whole(string)"/>).</exception>
    internal string Leads(IFileSystem files, string directory)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(directory);

        var whole = Path.TrimEndingDirectorySeparator(LinkPaths.Whole(directory));
        var above = whole;
        string? known = null;

        while (above is not null && !_leads.TryGetValue(above, out known))
        {
            Work.Step();
            above = PlatformPaths.DirectoryAbove(above);
        }

        if (above is null || known is null)
        {
            return _leads[whole] = Path.TrimEndingDirectorySeparator(files.ResolveLinks(whole));
        }

        if (above.Length == whole.Length)
        {
            return known;
        }

        // What cannot be told is said by where the names before it lead, as the walk names it.
        return _leads[whole] = Path.TrimEndingDirectorySeparator(files.ResolveLinks(Path.Combine(known, Path.GetRelativePath(above, whole))));
    }

    /// <summary>
    /// What tells that the project in <paramref name="directory"/> is one of yarn 1's, as a clause; null where nothing does. The nearest at or above it, up to <paramref name="root"/>, that says which yarn it is told by: the
    /// <c>packageManager</c> of a <c>package.json</c>, a <c>.yarnrc.yml</c>, which yarn 1 does not read, or the first lines of a <c>yarn.lock</c>. Each directory looked at once for a check.
    /// </summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="directory">The project's directory, whole.</param>
    /// <param name="root">The directory the look ends at; the project's alone where it is not below it.</param>
    internal string? FirstYarn(IFileSystem files, string directory, string root)
    {
        ArgumentNullException.ThrowIfNull(files);

        var walked = new List<string>();
        string? told = null;

        for (var at = directory; at is not null; at = at == root || !PathContainment.IsInsideOrSame(root, at, PathCase.Compared) ? null : PlatformPaths.DirectoryAbove(at))
        {
            Work.Step();

            if (_yarns.TryGetValue(at, out told))
            {
                break;
            }

            walked.Add(at);

            if (Told(at, out told))
            {
                break;
            }
        }

        foreach (var at in walked)
        {
            _yarns[at] = told;
        }

        return told;

        bool Told(string at, out string? first)
        {
            var package = Path.Combine(at, "package.json");
            first = null;

            if (Of(files, package).Manager is { } manager)
            {
                first = manager.StartsWith("yarn@", StringComparison.Ordinal) && manager["yarn@".Length..].Split('.')[0] is "0" or "1" ? $"'{package}' names '{manager}' as its package manager" : null;

                return true;
            }

            if (files.IsFileOrUnlooked(Path.Combine(at, ".yarnrc.yml")))
            {
                return true;
            }

            var locked = Path.Combine(at, "yarn.lock");

            if (!files.IsFileOrUnlooked(locked))
            {
                return false;
            }

            first = files.ReadAllText(locked).Contains("# yarn lockfile v1", StringComparison.Ordinal) ? $"'{locked}' is one yarn 1 wrote" : null;

            return true;
        }
    }

    /// <summary>
    /// What the settings file at <paramref name="path"/> - npm's <c>.npmrc</c> - says of where its
    /// manager runs its command (<see cref="ManagerSettings"/>), as <paramref name="read"/> reads it, read the first time the
    /// check asks, as pnpm's are (<see cref="Settled"/>): however many directories its manager starts in below it, the file
    /// is read once.
    /// </summary>
    /// <param name="path">The file, whole.</param>
    /// <param name="read">How it is read.</param>
    internal IReadOnlyList<MovingSetting> Says(string path, Func<IReadOnlyList<MovingSetting>> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (!_says.TryGetValue(path, out var says))
        {
            says = read();
            _says[path] = says;
        }

        return says;
    }

    /// <summary>
    /// What the way up from <paramref name="directory"/> through the settings files <paramref name="files"/> found
    /// (<see cref="ManagerSettings"/>: npm's
    /// <c>.npmrc</c> of each project above that may be its root, the root's alone read where it is told), and how far it
    /// went; none where the check has not walked it yet.
    /// </summary>
    /// <param name="files">The manager's settings files.</param>
    /// <param name="directory">The directory, whole.</param>
    internal SettingsFound? WayUp(SettingsFiles files, string directory) => _ways.GetValueOrDefault((files, directory));

    /// <summary>
    /// Keeps what the way up from <paramref name="directory"/> through <paramref name="files"/> found (<see cref="WayUp"/>):
    /// each directory a way up went through kept once, so ways that meet are walked from there no more.
    /// </summary>
    /// <param name="files">The manager's settings files.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <param name="found">What it found.</param>
    internal void WentUp(SettingsFiles files, string directory, SettingsFound found) => _ways[(files, directory)] = found;

    /// <summary>
    /// The project a manager that finds one as <paramref name="walk"/> says reads from <paramref name="reads"/>, as
    /// <paramref name="find"/> finds it, sought the first time the check asks: a command of a project's scripts that runs
    /// another of them walks to it no more than once.
    /// </summary>
    /// <param name="walk">How the manager finds its project.</param>
    /// <param name="reads">The directory it reads its words in.</param>
    /// <param name="find">How it is found.</param>
    internal ReadPlace Found(ProjectWalk walk, string reads, Func<ReadPlace> find)
    {
        ArgumentNullException.ThrowIfNull(find);

        if (!_found.TryGetValue((walk, reads), out var found))
        {
            found = find();
            _found[(walk, reads)] = found;
        }

        return found;
    }

    /// <summary>
    /// What the settings file at <paramref name="path"/> sets of a manager's install before its run of a script, as
    /// <paramref name="read"/> reads it, read the first time the check asks (pnpm's <c>pnpm-workspace.yaml</c> and global
    /// <c>config.yaml</c>, <see cref="RunnerStart.ScriptsRun"/>): the check it sets, and why pnpm may load a pnpmfile's
    /// hooks by it (<see cref="PnpmSettings"/>).
    /// </summary>
    /// <param name="path">The file, whole.</param>
    /// <param name="read">How it is read.</param>
    internal PnpmSettings Settled(string path, Func<PnpmSettings> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (!_settled.TryGetValue(path, out var settled))
        {
            settled = read();
            _settled[path] = settled;
        }

        return settled;
    }

    /// <summary>
    /// Whether the project in <paramref name="from"/> is of the workspace whose file is <paramref name="file"/>, as
    /// <paramref name="read"/> reads it, read the first time the check asks: however many runs of pnpm start there, the
    /// workspace's patterns are gone through once for them.
    /// </summary>
    /// <param name="file">The workspace's file, whole.</param>
    /// <param name="from">The directory pnpm starts in, whole.</param>
    /// <param name="read">How it is read.</param>
    internal bool Belongs(string file, string from, Func<bool> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (!_belongs.TryGetValue((file, from), out var belongs))
        {
            belongs = read();
            _belongs[(file, from)] = belongs;
        }

        return belongs;
    }

    /// <summary>The project file at <paramref name="path"/>, read the first time the check asks (<see cref="Read"/>).</summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="path">The file, whole.</param>
    internal ProjectFile Of(IFileSystem files, string path)
    {
        if (!_read.TryGetValue(path, out var project))
        {
            project = Read(files, path);
            _read[path] = project;
        }

        return project;
    }

    /// <summary>
    /// The scripts the project file at <paramref name="path"/> holds, by name, each its text; a list of one is that one, and
    /// any other is none. None where it is not there; none, and unread, where it is there but does not read - a read that
    /// fails, text that does not parse - which tells nothing of the scripts a command runs: why, naming the file and what
    /// its read or its parse said (<see cref="ProjectFile.Unread"/>).
    /// </summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="path">The file, whole.</param>
    internal static ProjectFile Read(IFileSystem files, string path)
    {
        var directory = Path.GetDirectoryName(path) ?? path;
        var scripts = new Dictionary<string, string>(StringComparer.Ordinal);
        var workspaces = false;
        string? name = null;
        string? manager = null;
        IReadOnlyList<string>? patterns = [];

        try
        {
            if (files.IsFileOrUnlooked(path) && JsonDepth.ParseNode(files.ReadAllText(path), JsonDepth.LastStands) is JsonObject project)
            {
                workspaces = project.TryGetPropertyValue("workspaces", out var packages) && packages is JsonObject or JsonArray { Count: > 0 };
                name = project.TryGetPropertyValue("name", out var named) && named is JsonValue value && value.TryGetValue<string>(out var spelt) && spelt.Length > 0 ? spelt : null;
                manager = project.TryGetPropertyValue("packageManager", out var used) && used is JsonValue by && by.TryGetValue<string>(out var spec) && spec.Length > 0 ? spec : null;
                patterns = packages is null ? [] : WorkspacePatterns(packages);

                if (project.TryGetPropertyValue("scripts", out var held) && held is JsonObject given)
                {
                    foreach (var (script, body) in given)
                    {
                        scripts[script] = ResultFiles.TextOf(body is JsonArray { Count: 1 } one ? one[0] : body) ?? string.Empty;
                    }
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            // There, but not read: no runner is known to start from it, and a command of its package manager may run any
            // script - heavy by the manager's name (ScriptsRun), never read as a project that has none - saying why.
            return new ProjectFile(directory, None, $"'{path}' is there but does not read: {ex.Message.TrimEnd('.')}");
        }

        return new ProjectFile(directory, scripts, Unread: null, workspaces) { Name = name, Manager = manager, Patterns = patterns };
    }

    /// <summary>
    /// The patterns a project's <c>workspaces</c> names its packages by, as npm's @npmcli/map-workspaces reads them
    /// (getPatterns): a list, or an object's <c>packages</c> list, each a string; null where it is neither, which npm refuses
    /// (EWORKSPACESCONFIG).
    /// </summary>
    /// <param name="packages">The value of its <c>workspaces</c>.</param>
    private static IReadOnlyList<string>? WorkspacePatterns(JsonNode packages)
    {
        var list = packages is JsonObject held && held.TryGetPropertyValue("packages", out var inner) && inner is JsonArray named ? named
            : packages as JsonArray;

        if (list is null)
        {
            return null;
        }

        var patterns = new List<string>();

        foreach (var each in list)
        {
            if (each is not JsonValue value || !value.TryGetValue<string>(out var pattern))
            {
                return null;
            }

            patterns.Add(pattern);
        }

        return patterns;
    }
}

/// <summary>A project file as one check of a command reads it (<see cref="ProjectScripts"/>).</summary>
/// <param name="Directory">The directory it is in, whole, where its scripts start.</param>
/// <param name="Scripts">The scripts it holds, by name, each its text; none where it is not there or does not read.</param>
/// <param name="Unread">
/// Why the scripts the project holds, and what a command of its package manager runs, cannot be told, as the heavy answer
/// its manager is given says it (<see cref="Execution.CommandsRun.Why"/>), of three causes: the file is there but does not
/// read - a read that fails, text that does not parse - said as the file, whole, and what its read or its parse said; a
/// pnpm project's manifest is another file, said as that one; or the way to the project cannot be read, said as the
/// directory it was sought from (<see cref="Execution.CommandPlace.Project"/>). <see langword="null"/> where the file reads,
/// and where the project has none.
/// </param>
/// <param name="Workspaces">
/// Whether its <c>workspaces</c> name packages, as npm and yarn read it - a list of one name or more, or an object - which
/// an install there installs too (<see cref="PackageScripts.Packages"/>); false where it does not read.
/// </param>
internal sealed record ProjectFile(string Directory, IReadOnlyDictionary<string, string> Scripts, string? Unread, bool Workspaces = false)
{
    /// <summary>A project whose file is not known: no scripts, and no directory they start in.</summary>
    internal static ProjectFile None { get; } = new(string.Empty, ProjectScripts.None, Unread: null);

    /// <summary>Its <c>name</c>, where it gives one as text; <see langword="null"/> where it gives none, or does not read.</summary>
    public string? Name { get; init; }

    /// <summary>Its <c>packageManager</c>, the manager and its version, where it gives one as text; <see langword="null"/> where it gives none, or does not read.</summary>
    public string? Manager { get; init; }

    /// <summary>
    /// The patterns its <c>workspaces</c> names its packages by (<see cref="NpmWorkspaces"/>): none where it names none;
    /// <see langword="null"/> where it names them in a shape npm refuses.
    /// </summary>
    public IReadOnlyList<string>? Patterns { get; init; } = [];
}

/// <summary>
/// A package manager's command that runs the project's lifecycle scripts (<see cref="RunnerStart.ScriptsRun"/>): the
/// scripts it runs, in order - those it runs only for the project itself (<paramref name="Own"/>), where it is given no
/// package, and those it runs whatever it is given (<paramref name="Always"/>: npm's install-test's test, which npm runs
/// after the install; every one of yarn's).
/// </summary>
/// <param name="Names">Every name the manager gives the command - two words where it is named by two (yarn's set resolution).</param>
/// <param name="Own">The scripts it runs for the project itself: given no package - a package it is given runs that package's own, no script of the project's.</param>
/// <param name="Always">The scripts it runs whatever it is given.</param>
/// <param name="Operand">Whether it runs its own only given a word - <c>version</c>'s version to make; with none it prints the versions.</param>
/// <param name="Dot">Whether <c>.</c> names the project itself as no word would, as <c>pack</c> and <c>publish</c> read it.</param>
/// <param name="Installs">Whether it installs the project, so an npm or yarn workspace's packages' scripts run too (<see cref="PackageScripts.Packages"/>).</param>
internal sealed record PackageLifecycle(string[] Names, string[] Own, string[] Always, bool Operand = false, bool Dot = false, bool Installs = false);

/// <summary>
/// One script of a project's <c>package.json</c> as a command has its package manager run it (<see cref="PackageScripts.Run"/>):
/// the words the command hands on kept apart from the text, for what the script runs is told by both
/// (<see cref="Execution.HeavyCommands.Read"/>).
/// </summary>
/// <param name="Directory">The directory its project's file is in, whole, where the manager starts it, wherever below it the command starts.</param>
/// <param name="Name">The script's name.</param>
/// <param name="Text">Its text, as the project gives it.</param>
/// <param name="Handed">
/// The words the command hands on to it, each plain (<see cref="PlainWords.Is"/>), which its manager writes after its text
/// in what it hands its shell: the command's own last words, not copied (<see cref="WordsAfter.After"/>); none where it hands none.
/// </param>
internal sealed record PackageScript(string Directory, string Name, string Text, IReadOnlyList<string> Handed);

/// <summary>The scripts of a project's <c>package.json</c> a command has its package manager run (<see cref="RunnerStart.ScriptsRun"/>).</summary>
/// <param name="Run">Each script, in the order the manager runs them; none where it runs none.</param>
/// <param name="Unread">
/// Whether what the scripts run cannot be told: the manager may read a word of the command as a setting of its own, which
/// may name another project, or hands a script a word that is not plain, which it writes in its own shell's quoting; or
/// the project's file does not tell them (<see cref="ProjectFile.Unread"/>).
/// </param>
/// <param name="Why">
/// Why the scripts cannot be told, where the project's file does not tell them (<see cref="ProjectFile.Unread"/>, its
/// causes), or where an option of pnpm's that may set its check before a script stands among the command's words
/// (<see cref="RunnerStart.ScriptsRun"/>); <see langword="null"/> where it reads, and where <paramref name="Unread"/> stands
/// for another word of the command or one handed on, which the command itself shows.
/// </param>
internal sealed record PackageScripts(IReadOnlyList<PackageScript> Run, bool Unread, string? Why = null)
{
    /// <summary>
    /// The words the manager runs itself before <see cref="Run"/>, as a command of its own its program is given - pnpm's
    /// install, which its run's handler may run first (<see cref="RunnerStart.ScriptsRun"/>) - read as that command is
    /// (<see cref="Execution.HeavyCommands.Read"/>); <see langword="null"/> where it runs none first.
    /// </summary>
    public IReadOnlyList<string>? First { get; init; }

    /// <summary>
    /// Why <see cref="First"/> is run, where what sets pnpm's check of the project's dependencies cannot be told
    /// (<see cref="PnpmCheck.Why"/>, which names each cause): said where what it runs is heavy; <see langword="null"/> where a value told or its
    /// default runs it, and where none is run first.
    /// </summary>
    public string? FirstWhy { get; init; }

    /// <summary>
    /// Why its manager is heavy where every script of <see cref="Run"/> reads light: an install in an npm or yarn workspace,
    /// which runs the lifecycle scripts of the workspace's packages too, none of which is read; <see langword="null"/> where
    /// it runs no others (pnpm's install, which the table tells so: <see cref="DirectoryMoves.Workspace"/>).
    /// </summary>
    public string? Packages { get; init; }
}

/// <summary>
/// The install pnpm's check of the project's dependencies may run before a command (<see cref="RunnerStart.PnpmCheckInstall"/>).
/// </summary>
/// <param name="Arguments">pnpm's arguments for that install; none where which of the command's words is its command cannot be told.</param>
/// <param name="Before">The word of the command the check comes before: its run, its exec, a word its fallback takes.</param>
internal sealed record PnpmInstallFirst(IReadOnlyList<string>? Arguments, string Before)
{
    /// <summary>
    /// The name of the script the project must give for the check to come before the command: pnpm's run takes a command of
    /// its own, its clean, its deploy, only where the project overrides it so (<see cref="RunnerStart.PnpmChecked"/>); null
    /// where the check comes before it whatever the project gives.
    /// </summary>
    public string? Overriding { get; init; }
}

/// <summary>
/// What pnpm's check of the project's dependencies does before its run's handler runs a script, as
/// <see cref="RunnerStart.PnpmChecked"/> reads it: nothing (<see cref="Off"/>), or an install, which a value told or its
/// default has it run (<see cref="InstallingBy"/>) or which it is read as running because what sets it cannot be told
/// (<see cref="InstallingFor"/>). Made by these alone, so one that installs nothing gives no reason and one that may install
/// always gives one.
/// </summary>
internal sealed record PnpmCheck
{
    /// <summary>A check that installs nothing.</summary>
    internal static readonly PnpmCheck Off = new(null, told: true);

    private readonly bool _told;

    private PnpmCheck(string? by, bool told)
    {
        By = by;
        _told = told;
    }

    /// <summary>Whether it may install the dependencies first.</summary>
    public bool Installs => By is not null;

    /// <summary>
    /// What has it read as one that may install, a clause of its own, which a refusal of that install says
    /// (<see cref="SetUps.SetUpConfinement"/>): the value that sets it so and where it stands, its default, or
    /// <see cref="Why"/>; <see langword="null"/> where it installs nothing.
    /// </summary>
    public string? By { get; }

    /// <summary>
    /// Why it is read as one that may install where what sets it cannot be told, to end a sentence after "for": a settings
    /// file that cannot be read, does not parse or holds what pnpm reads otherwise than written, a value pnpm fills from a
    /// variable, a pnpmfile pnpm may load, whose hooks may set it, a place that cannot be told, which may name one or hold
    /// its setting, an environment no reading tells; <see langword="null"/> where a value told or its default has it
    /// install, and where it installs nothing.
    /// </summary>
    public string? Why => _told ? null : By;

    /// <summary>A check that may install by a value told or by its default.</summary>
    /// <param name="by">What says so (<see cref="By"/>).</param>
    internal static PnpmCheck InstallingBy(string by) => new(by, told: true);

    /// <summary>A check read as one that may install because what sets it cannot be told.</summary>
    /// <param name="why">Why it cannot (<see cref="Why"/>).</param>
    internal static PnpmCheck InstallingFor(string why) => new(why, told: false);
}

/// <summary>What one of pnpm's YAML settings files tells of its check, as <see cref="RunnerStart.PnpmChecked"/> reads it.</summary>
/// <param name="Set">
/// The check its key sets, as pnpm reads its value - one pnpm fills from a variable read as one that may install, saying
/// why; <see langword="null"/> where it sets none.
/// </param>
/// <param name="Hooks">
/// Why pnpm may load a pnpmfile's hooks by the file, which it applies after every place that sets the check, so the check
/// is read as one that may install whatever sets it: a setting that names a pnpmfile or moves where pnpm looks for one, or
/// a file that holds what cannot be told; <see langword="null"/> where it holds neither.
/// </param>
internal sealed record PnpmSettings(PnpmCheck? Set, string? Hooks)
{
    /// <summary>No file pnpm applies: none there, or one that holds nothing.</summary>
    internal static readonly PnpmSettings None = new(null, null) { Applied = false };

    /// <summary>A file pnpm applies that names nothing of the check.</summary>
    internal static readonly PnpmSettings Unset = new(null, null);

    /// <summary>
    /// Whether pnpm applies it, setting the check by what it asks of the system after it, whatever the file names
    /// (<see cref="RunnerStart.PnpmChecked"/>); false where there is none, or it holds nothing.
    /// </summary>
    public bool Applied { get; private init; } = true;

    /// <summary>
    /// The patterns by which it names the packages of the workspace it makes, its <c>packages</c>, by which a project below
    /// it is told to be one of them (<see cref="RunnerStart.PnpmChecked"/>); none where it names none by them, which pnpm
    /// reads as the workspace's own project alone.
    /// </summary>
    public IReadOnlyList<string> Packages { get; init; } = [];

    /// <summary>
    /// What it gives pnpm's <c>global</c>, by which some of its commands run in the global directory as its <c>--global</c>
    /// has them (<see cref="ManagerSettings"/>), as it is written, whatever its other keys may give; <see langword="null"/>
    /// where it writes none, and where pnpm's reading fails on the file, with which pnpm ends.
    /// </summary>
    public string? Global { get; init; }

    /// <summary>
    /// Why which keys its document gives cannot be told (<see cref="RunnerStart.PnpmSettingsAt"/>: a key pnpm fills from a
    /// variable, one it reads otherwise than written), any of which may be its <c>global</c>, so it may move pnpm
    /// (<see cref="ManagerSettings"/>); <see langword="null"/> where they can be, and where pnpm ends on the file.
    /// </summary>
    public string? Untold { get; init; }
}

/// <summary>Where a runner's command starts, and the files there: what tells how a command starts its runner, beside the command.</summary>
/// <param name="Files">The file system the tree is on.</param>
/// <param name="Start">Where the command starts, whole.</param>
/// <param name="Scripts">What the check the tree is read for has read of its project files, each read once; <see langword="null"/> where each ask reads them anew.</param>
internal sealed record RunnerTree(IFileSystem Files, string Start, ProjectScripts? Scripts = null)
{
    /// <summary>Where <paramref name="directory"/> leads, whole, every link on the way followed, each once for the check (<see cref="ProjectScripts.Leads"/>).</summary>
    /// <param name="directory">The directory, from a root.</param>
    /// <exception cref="UntoldPathException">Where a link on the way leads cannot be told past a place (<see cref="IFileSystem.ResolveLinks(string)"/>).</exception>
    internal string Leads(string directory) => (Scripts ?? new ProjectScripts()).Leads(Files, directory);

    /// <summary>The root of the tree the command starts in, whole; <see langword="null"/> where it is not known.</summary>
    public string? Root { get; init; }

    /// <summary>
    /// What a variable of the environment the command starts with holds - <see langword="null"/> where none sets it; none
    /// known where this is <see langword="null"/>, and a setting a variable may give read as its heaviest
    /// (<see cref="RunnerStart.ScriptsRun"/>).
    /// </summary>
    public Func<string, string?>? Variable { get; init; }

    /// <summary>
    /// How that environment spells the variable a name finds in it, for a program that walks its names as they are spelt:
    /// the name itself but where Windows holds the variable in another letter case; <see langword="null"/> where it holds it
    /// in two, so which is read cannot be told. None known where <see cref="Variable"/> is none.
    /// </summary>
    public Func<string, string?>? Spelling { get; init; }

    /// <summary>
    /// The wrapper before the command, or the package manager that runs the script the command stands in, that hands it an
    /// environment no reading tells (<see cref="Execution.CommandPlace.Unheard"/>), which is why <see cref="Variable"/> is
    /// none; <see langword="null"/> where none does.
    /// </summary>
    public string? Unheard { get; init; }

    /// <summary>
    /// The directory of the workspace a program that seeks one as the given recursion says finds from where the command
    /// starts, on the machine it starts on (<see cref="Execution.CommandPlace.Workspace"/>), none where it finds none, or
    /// why that cannot be told; none known where this is <see langword="null"/>, and what its files may set read as its
    /// heaviest.
    /// </summary>
    public Func<WorkspaceRecursion, ReadPlace>? Workspace { get; init; }

    /// <summary>
    /// The directory of the project a package manager that finds one as the given walk says reads from where the command
    /// starts (<see cref="Execution.CommandPlace.Project"/>), or why that cannot be told; none known where this is
    /// <see langword="null"/>: its scripts read where the command starts, and what its files may set read as its heaviest.
    /// </summary>
    public Func<ProjectWalk, ReadPlace>? Project { get; init; }

    /// <summary>
    /// The operating system the command starts on, as a configuration names it: what tells where a manager's own settings
    /// of this machine's are (<see cref="RunnerStart.ScriptsRun"/>: pnpm's global <c>config.yaml</c>); none known where this
    /// is <see langword="null"/>, and what they may set read as its heaviest.
    /// </summary>
    public string? Platform { get; init; }

    /// <summary>
    /// The home the system keeps for the account the command starts as (<see cref="Execution.CommandPlace.AccountHome"/>),
    /// which a program reads its own settings below where no variable names one, asked only there; <see langword="null"/>,
    /// answered or held, where it is not told.
    /// </summary>
    public Func<string?>? AccountHome { get; init; }

    /// <summary>
    /// Whether the command's words run its program outside any workspace (<see cref="DirectoryMoved.Alone"/>: pnpm's
    /// <c>--ignore-workspace</c>), so it finds none (<see cref="Workspace"/>), nor does what it runs itself before the
    /// project's scripts (<see cref="PackageScripts.First"/>).
    /// </summary>
    public bool Alone { get; init; }

    /// <summary>
    /// Where npm takes its root for the command, as its words and where it starts say it
    /// (<see cref="Execution.CommandPlace.NpmRooted"/>): one value for the command, the same in each place it is read in - a
    /// package its options choose among them. None where the command is none of npm's, whose root nothing asks
    /// (<see cref="NpmWorkspaces.RootOf"/>).
    /// </summary>
    public Lazy<NpmRoot>? Npm { get; init; }
}

/// <summary>
/// A place a program reads its own settings from, as what tells where it looks says it: where it is, none where the
/// program finds none, or why that cannot be told - three answers apart, so no reading takes a place that could not be told
/// for one that is not there.
/// </summary>
/// <param name="Path">The directory, or the file, whole; <see langword="null"/> where there is none, or it is not told.</param>
/// <param name="Untold">Why it cannot be told, to end a sentence after "for"; <see langword="null"/> where it is.</param>
internal readonly record struct ReadPlace(string? Path, string? Untold)
{
    /// <summary>
    /// The directory a search for it, up through the directories above, began from, whole - every link on the way followed, but
    /// where its program walks from the directory its process finds itself in (<see cref="ProjectWalk.AsStarted"/>);
    /// <see langword="null"/> where none was made - a variable named the place in its stead, or it is sought another way.
    /// </summary>
    public string? From { get; init; }
}
