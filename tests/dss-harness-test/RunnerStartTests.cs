using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How a command starts a runner of JavaScript's, PHP's or Dart's: by every usual way, where each argument added after its
/// own is known to reach it, and by no other.
/// </summary>
public sealed class RunnerStartTests : IDisposable
{
    private const string Module = "node_modules/runner/bin/runner.js";

    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A word names to npm the command any version of npm whose list of commands is read resolves it to - 9.2, 10.9 and
    /// 11.0 - never one version's list alone: a start of a name one of them reads alone is that command (ho, home, in 11.0,
    /// which has no hook; hoo, hook, in 9.2 and 10.9; hel, help, in 9.2, whose help-search resolves only whole; sb, sbom,
    /// which 9.2 has not), and one none of them reads alone names none.
    /// </summary>
    [Fact]
    public void NpmsCommand_IsTheOneAnyKnownVersionResolvesAWordTo()
    {
        foreach (var (word, command) in new (string, string?)[]
        {
            ("ho", "docs"), ("hoo", "hook"), ("hel", "help"), ("help-s", "help-search"), ("sb", "sbom"), ("clean-install-t", "install-ci-test"),
            ("sit", "install-ci-test"), ("x", "exec"), ("runScript", "run-script"), ("i", "install"), ("sta", null), ("st", null), ("frob", null),
        })
        {
            Assert.True(command == NpmCommandNames.Of(word), $"'{word}' names {NpmCommandNames.Of(word) ?? "none"}");
        }
    }

    /// <summary>
    /// The runner by its own program, by Node.js and the file that is the runner, and by a package manager that gives a
    /// program everything after its name: what comes before the runner's own arguments is kept, and those are all there are.
    /// npm's command is read as npm resolves its word, the start of one of its names alone among them too (exe). A program
    /// is known by its name as the one reading of a program's name reads it - a Windows program's end folded away, a batch
    /// file's .bat as its .cmd, for cmd.exe starts both alike, Windows's trailing dots and spaces gone, in any case, with its
    /// version after it - and a package manager by every name its package installs it under (pn).
    /// </summary>
    [Theory]
    [InlineData("runner|a|--b", "runner", "", "a|--b", false)]
    [InlineData("./node_modules/.bin/runner|a", "./node_modules/.bin/runner", "", "a", false)]
    [InlineData("node_modules\\.bin\\runner.cmd|a", "node_modules\\.bin\\runner.cmd", "", "a", false)]
    [InlineData("node_modules\\.bin\\runner.cmd. |a", "node_modules\\.bin\\runner.cmd. ", "", "a", false)]
    [InlineData("node|node_modules/runner/bin/runner.js|a", "node", "node_modules/runner/bin/runner.js", "a", false)]
    [InlineData("/usr/bin/node|--no-warnings|-r|./set-up.js|.\\node_modules\\runner\\bin\\runner.js|-t|x", "/usr/bin/node", "--no-warnings|-r|./set-up.js|.\\node_modules\\runner\\bin\\runner.js", "-t|x", false)]
    [InlineData("node.exe|--import=tsx|/app/node_modules/runner/bin/runner.js", "node.exe", "--import=tsx|/app/node_modules/runner/bin/runner.js", "", false)]
    [InlineData("npx|runner|a|--b", "npx", "runner", "a|--b", true)]
    [InlineData("npx.cmd|--no|-y|runner@4.1|--|a", "npx.cmd", "--no|-y|runner@4.1", "--|a", true)]
    [InlineData("npx|--|runner|a", "npx", "--|runner", "a", true)]
    [InlineData("NPX|runner|a", "NPX", "runner", "a", true)]
    [InlineData("Runner.CMD|a", "Runner.CMD", "", "a", false)]
    [InlineData("runner.bat|a", "runner.bat", "", "a", false)]
    [InlineData("NODE.EXE|node_modules/runner/bin/runner.js|a", "NODE.EXE", "node_modules/runner/bin/runner.js", "a", false)]
    [InlineData("Npm|exec|--|runner|a", "Npm", "exec|--|runner", "a", true)]
    [InlineData("npm|exec|--|runner|a|--b", "npm", "exec|--|runner", "a|--b", true)]
    [InlineData("npm|exec|runner|--|--b", "npm", "exec|runner|--", "--b", true)]
    [InlineData("npm|x|--no|runner", "npm", "x|--no|runner|--", "", true)]
    [InlineData("npm|exe|--|runner|a", "npm", "exe|--|runner", "a", true)]
    [InlineData("npm@10|exec|--|runner|a", "npm@10", "exec|--|runner", "a", true)]
    [InlineData("pnpm|exec|runner|a|--b", "pnpm", "exec|runner", "a|--b", true)]
    [InlineData("pnpm|runner|--b", "pnpm", "runner", "--b", true)]
    [InlineData("pn|exec|runner|a", "pn", "exec|runner", "a", true)]
    [InlineData("pnpm@9|exec|runner|a", "pnpm@9", "exec|runner", "a", true)]
    [InlineData("yarn|runner|a", "yarn", "runner", "a", true)]
    [InlineData("yarn|run|runner|--b", "yarn", "run|runner", "--b", true)]
    [InlineData("Yarn.cmd|runner|a", "Yarn.cmd", "runner", "a", true)]
    public void A_runner_of_JavaScripts_is_started_by_every_usual_way(string command, string program, string before, string own, bool byShell)
        => Assert.Equal((program, before, own, byShell, null), Node(command));

