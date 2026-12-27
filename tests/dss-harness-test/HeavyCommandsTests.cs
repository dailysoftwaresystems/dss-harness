using System.Globalization;
using System.Text.Json;
using DssHarness.Core;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Which programs are heavy is told by the two recognitions there are - the shard strategies' of a test runner, then the
/// build adapters' of a build - and by nothing else; a command is read by the one table of the programs that run an
/// argument as code or as a command (<see cref="DssHarness.Core.Processes.ProgramTable"/>), never by a grammar, so no
/// wrapper hides one and what the table cannot tell is heavy by its name; this tool is told apart however it is spelt.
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
    /// A command is read by the one table of the programs that run an argument as code or as a command, never by a grammar:
    /// past each wrapper whose row reads where its command begins - env's pairs, timeout's duration, nice's,
    /// time's, exec's, stdbuf's, ionice's and xargs's options, nohup, busybox, sudo, find's -exec - and past a .NET tool runner
    /// to the tool it runs, so the program it runs in the end is found and judged as the recognitions judge it; this tool is
    /// told apart, never heavy, as spelt - by its command or its package's name, with a version after @, run by dotnet tool
    /// run, dotnet tool exec or dnx, as dotnet runs a local tool, or as its assembly dotnet runs; words a program is merely
    /// given are no program, and another tool a tool runner runs is judged as any program is. A wrapper that runs no command
    /// runs nothing heavy: wsl's command its -e runs as written is read past to, and a command of its own (--shutdown) runs
    /// none. Red where wsl's words are not read.
    /// </summary>
    [Theory]
    [InlineData(new[] { "env", "X=1", "timeout", "60", "dotnet", "build" }, "dotnet", null)]
    [InlineData(new[] { "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "C:/tools/DssHarness.exe", "help" }, null, "C:/tools/DssHarness.exe")]
    [InlineData(new[] { "dotnet", "tool", "run", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dotnet", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dotnet", "./tools/dssharness.dll", "help" }, null, "./tools/dssharness.dll")]
    [InlineData(new[] { "dnx", "DssHarness@0.7.2", "help" }, null, "DssHarness@0.7.2")]
    [InlineData(new[] { "dotnet", "tool", "exec", "--version", "0.7.2", "-y", "DssHarness", "help" }, null, "DssHarness")]
    [InlineData(new[] { "env", "CI=1", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "env", "-", "dssharness", "help" }, null, "dssharness")]
    [InlineData(new[] { "dotnet", "tool", "run", "dotnet-ef", "migrations", "add", "First" }, null, null)]
    [InlineData(new[] { "echo", "dotnet", "build" }, null, null)]
    [InlineData(new[] { "git", "status" }, null, null)]
    [InlineData(new[] { "nice", "-n10", "dotnet", "build" }, "dotnet", null)]
    [InlineData(new[] { "nice", "--adjustment=5", "ninja" }, "cmake", null)]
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
    [InlineData(new[] { "setsid", "-w", "stdbuf", "--output=L", "ionice", "-t", "-c3", "taskset", "-c", "0-3", "ninja" }, "cmake", null)]
    [InlineData(new[] { "env", "CI=1", "ctest" }, "ctest", null)]
    [InlineData(new[] { "setsid", "env", "CI=1", "ninja" }, "cmake", null)]
    [InlineData(new[] { "xargs", "-0n", "1", "ninja" }, "cmake", null)]
    [InlineData(new[] { "xargs", "xargs", "-n1", "xargs", "ninja", "{}" }, "cmake", null)]
    [InlineData(new[] { "sudo", "-u", "builder", "ctest" }, "ctest", null)]
    [InlineData(new[] { "find", ".", "-name", "CMakeLists.txt", "-execdir", "ninja", ";" }, "cmake", null)]
    [InlineData(new[] { "fd", "-e", "txt", "-x", "ninja" }, "cmake", null)]
    [InlineData(new[] { "git", "-C", "/src", "log", "-c" }, null, null)]
    [InlineData(new[] { "tar", "-xzf", "a.tar.gz" }, null, null)]
    [InlineData(new[] { "rsync", "-av", "a", "b" }, null, null)]
    [InlineData(new[] { "rg", "--pre-glob", "*.pdf", "x" }, null, null)]
    [InlineData(new[] { "env" }, null, null)]
    [InlineData(new[] { "timeout", "10" }, null, null)]
    [InlineData(new[] { "wsl", "-d", "Ubuntu", "-e", "ninja" }, "cmake", null)]
    [InlineData(new[] { "wsl.exe", "--exec", "git", "status" }, null, null)]
    [InlineData(new[] { "wsl", "--shutdown" }, null, null)]
    public void ACommand_IsReadPastTheWrappersItsTableReads_ToTheProgramItRuns(string[] argv, string? heavy, string? tool)
        => Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// What the table cannot tell the program of is heavy by its program's name, a wait at most: a shell, an interpreter, or
    /// any program that runs its words as code - a batch file, a WSL distribution's launcher, ssh, watch, concurrently,
    /// cross-env-shell, cross-env, which rewrites its words before it runs them, at - whatever its words, for nothing reads
    /// them; wsl, whose words after its options its distribution's shell reads where no -e stands before them; a wrapper
    /// whose own words its row does not read (chrt, runuser, start, faketime), a runner of a container
    /// or a package (docker, npx, uvx, nix by each name it is installed under: nix-build, nix-instantiate, nix-store), a tool
    /// that runs a project's own code, whichever of its commands no recognition knows (cargo, go, uv, composer, jest, vitest,
    /// pytest, mvn, gradle, dart, flutter - the docs name each so), a package manager's command whose scripts are not read here (npm's exec, yarn's
    /// why, pnpm's exec, dlx and create, which run a program its words name - this tool too, which no reading sees there,
    /// in each workspace package its -r chooses as well - and pnpx, its dlx - pnpm 11's exec.ts, dlx.ts, create.ts,
    /// bin/pnpx.mjs - a pnpm one runs by its spec among it); a wrapper given an option its row does not name, in any spelling it does not name; one whose command would
    /// begin with a dash - an option it took after its operands, which its row does not read; a wrapper an option of its
    /// own hands code or a command - flock's -c after its file, env's -S, sudo's -s, fd's -x in a cluster - or has it
    /// rewrite its command's words by what it reads, xargs' -I; and a program that runs code or a command only by its
    /// options, given one - git's -c and rebase -x, tar's --to-command and its first word's I, rsync's -e, scp's -o
    /// ProxyCommand, rg's --pre; and a wrapper that gives its command a variable that chooses what runs and hands code
    /// (env's GIT_SSH_COMMAND naming ssh, sudo's NODE_OPTIONS importing a data: URL). A program only asked what it is runs
    /// nothing, whichever program it is.
    /// </summary>
    [Theory]
    [InlineData(new[] { "sh", "-c", "dotnet build" }, "sh")]
    [InlineData(new[] { "bash", "build.sh" }, "bash")]
    [InlineData(new[] { "pwsh", "-c", "dotnet test" }, "pwsh")]
    [InlineData(new[] { "cmd", "/c", "ninja -C build" }, "cmd")]
    [InlineData(new[] { "python3", "app.py" }, "python3")]
    [InlineData(new[] { "node", "server.js" }, "node")]
    [InlineData(new[] { "tools/build.cmd", "all" }, "build")]
    [InlineData(new[] { "ubuntu2204", "run", "make" }, "ubuntu2204")]
    [InlineData(new[] { "ssh", "host", "-o", "ProxyCommand=ninja", "true" }, "ssh")]
    [InlineData(new[] { "watch", "-n", "5", "ninja" }, "watch")]
    [InlineData(new[] { "concurrently", "npm:build" }, "concurrently")]
    [InlineData(new[] { "cross-env-shell", "CI=1", "ctest --ci" }, "cross-env-shell")]
    [InlineData(new[] { "cross-env", "CI=1", "ctest" }, "cross-env")]
    [InlineData(new[] { "xargs", "-I", "{}", "ctest", "-R", "{}" }, "xargs")]
    [InlineData(new[] { "at", "now", "-f", "build.sh" }, "at")]
    [InlineData(new[] { "chrt", "-b", "0", "ninja" }, "chrt")]
    [InlineData(new[] { "wsl", "-u", "root", "dotnet", "build" }, "wsl")]
    [InlineData(new[] { "runuser", "-u", "bob", "--", "ninja", "-j8" }, "runuser")]
    [InlineData(new[] { "faketime", "-f", "+1d", "ninja" }, "faketime")]
    [InlineData(new[] { "start", "setsid", "nohup", "ninja" }, "start")]
    [InlineData(new[] { "docker", "compose", "up", "-d" }, "docker")]
    [InlineData(new[] { "nix-build", "default.nix" }, "nix-build")]
    [InlineData(new[] { "nix-instantiate", "--eval", "-E", "1 + 1" }, "nix-instantiate")]
    [InlineData(new[] { "nix-store", "--realise", "/nix/store/a.drv" }, "nix-store")]
    [InlineData(new[] { "npx", "prettier", "--write", "." }, "npx")]
    [InlineData(new[] { "cargo", "fmt" }, "cargo")]
    [InlineData(new[] { "go", "vet", "./..." }, "go")]
    [InlineData(new[] { "uv", "sync" }, "uv")]
    [InlineData(new[] { "composer", "install" }, "composer")]
    [InlineData(new[] { "jest", "--showConfig" }, "jest")]
    [InlineData(new[] { "vitest", "list" }, "vitest")]
    [InlineData(new[] { "pytest", "--markers" }, "pytest")]
    [InlineData(new[] { "mvn", "-q", "clean" }, "mvn")]
    [InlineData(new[] { "gradle", "tasks" }, "gradle")]
    [InlineData(new[] { "dart", "format", "." }, "dart")]
    [InlineData(new[] { "flutter", "doctor" }, "flutter")]
    [InlineData(new[] { "npm", "exec", "--", "prettier", "--write", "." }, "npm")]
    [InlineData(new[] { "yarn", "why", "lodash" }, "yarn")]
    [InlineData(new[] { "pnpm", "exec", "vite" }, "pnpm")]
    [InlineData(new[] { "pnpm", "create", "vite" }, "pnpm")]
    [InlineData(new[] { "pnpm", "dlx", "pnpm@9", "test" }, "pnpm")]
    [InlineData(new[] { "pnpm", "dlx", "pnpm@9", "-r", "test" }, "pnpm")]
    [InlineData(new[] { "pnpx", "cowsay" }, "pnpx")]
    [InlineData(new[] { "pnpm", "-r", "exec", "dssharness", "test" }, "pnpm")]
    [InlineData(new[] { "pnx.cmd", "pnpm", "test" }, "pnx")]
    [InlineData(new[] { "cmake", "-E", "env", "CTEST_OUTPUT_ON_FAILURE=1", "ctest" }, "cmake")]
    [InlineData(new[] { "dotnet", "./tool.dll" }, "dotnet")]
    [InlineData(new[] { "nice", "-x", "git", "status" }, "nice")]
    [InlineData(new[] { "nice", "--adj", "5", "ninja" }, "nice")]
    [InlineData(new[] { "stdbuf", "--frob", "x", "git", "status" }, "stdbuf")]
    [InlineData(new[] { "cross-env", "--inspect=1", "ctest" }, "cross-env")]
    [InlineData(new[] { "flock", "/tmp/l", "-x", "git", "status" }, "flock")]
    [InlineData(new[] { "flock", "/tmp/l", "-c", "ninja" }, "flock")]
    [InlineData(new[] { "env", "-S", "ninja -j8" }, "env")]
    [InlineData(new[] { "sudo", "-s", "ninja" }, "sudo")]
    [InlineData(new[] { "fd", "-Hx", "ninja" }, "fd")]
    [InlineData(new[] { "git", "-c", "core.sshCommand=ninja", "fetch" }, "git")]
    [InlineData(new[] { "git", "rebase", "-x", "ninja", "main" }, "git")]
    [InlineData(new[] { "tar", "--to-command=ninja", "-xf", "a.tar" }, "tar")]
    [InlineData(new[] { "tar", "xIf", "ninja", "a.tar" }, "tar")]
    [InlineData(new[] { "rsync", "-e", "ninja", "a", "b" }, "rsync")]
    [InlineData(new[] { "scp", "-o", "ProxyCommand=ninja", "a", "host:b" }, "scp")]
    [InlineData(new[] { "rg", "--pre", "ninja", "x" }, "rg")]
    [InlineData(new[] { "env", "GIT_SSH_COMMAND=ssh -i key", "git", "fetch" }, "env")]
    [InlineData(new[] { "sudo", "NODE_OPTIONS=--import=data:text/javascript,x", "git", "status" }, "sudo")]
    [InlineData(new[] { "python3", "--version" }, null)]
    [InlineData(new[] { "sh", "--help" }, null)]
    [InlineData(new[] { "npm", "--version" }, null)]
    public void WhatTheTableCannotTell_IsHeavyByItsName(string[] argv, string? heavy)
        => Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// A program asked only the questions of its own its row names (ProgramRow.Questions) - dotnet's --info, --list-sdks and
    /// --list-runtimes, which say what is installed - runs nothing, so it is light though the table reads no other word of
    /// it, through a wrapper as well; beside the version and the help every program is asked by too. Each asks the program
    /// itself, never one of its commands: given beside a word naming what it runs, the command is read as it runs - dotnet
    /// run builds, dotnet app.dll runs the app - and beside any other option, or spelt otherwise, it is no question; the row's
    /// questions are its own, never another program's. One every program is asked by, a word no option is right after it,
    /// is an option of the program's own spelt alike, whose value that word is: cargo's install of a crate's version, gem's,
    /// dvm's exec of the deno it names - each heavy, as alone each is its version; a help's topic is the help's own. Red
    /// where dotnet's queries ask a slot, where a word naming what it runs, another option or another program is read as
    /// asking only, or where a question's value is passed over (HeavyCommands.OnlyAsks).
    /// </summary>
    /// <param name="argv">The command.</param>
    /// <param name="heavy">The heavy program it runs; none where it runs none.</param>
    [Theory]
    [InlineData(new[] { "dotnet", "--info" }, null)]
    [InlineData(new[] { "dotnet", "--list-sdks" }, null)]
    [InlineData(new[] { "dotnet", "--list-runtimes" }, null)]
    [InlineData(new[] { "C:/sdk/dotnet.exe", "--info", "--version" }, null)]
    [InlineData(new[] { "env", "DOTNET_NOLOGO=1", "dotnet", "--list-sdks" }, null)]
    [InlineData(new[] { "dotnet", "run", "--info" }, "dotnet")]
    [InlineData(new[] { "dotnet", "./app.dll", "--info" }, "dotnet")]
    [InlineData(new[] { "dotnet", "--info", "-d" }, "dotnet")]
    [InlineData(new[] { "dotnet", "--INFO" }, "dotnet")]
    [InlineData(new[] { "pip", "--info" }, "pip")]
    [InlineData(new[] { "dvm", "--version" }, null)]
    [InlineData(new[] { "dvm", "exec", "--version", "1.40.0" }, "dvm")]
    [InlineData(new[] { "dvm", "exec", "--help" }, null)]
    [InlineData(new[] { "cargo", "install", "--version", "14.0.0", "ripgrep" }, "cargo")]
    [InlineData(new[] { "gem", "install", "x", "--version", "1.2" }, "gem")]
    [InlineData(new[] { "cargo", "--version" }, null)]
    [InlineData(new[] { "cargo", "build", "--help" }, null)]
    [InlineData(new[] { "cmake", "--help-command", "add_library" }, null)]
    public void AProgramsOwnQuestions_AskItOnly_WhereEveryWordItIsGivenIsOne(string[] argv, string? heavy)
        => Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));

    /// <summary>
    /// A variable the command's own configuration assigns it - a runner's and its step's env, a set-up's own - is read as the
    /// program that reads it reads it (ProgramVariables): one that hands code makes the program the command runs in the end
    /// heavy by its name, past the wrappers its table reads, as code its words hand it would - GIT_SSH_COMMAND naming ssh,
    /// NODE_OPTIONS importing a data: URL, MAKEFLAGS expanded; one that hands none leaves it light - a plain program,
    /// node's --max-old-space-size, places (PYTHONPATH, LD_LIBRARY_PATH), an empty value. A program only asked what it is
    /// still runs nothing, and this tool's own command is never heavy beside it. Red where an assignment is passed over, or
    /// read as code where its program reads none.
    /// </summary>
    /// <param name="argv">The command.</param>
    /// <param name="assigned">Its own variables, each NAME=value.</param>
    /// <param name="heavy">The heavy program it runs; none where it runs none.</param>
    /// <param name="tool">This tool, where it runs it.</param>
    [Theory]
    [InlineData(new[] { "git", "status" }, new[] { "GIT_SSH_COMMAND=ssh -i key" }, "git", null)]
    [InlineData(new[] { "nice", "-n5", "cp", "a", "b" }, new[] { "NODE_OPTIONS=--import=data:text/javascript,x" }, "cp", null)]
    [InlineData(new[] { "env", "git", "status" }, new[] { "MAKEFLAGS=$(shell id)" }, "git", null)]
    [InlineData(new[] { "git", "status" }, new[] { "GIT_SSH_COMMAND=plink" }, null, null)]
    [InlineData(new[] { "git", "status" }, new[] { "NODE_OPTIONS=--max-old-space-size=4096", "PYTHONPATH=src", "LD_LIBRARY_PATH=/opt/lib" }, null, null)]
    [InlineData(new[] { "git", "status" }, new[] { "GIT_CONFIG_COUNT=" }, null, null)]
    [InlineData(new[] { "git", "--version" }, new[] { "GIT_SSH_COMMAND=ssh" }, null, null)]
    [InlineData(new[] { "dssharness", "runner", "run", "x" }, new[] { "GIT_SSH_COMMAND=ssh" }, null, "dssharness")]
    public void AVariableTheCommandsOwnConfigurationAssigns_IsReadAsItsProgramReadsIt(string[] argv, string[] assigned, string? heavy, string? tool)
    {
        var own = assigned.Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], string? (pair) => pair[1], StringComparer.OrdinalIgnoreCase);

        Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(argv, Place(_temp.Path) with { Assigned = own }));
    }

    /// <summary>
    /// A project's script its package manager runs is read as a command of its own is, where every word of it is one every
    /// shell the manager may hand it reads as written, the words the command hands on after a <c>--</c> read with its own
    /// in the one reading of a command, the table's (<see cref="DssHarness.Core.Processes.ProgramTable.HandsCode"/> among
    /// it): env read past as a wrapper, a script another runs followed - heavy where what it runs is, as the strategies and
    /// the adapters say, and where a word handed on hands the script's program code or a command (rsync's <c>-e</c>); light
    /// where it runs nothing heavy (vite), where the project has no script npm or pnpm is given to run, which either
    /// refuses, and where the manager lists its scripts or prints its help. A name yarn is given to run that the project
    /// gives no script is heavy by yarn's name, for it runs a program of the project's dependencies by it, or another
    /// workspace's script.
    /// Heavy by the manager's name where that cannot be told: a script with a word a shell reads otherwise than it is
    /// written - an operator, a quote, a variable - or handed one, which the manager writes in its own shell's quoting,
    /// scripts that run each other round, and a manager given an option it may read as its own, naming another project its
    /// row reads no move to (--prefix web is read in web, light where no project is there), or
    /// a command npm reads as none of its own. npm's command is read as npm resolves its word, the start of one of its
    /// names alone among them too; pnpm's as its readings read where it stands (ProgramTable.CommandOf), past its pm and
    /// with's version, whatever it is - heavy by its name where a word an option may take stands before it; pnpm by every
    /// name its package installs it under, pn too, and with its version after it (pnpm@9); yarn as yarnpkg too. pnpm's
    /// check of the project's dependencies before its run is off here (Unchecked), its install read by its own rows.
    /// </summary>
    [Theory]
    [InlineData(new[] { "npm", "test" }, "jest")]
    [InlineData(new[] { "npm", "tes" }, "jest")]
    [InlineData(new[] { "npm", "run-s", "units" }, "dotnet test on VSTest")]
    [InlineData(new[] { "npm", "run", "units" }, "dotnet test on VSTest")]
    [InlineData(new[] { "env", "CI=1", "npm", "test" }, "jest")]
    [InlineData(new[] { "pnpm", "suite" }, "ctest")]
    [InlineData(new[] { "pn", "suite" }, "ctest")]
    [InlineData(new[] { "pnpm@9", "suite" }, "ctest")]
    [InlineData(new[] { "pnpm", "pm", "test" }, "jest")]
    [InlineData(new[] { "pnpm", "with", "current", "test" }, "jest")]
    [InlineData(new[] { "pnpm", "-s", "with", "9", "suite" }, "ctest")]
    [InlineData(new[] { "pnpm", "with", "--x", "9", "suite" }, "pnpm")]
    [InlineData(new[] { "pnpm", "--x=1", "test" }, "pnpm")]
    [InlineData(new[] { "yarn", "run", "release" }, "dotnet")]
    [InlineData(new[] { "yarnpkg", "run", "release" }, "dotnet")]
    [InlineData(new[] { "yarn", "run", "dev" }, null)]
    [InlineData(new[] { "yarn", "run", "webpack" }, "yarn")]
    [InlineData(new[] { "yarn", "run", "a:b" }, "yarn")]
    [InlineData(new[] { "yarn", "run" }, null)]
    [InlineData(new[] { "pnpm", "run", "webpack" }, null)]
    [InlineData(new[] { "npm", "run", "dev" }, null)]
    [InlineData(new[] { "npm", "run", "dev", "--", "--port", "3000" }, null)]
    [InlineData(new[] { "npm", "test", "--", "--runInBand" }, "jest")]
    [InlineData(new[] { "npm", "run", "dev", "--", "a b" }, "npm")]
    [InlineData(new[] { "npm", "run", "sync" }, null)]
    [InlineData(new[] { "npm", "run", "sync", "--", "-e", "ninja" }, "rsync")]
    [InlineData(new[] { "npm", "run", "nothing" }, null)]
    [InlineData(new[] { "npm", "run" }, null)]
    [InlineData(new[] { "npm" }, null)]
    [InlineData(new[] { "npm", "frob", "units" }, "npm")]
    [InlineData(new[] { "npm", "run", "twice" }, "npm")]
    [InlineData(new[] { "npm", "run", "quoted" }, "npm")]
    [InlineData(new[] { "npm", "run", "unread" }, "npm")]
    [InlineData(new[] { "npm", "run", "round" }, "npm")]
    [InlineData(new[] { "npm", "--prefix", "web", "run", "dev" }, null)]
    public void AProjectScript_IsReadAsACommand_WhereEveryWordOfItIsPlain(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "test": "env CI=1 jest --ci",
                "units": "env DOTNET_NOLOGO=1 dotnet test",
                "suite": "ctest --test-dir build",
                "release": "npm run build",
                "build": "dotnet build -c Release",
                "dev": "vite",
                "sync": "rsync -av a b",
                "twice": "npm run dev && npm run dev",
                "quoted": "vite \"--port\" 3000",
                "unread": "$RUNNER --ci",
                "round": "npm run again",
                "again": "npm run round"
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Unchecked(_temp.Path)));
    }

    /// <summary>
    /// Each option of hermit's and puro's that takes the next word is read with it, before the command the launcher runs: none
    /// of its values is taken for that command, which would read the launcher light - but puro's --git-executable, whose value
    /// is a program it runs, read so whatever its command. Red for each such option its row does not hold (ProgramTable's
    /// RunsByCommand rows).
    /// </summary>
    [Theory]
    [InlineData("hermit", "--env", "exec")]
    [InlineData("hermit", "--cpu-profile", "exec")]
    [InlineData("hermit", "--mem-profile", "exec")]
    [InlineData("hermit", "--level", "exec")]
    [InlineData("hermit", "--lock-timeout", "exec")]
    [InlineData("hermit", "--user-config", "exec")]
    [InlineData("puro", "--pub-cache-dir", "flutter")]
    [InlineData("puro", "--root", "flutter")]
    [InlineData("puro", "--dir", "flutter")]
    [InlineData("puro", "--project", "flutter")]
    [InlineData("puro", "-p", "flutter")]
    [InlineData("puro", "--env", "flutter")]
    [InlineData("puro", "-e", "flutter")]
    [InlineData("puro", "--flutter-git-url", "flutter")]
    [InlineData("puro", "--engine-git-url", "flutter")]
    [InlineData("puro", "--dart-sdk-git-url", "flutter")]
    [InlineData("puro", "--releases-json-url", "flutter")]
    [InlineData("puro", "--flutter-storage-base-url", "flutter")]
    [InlineData("puro", "--log-level", "flutter")]
    public void ALaunchersOptionThatTakesAWord_IsReadWithIt_NeverAsItsCommand(string launcher, string option, string command)
    {
        Assert.Equal(new CommandsRun(launcher, null), HeavyCommands.Read([launcher, option, "web", command, "x"], Place(_temp.Path)));
        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read([launcher, "web", command, "x"], Place(_temp.Path)));
    }

    /// <summary>
    /// A script run more than once is read for what each run hands it: its project's directory, its words and the
    /// environment it is run in, as far as the reading asks it - and once where none of these differs. A script two others
    /// run with other words is read with both, its program light with each, or asked its version alone by one and heavy by
    /// the other; one run again past an env that sets pnpm's check to install runs that install's scripts; one past an env
    /// that sets what no reading asks is the one read already, and so is one run as another account whose home none asks;
    /// one whose name and text web's project has too is web's own there. One that runs itself is heavy by its manager's name, whatever words each turn adds, and so is one read again
    /// for other words that hands what it runs other words again, or in another environment it hands on, saying why. Red where a script
    /// read once is passed over in another
    /// environment or another project, or where the words it is handed are no part of what is read.
    /// </summary>
    [Theory]
    [InlineData("""{ "test": "npm run test -- --ci" }""", null, new[] { "npm", "test" }, "npm")]
    [InlineData("""{ "test": "npm run test -- --ci", "lint": "eslint ." }""", null, new[] { "npm", "run", "lint" }, null)]
    [InlineData("""{ "prebuild": "npm run bundle -- esm", "build": "npm run bundle -- cjs", "bundle": "rollup" }""", null, new[] { "npm", "run", "build" }, null)]
    [InlineData("""{ "prebuild": "npm run tool -- --version", "build": "npm run tool -- build", "tool": "dotnet" }""", null, new[] { "npm", "run", "build" }, "dotnet")]
    [InlineData("""{ "prego": "npm run a", "go": "env PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install npm run a", "a": "pnpm run lint", "lint": "eslint .", "postinstall": "dotnet build" }""", null, new[] { "npm", "run", "go" }, "dotnet")]
    [InlineData("""{ "prego": "npm run a", "go": "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=error npm run a", "a": "npm run b", "b": "pnpm run lint", "lint": "eslint ." }""", null, new[] { "npm", "run", "go" }, "npm|b")]
    [InlineData("""{ "prego": "env NODE_ENV=a npm run a", "go": "env NODE_ENV=b npm run a", "a": "npm run lint", "lint": "eslint ." }""", null, new[] { "npm", "run", "go" }, null)]
    [InlineData("""{ "prego": "env -i NODE_ENV=a npm run a", "go": "sudo env -i NODE_ENV=a npm run a", "a": "npm run lint", "lint": "eslint ." }""", null, new[] { "npm", "run", "go" }, null)]
    [InlineData("""{ "prego": "npm run a -- 1", "go": "npm run a -- 2", "a": "npm run lint", "lint": "eslint ." }""", null, new[] { "npm", "run", "go" }, "npm|lint")]
    [InlineData("""{ "build": "npm run compile", "compile": "eslint ." }""", """{ "build": "npm run compile", "compile": "dotnet build" }""", new[] { "npm", "--prefix", "web", "run", "build" }, "dotnet")]
    [InlineData("""{ "build": "npm run compile", "compile": "eslint ." }""", """{ "build": "npm run compile", "compile": "dotnet build" }""", new[] { "pnpm", "-C", "web", "run", "build" }, "dotnet")]
    [InlineData("""{ "build": "npm run compile", "compile": "eslint ." }""", """{ "build": "npm run compile", "compile": "dotnet build" }""", new[] { "yarn", "--cwd", "web", "build" }, "dotnet")]
    public void AScriptRunAgain_IsReadForWhatThatRunHandsIt(string scripts, string? web, string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", $$"""{ "scripts": {{scripts}} }""");

        if (web is not null)
        {
            _temp.WriteFile(Path.Combine("web", "package.json"), $$"""{ "scripts": {{web}} }""");
        }

        // After a '|', the script a script read again runs otherwise again, which the answer says.
        var (program, again) = heavy?.Split('|') is [var first, .. var rest] ? (first, rest.SingleOrDefault()) : (null, null);

        Assert.Equal(new CommandsRun(program, null, again is null ? null : RunOtherwiseAgain(program!, again, _temp.Path)), HeavyCommands.Read(argv, Unchecked(_temp.Path)));
    }

    /// <summary>Why a manager is heavy by its name for a script run otherwise again by one run otherwise again.</summary>
    private string RunOtherwiseAgain(string manager, string script, string directory)
        => $"'{manager}' is heavy by its name, for the script '{script}' of '{Path.TrimEndingDirectorySeparator(LinkPaths.StartedIn(_harness.FileSystem, directory))}' is run again with other words, as another account, "
            + "in another environment or by another spelling of its directory, by a script itself run again so";

    /// <summary>
    /// A variable that gives npm or pnpm an option that runs its command elsewhere is read as that option - npm's in any
    /// letter case, pnpm's whole in capitals or in none - so a command whose scripts here are light is heavy by the manager's
    /// name, saying the variable - and one that chooses npm's workspaces, here a project that names none, saying why they
    /// cannot be told too (NpmWorkspaces); and light where the variable holds nothing, or what leaves the command where it starts;
    /// where a word of the command names its directory, which stands over the variable; where the program only asks its
    /// version; and for yarn, which no variable moves. Past sudo, whose environment no reading tells, one may be set. Red
    /// where no variable is asked, where a name is asked in one letter case, or where what a variable holds is not judged as
    /// the option's value is (CommandPlace.Placed, DirectoryMoves.MovedBy).
    /// </summary>
    [Theory]
    [InlineData("PNPM_CONFIG_DIR=web", "pnpm run build", "in the directory its PNPM_CONFIG_DIR names, 'web'")]
    [InlineData("pnpm_config_dir=web", "pnpm run build", "in the directory its pnpm_config_dir names, 'web'")]
    [InlineData("PNPM_CONFIG_DIR=web", "pnpm --dir . run build", null)]
    [InlineData("PNPM_CONFIG_DIR=", "pnpm run build", null)]
    [InlineData("PNPM_CONFIG_GLOBAL=true", "pnpm run build", "*PNPM_CONFIG_GLOBAL=true")]
    [InlineData("PNPM_CONFIG_GLOBAL=false", "pnpm run build", null)]
    [InlineData("PNPM_CONFIG_DIR=web", "npm run build", null)]
    [InlineData("npm_config_workspaces=true", "npm run build", "*npm_config_workspaces=true|'{0}' names no packages for it to run in")]
    [InlineData("NPM_CONFIG_WORKSPACES=true", "npm run build", "*NPM_CONFIG_WORKSPACES=true|'{0}' names no packages for it to run in")]
    [InlineData("npm_config_workspaces=false", "npm run build", null)]
    [InlineData("Npm_Config_Workspace=web", "npm run build", "*Npm_Config_Workspace=web|its filter 'web' names none of the packages '{0}' names")]
    [InlineData("npm_config_workspace=", "npm run build", null)]
    [InlineData("npm_config_global=true", "npm run build", "*npm_config_global=true")]
    [InlineData("npm_config_location=global", "npm run build", "*npm_config_location=global")]
    [InlineData("npm_config_location=project", "npm run build", null)]
    [InlineData("npm_config_prefix=web", "npm run build", null)]
    [InlineData("npm_config_workspaces=true", "npm --version", null)]
    [InlineData("npm_config_workspaces=true", "pnpm run build", null)]
    [InlineData("npm_config_workspaces=true", "yarn run build", null)]
    [InlineData(null, "sudo npm run build", "where its npm_config_workspace may say, in the environment 'sudo' hands it, which no reading tells")]
    [InlineData(null, "sudo yarn run build", null)]
    public void AVariableThatMovesAManager_IsReadAsItsOption(string? variable, string command, string? where)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "build": "dotnet build" } }""");

        Dictionary<string, string?> variables = new() { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };
        var words = command.Split(' ');
        var moved = words.First(word => word != "sudo");
        var said = where is not ['*', .. var given] ? where
            : given.Split('|') is [var told, var why]
                ? $"{ProgramTable.RowOf(moved)!.Moves!.Untold!.Said}, given '{told}', and {string.Format(CultureInfo.InvariantCulture, why, Path.Combine(_temp.Path, "package.json"))}"
                : $"{ProgramTable.RowOf(moved)!.Moves!.Untold!.Said}, given '{given}'";
        var run = said is null ? new CommandsRun(null, null) : new CommandsRun(moved, null, $"'{moved}' is heavy by its name, for it runs its command {said}");

        if (variable is not null)
        {
            // Given by the line's own words, then by the environment it starts in.
            Assert.Equal(run, HeavyCommands.Read(["env", variable, .. words], Unchecked(_temp.Path)));

            variables[variable[..variable.IndexOf('=', StringComparison.Ordinal)]] = variable[(variable.IndexOf('=', StringComparison.Ordinal) + 1)..];
        }

        var names = EnvironmentVariables.NamesOnNamed(_harness.Platform.PlatformKey);
        var place = Place(_temp.Path) with
        {
            Variable = name => variables.FirstOrDefault(pair => string.Equals(pair.Key, name, names)).Value,
            Variables = () => variables,
        };

        Assert.Equal(run, HeavyCommands.Read(words, place));
    }

    /// <summary>
    /// The packages of its workspace npm's options choose - by a word before its command or after it, spelt -w, --workspace
    /// or --workspace=, by npm_config_workspace in any letter case, by --workspaces or -ws, the root's own project added by
    /// --include-workspace-root - are where the scripts it runs are read, each alone, and never the root's where it is not
    /// added: a package named by its name, by its path, or by the directory it is in; every package the root's workspaces
    /// name, a directory whose name starts with a '.' none, as npm's glob reads its '*'. A name no package has, which no tree
    /// tells, is heavy by npm's name, saying why, given by a word or by a variable alike, and so is a filter that is a pattern
    /// too and a word that may be any of the options. Red where the scripts read are the project's npm starts in, where a spelling is read by another reading, or
    /// where a package is chosen otherwise than npm chooses it (NpmWorkspaces.Chosen, CommandPlace.Chosen, MovesRead.Select).
    /// </summary>
    [Theory]
    [InlineData("eslint .", "dssharness test", "npm -w web run legs", null, null, "dssharness", null)]
    [InlineData("dssharness test", "jest --ci", "npm -w web run legs", null, "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm run legs -w web", null, "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm --workspace=web run legs", null, "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm run legs --workspace web", null, "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm -w site run legs", null, "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm -w ./web run legs", null, "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm run legs", "npm_config_workspace=web", "jest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm run legs", "NPM_CONFIG_WORKSPACE=site", "jest", null, null)]
    [InlineData("eslint .", "dssharness test", "npm run legs", "npm_config_workspace=web", null, "dssharness", null)]
    [InlineData("dssharness test", "jest --ci", "npm -w api run legs", null, "dotnet test on VSTest", null, null)]
    [InlineData("dssharness test", "jest --ci", "npm -w packages run legs", null, "dotnet test on VSTest", null, null)]
    [InlineData("dssharness test", "eslint .", "npm --workspaces run legs", null, "dotnet test on VSTest", null, null)]
    [InlineData("dssharness test", "eslint .", "npm -ws run legs", null, "dotnet test on VSTest", null, null)]
    [InlineData("dssharness test", "eslint .", "npm run legs", "npm_config_workspaces=true", "dotnet test on VSTest", null, null)]
    [InlineData("dssharness test", "eslint .", "npm -ws --include-workspace-root run legs", null, "dotnet test on VSTest", "dssharness", null)]
    [InlineData("dssharness test", "eslint .", "npm -ws -iwr run legs", null, "dotnet test on VSTest", "dssharness", null)]
    [InlineData("dssharness test", "eslint .", "npm -ws run legs", "npm_config_include_workspace_root=true", "dotnet test on VSTest", "dssharness", null)]
    [InlineData("eslint .", "dssharness test", "npm --workspaces run legs", null, "dotnet test on VSTest", "dssharness", null)]
    [InlineData("eslint .", "dssharness test", "npm -ws run legs", null, "dotnet test on VSTest", "dssharness", null)]
    [InlineData("eslint .", "dssharness test", "npm run legs", "npm_config_workspaces=true", "dotnet test on VSTest", "dssharness", null)]
    [InlineData("dssharness test", "jest --ci", "npm -w web run legs", "npm_config_workspace=packages", "jest", null, null)]
    [InlineData("eslint .", "eslint .", "npm -w nothere run legs", null, "npm", null, "{0}, given '-w', and its filter 'nothere' names none of the packages '{1}' names")]
    [InlineData("eslint .", "eslint .", "npm run legs", "npm_config_workspace=nothere", "npm", null, "{0}, given 'npm_config_workspace=nothere', and its filter 'nothere' names none of the packages '{1}' names")]
    [InlineData("eslint .", "eslint .", "npm -w web* run legs", null, "npm", null, "{0}, given '-w', and its filter 'web*' is read by npm as a pattern too, which no reading here follows")]
    [InlineData("eslint .", "eslint .", "npm -w a\0b run legs", null, "npm", null, "{0}, given '-w', and its filter 'a\0b' is no path, so it names no package")]
    [InlineData("eslint .", "eslint .", "npm --works web run legs", null, "npm", null, "{0}, given '--works', and '--works' may give any of the options that choose them")]
    public void TheWorkspacesNpmChooses_AreWhereItsScriptsAreRead(string root, string web, string command, string? variable, string? heavy, string? tool, string? why)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": ["web", "./packages/*"], "scripts": { "legs": "{{root}}" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), $$"""{ "name": "site", "scripts": { "legs": "{{web}}" } }""");
        _temp.WriteFile(Path.Combine("packages", "api", "package.json"), """{ "scripts": { "legs": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("packages", ".hidden", "package.json"), """{ "scripts": { "legs": "dssharness test" } }""");

        var said = why is null ? null
            : $"'npm' is heavy by its name, for it runs its command {string.Format(CultureInfo.InvariantCulture, why, ProgramTable.RowOf("npm")!.Moves!.Untold!.Said, Path.Combine(_temp.Path, "package.json"))}";
        var run = new CommandsRun(heavy, tool, said);
        var words = command.Split(' ');
        Dictionary<string, string?> variables = new() { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };

        if (variable is not null)
        {
            // Given by the line's own words, then by the environment it starts in.
            Assert.Equal(run, HeavyCommands.Read(["env", variable, .. words], Unchecked(_temp.Path)));

            variables[variable[..variable.IndexOf('=', StringComparison.Ordinal)]] = variable[(variable.IndexOf('=', StringComparison.Ordinal) + 1)..];
        }

        var names = EnvironmentVariables.NamesOnNamed(_harness.Platform.PlatformKey);
        var place = Place(_temp.Path) with
        {
            Variable = name => variables.FirstOrDefault(pair => string.Equals(pair.Key, name, names)).Value,
            Variables = () => variables,
        };

        Assert.Equal(run, HeavyCommands.Read(words, place));
    }

    /// <summary>
    /// A workspace npm_config_workspace names in two letter cases, which npm takes the last of in an order no reading tells,
    /// is untold: heavy by npm's name, saying so. Red where the first casing's value is taken for it (CommandPlace.Placed,
    /// CommandPlace.TextsInAnyCase).
    /// </summary>
    [Fact]
    public void AWorkspaceNamedInTwoLetterCases_IsUntold()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["web", "api"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("api", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        Dictionary<string, string?> variables = new(StringComparer.Ordinal) { ["npm_config_workspace"] = "web", ["NPM_CONFIG_WORKSPACE"] = "api" };
        var run = HeavyCommands.Read(
            ["npm", "run", "legs"],
            Unchecked(_temp.Path) with { Platform = PlatformNames.Linux, Variable = name => variables.GetValueOrDefault(name), Variables = () => variables });

        Assert.Equal(("npm", null, true), (run.Heavy, run.Tool, run.Why?.EndsWith(", and its npm_config_workspace is held in more than one letter case, which npm takes is untold", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The .npmrc of npm's project that gives its workspace or its workspaces is read by the one reading of what chooses
    /// the packages, as the variable and the word of the same option are: the packages it names, each of its list in
    /// order, or every one - a word or a variable of the option standing over it. Red where the file's setting is read as a
    /// move no reading tells, heavy by npm's name, or stands over a word or a variable (CommandPlace.Configured,
    /// ManagerSettings, MovingSetting.Values).
    /// </summary>
    [Theory]
    [InlineData("workspace=web", "npm run legs", "jest", null)]
    [InlineData("workspace=api", "npm run legs", "dotnet test on VSTest", null)]
    [InlineData("workspace[]=web\nworkspace[]=api", "npm run legs", "dotnet test on VSTest", null)]
    [InlineData("workspaces=true", "npm run legs", "dotnet test on VSTest", null)]
    [InlineData("workspaces=true", "npm -iwr run legs", "dotnet test on VSTest", "dssharness")]
    [InlineData("workspaces=true\ninclude-workspace-root=true", "npm run legs", "dotnet test on VSTest", "dssharness")]
    [InlineData("workspace=api", "npm -w web run legs", "jest", null)]
    [InlineData("workspace=api", "env npm_config_workspace=web npm run legs", "jest", null)]
    [InlineData("workspaces=true", "env npm_config_workspaces=false npm run legs", null, "dssharness")]
    public void ASettingsFileThatChoosesNpmsWorkspaces_IsReadAsTheirOption(string npmrc, string command, string? heavy, string? tool)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["web", "api"], "scripts": { "legs": "dssharness test" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("api", "package.json"), """{ "scripts": { "legs": "dotnet test" } }""");
        _temp.WriteFile(".npmrc", npmrc + "\n");

        Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Path)));
    }

    /// <summary>
    /// An .npmrc npm reads that gives its workspaces but lies outside the tree holds what no commit holds: which packages
    /// it chooses is untold, heavy by npm's name, saying the file and the tree - and the same file read where the tree holds
    /// it chooses the workspace npm starts in, light. Red where where the file lies is not asked (CommandPlace.Configured).
    /// </summary>
    [Fact]
    public void ASettingsFileThatChoosesNpmsWorkspacesOutsideTheTree_LeavesThemUntold()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["t"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("t", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        var path = _temp.WriteFile(".npmrc", "workspaces=true\n");
        var tree = _temp.Combine("t");

        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "legs"], Unchecked(tree)));
        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given 'workspaces=true' in '{path}', and '{path}' lies outside the tree '{tree}', so what it gives them no commit holds"),
            HeavyCommands.Read(["npm", "run", "legs"], Unchecked(tree) with { Tree = tree }));
    }

    /// <summary>
    /// npm_config_workspaces held in two letter cases that disagree - one that chooses every package, which drops the root's
    /// own project, and one that keeps that alone - is untold, which npm takes deciding: heavy by npm's name, saying so; one
    /// that adds the root's own project, set by any casing that sets it, adds packages alone, and is read as set. Red where
    /// the casing that chooses every package is taken (CommandPlace.Placed, CommandPlace.ApartInAnyCase).
    /// </summary>
    [Theory]
    [InlineData("npm_config_workspaces", "true", "NPM_CONFIG_WORKSPACES", "false", "npm run legs", "npm", "npm_config_workspaces=true")]
    [InlineData("npm_config_workspaces", "false", "NPM_CONFIG_WORKSPACES", "true", "npm run legs", "npm", "NPM_CONFIG_WORKSPACES=true")]
    [InlineData("npm_config_include_workspace_root", "true", "NPM_CONFIG_INCLUDE_WORKSPACE_ROOT", "false", "npm -w web run legs", "dotnet test on VSTest", null)]
    public void AFlagChoosingNpmsWorkspacesInTwoLetterCasesThatDisagree_IsUntold(string name, string value, string other, string otherValue, string command, string heavy, string? given)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["web"], "scripts": { "legs": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        Dictionary<string, string?> variables = new(StringComparer.Ordinal) { [name] = value, [other] = otherValue };

        Assert.Equal(
            given is null
                ? new CommandsRun(heavy, null)
                : new CommandsRun(heavy, null, $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given '{given}', and its npm_config_workspaces is held in more than one letter case, which npm takes is untold"),
            HeavyCommands.Read(
                command.Split(' '),
                Unchecked(_temp.Path) with { Platform = PlatformNames.Linux, Variable = each => variables.GetValueOrDefault(each), Variables = () => variables }));
    }

    /// <summary>
    /// A directory npm's --prefix or -C names is its root itself, as npm's loadLocalPrefix takes a prefix given on its
    /// command line: no walk above it, no workspace implied - its filters and its --workspaces resolved against that root's
    /// own packages, its root's own project added there. Red where the walk above the prefix finds a root whose workspaces
    /// hold it (NpmWorkspaces.RootOf, CommandPlace.NpmRooted).
    /// </summary>
    [Theory]
    [InlineData("npm --prefix web -ws run legs", "jest")]
    [InlineData("npm -C web -w a run legs", "jest")]
    [InlineData("npm --prefix web -w web run legs", "npm")]
    [InlineData("npm --prefix web -iwr -ws run legs", "jest")]
    public void ADirectoryNpmsPrefixNames_IsItsRootItself(string command, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["web"], "scripts": { "legs": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "workspaces": ["a"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("web", "a", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Path)).Heavy);
    }

    /// <summary>
    /// npm installs at its root, and runs that root's scripts and its packages', whichever packages its options choose - by a
    /// word or by its root's .npmrc - and where its --prefix names that root, it is the root still where the install is read
    /// in a package chosen from it: heavy by npm's name, saying the root's file, though the package's own scripts are light.
    /// Red where the directory npm's words name is taken to be each package its options choose (CommandPlace.NpmRooted,
    /// RunnerTree.Npm, RunnerStart.WorkspaceAt).
    /// </summary>
    [Theory]
    [InlineData("npm --prefix web -w a install", null)]
    [InlineData("npm --prefix web -ws install", null)]
    [InlineData("npm -C web install", "workspaces=true\n")]
    public void AnInstallInAWorkspaceChosenUnderNpmsPrefix_RunsItsRootsScripts(string command, string? npmrc)
    {
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "workspaces": ["a"], "scripts": { "install": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("web", "a", "package.json"), "{}");

        if (npmrc is not null)
        {
            _temp.WriteFile(Path.Combine("web", ".npmrc"), npmrc);
        }

        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine("web")));

        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for its install runs the scripts of each package of the workspace '{Path.Combine(root, "package.json")}' names, which are not read"),
            HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Path)));
    }

    /// <summary>
    /// The root npm takes for a command is the one its own words give it, wherever the command is read: in a package the
    /// root its --prefix names reaches by a link that leads beside it, whose own walk finds no root, heavy by npm's name for
    /// the root's scripts; and, where its words turn its workspaces off, the member it starts in alone, light though a
    /// project above names it. Red where the place it is read in finds the root again (CommandPlace.Runner, RunnerTree.Npm).
    /// </summary>
    [Theory]
    [InlineData(".", "npm --prefix web -w a install", "npm")]
    [InlineData("web/own", "npm install", "npm")]
    [InlineData("web/own", "npm --no-workspaces install", null)]
    public void AnInstall_IsOfTheRootItsOwnWordsGive_WhereverItIsRead(string start, string command, string? heavy)
    {
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "workspaces": ["a", "own"], "scripts": { "install": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("web", "own", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("libs", "a", "package.json"), "{}");
        TestLinks.DirectoryLink(_temp.Combine("web", "a"), _temp.Combine("libs", "a"));

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine(start.Split('/')))).Heavy);
    }

    /// <summary>
    /// A directory npm's --prefix names by a link is its root where the link leads: a filter that is a path names a package
    /// there - one read from the prefix, and one given whole by the link - so the package it names is read, and one the
    /// root's workspaces do not name is said so. On Windows a filter's '\' parts names as its '/' does, a package or the directory
    /// it is in named so alike; elsewhere npm reads it as a pattern's. Red where a filter given by the link is not read as the
    /// root's own path (NpmRoot.Filtered, NpmRoot.Said), or a path of Windows' own as a pattern (NpmWorkspaces.IsPattern,
    /// NpmRoot.Holding).
    /// </summary>
    /// <param name="filter">The filter; one that begins with a '*' given whole, from the link.</param>
    /// <param name="heavy">The heavy program read: the package's own, or npm where the filter names none.</param>
    [Theory]
    [InlineData("libs/a", "jest")]
    [InlineData("*libs/a", "jest")]
    [InlineData("libs", "jest")]
    [InlineData("libs/b", "npm")]
    [InlineData("libs\\a", "jest")]
    [InlineData("libs\\..\\libs", "jest")]
    [InlineData("libs\\*", "npm")]
    public void ADirectoryNpmsPrefixNamesByALink_IsItsRootWhereItLeads(string filter, string heavy)
    {
        _temp.WriteFile(Path.Combine("packages", "app", "package.json"), """{ "workspaces": ["libs/a"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("packages", "app", "libs", "a", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        TestLinks.DirectoryLink(_temp.Combine("app"), _temp.Combine("packages", "app"));

        var given = filter[0] == '*' ? Path.Combine([_temp.Combine("app"), .. filter[1..].Split('/')]) : filter;

        // Where the system's names may hold a '\', it parts none.
        heavy = OperatingSystem.IsWindows() || !filter.Contains('\\') ? heavy : "npm";

        Assert.Equal(heavy, HeavyCommands.Read(["npm", "--prefix", "app", "-w", given, "run", "legs"], Unchecked(_temp.Path)).Heavy);
    }

    /// <summary>
    /// The .npmrc of a root npm's --prefix names by a link that leads out of the tree holds what no commit holds: which
    /// packages it chooses is untold, heavy by npm's name, saying the file where it is. Red where the root is kept as it is
    /// spelt, its file judged by the link's own place, in the tree (CommandPlace.NpmRooted, CommandPlace.Configured).
    /// </summary>
    [Fact]
    public void TheNpmrcOfAPrefixThatLeadsOutOfTheTree_LeavesItsWorkspacesUntold()
    {
        _temp.WriteFile(Path.Combine("out", "package.json"), """{ "workspaces": ["a"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("out", "a", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("out", ".npmrc"), "workspaces=true\n");
        _temp.WriteFile(Path.Combine("tree", "package.json"), "{}");
        TestLinks.DirectoryLink(_temp.Combine("tree", "app"), _temp.Combine("out"));

        var tree = _temp.Combine("tree");
        var file = Path.Combine(Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine("out"))), ".npmrc");

        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given 'workspaces=true' in '{file}', and '{file}' lies outside the tree '{tree}', so what it gives them no commit holds"),
            HeavyCommands.Read(["npm", "--prefix", "app", "run", "legs"], Unchecked(tree) with { Tree = tree }));
    }

    /// <summary>
    /// The .npmrc npm finds where it starts by a link that leads out of the tree holds what no commit holds too: on Windows,
    /// which keeps npm in the link, said where the link spells it. Red where the file is judged by that spelling, in the
    /// tree (CommandPlace.Configured).
    /// </summary>
    [Fact]
    public void TheNpmrcOfAStartThatLeadsOutOfTheTree_LeavesItsWorkspacesUntold()
    {
        _temp.WriteFile(Path.Combine("out", "package.json"), """{ "workspaces": ["a"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("out", "a", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("out", ".npmrc"), "workspaces=true\n");
        Directory.CreateDirectory(_temp.Combine("tree"));
        TestLinks.DirectoryLink(_temp.Combine("tree", "app"), _temp.Combine("out"));

        var tree = _temp.Combine("tree");
        var start = _temp.Combine("tree", "app");
        var file = Path.Combine(OperatingSystem.IsWindows() ? start : Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(start)), ".npmrc");

        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given 'workspaces=true' in '{file}', and '{file}' lies outside the tree '{tree}', so what it gives them no commit holds"),
            HeavyCommands.Read(["npm", "run", "legs"], Unchecked(start) with { Tree = tree }));
    }

    /// <summary>
    /// npm reads its filters from where it starts where that lies in the root its --prefix names, else from that root: from
    /// apps/web, '.' is apps/web and '../../tools' the root's tools. Red where they are read from the prefix whatever npm
    /// starts in (NpmRoot.Started).
    /// </summary>
    [Theory]
    [InlineData("apps/web", "npm --prefix ../.. -w . run legs", "jest")]
    [InlineData("apps/web", "npm --prefix ../.. -w ../../tools run legs", "dotnet test on VSTest")]
    [InlineData("apps/web", "npm --prefix ../.. -w tools run legs", "dotnet test on VSTest")]
    [InlineData("apps", "npm --prefix ../tools -w ./in run legs", "cargo")]
    public void NpmsFiltersUnderItsPrefix_AreReadFromWhereItStarts_WhereThatIsInIt(string start, string command, string heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["apps/*", "tools"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("apps", "web", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("tools", "package.json"), """{ "workspaces": ["in"], "scripts": { "legs": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("tools", "in", "package.json"), """{ "scripts": { "legs": "cargo test" } }""");

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine(start.Split('/')))).Heavy);
    }

    /// <summary>
    /// What npm reads of a project is told by each command's own words: one that turns its workspaces off reads its
    /// project's .npmrc, light, and the next of the same line, from the same directory, its root's, which runs it elsewhere -
    /// a script's command among them, whose npm reads the root's though the npm that runs the script does not.
    /// Red where what one command's root says is kept for another's from that directory (ManagerSettings.Moving).
    /// </summary>
    [Theory]
    [InlineData("npm run go", "npm")]
    [InlineData("npm --no-workspaces run go", "npm")]
    [InlineData("npm --no-workspaces run build", null)]
    public void WhatNpmReadsOfAProject_IsToldByEachCommandsOwnWords(string command, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["p"] }""");
        _temp.WriteFile(".npmrc", "global=true\n");
        _temp.WriteFile(Path.Combine("p", "package.json"), """{ "scripts": { "prego": "npm --no-workspaces run build", "go": "npm run build", "build": "eslint ." } }""");

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine("p"))).Heavy);
    }

    /// <summary>
    /// A directory npm's --prefix names is its root though it holds no package.json: the .npmrc npm reads is that
    /// directory's, never the one of a project above it. Red where the root is walked up to from the prefix
    /// (CommandPlace.NpmRooted).
    /// </summary>
    [Theory]
    [InlineData("npm --prefix pkg/src run build", null)]
    [InlineData("npm --prefix pkg run build", "npm")]
    public void ADirectoryNpmsPrefixNames_IsItsRootWithoutAPackageJson(string command, string? heavy)
    {
        _temp.WriteFile(Path.Combine("pkg", "package.json"), """{ "scripts": { "build": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("pkg", ".npmrc"), "global=true\n");
        Directory.CreateDirectory(_temp.Combine("pkg", "src"));

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Path)).Heavy);
    }

    /// <summary>
    /// A project above the one npm reads whose workspaces do not hold it is not npm's root: its .npmrc is not read, and an
    /// install runs in the project alone, not in the packages of the one above - one whose workspaces hold it is the root,
    /// whose .npmrc (here global=true) runs npm elsewhere and whose install runs its packages' scripts, unread, heavy by
    /// npm's name. Red where any project above that names packages is read as the root (NpmWorkspaces.RootOf, asked by
    /// ManagerSettings.OfNpm and RunnerStart's workspace of an install).
    /// </summary>
    [Theory]
    [InlineData("other", "npm run build", null)]
    [InlineData("other", "npm install", null)]
    [InlineData("p", "npm run build", "npm")]
    [InlineData("p", "npm install", "npm")]
    public void AProjectAboveWhoseWorkspacesHoldNotTheOneNpmReads_IsNotItsRoot(string workspaces, string command, string? heavy)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": ["{{workspaces}}"], "scripts": {} }""");
        _temp.WriteFile(".npmrc", "global=true\n");
        _temp.WriteFile(Path.Combine("other", "package.json"), """{ "scripts": { "install": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("p", "package.json"), """{ "scripts": { "build": "eslint ." } }""");

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine("p"))).Heavy);
    }

    /// <summary>
    /// npm run where a word makes it run in another directory than its project's, or where nothing chooses a workspace, reads
    /// what it did before: a project above whose workspaces hold the one npm starts in names that one, so its scripts are
    /// read alike, and the root's own beside it where it is added - but not its other packages; none chosen where its words
    /// turn workspaces off, the root's own not added then. Red where the root above is read for the project, where the
    /// path npm names itself by is read as a pattern - the tree under a directory whose name holds a '(' - or where the
    /// root's own is not added (NpmWorkspaces.Chosen, NpmWorkspaces.RootOf).
    /// </summary>
    [Theory]
    [InlineData("npm run legs", "jest", null)]
    [InlineData("npm --include-workspace-root run legs", "jest", "dssharness")]
    [InlineData("npm --no-workspaces --include-workspace-root run legs", "jest", null)]
    public void AWorkspaceNpmStartsIn_IsTheOneItChooses(string command, string heavy, string? tool)
    {
        // Under a directory whose name holds a character a pattern reads as its own, as a path npm gives itself may.
        _temp.WriteFile(Path.Combine("a(b)", "package.json"), """{ "workspaces": ["web", "api"], "scripts": { "legs": "dssharness test" } }""");
        _temp.WriteFile(Path.Combine("a(b)", "web", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("a(b)", "api", "package.json"), """{ "scripts": { "legs": "dotnet test" } }""");

        Assert.Equal(
            new CommandsRun(heavy, tool),
            HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine("a(b)", "web"))));
    }

    /// <summary>
    /// npm's workspaces chosen where no package.json names any - none at its project, none above - are untold, said as a
    /// file missing, never as one that names nothing. Red where a root with no file is read as one whose workspaces name
    /// none (NpmWorkspaces.Chosen).
    /// </summary>
    [Fact]
    public void WorkspacesChosenWhereNoPackageJsonIs_AreSaidAsMissing()
    {
        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var run = HeavyCommands.Read(["npm", "-ws", "run", "legs"], Unchecked(root));

        Assert.Equal(("npm", true), (run.Heavy, run.Why?.EndsWith($", and no package.json at '{root}' names any workspace", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A package a root's workspaces name by a directory whose name starts with a '.' is a package by its path and by its
    /// name, but never by the directory it is in, as npm's glob of that directory's '*' passes over a name starting with a '.'. Red where
    /// such a package is taken by the directory it is in (NpmWorkspaces.Chosen, its packages by the directory they are in).
    /// </summary>
    [Theory]
    [InlineData("npm -w packages run legs", "dotnet test on VSTest", null)]
    [InlineData("npm -w packages/.hidden run legs", null, "dssharness")]
    public void APackageWhoseDirectoryStartsWithADot_IsNotChosenByTheDirectoryItIsIn(string command, string? heavy, string? tool)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["packages/.hidden", "packages/api"], "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("packages", ".hidden", "package.json"), """{ "scripts": { "legs": "dssharness test" } }""");
        _temp.WriteFile(Path.Combine("packages", "api", "package.json"), """{ "scripts": { "legs": "dotnet test" } }""");

        Assert.Equal(new CommandsRun(heavy, tool), HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Path)));
    }

    /// <summary>
    /// The packages npm's --workspaces chooses are found in steps linear in them and in the patterns that name them, and
    /// each package a filter chooses in steps linear in the filters: each pattern followed once, each directory it names
    /// listed once, each filter looked up. Red where each filter is matched against every package, or a package's
    /// directory is looked for again for each (NpmWorkspaces.Packages, NpmWorkspaces.Chosen).
    /// </summary>
    [Fact]
    public void TheWorkspacesNpmChooses_AreFoundInStepsLinearInThem()
    {
        LinearWork.Holds(
            count =>
            {
                _temp.WriteFile("package.json", """{ "workspaces": ["packages/*"], "scripts": {} }""");

                for (var at = 0; at < count; at++)
                {
                    _temp.WriteFile(Path.Combine("packages", $"p{at:D6}", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                }

                var words = new List<string> { "npm", "run", "legs" };
                words.AddRange(Enumerable.Range(0, count).SelectMany(at => new[] { "-w", $"p{at:D6}" }));

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(words, Unchecked(_temp.Path)));
            },
            20,
            "filters and packages");
    }

    /// <summary>
    /// A directory the patterns of a workspace's packages reach by more than one of their names - packages by '*/*' and by
    /// 'packages/*', packages/a by '*/a' and by 'packages/a' too - is listed once, asked of once, and each package there
    /// looked up once, the packages chosen each once in the order the patterns name them. Red where a directory is listed
    /// again for each name that reaches it, a path asked of again, or a package's links looked up again for each pattern
    /// that names it (NpmWorkspaces.Packages).
    /// </summary>
    [Fact]
    public void ADirectoryThePatternsReachMoreThanOnce_IsAskedOfOnce()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["*/*", "packages/*", "*/a", "packages/a"] }""");
        _temp.WriteFile(Path.Combine("packages", "a", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("packages", "b", "package.json"), "{}");

        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var files = new CountedFiles(_harness.FileSystem);
        var npm = ProgramTable.RowOf("npm")!.Moves!.Selecting!;
        var chosen = NpmWorkspaces.Chosen(
            NpmIn(files, root, new ProjectScripts()),
            npm,
            new WorkspacesSelected { All = true });

        Assert.Equal<string>([Path.Combine(root, "packages", "a"), Path.Combine(root, "packages", "b")], chosen.Directories!);
        Assert.Empty(files.Asked.Where(pair => pair.Value > 1).Select(pair => pair.Key));
    }

    /// <summary>
    /// A package npm's workspaces name by a link is named, and placed, by the path npm gives it, and run where that leads: a
    /// filter that is the directory the link is in chooses it, and one that is the link's path; two paths that lead to one
    /// place are two packages of one name, which npm refuses; and the project where the link leads is none npm takes a root above for,
    /// as npm compares that path with the one it starts in - which is the link's on Windows, so there npm started by it has
    /// that root (LinkPaths.StartedIn). Red where a package is placed by where its link leads
    /// (NpmPackages.In, NpmPackages.At), or a second path to it is read as the first (NpmWorkspaces.Packages).
    /// </summary>
    [Theory]
    [InlineData("", "npm -w packages run legs", "dotnet test on VSTest")]
    [InlineData("", "npm -w packages/b run legs", "dotnet test on VSTest")]
    [InlineData("", "npm -w again run legs", "npm")]
    [InlineData("", "npm -w libs/b run legs", "npm")]
    [InlineData("libs/b", "npm run light", null)]
    [InlineData("packages/a", "npm run legs", "npm")]
    [InlineData("packages/b", "npm run light", "*npm")]
    public void APackageNpmNamesByALink_IsPlacedByThePathNpmGivesIt(string start, string command, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["packages/*", "again/*"] }""");
        _temp.WriteFile(Path.Combine("packages", "a", "package.json"), """{ "name": "a", "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("libs", "b", "package.json"), """{ "name": "b", "scripts": { "legs": "dotnet test", "light": "eslint ." } }""");
        TestLinks.DirectoryLink(_temp.Combine("packages", "b"), _temp.Combine("libs", "b"));

        if (command.Contains("again", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(_temp.Combine("again"));
            TestLinks.DirectoryLink(_temp.Combine("again", "b"), _temp.Combine("libs", "b"));
        }

        if (start.Length > 0)
        {
            _temp.WriteFile(".npmrc", "global=true\n");
        }

        // One that begins with a '*' is heavy so on Windows alone.
        heavy = heavy?[0] != '*' ? heavy : OperatingSystem.IsWindows() ? heavy[1..] : null;

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/')))).Heavy);
    }

    /// <summary>
    /// npm and yarn read their words, and look above themselves for their project, from the directory their process finds
    /// itself in (LinkPaths.StartedIn): where its links lead on Linux and macOS, as it is given on Windows. So from tools, a
    /// link to packages/tools, ../web is packages/web there and web here - npm's root, the scripts it runs and its install's
    /// packages alike, yarn's --cwd too; and in packages/b, a link to libs/b, npm's project is packages/b on Windows, which
    /// its root names, whose install runs there, and libs/b elsewhere, which none names - started there by a script of npm's
    /// -w too. Red where either is read from where its links lead on every system, or as it is spelt on every one
    /// (CommandPlace.Moved, CommandPlace.Project, NpmRoot.Placed).
    /// </summary>
    /// <param name="start">Where the command starts.</param>
    /// <param name="command">The command.</param>
    /// <param name="windows">What it is heavy by on Windows; none where it is light.</param>
    /// <param name="elsewhere">What it is heavy by on Linux and macOS.</param>
    [Theory]
    [InlineData("tools", "npm --prefix ../web run legs", "jest", null)]
    [InlineData("tools", "npm --prefix ../web install", "npm", null)]
    [InlineData("tools", "npm --prefix ../web -w a run legs", "cargo", "npm")]
    [InlineData("tools", "yarn --cwd ../web run legs", "jest", null)]
    [InlineData("packages/b", "npm install", "npm", null)]
    [InlineData("", "npm -w packages/b run go", "npm", null)]
    [InlineData("", "npm --prefix app -w a run go", "jest", null)]
    public void AStartReachedByALink_IsWhereItsSystemSaysAProcessIs(string start, string command, string? windows, string? elsewhere)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["packages/*"], "scripts": { "install": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "workspaces": ["a"], "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("web", "a", "package.json"), """{ "scripts": { "legs": "cargo test" } }""");
        _temp.WriteFile(Path.Combine("packages", "web", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("packages", "tools", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("libs", "b", "package.json"), """{ "scripts": { "go": "npm install", "install": "eslint ." } }""");
        TestLinks.DirectoryLink(_temp.Combine("tools"), _temp.Combine("packages", "tools"));
        TestLinks.DirectoryLink(_temp.Combine("packages", "b"), _temp.Combine("libs", "b"));
        _temp.WriteFile(Path.Combine("packages", "app", "package.json"), """{ "workspaces": ["a"] }""");
        _temp.WriteFile(Path.Combine("packages", "app", "a", "package.json"), """{ "scripts": { "go": "npm --prefix ../../web run legs" } }""");
        TestLinks.DirectoryLink(_temp.Combine("app"), _temp.Combine("packages", "app"));

        Assert.Equal(
            OperatingSystem.IsWindows() ? windows : elsewhere,
            HeavyCommands.Read(command.Split(' '), Unchecked(start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/')))).Heavy);
    }

    /// <summary>
    /// A command whose words move it to a text that is no path, or start it at one before its manager moves, runs scripts that
    /// cannot be told, so it is heavy by its manager's name. Red where such a text made whole is raised as a fault of the
    /// harness's own (LinkPaths.Whole), by ProjectScripts.Leads, by NpmRooted, or on Windows by LinkPaths.StartedIn.
    /// </summary>
    /// <param name="heavy">The manager.</param>
    /// <param name="words">The command, '%' where no path can hold the character.</param>
    [Theory]
    [InlineData("pnpm", "pnpm --dir a%b test")]
    [InlineData("npm", "npm --prefix a%b test")]
    [InlineData("yarn", "yarn --cwd a%b test")]
    [InlineData("yarn", "env -C a%b yarn --cwd x test")]
    public void AManagerMovedToATextThatIsNoPath_IsHeavyByItsName(string heavy, string words)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "test": "eslint ." } }""");

        Assert.Equal(heavy, HeavyCommands.Read(words.Replace('%', '\0').Split(' '), Unchecked(_temp.Path)).Heavy);
    }

    /// <summary>
    /// A script that runs itself by a link back to its own project runs round, whatever its directory is spelt at each turn: it
    /// is one script by where its project is (HeavyCommands' ScriptAt), so its reading ends, heavy by npm's name.
    /// </summary>
    [Fact]
    public void AScriptThatRunsItselfByALink_RunsRound()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "legs": "npm --prefix self run legs" } }""");
        TestLinks.DirectoryLink(_temp.Combine("self"), _temp.Path);

        Assert.Equal(new CommandsRun("npm", null), HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Path)));
    }

    /// <summary>
    /// Scripts that run the next project's by two links to it each are read in steps linear in them, though the ways they
    /// spell its directory double at each: light where each is one directory, and on Windows, which keeps each link, read
    /// once more by the other and no further, heavy by npm's name, saying why.
    /// </summary>
    [Fact]
    public void ScriptsReachedByTwoLinksEach_AreReadInWorkLinearInThem()
        => LinearWork.Holds(
            count =>
            {
                for (var at = 0; at <= count; at++)
                {
                    var here = Path.Combine($"at{count:D2}", $"d{at:D2}");

                    _temp.WriteFile(
                        Path.Combine(here, "package.json"),
                        at == count
                            ? $$"""{ "scripts": { "legs{{at:D2}}": "eslint ." } }"""
                            : $$"""{ "scripts": { "prelegs{{at:D2}}": "npm --prefix one run legs{{at + 1:D2}}", "legs{{at:D2}}": "npm --prefix two run legs{{at + 1:D2}}" } }""");

                    // The same scene may be made again for the same count.
                    if (at > 0 && !Directory.Exists(_temp.Combine($"at{count:D2}", $"d{at - 1:D2}", "two")))
                    {
                        TestLinks.DirectoryLink(_temp.Combine($"at{count:D2}", $"d{at - 1:D2}", "one"), _temp.Combine(here));
                        TestLinks.DirectoryLink(_temp.Combine($"at{count:D2}", $"d{at - 1:D2}", "two"), _temp.Combine(here));
                    }
                }

                var heavy = !OperatingSystem.IsWindows()
                    ? new CommandsRun(null, null)
                    : new CommandsRun(
                        "npm",
                        null,
                        RunOtherwiseAgain("npm", $"legs{count:D2}", _temp.Combine([$"at{count:D2}", "d00", .. Enumerable.Repeat("one", count - 2), "two", "one"])));

                return () => Assert.Equal(heavy, HeavyCommands.Read(["npm", "run", "legs00"], Unchecked(_temp.Combine($"at{count:D2}", "d00"))));
            },
            8,
            "projects, each reached by two links",
            most: count => 20_000L * count);

    /// <summary>
    /// A package that gives itself no name has its directory's, after its scope's where that is in one - '@one/dir', as npm's
    /// name-from-folder gives it - so two of one directory's name in two scopes are two. Red where the directory's alone is
    /// its name (NpmWorkspaces.Packages).
    /// </summary>
    [Theory]
    [InlineData("npm -w @one/dir run legs", "jest")]
    [InlineData("npm -w @two/dir run legs", "dotnet test on VSTest")]
    [InlineData("npm -w dir run legs", "npm")]
    public void APackageWithNoName_HasItsDirectorysAfterItsScopes(string command, string heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["packages/@one/*", "packages/@two/*"] }""");
        _temp.WriteFile(Path.Combine("packages", "@one", "dir", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("packages", "@two", "dir", "package.json"), """{ "scripts": { "legs": "dotnet test" } }""");

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Path)).Heavy);
    }

    /// <summary>
    /// The workspace npm starts in, which its root names for it, is never one in its directory, which a
    /// filter that names that directory by './' chooses too, and '.' does not, for npm's glob of it holds it to a path that
    /// begins so. Red where it is read as such a filter (NpmWorkspaces.Choose), or '.' as one (NpmRoot.Holding).
    /// </summary>
    [Theory]
    [InlineData("npm run legs", null)]
    [InlineData("npm -w . run legs", null)]
    [InlineData("npm -w ./ run legs", "dotnet test on VSTest")]
    public void TheWorkspaceNpmStartsIn_IsNoneOfThePackagesInItsDirectory(string command, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["p/q", "p"] }""");
        _temp.WriteFile(Path.Combine("p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("p", "q", "package.json"), """{ "scripts": { "legs": "dotnet test" } }""");

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine("p"))).Heavy);
    }

    /// <summary>
    /// The workspace npm starts in is named to it by its whole path, which both of npm's globs read as any filter: the second,
    /// its path said from the root, names from where npm starts the packages of a directory of that path there, whose scripts
    /// run too, whether a word of the command chooses any or none does. Red where that package is taken by its own path alone
    /// (NpmWorkspaces.Choose), or asked for only where a word chooses some (CommandPlace.Chosen).
    /// </summary>
    [Theory]
    [InlineData("npm run legs")]
    [InlineData("npm --include-workspace-root run legs")]
    public void TheWorkspaceNpmStartsIn_IsReadByBothOfNpmsGlobs(string command)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["p", "p/p/*"] }""");
        _temp.WriteFile(Path.Combine("p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("p", "p", "x", "package.json"), """{ "scripts": { "legs": "jest" } }""");

        Assert.Equal("jest", HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine("p"))).Heavy);
    }

    /// <summary>
    /// A filter chooses the packages of two directories, as npm's two globs of it read them: the one it names as it is written,
    /// from where npm reads its filters, and the one that what it names from where npm starts, said from the root, names from
    /// there - never the package npm starts in or below, whose path from there no glob matches, but by its own path. Red where
    /// either is not read (NpmRoot.Holding): the second chooses packages whose scripts are then not read, and
    /// leaves one npm takes said to name none; or where that package is taken with those beside it (NpmRoot.IsFrom).
    /// </summary>
    /// <param name="start">Where npm starts.</param>
    /// <param name="command">The command.</param>
    /// <param name="heavy">What it is heavy by; none where it is light.</param>
    [Theory]
    [InlineData("web/apps/in", "npm -w ../../packages run legs", "jest")]
    [InlineData("web/apps/in", "npm -w ./../../packages run legs", null)]
    [InlineData("web/apps/in", "npm -w packages run legs", "jest")]
    [InlineData("web", "npm -w packages run legs", null)]
    [InlineData("web", "npm -w apps/in/packages run legs", "jest")]
    [InlineData("", "npm --prefix web -w web/packages run legs", null)]
    [InlineData("", "npm --prefix web -w packages run legs", null)]
    [InlineData("", "npm --prefix web -w web/apps/in/packages run legs", "jest")]
    [InlineData("", "npm --prefix web -w web/gone run legs", "npm")]
    [InlineData("web/tools/h", "npm -w .. run legs", null)]
    [InlineData("web/tools/h/src", "npm -w ../.. run legs", null)]
    [InlineData("web/tools/h/src", "npm -w .. run legs", "jest")]
    [InlineData("web/apps/in", "npm -w .. run legs", "npm")]
    public void AFilter_ChoosesThePackagesOfTheTwoDirectoriesNpmsGlobsNameByIt(string start, string command, string? heavy)
    {
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "workspaces": ["packages/*", "apps/in", "apps/in/packages/*", "tools/*"] }""");
        _temp.WriteFile(Path.Combine("web", "packages", "a", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("web", "apps", "in", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("web", "apps", "in", "packages", "b", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("web", "tools", "h", "package.json"), """{ "scripts": { "legs": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("web", "tools", "l", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine("web", "tools", "h", "src"));

        Assert.Equal(heavy, HeavyCommands.Read(command.Split(' '), Unchecked(start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/')))).Heavy);
    }

    /// <summary>
    /// The path of the workspace npm starts in, said from the root, is a pattern to npm's second glob where it holds one of
    /// minimatch's characters, so it may choose any package below: heavy by npm's name, saying why, where the root names one
    /// there or its packages cannot be told, and read alone where it names none. Red where it is taken for the directory of that
    /// name (NpmWorkspaces.Choose, NpmRoots.Beside).
    /// </summary>
    /// <param name="workspaces">What the root names.</param>
    /// <param name="why">Why npm is heavy by its name; none where the project's own script is read.</param>
    [Theory]
    [InlineData("\"*\", \"*/p/*\"", "'[p]', as its root names it, is read by npm as a pattern too, which no reading here follows")]
    [InlineData("\"*\"", null)]
    [InlineData("\"*/**\"", "'ROOT' names its packages by '*/**', which no reading here follows")]
    public void TheWorkspaceNpmStartsIn_WhosePathIsAPattern_LeavesNpmHeavyWhereAPackageIsBelow(string workspaces, string? why)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": [{{workspaces}}] }""");
        _temp.WriteFile(Path.Combine("[p]", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("[p]", "p", "x", "package.json"), """{ "scripts": { "legs": "jest" } }""");

        var json = Path.Combine(Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path)), "package.json");

        Assert.Equal(
            why is null
                ? new CommandsRun(null, null)
                : new CommandsRun("npm", null, $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and {why.Replace("ROOT", json, StringComparison.Ordinal)}"),
            HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine("[p]"))));
    }

    /// <summary>
    /// A path from the root that begins with a <c>!</c> is, to npm's second glob, all it does not say, and one with a brace
    /// may be a <c>..</c>, so each may choose any package the root names, beside where npm starts too: heavy by npm's name,
    /// saying why, where it names another, whether a filter is given or none, the one given from <c>./</c> too; two of them
    /// say the same as none, and a path that reads a class chooses below alone. Red where only the packages below are asked
    /// of for such a path, or of the one npm starts in alone (NpmWorkspaces.Matches, ReachesOut).
    /// </summary>
    /// <param name="workspaces">What the root names.</param>
    /// <param name="project">The directory npm starts in.</param>
    /// <param name="beside">Whether another package stands beside it.</param>
    /// <param name="command">The command.</param>
    /// <param name="pattern">The path npm reads as a pattern; none where the project's own script is read.</param>
    [Theory]
    [InlineData("\"*\"", "!p", true, "npm run legs", "!p")]
    [InlineData("\"*\"", "!p", false, "npm run legs", null)]
    [InlineData("\"*\"", "!p", true, "npm -w q run legs", "!p/q")]
    [InlineData("\"*\"", "!p", true, "npm -w ./q run legs", "!p/q")]
    [InlineData("\"*\"", "!!p", true, "npm run legs", null)]
    [InlineData("\"*\"", "{p}", true, "npm run legs", "{p}")]
    [InlineData("\"*\", \"*/p/q/*\"", "[p]", true, "npm -w q run legs", "[p]/q")]
    public void APathFromNpmsRootReadAsAPattern_LeavesNpmHeavyWhereItMayChooseAnotherPackage(string workspaces, string project, bool beside, string command, string? pattern)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": [{{workspaces}}] }""");
        _temp.WriteFile(Path.Combine(project, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine(project, "p", "q", "y", "package.json"), """{ "scripts": { "legs": "jest" } }""");

        if (beside)
        {
            _temp.WriteFile(Path.Combine("q", "package.json"), """{ "scripts": { "legs": "jest" } }""");
        }

        var read = HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine(project)));

        Assert.Equal(pattern is null ? null : "npm", read.Heavy);
        Assert.EndsWith(pattern is null ? "" : $", and '{pattern}', as its root names it, is read by npm as a pattern too, which no reading here follows", read.Why ?? "", StringComparison.Ordinal);
    }

    /// <summary>
    /// A filter written from <c>./</c> is a path each package's begins with, which no character of a pattern's reads: below a
    /// directory npm starts in whose name reads as a pattern (<c>[p]</c>), the packages below that filter are not chosen as
    /// such a pattern would, so a light one there leaves npm light. Red where a filter from <c>./</c> is read as a pattern
    /// (NpmWorkspaces.Matches).
    /// </summary>
    [Fact]
    public void AFilterWrittenFromDotSlash_IsNoPattern_ThoughWhereNpmStartsReadsAsOne()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["*", "*/q/*"] }""");
        _temp.WriteFile(Path.Combine("[p]", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("[p]", "q", "z", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        Assert.Null(HeavyCommands.Read(["npm", "-w", "./q", "run", "legs"], Unchecked(_temp.Combine("[p]"))).Heavy);
    }

    /// <summary>
    /// Which paths, read as a pattern, can match one that begins with <c>..</c>: an odd count of <c>!</c> before it, a brace
    /// or a <c>\</c> anywhere in it, which on Windows parts two names, an extglob it begins with, and a first name that is a
    /// pattern beginning with <c>.</c> or <c>[.</c>, which a class of one character can make <c>..</c>; not such a name past the
    /// first, nor a first name beginning so that is no pattern. Red where one is taken to match below alone
    /// (NpmWorkspaces.ReachesOut).
    /// </summary>
    [Fact]
    public void APathReadAsAPattern_ReachesOutOfWhereNpmStarts_ByWhatGivesItDotDot()
        => Assert.Equal(
            (string[])["!p", "!!!p", "{p}", "a/{p}", "@(p)", "!!@(p)", .. OperatingSystem.IsWindows() ? [] : (string[])["a\\p"], "[.][.]", ".[.]", ".+(.)", "..?(x)", "!![.][.]", "[.p]/a"],
            new[] { "!p", "!!p", "!!!p", "a/!p", "{p}", "a/{p}", "@(p)", "!!@(p)", "a/@(p)", "[p]", "p (1)", "@p/a", "a\\p", "[.][.]", ".[.]", ".+(.)", "..?(x)", "!![.][.]", "[.p]/a", "a/[.][.]", ".p", "[p]." }.Where(NpmWorkspaces.ReachesOut));

    /// <summary>
    /// Where the packages of a project above cannot be told, a plain command in the project may run in those npm's second glob
    /// reads beside it too, as a root that names it would have it: heavy by npm's name, saying why, where the directory that
    /// glob reads is there, or cannot be looked at, and the project's alone where it is not. Red where what such a root may name
    /// is dropped, or any such root leaves the command heavy, or a failed look is taken for none there (NpmRoots.Beside).
    /// </summary>
    /// <param name="beside">Whether the directory is there.</param>
    /// <param name="looked">Whether it can be looked at.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void APlainCommandBelowARootWhosePackagesCannotBeTold_IsHeavyWhereOneMayRunBesideIt(bool beside, bool looked)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["p", "p/p/**"] }""");
        _temp.WriteFile(Path.Combine("p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        if (beside)
        {
            _temp.WriteFile(Path.Combine("p", "p", "x", "package.json"), """{ "scripts": { "legs": "jest" } }""");
        }

        var json = Path.Combine(Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path)), "package.json");

        Assert.Equal(
            beside
                ? new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{json}' names its packages by 'p/p/**', which no reading here follows")
                : new CommandsRun(null, null),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("p")) with { Files = looked ? _harness.FileSystem : new Unlooked(_harness.FileSystem, Path.Combine(Path.GetDirectoryName(json)!, "p", "p")) }));
    }

    /// <summary>
    /// Projects side by side below as many, one below the other, whose packages cannot be told, are each asked beside which of
    /// those it may run in steps linear in them: what stands where npm starts is listed once, and the ways of those above gone
    /// down from there a step a name, only into directories that are there whose names stand on the way down to one of them,
    /// a file of such a name passed over, which ends no walk. One project each at every depth of them too, the way out of each shared with those farther out, the names on the way
    /// to each kept once for the check, a directory's once, and what holds of the paths between them kept once - asked from
    /// the shallowest down, or the deepest and the shallowest in turn; and the ways of all of them sharing their next name, which each project holds, as <c>packages/a001/packages/a002</c>
    /// and <c>u/u/u</c> do, gone down once for them all and stopped together where the directory below holds nothing; and so
    /// with a project below each, whose directory of that name holds one. Each project holding a file of a name of its own, which
    /// no way goes on by, listed and passed over; each holding a file of the name the ways share, passed over, so no walk
    /// asks those above past it; one project's <c>packages</c> holding a directory of each name the
    /// chain has after one, and one holding <c>u</c> as deep as the chain, each name a step, however many ways share it. Asked
    /// of NpmWorkspaces.Unasked, not through HeavyCommands.Read: that reads each project's script too, by a look at each name of
    /// its path, which is no even step between projects at unlike depths. Each project's place is resolved before the count, for
    /// a link's walk takes a step for each character of a path, and these deepen with the count; the top's name is as long at
    /// each size. Red where each of those above is gone over for each project or for each name, or the names on the way to one
    /// are kept again for each nearer, or a file of a name on the way ends a walk, which asks each of those above again
    /// (NpmRoots.Reading, NpmRoots.Named, NpmRoots.Holding).
    /// </summary>
    /// <param name="shape">
    /// How those above stand: <c>apart</c>, each by a name of its own, the projects below the last; <c>files</c>, so, each
    /// project holding a file of a name of its own; <c>filed</c>, each named <c>u</c>, the projects below the last holding a
    /// file of that shared name; <c>below</c>, each by a name of its own, a project below each, asked from
    /// the shallowest; <c>interleaved</c>, so, asked the deepest and the shallowest in turn; <c>shared</c>, each below
    /// <c>packages</c> and a name of its own, the projects below the last holding <c>packages</c>; <c>listed</c>, so, the first
    /// project's <c>packages</c> holding each name but the first; <c>nested</c>, each named <c>u</c>, the projects below the last
    /// holding a directory of that shared name; <c>chain</c>, so, the first project's holding <c>u</c> as deep as the chain;
    /// <c>deep</c>, so, one project alone, below the last, holding it; <c>held</c>, each named <c>u</c>, a project below each
    /// holding <c>u</c>, with a directory in it.
    /// </param>
    [Theory]
    [InlineData("apart")]
    [InlineData("files")]
    [InlineData("filed")]
    [InlineData("below")]
    [InlineData("interleaved")]
    [InlineData("shared")]
    [InlineData("listed")]
    [InlineData("nested")]
    [InlineData("chain")]
    [InlineData("deep")]
    [InlineData("held")]
    public void WhatEachProjectAboveMayNameBesideOne_IsAskedInStepsLinearInThem(string shape)
        => LinearWork.Holds(
            count =>
            {
                var shared = shape switch { "shared" or "listed" => "packages", "nested" or "chain" or "deep" => "u", "held" => Path.Combine("u", "x"), _ => null };

                string Above(int depth)
                    => Path.Combine([
                        $"u{count:D3}",
                        .. Enumerable.Range(1, depth).SelectMany(at => shape switch
                        {
                            "shared" or "listed" => ["packages", $"a{at:D3}"],
                            "nested" or "filed" or "chain" or "deep" or "held" => ["u"],
                            _ => (string[])[$"u{at:D3}"],
                        }),
                    ]);

                for (var depth = 0; depth < count; depth++)
                {
                    _temp.WriteFile(Path.Combine(Above(depth), "package.json"), """{ "workspaces": ["x/**"] }""");
                }

                var starts = Enumerable.Range(0, shape == "deep" ? 1 : count)
                    .Select(at => Path.Combine(Above(shape is "below" or "interleaved" or "held" ? at : count - 1), $"p{at:D3}"))
                    .ToList();

                foreach (var start in starts)
                {
                    _temp.WriteFile(Path.Combine(start, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                    Directory.CreateDirectory(_temp.Combine(start, "src"));

                    if (shared is not null)
                    {
                        Directory.CreateDirectory(_temp.Combine(start, shared));
                    }

                    if (shape == "files")
                    {
                        _temp.WriteFile(Path.Combine(start, $"f{Path.GetFileName(start)}"), "");
                    }
                    else if (shape == "filed")
                    {
                        _temp.WriteFile(Path.Combine(start, "u"), "");
                    }
                }

                if (shape == "listed")
                {
                    foreach (var at in Enumerable.Range(2, count - 1))
                    {
                        Directory.CreateDirectory(_temp.Combine(starts[0], "packages", $"a{at:D3}"));
                    }
                }

                if (shape is "chain" or "deep")
                {
                    Directory.CreateDirectory(_temp.Combine([starts[0], .. Enumerable.Repeat("u", count)]));
                }

                // The deepest and the shallowest in turn, where they are asked so.
                var order = shape == "interleaved"
                    ? Enumerable.Range(0, count).Select(at => at % 2 == 0 ? count - 1 - at / 2 : at / 2)
                    : Enumerable.Range(0, starts.Count);
                var places = order.Select(at => Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(starts[at])))).ToList();

                return () =>
                {
                    var scripts = new ProjectScripts();

                    foreach (var place in places)
                    {
                        var npm = NpmIn(_harness.FileSystem, place, scripts);

                        Assert.Equal(WorkspacesChosen.None, NpmWorkspaces.Unasked(npm, ProgramTable.RowOf("npm")!.Moves!.Selecting!));
                    }
                };
            },
            8,
            "projects, and those above that may be npm's root");

    /// <summary>
    /// Projects below as many siblings whose packages cannot be told, each sibling below one such at the end of a way, are each
    /// asked beside which of those it may run in steps linear in them: the names of the way kept once for the check, each
    /// sibling's own added alone; the next such above each, and what holds of the paths between, kept once and shared by every
    /// sibling. Each project holds a directory of the way's name, which its walk goes into. Asked of NpmWorkspaces.Unasked, each
    /// project's place resolved before the count (as WhatEachProjectAboveMayNameBesideOne_IsAskedInStepsLinearInThem). Red
    /// where the way shared is gone over again for each sibling (NpmRoots.Named, NpmRoots.Holding).
    /// </summary>
    /// <param name="shape">
    /// <c>parted</c>, the way plain directories each named <c>d</c> between two such, the siblings below the nearer;
    /// <c>broom</c>, each directory of the way such, each named <c>u</c>, the siblings below the last.
    /// </param>
    [Theory]
    [InlineData("parted")]
    [InlineData("broom")]
    public void ProjectsBelowAWayThatParts_AreAskedInStepsLinearInThem(string shape)
        => LinearWork.Holds(
            count =>
            {
                var name = shape == "parted" ? "d" : "u";
                var way = Path.Combine([$"t{count:D3}", .. Enumerable.Repeat(name, count)]);

                _temp.WriteFile(Path.Combine($"t{count:D3}", "package.json"), """{ "workspaces": ["x/**"] }""");

                foreach (var depth in Enumerable.Range(1, count).Where(depth => shape == "broom" || depth == count))
                {
                    _temp.WriteFile(Path.Combine([$"t{count:D3}", .. Enumerable.Repeat(name, depth), "package.json"]), """{ "workspaces": ["x/**"] }""");
                }

                var starts = Enumerable.Range(0, count).Select(at => Path.Combine(way, $"s{at:D3}", "p")).ToList();

                foreach (var start in starts)
                {
                    _temp.WriteFile(Path.Combine(Path.GetDirectoryName(start)!, "package.json"), """{ "workspaces": ["x/**"] }""");
                    _temp.WriteFile(Path.Combine(start, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                    Directory.CreateDirectory(_temp.Combine(start, name));
                }

                var places = starts.Select(start => Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(start)))).ToList();

                return () =>
                {
                    var scripts = new ProjectScripts();

                    foreach (var place in places)
                    {
                        Assert.Equal(WorkspacesChosen.None, NpmWorkspaces.Unasked(NpmIn(_harness.FileSystem, place, scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
                    }
                };
            },
            8,
            "projects below siblings, and those above that may be npm's root");

    /// <summary>
    /// Projects npm starts in one below another, below as many projects whose packages cannot be told, are each asked beside
    /// which of those it may run in steps as the directories times the starts, no more (LinearWork.HoldsTimesNested): each walk
    /// goes down what stands below the starts nearer too - the exception to the linear rule the owner named (2026-12-21) - and
    /// each directory a walk goes down, and each such above, once. Those that cannot be told each named <c>u</c> below the top,
    /// as many as the deepest walk goes; the first start <c>p</c> below the last of them, each other named <c>u</c> below the one
    /// before; below the last, as many plain directories named <c>u</c> as asked, which each walk goes down; each such above
    /// asked by its whole way, none there. Asked of NpmWorkspaces.Unasked, each place resolved before the count. Red where a walk
    /// goes into a directory twice, or asks a project above twice (NpmRoots.Reading).
    /// </summary>
    [Fact]
    public void ProjectsNpmStartsInOneBelowAnother_AreAskedInStepsOfTheDirectoriesTimesTheStarts()
        => LinearWork.HoldsTimesNested(
            (directories, nested) =>
            {
                var top = $"n{directories:D3}{nested:D3}";
                var untold = directories + nested + 1;

                foreach (var depth in Enumerable.Range(0, untold))
                {
                    _temp.WriteFile(Path.Combine([top, .. Enumerable.Repeat("u", depth), "package.json"]), """{ "workspaces": ["x/**"] }""");
                }

                var starts = Enumerable.Range(0, nested)
                    .Select(at => Path.Combine([top, .. Enumerable.Repeat("u", untold - 1), "p", .. Enumerable.Repeat("u", at)]))
                    .ToList();

                foreach (var start in starts)
                {
                    _temp.WriteFile(Path.Combine(start, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                }

                Directory.CreateDirectory(_temp.Combine([starts[^1], .. Enumerable.Repeat("u", directories)]));

                var places = starts.Select(start => Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(start)))).ToList();

                return () =>
                {
                    var scripts = new ProjectScripts();

                    foreach (var place in places)
                    {
                        Assert.Equal(WorkspacesChosen.None, NpmWorkspaces.Unasked(NpmIn(_harness.FileSystem, place, scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
                    }
                };
            },
            4,
            2,
            "projects npm starts in one below another, and those above that may be npm's root");

    /// <summary>
    /// The ways of the projects above that may be npm's root are gone down from where npm starts into the directories of a
    /// name on them, and into what of such a name cannot be looked at - a file that can be holds no way, and is passed over;
    /// and where npm starts, or what a walk goes into below it, cannot be listed, the walk ends there and each project above
    /// from the one at its depth out is asked by its whole way, nearest first, one rule for both: named where that is there,
    /// or cannot be looked at, and none where it is not - the top's way to the project, <c>m/p</c>, and m's own, <c>p</c>,
    /// each looked at past what cannot be listed. Red where a directory that cannot be listed is taken for empty, or for
    /// holding each way through it, the projects above asked from one past the one at its depth - by the walk or past what
    /// cannot be listed -, a name listed that cannot be looked at passed over, or where npm starts, that cannot be listed, is
    /// taken for holding none (NpmRoots.Reading).
    /// </summary>
    /// <param name="held">
    /// What the project holds by the name on the top's way to it: a file; a directory; that directory with the rest of the
    /// top's way, <c>p</c>, in it; a file below which that way cannot be looked at; or nothing, or the top's way whole, its own
    /// directory then the one that may not be listed.
    /// </param>
    /// <param name="fails">Whether that cannot be looked at, where it is a file, or listed.</param>
    /// <param name="by">The directory, from the top, of the project above the command is heavy by; none where it is light.</param>
    [Theory]
    [InlineData("file", false, null)]
    [InlineData("file", true, null)]
    [InlineData("directory", false, null)]
    [InlineData("directory", true, null)]
    [InlineData("way", false, "")]
    [InlineData("way", true, "")]
    [InlineData("unlooked", true, "")]
    [InlineData("none", true, null)]
    [InlineData("start", true, "")]
    public void ANameOnTheWayOfAProjectAbove_IsGoneDownAndAskedPastWhatCannotBeListed(string held, bool fails, string? by)
    {
        // Neither the top's packages nor m's can be told; the top's way to p is m/p, and m's own is p.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("m", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("m", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        if (held is "file" or "unlooked")
        {
            _temp.WriteFile(Path.Combine("m", "p", "m"), "");
        }
        else if (held is "directory" or "way" or "start")
        {
            Directory.CreateDirectory(_temp.Combine([.. held == "directory" ? ["m", "p", "m"] : (string[])["m", "p", "m", "p"]]));
        }

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var project = Path.Combine(top, "m", "p");
        IFileSystem files = !fails ? _harness.FileSystem
            : held switch
            {
                "file" => new UnlookedAt(_harness.FileSystem, Path.Combine(project, "m")),
                "unlooked" => new UnlookedAt(new UnlookedAt(_harness.FileSystem, Path.Combine(project, "m")), Path.Combine(project, "m", "p")),
                "directory" or "way" => new Unlisted(_harness.FileSystem, Path.Combine(project, "m")),
                _ => new Unlisted(_harness.FileSystem, project),
            };

        Assert.Equal(
            by is null
                ? new CommandsRun(null, null)
                : new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, by, "package.json")}' names its packages by 'other/**', which no reading here follows"),
            HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine("m", "p")) with { Files = files }));
    }

    /// <summary>
    /// A link below where npm starts of a name on the way down to the projects above is gone to by what stands at its name,
    /// never followed, so where it leads - past a place that cannot be told - is never looked at: <c>w</c>, the name of the
    /// directory of the top, held by <c>w/m/p</c>, where npm starts, a link that leads past such a place, ends the walk; the
    /// projects above are asked by their whole ways, <c>p</c> for <c>m</c> and <c>m/p</c> for the top, none through the link
    /// and none there - light. Red where the walk follows the link to tell whether to go to it, which raises the place it
    /// cannot be told past and refuses the whole check (NpmRoots.MayHoldAWay).
    /// </summary>
    [Fact]
    public void ALinkBelowWhereNpmStartsThatLeadsPastAPlaceThatCannotBeTold_IsGoneToUnfollowed()
    {
        // w and w/m cannot be told; w/m/p is the project, holding w, which the file system takes for a link past such a place.
        _temp.WriteFile(Path.Combine("w", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("w", "m", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("w", "m", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine("w", "m", "p", "w"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            new CommandsRun(null, null),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("w", "m", "p")) with { Files = new LinkPastAnUntoldPlace(_harness.FileSystem, Path.Combine(top, "w", "m", "p", "w")) }));
    }

    /// <summary>
    /// What stands where npm starts is told by what stands at its name, never followed, as below it: a link there, though it
    /// leads past a place that cannot be told, is taken for a directory below which a project's path that is a pattern
    /// matches others, so that pattern counts, toward heavy; a file there holds none. The top and <c>[a]</c> cannot be told;
    /// npm starts in <c>[a]/p</c>, whose path from the top, <c>[a]/p</c>, is a pattern, and which holds only <c>l</c> - heavy
    /// by the top where <c>l</c> is a link that leads past such a place, or a file that cannot be looked at, which may be a
    /// directory, light where it is a file. Red where the look follows the link to tell whether a directory stands there,
    /// which raises the place it cannot be told past and refuses the whole check, where what cannot be looked at is taken for
    /// holding none, or where a file is taken for a directory (NpmRoots.Reading, NpmRoots.MayHoldAWay).
    /// </summary>
    /// <param name="held">What <c>l</c> is: a link that leads past a place that cannot be told, a file that cannot be looked at, or a file.</param>
    /// <param name="heavy">Whether the command is heavy by the top.</param>
    [Theory]
    [InlineData("link", true)]
    [InlineData("unlooked", true)]
    [InlineData("file", false)]
    public void AnEntryWhereNpmStarts_IsToldByWhatStandsAtItsName_ALinkPastAPlaceThatCannotBeToldLettingAPatternCount(string held, bool heavy)
    {
        // Neither the top's packages nor [a]'s can be told; the top's path to the project, [a]/p, is a pattern, [a]'s, p, is not.
        _temp.WriteFile("package.json", """{ "workspaces": ["x/**"] }""");
        _temp.WriteFile(Path.Combine("[a]", "package.json"), """{ "workspaces": ["x/**"] }""");
        _temp.WriteFile(Path.Combine("[a]", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        if (held == "link")
        {
            Directory.CreateDirectory(_temp.Combine("[a]", "p", "l"));
        }
        else
        {
            _temp.WriteFile(Path.Combine("[a]", "p", "l"), "");
        }

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            heavy
                ? new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, "package.json")}' names its packages by 'x/**', which no reading here follows")
                : new CommandsRun(null, null),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("[a]", "p")) with
                {
                    Files = held switch
                    {
                        "link" => new LinkPastAnUntoldPlace(_harness.FileSystem, Path.Combine(top, "[a]", "p", "l")),
                        "unlooked" => new UnlookedAt(_harness.FileSystem, Path.Combine(top, "[a]", "p", "l")),
                        _ => _harness.FileSystem,
                    },
                }));
    }

    /// <summary>
    /// A project above that may be npm's root, whose packages cannot be told, is asked by its whole way below where npm starts,
    /// and a way that ends at a link which leads past a place that cannot be told may be there, as one that cannot be looked
    /// at may, toward heavy - never a refusal of the whole check: npm starts in <c>p</c> below that project, whose way to it,
    /// <c>p</c>, is <c>p/p</c> there, a link that leads past such a place - heavy by that project, the top or <c>m</c> below
    /// it. Red where the look lets the place it cannot be told past through, which refuses the whole check
    /// (NpmRoots.Reading, LookedFiles.MayBeADirectory).
    /// </summary>
    /// <param name="by">The directory, from the top, of the project whose packages cannot be told: the top itself, or <c>m</c>.</param>
    [Theory]
    [InlineData("")]
    [InlineData("m")]
    public void AWholeWayThatEndsAtALinkPastAPlaceThatCannotBeTold_MayBeThere_TowardHeavy(string by)
    {
        // That project's packages cannot be told; npm starts in p below it, holding p, which the file system takes for a link past such a place.
        _temp.WriteFile(Path.Combine(by, "package.json"), """{ "workspaces": ["x/**"] }""");
        _temp.WriteFile(Path.Combine(by, "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine(by, "p", "p"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, by, "package.json")}' names its packages by 'x/**', which no reading here follows"),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine(by, "p")) with { Files = new LinkPastAnUntoldPlace(_harness.FileSystem, Path.Combine(top, by, "p", "p")) }));
    }

    /// <summary>
    /// A link below where npm starts of a name on the way down to the projects above ends the walk there, and each project
    /// from the one at its depth out is asked by its whole way, which the look follows through the link: <c>a</c>, held by
    /// <c>a/m/p</c>, where npm starts, a link to a directory that holds <c>m/p</c>, so the top's way, <c>a/m/p</c>, is there
    /// through it - heavy by the top, though <c>a</c>, the directory at the link's depth, holds no project. Red where a link
    /// is taken for a directory that holds nothing, so no project farther out than its depth is asked (NpmRoots.Reading,
    /// NpmRoots.Listing).
    /// </summary>
    [Fact]
    public void ALinkBelowWhereNpmStarts_AsksTheProjectsAboveByWaysThroughIt()
    {
        // The top and a/m cannot be told; a holds no project. The top's way to the project is a/m/p, through the link a.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "m", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "m", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine("x", "m", "p"));
        TestLinks.DirectoryLink(_temp.Combine("a", "m", "p", "a"), _temp.Combine("x"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, "package.json")}' names its packages by 'other/**', which no reading here follows"),
            HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine("a", "m", "p"))));
    }

    /// <summary>
    /// A path of the chain of the projects above that parts where a way nearer went on is read within a way farther out as where
    /// it first begins: <c>a</c>, which begins the top's way <c>a/b/q</c> and parts below where <c>a/b/a/c</c> adds
    /// <c>a/c</c>, is gone down from where npm starts in <c>a/b/q</c>, whichever project is asked first, so the top, whose way
    /// is there, is the root that may name one. Red where the names kept for the check miss those of the directories above
    /// the nearest, or the walk asks no project farther out than the nearest's depth (NpmRoots.Named, NpmRoots.Reading).
    /// </summary>
    /// <param name="first">The project asked first.</param>
    [Theory]
    [InlineData("q")]
    [InlineData("a/c/r")]
    public void APathThatPartsInTheChain_IsReadWithinAWayFartherOutAsWhereItFirstBegins(string first)
    {
        // The top, a/b and a/b/a/c cannot be told; a/b/q, a project, holds the top's way to it, a/b/q.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "a", "c", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "a", "c", "r", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("a", "b", "q", "package.json"), "{}");
        Directory.CreateDirectory(_temp.Combine("a", "b", "q", "a", "b", "q"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var scripts = new ProjectScripts();

        foreach (var project in new[] { first, first == "q" ? "a/c/r" : "q" })
        {
            Assert.Equal(
                project == "q"
                    ? WorkspacesChosen.Unknown($"'{Path.Combine(top, "package.json")}' names its packages by 'other/**', which no reading here follows")
                    : WorkspacesChosen.None,
                NpmWorkspaces.Unasked(NpmIn(_harness.FileSystem, Path.Combine([top, "a", "b", .. project.Split('/')]), scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
        }
    }

    /// <summary>
    /// Two projects that cannot be told below one that cannot either, each read as a part of that one's chain: <c>a</c> and
    /// <c>b</c>, siblings below the top, each over a project; npm starts in <c>b/p</c>, which holds the top's way to it,
    /// <c>b/p</c>, so the top is the root that may name one - whichever is asked first. Red where the names kept for the check
    /// are those of the part asked first alone, so the top's way is never gone down, or where a step down asks the project
    /// above two directories farther out, not one (NpmRoots.Named, NpmRoots.Reading).
    /// </summary>
    /// <param name="first">The project asked first.</param>
    [Theory]
    [InlineData("a/p")]
    [InlineData("b/p")]
    public void TwoPartsBelowOneThatCannotBeTold_AreEachReadAsTheirOwnChain(string first)
    {
        // The top, a and b cannot be told; a/p and b/p are projects, b/p holding the top's way to it, b/p.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("b", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "p", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("b", "p", "package.json"), "{}");
        Directory.CreateDirectory(_temp.Combine("b", "p", "b", "p"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var scripts = new ProjectScripts();

        foreach (var project in new[] { first, first == "a/p" ? "b/p" : "a/p" })
        {
            Assert.Equal(
                project == "b/p"
                    ? WorkspacesChosen.Unknown($"'{Path.Combine(top, "package.json")}' names its packages by 'other/**', which no reading here follows")
                    : WorkspacesChosen.None,
                NpmWorkspaces.Unasked(NpmIn(_harness.FileSystem, Path.Combine([top, .. project.Split('/')]), scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
        }
    }

    /// <summary>
    /// A directory below where npm starts that cannot be listed names no root where no way through it is there: <c>n</c>,
    /// below <c>m/p</c>, where npm starts, a name on the way down to <c>m/n</c> where that is asked first, ends the walk, and
    /// the top, the project above at its depth, is asked by its whole way, <c>m/p</c>, which is not there - whichever is
    /// asked first. Red where a directory that cannot be listed counts as holding each way through it (NpmRoots.Reading).
    /// </summary>
    /// <param name="first">The project asked first.</param>
    [Theory]
    [InlineData("n/q")]
    [InlineData("p")]
    public void ADirectoryThatCannotBeListed_WhereNoWayThroughItIsThere_NamesNoRoot(string first)
    {
        // The top, m and m/n cannot be told; m/n/q and m/p are projects, m/p holding n, which cannot be listed.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("m", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("m", "n", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("m", "n", "q", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("m", "p", "package.json"), "{}");
        Directory.CreateDirectory(_temp.Combine("m", "p", "n"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var files = new Unlisted(_harness.FileSystem, Path.Combine(top, "m", "p", "n"));
        var scripts = new ProjectScripts();

        foreach (var project in new[] { first, first == "p" ? "n/q" : "p" })
        {
            Assert.Equal(
                WorkspacesChosen.None,
                NpmWorkspaces.Unasked(NpmIn(files, Path.Combine([top, "m", .. project.Split('/')]), scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
        }
    }

    /// <summary>
    /// The ways of the projects above that may be npm's root are gone down where each name from where npm starts stands on the
    /// way down to the nearest of them, so a directory none of their ways begins with may be listed - <c>y</c>, on the way down
    /// to <c>x/y/z</c> - which changes no answer: the project as many directories above the nearest as the path gone down
    /// (<c>x/y</c>, one above, whose way is <c>z/p</c>) is asked by its whole way, and named only where that is there - and so
    /// where the first directory gone down cannot be listed. Red where a project is named for the depth of the path alone, or
    /// its way is not gone down (NpmRoots.Reading, NpmRoots.Named).
    /// </summary>
    /// <param name="held">The directory npm starts in holds.</param>
    /// <param name="listed">Whether the first directory of it can be listed.</param>
    /// <param name="by">The directory, from the top, of the project above the command is heavy by; none where it is light.</param>
    [Theory]
    [InlineData("y", true, null)]
    [InlineData("y", false, null)]
    [InlineData("z/p", true, "x/y")]
    [InlineData("z/p", false, "x/y")]
    public void ADirectoryNoWayBeginsWith_ListedWhereTheChainReadsIt_ChangesNoAnswer(string held, bool listed, string? by)
    {
        // The top's way to the project is x/y/z/p, x/y's is z/p, x/y/z's is p: none begins with y.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("x", "y", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("x", "y", "z", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("x", "y", "z", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine([Path.Combine("x", "y", "z", "p"), .. held.Split('/')]));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            by is null
                ? new CommandsRun(null, null)
                : new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine([top, .. by.Split('/'), "package.json"])}' names its packages by 'other/**', which no reading here follows"),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("x", "y", "z", "p")) with
                {
                    Files = listed ? _harness.FileSystem : new Unlisted(_harness.FileSystem, Path.Combine(top, "x", "y", "z", "p", held.Split('/')[0])),
                }));
    }

    /// <summary>
    /// A directory below where npm starts that cannot be listed, at a depth with no project above it that cannot be told,
    /// asks those farther out by their whole ways: <c>a</c> or <c>b</c> in <c>a/b/p</c>, which cannot be listed, a step
    /// below where npm starts, where <c>a</c> holds no project; the top's way, <c>a/b/p</c>, there where it is <c>a</c>. Red where
    /// the projects above are asked only from one at that depth, or a directory that cannot be listed counts as holding each
    /// way through it (NpmRoots.Reading).
    /// </summary>
    /// <param name="unlisted">The directory npm starts in holds that cannot be listed.</param>
    /// <param name="by">The directory, from the top, of the project above the command is heavy by; none where it is light.</param>
    [Theory]
    [InlineData("a", "")]
    [InlineData("b", null)]
    public void ADirectoryThatCannotBeListed_AtADepthNoProjectAboveIsAt_AsksThoseFartherOut(string unlisted, string? by)
    {
        // The top and a/b cannot be told; a holds no project. The top's way to the project is a/b/p, there where a is; a/b's is p.
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine(unlisted == "a" ? ["a", "b", "p", "a", "b", "p"] : ["a", "b", "p", "b"]));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            by is null
                ? new CommandsRun(null, null)
                : new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, by, "package.json")}' names its packages by 'other/**', which no reading here follows"),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("a", "b", "p")) with { Files = new Unlisted(_harness.FileSystem, Path.Combine(top, "a", "b", "p", unlisted)) }));
    }

    /// <summary>
    /// Where npm starts cannot be listed, whether a directory stands there, below which a path from a project above that is a
    /// pattern matches others, cannot be told, so that pattern counts: npm started in <c>[p]</c>, its path from the top, which
    /// cannot be told, a pattern - heavy by the top where <c>[p]</c> cannot be listed, read alone where it can and holds none.
    /// Red where where npm starts, that cannot be listed, is taken for holding no directory (NpmRoots.Reading).
    /// </summary>
    /// <param name="listed">Whether where npm starts can be listed.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhereNpmStartsCannotBeListed_APathFromAboveThatIsAPattern_Counts(bool listed)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("[p]", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            listed
                ? new CommandsRun(null, null)
                : new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, "package.json")}' names its packages by 'other/**', which no reading here follows"),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("[p]")) with { Files = listed ? _harness.FileSystem : new Unlisted(_harness.FileSystem, Path.Combine(top, "[p]")) }));
    }

    /// <summary>
    /// Directories where npm starts that cannot be listed, as many as the projects above whose packages cannot be told, each a
    /// name on the way down to them, ask those projects by their whole ways once a walk, not once a directory: each from the
    /// one at its depth out not asked yet, none there. Asked of NpmWorkspaces.Unasked, the place resolved before the count.
    /// Red where each directory that cannot be listed asks each project above again (NpmRoots.Reading).
    /// </summary>
    [Fact]
    public void DirectoriesThatCannotBeListed_AskTheProjectsAboveOnceAWalk()
        => LinearWork.Holds(
            count =>
            {
                string[] chain = [$"t{count:D3}", .. Enumerable.Range(1, count).Select(at => $"u{at:D3}")];

                foreach (var depth in Enumerable.Range(1, chain.Length))
                {
                    _temp.WriteFile(Path.Combine([.. chain[..depth], "package.json"]), """{ "workspaces": ["x/**"] }""");
                }

                var start = Path.Combine([.. chain, "p"]);

                _temp.WriteFile(Path.Combine(start, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

                foreach (var name in chain[1..])
                {
                    Directory.CreateDirectory(_temp.Combine(start, name));
                }

                var place = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(start)));
                var files = new UnlistedIn(_harness.FileSystem, place);

                return () => Assert.Equal(WorkspacesChosen.None, NpmWorkspaces.Unasked(NpmIn(files, place, new ProjectScripts()), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
            },
            8,
            "directories that cannot be listed where npm starts, and the projects above that may be npm's root");

    /// <summary>
    /// Links below where npm starts are not gone down, so the walk goes into each directory once, however its links lead
    /// round: npm starts in <c>p</c>, below a project whose packages cannot be told that stands as many directories below
    /// another as asked, each named <c>a</c> or <c>b</c> in turn, and <c>p</c> holds two links, <c>a</c> and <c>b</c>, each
    /// leading back to <c>p</c> - names on the way, which a walk down them would list again at every depth, twice as many
    /// each step. Each link ends the walk, the projects above asked by their whole ways, which the look follows through the
    /// links, none there. Asked of NpmWorkspaces.Unasked, the place resolved before the count, the steps bounded so a walk down
    /// the links fails at its bound. Red where a link below where npm starts is gone down (NpmRoots.Reading).
    /// </summary>
    [Fact]
    public void LinksBelowWhereNpmStartsThatLeadRound_AreNotGoneDown_SoEachDirectoryIsListedOnceAWalk()
        => LinearWork.Holds(
            count =>
            {
                var top = $"l{count:D3}";
                var start = Path.Combine([top, .. Enumerable.Range(0, count).Select(at => at % 2 == 0 ? "a" : "b"), "p"]);

                _temp.WriteFile(Path.Combine(top, "package.json"), """{ "workspaces": ["x/**"] }""");
                _temp.WriteFile(Path.Combine(Path.GetDirectoryName(start)!, "package.json"), """{ "workspaces": ["x/**"] }""");
                _temp.WriteFile(Path.Combine(start, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                TestLinks.DirectoryLink(_temp.Combine(start, "a"), _temp.Combine(start));
                TestLinks.DirectoryLink(_temp.Combine(start, "b"), _temp.Combine(start));

                var place = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(start)));

                return () => Assert.Equal(WorkspacesChosen.None, NpmWorkspaces.Unasked(NpmIn(_harness.FileSystem, place, new ProjectScripts()), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
            },
            8,
            "links below where npm starts, and the projects above that may be npm's root",
            most: count => 20_000L * count);

    /// <summary>
    /// Projects npm starts in side by side, or one below another, that each meet a directory that cannot be listed, or a link,
    /// are each asked beside which of those above them it may run in steps as the starts times the projects above, no more
    /// (LinearWork.HoldsTimes): each walk that meets one asks each project above from the one at its depth out by its whole
    /// way - a way of its own start's, so what one start's asked answers none of another's -, once a walk, and again for each
    /// start: the second exception to the linear rule the owner named (2026-12-21). Those that cannot be told stand one below
    /// another below the top, each named by its depth; the starts below the last, side by side or each below the one before,
    /// each holding, by the name of the first below the top, a directory that cannot be listed or a link to an empty directory
    /// beside the top; none of the ways there. Asked of NpmWorkspaces.Unasked, outermost first, each place resolved before the
    /// count. Red where each project a sweep asks takes more steps the farther it stands, or a walk is made to go over what
    /// the starts before it met (NpmRoots.Reading).
    /// </summary>
    /// <param name="standing">How the starts stand: <c>side by side</c>, or <c>one below another</c>.</param>
    /// <param name="met">What each start holds: <c>directory</c>, one that cannot be listed; <c>link</c>, a link.</param>
    [Theory]
    [InlineData("side by side", "directory")]
    [InlineData("side by side", "link")]
    [InlineData("one below another", "directory")]
    [InlineData("one below another", "link")]
    public void StartsThatEachMeetADirectoryThatCannotBeListedOrALink_AreAskedInStepsOfTheStartsTimesTheProjectsAbove(string standing, string met)
        => LinearWork.HoldsTimes(
            (above, starts) =>
            {
                string[] chain = [$"s{above:D3}{starts:D3}", .. Enumerable.Range(1, above).Select(at => $"u{at:D3}")];
                var empty = $"e{above:D3}{starts:D3}";

                foreach (var depth in Enumerable.Range(1, chain.Length))
                {
                    _temp.WriteFile(Path.Combine([.. chain[..depth], "package.json"]), """{ "workspaces": ["x/**"] }""");
                }

                Directory.CreateDirectory(_temp.Combine(empty));

                var places = new List<string>();

                foreach (var at in Enumerable.Range(0, starts))
                {
                    var start = Path.Combine([.. chain, .. (standing == "side by side" ? Enumerable.Range(at, 1) : Enumerable.Range(0, at + 1)).Select(each => $"p{each:D3}")]);

                    _temp.WriteFile(Path.Combine(start, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

                    if (met == "link")
                    {
                        TestLinks.DirectoryLink(_temp.Combine(start, chain[1]), _temp.Combine(empty));
                    }
                    else
                    {
                        Directory.CreateDirectory(_temp.Combine(start, chain[1]));
                    }

                    places.Add(Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(start))));
                }

                IFileSystem files = met == "link" ? _harness.FileSystem : new Unlisted(_harness.FileSystem, [.. places.Select(place => Path.Combine(place, chain[1]))]);

                return () =>
                {
                    var scripts = new ProjectScripts();

                    foreach (var place in places)
                    {
                        Assert.Equal(WorkspacesChosen.None, NpmWorkspaces.Unasked(NpmIn(files, place, scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
                    }
                };
            },
            4,
            2,
            $"projects npm starts in {standing} that each meet a {(met == "link" ? "link" : "directory that cannot be listed")}, and the projects above that may be npm's root");

    /// <summary>
    /// The way of a project above two others whose packages cannot be told is gone down from where npm starts past the ways of
    /// those between: the top's way to the project, a/b/p, is gone down from there where the nearer ones' (b/p, p) find
    /// nothing, the project two directories above the nearest asked at the second directory down. Red where the walk ends at
    /// the depth of a nearer one's way, or a project above is asked by another's depth (NpmRoots.Reading).
    /// </summary>
    [Fact]
    public void AWayOfAProjectAboveTwoOthers_IsGoneDownPastTheWaysBetween()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine("a", "b", "p", "a", "b", "p"));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            new CommandsRun(
                "npm",
                null,
                $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, "package.json")}' names its packages by 'other/**', which no reading here follows"),
            HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine("a", "b", "p"))));
    }

    /// <summary>
    /// The way out of the projects above that may be npm's root, kept for a check, is no other project's: one whose project
    /// told to name it stands nearer asks none past that one, and one told farther out goes on past where the kept way ended,
    /// whichever was asked first. Red where the next one kept above one is taken for none though one farther out is to be
    /// asked, or where one at or past the project told to name it is asked (NpmRoots.Next, NpmRoots.Reading).
    /// </summary>
    /// <param name="first">The project asked first.</param>
    [Theory]
    [InlineData("p")]
    [InlineData("q")]
    public void AWayOutKeptForOneProject_IsNoOtherProjects(string first)
    {
        // Two projects in near, which cannot be told: mid names p, and the top names q, past far, which cannot be told either;
        // each holds far's way to it.
        _temp.WriteFile("package.json", """{ "workspaces": ["far/mid/near/q"] }""");
        _temp.WriteFile(Path.Combine("far", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("far", "mid", "package.json"), """{ "workspaces": ["near/p"] }""");
        _temp.WriteFile(Path.Combine("far", "mid", "near", "package.json"), """{ "workspaces": ["other/**"] }""");

        foreach (var name in new[] { "p", "q" })
        {
            _temp.WriteFile(Path.Combine("far", "mid", "near", name, "package.json"), "{}");
            Directory.CreateDirectory(_temp.Combine("far", "mid", "near", name, "mid", "near", name));
        }

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var scripts = new ProjectScripts();

        foreach (var name in new[] { first, first == "p" ? "q" : "p" })
        {
            Assert.Equal(
                name == "p"
                    ? WorkspacesChosen.None
                    : WorkspacesChosen.Unknown($"'{Path.Combine(top, "far", "package.json")}' names its packages by 'other/**', which no reading here follows"),
                NpmWorkspaces.Unasked(NpmIn(_harness.FileSystem, Path.Combine(top, "far", "mid", "near", name), scripts), ProgramTable.RowOf("npm")!.Moves!.Selecting!));
        }
    }

    /// <summary>
    /// The names on the ways of the projects above that may be npm's root are compared as a file system may read them: one that
    /// folds case finds the directory a way names in another case, at the first name and at one below it, and one that does
    /// not finds none. Red where they are compared as text (NpmRoots.Named, NpmRoots.Reading).
    /// </summary>
    /// <param name="held">The directory the project holds where the top's way to it is a/b/p, spelt so.</param>
    /// <param name="folds">Whether the file system reads two letter cases of a name as one.</param>
    [Theory]
    [InlineData("A/b/p", true)]
    [InlineData("A/b/p", false)]
    [InlineData("a/B/p", true)]
    [InlineData("a/B/p", false)]
    public void TheNamesOnTheWaysOfThoseAbove_AreComparedAsTheFileSystemReadsThem(string held, bool folds)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("a", "b", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine([Path.Combine("a", "b", "p"), .. held.Split('/')]));

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal(
            folds
                ? new CommandsRun(
                    "npm",
                    null,
                    $"'npm' is heavy by its name, for it runs its command in each package its root may name beside its project, and '{Path.Combine(top, "package.json")}' names its packages by 'other/**', which no reading here follows")
                : new CommandsRun(null, null),
            HeavyCommands.Read(
                ["npm", "run", "legs"],
                Unchecked(_temp.Combine("a", "b", "p")) with { Files = new SpeltBelow(_harness.FileSystem, Path.Combine(top, "a", "b", "p"), folds) }));
    }

    /// <summary>
    /// Of the projects above that may be npm's root, each is asked whether its second glob of the project can choose packages
    /// beside it: past the nearest, one whose packages cannot be told either, and the first told to name the project, by
    /// those it names, its path from there read as a pattern where it is one. Red where the nearest alone is asked, or the one
    /// told is not, or is for a directory alone, or where a pattern's path is taken for the directory it names
    /// (NpmRoots.Beside).
    /// </summary>
    /// <param name="outer">What the outermost names.</param>
    /// <param name="mid">The directory of the one between.</param>
    /// <param name="heavy">What the command is heavy by.</param>
    [Theory]
    [InlineData("\"**\"", "mid", "npm")]
    [InlineData("\"mid/p\", \"mid/p/mid/p/*\"", "mid", "npm")]
    [InlineData("\"mid/p\"", "mid", null)]
    [InlineData("\"*/p\", \"*/p/m/p/*\"", "[m]", "npm")]
    [InlineData("\"*/p\"", "[m]", null)]
    public void EachProjectAboveThatMayBeNpmsRoot_IsAskedWhatItMayNameBesideTheProject(string outer, string mid, string? heavy)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": [{{outer}}] }""");
        _temp.WriteFile(Path.Combine(mid, "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine(mid, "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine(mid, "p", mid.Trim('[', ']'), "p", "x", "package.json"), """{ "scripts": { "legs": "jest" } }""");

        Assert.Equal(heavy, HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine(mid, "p"))).Heavy);
    }

    /// <summary>
    /// A project whose path from a root not told is a pattern runs alone where no directory stands where npm starts, for such a
    /// pattern matches below that alone; and one that can match any package may run beside it all the same. Red where every
    /// pattern's path leaves the command heavy, or one that reaches out is asked of what stands below (NpmRoots.Beside).
    /// </summary>
    /// <param name="project">The project's directory.</param>
    /// <param name="heavy">What the command is heavy by.</param>
    [Theory]
    [InlineData("[p]", null)]
    [InlineData("!p", "npm")]
    public void AProjectThatHoldsNoDirectory_RunsBesideNoneByAPatternThatMatchesBelow(string project, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["*/**"] }""");
        _temp.WriteFile(Path.Combine(project, "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        Assert.Equal(heavy, HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine(project))).Heavy);
    }

    /// <summary>
    /// Where the packages of a project above the one npm reads cannot be told, that one may be its root: an install there can
    /// run that one's scripts and its packages', and which packages its options choose is untold, so each is heavy by npm's
    /// name, saying the file, though the project's own scripts are light. Red where such a project is passed over
    /// (RunnerStart.WorkspaceAt, NpmWorkspaces.Chosen).
    /// </summary>
    [Theory]
    [InlineData("npm install")]
    [InlineData("npm --include-workspace-root run legs")]
    public void AProjectAboveWhosePackagesCannotBeTold_LeavesNpmHeavy_SayingIt(string command)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["pkgs/**"], "scripts": { "legs": "dotnet test" } }""");
        _temp.WriteFile(Path.Combine("pkgs", "a", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");

        var run = HeavyCommands.Read(command.Split(' '), Unchecked(_temp.Combine("pkgs", "a")));

        Assert.Equal("npm", run.Heavy);
        Assert.Contains($"'{Path.Combine(Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path)), "package.json")}' names", run.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// npm's root is the first project outward from the one it reads that names it, and no project past that one is asked what
    /// it names; where one whose packages cannot be told stands nearer, that one may be it, and the one that names it. Red
    /// where a farther one that names it, or that cannot be told, stands over a nearer, where one past the one that names it
    /// is mapped, or where the walk ends at the first that cannot be told (NpmRoots.Of).
    /// </summary>
    /// <param name="outer">The pattern of the outermost project, which holds mid.</param>
    /// <param name="mid">The pattern of mid, which holds p.</param>
    /// <param name="root">Where the root stands: the outermost, mid, or p itself.</param>
    /// <param name="unsure">Where the nearest project stands that cannot be told and may be the root; none where none may.</param>
    /// <param name="namer">Where the project stands past it that names p, which may be the root too; none where none does.</param>
    /// <param name="asked">Whether the directory of the outermost is listed for what it names.</param>
    [Theory]
    [InlineData("mid/*", "p", "mid", null, null, false)]
    [InlineData("**", "p", "mid", null, null, false)]
    [InlineData("mid/*", "**", "mid/p", "mid", "", true)]
    [InlineData("other/*", "**", "mid/p", "mid", null, true)]
    [InlineData("mid/*", "other", "", null, null, true)]
    [InlineData("**", "other", "mid/p", "", null, false)]
    [InlineData("**", "**", "mid/p", "mid", null, false)]
    [InlineData("other/*", "other", "mid/p", null, null, true)]
    public void NpmsRoot_IsTheNearestAboveThatNamesTheProject_OrMay(string outer, string mid, string root, string? unsure, string? namer, bool asked)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": ["{{outer}}"] }""");
        _temp.WriteFile(Path.Combine("mid", "package.json"), $$"""{ "workspaces": ["{{mid}}"] }""");
        _temp.WriteFile(Path.Combine("mid", "p", "package.json"), "{}");

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var files = new CountedFiles(_harness.FileSystem);
        var start = At("mid/p");
        var npm = NpmWorkspaces.RootOf(NpmIn(files, start, new ProjectScripts()));

        Assert.Equal((At(root), unsure is null ? null : At(unsure), namer is null ? null : At(namer)), (npm.Root, npm.Unsure, npm.Namer));
        Assert.Equal(asked, files.Asked.ContainsKey("directory " + Path.Combine(top, outer.Split('/')[0])));

        string At(string place) => place.Length == 0 ? top : Path.Combine([top, .. place.Split('/')]);
    }

    /// <summary>
    /// npm's root for a project is the same whatever another's, read before it, had the projects above asked of: the nearer
    /// one above that names it, or whose packages cannot be told, stands over a farther one already known to name it. Red
    /// where one known already ends the walk before the nearer is asked, or stays its root once that names it too
    /// (NpmRoots.Sought, NpmRoots.Packages).
    /// </summary>
    /// <param name="mid">The pattern of mid, which holds p.</param>
    /// <param name="root">Where the root stands: the outermost, mid, or p itself.</param>
    /// <param name="unsure">Where the project stands that cannot be told and may be the root, as the outermost, which names p, then may; none where none may.</param>
    [Theory]
    [InlineData("p", "mid", null)]
    [InlineData("**", "mid/p", "mid")]
    [InlineData("other", "", null)]
    public void NpmsRoot_IsTheNearestAbove_WhateverAnotherProjectHadReadBeforeIt(string mid, string root, string? unsure)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["first", "mid/p"] }""");
        _temp.WriteFile(Path.Combine("first", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("mid", "package.json"), $$"""{ "workspaces": ["{{mid}}"] }""");
        _temp.WriteFile(Path.Combine("mid", "p", "package.json"), "{}");

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var scripts = new ProjectScripts();

        Assert.Equal((top, null, null), Of("first"));
        Assert.Equal((At(root), unsure is null ? null : At(unsure), unsure is null ? null : top), Of("mid/p"));

        (string Root, string? Unsure, string? Namer) Of(string place)
        {
            var start = At(place);
            var npm = NpmWorkspaces.RootOf(NpmIn(_harness.FileSystem, start, scripts));

            return (npm.Root, npm.Unsure, npm.Namer);
        }

        string At(string place) => place.Length == 0 ? top : Path.Combine([top, .. place.Split('/')]);
    }

    /// <summary>
    /// Where a project above the one npm reads cannot be told, the .npmrc of each that may be npm's root may be the one it
    /// reads - that one's, and each farther out up to the first told to name the project - so what any gives leaves npm's
    /// command heavy by its name; none past that one's is read. Red where the nearest alone is read
    /// (ManagerSettings.OfNpm), or one past the one that names the project.
    /// </summary>
    /// <param name="file">The .npmrc, below the top.</param>
    /// <param name="text">What it says.</param>
    /// <param name="heavy">What a script of the project's that is light is heavy by.</param>
    [Theory]
    [InlineData("out/mid/.npmrc", "global=true", "npm")]
    [InlineData("out/.npmrc", "include-workspace-root=true", "npm")]
    [InlineData("out/.npmrc", "workspace=x", "npm")]
    [InlineData("out/.npmrc", "global=true", "npm")]
    [InlineData("out/.npmrc", "workspaces=false", null)]
    [InlineData(".npmrc", "global=true", null)]
    public void EachProjectAboveThatMayBeNpmsRoot_HasItsSettingsRead(string file, string text, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["out/mid/p"] }""");
        _temp.WriteFile(Path.Combine("out", "package.json"), """{ "workspaces": ["mid/p"] }""");
        _temp.WriteFile(Path.Combine("out", "mid", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("out", "mid", "p", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
        _temp.WriteFile(Path.Combine(file.Split('/')), text + "\n");

        Assert.Equal(heavy, HeavyCommands.Read(["npm", "run", "legs"], Unchecked(_temp.Combine("out", "mid", "p"))).Heavy);
    }

    /// <summary>
    /// What the files of the projects that may be npm's root give is kept for a check with how far their way out went, so one
    /// that ends nearer takes none past its end, and one that ends farther goes on: each project's read alike whichever was
    /// read before it. Red where what was kept is taken whole, or as all there is (ManagerSettings.WayUp).
    /// </summary>
    /// <param name="first">The project read first.</param>
    [Theory]
    [InlineData("p")]
    [InlineData("q")]
    public void TheSettingsOfTheProjectsThatMayBeNpmsRoot_AreEachCommandsOwn_WhicheverWasReadBefore(string first)
    {
        // Two projects in near, which cannot be told: mid names p, and the top names q, past far, which cannot be told either.
        _temp.WriteFile("package.json", """{ "workspaces": ["far/mid/near/q"] }""");
        _temp.WriteFile(Path.Combine("far", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("far", ".npmrc"), "global=true\n");
        _temp.WriteFile(Path.Combine("far", "mid", "package.json"), """{ "workspaces": ["near/p"] }""");
        _temp.WriteFile(Path.Combine("far", "mid", "near", "package.json"), """{ "workspaces": ["other/**"] }""");
        _temp.WriteFile(Path.Combine("far", "mid", "near", "p", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("far", "mid", "near", "q", "package.json"), "{}");

        var top = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var scripts = new ProjectScripts();
        var row = ProgramTable.RowOf("npm")!;

        foreach (var name in new[] { first, first == "p" ? "q" : "p" })
        {
            var start = Path.Combine(top, "far", "mid", "near", name);

            Assert.Equal<string>(
                name == "p" ? [] : [Path.Combine(top, "far", ".npmrc")],
                ManagerSettings.Moving(row, NpmIn(_harness.FileSystem, start, scripts)).Select(setting => setting.File!));
        }
    }

    /// <summary>
    /// The packages of npm's root are mapped, and kept by their names and their places, once for a line however many of its
    /// commands choose among them, whether npm starts in one of them or in the root: steps linear in the commands and the
    /// packages. Red where a command goes through the root's packages for its filter (NpmPackages, NpmRoots.Packages).
    /// </summary>
    /// <param name="start">The directory the line starts in.</param>
    [Theory]
    [InlineData("packages/p000000")]
    [InlineData("")]
    public void EachCommandThatChoosesNpmsWorkspaces_LooksItsFiltersUp(string start)
    {
        LinearWork.Holds(
            count =>
            {
                _temp.WriteFile(
                    "package.json",
                    $$"""{ "workspaces": ["packages/*"], "scripts": { {{string.Join(", ", Enumerable.Range(0, count).Select(at => $"\"prego{at:D6}\": \"npm -w p{at:D6} run legs\", \"go{at:D6}\": \"{(at + 1 < count ? $"npm run go{at + 1:D6}" : "eslint .")}\""))}} } }""");

                for (var at = 0; at < count; at++)
                {
                    _temp.WriteFile(
                        Path.Combine("packages", $"p{at:D6}", "package.json"),
                        $$"""{ "scripts": { "legs": "eslint .", "go000000": "{{(at + 1 < count ? $"npm -w p{at + 1:D6} run go000000" : "eslint .")}}" } }""");
                }

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "go000000"], Unchecked(start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/')))));
            },
            20,
            $"the commands of a line that choose npm's workspaces, from '{start}'");
    }

    /// <summary>
    /// A list of filters npm's .npmrc gives is gone through once for a line, however many of its commands it chooses for from
    /// one place: steps linear in the filters and the commands together. Red where each command resolves each filter again
    /// (NpmRoots.Choosing).
    /// </summary>
    [Fact]
    public void AListOfFiltersInNpmsSettings_IsGoneThroughOnceForALine()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["packages/a"] }""");

        LinearWork.Holds(
            count =>
            {
                _temp.WriteFile(".npmrc", string.Concat(Enumerable.Repeat("workspace[]=a\n", count)));
                _temp.WriteFile(
                    Path.Combine("packages", "a", "package.json"),
                    $$"""{ "name": "a", "scripts": { {{string.Join(", ", Enumerable.Range(0, count).Select(at => $"\"s{at:D6}\": \"{(at + 1 < count ? $"npm run s{at + 1:D6}" : "eslint .")}\""))}} } }""");

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "s000000"], Unchecked(_temp.Combine("packages", "a"))));
            },
            20,
            "the filters of npm's settings, and the commands they choose for");
    }

    /// <summary>
    /// A family of a workspace's patterns that names its directories after a '*' is looked up among what each directory
    /// holds: steps linear in the patterns and the directories. A name asked of otherwise than the directory spells it is
    /// asked of the file system. Red where each directory is asked of each name (NpmWorkspaces.Packages).
    /// </summary>
    [Fact]
    public void APatternFamilyOfNpmsWorkspaces_IsLookedUpAmongWhatEachDirectoryHolds()
    {
        LinearWork.Holds(
            count =>
            {
                _temp.WriteFile("package.json", $$"""{ "workspaces": [{{string.Join(", ", Enumerable.Range(0, count).Select(at => $"\"*/x{at:D6}\""))}}] }""");

                for (var at = 0; at < count; at++)
                {
                    _temp.WriteFile(Path.Combine($"d{at:D6}", $"x{at:D6}", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                }

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "-ws", "run", "legs"], Unchecked(_temp.Path)));
            },
            20,
            "patterns that share their first name, and the directories it names");
    }

    /// <summary>
    /// As many directories a workspace's patterns name, each by its own, as names others give what a '*' reaches, one of which
    /// no directory holds: steps linear in both together, wherever on the way the names part. Red where the names the '*'
    /// brings are gone through again for each directory named (NpmWorkspaces.PatternNames).
    /// </summary>
    /// <param name="named">What a pattern of a directory named says after its name.</param>
    /// <param name="any">What one of the others says before its own.</param>
    /// <param name="held">What each directory holds its package in.</param>
    [Theory]
    [InlineData("z", "*", "z")]
    [InlineData("*/z", "*/*", "w/z")]
    [InlineData("w/z", "*/w", "w/z")]
    public void TheNamesAStarBringsToEachDirectoryNamed_AreLookedUpByWhatItHolds(string named, string any, string held)
        => LinearWork.Holds(
            count =>
            {
                var root = "n" + count;

                _temp.WriteFile(
                    Path.Combine(root, "package.json"),
                    $$"""{ "workspaces": [{{string.Join(", ", Enumerable.Range(0, count).Select(at => $"\"d{at:D6}/{named}\", \"{any}/y{at:D6}\""))}}] }""");

                for (var at = 0; at < count; at++)
                {
                    _temp.WriteFile(Path.Combine([root, $"d{at:D6}", .. held.Split('/'), "package.json"]), $$"""{ "name": "p{{at:D6}}", "scripts": { "legs": "eslint ." } }""");
                }

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "-ws", "run", "legs"], Unchecked(_temp.Combine(root))));
            },
            20,
            "the directories patterns name, and the names others give what any holds");

    /// <summary>
    /// The directories a workspace's patterns reach by '*' and by name are each walked once, with the names that reach them:
    /// as many more directories below a/a/a/a/a cost the same steps whether eight of the patterns of '*' or a at each name
    /// reach them or all thirty-two do, each naming a directory none holds too, beside them, in each, or beside what each
    /// holds in one of a name they share, or not, and their packages are given the same. Red where each pattern walks its
    /// directories itself, or the names after each of those that reach one are looked up apart however many it holds, or those
    /// a '*' brings are made again for each directory a pattern of its own names beside them, there or below it
    /// (NpmWorkspaces.Packages, PatternNames).
    /// </summary>
    /// <param name="ends">What each pattern's last names are, '|' between one and another.</param>
    /// <param name="own">What each directory's own pattern names its package in, after its name, with a / before it; none where it has no pattern of its own.</param>
    [Theory]
    [InlineData("*", null)]
    [InlineData("*|gone", null)]
    [InlineData("*|*/gone", null)]
    [InlineData("*", "")]
    [InlineData("*|gone", "")]
    [InlineData("*|*/gone", "")]
    [InlineData("*/w/gone", "/w/z")]
    public void TheDirectoriesPatternsReachByAnyNameAndByTheirOwn_AreEachWalkedOnce(string ends, string? own)
    {
        const int Names = 5;
        const int Directories = 40;
        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        foreach (var count in (int[])[Directories, 2 * Directories])
        {
            for (var at = 0; at < count; at++)
            {
                _temp.WriteFile(
                    Path.Combine([$"s{count:D3}", .. Enumerable.Repeat("a", Names), .. $"p{at:D3}{own}".Split('/'), "package.json"]),
                    $$"""{ "name": "p{{at:D3}}" }""");
            }
        }

        var eight = More(8);

        Assert.True(eight > 0);
        Assert.Equal(eight, More(1 << Names));

        long More(int patterns) => Steps(patterns, 2 * Directories) - Steps(patterns, Directories);

        long Steps(int patterns, int count)
        {
            _temp.WriteFile(
                "package.json",
                $$"""{ "workspaces": [{{string.Join(", ", Enumerable.Range(0, patterns).SelectMany(pattern => ends.Split('|').Select(end => $"\"s{count:D3}/{string.Join('/', Enumerable.Range(0, Names).Select(name => (pattern >> name & 1) == 0 ? "*" : "a"))}/{end}\"")).Concat(Enumerable.Range(0, own is null ? 0 : count).Select(at => $"\"s{count:D3}/{string.Join('/', Enumerable.Repeat("a", Names))}/p{at:D3}{own}\"")))}}] }""");

            return Work.Counted(() => Assert.Equal(
                Enumerable.Range(0, count).Select(at => $"p{at:D3}"),
                NpmWorkspaces.Packages(new RunnerTree(_harness.FileSystem, root, new ProjectScripts()), root).Found.Select(package => package.Name)));
        }
    }

    /// <summary>
    /// The packages a workspace's patterns name are given in the patterns' order, each where the first that names it does, and
    /// those of one by their names. Red where they are given as the directories are met (NpmWorkspaces.Packages).
    /// </summary>
    [Fact]
    public void ThePackagesOfNpmsWorkspaces_AreGivenInTheirPatternsOrder()
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["z/b", "*/c", "a/*", "top", "z/*"] }""");

        foreach (var place in (string[])["a/b", "a/c", "top", "z/a", "z/b", "z/c"])
        {
            _temp.WriteFile(Path.Combine([.. place.Split('/'), "package.json"]), $$"""{ "name": "{{place.Replace('/', '-')}}" }""");
        }

        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));

        Assert.Equal<string>(["z-b", "a-c", "z-c", "a-b", "top", "z-a"], NpmWorkspaces.Packages(NpmIn(_harness.FileSystem, root, new ProjectScripts()), root).Found.Select(package => package.Name));
    }

    /// <summary>
    /// A directory a pattern of its own names is reached by what a '*' beside that name brings too: the pattern that ends at
    /// it there, and the names after it, looked up and asked of with its own - a name its own spells among those brought too,
    /// whatever its own has after it, a '*' brought beside a name a brought set seeks, and a name sought in the sets still
    /// apart, a set brought inside a brought one among them. Red where one of them is lost beside its own (PatternNames.Ends,
    /// Named, After, Brings, Seeks).
    /// </summary>
    /// <param name="workspaces">What the root names.</param>
    /// <param name="package">The one package there.</param>
    [Theory]
    [InlineData("\"packages/*\", \"packages/app/plugins/*\"", "packages/app")]
    [InlineData("\"a\", \"*/y\"", "a/y")]
    [InlineData("\"packages/app/x\", \"*/app/y\"", "packages/app/y")]
    [InlineData("\"packages/core\", \"*/api\", \"*/web\"", "packages/api")]
    [InlineData("\"packages/*\", \"*/app/plugins/*\"", "packages/app")]
    [InlineData("\"p/q/r\", \"*/*/a\", \"*/q/b\", \"*/q/c\"", "p/q/a")]
    public void ADirectoryNamedByItsOwn_IsReachedByAStarBesideIt(string workspaces, string package)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": [{{workspaces}}] }""");
        _temp.WriteFile(Path.Combine([.. package.Split('/'), "package.json"]), """{ "scripts": { "legs": "jest" } }""");

        Assert.Equal("jest", HeavyCommands.Read(["npm", "-ws", "run", "legs"], Unchecked(_temp.Path)).Heavy);
    }

    /// <summary>Where npm started in <paramref name="start"/>, its project there, reads its files, its root the one it finds above.</summary>
    private static RunnerTree NpmIn(IFileSystem files, string start, ProjectScripts? scripts = null)
    {
        var tree = new RunnerTree(files, start, scripts) { Project = _ => new ReadPlace(start, null) { From = start } };

        return tree with { Npm = new(() => NpmWorkspaces.RootFrom(tree, above: true), LazyThreadSafetyMode.None) };
    }

    /// <summary>
    /// npm's root is the command's own, carried to each place it is read in: one asked for where none was carried is a defect,
    /// never found again from that place, which can be a package npm starts elsewhere. Red where it is (NpmWorkspaces.RootOf).
    /// </summary>
    [Fact]
    public void NpmsRootAskedForWhereNoneWasCarried_IsADefect()
        => Assert.Equal(
            $"npm's root is asked for in '{_temp.Path}', where none was carried for its command.",
            Assert.Throws<InvalidOperationException>(() => NpmWorkspaces.RootOf(new RunnerTree(_harness.FileSystem, _temp.Path))).Message);

    /// <summary>
    /// Several names a workspace's patterns seek in one directory are each there as the file system reads them: looked up
    /// among what the directory holds, one spelt otherwise asked of, among the brought sets still apart too; and in one that
    /// cannot be listed, each asked of. Red where a name spelt otherwise is passed over (PatternNames.Alike), or such a directory leaves the packages untold (NpmWorkspaces.Packages).
    /// </summary>
    /// <param name="above">What the patterns of all but one of the names say before them: the directory's own name, or the '*' that brings them to it, after as many other patterns as keep the brought sets apart.</param>
    /// <param name="listed">Whether the directory can be listed.</param>
    /// <param name="folds">Whether the file system reads two letter cases of a name as one.</param>
    /// <param name="found">The packages found, by their directories' names as the patterns spell them, apart by <c>|</c>.</param>
    [Theory]
    [InlineData("packages", true, false, "b")]
    [InlineData("packages", true, true, "Api|b")]
    [InlineData("packages", false, true, "Api|b")]
    [InlineData("*", true, false, "b")]
    [InlineData("*", true, true, "Api|b")]
    [InlineData("*", false, true, "Api|b")]
    [InlineData("*/w\", \"*/x\", \"*/y\", \"*/z\", \"*", true, true, "Api|b")]
    public void TheNamesPatternsSeekInADirectory_AreThereAsTheFileSystemReadsThem(string above, bool listed, bool folds, string found)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": ["{{above}}/Api", "packages/b", "{{above}}/gone"] }""");
        _temp.WriteFile(Path.Combine("packages", "api", "package.json"), "{}");
        _temp.WriteFile(Path.Combine("packages", "b", "package.json"), "{}");

        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Path));
        var packages = NpmWorkspaces.Packages(new RunnerTree(new SpeltFiles(_harness.FileSystem, root, listed, folds), root, new ProjectScripts()), root);

        Assert.Null(packages.Untold);
        Assert.Equal<string>(found.Split('|'), packages.Found.Select(package => Path.GetFileName(package.Path)));
    }

    /// <summary>A file system that reads two letter cases of the name api as one, or as two, whatever the machine's does, and whose packages can be listed, or not.</summary>
    private sealed class SpeltFiles(IFileSystem inner, string root, bool listed, bool folds) : PassThroughFileSystem(inner)
    {
        private readonly string _packages = Path.Combine(root, "packages");

        public override IEnumerable<string> EnumerateDirectories(string path)
            => listed || path != _packages ? base.EnumerateDirectories(path) : throw new UnauthorizedAccessException($"'{path}' cannot be listed by the test");

        public override bool DirectoryExists(string path) => Spelt(path) is { } spelt && base.DirectoryExists(spelt);

        public override bool FileExists(string path) => Spelt(path) is { } spelt && base.FileExists(spelt);

        public override string ResolveLinks(string path) => base.ResolveLinks(Spelt(path) ?? path);

        /// <summary>The path as the disk holds it; none where this file system holds no such name.</summary>
        private string? Spelt(string path)
            => !path.StartsWith(Path.Combine(_packages, "Api"), StringComparison.Ordinal) ? path
                : folds ? Path.Combine(_packages, "api") + path[Path.Combine(_packages, "Api").Length..]
                : null;
    }

    /// <summary>A file system that counts what each path is asked: listed, looked for as a directory, its links followed.</summary>
    private sealed class CountedFiles(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public Dictionary<string, int> Asked { get; } = new(StringComparer.Ordinal);

        public override IEnumerable<string> EnumerateDirectories(string path) => Count("list " + path, () => base.EnumerateDirectories(path));

        public override bool DirectoryExists(string path) => Count("directory " + path, () => base.DirectoryExists(path));

        public override string ResolveLinks(string path) => Count("links " + path, () => base.ResolveLinks(path));

        private T Count<T>(string key, Func<T> asked)
        {
            Asked[key] = Asked.GetValueOrDefault(key) + 1;
            return asked();
        }
    }

    /// <summary>
    /// A filter npm's words name again, and a pattern of the root's packages named again in any of its spellings - a
    /// leading / or ./, a trailing / - are met once: the packages of the directory a filter names taken once, the
    /// directories a pattern names listed once, each package's file looked up once, so the steps are linear in the filters,
    /// the patterns and the packages. Red where each filter takes its directory's packages again, or each pattern walks its
    /// directories again (NpmWorkspaces.Chosen, NpmWorkspaces.Packages).
    /// </summary>
    /// <param name="again">What is named again: the filter, or the pattern.</param>
    [Theory]
    [InlineData("filter")]
    [InlineData("pattern")]
    public void WhatChoosesNpmsWorkspacesNamedAgain_IsMetOnce(string again)
    {
        string[] spellings = ["packages/*", "./packages/*", "/packages/*", "packages/*/"];

        LinearWork.Holds(
            count =>
            {
                var patterns = again == "pattern" ? Enumerable.Range(0, count).Select(at => spellings[at % spellings.Length]) : ["packages/*"];

                _temp.WriteFile("package.json", $$"""{ "workspaces": [{{string.Join(", ", patterns.Select(pattern => $"\"{pattern}\""))}}], "scripts": {} }""");

                for (var at = 0; at < count; at++)
                {
                    _temp.WriteFile(Path.Combine("packages", $"p{at:D6}", "package.json"), """{ "scripts": { "legs": "eslint ." } }""");
                }

                var words = new List<string> { "npm", "run", "legs" };
                words.AddRange(again == "filter" ? Enumerable.Range(0, count).SelectMany(_ => new[] { "-w", "packages" }) : ["-ws"]);

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(words, Unchecked(_temp.Path)));
            },
            20,
            again == "filter" ? "filters named again and packages" : "patterns named again and packages");
    }

    /// <summary>
    /// A settings file a manager reads of its project that gives it an option that runs its command elsewhere is read as that
    /// option is, so a command whose scripts here are light is heavy by the manager's name, saying the setting and its file:
    /// npm's .npmrc as npm's ini reads it - a key alone true, one given nothing true for a flag, the last of two standing,
    /// a list, quotes, a comment after a value, a section's keys none of npm's but one named as the option or as a part of
    /// it, over which a variable that gives the option stands as over any value of it - with what npm
    /// fills from a variable told by no reading where it may be one, and never else; yarn 1's .yarnrc, its --cwd for every
    /// command or one; pnpm's workspace file, its global, read as written beside a key pnpm fills from a variable, which
    /// may be its global, so pnpm is heavy beside one alone too, saying why - but where a variable gives its global, which
    /// stands over what such a key may give as over one written. Light where the file says what leaves the
    /// command where it is; where a variable says so over it; where a word names the directory over it; where the program
    /// only asks its version; for another manager; and for a workspace file pnpm's reading fails on, with which pnpm ends.
    /// Red where no file is read, where a line is read otherwise than its program reads it, where what stands over a file
    /// does not, or where pnpm's file whose keys cannot be told says nothing (ManagerSettings, CommandPlace.Configured,
    /// RunnerStart.PnpmSettingsAt).
    /// </summary>
    [Theory]
    [InlineData(".npmrc", "workspaces=true", null, "npm run build", "*workspaces=true|'{1}' names no packages for it to run in")]
    [InlineData(".npmrc", "workspaces", null, "npm run build", "*workspaces=true|'{1}' names no packages for it to run in")]
    [InlineData(".npmrc", "workspaces=", null, "npm run build", "*workspaces=|'{1}' names no packages for it to run in")]
    [InlineData(".npmrc", "workspace=a\0b", null, "npm run build", "*workspace=a\0b|its filter 'a\0b' is no path, so it names no package")]
    [InlineData(".npmrc", "workspaces=false", null, "npm run build", null)]
    [InlineData(".npmrc", "workspaces=false\r\nworkspaces=true", null, "npm run build", "*workspaces=true|'{1}' names no packages for it to run in")]
    [InlineData(".npmrc", "workspaces=true\nworkspaces=false", null, "npm run build", null)]
    [InlineData(".npmrc", "workspace[]=web\nworkspace[]=api", null, "npm run build", "*workspace=web|its filter 'web' names none of the packages '{1}' names")]
    [InlineData(".npmrc", "workspace=", null, "npm run build", "*workspace=|its filter '' names no package")]
    [InlineData(".npmrc", " \"workspace\" = 'web' ", null, "npm run build", "*workspace=web|its filter 'web' names none of the packages '{1}' names")]
    [InlineData(".npmrc", "workspaces = false ; workspaces = true", null, "npm run build", null)]
    [InlineData(".npmrc", "; workspaces=true\n  # workspaces=true\n=true", null, "npm run build", null)]
    [InlineData(".npmrc", "[other]\nworkspaces=true", null, "npm run build", null)]
    [InlineData(".npmrc", "[workspaces]\nany=1", null, "npm run build", "*its section '[workspaces]")]
    [InlineData(".npmrc", "[workspaces.web]\nany=1", null, "npm run build", "*its section '[workspaces.web]")]
    [InlineData(".npmrc", "[workspaces.web]\nany=1", "npm_config_workspaces=false", "npm run build", null)]
    [InlineData(".npmrc", "global=true", null, "npm run build", "*global=true")]
    [InlineData(".npmrc", "location=global", null, "npm run build", "*location=global")]
    [InlineData(".npmrc", "location=project\nprefix=web\nworkspaces-update=true", null, "npm run build", null)]
    [InlineData(".npmrc", "workspaces=${ALL}", null, "npm run build", "where '{0}' may say, whose workspaces is '${ALL}', which npm fills from a variable")]
    [InlineData(".npmrc", "work${REST}=true", null, "npm run build", "where '{0}' may say, a key of which npm fills from a variable")]
    [InlineData(".npmrc", "//${HOST}/:_authToken=${TOKEN}", null, "npm run build", null)]
    [InlineData(".npmrc", "workspaces=true", "npm_config_workspaces=false", "npm run build", null)]
    [InlineData(".npmrc", "workspaces=true", "npm_config_workspaces=", "npm run build", "*workspaces=true|'{1}' names no packages for it to run in")]
    [InlineData(".npmrc", "workspaces=true", "npm_config_global=false", "npm run build", "*workspaces=true|'{1}' names no packages for it to run in")]
    [InlineData(".npmrc", "workspaces=true\nglobal=true", "npm_config_workspaces=false", "npm run build", "*global=true")]
    [InlineData(".npmrc", "workspaces=true", null, "npm --version", null)]
    [InlineData(".npmrc", "workspaces=true\nglobal=true", null, "pnpm run build", null)]
    [InlineData(".npmrc", "workspaces=true\n--cwd=web", null, "yarn run build", null)]
    [InlineData(".yarnrc", "--cwd \"web\"", null, "yarn run build", "in the directory the '--cwd' of '{0}' names")]
    [InlineData(".yarnrc", "lastUpdateCheck 1\n\"--run.cwd\" web", null, "yarn run build", "in the directory the '--run.cwd' of '{0}' names")]
    [InlineData(".yarnrc", "--*.cwd web", null, "yarn run build", "in the directory the '--*.cwd' of '{0}' names")]
    [InlineData(".yarnrc", "# --cwd web\n--install.flat true # --cwd web\ncwd web", null, "yarn run build", null)]
    [InlineData(".yarnrc", "--cwd web", null, "yarn --cwd . run build", null)]
    [InlineData(".yarnrc", "--cwd web", null, "npm run build", null)]
    [InlineData("pnpm-workspace.yaml", "global: true", null, "pnpm run build", "*global: true")]
    [InlineData("pnpm-workspace.yaml", "global: false", null, "pnpm run build", null)]
    [InlineData("pnpm-workspace.yaml", "global: true", "PNPM_CONFIG_GLOBAL=false", "pnpm run build", null)]
    [InlineData("pnpm-workspace.yaml", "global: true", null, "pnpm --ignore-workspace run build", null)]
    [InlineData("pnpm-workspace.yaml", "global: '${ALL}'", null, "pnpm run build", "where '{0}' may say, whose global is '${ALL}', which pnpm fills from a variable")]
    [InlineData("pnpm-workspace.yaml", "'${SETTING}': true", null, "pnpm add x", "where '{0}' may say, which writes a key pnpm fills from a variable, '${SETTING}'")]
    [InlineData("pnpm-workspace.yaml", "'${SETTING}': true", "PNPM_CONFIG_GLOBAL=false", "pnpm add x", null)]
    [InlineData("pnpm-workspace.yaml", "global: true\n'${SETTING}': true", null, "pnpm add x", "*global: true")]
    [InlineData("pnpm-workspace.yaml", "global: true\nx: !!js/undefined ''", null, "pnpm add x", null)]
    [InlineData("pnpm-workspace.yaml", "'${SETTING}': true\nx: !!js/undefined ''", null, "pnpm add x", null)]
    [InlineData("pnpm-workspace.yaml", "dir: web\nworkspaceDir: web", null, "pnpm run build", null)]
    public void ASettingsFileThatMovesAManager_IsReadAsItsOption(string file, string text, string? variable, string command, string? where)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "eslint ." } }""");

        var path = _temp.WriteFile(file, text + "\n");
        var words = command.Split(' ');
        var said = where is not ['*', .. var setting] ? where?.Replace("{0}", path, StringComparison.Ordinal)
            : setting.Split('|') is [var given, ..] parts
                ? $"{ProgramTable.RowOf(words[0])!.Moves!.Untold!.Said}, given {(given.StartsWith("its ", StringComparison.Ordinal) ? string.Empty : "'")}{given}' in '{path}'"
                    + (parts is [_, var why] ? $", and {string.Format(CultureInfo.InvariantCulture, why, path, Path.Combine(_temp.Path, "package.json"))}" : string.Empty)
                : null;
        var run = said is null ? new CommandsRun(null, null) : new CommandsRun(words[0], null, $"'{words[0]}' is heavy by its name, for it runs its command {said}");

        Dictionary<string, string?> variables = new() { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };

        if (variable is not null)
        {
            // Given by the line's own words, then by the environment it starts in.
            Assert.Equal(run, HeavyCommands.Read(["env", variable, .. words], Unchecked(_temp.Path)));

            variables[variable[..variable.IndexOf('=', StringComparison.Ordinal)]] = variable[(variable.IndexOf('=', StringComparison.Ordinal) + 1)..];
        }

        Assert.Equal(run, HeavyCommands.Read(words, Place(_temp.Path) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables }));
    }

    /// <summary>
    /// A --cwd among yarn's words stands over the --cwd its project's .yarnrc gives it only where it is surely yarn's own:
    /// before its command, a command of its own that hands nothing on, or a line with a -- after it. After its run's script's name,
    /// or a script's named as its command, yarn 1 hands it to the script: no move of yarn's, the file's move stands, and the
    /// script is handed an option, so yarn is heavy by its name - as it was when the word was read as yarn's, so these
    /// rows pin the reading, and the set-up's (LegSetUpsTests.ASettingsFileThatMovesAManager_IsRefusedInASetUp) go red
    /// where every word before a -- is read as yarn's own (ProgramTable.DirectoryOf, ProxiedWords.OwnUntil); and the --
    /// row where where a line's -- stands is not read (SharedWords' _ended).
    /// </summary>
    [Theory]
    [InlineData("yarn run build --cwd .", "yarn")]
    [InlineData("yarn run build --cwd . --", null)]
    [InlineData("yarn build --cwd .", "yarn")]
    [InlineData("yarn --cwd . run build", null)]
    [InlineData("yarn install --cwd .", null)]
    public void AWordYarnHandsItsScript_IsNoneOfItsOwn(string command, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "eslint ." } }""");
        _temp.WriteFile(".yarnrc", "--cwd web\n");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(command.Split(' '), Place(_temp.Path)));
    }

    /// <summary>
    /// Two settings files on one way up are both read: npm's project's .npmrc that leaves it where it is hides not the one
    /// of the workspace above, which npm reads in its place, nor yarn's nearest .yarnrc that names no directory one above
    /// that does. Red where a walk ends at the first file it finds (ManagerSettings.OfNpm, ManagerSettings.OfYarn).
    /// </summary>
    [Theory]
    [InlineData(".npmrc", "workspaces=false\n", "global=true\n", "npm run build")]
    [InlineData(".yarnrc", "--flat true\n", "--cwd web\n", "yarn run build")]
    public void ASettingsFileBelowAnother_HidesNotTheOneAbove(string file, string near, string above, string command)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["pkg"], "scripts": { "build": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("pkg", "package.json"), """{ "scripts": { "build": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("pkg", file), near);
        _temp.WriteFile(file, above);

        var words = command.Split(' ');

        Assert.Equal(words[0], HeavyCommands.Read(words, Place(_temp.Combine("pkg"))).Heavy);
    }

    /// <summary>
    /// A manager whose links on the way to where it reads its words cannot be followed past a place raises that place, for
    /// the command to be refused (13) - never read as one with no project, whose settings files would go unread and the
    /// command read light. Red where the walk to the project takes the place for no project (CommandPlace.Project).
    /// </summary>
    [Fact]
    public void AManagersProjectPastAPlaceTheWalkCannotSeePast_IsRaisedNamingIt()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "install": "eslint ." } }""");
        _temp.WriteFile(".yarnrc", "--cwd web\n");

        var untold = new UntoldOn(_harness.FileSystem, nameof(IFileSystem.ResolveLinks), _temp.Path);
        var place = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, untold, _ => null, () => []);

        var raised = Assert.Throws<UntoldPathException>(() => HeavyCommands.Read(["yarn", "install"], place));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// The .npmrc npm reads is its root's, wherever below it npm starts: the project's own, or the one of a project above
    /// whose workspaces hold that project, which npm reads in its place, never the project's then - never one beside where
    /// npm starts, nor one above whose packages do not hold the project; the project a word's --prefix names has its own.
    /// yarn 1's is in every directory from where it starts up. Red where the file is sought beside the start, where the
    /// root's is left out or the workspace's own read beside it, or where a project above is read whatever its packages
    /// (ManagerSettings.OfNpm, NpmWorkspaces.RootOf).
    /// </summary>
    [Theory]
    [InlineData("pkg/.npmrc", "pkg/src", "npm run build", false)]
    [InlineData("pkg/src/.npmrc", "pkg/src", "npm run build", false)]
    [InlineData(".npmrc", "pkg/src", "npm run build", true)]
    [InlineData(".npmrc", "mid/pkg", "npm run build", false)]
    [InlineData("mid/.npmrc", "mid/pkg", "npm run build", false)]
    [InlineData("mid/pkg/.npmrc", "mid/pkg", "npm run build", true)]
    [InlineData("pkg/.npmrc", "", "npm run build", false)]
    [InlineData("pkg/.npmrc", "", "npm --prefix pkg run build", true)]
    [InlineData(".yarnrc", "pkg/src", "yarn run build", true)]
    [InlineData("pkg/src/.yarnrc", "pkg/src", "yarn run build", true)]
    [InlineData("pkg/src/.yarnrc", "pkg", "yarn run build", false)]
    public void TheSettingsFilesAManagerReads_AreThoseOfTheProjectItRunsIn(string file, string start, string command, bool read)
    {
        const string Light = """{ "scripts": { "build": "eslint ." } }""";

        _temp.WriteFile("package.json", """{ "workspaces": ["pkg"], "scripts": { "build": "eslint ." } }""");

        foreach (var project in new[] { "pkg", "mid", "mid/pkg" })
        {
            _temp.WriteFile(Path.Combine([.. project.Split('/'), "package.json"]), Light);
        }

        _temp.WriteFile(Path.Combine(file.Split('/')), file.EndsWith(".yarnrc", StringComparison.Ordinal) ? "--cwd web\n" : "global=true\n");

        var from = start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/'));
        Directory.CreateDirectory(from);
        var words = command.Split(' ');

        Assert.Equal(read ? words[0] : null, HeavyCommands.Read(words, Place(from)).Heavy);
    }

    /// <summary>
    /// A settings file that is there and cannot be read may hold anything: the command is heavy by its manager's name, saying
    /// the file and what its read said - but yarn's where a word names its directory, which stands over what it may hold.
    /// Red where it is read as one that is not there.
    /// </summary>
    [Theory]
    [InlineData(".npmrc", "npm run build", true)]
    [InlineData(".npmrc", "yarn run build", false)]
    [InlineData(".yarnrc", "yarn run build", true)]
    [InlineData(".yarnrc", "yarn --cwd . run build", false)]
    public void ASettingsFileThatDoesNotRead_LeavesItsManagerHeavy_SayingWhy(string file, string command, bool heavy)
    {
        Scripts([("build", "eslint .")]);

        var path = _temp.WriteFile(file, "a=1\n");
        var words = command.Split(' ');

        Assert.Equal(
            heavy
                ? new CommandsRun(words[0], null, $"'{words[0]}' is heavy by its name, for it runs its command where '{path}' may say, which is there but does not read: '{path}' cannot be read by the test")
                : new CommandsRun(null, null),
            HeavyCommands.Read(words, Place(_temp.Path) with { Files = new Unreadable(_harness.FileSystem, file) }));
    }

    /// <summary>
    /// What pnpm's workspace file gives its global is any value but a null or a false as js-yaml reads them, whatever else
    /// the file says - a key pnpm fills from a variable beside it too: a quoted one is text, which sets it; none in a file
    /// pnpm's reading fails on, with which pnpm ends. Red where a spelling is read otherwise than pnpm reads it, or where
    /// the global is not read beside a key that cannot be told.
    /// </summary>
    [Theory]
    [InlineData("global: true", "true")]
    [InlineData("global: FALSE", null)]
    [InlineData("global: 'false'", "false")]
    [InlineData("global: ~", null)]
    [InlineData("global:", null)]
    [InlineData("global: [a]", "...")]
    [InlineData("globalDir: web", null)]
    [InlineData("pnpmfile: hooks.cjs\nglobal: true", "true")]
    [InlineData("global: true\n'${SETTING}': true", "true")]
    [InlineData("'${SETTING}': true\n<<: {global: true}", "true")]
    [InlineData("global: true\nx: !!js/undefined ''", null)]
    [InlineData("global: true\n'${SETTING}': true\nx: !!js/undefined ''", null)]
    public void WhatPnpmsWorkspaceFileGivesItsGlobal_IsReadAsPnpmReadsIt(string text, string? global)
    {
        var file = _temp.WriteFile("pnpm-workspace.yaml", text + "\n");

        Assert.Equal(global, RunnerStart.PnpmSettingsAt(new RunnerTree(_harness.FileSystem, _temp.Path), file).Global);
    }

    /// <summary>
    /// The settings files of a manager's project are read once for a line, however many commands its scripts run there, in
    /// steps linear in their lines - counted at the path the row wrote, so one the machine holds above (a .yarnrc in the
    /// account's home) is not. Red where each command reads its file again (ProjectScripts.Moves), or a line goes through
    /// those before it.
    /// </summary>
    [Theory]
    [InlineData(".npmrc", "npm", "workspace{0}=x", "workspaces=false")]
    [InlineData(".yarnrc", "yarn", "--run.folder{0} x", "--flat true")]
    public void AManagersSettingsFiles_AreReadOnceForALine_InStepsLinearInThem(string file, string manager, string line, string last)
    {
        LinearWork.Holds(
            count =>
            {
                Scripts(Enumerable.Range(0, count).Select(at => ($"s{at}", $"{manager} run s{at + 1}")).Append(($"s{count}", "eslint .")));
                var path = _temp.WriteFile(file, string.Join('\n', Enumerable.Range(0, count).Select(at => line.Replace("{0}", $"{at}", StringComparison.Ordinal)).Append(last)));

                return () =>
                {
                    var files = new CountedReads(_harness.FileSystem, path);

                    Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read([manager, "run", "s0"], Place(_temp.Path) with { Files = files }));
                    Assert.Equal(1, files.Reads);
                };
            },
            64,
            "the lines of a manager's settings file and the scripts that run there");
    }

    /// <summary>
    /// A settings file above many projects a manager's scripts move it to is read once for a line, by its path, and yarn's
    /// way up from each walked once, in steps linear in the projects and the file's lines - counted at the path the row
    /// wrote, so one the machine holds above is not, each project and line named at one width, so each costs the same. Each
    /// project gives the next one's script's name too, for a manager moved where it starts reads its words there as well
    /// (yarn's --cwd, npm's --prefix), and yarn runs a name the project gives no script as a program, heavy by its name. Red where what a file says is kept by the directory the manager starts
    /// in alone (ProjectScripts.Says), or yarn's way up is walked again from each (ProjectScripts.WayUp).
    /// </summary>
    [Theory]
    [InlineData(".npmrc", "npm --prefix ../p{0} run s{0}", "workspace{0}=x", "workspaces=false")]
    [InlineData(".yarnrc", "yarn --cwd ../p{0} run s{0}", "--run.folder{0} x", "--flat true")]
    public void ASettingsFileAboveManyProjects_IsReadOnceForALine_InStepsLinearInThem(string file, string run, string line, string last)
    {
        var manager = run.Split(' ')[0];

        LinearWork.Holds(
            count =>
            {
                _temp.WriteFile("package.json", """{ "workspaces": ["p*"] }""");

                for (var at = 0; at < count; at++)
                {
                    var next = at + 1 < count ? run.Replace("{0}", $"{at + 1:D4}", StringComparison.Ordinal) : "eslint .";

                    _temp.WriteFile(Path.Combine($"p{at:D4}", "package.json"), $$"""{ "scripts": { "s{{at:D4}}": "{{next}}", "s{{at + 1:D4}}": "eslint ." } }""");
                }

                var path = _temp.WriteFile(file, string.Join('\n', Enumerable.Range(0, count).Select(at => line.Replace("{0}", $"{at:D4}", StringComparison.Ordinal)).Append(last)));

                return () =>
                {
                    var files = new CountedReads(_harness.FileSystem, path);

                    Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read([manager, "run", "s0000"], Place(Path.Combine(_temp.Path, "p0000")) with { Files = files }));
                    Assert.Equal(1, files.Reads);
                };
            },
            64,
            "the projects below a manager's settings file and the file's lines");
    }

    /// <summary>
    /// yarn's way up to its .yarnrc is walked once from each directory for a check, so a way up from below one walked
    /// before ends where it meets it: steps linear in the directories it starts in, however deep each lies. Red where the
    /// way up from each start is walked again to the root (ProjectScripts.WayUp).
    /// </summary>
    [Fact]
    public void YarnsWayUp_IsWalkedOnceFromEachDirectory_InStepsLinearInThem()
    {
        _temp.WriteFile(".yarnrc", "--flat true\n");

        var yarn = ProgramTable.RowOf("yarn")!;

        LinearWork.Holds(
            count =>
            {
                var starts = Enumerable.Range(1, count).Select(depth => Path.Combine([_temp.Path, .. Enumerable.Repeat("p", depth)])).ToList();

                return () =>
                {
                    var scripts = new ProjectScripts();

                    foreach (var start in starts)
                    {
                        // What it finds the machine may say past the row's own .yarnrc, which names no directory.
                        Assert.NotNull(ManagerSettings.Moving(yarn, new RunnerTree(_harness.FileSystem, start, scripts) { Project = _ => new ReadPlace(start, null) { From = start } }));
                    }
                };
            },
            8,
            "the directories yarn starts in, one below the other");
    }

    /// <summary>
    /// npm's root is found from each project in steps linear in the projects it starts in: projects side by side, each a
    /// workspace of the root above them, which npm takes for its root, its .npmrc read in each one's place, its packages
    /// mapped once for them all; or projects one below the other, none holding the one below it, each its own root, the
    /// projects above each mapped once for them all; or projects each beside a directory one below the other, none a
    /// project, the walks above them meeting. One setting for each. Red where the root's packages, or each project above,
    /// are mapped again for each start, where a walk above goes on past one walked before, or past the first project whose
    /// packages hold the one npm reads, or the project's own file is read beside the root's (NpmWorkspaces.RootOf,
    /// NpmRoots, ManagerSettings.OfNpm) - or, projects side by side below as many, one below the other, whose packages
    /// cannot be told, each of which may be the root, where each of those, or its file, is gone over again for each start
    /// (NpmRoots.Past, ManagerSettings.WayUp).
    /// </summary>
    /// <param name="shape">How the projects stand: side by side in the root's workspaces, one below the other, each beside a directory one below the other, or side by side below projects that cannot be told.</param>
    [Theory]
    [InlineData("side")]
    [InlineData("below")]
    [InlineData("beside")]
    [InlineData("untold")]
    public void NpmsRoot_IsFoundFromEachDirectory_InStepsLinearInThem(string shape)
    {
        var holds = shape == "side";

        var npm = ProgramTable.RowOf("npm")!;

        LinearWork.Holds(
            count =>
            {
                if (holds)
                {
                    _temp.WriteFile("package.json", """{ "workspaces": ["*"] }""");
                    _temp.WriteFile(".npmrc", "workspaces=true\n");
                }

                var places = Enumerable.Range(1, count)
                    .Select(at => shape switch
                    {
                        "side" => $"p{at:D6}",
                        "below" => Path.Combine([.. Enumerable.Repeat("p", at)]),
                        "untold" => Path.Combine([$"u{count}", .. Enumerable.Repeat("u", count - 1), $"p{at:D6}"]),
                        _ => Path.Combine([.. Enumerable.Repeat("d", at), "p"]),
                    })
                    .ToList();

                foreach (var place in places)
                {
                    _temp.WriteFile(Path.Combine(place, "package.json"), holds ? "{}" : """{ "workspaces": ["x"] }""");

                    if (!holds)
                    {
                        _temp.WriteFile(Path.Combine(place, ".npmrc"), "workspaces=true\n");
                    }
                }

                for (var depth = 1; shape == "untold" && depth <= count; depth++)
                {
                    var above = Path.Combine([$"u{count}", .. Enumerable.Repeat("u", depth - 1)]);

                    _temp.WriteFile(Path.Combine(above, "package.json"), """{ "workspaces": ["x/**"] }""");
                    _temp.WriteFile(Path.Combine(above, ".npmrc"), "workspaces=true\n");
                }

                var starts = places.Select(place => Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine(place)))).ToList();

                return () =>
                {
                    var scripts = new ProjectScripts();

                    foreach (var start in starts)
                    {
                        var root = holds ? Path.GetDirectoryName(start)! : start;

                        Assert.Equal(
                            new MovingSetting("--workspaces", $"{npm.Moves!.Untold!.Said}, given 'workspaces=true' in '{Path.Combine(root, ".npmrc")}'", Path.Combine(root, ".npmrc")) { Values = ["true"] },
                            Assert.Single(ManagerSettings.Moving(npm, NpmIn(_harness.FileSystem, start, scripts))));
                    }
                };
            },
            8,
            $"the projects npm starts in, {shape}");
    }

    /// <summary>
    /// npm reads the .npmrc of its root alone - the first project above whose workspaces hold the one it reads - never one
    /// above the root, whatever the root's gives: the key of the file above that npm fills from a variable is not read. Red
    /// where the files above the root are read beside its own (ManagerSettings.OfNpm, NpmWorkspaces.RootOf).
    /// </summary>
    [Fact]
    public void NpmsRoot_IsTheOneWhoseNpmrcItReads_NoneAboveIt()
    {
        var npm = ProgramTable.RowOf("npm")!;
        var said = npm.Moves!.Untold!.Said;

        _temp.WriteFile("package.json", """{ "workspaces": ["w"] }""");
        _temp.WriteFile(".npmrc", "${KEY}=x\n");
        _temp.WriteFile(Path.Combine("w", "package.json"), """{ "workspaces": ["p"] }""");
        _temp.WriteFile(Path.Combine("w", ".npmrc"), "workspace=web\nworkspaces=true\nglobal=true\nlocation=global\n");
        _temp.WriteFile(Path.Combine("w", "p", "package.json"), "{}");

        var project = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine("w", "p")));
        var near = Path.Combine(Path.GetDirectoryName(project)!, ".npmrc");

        Assert.Equal<MovingSetting>(
            [
                new("--workspace", $"{said}, given 'workspace=web' in '{near}'", near) { Values = ["web"] },
                new("--workspaces", $"{said}, given 'workspaces=true' in '{near}'", near) { Values = ["true"] },
                new("--global", $"{said}, given 'global=true' in '{near}'", near),
                new("--location", $"{said}, given 'location=global' in '{near}'", near),
            ],
            ManagerSettings.Moving(npm, NpmIn(_harness.FileSystem, project, new ProjectScripts())));
    }

    /// <summary>
    /// A script run again in an environment that gives npm an option by a variable in a letter case of its own is read for
    /// that run, the variable asked before any word named it: light alone where it is run without it. Red where what a word
    /// gives a casing of a variable a program reads in any of them is not kept as it is given (HandedVariables.Given).
    /// </summary>
    [Fact]
    public void AScriptRunAgainWithAVariableThatMovesNpm_IsReadForThatRun()
    {
        Scripts([("prego", "yarn a"), ("go", "Npm_Config_Workspace=web yarn a"), ("a", "npm run lint"), ("lint", "eslint .")]);

        Assert.Equal("npm", HeavyCommands.Read(["yarn", "go"], Unchecked(_temp.Path)).Heavy);
        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["yarn", "prego"], Unchecked(_temp.Path)));
    }

    /// <summary>
    /// A variable npm reads in any letter case is one to it, whatever casings of it the line's environment and the words
    /// before npm hold on a system that tells them apart: one that says it runs npm's command elsewhere says so beside
    /// another that does not, the first of those that do by its name; unset, the next does; and none where each is unset, or
    /// all cleared - where one holds what runs it elsewhere and another what does not, which npm takes untold, saying so.
    /// Red where what one casing holds stands for them all, or one a word changes leaves the others out
    /// (HeldNames.Casings, HandedVariables.Given, CommandPlace.ApartInAnyCase).
    /// </summary>
    [Theory]
    [InlineData("env FOO=1", "NPM_CONFIG_WORKSPACES=true", true)]
    [InlineData("env NPM_CONFIG_WORKSPACES=false", "npm_config_workspaces=true", true)]
    [InlineData("env -u NPM_CONFIG_WORKSPACES", "npm_config_workspaces=true", true)]
    [InlineData("env NPM_CONFIG_WORKSPACES=false NPM_Config_Workspaces=true", "NPM_Config_Workspaces=true", true)]
    [InlineData("env -u NPM_CONFIG_WORKSPACES -u npm_config_workspaces", null, false)]
    [InlineData("env -i", null, false)]
    [InlineData("env -i Npm_Config_Workspaces=true", "Npm_Config_Workspaces=true", false)]
    [InlineData("env -i Npm_Config_Workspaces=true NPM_CONFIG_WORKSPACES=true", "NPM_CONFIG_WORKSPACES=true", false)]
    public void AVariableNpmReadsInAnyLetterCase_IsReadByEachCasingHeld(string before, string? given, bool apart)
    {
        Scripts([("build", "eslint .")]);

        Dictionary<string, string?> variables = new(StringComparer.Ordinal) { ["Npm_Config_Workspaces"] = "false", ["npm_config_workspaces"] = "true", ["NPM_CONFIG_WORKSPACES"] = "true" };
        var why = apart
            ? "its npm_config_workspaces is held in more than one letter case, which npm takes is untold"
            : $"'{Path.Combine(_temp.Path, "package.json")}' names no packages for it to run in";

        Assert.Equal(
            given is null ? new CommandsRun(null, null)
                : new CommandsRun("npm", null, $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given '{given}', and {why}"),
            HeavyCommands.Read(
                [.. before.Split(' '), "npm", "run", "build"],
                Place(_temp.Path) with { Platform = PlatformNames.Linux, Variable = name => variables.GetValueOrDefault(name), Variables = () => variables }));
    }

    /// <summary>
    /// The scripts a command runs are read in steps linear in them however many casings of a variable npm reads in any letter
    /// case their texts write: each a word of its own before one script they all run, met again at each, and each before the
    /// next of a line of them - the variable one thing asked, what its casings hold together kept as each word is applied.
    /// Red where each casing is asked apart, each then telling every reading made again, or looked at again at each
    /// (EnvironmentAsks.InAnyCase, HandedVariables.Given).
    /// </summary>
    [Fact]
    public void ScriptsThatWriteAVariableNpmReadsInManyCasings_AreReadInStepsLinearInThem()
    {
        Reads(
            "many casings before one script",
            "t000000",
            count => Enumerable.Range(0, count)
                .SelectMany(at => new[] { ($"t{at:D6}", $"npm run t{at + 1:D6}"), ($"pret{at:D6}", $"npm run a{at:D6}"), ($"a{at:D6}", $"{Casing(at)}=false npm run leaf") })
                .Concat([($"t{count:D6}", "eslint ."), ("leaf", "eslint .")]));
        Reads(
            "a casing at each of a line",
            "x000000",
            count => Enumerable.Range(0, count).Select(at => ($"x{at:D6}", $"{Casing(at)}=false npm run x{at + 1:D6}")).Append(($"x{count:D6}", "eslint .")));

        void Reads(string what, string script, Func<int, IEnumerable<(string, string)>> scripts)
            => LinearWork.Holds(
                count =>
                {
                    Scripts(scripts(count));

                    return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", script], Unchecked(_temp.Path) with { Platform = PlatformNames.Linux }));
                },
                20,
                what);

        // The casing whose letters in capitals are the bits of its number: each number another.
        static string Casing(int number)
        {
            var bit = 0;

            return string.Concat("npm_config_workspaces".Select(letter => letter != '_' && (number >> bit++ & 1) == 1 ? char.ToUpperInvariant(letter) : letter));
        }
    }

    /// <summary>
    /// Two runs of one script whose environments hold the same first casing of a variable npm reads in any letter case that
    /// runs its command elsewhere, and differ in another casing that does too, are read apart, in whichever order they run:
    /// the script unsets the first, so npm runs its command in every workspace in the run that holds the other, and the
    /// whole command is heavy by npm's name, saying the casing left. npm's run there names no script of the project's, so
    /// nothing the script read again runs is met again, which would run round, heavy by npm's name alone (Reading.Met). Red
    /// where what tells two runs apart says the first casing that moves npm alone, not the whole set of them
    /// (CommandPlace.Heard, HeldNames.Casings).
    /// </summary>
    [Theory]
    [InlineData("NPM_CONFIG_WORKSPACES=true", "NPM_CONFIG_WORKSPACES=true npm_config_workspaces=true")]
    [InlineData("NPM_CONFIG_WORKSPACES=true npm_config_workspaces=true", "NPM_CONFIG_WORKSPACES=true")]
    public void AScriptRunAgainWithAnotherCasingThatMovesNpm_IsReadForThatRun(string before, string again)
    {
        Scripts([("pretest", $"{before} yarn run one"), ("test", $"{again} yarn run one"), ("one", "env -u NPM_CONFIG_WORKSPACES npm run lint")]);

        Assert.Equal(
            new CommandsRun("npm", null, $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given 'npm_config_workspaces=true', and '{Path.Combine(_temp.Path, "package.json")}' names no packages for it to run in"),
            HeavyCommands.Read(["npm", "test"], Place(_temp.Path) with { Platform = PlatformNames.Linux }));
    }

    /// <summary>
    /// A run of a script whose words leave the casings of a variable npm reads in any letter case holding what the run before
    /// it left them holding - written in another order, one given twice, one given and then unset - is the run read already:
    /// the same set is the same number however its words made it, so the scripts it runs are not read again, which would
    /// read the next as run round and the command heavy. Red where a set of casings is numbered by the words that made it
    /// (CommandPlace.CasingSets).
    /// </summary>
    [Theory]
    [InlineData("NPM_CONFIG_WORKSPACES=false npm_config_workspaces=false", "npm_config_workspaces=false NPM_CONFIG_WORKSPACES=false")]
    [InlineData("NPM_CONFIG_WORKSPACES=false", "NPM_CONFIG_WORKSPACES=true NPM_CONFIG_WORKSPACES=false")]
    [InlineData("FOO=1", "NPM_CONFIG_WORKSPACES=true env -u NPM_CONFIG_WORKSPACES")]
    public void ARunWhoseWordsMakeTheSameCasingsOtherwise_IsTheRunReadAlready(string before, string again)
    {
        Scripts([("prego", $"{before} yarn run one"), ("go", $"{again} yarn run one"), ("one", "npm run lint"), ("lint", "eslint .")]);

        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "go"], Place(_temp.Path) with { Platform = PlatformNames.Linux }));
    }

    /// <summary>
    /// A variable npm reads in any letter case stands over its project's .npmrc in whichever casing it holds text, on a
    /// system that tells the casings apart: set to what leaves npm where it is, in capitals or in any mix, it keeps the
    /// file's workspaces=true from running npm's command elsewhere, given by the environment the line starts in and by a word
    /// before npm alike; set to nothing it does not. Red where the variable is asked in its one spelling of the table
    /// (CommandPlace.Configured, CommandPlace.HoldsTextInAnyCase).
    /// </summary>
    [Theory]
    [InlineData("NPM_CONFIG_WORKSPACES", "false", false)]
    [InlineData("Npm_Config_Workspaces", "false", false)]
    [InlineData("npm_config_workspaces", "false", false)]
    [InlineData("NPM_CONFIG_GLOBAL", "false", true)]
    public void AVariableNpmReadsInAnyLetterCase_StandsOverItsSettingsFileInEachCasing(string name, string value, bool heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "eslint ." } }""");

        var path = _temp.WriteFile(".npmrc", "workspaces=true\n");
        var run = heavy
            ? new CommandsRun("npm", null, $"'npm' is heavy by its name, for it runs its command {ProgramTable.RowOf("npm")!.Moves!.Untold!.Said}, given 'workspaces=true' in '{path}', and '{Path.Combine(_temp.Path, "package.json")}' names no packages for it to run in")
            : new CommandsRun(null, null);
        Dictionary<string, string?> variables = new(StringComparer.Ordinal) { [name] = value };
        var linux = Place(_temp.Path) with { Platform = PlatformNames.Linux };

        Assert.Equal(run, HeavyCommands.Read(["env", $"{name}={value}", "npm", "run", "build"], linux));
        Assert.Equal(run, HeavyCommands.Read(["npm", "run", "build"], linux with { Variable = each => variables.GetValueOrDefault(each), Variables = () => variables }));
    }

    /// <summary>
    /// A script run again past sudo is read for that run: no reading tells the home of the account its command runs as there,
    /// nor the environment sudo hands it, so pnpm's check - set off, and read so in the run before it - reads as installing,
    /// saying why: for the home its global config lies below, where an env after sudo tells the environment again, and for
    /// the environment where none does - there in an environment that says where that config lies, so no reading asks the
    /// home. The run before it alone reads light. pnpm's run there selects no script of the project's, so nothing a script
    /// read again runs is met again, which would run round, heavy by pnpm's name (Reading.Met). Red where the account, or an
    /// environment no reading tells, is no part of what tells two runs apart (CommandPlace.Heard, EnvironmentAsks).
    /// </summary>
    [Theory]
    [InlineData("env -i PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false npm run lint", "sudo env -i PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false npm run lint", false, null)]
    [InlineData("npm run lint", "sudo npm run lint", true, "'sudo'" + Unheard)]
    public void AScriptRunAgainAsAnotherAccount_IsReadForWhatThatAccountIsHanded(string before, string again, bool configured, string? why)
    {
        Dictionary<string, string?> variables = new() { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };

        if (configured)
        {
            variables["XDG_CONFIG_HOME"] = _temp.Combine("config");
        }

        var place = Place(_temp.Path) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables };
        var home = PlatformNames.Same(_harness.Platform.PlatformKey, PlatformNames.Windows) ? "USERPROFILE" : "HOME";

        Scripts([("pretest", before), ("test", again), ("lint", "pnpm run check"), ("postinstall", "dotnet build")]);

        Assert.Equal(
            new CommandsRun(
                "dotnet",
                null,
                why is null
                    ? $"'dotnet' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for no {home} names the home pnpm reads its global config.yaml below, and the one its account's is cannot be told"
                    : CheckSaid("dotnet", null, why)),
            HeavyCommands.Read(["npm", "test"], place));
        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "pretest"], place));
    }

    /// <summary>
    /// What tells two runs of a script apart by the environment each is handed says a value a word gave a variable by its
    /// number, the same for the same text wherever it is written, so a long one is gone through once however many scripts are
    /// handed it. Red where each run is told by the value's text (CommandPlace.Heard, EnvironmentAsks.Known).
    /// </summary>
    [Fact]
    public void AValueAWordGivesAVariable_IsGoneThroughOnce_HoweverManyScriptsAreHandedIt()
    {
        LinearWork.Holds(
            count =>
            {
                var asks = new EnvironmentAsks(_harness.Platform.PlatformKey);
                var first = Handed(new string('a', count));

                asks.Named("LONG");

                return () =>
                {
                    for (var run = 0; run < count; run++)
                    {
                        Assert.Equal(first.Heard(asks), first.Heard(asks));
                    }

                    Assert.Equal(first.Heard(asks), Handed(new string('a', count)).Heard(asks));
                    Assert.NotEqual(first.Heard(asks), Handed(new string('b', count)).Heard(asks));
                };
            },
            20,
            "a value handed from script to script");

        CommandPlace Handed(string value) => Place(_temp.Path).Given(new HandedEnvironment(Cleared: false, Unset: [], [new("LONG", value)]), "npm");
    }

    /// <summary>
    /// On Windows, where one variable may stand in two spellings, what a script's env changes is told by how the environment
    /// it is run in spells it: a script whose env names foo, read where nothing holds it, is read again where the run before
    /// it set FOO - past that env, which of the two a program reads cannot be told, so pnpm's check reads as installing -
    /// and elsewhere, where the two are two variables, it is the one read already. pnpm's run there selects no script of the
    /// project's, so nothing the script read again runs is met again, which would run round (Reading.Met). Red where the
    /// spelling is no part of what tells two runs apart (EnvironmentAsks.Respelt).
    /// </summary>
    [Theory]
    [InlineData(DssHarness.Core.Platform.PlatformNames.Windows, "dotnet")]
    [InlineData(DssHarness.Core.Platform.PlatformNames.Linux, null)]
    public void AScriptRunAgainPastAnEnvThatSpellsAVariableOtherwise_IsReadAgainWhereTheSystemTakesTheTwoForOne(string platform, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "prego": "npm run a",
                "go": "env FOO=1 npm run a",
                "a": "env foo=1 pnpm run lint",
                "postinstall": "dotnet build"
              }
            }
            """);

        Assert.Equal(
            new CommandsRun(heavy, null, heavy is null ? null : CheckSaid(heavy, null, "'env'" + Unheard)),
            HeavyCommands.Read(["npm", "run", "go"], Unchecked(_temp.Path) with { Platform = platform, AccountHome = Nowhere(platform) }));
    }

    /// <summary>
    /// A line of scripts each of which runs the next is read to its end, however long: the commands begun stand in a list,
    /// never in calls inside one another, which a line an agent writes would end the process by. Red where a script's command
    /// is read by a call inside the one that runs it (HeavyCommands.Reading.Of).
    /// </summary>
    [Fact]
    public void ALineOfScripts_IsReadToItsEnd_HoweverLong()
    {
        Scripts(Enumerable.Range(0, 100_000).Select(at => ($"s{at:D6}", $"npm run s{at + 1:D6}")).Append(("s100000", "dotnet build")));

        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["npm", "run", "s000000"], Place(_temp.Path)));
    }

    /// <summary>
    /// The scripts a command runs are read in steps linear in them and in the runs of one another they name: a line of them;
    /// each running the next twice, by its pre script too, with the same words, read once; each handing the next other words
    /// than its pre script does, which by runs would double at each - a script read again for other words is not read on
    /// where it hands others again, heavy by the manager's name, saying why; one that many run, each with words of its own, read for
    /// each; and a line of them each handing the next what it is handed and a word more, by each manager, with a -- before
    /// them and with none, past a wrapper and past words that move the manager, the words never copied from one to the next.
    /// Red where a script handed the same is read again, one read again reads on, or the words handed on are gone through at
    /// each script (SharedWords).
    /// </summary>
    [Fact]
    public void TheScriptsACommandRuns_AreReadInStepsLinearInTheirRuns_HoweverTheyFanOut()
    {
        Reads("a line", null, ["npm", "run", "x000000"], count => Enumerable.Range(0, count).Select(at => ($"x{at:D6}", $"npm run x{at + 1:D6}")).Append(($"x{count:D6}", "eslint .")));
        Reads(
            "each running the next twice",
            null,
            ["npm", "run", "x000000"],
            count => Enumerable.Range(0, count)
                .SelectMany(at => new[] { ($"prex{at:D6}", $"npm run x{at + 1:D6}"), ($"x{at:D6}", $"npm run x{at + 1:D6}") })
                .Append(($"x{count:D6}", "eslint .")));
        Reads(
            "each handing the next other words twice",
            "npm",
            ["npm", "run", "x000000"],
            count => Enumerable.Range(0, count)
                .SelectMany(at => new[] { ($"prex{at:D6}", $"npm run x{at + 1:D6} -- b"), ($"x{at:D6}", $"npm run x{at + 1:D6} -- a") })
                .Append(($"x{count:D6}", "eslint")));
        Reads("many handing one their own words", null, ["pnpm", "run", "/^c/"], count => Enumerable.Range(0, count).Select(at => ($"c{at:D6}", $"pnpm run t -- w{at:D6}")).Append(("t", "eslint")));

        foreach (var (before, after) in new[]
            {
                ("npm run", "-- w"), ("npm run", "-- --w"), ("npm run", "w"), ("env npm run", "w"), ("npm --prefix . run", "w"), ("yarn run", "w"), ("yarn run", "-- --w"),
                ("pnpm run", "w"), ("pnpm", "w"),
            })
        {
            Reads(
                $"each handing the next a word more, '{before}' a script '{after}'",
                null,
                ["npm", "run", "x000000"],
                count => Enumerable.Range(0, count).Select(at => ($"x{at:D6}", $"{before} x{at + 1:D6} {after}")).Append(($"x{count:D6}", "eslint .")));
        }

        void Reads(string what, string? heavy, string[] argv, Func<int, IEnumerable<(string, string)>> scripts)
            => LinearWork.Holds(
                count =>
                {
                    Scripts(scripts(count));

                    var why = heavy is null ? null : RunOtherwiseAgain(heavy, $"x{count:D6}", _temp.Path);

                    return () => Assert.Equal(new CommandsRun(heavy, null, why), HeavyCommands.Read(argv, Unchecked(_temp.Path)));
                },
                20,
                what);
    }

    /// <summary>Writes the project's <c>package.json</c> with <paramref name="scripts"/>, each its name and its text.</summary>
    private void Scripts(IEnumerable<(string Name, string Text)> scripts)
        => _temp.WriteFile("package.json", $$"""{ "scripts": { {{string.Join(", ", scripts.Select(script => $"\"{script.Name}\": \"{script.Text}\""))}} } }""");

    /// <summary>
    /// corepack runs the package manager its first word names, its version after it too, with the words after it, read as
    /// that manager's (corepack's README); its own commands are read by their rows (CorepacksCommands_AreReadAsCorepackRunsThem).
    /// rustup, pyenv, rbenv, nodenv, goenv, jenv, plenv, phpenv, luaenv, scalaenv, sbtenv, crenv, exenv, swiftenv, nvs, n,
    /// nave, vfox, zvm, dvm, hermit, puro, nodebrew, fvm, elan, swiftly and rye run a program its words name, or the
    /// project's code, by commands of their own - nave's test, install and usemain and nodebrew's compile build Node,
    /// nodebrew's migrate-package runs npm's installs, nave's cache ls find with its words, hermit's test runs a
    /// package's tests and vfox's plugin test and plugin run a plugin's code, puro's --git-executable the git it runs, each
    /// read past the values of their own options (hermit's --env, zvm's -color) - each
    /// read where its own options leave it (n's --arch and rye's --env-file take a value): rye's test runs pytest, its build
    /// the project's build backend, its sync, add, remove and lock install or resolve the project through it, its tools
    /// install and toolchain register install a package and run the interpreter a word names, and its --env-file loads
    /// variables this table does not read (rye 0.44.0's rye/src/cli); their other commands - rye's lint, fmt and show,
    /// rustup's component - none. volta, mise, fnm, asdf, proto, pkgx, direnv, devbox, chruby-exec, rvm, ghcup, aqua and
    /// opam run one by commands the table does not read: heavy by their names, never light. Red where corepack's command,
    /// or a launcher's that runs a program or the project's code, reads light (ProgramTable.RunsByCommand).
    /// </summary>
    [Theory]
    [InlineData(new[] { "corepack", "pnpm", "suite" }, "ctest")]
    [InlineData(new[] { "corepack", "pnpm@9", "suite" }, "ctest")]
    [InlineData(new[] { "corepack", "enable" }, null)]
    [InlineData(new[] { "volta", "run", "npm", "run", "suite" }, "volta")]
    [InlineData(new[] { "mise", "exec", "--", "npm", "run", "suite" }, "mise")]
    [InlineData(new[] { "fnm", "exec", "--", "npm", "run", "suite" }, "fnm")]
    [InlineData(new[] { "asdf", "exec", "npm", "run", "suite" }, "asdf")]
    [InlineData(new[] { "rustup", "run", "stable", "npm", "run", "suite" }, "rustup")]
    [InlineData(new[] { "rustup", "component", "add", "clippy" }, null)]
    [InlineData(new[] { "pyenv", "exec", "npm", "run", "suite" }, "pyenv")]
    [InlineData(new[] { "pyenv", "do", "3.12", "npm", "run", "suite" }, "pyenv")]
    [InlineData(new[] { "rbenv", "exec", "npm", "run", "suite" }, "rbenv")]
    [InlineData(new[] { "nodenv", "exec", "npm", "run", "suite" }, "nodenv")]
    [InlineData(new[] { "goenv", "exec", "npm", "run", "suite" }, "goenv")]
    [InlineData(new[] { "jenv", "exec", "npm", "run", "suite" }, "jenv")]
    [InlineData(new[] { "nvs", "exec", "20", "npm", "run", "suite" }, "nvs")]
    [InlineData(new[] { "n", "--arch", "run", "exec", "20", "npm", "run", "suite" }, "n")]
    [InlineData(new[] { "fvm", "exec", "npm", "run", "suite" }, "fvm")]
    [InlineData(new[] { "plenv", "exec", "npm", "run", "suite" }, "plenv")]
    [InlineData(new[] { "phpenv", "exec", "npm", "run", "suite" }, "phpenv")]
    [InlineData(new[] { "luaenv", "exec", "npm", "run", "suite" }, "luaenv")]
    [InlineData(new[] { "scalaenv", "exec", "npm", "run", "suite" }, "scalaenv")]
    [InlineData(new[] { "sbtenv", "exec", "npm", "run", "suite" }, "sbtenv")]
    [InlineData(new[] { "crenv", "exec", "npm", "run", "suite" }, "crenv")]
    [InlineData(new[] { "exenv", "exec", "npm", "run", "suite" }, "exenv")]
    [InlineData(new[] { "swiftenv", "exec", "npm", "run", "suite" }, "swiftenv")]
    [InlineData(new[] { "plenv", "install", "5.40.0" }, null)]
    [InlineData(new[] { "nave", "use", "20", "npm", "run", "suite" }, "nave")]
    [InlineData(new[] { "nave", "auto", ".", "npm", "run", "suite" }, "nave")]
    [InlineData(new[] { "nave", "ls" }, null)]
    [InlineData(new[] { "nave", "named", "web", "20", "npm", "run", "suite" }, "nave")]
    [InlineData(new[] { "nave", "test", "20" }, "nave")]
    [InlineData(new[] { "nave", "install", "22" }, "nave")]
    [InlineData(new[] { "nave", "usemain", "22" }, "nave")]
    [InlineData(new[] { "nave", "cache", "ls", "-exec", "npm", "run", "suite", ";" }, "nave")]
    [InlineData(new[] { "nave", "cache", "tree" }, null)]
    [InlineData(new[] { "vfox", "exec", "nodejs@20", "--", "npm", "run", "suite" }, "vfox")]
    [InlineData(new[] { "vfox", "x", "nodejs@20", "npm", "run", "suite" }, "vfox")]
    [InlineData(new[] { "vfox", "plugin", "test", "." }, "vfox")]
    [InlineData(new[] { "vfox", "plugin", "run", ".", "PreInstall" }, "vfox")]
    [InlineData(new[] { "vfox", "plugin", "add", "nodejs" }, null)]
    [InlineData(new[] { "vfox", "ls" }, null)]
    [InlineData(new[] { "zvm", "--color", "off", "run", "0.13.0", "build", "test" }, "zvm")]
    [InlineData(new[] { "zvm", "exec", "master", "build" }, "zvm")]
    [InlineData(new[] { "zvm", "--color", "run", "ls" }, null)]
    [InlineData(new[] { "zvm", "-color", "off", "run", "0.13.0", "build", "test" }, "zvm")]
    [InlineData(new[] { "dvm", "exec", "--version", "1.40.0", "test" }, "dvm")]
    [InlineData(new[] { "dvm", "ls" }, null)]
    [InlineData(new[] { "hermit", "--level", "warn", "exec", "bin/node", "suite.js" }, "hermit")]
    [InlineData(new[] { "hermit", "test", "node" }, "hermit")]
    [InlineData(new[] { "hermit", "--level", "exec", "status" }, null)]
    [InlineData(new[] { "hermit", "--env", "CI=1", "exec", "bin/node", "suite.js" }, "hermit")]
    [InlineData(new[] { "hermit", "--env", "exec", "status" }, null)]
    [InlineData(new[] { "puro", "build-env", "npm", "run", "suite" }, "puro")]
    [InlineData(new[] { "puro", "buildenv", "ninja" }, "puro")]
    [InlineData(new[] { "puro", "engine", "build-shell", "dev", "ninja" }, "puro")]
    [InlineData(new[] { "puro", "engine", "build-env", "dev", "sh", "-c", "make suite" }, "puro")]
    [InlineData(new[] { "puro", "engine", "prepare", "dev" }, null)]
    [InlineData(new[] { "puro", "--git-executable", "tools/git.sh", "create", "dev", "stable" }, "puro")]
    [InlineData(new[] { "puro", "-e", "stable", "flutter", "test" }, "puro")]
    [InlineData(new[] { "puro", "pub", "get" }, "puro")]
    [InlineData(new[] { "puro", "eval", "print(1)" }, "puro")]
    [InlineData(new[] { "puro", "build-shell", "ninja" }, "puro")]
    [InlineData(new[] { "puro", "--env", "run", "ls" }, null)]
    [InlineData(new[] { "nodebrew", "exec", "v20.0.0", "--", "npm", "run", "suite" }, "nodebrew")]
    [InlineData(new[] { "nodebrew", "compile", "v20.0.0" }, "nodebrew")]
    [InlineData(new[] { "nodebrew", "migrate-package", "v20" }, "nodebrew")]
    [InlineData(new[] { "nodebrew", "migrate_package", "v20" }, "nodebrew")]
    [InlineData(new[] { "nodebrew", "ls" }, null)]
    [InlineData(new[] { "elan", "run", "stable", "npm", "run", "suite" }, "elan")]
    [InlineData(new[] { "swiftly", "run", "npm", "run", "suite" }, "swiftly")]
    [InlineData(new[] { "rye", "run", "npm", "run", "suite" }, "rye")]
    [InlineData(new[] { "rye", "test" }, "rye")]
    [InlineData(new[] { "rye", "build" }, "rye")]
    [InlineData(new[] { "rye", "sync" }, "rye")]
    [InlineData(new[] { "rye", "add", "flask" }, "rye")]
    [InlineData(new[] { "rye", "lock" }, "rye")]
    [InlineData(new[] { "rye", "init" }, "rye")]
    [InlineData(new[] { "rye", "tools", "install", "." }, "rye")]
    [InlineData(new[] { "rye", "toolchain", "register", "bin/python" }, "rye")]
    [InlineData(new[] { "rye", "--env-file", ".env", "lint" }, "rye")]
    [InlineData(new[] { "rye", "lint" }, null)]
    [InlineData(new[] { "rye", "fmt", "--check" }, null)]
    [InlineData(new[] { "rye", "tools", "list" }, null)]
    [InlineData(new[] { "rye", "toolchain", "list" }, null)]
    [InlineData(new[] { "proto", "run", "npm", "--", "run", "suite" }, "proto")]
    [InlineData(new[] { "pkgx", "npm", "run", "suite" }, "pkgx")]
    [InlineData(new[] { "direnv", "exec", ".", "npm", "run", "suite" }, "direnv")]
    [InlineData(new[] { "devbox", "run", "npm", "run", "suite" }, "devbox")]
    [InlineData(new[] { "chruby-exec", "3.3", "--", "npm", "run", "suite" }, "chruby-exec")]
    [InlineData(new[] { "rvm", "3.3", "do", "npm", "run", "suite" }, "rvm")]
    [InlineData(new[] { "ghcup", "run", "--", "npm", "run", "suite" }, "ghcup")]
    [InlineData(new[] { "aqua", "exec", "--", "npm", "run", "suite" }, "aqua")]
    [InlineData(new[] { "opam", "exec", "--", "npm", "run", "suite" }, "opam")]
    public void ALauncher_IsReadAsTheManagerItRuns_OrHeavyByItsName(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "suite": "ctest --test-dir build" } }""");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// corepack 0.37.0's commands, each as it runs it (its README, sources/main.ts and commands/): its use the manager its one
    /// operand names - its version after it too, before or after a -- - with that manager's install (Use.ts, Base.ts
    /// setAndInstallLocalPackageManager, config.json's commands.use), read so, and nothing where its parser (clipanion
    /// 3.2.1's) prints a usage for its words - an option before a --, its help among them, or an operand more - or finds no
    /// operand; an operand no program is named by unread; its up the install of the manager the project names, which none of
    /// its words names: heavy by corepack's name; a -- before its command passed over by its parser, its options ended, the
    /// word after it read as its command (WrappedStart.Separated); and cache, disable, enable, install, pack, hydrate and
    /// prepare, and its help and version, none. Red where its use or up reads as a program of their names, where its use
    /// given a word more still runs the install, where a -- first hides its command, or one of its own commands reads as one
    /// that runs a command.
    /// </summary>
    [Theory]
    [InlineData(new[] { "corepack", "use", "pnpm" }, "dotnet")]
    [InlineData(new[] { "corepack", "use", "pnpm@9.15.0" }, "dotnet")]
    [InlineData(new[] { "corepack", "use", "npm@10" }, "dotnet")]
    [InlineData(new[] { "corepack", "use", "yarn" }, "dotnet")]
    [InlineData(new[] { "corepack", "use", "--", "pnpm" }, "dotnet")]
    [InlineData(new[] { "corepack", "use", "pnpm", "--" }, "dotnet")]
    [InlineData(new[] { "corepack", "use", "pnpm", "suite" }, null)]
    [InlineData(new[] { "corepack", "use", "pnpm", "--ignore-workspace" }, null)]
    [InlineData(new[] { "corepack", "use" }, null)]
    [InlineData(new[] { "corepack", "use", "--help" }, null)]
    [InlineData(new[] { "corepack", "use", "--", "--help" }, "corepack")]
    [InlineData(new[] { "corepack", "--", "use", "pnpm" }, "dotnet")]
    [InlineData(new[] { "corepack", "--", "use", "--help" }, "corepack")]
    [InlineData(new[] { "corepack", "--", "up" }, "corepack")]
    [InlineData(new[] { "corepack", "--", "enable" }, null)]
    [InlineData(new[] { "corepack", "--", "pnpm", "install" }, "corepack")]
    [InlineData(new[] { "corepack", "up" }, "corepack")]
    [InlineData(new[] { "corepack", "cache", "clean" }, null)]
    [InlineData(new[] { "corepack", "disable" }, null)]
    [InlineData(new[] { "corepack", "enable", "pnpm" }, null)]
    [InlineData(new[] { "corepack", "install" }, null)]
    [InlineData(new[] { "corepack", "install", "-g", "pnpm@9" }, null)]
    [InlineData(new[] { "corepack", "pack", "-o", "pm.tgz", "pnpm" }, null)]
    [InlineData(new[] { "corepack", "hydrate", "pm.tgz" }, null)]
    [InlineData(new[] { "corepack", "prepare", "pnpm@9" }, null)]
    [InlineData(new[] { "corepack", "--version" }, null)]
    [InlineData(new[] { "corepack", "-h" }, null)]
    public void CorepacksCommands_AreReadAsCorepackRunsThem(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "postinstall": "dotnet build", "suite": "eslint ." } }""");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// pnpm reads a word that is none of its commands (pnpm 11.29.0's) as its run of the project's script by that name - t
    /// and tst as test - and, where the project selects none, runs a program by that name: heavy by pnpm's name. Its restart
    /// runs the project's stop, restart and start scripts, its start with no such script node server.js; its run given a
    /// name between slashes each script the expression matches - one name too where pnpm's fallback runs it - none where
    /// flags follow it, none by its name where the script has no text, which pnpm selects by no name (vacant, run as a
    /// program by its fallback), unread where the one reading of an ECMA-262 pattern refuses it (\z, which pnpm reads as the letter
    /// and .NET as the end), a \c before what no control escape takes read as the backslash pnpm's new RegExp reads it as
    /// (\c@ in a class: a backslash, c and @, which select check); run-script is its run. Red where a word none of its commands is reads as an install, or where
    /// any of these reads lighter than pnpm runs it (RunnerStart.ScriptsRun, PnpmCommands, PnpmSelected, EcmaPattern.Read). pnpm's check of the project's dependencies before its run is off here (Unchecked), the
    /// install it may run first read by its own rows (APnpmRunOfAScript_IsReadAfterTheInstallItsCheckMayRun).
    /// </summary>
    [Theory]
    [InlineData(new[] { "pnpm", "frob" }, "pnpm")]
    [InlineData(new[] { "pnpm", "lint" }, null)]
    [InlineData(new[] { "pnpm", "tst" }, "ctest")]
    [InlineData(new[] { "pnpm", "restart" }, "node")]
    [InlineData(new[] { "pnpm", "start" }, "node")]
    [InlineData(new[] { "pnpm", "run", "/^bu/" }, "dotnet")]
    [InlineData(new[] { "pnpm", "/^bu/" }, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "/^li/" }, null)]
    [InlineData(new[] { "pnpm", "run", "/^bu/g" }, null)]
    [InlineData(new[] { "pnpm", "run", "/(?<=b)u/" }, "pnpm")]
    [InlineData(new[] { "pnpm", "run", @"/^test\z/" }, "pnpm")]
    [InlineData(new[] { "pnpm", "run", @"/^[\c@]/" }, "cmake")]
    [InlineData(new[] { "pnpm", "run-script", "build" }, "dotnet")]
    [InlineData(new[] { "pnpm", "vacant" }, "pnpm")]
    public void APnpmWord_IsReadAsPnpmRunsIt(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "test": "ctest --test-dir build",
                "build": "dotnet build -c Release",
                "check": "cmake --build build",
                "lint": "eslint .",
                "stop": "echo stop",
                "vacant": ""
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Unchecked(_temp.Path)));
    }

    /// <summary>
    /// A word pnpm 11 names as a command of its own while the project gives a script that name, which an older pnpm ran as
    /// that script, is read both ways and the heavier wins: pnpm 11's command, read as an install that runs every lifecycle
    /// script the project defines, beside the script's run (RunnerStart.ScriptsRun). Red where either reading is dropped:
    /// the install's where the script is light (sbom), the script's where the install's is (rt).
    /// </summary>
    [Theory]
    [InlineData("sbom", "echo sbom", "dotnet build")]
    [InlineData("rt", "dotnet build", "echo prepared")]
    public void APnpmCommandTheProjectGivesAScriptsName_IsReadBothWays_TheHeavierWins(string command, string script, string prepare)
    {
        _temp.WriteFile("package.json", $$"""
            { "scripts": { "{{command}}": "{{script}}", "prepare": "{{prepare}}" } }
            """);

        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["pnpm", command], Unchecked(_temp.Path)));
    }

    /// <summary>
    /// A command of pnpm's own that its run takes where the project gives a script its name - its clean, purge, rebuild, rb,
    /// setup and deploy (pnpm 11.29.0's main.ts redirectToOverridingScript) - is read as that run: after the install pnpm's
    /// check may run first, in each package of the workspace it finds, heavy by pnpm's name, as pnpm's run of the script
    /// itself is, where the command alone reads light. Not where the project gives it no script or one with no text, past
    /// pnpm's pm, for another command of its own, or where the check is off. Red where one of them reads as its own command
    /// alone, or another reads as overridden (RunnerStart.PnpmOverridable, PnpmOverridden).
    /// </summary>
    [Theory]
    [InlineData("clean", new[] { "pnpm", "run", "clean" }, false, "pnpm")]
    [InlineData("clean", new[] { "pnpm", "clean" }, false, "pnpm")]
    [InlineData("purge", new[] { "pnpm", "purge" }, false, "pnpm")]
    [InlineData("rebuild", new[] { "pnpm", "rebuild" }, false, "pnpm")]
    [InlineData("rb", new[] { "pnpm", "rb" }, false, "pnpm")]
    [InlineData("setup", new[] { "pnpm", "setup" }, false, "pnpm")]
    [InlineData("deploy", new[] { "pnpm", "deploy" }, false, "pnpm")]
    [InlineData("clean", new[] { "pnpm", "pm", "clean" }, false, null)]
    [InlineData("clean", new[] { "pnpm", "purge" }, false, null)]
    [InlineData("sbom2", new[] { "pnpm", "clean" }, false, null)]
    [InlineData("store", new[] { "pnpm", "store" }, false, null)]
    [InlineData("clean", new[] { "pnpm", "clean" }, true, null)]
    [InlineData("empty", new[] { "pnpm", "deploy" }, false, null)]
    public void APnpmCommandTheProjectOverridesWithAScript_IsReadAsItsRun_AfterTheInstallItsCheckMayRun(string script, string[] argv, bool off, string? heavy)
    {
        _temp.WriteFile("package.json", $$"""{ "scripts": { "{{script}}": "eslint .", "{{(script == "empty" ? "deploy" : "other")}}": "" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", "packages: ['*']\n");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, off ? Unchecked(_temp.Path) : Place(_temp.Path)));
    }

    /// <summary>
    /// A command a wrapper's words move to another directory is read there: env's -C, sudo's -D, run web's scripts, not the
    /// project's where it starts; so is a program's own run its words move - npm's --prefix, pnpm's -C, yarn's --cwd - its
    /// words but those that move it read there (DirectoryMoved.There), the heavier of that and where it starts; npm's -w in
    /// the workspace it chooses, web's alone (NpmWorkspaces). One run where none of its words names - pkexec's in its user's
    /// home - is read on, and heavy by the mover's name where that reads light, the files there unread; given --keep-cwd it
    /// runs where it starts. Red where the move is unread, its words read there with it, or an untold one passed as light.
    /// </summary>
    [Theory]
    [InlineData(new[] { "env", "-C", "web", "npm", "test" }, "jest")]
    [InlineData(new[] { "env", "--chdir=web", "npm", "test" }, "jest")]
    [InlineData(new[] { "sudo", "-D", "web", "npm", "test" }, "jest")]
    [InlineData(new[] { "npm", "test" }, null)]
    [InlineData(new[] { "pkexec", "npm", "test" }, "pkexec")]
    [InlineData(new[] { "pkexec", "--keep-cwd", "yarn", "test" }, null)]
    [InlineData(new[] { "npm", "--prefix", "web", "test" }, "jest")]
    [InlineData(new[] { "pnpm", "-C", "web", "test" }, "jest")]
    [InlineData(new[] { "yarn", "--cwd", "web", "test" }, "jest")]
    [InlineData(new[] { "npm", "-w", "web", "test" }, "jest")]
    public void ACommandAWrapperMoves_IsReadInTheDirectoryItMovesTo(string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "workspaces": ["web"], "scripts": { "test": "vite" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "test": "jest --ci" } }""");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// A command its own words move is read both where they move it and where it starts - its words but those that move it,
    /// as it would run in each - the heavier answer its: npm's --prefix web test, the project's test jest and web's vite, is
    /// jest's run. Red where the answer where they move it is taken alone, or the start is read with the mover's words,
    /// which no script reading reads past (HeavyCommands' reading of a move).
    /// </summary>
    [Fact]
    public void ACommandItsWordsMove_IsTheHeavierOfWhereTheyMoveItAndWhereItStarts()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "test": "jest --ci" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "test": "vite" } }""");

        Assert.Equal(new CommandsRun("jest", null), HeavyCommands.Read(["npm", "--prefix", "web", "test"], Place(_temp.Path)));
    }

    /// <summary>
    /// A script led by assignments - NAME=value words, the variables a shell gives the command after them - runs its program
    /// after them: NODE_ENV=test CI=1 jest is jest's run. One of them that chooses what runs and hands code (GIT_CONFIG_COUNT,
    /// settings git reads as its -c) may run anything, heavy by the manager's name; a script of assignments alone runs
    /// nothing, and a word that only looks like one - a digit first - is the program. Red where the first word is taken for
    /// the program, or the assignments are not judged (HeavyCommands' reading of a script, PlainWords.Assignments).
    /// </summary>
    [Theory]
    [InlineData("ci", "jest")]
    [InlineData("handing", "npm")]
    [InlineData("only", null)]
    [InlineData("digit", null)]
    public void AProjectScriptLedByAssignments_RunsItsProgramAfterThem_EachAssignmentJudged(string script, string? heavy)
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "ci": "NODE_ENV=test CI=1 jest --ci",
                "handing": "GIT_CONFIG_COUNT=1 git status",
                "only": "CI=1",
                "digit": "1CI=1 jest"
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(["npm", "run", script], Place(_temp.Path)));
    }

    /// <summary>
    /// A package manager started below its project runs the scripts of the project it walks up to, where that project is,
    /// each as its own source walks: npm to the nearest directory holding a package.json or a node_modules, yarn to the
    /// nearest package.json, pnpm to the nearest holding any of its marks - a package.yaml it reads the scripts of, which no
    /// reading here does, among them - a run of node_modules it is started in read as the project above it; and each, where
    /// its words move it, from there. Started in a directory by a link, pnpm walks up from where the link leads; npm does on Linux
    /// and macOS, and on Windows from the link itself, as its process finds itself there (LinkPaths.StartedIn). bun, whose scripts are
    /// not read, is heavy by its name wherever it starts. Red where a manager's scripts are read in the directory it starts
    /// in alone, a walk stops where that manager's does not or goes past where it does, a script is read as started where its
    /// manager was, or the links on the way are not followed (RunnerStart.ProjectOf, ProjectWalk, CommandPlace.Nearest).
    /// </summary>
    [Theory]
    [InlineData("web/src", new[] { "npm", "run", "build" }, "dotnet")]
    [InlineData("web/src", new[] { "pnpm", "run", "build" }, "dotnet")]
    [InlineData("web/src", new[] { "pnpm", "build" }, "dotnet")]
    [InlineData("web/src", new[] { "yarn", "build" }, "dotnet")]
    [InlineData("web/src", new[] { "yarn" }, "jest")]
    [InlineData("web/src", new[] { "npm", "ci" }, "jest")]
    [InlineData("web/src", new[] { "npm", "run", "tools" }, "dotnet")]
    [InlineData("", new[] { "npm", "run", "build" }, null)]
    [InlineData("", new[] { "env", "-C", "web/src", "npm", "run", "build" }, "dotnet")]
    [InlineData("", new[] { "yarn", "--cwd", "web/src", "build" }, "dotnet")]
    [InlineData("alias", new[] { "npm", "run", "build" }, "*dotnet")]
    [InlineData("alias", new[] { "pnpm", "run", "build" }, "dotnet")]
    [InlineData("installed/deep", new[] { "npm", "run", "build" }, null)]
    [InlineData("installed/deep", new[] { "pnpm", "run", "build" }, null)]
    [InlineData("installed/deep", new[] { "yarn", "build" }, "pytest")]
    [InlineData("web/node_modules/one/node_modules", new[] { "pnpm", "run", "build" }, "mvn")]
    [InlineData("yaml/src", new[] { "npm", "run", "build" }, null)]
    [InlineData("yaml/src", new[] { "pnpm", "run", "build" }, "pnpm")]
    [InlineData("web/src", new[] { "bun", "run", "lint" }, "bun")]
    public void AManagerStartedBelowItsProject_RunsTheScriptsOfTheOneItWalksUpTo(string start, string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "eslint .", "tools": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "build": "dotnet build", "postinstall": "jest", "tools": "npm --prefix tools run x" } }""");
        _temp.WriteFile(Path.Combine("web", "tools", "package.json"), """{ "scripts": { "x": "dotnet build" } }""");
        _temp.WriteFile(Path.Combine("web", "src", "main.js"));
        _temp.WriteFile(Path.Combine("web", "node_modules", "one", "package.json"), """{ "scripts": { "build": "mvn verify" } }""");
        _temp.WriteFile(Path.Combine("web", "node_modules", "one", "node_modules", "kept.txt"));
        _temp.WriteFile(Path.Combine("installed", "package.json"), """{ "scripts": { "build": "pytest" } }""");
        _temp.WriteFile(Path.Combine("installed", "deep", "node_modules", "kept.txt"));
        _temp.WriteFile(Path.Combine("yaml", "package.yaml"), "scripts:\n  build: dotnet build\n");
        _temp.WriteFile(Path.Combine("yaml", "src", "main.js"));

        // One that begins with a '*' is heavy so but on Windows.
        heavy = heavy?[0] != '*' ? heavy : OperatingSystem.IsWindows() ? null : heavy[1..];

        var place = Unchecked(start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/'))) with
        {
            Files = new LeadsElsewhere(_harness.FileSystem, _temp.Combine("alias"), _temp.Combine("web", "src")),
        };
        var why = heavy == "pnpm" ? $"'pnpm' is heavy by its name, for '{_temp.Combine("yaml", "package.yaml")}' holds its project's scripts, which are read from a package.json alone" : null;

        Assert.Equal(new CommandsRun(heavy, null, why), HeavyCommands.Read(argv, place));
    }

    /// <summary>
    /// A project in the root of the file system is the one npm and yarn read from below it, which look there too, and none
    /// of pnpm's, which does not; jest looks for its configuration there too (ProjectWalk.AtRoot). Red where npm's, yarn's or
    /// jest's walk ends below the root, or pnpm's does not.
    /// </summary>
    [Theory]
    [InlineData("npm", "dotnet")]
    [InlineData("yarn", "dotnet")]
    [InlineData("pnpm", null)]
    public void AProjectInTheRootOfTheFileSystem_IsFoundByTheManagersThatLookThere(string manager, string? heavy)
    {
        var root = Path.GetPathRoot(_temp.Path)!;
        var files = new HoldsAlso(_harness.FileSystem, Path.Combine(root, "package.json"), """{ "scripts": { "build": "dotnet build" } }""");

        // A directory of the root's own that is not there, so nothing this machine holds lies on the way.
        var below = Path.Combine(root, Path.GetFileName(_temp.Path));
        var place = Unchecked(below) with { Files = files };

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read([manager, "run", "build"], place));
        Assert.Equal(root, place.Project(ProjectWalk.Jest, below).Path);
    }

    /// <summary>
    /// A way to the project a manager walks up to that the system cannot read is said, its manager heavy by its name, never
    /// read as a project with no scripts - on Windows too, where npm's and yarn's walk keeps the links of where they start, so
    /// the way is first followed where a script's run is read. Red where it is read so, goes unsaid, or raises
    /// (CommandPlace.Project, RunnerStart.ProjectOf, CommandPlace.ProjectLeads).
    /// </summary>
    [Theory]
    [InlineData("npm")]
    [InlineData("pnpm")]
    [InlineData("yarn")]
    public void AWayToAManagersProjectThatCannotBeRead_MakesItHeavyByItsName_SayingWhy(string manager)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint ." } }""");

        Assert.Equal(
            new CommandsRun(manager, null, $"'{manager}' is heavy by its name, for the way to the project it reads from '{_temp.Path}' could not be read: '{_temp.Path}' cannot be read by the test"),
            HeavyCommands.Read([manager, "run", "lint"], Unchecked(_temp.Path) with { Files = new UnreadableWay(_harness.FileSystem, _temp.Path) }));
    }

    /// <summary>
    /// npm's and yarn's install of a project in a workspace - of its root, or of a package below it, which npm installs from
    /// that root - runs the lifecycle scripts of the workspace's packages too, which no reading here reads: heavy by the
    /// manager's name where every script read is light, as pnpm's install there is, saying which file names them. The
    /// workspace's names a list or an object of them; an empty list names none, nor does a project with no such key; and a
    /// command that installs no project - a script's run, a pack, an install of a package named - runs none of them. Red
    /// where the workspace is not looked for above the project, or such an install reads light (RunnerStart.WorkspaceAt,
    /// PackageLifecycle.Installs, HeavyCommands' reading of scripts).
    /// </summary>
    [Theory]
    [InlineData("""["web"]""", "web", new[] { "npm", "ci" }, "npm")]
    [InlineData("""["web"]""", "web/src", new[] { "npm", "install-test" }, "npm")]
    [InlineData("""["web"]""", "web", new[] { "npm", "cit" }, "npm")]
    [InlineData("""["web"]""", "web", new[] { "yarn", "version" }, "yarn")]
    [InlineData("""["web"]""", "", new[] { "npm", "install" }, "npm")]
    [InlineData("""{ "packages": ["web"] }""", "", new[] { "npm", "rebuild" }, "npm")]
    [InlineData("""["web"]""", "web", new[] { "yarn" }, "yarn")]
    [InlineData("""["web"]""", "", new[] { "yarn", "add", "one" }, "yarn")]
    [InlineData("""["web"]""", "web", new[] { "npm", "run", "lint" }, null)]
    [InlineData("""["web"]""", "web", new[] { "npm", "pack" }, null)]
    [InlineData("""["web"]""", "web", new[] { "npm", "install", "one" }, null)]
    [InlineData("[]", "web", new[] { "npm", "ci" }, null)]
    [InlineData("null", "", new[] { "yarn" }, null)]
    public void AnInstallInAnNpmOrYarnWorkspace_IsHeavyByItsManagersName_ForThePackagesScriptsItRuns(string workspaces, string start, string[] argv, string? heavy)
    {
        _temp.WriteFile("package.json", $$"""{ "workspaces": {{workspaces}}, "scripts": { "prepare": "tsc" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "lint": "eslint .", "test": "eslint .", "postinstall": "tsc", "prepack": "tsc" } }""");
        _temp.WriteFile(Path.Combine("web", "src", "main.js"));

        var why = heavy is null ? null : $"'{heavy}' is heavy by its name, for its install runs the scripts of each package of the workspace '{Path.Combine(_temp.Path, "package.json")}' names, which are not read";

        Assert.Equal(new CommandsRun(heavy, null, why), HeavyCommands.Read(argv, Place(start.Length == 0 ? _temp.Path : _temp.Combine(start.Split('/')))));
    }

    /// <summary>
    /// The project the commands of a line read from one directory is walked up to once, however many of them there are: its
    /// package.json is looked for by that walk once and read once. Red where each command walks to it again
    /// (ProjectScripts.Found).
    /// </summary>
    [Fact]
    public void TheWalkToAManagersProject_IsMadeOnceForALine()
    {
        var project = _temp.WriteFile("package.json", """{ "scripts": { "go": "npm run one", "one": "npm run two", "two": "npm run lint", "lint": "eslint ." } }""");
        var files = new AskedFiles(_harness.FileSystem);

        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "go"], Place(_temp.Path) with { Files = files }));
        Assert.Equal(new[] { project, project }, files.Asked.Where(path => path == project));
    }

    /// <summary>
    /// The project a manager reads, and the workspace its install looks for above it, are walked up to looking at each
    /// directory once: the steps grow by the depth alone. Red where a directory is looked at again for each above it
    /// (CommandPlace.Nearest, RunnerStart.WorkspaceAt).
    /// </summary>
    [Fact]
    public void TheWalkToAManagersProject_IsLinearInTheDirectoriesOnIt()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "go": "npm run lint" } }""");

        LinearWork.Holds(
            count =>
            {
                var deep = _temp.Combine([.. Enumerable.Repeat("d", count)]);
                Directory.CreateDirectory(deep);

                return () =>
                {
                    Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "run", "go"], Place(deep)));
                    Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["npm", "ci"], Place(deep)));
                };
            },
            10,
            "the directories from where a manager starts up to its project");
    }

    /// <summary>
    /// The assignments a script begins with are given its program as env gives its command the words before it, so pnpm's
    /// check of its dependencies is read with them: one that sets it to install over a workspace file that sets it off reads
    /// as that install, one that sets it off over a line that installs as none, and env's own words alike; a later one of two
    /// of one name is the one given; and a script one of them runs is handed them on. One that names the workspace's
    /// directory has its settings read there. Red where a script's program is read in the environment its manager was
    /// started in (HeavyCommands' reading of a script, CommandPlace.Given).
    /// </summary>
    [Theory]
    [InlineData(false, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install pnpm run lint", "dotnet")]
    [InlineData(false, "env PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install pnpm run lint", "dotnet")]
    [InlineData(false, "pnpm run lint", null)]
    [InlineData(true, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false pnpm run lint", null)]
    [InlineData(true, "env PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false pnpm run lint", null)]
    [InlineData(true, "pnpm run lint", "dotnet")]
    [InlineData(true, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install pnpm run lint", "dotnet")]
    [InlineData(true, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false npm run checked", null)]
    [InlineData(true, "PNPM_CONFIG_WORKSPACE_DIR=off pnpm run lint", null)]
    public void AProjectScriptLedByAssignments_RunsItsProgramInTheEnvironmentTheyGiveIt(bool installs, string script, string? heavy)
    {
        _temp.WriteFile("package.json", $$"""
            {
              "scripts": {
                "ci": "{{script.Replace("=off ", $"={_temp.Combine("off").Replace('\\', '/')} ", StringComparison.Ordinal)}}",
                "checked": "pnpm run lint",
                "lint": "eslint .",
                "postinstall": "dotnet build"
              }
            }
            """);
        _temp.WriteFile("pnpm-workspace.yaml", $"packages: []\nverifyDepsBeforeRun: {(installs ? "install" : "false")}\n");
        _temp.WriteFile(Path.Combine("off", "pnpm-workspace.yaml"), "packages: []\nverifyDepsBeforeRun: false\n");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(["npm", "run", "ci"], Place(_temp.Path)));
    }

    /// <summary>A project's package.json that writes a script's name twice reads as npm reads it, the last standing: red where it is one that does not read.</summary>
    [Fact]
    public void AProjectFileThatWritesAScriptTwice_ReadsAsItsLast()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "test": "echo", "test": "jest" } }""");

        var read = Core.Testing.Shards.ProjectScripts.Read(_harness.FileSystem, Path.Combine(_temp.Path, "package.json"));

        Assert.Null(read.Unread);
        Assert.Equal([KeyValuePair.Create("test", "jest")], read.Scripts);
    }

    /// <summary>
    /// A project's package.json that is there but does not read - its text does not parse, its read fails - tells nothing of
    /// the scripts a command of its package manager runs: heavy by the manager's name, never read as a project with none,
    /// which a command that runs one of its scripts, a lifecycle's or an install's would be light by; and saying why, in the
    /// one field of the answer that carries it: the file, whole, and what its parse or its read said. Red where it is read
    /// as holding no scripts (ProjectScripts.Read), or why is lost on the way to the answer (ProjectScripts.Read,
    /// RunnerStart.ScriptsRun, HeavyCommands' reading of scripts).
    /// </summary>
    [Theory]
    [InlineData(new[] { "npm", "test" }, "npm")]
    [InlineData(new[] { "npm", "ci" }, "npm")]
    [InlineData(new[] { "yarn" }, "yarn")]
    [InlineData(new[] { "pnpm", "install" }, "pnpm")]
    public void AProjectFileThatDoesNotRead_MakesItsManagerHeavyByItsName(string[] argv, string heavy)
    {
        const string Text = """{ "scripts": { "test": "jest" """;
        var file = Path.Combine(_temp.Path, "package.json");
        var parse = Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode(Text)).Message.TrimEnd('.');
        var unreadable = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, new Unreadable(_harness.FileSystem, "package.json"), _ => null, () => []);

        _temp.WriteFile("package.json", Text);

        Assert.Equal(
            new CommandsRun(heavy, null, $"'{heavy}' is heavy by its name, for '{file}' is there but does not read: {parse}"),
            HeavyCommands.Read(argv, Place(_temp.Path)));
        Assert.Equal(
            new CommandsRun(heavy, null, $"'{heavy}' is heavy by its name, for '{file}' is there but does not read: '{file}' cannot be read by the test"),
            HeavyCommands.Read(argv, unreadable));
    }

    /// <summary>
    /// Why a package manager is heavy by its name goes as far as its heavy answer goes: from a script the command runs, and
    /// through a wrapper that moves it to the project whose file does not read - web's, named, not the one where it starts.
    /// Red where a script's answer drops it (HeavyCommands' reading of scripts).
    /// </summary>
    [Fact]
    public void WhyAManagerIsHeavyByItsName_IsCarriedFromTheScriptThatRunsIt()
    {
        const string Text = """{ "scripts": """;
        var parse = Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode(Text)).Message.TrimEnd('.');
        var expected = new CommandsRun("npm", null, $"'npm' is heavy by its name, for '{Path.Combine(_temp.Path, "web", "package.json")}' is there but does not read: {parse}");

        _temp.WriteFile("package.json", """{ "scripts": { "ci": "env -C web npm test" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), Text);

        Assert.Equal(expected, HeavyCommands.Read(["env", "-C", "web", "npm", "test"], Place(_temp.Path)));
        Assert.Equal(expected, HeavyCommands.Read(["npm", "run", "ci"], Place(_temp.Path)));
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
    [InlineData(new[] { "npm", "rebui" }, "dotnet")]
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
                "preversion": "env CI=1 jest --ci",
                "test": "env CI=1 jest --ci"
              }
            }
            """);

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// npm's install of a project with a binding.gyp beside its package.json and no install or preinstall script of its own
    /// runs node-gyp rebuild as its install, as npm defaults it; one with either runs its own - and the architecture says both
    /// conditions.
    /// </summary>
    [Fact]
    public void NpmsInstall_OfANativeProjectWithNoInstallScript_RunsNodeGypRebuild()
    {
        _temp.WriteFile("binding.gyp", "{}");
        _temp.WriteFile("package.json", """{ "scripts": { "prepare": "tsc" } }""");

        var tree = NpmIn(_harness.FileSystem, _temp.Path);

        Assert.Equal(new (string, string)[] { ("install", "node-gyp rebuild"), ("prepare", "tsc") }, RunnerStart.ScriptsRun(tree, "npm", ["ci"])!.Run.Select(each => (each.Name, each.Text)));

        _temp.WriteFile("package.json", """{ "scripts": { "preinstall": "echo x" } }""");

        Assert.Equal(new (string, string)[] { ("preinstall", "echo x") }, RunnerStart.ScriptsRun(tree, "npm", ["ci"])!.Run.Select(each => (each.Name, each.Text)));
        Assert.Contains(
            "an `install` of a project with a `binding.gyp` and no install or preinstall script of its own `node-gyp rebuild`",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// yarn's installs run the project's lifecycle scripts, yarn 1's and yarn 4's at once (yarn 1.22.22's lib/cli.js, yarn
    /// 4.19.0's bin/yarn.js): given no command, install, and each command either runs an install after - add with a package
    /// named too, as yarn 1 wraps it - and its pack, npm publish and version theirs; another of its commands is not read
    /// here, for yarn runs a project's script or a package's program by its name too: heavy by yarn's name. Which of
    /// pnpm's commands install is not read from its code: every command of its (RunnerStart.PnpmCommands) but a script's
    /// run and those that run a program is read as an install running every lifecycle script the project defines, pnpm's
    /// own pnpm:devPreinstall first, the safe side; and its run of a script after the install its check may run first. An
    /// option among the words: heavy by the manager's name. Red with npm's lifecycles alone read, where each of these was
    /// light.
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
    [InlineData(new[] { "yarn", "why", "lodash" }, "yarn")]
    [InlineData(new[] { "pnpm", "install" }, "dotnet")]
    [InlineData(new[] { "pnpm", "add", "lodash" }, "dotnet")]
    [InlineData(new[] { "pnpm", "list" }, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "dotnet")]
    [InlineData(new[] { "pnpm", "rt" }, "dotnet")]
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

        Assert.Equal(new (string, string)[] { ("pnpm:devPreinstall", "dotnet build") }, RunnerStart.ScriptsRun(new RunnerTree(_harness.FileSystem, _temp.Path), "pnpm", ["install"])!.Run.Select(each => (each.Name, each.Text)));
    }

    /// <summary>
    /// pnpm's run's handler checks the project's dependencies before it runs a script and, by its default, installs them where
    /// they are out of sync (pnpm 11.29.0's run.ts prepareRun, runDepsStatusCheck.ts; its verify-deps-before-run, install by
    /// default): its run given a name or none, its restart, a word its fallback takes, read after its install, run where the
    /// command runs - here a postinstall that builds - unless the setting, read as pnpm reads it, holds a value under which
    /// its check installs nothing: anything but install and prompt (runDepsStatusCheck.ts' switch) - false, true, warn,
    /// error, a quoted false, False, a null, a list. Its variables first, each holding a value pnpm takes, every one of them -
    /// the two set to different values read as installing where either does - one holding another passed over; else the pnpm-workspace.yaml of the workspace the tree tells, by its camelCase key
    /// alone - a kebab-case one pnpm ignores there - its own or a merge's, its own first. A value pnpm fills from a variable,
    /// a tag js-yaml does not read or a merge of what is no mapping anywhere in the file, a key pnpm reads otherwise than
    /// written - filled from a variable, no text, a merge's quoted or tagged - each said, a setting by which pnpm may load a
    /// pnpmfile, whose hooks it applies after every place - pnpmfile, globalPnpmfile, lockfileDir, configDependencies, its
    /// own or a merge's, given a value that is no null, whatever the variable sets - said, a tree with no such key, a workspace file that does not
    /// read, or a project pinning pnpm 10, whose default was false - a pin does not tell which pnpm runs - are read as no
    /// lighter; a workspace file that holds nothing - empty, of comments alone, a null - is none. Red where a run of a script
    /// is read without the install before it, where a value that may install is read
    /// as one that does not, or one that installs nothing as one that may, where a kebab-case key of the workspace file is
    /// read as the setting, or a merge's key is not, or a setting by which pnpm may load a pnpmfile is passed over
    /// (RunnerStart.PnpmChecked, PnpmSetting, PnpmKeyed, PnpmHookKeys, YamlReading.IsNull). Past a wrapper its variables are read in
    /// the environment that wrapper hands pnpm (CommandPlace.Past): env's NAME=value, -u, -i and a lone '-' applied as env applies
    /// them, and any wrapper that may change it some other way - sudo's reset - leaving them unread, so the check reads as
    /// installing, saying so, but where an env after it clears it and names the home pnpm reads its global config below, for sudo's
    /// command runs as another account; a wrapper that hands on what it is given (nohup) keeps the line's.
    /// Red where a wrapper's environment is read as the line's.
    /// </summary>
    [Theory]
    [InlineData(new[] { "pnpm", "run", "lint" }, null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "lint" }, null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "restart" }, null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "/^li/" }, null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "run" }, null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "packages: ['*']", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false", null, null)]
    [InlineData(new[] { "pnpm", "lint" }, "verifyDepsBeforeRun: warn", null, null)]
    [InlineData(new[] { "pnpm", "restart" }, "verifyDepsBeforeRun: error", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verify-deps-before-run: false", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verify-deps-before-run: ${MODE}", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: true", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun:", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: [install]", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: \"install\"", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: ${MODE}", null, "dotnet", "gives its verifyDepsBeforeRun '${MODE}', which pnpm fills from a variable")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: !mode false", null, "dotnet", "holds a tag pnpm's reading fails on, '!mode'")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "other: !mode x\nverifyDepsBeforeRun: false", null, "dotnet", "holds a tag pnpm's reading fails on, '!mode'")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "other: !!binary aGk=\nverifyDepsBeforeRun: false", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "other:\n  <<: 1\nverifyDepsBeforeRun: false", null, "dotnet", "merges what is no mapping, which fails pnpm's reading of it")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "${KEY}: install\nverifyDepsBeforeRun: false", null, "dotnet", "writes a key pnpm fills from a variable, '${KEY}'")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "? [a]\n: 1\nverifyDepsBeforeRun: false", null, "dotnet", "writes a key that is no text, which pnpm's reading turns into a name of its own")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "!!merge \"<<\": { verifyDepsBeforeRun: install }\nverifyDepsBeforeRun: false", null, "dotnet", QuotedMerge)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "base: &base\n  verifyDepsBeforeRun: false\n<<: *base", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "<<: [{ packages: ['*'] }, { verifyDepsBeforeRun: warn }, { verifyDepsBeforeRun: install }]", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "<<: { verifyDepsBeforeRun: install }\nverifyDepsBeforeRun: false", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: install\n<<: { verifyDepsBeforeRun: false }", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "<<: [1]", null, "dotnet", "merges what is no mapping, which fails pnpm's reading of it")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "\"<<\": { verifyDepsBeforeRun: false }", null, "dotnet", QuotedMerge)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: install", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: prompt", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: 'false'", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: False", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: !!str false", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\nverify-deps-before-run: install", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: [false", null, "dotnet", Parse)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\n---\npackages: ['*']", null, "dotnet", "does not parse: the file holds 2 YAML documents; pnpm reads one")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "# nothing", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "--- ~", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "# nothing", null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\npnpmfile: hooks.cjs", null, "dotnet", "gives its pnpmfile a value" + LoadsHooks)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\nglobalPnpmfile: hooks.cjs", null, "dotnet", "gives its globalPnpmfile a value" + LoadsHooks)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\nlockfileDir: ..", null, "dotnet", "gives its lockfileDir a value" + LoadsHooks)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\nconfigDependencies:\n  plugin: 1.0.0", null, "dotnet", "gives its configDependencies a value" + LoadsHooks)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "<<: { pnpmfile: [hooks.cjs] }\nverifyDepsBeforeRun: false", null, "dotnet", "gives its pnpmfile a value" + LoadsHooks)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\npnpmfile:\nglobalPnpmfile: ~\nconfigDependencies: null", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false\nglobal-pnpmfile: hooks.cjs\nconfig-dependencies: { plugin: 1.0.0 }", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "pnpmfile: hooks.cjs", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet", "gives its pnpmfile a value" + LoadsHooks)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false", "pnpm_config_verify_deps_before_run=prompt", "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "packages: ['*']", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, null, "pnpm_config_verify_deps_before_run=warn", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: install", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=error", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: install", "pnpm_config_verify_deps_before_run=true", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: install", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=False", "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "verifyDepsBeforeRun: false", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=", null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false;pnpm_config_verify_deps_before_run=install", "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=prompt;pnpm_config_verify_deps_before_run=warn", "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false;pnpm_config_verify_deps_before_run=warn", null)]
    [InlineData(new[] { "env", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet")]
    [InlineData(new[] { "env", "-u", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet")]
    [InlineData(new[] { "env", "-i", "PATH=/usr/bin", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet")]
    [InlineData(new[] { "env", "-", "PATH=/usr/bin", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet")]
    [InlineData(new[] { "sudo", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet", "'sudo'" + Unheard)]
    [InlineData(new[] { "sudo", "env", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "dotnet", "'sudo'" + Unheard)]
    [InlineData(new[] { "sudo", "env", "-i", "HOME=/nowhere/u", @"USERPROFILE=C:\nowhere\u", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "pnpm", "run", "lint" }, null, null, null)]
    [InlineData(new[] { "env", "-i", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", null)]
    [InlineData(new[] { "nohup", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData(new[] { "time", "-p", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData(new[] { "env", "CI=1", "pnpm", "run", "lint" }, null, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    public void APnpmRunOfAScript_IsReadAfterTheInstallItsCheckMayRun(string[] argv, string? workspace, string? variable, string? heavy, string? why = null)
    {
        _temp.WriteFile("package.json", """
            {
              "packageManager": "pnpm@10.0.0",
              "scripts": {
                "lint": "eslint .",
                "postinstall": "dotnet build",
                "stop": "echo stop",
                "start": "echo start"
              }
            }
            """);

        if (workspace is not null)
        {
            _temp.WriteFile("pnpm-workspace.yaml", workspace + "\n");
        }

        // Each variable the row sets, the two of pnpm's check apart by a semicolon: read on a system that tells the two apart,
        // for where a name is one in any case no process holds both.
        var variables = (variable?.Split(';') ?? []).ToDictionary(each => each[..each.IndexOf('=', StringComparison.Ordinal)], string? (each) => each[(each.IndexOf('=', StringComparison.Ordinal) + 1)..], StringComparer.Ordinal);

        var place = Place(_temp.Path) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables };

        Assert.Equal(
            new CommandsRun(heavy, null, CheckSaid(heavy, workspace, why)),
            HeavyCommands.Read(argv, variables.Count > 1 ? place with { Platform = PlatformNames.Linux, AccountHome = Nowhere(PlatformNames.Linux) } : place));
    }

    /// <summary>
    /// Past env, a variable is named as the command's system names one: on Windows in any letter case, elsewhere letter by
    /// letter. Where env's word names one held in another case on Windows, which of the two its command reads depends on
    /// the env that runs - Cygwin's tells them apart and hands both on - so none is told and pnpm's check reads as
    /// installing, saying so, but for a variable Cygwin holds in capitals, PATH among them, which every env changes alike. Red where
    /// such a word is read as changing the variable held, where PATH so named leaves the rest untold, or where the names
    /// are told apart on Windows, or taken for one elsewhere (HandedVariables.Told, EnvironmentVariables.NamesOnNamed).
    /// </summary>
    [Theory]
    [InlineData("windows", new[] { "-u", "pnpm_config_verify_deps_before_run" }, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", "dotnet", true)]
    [InlineData("windows", new[] { "pnpm_config_verify_deps_before_run=false" }, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", "dotnet", true)]
    [InlineData("windows", new[] { "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", "pnpm_config_verify_deps_before_run=false" }, "CI=1", "dotnet", true)]
    [InlineData("windows", new[] { "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false" }, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", null)]
    [InlineData("windows", new[] { "-i", "pnpm_config_verify_deps_before_run=false" }, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=install", null)]
    [InlineData("windows", new[] { "PATH=/usr/bin" }, "Path=/bin;PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData("windows", new[] { "Pnpm_Config_Verify_Deps_Before_Run=warn" }, "CI=1", "dotnet")]
    [InlineData("linux", new[] { "Pnpm_Config_Verify_Deps_Before_Run=warn" }, "CI=1", "dotnet")]
    [InlineData("linux", new[] { "pnpm_config_verify_deps_before_run=false" }, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    [InlineData("macos", new[] { "-u", "pnpm_config_verify_deps_before_run" }, "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null)]
    public void AVariableEnvNames_IsTheOneItsSystemNames(string platform, string[] words, string variables, string? heavy, bool untold = false)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");

        var line = variables.Split(';').ToDictionary(
            each => each[..each.IndexOf('=', StringComparison.Ordinal)],
            string? (each) => each[(each.IndexOf('=', StringComparison.Ordinal) + 1)..],
            StringComparer.FromComparison(EnvironmentVariables.NamesOnNamed(platform)));
        var place = new CommandPlace(_temp.Path, _temp.Path, platform, _harness.FileSystem, name => line.GetValueOrDefault(name), () => line)
        {
            AccountHome = PlatformNames.Same(platform, PlatformNames.Windows) ? @"C:\nowhere\u" : "/nowhere/u",
        };

        Assert.Equal(new CommandsRun(heavy, null, untold ? CheckSaid(heavy, null, "'env'" + Unheard) : null), HeavyCommands.Read(["env", .. words, "pnpm", "run", "lint"], place));
    }

    /// <summary>
    /// pnpm walks its environment's names as they are spelt and takes its check's variable in one case alone (env.ts
    /// getEnvKeySuffix), so one Windows holds in another letter case is passed over, the check its default's install - but where
    /// it applies a settings file, after which it asks the system for the variable by its lower-case name
    /// (workspaceManifestSettings.ts), which Windows answers in any case: what it holds then stands over what the file sets. A
    /// file of comments alone is none it applies. The same held by the line's environment or handed by env's word. Red where
    /// such a variable is read as one spelt so, or passed over beside a file, or read over a file that holds nothing
    /// (RunnerStart.PnpmChecked, PnpmSettings.Applied, CommandPlace.Spelt).
    /// </summary>
    [Theory]
    [InlineData(null, "warn", "dotnet")]
    [InlineData("# nothing", "warn", "dotnet")]
    [InlineData("packages: ['*']", "warn", null)]
    [InlineData("verifyDepsBeforeRun: install", "false", null)]
    [InlineData("verifyDepsBeforeRun: false", "install", "dotnet")]
    [InlineData("verifyDepsBeforeRun: false", "later", null)]
    public void AVariableOfPnpmsCheckWindowsHoldsInAnotherLetterCase_IsReadOverASettingsFileAlone(string? workspace, string value, string? heavy)
    {
        const string Held = "Pnpm_Config_Verify_Deps_Before_Run";

        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");

        if (workspace is not null)
        {
            _temp.WriteFile("pnpm-workspace.yaml", workspace + "\n");
        }

        var line = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [Held] = value };
        var place = new CommandPlace(_temp.Path, _temp.Path, PlatformNames.Windows, _harness.FileSystem, name => line.GetValueOrDefault(name), () => line) { AccountHome = @"C:\nowhere\u" };

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(["pnpm", "run", "lint"], place));
        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(["env", $"{Held}={value}", "pnpm", "run", "lint"], place with { Variable = _ => null, Variables = () => [] }));
    }

    /// <summary>
    /// A variable a reason names is said as the environment spells it, not as the reading asked for it: on Windows, which
    /// finds pnpm's variable whole in capitals by its name in any letter case, one held in lower case is said in lower case -
    /// the one that moves pnpm and the one by which it may load a pnpmfile alike. Red where the name asked is said
    /// (CommandPlace.SpeltHere, RunnerStart.PnpmChecked).
    /// </summary>
    [Theory]
    [InlineData("pnpm_config_dir", "web", "build", "pnpm", "'pnpm' is heavy by its name, for it runs its command in the directory its pnpm_config_dir names, 'web'")]
    [InlineData("pnpm_config_pnpmfile", "hooks.cjs", "lint", "dotnet", "'dotnet' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for its pnpm_config_pnpmfile is set" + LoadsHooks)]
    public void AVariableAReasonNames_IsSaidAsItsEnvironmentSpellsIt(string variable, string value, string script, string heavy, string why)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "eslint .", "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "build": "dotnet build" } }""");

        var line = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [variable] = value, ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false" };
        var place = new CommandPlace(_temp.Path, _temp.Path, PlatformNames.Windows, _harness.FileSystem, name => line.GetValueOrDefault(name), () => line) { AccountHome = Nowhere(PlatformNames.Windows) };

        Assert.Equal(new CommandsRun(heavy, null, why), HeavyCommands.Read(["pnpm", "run", script], place));
    }

    /// <summary>
    /// How a line's environment spells its variables is read once for the line, however many runs of pnpm its scripts hold:
    /// every variable of it is walked no more often for eight than for one. Red where each run walks them anew
    /// (CommandPlace.Spelt).
    /// </summary>
    [Fact]
    public void ALinesVariables_AreWalkedOnce_HoweverManyRunsOfPnpmItsScriptsHold()
    {
        Assert.Equal((1, 1), (Walks(1), Walks(8)));

        int Walks(int runs)
        {
            var walks = 0;

            _temp.WriteFile(
                "package.json",
                $$"""{ "scripts": { {{string.Join(", ", Enumerable.Range(1, runs).Select(each => $"\"s{each}\": \"{(each < runs ? $"pnpm run s{each + 1}" : "eslint .")}\""))}} } }""");

            var place = Place(_temp.Path) with
            {
                Variable = name => name == "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN" ? "false" : null,
                Variables = () =>
                {
                    walks++;
                    return [new("PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN", "false")];
                },
            };

            Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "s1"], place));

            return walks;
        }
    }

    /// <summary>A row's why of the install pnpm's check is read as running, in the words of what its workspace file holds.</summary>
    private const string Parse = "parse";

    /// <summary>A row's why after a setting by which pnpm may load a pnpmfile, whose hooks it applies after every place.</summary>
    private const string LoadsHooks = ", by which pnpm may load a pnpmfile, " + HooksApplied;

    /// <summary>A row's why after a pnpmfile pnpm loads by default.</summary>
    private const string Default = "is a pnpmfile pnpm loads by default, " + HooksApplied;

    /// <summary>What a row's why says of a pnpmfile's hooks.</summary>
    private const string HooksApplied = "whose hooks it applies after every place that sets its check";

    /// <summary>A row's why where its file writes a merge's key quoted or tagged.</summary>
    private const string QuotedMerge = "writes a merge's key '<<' quoted or tagged, which a reading may take for a merge or for a key of its own";

    /// <summary>Before a row's why: the global config.yaml says it, not the workspace file.</summary>
    private const string Global = "global: ";

    /// <summary>A row's why after the wrapper that hands pnpm an environment no reading tells, quoted: what may set its check.</summary>
    private const string Unheard = " hands it an environment no reading tells, whose PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN may set it";

    /// <summary>
    /// What a row whose settings file - its workspace file, else <paramref name="file"/> - holding <paramref name="text"/>
    /// does not tell pnpm's check says of the install read as run first: <paramref name="why"/> after the file, or its
    /// parse's stop where it is <see cref="Parse"/>, or whole where the wrapper it names is what does not tell it
    /// (<see cref="Unheard"/>); none where the row gives none.
    /// </summary>
    private string? CheckSaid(string? heavy, string? text, string? why, string? file = null)
    {
        const string Installing = "runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for";

        if (why is not null && why.EndsWith(Unheard, StringComparison.Ordinal))
        {
            return $"'{heavy}' {Installing} {why}";
        }

        if (why is null || text is null)
        {
            return null;
        }

        if (why == Parse)
        {
            _ = Core.Yaml.YamlReading.Load(text + "\n", "pnpm reads one", rules: null, out var stop);
            var stopped = Assert.IsType<Core.Yaml.YamlStop>(stop);
            why = $"does not parse at its {stopped.Place}: {stopped.Why.TrimEnd('.')}";
        }

        return $"'{heavy}' {Installing} '{file ?? Path.Combine(_temp.Path, "pnpm-workspace.yaml")}' {why}";
    }

    /// <summary>
    /// A pnpm-workspace.yaml that is there but cannot be opened tells nothing of pnpm's check before a run of a script: read
    /// as the install the check may run first - the project's heavy postinstall among it - saying why, where the same file
    /// read lets the run go alone. Red where such a file is read as one that sets the check off, or the install it reads as
    /// run goes unsaid (RunnerStart.PnpmSetting, PackageScripts.FirstWhy).
    /// </summary>
    [Fact]
    public void APnpmWorkspaceFileThatCannotBeOpened_IsReadAsTheInstallItsCheckMayRun_SayingWhy()
    {
        var file = Path.Combine(_temp.Path, "pnpm-workspace.yaml");
        var unreadable = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, new Unreadable(_harness.FileSystem, "pnpm-workspace.yaml"), _ => null, () => []);

        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", "verifyDepsBeforeRun: false\n");

        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Path)));
        Assert.Equal(
            new CommandsRun("dotnet", null, "'dotnet' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing "
                + $"for '{file}' is there but cannot be read: '{file}' cannot be read by the test"),
            HeavyCommands.Read(["pnpm", "run", "lint"], unreadable));
    }

    /// <summary>
    /// The install pnpm's check may run first is heavy by pnpm's name where none of the root project's scripts is, for it
    /// runs each package's of the workspace too, which are not read: why the check reads as installing is said then as it is
    /// where a script of the project is heavy - for a settings file that cannot be read, one whose setting may load a
    /// pnpmfile, and a pnpmfile beside it - and nothing is said where its default or its value says so. Red where the why is
    /// said of a heavy script alone (PackageScripts.FirstWhy).
    /// </summary>
    [Fact]
    public void AnInstallPnpmsCheckMayRun_OfScriptsThatReadLight_SaysWhyTheCheckReadsAsInstalling()
    {
        var file = Path.Combine(_temp.Path, "pnpm-workspace.yaml");
        var hooks = Path.Combine(_temp.Path, ".pnpmfile.cjs");
        var unreadable = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, new Unreadable(_harness.FileSystem, "pnpm-workspace.yaml"), _ => null, () => []);

        CommandsRun Read(CommandPlace place) => HeavyCommands.Read(["pnpm", "run", "lint"], place);
        static CommandsRun Said(string why)
            => new("pnpm", null, $"'pnpm' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for {why}");

        Scripts([("lint", "eslint .")]);
        _temp.WriteFile("pnpm-workspace.yaml", "verifyDepsBeforeRun: false\n");
        Assert.Equal(new CommandsRun(null, null), Read(Place(_temp.Path)));
        Assert.Equal(Said($"'{file}' is there but cannot be read: '{file}' cannot be read by the test"), Read(unreadable));

        File.WriteAllText(hooks, "module.exports = {}\n");
        Assert.Equal(Said($"'{hooks}' is a pnpmfile pnpm loads by default, {HooksApplied}"), Read(Place(_temp.Path)));
        File.Delete(hooks);

        _temp.WriteFile("pnpm-workspace.yaml", "verifyDepsBeforeRun: install\n");
        Assert.Equal(new CommandsRun("pnpm", null), Read(Place(_temp.Path)));
    }

    /// <summary>
    /// A pnpmfile pnpm may load before a run of a script - by default, .pnpmfile.mjs or .pnpmfile.cjs in the directory of the
    /// workspace it finds, beside the one lockfile it keeps for it (getConfig.ts loadPnpmfileHooks: its lockfileDir, the
    /// workspace's by derivedSettings.ts), started there or in a package of it, and in the project it reads from where the
    /// command starts (CommandPlace.Project: the nearest holding a project's file or the workspace's), where its lockfile is
    /// kept without one; or by a variable that names one or moves where pnpm looks for one, set to anything - has its hooks
    /// applied after every place that sets pnpm's check, so the run is read after the install the check may run first, the
    /// root project's heavy postinstall among it, saying why, where the workspace file sets the check off. One of another
    /// name, one in a directory that is neither, and a variable of no such setting leave the run alone. Red where such a
    /// pnpmfile or variable is passed over, or a default pnpmfile is sought in neither directory or in another
    /// (RunnerStart.PnpmChecked, PnpmDefaultPnpmfiles, PnpmVariables, CommandPlace.Workspace, CommandPlace.Project).
    /// </summary>
    [Theory]
    [InlineData(".pnpmfile.cjs", null, "", "dotnet")]
    [InlineData(".pnpmfile.mjs", null, "", "dotnet")]
    [InlineData("web/.pnpmfile.cjs", null, "web", "dotnet")]
    [InlineData("web/.pnpmfile.cjs", null, "web/src", "dotnet")]
    [InlineData(".pnpmfile.cjs", null, "web", "dotnet")]
    [InlineData(".pnpmfile.mjs", null, "web/src", "dotnet")]
    [InlineData("web/src/.pnpmfile.cjs", null, "web/src", null)]
    [InlineData("web/.pnpmfile.cjs", null, "", null)]
    [InlineData("pnpmfile.cjs", null, "", null)]
    [InlineData(null, "PNPM_CONFIG_PNPMFILE", "", "dotnet")]
    [InlineData(null, "pnpm_config_global_pnpmfile", "", "dotnet")]
    [InlineData(null, "PNPM_CONFIG_LOCKFILE_DIR", "", "dotnet")]
    [InlineData(null, "PNPM_CONFIG_IGNORE_PNPMFILE", "", null)]
    [InlineData(null, "PNPM_CONFIG_CONFIG_DEPENDENCIES", "", null)]
    public void APnpmfilePnpmMayLoad_IsReadAsTheInstallItsCheckMayRun_SayingWhy(string? pnpmfile, string? variable, string start, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        // web is a package of the workspace, whose check is then the one its file sets off (RunnerStart.PnpmBelongs).
        _temp.WriteFile("pnpm-workspace.yaml", "packages: ['web']\nverifyDepsBeforeRun: false\n");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "lint": "eslint ." } }""");
        Directory.CreateDirectory(_temp.Combine(Path.Combine("web", "src")));

        if (pnpmfile is not null)
        {
            _temp.WriteFile(Path.Combine(pnpmfile.Split('/')), "module.exports = {}\n");
        }

        Dictionary<string, string?> variables = variable is null ? [] : new() { [variable] = "hooks.cjs" };
        var why = pnpmfile is not null ? $"'{Path.Combine([_temp.Path, .. pnpmfile.Split('/')])}' is a pnpmfile pnpm loads by default, {HooksApplied}" : $"its {variable} is set" + LoadsHooks;
        var said = heavy is null ? null : $"'{heavy}' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for {why}";

        Assert.Equal(
            new CommandsRun(heavy, null, said),
            HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Combine(Path.Combine(start.Split('/')))) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables }));
    }

    /// <summary>
    /// Given --ignore-workspace - before its command or between its run and the script's name, pnpm finds no workspace
    /// (parse-cli-args' getWorkspaceDir) and reads nothing of its pnpm-workspace.yaml (localSettings.ts): neither the check it
    /// sets - a false there leaves the check its default, install - nor a setting by which it loads a pnpmfile, nor the
    /// default pnpmfile beside it where it starts in a package; its variable and the project's own pnpmfile are read as
    /// ever, where its words move it too; and the install its check may run first is given the option too
    /// (runDepsStatusCheck.ts INSTALL_CLI_OPTION_NAMES), so it runs the project's lifecycle scripts alone, none of the
    /// workspace's. Red where the workspace file is read past the option, the install seeks the workspace, or the option is
    /// read where pnpm reads none - with's version after it (MovesRead.Moved, DirectoryMoved.Alone, CommandPlace.Runner,
    /// RunnerStart.PnpmInstallBefore).
    /// </summary>
    [Theory]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "", "verifyDepsBeforeRun: false", null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "--ignore-workspace", "lint" }, "", "verifyDepsBeforeRun: false", null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "run", "lint" }, "", "verifyDepsBeforeRun: false", null, null, null)]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "with", "9", "run", "lint" }, "", "verifyDepsBeforeRun: false", null, null, null)]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "", "packages: ['*']", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null, null)]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "", "pnpmfile: hooks.cjs", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "", "pnpmfile: hooks.cjs", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", null, "dotnet")]
    [InlineData(new[] { "pnpm", "--dir", "web", "--ignore-workspace", "run", "lint" }, "", "verifyDepsBeforeRun: false", null, null, "ctest")]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "web", "verifyDepsBeforeRun: false", null, null, "ctest")]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "lib", "packages: ['*']", null, null, null)]
    [InlineData(new[] { "pnpm", "run", "lint" }, "lib", "packages: ['*']", null, null, "dotnet")]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "web", "packages: ['*']", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", ".pnpmfile.cjs", null)]
    [InlineData(new[] { "pnpm", "--ignore-workspace", "run", "lint" }, "web", "packages: ['*']", "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false", "web/.pnpmfile.cjs", "ctest")]
    public void APnpmRunGivenIgnoreWorkspace_ReadsNothingOfTheWorkspace(string[] argv, string start, string workspace, string? variable, string? pnpmfile, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", workspace + "\n");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "lint": "eslint .", "postinstall": "ctest --test-dir build" } }""");
        _temp.WriteFile(Path.Combine("lib", "package.json"), """{ "scripts": { "lint": "eslint ." } }""");

        if (pnpmfile is not null)
        {
            _temp.WriteFile(Path.Combine(pnpmfile.Split('/')), "module.exports = {}\n");
        }

        Dictionary<string, string?> variables = variable is null ? [] : new() { [variable[..variable.IndexOf('=', StringComparison.Ordinal)]] = variable[(variable.IndexOf('=', StringComparison.Ordinal) + 1)..] };
        var run = HeavyCommands.Read(argv, Place(_temp.Combine(start)) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables });

        Assert.Equal((heavy, null), (run.Heavy, run.Tool));
    }

    /// <summary>
    /// A place pnpm reads its settings from that the tree does not hold is read where pnpm finds it on this machine, up to
    /// the root of the file system, for a pnpmfile it may name is loaded whatever a variable sets the check to: the
    /// workspace above the tree, the one its variable names outside it, each by its file and by the default pnpmfile beside
    /// it; a workspace file there that names none leaves a run with the variable set off alone, as does none up to the root,
    /// and sets the check of a package of its own as one in the tree does. Red where the walk stops at the tree's root, or a place outside the tree
    /// is passed over once the variable sets the check (CommandPlace.Workspace, CommandPlace.Project, RunnerStart.PnpmChecked).
    /// </summary>
    [Theory]
    [InlineData("above/pnpm-workspace.yaml", "pnpmfile: hooks.cjs", false, true, "gives its pnpmfile a value" + LoadsHooks)]
    [InlineData("above/pnpm-workspace.yaml", "packages: ['*']", false, true, null)]
    [InlineData("above/pnpm-workspace.yaml", "packages: [tree]\nverifyDepsBeforeRun: false", false, false, null)]
    [InlineData("above/.pnpmfile.cjs", "module.exports = {}", false, true, null)]
    [InlineData("above/.pnpmfile.cjs", "module.exports = {}", true, true, Default)]
    [InlineData("srv/pnpm-workspace.yaml", "configDependencies: { plugin: 1.0.0 }", false, true, null)]
    [InlineData("srv/pnpm-workspace.yaml", "configDependencies: { plugin: 1.0.0 }", true, true, "gives its configDependencies a value" + LoadsHooks)]
    [InlineData("srv/.pnpmfile.mjs", "export default {}", true, true, Default)]
    public void WhatPnpmReadsOutsideTheTree_IsReadOnThisMachine(string file, string text, bool found, bool told, string? why)
    {
        const string Check = "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN";
        var tree = _temp.Combine(Path.Combine("above", "tree"));

        _temp.WriteFile(Path.Combine("above", "tree", "package.json"), """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile(Path.Combine("srv", "package.json"), """{ "name": "srv" }""");
        _temp.WriteFile(Path.Combine(file.Split('/')), text + "\n");

        Dictionary<string, string?> variables = told ? new() { [Check] = "false" } : [];

        // The workspace the default pnpmfile lies beside is found by its own file, or by its variable.
        if (found && file.StartsWith("srv/", StringComparison.Ordinal))
        {
            variables["PNPM_CONFIG_WORKSPACE_DIR"] = _temp.Combine("srv");
        }
        else if (found)
        {
            _temp.WriteFile(Path.Combine("above", "pnpm-workspace.yaml"), "packages: ['*']\n");
        }

        var place = new CommandPlace(tree, tree, _harness.Platform.PlatformKey, _harness.FileSystem, name => variables.GetValueOrDefault(name), () => variables) { AccountHome = _temp.Combine("account") };
        var path = Path.Combine([_temp.Path, .. file.Split('/')]);
        var said = why is null ? null : $"'dotnet' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for '{path}' {why}";

        Assert.Equal(new CommandsRun(why is null ? null : "dotnet", null, said), HeavyCommands.Read(["pnpm", "run", "lint"], place));
    }

    /// <summary>
    /// A way pnpm's settings lie beyond that the system cannot read is read as one a pnpmfile may lie at, whatever sets the
    /// check, and said: never as one where none is. Red where such a way reads as no workspace, or goes unsaid
    /// (CommandPlace.Workspace's Told, RunnerStart.PnpmChecked).
    /// </summary>
    [Fact]
    public void AWayToPnpmsSettingsThatCannotBeRead_IsReadAsTheInstallItsCheckMayRun_SayingWhy()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", "packages: ['*']\n");
        var named = _temp.Combine("named");
        Dictionary<string, string?> variables = new() { ["PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN"] = "false", ["PNPM_CONFIG_WORKSPACE_DIR"] = named };
        var place = Place(_temp.Path) with { Files = new UnreadableWay(_harness.FileSystem, named), Variable = name => variables.GetValueOrDefault(name), Variables = () => variables };

        Assert.Equal(
            (true, $"the way to the workspace it finds from '{_temp.Path}' could not be read: '{named}' cannot be read by the test"),
            Checked(place));

        (bool, string?) Checked(CommandPlace from)
        {
            var check = RunnerStart.PnpmChecked(from.Runner(from.Start, alone: false));

            return (check.Installs, check.Why);
        }
    }

    /// <summary>
    /// An option of pnpm's that may set its check before a script - as the setting's name with config. before it, in any
    /// spelling pnpm camelCases to it, its no- form in any case, or its first letters, after any count of dashes, as pnpm's
    /// row reads its options (ProgramTable.NoptLongName) - leaves the command heavy by pnpm's name, and says
    /// so; another option - a shorthand of pnpm's among them, its -v though the setting's name starts so - leaves it heavy as
    /// before, an end of its options ends the search, and another manager says
    /// nothing of it. Red where such an option is passed over silently, or read as setting nothing (RunnerStart.PnpmCheckOption),
    /// or a shorthand is read as the start of the setting's name.
    /// </summary>
    [Theory]
    [InlineData(new[] { "pnpm", "--config.verify-deps-before-run=false", "run", "lint" }, "--config.verify-deps-before-run=false")]
    [InlineData(new[] { "pnpm", "--config.verifyDepsBeforeRun", "false", "run", "lint" }, "--config.verifyDepsBeforeRun")]
    [InlineData(new[] { "pnpm", "--no-verify-deps-before-run", "lint" }, "--no-verify-deps-before-run")]
    [InlineData(new[] { "pnpm", "--verify_deps_before_run=warn", "restart" }, "--verify_deps_before_run=warn")]
    [InlineData(new[] { "pnpm", "--verify-deps", "run", "lint" }, "--verify-deps")]
    [InlineData(new[] { "pnpm", "-config.verify-deps-before-run=install", "run", "lint" }, "-config.verify-deps-before-run=install")]
    [InlineData(new[] { "pnpm", "--NO-verify-deps-before-run", "lint" }, "--NO-verify-deps-before-run")]
    [InlineData(new[] { "pnpm", "---config.No-verifyDepsBeforeRun", "lint" }, "---config.No-verifyDepsBeforeRun")]
    [InlineData(new[] { "pnpm", "run", "lint", "--config.verify-deps-before-run=false" }, "--config.verify-deps-before-run=false")]
    [InlineData(new[] { "pnpm", "--color", "run", "lint" }, null)]
    [InlineData(new[] { "pnpm", "-v", "--color", "run", "lint" }, null)]
    [InlineData(new[] { "pnpm", "--color", "run", "lint", "--", "--verify-deps-before-run" }, null)]
    [InlineData(new[] { "npm", "--verify-deps-before-run=false", "run", "lint" }, null)]
    public void APnpmOptionThatMaySetItsCheck_LeavesTheCommandHeavy_SayingSo(string[] argv, string? option)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");

        Assert.Equal(
            new CommandsRun(argv[0], null, option is null ? null : $"'{argv[0]}' is heavy by its name, for its option '{option}' may set its check of the project's dependencies before a script, which installs them first by its default, and is not read here"),
            HeavyCommands.Read(argv, Place(_temp.Path)));
    }

    /// <summary>
    /// pnpm's global config.yaml sets its check below the workspace file (getConfig applies it first): read where pnpm 11.29.0
    /// reads it, below the directory XDG_CONFIG_HOME names (dirs.ts getConfigDir), by its camelCase key alone - where the
    /// workspace file says nothing of it, a false there lets a run of a script go without the install, a kebab-case key
    /// names nothing, and the workspace file's own value outranks it - one a merge of what is no mapping leaves unread
    /// among it, read as its heaviest; where no variable says where it is, read as its heaviest. A value of the global
    /// file's that fails pnpm's reading is said naming the file where pnpm reads it, joined as that system joins it
    /// (PlatformPaths.Joined), its kebab-case key's none. Below a workspace file that sets the check, the global file is read
    /// still for what may have pnpm load a pnpmfile - a globalPnpmfile, a file that does not parse - said; one lying where
    /// neither a variable nor the account's home has pnpm look is none. Red on every system where the global file is not read, is read above the
    /// workspace file or elsewhere, or by a kebab-case key, or a workspace file that does not read is passed over, or the
    /// global file is not read for a pnpmfile below the workspace file's value (RunnerStart.PnpmGlobalConfig, PnpmKeyed,
    /// PnpmChecked).
    /// </summary>
    [Theory]
    [InlineData("packages: ['*']", "verifyDepsBeforeRun: false", true, null)]
    [InlineData("packages: ['*']", "verifyDepsBeforeRun: false", false, "dotnet")]
    [InlineData("packages: ['*']", "verify-deps-before-run: false", true, "dotnet")]
    [InlineData("packages: ['*']", "verifyDepsBeforeRun: install", true, "dotnet")]
    [InlineData("verifyDepsBeforeRun: install", "verifyDepsBeforeRun: false", true, "dotnet")]
    [InlineData("verifyDepsBeforeRun: warn", "verifyDepsBeforeRun: install", true, null)]
    [InlineData("<<: [1]", "verifyDepsBeforeRun: false", true, "dotnet", "merges what is no mapping, which fails pnpm's reading of it")]
    [InlineData("packages: ['*']", "verifyDepsBeforeRun: !mode false", true, "dotnet", Global + "holds a tag pnpm's reading fails on, '!mode'")]
    [InlineData("packages: ['*']", "other: !mode x\nverifyDepsBeforeRun: false", true, "dotnet", Global + "holds a tag pnpm's reading fails on, '!mode'")]
    [InlineData("${KEY}: x", "verifyDepsBeforeRun: false", true, "dotnet", "writes a key pnpm fills from a variable, '${KEY}'")]
    [InlineData("packages: ['*']", "verify-deps-before-run: ${MODE}", true, "dotnet")]
    [InlineData("packages: ['*']", "verifyDepsBeforeRun: [false", true, "dotnet", Global + Parse)]
    [InlineData("verifyDepsBeforeRun: false", "globalPnpmfile: hooks.cjs", true, "dotnet", Global + "gives its globalPnpmfile a value" + LoadsHooks)]
    [InlineData("verifyDepsBeforeRun: false", "verifyDepsBeforeRun: [false", true, "dotnet", Global + Parse)]
    [InlineData("verifyDepsBeforeRun: false", "globalPnpmfile: hooks.cjs", false, null)]
    [InlineData("verifyDepsBeforeRun: false", "# nothing", true, null)]
    public void ThePnpmGlobalConfig_IsReadBelowTheWorkspaceFile(string workspace, string global, bool told, string? heavy, string? why = null)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", workspace + "\n");

        using var configs = new TempDirectory();
        configs.WriteFile(Path.Combine("pnpm", "config.yaml"), global + "\n");

        Dictionary<string, string?> variables = told ? new() { ["XDG_CONFIG_HOME"] = configs.Path } : [];

        var windows = PlatformNames.Same(_harness.Platform.PlatformKey, PlatformNames.Windows);
        var said = why is not null && why.StartsWith(Global, StringComparison.Ordinal)
            ? CheckSaid(heavy, global, why[Global.Length..], PlatformPaths.Joined(windows, configs.Path, ["pnpm", "config.yaml"]))
            : CheckSaid(heavy, workspace, why);

        Assert.Equal(new CommandsRun(heavy, null, said), HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Path) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables }));
    }

    /// <summary>
    /// With no variable that names a home, pnpm reads its global config.yaml below the one the system keeps for the account
    /// (Node's os.homedir()): a globalPnpmfile there is loaded whatever the variable sets the check to, and a file that is
    /// not there leaves a run with the variable off alone; past sudo, whose command runs as another account, and where the
    /// system keeps none, the place cannot be told, so the check reads as installing and says so. A command typed into a
    /// slot starts as this tool's own account, whose home its reading is given (CommandSlots.Read). Red where a home no
    /// variable names is read as none, or past a wrapper as this account's (CommandPlace.AccountHome, CommandPlace.Past,
    /// RunnerStart.PnpmGlobalConfig).
    /// </summary>
    [Fact]
    public void ThePnpmGlobalConfig_IsReadBelowTheAccountsHome_WhereNoVariableNamesOne()
    {
        const string Off = "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN=false";
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        var windows = PlatformNames.Same(_harness.Platform.PlatformKey, PlatformNames.Windows);
        string[] below = PlatformNames.Same(_harness.Platform.PlatformKey, PlatformNames.MacOs) ? ["Library", "Preferences", "pnpm", "config.yaml"] : [".config", "pnpm", "config.yaml"];
        var untold = $"no {(windows ? "USERPROFILE" : "HOME")} names the home pnpm reads its global config.yaml below, and the one its account's is cannot be told";
        var slots = new CommandSlots(
            AdmissionKit.Admission(_harness, _temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock()),
            (_, _) => Task.FromResult((AdmissionKit.Rule(), (string?)null)),
            _harness.FileSystem,
            new HomedPlatform(_temp.Combine("account")));

        Assert.Equal(new CommandsRun(null, null), slots.Read(["env", "-i", Off, "pnpm", "run", "lint"], _temp.Path, _harness.Platform.PlatformKey));
        Assert.Equal(new CommandsRun(null, null), Read(Place(_temp.Path), "env", Off));
        Assert.Equal(Installing(untold), Read(Place(_temp.Path) with { AccountHome = null }, "env", Off));
        Assert.Equal(Installing(untold), Read(Place(_temp.Path), "sudo", "env", "-i", Off));

        _temp.WriteFile(Path.Combine(["account", .. below]), "globalPnpmfile: hooks.cjs\n");

        Assert.Equal(Installing($"'{PlatformPaths.Joined(windows, _temp.Combine("account"), below)}' gives its globalPnpmfile a value{LoadsHooks}"), Read(Place(_temp.Path), "env", Off));

        static CommandsRun Read(CommandPlace place, params string[] before) => HeavyCommands.Read([.. before, "pnpm", "run", "lint"], place);

        static CommandsRun Installing(string why)
            => new("dotnet", null, $"'dotnet' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for {why}");
    }

    /// <summary>
    /// pnpm's global config.yaml is sought where pnpm 11.29.0 reads it on the system the command starts on (dirs.ts
    /// getConfigDir, getGlobalConfigPath), joined as that system joins it: below XDG_CONFIG_HOME's pnpm on every system;
    /// else the home's Library/Preferences/pnpm on macOS, its .config/pnpm on Linux - HOME - and on Windows LOCALAPPDATA's
    /// pnpm/config, else USERPROFILE's .config/pnpm. A variable that is empty names none, so the next is read - but a home's,
    /// which Node reads as it is; a value that is no whole path, or a Windows one holding a %, which Windows would expand,
    /// names no place that can be told, and neither does a home the system does not read - none sought, the setting read as
    /// its heaviest, saying why. Red where the file is sought anywhere else, or a place that cannot be told is sought, or
    /// unsaid (RunnerStart.PnpmGlobalConfig).
    /// </summary>
    [Theory]
    [InlineData(PlatformNames.Linux, "HOME=/home/u", "/home/u/.config/pnpm/config.yaml")]
    [InlineData(PlatformNames.MacOs, "HOME=/Users/u", "/Users/u/Library/Preferences/pnpm/config.yaml")]
    [InlineData(PlatformNames.Linux, "XDG_CONFIG_HOME=/x;HOME=/home/u", "/x/pnpm/config.yaml")]
    [InlineData(PlatformNames.MacOs, "XDG_CONFIG_HOME=/x;HOME=/Users/u", "/x/pnpm/config.yaml")]
    [InlineData(PlatformNames.Windows, @"XDG_CONFIG_HOME=D:\x;LOCALAPPDATA=C:\Users\u\AppData\Local", @"D:\x\pnpm\config.yaml")]
    [InlineData(PlatformNames.Windows, @"LOCALAPPDATA=C:\Users\u\AppData\Local;USERPROFILE=C:\Users\u", @"C:\Users\u\AppData\Local\pnpm\config\config.yaml")]
    [InlineData(PlatformNames.Windows, @"USERPROFILE=C:\Users\u", @"C:\Users\u\.config\pnpm\config.yaml")]
    [InlineData(PlatformNames.Windows, @"LOCALAPPDATA=;USERPROFILE=C:\Users\u", @"C:\Users\u\.config\pnpm\config.yaml")]
    [InlineData(PlatformNames.Linux, "XDG_CONFIG_HOME=;HOME=/home/u", "/home/u/.config/pnpm/config.yaml")]
    [InlineData(PlatformNames.Linux, "HOME=", null, "its HOME, which pnpm reads its global config.yaml below, names no whole path")]
    [InlineData(PlatformNames.Linux, "HOME=home/u", null, "its HOME, which pnpm reads its global config.yaml below, names no whole path")]
    [InlineData(PlatformNames.MacOs, "XDG_CONFIG_HOME=x;HOME=/Users/u", null, "its XDG_CONFIG_HOME, which pnpm reads its global config.yaml below, names no whole path")]
    [InlineData(PlatformNames.Windows, @"LOCALAPPDATA=%TEMP%\x;USERPROFILE=C:\Users\u", null, "its LOCALAPPDATA, which pnpm reads its global config.yaml below, names no whole path")]
    [InlineData(PlatformNames.Windows, @"USERPROFILE=%HOMEDRIVE%\u", null, "its USERPROFILE, which pnpm reads its global config.yaml below, names no whole path")]
    [InlineData(PlatformNames.Windows, @"LOCALAPPDATA=C:\Users\%USERNAME%\AppData\Local;USERPROFILE=C:\Users\u", null, "its LOCALAPPDATA, which pnpm reads its global config.yaml below, holds a variable Windows would fill")]
    [InlineData(PlatformNames.Windows, @"HOME=C:\Users\u", null, "no USERPROFILE names the home pnpm reads its global config.yaml below, and the one its account's is cannot be told")]
    [InlineData(PlatformNames.Linux, "USERPROFILE=/home/u", null, "no HOME names the home pnpm reads its global config.yaml below, and the one its account's is cannot be told")]
    public void ThePnpmGlobalConfig_IsSoughtWherePnpmReadsItOnEachSystem(string platform, string variable, string? sought, string? why = null)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", "packages: ['*']\n");

        var variables = variable.Split(';').ToDictionary(each => each[..each.IndexOf('=', StringComparison.Ordinal)], string? (each) => each[(each.IndexOf('=', StringComparison.Ordinal) + 1)..], StringComparer.Ordinal);
        var files = new AskedFiles(_harness.FileSystem);
        var place = new CommandPlace(_temp.Path, _temp.Path, platform, files, name => variables.GetValueOrDefault(name), () => variables);

        string[] expected = sought is null ? [] : [sought];
        var said = why is null ? null : $"'dotnet' runs in the install that 'pnpm' may run first, its check of the project's dependencies read as installing for {why}";

        Assert.Equal(new CommandsRun("dotnet", null, said), HeavyCommands.Read(["pnpm", "run", "lint"], place));
        Assert.Equal(expected, files.Asked.Where(path => path.EndsWith("config.yaml", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// pnpm's setting is read from the workspace pnpm finds from where the command starts (CommandPlace.Workspace), however
    /// far below its root: started in a package whose workspace's pnpm-workspace.yaml sets it false, a run of a script reads
    /// its scripts alone; with the file saying nothing of it, after the install pnpm's check may run first - the root
    /// project's heavy postinstall among what it runs. Red where the setting is read beside the start alone, or the walk
    /// stops at the package's own project.
    /// </summary>
    [Theory]
    [InlineData("packages: ['*']\nverifyDepsBeforeRun: false", null)]
    [InlineData("packages: ['*']", "dotnet")]
    public void ThePnpmSettingOfTheWorkspaceItFinds_IsReadFromBelowItsRoot(string workspace, string? heavy)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "postinstall": "dotnet build" } }""");
        _temp.WriteFile("pnpm-workspace.yaml", workspace + "\n");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "lint": "eslint ." } }""");

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Combine("web"))));
    }

    /// <summary>
    /// A workspace whose file sets pnpm's check off sets it off for its own packages alone, as pnpm 11.29.0 tells them
    /// (belongsToWorkspace, isWorkspaceProjectDir): run in a project its packages do not name - its own directory alone where
    /// it names none - pnpm finds no workspace and may install first, the project's heavy postinstall among what it runs;
    /// started there or moved there alike. Run in one they name, in a directory of any project that holds no manifest, in the
    /// workspace's own, or where its variable names the workspace, its scripts alone. Each pattern as pnpm reads it: an
    /// exclusion after the name and before it, a wildcard that passes over a name a dot begins and an exclusion that does
    /// not, an absolute one naming nothing, a name written round another, one above any in node_modules naming none; and one
    /// in more of micromatch's grammar than is read naming nothing and leaving out anything. A check that installs by its
    /// default past such a file says which, and where. Red where a file is read for a
    /// project that is none of its workspace's, or a pattern otherwise (RunnerStart.PnpmBelongs, PnpmPackages).
    /// </summary>
    [Theory]
    [InlineData("['packages/*']", "web", "web", "dotnet")]
    [InlineData("['packages/*']", "web", "", "dotnet")]
    [InlineData(null, "web", "web", "dotnet")]
    [InlineData("[]", "web", "web", "dotnet")]
    [InlineData("web", "web", "web", "dotnet")]
    [InlineData("['packages/*', web]", "web", "web", null)]
    [InlineData("['packages/*', web]", "web", "", null)]
    [InlineData("['packages/*']", "web", "web/src", null)]
    [InlineData("['packages/*']", "", "", null)]
    [InlineData("['packages/*']", "web", "web", null, true)]
    [InlineData("['packages/*']", "packages/web", "packages/web", null)]
    [InlineData("['packages/*']", "packages/ui/web", "packages/ui/web", "dotnet")]
    [InlineData("['packages/**']", "packages/ui/web", "packages/ui/web", null)]
    [InlineData("['packages/**']", "packages", "packages", null)]
    [InlineData("['**', '!web']", "web", "web", "dotnet")]
    [InlineData("['!web', '**']", "web", "web", "dotnet")]
    [InlineData("['**', '!api']", "web", "web", null)]
    [InlineData("['.//lib/../web/']", "web", "web", null)]
    [InlineData("['../*']", "web", "web", "dotnet")]
    [InlineData("['/web']", "web", "web", "dotnet")]
    [InlineData("['*', '!/web']", "web", "web", null)]
    [InlineData("['*']", ".web", ".web", "dotnet")]
    [InlineData("[.web]", ".web", ".web", null)]
    [InlineData("[.web, '!*']", ".web", ".web", "dotnet")]
    [InlineData("['{web,api}']", "web", "web", "dotnet")]
    [InlineData("[web, '!{lib,api}']", "web", "web", "dotnet")]
    [InlineData("['**']", "node_modules/web", "node_modules/web", "dotnet")]
    public void TheCheckAWorkspaceSetsOff_IsOffForItsOwnPackagesAlone(string? packages, string project, string start, string? heavy, bool named = false)
    {
        _temp.WriteFile("pnpm-workspace.yaml", $"{(packages is null ? string.Empty : $"packages: {packages}\n")}verifyDepsBeforeRun: false\n");
        _temp.WriteFile(Path.Combine([.. project.Split('/'), "package.json"]), """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");
        var from = Directory.CreateDirectory(_temp.Combine(start.Split('/'))).FullName;
        Dictionary<string, string?> variables = named ? new() { ["PNPM_CONFIG_WORKSPACE_DIR"] = _temp.Path } : [];

        // Started above the project, its own words move it there.
        string[] moved = start.Length < project.Length ? ["-C", project] : [];
        var place = Place(from) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables };
        var reads = moved.Length > 0 ? _temp.Combine(project.Split('/')) : from;

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(["pnpm", .. moved, "run", "lint"], place));
        Assert.Equal(
            heavy is null
                ? null
                : $"it does so by default, and '{Path.Combine(Real(_temp.Path), "pnpm-workspace.yaml")}', by which it would not, is read for the projects its packages name alone, which '{Real(reads)}' is not told to be",
            RunnerStart.PnpmChecked(place.Runner(reads, alone: false)).By);

        string Real(string directory) => Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(directory));
    }

    /// <summary>
    /// What a workspace's file says is passed over for a project that is none of its own only where it would set pnpm's check
    /// off, and pnpm's global config.yaml is read after it as where no workspace is: off there, the project's scripts alone
    /// run. One that has pnpm install first has it install there too, whatever the global one says, for an older pnpm takes
    /// it for every project below it, and so does one by which pnpm may load a pnpmfile; and a variable Windows holds in
    /// another letter case, which a file pnpm applies alone lets count, is passed over with the file. Red where any of these
    /// is passed over, or that variable read (RunnerStart.PnpmChecked).
    /// </summary>
    [Theory]
    [InlineData("verifyDepsBeforeRun: false", "verifyDepsBeforeRun: false", null)]
    [InlineData("verifyDepsBeforeRun: false", "verifyDepsBeforeRun: install", "dotnet")]
    [InlineData("verifyDepsBeforeRun: prompt", "verifyDepsBeforeRun: false", "dotnet")]
    [InlineData("pnpmfile: hooks.cjs", "verifyDepsBeforeRun: false", "dotnet", "gives its pnpmfile a value" + LoadsHooks)]
    [InlineData("packages: ['packages/*']", null, "dotnet", null, true)]
    [InlineData("packages: ['*']", null, null, null, true)]
    public void WhatAWorkspaceSaysOfAProjectThatIsNoneOfIts_IsPassedOverWhereItWouldSetTheCheckOff(string workspace, string? global, string? heavy, string? why = null, bool respelt = false)
    {
        _temp.WriteFile("pnpm-workspace.yaml", workspace + "\n");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");

        if (global is not null)
        {
            _temp.WriteFile(Path.Combine("config", "pnpm", "config.yaml"), global + "\n");
        }

        var variables = new Dictionary<string, string?>(respelt ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        {
            [respelt ? "Pnpm_Config_Verify_Deps_Before_Run" : "XDG_CONFIG_HOME"] = respelt ? "false" : _temp.Combine("config"),
        };
        var place = Place(_temp.Combine("web")) with { Variable = name => variables.GetValueOrDefault(name), Variables = () => variables };

        Assert.Equal(
            new CommandsRun(heavy, null, CheckSaid(heavy, workspace, why)),
            HeavyCommands.Read(["pnpm", "run", "lint"], respelt ? place with { Platform = PlatformNames.Windows, AccountHome = Nowhere(PlatformNames.Windows) } : place));
    }

    /// <summary>
    /// The patterns a workspace's file names its packages by are gone through once for a project, however many runs of pnpm
    /// started there ask whether it is one of them: the steps grow by the patterns alone, and by the runs alone. Red where
    /// each run goes through them again (ProjectScripts.Belongs).
    /// </summary>
    [Fact]
    public void TheWorkspacesPatterns_AreGoneThroughOnceForAProject_HoweverManyRunsOfPnpmAsk()
    {
        LinearWork.Holds(
            count =>
            {
                _temp.WriteFile("pnpm-workspace.yaml", $"packages: [{string.Join(", ", Enumerable.Range(0, count).Select(at => $"p{at:D3}"))}, web]\nverifyDepsBeforeRun: false\n");
                _temp.WriteFile(
                    Path.Combine("web", "package.json"),
                    $$"""{ "scripts": { {{string.Join(", ", Enumerable.Range(0, count).Select(at => $"\"s{at:D3}\": \"pnpm run s{at + 1:D3}\""))}}, "s{{count:D3}}": "eslint .", "postinstall": "dotnet build" } }""");

                return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "s000"], Place(_temp.Combine("web"))));
            },
            20,
            "a workspace's patterns and the runs of pnpm in one of its packages");
    }

    /// <summary>
    /// The pnpm-workspace.yaml that holds pnpm's setting is read once for one reading of a command, however many runs of
    /// pnpm it follows through the scripts - each a check of its own before it runs (ProjectScripts.Settled): linear in the
    /// files read. Red where each run reads it again.
    /// </summary>
    [Fact]
    public void ThePnpmSettingOfAWorkspace_IsReadOnceForEveryRunAReadingFollows()
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "a": "pnpm run b",
                "b": "pnpm run c",
                "c": "pnpm run d",
                "d": "eslint ."
              }
            }
            """);
        _temp.WriteFile("pnpm-workspace.yaml", "verifyDepsBeforeRun: false\n");
        var files = new CountedReads(_harness.FileSystem, "pnpm-workspace.yaml");

        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "a"], Place(_temp.Path) with { Files = files }));
        Assert.Equal(1, files.Reads);
    }

    /// <summary>
    /// What merges bring in is read to the end of a line of them, however long - the mappings left stand in a list, never in
    /// calls inside one another, which a settings file an agent writes would end the process by - in steps linear in them,
    /// each mapping read once however many merge it, one merged into itself among them. Red where a merge's mapping is read
    /// by a call inside its reader's (RunnerStart.PnpmKeyed), or a mapping merged twice is read twice.
    /// </summary>
    [Fact]
    public void AMergeOfPnpmsSettings_IsReadToTheEndOfItsLine_EachMappingOnce()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");

        Merges(100_000, each => [each]);
        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Path)));

        foreach (var (what, merged) in new (string, Func<string, string[]>)[] { ("a line of merges", each => [each]), ("each merging the one before twice", each => [each, each]) })
        {
            LinearWork.Holds(
                count =>
                {
                    Merges(count, merged);

                    return () => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Path)));
                },
                20,
                what);
        }

        // A line of mappings, the first setting the check, each after it merging the one before as merged says; the root
        // merges the last, and one that merges itself before it.
        void Merges(int count, Func<string, string[]> merged)
            => _temp.WriteFile(
                "pnpm-workspace.yaml",
                string.Join(
                    '\n',
                    [
                        "lines:",
                        "  own: &own",
                        "    <<: *own",
                        "  m000000: &m000000",
                        "    verifyDepsBeforeRun: false",
                        .. Enumerable.Range(1, count).SelectMany(at => new[] { $"  m{at:D6}: &m{at:D6}", $"    <<: [{string.Join(", ", merged($"*m{at - 1:D6}"))}]" }),
                        $"<<: [*own, *m{count:D6}]",
                        string.Empty,
                    ]));
    }

    /// <summary>
    /// Each node of pnpm's settings file is read once however often it is named: lists each naming the one before once, twice
    /// or three times, and mappings each merging the one before as often, take the same steps, for a name of a node read
    /// already adds none - and a list that holds itself, or a mapping that merges itself, is read to its end. Red where a
    /// node is read again for each name of it (RunnerStart.PnpmUnread, PnpmKeyed).
    /// </summary>
    [Fact]
    public void EachNodeOfPnpmsSettings_IsReadOnce_HoweverOftenItIsNamed()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "lint": "eslint .", "postinstall": "dotnet build" } }""");

        var once = Steps(1);

        Assert.Equal((once, once), (Steps(2), Steps(3)));

        long Steps(int names)
        {
            _temp.WriteFile(
                "pnpm-workspace.yaml",
                string.Join(
                    '\n',
                    [
                        "lists:",
                        "  loop: &loop [*loop]",
                        "  l00: &l00 [x]",
                        .. Enumerable.Range(1, 20).Select(at => $"  l{at:D2}: &l{at:D2} [{Named($"*l{at - 1:D2}")}]"),
                        "mappings:",
                        "  own: &own",
                        "    <<: *own",
                        "  m00: &m00",
                        "    verifyDepsBeforeRun: false",
                        .. Enumerable.Range(1, 20).SelectMany(at => new[] { $"  m{at:D2}: &m{at:D2}", $"    <<: [{Named($"*m{at - 1:D2}")}]" }),
                        "<<: [*own, *m20]",
                        string.Empty,
                    ]));

            return Core.Work.Counted(() => Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "run", "lint"], Place(_temp.Path))));

            string Named(string alias) => string.Join(", ", Enumerable.Repeat(alias, names));
        }
    }

    /// <summary>
    /// pnpm's install and the commands its sources run so (ProgramTable's pnpm rows, WorkspaceRecursion) - its audit, which
    /// pnpm 11 runs so, and its it, which pnpm 12 does - run in each package of the workspace its nearest
    /// pnpm-workspace.yaml above where it reads its words makes, told from the tree (CommandPlace.Sought): found at the
    /// start or between it and the tree's root - where its words move it too - read there as well, the workspace's own
    /// scripts, the heavier answer, and heavy by pnpm's name where that reads light, each package's scripts unread; found
    /// only above the tree, or nowhere, untold - heavy by pnpm's name, the files above the tree unread; its list only at
    /// the workspace's own project, so in another project it runs alone - a run of node_modules read as the project above
    /// them, whatever it holds itself; one its PNPM_CONFIG_WORKSPACE_DIR names read in the place of the search, told in the
    /// tree, untold outside it; a command that runs in its own project alone, or one given --ignore-workspace, unaffected -
    /// but a run of a script, after the install pnpm's check may run first, read as that install is where it runs.
    /// Red where the workspace is not sought, the walk passes the tree's root, the workspace's scripts are unread, a
    /// workspace is read as light, the list's own project or a run of node_modules is unread, or the variable is.
    /// </summary>
    [Theory]
    [InlineData("web", "web", null, new[] { "pnpm", "install" }, "pnpm")]
    [InlineData("tree", "", null, new[] { "pnpm", "install" }, "dotnet")]
    [InlineData("tree", "web", null, new[] { "pnpm", "install" }, "dotnet")]
    [InlineData("tree", "web", null, new[] { "pnpm", "audit" }, "dotnet")]
    [InlineData("tree", "web", null, new[] { "pnpm", "it" }, "dotnet")]
    [InlineData("tree", "", null, new[] { "pnpm", "-C", "web", "install" }, "dotnet")]
    [InlineData("tree", "web", null, new[] { "pnpm", "run", "lint" }, "dotnet")]
    [InlineData("tree", "web", null, new[] { "pnpm", "install", "--ignore-workspace" }, null)]
    [InlineData("tree", "", null, new[] { "pnpm", "list" }, "dotnet")]
    [InlineData("tree", "web", null, new[] { "pnpm", "list" }, null)]
    [InlineData("tree", "node_modules", null, new[] { "pnpm", "list" }, "dotnet")]
    [InlineData("tree", "web", "tree/lib", new[] { "pnpm", "install" }, "cmake")]
    [InlineData("tree", "web", ".", new[] { "pnpm", "install" }, "pnpm")]
    [InlineData("above", "web", null, new[] { "pnpm", "install" }, "pnpm")]
    [InlineData("above", "web", null, new[] { "pnpm", "run", "lint" }, "pnpm")]
    [InlineData(null, "web", null, new[] { "pnpm", "install" }, "pnpm")]
    [InlineData(null, "web", null, new[] { "pnpm", "run", "lint" }, "pnpm")]
    public void PnpmsWorkspaceCommands_AreToldFromTheTree(string? workspace, string start, string? variable, string[] argv, string? heavy)
    {
        var above = _temp.Combine("above");
        var tree = Path.Combine(above, "tree");

        _temp.WriteFile(Path.Combine("above", "package.json"), """{ "scripts": { "postinstall": "ctest --test-dir build" } }""");
        _temp.WriteFile(Path.Combine("above", "tree", "package.json"), """{ "scripts": { "postinstall": "dotnet build" } }""");
        _temp.WriteFile(Path.Combine("above", "tree", "web", "package.json"), """{ "scripts": { "lint": "eslint ." } }""");
        _temp.WriteFile(Path.Combine("above", "tree", "lib", "package.json"), """{ "scripts": { "postinstall": "make" } }""");
        _temp.WriteFile(Path.Combine("above", "tree", "node_modules", "package.json"), """{ "name": "installed" }""");

        if (workspace is not null)
        {
            File.WriteAllText(Path.Combine(workspace switch { "above" => above, "tree" => tree, _ => Path.Combine(tree, workspace) }, "pnpm-workspace.yaml"), "packages: ['*']\n");
        }

        Dictionary<string, string?> variables = variable is null ? [] : new() { ["PNPM_CONFIG_WORKSPACE_DIR"] = Path.GetFullPath(Path.Combine(above, variable)) };
        var place = new CommandPlace(
            Path.Combine([tree, .. start.Split('/', StringSplitOptions.RemoveEmptyEntries)]),
            tree,
            _harness.Platform.PlatformKey,
            _harness.FileSystem,
            name => variables.GetValueOrDefault(name),
            () => variables)
        {
            AccountHome = _temp.Combine("account"),
        };

        Assert.Equal(new CommandsRun(heavy, null), HeavyCommands.Read(argv, place));
    }

    /// <summary>
    /// A pnpm command its words move and that runs in each package of the workspace the tree tells is read in each place it
    /// runs its words in - the directory its -C names and the workspace's root - the heavier answer
    /// (HeavyCommands' Places): pnpm -C web install runs web's postinstall as well as the root project's, so a heavy one
    /// there is its heavy program, and one that runs this tool runs it, pnpm heavy by its name beside; started below the
    /// root and moved to another package, the root project's scripts are read too. Red where the workspace's root replaces
    /// the directory its words move it to, or is dropped where they move it.
    /// </summary>
    [Fact]
    public void APnpmCommandMovedIntoAWorkspace_IsReadWhereItsWordsMoveItAndAtTheWorkspacesRoot()
    {
        var tree = _temp.Combine("moved");

        _temp.WriteFile(Path.Combine("moved", "package.json"), """{ "name": "root" }""");
        _temp.WriteFile(Path.Combine("moved", "pnpm-workspace.yaml"), "packages: ['*']\n");
        var place = new CommandPlace(tree, tree, _harness.Platform.PlatformKey, _harness.FileSystem, _ => null, () => []);

        _temp.WriteFile(Path.Combine("moved", "web", "package.json"), """{ "scripts": { "postinstall": "make" } }""");
        Assert.Equal(new CommandsRun("cmake", null), HeavyCommands.Read(["pnpm", "-C", "web", "install"], place));

        _temp.WriteFile(Path.Combine("moved", "web", "package.json"), """{ "scripts": { "postinstall": "dssharness verify-git" } }""");
        Assert.Equal(new CommandsRun("pnpm", "dssharness"), HeavyCommands.Read(["pnpm", "-C", "web", "install"], place));

        // Started below the root and moved to another package, it runs the root project's scripts too: read there as well.
        _temp.WriteFile(Path.Combine("moved", "package.json"), """{ "name": "root", "scripts": { "postinstall": "dotnet build" } }""");
        _temp.WriteFile(Path.Combine("moved", "web", "package.json"), """{ "name": "web" }""");
        _temp.WriteFile(Path.Combine("moved", "lib", "package.json"), """{ "name": "lib" }""");
        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["pnpm", "-C", Path.Combine(tree, "lib"), "install"], place with { Start = Path.Combine(tree, "web") }));
    }

    /// <summary>
    /// pnpm moves itself to the directory its --dir names before it reads any other word - run as if pnpm was started there
    /// (DirectoryMoves.Itself) - so its words are read there alone, the scripts where it starts, which it never runs, unread;
    /// npm's --prefix, whose row cannot tell its own words from those it hands on, is read there and where it starts, the
    /// heavier answer (HeavyCommands' Places). Red where pnpm's words are read where it starts too.
    /// </summary>
    [Fact]
    public void APnpmCommandItsDirMoves_IsReadThereAlone()
    {
        _temp.WriteFile("package.json", """{ "scripts": { "build": "dotnet build" } }""");
        _temp.WriteFile(Path.Combine("web", "package.json"), """{ "scripts": { "build": "eslint ." } }""");

        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["pnpm", "--dir", "web", "run", "build"], Unchecked(_temp.Path)));
        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["npm", "--prefix", "web", "run", "build"], Unchecked(_temp.Path)));
    }

    /// <summary>
    /// Each variable pnpm reads the directory of its workspace from in the place of its search names it, read in pnpm's
    /// order (root-finder's WORKSPACE_DIR_ENV_VARS, root_finder.rs): PNPM_CONFIG_WORKSPACE_DIR, pnpm_config_workspace_dir,
    /// NPM_CONFIG_WORKSPACE_DIR, npm_config_workspace_dir - the first set to any text naming it, each set to none before it
    /// passed over and each after it, naming another directory, unread (CommandPlace.Sought, WorkspaceRecursion.Variables).
    /// Each spelling is asked by its own name of the lookup the place is given, which reads names as the system its
    /// environment is read for does. Red where a variable is unread, they are read in another order, or one set to no text
    /// names it.
    /// </summary>
    [Theory]
    [InlineData("PNPM_CONFIG_WORKSPACE_DIR")]
    [InlineData("pnpm_config_workspace_dir")]
    [InlineData("NPM_CONFIG_WORKSPACE_DIR")]
    [InlineData("npm_config_workspace_dir")]
    public void EachVariableNamingPnpmsWorkspace_IsReadInPnpmsOrder(string variable)
    {
        string[] order = ["PNPM_CONFIG_WORKSPACE_DIR", "pnpm_config_workspace_dir", "NPM_CONFIG_WORKSPACE_DIR", "npm_config_workspace_dir"];
        var tree = Directory.CreateDirectory(_temp.Combine("variables")).FullName;

        Directory.CreateDirectory(Path.Combine(tree, "named"));
        Directory.CreateDirectory(Path.Combine(tree, "later"));

        var at = Array.IndexOf(order, variable);
        var variables = order
            .Select((name, index) => (Name: name, Value: index < at ? string.Empty : index == at ? "named" : "later"))
            .ToDictionary(pair => pair.Name, string? (pair) => pair.Value, StringComparer.Ordinal);
        var place = new CommandPlace(tree, tree, _harness.Platform.PlatformKey, _harness.FileSystem, name => variables.GetValueOrDefault(name), () => variables);
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf("pnpm")!, ["pnpm", "install"], out _);

        Assert.Equal(
            Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(Path.Combine(tree, "named"))),
            place.Sought(moved, tree).Workspace?.Found);
    }

    /// <summary>
    /// The workspace pnpm's install seeks is sought along the way the system takes, every link followed
    /// (CommandPlace.Sought): where it reads its words through a link out of the tree - its web leading to another
    /// directory's web, a pnpm-workspace.yaml above that - pnpm finds that one, which no commit holds, so it is untold and
    /// pnpm heavy by its name, though the tree holds a pnpm-workspace.yaml of its own; a tree reached through a link is the
    /// tree it leads to, its workspace found there; a directory its PNPM_CONFIG_WORKSPACE_DIR names that leads out of the
    /// tree lies outside it; and a way that cannot be read is untold, saying what the system said. Red where a link on the
    /// way to where it reads its words, to the tree or to the variable's directory is not followed, or a way that cannot be
    /// read is let through.
    /// </summary>
    [Fact]
    public void TheWorkspacePnpmSeeks_IsSoughtAlongTheWayTheSystemTakes()
    {
        const string Seeks = "in each package of the workspace its nearest pnpm-workspace.yaml above the directory it reads its words in makes, given 'install', and ";
        _temp.WriteFile(Path.Combine("linked", "pnpm-workspace.yaml"), "packages: ['*']\n");
        _temp.WriteFile(Path.Combine("linked", "web", "package.json"), """{ "name": "web" }""");
        _temp.WriteFile(Path.Combine("srv", "pnpm-workspace.yaml"), "packages: ['*']\n");
        _temp.WriteFile(Path.Combine("srv", "web", "package.json"), """{ "name": "web" }""");

        var tree = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine("linked")));
        var srv = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(_temp.Combine("srv")));
        var web = Path.Combine(tree, "web");
        var link = _temp.Combine("tree-link");
        var named = Path.Combine(tree, "ws");
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf("pnpm")!, ["pnpm", "install"], out _);

        CommandPlace At(IFileSystem files, string start, string root, string? variable = null)
            => new(start, root, _harness.Platform.PlatformKey, files, name => name == "PNPM_CONFIG_WORKSPACE_DIR" ? variable : null, () => []);

        var outward = At(new LeadsElsewhere(_harness.FileSystem, web, Path.Combine(srv, "web")), web, tree);

        Assert.Equal(Seeks + $"it reads them in '{web}', outside the tree '{tree}', where no commit tells what it finds", outward.Sought(moved, web).Untold);
        Assert.Equal(new CommandsRun("pnpm", null), HeavyCommands.Read(["pnpm", "install"], outward));
        Assert.Equal(tree, At(new LeadsElsewhere(_harness.FileSystem, link, tree), Path.Combine(link, "web"), link).Sought(moved, Path.Combine(link, "web")).Workspace?.Found);
        Assert.Equal(
            Seeks + $"its PNPM_CONFIG_WORKSPACE_DIR names it '{named}', outside the tree '{tree}', which no commit holds",
            At(new LeadsElsewhere(_harness.FileSystem, named, srv), tree, tree, named).Sought(moved, tree).Untold);
        Assert.Equal(
            Seeks + $"the way from '{web}' to the tree '{tree}' could not be read: '{web}' cannot be read by the test",
            At(new UnreadableWay(_harness.FileSystem, web), web, tree).Sought(moved, web).Untold);
    }

    /// <summary>
    /// The walk to the workspace a command seeks reads the directory its program installs packages into from that
    /// program's own data (ProjectWalk.Installed), none written into the walk: a run of it at the end of where a
    /// command that runs so only in the workspace's own project reads its words is the project above them, so it runs
    /// there alone, and a directory of another name - node_modules, for a program that installs into none - is walked past
    /// to the workspace above. Red where the walk steps past a name of its own.
    /// </summary>
    [Fact]
    public void TheDirectoryAProgramInstallsInto_IsItsWorkspacesOwnData()
    {
        var tree = _temp.Combine("installs");

        _temp.WriteFile(Path.Combine("installs", "pnpm-workspace.yaml"), "packages: ['*']\n");

        var vendored = Directory.CreateDirectory(Path.Combine(tree, "a", "vendor", "vendor")).FullName;
        var installed = Directory.CreateDirectory(Path.Combine(tree, "b", "node_modules")).FullName;
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf("pnpm")!, ["pnpm", "list"], out _);
        var sought = moved.Workspace!;
        var root = Path.TrimEndingDirectorySeparator(_harness.FileSystem.ResolveLinks(tree));

        string? Found(string reads, string? installs)
            => new CommandPlace(reads, tree, _harness.Platform.PlatformKey, _harness.FileSystem, _ => null, () => [])
                .Sought(moved with { Workspace = sought with { Recursion = sought.Recursion with { Project = new ProjectWalk(["pnpm-workspace.yaml"], []) { Installed = installs } } } }, reads)
                .Workspace?.Found;

        Assert.Equal(new[] { null, root, root }, new[] { Found(vendored, "vendor"), Found(vendored, null), Found(installed, null) });
    }

    /// <summary>
    /// The workspace pnpm's install seeks is sought from where it reads its words up to the tree's root and no further,
    /// each directory looked at once (CommandPlace.Sought): its file asked of each directory once, the work linear in the
    /// depth, untold where none holds it, saying so. Red where a directory is looked at again, or the walk passes the
    /// tree's root.
    /// </summary>
    [Fact]
    public void TheWorkspacePnpmSeeks_IsSoughtLookingAtEachDirectoryOnce()
    {
        var moved = ProgramTable.DirectoryOf(ProgramTable.RowOf("pnpm")!, ["pnpm", "install"], out _);

        LinearWork.Holds(
            count =>
            {
                var tree = Directory.CreateDirectory(_temp.Combine($"deep{count}")).FullName;
                var start = Directory.CreateDirectory(Path.Combine([tree, .. Enumerable.Repeat("a", count)])).FullName;
                var files = new AskedFiles(_harness.FileSystem);
                var place = new CommandPlace(start, tree, _harness.Platform.PlatformKey, files, _ => null, () => []);

                return () =>
                {
                    Assert.Equal(
                        "in each package of the workspace its nearest pnpm-workspace.yaml above the directory it reads its words in makes, given 'install', and "
                            + $"no pnpm-workspace.yaml lies at or above '{start}' in the tree '{tree}', so it would look for one above the tree, which no commit holds",
                        place.Sought(moved, start).Untold);
                    Assert.Equal(count + 1, files.Asked.Count);
                    Assert.Equal(count + 1, files.Asked.Distinct(StringComparer.Ordinal).Count());
                    Assert.All(files.Asked, asked => Assert.Equal("pnpm-workspace.yaml", Path.GetFileName(asked)));
                };
            },
            16,
            "the directories from where pnpm reads its words to the tree's root");
    }

    /// <summary>
    /// One check of a command reads the project's package.json once, however many strategies ask whether they serve its
    /// program and however many of its scripts it follows - each script's program asked of every strategy again, and a
    /// program of the project's dependencies yarn runs by its name, which the scripts it runs are read for and each strategy
    /// looks for among them too: the files it reads linear in the files it names, not in the strategies times the scripts.
    /// The next check reads it anew, so a file changed between two is read as it stands. Red with each ask reading the file
    /// again.
    /// </summary>
    [Fact]
    public void OneCheck_ReadsThePackageJsonOnce_HoweverManyStrategiesAndScriptsAskOfIt()
    {
        _temp.WriteFile("package.json", """
            {
              "scripts": {
                "test": "npm run units",
                "units": "npm run lint",
                "lint": "env CI=1 jest --ci"
              }
            }
            """);

        var files = new CountedReads(_harness.FileSystem, "package.json");
        var place = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, files, _ => null, () => []);

        Assert.Equal(new CommandsRun("jest", null), HeavyCommands.Read(["npm", "test"], place));
        Assert.Equal(1, files.Reads);

        _ = HeavyCommands.Of(["npm", "run", "lint"], place);

        Assert.Equal(2, files.Reads);
        Assert.Equal(new CommandsRun("jest", null), HeavyCommands.Read(["yarn", "jest"], place));
        Assert.Equal(3, files.Reads);
    }

    /// <summary>
    /// A program named by its Windows short name is read as the long name the file system holds for it where the command
    /// runs, by the one owner of that reading (<see cref="DssHarness.Core.Agents.Policy.ProgramFiles.LongName"/>): DOTNET~1
    /// that is dotnet.exe builds as dotnet build does. Past a wrapper that hands its command an environment no reading tells
    /// (sudo), the PATH its long name is found on cannot be told: heavy by its spelling; past one that hands on what it is
    /// given (nohup), read as before; and one whose words set its PATH (env), on that one. On a system that gives no short
    /// names, such a word is the name it spells, past sudo too. Red with no long name read, where the short name was refused
    /// and the command heavy by its spelling, where it is read on the line's PATH past sudo or past such an env, or where
    /// Linux is read as giving short names (CommandPlace.LongName).
    /// </summary>
    [Fact]
    public void AProgramNamedByItsWindowsShortName_IsReadAsItsLongName()
    {
        using var bin = new TempDirectory();
        var files = new ShortNamedProgram(Path.Join(bin.Path, "DOTNET~1.exe"), Path.Join(bin.Path, "dotnet.exe"));
        var place = new CommandPlace(_temp.Path, _temp.Path, DssHarness.Core.Platform.PlatformNames.Windows, files, name => name == "PATH" ? bin.Path : null, () => []);

        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["DOTNET~1", "build"], place));
        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["nohup", "DOTNET~1", "--version"], place));
        Assert.Equal(new CommandsRun(ProgramTable.Name("DOTNET~1"), null), HeavyCommands.Read(["sudo", "DOTNET~1", "--version"], place));
        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["env", $"PATH={bin.Path}", "DOTNET~1", "build"], place with { Variable = _ => null }));
        Assert.Equal(new CommandsRun(ProgramTable.Name("DOTNET~1"), null), HeavyCommands.Read(["env", $"PATH={_temp.Path}", "DOTNET~1", "--version"], place));
        Assert.Equal(new CommandsRun(null, null), HeavyCommands.Read(["sudo", "DOTNET~1", "build"], place with { Platform = DssHarness.Core.Platform.PlatformNames.Linux }));
    }

    /// <summary>
    /// A program named by its Windows short name whose file's way cannot be told - its long name asked past a place this
    /// process may not look in - is never heavy by its name as one whose long name is not found: the place is raised as it
    /// came, and its one owner ends the command refused, 13, naming it - never a defect, 70. Red where the place is read
    /// as a long name not found.
    /// </summary>
    [Fact]
    public void AProgramNamedByAShortNameWhoseWayCannotBeTold_EndsTheCommandRefused_NamingThePlace()
    {
        using var bin = new TempDirectory();
        var files = new ShortNamedProgram(Path.Join(bin.Path, "DOTNET~1.exe"), Path.Join(bin.Path, "dotnet.exe"), bin.Path);
        var place = new CommandPlace(_temp.Path, _temp.Path, DssHarness.Core.Platform.PlatformNames.Windows, files, name => name == "PATH" ? bin.Path : null, () => []);

        var untold = Assert.Throws<UntoldPathException>(() => HeavyCommands.Read(["DOTNET~1", "build"], place));
        var meaning = KnownCauses.Meaning(untold);

        Assert.Equal(
            (HarnessExit.Refused, $"Where '{Path.Join(bin.Path, "DOTNET~1.exe")}' leads cannot be told past '{bin.Path}', which {UntoldPast.Why}: a name past it "
                + "may be a link that leads anywhere, so nothing was done through that path; let this user look there, or use a path that does not pass it.", false),
            (meaning.ExitCode, meaning.Message, meaning.Defect));
    }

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
        Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read(["env", "X=1", "dotnet", "test"], place));
    }

    /// <summary>
    /// The reading is one walk over a command's words, however many wrappers stand in it: each wrapper the table reads past -
    /// setsid, stdbuf with its option, nohup, env, env with a pair, xargs within xargs, xargs with its option, timeout with
    /// its duration -
    /// read past through a view of the words, never a copy of the rest, each word looked at once; and the program they run
    /// in the end asked of the recognitions once - the steps it takes linear in the words.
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
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Range(0, count).SelectMany(_ => new[] { "xargs", "-0" }), "dotnet", "build"], place)), 50, "xargs -0");
        LinearWork.Holds(count => () => Assert.Equal(new CommandsRun("dotnet", null), HeavyCommands.Read([.. Enumerable.Range(0, count).SelectMany(_ => new[] { "timeout", "1" }), "dotnet", "build"], place)), 50, "timeout 1");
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
    /// A program whose run lowers its machine's load takes a slot only where one is free at once, never waited for and never
    /// refused: one free is held; a refusal, given back, a machine whose records cannot be read, and an ask that failed of
    /// anything else no defect is - a line of it the output, on a full disk, could not tell - each run it without one,
    /// saying why, a file's failure in its own words and never as a defect (KnownCauses.Words), memory that ran out too, for
    /// what it ends holds this machine's; a defect of this tool's is
    /// raised as it is, never hidden behind a program run; and once its run is stopping nothing is asked at all - what it
    /// would ask may have gone with the run. Each is asked through its keeper as a heavy program's unit that does not wait,
    /// whoever asks it. Red where the keeper's free ask waits, where a failure of the ask keeps the program from running, or
    /// where a defect is said and the program run (UnansweredSlots.FreeSlotAsync).
    /// </summary>
    [Fact]
    public async Task AProgramThatLowersTheLoad_TakesAFreeSlotOrNone_AndAsksNothingOnceItsRunStops()
    {
        var given = 0;
        var asked = new List<UnitAdmission>();
        var said = new List<string>();
        using var free = Admission.Lent(new AdmissionFact(true, 0), () => given++);
        using var stopped = new CancellationTokenSource();

        await stopped.CancelAsync();

        Assert.Same(free, await Keeper(asked, () => Task.FromResult<Admission?>(free)).FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await Keeper(asked, () => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), "every one is held."))).FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await Keeper(asked, () => throw new HarnessException(HarnessExit.CommandFailed, "the machine's records could not be read.")).FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        Assert.Equal("the output is closed.", (await Assert.ThrowsAsync<InvalidOperationException>(() => Keeper(asked, () => throw new InvalidOperationException("the output is closed.")).FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken))).Message);
        Assert.Null(await Keeper(asked, () => throw new IOException("There is not enough space on the disk.")).FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await Keeper(asked, () => throw new OutOfMemoryException()).FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        Assert.Null(await Keeper(asked, () => Task.FromResult<Admission?>(free)).FreeSlotAsync("down", null, said.Add, stopped.Token));

        Assert.Equal(0, given);
        Assert.Equal(Enumerable.Repeat(UnitAdmission.HeavyProgram("down", waits: false), 6), asked);
        Assert.Equal(
            [
                "every one is held",
                "the machine's records could not be read",
                "There is not enough space on the disk",
                KnownCauses.MemoryRanOut.TrimEnd('.'),
                "its run is stopping, and nothing is asked once it is",
            ],
            said);
    }

    /// <summary>
    /// What is heavy only for a place or an environment nobody can tell is no command beside this tool: a script that runs it
    /// past a wrapper that hands npm an environment no reading tells, beside another script heavy for that alone, or after the install pnpm's check is read as
    /// running for want of what tells it or runs in a workspace no tree tells - each this tool alone, so it holds no
    /// slot and is not refused. A program told to run beside it is one, whichever of the two a script before the other runs,
    /// and so is the manager after a script whose words cannot be read, which may run anything. Red where such a command is
    /// read as heavy beside this tool (CommandRead.Heaviest), or the scripts after a heavy one, read or not, go unread
    /// (Reading.Scripts).
    /// </summary>
    [Theory]
    [InlineData("sudo npm run legs", null)]
    [InlineData("time npm run legs", null)]
    [InlineData("pkexec npm run legs", null)]
    [InlineData("npm run beside", null)]
    [InlineData("pnpm run legs", null)]
    [InlineData("sudo pnpm run legs", null)]
    [InlineData("npm run after", "jest")]
    [InlineData("npm run before", "jest")]
    [InlineData("sudo npm run after", "jest")]
    [InlineData("npm run unread", "npm")]
    public void AProgramHeavyForWhatNobodyCanTell_IsNoCommandBesideThisTool(string command, string? heavy)
    {
        Scripts(
        [
            ("legs", "dssharness test"),
            ("preunread", "$RUNNER --ci"), ("unread", "dssharness test"),
            ("prebeside", "sudo npm run lint"), ("beside", "dssharness test"), ("postbeside", "pkexec npm run lint"),
            ("preafter", "jest"), ("after", "dssharness test"),
            ("before", "dssharness test"), ("postbefore", "jest"),
            ("lint", "eslint ."),
        ]);

        var run = HeavyCommands.Read(command.Split(' '), Place(_temp.Path));

        Assert.Equal(new CommandsRun(heavy, "dssharness"), run);
        Assert.Equal((null, heavy is null), (run.Slotted, run.Mixed is null));
    }

    /// <summary>
    /// An install pnpm's check may run before this tool is a command beside it where a value told or its default runs it - the
    /// project's heavy postinstall - and none where what sets the check cannot be told, but where a script told to run runs
    /// that postinstall too, read already as it is. Red where the two are read alike (PackageScripts.FirstWhy,
    /// CommandRead.Untold), or what a script read already runs is left out of what runs it again (Reading.Met).
    /// </summary>
    [Theory]
    [InlineData("pnpm run legs", "dotnet")]
    [InlineData("sudo pnpm run legs", null)]
    [InlineData("sudo pnpm run told", "dotnet")]
    public void AnInstallPnpmMayRunBeforeThisTool_IsACommandBesideIt_WhereItIsToldToRun(string command, string? heavy)
    {
        Scripts([("legs", "dssharness test"), ("told", "dssharness test"), ("posttold", "npm run postinstall"), ("postinstall", "dotnet build")]);

        Assert.Equal(new CommandsRun(heavy, "dssharness"), HeavyCommands.Read(command.Split(' '), Place(_temp.Path)));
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
    /// holds one: never for a light one, nor for one that runs this tool, a project's script that runs it beside a heavy one
    /// among them.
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
        _temp.WriteFile("package.json", """{ "scripts": { "pretest": "dssharness help", "test": "dotnet test" } }""");

        Assert.Equal(new CommandsRun("dotnet test on VSTest", "dssharness"), HeavyCommands.Read(["npm", "test"], Place(_temp.Path)));
        Assert.Null(HeavyCommands.SlotOf(["npm", "test"], Place(_temp.Path), "both", admit));
        Assert.Empty(asked);

        var take = HeavyCommands.SlotOf(["dotnet", "build"], Place(_temp.Path), "compile", admit);

        Assert.NotNull(take);
        Assert.Null(await take(TestContext.Current.CancellationToken));
        Assert.Equal([UnitAdmission.HeavyProgram("compile")], asked);
    }

    /// <summary>
    /// A slot is asked saying why its program is heavy by its name, where the reading says - a project's package.json there
    /// but unread - whether it is waited for or taken free at once by a command that does not wait: the file, and what its
    /// parse said. Red where the reading's why is not carried to the unit asked (HeavyCommands.SlotOf,
    /// UnansweredSlots.FreeSlotOf) or the unit is made without it (UnitAdmission.HeavyProgram).
    /// </summary>
    [Fact]
    public async Task ASlot_IsAskedSayingWhyItsProgramIsHeavyByItsName()
    {
        const string Text = """{ "scripts": """;
        var parse = Assert.ThrowsAny<JsonException>(() => JsonDepth.ParseNode(Text)).Message.TrimEnd('.');
        var why = $"'npm' is heavy by its name, for '{Path.Combine(_temp.Path, "package.json")}' is there but does not read: {parse}";
        var asked = new List<UnitAdmission>();
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit = (unit, _) =>
        {
            asked.Add(unit);
            return Task.FromResult<Admission?>(null);
        };

        _temp.WriteFile("package.json", Text);

        var take = HeavyCommands.SlotOf(["npm", "test"], Place(_temp.Path), "up", admit);
        var free = new UnansweredSlots(admit).FreeSlotOf(["npm", "test"], Place(_temp.Path), "down", _ => { }, TestContext.Current.CancellationToken);

        Assert.Null(await take!(TestContext.Current.CancellationToken));
        Assert.Null(await free!(TestContext.Current.CancellationToken));
        Assert.Equal([UnitAdmission.HeavyProgram("up", why: why), UnitAdmission.HeavyProgram("down", waits: false, why: why)], asked);
        Assert.Equal([why, why], asked.Select(unit => unit.Why));
    }

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// What tells how a program starts its tests, where it leads past a place the walk could not see past, raises that place
    /// - never a tree that could not be read, the program made heavy by its name - for the command to be refused (13).
    /// </summary>
    [Fact]
    public void AStrategysTreeUntoldPastAPlace_IsRaisedNamingIt_NeverHeavyByItsName()
    {
        var global = Path.Combine(_temp.Path, "global.json");
        File.WriteAllText(global, "{}");
        var untold = new UntoldOn(_harness.FileSystem, nameof(IFileSystem.OpenRead), global);
        var place = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, untold, _ => null, () => []);

        var raised = Assert.Throws<UntoldPathException>(() => HeavyCommands.Of(["dotnet", "test"], place));

        Assert.Same(Assert.Single(untold.Raised), raised);
    }

    /// <summary>
    /// A down command whose reading meets a place the walk could not see past - pnpm's prune seeking its workspace, its
    /// pnpm-workspace.yaml past a place it may not look in - still takes a free slot, heavy by its program's name, asked
    /// saying where that place is: never raised, which would leave up what it was to bring down (UnansweredSlots.FreeSlotOf).
    /// Red where the reading's place is let through.
    /// </summary>
    [Fact]
    public async Task ADownCommandWhoseReadingCannotBeTold_TakesAFreeSlotHeavyByItsName()
    {
        var untold = new UntoldOn(_harness.FileSystem, nameof(IFileSystem.FileExists), Path.Combine(_temp.Path, "pnpm-workspace.yaml"));
        var place = new CommandPlace(_temp.Path, _temp.Path, _harness.Platform.PlatformKey, untold, _ => null, () => []);
        var asked = new List<UnitAdmission>();

        var free = Keeper(asked, () => Task.FromResult<Admission?>(null)).FreeSlotOf(["pnpm", "prune"], place, "down", _ => { }, TestContext.Current.CancellationToken);

        Assert.Null(await free!(TestContext.Current.CancellationToken));
        Assert.Equal([UnitAdmission.HeavyProgram("down", waits: false, why: $"'pnpm' is heavy by its name, for where {Assert.Single(untold.Raised).Leads}")], asked);
    }

    /// <summary>
    /// A slot asked where the machine's records lead past a place the walk could not see past raises that place, kept with
    /// its keeper's asks - never a machine whose records could not be read, the program run without a slot and nothing more
    /// said.
    /// </summary>
    [Fact]
    public async Task ASlotAskedPastAnUntoldPlace_IsRaisedNamingIt_NeverRunWithoutOne()
    {
        var said = new List<string>();
        var untold = new UntoldPathException(Path.Combine(_temp.Path, "slots.json"), _temp.Path, UntoldPast.Why);
        var unanswered = new UnansweredSlots((_, _) => throw untold);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => unanswered.FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));

        Assert.Same(untold, raised);
        Assert.Same(untold, unanswered.Place);
        Assert.Empty(said);
    }

    /// <summary>
    /// A slot's ask a program that lowers its machine's load makes, ended by its run's stop raised together with a defect of
    /// this tool's, is no stop of its run's: the defect is raised as it is - the stop beside it, nothing said and the program
    /// not run without a slot - for a defect is never hidden behind a stop (KnownCauses.StoppedWithoutDefect). Red where the
    /// free ask reads a stop beside a defect as its run's stop (UnansweredSlots.FreeSlotAsync).
    /// </summary>
    [Fact]
    public async Task AFreeSlotsAskStoppedBesideADefect_RaisesTheDefect()
    {
        var said = new List<string>();
        using var asking = new CancellationTokenSource();
        var defect = new InvalidOperationException("the slots' table is broken.");
        Exception? met = null;
        var unanswered = new UnansweredSlots((_, _) =>
        {
            asking.Cancel();
            met = KnownCauses.BesideFailure(new OperationCanceledException(asking.Token), defect);
            throw met;
        });

        var raised = await Assert.ThrowsAsync<AggregateException>(() => unanswered.FreeSlotAsync("down", null, said.Add, asking.Token));

        Assert.Same(met, raised);
        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Defect));
        Assert.Empty(said);
    }

    /// <summary>
    /// A slot's ask that met a place the walk could not see past beside something else - a second place, a failure before it, the
    /// run's stop before it - is read by what it holds: the place kept, the first of two, what was raised raised as it came,
    /// nothing run without a slot, and no later ask made, told where that place is. Red where the keeper, or the free ask,
    /// reads what was raised by its type (UnansweredSlots.KeptAsync, UnansweredSlots.FreeSlotAsync, KnownCauses.PlaceAmong).
    /// </summary>
    [Theory]
    [InlineData("a second place")]
    [InlineData("a failure")]
    [InlineData("a stop")]
    public async Task ASlotAskThatMetAPlaceBesideSomethingElse_IsReadByWhatItHolds(string beside)
    {
        var said = new List<string>();
        var asked = 0;
        var untold = new UntoldPathException(Path.Combine(_temp.Path, "slots.json"), _temp.Path, UntoldPast.Why);
        using var stop = new CancellationTokenSource();
        var met = beside switch
        {
            "a second place" => KnownCauses.BesideFailure(untold, new UntoldPathException(Path.Combine(_temp.Path, "room.json"), _temp.Path, UntoldPast.Why)),
            "a failure" => KnownCauses.BesideFailure(new IOException("There is not enough space on the disk."), untold),
            _ => KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), untold),
        };
        var unanswered = new UnansweredSlots((_, _) =>
        {
            asked++;

            if (beside == "a stop")
            {
                stop.Cancel();
            }

            throw met;
        });

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => unanswered.FreeSlotAsync("down", null, said.Add, stop.Token));

        Assert.Same(met, raised);
        Assert.Same(untold, unanswered.Place);
        Assert.Empty(said);
        Assert.Null(await unanswered.FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        Assert.Equal(1, asked);
        Assert.Equal([UnansweredSlots.Said(untold)], said);
    }

    /// <summary>
    /// A slot's ask that ended of two things no place is among runs its program without a slot, told both in their own words:
    /// its run's stop beside a line giving its place back could not tell, a failure beside a failure, and the system's abort of
    /// the ask, a failure of a file's though the run is stopping. Red where the stop is read by the type the two were raised
    /// as, the program never run, where either is said as a defect's, or where the abort is said as the run's stop
    /// (UnansweredSlots.FreeSlotAsync, KnownCauses.Stopped, KnownCauses.EachSaid).
    /// </summary>
    [Theory]
    [InlineData("stop", "its run is stopping, and nothing is asked once it is. Then, met beside it: There is not enough space on the disk")]
    [InlineData("failure", "the machine's records could not be read. Then, met beside it: There is not enough space on the disk")]
    [InlineData("abort", "the system ended the read. Then, met beside it: There is not enough space on the disk")]
    public async Task ASlotAskThatEndedOfTwoThings_RunsItsProgramWithoutOne_SayingBoth(string ended, string words)
    {
        var said = new List<string>();
        using var stop = new CancellationTokenSource();
        var unanswered = new UnansweredSlots((_, _) =>
        {
            if (ended != "failure")
            {
                stop.Cancel();
            }

            Exception first = ended switch
            {
                "stop" => new OperationCanceledException(stop.Token),
                "abort" => new OperationCanceledException("the system ended the read."),
                _ => new HarnessException(HarnessExit.CommandFailed, "the machine's records could not be read."),
            };

            throw KnownCauses.BesideFailure(first, new IOException("There is not enough space on the disk."));
        });

        Assert.Null(await unanswered.FreeSlotAsync("down", null, said.Add, stop.Token));
        Assert.Null(unanswered.Place);
        Assert.Equal([words], said);
    }

    /// <summary>
    /// One leg's slot ask that meets its machine's slot records past a place the walk could not see past raises it, kept with
    /// the leg's asks, and no down command's ask of the same leg after it is made, whichever of its asks met it - an up
    /// command's, or a down command's own: each program after it runs without a slot, told where the place is. Red where a
    /// later ask is still made, or where the place an ask made through the leg's one keeper met is not kept
    /// (UnansweredSlots.FreeSlotAsync, UnansweredSlots.AdmitAsync).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegsSlotAskPastAnUntoldPlace_LeavesEveryLaterDownAskUnmade_TellingWhere(bool byAnUpCommand)
    {
        var said = new List<string>();
        var asked = 0;
        var untold = new UntoldPathException(Path.Combine(_temp.Path, "slots.json"), _temp.Path, UntoldPast.Why);
        var unanswered = new UnansweredSlots((_, _) => { asked++; throw untold; });

        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => byAnUpCommand
                ? unanswered.AdmitAsync(UnitAdmission.HeavyProgram("up"), TestContext.Current.CancellationToken)
                : unanswered.FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken));
        var later = await unanswered.FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken);

        Assert.Same(untold, raised);
        Assert.Same(untold, unanswered.Place);
        Assert.Null(later);
        Assert.Equal(1, asked);
        Assert.Equal([$"this machine's slot records lead past a place this tool cannot see past, so no slot is asked for it: where {untold.Leads}"], said);
    }

    /// <summary>
    /// How many of a leg's shards the machine that dispatched it here lets run is asked through the leg's one keeper of the
    /// place its slot asks meet: the place that machine met holding them is raised as it came and kept, so no down command's
    /// ask of the leg is made after it; a leg whose shards it does not let run is given nothing to ask them by. Red where the
    /// grant is asked apart from the keeper (UnansweredSlots.GrantShards).
    /// </summary>
    [Fact]
    public async Task ALegsShardsGrantPastAnUntoldPlace_IsKeptWithItsSlotAsks()
    {
        var said = new List<string>();
        var asked = 0;
        var untold = new UntoldPathException(Path.Combine(_temp.Path, "slots.json"), _temp.Path, UntoldPast.Why);
        var unanswered = new UnansweredSlots((_, _) => { asked++; return Task.FromResult<Admission?>(null); }, (_, _) => throw untold);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => unanswered.GrantShards!(2, TestContext.Current.CancellationToken));
        var later = await unanswered.FreeSlotAsync("down", null, said.Add, TestContext.Current.CancellationToken);

        Assert.Same(untold, raised);
        Assert.Same(untold, unanswered.Place);
        Assert.Null(later);
        Assert.Equal(0, asked);
        Assert.Equal([UnansweredSlots.Said(untold)], said);
        Assert.Null(new UnansweredSlots((_, _) => Task.FromResult<Admission?>(null)).GrantShards);
    }

    /// <summary>
    /// A command started at <paramref name="start"/>, in the test's tree, with no variable set, as an account whose home holds
    /// nothing, so no settings of the machine the tests run on are read.
    /// </summary>
    private CommandPlace Place(string start)
        => new(start, _temp.Path, _harness.Platform.PlatformKey, _harness.FileSystem, _ => null, () => []) { AccountHome = _temp.Combine("account") };

    /// <summary>The home of an account, which holds nothing, whole as <paramref name="platform"/> spells one: what a place read as that system's is given.</summary>
    private static string Nowhere(string platform) => PlatformNames.Same(platform, PlatformNames.Windows) ? @"C:\nowhere\u" : "/nowhere/u";

    /// <summary>A leg's slot asks whose every ask is added to <paramref name="asked"/>, then answered by <paramref name="answer"/>.</summary>
    private static UnansweredSlots Keeper(List<UnitAdmission> asked, Func<Task<Admission?>> answer)
        => new((unit, _) =>
        {
            asked.Add(unit);
            return answer();
        });

    /// <summary>
    /// <see cref="Place"/>, with pnpm's check of the project's dependencies before its run set off by its variable, so a row
    /// reads the scripts a pnpm command selects alone (RunnerStart.PnpmChecked).
    /// </summary>
    private CommandPlace Unchecked(string start)
        => Place(start) with
        {
            Variable = name => name == "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN" ? "false" : null,
            Variables = () => [new("PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN", "false")],
        };

    /// <summary>The real file system, keeping each path whether a file is there is asked of, in turn.</summary>
    private sealed class AskedFiles(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each path asked, in turn.</summary>
        public List<string> Asked { get; } = [];

        public override bool FileExists(string path)
        {
            Asked.Add(path);
            return base.FileExists(path);
        }
    }

    /// <summary>
    /// The real file system, but that <paramref name="link"/> leads to <paramref name="target"/>, as a link there would,
    /// for every path at it or below it, where the walk of links is asked where one leads.
    /// </summary>
    private sealed class LeadsElsewhere(IFileSystem inner, string link, string target) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => base.ResolveLinks(
                path == link ? target
                : path.StartsWith(link + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? target + path[link.Length..]
                : path);
    }

    /// <summary>The real file system, but that it holds a file at <paramref name="path"/> too, its text <paramref name="text"/>.</summary>
    private sealed class HoldsAlso(IFileSystem inner, string path, string text) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string asked) => asked == path || base.FileExists(asked);

        public override Stream OpenRead(string asked) => asked == path ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : base.OpenRead(asked);
    }

    /// <summary>The real file system, but that each directory at <paramref name="places"/> cannot be listed, though it can be looked at.</summary>
    private sealed class Unlisted(IFileSystem inner, params IReadOnlyCollection<string> places) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path)
            => !places.Contains(path) ? base.EnumerateDirectories(path) : throw new UnauthorizedAccessException($"'{path}' cannot be listed by the test");

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => !places.Contains(path) ? base.EnumerateFiles(path, recursive) : throw new UnauthorizedAccessException($"'{path}' cannot be listed by the test");
    }

    /// <summary>The real file system, but that no directory in <paramref name="place"/> can be listed, though each can be looked at.</summary>
    private sealed class UnlistedIn(IFileSystem inner, string place) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path)
            => Path.GetDirectoryName(path) != place ? base.EnumerateDirectories(path) : throw new UnauthorizedAccessException($"'{path}' cannot be listed by the test");

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => Path.GetDirectoryName(path) != place ? base.EnumerateFiles(path, recursive) : throw new UnauthorizedAccessException($"'{path}' cannot be listed by the test");
    }

    /// <summary>
    /// The real file system, save that below <paramref name="under"/> it finds a name spelt otherwise than the disk holds it
    /// only where <paramref name="folds"/> says so: one that folds case, or one that does not, whatever the machine's does.
    /// </summary>
    private sealed class SpeltBelow(IFileSystem inner, string under, bool folds) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => Held(path) is { } held ? base.KindOf(held) : PathKind.None;

        public override bool DirectoryExists(string path) => Held(path) is { } held && base.DirectoryExists(held);

        /// <summary>The path as the disk holds it; none where this file system holds no such name.</summary>
        private string? Held(string path)
        {
            if (!PathContainment.IsBelow(under, path, StringComparison.Ordinal))
            {
                return path;
            }

            var held = under;

            foreach (var name in Path.GetRelativePath(under, path).Split(Path.DirectorySeparatorChar))
            {
                var names = base.EnumerateDirectories(held).Concat(base.EnumerateFiles(held, recursive: false)).Select(Path.GetFileName).ToList();

                if ((names.Find(one => string.Equals(one, name, StringComparison.Ordinal))
                    ?? (folds ? names.Find(one => string.Equals(one, name, StringComparison.OrdinalIgnoreCase)) : null)) is not { } spelt)
                {
                    return null;
                }

                held = Path.Combine(held, spelt);
            }

            return held;
        }
    }

    /// <summary>The real file system, but that what is at <paramref name="place"/> cannot be looked at.</summary>
    private sealed class Unlooked(IFileSystem inner, string place) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => path != place && base.DirectoryExists(path);

        public override PathKind KindOf(string path) => path != place ? base.KindOf(path) : throw new UnauthorizedAccessException($"'{path}' cannot be looked at by the test");
    }

    /// <summary>
    /// The real file system, but that the directory at <paramref name="link"/> stands as a link whose way leads past a place
    /// that cannot be told: a look at its name says a link, a look through it none, and a walk of it raises that place.
    /// </summary>
    private sealed class LinkPastAnUntoldPlace(IFileSystem inner, string link) : PassThroughFileSystem(inner)
    {
        public override bool DirectoryExists(string path) => path != link && base.DirectoryExists(path);

        public override PathKind KindOf(string path) => path != link ? base.KindOf(path) : PathKind.Link;

        public override bool IsLink(string path) => path == link || base.IsLink(path);

        public override string ResolveLinks(string path)
            => path != link ? base.ResolveLinks(path) : throw new UntoldPathException(path, Path.Combine(Path.GetDirectoryName(path)!, "held"), "this process may not look inside it");
    }

    /// <summary>The real file system, but that where <paramref name="way"/> leads cannot be read.</summary>
    private sealed class UnreadableWay(IFileSystem inner, string way) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => path == way ? throw new IOException($"'{path}' cannot be read by the test") : base.ResolveLinks(path);
    }

    /// <summary>The real file system, but that every file named <paramref name="name"/> cannot be read.</summary>
    private sealed class Unreadable(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => Path.GetFileName(path) == name ? throw new IOException($"'{path}' cannot be read by the test") : base.OpenRead(path);
    }
}
