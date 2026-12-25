using System.Net;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.SetUps;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// Which set-ups a leg brings up for what its command has it do, and the refusals of a run asked to set up that could
/// not: read from the configuration alone, before anything runs.
/// </summary>
public sealed class LegSetUpsTests
{
    /// <summary>
    /// A leg brings up what its runner names, then what its test invocation names where it tests - a platform's section
    /// replacing the all section's list, as its other keys do - each once, in the order named, as declared; and nothing
    /// where its run is not asked to set up.
    /// </summary>
    [Fact]
    public void ALegBringsUpItsRunnersSetUps_ThenItsTestInvocations_EachOnceAsDeclared()
    {
        var config = Config();
        var linux = config.Legs["lin"];
        var windows = config.Legs["win"];

        Assert.Equal(["db", "e2e"], Names(new LegWorkload(Build: true, Test: true, []) { SetUps = ["DB"], SetUp = true }.SetUpsOf(config, linux)));
        Assert.Equal(["cache"], Names(new LegWorkload(Build: true, Test: true, []) { SetUp = true }.SetUpsOf(config, windows)));
        Assert.Equal(["db"], Names(new LegWorkload(Build: true, Test: false, []) { SetUps = ["db"], SetUp = true }.SetUpsOf(config, linux)));
        Assert.Empty(new LegWorkload(Build: true, Test: false, []) { SetUp = true }.SetUpsOf(config, windows));
        Assert.Empty(new LegWorkload(Build: true, Test: true, []) { SetUps = ["db"] }.SetUpsOf(config, linux));
    }

    /// <summary>
    /// A runner's set-ups are its own and those of each runner its run checks name, which run on the leg as the runner
    /// left it: each once, however often named alike.
    /// </summary>
    [Fact]
    public void ARunnersSetUps_AreItsOwnAndItsRunChecksRunners()
    {
        var workload = LegWorkload.ForRunner(
            new RunnerConfig { Action = "a/a.yml", SetUp = ["e2e", "db"] },
            null,
            [("check", new RunnerConfig { Action = "c/c.yml", SetUp = ["E2E", "cache"] }, null, false)]);

        Assert.Equal(["e2e", "db", "cache"], Names(workload.SetUps));
        Assert.Empty(LegWorkload.ForRunner(new RunnerConfig { Action = "a/a.yml" }, null).SetUps);
    }