    /// <summary>
    /// A script of the project's that is one command of plain words is started as what its package manager starts that
    /// command by, with what it gives its runner ahead of what the command does: both can be read and changed. npm's command
    /// is read as npm resolves its word (tes, run-s), pnpm's as pnpm reads it (t and tst its fallback's test, run-script its
    /// run: RunnerStart.PnpmCommandOf, the one reading the scripts it runs are read by too); the script's program by its
    /// name as a program's is read, in any case and with Windows' end (npx.cmd, Node).
    /// </summary>
    [Theory]
    [InlineData("npm|test", "runner --ci", "npm", "exec|--no|--|runner", "--ci")]
    [InlineData("npm|t|--|a|--b", "runner --ci", "npm", "exec|--no|--|runner", "--ci|a|--b")]
    [InlineData("npm.cmd|run|test|--|--b", "runner", "npm.cmd", "exec|--no|--|runner", "--b")]
    [InlineData("npm|-s|run-script|test|--|--b", "npx runner --ci", "npm", "exec|--no|--|runner", "--ci|--b")]
    [InlineData("npm|tes|--|a", "runner --ci", "npm", "exec|--no|--|runner", "--ci|a")]
    [InlineData("npm|run-s|test|--|--b", "runner --ci", "npm", "exec|--no|--|runner", "--ci|--b")]
    [InlineData("npm|test|--|--b", "node --no-warnings node_modules/runner/bin/runner.js --ci", "node", "--no-warnings|node_modules/runner/bin/runner.js", "--ci|--b")]
    [InlineData("npm|test|--|--b", "npx.cmd runner --ci", "npm", "exec|--no|--|runner", "--ci|--b")]
    [InlineData("npm|test|--|--b", "Node node_modules/runner/bin/runner.js --ci", "Node", "node_modules/runner/bin/runner.js", "--ci|--b")]
    [InlineData("pnpm|test|--b", "runner --ci", "pnpm", "exec|runner", "--ci|--b")]
    [InlineData("pnpm|t|--b", "runner --ci", "pnpm", "exec|runner", "--ci|--b")]
    [InlineData("pnpm|run|test|a", "runner", "pnpm", "exec|runner", "a")]
    [InlineData("pnpm|tst|--b", "runner --ci", "pnpm", "exec|runner", "--ci|--b")]
    [InlineData("pnpm|run-script|test|a", "runner", "pnpm", "exec|runner", "a")]
    [InlineData("yarn|test|a|--b", "runner --ci", "yarn", "run|runner", "--ci|a|--b")]
    [InlineData("yarn|run|test", "./node_modules/.bin/runner --ci", "yarn", "run|runner", "--ci")]
    public void A_script_of_one_plain_command_is_started_as_its_runner(string command, string script, string program, string before, string own)
    {
        Scripts("package.json", ("test", script));

        Assert.Equal((program, before, own, true, null), Node(command));
    }

