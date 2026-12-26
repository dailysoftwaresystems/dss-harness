using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>run_program hands the program exactly its words - one that is empty, that holds a space, a quote, a wildcard, a variable or a pipe among them - and answers its exit code and its output.</summary>
    [Fact]
    public async Task RunProgram_AProgram_IsRunWithExactlyItsWords()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("show");
        var runtime = Open(legs: Programs(), processes: runner);
        string[] words = ["one two", string.Empty, "a\"b", "*.txt", "$HOME", "%PATH%", "|", "&&"];

        Assert.Equal(
            (true, "exit 0:\n" + string.Join('\n', words.Select(word => $"[{word}]"))),
            Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", words))));

        var started = Assert.Single(runner.Started);
        Assert.Equal((program, _worktree), (started.FileName, started.WorkingDirectory));
        Assert.True(started.Contained);
    }

    /// <summary>A program outside the repository is run - by its path here, this machine's own dotnet - and its output is the answer's.</summary>
    [Fact]
    public async Task RunProgram_AProgramOutsideTheRepository_IsRun()
    {
        var (ok, text) = Said(await Call(Open(legs: Programs()), AgentProgramCalls.ToolName, ("program", TestHost.DotnetExecutable), ("args", new[] { "--version" })));

        Assert.True(ok, text);
        Assert.Matches(@"\Aexit 0:\n\d+\.\d+\.\d+\S*\z", text);
    }

    /// <summary>The program's exit code is carried, and one other than 0 fails the call; one that prints nothing says so.</summary>
    [Fact]
    public async Task RunProgram_TheExitCode_IsCarried()
    {
        var program = AProgram("fails");

        Assert.Equal(
            (false, "exit 3:\nout\nerr"),
            Sorted(Said(await Call(Open(legs: Programs(), processes: new AsAChild(_harness.ProcessRunner, "say-and-exit")), AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "out", "err", "3" })))));
        Assert.Equal(
            (true, "exit 0; it printed nothing"),
            Said(await Call(Open(legs: Programs(), processes: new AsAChild(_harness.ProcessRunner, "echo-args")), AgentProgramCalls.ToolName, ("program", program))));

        // The two streams reach the log in the order the machine hands them over.
        static (bool Ok, string Text) Sorted((bool Ok, string Text) said) => (said.Ok, said.Text.Replace("err\nout", "out\nerr", StringComparison.Ordinal));
    }

    /// <summary>
    /// An argument that is a path leading outside the agent's roots is refused naming the bound, nothing started: whole,
    /// climbing, after an option's '=', glued to a short option, after an '@', and as a file: address; one inside, an address
    /// of the web and a word that is no path are not.
    /// </summary>
    [Fact]
    public async Task RunProgram_AnArgumentsPathOutsideTheBounds_IsRefused()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("show");
        var runtime = Open(legs: Programs(), processes: runner);
        var outside = Path.Combine(Path.GetPathRoot(_worktree)!, "elsewhere", "secret.txt");
        Directory.CreateDirectory(Path.Combine(_worktree, "src"));

        foreach (var argument in new[] { outside, "../../elsewhere", "..", $"--config={outside}", $"-I{outside}", $"@{outside}", new Uri(outside).AbsoluteUri })
        {
            var (ok, text) = Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { argument })));

            Assert.False(ok, argument);
            Assert.StartsWith($"the argument '{argument}' names a path your call may not reach: ", text, StringComparison.Ordinal);
            Assert.EndsWith("; keep scripts and outputs under .temp/", text, StringComparison.Ordinal);
        }

        Assert.Empty(runner.Started);
        Assert.Equal(7, _events.All.OfType<PermissionDenied>().Count());
        Assert.Equal(
            (true, "exit 0:\n[src/new.txt]\n[https://example.com/a]\n[--name=value]\n[-v]"),
            Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "src/new.txt", "https://example.com/a", "--name=value", "-v" }))));
    }

    /// <summary>A shell is refused by the rule, recorded as every denial is, and nothing is started.</summary>
    [Fact]
    public async Task RunProgram_AShell_IsRefusedAndRecorded()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");

        Assert.Equal(
            (false, "'bash' is a shell, and no agent's call runs one: name the program it would run, with its arguments"),
            Said(await Call(Open(legs: Programs(), processes: runner), AgentProgramCalls.ToolName, ("program", "bash"), ("args", new[] { "-c", "ls" }))));

        var denied = Assert.Single(_events.All.OfType<PermissionDenied>());
        Assert.Equal((AgentProgramCalls.ToolName, "bash -c ls", AgentProgramRule.Rule), (denied.Tool, denied.Subject, denied.Rule));
        Assert.Empty(runner.Started);
    }

    /// <summary>
    /// out takes the program's output whole and the answer names the file, one git does not track written over; a file git
    /// tracks, a directory and a place outside the agent's roots are refused before anything is started.
    /// </summary>
    [Fact]
    public async Task RunProgram_Out_IsWrittenAndNamed_AndNeverOverATrackedFile()
    {
        Write("kept.txt", "kept\n");
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        await _harness.RunGitAsync(_worktree, ["add", "kept.txt"], Token);
        Write(".temp/old.txt", "old\n");

        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("show");
        var runtime = Open(legs: Programs(), processes: runner);
        Task<AgentToolCallResult> Into(string file) => Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "a", "b" }), ("out", file));

        Assert.Equal((true, "exit 0; its output is in '.temp/new/found.txt'"), Said(await Into(".temp/new/found.txt")));
        Assert.Equal("[a]\n[b]\n", File.ReadAllText(Path.Combine(_worktree, ".temp", "new", "found.txt")));
        Assert.Equal((true, "exit 0; its output is in '.temp/old.txt'"), Said(await Into(".temp/old.txt")));
        Assert.Equal("[a]\n[b]\n", File.ReadAllText(Path.Combine(_worktree, ".temp", "old.txt")));

        var before = runner.Started.Count;
        Assert.Equal((false, "out 'kept.txt' is a file git tracks, which a program's output never replaces: name another, such as one under .temp/"), Said(await Into("kept.txt")));
        Assert.Equal((false, "out '.temp' is a directory: name a file"), Said(await Into(".temp")));
        Assert.False((await Into("../outside.txt")).Ok);
        Assert.Equal((before, "kept\n"), (runner.Started.Count, File.ReadAllText(Path.Combine(_worktree, "kept.txt"))));
    }

    /// <summary>
    /// run_programs runs each in turn until one exits other than 0: the answer says each one's code and that each after it
    /// was not run, then what each that ran printed; a refused one stops the list as well.
    /// </summary>
    [Fact]
    public async Task RunPrograms_AFailingProgram_StopsTheRest()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "say-and-exit");
        var program = AProgram("say");
        var runtime = Open(legs: Programs(), processes: runner);
        JsonObject One(string named, params string[] words) => new() { ["program"] = named, ["args"] = new JsonArray([.. words.Select(word => (JsonNode)word)]) };

        var (ok, text) = Said(await Call(runtime, AgentProgramCalls.ListToolName, ("programs", new[] { One(program, "first", "", "0"), One(program, "second", "", "4"), One(program, "third", "", "0") })));

        Assert.False(ok);
        Assert.StartsWith($"1. {program}: exit 0\n2. {program}: exit 4\n3. {program}: not run\nWhat each printed:\n1. {program}:\n", text, StringComparison.Ordinal);
        Assert.Contains("first", text, StringComparison.Ordinal);
        Assert.Contains("second", text, StringComparison.Ordinal);
        Assert.DoesNotContain("third", text, StringComparison.Ordinal);
        Assert.Equal(2, runner.Started.Count);

        Assert.Equal(
            (false, $"1. bash: refused, 'bash' is a shell, and no agent's call runs one: name the program it would run, with its arguments\n2. {program}: not run"),
            Said(await Call(runtime, AgentProgramCalls.ListToolName, "call_2", ("programs", new[] { One("bash"), One(program, "x", "", "0") }))));
        Assert.Equal(2, runner.Started.Count);
        Assert.Equal(AgentProgramCalls.ListToolName, Assert.Single(_events.All.OfType<PermissionDenied>()).Tool);
    }

    /// <summary>
    /// With no isolation on the machine, required refuses every program; preferred runs one of an agent that writes its tree
    /// and refuses one of an agent that does not, for nothing would hold it to that, and one this tool does not know that the agent's tree does not hold.
    /// </summary>
    [Fact]
    public async Task RunProgram_WithNoIsolation_IsRefusedUnderRequired_AndWhereTheAgentDoesNotWriteItsTree()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("python");
        HarnessConfig Mode(string mode) => new() { AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        async Task<(bool Ok, string Text)> Run(string mode, bool writes, string? other = null) => Said(await Call(
            Open(legs: Programs(writes, TestIsolation.UnavailableToExecutions("this machine has none", "install one"), Mode(mode)), processes: runner),
            AgentProgramCalls.ToolName,
            ("program", other ?? program)));

        var required = await Run("required", writes: true);
        Assert.False(required.Ok);
        Assert.StartsWith($"'{program}' is refused: agentPolicy.isolation is \"required\" and this machine has none, ", required.Text, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was run", required.Text, StringComparison.Ordinal);

        Assert.Equal(
            (false, $"'{program}' is refused: this step does not write '{_worktree}', or writes named paths of it alone, and this machine has no isolation to hold a program to that (this machine has none). Nothing was run"),
            await Run("preferred", writes: false));
        Assert.Empty(runner.Started);
        Assert.Equal((true, "exit 0; it printed nothing"), await Run("preferred", writes: true));
        Assert.Single(runner.Started);

        // One the agent's tree holds is its own work, as a script a known program runs is; one elsewhere this tool does not know is held by nothing.
        var built = AProgram("show");
        Assert.True((await Run("preferred", writes: true, built)).Ok);
        Assert.Equal(2, runner.Started.Count);

        var unknown = Path.Combine(Directory.CreateDirectory(Path.Combine(_main, "elsewhere")).FullName, Path.GetFileName(built));
        File.Copy(built, unknown);
        Assert.Equal(
            (false, $"'{unknown}' is refused: it is no program this tool knows, which may start any other, and this machine has no isolation to hold it (this machine has none). "
                + "A program your tree holds, a language's own (python, node), a compiler, a build or test tool (dotnet, cargo, go, pytest) and a linter run here, and any other where a runner of config.json starts it (run_runner). Nothing was run"),
            await Run("preferred", writes: true, unknown));
        Assert.Equal(2, runner.Started.Count);
    }

    /// <summary>
    /// A file fetched from the web is refused as the program, by its own path and through a link, and as the script an
    /// interpreter runs, nothing started; given as data it reaches the program.
    /// </summary>
    [Fact]
    public async Task RunProgram_AFetchedFile_IsNeverRun_AndIsGivenAsData()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("python");
        var kept = Path.Combine(Directory.CreateDirectory(Fetching().Downloads!.Directory).FullName, Path.GetFileName(program));
        File.Copy(program, kept);
        var led = Path.Combine(_worktree, "led");
        TestLinks.DirectoryLink(led, Path.GetDirectoryName(kept)!);
        var runtime = Open(workspace: Fetching(), legs: Programs(), processes: runner);

        foreach (var (named, words) in new (string, string[])[] { (kept, []), (Path.Combine(led, Path.GetFileName(kept)), []), (program, [kept]), (program, ["-W", "ignore", kept, "x"]) })
        {
            var (ok, text) = Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", named), ("args", words)));

            Assert.False(ok);
            Assert.Contains("which was fetched from the web and is data, never run", text, StringComparison.Ordinal);
        }

        Assert.Empty(runner.Started);
        File.WriteAllText(Path.Combine(_worktree, "tools", "read.py"), "\n");
        Assert.Equal((true, $"exit 0:\n[tools/read.py]\n[{kept}]"), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "tools/read.py", kept }))));
    }

    /// <summary>
    /// A path an argument hides is judged as the system opens it: past an address' scheme that is a directory's name, a
    /// file: address by any number of slashes, and on Windows a file's stream, a drive's own directory and a wildcard's
    /// directory; code that holds a separator is none.
    /// </summary>
    [Fact]
    public async Task RunProgram_AnArgumentThatHidesAPath_IsRefused()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("show");
        var runtime = Open(legs: Programs(), processes: runner);
        const string Up = "../../../../../../../../../../../../elsewhere/secret";
        List<string> hidden = ["*/../../../../../../../../../../../../elsewhere/secret", $".temp/://{Up}", $"https://x/{Up}", $"--url=https://x/{Up}", "file:/elsewhere/secret", "file:///elsewhere/secret", "--from=file:/elsewhere/secret", "x,file://localhost/elsewhere/secret"];

        if (OperatingSystem.IsWindows())
        {
            hidden.AddRange([@"..\..\..\..\..\..\..\..\..\..\..\elsewhere\secret::$DATA", @"D:..\..\secret.txt", @"C:secret\x", @"..\..\..\..\..\..\..\..\..\..\..\elsewhere\*.txt", @"a""b\..\..\..\..\..\..\..\..\..\..\..\..\elsewhere", "file://attacker.example/s/x"]);
        }

        foreach (var argument in hidden)
        {
            var (ok, text) = Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { argument })));

            Assert.False(ok, argument);
            Assert.StartsWith($"the argument '{argument}' names a path your call may not reach: ", text, StringComparison.Ordinal);
        }

        Assert.Empty(runner.Started);

        // After a link, .. is the directory above where the link leads, but on Windows, which takes the link's name off the text.
        var far = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_main)!, "far", "docs")).FullName;
        TestLinks.DirectoryLink(Path.Combine(_worktree, "led"), far);
        Assert.Equal(OperatingSystem.IsWindows(), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "led/../secret" }))).Ok);

        string[] none = ["https://example.com/a?b=c/d", "--index-url=https://example.com/simple", "print(\"a/b\" if 1 < 2 else 3)", "s:a/b:", "src/*.cs", "file:src/x.txt"];

        // A drive's letter and a ':' name a place relative to that drive on Windows, so sed's script takes another separator there.
        none = OperatingSystem.IsWindows() ? [.. none.Where(word => word != "s:a/b:")] : none;
        Assert.Equal((true, "exit 0:\n" + string.Join('\n', none.Select(word => $"[{word}]"))), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", none))));
    }

    /// <summary>
    /// Where no isolation holds them, npm is started with its packages' hooks turned off and the answer says what that may
    /// lack, and composer is given the words that do it; bun, which nothing keeps from them, is refused. Inside one the hooks are left as they are.
    /// </summary>
    [Fact]
    public async Task RunProgram_KeepsAPackageManagerFromItsHooks_WhereNoIsolationHoldsThem()
    {
        const string Kept = "exit 0; no script of a package was run, for this machine has no isolation to hold one: a package that builds or fetches a part of itself as it is installed lacks it";
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Isolation = "preferred" } };
        await File.WriteAllTextAsync(Path.Combine(_worktree, "package.json"), """{ "name": "npm", "version": "11.0.0" }""", Token);
        async Task<(bool Ok, string Text)> Run(string program, TestIsolation isolation)
        {
            var file = AProgram(program);
            await File.AppendAllTextAsync(file, "\nclass Composer extends PartialComposer\n{\npublic const VERSION = '2.9.5';\n", Token);

            return Said(await Call(Open(legs: Programs(isolation: isolation, config: config), processes: runner), AgentProgramCalls.ToolName, ("program", file), ("args", new[] { "install" })));
        }

        Assert.Equal(
            (true, Kept + ":\n[install]"),
            await Run("npm", new TestIsolation()));
        Assert.Equal(
            ("true", "git", "man", "false"),
            (runner.Started[0].Environment["npm_config_ignore_scripts"], runner.Started[0].Environment["npm_config_git"], runner.Started[0].Environment["npm_config_viewer"], runner.Started[0].Environment["npm_config_browser"]));
        Assert.Equal(("false", "user"), (runner.Started[0].Environment["npm_config_global"], runner.Started[0].Environment["npm_config_location"]));
        Assert.Equal(
            (".", "null"),
            (runner.Started[0].Environment["npm_config_pack_destination"], runner.Started[0].Environment["npm_config_workspaces"]));

        // The person's own cache and logs are kept, by either spelling.
        string? Persons(string name, string other) => new[] { name, other }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(own => own is { Length: > 0 });
        Assert.Equal(
            (Persons("npm_config_cache", "NPM_CONFIG_CACHE") ?? AgentProgramStarts.HooksOff["npm_config_cache"], Persons("npm_config_logs_dir", "NPM_CONFIG_LOGS_DIR") ?? AgentProgramStarts.HooksOff["npm_config_logs_dir"]),
            (runner.Started[0].Environment["npm_config_cache"], runner.Started[0].Environment["npm_config_logs_dir"]));
        Assert.Equal((true, "exit 0:\n[install]"), await Run("npm", TestIsolation.Under(new PassThroughMechanism())));
        Assert.False(runner.Started[1].Environment.ContainsKey("npm_config_ignore_scripts"));

        Assert.Equal((true, Kept + " (--no-scripts --no-plugins, which this tool gave it):\n[install]\n[--no-scripts]\n[--no-plugins]"), await Run("composer", new TestIsolation()));
        Assert.False(runner.Started[2].Environment.ContainsKey("npm_config_ignore_scripts"));
        Assert.Equal("composer.json", runner.Started[2].Environment["COMPOSER"]);
        Assert.Equal((true, "exit 0:\n[install]"), await Run("composer", TestIsolation.Under(new PassThroughMechanism())));

        await File.WriteAllTextAsync(Path.Combine(_worktree, "a.ts"), "\n", Token);
        async Task<string> Runtime(string runtime, TestIsolation isolation, params string[] words)
            => Said(await Call(Open(legs: Programs(isolation: isolation, config: config), processes: runner), AgentProgramCalls.ToolName, ("program", AProgram(runtime)), ("args", words))).Text;
        string Fetched(string runtime, string word) => $"exit 0; {runtime} fetched nothing a script imports, for this machine has no isolation to hold it: what is not there yet is missing ({word}, which this tool gave it):\n";

        Assert.Equal(Fetched("bun", "--no-install") + "[--no-install]\n[a.ts]\n[-x]", await Runtime("bun", new TestIsolation(), "a.ts", "-x"));
        Assert.Equal(Fetched("bun", "--no-install") + "[--no-install]\n[test]", await Runtime("bun", new TestIsolation(), "test"));
        Assert.Equal(Fetched("deno", "--cached-only") + "[run]\n[--cached-only]\n[-A]\n[a.ts]", await Runtime("deno", new TestIsolation(), "run", "-A", "a.ts"));
        Assert.Equal(Fetched("deno", "--cached-only") + "[--cached-only]\n[a.ts]", await Runtime("deno", new TestIsolation(), "a.ts"));
        Assert.Equal("exit 0:\n[a.ts]", await Runtime("bun", TestIsolation.Under(new PassThroughMechanism()), "a.ts"));

        var (ran, text) = await Run("bun", new TestIsolation());
        Assert.False(ran);
        Assert.EndsWith(
            "is refused: it may run scripts of the packages it installs, which a shell reads, and nothing it can be told is proven to keep it from them, and this machine has no isolation, in which it would run (the test asked none). Nothing was run",
            text,
            StringComparison.Ordinal);
        Assert.Equal(9, runner.Started.Count);
    }

    /// <summary>
    /// A program runs inside the isolation decided for it; what it left that git outside would go on with fails the call,
    /// saying it; and one that builds or runs tests takes a slot of the machine for its run - refused one, it is not started -
    /// where one that does neither takes none.
    /// </summary>
    [Fact]
    public async Task RunProgram_RunsInsideItsIsolation_AndAHeavyOneTakesASlot()
    {
        var mechanism = new PassThroughMechanism();
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var asked = new List<string>();
        var legs = Programs(isolation: TestIsolation.Under(mechanism, () => "it left a merge half done."));
        var runtime = Open(
            legs: legs with
            {
                Programs = legs.Programs! with
                {
                    TakeSlot = (start, _, _, _) =>
                    {
                        asked.Add(start);
                        throw new HarnessException(HarnessExit.Refused, "no slot came free");
                    },
                },
            },
            processes: runner);

        Assert.Equal((false, "exit 0; it printed nothing; it left a merge half done"), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", AProgram("show")))));
        Assert.Same(mechanism, Assert.Single(runner.Started).Isolation!.Mechanism);
        Assert.Empty(asked);

        var program = AProgram("ctest");
        Assert.Equal((false, $"'{program}' was not started: no slot came free"), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program))));
        Assert.Equal([_worktree], asked);
        Assert.Single(runner.Started);
    }

    /// <summary>
    /// Inside this machine's own isolation, for real, a program of an agent that writes its tree writes there, and one of an
    /// agent that does not finds the tree read-only: its write fails, and nothing is made.
    /// </summary>
    [Fact]
    public async Task RunProgram_InsideThisMachinesIsolation_WritesTheTreeOnlyWhereTheAgentDoes()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        _ = await RealIsolation.ProvedAsync(platform, temp.Path, system: true, "every system has one", "isolation");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var isolation = RealIsolation.Isolation(platform, launch.Kit.Harness.GitClient, launch.Kit.Harness.FileSystem, home.Path);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var permissions = DssHarness.Core.Platform.FilePermissionsFactory.Create();

        async Task<(bool Ok, string Text)> Run(bool writes, string id) => Said(await Call(
            Open(
                working: launch.Worktree,
                processes: new AsAChild(RealIsolation.Runner(), "write-file"),
                legs: new AgentLegs
                {
                    Programs = new AgentPrograms(
                        launch.Worktree,
                        writes,
                        [launch.Kit.Main, launch.Worktree],
                        token => isolation.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, launch.Kit.Main, launch.Worktree, writes ? [launch.Worktree] : []), launch.Kit.Main, token),
                        permissions.IsExecutable),
                }),
            AgentProgramCalls.ToolName,
            id,
            ("program", TestHost.DotnetExecutable),
            ("args", new[] { $"{id}/made.txt", "made" })));

        var (denied, why) = await Run(writes: false, "denied");
        Assert.False(denied, why);
        Assert.StartsWith("exit ", why, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(launch.Worktree, "denied")));

        Assert.Equal((true, "exit 0; it printed nothing"), await Run(writes: true, "written"));
        Assert.Equal("made", File.ReadAllText(Path.Combine(launch.Worktree, "written", "made.txt")));
    }

    /// <summary>A program whose words hold a secret of the run's is refused, the secret in neither its answer nor its record.</summary>
    [Fact]
    public async Task RunProgram_WordsThatHoldASecret_AreRefused()
    {
        const string Secret = "s3cr3t-value-of-the-run";
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var runtime = Open(legs: Programs(), processes: runner, mask: new Masking(Secret));

        Assert.Equal(
            (false, "the call holds a secret of this run's, which a program's command line never carries"),
            Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", AProgram("show")), ("args", new[] { Secret }))));
        Assert.DoesNotContain(Secret, Assert.Single(_events.All.OfType<PermissionDenied>()).Subject, StringComparison.Ordinal);
        Assert.Empty(runner.Started);
    }

    /// <summary>A side-task's program holds the main tree's lock while it runs, and lets it go once it has ended.</summary>
    [Fact]
    public async Task RunProgram_ASideTasks_HoldsTheMainTreeWhileItRuns()
    {
        var held = new List<bool>();
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args") { Starting = () => held.Add(Held()) };
        var runtime = Open(legs: Programs(), processes: runner, sideTask: true);

        Assert.True((await Call(runtime, AgentProgramCalls.ToolName, ("program", AProgram("show")))).Ok);
        held.Add(Held());
        Assert.Equal([true, false], held);

        bool Held()
        {
            using var hold = DssHarness.Core.Platform.MachineWideMutex.TryHold(DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(_worktree), "a test as the engine");

            return hold is null;
        }
    }

    /// <summary>
    /// On Windows this machine's npm is started as its Node.js with npm's own script, asked of npm first, and the script of an installed program with what its batch file puts before
    /// <c>NODE_PATH</c>: no batch file is started, and each word, one cmd.exe would read among them, reaches the script as given.
    /// </summary>
    [Fact]
    public async Task RunProgram_OnWindows_StartsNodeWithTheScriptOfABatchFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a batch file through cmd.exe; no other system does.");
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).Where(Path.IsPathFullyQualified).ToList();
        var nodes = directories.FirstOrDefault(each => File.Exists(Path.Combine(each, "npm.cmd")));
        Assert.SkipWhen(nodes is null || !File.Exists(Path.Combine(nodes, "node.exe")) || directories.Any(each => File.Exists(Path.Combine(each, "npm.exe"))), "This machine has no npm.cmd beside its Node.js on its PATH.");
        var script = Path.Combine(Directory.CreateDirectory(Path.Combine(_worktree, "node_modules", "eslint", "bin")).FullName, "eslint.js");
        await File.WriteAllTextAsync(script, "1\n", Token);
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(_worktree, "node_modules", ".bin")).FullName, "eslint.cmd"), NodeShimsTests.ByPnpm(@"..\eslint\bin\eslint.js", @"C:\m"), Token);
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        async Task<(bool Ok, string Text)> Run(string program, params string[] words)
            => Said(await Call(Open(legs: Programs(), processes: runner), AgentProgramCalls.ToolName, ("program", program), ("args", words)));

        // The double answers npm's question with no directory, so the npm beside is the one started.
        var node = Path.Combine(nodes, "node.exe");
        var cli = Path.Combine(nodes, "node_modules", "npm", "bin", "npm-cli.js");
        Assert.Equal((true, $"exit 0:\n[{cli}]\n[install]"), await Run("npm", "install"));
        Assert.Equal([node, node], runner.Started.Select(each => each.FileName));
        Assert.Equal([Path.Combine(nodes, "node_modules", "npm", "bin", "npm-prefix.js")], runner.Started[0].Arguments);

        Assert.Equal((true, $"exit 0:\n[{script}]\n[a&b]\n[%PATH%]\n[\"c\"]"), await Run("node_modules/.bin/eslint", "a&b", "%PATH%", "\"c\""));
        Assert.Equal((node, Environment.GetEnvironmentVariable("NODE_PATH") is { Length: > 0 } before ? @"C:\m;" + before : @"C:\m"), (runner.Started[2].FileName, runner.Started[2].Environment["NODE_PATH"]));
    }

    /// <summary>The place an agent of a run works in, whose downloads are kept in the main checkout, beside its worktree.</summary>
    private AgentWorkspace Fetching() => new(_worktree, _worktree, _main, [], _worktree, _worktree) { Downloads = DssHarness.Core.Repository.RunDownloads.OfRun(_main, "r1", new DateTimeOffset(2026, 12, 25, 2, 0, 0, TimeSpan.Zero)) };

    /// <summary>What a run gives its programs: the worktree, written unless said, under the test's isolation - none asked unless given.</summary>
    private AgentLegs Programs(bool writes = true, TestIsolation? isolation = null, HarnessConfig? config = null)
    {
        var decides = isolation ?? TestIsolation.Under(new PassThroughMechanism());
        var permissions = DssHarness.Core.Platform.FilePermissionsFactory.Create();
        config ??= new HarnessConfig();

        return new AgentLegs
        {
            Programs = new AgentPrograms(
                _worktree,
                writes,
                [_main, _worktree],
                token => decides.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, _main, _worktree, writes ? [_worktree] : []), _main, token),
                permissions.IsExecutable),
        };
    }

    /// <summary>A file of this system's own form in the agent's tree, by its whole path, which <see cref="AsAChild"/> runs a child in the place of.</summary>
    private string AProgram(string name)
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(_worktree, "tools")).FullName, OperatingSystem.IsWindows() ? name + ".exe" : name);
        File.WriteAllBytes(file, [0x7F, (byte)'E', (byte)'L', (byte)'F', 0]);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return file;
    }

    /// <summary>
    /// Runs each program of the agent's tree as this test assembly's child in <paramref name="mode"/>, given the very words the
    /// program was, and every other - git's - as it is asked; what was asked of it kept.
    /// </summary>
    private sealed class AsAChild(IProcessRunner inner, string mode) : IProcessRunner
    {
        public List<ProcessRequest> Started { get; } = [];

        public Action? Starting { get; init; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started.Add(request);
            Starting?.Invoke();

            return inner.RunAsync(
                request with
                {
                    FileName = TestHost.DotnetExecutable,
                    Arguments = ["exec", TestHost.AssemblyPath, .. request.Arguments],
                    Environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal) { [TestHost.ChildModeVariable] = mode },
                },
                cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