    /// <summary>
    /// --set-up on a run whose selected legs name no set-up is a usage error, since it would change nothing while the
    /// command line says it did; a run where one leg names one is not refused for the legs that name none.
    /// </summary>
    [Fact]
    public void ARunAskedToSetUp_WhereNothingNamesOne_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var config = Config();
        var setUps = SetUps(temp);
        var refused = Assert.Throws<HarnessException>(() => setUps.Require(config, temp.Path, Selected(config, "win"), Asked(Test: false)));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "--set-up was given, but nothing the selected legs run names a set-up: a test invocation's or a runner's setUp names the ones a leg brings up. Nothing was run.",
            refused.Message);

        setUps.Require(config, temp.Path, Selected(config, "win", "lin"), Asked(Test: false) with { SetUps = ["db"] });
    }

    /// <summary>
    /// A leg needing a set-up whose up or down names no command for its platform is refused, 13, before anything runs, every
    /// such leg and direction named, rather than found out leg by leg once its tree is synced.
    /// </summary>
    [Fact]
    public void ALegNeedingASetUpWithNoCommandForItsPlatform_IsRefused_EveryOneNamed()
    {
        using var temp = new TempDirectory();
        var config = Config();

        config.SetUp["linuxOnly"] = new SetUpConfig
        {
            Up = SetUpLine.Keyed([new("linux", SetUpSequence.Of("docker", "up"))]),
            Down = SetUpLine.Keyed([new("linux", SetUpSequence.Of("docker", "down"))]),
        };

        var refused = Assert.Throws<HarnessException>(() => SetUps(temp).Require(
            config,
            temp.Path,
            Selected(config, "win", "lin"),
            Asked(Test: false) with { SetUps = ["linuxOnly"] }));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "leg 'win': setUp 'linuxOnly' up has no command for windows: it names linux; "
            + "leg 'win': setUp 'linuxOnly' down has no command for windows: it names linux. Nothing was run.",
            refused.Message);
    }

    /// <summary>
    /// A command whose program the configuration does not allow, values a set-up cannot be given, and one set-up a leg names
    /// twice with other values are each refused, 13, before anything runs - every one named, with its leg.
    /// </summary>
    [Fact]
    public void CommandsAndValuesALegCouldNotRun_AreRefused_EveryOneNamed()
    {
        using var temp = new TempDirectory();
        var config = Config();

        config.SetUp["curl"] = new SetUpConfig { Up = SetUpLine.Of("curl", "http://localhost"), Down = SetUpLine.Of("docker", "down") };

        var refused = Assert.Throws<HarnessException>(() => SetUps(temp).Require(
            config,
            temp.Path,
            Selected(config, "lin"),
            Asked(Test: true) with
            {
                SetUps = [new SetUpUse { Name = "db", With = { ["profile"] = "ci" } }, "curl", new SetUpUse { Name = "cache", With = { ["nope"] = "1" } }],
            }));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "leg 'lin' names set-up 'db' with other values: 'db (profile=ci)' and 'db (profile=dev)'; "
            + "leg 'lin': setUp 'curl' up 'curl' is not declared under 'tools' and is not a path inside the repository (declared: 'docker'); "
            + "leg 'lin': setUp 'cache' gives 'nope' a value, and set-up 'cache' declares no such input: it declares none. Nothing was run.",
            refused.Message);
    }

    /// <summary>
    /// A set-up named once with no values and once with the values its inputs take without them is named once: the same
    /// values written two ways are no other values.
    /// </summary>
    [Fact]
    public void TheSameValuesWrittenTwoWays_AreOneSetUp()
    {
        using var temp = new TempDirectory();
        var config = Config();
        var workload = Asked(Test: true) with { SetUps = [new SetUpUse { Name = "DB", With = { ["PROFILE"] = "dev" } }] };

        SetUps(temp).Require(config, temp.Path, Selected(config, "lin"), workload);

        Assert.Equal(["db (profile=dev)", "e2e"], workload.SetUpsOf(config, config.Legs["lin"]).Select(use => use.ToString()));
    }

    /// <summary>
    /// A set-up's command reads a tree the agents wrote where a path any word names lies in it, read from the word's text
    /// alone (<see cref="DssHarness.Core.SetUps.WordPaths"/>): its program, an option's value after its <c>=</c> or its
    /// <c>:</c>, a container's source:target, a value glued to a short option, the file curl's <c>@</c> reads, a piece of a
    /// word a blank ends, spelled with either separator and in any case, and a relative path read against the empty
    /// directory it runs from - climbing out of it too - or the leg's environment gives it one. Never a sibling whose name
    /// the tree's begins, nor a word that names no place, nor a relative path that stays where it runs.
    /// </summary>
    [Fact]
    public void ALine_IsRefused_WhereAPathAWordNamesLiesInATree_HoweverItIsSpelt()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var compose = Path.Combine(tree, "compose.yml");
        var climbing = Path.GetRelativePath(outside, compose);
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        string In(string place) => $"names '{place}', a place in '{tree}', which the agents wrote";

        Assert.Equal(In(Path.Combine(tree, "scripts", "db.sh")), Refusal(Path.Combine(tree, "scripts", "db.sh")));
        Assert.Equal(In(Path.GetFullPath(compose.Replace('\\', '/').ToUpperInvariant())), Refusal("docker", "compose", $"--file={compose.Replace('\\', '/').ToUpperInvariant()}", "up"));
        Assert.Equal(In(tree), Refusal("docker", "run", "-v", $"{tree}:/src", "image"));
        Assert.Equal(In(compose), Refusal("docker", "compose", "-f", climbing, "up"));
        Assert.Equal(In(compose), Refusal("docker", "compose", $"-f{compose}", "up"));
        Assert.Equal(In(compose), Refusal("docker", "compose", $"-f{climbing}", "up"));
        Assert.Equal(In(compose), Refusal("docker", "compose", $"--file={climbing}", "up"));
        Assert.Equal(In(compose), Refusal("msbuild", $"-p:Compose={compose}"));
        Assert.Equal(In(compose), Refusal("curl", "--data-binary", $"@{climbing}"));
        Assert.Equal(In(compose), Refusal("tool", $"read {climbing} first"));
        Assert.Equal(
            $"is given COMPOSE_FILE by the leg's environment, which {In(compose)}",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up", "-d"]), new EnvironmentVariables { ["COMPOSE_FILE"] = compose }));
        Assert.Null(Refusal("docker", "run", "-v", $"{tree}-cache:/cache", "postgres:16"));
        Assert.Null(Refusal("docker", "compose", "-f", "compose.yml", "up", "-d"));
        Assert.Null(Refusal("docker", "compose", "-f", "./compose.yml", "up", "-d", ">>", "up.log"));
    }

    /// <summary>
    /// A set-up's command in a phase's shape reads what its workingDirectory and its own env name as its words are read: a
    /// working directory in a tree, or one holding a tree, runs it there, and a value of its own env naming a place in one
    /// is handed to its program - each refused, saying which. One outside every tree runs there, a relative word read
    /// there rather than in the empty directory - climbing into a tree from there refused - and its env over the leg's
    /// environment replaces what that gives: a home it gives that is no whole path is refused as its own env's. Red where
    /// such a home is said to be the leg's environment's. A home's variable the environment gives is found in any case,
    /// as a configuration's environment names one on every system; one a word gives is named as this machine's system
    /// names it - in another case, the home's on Windows alone.
    /// </summary>
    [Fact]
    public void ACommandsWorkingDirectoryAndOwnEnv_AreReadAsItsWordsAre()
    {
        using var home = new TempDirectory();
        using var beside = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var compose = Path.Combine(tree, "compose.yml");
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(string? directory, EnvironmentVariables? env, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], "docker", arguments, directory, env), none);

        Assert.Equal(
            $"runs in its workingDirectory, which names '{Path.Combine(tree, "e2e")}', a place in '{tree}', which the agents wrote",
            Refusal(Path.Combine(tree, "e2e"), null, "compose", "up"));
        Assert.Equal(
            $"names '{compose}', a place in '{tree}', which the agents wrote",
            Refusal(beside.Path, null, "compose", "-f", Path.GetRelativePath(beside.Path, compose), "up"));
        Assert.Equal(
            $"is given COMPOSE_FILE by its own env, which names '{compose}', a place in '{tree}', which the agents wrote",
            Refusal(null, new EnvironmentVariables { ["COMPOSE_FILE"] = compose }, "compose", "up"));
        Assert.Null(Refusal(beside.Path, null, "compose", "-f", "compose.yml", "up"));
        Assert.Null(confinement.Refusal(
            new SetUpCommandLine(["x"], "docker", ["compose", "up"], Environment: new EnvironmentVariables { ["COMPOSE_FILE"] = Path.Combine(beside.Path, "compose.yml") }),
            new EnvironmentVariables { ["COMPOSE_FILE"] = compose }));

        // A home at the start of a value it is given is the one its environment gives: one that is no whole path is said as
        // what gave it - its own env, or the leg's environment - and one a word of the command gives is read nowhere.
        Assert.Equal(
            "is given COMPOSE_FILE by its own env, which names a place by a home in '~/x', and its own env gives HOME 'rel', which is no whole path",
            Refusal(null, new EnvironmentVariables { ["HOME"] = "rel", ["COMPOSE_FILE"] = "~/x" }, "compose", "up"));
        Assert.Equal(
            "is given COMPOSE_FILE by the leg's environment, which names a place by a home in '~/x', and the leg's environment gives HOME 'rel', which is no whole path",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), new EnvironmentVariables { ["HOME"] = "rel", ["COMPOSE_FILE"] = "~/x" }));
        Assert.Equal(
            $"is given COMPOSE_FILE by the leg's environment, which names '{compose}', a place in '{tree}', which the agents wrote",
            confinement.Refusal(
                new SetUpCommandLine(["x"], "docker", ["compose", "up"]),
                new EnvironmentVariables { ["HOME"] = home.Path, ["COMPOSE_FILE"] = "~/" + Path.GetRelativePath(home.Path, compose).Replace('\\', '/') }));
        Assert.Equal(
            "is given COMPOSE_FILE by the leg's environment, which names a place by a home in '~/x', and the command gives HOME a value of its own, which this does not follow",
            confinement.Refusal(new SetUpCommandLine(["x"], "env", [$"HOME={beside.Path}", "docker", "compose", "up"]), new EnvironmentVariables { ["COMPOSE_FILE"] = "~/x" }));

        // The environment names a home's variable in any case, as a configuration's environment names one on every system;
        // a word giving it a value names it as this machine's system does - in another case, HOME's on Windows alone.
        Assert.Equal(
            "is given COMPOSE_FILE by the leg's environment, which names a place by a home in '~/x', and the leg's environment gives HOME 'rel', which is no whole path",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), new EnvironmentVariables { ["Home"] = "rel", ["COMPOSE_FILE"] = "~/x" }));
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? "is given COMPOSE_FILE by the leg's environment, which names a place by a home in '~/x', and the command gives HOME a value of its own, which this does not follow"
                : null,
            confinement.Refusal(new SetUpCommandLine(["x"], "env", [$"home={beside.Path}", "docker", "compose", "up"]), new EnvironmentVariables { ["COMPOSE_FILE"] = "~/x" }));
    }

    /// <summary>
    /// A command a program's words move to another directory is read there (ProgramTable.DirectoryOf): each value naming it
    /// read as a workingDirectory is, from the directory before it, and the words after it from where it moves - env's -C
    /// beside the tree climbing into it, git's -C after -C, tar's -C read there and where it starts, pnpm's --dir before its
    /// test and never its test script's after it, gem's build's -C read where it stands whatever words gem takes out before it
    /// (DirectoryMoved.Among), so the gemspec after them is read where that names - a word reaching the tree only from where tar starts, or only through its
    /// two -C chained, refused. One run where none of
    /// its words names - pkexec's in its user's home, find's -execdir - cannot be told; a value that is no path at all (a NUL
    /// in it) is refused, naming it. nsenter's -w given no directory runs its command where the process it enters stands,
    /// untold; daemonize's start in / holds the tree; run0's --empower runs it in the account's home, which holds it, and its
    /// --login, -i's long name, hands its words to the user's shell as -i does. A program that runs a project's code reads its
    /// words from the project its words name: vitest's --root, jest's --rootDir, pub's -C, Gradle's -p; and mvn's -f, jest's
    /// --config, the directory of the file they name - themselves where a directory stands there, both where nothing does. Red
    /// where the words after a move are read from where the command starts alone, a value
    /// naming the directory is not read, an untold one is passed, or one that is no path throws (SetUpConfinement.NoPath).
    /// </summary>
    [Fact]
    public void ACommandItsWordsMoveToAnotherDirectory_IsReadThere()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var other = Directory.CreateDirectory(Path.Combine(home.Path, "work", "other")).FullName;
        var work = Path.GetDirectoryName(tree)!;
        var up = Path.Combine(tree, "up.sh");
        var none = new EnvironmentVariables();

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        string In(string place) => $"names '{place}', a place in '{tree}', which the agents wrote";

        Assert.Equal(In(up), Refusal("env", "-C", other, "../tree/up.sh"));
        Assert.Equal(In(up), Refusal("sudo", $"--chdir={other}", "../tree/up.sh"));
        Assert.Equal($"runs 'env' in '{tree}', which {In(tree)}", Refusal("env", "-C", tree, "make"));
        Assert.Equal(
            $"runs 'env' in '{work}', which names '{work}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Refusal("env", $"-C{work}", "make"));
        Assert.Equal($"runs 'git' in '../tree', which {In(tree)}", Refusal("git", "-C", other, "-C", "../tree", "status"));
        Assert.Equal($"runs 'pnpm' in '{tree}', which {In(tree)}", Refusal("pnpm", "--dir", tree, "test", "--dir", other));
        Assert.Equal(In(Path.Combine(tree, "a.gemspec")), Refusal("gem", "build", "--debug", "--backtrace", "../tree/a.gemspec", "-C", other));
        Directory.CreateDirectory(Path.Combine(outside, "sub"));
        Assert.Equal(In(Path.Combine(tree, "a.gemspec")), Refusal("gem", "build", Path.GetRelativePath(outside, Path.Combine(tree, "a.gemspec")), "--", "-C", "sub"));
        Assert.Equal(In(Path.Combine(tree, "a.tar")), Refusal("tar", "-C", other, "-xf", "../tree/a.tar"));
        Assert.Equal(In(Path.Combine(tree, "a.tar")), Refusal("tar", "-C", other, "-xf", "../../../../work/tree/a.tar"));
        Directory.CreateDirectory(Path.Combine(other, "sub"));
        Assert.Equal(In(Path.Combine(tree, "a.tar")), Refusal("tar", "-C", other, "-C", "sub", "-xf", "../../tree/a.tar"));
        Assert.Equal(
            "runs 'pkexec', which runs its command in the home of the user it runs it as, so what its words name cannot be told before it runs",
            Refusal("pkexec", "make"));
        Assert.Equal(
            "runs 'find', which runs its command in the directory of each file it finds, given '-execdir', so what its words name cannot be told before it runs",
            Refusal("find", ".", "-execdir", "make", ";"));
        Assert.Equal("runs 'env' in 'a\0b', which is no path", Refusal("env", "-C", "a\0b", "make"));
        Assert.Equal("runs 'pnpm' in 'a\0b', which is no path", Refusal("pnpm", "--dir", "a\0b", "test"));
        Assert.Equal("runs 'npm' in 'a\0b', which is no path", Refusal("npm", "--prefix", "a\0b", "test"));
        Assert.Equal("runs 'yarn' in 'a\0b', which is no path", Refusal("yarn", "--cwd", "a\0b", "test"));
        Assert.Equal(
            "runs 'nsenter', which runs its command in the working directory, under the root or in the mount namespace of the process it enters, "
                + "which names this machine's files under names of its own, given '-w', so what its words name cannot be told before it runs",
            Refusal("nsenter", "-t", "1", "-w", "./serve.sh"));
        Assert.Equal(
            $"runs 'daemonize' in '/', which names '{Path.GetPathRoot(tree)}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Refusal("daemonize", "/usr/bin/make"));
        Assert.Equal(
            $"runs 'run0' in '{home.Path}', the home of the account that starts it, which names '{home.Path}', which holds '{tree}', which the agents wrote"
                + " - a program handed it may walk it",
            Refusal("run0", "--empower", "make"));
        Assert.Equal(
            "runs 'run0', which runs a command, a package or a program its words name, and code or a command its options hand it (--via-shell -i --login), "
                + "given '-i', so what that code reads cannot be told before it runs - give each command it runs as one of the set-up's own, its cd as their "
                + "workingDirectory and its variables as their env, or run a script of your own outside every tree in its place",
            Refusal("run0", "-i", "make"));
        Assert.Equal(
            "runs 'run0', which runs a command, a package or a program its words name, and code or a command its options hand it (--via-shell -i --login), "
                + "given '--login', so what that code reads cannot be told before it runs - give each command it runs as one of the set-up's own, its cd as their "
                + "workingDirectory and its variables as their env, or run a script of your own outside every tree in its place",
            Refusal("run0", "--login", "make"));

        // Its words read from the project's directory its words name, a path that names no place in the tree from where the
        // command starts and one there: of a file, its directory's; of a directory, its own; of neither, both.
        var config = Path.Combine(tree, "x.config");
        var deep = Directory.CreateDirectory(Path.Combine(other, "deep")).FullName;
        var pom = Path.Combine(other, "pom.xml");
        var made = Path.Combine(other, "made");
        File.WriteAllText(pom, string.Empty);
        Assert.Equal(In(config), Refusal("vitest", "run", "--root", other, "--config", "../tree/x.config"));
        Assert.Equal(In(config), Refusal("jest", "--rootDir", other, "--globalSetup", "../tree/x.config"));
        Assert.Equal(In(config), Refusal("jest", "--config", pom, "--globalSetup", "../tree/x.config"));
        Assert.Equal(In(config), Refusal("dart", "pub", "-C", other, "add", "--git-path=../tree/x.config"));
        Assert.Equal(In(config), Refusal("gradle", "-p", other, "-Pfrom=../tree/x.config", "build"));
        Assert.Equal(In(config), Refusal("mvn", "-f", pom, "install:install-file", "-Dfile=../tree/x.config"));
        Assert.Equal(In(config), Refusal("mvn", "-f", other, "install:install-file", "-Dfile=../tree/x.config"));
        Assert.Equal(In(config), Refusal("mvn", "-f", made, "install:install-file", "-Dfile=../tree/x.config"));
        Assert.Equal(In(config), Refusal("mvn", "-f", made, "install:install-file", "-Dfile=../../tree/x.config"));
        Assert.Null(Refusal("mvn", "-f", deep, "install:install-file", "-Dfile=../tree/x.config"));
        Assert.Null(Refusal("mvn", "-f", pom, "install:install-file", "-Dfile=../../tree/x.config"));
        Assert.Equal(
            $"runs 'mvn' in '{work}', which names '{work}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Refusal("mvn", "-f", Path.Combine(work, "pom.xml"), "install"));
        Assert.Equal(
            "runs 'jest', which runs its command in each project its --projects names, or where a configuration given it as JSON says, given '--projects', "
                + "so what its words name cannot be told before it runs",
            Refusal("jest", "--projects", other));
        Assert.Null(Refusal("daemonize", "-c", other, "/usr/bin/make"));
        Assert.Null(Refusal("env", "-C", other, "make", "up"));
        Assert.Null(Refusal("tar", "-C", other, "-xf", "a.tar"));
        Assert.Null(Refusal("pkexec", "--keep-cwd", "/usr/bin/make"));
        Assert.Null(Refusal("find", ".", "-exec", "/usr/bin/make", ";"));
    }

    /// <summary>
    /// jest given neither --rootDir nor --config reads its words from where it starts and from the directory of the nearest
    /// configuration or package.json above it, as its resolveConfigPath walks: a word naming a place in the tree from there
    /// is refused, past a wrapper that moves it and one whose words are not read too, and so is that directory where it holds
    /// the tree, which jest walks. Given either, or started where that file stands, or with none above it, no other place is
    /// read. Red where the walk is not asked at each of the confinement's readings of a move, or asks for package.json alone
    /// (CommandPlace.PlacedFrom, ProjectWalk.Jest).
    /// </summary>
    [Fact]
    public void JestsWords_AreReadFromItsNearestConfigurationAboveItsStartToo()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var work = Path.GetDirectoryName(tree)!;
        var infra = Path.Combine(work, "infra");
        var sub = Directory.CreateDirectory(Path.Combine(infra, "sub")).FullName;
        var setup = Path.Combine(tree, "setup.js");
        string[] words = ["--globalSetup", "../tree/setup.js"];
        var read = $"names '{setup}', a place in '{tree}', which the agents wrote";

        string? Refusal(string directory, string program, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments, directory), new EnvironmentVariables());

        // Its project is where it starts, so nothing above is looked at.
        File.WriteAllText(Path.Combine(sub, "package.json"), "{}");
        File.WriteAllText(Path.Combine(infra, "package.json"), "{}");
        Assert.Null(Refusal(sub, "jest", words));
        File.Delete(Path.Combine(infra, "package.json"));
        File.Delete(Path.Combine(sub, "package.json"));

        foreach (var marker in new[] { "package.json", "jest.config.js", "jest.config.ts", "jest.config.mjs", "jest.config.mts", "jest.config.cjs", "jest.config.cts", "jest.config.json" })
        {
            File.WriteAllText(Path.Combine(infra, marker), "{}");
            Assert.Equal(read, Refusal(sub, "jest", words));
            Assert.Equal(read, Refusal(infra, "jest", words));
            Assert.Equal(read, Refusal(infra, "env", ["-C", sub, "jest", .. words]));
            Assert.Null(Refusal(sub, "jest", "--globalSetup", "../setup.js"));
            Assert.Null(Refusal(sub, "jest", ["--rootDir", ".", .. words]));
            Assert.Null(Refusal(sub, "jest", ["--config", "jest.js", .. words]));
            File.Delete(Path.Combine(infra, marker));
        }

        File.WriteAllText(Path.Combine(work, "package.json"), "{}");

        var holds = $"runs 'jest' in '{work}', which names '{work}', which holds '{tree}', which the agents wrote - a program handed it may walk it";

        Assert.Equal(holds, Refusal(sub, "jest"));
        Assert.Equal($"runs 'npx', whose words the table of programs does not read, given 'jest': it may run them as a command that {holds}", Refusal(sub, "npx", "jest"));
    }

    /// <summary>
    /// Where the directory jest reads its words in above its start cannot be told, the command is refused, saying why: the way
    /// up from its start that cannot be read, and two places it may start in - conda's --cwd names one, which its row does not
    /// say its command starts in - whose walks find a directory each. poetry's -C, which moves poetry itself there before it
    /// reads any other word (DirectoryMoves.Itself), starts it there alone: one directory found. Red where either is read as
    /// no directory found, the first of the two as the one (CommandPlace.PlacedFrom), or poetry's words where it starts too.
    /// </summary>
    [Fact]
    public void JestsWords_WhereItsDirectoryAboveCannotBeTold_AreRefusedSayingWhy()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var work = Path.GetDirectoryName(tree)!;
        var infra = Path.Combine(work, "infra");
        var aside = Path.Combine(work, "aside");
        var sub = Directory.CreateDirectory(Path.Combine(infra, "sub")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(aside, "sub")).FullName;
        var round = new SetUpConfinement([tree], outside, new LeadsRound(new HarnessFactory().FileSystem, sub), new HomedPlatform(home.Path), Permissions);

        string? Refusal(SetUpConfinement confined, string program, params string[] arguments)
            => confined.Refusal(new SetUpCommandLine(["x"], program, arguments, sub), new EnvironmentVariables());

        // One of the two is its own project: the other's walk finds the one directory.
        File.WriteAllText(Path.Combine(infra, "package.json"), "{}");
        File.WriteAllText(Path.Combine(other, "package.json"), "{}");
        Assert.Null(Refusal(confinement, "conda", "--cwd", other, "run", "jest"));
        File.Delete(Path.Combine(other, "package.json"));
        Assert.Equal(
            $"runs 'jest', which runs its command in the directory of the nearest {DssHarness.Core.Processes.ProjectWalk.Jest.Files[0]} or its kind above '{sub}', and the way to "
                + $"the project it reads from '{sub}' could not be read: {new LinkCycleException(sub, sub).Message.TrimEnd('.')}, so what its words name "
                + "cannot be told before it runs",
            Refusal(round, "jest"));

        File.WriteAllText(Path.Combine(aside, "package.json"), "{}");
        Assert.Equal(
            "runs 'conda', whose words the table of programs does not read, given 'jest': it may run them as a command that runs 'jest', which runs its "
                + $"command in '{infra}' or in '{aside}', the directories it finds above the places it may start in, so what its words name cannot be told "
                + "before it runs",
            Refusal(confinement, "conda", "--cwd", other, "run", "jest"));

        // poetry runs as started in the directory its -C names: jest's walk from there alone finds one directory.
        Assert.Null(Refusal(confinement, "poetry", "-C", other, "run", "jest"));
    }

    /// <summary>
    /// A variable that runs npm's, pnpm's or uv's command elsewhere, as an option of its would, leaves what its words name untold,
    /// so the set-up is refused, saying the variable - given by the set-up's own env, by an env before the command, and past
    /// a wrapper whose words are not read; a variable that a wrapper's environment no reading tells may hold is none. Red
    /// where a set-up's confinement asks no variable, or refuses what nobody set (CommandPlace.PlacedFrom).
    /// </summary>
    [Fact]
    public void AVariableThatMovesAManager_IsRefusedInASetUp()
    {
        using var home = new TempDirectory();
        var (_, _, confinement) = Confined(home);

        string? Refusal(EnvironmentVariables? env, string program, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments, Environment: env), new EnvironmentVariables());
        string Moved(string program, string where) => $"runs '{program}', which runs its command {where}, so what its words name cannot be told before it runs";

        var workspaces = Moved(
            "npm",
            "in each workspace its -w or --workspaces names, or in the global directory its -g or --location=global|user names, given 'npm_config_workspaces=true'");

        Assert.Equal(workspaces, Refusal(new EnvironmentVariables { ["npm_config_workspaces"] = "true" }, "npm", "ci"));
        Assert.Equal(workspaces, Refusal(null, "env", "npm_config_workspaces=true", "npm", "ci"));
        Assert.Equal(
            Moved("pnpm", "in the directory its PNPM_CONFIG_DIR names, 'web'"),
            Refusal(new EnvironmentVariables { ["PNPM_CONFIG_DIR"] = "web" }, "pnpm", "--ignore-workspace", "add", "left-pad"));
        // uv's UV_WORKING_DIR is its --directory, which a word giving one stands over.
        Assert.Equal(
            Moved("uv", "in the directory its UV_WORKING_DIR names, 'web'"),
            Refusal(new EnvironmentVariables { ["UV_WORKING_DIR"] = "web" }, "uv", "run", "pytest"));
        Assert.Null(Refusal(new EnvironmentVariables { ["UV_WORKING_DIR"] = "web" }, "uv", "--directory", ".", "run", "pytest"));
        // Its UV_WORKING_DIRECTORY too, read after UV_WORKING_DIR (uv's environment variables reference).
        Assert.Equal(
            Moved("uv", "in the directory its UV_WORKING_DIRECTORY names, 'web'"),
            Refusal(new EnvironmentVariables { ["UV_WORKING_DIRECTORY"] = "web" }, "uv", "run", "pytest"));
        Assert.Null(Refusal(new EnvironmentVariables { ["UV_WORKING_DIRECTORY"] = "web" }, "uv", "--directory", ".", "run", "pytest"));
        Assert.Equal(
            Moved("uv", "in the directory its UV_WORKING_DIR names, 'api'"),
            Refusal(new EnvironmentVariables { ["UV_WORKING_DIRECTORY"] = "web", ["UV_WORKING_DIR"] = "api" }, "uv", "run", "pytest"));
        // npx is npm's exec, which reads the variable itself: moved by it before the npm it runs is read.
        Assert.Equal(
            Moved("npx", "in each workspace its -w or --workspaces names, or in the global directory its -g or --location=global|user names, given 'npm_config_workspaces=true'"),
            Refusal(new EnvironmentVariables { ["npm_config_workspaces"] = "true" }, "npx", "npm", "ci"));
        Assert.Contains(
            $"may run them as a command that {workspaces}",
            Refusal(new EnvironmentVariables { ["npm_config_workspaces"] = "true" }, "chrt", "npm", "ci"),
            StringComparison.Ordinal);

        // Its run given a directory of its own, which the install its check may run before it is not.
        Assert.Contains(
            $"may install them first (it does so by default, and nothing sets it otherwise), as a command that {Moved("pnpm", "in the directory its PNPM_CONFIG_DIR names, 'web'")}",
            Refusal(new EnvironmentVariables { ["PNPM_CONFIG_DIR"] = "web" }, "pnpm", "--ignore-workspace", "run", "--dir", "other", "up"),
            StringComparison.Ordinal);
        Assert.Null(Refusal(null, "npm", "ci"));
        Assert.Null(Refusal(null, "sudo", "/usr/bin/npm", "ci"));
    }

    /// <summary>
    /// A setting of its project's files that runs a manager's command elsewhere, as an option of it would, leaves what its
    /// words name untold, so the set-up is refused, saying the setting and its file - the project of the directory a word
    /// names for that one - and so one whose value npm fills from a variable; a variable that says otherwise stands over it.
    /// Red where a set-up's confinement reads no settings file, or reads it where the line starts alone
    /// (CommandPlace.PlacedFrom).
    /// </summary>
    [Fact]
    public void ASettingsFileThatMovesAManager_IsRefusedInASetUp()
    {
        using var home = new TempDirectory();
        var (_, outside, confinement) = Confined(home);

        string? Refusal(EnvironmentVariables? env, string program, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments, Environment: env), new EnvironmentVariables());
        string Written(string text, params string[] names)
        {
            var path = Path.Combine([outside, .. names]);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        string Moved(string program, string where) => $"runs '{program}', which runs its command {where}, so what its words name cannot be told before it runs";
        string Workspaces(string file)
            => Moved("npm", $"in each workspace its -w or --workspaces names, or in the global directory its -g or --location=global|user names, given 'workspaces=true' in '{file}'");

        Written("{}", "package.json");
        Written("{}", "web", "package.json");

        var webs = Written("workspaces=true\n", "web", ".npmrc");

        Assert.Null(Refusal(null, "npm", "ci"));
        Assert.Equal(Workspaces(webs), Refusal(null, "npm", "--prefix", "web", "ci"));

        var file = Written("workspaces=true\n", ".npmrc");

        Assert.Equal(Workspaces(file), Refusal(null, "npm", "ci"));
        Assert.Null(Refusal(new EnvironmentVariables { ["npm_config_workspaces"] = "false" }, "npm", "ci"));

        // npm reads the variable in any letter case: in capitals it stands over the file too, where the system tells the two apart.
        Assert.Null(Refusal(new EnvironmentVariables { ["NPM_CONFIG_WORKSPACES"] = "false" }, "npm", "ci"));

        // Past a wrapper that hands npm an environment no reading tells (sudo's reset), the line's variable may be gone:
        // the file stands.
        Assert.Equal(Workspaces(file), Refusal(new EnvironmentVariables { ["npm_config_workspaces"] = "false" }, "sudo", "/usr/bin/npm", "ci"));

        Written("workspaces=${ALL}\n", ".npmrc");
        Assert.Equal(Moved("npm", $"where '{file}' may say, whose workspaces is '${{ALL}}', which npm fills from a variable"), Refusal(null, "npm", "ci"));

        var yarns = Written("--cwd web\n", ".yarnrc");

        Assert.Equal(Moved("yarn", $"in the directory the '--cwd' of '{yarns}' names"), Refusal(null, "yarn", "install"));

        // A --cwd after its run's script's name, or a script's named as its command, is the script's, which yarn 1 hands
        // on: the file's move stands. Before its command, or after a command of its own that hands nothing on, it is
        // yarn's and stands over the file.
        Assert.Equal(Moved("yarn", $"in the directory the '--cwd' of '{yarns}' names"), Refusal(null, "yarn", "run", "up", "--cwd", "."));
        Assert.Equal(Moved("yarn", $"in the directory the '--cwd' of '{yarns}' names"), Refusal(null, "yarn", "up", "--cwd", "."));
        Assert.Null(Refusal(null, "yarn", "--cwd", ".", "run", "up"));
        Assert.Null(Refusal(null, "yarn", "install", "--cwd", "."));
        Assert.Null(Refusal(null, "yarn", "--network-timeout", "1000", "install", "--cwd", "."));

        // pnpm's workspace file whose keys cannot be told may give its global, the one setting pnpm takes from it: a variable
        // that gives the global stands over it.
        var pnpms = Written("'${SETTING}': true\n", "pnpm-workspace.yaml");

        Assert.Equal(Moved("pnpm", $"where '{pnpms}' may say, which writes a key pnpm fills from a variable, '${{SETTING}}'"), Refusal(null, "pnpm", "add", "x"));
        Assert.Null(Refusal(new EnvironmentVariables { ["PNPM_CONFIG_GLOBAL"] = "false" }, "pnpm", "add", "x"));
    }

    /// <summary>
    /// A command run in each package of a workspace its program finds above where it reads its words, none of them naming
    /// it (pnpm's install, CommandPlace.Sought), is refused under the confinement: only a pnpm-workspace.yaml in the tree
    /// the leg works in tells that workspace, and none of the places a confined command reads its words in lies there -
    /// the empty directory it runs from, one its words move it to - so what pnpm finds above them no commit holds, which
    /// says to give it --ignore-workspace; and so where its PNPM_CONFIG_WORKSPACE_DIR names one outside the tree, read in
    /// the place of the search, a value naming the tree itself refused as every value is; and where its versions read its
    /// words apart - pnpm 11 moving it by --config.dir and seeking from there, pnpm 12 seeking from where it starts - untold,
    /// each place said. Given --ignore-workspace it runs in its own project alone, as a command that seeks no workspace
    /// does - its test too, before which pnpm's check of the project's dependencies may run its install given the same
    /// words. Red where the seeking is unread or passed.
    /// </summary>
    [Fact]
    public void ACommandRunInEachPackageOfAWorkspace_IsRefusedUnderTheConfinement()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var other = Directory.CreateDirectory(Path.Combine(home.Path, "work", "other")).FullName;
        var none = new EnvironmentVariables();
        const string Seeks = "runs 'pnpm', which runs its command in each package of the workspace its nearest pnpm-workspace.yaml above the directory it reads "
            + "its words in makes, given 'install', and ";
        const string Untold = ", so what its words name cannot be told before it runs - give it --ignore-workspace to run it in its own project alone";

        string? Refusal(EnvironmentVariables? env, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], "pnpm", arguments, Environment: env), none);

        File.WriteAllText(Path.Combine(tree, "pnpm-workspace.yaml"), "packages: ['*']\n");

        Assert.Equal($"{Seeks}it reads them in '{outside}', outside the tree '{tree}', where no commit tells what it finds{Untold}", Refusal(null, "install"));
        Assert.Equal($"{Seeks}it reads them in '{other}', outside the tree '{tree}', where no commit tells what it finds{Untold}", Refusal(null, "--dir", other, "install"));
        Assert.Equal(
            $"{Seeks}its PNPM_CONFIG_WORKSPACE_DIR names it '{other}', outside the tree '{tree}', which no commit holds{Untold}",
            Refusal(new EnvironmentVariables { ["PNPM_CONFIG_WORKSPACE_DIR"] = other }, "install"));
        Assert.Equal(
            $"is given PNPM_CONFIG_WORKSPACE_DIR by its own env, which names '{tree}', a place in '{tree}', which the agents wrote",
            Refusal(new EnvironmentVariables { ["PNPM_CONFIG_WORKSPACE_DIR"] = tree }, "install"));
        Assert.Equal(
            $"runs 'pnpm', which runs its command in '{other}' and each package of the workspace its install seeks from there as one of its versions reads "
                + "its words and in each package of the workspace its install seeks from where it starts as another does, so what its words name cannot be told "
                + "before it runs",
            Refusal(null, $"--config.dir={other}", "install"));
        Assert.Null(Refusal(null, "install", "--ignore-workspace"));
        Assert.Null(Refusal(null, "--dir", other, "--ignore-workspace", "test"));
    }

    /// <summary>
    /// pnpm's check of the project's dependencies, which pnpm 11.29.0 runs before what its run's handler runs - its run, its
    /// restart, a script it runs by its name - and before its exec, may run its install first (runDepsStatusCheck.ts), in the
    /// directory the command reads its words in, given pnpm's install options among them: read under the confinement as that
    /// install, given pnpm's words before its command (RunnerStart.PnpmCheckInstall, SetUpConfinement.CheckInstall), so a
    /// run that seeks a workspace no commit holds is refused saying so - from where it starts, from where its --dir moves it,
    /// and for a pnpm a wrapper whose words the table does not read may run (npx's, pnpm's exec's); given --ignore-workspace
    /// before its command, or its PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN set to a value under which it installs nothing, let
    /// run, and a command the check does not come before (dlx, outdated, --version) too. A command whose words do not tell which
    /// is its command - a value an option it does not know may take - refused where one that may be is such a command. Each
    /// refusal says what has the check read as installing (PnpmCheck.By), and what lifts it for that command, where any does:
    /// pnpm's --ignore-workspace before its command - not where that command cannot be told - or the check's variables set to
    /// a value under which it installs nothing - not past a wrapper that leaves them unread, nor beside a setting by which
    /// pnpm may load a pnpmfile or a file or a place that cannot be told; both where the other spelling has it install
    /// (SetUpConfinement.CheckInstall, RunnerStart.PnpmCheckQuieting, PnpmQuieted). Past a wrapper its
    /// setting is read in the environment that wrapper hands pnpm (CommandPlace.Past): env's NAME=value, -u and -i applied,
    /// any wrapper that may change it some other way - sudo, npx - leaving it unread, so the check reads as installing and
    /// the workspace its variable may name untold; and the environment read is the one the process really starts with, this
    /// process's own with the leg's and the command's over it, both spellings pnpm reads, as the runner its commands start by
    /// reads it (the confinement's sees, LegSetUps.Sees). Each run of
    /// pnpm an unread wrapper's words name read once: linear in them. Red where the check's install is unread, read without
    /// pnpm's words before its command, read before a command it does not come before, read where it starts beside where its
    /// --dir moves it (DirectoryMoves.Itself: pnpm reads its settings there alone), read where its setting installs nothing,
    /// read in the line's environment past a wrapper that changes it, or read without the environment the process inherits,
    /// or past an env whose words its row does not read.
    /// </summary>
    [Fact]
    public void PnpmsCheckOfTheProjectsDependencies_IsReadAsTheInstallItMayRunFirst()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var other = Directory.CreateDirectory(Path.Combine(home.Path, "work", "other")).FullName;
        var none = new EnvironmentVariables();
        var off = new EnvironmentVariables { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };
        const string Seeking = "runs 'pnpm', which runs its command in each package of the workspace its nearest pnpm-workspace.yaml above the directory it "
            + "reads its words in makes, given 'install', and ";
        const string Default = "it does so by default, and nothing sets it otherwise";
        const string Ignoring = "give pnpm --ignore-workspace before its command";
        const string Quiet = "start it with PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN set to true, false, warn or error, under which pnpm 11.29.0's check installs nothing";
        const string Either = $"{Ignoring}, or {Quiet}";
        string Sought(string from) => $"{Seeking}it reads them in '{from}', outside the tree '{tree}', where no commit tells what it finds, so what its words name "
            + "cannot be told before it runs";
        string Checks(string before, string from, string by = Default, string lifted = Either) => $"runs 'pnpm', whose check of the project's dependencies before "
            + $"'{before}' may install them first ({by}), as a command that {Sought(from)} - {lifted}";
        string Untold(string wrapper) => $"'{wrapper}' hands it an environment no reading tells, whose PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN may set it";
        string Unheard(string before, string wrapper) => $"runs 'pnpm', whose check of the project's dependencies before '{before}' may install them first "
            + $"({Untold(wrapper)}), as a command that {Seeking}'{wrapper}' hands it an environment no reading tells, whose PNPM_CONFIG_WORKSPACE_DIR may name it "
            + $"anywhere, so what its words name cannot be told before it runs - {Ignoring}";
        string Unnamed(string by) => $"runs 'pnpm', whose check of the project's dependencies before 'x' may install them first ({by}), and which of its words is "
            + "its command cannot be told, so what its words name cannot be told before it runs";

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        string? Given(string setting, string program, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments, Environment: new EnvironmentVariables { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = setting }), none);

        File.WriteAllText(Path.Combine(tree, "pnpm-workspace.yaml"), "packages: ['*']\n");

        Assert.Equal(Checks("run", outside), Refusal("pnpm", "run", "build"));
        Assert.Equal(Checks("run-script", outside), Refusal("pnpm", "run-script", "build"));
        Assert.Equal(Checks("restart", outside), Refusal("pnpm", "restart"));
        Assert.Equal(Checks("test", outside), Refusal("pnpm", "test"));
        Assert.Equal(Checks("start", outside), Refusal("pnpm", "start"));
        Assert.Equal(Checks("exec", outside), Refusal("pnpm", "exec", "eslint", "."));
        Assert.Equal(Checks("build", other), Refusal("pnpm", "--dir", other, "build"));
        Assert.Equal(Checks("run", outside, "its PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN is 'prompt'"), Given("prompt", "pnpm", "run", "build"));
        Assert.Equal(
            $"runs 'npx', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Unheard("test", "npx")}",
            Refusal("npx", "pnpm", "test"));
        Assert.Equal(
            $"runs 'pnpm', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Unheard("run", "pnpm")}",
            Refusal("pnpm", "--ignore-workspace", "exec", "pnpm", "--dir", other, "run", "build"));
        Assert.Equal($"{Unnamed(Default)} - {Quiet}", Refusal("pnpm", "--unknown", "x", "run", "build"));
        Assert.Equal($"{Unnamed(Default)} - {Quiet}", Refusal("pnpm", "--ignore-workspace", "--unknown", "x", "run", "build"));
        Assert.Equal(Unnamed(Untold("sudo")), Given("false", "sudo", "pnpm", "--unknown", "x", "run", "build"));

        // A command of pnpm's own its run takes where the project gives a script that name: read by the project it reads.
        Assert.Null(Refusal("pnpm", "--dir", other, "deploy", "web"));
        File.WriteAllText(Path.Combine(other, "package.json"), """{ "scripts": { "deploy": "eslint ." } }""");
        Assert.Equal(Checks("deploy", other), Refusal("pnpm", "--dir", other, "deploy", "web"));
        Assert.Null(Refusal("pnpm", "--dir", other, "clean"));
        Assert.Null(Refusal("pnpm", "pm", "clean"));
        Assert.Null(Given("false", "pnpm", "--dir", other, "deploy", "web"));
        File.Delete(Path.Combine(other, "package.json"));

        // Past a wrapper, in the environment it hands pnpm: env's words applied, sudo's reset unread; nohup's kept.
        Assert.Equal(
            Checks("run", other, "its PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN is 'install'"),
            Given("false", "env", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", "pnpm", "--dir", other, "run", "up"));
        Assert.Equal(Checks("run", outside), Given("false", "env", "-u", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN", "pnpm", "run", "up"));
        Assert.Equal(Checks("run", outside), Given("false", "env", "-i", "PATH=/usr/bin", "pnpm", "run", "up"));
        Assert.Equal(Checks("run", outside), Given("false", "env", "-", "PATH=/usr/bin", "pnpm", "run", "up"));
        Assert.Equal(Unheard("run", "sudo"), Given("false", "sudo", "pnpm", "run", "up"));
        Assert.Equal(Unheard("run", "sudo"), Given("false", "sudo", "env", "CI=1", "pnpm", "run", "up"));
        Assert.Null(Given("install", "sudo", "/usr/bin/env", "-i", $"PATH={other}", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "pnpm", "--ignore-workspace", "run", "up"));

        // A lone - is env's -i, read as it is (above); an option cut short is a word its row does not read, which hands on what
        // cannot be told.
        Assert.Equal(
            $"runs 'env', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Unheard("run", "env")}",
            Given("false", "env", "--ign", "pnpm", "run", "up"));

        Assert.Null(Given("false", "nohup", "pnpm", "run", "up"));
        Assert.Null(Given("false", "chrt", "-f", "5", "pnpm", "run", "up"));
        Assert.Null(Given("false", "env", "CI=1", "pnpm", "run", "up"));

        // unshare hands on what it is given, but may start pnpm as another account, whose home its global config lies below.
        var homed = PlatformNames.Same(new HomedPlatform(home.Path).PlatformKey, PlatformNames.Windows) ? "USERPROFILE" : "HOME";
        var homeless = $"no {homed} names the home pnpm reads its global config.yaml below, and the one its account's is cannot be told";
        Assert.Equal(
            $"runs 'unshare', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Checks("run", outside, homeless, Ignoring)}",
            Given("false", "unshare", "pnpm", "run", "up"));

        // The environment the process really starts with: this one's own under the leg's and the command's (the confinement's
        // sees), its names told apart as the system tells them.
        var names = EnvironmentVariables.NamesOnNamed(new HomedPlatform(home.Path).PlatformKey);

        SetUpConfinement Inheriting(string name, string value) => new(
            [tree],
            outside,
            new HarnessFactory().FileSystem,
            new HomedPlatform(home.Path),
            Permissions,
            given =>
            {
                var seen = new Dictionary<string, string?>(StringComparer.FromComparison(names)) { [name] = value };

                foreach (var (key, held) in given)
                {
                    seen[key] = held;
                }

                return seen;
            });

        // The other spelling has it install whatever the one the line sets holds: both set, where the system tells the two
        // apart; where it does not they are one variable, which holds what the line sets.
        Assert.Equal(
            names == StringComparison.Ordinal
                ? Checks(
                    "run",
                    outside,
                    "its pnpm_config_verify_deps_before_run is 'install'",
                    $"{Ignoring}, or start it with PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN and pnpm_config_verify_deps_before_run each set to true, false, warn or error, "
                        + "under which pnpm 11.29.0's check installs nothing")
                : null,
            Inheriting("pnpm_config_verify_deps_before_run", "install").Refusal(new SetUpCommandLine(["x"], "pnpm", ["run", "up"]), off));
        Assert.Equal(
            Checks("run", outside, "its PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN is 'prompt'"),
            Inheriting("PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN", "prompt").Refusal(new SetUpCommandLine(["x"], "pnpm", ["run", "up"]), none));

        // Where the system finds a variable by its name in any letter case, the check is said by the name it is held by.
        if (names != StringComparison.Ordinal)
        {
            Assert.Equal(
                Checks("run", outside, "its pnpm_config_verify_deps_before_run is 'prompt'"),
                Inheriting("pnpm_config_verify_deps_before_run", "prompt").Refusal(new SetUpCommandLine(["x"], "pnpm", ["run", "up"]), none));
        }

        Assert.Null(Inheriting("PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN", "install").Refusal(new SetUpCommandLine(["x"], "pnpm", ["run", "up"]), off));

        Assert.Null(Refusal("pnpm", "--ignore-workspace", "run", "build"));
        Assert.Null(Refusal("pnpm", "--dir", other, "--ignore-workspace", "exec", "eslint"));
        Assert.Null(Given("false", "pnpm", "run", "build"));
        Assert.Null(Given("warn", "pnpm", "test"));
        Assert.Equal(
            $"runs 'npx', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Unheard("test", "npx")}",
            Given("false", "npx", "pnpm", "test"));
        Assert.Null(Given("false", "pnpm", "--unknown", "x", "run", "build"));

        // A pnpmfile its words move it to has its hooks applied after the variable: outside the tree too.
        Assert.Null(Given("false", "pnpm", "--dir", other, "run", "up"));
        const string Hooks = "whose hooks it applies after every place that sets its check";
        var hooks = Path.Combine(other, ".pnpmfile.cjs");
        File.WriteAllText(hooks, "module.exports = {}\n");
        Assert.Equal(Checks("run", other, $"'{hooks}' is a pnpmfile pnpm loads by default, {Hooks}", Ignoring), Given("false", "pnpm", "--dir", other, "run", "up"));
        Assert.Null(Given("false", "pnpm", "--ignore-workspace", "--dir", other, "run", "up"));
        File.Delete(hooks);

        // A settings file there: its value lifted by the variable, a setting by which pnpm may load a pnpmfile and what does
        // not read by the option alone.
        var file = Path.Combine(other, "pnpm-workspace.yaml");
        File.WriteAllText(file, "verifyDepsBeforeRun: install\n");
        Assert.Equal(Checks("run", other, $"'{file}' gives its verifyDepsBeforeRun 'install'"), Refusal("pnpm", "--dir", other, "run", "up"));
        Assert.Null(Given("false", "pnpm", "--dir", other, "run", "up"));
        File.WriteAllText(file, "pnpmfile: hooks.cjs\n");
        Assert.Equal(
            Checks("run", other, $"'{file}' gives its pnpmfile a value, by which pnpm may load a pnpmfile, {Hooks}", Ignoring),
            Given("false", "pnpm", "--dir", other, "run", "up"));
        File.WriteAllText(file, "catalog: !secret x\n");
        Assert.Equal(Checks("run", other, $"'{file}' holds a tag pnpm's reading fails on, '!secret'", Ignoring), Given("false", "pnpm", "--dir", other, "run", "up"));
        File.Delete(file);
        Assert.Null(Refusal("pnpm", "dlx", "cowsay"));
        Assert.Null(Refusal("pnpm", "outdated"));
        Assert.Null(Refusal("pnpm", "--version"));
        Assert.Null(Refusal("pnpx", "cowsay"));

        LinearWork.Holds(
            count => () => Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "chrt", [.. Enumerable.Repeat("pnpm test", count)]), off)),
            32,
            "steps of an unread wrapper's words naming many runs of pnpm its check comes before");
    }

    /// <summary>
    /// The settings file that sets pnpm's check is read once for a set-up's line, however many runs of pnpm it holds - each a
    /// run a wrapper whose words the table does not read may start (CommandPlace.Scripts): linear in the files read. Red
    /// where each run reads it again.
    /// </summary>
    [Fact]
    public void PnpmsSettings_AreReadOnceForALine_HoweverManyRunsOfPnpmItHolds()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var other = Directory.CreateDirectory(Path.Combine(home.Path, "work", "other")).FullName;
        var files = new CountedReads(new HarnessFactory().FileSystem, "pnpm-workspace.yaml");
        var confinement = new SetUpConfinement([tree], outside, files, new HomedPlatform(home.Path), Permissions, WithAPath(home));

        File.WriteAllText(Path.Combine(other, "pnpm-workspace.yaml"), "verifyDepsBeforeRun: false\n");

        Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "chrt", [.. Enumerable.Repeat<string[]>(["pnpm", "--dir", other, "test"], 3).SelectMany(words => words)]), new EnvironmentVariables()));
        Assert.Equal(1, files.Reads);
    }

    /// <summary>
    /// A manager's line whose links on the way to where it reads its words cannot be followed past a place is refused naming
    /// that place - raised for the run to end refused (13), or said - never read as a project with no settings files, which
    /// would let it run (HeavyCommandsTests.AManagersProjectPastAPlaceTheWalkCannotSeePast_IsRaisedNamingIt).
    /// </summary>
    [Fact]
    public void AManagersLinePastAPlaceTheWalkCannotSeePast_IsNeverLetRun()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var untold = new UntoldOn(new HarnessFactory().FileSystem, nameof(IFileSystem.ResolveLinks), outside);
        var confinement = new SetUpConfinement([tree], outside, untold, new HomedPlatform(home.Path), Permissions, WithAPath(home));
        string? refusal = null;

        File.WriteAllText(Path.Combine(outside, ".npmrc"), "workspaces=true\n");

        var raised = Record.Exception(() => refusal = confinement.Refusal(new SetUpCommandLine(["x"], "npm", ["ci"]), new EnvironmentVariables()));
        var met = Assert.Single(untold.Raised);

        Assert.True(ReferenceEquals(raised, met) || (raised is null && refusal?.Contains(met.Past, StringComparison.Ordinal) == true), refusal ?? raised?.Message);
    }

    /// <summary>
    /// The workspace pnpm finds - here where its PNPM_CONFIG_WORKSPACE_DIR names it, read from the directory a wrapper moves
    /// it to - past a place the walk of its links cannot see past is refused naming that place, where its settings files,
    /// which may move it, are read first (CommandPlace.Configured, read under the confinement by SetUpConfinement.Code):
    /// for its install, which runs in each package of it, and for its run, before which its check of the project's
    /// dependencies may install - never raised out of the confinement, nor read as no workspace. The value is read as a
    /// place first from where the line starts, where nothing stands in the way. Red where the reading lets the untold
    /// place through.
    /// </summary>
    [Fact]
    public void AWorkspacePnpmFindsPastAPlaceTheWalkCannotSeePast_IsRefusedNamingIt()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var side = Directory.CreateDirectory(Path.Combine(home.Path, "side")).FullName;
        var gate = Path.Combine(side, "gate");
        var untold = new UntoldPathException(Path.Combine(gate, "way"), gate, "is a directory this process may not pass through");
        var confinement = new SetUpConfinement([tree], outside, new UntoldBelow(new HarnessFactory().FileSystem, gate, untold), new HomedPlatform(home.Path), Permissions);
        var named = new EnvironmentVariables { ["PNPM_CONFIG_WORKSPACE_DIR"] = Path.Combine("gate", "way") };

        string? Refusal(params string[] words) => confinement.Refusal(new SetUpCommandLine(["x"], "env", ["-C", side, "pnpm", .. words], Environment: named), new EnvironmentVariables());

        File.WriteAllText(Path.Combine(tree, "pnpm-workspace.yaml"), "packages: ['*']\n");

        // Its settings files, which may move it, are read first where it finds them: the place is named there, before its
        // check or its install reads the workspace again.
        var settings = $"runs 'pnpm', whose settings files may move it, read where it finds them from '{side}', where its links lead {untold.Past}";

        Assert.Equal(settings, Refusal("run", "build"));
        Assert.Null(Refusal("--ignore-workspace", "run", "build"));
        Assert.Equal(settings, Refusal("install"));
    }

    /// <summary>
    /// The words one pnpm hands another are that pnpm's own command line, read by the same row under the confinement: those
    /// after with's version, whatever it is, which the pnpm of that version it starts reads as its own (pnpm 11's with.ts
    /// spawnPnpm, pnpm 12's with.rs spawn_pnpm), and those of a pnpm run by pnpm's exec or by npx, wrappers whose own words
    /// the table does not read (SetUpConfinement.MayRun) - its -r untold, and its install seeking a workspace no commit holds
    /// refused saying to give it --ignore-workspace, as the same words given pnpm itself are; given --ignore-workspace, a
    /// place outside the trees or nothing that moves it, let run. A program a runner starts by its package's spec, its
    /// version after it (pnpm@9, node@20), is that program (ProgramTable.SpecName); and every name pnpm's package installs
    /// it under is pnpm - pn itself, pnpx and pnx its dlx, whose options end at the package it runs. corepack's use runs
    /// the manager its one operand names with its install alone (CommandStart.Line), before or after a --, so pnpm's install
    /// seeks the workspace, refused with no option of pnpm's to give it, for none reaches it (CommandStart.Worded), and
    /// nothing where its parser refuses a word more (--ignore-workspace, which never reaches pnpm);
    /// its up, an install of a manager none of its words names, is code; its enable runs none. Red where
    /// with's version ends pnpm's words, a program that moves its command past such a wrapper goes unread, a spec's version
    /// is kept, a name of pnpm's is no row or pnpx's words are read as pnpm's own, or corepack's use or up reads as a
    /// program of its name. pnpm's check of the project's dependencies is set here to install nothing
    /// (PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN), so the words alone are read; its install is read by its own rows.
    /// </summary>
    [Fact]
    public void ThePnpmAPnpmOrAPackageRunnerStarts_IsReadAsPnpmItselfIs()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var other = Directory.CreateDirectory(Path.Combine(home.Path, "work", "other")).FullName;
        var installsNothing = new EnvironmentVariables { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };
        const string Recursive = "runs its command in the workspace's root its -w finds, in each workspace package its -r, recursive, --parallel or --filter "
            + "chooses, or in the global directory its -g, --global-dir or --location=global names, given '-r', so what its words name cannot be told before it runs";
        string Seeks(string name, string from) => $"runs '{name}', which runs its command in each package of the workspace its nearest pnpm-workspace.yaml "
            + $"above the directory it reads its words in makes, given 'install', and it reads them in '{from}', outside the tree '{tree}', where no commit "
            + "tells what it finds, so what its words name cannot be told before it runs - give it --ignore-workspace to run it in its own project alone";
        string Handed(string name, string wrapper) => $"runs '{name}', which runs its command in each package of the workspace its nearest "
            + $"pnpm-workspace.yaml above the directory it reads its words in makes, given 'install', and '{wrapper}' hands it an environment no reading "
            + "tells, whose PNPM_CONFIG_WORKSPACE_DIR may name it anywhere, so what its words name cannot be told before it runs";
        var seeks = Seeks("pnpm", outside);

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), installsNothing);

        File.WriteAllText(Path.Combine(tree, "pnpm-workspace.yaml"), "packages: ['*']\n");

        Assert.Equal($"runs 'pnpm', which {Recursive}", Refusal("pnpm", "with", "9", "-r", "test"));
        Assert.Equal(seeks, Refusal("pnpm", "with", "9", "install"));
        Assert.Equal(
            $"runs 'pnpm', whose words the table of programs does not read, given 'pnpm': it may run them as a command that runs 'pnpm', which {Recursive}",
            Refusal("pnpm", "exec", "pnpm", "-r", "test"));
        Assert.Equal(
            $"runs 'pnpm', whose words the table of programs does not read, given 'pnpm': it may run them as a command that runs 'pnpm', which {Recursive}",
            Refusal("pnpm", "dlx", "pnpm", "-r", "test"));
        Assert.Equal(
            $"runs 'pnpm', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Handed("pnpm", "pnpm")} "
                + "- give it --ignore-workspace to run it in its own project alone",
            Refusal("pnpm", "exec", "pnpm", "install"));
        Assert.Equal(
            $"runs 'npx', whose words the table of programs does not read, given 'pnpm': it may run them as a command that {Handed("pnpm", "npx")} "
                + "- give it --ignore-workspace to run it in its own project alone",
            Refusal("npx", "pnpm", "install"));
        Assert.Null(Refusal("pnpm", "with", "9", "install", "--ignore-workspace"));
        Assert.Equal(seeks, Refusal("pnpm", "--ignore-workspace", "with", "9", "install"));
        Assert.Equal(
            "runs 'pnpm', whose words the table of programs does not read, given 'pnpm': it may run them as a command that runs 'pnpm', whose check of the "
                + "project's dependencies before 'test' may install them first ('pnpm' hands it an environment no reading tells, whose "
                + $"PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN may set it), as a command that {Handed("pnpm", "pnpm")} - give pnpm --ignore-workspace before its command",
            Refusal("pnpm", "exec", "pnpm", "--dir", other, "test"));
        Assert.Null(Refusal("npx", "pnpm", "--version"));

        // corepack's use runs the manager it names with that manager's install (corepack 0.37.0's Use.ts, config.json's
        // commands.use), read so - a word more its parser refuses, running nothing; its up the install of a manager none of
        // its words names, which no reading tells; its other commands none.
        const string Lone = " - give it --ignore-workspace to run it in its own project alone";
        Assert.Equal(Handed("pnpm", "corepack"), Refusal("corepack", "use", "pnpm"));
        Assert.Equal(Handed("pnpm@9", "corepack"), Refusal("corepack", "use", "--", "pnpm@9"));
        Assert.Equal(Handed("pnpm", "corepack"), Refusal("corepack", "--", "use", "pnpm"));
        Assert.Equal(
            "runs 'corepack', which runs commands of its own, and which of its words is one cannot be told, so what it runs cannot be told before it runs",
            Refusal("corepack", "--", "pnpm", "install"));
        Assert.Equal(
            "runs 'corepack', which runs commands of its own, and which of its words is one cannot be told, so what it runs cannot be told before it runs",
            Refusal("corepack", "-x", "use", "pnpm"));
        Assert.Null(Refusal("corepack", "use", "pnpm@9", "--ignore-workspace"));
        Assert.Equal(
            "runs 'corepack', which runs a command, a package or a program its words name, and runs by its up the install of the package manager its "
                + "project names, which none of its words names, given 'up', so what that code reads cannot be told before it runs - give each command "
                + "it runs as one of the set-up's own, its cd as their workingDirectory and its variables as their env, or run a script of your own "
                + "outside every tree in its place",
            Refusal("corepack", "up"));
        Assert.Equal(
            "runs 'corepack', which runs a command, a package or a program its words name, and runs by its up the install of the package manager its "
                + "project names, which none of its words names, given 'up', so what that code reads cannot be told before it runs - give each command "
                + "it runs as one of the set-up's own, its cd as their workingDirectory and its variables as their env, or run a script of your own "
                + "outside every tree in its place",
            Refusal("corepack", "--", "up"));
        Assert.Null(Refusal("corepack", "enable", "pnpm"));
        Assert.Null(Refusal("corepack", "use", "npm"));

        // A pnpm a runner starts by its package's spec, its version after it, is pnpm too - npx's, pnpm's dlx's, bunx's,
        // yarn's dlx's - and so is a code program's.
        foreach (var (runner, words) in new (string, string[])[] { ("npx", []), ("pnpm", ["dlx"]), ("bunx", []), ("yarn", ["dlx"]) })
        {
            Assert.Equal(
                $"runs '{runner}', whose words the table of programs does not read, given 'pnpm@9': it may run them as a command that runs 'pnpm@9', which {Recursive}",
                Refusal(runner, [.. words, "pnpm@9", "-r", "test"]));
        }

        Assert.Equal(
            $"runs 'npx', whose words the table of programs does not read, given 'pnpm@latest': it may run them as a command that {Handed("pnpm@latest", "npx")}{Lone}",
            Refusal("npx", "pnpm@latest", "install"));
        Assert.Equal(
            "runs 'npx', whose words the table of programs does not read, given 'node@20': it may run 'node@20', which runs code its words hand it (-e --eval -p "
                + "--print -pe --import=data: --loader=data: --experimental-loader=data:; its script, its first word that is no option), so what that code reads "
                + "cannot be told before it runs - give each command it runs as one of the set-up's own, its cd as their workingDirectory and its variables as "
                + "their env, or run a script of your own outside every tree in its place",
            Refusal("npx", "node@20", "-e", "x"));

        // Each name pnpm's package installs it under is pnpm: pn as itself, pnpx and pnx as its dlx, whose options end at the
        // package it runs - a --dir before it moves that run, and an install after it is that package's name.
        Assert.Equal($"runs 'pn', which {Recursive}", Refusal("pn", "-r", "test"));
        Assert.Equal(Seeks("pn", other), Refusal("pn", "--dir", other, "install"));
        Assert.Equal(
            $"runs 'pnpx', whose words the table of programs does not read, given 'pnpm': it may run them as a command that runs 'pnpm', which {Recursive}",
            Refusal("pnpx", "pnpm", "-r", "test"));
        Assert.Equal($"runs 'pnx', which {Recursive}", Refusal("pnx", "-r", "cowsay"));
        Assert.Null(Refusal("pnx", "--dir", other, "install"));
    }

    /// <summary>
    /// The home a wrapper gives its command (firejail's --private=dir) is a place the command writes: read as a
    /// workingDirectory is, from where it starts - the tree, or one holding it, refused - and where it may run its command,
    /// its words read there too. Its overlays keep what the command writes where none of its words names, which cannot be
    /// told; its --private alone, an empty home thrown away, names none; one that is no path at all is refused, naming it.
    /// Red where the home is read as no place, the words after it from where it starts alone, an overlay passed, or a home
    /// that is no path throws (SetUpConfinement.Moved, the firejail row).
    /// </summary>
    [Fact]
    public void AHomeAWrapperGivesItsCommand_IsAPlaceItWrites()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var other = Directory.CreateDirectory(Path.Combine(home.Path, "work", "other")).FullName;
        var work = Path.GetDirectoryName(tree)!;
        var none = new EnvironmentVariables();
        const string Overlay = "runs 'firejail', which runs its command in the home of the user it runs it as, under another root, in a sandbox it "
            + "joins or with files bound over others, which names this machine's files under names of its own, or over an overlay of them, which keeps "
            + "what it writes where none of its words names, given ";

        string? Refusal(params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], "firejail", arguments), none);

        Assert.Equal(
            $"runs 'firejail' giving its command the home '{tree}', which names '{tree}', a place in '{tree}', which the agents wrote",
            Refusal($"--private={tree}", "make"));
        Assert.Equal(
            $"runs 'firejail' giving its command the home '{work}', which names '{work}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Refusal($"--private={work}", $"--private-cwd={other}", "make"));
        Assert.Equal(
            $"names '{Path.Combine(tree, "up.sh")}', a place in '{tree}', which the agents wrote",
            Refusal($"--private={other}", "../tree/up.sh"));
        Assert.Equal($"{Overlay}'--overlay', so what its words name cannot be told before it runs", Refusal("--overlay", "make"));
        Assert.Equal($"{Overlay}'--overlay-tmpfs', so what its words name cannot be told before it runs", Refusal("--overlay-tmpfs", "make"));
        Assert.Equal($"{Overlay}'--overlay-named=box', so what its words name cannot be told before it runs", Refusal("--overlay-named=box", "make"));
        Assert.Equal($"{Overlay}'--join=box', so what its words name cannot be told before it runs", Refusal("--join=box", "make"));
        Assert.Equal($"{Overlay}'--bind=/a,/b', so what its words name cannot be told before it runs", Refusal("--bind=/a,/b", "make"));
        Assert.Equal("runs 'firejail' giving its command the home 'a\0b', which is no path", Refusal("--private=a\0b", "make"));
        Assert.Null(Refusal($"--private={other}", "make"));
        Assert.Null(Refusal("--private", "make"));
    }

    /// <summary>
    /// A home's variable a configuration's environment names in another letter case than a program spells it - <c>home</c>,
    /// <c>Home</c>, <c>UserProfile</c> - is that variable, on every system, as a configuration's environment names one: the
    /// leg's environment's and the command's own env's alike are read as the home, so a place below it in a tree is refused,
    /// and one that is no whole path is said as the own env's where that gives it - each the environment type, which compares
    /// its names by that rule (<see cref="EnvironmentVariables"/>). Red where
    /// the home is read from the variable spelt as a program spells it alone - the platform's home read in its place, which
    /// holds the tree only further down - or where the own env's is said as the leg's environment's.
    /// </summary>
    [Fact]
    public void AHomesVariableAConfiguredEnvironmentNamesInAnotherCase_IsReadAsTheHome_OnEverySystem()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var compose = Path.Combine(tree, "compose.yml");
        var named = $"names '{compose}', a place in '{tree}', which the agents wrote";
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(EnvironmentVariables? env, EnvironmentVariables leg)
            => confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"], Environment: env), leg);

        // The platform's home holds the tree further down: a file read from it there is in no tree.
        Assert.Null(Refusal(null, new EnvironmentVariables { ["COMPOSE_FILE"] = "~/compose.yml" }));
        Assert.Equal(
            $"is given COMPOSE_FILE by the leg's environment, which {named}",
            Refusal(null, new EnvironmentVariables { ["home"] = tree, ["COMPOSE_FILE"] = "~/compose.yml" }));
        Assert.Equal(
            $"is given COMPOSE_FILE by its own env, which {named}",
            Refusal(new EnvironmentVariables { ["Home"] = tree, ["COMPOSE_FILE"] = "~/compose.yml" }, none));
        Assert.Equal(
            $"is given COMPOSE_FILE by the leg's environment, which {named}",
            Refusal(null, new EnvironmentVariables { ["UserProfile"] = tree, ["COMPOSE_FILE"] = "$USERPROFILE/compose.yml" }));
        Assert.Equal(
            "is given COMPOSE_FILE by its own env, which names a place by a home in '~/x', and its own env gives HOME 'rel', which is no whole path",
            Refusal(new EnvironmentVariables { ["Home"] = "rel", ["COMPOSE_FILE"] = "~/x" }, none));
    }

    /// <summary>
    /// A home's variable a value names at its start is read from its own value the command's environment gives, never
    /// another's: USERPROFILE's whole one read through though HOME's is no whole path, and one that is no whole path refused
    /// as its own though HOME is given none. It is read nowhere where a word of the command gives that variable a value of
    /// its own, however the list form's words give it - its name whole (env's <c>-u HOME</c>), its name after an option's
    /// <c>=</c> (<c>--unset=HOME</c>), or a value after its name and a <c>=</c> after an option's (<c>--setenv=HOME=/y</c>),
    /// as a value after its name alone (<c>HOME=/x</c>) is - and a word giving one home's variable leaves another's read
    /// from its own value. Red where a variable is read from another's value, where a form of giving one is passed over,
    /// or where giving one is taken as giving every one.
    /// </summary>
    [Fact]
    public void EachHomesVariable_IsReadFromItsOwnValue_AndNowhereAWordOfTheCommandGivesIt()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var compose = Path.Combine(tree, "compose.yml");
        var underHome = Path.GetRelativePath(home.Path, compose).Replace('\\', '/');
        EnvironmentVariables none = new EnvironmentVariables();
        var homeX = new EnvironmentVariables { ["COMPOSE_FILE"] = "~/x" };

        string? Refusal(string program, string[] arguments, EnvironmentVariables? env, EnvironmentVariables leg)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments, Environment: env), leg);
        string Given(string spelt, string variable)
            => $"is given COMPOSE_FILE by the leg's environment, which names a place by a home in '{spelt}', and the command gives {variable} a value of its own, which this does not follow";

        // USERPROFILE's own value, never HOME's.
        Assert.Equal(
            $"is given COMPOSE_FILE by the leg's environment, which names '{compose}', a place in '{tree}', which the agents wrote",
            Refusal("docker", ["compose", "up"], null, new EnvironmentVariables { ["HOME"] = "rel", ["USERPROFILE"] = home.Path, ["COMPOSE_FILE"] = "$USERPROFILE/" + underHome }));
        Assert.Equal(
            "is given COMPOSE_FILE by its own env, which names a place by a home in '$USERPROFILE/x', and its own env gives USERPROFILE 'rel', which is no whole path",
            Refusal("docker", ["compose", "up"], new EnvironmentVariables { ["USERPROFILE"] = "rel", ["COMPOSE_FILE"] = "$USERPROFILE/x" }, none));

        // Each form of a word giving a home's variable a value of its own, the variable's alone.
        Assert.Equal(Given("~/x", "HOME"), Refusal("env", ["-u", "HOME", "docker", "compose", "up"], null, homeX));
        Assert.Equal(Given("~/x", "HOME"), Refusal("env", ["--unset=HOME", "docker", "compose", "up"], null, homeX));
        Assert.Equal(Given("~/x", "HOME"), Refusal("systemd-run", ["--setenv=HOME=/y", "docker", "compose", "up"], null, homeX));
        Assert.Equal(
            Given("$USERPROFILE/x", "USERPROFILE"),
            Refusal("env", ["-u", "USERPROFILE", "docker", "compose", "up"], null, new EnvironmentVariables { ["COMPOSE_FILE"] = "$USERPROFILE/x" }));
        Assert.Equal(
            $"is given COMPOSE_FILE by the leg's environment, which names '{compose}', a place in '{tree}', which the agents wrote",
            Refusal("env", ["-u", "HOME", "docker", "compose", "up"], null, new EnvironmentVariables { ["COMPOSE_FILE"] = "$USERPROFILE/" + underHome }));
    }

    /// <summary>
    /// A set-up's command is refused where what it reads cannot be held to no tree: a whole path that holds a tree, which a
    /// program handed it may walk; a word naming a place by what a program it is handed to may expand - no shell stands
    /// between - a home, where the word or its value after its <c>=</c> starts with <c>~</c>, and a variable, where it holds
    /// a <c>$</c> or a <c>%NAME%</c>; and a directory to run from that is itself in a tree. Never a tilde inside a word
    /// (<c>@~1</c>), nor a <c>%</c> that names no variable. Red where such a word is read as the text it spells.
    /// </summary>
    [Fact]
    public void ALine_IsRefused_WhereWhatItReadsCannotBeHeldToNoTree()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        string Home(string word) => $"names a place by a home in '{word}', which a program may expand, so where it reads cannot be told before it runs";
        string Variable(string word) => $"names a place by a variable in '{word}', which a program may expand, so where it reads cannot be told before it runs";

        Assert.Equal(
            $"names '{home.Path}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Refusal("docker", "run", "-v", $"{home.Path}:/h", "image"));
        Assert.Equal(Home("~/compose.yml"), Refusal("docker", "compose", "-f", "~/compose.yml", "up"));
        Assert.Equal(Home("--file=~/compose.yml"), Refusal("docker", "compose", "--file=~/compose.yml", "up"));
        Assert.Equal(Home("~"), Refusal("ls", "~"));
        Assert.Equal(Variable("$REPO/compose.yml"), Refusal("docker", "compose", "-f", "$REPO/compose.yml", "up"));
        Assert.Equal(Variable("x${HOME}"), Refusal("ls", "x${HOME}"));
        Assert.Equal(Variable("%USERPROFILE%\\compose.yml"), Refusal("docker", "compose", "-f", "%USERPROFILE%\\compose.yml", "up"));
        Assert.Equal(Variable("A=%_b%"), Refusal("docker", "run", "-e", "A=%_b%", "image"));
        Assert.Null(Refusal("git", "log", "@~1"));
        Assert.Null(Refusal("git", "commit", "--fixup=@~1"));
        Assert.Null(Refusal("echo", "50%", "100%%", "%1%", "a% b%"));

        var inTree = new SetUpConfinement([tree], Path.Combine(tree, "outside"), new HarnessFactory().FileSystem, new HomedPlatform(home.Path), Permissions);

        Assert.Equal(
            $"would run from '{Path.Combine(tree, "outside")}', which lies in '{tree}', which the agents wrote",
            inTree.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up", "-d"]), none));
    }

    /// <summary>
    /// A word scp, sftp or rsync reads as a place on another machine by its host names no place here and runs nothing here,
    /// so it is no refusal whatever its path spells - the very path of a tree here, a variable, a pattern
    /// (<see cref="DssHarness.Core.Processes.HostedOperands"/>, past a wrapper the table reads): red where it is read as a
    /// local place. One whose host is this machine - localhost, a loopback or the unspecified address, in brackets too -
    /// names the place its path does here, under the account's home where it is no whole path, the home itself where it is
    /// empty, read as any word naming a place is - a bracketed address whose second character is no <c>:</c>, for on Windows
    /// that is a drive's (HostedOperandsTests); and an rsync daemon's module there, another account's home, a variable or
    /// a pattern there cannot be told (<c>SetUpConfinement.Local</c>): red where such a host is read as another machine's.
    /// An option's value is a local word still (scp's <c>-i</c>), and so is a local operand beside a remote one.
    /// </summary>
    [Fact]
    public void AWordOnAnotherMachine_NamesNoPlaceHere_AndOneOnThisMachine_NamesItsPath()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var file = Path.Combine(tree, "seed.sql");
        var relative = Path.GetRelativePath(home.Path, file).Replace('\\', '/');
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        string Here(string word, string host) => $"reads '{word}' on this machine, which '{host}' names, and";
        string In(string word, string host) => $"{Here(word, host)} names '{file}', a place in '{tree}', which the agents wrote";

        Assert.Null(Refusal("scp", $"db.example:{file}", "seed.sql"));
        Assert.Null(Refusal("scp", "db.example:$HOME/*.sql", "."));
        Assert.Null(Refusal("nice", "scp", $"me@db.example:{file}", "."));
        Assert.Null(Refusal("sftp", $"db.example:{file}"));
        Assert.Null(Refusal("rsync", "-a", $"--files-from=db.example:{file}", $"db.example:{file}", "out/"));
        Assert.Null(Refusal("rsync", "-a", $"db.example::data{file}", "out/"));

        Assert.Equal(In($"localhost:{file}", "localhost"), Refusal("scp", $"localhost:{file}", "."));
        Assert.Equal(In($"127.0.0.1:{relative}", "127.0.0.1"), Refusal("scp", $"127.0.0.1:{relative}", "."));
        Assert.Equal(In($"[0:0:0:0:0:0:0:1]:~/{relative}", "0:0:0:0:0:0:0:1"), Refusal("rsync", "-a", $"[0:0:0:0:0:0:0:1]:~/{relative}", "out/"));
        Assert.Equal(
            $"{Here("0.0.0.0", "0.0.0.0")} names '{home.Path}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Refusal("sftp", "0.0.0.0"));
        Assert.Equal(
            $"{Here("localhost::data", "localhost")} names a module of an rsync daemon there, whose directory the daemon's configuration gives, so where it reads cannot be told before it runs",
            Refusal("rsync", "-a", "localhost::data", "out/"));
        Assert.Equal(
            $"{Here("me@localhost:x", "localhost")} names a place in the home of 'me' there, which cannot be told before it runs",
            Refusal("scp", "me@localhost:x", "."));
        Assert.Equal(
            $"{Here("localhost:~me/x", "localhost")} names a place in another account's home, which cannot be told before it runs",
            Refusal("scp", "localhost:~me/x", "."));
        Assert.Equal(
            $"{Here("localhost:$HOME/x", "localhost")} names a place by a variable in '$HOME/x', which a program may expand, so where it reads cannot be told before it runs",
            Refusal("scp", "localhost:$HOME/x", "."));
        Assert.Equal(
            $"{Here("localhost:/srv/*.sql", "localhost")} names places by a pattern in '/srv/*.sql', which the program there may expand, so where it reads cannot be told before it runs",
            Refusal("scp", "localhost:/srv/*.sql", "."));
        Assert.Null(Refusal("scp", "localhost:/srv/seed.sql", "."));
        var slashed = $"localhost:/{file.Replace('\\', '/')}";

        Assert.Equal(In(slashed, "localhost"), Refusal("scp", slashed, "."));

        var homeless = HostDoubles.Platform(new HarnessFactory().Platform.Current);
        homeless.AccountHome.Returns((string?)null);

        Assert.Equal(
            $"{Here("localhost:x", "localhost")} names a place in this account's home, which the system keeps none of, so where it reads cannot be told before it runs",
            new SetUpConfinement([tree], Path.Combine(home.Path, "outside"), new HarnessFactory().FileSystem, homeless, Permissions).Refusal(new SetUpCommandLine(["x"], "scp", ["localhost:x", "."]), none));

        Assert.Equal($"names '{file}', a place in '{tree}', which the agents wrote", Refusal("scp", "-i", file, "db.example:x", "."));
        Assert.Equal($"names '{file}', a place in '{tree}', which the agents wrote", Refusal("scp", "db.example:x", file));
    }

    /// <summary>
    /// git's remote addresses are read as its transports read them (<see cref="DssHarness.Core.Processes.HostedOperands"/>):
    /// one on another machine - scp-like, <c>ssh://</c> - names no place here whatever its path spells, as scp's does; one on
    /// this machine names the place its path does here - an <c>ssh://</c> path from the root, or after <c>/~</c> under the
    /// account's home, its host as git's ssh reads it, a port written inside its brackets ssh's (<c>[localhost:22]</c>) -
    /// and one a server here serves, <c>git://</c> or <c>https://</c>, cannot be told before it runs. Red where git's
    /// addresses are read as local words - another machine's path then refused as a tree's - or this machine's as
    /// another's, its path named nowhere. A revision's <c>a:b</c> names no place either way.
    /// </summary>
    [Fact]
    public void GitsRemoteAddresses_AreReadAsItsTransportsReadThem_ThisMachinesAsItsPlaces()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var file = Path.Combine(tree, "seed.sql");
        var relative = Path.GetRelativePath(home.Path, file).Replace('\\', '/');
        var rooted = file.StartsWith('/') ? file : "/" + file.Replace('\\', '/');
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], "git", arguments), none);
        string Here(string word, string host) => $"reads '{word}' on this machine, which '{host}' names, and";
        string In(string word, string host) => $"{Here(word, host)} names '{file}', a place in '{tree}', which the agents wrote";

        Assert.Null(Refusal("clone", $"db.example:{rooted}", "out"));
        Assert.Null(Refusal("clone", $"git@db.example:{rooted}", "out"));
        Assert.Null(Refusal("clone", $"ssh://db.example{rooted}", "out"));
        Assert.Null(Refusal("show", "main:src/x"));

        Assert.Equal(In($"localhost:{rooted}", "localhost"), Refusal("clone", $"localhost:{rooted}", "out"));
        Assert.Equal(In($"ssh://me@localhost{rooted}", "localhost"), Refusal("fetch", $"ssh://me@localhost{rooted}"));
        Assert.Equal(In($"ssh://[::1]/~/{relative}", "::1"), Refusal("clone", $"ssh://[::1]/~/{relative}", "out"));
        Assert.Equal(In($"ssh://[localhost:22]{rooted}", "localhost"), Refusal("fetch", $"ssh://[localhost:22]{rooted}"));
        Assert.Equal(In($"[me@localhost:22]:{rooted}", "localhost"), Refusal("clone", $"[me@localhost:22]:{rooted}", "out"));
        Assert.Equal(
            $"{Here("git://localhost/repo", "localhost")} names a repository git's daemon serves there, whose directory the daemon's configuration gives, so where it reads cannot be told before it runs",
            Refusal("clone", "git://localhost/repo", "out"));
        Assert.Equal(
            $"{Here("https://127.0.0.1:8443/repo.git", "127.0.0.1")} names a repository a web server serves there, whose directory the server's configuration gives, so where it reads cannot be told before it runs",
            Refusal("clone", "https://127.0.0.1:8443/repo.git", "out"));
    }

    /// <summary>
    /// A word whose host is this machine by a name or an address its system reports for itself - its own name in any case,
    /// its fully qualified name with a dot after it or none, an address of its interfaces - names the place its path does
    /// here, as localhost's does (<see cref="MachineNames"/>, <see cref="IHostPlatform.OwnNames"/>): red where such a host
    /// is read as another machine's, its path named nowhere. Where a reading of its own could not be read, a word on a host
    /// only that reading could name - a name where its computer's name is unread, an address where its interfaces' are -
    /// cannot be told from one on this machine and is refused saying which reading and why: red where it is read as another
    /// machine's, or the reason of another reading said. A host no name or address of this machine's names is another's still.
    /// </summary>
    [Fact]
    public void AWordOnThisMachineByItsOwnNameOrAddress_NamesItsPath_AndOneNoReadingCanTell_IsRefused()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var file = Path.Combine(tree, "seed.sql");
        var files = new HarnessFactory().FileSystem;
        EnvironmentVariables none = new EnvironmentVariables();
        var own = new MachineNames(["build-07", "build-07.corp.example"], [IPAddress.Parse("192.0.2.7"), IPAddress.Parse("2001:db8::5")]);
        var whole = new SetUpConfinement([tree], outside, files, new HomedPlatform(home.Path, names: own), Permissions);
        var partly = new SetUpConfinement([tree], outside, files, new HomedPlatform(home.Path, names: new MachineNames(["build-07"], [], new MachineUnread(Names: "its computer name could not be read: the call failed", Addresses: "its interfaces' addresses could not be read: the call failed"))), Permissions);

        string? Refusal(SetUpConfinement confinement, string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        string In(string word, string host) => $"reads '{word}' on this machine, which '{host}' names, and names '{file}', a place in '{tree}', which the agents wrote";

        Assert.Equal(In($"BUILD-07:{file}", "BUILD-07"), Refusal(whole, "scp", $"BUILD-07:{file}", "."));
        Assert.Equal(In($"build-07.corp.example.:{file}", "build-07.corp.example."), Refusal(whole, "scp", $"build-07.corp.example.:{file}", "."));
        Assert.Equal(In($"192.0.2.7:{file}", "192.0.2.7"), Refusal(whole, "rsync", "-a", $"192.0.2.7:{file}", "out/"));
        Assert.Equal(In($"[2001:db8::5]:{file}", "2001:db8::5"), Refusal(whole, "scp", $"[2001:db8::5]:{file}", "."));
        Assert.Null(Refusal(whole, "scp", $"db.example:{file}", "."));
        Assert.Null(Refusal(whole, "scp", $"192.0.2.8:{file}", "."));

        Assert.Equal(In($"build-07:{file}", "build-07"), Refusal(partly, "scp", $"build-07:{file}", "."));
        Assert.Equal(
            $"reads 'db.example:{file}' on the machine 'db.example' names, which cannot be told from this one before it runs, for its computer name could not be read: the call failed",
            Refusal(partly, "scp", $"db.example:{file}", "."));
        Assert.Equal(
            $"reads '192.0.2.8:{file}' on the machine '192.0.2.8' names, which cannot be told from this one before it runs, for its interfaces' addresses could not be read: the call failed",
            Refusal(partly, "scp", $"192.0.2.8:{file}", "."));
    }

    /// <summary>
    /// A set-up's command whose program runs code its words hand it is refused, for no grammar here reads that code, so what
    /// it reads cannot be told: read by the table of programs (<see cref="DssHarness.Core.Processes.ProgramTable"/>) past
    /// every wrapper whose row reads where its command begins - a shell's or an interpreter's code option, by its spelling,
    /// a long one's <c>=</c> or a cluster holding it, any word of a program whose code may stand anywhere among its words
    /// (awk, PowerShell, cmd), the option that hands code or a command to a program that runs one only by its options (git's
    /// <c>-c</c>) and a wrapper's own (env's <c>-S</c>, flock's <c>-c</c> after its file) - and, past a wrapper whose own
    /// words the table does not read, a word or a piece of one naming such a program, which it may run, or one of the code
    /// options of a program named before it, wherever it stands. wsl's words its distribution's shell reads are code, and a
    /// command its -e runs, or may - given an option its row does not name - on a distribution that reaches this machine's
    /// drives under names of its own is refused, for what its words name there is no place this reading tells; a command of
    /// wsl's own runs none. A shell's or an interpreter's script outside every tree, a
    /// batch file, a plain program and one whose options hand it none (git status) are the user's programs and run; a script
    /// in a tree is refused as any word naming one is. Linear in the words however many wrappers stand in them. Red where a
    /// code option, a wrapper's command, a wrapper's own code option or an unread wrapper's word is passed over.
    /// </summary>
    [Fact]
    public void ACommandThatRunsCode_IsRefused_PastEveryWrapperTheTableReads()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);
        const string Then = ", so what that code reads cannot be told before it runs - give each command it runs as one of the set-up's own, its cd "
            + "as their workingDirectory and its variables as their env, or run a script of your own outside every tree in its place";
        const string Shell = "runs code its words hand it (-c; its script, its first word that is no option)";

        Assert.Equal($"runs 'sh', which {Shell}, given '-c'{Then}", Refusal("sh", "-c", "docker compose up -d"));
        Assert.Equal($"runs 'bash', which {Shell}, given '-ec'{Then}", Refusal("/bin/bash", "-ec", "docker compose up -d"));
        Assert.Equal(
            $"runs 'python3', which runs code its words hand it (-c; its script, its first word that is no option, or the module its -m runs), given '-c'{Then}",
            Refusal("env", "A=1", "python3", "-c", "print(1)"));
        Assert.Equal(
            $"runs 'node', which runs code its words hand it (-e --eval -p --print -pe --import=data: --loader=data: --experimental-loader=data:; its script, "
                + $"its first word that is no option), given '--eval=1'{Then}",
            Refusal("nice", "-n10", "timeout", "60", "node", "--eval=1"));
        Assert.Equal($"runs 'sh', which {Shell}, given '-c'{Then}", Refusal("doas", "-u", "root", "sh", "-c", "docker compose up -d"));
        Assert.Equal(
            $"runs 'awk', which runs code its words hand it (-e --source; its program, its first word that is no option){Then}",
            Refusal("awk", "{print}", "up.log"));
        Assert.Equal(
            $"runs 'pwsh', which runs code its words hand it (-Command -c -CommandWithArgs -cwa -EncodedCommand -e -ec; its first word that is no option: a script, or Windows PowerShell's code){Then}",
            Refusal("pwsh", "-File", Path.Combine(outside, "up.ps1")));
        Assert.Equal(
            $"runs 'chrt', whose words the table of programs does not read, given '5 sh': it may run 'sh', which {Shell}{Then}",
            Refusal("chrt", "-f", "5 sh", "-c", "x"));

        // A program that runs code or a command only by its options, given one; a wrapper's own option that hands it one.
        var git = DssHarness.Core.Processes.ProgramTable.RowOf("git")!.Said;
        const string Hands = "runs a command, a package or a program its words name, and code or a command its options hand it";

        Assert.Equal($"runs 'git', which {git}, given '-c'{Then}", Refusal("git", "-c", "core.sshCommand=x", "fetch"));
        Assert.Equal($"runs 'git', which {git}, given 'foreach'{Then}", Refusal("nice", "git", "submodule", "foreach", "docker compose up"));

        // A launcher's command that runs a program its words name, past its own options; one whose commands the table does
        // not read, any of them. Its other commands run (below).
        string Said(string program) => DssHarness.Core.Processes.ProgramTable.RowOf(program)!.Said;

        Assert.Equal($"runs 'rustup', which {Said("rustup")}, given 'run'{Then}", Refusal("rustup", "run", "stable", "cargo", "build"));
        Assert.Equal($"runs 'rbenv', which {Said("rbenv")}, given 'exec'{Then}", Refusal("rbenv", "exec", "ruby", "-e", "x"));
        Assert.Equal($"runs 'n', which {Said("n")}, given 'exec'{Then}", Refusal("n", "-a", "run", "exec", "20", "node"));
        Assert.Equal($"runs 'direnv', which {Said("direnv")}{Then}", Refusal("direnv", "exec", outside, "make"));
        Assert.Equal(
            $"runs 'env', which {Hands} (-S --split-string), or a variable its words give that command which chooses what it runs, given '-S'{Then}",
            Refusal("env", "-S", "docker compose up"));
        Assert.Equal($"runs 'flock', which {Hands} (-c --command), given '-c'{Then}", Refusal("flock", Path.Combine(outside, "l"), "-c", "docker compose up"));
        Assert.Equal(
            $"runs 'chrt', whose words the table of programs does not read, given '-c': it may run 'git', which {git}{Then}",
            Refusal("chrt", "-f", "5", "git", "-c", "x=y", "fetch"));

        var tar = DssHarness.Core.Processes.ProgramTable.RowOf("tar")!.Said;

        Assert.Equal(
            $"runs 'chrt', whose words the table of programs does not read, given 'xIf': it may run 'tar', which {tar}{Then}",
            Refusal("chrt", "-f", "5", "tar", "xIf", "zstd", Path.Combine(outside, "a.tar")));

        // wsl: the words after its options are its distribution's shell's command line; the command its -e runs, on a
        // distribution that reaches this machine's drives under names of its own, names no place this reading tells; a
        // command of its own runs none.
        var wsl = DssHarness.Core.Processes.ProgramTable.RowOf("wsl")!.Said;

        Assert.Equal($"runs 'wsl', which {wsl}, given 'docker'{Then}", Refusal("wsl", "-d", "Ubuntu", "docker", "compose", "up", "-d"));
        Assert.Equal(
            "runs 'wsl', whose command runs on a WSL distribution, which reaches this machine's drives under names of its own (/mnt), so what its words "
                + "name cannot be told before it runs - bring what it serves up by hand",
            Refusal("wsl", "-d", "Ubuntu", "-u", "root", "-e", "service", "docker", "start"));
        Assert.Equal(
            "runs 'wsl', whose command runs on a WSL distribution, which reaches this machine's drives under names of its own (/mnt), so what its words "
                + "name cannot be told before it runs - bring what it serves up by hand",
            Refusal("nice", "wsl", "--frob", "service", "docker", "start"));
        Assert.Null(Refusal("wsl", "--terminate", "Ubuntu"));

        Assert.Null(Refusal("git", "-C", outside, "log", "-c"));
        Assert.Null(Refusal("tar", "-xf", Path.Combine(outside, "a.tar"), "-C", outside));
        Assert.Null(Refusal("chrt", "-f", "5", "git", "status"));
        Assert.Null(Refusal("sh", Path.Combine(outside, "up.sh")));
        Assert.Null(Refusal("python3", "-u", Path.Combine(outside, "up.py")));
        Assert.Null(Refusal(Path.Combine(outside, "up.cmd"), "a"));
        Assert.Null(Refusal("nice", "-n10", "docker", "compose", "up"));
        Assert.Null(Refusal("npm", "ci"));
        Assert.Null(Refusal("rustup", "component", "add", "clippy"));
        Assert.Null(Refusal("pyenv", "install", "3.12"));
        Assert.Equal(
            $"names '{Path.Combine(tree, "up.sh")}', a place in '{tree}', which the agents wrote",
            Refusal("sh", Path.Combine(tree, "up.sh")));

        // Each wrapper read where it stands, and an unread one's words each once.
        LinearWork.Holds(count => () => Assert.Null(Refusal("nice", [.. Enumerable.Repeat("nice", count), "docker", "up"])), 32, "steps of a command behind many wrappers");
        LinearWork.Holds(count => () => Assert.Null(Refusal("chrt", [.. Enumerable.Repeat("x y", count)])), 32, "steps of an unread wrapper's words");
        LinearWork.Holds(count => () => Assert.Null(Refusal("chrt", [.. Enumerable.Repeat("git make tar", count)])), 32, "steps of an unread wrapper's words naming programs its options may hand code");
        LinearWork.Holds(count => () => Assert.Null(Refusal("chrt", [.. Enumerable.Repeat("pnpm --version", count)])), 32, "steps of an unread wrapper's words naming many runs of a program that moves its command");
        LinearWork.Holds(count => () => Assert.Null(Refusal("chrt", [.. Enumerable.Repeat("env -L x", count)])), 32, "steps of an unread wrapper's words naming many runs of a program that may look its command up on a PATH of its own");

        // Each a run of a program that reads a variable of its environment in any letter case, the names it holds gone through
        // once for the line, however many ask (CommandPlace.Spelt).
        LinearWork.Holds(
            count =>
            {
                var many = new EnvironmentVariables();

                foreach (var at in Enumerable.Range(0, count))
                {
                    many[$"V{at:D6}"] = "1";
                }

                return () => Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "chrt", [.. Enumerable.Repeat("npm --version", count)]), many));
            },
            32,
            "steps of an unread wrapper's words naming many runs of npm, in an environment of as many variables");
    }

    /// <summary>
    /// A variable that chooses what runs is read as the program that reads it reads it (ProgramVariables): the set-up's own
    /// env assigning one whose value hands code - GIT_SSH_COMMAND naming ssh, BASH_ENV expanded - is refused, for what it
    /// runs cannot be told, and so is a word that gives the command one - env's pair, make's assignment, an unread wrapper's
    /// --setenv=NAME=value or --setenv NAME value - while one that hands none runs (NODE_OPTIONS' --max-old-space-size).
    /// The leg's environment is the machine's, as what this tool was started with is: its variables are read for the places
    /// they name alone. A value naming the files a program loads code from - a search path - is read as a word of the
    /// command is, a directory holding a tree refused, whoever gives it; one of a program's options word by word. Red where
    /// such a variable is read as a plain value, or a search path as a value no program walks.
    /// </summary>
    [Fact]
    public void AVariableThatChoosesWhatRuns_IsReadAsItsProgramReadsIt()
    {
        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        EnvironmentVariables none = new EnvironmentVariables();
        const string Then = ", so what that code reads cannot be told before it runs - give each command it runs as one of the set-up's own, its cd "
            + "as their workingDirectory and its variables as their env, or run a script of your own outside every tree in its place";
        const string Untold = ", so what it runs cannot be told before it runs - run a script of your own outside every tree that sets it, in its place";
        var git = DssHarness.Core.Processes.ProgramVariables.RowOf("GIT_SSH_COMMAND")!.Said;

        string? Own(string name, string value, EnvironmentVariables? leg = null)
            => confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"], Environment: new EnvironmentVariables { [name] = value }), leg ?? none);
        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);

        Assert.Equal($"is given GIT_SSH_COMMAND by its own env, which {git}, a command line ssh reads{Untold}", Own("GIT_SSH_COMMAND", "ssh -i key"));
        Assert.Equal(
            $"is given BASH_ENV by its own env, which names a file a shell runs as it starts, expanded first, which it expands{Untold}",
            Own("BASH_ENV", "$HOME/env.sh"));
        Assert.Null(Own("NODE_OPTIONS", "--max-old-space-size=4096"));
        Assert.Null(Own("GIT_SSH_COMMAND", "plink"));
        Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), new EnvironmentVariables { ["GIT_SSH_COMMAND"] = "ssh -i key" }));

        // Places: a search path is walked, whoever gives it; options word by word.
        Assert.Equal(
            $"is given PYTHONPATH by its own env, which names '{home.Path}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            Own("PYTHONPATH", home.Path));
        Assert.Equal(
            $"is given PYTHONPATH by the leg's environment, which names '{home.Path}', which holds '{tree}', which the agents wrote - a program handed it may walk it",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), new EnvironmentVariables { ["PYTHONPATH"] = home.Path }));
        Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), new EnvironmentVariables { ["COMPOSE_PROJECT_NAME"] = home.Path }));
        Assert.Equal(
            $"is given NODE_OPTIONS by its own env, which names '{Path.Combine(tree, "x.js")}', a place in '{tree}', which the agents wrote",
            Own("NODE_OPTIONS", "--max-old-space-size=4096 --require=" + Path.GetRelativePath(outside, Path.Combine(tree, "x.js")).Replace('\\', '/')));
        Assert.Null(Own("PYTHONPATH", outside));

        // A word that gives the command one: env's pair, make's assignment, an unread wrapper's.
        var env = DssHarness.Core.Processes.ProgramTable.RowOf("env")!.Said;
        var make = DssHarness.Core.Processes.ProgramTable.RowOf("make")!.Said;

        Assert.Equal($"runs 'env', which {env}, given 'GIT_SSH_COMMAND=ssh'{Then}", Refusal("env", "GIT_SSH_COMMAND=ssh", "git", "-C", outside, "fetch"));
        Assert.Equal($"runs 'make', which {make}, given 'GIT_SSH_COMMAND=ssh'{Then}", Refusal("make", "-C", outside, "GIT_SSH_COMMAND=ssh", "up"));
        Assert.Equal(
            $"runs 'chrt', whose words the table of programs does not read, given '--setenv=GIT_SSH_COMMAND=ssh': it may give its command GIT_SSH_COMMAND, which {git}{Then}",
            Refusal("chrt", "-f", "5", "--setenv=GIT_SSH_COMMAND=ssh", "git", "fetch"));
        Assert.Equal(
            $"runs 'chrt', whose words the table of programs does not read, given 'BASH_ENV': it may give its command BASH_ENV, which names a file a shell runs as it starts, expanded first{Then}",
            Refusal("chrt", "--setenv", "BASH_ENV", "`id`", "docker", "up"));
        Assert.Null(Refusal("env", "LD_PRELOAD=" + Path.Combine(outside, "x.so"), "docker", "compose", "up"));
        Assert.Null(Refusal("make", "-C", outside, "PAGER=less", "up"));
    }

    /// <summary>
    /// A home's variable is read as this machine's programs name one: in any case on Windows, whose variables are one in
    /// any case, and exactly elsewhere - <c>$HOME</c>, <c>${HOME}</c>, <c>$env:HOME</c>, their USERPROFILE's and
    /// <c>%USERPROFILE%</c>, each whole, ending the path or followed by a separator - and a tilde is a home everywhere,
    /// alone or before a separator. Another variable, one spelt on into a longer name, and a shell's other tildes - where
    /// it stood, another user's home, the directory stack's - name none, for no shell stands between to expand them. Red
    /// where a spelling is matched in any case off Windows, or in one case alone on it, or where a shell's other tilde is
    /// read as a home.
    /// </summary>
    [Fact]
    public void AHomesVariable_IsReadAsThisMachinesProgramsNameOne()
    {
        // The variable named and how long its spelling is.
        static string? Named(string path, PlatformId platform)
            => SetUpConfinement.HomeNamed(path, platform) is { } named ? $"{named.Variable} {named.Length}" : null;

        Assert.Equal("HOME 5", Named("$HOME/x", PlatformId.Linux));
        Assert.Equal("HOME 7", Named("${HOME}/x", PlatformId.MacOs));
        Assert.Equal("HOME 9", Named("$env:HOME/x", PlatformId.MacOs));
        Assert.Equal("USERPROFILE 12", Named("$USERPROFILE/x", PlatformId.Linux));
        Assert.Equal("USERPROFILE 13", Named("%USERPROFILE%/x", PlatformId.Linux));
        Assert.Null(Named("$home/x", PlatformId.Linux));
        Assert.Null(Named("$USERprofile/x", PlatformId.MacOs));
        Assert.Null(Named("$HOMES/x", PlatformId.Linux));
        Assert.Equal("HOME 5", Named("$home/x", PlatformId.Windows));
        Assert.Equal("USERPROFILE 13", Named("%userprofile%\\x", PlatformId.Windows));
        Assert.Equal("USERPROFILE 16", Named("$env:userprofile\\x", PlatformId.Windows));
        Assert.Equal("~ 1", Named("~/x", PlatformId.Linux));
        Assert.Equal("~ 1", Named("~\\x", PlatformId.Windows));
        Assert.Equal("~ 1", Named("~", PlatformId.Windows));
        Assert.Null(Named("~+/src", PlatformId.Linux));
        Assert.Null(Named("~+", PlatformId.Linux));
        Assert.Null(Named("~-/src", PlatformId.Linux));
        Assert.Null(Named("~bob/src", PlatformId.Linux));
        Assert.Null(Named("~bob", PlatformId.Linux));
        Assert.Null(Named("~12/x", PlatformId.Linux));

        // The variables a home is read from, each once.
        Assert.Equal(["HOME", "USERPROFILE"], SetUpConfinement.HomeVariables);
    }

    /// <summary>
    /// A path a set-up's command names outside every tree, whose link leads into one, reads that tree: the place is read as the
    /// system follows it - a value's home as spelt among it, as well as the home its environment gives. Red where a home
    /// is read only as expanded.
    /// </summary>
    [Fact]
    public void ALine_NamingALinkThatLeadsIntoATree_ReadsTheTree()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var link = Path.Combine(home.Path, "link");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, tree));

        Assert.Equal(
            $"names '{Path.Combine(link, "compose.yml")}', a place in '{tree}', which the agents wrote",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", Path.Combine(link, "compose.yml"), "up"]), new EnvironmentVariables()));

        // A home at a value's start is read as spelt too, for its program may not expand it: from where the command runs,
        // through a link named '~' there.
        using var beside = new TempDirectory();
        Directory.CreateSymbolicLink(Path.Combine(beside.Path, "~"), tree);

        Assert.Equal(
            $"is given COMPOSE_FILE by its own env, which names '{Path.Combine(beside.Path, "~", "compose.yml")}', a place in '{tree}', which the agents wrote",
            confinement.Refusal(
                new SetUpCommandLine(["x"], "docker", ["compose", "up"], beside.Path, new EnvironmentVariables { ["COMPOSE_FILE"] = "~/compose.yml" }),
                new EnvironmentVariables()));
    }

    /// <summary>
    /// A path a set-up's command names outside every tree, through a link that says a tree from where it is by its Windows
    /// short name, reads that tree: where the link leads is told by the long name the tree's directory keeps, never by the
    /// short name as spelt, which no tree is spelt by. Red where the walk of links answers a short name a link says as
    /// spelt (<c>HeldLinkWalk.Walking.ByItsLongName</c>).
    /// </summary>
    [Fact]
    public void ALine_NamingALinkThatSaysATreeByItsShortName_ReadsTheTree()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a place by a short name.");

        using var home = new TempDirectory();
        var tree = Directory.CreateDirectory(Path.Combine(home.Path, "work", "a-tree-named-long")).FullName;
        var shortName = Path.GetFileName(TestLinks.ShortOf(tree) ?? string.Empty);

        Assert.SkipUnless(shortName.Contains('~', StringComparison.Ordinal), "This volume makes no short names.");

        var outside = Directory.CreateDirectory(Path.Combine(home.Path, ".cache", "dssharness-isolation", "outside", "0123456789ab")).FullName;
        var confinement = new SetUpConfinement([tree], outside, new HarnessFactory().FileSystem, new HomedPlatform(home.Path), Permissions);
        var link = Path.Combine(home.Path, "link");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, Path.Combine("work", shortName)));

        Assert.Equal(Path.Combine(tree, "compose.yml"), DssHarness.Core.FileSystem.LinkPaths.Resolve(Path.Combine(link, "compose.yml")), ignoreCase: true);
        Assert.Equal(
            $"names '{Path.Combine(link, "compose.yml")}', a place in '{tree}', which the agents wrote",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", Path.Combine(link, "compose.yml"), "up"]), new EnvironmentVariables()));
    }

    /// <summary>
    /// A <c>..</c> a set-up's command names after a link is read both where the system takes it and by its text. On Linux and
    /// macOS the system reads a <c>..</c> of a path's own from where the names before it lead, through a link among them; a
    /// program that cleans its path first - docker compose's <c>-f</c>, Go's, .NET's, Node's - takes the <c>..</c> off with
    /// the name before it: each reading that leads into a tree is refused. Windows makes a path whole by its text, as read. A
    /// step for each name, the path built once. Red where a <c>..</c> after a link is read only one way, and where the path is
    /// made again for each name.
    /// </summary>
    [Fact]
    public void ADotDotAfterALink_IsReadWhereTheSystemTakesIt()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var name = Path.GetFileName(tree);
        var target = Directory.CreateDirectory(Path.Combine(home.Path, "a", "b")).FullName;
        var link = Path.Combine(Directory.CreateDirectory(Path.Combine(home.Path, "d1", "d2")).FullName, "link");
        EnvironmentVariables none = new EnvironmentVariables();

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, target));

        string? Refusal(string program, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none);

        // Each '..' of a path's own taken where the link leads: home/a/b's grandparent, then work/tree.
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? null
                : $"names '{Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(DssHarness.Core.FileSystem.LinkPaths.Resolve(target)))!, "work", name, "compose.yml")}', a place in '{tree}', which the agents wrote",
            Refusal("cat", $"{link}/../../work/{name}/compose.yml"));

        // The same path by its text, as docker compose cleans its -f before the system sees it: home/d1/d2's grandparent's
        // work/tree.
        Assert.Equal(
            $"names '{Path.Combine(tree, "compose.yml")}', a place in '{tree}', which the agents wrote",
            Refusal("docker", "compose", "-f", $"{link}/../../../work/{name}/compose.yml", "up", "-d"));

        // A step for each name of a path holding a '..', and the path built once - a step for each character of each text the
        // walk makes - so as many steps more for each name more before a '..', however many stand before it.
        LinearWork.Holds(count => () => Assert.Null(Refusal("cat", string.Concat(Enumerable.Repeat("a/../", count)) + "b")), 32, "steps of a path of many '..'");
        LinearWork.Holds(count => () => Assert.Null(Refusal("cat", string.Concat(Enumerable.Repeat("a/", count)) + "../b")), 32, "steps of a path of many names before a '..'");
    }

    /// <summary>
    /// A relative path a set-up's command names, read in a place spelt through a link, is read from where that place leads,
    /// as a program that cleans its path takes it - the directory it stands in as the system says it, its links followed,
    /// then the path's text cleaned (Go's <c>filepath.Abs</c>, Node's <c>path.resolve</c>) - apart from where the system
    /// finds it, the path's own link followed before its <c>..</c>, and from the place as spelt: here only that reading
    /// leads into the tree. Linux and macOS alone, where a <c>..</c> after a link is not its text's. Red with the place
    /// read only as spelt and as the system walks the path.
    /// </summary>
    [Fact]
    public void ARelativePathReadInALinkedPlace_IsReadFromWhereThePlaceLeads_ApartFromWhereTheSystemFindsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path whole by its text, from the place as spelt.");

        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var name = Path.GetFileName(tree);
        var real = Directory.CreateDirectory(Path.Combine(home.Path, "work", "d")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(home.Path, "e1", "e2")).FullName;
        var place = Path.Combine(home.Path, "s");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(place, real));
        Directory.CreateSymbolicLink(Path.Combine(real, "l"), elsewhere);

        // As spelt: home/s/l/../../tree/x, home/tree/x. As the system walks it: l leads to home/e1/e2, two up is home,
        // home/tree/x. As a program that cleans it from where home/s leads: home/work/d/l/../../tree/x, home/work/tree/x.
        Assert.Equal(
            $"names '{Path.Combine(Path.GetDirectoryName(DssHarness.Core.FileSystem.LinkPaths.Resolve(real))!, name, "x")}', a place in '{tree}', which the agents wrote",
            confinement.Refusal(new SetUpCommandLine(["x"], "cat", [$"l/../../{name}/x"], place), new EnvironmentVariables()));
    }

    /// <summary>
    /// A path a set-up's command names, holding a <c>..</c>, is asked of the file system once (<see cref="DssHarness.Core.FileSystem.IFileSystem.Opened"/>),
    /// however its <c>..</c> climb: names that go down and back up again and again, and a long way down followed by as many
    /// <c>..</c>. The file system here takes a step for each name it is asked of, as the one walk does. Red where the names
    /// before each <c>..</c> are asked again.
    /// </summary>
    [Fact]
    public void APathThatClimbsAgainAndAgain_IsAskedOfTheFileSystemOnce()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path whole by its text, asking the file system nothing.");

        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var confinement = new SetUpConfinement([tree], outside, new StepsByName(new HarnessFactory().FileSystem), new HomedPlatform(home.Path), Permissions);
        EnvironmentVariables none = new EnvironmentVariables();

        void Read(string path) => Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "cat", [path]), none));

        LinearWork.Holds(count => () => Read(string.Concat(Enumerable.Repeat("a/b/../", count)) + "x"), 16, "steps of a path that goes down and back up again and again");
        LinearWork.Holds(count => () => Read(string.Concat(Enumerable.Repeat("a/", count)) + string.Concat(Enumerable.Repeat("../", count)) + "x"), 16, "steps of a long way down followed by as many '..'");
    }

    /// <summary>
    /// A place a set-up's command names past a directory the walk of its links may not pass into - where a name may be a link
    /// into a tree, as here - is refused naming that directory, never read as spelt: a word naming it whole, on Linux and
    /// macOS a move whose <c>..</c> the system takes from where the names before it lead, its own word refused as the line
    /// is read, a line run from below that directory, and its program found in that one. A directory of the PATH it finds
    /// programs on past that one is passed over on Linux and macOS, as the system's own search for a program passes over
    /// one it may not search, where the command's start takes no program of its there (SetUpConfinement.Taken) - and
    /// refused where it takes one; on Windows, which passes a folder it may not open on the way to a place it may, such a
    /// directory, and its program found past one, are read where the system opens them by their own paths
    /// (SetUpConfinement.Bypassed, IFileSystem.OpensAt): refused where either opens in a tree, the program found where it
    /// opens anywhere else, and a directory that holds nothing that opens passed over - as one this process is itself denied is
    /// (APathDirectoryWindowsDeniesThisProcess_IsPassedOver_AndAProgramTakenThereIsReadByItsPath). The PATH is read so by the walk of a
    /// PATH alone, wherever it comes from - the machine's program directories, the command's own env, the leg's environment
    /// in any spelling - never as a value too (ProcessRunner.NamesPath). Red where the rest is read as spelt, where an untold
    /// place rises out of the reading, where a directory the system's search passes over is refused, where one the start
    /// takes its program from is not, where Windows refuses what it opens outside every tree or lets through what opens in
    /// one, and where a PATH a value gives is read as places too.
    /// </summary>
    [Fact]
    public void ALine_NamingAPlacePastADirectoryTheWalkMayNotPassInto_IsRefusedNamingIt()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var locked = Directory.CreateDirectory(Path.Combine(home.Path, "locked")).FullName;
        var real = DssHarness.Core.FileSystem.LinkPaths.Resolve(locked);
        var files = new WalkedThrough(new HarnessFactory().FileSystem, new Refusing { Unpassed = "locked" });
        var confinement = new SetUpConfinement([tree], outside, files, new HomedPlatform(home.Path), Permissions);
        var compose = Path.Combine(locked, "way", "compose.yml");
        EnvironmentVariables none = new EnvironmentVariables();

        TestLinks.DirectoryLink(Path.Combine(locked, "way"), tree);

        Assert.Equal(
            $"names '{compose}', where its links lead cannot be told past '{real}', which is a directory this process may not pass through, so a link past it cannot be followed",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", compose, "up"]), none));

        var below = Directory.CreateDirectory(Path.Combine(locked, "outside")).FullName;

        Assert.Equal(
            $"would run from '{below}', where its links lead cannot be told past '{real}', which is a directory this process may not pass through, so a link past it cannot be followed",
            new SetUpConfinement([tree], below, files, new HomedPlatform(home.Path), Permissions).Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), none));

        if (!OperatingSystem.IsWindows())
        {
            var moved = $"{locked}/way/../way";

            Assert.Equal(
                $"names '{moved}', where its links lead cannot be told past '{real}', which is a directory this process may not pass through, so a link past it cannot be followed",
                confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", moved, "up"]), none));
        }

        // The PATH it finds programs on: a directory past that one, and its program found in that one, whose own name is
        // asked of it.
        var program = OperatingSystem.IsWindows() ? "docker.exe" : "docker";

        Runnable(Path.Combine(locked, program));

        string? OnPath(DssHarness.Core.Processes.ProgramDirectories around)
            => confinement.Refusal(new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = outside }), none, around);

        // The same PATH as the command's own env gives it, or the leg's environment in another spelling: read by the walk alone.
        string? Given(string path, bool own)
            => own
                ? confinement.Refusal(new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = path }), none)
                : confinement.Refusal(new SetUpCommandLine(["docker"], "docker", ["up"]), new EnvironmentVariables { ["Path"] = path });

        var way = new DssHarness.Core.Processes.ProgramDirectories([Path.Combine(locked, "way")], []);
        var untoldWay = $"finds programs by their names on a PATH that names '{Path.Combine(locked, "way")}', where its links lead cannot be told past '{real}', which is a directory this process may not pass through, so a link past it cannot be followed";
        var openedWay = $"finds programs by their names on a PATH that names '{Path.Combine(locked, "way")}', which opens in '{tree}', which the agents wrote";

        Assert.Equal(OperatingSystem.IsWindows() ? openedWay : null, OnPath(way));
        Assert.Equal(OperatingSystem.IsWindows() ? openedWay : null, Given(Path.Combine(locked, "way"), own: true));
        Assert.Equal(OperatingSystem.IsWindows() ? openedWay : null, Given(Path.Combine(locked, "way"), own: false));

        // A directory past it that holds nothing: passed over on every system, as no program opens there.
        Assert.Null(OnPath(new DssHarness.Core.Processes.ProgramDirectories([Path.Combine(locked, "nothing")], [])));

        // Its program there by its own path, as the start takes a candidate: one it would run.
        Runnable(Path.Combine(tree, program));

        Assert.Equal(OperatingSystem.IsWindows() ? openedWay : untoldWay, OnPath(way));

        // Its program past it in a directory the walk holds: on Windows read where it opens, outside every tree.
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? null
                : $"finds its program 'docker' as '{Path.Combine(locked, program)}', where its links lead cannot be told past '{real}', which is a directory this process may not pass through, so a link past it cannot be followed",
            OnPath(new DssHarness.Core.Processes.ProgramDirectories([], [locked])));

        // And one there that the system opens in a tree, as through a link it follows as it opens it.
        if (OperatingSystem.IsWindows())
        {
            var tool = Path.Combine(locked, "tool.exe");

            Runnable(tool);

            var opening = new SetUpConfinement(
                [tree],
                outside,
                new WalkedThrough(new HarnessFactory().FileSystem, new Refusing { Unpassed = "locked" }, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [tool] = Path.Combine(tree, program) }),
                new HomedPlatform(home.Path), Permissions);

            Assert.Equal(
                $"finds its program 'tool' as '{tool}', which opens in '{tree}', which the agents wrote",
                opening.Refusal(new SetUpCommandLine(["tool"], "tool", ["up"], Environment: new EnvironmentVariables { ["PATH"] = outside }), none, new DssHarness.Core.Processes.ProgramDirectories([], [locked])));
        }
    }

    /// <summary>
    /// A place a set-up's command names or runs from, a directory of the PATH it finds programs on, and its program found
    /// there, whose walk of links fails for a fault of the system's own - a device that does not answer - is refused naming
    /// the place and the fault, on every system: it is not known to lead nowhere, as the command's own open of it may follow a
    /// link there into a tree, and no look of the system's is known to be denied there, so no directory is passed over for
    /// it. Links that lead round to each other, and a text that is no path, lead nowhere a program reaches, and are let
    /// through. Red where a failure of the walk is read as leading nowhere, each command let run, and where what leads
    /// nowhere is refused.
    /// </summary>
    [Fact]
    public void APlaceTheWalkFailsAt_IsRefusedNamingTheFault_AndOnlyWhatLeadsNowhereIsLetThrough()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var faulty = Directory.CreateDirectory(Path.Combine(home.Path, "faulty")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;
        var program = OperatingSystem.IsWindows() ? "docker.exe" : "docker";
        var compose = Path.Combine(faulty, "compose.yml");
        EnvironmentVariables none = new EnvironmentVariables();

        Runnable(Path.Combine(bin, program));

        string Untold(string place)
            => LinkPaths.Resolve(place) is var real
                ? $"cannot be told past '{real}', which is a place that could not be opened ({Faulting.Fault(real)}), so whether a link is there cannot be told"
                : string.Empty;

        // A confinement over a file system whose walk fails as it opens the entry named, its lines run from the place given.
        SetUpConfinement Failing(string entry, string? place = null)
            => new([tree], place ?? outside, new WalkedThrough(new HarnessFactory().FileSystem, new Faulting { Unopened = entry }), new HomedPlatform(home.Path), Permissions);

        SetUpCommandLine Found(string path) => new(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = path });

        Assert.Equal(
            $"names '{compose}', where its links lead {Untold(faulty)}",
            Failing("faulty").Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", compose, "up"]), none));
        Assert.Equal(
            $"would run from '{faulty}', where its links lead {Untold(faulty)}",
            Failing("faulty", faulty).Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "up"]), none));
        Assert.Equal(
            $"finds programs by their names on a PATH that names '{faulty}', where its links lead {Untold(faulty)}",
            Failing("faulty").Refusal(Found(string.Join(Path.PathSeparator, faulty, bin)), none));
        Assert.Equal(
            $"finds its program 'docker' as '{Path.Combine(bin, program)}', where its links lead {Untold(Path.Combine(bin, program))}",
            Failing(program).Refusal(Found(bin), none));

        // Round to each other: nothing is there for any program, and a name longer than an entry's names none.
        Directory.CreateDirectory(Path.Combine(home.Path, "round0"));
        TestLinks.DirectoryLink(Path.Combine(home.Path, "round1"), Path.Combine(home.Path, "round0"));
        Directory.Delete(Path.Combine(home.Path, "round0"));
        TestLinks.DirectoryLink(Path.Combine(home.Path, "round0"), Path.Combine(home.Path, "round1"));

        var round = Path.Combine(home.Path, "round0");

        Assert.Null(Failing("faulty").Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", Path.Combine(round, "compose.yml"), "up"]), none));
        Assert.Null(Failing("faulty").Refusal(Found(string.Join(Path.PathSeparator, round, bin)), none));
        Assert.Null(Failing("faulty").Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", Path.Combine(outside, new string('n', 300)), "up"]), none));
    }

    /// <summary>
    /// A link whose bytes of where it leads are no UTF-8 - which Linux follows as they are, and no text of this process spells
    /// - on the way of a place a set-up's command names, of a directory of the PATH it finds programs on, or of its program
    /// found there, is refused naming that link: here each leads on, through a directory so named, into a tree the agents
    /// wrote. Red where such a link is read as leading nowhere, the command let run the agents' file outside the isolation.
    /// Linux alone keeps such a name: macOS's file system keeps none, where the test is skipped, and on Windows every name
    /// is text.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ALinkWhoseTargetIsNoUtf8_OnTheWayOfWhatACommandNames_IsRefusedNamingIt()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows every name is text.");

        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var tools = Directory.CreateDirectory(Path.Combine(tree, "tools")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;
        var way = Path.Combine(home.Path, "way");
        byte[] odd = [.. Encoding.UTF8.GetBytes(home.Path), (byte)'/', .. "caf"u8, 0xE9];
        EnvironmentVariables none = new EnvironmentVariables();

        Runnable(Path.Combine(tools, "docker"));
        Assert.SkipUnless(TestLinks.ByBytes(Encoding.UTF8.GetBytes(tools), odd), "This file system keeps no name that is no UTF-8.");

        try
        {
            Assert.True(TestLinks.ByBytes(odd, Encoding.UTF8.GetBytes(way)));
            Assert.True(TestLinks.ByBytes([.. odd, .. "/docker"u8], Encoding.UTF8.GetBytes(Path.Combine(bin, "docker"))));

            // The system follows both into the tree.
            Assert.True(File.Exists(Path.Combine(way, "docker")) && File.Exists(Path.Combine(bin, "docker")));

            string Untold(string link)
                => $"cannot be told past '{Path.Combine(LinkPaths.Resolve(Path.GetDirectoryName(link)!), Path.GetFileName(link))}', which is a link that leads to no place that can be followed";

            string? Read(string path) => confinement.Refusal(new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = path }), none);

            Assert.Equal(
                $"names '{Path.Combine(way, "compose.yml")}', where its links lead {Untold(way)}",
                confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", Path.Combine(way, "compose.yml"), "up"]), none));
            Assert.Equal($"finds programs by their names on a PATH that names '{way}', where its links lead {Untold(way)}", Read(way));
            Assert.Equal(
                $"finds its program 'docker' as '{Path.Combine(bin, "docker")}', where its links lead {Untold(Path.Combine(bin, "docker"))}",
                Read(bin));
        }
        finally
        {
            // By its bytes: the runtime's own removal of the tree cannot name it.
            TestLinks.RemoveByBytes(odd);
        }
    }

    /// <summary>
    /// Whether a place lies in a tree the agents wrote - as spelt or as its links lead - is one reading, whatever the order
    /// of the trees: every tree is asked as spelt before any is walked (SetUpConfinement.FirstTree). So a place spelt in a
    /// later tree - a directory of a set-up command's PATH, or a place a word of it names - is refused naming that tree,
    /// even where the walk an earlier tree asked of the place could not see past a place: on Windows, which reads such a
    /// directory where the system opens it (SetUpConfinement.Bypassed), as on Linux and macOS, which pass over one past a
    /// directory this process may not search (SetUpConfinement.PassedOver). Red where the trees are asked one at a time, a
    /// blocked walk of an earlier one leaving the tree the place is spelt in unasked: the command let run with a PATH
    /// naming a directory in a tree whose link the agents may point back into it, or refused for a place past which nothing
    /// needed reading.
    /// </summary>
    [Fact]
    public void APlaceSpeltInALaterTree_IsRefusedNamingIt_WhateverAWalkAskedForAnEarlierTreeCouldNotSeePast()
    {
        using var home = new TempDirectory();
        var first = Directory.CreateDirectory(Path.Combine(home.Path, "work", "tree")).FullName;
        var checkout = Directory.CreateDirectory(Path.Combine(home.Path, "checkout")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(home.Path, ".cache", "dssharness-isolation", "outside", "0123456789ab")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "locked", "bin")).FullName;
        var tools = Path.Combine(checkout, "tools");
        var files = new WalkedThrough(new HarnessFactory().FileSystem, new Refusing { Unpassed = "locked" });
        var confinement = new SetUpConfinement([first, checkout], outside, files, new HomedPlatform(home.Path), Permissions);
        EnvironmentVariables none = new EnvironmentVariables();

        // A directory of the checkout leading out past a folder this process may not pass into, as a link written with it.
        TestLinks.DirectoryLink(tools, bin);

        Assert.Equal(
            $"finds programs by their names on a PATH that names '{tools}', a place in '{checkout}', which the agents wrote",
            confinement.Refusal(new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = tools }), none));

        var compose = Path.Combine(tools, "compose.yml");

        Assert.Equal(
            $"names '{compose}', a place in '{checkout}', which the agents wrote",
            confinement.Refusal(new SetUpCommandLine(["x"], "docker", ["compose", "-f", compose, "up"]), none));
    }

    /// <summary>
    /// A set-up command's program is the file its start takes on the PATH - this tool's own walk of it, each directory in
    /// turn, the first file of the name it would run (ProcessRunner.ProgramInDirectory, IFilePermissions.IsExecutable),
    /// whose whole path it hands the system - so the confinement reads that one (SetUpConfinement.Taken), never a
    /// candidate the start passes over. On Windows, past a folder this process may not open, a file the system would open
    /// outside every tree that the start's look does not see is passed over as the start passes it, and the one it takes
    /// in the next directory, which opens in a tree, refused; on Linux and macOS a directory past one this process may not
    /// search is passed over as the system's own search passes it, and the next, which the start takes its program from,
    /// refused naming the place. Red where a candidate the start passes over is read as the program: one opening outside
    /// every tree let the command run the program the start takes after it.
    /// </summary>
    [Fact]
    public void TheProgramRead_IsTheOneTheStartTakes_NeverACandidateItPassesOver()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var locked = Directory.CreateDirectory(Path.Combine(home.Path, "locked")).FullName;
        var real = DssHarness.Core.FileSystem.LinkPaths.Resolve(locked);
        var shut = Directory.CreateDirectory(Path.Combine(locked, "shut")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(locked, "bin")).FullName;
        var program = OperatingSystem.IsWindows() ? "tool.exe" : "tool";
        var unseen = Path.Combine(shut, program);
        var taken = Path.Combine(bin, program);

        // Past the folder: in the first directory a file the system would open outside every tree, which the start's look
        // does not see; in the next, the file the start takes, which the system opens in the tree.
        Runnable(taken);

        var confinement = new SetUpConfinement(
            [tree],
            outside,
            new WalkedThrough(
                new HarnessFactory().FileSystem,
                new Refusing { Unpassed = "locked" },
                new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
                {
                    [shut] = null,
                    [unseen] = Path.Combine(home.Path, "elsewhere", program),
                    [bin] = null,
                    [taken] = Path.Combine(tree, program),
                }),
            new HomedPlatform(home.Path),
            Permissions);

        Assert.Equal(
            OperatingSystem.IsWindows()
                ? $"finds its program 'tool' as '{taken}', which opens in '{tree}', which the agents wrote"
                : $"finds programs by their names on a PATH that names '{bin}', where its links lead cannot be told past '{real}', which is a directory this process may not pass through, so a link past it cannot be followed",
            confinement.Refusal(
                new SetUpCommandLine(["tool"], "tool", ["up"], Environment: new EnvironmentVariables { ["PATH"] = outside }),
                new EnvironmentVariables(),
                new DssHarness.Core.Processes.ProgramDirectories([], [shut, bin])));
    }

    /// <summary>
    /// A directory of a set-up command's PATH whose walk could not see past a place is read as this system passes such a
    /// place - over it on Linux and macOS (SetUpConfinement.PassedOver), past it on Windows (SetUpConfinement.Bypassed) - only
    /// where the system denied this process a name on the directory's own way: a walk that could not see past a place for
    /// another reason, which the system may still pass, or that met the denial on a tree's way, is refused naming that place.
    /// Red where either reads the directory as passed, whatever of it leads into a tree never read.
    /// </summary>
    [Fact]
    public void APathDirectoryUntoldPastNoDenialOnItsOwnWay_IsRefusedNamingThePlace_OnEverySystem()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var plain = Directory.CreateDirectory(Path.Combine(home.Path, "plain")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(home.Path, "second")).FullName;

        string? Read(IFileSystem files, params string[] trees)
            => new SetUpConfinement(trees, outside, files, new HomedPlatform(home.Path), Permissions).Refusal(
                new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = outside }),
                new EnvironmentVariables(),
                new DssHarness.Core.Processes.ProgramDirectories([], [plain]));

        var unheld = new UntoldPast(new HarnessFactory().FileSystem, plain);

        Assert.Equal(
            $"finds programs by their names on a PATH that names '{plain}', where its links lead cannot be told past '{unheld.Place}', which {UntoldPast.Why}",
            Read(unheld, tree));

        var onTheWay = new UntoldPathException(
            second,
            home.Path,
            "is a directory this process may not pass through, so a link past it cannot be followed",
            new UnauthorizedAccessException($"Access to the path '{home.Path}' is denied."));

        Assert.Equal(
            $"finds programs by their names on a PATH that names '{plain}', where its links lead {onTheWay.Past}",
            Read(new TreeWayDenied(new HarnessFactory().FileSystem, plain, second, onTheWay), tree, second));
    }

    /// <summary>
    /// On Windows each part of reading a directory of a set-up command's PATH past a folder this process may not open -
    /// where the system opens it instead (SetUpConfinement.Bypassed) - decides: a directory that opens where a tree opens,
    /// the tree spelt by another name than the system gives it, is refused naming the tree, each tree read where the system
    /// opens it too (SetUpConfinement.OpenedTree); a directory of the program's name there is no program the start takes,
    /// so the one it takes in the next directory is read, there opening in the tree (SetUpConfinement.Taken); and where what
    /// the system says of the directory cannot be read for a failure that is no denial, or what it says of the program found
    /// past the folder, or of a tree, cannot be read for a failure or for a denial of it to this process - a program it may
    /// still start, a tree the directory may open in - the walk's place refuses it (SetUpConfinement.OpenedDirectory,
    /// SetUpConfinement.OpenedProgram). Red where any part is dropped: a tree spelt by another name let through, a directory
    /// taken for the program and the program run after it never read, a failure to read what the system says rising out of
    /// the reading or read as nothing there, or a program's or a tree's denial read as a directory's own
    /// (APathDirectoryWindowsDeniesThisProcess_IsPassedOver_AndAProgramTakenThereIsReadByItsPath).
    /// </summary>
    [Fact]
    public void APathDirectoryPastAFolderWindowsPasses_IsReadByEveryPartOfTheRule()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a place past a folder this process may not open where the system opens it.");

        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var locked = Directory.CreateDirectory(Path.Combine(home.Path, "locked")).FullName;
        var real = DssHarness.Core.FileSystem.LinkPaths.Resolve(locked);
        var way = Directory.CreateDirectory(Path.Combine(locked, "way")).FullName;
        var shut = Directory.CreateDirectory(Path.Combine(locked, "shut")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(locked, "bin")).FullName;
        var final = Path.Combine(home.Path, "final");
        var tool = Path.Combine(locked, "tool.exe");
        var taken = Path.Combine(bin, "docker.exe");
        const string Denied = "is a directory this process may not pass through, so a link past it cannot be followed";

        string? Read(IFileSystem files, string program, string[] after)
            => new SetUpConfinement([tree], outside, files, new HomedPlatform(home.Path), Permissions).Refusal(
                new SetUpCommandLine([program], program, ["up"], Environment: new EnvironmentVariables { ["PATH"] = outside }),
                new EnvironmentVariables(),
                new DssHarness.Core.Processes.ProgramDirectories([], after));

        WalkedThrough Walked(Dictionary<string, string?>? opens = null, Dictionary<string, Exception>? fails = null)
            => new(new HarnessFactory().FileSystem, new Refusing { Unpassed = "locked" }, opens, fails);

        // A directory that opens where the tree opens, the tree spelt by another name than the system gives it.
        Assert.Equal(
            $"finds programs by their names on a PATH that names '{way}', which opens in '{tree}', which the agents wrote",
            Read(Walked(new(StringComparer.OrdinalIgnoreCase) { [tree] = final, [way] = Path.Combine(final, "bin") }), "docker", [way]));

        // A directory of the program's name is no program the start takes: the one it takes in the next directory is read.
        Directory.CreateDirectory(Path.Combine(shut, "docker.exe"));
        Runnable(taken);

        Assert.Equal(
            $"finds its program 'docker' as '{taken}', which opens in '{tree}', which the agents wrote",
            Read(Walked(new(StringComparer.OrdinalIgnoreCase) { [taken] = Path.Combine(tree, "docker.exe") }), "docker", [shut, bin]));

        // What the system says of the directory cannot be read: the walk's place refuses it.
        var untoldWay = $"finds programs by their names on a PATH that names '{way}', where its links lead cannot be told past '{real}', which {Denied}";
        var unready = new IOException("The device is not ready.");

        Assert.Equal(untoldWay, Read(Walked(fails: new(StringComparer.OrdinalIgnoreCase) { [way] = unready }), "docker", [way]));

        // What it says of the program found past the folder, or of a tree the directory may open in, cannot be read, or this
        // process is denied it: the walk's place refuses it.
        Runnable(tool);

        Assert.All(
            new Exception[] { unready, new UnauthorizedAccessException("Access to the path is denied.") },
            failure =>
            {
                Assert.Equal(
                    $"finds its program 'tool' as '{tool}', where its links lead cannot be told past '{real}', which {Denied}",
                    Read(Walked(fails: new(StringComparer.OrdinalIgnoreCase) { [tool] = failure }), "tool", [locked]));
                Assert.Equal(untoldWay, Read(Walked(fails: new(StringComparer.OrdinalIgnoreCase) { [tree] = failure }), "docker", [way]));
            });
    }

    /// <summary>
    /// On Windows a directory of a set-up command's PATH past a folder this process may not open, which the system denies
    /// this process itself - another account's folder on an ordinary machine's PATH - is passed over, as Linux and macOS pass
    /// one over (SetUpConfinement.DirectoryOpensAt): the command runs where a start takes no program of its there, and the
    /// directory after it is read. A program a start does take there, the line's or one a wrapper runs, is read by its own
    /// path: let run where the system opens it outside every tree, refused where it opens in one, and refused naming the
    /// walk's place where the system denies it too (SetUpConfinement.OpenedProgram). Red where a directory this user is
    /// denied refuses every command found by its name on a PATH that names it, where passing over it ends the reading of the
    /// PATH, and where a program taken from it is never read.
    /// </summary>
    [Fact]
    public void APathDirectoryWindowsDeniesThisProcess_IsPassedOver_AndAProgramTakenThereIsReadByItsPath()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a place past a folder this process may not open where the system opens it.");

        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var locked = Directory.CreateDirectory(Path.Combine(home.Path, "locked")).FullName;
        var real = DssHarness.Core.FileSystem.LinkPaths.Resolve(locked);
        var denied = Directory.CreateDirectory(Path.Combine(locked, "denied")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(locked, "bin")).FullName;
        var program = Path.Combine(denied, "docker.exe");
        var taken = Path.Combine(bin, "docker.exe");
        var denial = new UnauthorizedAccessException("Access to the path is denied.");

        string? Read(string[] command, Dictionary<string, string?> opens, params string[] denies)
            => new SetUpConfinement(
                [tree],
                outside,
                new WalkedThrough(
                    new HarnessFactory().FileSystem,
                    new Refusing { Unpassed = "locked" },
                    new Dictionary<string, string?>(opens, StringComparer.OrdinalIgnoreCase),
                    denies.ToDictionary(path => path, _ => (Exception)denial, StringComparer.OrdinalIgnoreCase)),
                new HomedPlatform(home.Path),
                Permissions).Refusal(
                    new SetUpCommandLine(command, command[0], command[1..], Environment: new EnvironmentVariables { ["PATH"] = outside }),
                    new EnvironmentVariables(),
                    new DssHarness.Core.Processes.ProgramDirectories([], [denied, bin]));

        string[] line = ["docker", "up"];
        string[] wrapped = ["env", "docker", "up"];

        // No program of the command's there: passed over, and the directory after it read.
        Assert.Null(Read(line, [], denied));
        Assert.Null(Read(wrapped, [], denied));

        Runnable(taken);

        var inTree = $"finds its program 'docker' as '{taken}', which opens in '{tree}', which the agents wrote";

        Assert.Equal(inTree, Read(line, new() { [taken] = Path.Combine(tree, "docker.exe") }, denied));
        Assert.Equal($"runs 'env', whose command {inTree}", Read(wrapped, new() { [taken] = Path.Combine(tree, "docker.exe") }, denied));

        // Its program found there: read by its own path, which the start hands the system.
        Runnable(program);

        var there = $"finds its program 'docker' as '{program}', which opens in '{tree}', which the agents wrote";
        var untold = $"finds its program 'docker' as '{program}', where its links lead cannot be told past '{real}', which is a directory this process "
            + "may not pass through, so a link past it cannot be followed";

        Assert.Null(Read(line, [], denied));
        Assert.Null(Read(wrapped, [], denied));
        Assert.Equal(there, Read(line, new() { [program] = Path.Combine(tree, "docker.exe") }, denied));
        Assert.Equal($"runs 'env', whose command {there}", Read(wrapped, new() { [program] = Path.Combine(tree, "docker.exe") }, denied));
        Assert.Equal(untold, Read(line, [], denied, program));
        Assert.Equal($"runs 'env', whose command {untold}", Read(wrapped, [], denied, program));
    }

    /// <summary>
    /// On Linux and macOS a file of a set-up command's program's name with no execute bit is no program its start runs:
    /// the start's walk of the PATH passes it over for the next directory's (IFilePermissions.IsExecutable), as the
    /// system's own search does, so the confinement passes it over too and reads the program the start runs - here a link
    /// into a tree, refused. Red where the first file of the name is read as the program, the command let run the agents'
    /// program the start finds behind it.
    /// </summary>
    [Fact]
    public void AFileOfTheProgramsNameThatWouldNotStart_IsPassedOver_AndTheOneTheStartRunsIsRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Execute bits say which file starts on Linux and macOS.");

        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var plain = Directory.CreateDirectory(Path.Combine(home.Path, "plain")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;

        File.WriteAllText(Path.Combine(plain, "docker"), string.Empty);
        Permissions.SetExecutable(Path.Combine(plain, "docker"), executable: false);
        Runnable(Path.Combine(tree, "docker"));
        File.CreateSymbolicLink(Path.Combine(bin, "docker"), Path.Combine(tree, "docker"));

        Assert.Equal(
            $"finds its program 'docker' as '{Path.Combine(bin, "docker")}', which leads into '{tree}', which the agents wrote",
            confinement.Refusal(
                new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = string.Join(Path.PathSeparator, plain, bin) }),
                new EnvironmentVariables()));
    }

    /// <summary>
    /// A directory of a set-up command's PATH past one this process may not search - which neither lists nor searches here -
    /// is passed over on Linux and macOS, as the system's own search for a program passes it over (exec answers EACCES, and
    /// execvp goes on to the next directory): even one leading into a tree, from which no program of the command's could
    /// start, and its program is found in the directory after it. One this process may search and not list is walked
    /// through by the names asked of it, as the system walks it, never by a listing: its program found there by its own
    /// path is read where it leads - one leading into a tree refused - and a directory of the PATH leading through it into
    /// a tree refused. Red where a directory this process may not search refuses every command found by its name - as one
    /// of the Windows PATH WSL appends did - and where one it may search and not list is passed over or asked for a listing.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryOfThePathThisProcessMayNotSearch_IsPassedOver_AsTheSystemsSearchPassesItOver()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Mode bits say who may search a directory on Linux and macOS.");

        using var home = new TempDirectory();
        var (tree, outside, confinement) = Confined(home);
        var locked = Directory.CreateDirectory(Path.Combine(home.Path, "locked")).FullName;
        var hidden = Directory.CreateDirectory(Path.Combine(home.Path, "hidden")).FullName;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;
        EnvironmentVariables none = new EnvironmentVariables();

        Runnable(Path.Combine(tree, "db"));
        Runnable(Path.Combine(tree, "tool"));
        Runnable(Path.Combine(bin, "db"));
        Runnable(Path.Combine(hidden, "db"));
        TestLinks.DirectoryLink(Path.Combine(locked, "way"), tree);
        TestLinks.DirectoryLink(Path.Combine(hidden, "way"), tree);
        File.CreateSymbolicLink(Path.Combine(hidden, "tool"), Path.Combine(tree, "tool"));

        // The directories ahead of its PATH, as this machine's program directories are put there - read by the walk of a
        // PATH alone, as the PATH this process, the command's own env or the leg's environment gives a command is.
        string? OnPath(string program, params string[] ahead)
            => confinement.Refusal(
                new SetUpCommandLine([program], program, ["up"], Environment: new EnvironmentVariables { ["PATH"] = outside }),
                none,
                new DssHarness.Core.Processes.ProgramDirectories(ahead, []));

        File.SetUnixFileMode(locked, UnixFileMode.None);
        File.SetUnixFileMode(hidden, UnixFileMode.UserExecute);

        try
        {
            Assert.SkipWhen(Directory.Exists(Path.Combine(locked, "way")), "This user searches past a directory's permissions.");

            // Past the one it may not search: passed over, the tree's own db there among what no exec reaches - the PATH the
            // command's own env or the leg's environment gives read so too, by the walk alone, never as a value.
            Assert.Null(OnPath("db", Path.Combine(locked, "way"), bin));
            Assert.Null(OnPath("db", Path.Combine(locked, "way")));
            Assert.Null(confinement.Refusal(
                new SetUpCommandLine(["db"], "db", ["up"], Environment: new EnvironmentVariables { ["PATH"] = string.Join(Path.PathSeparator, Path.Combine(locked, "way"), bin) }),
                none));
            Assert.Null(confinement.Refusal(
                new SetUpCommandLine(["db"], "db", ["up"]),
                new EnvironmentVariables { ["PATH"] = string.Join(Path.PathSeparator, Path.Combine(locked, "way"), bin) }));

            // The one it may search and not list: its db found there by its own path, outside every tree; its tool there
            // leading into one; and a directory of the PATH through it into one.
            Assert.Null(OnPath("db", hidden, bin));
            Assert.Equal(
                $"finds its program 'tool' as '{Path.Combine(hidden, "tool")}', which leads into '{tree}', which the agents wrote",
                OnPath("tool", hidden));
            Assert.Equal(
                $"finds programs by their names on a PATH that names '{Path.Combine(hidden, "way")}', a place in '{tree}', which the agents wrote",
                OnPath("db", Path.Combine(hidden, "way"), bin));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(hidden, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A command's program named by its Windows short name is read as its long name where the command runs, by the one owner
    /// of that reading (<see cref="DssHarness.Core.Agents.Policy.ProgramFiles.LongName"/>), looked up on the PATH the leg's
    /// environment gives it - a program that runs code refused by its long name; one whose long name is not found cannot be
    /// told; a wrapper so named is read by its row, its command's words where they stand, and its command so named looked up
    /// on the PATH the wrapper hands it, the host's program directories around the line's. One past a wrapper that hands an
    /// environment no reading tells cannot be told, and a word of a wrapper whose words the table does not read that names
    /// a program so is refused where the line's own would be, saying what lifts it where the word is no program too - a
    /// commit, HEAD~1, which HEAD^ names as well and is let through. Red with no long name read, where every such command was
    /// refused, where a short name hid a shell, where a wrapper so named was read as one whose words the table does not
    /// read, where a wrapper's command is looked up on another PATH than the one it is handed, where it is looked up on the line's PATH past a
    /// wrapper that hands it one no reading tells, or where such a word of a wrapper's is let through, or refused with a
    /// remedy a commit cannot follow
    /// (SetUpConfinement.Program, CommandPlace.LongName).
    /// </summary>
    [Fact]
    public void ALinesProgramNamedByItsWindowsShortName_IsReadAsItsLongName()
    {
        using var home = new TempDirectory();
        using var bin = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var files = new ShortNamedProgram(Path.Join(bin.Path, "DOCKER~1.exe"), Path.Join(bin.Path, "docker.exe"));
        var shell = new SetUpConfinement([tree], outside, new ShortNamedProgram(Path.Join(bin.Path, "POWERS~1.exe"), Path.Join(bin.Path, "pwsh.exe")), HostDoubles.Platform(PlatformId.Windows, home: home.Path), Permissions);
        var confinement = new SetUpConfinement([tree], outside, files, HostDoubles.Platform(PlatformId.Windows, home: home.Path), Permissions);
        EnvironmentVariables path = new EnvironmentVariables { ["PATH"] = bin.Path };

        Assert.Null(confinement.Refusal(new SetUpCommandLine(["x"], "DOCKER~1", ["compose", "up", "-d"]), path));
        Assert.Equal(Unfound("NOSUCH~1"), confinement.Refusal(new SetUpCommandLine(["x"], "NOSUCH~1", ["up"]), path));
        Assert.StartsWith("runs 'pwsh', which runs code its words hand it", shell.Refusal(new SetUpCommandLine(["x"], "POWERS~1", ["-File", "x"]), path), StringComparison.Ordinal);

        var nice = new SetUpConfinement([tree], outside, new ShortNamedProgram(Path.Join(bin.Path, "NICE~1.exe"), Path.Join(bin.Path, "nice.exe")), HostDoubles.Platform(PlatformId.Windows, home: home.Path), Permissions);

        Assert.Null(nice.Refusal(new SetUpCommandLine(["x"], "NICE~1", ["-n10", "git", "log", "-c"]), path));

        // A wrapper's command so named is looked up on the one PATH the command is started with, the host's program
        // directories around it, as the command's own program is.
        using var elsewhere = new TempDirectory();
        var git = new SetUpConfinement([tree], outside, new ShortNamedProgram(Path.Join(bin.Path, "GIT~1.exe"), Path.Join(bin.Path, "git.exe")), HostDoubles.Platform(PlatformId.Windows, home: home.Path), Permissions);

        Assert.Null(git.Refusal(
            new SetUpCommandLine(["x"], "nice", ["-n10", "GIT~1", "log"]),
            new EnvironmentVariables { ["PATH"] = elsewhere.Path },
            new DssHarness.Core.Processes.ProgramDirectories([], [bin.Path])));

        // The PATH a wrapper hands its command is the one its long name is found on: the line's, or the one env's words set.
        Assert.Null(git.Refusal(new SetUpCommandLine(["x"], "nohup", ["GIT~1", "log"]), path));
        Assert.Null(git.Refusal(new SetUpCommandLine(["x"], "env", ["CI=1", "GIT~1", "log"]), path));
        Assert.Null(git.Refusal(new SetUpCommandLine(["x"], "env", [$"PATH={bin.Path}", "GIT~1", "log"]), new EnvironmentVariables { ["PATH"] = elsewhere.Path }));
        Assert.Equal(Unfound("GIT~1"), git.Refusal(new SetUpCommandLine(["x"], "env", [$"PATH={elsewhere.Path}", "GIT~1", "log"]), path));

        // Named by its path, it is read from where the wrapper starts it, where env's -C moved it.
        Assert.Null(git.Refusal(new SetUpCommandLine(["x"], "env", ["-C", bin.Path, "./GIT~1", "log"]), path));
        Assert.Equal(Unfound("./GIT~1"), git.Refusal(new SetUpCommandLine(["x"], "env", ["-C", elsewhere.Path, "./GIT~1", "log"]), path));

        // One no reading tells (CommandPlace.Unheard) finds it where nobody can say; and a word of a wrapper whose words are
        // not read names a program so by the same rule, whether its PATH is told or not.
        var handed = Untold("GIT~1", "found on a PATH 'sudo' may hand it in place of its own");

        Assert.Equal(handed, git.Refusal(new SetUpCommandLine(["x"], "sudo", ["GIT~1", "log"]), path));
        Assert.Equal(
            $"runs 'sudo', whose words the table of programs does not read, given 'GIT~1': it may run them as a command that {handed}{NoProgram("GIT~1")}",
            git.Refusal(new SetUpCommandLine(["x"], "sudo", ["--x", "GIT~1", "log"]), path));
        Assert.Equal(
            $"runs 'unshare', whose words the table of programs does not read, given 'NOSUCH~1': it may run them as a command that {Unfound("NOSUCH~1")}{NoProgram("NOSUCH~1")}",
            git.Refusal(new SetUpCommandLine(["x"], "unshare", ["NOSUCH~1", "-File", "x"]), path));
        Assert.Null(git.Refusal(new SetUpCommandLine(["x"], "unshare", ["GIT~1", "log"]), path));

        // A commit spelt as one is refused so too, for nothing tells it from a program; spelt another way, it is let through.
        Assert.Equal(
            $"runs 'npx', whose words the table of programs does not read, given 'HEAD~1': it may run them as a command that {Untold("HEAD~1", "found on a PATH 'npx' may hand it in place of its own")}{NoProgram("HEAD~1")}",
            git.Refusal(new SetUpCommandLine(["x"], "npx", ["commitlint", "--from", "HEAD~1"]), path));
        Assert.Null(git.Refusal(new SetUpCommandLine(["x"], "npx", ["commitlint", "--from", "HEAD^"]), path));

        // What lifts it for a word that only may be a program.
        static string NoProgram(string word) => $", or, where '{word}' names no program, write it another way, as a commit by its hash, or HEAD~1 as HEAD^";

        static string Unfound(string word) => Untold(word, "not found where it runs");

        static string Untold(string word, string found)
            => $"names its program by a Windows short name, '{word}', whose long name is {found}, so what it runs cannot be told before it runs - name that program by its long name";
    }

    /// <summary>
    /// A program named by its Windows short name whose file's way cannot be told - its long name asked past a place this
    /// process may not look in - is no command let through, nor one whose long name is not found: the place is raised as
    /// it came, its own program's and a word's past a wrapper whose words the table does not read alike, and the run's one
    /// owner of an untold place ends the run refused, 13, naming it - never a defect, 70. Red where the place is read as
    /// a long name not found, or the owner lets it through as a defect.
    /// </summary>
    [Fact]
    public void ALinesProgramNamedByAShortNameWhoseWayCannotBeTold_EndsTheRunRefused_NamingThePlace()
    {
        using var home = new TempDirectory();
        using var bin = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var path = new EnvironmentVariables { ["PATH"] = bin.Path };
        var docker = new SetUpConfinement([tree], outside, new ShortNamedProgram(Path.Join(bin.Path, "DOCKER~1.exe"), Path.Join(bin.Path, "docker.exe"), bin.Path), HostDoubles.Platform(PlatformId.Windows, home: home.Path), Permissions);
        var git = new SetUpConfinement([tree], outside, new ShortNamedProgram(Path.Join(bin.Path, "GIT~1.exe"), Path.Join(bin.Path, "git.exe"), bin.Path), HostDoubles.Platform(PlatformId.Windows, home: home.Path), Permissions);

        var own = Assert.Throws<UntoldPathException>(() => docker.Refusal(new SetUpCommandLine(["x"], "DOCKER~1", ["compose", "up", "-d"]), path));
        var given = Assert.Throws<UntoldPathException>(() => git.Refusal(new SetUpCommandLine(["x"], "unshare", ["GIT~1", "log"]), path));

        foreach (var (untold, file) in new[] { (own, "DOCKER~1.exe"), (given, "GIT~1.exe") })
        {
            var ending = KnownCauses.RefusalOfTheRun(untold);
            var meaning = KnownCauses.Meaning(untold);

            Assert.Equal(
                (HarnessExit.Refused, $"Where '{Path.Join(bin.Path, file)}' leads cannot be told past '{bin.Path}', which {UntoldPast.Why}: a name past it may be a link "
                    + "that leads anywhere, so nothing was done through that path; let this user look there, or use a path that does not pass it."),
                (ending?.ExitCode, ending?.Message));
            Assert.Equal((HarnessExit.Refused, ending!.Message, false), (meaning.ExitCode, meaning.Message, meaning.Defect));
        }
    }

    /// <summary>
    /// The PATH a command finds programs on by their names - its own env's, the leg's environment's, or this process's where
    /// neither gives one, the host's program directories around it - is read directory by directory as the walk of a PATH
    /// reads them: one that is no whole path, which the command reads where it starts and each program it starts where that
    /// one stands - an empty entry among them on Linux and macOS, the current directory there - or one in a tree the agents wrote
    /// refuses the command, and so does its program where the walk finds it, through a link that leads into a tree. Each
    /// entry is named as the PATH holds it, as a look names one it passes by: an empty one as empty, a quoted one with its
    /// quotes - never as the directory it means. Red where the PATH is read only as a value of the environment, from the
    /// empty directory the command runs from, an empty entry passed by, the program not where the walk finds it, or an
    /// entry named as the directory it means (SetUpConfinement's OnPath, ProcessRunner.EntrySaid).
    /// </summary>
    [Fact]
    public void ThePathACommandFindsProgramsOn_IsReadDirectoryByDirectory_AndItsProgramWhereItIsFound()
    {
        using var home = new TempDirectory();
        using var beside = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var bin = Directory.CreateDirectory(Path.Combine(tree, "bin")).FullName;
        var program = OperatingSystem.IsWindows() ? "docker.exe" : "docker";
        EnvironmentVariables none = new EnvironmentVariables();

        string? Refusal(string path, DssHarness.Core.Processes.ProgramDirectories? around = null)
            => confinement.Refusal(new SetUpCommandLine(["docker"], "docker", ["up"], Environment: new EnvironmentVariables { ["PATH"] = path }), none, around);

        Assert.Equal(
            "finds programs by their names on a PATH that names 'bin', which is no whole path - read where the command starts and by each "
                + "program it starts where that one stands, so where it leads cannot be told before it runs",
            Refusal(string.Join(Path.PathSeparator, beside.Path, "bin")));
        Assert.Equal(
            $"finds programs by their names on a PATH that names '{bin}', a place in '{tree}', which the agents wrote",
            Refusal(beside.Path, new DssHarness.Core.Processes.ProgramDirectories([], [bin])));
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? null
                : "finds programs by their names on a PATH that names '' (empty), which is no whole path - read where the command starts and by each "
                    + "program it starts where that one stands, so where it leads cannot be told before it runs",
            Refusal(string.Join(Path.PathSeparator, beside.Path, string.Empty)));
        Assert.Equal(
            "finds programs by their names on a PATH that names '\"bin\"', which is no whole path - read where the command starts and by each "
                + "program it starts where that one stands, so where it leads cannot be told before it runs",
            Refusal(string.Join(Path.PathSeparator, beside.Path, "\"bin\"")));

        Runnable(Path.Combine(bin, program));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(beside.Path, program), Path.Combine(bin, program)));

        Assert.Equal(
            $"finds its program 'docker' as '{Path.Combine(beside.Path, program)}', which leads into '{tree}', which the agents wrote",
            Refusal(beside.Path));
    }

    /// <summary>
    /// The program a wrapper runs is read where its name leads, as the line's own is (SetUpConfinement.Reached): the file
    /// its name finds on the PATH that wrapper hands it - kept past one that hands on what it is given (timeout, nice,
    /// nohup), as env's own words change it past env, each wrapper's behind another (CommandPlace.Past) - here a link outside
    /// every tree that leads into one, refused; a directory of that PATH in a tree, or no whole path, refused as the line's
    /// own is; on the PATH env's own -P names for it where it names one, apart, glued or in a cluster (CommandPlace.Searched),
    /// the PATH it is handed read beside it, for what that program starts; and each word, or piece of one, of a wrapper whose
    /// words the table does not read, which may be a program it runs, on the PATH that wrapper is given, or the last told
    /// before one past which none is (sudo's). Where that PATH cannot be told - past sudo, which may hand its command one of
    /// its own, or past env's -i or lone '-', which hands none - a program named by its name is refused, saying to name it by its whole
    /// path, and one so named, its place outside every tree, let run; a word by which an unread wrapper may give its command
    /// a PATH of its own refused, an option of its own named path and a variable whose name only ends so not; and env's -P
    /// refused so where env stands behind such a wrapper, or its own words are unread, however it is spelt, but never one of
    /// the command's an env whose words are read runs (ProgramTable.SearchingAt). A program a
    /// wrapper runs itself, never a file it finds - busybox's applet - is asked of no PATH (ProgramRow.RunsItsOwn), and one
    /// found in a directory leading into no tree runs. Red where only the line's own program is read, which let a wrapper run
    /// the agents' file outside the isolation; where it is asked of the PATH the line starts with, not the one it is handed;
    /// where a PATH no reading tells lets it through; where env's -P is read as none, or as the PATH it hands on; or where an
    /// unread wrapper's words are asked of none.
    /// </summary>
    [Fact]
    public void TheProgramAWrapperRuns_IsReadWhereItsNameLeads_OnThePathTheWrapperHandsIt()
    {
        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var end = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;
        var clean = Directory.CreateDirectory(Path.Combine(home.Path, "clean")).FullName;
        var link = Path.Combine(bin, $"devup{end}");
        var inTree = Directory.CreateDirectory(Path.Combine(tree, "bin")).FullName;

        Runnable(Path.Combine(tree, $"devup{end}"));
        Runnable(Path.Combine(clean, $"docker{end}"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, Path.Combine(tree, $"devup{end}")));

        string? On(string path, string program, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments, Environment: new EnvironmentVariables { ["PATH"] = path }), new EnvironmentVariables());

        var both = string.Join(Path.PathSeparator, clean, bin);
        var finds = $"finds its program 'devup' as '{link}', which leads into '{tree}', which the agents wrote";
        const string Unread = "whose words the table of programs does not read, given";

        Assert.Equal(finds, On(both, "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", On(both, "env", "CI=1", "devup"));
        Assert.Equal($"runs 'timeout', whose command {finds}", On(both, "timeout", "60", "devup", "up"));
        Assert.Equal($"runs 'nohup', whose command {finds}", On(both, "nice", "-n10", "nohup", "devup"));

        // On the PATH it is handed, not the one the line starts with.
        Assert.Equal($"runs 'env', whose command {finds}", On(clean, "env", $"PATH={bin}", "devup"));
        Assert.Equal($"runs 'nice', whose command {finds}", On(clean, "env", $"PATH={bin}", "nice", "devup"));
        Assert.Null(On(bin, "env", $"PATH={clean}", "devup"));
        Assert.Equal(
            "runs 'env', whose command finds programs by their names on a PATH that names 'rel', which is no whole path - read where the command starts "
                + "and by each program it starts where that one stands, so where it leads cannot be told before it runs",
            On(clean, "env", "PATH=rel", Path.Combine(clean, "docker")));
        Assert.Equal(
            $"names '{inTree}', a place in '{tree}', which the agents wrote",
            On(clean, "env", $"PATH={inTree}", "docker"));

        // On the PATH env's -P names for it, whatever one it is handed or past one that hands it none told; what it starts,
        // and what a wrapper it runs looks up, on the one it is handed.
        Assert.Equal($"runs 'env', whose command {finds}", On(clean, "env", "-P", bin, "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", On(clean, "env", $"-P{bin}", "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", On(clean, "env", "-iP", bin, "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", On(clean, "env", "-", "-P", bin, "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", On(clean, "sudo", Path.Combine(clean, "env"), "-P", bin, "devup"));
        Assert.Null(On(both, "env", "-P", clean, "devup"));
        Assert.Null(On(clean, "env", "-P", bin, "-P", clean, "docker", "up"));
        Assert.Null(On(clean, "env", "-P", bin, "nice", "devup"));
        Assert.Equal($"runs 'nice', whose command {finds}", On(both, "env", "-P", clean, "nice", "devup"));
        Assert.Equal(
            "runs 'env', whose command finds programs by their names on a PATH that names 'rel', which is no whole path - read where the command starts "
                + "and by each program it starts where that one stands, so where it leads cannot be told before it runs",
            On(clean, "env", "-P", "rel", "docker"));
        Assert.Equal(
            "runs 'env', whose command finds programs by their names on a PATH that names 'rel', which is no whole path - read where the command starts "
                + "and by each program it starts where that one stands, so where it leads cannot be told before it runs",
            On(clean, "env", "-P", clean, "PATH=rel", "docker"));

        // A wrapper whose words the table does not read: each word, and each piece of one, on the PATH it is given.
        Assert.Equal($"runs 'chrt', {Unread} 'devup': it may run them as a command that {finds}", On(both, "chrt", "-f", "5", "devup"));
        Assert.Equal($"runs 'chrt', {Unread} '5 devup': it may run them as a command that {finds}", On(both, "chrt", "-f", "5 devup"));
        Assert.Equal($"runs 'chrt', {Unread} 'devup': it may run them as a command that {finds}", On(clean, "env", $"PATH={bin}", "chrt", "-f", "5", "devup"));

        // Past one that hands an environment no reading tells, on the last told before it: sudo may keep it.
        Assert.Equal(
            $"runs 'chrt', {Unread} 'devup': it may run them as a command that {finds}",
            On(both, "sudo", Path.Combine(clean, "chrt"), "-f", "5", "devup"));

        string Gives(string word) => $"runs 'chrt', {Unread} '{word}': it may give its command a PATH of its own, so what it finds by its name there, and "
            + "runs, cannot be told before it runs - give the PATH by the command's own env, or run a script of your own outside every tree that sets it";

        Assert.Equal(Gives($"--setenv=PATH={bin}"), On(clean, "chrt", $"--setenv=PATH={bin}", "devup"));
        Assert.Equal(Gives("PATH"), On(clean, "chrt", "--setenv", "PATH", bin, "devup"));
        Assert.Null(On(clean, "chrt", $"--path={clean}", "docker"));
        Assert.Null(On(clean, "chrt", $"GOPATH={clean}", "docker"));

        // env's -P behind such a wrapper, apart, glued or in a cluster, behind another env too; and where env's own words are
        // unread. Never an option of the command an env whose words are read runs, nor of one no env stands before.
        string Looks(string wrapper, string word) => Gives(word).Replace("'chrt'", $"'{wrapper}'", StringComparison.Ordinal);

        Assert.Equal(Looks("sandbox-exec", "-P"), On(clean, "sandbox-exec", "-n", "no-network", "env", "-P", bin, "devup"));
        Assert.Equal(Gives($"-P{bin}"), On(clean, "chrt", "-f", "5", "env", "CI=1", "env", $"-P{bin}", "devup"));
        Assert.Equal(Gives("-iP"), On(clean, "chrt", "-f", "5", "env", "-iP", bin, "devup"));
        Assert.Equal(Gives("-P"), On(clean, "chrt", "-f", "5", "env", "-", "-P", bin, "devup"));
        Assert.Equal(Gives("-P"), On(clean, "chrt", "-f", "5", "env", "-L", "staff", "-P", bin, "devup"));
        Assert.Equal(Looks("env", "-P"), On(clean, "env", "-L", "staff", "-P", bin, "devup"));
        Assert.Equal(Looks("env", $"-0P{bin}"), On(clean, "env", "-L", "staff", $"-0P{bin}", "devup"));
        Assert.Null(On(clean, "chrt", "-f", "5", "env", "CI=1", "docker", "-P"));
        Assert.Null(On(clean, "chrt", "-f", "5", "env", "-u", "-P", "docker"));
        Assert.Null(On(clean, "chrt", "-f", "5", "docker", "-P"));

        // No PATH told: sudo may hand its own, env's -i hands none.
        Assert.Equal(
            "runs 'sudo', whose command finds its program 'docker' on a PATH 'sudo' may hand it in place of its own, so what it runs cannot be told before "
                + "it runs - name that program by its whole path",
            On(clean, "sudo", "docker", "compose", "up"));
        Assert.Equal(
            "runs 'env', whose command finds its program 'docker' on a PATH 'sudo' may hand it in place of its own, so what it runs cannot be told before "
                + "it runs - name that program by its whole path",
            On(clean, "sudo", Path.Combine(clean, "env"), "CI=1", "docker", "compose", "up"));
        Assert.Equal(
            "runs 'env', whose command finds its program 'docker' with no PATH, in directories its system chooses, so what it runs cannot be told before it "
                + "runs - name that program by its whole path",
            On(clean, "env", "-i", "docker", "compose", "up"));
        Assert.Equal(
            "runs 'env', whose command finds its program 'docker' with no PATH, in directories its system chooses, so what it runs cannot be told before it "
                + "runs - name that program by its whole path",
            On(clean, "env", "-", "docker", "compose", "up"));
        Assert.Null(On(clean, "sudo", Path.Combine(clean, $"docker{end}"), "compose", "up"));
        Assert.Null(On(both, "sudo", Path.Combine(clean, "env"), "-i", $"PATH={clean}", "docker", "compose", "up"));
        Assert.Equal($"names '{link}', a place in '{tree}', which the agents wrote", On(clean, "sudo", link));

        Assert.Null(On(both, "busybox", "devup"));
        Assert.Null(On(both, "env", "CI=1", "docker", "up"));
        Assert.Null(On(both, "nice", "docker", "up"));
    }

    /// <summary>
    /// Windows gives a program's name an end of its own: the start of a set-up's command <c>.exe</c> where the name has none,
    /// a wrapper's own start that or another (<c>.com</c>, <c>.bat</c>, <c>.cmd</c>, PowerShell's <c>.ps1</c>), by the
    /// program's name and by its path alike - so the file read is the one such a start runs
    /// (ProcessRunner.WithWindowsExtension, ProgramFiles.StartedAs), never the name as its word spells it, which names no
    /// file - its path read from where the wrapper starts it, where env's -C moved it. Red where a program named without its
    /// end is read as the word names it: a link of that name and an end, leading into a tree, run outside the isolation; or
    /// where its path is read from where the line starts.
    /// </summary>
    [Fact]
    public void AProgramNamedWithoutTheEndWindowsGivesIt_IsReadAsTheFileAStartRuns()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives a program's name an end of its own.");

        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;
        var program = Path.Combine(bin, "devup.exe");
        var batch = Path.Combine(bin, "seed.cmd");
        EnvironmentVariables path = new EnvironmentVariables { ["PATH"] = bin };

        Runnable(Path.Combine(tree, "up"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(program, Path.Combine(tree, "up")));
        File.CreateSymbolicLink(batch, Path.Combine(tree, "up"));

        string? Refusal(string name, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], name, arguments), path);
        string Finds(string name, string file) => $"finds its program '{name}' as '{file}', which leads into '{tree}', which the agents wrote";

        Assert.Equal(Finds(Path.Combine(bin, "devup"), program), Refusal(Path.Combine(bin, "devup")));
        Assert.Equal($"runs 'env', whose command {Finds(Path.Combine(bin, "devup"), program)}", Refusal("env", "CI=1", Path.Combine(bin, "devup")));
        Assert.Equal($"runs 'env', whose command {Finds("./devup", program)}", Refusal("env", "-C", bin, "./devup"));
        Assert.Equal($"runs 'env', whose command {Finds("seed", batch)}", Refusal("env", "CI=1", "seed"));

        // A set-up's own start runs no batch file by a bare name: nothing of that name starts.
        Assert.Null(Refusal("seed"));
        Assert.Equal(
            ["seed", "seed.com", "seed.exe", "seed.bat", "seed.cmd", "seed.ps1"],
            DssHarness.Core.Agents.Policy.ProgramFiles.StartedAs("seed", windows: true));
        Assert.Equal(["seed"], DssHarness.Core.Agents.Policy.ProgramFiles.StartedAs("seed", windows: false));
    }

    /// <summary>
    /// On Windows a name a wrapper runs, or may, is read in the directory the wrapper starts in too, under each end a start
    /// gives it (SetUpConfinement.Looked): CreateProcess and cmd look there before the PATH, so a link there into a tree is
    /// the program that runs, whatever the PATH holds - where env's -C moved it, a name asked from another directory before
    /// among them. A set-up's own start finds its program on its PATH alone, so a line's own name is not read there. Red
    /// where such a name is asked of the PATH alone, which let the agents' file run outside the isolation; where what one
    /// start directory holds stands for another's; or where a line's own program is refused for a file its start never takes.
    /// </summary>
    [Fact]
    public void ANameAWrapperRunsOnWindows_IsReadInTheDirectoryItStartsInToo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows looks for a program in the directory its start is made from.");

        using var home = new TempDirectory();
        var (tree, _, confinement) = Confined(home);
        var work = Directory.CreateDirectory(Path.Combine(home.Path, "ops")).FullName;
        var empty = Directory.CreateDirectory(Path.Combine(home.Path, "empty")).FullName;
        var clean = Directory.CreateDirectory(Path.Combine(home.Path, "clean")).FullName;
        var link = Path.Combine(work, "devup.cmd");
        EnvironmentVariables path = new EnvironmentVariables { ["PATH"] = clean };

        Runnable(Path.Combine(tree, "up"));
        Runnable(Path.Combine(clean, "devup.exe"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, Path.Combine(tree, "up")));
        File.CreateSymbolicLink(Path.Combine(work, "nice.cmd"), Path.Combine(tree, "up"));
        File.CreateSymbolicLink(Path.Combine(work, "seed.exe"), Path.Combine(tree, "up"));

        string? From(string directory, string name, params string[] arguments) => confinement.Refusal(new SetUpCommandLine(["x"], name, arguments, directory), path);

        var finds = $"finds its program 'devup' as '{link}', which leads into '{tree}', which the agents wrote";
        const string Unread = "runs 'chrt', whose words the table of programs does not read, given 'devup': it may run them as a command that";

        Assert.Equal($"{Unread} {finds}", From(work, "chrt", "-f", "5", "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", From(work, "env", "CI=1", "devup"));
        Assert.Equal($"runs 'env', whose command {finds}", From(empty, "env", "-C", work, "devup"));

        // Each from where its own wrapper starts it, though the same name was asked from another directory before.
        Assert.Equal(
            $"runs 'env', whose command finds its program 'nice' as '{Path.Combine(work, "nice.cmd")}', which leads into '{tree}', which the agents wrote",
            From(empty, "env", "nice", "env", "-C", work, "nice"));
        Assert.Null(From(empty, "chrt", "-f", "5", "devup"));
        Assert.Null(From(work, "env", "-C", empty, "devup"));

        // This tool's own start never looks there.
        Assert.Null(From(work, "devup"));
        Assert.Null(From(work, "seed"));
    }

    /// <summary>
    /// The PATH a command's program is read on is the one its process starts with, as the runner that starts it reads it (the
    /// confinement's sees) with the host's program directories put around it as the start puts them (ProcessRunner.Around) -
    /// never this process's own read apart from it, which could name another program than the one that runs; and it is walked
    /// once for a command, whatever the count of the programs asked of it. Red where the confinement reads a PATH of its own,
    /// or walks one again for each program.
    /// </summary>
    [Fact]
    public void ThePathReadIsTheOneTheStartHandsItsProcess_WalkedOnceForEveryProgram()
    {
        using var home = new TempDirectory();
        var (tree, outside, _) = Confined(home);
        var end = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        var bin = Directory.CreateDirectory(Path.Combine(home.Path, "bin")).FullName;
        var raised = Directory.CreateDirectory(Path.Combine(home.Path, "raised")).FullName;
        var link = Path.Combine(bin, $"devup{end}");
        var files = new AskedOf(new HarnessFactory().FileSystem, bin);
        var confinement = new SetUpConfinement(
            [tree],
            outside,
            files,
            new HomedPlatform(home.Path),
            Permissions,
            sees: given => new Dictionary<string, string?>(given, StringComparer.Ordinal) { ["PATH"] = bin });
        EnvironmentVariables none = new EnvironmentVariables();

        Runnable(Path.Combine(tree, $"devup{end}"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, Path.Combine(tree, $"devup{end}")));

        string? Refusal(DssHarness.Core.Processes.ProgramDirectories? around, string program, params string[] arguments)
            => confinement.Refusal(new SetUpCommandLine(["x"], program, arguments), none, around);

        Assert.Equal($"finds its program 'devup' as '{link}', which leads into '{tree}', which the agents wrote", Refusal(null, "devup"));

        // A directory raised ahead of it holds the program: the one the start takes, and hands on.
        Runnable(Path.Combine(raised, $"devup{end}"));

        Assert.Null(Refusal(new DssHarness.Core.Processes.ProgramDirectories([raised], []), "devup"));
        Assert.Null(Refusal(new DssHarness.Core.Processes.ProgramDirectories([raised], []), "nice", "devup"));

        files.Asked = 0;
        Assert.Null(Refusal(null, "nice", "a"));
        var one = files.Asked;

        files.Asked = 0;
        Assert.Null(Refusal(null, "nice", "nohup", "timeout", "5", "chrt", "-f", "5", "a", "b", "c"));
        Assert.True(one > 0);
        Assert.Equal(one, files.Asked);
    }

    /// <summary>
    /// A confinement over a tree under <paramref name="home"/>, its lines run from an empty directory under the isolation's
    /// own there, as the decision makes one - each process seeing what it is given alone, its PATH, where it is given none, a
    /// directory there that holds nothing: never this machine's own.
    /// </summary>
    private static (string Tree, string Outside, SetUpConfinement Confinement) Confined(TempDirectory home)
    {
        var tree = Directory.CreateDirectory(Path.Combine(home.Path, "work", "tree")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(home.Path, ".cache", "dssharness-isolation", "outside", "0123456789ab")).FullName;

        return (tree, outside, new SetUpConfinement([tree], outside, new HarnessFactory().FileSystem, new HomedPlatform(home.Path), Permissions, WithAPath(home)));
    }

    /// <summary>What a process started with an environment sees: that, and where it sets no PATH one whose directory, below <paramref name="home"/>, holds nothing.</summary>
    private static Func<IReadOnlyDictionary<string, string?>, IReadOnlyDictionary<string, string?>> WithAPath(TempDirectory home)
        => given => given.Keys.Any(name => name.Equals("PATH", StringComparison.OrdinalIgnoreCase))
            ? given
            : new Dictionary<string, string?>(given, StringComparer.Ordinal) { ["PATH"] = Path.Combine(home.Path, "programs") };

    /// <summary>Whether a file is one a command's start would run on this machine, as the start reads it (IFilePermissions.IsExecutable).</summary>
    private static readonly IFilePermissions Permissions = FilePermissionsFactory.Create();

    /// <summary>
    /// A hold the record keeps naming this process's id under another stamp - left by an ended process whose id this one
    /// then got, for the same run's leg - is not this very process's (ProcessHolders.IsThisProcess): marking this process's
    /// hold standing leaves it rising, as it was left. Red where a hold is read as this process's by its id alone
    /// (SetUpHolds.Mine): another process's hold was marked up, and let go of, as this one's.
    /// </summary>
    [Fact]
    public void AHoldNamingThisProcesssIdUnderAnotherStamp_IsNotThisProcesss_AndIsNeverMarkedStanding()
    {
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        Assert.SkipWhen(harness.Identity.Current is null, "This system gives a process no stamp, so an ended process of this id cannot be told from this one.");
        var record = state.Combine("setups.json");
        var holds = new SetUpHolds(harness.FileSystem, harness.Output, harness.Identity, harness.Platform, () => record);
        var left = new SetUpHold("db", state.Path, state.Path, "instance", harness.Identity.CurrentId, "r1", "app-debug", DateTimeOffset.UnixEpoch, SetUpPhase.Rising, "stamp-of-an-ended-process");

        JsonStateFile.Write(harness.FileSystem, record, new List<SetUpHold> { left }, TestContext.Current.CancellationToken);

        holds.Stood("db", state.Path, "r1", "app-debug");

        Assert.Equal(new[] { left }, JsonStateFile.Read<List<SetUpHold>>(harness.FileSystem, record));
    }

    /// <summary>An empty file at <paramref name="path"/> a command's start would run: with an execute bit where the platform keeps one.</summary>
    private static void Runnable(string path)
    {
        File.WriteAllText(path, string.Empty);
        Permissions.SetExecutable(path, executable: true);
    }

    private static List<string> Names(IEnumerable<SetUpUse> uses) => [.. uses.Select(use => use.Name)];

    private static LegWorkload Asked(bool Test) => new(Build: true, Test, []) { SetUp = true };

    private static IReadOnlyList<SelectedLeg> Selected(HarnessConfig config, params string[] names)
        => LegSelection.Resolve(config, names).Legs;

    private static LegSetUps SetUps(TempDirectory state)
    {
        var harness = new HarnessFactory();
        var holds = new SetUpHolds(harness.FileSystem, harness.Output, harness.Identity, harness.Platform, () => state.Combine("setups.json"));
        var service = new SetUpService(
            harness.ContextLoader,
            harness.ProcessRunner,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, harness.ProcessRunner),
            holds,
            harness.Output,
            AdmissionKit.ForCommands(harness, state.Combine("admission.json")));

        return new LegSetUps(service, holds, new PhaseRunner(harness.ProcessRunner, harness.FileSystem, harness.Output), harness.FileSystem, harness.Platform);
    }

    private static HarnessConfig Config() => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Tools = [new ToolConfig { Name = "docker" }],
        SetUp =
        {
            ["db"] = new SetUpConfig { Up = SetUpLine.Of("docker", "db-up", "{profile}"), Down = SetUpLine.Of("docker", "db-down"), Inputs = { ["profile"] = new SetUpInput { Default = "dev" } } },
            ["e2e"] = new SetUpConfig { Up = SetUpLine.Of("docker", "e2e-up"), Down = SetUpLine.Of("docker", "e2e-down") },
            ["cache"] = new SetUpConfig { Up = SetUpLine.Of("docker", "cache-up"), Down = SetUpLine.Of("docker", "cache-down") },
        },
        Projects =
        {
            new ProjectConfig
            {
                Name = "app",
                Type = "cmake",
                Test = new TestConfig
                {
                    All = new TestInvocation { Runner = "ctest", SuccessPattern = "passed", SetUp = ["e2e", "db"] },
                    Windows = new TestInvocation { SetUp = ["cache"] },
                },
            },
        },
        Legs =
        {
            ["win"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Project = "app" },
            ["lin"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Project = "app" },
        },
    };

    /// <summary>
    /// A file system that answers where a path leads by its text made whole, taking a step for each name of it it is asked
    /// of, as the one walk does (<see cref="DssHarness.Core.FileSystem.IFileSystem.Opened"/>,
    /// <see cref="DssHarness.Core.FileSystem.IFileSystem.ResolveLinks(string)"/>).
    /// </summary>
    private sealed class StepsByName(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override DssHarness.Core.FileSystem.OpenedPath Opened(string spelt, string directory) => new(Stepped(spelt, Path.GetFullPath(spelt, directory)), []);

        public override string ResolveLinks(string path) => Stepped(path, Path.GetFullPath(path));

        private static string Stepped(string path, string whole)
        {
            foreach (var _ in path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                DssHarness.Core.Work.Step();
            }

            return whole;
        }
    }

    /// <summary>The file system <paramref name="inner"/> gives, counting how often where the links of <paramref name="place"/> lead is asked.</summary>
    private sealed class AskedOf(IFileSystem inner, string place) : PassThroughFileSystem(inner)
    {
        public int Asked { get; set; }

        public override string ResolveLinks(string path)
        {
            Asked += string.Equals(path, place, StringComparison.Ordinal) ? 1 : 0;

            return base.ResolveLinks(path);
        }
    }

    /// <summary>
    /// A file system whose walk of the links along a path below <paramref name="place"/> cannot see past it
    /// (<paramref name="untold"/>), as one past a directory this process may not pass through: every other path as its own.
    /// </summary>
    private sealed class UntoldBelow(DssHarness.Core.FileSystem.IFileSystem inner, string place, UntoldPathException untold) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => Path.GetFullPath(path).StartsWith(Path.GetFullPath(place) + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? throw untold : base.ResolveLinks(path);
    }

    /// <summary>The file system <paramref name="inner"/> gives, save that the links along <paramref name="way"/> lead round to it.</summary>
    private sealed class LeadsRound(IFileSystem inner, string way) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => path == way ? throw new LinkCycleException(path, path) : base.ResolveLinks(path);
    }

    /// <summary>
    /// A file system that follows the links along a path by the one walk (<see cref="DssHarness.Core.FileSystem.HeldLinkWalk"/>),
    /// holding each directory through <paramref name="native"/>: so a test stands in a directory the walk cannot hold - and
    /// where <paramref name="opens"/> names a path, the system opening it where that says, or nowhere where it says none
    /// (<see cref="DssHarness.Core.FileSystem.IFileSystem.OpensAt"/>), and where <paramref name="fails"/> names one, what the
    /// system says of where it opens it cannot be read, met by the failure it gives.
    /// </summary>
    private sealed class WalkedThrough(
        DssHarness.Core.FileSystem.IFileSystem inner,
        DssHarness.Core.FileSystem.IHeldNative native,
        IReadOnlyDictionary<string, string?>? opens = null,
        IReadOnlyDictionary<string, Exception>? fails = null) : PassThroughFileSystem(inner)
    {
        public override string? OpensAt(string path)
            => fails is not null && fails.TryGetValue(path, out var failure) ? throw failure
                : opens is not null && opens.TryGetValue(path, out var at) ? at
                : base.OpensAt(path);

        public override DssHarness.Core.FileSystem.OpenedPath Opened(string spelt, string directory) => DssHarness.Core.FileSystem.LinkPaths.Opened(native, spelt, directory);

        public override string ResolveLinks(string path) => DssHarness.Core.FileSystem.LinkPaths.Walked(native, path, followed: null);

        public override string ResolveLinks(string path, Action<string, string> followed) => DssHarness.Core.FileSystem.LinkPaths.Walked(native, path, followed);
    }

    /// <summary>
    /// The file system <paramref name="inner"/> gives, save that once where the links of <paramref name="trigger"/> lead was
    /// asked, the walk of <paramref name="tree"/>'s meets <paramref name="denied"/>, a folder on its way the system denies this
    /// process: so a test stands in a denial met on a tree's way while a directory is read, never before.
    /// </summary>
    private sealed class TreeWayDenied(IFileSystem inner, string trigger, string tree, UntoldPathException denied) : PassThroughFileSystem(inner)
    {
        private bool _asked;

        public override string ResolveLinks(string path) => Denies(path) ? throw denied : base.ResolveLinks(path);

        public override string ResolveLinks(string path, Action<string, string> followed) => Denies(path) ? throw denied : base.ResolveLinks(path, followed);

        private bool Denies(string path)
        {
            _asked |= string.Equals(path, trigger, StringComparison.OrdinalIgnoreCase);

            return _asked && string.Equals(path, tree, StringComparison.OrdinalIgnoreCase);
        }
    }
}