    /// <summary>
    /// pnpm's command is read where its readings say it stands (ProgramTable.CommandOf), as the scripts it runs are: past
    /// its pm and its with current, a script of the project's named as one of those words never read in its place; none
    /// known where its m, which it reads as its -r, stands before it, whatever script the project names m. Red where the
    /// manager's first word is read as its command.
    /// </summary>
    [Fact]
    public void PnpmsCommand_IsReadWhereItsReadingsSayItStands()
    {
        Scripts("package.json", ("test", "runner --ci"), ("with", "runner --with"), ("pm", "runner --pm"), ("m", "runner --m"));

        Assert.Equal(("pnpm", "exec|runner", "--ci|--b", true, (string?)null), Node("pnpm|with|current|test|--b"));
        Assert.Equal(("pnpm", "exec|runner", "--ci", true, (string?)null), Node("pnpm|pm|test"));
        Assert.Null(Start("pnpm|m|test"));
    }

    /// <summary>
    /// A command whose added arguments may go elsewhere, or that may start something else, starts no runner that is known:
    /// what follows a script of several commands, what npm may take for its own, what a package manager does with a
    /// <c>--</c> of its own, another program, another script, and pnpx, which runs pnpm's dlx.
    /// </summary>
    [Theory]
    [InlineData("npm|test|--b", "runner")]
    [InlineData("npm|run|test|a", "runner")]
    [InlineData("npm|run|other|--|a", "runner")]
    [InlineData("npm|test", "build && runner")]
    [InlineData("npm|test", "runner || true")]
    [InlineData("npm|test", "runner $ARGS")]
    [InlineData("npm|test", "runner 'a b'")]
    [InlineData("npm|test", "runner src/**")]
    [InlineData("npm|test", "CI=1 runner")]
    [InlineData("npm|test", "cross-env CI=1 runner")]
    [InlineData("npm|test", "other --ci")]
    [InlineData("npm|test", "npx -y runner")]
    [InlineData("npm|test", "")]
    [InlineData("npm", "runner")]
    [InlineData("npm|install", "runner")]
    [InlineData("npm|exec|runner|a", "runner")]
    [InlineData("npm|exec|--|other", "runner")]
    [InlineData("npx|-p|runner|runner", "runner")]
    [InlineData("npx|-c|runner", "runner")]
    [InlineData("npx|runners", "runner")]
    [InlineData("pnpm|test|--|a", "runner")]
    [InlineData("pnpm|exec|runner|--|a", "runner")]
    [InlineData("pnpm|run|runner", "other")]
    [InlineData("pnpm|-r|test", "runner")]
    [InlineData("pnpx|runner|a", "runner")]
    [InlineData("yarn|test|--|a", "runner")]
    [InlineData("yarn|runner|--|a", "other")]
    [InlineData("yarn|exec|runner", "other")]
    [InlineData("node|--test|node_modules/runner/bin/runner.js", "runner")]
    [InlineData("node|-e|x|node_modules/runner/bin/runner.js", "runner")]
    [InlineData("node|other/bin/runner.js", "runner")]
    [InlineData("node|xnode_modules/runner/bin/runner.js", "runner")]
    [InlineData("node|--watch", "runner")]
    [InlineData("bash|-c|runner", "runner")]
    public void What_may_go_elsewhere_starts_no_runner_that_is_known(string command, string script)
    {
        Scripts("package.json", ("test", script));

        Assert.Null(Start(command));
    }

    /// <summary>
    /// pnpm runs one script of the project's alone only for its run of a script's name and for a word its fallback takes
    /// (RunnerStart.PnpmCommandOf, PnpmWord.RunsAScriptAlone); for a command of its own, the runner a script of that name
    /// starts is never read: pnpm 11.29.0 runs its own sbom where an older pnpm ran the script (read both ways,
    /// PnpmWord.BothWays, as the scripts it runs are), its install runs an install script among its lifecycle's, and its
    /// restart runs stop, restart and start. The script itself, run by name, starts the runner. Red where such a command is
    /// split as the script alone.
    /// </summary>
    /// <param name="script">The command of pnpm's own, and the script of that name.</param>
    [Theory]
    [InlineData("sbom")]
    [InlineData("install")]
    [InlineData("restart")]
    public void A_pnpm_command_of_its_own_starts_no_runner_of_the_script_of_its_name(string script)
    {
        Scripts("package.json", (script, "runner --ci"));

        Assert.Null(Start($"pnpm|{script}"));
        Assert.Equal(("pnpm", "exec|runner", "--ci", true, (string?)null), Node($"pnpm|run|{script}"));
    }

