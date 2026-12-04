using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Which programs are heavy is told by the two recognitions there are - the shard strategies' of a test runner, then the
/// build adapters' of a build - and by nothing else; a command is read by the one reader of a command
/// (<see cref="DssHarness.Core.Agents.Policy.CommandAnalysis"/>), so no shell or wrapper hides one, and this tool is told
/// apart however it is spelt.
/// </summary>
public sealed class HeavyCommandsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public HeavyCommandsTests()
    {
        // dotnet test runs on VSTest here, whatever a directory above the test's says.
        _temp.WriteFile("global.json", "{}");
        _temp.WriteFile(Path.Combine("platform", "global.json"), """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
    }

    /// <summary>
    /// A program is heavy where a shard strategy would split its tests - named for that strategy's runner - or else where a
    /// build adapter says it is a build of its kind - named for that adapter's type; one only asked its version or its help -
    /// every option it is given such a question, whatever words name what it is asked of - is not, whichever program it is.
    /// dotnet run and watch, and dart run, build first, so they are builds - but dotnet's with --no-build, an option of its
    /// own and not of the program it runs, where the program it runs is the project's own. A program is named as Windows
    /// reaches it, its trailing dots and spaces gone.
    /// </summary>
    [Theory]
    [InlineData(new[] { "dotnet", "build" }, "dotnet")]
    [InlineData(new[] { "C:/sdk/dotnet.exe", "publish", "-c", "Release" }, "dotnet")]
    [InlineData(new[] { "dotnet. ", "build" }, "dotnet")]
    [InlineData(new[] { "dotnet", "test" }, "dotnet test on VSTest")]
    [InlineData(new[] { "dotnet", "run" }, "dotnet")]
    [InlineData(new[] { "dotnet", "run", "--project", "app", "--no-build" }, null)]
    [InlineData(new[] { "dotnet", "run", "--", "--no-build" }, "dotnet")]
    [InlineData(new[] { "dotnet", "watch" }, "dotnet")]
    [InlineData(new[] { "dotnet", "--info" }, null)]
    [InlineData(new[] { "dotnet", "build", "--help" }, null)]
    [InlineData(new[] { "dotnet", "publish", "MyApp.csproj", "-h" }, null)]
    [InlineData(new[] { "dotnet", "test", "-?" }, null)]
    [InlineData(new[] { "dotnet", "build", "-c", "Release", "--help" }, "dotnet")]
    [InlineData(new[] { "dart", "compile", "exe", "--help" }, null)]
    [InlineData(new[] { "ctest", "--version" }, null)]
    [InlineData(new[] { "nmake", "/?" }, null)]
    [InlineData(new[] { "cmake", "--help-command", "add_library" }, null)]
    [InlineData(new[] { "cmake", "--build", "build" }, "cmake")]
    [InlineData(new[] { "cmake", "-S", ".", "-B", "build" }, "cmake")]
    [InlineData(new[] { "cmake", "-E", "copy", "a", "b" }, null)]
    [InlineData(new[] { "cmake", "--version" }, null)]
    [InlineData(new[] { "cmake" }, null)]
    [InlineData(new[] { "ninja", "-C", "build" }, "cmake")]
    [InlineData(new[] { "ninja", "--version" }, null)]
    [InlineData(new[] { "MSBuild.exe", "app.sln" }, "cmake")]
    [InlineData(new[] { "make" }, "cmake")]
    [InlineData(new[] { "ctest", "--test-dir", "build" }, "ctest")]
    [InlineData(new[] { "dart", "compile", "exe", "bin/app.dart" }, "dart")]
    [InlineData(new[] { "dart", "pub", "get" }, "dart")]
    [InlineData(new[] { "dart", "run" }, "dart")]
    [InlineData(new[] { "git", "status" }, null)]
    [InlineData(new[] { "dssharness", "build" }, null)]
    public void AProgram_IsHeavy_ByTheStrategiesThenTheAdapters(string[] command, string? heavy)
        => Assert.Equal(heavy, HeavyCommands.Of(command, Place(_temp.Path)));

    /// <summary>The runner a strategy is told by is the one the tree's files say: dotnet test on the testing platform where its global.json says so.</summary>
    [Fact]
    public void DotnetTest_IsNamedForThePlatformItsTreeRunsTestsOn()
        => Assert.Equal("dotnet test on Microsoft.Testing.Platform", HeavyCommands.Of(["dotnet", "test"], Place(_temp.Combine("platform"))));

    /// <summary>
    /// A command is read by the one reader of a command - through sh -c, pwsh -c, cmd /c and its start, env, cross-env's
    /// pairs and cross-env-shell's command line, timeout, xargs within xargs, the commands ssh's options run, wsl past its
    /// own options, the user it starts the command as among them, and each runner past its options, read by its whole
    /// grammar - so the first heavy program it runs is found wherever it stands; this tool is told apart, never heavy, as
    /// spelt - by its command or its package's name, with a version after @, run by dotnet tool run, dotnet tool exec or
    /// dnx, as dotnet runs a local tool, or as its assembly dotnet runs; words a program is merely given are no program, and
    /// another tool a tool runner runs is judged as any program is.
    /// </summary>
    [Theory]
    [InlineData(new[] { "sh", "-c", "cd sub && dotnet build" }, "dotnet", null)]
    [InlineData(new[] { "pwsh", "-c", "dotnet test" }, "dotnet test on VSTest", null)]
    [InlineData(new[] { "cmd", "/c", "ninja -C build" }, "cmake", null)]
    [InlineData(new[] { "env", "X=1", "timeout", "60", "dotnet", "build" }, "dotnet", null)]
    [InlineData(new[] { "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "C:/tools/DssHarness.exe", "help" }, null, "C:/tools/DssHarness.exe")]
    [InlineData(new[] { "sh", "-c", "dssharness help && dotnet build" }, "dotnet", "dssharness")]
    [InlineData(new[] { "dotnet", "tool", "run", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dotnet", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dotnet", "./tools/dssharness.dll", "help" }, null, "./tools/dssharness.dll")]
    [InlineData(new[] { "dnx", "DssHarness@0.7.2", "help" }, null, "DssHarness@0.7.2")]
    [InlineData(new[] { "dotnet", "tool", "exec", "--version", "0.7.2", "-y", "DssHarness", "help" }, null, "DssHarness")]
    [InlineData(new[] { "sh", "-c", "dotnet tool run dssharness help && dotnet test" }, "dotnet test on VSTest", "dssharness")]
    [InlineData(new[] { "dotnet", "tool", "run", "dotnet-ef", "migrations", "add", "First" }, null, null)]
    [InlineData(new[] { "echo", "dotnet", "build" }, null, null)]
    [InlineData(new[] { "git", "status" }, null, null)]
    [InlineData(new[] { "cmake", "-E", "env", "CTEST_OUTPUT_ON_FAILURE=1", "ctest", "--test-dir", "build" }, "ctest", null)]
    [InlineData(new[] { "cmake", "-E", "env", "--unset=CC", "--", "ctest" }, "ctest", null)]
    [InlineData(new[] { "cmake", "-E", "time", "ninja" }, "cmake", null)]
    [InlineData(new[] { "cmake", "-E", "chdir", "build", "ninja" }, "cmake", null)]
    [InlineData(new[] { "stdbuf", "-o0", "cmake", "-E", "time", "ctest" }, "ctest", null)]
    [InlineData(new[] { "cmake", "-E", "env", "X=1", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "cmake", "-E", "copy", "a", "b" }, null, null)]
    [InlineData(new[] { "nice", "-n10", "dotnet", "build" }, "dotnet", null)]
    [InlineData(new[] { "nice", "--adjustment=5", "ninja" }, "cmake", null)]
    [InlineData(new[] { "nice", "--adj", "5", "ninja" }, "cmake", null)]
    [InlineData(new[] { "nice", "-+5", "ninja" }, "cmake", null)]
    [InlineData(new[] { "nice", "--", "dotnet", "test" }, "dotnet test on VSTest", null)]
    [InlineData(new[] { "nohup", "--", "ctest" }, "ctest", null)]
    [InlineData(new[] { "exec", "-a", "x", "dotnet", "build" }, "dotnet", null)]
    [InlineData(new[] { "exec", "-cl", "ninja" }, "cmake", null)]
    [InlineData(new[] { "time", "-v", "dotnet", "test" }, "dotnet test on VSTest", null)]
    [InlineData(new[] { "time", "-f", "%e", "ninja" }, "cmake", null)]
    [InlineData(new[] { "/usr/bin/time", "-o", "t.txt", "-a", "ninja" }, "cmake", null)]
    [InlineData(new[] { "timeout", "-k", "5", "1e3", "ninja" }, "cmake", null)]
    [InlineData(new[] { "command", "-p", "--", "ctest" }, "ctest", null)]
    [InlineData(new[] { "busybox", "nice", "-n", "5", "ninja" }, "cmake", null)]
    [InlineData(new[] { "setsid", "-w", "stdbuf", "--output=L", "ionice", "-t", "-c3", "chrt", "-b", "0", "taskset", "-c", "0-3", "ninja" }, "cmake", null)]
    [InlineData(new[] { "cross-env", "CI=1", "ctest" }, "ctest", null)]
    [InlineData(new[] { "xargs", "-0n", "1", "ninja" }, "cmake", null)]
    [InlineData(new[] { "cmd", "/c", "start \"build\" /wait cmake -E time ninja" }, "cmake", null)]
    [InlineData(new[] { "cmd", "/c", "start setsid nohup ninja" }, "cmake", null)]
    [InlineData(new[] { "start", "setsid", "nohup", "ninja" }, "cmake", null)]
    [InlineData(new[] { "cmd", "/c", "start \"ninja\" /b git status" }, null, null)]
    [InlineData(new[] { "cmd", "/c", "start /machine amd64 ninja" }, "cmake", null)]
    [InlineData(new[] { "cross-env", "--inspect=1", "ctest" }, "ctest", null)]
    [InlineData(new[] { "cross-env-shell", "CI=1", "ctest --ci" }, "ctest", null)]
    [InlineData(new[] { "cross-env-shell", "echo 'x; ninja'" }, "cmake", null)]
    [InlineData(new[] { "setsid", "cross-env-shell", "ninja" }, "cmake", null)]
    [InlineData(new[] { "setsid", "cross-env", "CI=1", "ninja" }, "cmake", null)]
    [InlineData(new[] { "ssh", "host", "-o", "ProxyCommand=ninja", "true" }, "cmake", null)]
    [InlineData(new[] { "xargs", "xargs", "-I{}", "xargs", "ctest", "{}" }, "ctest", null)]
    [InlineData(new[] { "runuser", "-u", "bob", "--", "ninja", "-j8" }, "cmake", null)]
    [InlineData(new[] { "faketime", "-f", "--date-prog", "gdate", "+1d", "ninja" }, "cmake", null)]
    [InlineData(new[] { "wsl", "-u", "root", "dotnet", "build" }, "dotnet", null)]
    public void ACommand_IsReadThroughItsShellsWrappersAndRunners(string[] argv, string? heavy, string? tool)
        => Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// A word the shell fills in makes a program heavy by its name only where the recognitions that read its words look at
    /// it to decide - its command, its script, the package or the module it runs, the option they read - never past them,
    /// where every word is the program's data: a file list xargs hands npx's prettier, a server's port, a script's own
    /// argument, a package npm installs. Where they do look, it is heavy as before.
    /// </summary>
    [Theory]
    [InlineData(new[] { "sh", "-c", "git diff --name-only | xargs npx prettier --check" }, null)]
    [InlineData(new[] { "sh", "-c", "node server.js --port \"$PORT\"" }, null)]
    [InlineData(new[] { "sh", "-c", "python3 app.py \"$ADDR\"" }, null)]
    [InlineData(new[] { "sh", "-c", "dotnet ./tool.dll \"$ARG\"" }, null)]
    [InlineData(new[] { "sh", "-c", "npm install \"$PKG\"" }, null)]
    [InlineData(new[] { "sh", "-c", "npx $PKG --check" }, "npx")]
    [InlineData(new[] { "sh", "-c", "node $SCRIPT" }, "node")]
    [InlineData(new[] { "sh", "-c", "node --require x $FLAG a.js" }, "node")]
    [InlineData(new[] { "sh", "-c", "python3 -m $MODULE" }, "python3")]
    [InlineData(new[] { "sh", "-c", "dotnet run $ARG" }, "dotnet")]
    [InlineData(new[] { "sh", "-c", "dotnet build --help $ARG" }, "dotnet")]
    public void AWordNoRecognitionLooksAt_IsTheProgramsData(string[] argv, string? heavy)
        => Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// A project's script its package manager runs is read by its text, as the shell it is handed reads it, through the one
    /// reading: env and cross-env stripped as wrappers, a script another runs followed - heavy where what it runs is, as the
    /// strategies and the adapters say; light where it runs nothing heavy (vite) or the project has no such script. What the
    /// reading cannot tell is heavy by the manager's name: a text it cannot read, scripts that run each other round, a script
    /// run after a move, or a manager given an option it may read as its own, naming another project.
    /// </summary>
    [Theory]
    [InlineData(new[] { "npm", "test" }, "jest")]
    [InlineData(new[] { "npm", "run", "units" }, "dotnet test on VSTest")]
    [InlineData(new[] { "pnpm", "suite" }, "ctest")]
    [InlineData(new[] { "yarn", "run", "release" }, "dotnet")]
    [InlineData(new[] { "npm", "run", "dev" }, null)]
    [InlineData(new[] { "npm", "run", "dev", "--", "--port", "3000" }, null)]
    [InlineData(new[] { "npm", "run", "nothing" }, null)]
    [InlineData(new[] { "npm", "run", "twice" }, null)]
    [InlineData(new[] { "npm", "run", "unread" }, "npm")]
    [InlineData(new[] { "npm", "run", "round" }, "npm")]
    [InlineData(new[] { "sh", "-c", "cd sub && npm run dev" }, "npm")]
    [InlineData(new[] { "npm", "run", "dev", "-w", "web" }, "npm")]
    [InlineData(new[] { "npm", "--prefix", "web", "run", "dev" }, "npm")]
    [InlineData(new[] { "cmake", "-E", "chdir", "sub", "npm", "run", "dev" }, "npm")]
    public void AProjectScript_IsReadByItsText_ThroughTheOneReading(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "test": "cross-env CI=1 jest --ci",
                "units": "env DOTNET_NOLOGO=1 dotnet test",
                "suite": "ctest --test-dir build",
                "release": "npm run build",
                "build": "dotnet build -c Release",
                "dev": "vite",
                "twice": "npm run dev && npm run dev",
                "unread": "$RUNNER --ci",
                "round": "npm run again",
                "again": "npm run round"
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// npm's commands that run the project's lifecycle scripts run them in npm's order (npm 11's using-npm/scripts.md, "Life
    /// Cycle Operation Order"), each by every name npm gives it: install and ci the install's, given no package - a package
    /// named runs its own - install-test and install-ci-test the install's and then the test's, the test's whatever they
    /// are given; rebuild, pack and publish theirs, pack and publish of '.' too; version its own given the version to make.
    /// An option among the words may be npm's own, naming another project: heavy by npm's name. Red with only npm's run,
    /// test, start, stop and restart read, where each of these was light.
    /// </summary>
    [Theory]
    [InlineData(new[] { "npm", "ci" }, "dotnet")]
    [InlineData(new[] { "npm", "clean-install" }, "dotnet")]
    [InlineData(new[] { "npm", "install" }, "dotnet")]
    [InlineData(new[] { "npm", "i" }, "dotnet")]
    [InlineData(new[] { "npm", "isntall" }, "dotnet")]
    [InlineData(new[] { "npm", "install", "lodash" }, null)]
    [InlineData(new[] { "npm", "install", "--save-dev", "lodash" }, "npm")]
    [InlineData(new[] { "npm", "it" }, "dotnet")]
    [InlineData(new[] { "npm", "install-test", "lodash" }, "jest")]
    [InlineData(new[] { "npm", "cit" }, "dotnet")]
    [InlineData(new[] { "npm", "clean-install-test" }, "dotnet")]
    [InlineData(new[] { "npm", "rebuild" }, "dotnet")]
    [InlineData(new[] { "npm", "rb", "lodash" }, null)]
    [InlineData(new[] { "npm", "pack" }, "ctest")]
    [InlineData(new[] { "npm", "pack", "." }, "ctest")]
    [InlineData(new[] { "npm", "publish" }, "ctest")]
    [InlineData(new[] { "npm", "version", "patch" }, "jest")]
    [InlineData(new[] { "npm", "version" }, null)]
    public void NpmsLifecycleCommands_RunTheProjectsLifecycleScripts(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "postinstall": "dotnet build",
                "prepack": "ctest --test-dir build",
                "preversion": "cross-env CI=1 jest --ci",
                "test": "cross-env CI=1 jest --ci"
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// npm's install of a project with a binding.gyp beside its package.json and no install or preinstall script of its own
    /// runs node-gyp rebuild as its install, as npm defaults it; one with either runs its own.
    /// </summary>
    [Fact]
    public void NpmsInstall_OfANativeProjectWithNoInstallScript_RunsNodeGypRebuild()
    {
        _temp.WriteFile("binding.gyp", "{}");
        _temp.WriteFile("package.json", """{ "scripts": { "prepare": "tsc" } }""");

        var tree = new RunnerTree(_harness.FileSystem, _temp.Path);

        Assert.Equal(new (string, string)[] { ("install", "node-gyp rebuild"), ("prepare", "tsc") }, RunnerStart.ScriptsRun(tree, "npm", ["ci"])!.Run);

        _temp.WriteFile("package.json", """{ "scripts": { "preinstall": "echo x" } }""");

        Assert.Equal(new (string, string)[] { ("preinstall", "echo x") }, RunnerStart.ScriptsRun(tree, "npm", ["ci"])!.Run);
    }

    /// <summary>
    /// yarn's installs run the project's lifecycle scripts, yarn 1's and yarn 4's at once (yarn 1.22.22's lib/cli.js, yarn
    /// 4.19.0's bin/yarn.js): given no command, install, and each command either runs an install after - add with a package
    /// named too, as yarn 1 wraps it - and its pack, npm publish and version theirs; another of its commands none. pnpm's
    /// own code is not at hand: every command of its but a script's run is read as an install running every lifecycle
    /// script the project defines, pnpm's own pnpm:devPreinstall first, the safe side. An option among the words: heavy by
    /// the manager's name. Red with npm's lifecycles alone read, where each of these was light.
    /// </summary>
    [Theory]
    [InlineData(new[] { "yarn" }, "dotnet")]
    [InlineData(new[] { "yarn", "install" }, "dotnet")]
    [InlineData(new[] { "yarn", "add", "lodash" }, "dotnet")]
    [InlineData(new[] { "yarn", "remove", "lodash" }, "dotnet")]
    [InlineData(new[] { "yarn", "workspaces", "focus" }, "dotnet")]
    [InlineData(new[] { "yarn", "add", "-D", "lodash" }, "yarn")]
    [InlineData(new[] { "yarn", "pack" }, "ctest")]
    [InlineData(new[] { "yarn", "npm", "publish" }, "ctest")]
    [InlineData(new[] { "yarn", "why", "lodash" }, null)]
    [InlineData(new[] { "pnpm", "install" }, "dotnet")]
    [InlineData(new[] { "pnpm", "add", "lodash" }, "dotnet")]
    [InlineData(new[] { "pnpm", "list" }, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, null)]
    public void YarnsAndPnpmsInstalls_RunTheProjectsLifecycleScripts(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "lint": "eslint .",
                "postinstall": "dotnet build",
                "prepack": "ctest --test-dir build"
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));

        _temp.WriteFile("package.json", """{ "scripts": { "pnpm:devPreinstall": "dotnet build" } }""");

        Assert.Equal(new (string, string)[] { ("pnpm:devPreinstall", "dotnet build") }, RunnerStart.ScriptsRun(new RunnerTree(_harness.FileSystem, _temp.Path), "pnpm", ["install"])!.Run);
    }

    /// <summary>
    /// A program named by its Windows short name is read as the long name the file system holds for it where the command
    /// runs, by the one owner of that reading (<see cref="DssHarness.Core.Agents.Policy.ProgramFiles.LongName"/>): DOTNET~1
    /// that is dotnet.exe builds as dotnet build does. Red with no long name read, where the short name was refused and the
    /// command heavy by its spelling.
    /// </summary>
    [Fact]
    public void AProgramNamedByItsWindowsShortName_IsReadAsItsLongName()
    {
        using var bin = new TempDirectory();
        var files = new ShortNamedProgram(Path.Join(bin.Path, "DOTNET~1.exe"), Path.Join(bin.Path, "dotnet.exe"));
        var place = new CommandPlace(_temp.Path, _temp.Path, DssHarness.Core.Platform.PlatformNames.Windows, files, name => name == "PATH" ? bin.Path : null, () => []);

        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["DOTNET~1", "build"], place));
    }

    /// <summary>
    /// What the reading cannot tell is heavy by its program's name, a wait at most: a word the shell fills in among the words
    /// of a program the recognitions read - dotnet's, npm's, so any of its commands - and a command it cannot read at all,
    /// a program named by such a word among them: a wrapper's, a runner's, ssh's, wsl's or cmd's start's option its grammar
    /// does not name, a word with a dash among the command's words of a runner that reads its options there, a word
    /// cross-env rewrites, an xargs that fills at another replace string within one, a file a shell runs as it starts
    /// (bash's --rcfile) named by such a word. A program none of them reads is not made heavy by such a word, nor is this
    /// tool, which is never run in a slot.
    /// </summary>
    [Theory]
    [InlineData(new[] { "sh", "-c", "dotnet $VERB" }, "dotnet", null)]
    [InlineData(new[] { "sh", "-c", "dotnet \"$(cat verb)\" app.csproj" }, "dotnet", null)]
    [InlineData(new[] { "pwsh", "-c", "dotnet $env:VERB" }, "dotnet", null)]
    [InlineData(new[] { "sh", "-c", "npm run $SCRIPT" }, "npm", null)]
    [InlineData(new[] { "sh", "-c", "echo $VERB | xargs dotnet" }, "dotnet", null)]
    [InlineData(new[] { "sh", "-c", "${CMAKE:-cmake} --build build" }, "sh", null)]
    [InlineData(new[] { "sh", "-c", "dotnet 'build" }, "sh", null)]
    [InlineData(new[] { "sh", "-c", "echo $HOME && git log -n $N" }, null, null)]
    [InlineData(new[] { "sh", "-c", "dotnet '$VERB'" }, null, null)]
    [InlineData(new[] { "sh", "-c", "dssharness help $TOPIC" }, null, "dssharness")]
    [InlineData(new[] { "nice", "-x", "git", "status" }, "nice", null)]
    [InlineData(new[] { "sh", "-c", "time --frob x git status" }, "sh", null)]
    [InlineData(new[] { "stdbuf", "--frob", "x", "git", "status" }, "stdbuf", null)]
    [InlineData(new[] { "sh", "-c", "pnpm $V" }, "pnpm", null)]
    [InlineData(new[] { "sh", "-c", "yarn $V" }, "yarn", null)]
    [InlineData(new[] { "sh", "-c", "fvm $V" }, "fvm", null)]
    [InlineData(new[] { "sh", "-c", "composer $V" }, "composer", null)]
    [InlineData(new[] { "unshare", "--frob", "git", "status" }, "unshare", null)]
    [InlineData(new[] { "runuser", "-u", "bob", "ls", "-l" }, "runuser", null)]
    [InlineData(new[] { "torsocks", "-di", "git", "status" }, "torsocks", null)]
    [InlineData(new[] { "flock", "/tmp/l", "-x", "git", "status" }, "flock", null)]
    [InlineData(new[] { "wsl", "--frob", "git", "status" }, "wsl", null)]
    [InlineData(new[] { "cmd", "/c", "start /frob git status" }, "start", null)]
    [InlineData(new[] { "ssh", "-j", "host", "true" }, "ssh", null)]
    [InlineData(new[] { "watch", "-j", "true" }, "watch", null)]
    [InlineData(new[] { "cross-env", "c'test" }, "cross-env", null)]
    [InlineData(new[] { "xargs", "-I{}", "xargs", "-I%", "echo" }, "xargs", null)]
    [InlineData(new[] { "sh", "-c", "bash --rcfile \"$F\" -c 'git status'" }, "sh", null)]
    public void WhatTheReadingCannotTell_IsHeavyByItsName(string[] argv, string? heavy, string? tool)
        => Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// A strategy that cannot read what tells how dotnet starts its tests - the global.json above where it starts, which
    /// cannot be read - makes it heavy by its own name: a wait at most, never a test run in no slot.
    /// </summary>
    [Fact]
    public void AStrategyThatCannotReadItsTree_MakesTheProgramHeavyByItsName()
    {
        var unreadable = new Unreadable(_harness.FileSystem, "global.json");
        var place = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, unreadable, _ => null, () => []);

        Assert.Equal("dotnet", HeavyCommands.Of(["dotnet", "test"], place));
        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["sh", "-c", "dotnet test"], place));
    }

    /// <summary>
    /// The reading is one walk over a command's words, however many wrappers stand in it: each wrapper the reading strips -
    /// nohup, env, env with a pair, cross-env, xargs within xargs, what each fills in among the words, at its replace string
    /// or after them - stripped through a view of the words, never a copy of the rest, and what cross-env would rewrite read
    /// once for them all; each runner's own words read where it stands; and the program they run in the end asked of the
    /// recognitions once - the steps it takes linear in the words.
    /// </summary>
    [Fact]
    public void TheReading_IsLinearInTheWords_HoweverManyWrappersStandInIt()
    {
        var place = Place(_temp.Path);

        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Repeat("setsid", count), "dotnet", "build"], place)), 50, "setsid");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("ctest", null), HeavyCommands.Read([.. Enumerable.Range(0, count).SelectMany(_ => new[] { "stdbuf", "-o0" }), "ctest"], place)), 50, "stdbuf");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Repeat("nohup", count), "dotnet", "build"], place)), 50, "nohup");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Repeat("env", count), "dotnet", "build"], place)), 50, "env");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Range(0, count).SelectMany(_ => new[] { "env", "A=1" }), "dotnet", "build"], place)), 50, "env A=1");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Repeat("xargs", count), "dotnet", "build"], place)), 50, "xargs");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Range(0, count).SelectMany(_ => new[] { "xargs", "-i" }), "dotnet", "build", "{}"], place)), 50, "xargs -i");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Repeat("cross-env", count), "dotnet", "build"], place)), 50, "cross-env");
    }

    /// <summary>Each build adapter says what is a build of its kind, by its program's name in any case, and none of another's.</summary>
    [Theory]
    [InlineData("cmake", "ninja", new[] { "-j", "8" }, true)]
    [InlineData("cmake", "samu", new[] { "-C", "build" }, true)]
    [InlineData("cmake", "nmake", new[] { "/nologo" }, true)]
    [InlineData("cmake", "dotnet", new[] { "build" }, false)]
    [InlineData("dotnet", "DOTNET", new[] { "pack" }, true)]
    [InlineData("dotnet", "dotnet", new[] { "watch" }, true)]
    [InlineData("dotnet", "dotnet", new[] { "run", "--no-build" }, false)]
    [InlineData("dotnet", "dotnet", new[] { "run", "--", "--no-build" }, true)]
    [InlineData("dart", "dart", new[] { "run", "bin/app.dart" }, true)]
    [InlineData("dotnet", "dotnet", new[] { "exec", "app.dll" }, false)]
    [InlineData("dart", "dart", new[] { "test" }, false)]
    [InlineData("dart", "dart", new[] { "pub", "upgrade" }, false)]
    public void EachAdapter_SaysWhatIsABuildOfItsKind(string type, string program, string[] arguments, bool builds)
        => Assert.Equal(builds, BuildAdapters.For(type).Builds(program, arguments));

    /// <summary>
    /// Each recognition says, by a program's name in any case, whether it reads that program's words: a build adapter its own
    /// program and the build tools its builds run; a strategy its runner's program and what starts it - never a runner whose
    /// tests are a program of their own, known whatever it is called.
    /// </summary>
    [Fact]
    public void EachRecognition_SaysWhichProgramsItReadsTheWordsOf()
    {
        // One row for each program a recognition reads, among every name any of them reads and two none does: a name any
        // recognition stops reading fails its row, and one it starts reading fails the whole.
        (string Recognition, string Program)[] rows =
        [
            ("cmake", "CMake"), ("cmake", "ninja"), ("cmake", "samu"), ("cmake", "make"), ("cmake", "gmake"), ("cmake", "mingw32-make"),
            ("cmake", "MSBuild"), ("cmake", "nmake"),
            ("dart", "dart"),
            ("dotnet", "DOTNET"),
            .. new[] { "Cypress", "jasmine", "jest", "mocha", "Playwright", "vitest" }.SelectMany(runner => new[] { "npm", "npx", "pnpm", "yarn", "node" }.Select(program => (runner, program))),
            ("Cypress", "cypress"), ("jasmine", "jasmine"), ("jest", "jest"), ("mocha", "mocha"), ("Playwright", "playwright"), ("vitest", "vitest"),
            ("dart test", "dart"), ("dart test", "fvm"), ("flutter test", "flutter"), ("flutter test", "fvm"),
            ("PHPUnit", "composer"), ("PHPUnit", "composer.phar"), ("PHPUnit", "composer.bat"), ("PHPUnit", "php"), ("PHPUnit", "php8.3"),
            ("PHPUnit", "phpunit"), ("PHPUnit", "phpunit.phar"), ("PHPUnit", "phpunit-9.6.phar"), ("PHPUnit", "phpunit.bat"),
            ("Pest", "php"), ("Pest", "php8.3"), ("Pest", "pest"), ("Pest", "pest.bat"),
            ("pytest", "pytest"), ("pytest", "python"), ("pytest", "python3"), ("pytest", "python3.12"),
            ("unittest", "python"), ("unittest", "python3"), ("unittest", "python3.12"),
            ("ctest", "ctest"), ("ctest", "ctest3"),
            ("node --test", "node"),
            ("dotnet test on Microsoft.Testing.Platform", "DOTNET"), ("dotnet test on VSTest", "DOTNET"),
        ];
        string[] programs = [.. rows.Select(row => row.Program).Distinct(StringComparer.Ordinal), "git", "tests"];

        var read = BuildAdapters.All.SelectMany(adapter => programs.Where(adapter.Reads).Select(program => (adapter.Type, program)))
            .Concat(TestShardStrategies.All.SelectMany(strategy => programs.Where(strategy.Reads).Select(program => (strategy.Runner, program))))
            .ToHashSet();

        foreach (var row in rows)
        {
            Assert.True(read.Contains(row), $"{row.Recognition} does not read {row.Program}'s words");
        }

        Assert.Equal(rows.Length, read.Count);
    }

    /// <summary>
    /// A program whose run lowers its machine's load takes a slot only where one is free at once, never waited for and never
    /// refused: one free is held; a refusal, given back, and a machine whose records cannot be read each run it without one,
    /// saying why; and once its run is stopping nothing is asked at all - what it would ask may have gone with the run.
    /// </summary>
    [Fact]
    public async Task AProgramThatLowersTheLoad_TakesAFreeSlotOrNone_AndAsksNothingOnceItsRunStops()
    {
        var (asked, given) = (0, 0);
        var said = new List<string>();
        using var free = Admission.Lent(new AdmissionFact(true, 0), () => given++);
        using var stopped = new CancellationTokenSource();

        await stopped.CancelAsync();

        Assert.Same(free, await HeavyCommands.FreeSlotAsync(_ => { asked++; return Task.FromResult<Admission?>(free); }, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await HeavyCommands.FreeSlotAsync(_ => { asked++; return Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), "every one is held.")); }, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await HeavyCommands.FreeSlotAsync(_ => { asked++; throw new HarnessException(HarnessExit.CommandFailed, "the machine's records could not be read."); }, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await HeavyCommands.FreeSlotAsync(_ => { asked++; return Task.FromResult<Admission?>(free); }, said.Add, stopped.Token));

        Assert.Equal((3, 0), (asked, given));
        Assert.Equal(["every one is held", "the machine's records could not be read", "its run is stopping, and nothing is asked once it is"], said);
    }

    /// <summary>
    /// What a command runs says the one slot it holds - its heavy program, where it runs no command of this tool's own, which
    /// takes its own slots and is never run in one - and, where it runs both, why it is refused, naming both.
    /// </summary>
    [Theory]
    [InlineData("dotnet", null, "dotnet", null)]
    [InlineData(null, "dssharness", null, null)]
    [InlineData(null, null, null, null)]
    [InlineData(
        "dotnet",
        "dssharness",
        null,
        "runs 'dssharness', which takes its own slots and is never run in one, beside 'dotnet', which runs in one of this machine's process slots")]
    public void WhatACommandRuns_SaysTheSlotItHolds_OrWhyItIsRefused(string? heavy, string? tool, string? slotted, string? mixed)
    {
        var runs = new CommandsRun(heavy, tool);

        Assert.Equal((slotted, mixed), (runs.Slotted, runs.Mixed));
    }

    /// <summary>
    /// A step's or a line's slot is asked of its work by its phase's name, as a heavy program's unit - only where its command
    /// holds one: never for a light one, nor for one that runs this tool.
    /// </summary>
    [Fact]
    public async Task ASlot_IsAskedByItsPhasesName_OnlyWhereTheCommandHoldsOne()
    {
        var asked = new List<UnitAdmission>();
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit = (unit, _) =>
        {
            asked.Add(unit);
            return Task.FromResult<Admission?>(null);
        };

        Assert.Null(HeavyCommands.SlotOf(["git", "status"], Place(_temp.Path), "fetch", admit));
        Assert.Null(HeavyCommands.SlotOf(["dotnet", "tool", "run", "dssharness", "help"], Place(_temp.Path), "ask", admit));
        Assert.Null(HeavyCommands.SlotOf(["sh", "-c", "dssharness help && dotnet build"], Place(_temp.Path), "both", admit));
        Assert.Empty(asked);

        var take = HeavyCommands.SlotOf(["dotnet", "build"], Place(_temp.Path), "compile", admit);

        Assert.NotNull(take);
        Assert.Null(await take(TestContext.Current.CancellationToken));
        Assert.Equal([UnitAdmission.HeavyProgram("compile")], asked);
    }

    public void Dispose() => _temp.Dispose();

    private CommandPlace Place(string start) => new(start, _temp.Path, _harness.Platform.PlatformKey, _harness.FileSystem, _ => null, () => []);

    /// <summary>The real file system, but that every file named <paramref name="name"/> cannot be read.</summary>
    private sealed class Unreadable(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => Path.GetFileName(path) == name ? throw new IOException($"'{path}' cannot be read by the test") : base.OpenRead(path);
    }
}
