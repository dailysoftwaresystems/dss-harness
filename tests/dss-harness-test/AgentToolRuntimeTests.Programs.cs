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

    /// <summary>
    /// A program that waits is told from one that works, on every system: after four minutes the call says when it last wrote
    /// and what the processors gave it and all it started since, and wait_call with end ends it and gives what it wrote. Red
    /// where a call holds its agent for as long as the program waits.
    /// </summary>
    [Fact]
    public async Task RunProgram_OneThatWaits_IsToldSo_AndEndedWhereItIsAsked()
    {
        var clock = new TimerClock([AgentToolRuntime.AnswersWithin]);
        await using var runtime = Open(clock: clock, legs: Programs(), processes: new AsAChild(_harness.ProcessRunner, "say-pid-and-sleep"));

        var asked = Call(runtime, AgentProgramCalls.ToolName, "p1", ("program", AProgram("waits")), ("args", new[] { "600000" }));
        await TestWaits.UntilAsync(() => Directory.Exists(_step) && Directory.EnumerateFiles(_step, "*", SearchOption.AllDirectories).Any(file => file.EndsWith(AgentCallRecords.PhaseLogExtension, StringComparison.Ordinal) && Written(file).Contains("pid=", StringComparison.Ordinal)), Token, asked, () => "the program wrote nothing");
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);
        var first = await asked.WaitAsync(TestBound.Hang, Token);

        Assert.True(first.GoesOn, first.Text);
        Assert.Matches(@"\Arun_program still runs, 4m00s in: agent run_program; it wrote its last line 4m00s ago, and it used \d+\.\d s of the processor in the last 4m00s", first.Text);

        var waited = Call(runtime, AgentTools.WaitCall, "w1", ("id", "p1"));
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);

        Assert.Contains("it used 0.0 s of the processor in the last 4m00s: it waits for something", (await waited.WaitAsync(TestBound.Hang, Token)).Text, StringComparison.Ordinal);

        var ended = await Call(runtime, AgentTools.WaitCall, "w2", ("id", "p1"), (AgentToolRuntime.EndMember, true)).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((false, "p1"), (ended.Ok, ended.AnswerOf?.Id));
        Assert.Matches(@"\Aended as you asked, .* in, having used \d+\.\d s of the processor:\npid=\d+", ended.Text);

        static string Written(string file)
        {
            using var read = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return read.ReadToEnd();
        }
    }

    /// <summary>
    /// The two tools tell the agent beforehand what a program may write of its tree and where its temporary files go, by what this step's programs are given: the tree, or the scratch of it alone. An agent that is not told makes a
    /// temporary folder in the tree, which Python on Windows tries without end.
    /// </summary>
    [Theory]
    [InlineData(true, "A program may write your tree; its temporary files go where its language puts them by itself, or below .temp/.")]
    [InlineData(false, "Of your tree a program writes .temp/ alone and only reads the rest, whatever your other tools may write")]
    public void RunProgram_SaysBeforehandWhatAProgramMayWrite(bool writes, string said)
    {
        var tools = AgentTools.Offered(
            PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], []),
            new AgentToolOffer { Programs = true, ProgramsWriteTree = writes });

        Assert.All([AgentProgramCalls.ToolName, AgentProgramCalls.ListToolName], name => Assert.Contains(said, Assert.Single(tools, tool => tool.Name == name).Description, StringComparison.Ordinal));
        Assert.Equal(writes, new AgentToolOffer { ProgramsWriteTree = Programs(writes: writes).Programs!.WritesTree }.ProgramsWriteTree);
    }

    /// <summary>
    /// A program that only reads the tree, works all the while and writes nothing is answered, as it is ended, with how long it ran, what it used and what may keep it: a place it may not write, tried again. Of one that writes the tree that
    /// last is not said. Nothing of ours ended it before it was asked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunProgram_OneThatWorksWithoutAWord_IsToldWhatMayKeepIt(bool writes)
    {
        var clock = new TimerClock([AgentToolRuntime.AnswersWithin]);
        var child = new AsAChild(_harness.ProcessRunner, "work-in-silence");
        await using var runtime = Open(clock: clock, legs: Programs(writes: writes), processes: child);

        var asked = Call(runtime, AgentProgramCalls.ToolName, "p1", ("program", AProgram("works")));
        await TestWaits.UntilAsync(() => child.Started.Count > 0, Token);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
        clock.Advance(AgentToolRuntime.AnswersWithin);
        Assert.Matches(@"it wrote nothing yet, and it used \d+\.\d s of the processor", (await asked.WaitAsync(TestBound.Hang, Token)).Text);

        // Ended once what it used is more than half of the time it ran, by enough that the seconds its end takes leave it so.
        await TestWaits.UntilAsync(() => child.Worked() is { } used && used >= (child.Runs / 2) + TimeSpan.FromSeconds(3), Token, seen: () => $"it used {child.Worked()} in {child.Runs}");
        var ended = await Call(runtime, AgentTools.WaitCall, "w1", ("id", "p1"), (AgentToolRuntime.EndMember, true)).WaitAsync(TestBound.Hang, Token);

        Assert.Matches(@"\Aended as you asked, .* in, having used \d+\.\d s of the processor", ended.Text);
        Assert.EndsWith("; it printed nothing", ended.Text, StringComparison.Ordinal);
        Assert.Equal(!writes, ended.Text.Contains("as one that tries again what it may not do: Of your tree a program writes .temp/ alone", StringComparison.Ordinal));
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

        // One something outside it ended says so, with how long it ran.
        Assert.Matches(@"\Aexit 137: as something outside a program ends one, \S+ in(, having used \d+\.\d s of the processor)?:\n", Said(await Call(
            Open(legs: Programs(), processes: new AsAChild(_harness.ProcessRunner, "say-and-exit")), AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "out", "err", "137" }))).Text);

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
    /// A program starts in the folder of the agent's own tree the call's directory names, its relative words judged from there; one outside, by a link or a <c>..</c>, one that is not there and one that was fetched start nothing. Red
    /// where every program starts in the working directory (AgentToolRuntime.OneProgramAsync).
    /// </summary>
    [Fact]
    public async Task RunProgram_Directory_IsWhereItStarts_AndOfTheAgentsTreeAlone()
    {
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var program = AProgram("show");
        var runtime = Open(legs: Programs(), processes: runner);
        var web = Directory.CreateDirectory(Path.Combine(_worktree, "tools", "web")).FullName;
        TestLinks.DirectoryLink(Path.Combine(_worktree, "out"), Directory.CreateDirectory(Path.Combine(_main, "elsewhere")).FullName);
        Write("a.txt", "a\n");
        Task<AgentToolCallResult> In(string directory, string word) => Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { word }), ("directory", directory));

        foreach (var folder in new[] { "tools/web", "tools/../tools/web", web })
        {
            Assert.Equal((true, "exit 0:\n[../../a.txt]"), Said(await In(folder, "../../a.txt")));
            Assert.Equal(PathContainment.PlaceOf(_harness.FileSystem, web), runner.Started[^1].WorkingDirectory);
        }

        var before = runner.Started.Count;
        Assert.False((await In("tools/web", "../../../../outside.txt")).Ok);

        foreach (var folder in new[] { "..", "out", "~", "${HOME}", "tools/web\u200B", ".downloads" })
        {
            Assert.False((await In(folder, "x")).Ok, folder);
        }

        Assert.Equal((false, "directory 'tools/new' is no directory: make it first"), Said(await In("tools/new", "x")));
        Assert.Equal(before, runner.Started.Count);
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
            (false, $"'{program}' is refused: this step does not write '{_worktree}', or writes named paths alone of a tree that is not its own, and this machine has no isolation to hold a program to that (this machine has none). Nothing was run"),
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
    /// With no isolation on the machine a step that writes named paths of its own worktree runs its programs all the same, and
    /// what one changed outside them is put back and said: a file git tracks, one a catch-up brought, whose bytes the commit
    /// does not have, and one it had taken away; an untracked one that was there as the step began. What was made stays, one the
    /// program staged among it, a directory by its name, and the step takes it back. A program that changes only what the step
    /// writes is answered as ever, one run again over its own making too. Red where the program is refused, where what it left
    /// is not looked at, and where the bytes of a file that differed before are not kept (WritesOutside).
    /// </summary>
    [Fact]
    public async Task RunProgram_WithNoIsolation_InAStepOfNamedPaths_Runs_AndWhatItChangedOutsideThemIsPutBack()
    {
        var (run, runtime) = await NamedAsync();

        Assert.Equal((true, "exit 0; it printed nothing"), await run(() => Write("src/a.txt", "b\n")));

        const string Made = "outside the paths your step writes it made 'lib/new.o', 'lib/staged.o', 'out/', which no fold takes: take back with delete_file or delete_directory what you need no more, all of it before your step ends";
        Assert.Equal(
            (true, "exit 0; it printed nothing; outside the paths your step writes it changed 'gone.txt', 'lib/away.txt', 'lib/dirty.txt', 'lib/old.o', 'notes.txt', which are put back as before and no part of your work; " + Made),
            await run(() =>
            {
                Write("notes.txt", "otherwise\n");
                File.Delete(Path.Combine(_worktree, "gone.txt"));
                Write("lib/dirty.txt", "otherwise\n");
                Write("lib/away.txt", "back again\n");
                File.Delete(Path.Combine(_worktree, "lib", "old.o"));
                Write("out/deep/x.o", "x");
                Write("out/y.o", "y");
                Write("lib/new.o", "n");
                Write("lib/staged.o", "s");
                Assert.True(_harness.GitClient.RunAsync(_worktree, ["add", "lib/staged.o"], cancellationToken: Token).GetAwaiter().GetResult().Succeeded);
            }));
        Assert.Equal(("kept", "kept too", "b", "caught up", "there before"), (Read("notes.txt").TrimEnd(), Read("gone.txt").TrimEnd(), Read("src/a.txt").TrimEnd(), Read("lib/dirty.txt").TrimEnd(), Read("lib/old.o").TrimEnd()));
        Assert.Equal((false, "s"), (File.Exists(Path.Combine(_worktree, "lib", "away.txt")), Read("lib/staged.o")));

        Assert.Equal((true, "exit 0; it printed nothing"), await run(() => Write("out/y.o", "again")));
        Assert.Equal("deleted 'out' and the 3 entry(ies) it held", (await Call(runtime, AgentTools.DeleteDirectory, ("path", "out"), ("recursive", true))).Text);
    }

    /// <summary>
    /// In a submodule the step's work changes, what a program changed is told file by file, as in the worktree itself: what the step may write stays unsaid, what it may not
    /// is put back - a file git tracks there, one that was untracked as the step began - and what was made is named. Red where the worktree's own git alone is asked.
    /// </summary>
    [Fact]
    public async Task WhatAProgramChangedInASubmoduleOfTheSteps_IsPutBackFileByFile()
    {
        using var elsewhere = new TempDirectory();
        var lib = Directory.CreateDirectory(elsewhere.Combine("lib")).FullName;
        await _harness.InitializeGitRepositoryAsync(lib, Token);
        File.WriteAllText(Path.Combine(lib, "other.c"), "kept\n");
        await _harness.CommitAllAsync(lib, "its file", Token);
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        await _harness.AddSubmoduleAsync(_worktree, lib, "lib", Token);
        await _harness.CommitAllAsync(_worktree, "the submodule", Token);
        Write("lib/was.o", "there before\n");
        var was = Path.Combine(_worktree, "lib", "was.o");
        var dated = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(was, dated);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(was, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var ground = PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], [], writes: ["lib/src/**"]) with { MendedSubmodules = [Path.Combine(_worktree, "lib")] };
        var start = (await AgentStepStart.OfAsync(_harness.FileSystem, _harness.GitClient, ground, _worktree, _step, _harness.Platform.PathComparison, Token))!;
        Assert.Equal(["lib/was.o"], start.Untracked);
        var beyond = new WritesOutside(_harness.FileSystem, _harness.GitClient, new JumpingClock(), _step, start, new AgentPolicy(_harness.FileSystem, _harness.Platform, ground with { StepStart = start }));

        await beyond.LookAsync(Token);
        Write("lib/src/gen.c", "made\n");
        Assert.Null(await beyond.PutBackAsync());

        await beyond.LookAsync(Token);
        Write("lib/other.c", "otherwise\n");
        File.WriteAllText(Path.Combine(_worktree, "lib", "was.o"), "written by a program that has it open still\n");
        Write("lib/new.o", "made\n");

        // Who has the file open, as a program that runs has its library mapped, goes on with what it opened: a new one is put in its place, and none is cut.
        using var opened = new StreamReader(new FileStream(Path.Combine(_worktree, "lib", "was.o"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        Assert.Equal(
            "outside the paths your step writes it changed 'lib/other.c', 'lib/was.o', which are put back as before and no part of your work; "
                + "outside the paths your step writes it made 'lib/new.o', which no fold takes: take back with delete_file or delete_directory what you need no more, all of it before your step ends",
            await beyond.PutBackAsync());
        Assert.Equal(("kept", "there before", "made"), (Read("lib/other.c").TrimEnd(), Read("lib/was.o").TrimEnd(), Read("lib/src/gen.c").TrimEnd()));
        Assert.Equal("written by a program that has it open still\n", await opened.ReadToEndAsync(Token));
        Assert.Equal(dated, File.GetLastWriteTimeUtc(was));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(was));
            return;
        }

        // One a program holds so that nothing takes its place is not waited for: it is said, and put back once it is let go.
        await beyond.LookAsync(Token);
        File.WriteAllText(was, "changed and held\n");

        using (new FileStream(was, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Contains("it is put back before your next program", await beyond.PutBackAsync(), StringComparison.Ordinal);
            Assert.Equal("changed and held", Read("lib/was.o").TrimEnd());
        }

        await beyond.LookAsync(Token);
        Assert.Equal("there before", Read("lib/was.o").TrimEnd());
    }

    /// <summary>
    /// A file another program holds as an agent's program changed it is left as it is and named with why, the others put back and
    /// what was made named all the same; it is put back once it is let go: before the next program, and as the step ends or starts
    /// again. A look a kill cut off from its putting back is put back as the step starts again. Red where a checkout that fails
    /// ends the whole, and where the look is held in memory alone (WritesOutside.AgainAsync).
    /// </summary>
    [Fact]
    public async Task WhatAProgramChangedOutside_IsPutBackOnceItCanBe_AndAsTheStepStartsAgain()
    {
        var git = new InterceptingGitClient(_harness.GitClient);
        var (run, _) = await NamedAsync(git);
        var start = await StartAsync();
        var beyond = new WritesOutside(_harness.FileSystem, git, new JumpingClock(), _step, start, new AgentPolicy(_harness.FileSystem, _harness.Platform, NamedGround() with { StepStart = start }));

        git.CheckOutStopsAt = "notes.txt";
        const string Stays = "outside the paths your step writes 'notes.txt' stays as it left it, for ";
        const string Why = "unable to unlink old 'notes.txt': Invalid argument: it is put back before your next program or as your step ends, once it can be";
        var (ok, told) = await run(() =>
        {
            Write("notes.txt", "otherwise\n");
            Write("gone.txt", "otherwise\n");
            Write("lib/dirty.txt", "otherwise\n");
            Write("one.o", "1");
        });
        Assert.True(ok);
        Assert.StartsWith(
            "exit 0; it printed nothing; outside the paths your step writes it changed 'gone.txt', 'lib/dirty.txt', which are put back as before and no part of your work; outside the paths your step writes it made 'one.o', which no fold takes: "
                + $"take back with delete_file or delete_directory what you need no more, all of it before your step ends; {Stays}",
            told,
            StringComparison.Ordinal);
        Assert.EndsWith(Why, told, StringComparison.Ordinal);
        Assert.Equal("otherwise", Read("notes.txt").TrimEnd());
        Assert.EndsWith(Why, await beyond.AgainAsync(null), StringComparison.Ordinal);

        // Let go: the next program's look puts it back first, and what the agent is told is that program's alone.
        git.CheckOutStopsAt = null;
        Assert.Equal((true, "exit 0; it printed nothing"), await run(() => Assert.Equal("kept", Read("notes.txt").TrimEnd())));

        // The engine killed while a program ran: the look stands, and the step that starts again puts back, keeping what stood
        // there and saying where, for a person may have changed it since. What the agent shares with the main tree is left.
        await beyond.LookAsync(Token);
        Write("notes.txt", "a person's correction\n");
        Write("lib/dirty.txt", "cut off\n");
        Write("gone.txt", "refreshed\n");
        var replaced = Path.Combine(_step, DssHarness.Core.Orchestration.OrchestratorLayout.StepReplacedDirectoryName);
        var starts = Directory.GetDirectories(replaced).Length + 1;
        var kept = Path.Combine(replaced, starts.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var all = string.Join(", ", Enumerable.Range(1, starts).Select(at => $"'{Path.Combine(replaced, at.ToString(System.Globalization.CultureInfo.InvariantCulture))}'"));
        var seed = new DssHarness.Core.Orchestration.SeedRecord
        {
            SeededAt = DateTimeOffset.UnixEpoch,
            Empty = false,
            Paths = new() { ["gone.txt"] = DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(Path.Combine(_worktree, "gone.txt"))) },
        };
        Assert.Equal(
            $"'lib/dirty.txt', 'notes.txt', outside the paths it writes, are put back as before a program the engine's end cut off, whoever changed them since: what stood there is kept in {all}",
            await beyond.AgainAsync(seed));
        Assert.Equal(("kept", "caught up", "refreshed"), (Read("notes.txt").TrimEnd(), Read("lib/dirty.txt").TrimEnd(), Read("gone.txt").TrimEnd()));
        Assert.Equal(("a person's correction\n", "cut off\n", 2), (File.ReadAllText(Path.Combine(kept, "notes.txt")), File.ReadAllText(Path.Combine(kept, "lib", "dirty.txt")), Directory.GetFiles(kept, "*", SearchOption.AllDirectories).Length));
        Write("gone.txt", "kept too\n");

        // A start a kill cut off before it said where: the next names what stands, though nothing is left to put back.
        Assert.Equal($"what stood where a start of it put files back outside the paths it writes is kept in {all}", await beyond.AgainAsync(null));

        // A folder a person put where a file stood, and a file where a folder did: putting back would delete them, so they stay and are said.
        await beyond.LookAsync(Token);
        File.Delete(Path.Combine(_worktree, "notes.txt"));
        Write("notes.txt/mine.txt", "a person's\n");
        Directory.Delete(Path.Combine(_worktree, "lib"), recursive: true);
        Write("lib", "a person's too\n");
        var stays = (await beyond.AgainAsync(null))!;
        Assert.Contains("'notes.txt' stays as it left it, for a folder stands there now, which putting it back would delete with all it holds", stays, StringComparison.Ordinal);
        Assert.Contains($"'lib/dirty.txt' stays as it left it, for a file stands now where its folder was, '{Path.Combine(_worktree, "lib")}', which putting it back would delete", stays, StringComparison.Ordinal);
        Assert.Equal(("a person's", "a person's too"), (Read("notes.txt/mine.txt").TrimEnd(), Read("lib").TrimEnd()));
        File.Delete(Path.Combine(_worktree, "lib"));
        Directory.Delete(Path.Combine(_worktree, "notes.txt"), recursive: true);
        await _harness.RunGitAsync(_worktree, ["checkout", "HEAD", "--", "."], Token);

        // Held to the step's very end: said, and the look goes.
        await beyond.LookAsync(Token);
        Write("notes.txt", "at the end\n");
        git.CheckOutStopsAt = "notes.txt";
        Assert.StartsWith(Stays, await beyond.EndAsync(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_step, DssHarness.Core.Orchestration.OrchestratorLayout.StepOutsideDirectoryName)));
    }

    /// <summary>
    /// Where git cannot say what differs as the step starts again after a kill, the look stands, and what puts back by it later - the step's next program, or its end -
    /// keeps first what stands at each file, which a person may have changed since, says where, and leaves what the agent shares with the main tree. Red where either puts
    /// back as over a program's own change.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEditMadeSinceAKill_IsKept_ThoughGitCouldNotBeAskedAsTheStepStartedAgain(bool program)
    {
        var fails = false;
        var git = new InterceptingGitClient(_harness.GitClient) { ResolveCommitFails = (_, _) => fails };
        var (run, _) = await NamedAsync(git);
        var start = await StartAsync();
        var beyond = new WritesOutside(_harness.FileSystem, git, new JumpingClock(), _step, start, new AgentPolicy(_harness.FileSystem, _harness.Platform, NamedGround() with { StepStart = start }));

        Assert.Null(await beyond.LookAsync(Token));
        Write("notes.txt", "a person's correction\n");
        Write("gone.txt", "refreshed\n");
        var seed = new DssHarness.Core.Orchestration.SeedRecord
        {
            SeededAt = DateTimeOffset.UnixEpoch,
            Empty = false,
            Paths = new() { ["gone.txt"] = DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(Path.Combine(_worktree, "gone.txt"))) },
        };
        fails = true;
        await Assert.ThrowsAsync<HarnessException>(() => beyond.AgainAsync(seed));
        fails = false;

        var kept = Path.Combine(_step, DssHarness.Core.Orchestration.OrchestratorLayout.StepReplacedDirectoryName, "1");
        var said = $"'notes.txt', outside the paths it writes, is put back as before an earlier program, which could not be done as that ended, whoever changed it since: what stood there is kept in '{kept}'";

        if (program)
        {
            Assert.Equal((true, "exit 0; it printed nothing"), await run(() => Assert.Equal("kept", Read("notes.txt").TrimEnd())));
            Assert.EndsWith($": {said}", Assert.Single(_events.All.OfType<Notice>(), notice => notice.Text.Contains("whoever changed it since", StringComparison.Ordinal)).Text, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(said, await beyond.EndAsync());
        }

        Assert.Equal(("kept", "refreshed"), (Read("notes.txt").TrimEnd(), Read("gone.txt").TrimEnd()));
        Assert.Equal("a person's correction\n", File.ReadAllText(Path.Combine(kept, "notes.txt")));
        Assert.Equal("notes.txt", Path.GetFileName(Assert.Single(Directory.GetFiles(kept, "*", SearchOption.AllDirectories))));
    }

    /// <summary>
    /// What stands at a file still owed from a program's end, as another program held it then, may be a person's change once the step started again after a kill: it is kept before the file is put back,
    /// though git could not be asked at that start. Red where only a look no program's end settled is kept so.
    /// </summary>
    [Fact]
    public async Task AnEditMadeSinceAKill_IsKept_OfAFileThatWasHeldAsTheProgramEnded()
    {
        var fails = false;
        var git = new InterceptingGitClient(_harness.GitClient) { ResolveCommitFails = (_, _) => fails };
        var (run, _) = await NamedAsync(git);
        var start = await StartAsync();
        var beyond = new WritesOutside(_harness.FileSystem, git, new JumpingClock(), _step, start, new AgentPolicy(_harness.FileSystem, _harness.Platform, NamedGround() with { StepStart = start }));
        git.CheckOutStopsAt = "notes.txt";
        Assert.True((await run(() => Write("notes.txt", "otherwise\n"))).Ok);
        Assert.Equal("otherwise", Read("notes.txt").TrimEnd());

        git.CheckOutStopsAt = null;
        Write("notes.txt", "a person's correction\n");
        fails = true;
        await Assert.ThrowsAsync<HarnessException>(() => beyond.AgainAsync(null));
        fails = false;

        var kept = Path.Combine(_step, DssHarness.Core.Orchestration.OrchestratorLayout.StepReplacedDirectoryName, "1");
        Assert.Equal(
            $"'notes.txt', outside the paths it writes, is put back as before an earlier program, which could not be done as that ended, whoever changed it since: what stood there is kept in '{kept}'",
            await beyond.LookAsync(Token));
        Assert.Equal("kept", Read("notes.txt").TrimEnd());
        Assert.Equal("a person's correction\n", File.ReadAllText(Path.Combine(kept, "notes.txt")));
    }

    /// <summary>
    /// A putting back that kept what stood there, and failed before it said so, is said by the next, which finds nothing left to put back. Red where what was kept is then named to nobody.
    /// </summary>
    [Fact]
    public async Task WhatWasKeptAside_IsSaid_ThoughTheLookThatKeptItFailed()
    {
        // Asked once more as the putting back finds all as it was, and then for the look itself, which fails.
        var (fails, asked) = (false, 0);
        var git = new InterceptingGitClient(_harness.GitClient) { ResolveCommitFails = (_, _) => fails && Read("notes.txt").TrimEnd() == "kept" && ++asked > 1 };
        _ = await NamedAsync(git);
        var start = await StartAsync();
        var beyond = new WritesOutside(_harness.FileSystem, git, new JumpingClock(), _step, start, new AgentPolicy(_harness.FileSystem, _harness.Platform, NamedGround() with { StepStart = start }));
        Assert.Null(await beyond.LookAsync(Token));
        Write("notes.txt", "a person's correction\n");

        fails = true;
        await Assert.ThrowsAsync<HarnessException>(() => beyond.LookAsync(Token));
        fails = false;

        var kept = Path.Combine(_step, DssHarness.Core.Orchestration.OrchestratorLayout.StepReplacedDirectoryName, "1");
        Assert.Equal("a person's correction\n", File.ReadAllText(Path.Combine(kept, "notes.txt")));
        Assert.Equal($"what stood where a start of it put files back outside the paths it writes is kept in '{kept}'", await beyond.LookAsync(Token));
    }

    /// <summary>
    /// A scratch the repository keeps files of its own in is the agent's all the same, and those files stay the repository's: git
    /// ignores what the agent writes there though the .gitignore tracked there does not say so, named in the worktree's own
    /// info/exclude once; what git tracks there is refused to the agent's tools, and put back where a program changes it. One
    /// whose .gitignore a kill kept from being made has it made. Red where only the directory's making writes it (AgentScratch).
    /// </summary>
    [Fact]
    public async Task AScratchTheRepositoryKeepsFilesIn_IsIgnoredAllTheSame_AndItsFilesStayTheRepositorys()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        Write("src/a.txt", "a\n");
        Write(".temp/.gitignore", "*.log\n");
        Write(".temp/notes.md", "the repository's\n");
        await _harness.CommitAllAsync(_worktree, "a scratch of its own", Token);
        var exclude = await _harness.GitClient.GetGitFileAsync(_worktree, "info/exclude", Token);
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        await File.WriteAllTextAsync(exclude, "mine", Token);

        var (run, runtime) = await NamedAsync(initialized: true);
        await StartAsync();
        Assert.Equal("mine\n/.temp/\n", await File.ReadAllTextAsync(exclude, Token));

        Assert.True((await Call(runtime, AgentTools.CreateFile, ("path", ".temp/read.py"), ("content", "1"))).Ok);
        Assert.DoesNotContain(await _harness.GitClient.ListWorkingFilesAsync(_worktree, Token), file => file.Name.Text.StartsWith(".temp/", StringComparison.Ordinal));
        Assert.Contains("is outside the paths this step may write", (await Call(runtime, AgentTools.CreateFile, ("path", ".temp/notes.md"), ("content", "mine"), ("overwrite", true))).Text, StringComparison.Ordinal);
        Assert.Contains("is outside the paths this step may write", (await Call(runtime, AgentTools.CreateFile, ("path", ".temp/NOTES.md"), ("content", "mine"), ("overwrite", true))).Text, StringComparison.Ordinal);
        Assert.Equal(
            (true, "exit 0; it printed nothing; outside the paths your step writes it changed '.temp/notes.md', which is put back as before and no part of your work"),
            await run(() => Write(".temp/notes.md", "changed\n")));
        Assert.Equal("the repository's", Read(".temp/notes.md").TrimEnd());

        // The directory there and its .gitignore not: a kill between the two, or a repository that tracks a file there alone.
        Directory.Delete(AgentScratch.Of(_worktree), recursive: true);
        Directory.CreateDirectory(AgentScratch.Of(_worktree));
        AgentScratch.Ready(_harness.FileSystem, _worktree);
        Assert.Equal("*\n", Read(".temp/.gitignore"));
    }

    /// <summary>The ground of a step that writes src/a.txt of its worktree alone.</summary>
    private AgentPolicyGround NamedGround() => PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], [], writes: ["src/a.txt"]);

    private async Task<AgentStepStart> StartAsync()
        => (await AgentStepStart.OfAsync(_harness.FileSystem, _harness.GitClient, NamedGround(), _worktree, _step, _harness.Platform.PathComparison, Token))!;

    /// <summary>
    /// A worktree a catch-up was brought to, a step that writes src/a.txt of it alone, and a program of its that does what a call
    /// is given, on a machine with no isolation.
    /// </summary>
    private async Task<(Func<Action, Task<(bool Ok, string Text)>> Run, AgentToolRuntime Runtime)> NamedAsync(DssHarness.Core.Git.IGitClient? git = null, bool initialized = false)
    {
        if (!initialized)
        {
            await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        }

        var program = AProgram("python");
        Write("src/a.txt", "a\n");
        Write("notes.txt", "kept\n");
        Write("gone.txt", "kept too\n");
        Write("lib/dirty.txt", "clean\n");
        Write("lib/away.txt", "to go\n");
        await _harness.CommitAllAsync(_worktree, "the tracked files", Token);
        Write("lib/dirty.txt", "caught up\n");
        File.Delete(Path.Combine(_worktree, "lib", "away.txt"));
        Write("lib/old.o", "there before\n");

        var start = await StartAsync();
        var legs = Programs(writes: false, TestIsolation.UnavailableToExecutions("this machine has none", "install one"), new() { AgentPolicy = new AgentPolicyConfig { Isolation = "preferred" } });
        AgentToolRuntime Doing(Action? does) => Open(
            writes: ["src/a.txt"], stepStart: start, legs: legs with { Programs = legs.Programs! with { WritesNamed = true } }, processes: new AsAChild(_harness.ProcessRunner, "echo-args") { Starting = does }, git: git, clock: new JumpingClock());

        return (async does => Said(await Call(Doing(does), AgentProgramCalls.ToolName, ("program", program))), Doing(null));
    }

    /// <summary>
    /// The place the prompts and the tools' own texts tell an agent to keep its scripts and outputs in is one it may write: in a
    /// step whose writes name other paths a script is written there and run, its output kept there, and git lists nothing of it,
    /// so no fold takes any - after the agent took the whole place away too. A write beside it is refused as ever. Red where the
    /// policy does not take the scratch in (AgentPolicy), where it is not made ignored (AgentScratch.Ready), and where a text
    /// names another place.
    /// </summary>
    [Fact]
    public async Task TheScratchThePromptsName_IsWrittenByAStepOfNamedPaths_AndGitListsNoneOfIt()
    {
        await _harness.InitializeGitRepositoryAsync(_worktree, Token);
        var program = AProgram("python");
        await _harness.CommitAllAsync(_worktree, "the tracked files", Token);

        // The one place each text names after "under".
        var named = DssHarness.Core.Orchestration.Flow.WorkflowTemplates.Files.Where(file => file.EndsWith("/implement.md", StringComparison.Ordinal) || file.EndsWith("/remedy.md", StringComparison.Ordinal)).Select(file => DssHarness.Core.Orchestration.Flow.WorkflowTemplates.TextOf(file)!).Append(AgentProgramCalls.Told(writesTree: false)).Append(AgentProgramCalls.Asked)
            .Select(text => System.Text.RegularExpressions.Regex.Match(text, @"(a script you wrote under `|outputs under |such as )(?<place>\.[^`/]+)/").Groups["place"].Value).ToList();
        Assert.Equal(Enumerable.Repeat(AgentScratch.DirectoryName, 4), named);

        string[] writes = ["src/a.txt"];
        var start = await AgentStepStart.OfAsync(
            _harness.FileSystem, _harness.GitClient, PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], [], writes: writes), _worktree, _step, _harness.Platform.PathComparison, Token);
        var legs = Programs(writes: false, TestIsolation.UnavailableToExecutions("this machine has none", "install one"), new() { AgentPolicy = new AgentPolicyConfig { Isolation = "preferred" } });
        var runtime = Open(writes: writes, stepStart: start, legs: legs with { Programs = legs.Programs! with { WritesNamed = true } }, processes: new AsAChild(_harness.ProcessRunner, "echo-args"));

        for (var round = 0; round < 2; round++)
        {
            Assert.True((await Call(runtime, AgentTools.CreateFile, ("path", $"{named[0]}/read.py"), ("content", "x"))).Ok);
            Assert.Equal(
                (true, "exit 0; its output is in '.temp/found.txt'"),
                Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program), ("args", new[] { ".temp/read.py" }), ("out", ".temp/found.txt"))));
            Assert.Equal("[.temp/read.py]", Read(".temp/found.txt").TrimEnd());
            Assert.Empty(await _harness.GitClient.ListWorkingFilesAsync(_worktree, Token));
            Assert.True((await Call(runtime, AgentTools.DeleteDirectory, ("path", ".temp"), ("recursive", true))).Ok);
        }

        Assert.EndsWith("is outside the paths this step may write: src/a.txt, .temp/**", (await Call(runtime, AgentTools.CreateFile, ("path", ".temporary/read.py"), ("content", "x"))).Text, StringComparison.Ordinal);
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
    /// The proof that the word after an option is code to a program: what tried it, or which source reads it so, at the version read. The table holds these and no other
    /// (<see cref="TheTable_CallsCode_WhatIsProvenHere_AndNothingElse"/>), for an option that only looks alike names a file: ts-node's <c>-p</c> does, where node's takes code.
    /// </summary>
    private static readonly (string[] Programs, string[] Options, string[] Alone, string[] Valued, bool Again, string Proof)[] ProvenCode =
    [
        (["python", "pythonw"], ["-c"], ["-u", "-I", "-E", "-s", "-S", "-B", "-O", "-OO", "-q", "-P"], ["-W", "-X"], false, "python 3.14.3 tried with each; CPython 3.14.0 Python/getopt.c: SHORT_OPTS has \"c:\", \"W:\" and \"X:\", the others with no ':'"),
        (["pypy"], ["-c"], ["-u", "-I", "-E", "-s", "-S", "-B", "-O", "-OO", "-q", "-P"], ["-W", "-X"], false, "PyPy 7.3.20 app_main.py: cmdline_options gives c, W and X the next word (Ellipsis), the others none"),
        (["py", "pyw"], ["-c"], ["-u", "-I", "-E", "-s", "-S", "-B", "-O", "-OO", "-q", "-P"], ["-W", "-X"], false, "CPython 3.14.0 PC/launcher2.c parseCommandLine and pymanager 25.0 main.cpp: past a version, a word that begins with '-' is python's, and what follows is handed on"),
        (["node", "nodejs"], ["-e", "--eval", "-p", "--print"], [], [], false, "node 26 tried; node 24.0.0 src/node_options.cc: --eval is a string, \"--print <arg>\" is an alias of -pe, which is --print --eval"),
        (["tsx"], ["-e", "--eval", "-p", "--print"], [], [], false, "tsx 4.20.3 src/cli.ts: interceptFlags declares eval and print as String, handed to node as --eval and --print"),
        (["ts-node"], ["-e", "--eval"], [], [], false, "ts-node 10.9.2 src/bin.ts: '--eval': String; '--print' is Boolean, so the word after -p is its script"),
        (["deno"], ["eval"], [], [], false, "deno 2.5.0 cli/args/flags.rs eval_parse: the first of code_arg is the code"),
        (["perl"], ["-e", "-E", "-pe", "-ne"], ["-i", "-i.bak"], [], true, "perl 5.42.3 tried with each, and with a second -e"),
        (["raku"], ["-e", "-pe", "-ne"], [], [], false, "Rakudo 2024.12: NQP's HLL/Compiler.nqp has 'e=s', main.nqp n and p, and HLL/CommandLine.nqp gives a group's last letter the next word"),
        (["ruby", "rubyw"], ["-e"], [], [], true, "ruby 3.4.0 ruby.c proc_e_option: where nothing is glued to -e, the next word is added to e_script"),
        (["php"], ["-r"], [], [], false, "PHP 8.4.0 sapi/cli/php_cli.c: {'r', 1, \"run\"}, exec_direct = php_optarg"),
        (["lua"], ["-e"], [], [], false, "Lua 5.4.7 lua.c: collectargs takes the next word for -e, runargs runs it by dostring"),
        (["luajit"], ["-e"], [], [], false, "LuaJIT v2.1 at b82d612fe6d4 src/luajit.c: collectargs and runargs, as Lua's"),
        (["julia"], ["-e"], [], [], false, "Julia 1.11.0 src/jloptions.c: shortopts has \"e:\""),
        (["elixir", "iex"], ["-e"], [], [], false, "Elixir 1.18.0 bin/elixir hands -e and its next word on, iex starts elixir; lib/kernel/cli.ex: parse_argv([~c\"-e\", h | t]) evaluates h"),
    ];

    /// <summary>Each program and option of <see cref="ProvenCode"/>.</summary>
    public static TheoryData<string, string> ProvenOptions
        => [.. ProvenCode.SelectMany(proven => proven.Programs.SelectMany(program => proven.Options.Select(option => (program, option))))];

    /// <summary>What the table calls code is what is proven, program by program: one added without a proof is red here.</summary>
    [Fact]
    public void TheTable_CallsCode_WhatIsProvenHere_AndNothingElse()
    {
        static string Shown(string program, IEnumerable<string> options, IEnumerable<string> alone, IEnumerable<string> valued, bool again)
            => $"{program}: {string.Join(' ', options)} | {string.Join(' ', alone)} | {string.Join(' ', valued)} | {again}";

        Assert.All(ProvenCode, proven => Assert.NotEmpty(proven.Proof));
        Assert.Equal(
            ProvenCode.SelectMany(proven => proven.Programs.Select(program => Shown(program, proven.Options, proven.Alone, proven.Valued, proven.Again))).Order(StringComparer.Ordinal),
            ProgramTable.Rows.SelectMany(row => row.Texts).SelectMany(texts => texts.Programs.Select(program => Shown(program, texts.Options, texts.Alone, texts.Valued, texts.Again))).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The word after each proven option is code, handed to its program as it is, whatever it names - a file above by <c>..</c>, a whole path, a quote, a line's end, a drive's letter -, behind each plain option it may follow too; and
    /// a word that leads out anywhere else is refused as a path: an operand before the option or after its code, a script's own option of the same name, a plain option's value. Red where code is read as a path, or an operand as code.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProvenOptions))]
    public async Task RunProgram_CodeWrittenOut_IsNoPath_AndEveryOtherWordIs(string program, string option)
    {
        const string Up = "../../../../../../../../../../../../elsewhere/secret";
        var proven = ProvenCode.Single(each => each.Programs.Contains(program));
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var named = AProgram(program);
        Directory.CreateDirectory(Fetching().Downloads!.Directory);
        var runtime = Open(workspace: Fetching(), legs: Programs(), processes: runner);
        List<string[]> passed =
        [
            .. new[] { $"#include \"{Up}.h\"", $"/x/ {{ open('{Up}') }}", "x = \"a\\b\"\nprint('c:\\d', '//s/t', x)", "C:/elsewhere/<x>", "print(\"\\\\?\\C:\\x\", '..\\..\\..\\..\\..\\..\\y')" }.Select(code => new[] { option, code }),
            .. proven.Alone.Select(plain => new[] { plain, option, Up }),
            .. proven.Valued.Select(valued => new[] { valued, "x", option, Up }),
        ];
        List<string[]> refused = [[Up], [Up, option, "x"], [option, "x", Up], ["tools/read.py", option, Up], .. proven.Valued.Select(valued => new[] { valued, Up, option, "x" })];

        (proven.Again ? passed : refused).Add([option, "x", option, Up]);

        foreach (var words in passed)
        {
            Assert.Equal((true, "exit 0:\n" + string.Join('\n', words.Select(word => $"[{word}]"))), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", named), ("args", words))));
        }

        var started = runner.Started.Count;

        foreach (var words in refused)
        {
            var (ok, text) = Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", named), ("args", words)));

            Assert.False(ok, string.Join(' ', words));
            Assert.StartsWith($"the argument '{Up}' names a path your call may not reach: ", text, StringComparison.Ordinal);
        }

        Assert.Equal(started, runner.Started.Count);
    }

    /// <summary>
    /// A path after a word the table does not know whole is a path: a module's own option, a letter of a bundle, a value an option holds, a long name cut short, an option between a command and its code, an operand of sed's or awk's, a file of sed's where <c>-e</c> stands behind it. The refusal names a script as the
    /// way for code, and the file of its program for awk and sed. Red where one is called code, and a program is given a file outside the agent's bounds with nothing asked.
    /// </summary>
    [Theory]
    [InlineData("python", "-m", "pytest", "-c", "OUT")]
    [InlineData("py", "-3", "-m", "pytest", "-c", "OUT")]
    [InlineData("python", "-Ic", "OUT")]
    [InlineData("gawk", "-dOUT", "{ print }")]
    [InlineData("gawk", "-oOUT", "{ print }")]
    [InlineData("gawk", "--fil", "OUT")]
    [InlineData("gawk", "-f", "OUT")]
    [InlineData("kotlinc", "-Xplugin=OUT", "a.kt")]
    [InlineData("kotlinc", "-e", "OUT")]
    [InlineData("luajit", "-jv=OUT")]
    [InlineData("groovy", "-Dkey=OUT")]
    [InlineData("perl", "-i", "-ne", "-e", "OUT")]
    [InlineData("perl", "-x", "-e", "OUT")]
    [InlineData("ruby", "-i", "-e", "OUT")]
    [InlineData("ruby", "-eOUT")]
    [InlineData("sed", "--fil=a.sed", "OUT")]
    [InlineData("sed", "-e", "s/a/b/", "OUT")]
    [InlineData("sed", "-n", "OUT", "-e", "p")]
    [InlineData("sed", "OUT", "-f", "a.sed")]
    [InlineData("awk", "OUT", "a.txt")]
    [InlineData("sed", "-i", "OUT", "a.txt")]
    [InlineData("deno", "eval", "--import-map", "OUT", "1")]
    [InlineData("node", "--require", "OUT", "-e", "1")]
    [InlineData("node", "--eval=OUT")]
    [InlineData("ts-node", "-p", "OUT")]
    [InlineData("ts-node", "--print", "OUT")]
    [InlineData("ipython", "-c", "OUT")]
    [InlineData("jruby", "-e", "OUT")]
    [InlineData("raku", "-E", "OUT")]
    [InlineData("R", "-e", "OUT")]
    [InlineData("Rscript", "-e", "OUT")]
    [InlineData("php", "-B", "OUT")]
    public async Task RunProgram_APathAfterAWordTheTableDoesNotKnow_IsAPath(string program, params string[] words)
    {
        var outside = "../../../../../../../../../../../../elsewhere/secret";
        var runner = new AsAChild(_harness.ProcessRunner, "echo-args");
        var runtime = Open(legs: Programs(), processes: runner);

        var (ok, text) = Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", AProgram(program)), ("args", words.Select(word => word.Replace("OUT", outside, StringComparison.Ordinal)).ToArray())));

        Assert.False(ok);
        Assert.Contains("names a path your call may not reach: ", text, StringComparison.Ordinal);
        Assert.EndsWith(
            program switch
            {
                "awk" or "gawk" => "; its program goes into a file under .temp/, as -f .temp/x.awk; keep scripts and outputs under .temp/",
                "sed" => "; its program goes into a file under .temp/, as -f .temp/x.sed; keep scripts and outputs under .temp/",
                "kotlinc" or "groovy" or "ipython" or "jruby" or "R" or "Rscript" => "; keep scripts and outputs under .temp/",
                _ => "; code goes into a script under .temp/, named by its path; keep scripts and outputs under .temp/",
            },
            text,
            StringComparison.Ordinal);
        Assert.Empty(runner.Started);
    }

    /// <summary>A word whose place the system refuses to look at is refused in this tool's words, naming a script as the way, and the system's own reach the person alone. Red where an agent is told them, in the machine's language.</summary>
    [Fact]
    public async Task RunProgram_AWordTheSystemCannotLookAt_IsRefusedInThisToolsWords()
    {
        const string System = "A sintaxe do nome do arquivo não está correta";
        var (ok, text) = Said(await Call(Open(legs: Programs(), fileSystem: new Unlooked(_harness.FileSystem, new IOException(System))), AgentProgramCalls.ToolName, ("program", AProgram("show")), ("args", new[] { "a/unlooked" })));

        Assert.False(ok);
        Assert.DoesNotContain(System, text, StringComparison.Ordinal);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text.Contains(System, StringComparison.Ordinal));
        Assert.Contains("could not be looked at; give each file by its path in your tree, and put code in a script under .temp/", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A program the system would not start, and one whose output it would not read back, are answered in this tool's words, the system's told the person; what this tool itself says of a start is the agent's as it is. Red where an agent
    /// is told the system's, or loses this tool's.
    /// </summary>
    [Theory]
    [InlineData("start", "could not be started: the system refused to, as one that is no program of this machine's form, or may not be run here")]
    [InlineData("own", "could not be started: its path holds a character no line carries")]
    [InlineData("read", "exit 0; its output could not be read back: the system would not read its log; call it again with out naming another file under .temp/")]
    public async Task RunProgram_WhatTheSystemSays_IsThePersons(string fails, string told)
    {
        const string System = "%1 não é um aplicativo Win32 válido";
        var program = AProgram("show");
        IProcessRunner runs = fails switch
        {
            "start" => new Refused(_harness.ProcessRunner, program, new ProgramStartException(program, $"'{program}' could not be started: {System}.", new global::System.ComponentModel.Win32Exception(193, System))),
            "own" => new Refused(_harness.ProcessRunner, program, new ProgramStartException(program, "its path holds a character no line carries.")),
            _ => new AsAChild(_harness.ProcessRunner, "echo-args"),
        };
        var files = fails == "read" ? new UnreadLogs(_harness.FileSystem, new IOException(System)) : _harness.FileSystem;

        var (ok, text) = Said(await Call(Open(legs: Programs(), processes: runs, fileSystem: files), AgentProgramCalls.ToolName, ("program", program), ("args", new[] { "x" })));

        Assert.False(ok);
        Assert.EndsWith(told, text, StringComparison.Ordinal);
        Assert.Equal(fails == "own" ? 0 : 1, _events.All.OfType<Notice>().Count(notice => notice.Text.Contains(System, StringComparison.Ordinal)));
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

        // The person's own cache and logs are kept: by their own file, which nothing here goes before.
        string? Persons(string name, string other) => new[] { name, other }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(own => own is { Length: > 0 });
        (string?, string?) Set(int run) => (runner.Started[run].Environment.GetValueOrDefault("npm_config_cache"), runner.Started[run].Environment.GetValueOrDefault("npm_config_logs_dir"));
        Assert.Equal((Persons("npm_config_cache", "npm_config_cache"), Persons("npm_config_logs_dir", "npm_config_logs_dir")), Set(0));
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

        // Whose tree and run are another repository's: no words for an agent of this one.
        var anothers = new DssHarness.Core.Execution.SlotEntry("m", 7, "R9", DateTimeOffset.UnixEpoch, "test", "linux", "local", "/home/me/another", 4);
        var legs = Programs(isolation: TestIsolation.Under(mechanism, () => "it left a merge half done."));
        var runtime = Open(
            legs: legs with
            {
                Programs = legs.Programs! with
                {
                    TakeSlot = (start, _, _, _) =>
                    {
                        asked.Add(start);
                        throw new HarnessException(HarnessExit.Refused, $"no slot came free, held by {anothers.Describe()}");
                    },
                },
            },
            processes: runner);

        Assert.Equal((false, "exit 0; it printed nothing; it left a merge half done"), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", AProgram("show")))));
        Assert.Same(mechanism, Assert.Single(runner.Started).Isolation!.Mechanism);
        Assert.Empty(asked);

        var program = AProgram("ctest");
        Assert.Equal((false, $"'{program}' was not started: no slot came free, held by another leg or run of this machine"), Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", program))));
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
                        (_, token) => isolation.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, launch.Kit.Main, launch.Worktree, writes ? [launch.Worktree] : []), launch.Kit.Main, token),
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

    /// <summary>
    /// Inside this machine's own isolation, for real, what a step that writes src/** of its tree is given stays its tree's: a
    /// program of its writes its scratch, and never through a link put in the scratch's place by a build of the agent's between
    /// two calls, or tracked there by the repository, which is refused by name with nothing started; nor by a folder of the
    /// step's own paths made a link, which no program of a narrowed step writes and no file tool writes through. Red where the
    /// isolation takes a root where a link leads it (AgentIsolation.LedAway), under preferred too, whose isolation the link
    /// would take away.
    /// </summary>
    [Theory]
    [InlineData("required")]
    [InlineData("preferred")]
    public async Task RunProgram_InsideThisMachinesIsolation_WritesNothingALinkInTheTreeLeadsTo(string mode)
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        _ = await RealIsolation.ProvedAsync(platform, temp.Path, system: true, "every system has one", "isolation");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var isolation = RealIsolation.Isolation(platform, launch.Kit.Harness.GitClient, launch.Kit.Harness.FileSystem, home.Path);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = mode } };
        var permissions = DssHarness.Core.Platform.FilePermissionsFactory.Create();
        var outside = Directory.CreateDirectory(temp.Combine("outside")).FullName;
        var scratch = AgentScratch.Of(launch.Worktree);
        Directory.CreateDirectory(Path.Combine(launch.Worktree, "src"));
        var start = (await AgentStepStart.OfAsync(
            launch.Kit.Harness.FileSystem, launch.Kit.Harness.GitClient, PolicyGrounds.Of(launch.Worktree, [launch.Kit.Main], [launch.Worktree], [], [], [], writes: ["src/**"]), launch.Worktree, _step, launch.Kit.Harness.Platform.PathComparison, Token))!;
        var runtime = Open(
            working: launch.Worktree,
            writes: ["src/**"],
            stepStart: start,
            processes: new AsAChild(RealIsolation.Runner(), "write-file"),
            legs: new AgentLegs
            {
                Programs = new AgentPrograms(
                    launch.Worktree,
                    WritesTree: false,
                    [launch.Kit.Main, launch.Worktree],
                    (_, token) => isolation.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, launch.Kit.Main, launch.Worktree, [scratch]), launch.Kit.Main, token),
                    permissions.IsExecutable)
                {
                    WritesNamed = true,
                },
            });
        async Task<(bool Ok, string Text)> Run(string made) => Said(await Call(runtime, AgentProgramCalls.ToolName, ("program", TestHost.DotnetExecutable), ("args", new[] { made, "made" })));

        Assert.Equal((true, "exit 0; it printed nothing"), await Run(".temp/a.txt"));
        Assert.Equal("made", File.ReadAllText(Path.Combine(scratch, "a.txt")));

        // A folder of the step's own paths made a link: read-only to its programs as all its tree is, and refused by its file tools.
        Directory.Delete(Path.Combine(launch.Worktree, "src"));
        TestLinks.DirectoryLink(Path.Combine(launch.Worktree, "src"), outside);
        Assert.False((await Run("src/b.txt")).Ok);
        Assert.False((await Call(runtime, AgentTools.CreateFile, ("path", "src/b.txt"), ("content", "b"))).Ok);

        // The scratch made one, as a leg's work, which writes the whole tree, may between two calls.
        Directory.Delete(scratch, recursive: true);
        TestLinks.DirectoryLink(scratch, outside);
        var (ran, why) = await Run(".temp/c.txt");
        Assert.False(ran);
        Assert.Contains($"'{scratch}'", why, StringComparison.Ordinal);
        Assert.Contains("link", why, StringComparison.Ordinal);
        Assert.False((await Call(runtime, AgentTools.CreateFile, ("path", ".temp/c.txt"), ("content", "c"))).Ok);

        // The isolation refuses it itself, whoever asks and under either mode, and starts nothing by a profile made before the link was.
        using var refused = await isolation.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, launch.Kit.Main, launch.Worktree, [scratch]), launch.Kit.Main, Token);
        Assert.True(refused.Refused);
        Assert.StartsWith(
            $"'x' is refused: '{scratch}' is a link where the agents' work writes inside '{launch.Worktree}', and what a link there leads to is not theirs to write, and under either mode of agentPolicy.isolation ",
            refused.Refusal("'x'"),
            StringComparison.Ordinal);

        // So is a leg's, whose copy of the tree, or what it writes besides, a link beneath the tree leads to.
        var copy = Path.Combine(scratch, "leg");
        using var led = await isolation.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfLeg(config, launch.Kit.Main, launch.Worktree, copy, []), launch.Kit.Main, Token);
        Assert.True(led.Refused);
        Assert.StartsWith($"'{scratch}' is a link on the way to '{copy}', which the agents' work writes inside '{launch.Worktree}', and what", led.Without, StringComparison.Ordinal);

        TestLinks.RemoveDirectoryLink(scratch);
        Directory.CreateDirectory(scratch);
        using var before = await isolation.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, launch.Kit.Main, launch.Worktree, [scratch]), launch.Kit.Main, Token);
        Directory.Delete(scratch);
        TestLinks.DirectoryLink(scratch, outside);
        Assert.Contains($"'{scratch}' is a link", Assert.Throws<DssHarness.Core.Processes.ProgramStartException>(() => before.ForProcess!.Command("program", [])).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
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
                (_, token) => decides.ForExecutionAsync(config, DssHarness.Core.Agents.Isolation.ExecutionGrounds.OfProgram(config, _main, _worktree, writes ? [_worktree] : []), _main, token),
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

    /// <summary>Starts every program but <paramref name="program"/>, which raises <paramref name="why"/>.</summary>
    private sealed class Refused(IProcessRunner inner, string program, Exception why) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => request.FileName == program ? Task.FromException<ProcessResult>(why) : inner.RunAsync(request, cancellationToken);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>A file system that reads no log.</summary>
    private sealed class UnreadLogs(IFileSystem inner, Exception why) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => path.EndsWith(".log", StringComparison.Ordinal) ? throw why : base.OpenRead(path);
    }

    /// <summary>A file system that cannot look at a file named <c>unlooked</c>.</summary>
    private sealed class Unlooked(IFileSystem inner, Exception why) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => path.EndsWith("unlooked", StringComparison.Ordinal) ? throw why : base.KindOf(path);

        public override OpenedPath Opened(string spelt, string directory) => spelt.EndsWith("unlooked", StringComparison.Ordinal) ? throw why : base.Opened(spelt, directory);
    }

    /// <summary>
    /// Runs each program of the agent's tree as this test assembly's child in <paramref name="mode"/>, given the very words the
    /// program was, and every other - git's - as it is asked; what was asked of it kept.
    /// </summary>
    private sealed class AsAChild(IProcessRunner inner, string mode) : IProcessRunner
    {
        public List<ProcessRequest> Started { get; } = [];

        public Action? Starting { get; init; }

        /// <summary>How long ago the last one was asked for.</summary>
        public TimeSpan Runs => TimeProvider.System.GetElapsedTime(_asked);

        private ChildrenTake? _takes;
        private long _asked;

        /// <summary>The processors' time of the call whose program was asked for last, as the call itself reads it; null where it cannot be read.</summary>
        public TimeSpan? Worked() => _takes?.Worked();

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            (_takes, _asked) = (ChildrenTake.Current, TimeProvider.System.GetTimestamp());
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