    /// <summary>
    /// A script named as the runner is would be what its package manager starts in its place, and a script is the project's
    /// beside where the tests start: one above is another's, and one that cannot be read is none.
    /// </summary>
    [Fact]
    public void A_script_is_its_own_projects_and_goes_before_a_program_of_its_name()
    {
        Scripts("package.json", ("test", "runner"), ("runner", "other"));

        Assert.Null(Start("npm|test"));
        Assert.Null(Start("yarn|runner"));
        Assert.Null(Start("pnpm|exec|runner"));

        File.WriteAllText(_temp.Combine("package.json"), "{ \"scripts\": ");

        Assert.Null(Start("npm|test"));
        Assert.NotNull(Start("yarn|runner"));

        Scripts("package.json", ("test", "runner"));

        var below = Tests("npm|test", "below");

        Assert.NotNull(Start("npm|test"));
        Assert.Null(RunnerStart.OfNode(below, below.Command, "runner", Module));
    }

    /// <summary>Tests started by yarn in a project of yarn 1's are refused, 13, saying what tells it; by npm they are read as ever.</summary>
    [Fact]
    public void Tests_started_by_yarn_1_are_refused()
    {
        Scripts("package.json", ("test", "runner"));
        var locked = _temp.WriteFile("yarn.lock", "# yarn lockfile v1\n");

        var refused = Assert.Throws<HarnessException>(() => Start("yarn|test"));
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{locked}' is one yarn 1 wrote, and yarn 1 is not served", refused.Message, StringComparison.Ordinal);
        Assert.NotNull(Start("npm|test"));
    }

    /// <summary>A script that another runs before it, or after, cannot be split, whichever way it is started: each shard would run the other too.</summary>
    [Theory]
    [InlineData("pretest")]
    [InlineData("posttest")]
    public void A_script_around_the_tests_is_refused(string around)
    {
        Scripts("package.json", ("test", "runner"), (around, "build"));

        Assert.Equal(
            $"its package.json script 'test' may run '{around}' too, which each shard would run beside the others: start runner itself",
            Start("yarn|test")!.Problem);
    }

    /// <summary>What a command starts is started again with other arguments in place of the runner's own, and nothing else changed.</summary>
    [Fact]
    public void A_start_is_given_other_arguments()
    {
        Scripts("package.json", ("test", "runner --ci"));

        var command = Tests("npm|run|test|--|a").Command with { Environment = new EnvironmentVariables { ["A"] = "b" }, WorkingDirectory = "there" };
        var given = Start("npm|run|test|--|a")!.Giving(command, ["--list"]);

        Assert.Equal(("npm", "exec|--no|--|runner|--list", "b", "there"), (given.Program, string.Join('|', given.Arguments), given.Environment["A"], given.WorkingDirectory));
    }

    /// <summary>
    /// PHPUnit by its own program, whole in a file of its own or not, by PHP, and by Composer - by either of its names, with
    /// Windows' end or none - which is given its arguments after a <c>--</c>: what comes before the runner's own is kept.
    /// </summary>
    [Theory]
    [InlineData("vendor/bin/phpunit|-c|x.xml", "vendor/bin/phpunit", "", "-c|x.xml", false)]
    [InlineData("vendor\\bin\\phpunit.bat|a", "vendor\\bin\\phpunit.bat", "", "a", false)]
    [InlineData("./phpunit-13.4.8.phar|a", "./phpunit-13.4.8.phar", "", "a", false)]
    [InlineData("php|vendor/bin/phpunit|a", "php", "vendor/bin/phpunit", "a", false)]
    [InlineData("/usr/bin/php8.4|-d|memory_limit=-1|-n|-dzend.assertions=1|phpunit.phar|--x", "/usr/bin/php8.4", "-d|memory_limit=-1|-n|-dzend.assertions=1|phpunit.phar", "--x", false)]
    [InlineData("php.exe|-c|php.ini|phpunit", "php.exe", "-c|php.ini|phpunit", "", false)]
    [InlineData("composer|exec|phpunit|--|a|--b", "composer", "exec|phpunit|--", "a|--b", true)]
    [InlineData("composer|-n|exec|--|phpunit|--b", "composer", "-n|exec|--|phpunit", "--b", true)]
    [InlineData("composer.phar|exec|phpunit", "composer.phar", "exec|phpunit|--", "", true)]
    [InlineData("composer.cmd|exec|phpunit", "composer.cmd", "exec|phpunit|--", "", true)]
    public void PHPUnit_is_started_by_every_usual_way(string command, string program, string before, string own, bool byShell)
        => Assert.Equal((program, before, own, byShell, null), Php(command));

    /// <summary>
    /// A script of Composer's that is one plain command is started as it is, for it may start PHP itself: what it gives
    /// PHPUnit can be read, and not changed.
    /// </summary>
    [Theory]
    [InlineData("composer|test", "phpunit --colors=always", "test|--", "", "--colors=always")]
    [InlineData("composer|run|test|--|a", "vendor/bin/phpunit -c x.xml", "run|test|--", "a", "-c|x.xml")]
    [InlineData("composer|run-script|--timeout=0|test|--|--b", "@php -d memory_limit=-1 vendor/bin/phpunit --ci", "run-script|--timeout=0|test|--", "--b", "--ci")]
    public void A_script_of_Composers_is_started_as_it_is(string command, string script, string before, string own, string scripted)
    {
        Scripts("composer.json", ("test", script));

        Assert.Equal(("composer", before, own, true, null), Php(command));
        Assert.Equal(scripted, string.Join('|', RunnerStart.OfPhpUnit(Tests(command), Tests(command).Command)!.Scripted));
    }

    /// <summary>A command whose arguments may go elsewhere, or that starts something else, starts no PHPUnit that is known.</summary>
    [Theory]
    [InlineData("composer|test|a", "phpunit")]
    [InlineData("composer|run|other", "phpunit")]
    [InlineData("composer|test", "phpunit && echo done")]
    [InlineData("composer|test", "phpunit @additional_args")]
    [InlineData("composer|test", "@other")]
    [InlineData("composer|test", "App\\Scripts::test")]
    [InlineData("composer|test", "paratest")]
    [InlineData("composer|exec|phpunit|a", "phpunit")]
    [InlineData("composer|exec|paratest", "phpunit")]
    [InlineData("composer|-q", "phpunit")]
    [InlineData("composer", "phpunit")]
    [InlineData("php|-r|phpunit", "phpunit")]
    [InlineData("php|artisan|test", "phpunit")]
    [InlineData("phpdbg|phpunit", "phpunit")]
    [InlineData("php|myphpunit", "phpunit")]
    [InlineData("phpunit.xml|a", "phpunit")]
    [InlineData("pest", "phpunit")]
    public void What_may_go_elsewhere_starts_no_PHPUnit_that_is_known(string command, string script)
    {
        Scripts("composer.json", ("test", script));

        Assert.Null(RunnerStart.OfPhpUnit(Tests(command), Tests(command).Command));
    }

    /// <summary>A script of Composer's that is a list of one is that one, and a list of several is none: each would be given the arguments.</summary>
    [Fact]
    public void A_script_of_Composers_that_is_a_list_is_read_where_it_is_of_one()
    {
        _temp.WriteFile("composer.json", """{ "scripts": { "one": ["phpunit --ci"], "two": ["phpunit", "phpunit"] } }""");

        Assert.Equal(["--ci"], RunnerStart.OfPhpUnit(Tests("composer|one"), Tests("composer|one").Command)!.Scripted);
        Assert.Null(RunnerStart.OfPhpUnit(Tests("composer|two"), Tests("composer|two").Command));
    }

    /// <summary>
    /// Dart's tests and Flutter's by their program's test command, by <c>dart run</c> of what that runs, and either by fvm,
    /// which starts it through a shell: what comes before the runner's own arguments is kept. Each is known by its name as a
    /// program's is read, in any case.
    /// </summary>
    [Theory]
    [InlineData("dart", "dart|test", "test", "", false)]
    [InlineData("dart", "Dart.exe|test", "test", "", false)]
    [InlineData("dart", "/sdk/bin/dart|--enable-asserts|test|-n|a", "--enable-asserts|test", "-n|a", false)]
    [InlineData("dart", "dart|run|test|-n|a|test", "run|test", "-n|a|test", false)]
    [InlineData("dart", "dart.exe|run|--enable-asserts|--define=A=b|-DC=d|test:test|a", "run|--enable-asserts|--define=A=b|-DC=d|test:test", "a", false)]
    [InlineData("dart", "fvm|dart|test|a", "dart|test", "a", true)]
    [InlineData("dart", "fvm.exe|--verbose|dart|run|test|a", "--verbose|dart|run|test", "a", true)]
    [InlineData("flutter", "flutter.bat|--no-color|test|a", "--no-color|test", "a", false)]
    [InlineData("flutter", "fvm|flutter|test|a", "flutter|test", "a", true)]
    public void Darts_tests_are_started_by_every_usual_way(string program, string command, string before, string own, bool byShell)
        => Assert.Equal((command.Split('|')[0], before, own, byShell, null), Said(RunnerStart.OfDart(Tests(command), Tests(command).Command, program)));

    /// <summary>
    /// A command that may run something else, or wait for a person, starts no tests of Dart's that are known: another target
    /// of <c>dart run</c>, an option of its own whose value stands apart, another of fvm's commands, and another program -
    /// a script named after dart or fvm among them.
    /// </summary>
    [Theory]
    [InlineData("dart", "dart")]
    [InlineData("dart", "dart|analyze|test")]
    [InlineData("dart", "dart|run")]
    [InlineData("dart", "dart|run|:test")]
    [InlineData("dart", "dart|run|other|test")]
    [InlineData("dart", "dart|run|tool/tests.dart|test")]
    [InlineData("dart", "dart|run|--define|A|test")]
    [InlineData("dart", "dart|run|--pause-isolates-on-start|test")]
    [InlineData("dart", "dart|test:test")]
    [InlineData("dart", "flutter|test")]
    [InlineData("dart", "fvm")]
    [InlineData("dart", "fvm|--verbose")]
    [InlineData("dart", "fvm|flutter|test")]
    [InlineData("dart", "fvm|exec|dart|test")]
    [InlineData("dart", "dart.sh|test")]
    [InlineData("dart", "fvm.sh|dart|test")]
    [InlineData("flutter", "flutter|run|test")]
    [InlineData("flutter", "fvm|spawn|3.47.2|test")]
    [InlineData("flutter", "very_good|test")]
    public void What_may_run_something_else_starts_no_tests_of_Darts(string program, string command)
        => Assert.Null(RunnerStart.OfDart(Tests(command), Tests(command).Command, program));

    /// <summary><c>dart run</c> runs a file called <c>test</c> in place of the tests, so it starts none that are known where there is one.</summary>
    [Fact]
    public void A_file_that_dart_run_would_run_in_place_of_the_tests_is_none()
    {
        _temp.WriteFile("test/a_test.dart");

        Assert.NotNull(RunnerStart.OfDart(Tests("dart|run|test"), Tests("dart|run|test").Command, "dart"));

        _temp.WriteFile("below/test");

        Assert.Null(RunnerStart.OfDart(Tests("dart|run|test", "below"), Tests("dart|run|test", "below").Command, "dart"));
        Assert.NotNull(RunnerStart.OfDart(Tests("dart|test", "below"), Tests("dart|test", "below").Command, "dart"));
        Assert.NotNull(RunnerStart.OfDart(Tests("dart|run|test:test", "below"), Tests("dart|run|test:test", "below").Command, "dart"));
    }

    /// <summary>
    /// Of what a batch file is given, wherever it is said to start, the first argument no line carries to it as it is; and on
    /// Windows of what fvm hands cmd.exe unquoted, the first that holds what cmd reads as its own.
    /// </summary>
    [Theory]
    [InlineData("flutter.bat|test|a|b&c|^d|(e)", "linux", null)]
    [InlineData("flutter.bat|test|a|50%|b\"c", "windows", "50%")]
    [InlineData("flutter.bat|test|a|b\"c", "linux", "b\"c")]
    [InlineData("flutter.bat|test|a", "windows", null)]
    [InlineData("fvm|flutter|test|a|b&c", "windows", "b&c")]
    [InlineData("C:/fvm/fvm.exe|flutter|test|100%", "windows", "100%")]
    [InlineData("fvm|flutter|test|a b", "windows", null)]
    [InlineData("fvm|flutter|test|(e)", "windows", "(e)")]
    [InlineData("fvm|flutter|test|b&c", "linux", null)]
    [InlineData("fvm.sh|flutter|test|b&c", "windows", null)]
    [InlineData("flutter|test|b&c", "windows", null)]
    public void What_cmd_would_read_again_is_told(string command, string platform, string? reread)
        => Assert.Equal(reread, RunnerStart.Reread(Tests(command).Command, platform));

    /// <summary>
    /// A command cmd.exe would read again is refused with the code its caller says - a usage error before a leg is built,
    /// the leg's failure after - naming the program, the argument and what to start instead; one it would not read again,
    /// or that starts where no cmd.exe reads it, passes.
    /// </summary>
    [Fact]
    public void What_cmd_would_read_again_is_refused_with_the_code_asked()
    {
        var joined = new TestCommand("fvm", ["flutter", "test", "--name", "parser|lexer"], new EnvironmentVariables());

        foreach (var code in new[] { HarnessExit.UsageError, HarnessExit.CommandFailed })
        {
            var refused = Assert.Throws<HarnessException>(() => RunnerStart.RefuseReread(joined, "windows", code));

            Assert.Equal(
                (code, "cmd.exe reads again what 'fvm' is given, and one argument of it - 'parser|lexer' - holds what cmd reads as its own: "
                    + $"one of {BatchFiles.Said}. No test was run. Start the program that 'fvm' starts instead."),
                (refused.ExitCode, refused.Message));
        }

        RunnerStart.RefuseReread(joined, "linux", HarnessExit.UsageError);
        RunnerStart.RefuseReread(joined with { Arguments = ["flutter", "test", "--name", "parser"] }, "windows", HarnessExit.UsageError);
    }

    /// <summary>
    /// Where the tree a command starts in is not known - a configuration read before any leg is placed - no file there is:
    /// a runner its own program, an exec or Node.js starts is told all the same, one a script of its project starts is not,
    /// and dart run test is package:test's, no file being known to stand in its place.
    /// </summary>
    [Fact]
    public void With_no_tree_known_only_a_command_that_starts_the_runner_itself_is_told()
    {
        Scripts("package.json", ("test", "runner"));
        Scripts("composer.json", ("test", "phpunit"));
        _temp.WriteFile("test");

        Assert.NotNull(RunnerStart.OfNode(NoTree, Tests("npx|runner|a").Command, "runner", Module));
        Assert.NotNull(RunnerStart.OfNode(NoTree, Tests("node|node_modules/runner/bin/runner.js").Command, "runner", Module));
        Assert.Null(RunnerStart.OfNode(NoTree, Tests("npm|test").Command, "runner", Module));
        Assert.NotNull(Start("npm|test"));

        Assert.NotNull(RunnerStart.OfPhpUnit(NoTree, Tests("vendor/bin/phpunit|--ci").Command));
        Assert.Null(RunnerStart.OfPhpUnit(NoTree, Tests("composer|test").Command));
        Assert.NotNull(RunnerStart.OfPhpUnit(Tests("composer|test"), Tests("composer|test").Command));

        Assert.NotNull(RunnerStart.OfDart(NoTree, Tests("dart|run|test").Command, "dart"));
        Assert.Null(RunnerStart.OfDart(Tests("dart|run|test"), Tests("dart|run|test").Command, "dart"));
    }

    /// <summary>No tree, typed so that the overload that reads none is the one called.</summary>
    private static RunnerTree? NoTree => null;

    private void Scripts(string file, params (string Name, string Script)[] scripts)
        => _temp.WriteFile(file, $$"""{ "scripts": { {{string.Join(", ", scripts.Select(script => $"{System.Text.Json.JsonSerializer.Serialize(script.Name)}: {System.Text.Json.JsonSerializer.Serialize(script.Script)}"))}} } }""");

    private SplitTests Tests(string command, string below = "")
    {
        var words = command.Split('|');
        var start = _temp.Combine(below);

        Directory.CreateDirectory(start);

        return Shards.Tests(start, words[0], _ => words[1..], new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty)));
    }

    private RunnerStart? Start(string command) => RunnerStart.OfNode(Tests(command), Tests(command).Command, "runner", Module);

    private (string Program, string Before, string Own, bool ByShell, string? Problem) Node(string command) => Said(Start(command));

    private (string Program, string Before, string Own, bool ByShell, string? Problem) Php(string command)
        => Said(RunnerStart.OfPhpUnit(Tests(command), Tests(command).Command));

    private static (string Program, string Before, string Own, bool ByShell, string? Problem) Said(RunnerStart? start)
    {
        Assert.NotNull(start);

        return (start.Program, string.Join('|', start.Before), string.Join('|', start.Own), start.ByShell, start.Problem);
    }
}
