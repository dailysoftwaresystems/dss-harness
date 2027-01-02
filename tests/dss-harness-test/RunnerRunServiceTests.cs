using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// A predefined runner gets the same witnesses, bounds and verdicts every other leg-running command
/// gets. These pin the three places that stop being true quietly: a program nobody declared running
/// halfway through a file, a credential reaching a log or an argument list, and an excusal that
/// nothing re-measured turning a regression green.
/// </summary>
public sealed partial class RunnerRunServiceTests
{
    private const string Leg = "lin-gcc-release";
    private const string RunId = "20260916-100000-0a1b2c3d";
    private const string Secret = "not-a-real-credential-9f3a";

    /// <summary>
    /// A run given the commit its runner's action is read from - a leg tool's run, the commit the tree's HEAD named as a leg
    /// tool's call began, before its check (CommittedHarness) - runs what
    /// that reads, never the file the tree's actions directory holds now: the committed action's step naming a program no
    /// tool declares is refused, nothing run, though the tree's file, written since the check, names only one declared.
    /// </summary>
    [Fact]
    public async Task ARunGivenHowToReadItsAction_RunsWhatThatReads_NeverTheTreesFileWrittenSince()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: first
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), "name: corpus\nsteps:\n  - name: second\n    run:\n      - [curl, 'https://example.invalid']\n");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
            {
                Committed = committed,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("curl", refusal.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A run in the tree given the commit of its .harness-config starts a step in the action's own directory in the call's
    /// own copy of the commit's directory, never the tree's: its line reads the file beside the action as the commit holds
    /// it, whatever the tree holds since. Red where the step starts in the tree's (RunnerRunService.Starting), or in the
    /// copy every call reads (CommittedHarness.StartsIn).
    /// </summary>
    [Fact]
    public async Task ARunGivenTheCommitWrittenOut_StartsAStepInTheActionsDirectoryThere_ReadingTheFileBesideItAsCommitted()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            steps:
              - name: read
                workingDirectoryRoot: action
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', tool.txt]
            """;

        await WriteActionAsync(factory, temp, action);
        File.WriteAllText(temp.Combine(".harness-config", "runner", "actions", "corpus", "tool.txt"), "written since");

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var own = temp.Combine("own");
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: own);
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "tool.txt"), "the copy every call reads");
        temp.WriteFile("own/.harness-config/runner/actions/corpus/tool.txt", "committed");

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "print-file" },
        };

        var phases = new PhasesAsked();
        using var watching = PhaseWatch.Enter(phases);
        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["committed"], result.Phases[0].Output.Lines());

        // Its phase says the parsers its log is read by, and that it runs none of its leg's tests.
        Assert.Equal(PhaseParsers.ForRun(config, runner).Select(parser => parser.Name), Assert.Single(phases.Begun).Reads!.Select(parser => parser.Name));
        Assert.Null(phases.Begun[0].Tests);
    }

    /// <summary>
    /// A word of a step's line naming a path in the tree's .harness-config - whole, as {harnessDir} or {treeDir} fill it in,
    /// or relative to where a step started in the tree starts - is handed, in a run given the commit of that directory, as
    /// the same place in the call's own copy of it: the program opens the file beside the action, or one elsewhere in
    /// the directory, as the commit holds it, whatever the tree holds since, and never the copy every call reads; a word
    /// naming a path anywhere else in the tree is handed as that place, the tree's. Red where the line's words are handed as
    /// the tree's (RunnerRunService.Starting, by CommittedHarness.Handed), at the copy every call reads
    /// (CommittedHarness.Refusing), or a relative word as it is (CommittedHarness.Handed).
    /// </summary>
    [Theory]
    [InlineData("{harnessDir}/runner/actions/corpus/tool.txt", "committed")]
    [InlineData("{treeDir}/.harness-config/runner/actions/corpus/tool.txt", "committed")]
    [InlineData("{treeDir}/tool.txt", "the tree's own")]
    [InlineData(".harness-config/runner/actions/corpus/tool.txt", "committed")]
    [InlineData("{harnessDir}/tools/tool.txt", "committed beside")]
    [InlineData(".harness-config/tools/tool.txt", "committed beside")]
    public async Task AWordNamingAPathInTheTreesHarnessConfig_IsHandedAsTheCommitWrittenOutHoldsIt(string word, string read)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            steps:
              - name: read
                workingDirectoryRoot: tree
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{{word}}']
            """;

        await WriteActionAsync(factory, temp, action);
        File.WriteAllText(temp.Combine(".harness-config", "runner", "actions", "corpus", "tool.txt"), "written since");
        temp.WriteFile(".harness-config/tools/tool.txt", "written since");
        File.WriteAllText(temp.Combine("tool.txt"), "the tree's own");

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: temp.Combine("own"));
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        Directory.CreateDirectory(Path.Combine(committed.Root, ".harness-config", "tools"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "tool.txt"), "the copy every call reads");
        File.WriteAllText(Path.Combine(committed.Root, ".harness-config", "tools", "tool.txt"), "the copy every call reads");
        temp.WriteFile("own/.harness-config/runner/actions/corpus/tool.txt", "committed");
        temp.WriteFile("own/.harness-config/tools/tool.txt", "committed beside");

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "print-file" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, read), (result.Verdict.Verdict, Assert.Single(result.Phases[0].Output.Lines())));
    }

    /// <summary>
    /// A value of a step's own env, of its runner's, or of its host's - one the leg holds as its host declares it - naming a
    /// path in the tree's .harness-config - relative to where the step starts in the tree, or whole - is handed, in a run
    /// given the commit of that directory, as the same place in the call's own copy of it, as a word of the step's line is:
    /// a program that runs the script the variable names runs the commit's, never the tree's written since, nor the copy
    /// every call reads; a value naming no place there - the child's mode - exactly as written; and the variable
    /// harness/read-inputs fills for an input, an input's value, as given. Red where a step's, its runner's or its host's
    /// env reaches it as configured (RunnerRunService.Starting, by CommittedHarness.HandedVariables; the host's laid over
    /// the leg's environment, RunnerRunService.EnvironmentFor), or an input's variable is read as a configured value.
    /// </summary>
    /// <param name="from">Whose env names the place: the step's own, its runner's or its host's.</param>
    [Theory]
    [InlineData("step")]
    [InlineData("runner")]
    [InlineData("host")]
    public async Task AnEnvValueNamingAPathInTheTreesHarnessConfig_IsHandedAsTheCommitWrittenOutHoldsIt(string from)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var hook = Path.Combine(".harness-config", "tools", "hook.sh");
        var own = from == "step" ? "\n    env:\n      HOOK: .harness-config/tools/hook.sh" : string.Empty;
        var action = $$"""
            name: corpus
            inputs:
              hook:
                default: .harness-config/tools/hook.sh
            steps:
              - name: read
                uses: harness/read-inputs
              - name: hook
                workingDirectoryRoot: tree{{own}}
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', HOOK]
              - name: input
                workingDirectoryRoot: tree
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', INPUT_HOOK]
            """;

        await WriteActionAsync(factory, temp, action);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: temp.Combine("own"));
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = from == "runner"
                ? new EnvironmentVariables { [TestHost.ChildModeVariable] = "print-env", ["HOOK"] = temp.Combine(hook) }
                : new EnvironmentVariables { [TestHost.ChildModeVariable] = "print-env" },
        };
        var hosts = new Dictionary<string, string>();

        if (from == "host")
        {
            hosts["HOOK"] = ".harness-config/tools/hook.sh";
        }

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, runner) with { Committed = committed, LegEnvironment = new LegEnvironment(hosts, []) },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Passed, temp.Combine("own", hook), ".harness-config/tools/hook.sh"),
            (result.Verdict.Verdict, Assert.Single(result.Phases[0].Output.Lines()), Assert.Single(result.Phases[1].Output.Lines())));
    }

    /// <summary>
    /// A word of a step's line naming no place in the tree's .harness-config - an option and an address ending in a
    /// separator, a directory of the tree ending in one - is handed, in a run given the commit of that directory, exactly
    /// as written; one naming a place there with a separator at its end - a directory begun by {harnessDir}, a file named
    /// from where the step starts - as the commit's place in the call's own copy, the separator kept, so the program reads
    /// the commit's directory, and fails on the file as it would on the tree's. Red where a word ending in a separator is
    /// read as a path of the tree (CommittedHarness.Handed, by the walk's CommittedHarness.Reach), or a separator at its end
    /// is dropped (CommittedHarness.Spelt).
    /// </summary>
    [Fact]
    public async Task AWordNamingNoPlaceInTheTreesHarnessConfig_IsHandedExactlyAsWritten_ASeparatorAtItsEndKept()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            steps:
              - name: echo
                workingDirectoryRoot: tree
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', --output=out/, 'http://localhost:5000/', src/, '{harnessDir}/tools/', .harness-config/tools/tool.txt/]
            """;

        await WriteActionAsync(factory, temp, action);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var own = temp.Combine("own");
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: own);
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "echo-args" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);
        var tools = Path.Combine(own, ".harness-config", "tools");
        string[] handed =
        [
            "[--output=out/]", "[http://localhost:5000/]", "[src/]", $"[{tools}{Path.DirectorySeparatorChar}]",
            $"[{Path.Combine(tools, "tool.txt")}{Path.DirectorySeparatorChar}]",
        ];

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(handed, result.Phases[0].Output.Lines());
    }

    /// <summary>
    /// A step started in a directory of the tree written with a separator at its end starts there, in the tree, and a word
    /// of its line climbing from there into the tree's .harness-config is handed, in a run given the commit of that
    /// directory, as the commit's place in the call's own copy: the program reads the file as the commit holds it, whatever
    /// the tree holds since. Red where a start written so is taken as one in the commit's copy, its relative words handed
    /// as written (CommittedHarness.Handed, by the walk's CommittedHarness.Reach).
    /// </summary>
    [Fact]
    public async Task AStepStartedInATreesDirectoryEndingInASeparator_ReadsTheCommitsPlaceAWordClimbsTo()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            steps:
              - name: read
                workingDirectoryRoot: tree
                workingDirectory: scripts/
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', ../.harness-config/tools/tool.txt]
            """;

        await WriteActionAsync(factory, temp, action);
        temp.WriteFile(".harness-config/tools/tool.txt", "written since");
        Directory.CreateDirectory(temp.Combine("scripts"));

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: temp.Combine("own"));
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);
        temp.WriteFile("own/.harness-config/tools/tool.txt", "committed beside");

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "print-file" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, "committed beside"), (result.Verdict.Verdict, Assert.Single(result.Phases[0].Output.Lines())));
    }

    /// <summary>
    /// A run given the commit of the tree's .harness-config hands a step started in the commit's
    /// copy of its action's directory every word a person's run hands it: an input's value - a choice's word, a list's
    /// items, a path's whole path in the tree, as its kind gives it - the giver's, never read as a path from the copy,
    /// and a word of the line as configured, relative, as written, which the program reads there by itself - a file beside
    /// the action, 'build', the name of the action's own build directory in the tree, and a word climbing out of the
    /// directory alike. Red where a relative word is read as a path from a start in the commit's copy
    /// (CommittedHarness.Handed), or an input's value is read as a path (LineWord.Given, by RunnerRunService.Starting).
    /// The program is a plain one, as a list's or a path's value stands only after one: what each run starts it with is
    /// what it is handed.
    /// </summary>
    [Fact]
    public async Task AStepStartedInTheCommitsCopy_IsHandedEveryWordAPersonsRunHandsIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        const string Action = """
            name: corpus
            inputs:
              mode:
                kind: choice
                values: [build, test]
              names:
                kind: list
                items: name
              report:
                kind: path
            steps:
              - name: echo
                workingDirectoryRoot: action
                run:
                  - [measure, build, '{mode}', '{names}', '--mode={mode}', '{report}', tool.txt, '../../../../tool.txt']
            """;

        await WriteActionAsync(factory, temp, Action);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "measure" });
        var own = temp.Combine("own");
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            temp.Combine("committed"),
            config,
            config.Worktrees.Root,
            PathCase.Compared,
            directories: CommittedHarness.DirectoriesOf([".harness-config/runner/actions/corpus/corpus.yml"]),
            own: own);
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        Directory.CreateDirectory(Path.Combine(own, ".harness-config", "runner", "actions", "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), Action);

        var runner = new RunnerConfig { Action = "corpus/corpus.yml" };
        var steps = new ArgumentsSeen();

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mode"] = "build",
            ["names"] = "artifacts build",
            ["report"] = "tools/tool.txt",
        };
        var persons = await Service(factory, steps).RunAsync(config, Request(temp, runner) with { Inputs = InputsGiven.Person(values) }, TestContext.Current.CancellationToken);
        var agents = await Service(factory, steps).RunAsync(
            config,
            Request(temp, runner) with
            {
                Committed = committed,
                Inputs = ActionKit.ByAnAgent(values),
                RunId = "20260916-100001-0a1b2c3d",
                RunDirectory = new HarnessLayout(temp.Path, temp.Path).RunDirectory("20260916-100001-0a1b2c3d"),
            },
            TestContext.Current.CancellationToken);

        string[] handed =
        [
            "build", "build", "artifacts", "build", "--mode=build", temp.Combine("tools", "tool.txt"), "tool.txt",
            "../../../../tool.txt",
        ];

        Assert.Equal((LegVerdict.Passed, LegVerdict.Passed), (persons.Verdict.Verdict, agents.Verdict.Verdict));
        Assert.Equal<IReadOnlyList<string>>([handed, handed], steps.Seen);
    }

    /// <summary>
    /// A run given the commit of the tree's .harness-config, a step of which names a place reached through a name of the
    /// commit that is refused - a link the commit holds outside the action's directory, never followed, at which nothing was
    /// written - is refused in that name's own words before its first step runs, as an action reaching one is, never
    /// started on a path that is not there, whichever way the step names it: a word {harnessDir} begins, its program, the
    /// directory it starts in, a configured word naming it from where the step starts or whole, or a value of its own env
    /// or its runner's - the refusal naming the step, and which of them reached it: a word as its line writes it, a
    /// variable by its name. Red where the refusal is dropped (CommittedHarness.Refusing, by CommittedHarness.Started - its
    /// program's, its start's StartsIn - CommittedHarness.Handed and CommittedHarness.HandedVariables), or names the name
    /// alone (CommittedHarness.Refusing, by RunnerRunService.Starting's step and env).
    /// </summary>
    /// <param name="way">How the second step names the place.</param>
    [Theory]
    [InlineData("harnessDir")]
    [InlineData("program")]
    [InlineData("start")]
    [InlineData("relative")]
    [InlineData("whole")]
    [InlineData("env")]
    [InlineData("runnerEnv")]
    public async Task AStepNamingAPlaceThroughARefusedNameOfTheCommit_IsRefusedInItsWords_BeforeTheFirstStepRuns(string way)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        const string Refusal = "the link '.harness-config/tools/out' leads out of the commit's .harness-config, and is never followed";
        var whole = temp.Combine(".harness-config", "tools", "out", "second.txt");
        string[] second = way switch
        {
            "harnessDir" => ["    run:", $"      - ['{Child}', '{Exec}', '{Assembly}', '{{harnessDir}}/tools/out/second.txt', ran]"],
            "program" => ["    run:", "      - ['.harness-config/tools/out/run']"],
            "start" => ["    workingDirectoryRoot: harness", "    workingDirectory: tools/out", "    run:", $"      - ['{Child}', '{Exec}', '{Assembly}', '{{treeDir}}/second.txt', ran]"],
            "relative" => ["    run:", $"      - ['{Child}', '{Exec}', '{Assembly}', .harness-config/tools/out/second.txt, ran]"],
            "env" => ["    env:", "      DATA: .harness-config/tools/out/data.txt", "    run:", $"      - ['{Child}', '{Exec}', '{Assembly}', '{{treeDir}}/second.txt', ran]"],
            "runnerEnv" => ["    run:", $"      - ['{Child}', '{Exec}', '{Assembly}', '{{treeDir}}/second.txt', ran]"],
            _ => ["    run:", $"      - ['{Child}', '{Exec}', '{Assembly}', '{whole}', ran]"],
        };
        var by = way switch
        {
            "harnessDir" => "Step 'second' of runner 'corpus' reaches a refused name of the commit by its word '{harnessDir}/tools/out/second.txt'",
            "program" => "Step 'second' of runner 'corpus' reaches a refused name of the commit by its program",
            "start" => "Step 'second' of runner 'corpus' reaches a refused name of the commit by the directory it starts in",
            "relative" => "Step 'second' of runner 'corpus' reaches a refused name of the commit by its word '.harness-config/tools/out/second.txt'",
            "env" => "Step 'second' of runner 'corpus' reaches a refused name of the commit by the variable 'DATA' of its own env",
            "runnerEnv" => "Step 'first' of runner 'corpus' reaches a refused name of the commit by the variable 'DATA' of its runner's env",
            _ => $"Step 'second' of runner 'corpus' reaches a refused name of the commit by its word '{whole}'",
        };
        string[] lines =
        [
            "name: corpus",
            "steps:",
            "  - name: first",
            "    run:",
            $"      - ['{Child}', '{Exec}', '{Assembly}', '{{treeDir}}/first.txt', ran]",
            "  - name: second",
            .. second,
        ];
        var action = string.Join('\n', lines) + "\n";

        await WriteActionAsync(factory, temp, action);
        Directory.CreateDirectory(temp.Combine(".harness-config", "tools", "out"));

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            temp.Combine("committed"),
            config,
            config.Worktrees.Root,
            PathCase.Compared,
            refused: new Dictionary<string, string>(StringComparer.Ordinal) { [".harness-config/tools/out"] = Refusal });
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = way == "runnerEnv"
                ? new EnvironmentVariables { [TestHost.ChildModeVariable] = "write-file", ["DATA"] = ".harness-config/tools/out/data.txt" }
                : new EnvironmentVariables { [TestHost.ChildModeVariable] = "write-file" },
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.Equal($"{by}: {Refusal}", refused.Message);
        Assert.False(File.Exists(temp.Combine("first.txt")));
    }

    /// <summary>
    /// A path a directory's name begins inside a word of a step's line - after an option's name and its '=' - is handed, in
    /// a run given the commit of the tree's .harness-config, as that place in the call's own copy where it lies in
    /// the directory, the text before it as written; one a step writes in ({stepBuild}) and one elsewhere in the tree as
    /// filled in, the tree's. Red where such a path is handed as the tree's (CommittedHarness.Handed, by the places
    /// LegPathNames.ExpandWord records), or at the copy every call reads (CommittedHarness.Refusing).
    /// </summary>
    [Fact]
    public async Task APathADirectorysNameBeginsInsideAWord_IsHandedAsTheCommitWrittenOutHoldsIt_TheTextBeforeItAsWritten()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            steps:
              - name: echo
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '--file={harnessDir}/runner/actions/corpus/tool.txt', '--file={treeDir}/.harness-config/runner/actions/corpus/tool.txt', '--keep={stepBuild}/x', '--file={treeDir}/tool.txt']
            """;

        await WriteActionAsync(factory, temp, action);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var own = temp.Combine("own");
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: own);
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "echo-args" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);
        var tool = "--file=" + Path.Combine(own, ".harness-config", "runner", "actions", "corpus", "tool.txt");
        var stepBuild = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "build", RunId, Leg, "echo");

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(
            [$"[{tool}]", $"[{tool}]", $"[--keep={stepBuild}/x]", $"[--file={temp.Path}/tool.txt]"],
            result.Phases[0].Output.Lines());
    }

    /// <summary>
    /// A step of a run given the commit of the tree's .harness-config writes in its own directory
    /// ({stepBuild}) in the tree, where the tool made it, and what it declares it keeps is kept in the tree's artifacts:
    /// a place the tool writes or keeps is never read at the commit's copy, whichever word names it. Red where the word is
    /// handed as the commit's copy (CommittedHarness.Refusing, by CommittedHarness.Kept).
    /// </summary>
    [Fact]
    public async Task AStepOfACommittedRun_WritesInItsOwnDirectoryInTheTree_AndWhatItKeepsIsKeptThere()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                persist: true
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/payload.txt', carried]
            """;

        await WriteActionAsync(factory, temp, action);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared);
        Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
        File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "write-file" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);
        var kept = temp.Combine(".harness-config", "runner", "actions", "corpus", "artifacts", RunId, Leg, "pack", "payload.txt");

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal("carried", await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.Combine(committed.ActionsDirectory, "corpus", "build")));
    }

    [Fact]
    public async Task AnActionFileNamingAnUndeclaredProgram_IsRefusedWithNothingRun()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: first
                run:
                  - [dotnet, --version]
              - name: second
                run:
                  - [curl, 'https://example.invalid']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("curl", refusal.Message, StringComparison.Ordinal);

        // The refusal covers the whole file, so the first step — which is allowed — never ran
        // either. A file that fails on its fourth step has already changed the tree.
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A phase derived from another was rebuilt member by member, and the two guard keys were not
    /// among the members copied — so an action file that declared inputs ran with both guards off
    /// while its own text said they were on. Nothing said they had been skipped.
    /// </summary>
    /// <remarks>
    /// Observed through the refusal a step asking for contention gets when the run reaches no leg:
    /// that refusal can only fire if the key survived the copy. Drop it again and this run is
    /// allowed, having watched nothing.
    /// </remarks>
    [Fact]
    public async Task AGuardedStep_KeepsItsGuard_ThroughAnActionThatDeclaresInputs()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              corpusRoot:
                default: corpus
            steps:
              - name: read
                uses: harness/read-inputs
              - name: measure
                watchContention: true
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("watchContention", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The same file without inputs, which took a different path through the code: this is the one
    /// that always worked, and it is here so the pair says which half was broken.
    /// </summary>
    [Fact]
    public async Task AGuardedStep_KeepsItsGuard_WithNoInputsDeclared()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: measure
                watchContention: true
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
    }

    /// <summary>
    /// A run line using the shell is an ordinary action file, and this tool owns none of its braces.
    /// Refusing them turned working files away at load, before the first step.
    /// </summary>
    [Fact]
    public async Task AnActionFileUsingShellVariables_IsNotRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: measure
                run:
                  - [dotnet, --version, '${HOME}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        // Runs, rather than being refused over a brace group belonging to the shell. Whether the
        // child succeeds is not what this pins.
        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.NotNull(result);
    }

    /// <summary>
    /// A step produces something, a later step consumes it by name, what the run asked to keep
    /// survives, and the working space goes. Without this an action is a wrapper around one
    /// program: a round trip whose first half runs here and second half elsewhere has nowhere to
    /// put the thing being carried.
    /// </summary>
    [Fact]
    public async Task AStepsOutput_IsThereForTheNextStep_Persisted_AndItsWorkingSpaceRemoved()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                persist: true
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/payload.txt', carried]
              - name: consume
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{actionBuild}/pack/copied.txt', seen]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "write-file" },
        };

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, runner),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);

        var action = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus");

        // Kept, under the run and the step that produced it.
        var kept = Path.Combine(action, "artifacts", RunId, Leg, "pack", "payload.txt");
        Assert.True(File.Exists(kept), $"expected '{kept}' to have been kept");
        Assert.Equal("carried", await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken));

        // And named on the leg's line as sync --pull takes it: relative to the tree, with forward slashes.
        Assert.Equal(
            [$".harness-config/runner/actions/corpus/artifacts/{RunId}/{Leg}/pack/payload.txt"],
            result.Entry.KeptOutputs);

        // A run check of the same action keeps its own below it, never over the leg's: each names its own by {actionArtifacts},
        // and the leg's by {runArtifacts}.
        WriteActionFile(temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                persist: true
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/payload.txt', checked]
              - name: beside
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{actionArtifacts}/own.txt', own]
              - name: across
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{runArtifacts}/across.txt', across]
            """);

        var check = await Service(factory).RunAsync(
            config,
            Request(temp, runner) with { SegmentId = "s2", Checks = ["quiet (1/2)"] },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, check.Verdict.Verdict);
        Assert.Equal("carried", await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken));

        var own = Path.Combine(action, "artifacts", RunId, Leg, "checks", "quiet (1-2)");

        Assert.Equal("checked", await File.ReadAllTextAsync(Path.Combine(own, "pack", "payload.txt"), TestContext.Current.CancellationToken));
        Assert.True(File.Exists(Path.Combine(own, "own.txt")));
        Assert.True(File.Exists(Path.Combine(action, "artifacts", RunId, "across.txt")));

        // And the working space is gone, including what the second step wrote there and never
        // asked to keep.
        Assert.False(
            Directory.Exists(Path.Combine(action, "build", RunId, Leg)),
            "this run's working directory should have been removed");
    }

    /// <summary>
    /// An output a step declares that is there and cannot be looked at is not one the step did not produce: the run ends in the
    /// failure the look met. Red where the look that failed is read as nothing there.
    /// </summary>
    [Fact]
    public async Task AStepsOutputThatCannotBeLookedAt_IsNeverSaidNotToBeProduced()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/payload.txt', carried]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "write-file" },
        };
        var payload = temp.Combine(".harness-config", "runner", "actions", "corpus", "build", RunId, Leg, "pack", "payload.txt");

        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service(factory, files: new UnlookedAt(factory.FileSystem, payload, () => File.Exists(payload)))
                .RunAsync(config, Request(temp, runner), TestContext.Current.CancellationToken));

        Assert.Equal($"{UnlookedAt.Why}.", denied.Message);
    }

    /// <summary>
    /// A runner's step whose leg's work is held inside this machine's real isolation writes what it declares in its own
    /// build directory - the run's, which the leg's ground writes - and the run keeps it; nothing else of the tree's
    /// configuration directory is written from inside: not the action's own file, nor what a run keeps of it.
    /// </summary>
    [Fact]
    public async Task AStepInsideItsLegsRealIsolation_WritesWhatItDeclares_AndNothingElseOfTheConfiguration()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        Core.Platform.IIsolationPlatform platform;

        if (OperatingSystem.IsWindows())
        {
            // MXC's container itself, as its own tests take it: the probe also asks it to run Git Bash's sh, which this
            // step does not run.
            var support = Core.Platform.WindowsContainerHost.ThisMachine.Support();

            Assert.SkipWhen(support.Unavailable is not null, $"This machine has no container of MXC's: {support.Unavailable}.");

            platform = new FixedIsolationPlatform(Core.Platform.IsolationAvailability.Of(new MxcProcessContainer(support.Version!, (CliRunner.CliProgram, []))));
        }
        else
        {
            var real = RealIsolation.Platform();

            await RealIsolation.ProvedAsync(real, temp.Path, true, "", OperatingSystem.IsLinux() ? "bubblewrap" : "sandbox-exec");
            platform = real;
        }

        var factory = new HarnessFactory();
        var shell = OperatingSystem.IsWindows() ? "cmd" : "sh";
        var interpreter = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh";

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                persist: true
                run:
                  - {{(OperatingSystem.IsWindows() ? @"[cmd, /d, /c, echo, 'carried>{stepBuild}\payload.txt']" : "[sh, -c, 'printf carried > ''{stepBuild}/payload.txt''']")}}
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = shell });
        var workload = Core.Legs.LegWorkload.Copy with { Actions = ["corpus"] };
        var ground = Core.Agents.Isolation.ExecutionGrounds.OfLeg(config, temp.Path, temp.Path, temp.Path, workload.WritesIn(temp.Path, RunId, Leg));
        using var isolated = await RealIsolation.Isolation(platform, factory.GitClient, factory.FileSystem, home.Path)
            .ForExecutionAsync(config, ground, temp.Path, TestContext.Current.CancellationToken);
        RunnerLegResult result;

        using (PhaseIsolation.Enter(isolated.ForProcess!, WindowsDouble.Disks()))
        {
            result = await Service(factory, RealIsolation.Runner()).RunAsync(config, Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }), TestContext.Current.CancellationToken);
        }

        var action = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus");

        Assert.True(LegVerdict.Passed == result.Verdict.Verdict, result.Verdict.Detail);
        Assert.Equal("carried", (await File.ReadAllTextAsync(Path.Combine(action, "artifacts", RunId, Leg, "pack", "payload.txt"), TestContext.Current.CancellationToken)).TrimEnd());

        foreach (var place in new[] { Path.Combine(action, "corpus.yml"), Path.Combine(action, "artifacts", RunId, Leg, "pack", "payload.txt"), Path.Combine(action, "build", "planted") })
        {
            var before = File.Exists(place) ? await File.ReadAllTextAsync(place, TestContext.Current.CancellationToken) : null;
            var written = OperatingSystem.IsWindows()
                ? await RealIsolation.InsideAsync(isolated.ForProcess!, temp.Path, interpreter, "/d", "/c", "copy", "/y", "nul", place)
                : await RealIsolation.InsideAsync(isolated.ForProcess!, temp.Path, interpreter, "-c", "printf planted > \"$1\"", "sh", place);

            Assert.True(written.ExitCode != 0, $"'{place}' was written from inside");
            Assert.Equal(before, File.Exists(place) ? await File.ReadAllTextAsync(place, TestContext.Current.CancellationToken) : null);
        }
    }

    /// <summary>
    /// What a step asked to keep is kept from nowhere a link put in its place leads: an output that is itself a link to a
    /// directory outside - one an earlier step could plant where the run's build directory is written - is not kept, and
    /// is named as a link the tool did not follow, nothing of what it leads to listed.
    /// </summary>
    [Fact]
    public async Task AnOutputThatIsALink_IsNotKept_AndNothingOfWhereItLeadsIsNamed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var outside = temp.WriteFile(Path.Combine("outside", "secret-name.txt"), "x");
        var target = Path.GetDirectoryName(outside)!;

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("can-link"), target));

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - runs
                persist: true
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/runs', '{{TempDirectory.InTemplate(target)}}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "link-itself" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner), TestContext.Current.CancellationToken);

        var built = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "build", RunId, Leg, "pack", "runs");
        var kept = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "artifacts", RunId, Leg, "pack", "runs");

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.False(Directory.Exists(kept) || File.Exists(kept), "an output that is a link was kept");
        Assert.Contains(
            $"'pack' asked to keep 'runs', which is reached through the link '{built}', which the tool never follows in a place an isolated process writes, so nothing of it was kept",
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(outside));
    }

    /// <summary>
    /// A step's own directory is made by the tool through no link: a link an earlier step put where the next step's
    /// directory goes, leading outside, has nothing made where it leads, and the next step does not run.
    /// </summary>
    [Fact]
    public async Task AStepsDirectory_ALinkAnEarlierStepPutInItsPlace_IsNotMadeThroughIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var target = temp.Combine("outside");
        Directory.CreateDirectory(target);

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("can-link"), target));

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{actionBuild}/next', '{{target}}']
              - name: next
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/ran', '{{target}}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "link-itself" },
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(config, Request(temp, runner), TestContext.Current.CancellationToken));

        var next = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "build", RunId, Leg, "next");

        Assert.Equal(
            (HarnessExit.CommandFailed, $"'next' was not run: its own directory '{next}' is reached through the link '{next}', which the tool never follows in a "
                + "place an isolated process writes, so nothing was made through it; an earlier step put the link there - write each step's work in its "
                + "own {stepBuild}"),
            (refused.ExitCode, refused.Message));
        Assert.Equal((LegVerdict.Failed, refused.Message), (Verdicts.ForFailure(refused)!.Verdict, Verdicts.ForFailure(refused)!.Detail));
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    /// <summary>
    /// A step that produced exactly what it declared and then failed keeps nothing. Carrying
    /// evidence out of work that did not pass is the misattribution this tool exists to refuse: a
    /// later step, on another host, would read a payload from a leg that never succeeded and have no
    /// way to know.
    /// </summary>
    [Fact]
    public async Task AStepThatFailed_KeepsNothing_EvenThoughItWroteWhatItDeclared()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // Writes payload.txt, then exits 7. The file is on disk; the step is not one that passed.
        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                persist: true
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/payload.txt', carried, 7]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "write-file" },
        };

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, runner),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);

        var action = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus");

        Assert.False(
            File.Exists(Path.Combine(action, "artifacts", RunId, Leg, "pack", "payload.txt")),
            "a step that failed should have kept nothing, although it wrote the file");

        // And the working space is gone either way, so the file is not reachable there either.
        Assert.False(Directory.Exists(Path.Combine(action, "build", RunId, Leg)));
    }

    /// <summary>
    /// A run refuses to write its scratch where git would commit it, before a single step runs. The
    /// rules were written by init and nothing checked them afterwards, so a repository whose
    /// .gitignore predated them wrote a run's kept output where git status showed it. Both
    /// directories are asked about, and only the one git would not ignore is named.
    /// </summary>
    [Theory]
    [InlineData(false, false, "'build/' and 'artifacts/'")]
    [InlineData(true, false, "'artifacts/'")]
    [InlineData(false, true, "'build/'")]
    public async Task AnActionWhoseScratchGitWouldCommit_IsRefused_BeforeAnythingRuns(
        bool ignoreBuild,
        bool ignoreArtifacts,
        string named)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(
            factory,
            temp,
            $$"""
            name: corpus
            steps:
              - name: pack
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', 0]
            """,
            ignoreBuild,
            ignoreArtifacts);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"does not ignore this action's {named}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("init", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing has run", refusal.Message, StringComparison.Ordinal);

        // And nothing did: no working space was made for the run.
        Assert.False(Directory.Exists(Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "build")));
    }

    /// <summary>
    /// A step that exits zero having written nothing it declared is unwitnessed, not passed. An
    /// exit code alone cannot tell that apart from work that was done.
    /// </summary>
    [Fact]
    public async Task AStepThatDeclaredAnOutputAndProducedNothing_IsUnwitnessed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - payload.txt
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', 0]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "exit" },
        };

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, runner),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Contains("without producing payload.txt", result.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A question git cannot answer is no answer either way, and no verdict on the code. It is about
    /// this leg's tree - a copy git will not trust, a worktree whose link is broken - so the leg cannot
    /// run there, before anything starts, in git's own words, which name the fix themselves; the legs
    /// on other trees still report. Raised as a refusal of the run, it ended every leg over one tree.
    /// </summary>
    [Fact]
    public async Task AnIgnoreQuestionGitCannotAnswer_LeavesTheLegUnavailable_InGitsOwnWords()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // No repository at all, so git cannot say what it would ignore.
        WriteActionFile(temp, """
            name: corpus
            steps:
              - name: pack
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Equal(LegVerdict.SkippedUnavailable, Verdicts.ForRefusal(refusal.ExitCode));
        Assert.StartsWith("git could not say whether it ignores '.harness-config/runner/actions/corpus/build/", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("so whether what this run writes in this action's 'build/' would be committed is unknown", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing has run", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("not a git repository", refusal.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "build")));
    }

    /// <summary>
    /// A kept directory holding a link keeps what it holds, and names the link it did not follow: a
    /// link can lead anywhere, and following it could copy half a disk or go round for ever, but a
    /// kept copy missing what its links led to - and saying nothing - is an incomplete copy a later
    /// sync carries to every host as if it were whole.
    /// </summary>
    [Fact]
    public async Task AKeptDirectoryHoldingALink_KeepsWhatItHolds_AndNamesTheLinkItDidNotFollow()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var outside = temp.WriteFile(Path.Combine("outside", "elsewhere.txt"), "x");
        var target = Path.GetDirectoryName(outside)!;

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("can-link"), target));

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: pack
                outputs:
                  - runs
                persist: true
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{stepBuild}/runs', '{{TempDirectory.InTemplate(target)}}', '{{TempDirectory.InTemplate(outside)}}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "link-directory" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);

        var kept = Path.Combine(temp.Path, ".harness-config", "runner", "actions", "corpus", "artifacts", RunId, Leg, "pack", "runs");

        Assert.True(File.Exists(Path.Combine(kept, "kept.txt")), "what the directory itself holds is kept");
        Assert.False(File.Exists(Path.Combine(kept, "latest", "elsewhere.txt")), "the link was followed");
        Assert.False(File.Exists(Path.Combine(kept, "pointer.txt")), "the file link was followed");
        Assert.Contains(
            "'pack' asked to keep 'runs', which holds 2 link(s) that were not followed, so what they lead to is not in the kept copy: 'pointer.txt', 'latest'",
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A program named by a relative path is the leg's own tree's, as the policy that allowed it read
    /// it. Read against wherever this process started, it was the main checkout's copy for a leg on a
    /// worktree - or, as here, no file at all.
    /// </summary>
    [Fact]
    public async Task ARelativeProgram_IsReadFromTheLegsOwnTree_NotFromWhereThisProcessStarted()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        TestHost.StartableProgram(temp.Combine("tools"), "own-probe");

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: own
                run:
                  - [tools/own-probe]
            """);

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// And from the directory its step runs in, where the policy that allowed it read it too:
    /// './own-probe' in a step that runs in 'tools' is 'tools/own-probe'. Read from the tree root, it
    /// was a file that is not there - or somebody else's.
    /// </summary>
    [Fact]
    public async Task ARelativeProgram_IsReadFromTheDirectoryItsStepRunsIn()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        TestHost.StartableProgram(temp.Combine("tools"), "own-probe");

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: own
                workingDirectory: tools
                run:
                  - [./own-probe]
            """);

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// A step's directory holds its root whatever value fills it in: a person's, given with --input, that fills
    /// '{where}' in to a path climbing out of the step's root or to an absolute one is refused naming the step before
    /// anything runs - even where it leads back into the tree, and the program the step starts would be allowed from
    /// there. Held to the file's rule only as written, the step ran wherever the value pointed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADirectoryAValueFillsOutOfItsStepsRoot_IsRefused_BeforeAnythingRuns(bool absolute)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        TestHost.StartableProgram(temp.Combine("tools"), "own-probe");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              where:
                description: where it runs
            steps:
              - name: outside
                workingDirectory: "{where}"
                run:
                  - [./own-probe]
            """);

        var where = absolute ? temp.Combine("tools") : $"../{Path.GetFileName(temp.Path)}/tools";
        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string> { ["where"] = where }),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"Step 'outside' of runner 'corpus' runs in '{where}' once its names are filled in, which "
                + (absolute ? "is an absolute path" : "climbs out of the step's own root with '..'")
                + ": its workingDirectory '{where}' names a directory under the step's own root, whatever value fills it in.",
            refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A step's program is judged where the run will really start it, its directory filled in: one
    /// the text alone would place outside the repository is allowed where the filled-in directory
    /// keeps it inside, and starts from there.
    /// </summary>
    [Fact]
    public async Task AProgramReadFromADeeperDirectoryAnInputNames_IsAllowed_AndStarts()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        TestHost.StartableProgram(temp.Combine("tools"), "own-probe");
        Directory.CreateDirectory(temp.Combine("a", "b"));

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              where:
                default: a/b
            steps:
              - name: deep
                workingDirectory: "{where}"
                run:
                  - [../../tools/own-probe]
            """);

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// A program an input names is judged as the program that starts. Read as written,
    /// '{dir}/tool' was a path inside the repository while the step started one outside it.
    /// </summary>
    [Fact]
    public async Task AProgramAnInputNames_IsJudgedAsTheProgramThatStarts()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              dir:
                default: ../elsewhere
            steps:
              - name: outside
                run:
                  - ['{dir}/tool']
            """);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("'{dir}/tool' (read as '../elsewhere/tool') is not declared under 'tools' and is not a path inside the repository", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And an input naming a declared tool starts that tool: judged as written, '{runner}' was a
    /// program nothing declared.
    /// </summary>
    [Fact]
    public async Task AProgramAnInputNames_ThatIsADeclaredTool_Runs()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              runner:
                default: dotnet
            steps:
              - name: version
                run:
                  - ['{runner}', --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// A line whose names fill in to nothing - an empty value in the runner's .env - starts no program
    /// at all: refused before anything runs, naming the line, rather than handed to the start as a
    /// program with no name, which read as a defect in this tool.
    /// </summary>
    [Fact]
    public async Task ALineThatFillsInToNothing_IsRefused_NamingTheLine()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "WRAPPER=\n");

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: bench
                run:
                  - ['{WRAPPER}', ./bench]
            """);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("'{WRAPPER}' starts nothing once its names are filled in", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// And a runner's own phase whose program fills in to nothing is refused the same way, before the
    /// first step: it has no policy to judge its lines, and reached the start as a program with no
    /// name, which read as a defect in this tool.
    /// </summary>
    [Fact]
    public async Task ARunnersOwnPhaseThatFillsInToNothing_IsRefused_BeforeAnythingRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "WRAPPER=\n");

        var runner = new RunnerConfig
        {
            Phases = [new RunnerPhase { Name = "bench", Command = ["{WRAPPER}", "./bench"] }],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("'bench' of runner 'corpus' starts nothing once its names are filled in", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step whose directory fills in to nothing, or whose names hold a character no path can, is
    /// refused naming the step before the first one runs: read as a path, either raised an error
    /// that read as a defect in this tool.
    /// </summary>
    [Theory]
    [InlineData("{WORKDIR}", "./bench", "runs in no directory once its names are filled in")]
    [InlineData(null, "./be\0nch", "holding a NUL character")]
    [InlineData("sub\0dir", "./bench", "holding a NUL character")]
    public async Task AStepNamingWhatNoPathCanHold_IsRefused_BeforeAnythingRuns(string? workingDirectory, string program, string expected)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "WORKDIR=\n");

        var runner = new RunnerConfig
        {
            Phases = [new RunnerPhase { Name = "bench", Command = [program], WorkingDirectory = workingDirectory }],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("'bench' of runner 'corpus'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(expected, refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host's own environment reaches every step, beneath everything the runner declares: a name
    /// only the host sets is the host's, and one the runner's values, its own environment or the
    /// step's also set is theirs.
    /// </summary>
    [Fact]
    public async Task TheHostsEnvironment_ReachesEveryStep_BeneathWhatTheRunnerDeclares()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "RH_VALUE=value\n");

        var step = Phase("step", "print-env", ["RH_STEP"], successPattern: "^step$");
        step.Env["RH_STEP"] = "step";

        var runner = new RunnerConfig
        {
            Env = { ["RH_RUNNER"] = "runner" },
            Phases =
            [
                Phase("host", "print-env", ["RH_HOST"], successPattern: "^host$"),
                Phase("value", "print-env", ["RH_VALUE"], successPattern: "^value$"),
                Phase("runner", "print-env", ["RH_RUNNER"], successPattern: "^runner$"),
                step,
            ],
        };

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                LegEnvironment = new LegEnvironment(new Dictionary<string, string>
                {
                    ["RH_HOST"] = "host",
                    ["RH_VALUE"] = "host",
                    ["RH_RUNNER"] = "host",
                    ["RH_STEP"] = "host",
                }, []),
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(4, result.Phases.Count);
    }

    /// <summary>
    /// The program a step's line starts this assembly with: dotnet, by the name 'tools' declares, as an action's line has
    /// to name a program nothing in the repository ships. Named by the path of the dotnet running this suite - as it is
    /// where the suite was started through it, not through its own program - the line named a program nothing declared,
    /// and was refused before it ran; the leg finds it by name, as <see cref="Request"/> says where.
    /// </summary>
    private const string Child = "dotnet";

    private const string Exec = "exec";

    private static string Assembly => TestHost.AssemblyPath;

    [Fact]
    public async Task AStepThatPutsASecretInItsArguments_IsRefusedWithoutQuotingIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        WriteSecret(temp);

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("harmless", "echo-args", ["one"]),
                Phase("leak", "echo-args", [Secret]),
            ],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

        // Checked over the whole runner, so the harmless step before it never ran either: a run
        // that refuses on its second step has already changed the tree.
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));

        // The argument list reaches the log header, the machine's process table and every error
        // that quotes the command. A refusal that named the value would be the leak it prevents.
        Assert.DoesNotContain(Secret, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecretACommandPrinted_ReachesTheChildAndNothingElse()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        WriteSecret(temp);

        // The child prints the variable it was handed, which is the one path a secret can still
        // take into a log: a harness cannot stop a program echoing its own environment.
        var runner = new RunnerConfig
        {
            Phases = [Phase("print", "print-env", ["HARNESS_TOKEN"], successPattern: "nothing matches this")],
        };

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, runner),
            TestContext.Current.CancellationToken);

        var log = await File.ReadAllTextAsync(result.Phases[0].LogFile, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(Secret, log, StringComparison.Ordinal);
        Assert.Contains(ActionValues.Mask, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, result.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, result.Verdict.Detail, StringComparison.Ordinal);

        // Nor the leg's line, whose last lines of the step that did not pass are masked as its log is.
        Assert.Contains(result.Entry.LogTail, line => line.Contains(ActionValues.Mask, StringComparison.Ordinal));
        Assert.DoesNotContain(result.Entry.LogTail, line => line.Contains(Secret, StringComparison.Ordinal));

        // The child did receive the real value; a masked credential would fail later and somewhere
        // else, where the failure says nothing about what was wrong.
        Assert.DoesNotContain("<unset>", log, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's name is said as it is configured on every line that names it - the run's first line, the step's start and
    /// its end, the ledger's record of its phase - never redacted, though a secret's text stands in it: a configured name
    /// holds no secret, and a name masked on some lines and not on others reads as two steps where there is one. Red where
    /// any of those lines redacts it (RunnerRunService.RunAsync).
    /// </summary>
    [Fact]
    public async Task AStepsName_IsSaidAsConfigured_NeverRedacted_ThoughASecretsTextStandsInIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        WriteSecret(temp);
        const string Name = "check-" + Secret;
        var runner = new RunnerConfig { Phases = [Phase(Name, "echo-args", ["checked"])] };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);
        var said = factory.StandardOutput.ToString();

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Contains($"run: {Leg}: starting 1 step(s): {Name}", said, StringComparison.Ordinal);
        Assert.Contains($"run: {Leg}: '{Name}' started", said, StringComparison.Ordinal);
        Assert.Contains($"run: {Leg}: '{Name}' finished ok in ", said, StringComparison.Ordinal);
        Assert.Equal([Name], result.Entry.Phases.Select(phase => phase.Phase));
    }

    /// <summary>
    /// A failing step's output is read from its log, a line at a time, for the exception it names and for what an expected
    /// exception recognises: found on the last of thousands of lines, and never held as text.
    /// </summary>
    [Fact]
    public async Task AFailingStepsOutput_IsReadFromItsLog_ForWhatAnExpectedExceptionRecognises()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var printed = temp.WriteFile(
            "printed.txt",
            string.Concat(Enumerable.Range(0, 20_000).Select(line => $"case {line} ok\n")) + "Unhandled: System.IO.IOException: fopen: resource busy\n");

        var runner = new RunnerConfig
        {
            Phases = [Phase("measure", "print-file", [printed], successPattern: "all cases passed")],
            ExpectedExceptions =
            [
                new ExpectedException
                {
                    ExceptionType = "IOException",
                    Messages = ["^Unhandled: .*resource busy$"],
                    Success = true,
                    Warning = true,
                    ResultCode = 0,
                    Message = "a known confound",
                    EarnedOn = "lin-gcc-release",
                    EarnedAt = "2026-09-16",
                    Mechanism = "the fixture server refuses the seventh connection of a session",
                    Anchor = "D-TEST-RUNNER-GATE",
                },
            ],
        };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.NotNull(result.ExpectedException);
        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal("a known confound", result.Outcome.Message);
    }

    /// <summary>
    /// A failing step whose log printed a whole stack, as .NET prints a wrapped exception, is excused by the cause under
    /// what was thrown: the record read from the stack - its type, its message, its causes - is what the entry is matched
    /// against, so an excusal declared against the cause holds though the exception that reached the log wraps it; and
    /// the cause's type with the message of the exception that wraps it is no match - both halves are of one exception.
    /// </summary>
    [Fact]
    public async Task AFailingStepsStack_IsReadForItsCauses_ForWhatAnExpectedExceptionRecognises()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // .NET's own words for an exception that wraps another: its ToString, the cause after ' ---> ' and the end of its
        // stack marked, as a step's program prints what it caught.
        string thrown;

        try
        {
            try
            {
                throw new ArgumentException("the argument was wrong");
            }
            catch (ArgumentException inner)
            {
                throw new InvalidOperationException("The operation is invalid.", inner);
            }
        }
        catch (InvalidOperationException wrapped)
        {
            thrown = wrapped.ToString();
        }

        RunnerConfig Runner(TempDirectory directory, string message) => new()
        {
            Phases = [Phase("measure", "print-file", [directory.WriteFile("printed.txt", thrown + "\n")], successPattern: "all cases passed")],
            ExpectedExceptions =
            [
                new ExpectedException
                {
                    ExceptionType = "ArgumentException",
                    Messages = [message],
                    Success = true,
                    Warning = true,
                    ResultCode = 0,
                    Message = "a known confound",
                    EarnedOn = "lin-gcc-release",
                    EarnedAt = "2026-09-16",
                    Mechanism = "the fixture server refuses the seventh connection of a session",
                    Anchor = "D-TEST-RUNNER-GATE",
                },
            ],
        };

        // Each run in a tree of its own, as two runs are.
        using var other = new TempDirectory();
        var excused = await Service(factory).RunAsync(Config(), Request(temp, Runner(temp, "the argument was wrong")), TestContext.Current.CancellationToken);
        var genuine = await Service(new HarnessFactory()).RunAsync(Config(), Request(other, Runner(other, "The operation is invalid.")), TestContext.Current.CancellationToken);

        Assert.Contains(" ---> System.ArgumentException: the argument was wrong", thrown, StringComparison.Ordinal);
        Assert.NotNull(excused.ExpectedException);
        Assert.Equal((LegVerdict.Passed, "a known confound"), (excused.Verdict.Verdict, excused.Outcome.Message));
        Assert.Null(genuine.ExpectedException);
        Assert.NotEqual(LegVerdict.Passed, genuine.Verdict.Verdict);
    }

    /// <summary>
    /// A red run step's leg entry carries the digest of what the step printed, as a red build's and a red test's do:
    /// the failing step's own log read once by the parsers chosen for a runner's steps, its thrown error the failure
    /// the entry's verdict rests on - the same digest the expected-exception entry is matched against, never a second
    /// reading of the log.
    /// </summary>
    [Fact]
    public async Task ARedRunStepsEntry_CarriesItsDigestsFirst_TheThrownErrorItsLogPrinted()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // .NET's own words for an error a step's program did not catch: the head, a frame under it, both on one
        // stream in one write, and a non-zero exit - the shape a step that dies leaves in its log.
        const string printed = "System.InvalidOperationException: The operation is invalid.\n"
            + "   at Demo.Corpus.Measure() in corpus/Program.cs:12";

        var runner = new RunnerConfig
        {
            Phases = [Phase("measure", "say-and-exit", [printed, string.Empty, "7"])],
        };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.NotNull(result.Entry.Digest);
        Assert.Null(result.Entry.Digest!.First);
        var failure = Assert.Single(result.Entry.Digest.Failures);
        Assert.Equal(
            ("dotnet", "errored", "System.InvalidOperationException", "The operation is invalid."),
            (failure.Framework, failure.Outcome, failure.Exception?.Type, failure.Exception?.Message));
    }

    /// <summary>
    /// A red run step's digest reads the places its step printed from the directory the step ran in, as a build's and a
    /// test's are read from where their tools ran: a step that runs in a directory of its own and prints a path relative to
    /// it names that directory's file, never the tree root's file of the same relative path.
    /// </summary>
    [Fact]
    public async Task ARedRunStepsDigest_ReadsThePlacesItPrinted_FromTheDirectoryTheStepRanIn()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile("src/main.rs", "fn main() {}\n");
        temp.WriteFile("tools/gen/src/main.rs", "fn main() {}\n");

        // Rust's own words for a panic, the place relative to the package the step ran in.
        var runner = new RunnerConfig
        {
            Phases = [Phase("gen", "say-and-exit", ["thread 'main' panicked at src/main.rs:12:5:\nno record named first", string.Empty, "101"]) with { WorkingDirectory = "tools/gen" }],
        };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        var failure = Assert.Single(result.Entry.Digest!.Failures);
        Assert.Equal(("rust", "tools/gen/src/main.rs", (int?)12), (failure.Framework, failure.File, failure.Line));
    }

    [Fact]
    public async Task AnExpectedExceptionWhoseCheckIsNotConfirmed_LeavesTheFailureGenuine()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = Excusable();
        var request = Request(temp, runner) with
        {
            InvokeRunner = (_, _) => Task.FromResult(RunOutcome.Failed(20, "the other runner failed too")),
        };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.ExpectedException);
        Assert.NotNull(result.Gate);
        Assert.False(result.Gate.Confirmed);

        // Unconfirmed, the failure stays genuine. An unconditional excusal hides the regression it
        // was written to explain, and hides it best on the day that regression appears.
        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.False(result.Outcome.Success);
        Assert.DoesNotContain("a known confound", result.Verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExpectedExceptionWhoseCheckConfirmsIt_ReportsTheDeclaredOutcome()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var request = Request(temp, Excusable()) with
        {
            InvokeRunner = (_, _) => Task.FromResult(RunOutcome.Ok("the other runner reproduced it")),
        };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Gate);
        Assert.True(result.Gate.Confirmed, string.Join("; ", result.Gate.Reasons));
        Assert.False(result.Gate.Unconditional);

        // The step counted is the failing step's own, inside its own window. A once-per-run sample
        // was measured excusing and charging the same failure on the same day.
        Assert.Contains("inside the window", result.Gate.Reasons[0], StringComparison.Ordinal);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.True(result.Outcome.Success);
        Assert.True(result.Outcome.Warning);
        Assert.Equal("a known confound", result.Outcome.Message);
    }

    /// <summary>
    /// A run whose every step ran, and whose expected exception's check could not watch its own inputs, is failed - the
    /// check not run, so nothing confirms the entry - and never unmeasured, which would say none of its work was run.
    /// </summary>
    [Fact]
    public async Task AnExpectedExceptionWhoseCheckCouldNotWatchItsInputs_LeavesTheFailureGenuine_NeverUnmeasured()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var request = Request(temp, Excusable()) with
        {
            InvokeRunner = (_, _) => throw InputsUnwatchedException.BySystem(new IOException(ScriptedWatchKind.SystemsWords)),
        };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.False(result.Gate!.Confirmed);
        Assert.Equal(
            $"reproduce: could not be run ({ScriptedWatchKind.Refused}), so nothing confirms the entry",
            Assert.Single(result.Gate.Reasons));
        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
    }

    [Fact]
    public async Task AnExpectedExceptionWithNothingWiredToInvokeItsCheck_ExcusesNothing()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // No InvokeRunner: the check cannot be run, so it cannot pass, so the failure stays genuine.
        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Excusable()),
            TestContext.Current.CancellationToken);

        Assert.False(result.Gate!.Confirmed);
        Assert.Equal(
            ["reproduce: could not be run (nothing here can invoke predefined runner 'reproduce', so this check confirms nothing), so nothing confirms the entry"],
            result.Gate.Reasons);
        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
    }

    [Fact]
    public async Task ARunResumedInASecondSegment_ReportsTheUnionAcrossBoth()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var service = Service(factory);
        var token = TestContext.Current.CancellationToken;

        var aborting = new RunnerConfig
        {
            Phases =
            [
                Phase("step-1", "echo-args", ["one"]),
                Phase("step-2", "exit", ["7"]),
                Phase("step-3", "echo-args", ["three"]),
            ],
        };

        var first = await service.RunAsync(Config(), Request(temp, aborting), token);

        Assert.Equal(LegVerdict.Failed, first.Verdict.Verdict);
        Assert.Equal(2, first.Phases.Count);

        // The second attempt skips what the first carried to an outcome, failures included: a suite
        // that ran two thirds of itself, aborted and finished the rest did the whole suite once.
        var second = await service.RunAsync(
            Config(),
            Request(temp, aborting) with { SegmentId = "s2" },
            token);

        Assert.Single(second.Phases);
        Assert.Equal("step-3", second.Phases[0].Phase);

        Assert.Equal(["step-1", "step-2", "step-3"], second.Union.Keys.Order(StringComparer.Ordinal));
        Assert.True(second.Union["step-1"].Success);
        Assert.False(second.Union["step-2"].Success);
        Assert.True(second.Union["step-3"].Success);

        // Every step this attempt ran passed, and the run is still red: reporting only the third of
        // the suite that happened to run last is how a resumed run reports a failure as green.
        Assert.Equal(LegVerdict.Failed, second.Verdict.Verdict);
        Assert.Contains("step-2", second.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run check's run measures: a step of its runner named as one the leg's own run completed is run, in the same run
    /// directory, and the leg's record of what it completed and the log of its step are left as they were, the check's log
    /// kept in a directory of its own, a check of the check's below it. Red where the check resumes the leg's run: the
    /// step was skipped, and a failure stood confirmed by the pass of the run that failed.
    /// </summary>
    [Fact]
    public async Task ARunChecksRun_RunsAStepTheLegsRunCompletedUnderTheSameName_AndLeavesItsRecordsAlone()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var service = Service(factory);
        var token = TestContext.Current.CancellationToken;
        var leg = Request(temp, new RunnerConfig { Phases = [Phase("measure", "echo-args", ["one"])] });

        Assert.Equal(LegVerdict.Passed, (await service.RunAsync(Config(), leg, token)).Verdict.Verdict);

        var record = File.ReadAllText(RunSegments.RecordPath(leg.RunDirectory, Leg));
        var log = File.ReadAllText(Path.Combine(leg.RunDirectory, Leg, "measure.log"));
        var check = await service.RunAsync(
            Config(),
            Request(temp, new RunnerConfig { Phases = [Phase("measure", "exit", ["7"])] }) with { SegmentId = "s2", Checks = ["quiet", "the: probe"] },
            token);

        Assert.Equal(["measure"], check.Phases.Select(phase => phase.Phase));
        Assert.Equal(LegVerdict.Failed, check.Verdict.Verdict);
        Assert.False(check.Outcome.Success);
        Assert.Empty(check.Union);
        Assert.Equal(log, File.ReadAllText(Path.Combine(leg.RunDirectory, Leg, "measure.log")));
        PathAssert.Same(Path.Combine(leg.RunDirectory, Leg, "checks", "quiet", "checks", "the- probe", "measure.log"), Assert.Single(check.Phases).LogFile);
        Assert.StartsWith($"# leg {Leg}/checks/quiet/checks/the- probe, phase measure", File.ReadAllText(check.Phases[0].LogFile), StringComparison.Ordinal);
        Assert.Equal(["measure"], new LegRecords(leg.RunDirectory, Leg).Logs(factory.FileSystem).Select(kept => kept.Phase));
        Assert.Equal(record, File.ReadAllText(RunSegments.RecordPath(leg.RunDirectory, Leg)));
    }

    [Fact]
    public async Task AnActionFilesStepsRun_AndItsPredefinedActionsAreNamedRatherThanPassedOver()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // The program is the bare name of a declared tool; the assembly it runs is an argument, one
        // word of the list as written, so a path with a space in it stays one word.
        await WriteActionAsync(factory, temp, $"""
            name: corpus
            steps:
              - name: fetch
                uses: harness/checkout
              - name: measure
                successPattern: measured
                run:
                  - [dotnet, exec, '{TestHost.AssemblyPath.Replace('\\', '/')}', measured]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables
            {
                [TestHost.ChildModeVariable] = "echo-args",
            },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Single(result.Phases);
        Assert.Equal(["fetch (harness/checkout)"], result.PerformedActions);
    }

    /// <summary>
    /// A runner that reads the build - requiring it, or by a phase naming {product} or {buildDir} - is run as its leg
    /// stands where the run built the leg: whether a leg is built is the run command's to decide, from the runner, the
    /// steps it runs and its run checks, and a service that built the leg itself would rebuild it for each run check it
    /// starts, replacing what the failure being explained came from. Where the run did not build it, it is refused before
    /// anything changes the tree - its cleanDirectories untouched, no record begun - naming everything that reads the
    /// build: started, it read whatever the last build left.
    /// </summary>
    [Fact]
    public async Task ARunnerThatReadsTheBuild_IsRunAsItsLegStands_WhereTheRunBuiltIt_AndRefusedWhereItDidNot()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var scratch = Directory.CreateDirectory(temp.Combine("scratch")).FullName;

        List<RunnerPhase> phases =
        [
            Phase("measure", "echo-args", ["measured"], successPattern: "measured"),
            Phase("report", "echo-args", ["{buildDir}"]),
        ];

        var runner = new RunnerConfig { RequireBuild = true, CleanDirectories = ["scratch"], Phases = phases };

        var request = Request(temp, runner) with { BuildDirectory = temp.Combine("build", "x86_64-gcc-release") };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            request,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal(
            $"Leg '{Leg}' was not built by this run, and runner 'corpus' reads the build - the runner requires the build; "
            + "phase 'report' names {buildDir} - so nothing was run: unbuilt, it would read whatever the last build left there.",
            refusal.Message);
        Assert.True(Directory.Exists(scratch), "nothing was cleaned for a run that did not start");
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));

        // A phase alone, with the runner requiring nothing, is refused the same way.
        var named = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            request with { Runner = new RunnerConfig { CleanDirectories = ["scratch"], Phases = phases } },
            TestContext.Current.CancellationToken));

        Assert.Contains("runner 'corpus' reads the build - phase 'report' names {buildDir} - so nothing", named.Message, StringComparison.Ordinal);

        var result = await Service(factory).RunAsync(Config(), request with { Built = true }, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["measure", "report"], result.Phases.Select(phase => phase.Phase));
        Assert.False(Directory.Exists(scratch), "a run that started cleaned its directories");

        // A runner that reads nothing of the build runs on a leg the run did not build.
        var reads = new RunnerConfig { Phases = [Phase("measure", "echo-args", ["measured"], successPattern: "measured")] };

        Assert.Equal(
            LegVerdict.Passed,
            (await Service(factory).RunAsync(Config(), Request(temp, reads) with { SegmentId = "s2" }, TestContext.Current.CancellationToken)).Verdict.Verdict);
    }

    /// <summary>
    /// A step of an action naming what the build makes is refused on a leg the run did not build, before its action's
    /// predefined actions or its cleanDirectories touch the tree; a step limited by runOn to another system is not asked
    /// about, since this leg does not run it.
    /// </summary>
    [Fact]
    public async Task AnActionStepNamingTheBuild_OnALegTheRunDidNotBuild_IsRefusedBeforeAnythingChanges()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var config = new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = 0 }, Tools = { new ToolConfig { Name = "dotnet" } } };
        var other = factory.Platform.PlatformKey == "linux" ? "windows" : "linux";
        var scratch = Directory.CreateDirectory(temp.Combine("scratch")).FullName;

        temp.WriteFile(
            Path.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"),
            $$"""
            name: corpus
            steps:
              - name: version
                run: [[dotnet, --version]]
              - name: elsewhere
                runOn: [{{other}}]
                run: [[dotnet, --version, '--out={product}']]
              - name: measure
                workingDirectory: '{buildDir}'
                run: [[dotnet, --version]]
            """);

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml", CleanDirectories = ["scratch"] }) with
        {
            BuildDirectory = temp.Combine("build", "x86_64-gcc-release"),
            Identity = new Core.Execution.LegIdentity(Leg, factory.Platform.PlatformKey, "x86_64", "gcc", "release", "x86_64-gcc-release", "local", RunId),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            request,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal(
            $"Leg '{Leg}' was not built by this run, and runner 'corpus' reads the build - step 'measure' names {{buildDir}} - so "
            + "nothing was run: unbuilt, it would read whatever the last build left there.",
            refusal.Message);
        Assert.True(Directory.Exists(scratch), "nothing was cleaned for a run that did not start");
    }

    /// <summary>
    /// A leg whose step did not pass carries the last lines that step printed - what a reader whose log
    /// is on another host has - and a leg whose steps passed carries none.
    /// </summary>
    [Fact]
    public async Task AStepThatDidNotPass_LeavesItsLastLinesOnTheLegsLine()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("prepare", "echo-args", ["prepared"], successPattern: "prepared"),
                Phase("measure", "echo-args", ["fixture drifted", "3 of 4 checks held"], successPattern: "all checks held"),
            ],
        };

        using var another = new TempDirectory();

        var failed = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);
        var passed = await Service(factory).RunAsync(
            Config(),
            Request(another, new RunnerConfig { Phases = [Phase("measure", "echo-args", ["measured"], successPattern: "measured")] }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, failed.Verdict.Verdict);
        Assert.Equal(["[fixture drifted]", "[3 of 4 checks held]"], failed.Entry.LogTail);
        Assert.Equal("measure", failed.Entry.TailPhase);
        Assert.Empty(passed.Entry.LogTail);
        Assert.Null(passed.Entry.TailPhase);
    }

    /// <summary>
    /// Of two steps that did not pass - one the runner went on past, then one it stopped at - the leg
    /// carries the last's lines: where it ended, not where it first stumbled.
    /// </summary>
    [Fact]
    public async Task OfTwoStepsThatDidNotPass_TheLegCarriesTheLastsLines()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("fixture", "echo-args", ["fixture drifted"], successPattern: "fixture held", continueOnError: true),
                Phase("measure", "echo-args", ["3 of 4 checks held"], successPattern: "all checks held"),
            ],
        };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Equal(["[3 of 4 checks held]"], result.Entry.LogTail);
        Assert.Equal("measure", result.Entry.TailPhase);
    }

    [Fact]
    public async Task TwoStepsSharingAName_AreRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("measure", "echo-args", ["one"]),
                Phase("measure", "echo-args", ["two"]),
            ],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("measure", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStepNamedWithASlash_StillWritesItsOwnLogFile()
    {
        // A step whose run holds several commands is named "step (1/2)", and that slash is a
        // directory separator on every platform this tool runs on.
        Assert.Equal("build (1-2)", PhaseLogs.NameFor("build (1/2)"));
        Assert.Equal("build (2-2)", PhaseLogs.NameFor("build (2/2)"));
    }

    [Fact]
    public void AFailureThatNamedNoException_CarriesANameAnEntryCanDeclare()
    {
        Assert.Equal(RunnerRunService.StepFailureType, RunnerRunService.FailureTypeIn(PhaseOutput.Of("ctest exited 7")));
        Assert.Equal("System.IO.IOException", RunnerRunService.FailureTypeIn(PhaseOutput.Of("Unhandled: System.IO.IOException: gone")));
        Assert.Equal(
            "TimeoutException",
            RunnerRunService.FailureTypeIn(PhaseOutput.Of("running\r\ncase 4 failed: TimeoutException after 30s\nthen an IOException\n")));

        // Read no further than the first line naming one: a step's output can be larger than any text the harness could hold.
        Assert.Equal(
            "TimeoutException",
            RunnerRunService.FailureTypeIn(
                new PhaseOutputTests.ReadUpTo(
                    line => line.Contains("TimeoutException", StringComparison.Ordinal),
                    "running",
                    "case 4 failed: TimeoutException after 30s",
                    "then an IOException")));
    }

    /// <summary>
    /// The production half of matching a run check against what a step printed. Without this the
    /// gate has nothing to match and the feature does nothing.
    /// </summary>
    [Fact]
    public async Task APassingRun_CarriesWhatItsStepsPrinted_OnItsOutcome()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: measure
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.NotNull(result.Outcome.Output);

        var printed = result.Outcome.Output!.Lines().ToList();

        Assert.NotEmpty(printed);
        Assert.Equal([result.Outcome.Message, .. printed], result.Outcome.Texts);
    }

    /// <summary>
    /// A step naming runOn runs on a leg of a system it names, and on no other. Left out, it is left
    /// out before anything reads it - here a program nobody declared, which the policy refuses the
    /// whole file over where the step runs - and the leg says so as it runs and on its line.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepNamingRunOn_RunsOnlyOnTheSystemsItNames(bool onThisSystem)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: everywhere
                run:
                  - [dotnet, --version]
              - name: fetch
                runOn: [windows, macos]
                run:
                  - [curl, 'https://example.invalid']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Identity = Identity(onThisSystem ? "windows" : "linux"),
        };

        if (onThisSystem)
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(
                () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("curl", refusal.Message, StringComparison.Ordinal);

            return;
        }

        var result = await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["fetch"], result.Entry.SkippedSteps);
        Assert.Contains(
            $"run: {Leg}: skipped 'fetch', which runs on windows, macos only",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A step asking for its inputs to be held still, in a tree git tracks nothing in - as a copy a sync
    /// made was, its files written and none staged - is told its guard watches nothing, rather than having
    /// it pass over in silence: a guard that is off must never be off quietly.
    /// </summary>
    [Fact]
    public async Task AGuardWithNothingToWatch_IsSaidAsThat()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: build
                requireInputsUnmoved: true
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Contains(
            $"run: WARN - {Leg}: git tracks no file in '{temp.Path}', so requireInputsUnmoved watches nothing",
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A step that asked for its inputs to be held still, on a machine that cannot watch them, is not run, and nor is
    /// any other step of its action: the refusal leaves before the first, saying why, with no segment of the run begun -
    /// one begun would say an attempt was made, and the next run would resume from it - and with nothing said of steps
    /// starting. The same action runs, and records its segment, where the watch starts.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepWhoseInputsCannotBeWatched_RunsNothing_AndBeginsNoSegmentOfTheRun(bool refused)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: prepare
                run:
                  - [dotnet, --version]
              - name: build
                requireInputsUnmoved: true
                run:
                  - [dotnet, --version]
            """);

        temp.WriteFile("src/tracked.txt", "tracked");
        await factory.RunGitAsync(temp.Path, ["add", "src/tracked.txt"], TestContext.Current.CancellationToken);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });
        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" });
        var kind = refused ? ScriptedWatchKind.Refusing() : new ScriptedWatchKind();
        var steps = new CountingSteps();
        var service = Service(factory, steps, watch: kind);

        if (!refused)
        {
            var result = await service.RunAsync(config, request, TestContext.Current.CancellationToken);

            Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
            Assert.Equal(2, steps.Started);
            Assert.True(File.Exists(RunSegments.RecordPath(request.RunDirectory, Leg)));
            Assert.Equal((1, 1), (kind.Starts, kind.Stops));
            return;
        }

        var refusal = await Assert.ThrowsAsync<InputsUnwatchedException>(
            () => service.RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.Equal(ScriptedWatchKind.Refused, refusal.Message);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, ScriptedWatchKind.Refused), Verdicts.ForFailure(refusal));
        Assert.Equal(0, steps.Started);
        Assert.False(File.Exists(RunSegments.RecordPath(request.RunDirectory, Leg)));
        Assert.Empty(new LegRecords(request.RunDirectory, Leg).Logs(factory.FileSystem));
        Assert.DoesNotContain("starting", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A step that asked for its inputs to be held still has a submodule's files watched with the tree's, by its own index.</summary>
    [Fact]
    public async Task AStepWhoseInputsAreHeldStill_HasASubmodulesFilesWatched()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: build
                requireInputsUnmoved: true
                run:
                  - [dotnet, --version]
            """);

        temp.WriteFile("inner/deep/fixture.txt", "fixture");
        await factory.InitializeGitRepositoryAsync(temp.Combine("inner"), token);
        await factory.CommitAllAsync(temp.Combine("inner"), "the fixture", token);
        await factory.RunGitAsync(temp.Path, ["add", "inner"], token);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var kind = new ScriptedWatchKind();

        await Service(factory, new CountingSteps(), watch: kind).RunAsync(config, Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }), token);

        Assert.Contains(temp.Combine("inner", "deep"), kind.Targets!.Select(target => target.Directory));
    }

    /// <summary>A runner that starts nothing, counts the steps it was asked to run, and passes each.</summary>
    private sealed class CountingSteps : IProcessRunner
    {
        private int _started;

        /// <summary>How many steps it was asked to run.</summary>
        public int Started => Volatile.Read(ref _started);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _started);

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A run that names no step leaves a manual one out before anything reads it - here a program nobody
    /// declared, which the policy refuses the whole file over where the step runs - and says so as it runs
    /// and on the leg's line, so a plain run is never read as having done the manual work.
    /// </summary>
    [Fact]
    public async Task APlainRun_LeavesAManualStepOut_AndSaysSo()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: build
                run:
                  - [dotnet, --version]
              - name: bench
                manual: true
                successPattern: '^done'
                run:
                  - [curl, 'https://example.invalid']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["build"], result.Entry.RanSteps);
        Assert.Equal(["bench"], result.Entry.UnselectedSteps);
        Assert.Empty(result.Entry.ManualSteps);
        Assert.Contains(
            $"run: {Leg}: skipped manual step 'bench', which this run did not name",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A manual step named runs with only what it needs - never the steps a plain run runs, here one no
    /// policy would let start - and reads its own input, given for this run over its default. Marked
    /// manual on the leg's line, beside the steps the run left out.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AManualStepNamed_RunsWithWhatItNeeds_ReadingItsOwnInput(bool namedOnTheCommandLine)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: prepare
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', prepared]
              - name: build
                run:
                  - [curl, 'https://example.invalid']
              - name: bench
                manual: true
                needs: [prepare]
                inputs:
                  size:
                    default: '25'
                successPattern: '^\[markdown : 7\]$'
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', 'markdown : {size}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        // Named on the command line, or declared as the runner's own steps: the same selection either way.
        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Steps = namedOnTheCommandLine ? null : ["bench"],
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "echo-args" },
        };

        var request = Request(temp, runner) with
        {
            ManualSteps = namedOnTheCommandLine ? ["bench"] : [],
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal) { ["size"] = "7" }),
        };

        var result = await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["prepare", "bench"], result.Entry.Phases.Select(phase => phase.Phase));
        Assert.Equal(["prepare", "bench"], result.Entry.RanSteps);
        Assert.Equal(["bench"], result.Entry.ManualSteps);
        Assert.Equal(["build"], result.Entry.UnselectedSteps);
        Assert.Contains($"run: {Leg}: skipped 'build', which this run did not select", factory.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's own input is its alone: another step naming it names something nothing fills in, and is
    /// refused before the first step runs rather than handed the text as written.
    /// </summary>
    [Fact]
    public async Task AStepsOwnInput_IsNotAnotherSteps()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            steps:
              - name: build
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{size}']
              - name: bench
                inputs:
                  size:
                    default: '25'
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', '{size}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("'build' run line", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("{size}", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("which nothing here can fill in", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step's required input with no value anywhere is refused before anything runs, named with its step -
    /// but only where the run runs that step: a plain run leaving it out owes it nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARequiredStepInput_IsOwedOnlyByARunThatRunsTheStep(bool runsIt)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: build
                run:
                  - [dotnet, --version]
              - name: bench
                manual: true
                inputs:
                  size:
                    required: true
                successPattern: '^done'
                run:
                  - [dotnet, --info]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            ManualSteps = runsIt ? ["bench"] : [],
        };

        if (!runsIt)
        {
            var result = await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken);

            Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
            return;
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("requires input(s) size (step 'bench')", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>A runner of phases has no step that could be manual, so a manual step named for it is refused, not ignored.</summary>
    [Fact]
    public async Task AManualStepNamed_ForARunnerOfPhases_IsRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = new RunnerConfig { Phases = [Phase("go", "exit", ["0"])] };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner) with { ManualSteps = ["bench"] },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("only an action's steps can be manual", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg on whose system no step runs would pass having run nothing, so it is refused with
    /// nothing run, naming the leg and its system. <c>run</c> refuses it before any host is
    /// measured; this is the same refusal where a leg reaches the runner anyway.
    /// </summary>
    [Fact]
    public async Task ALegOnWhoseSystemNoStepRuns_IsRefused_NotPassed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: msvc
                runOn: [windows]
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { Identity = Identity("linux") },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"leg '{Leg}' (linux)", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("would run nothing and pass", refusal.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A leg on which none of the steps the run named runs is refused with nothing run, naming the leg:
    /// it would run only what they need and pass, with the step named run nowhere. <c>run</c> refuses it
    /// before any host is measured; this is the same refusal where a leg reaches the runner anyway.
    /// </summary>
    [Fact]
    public async Task ALegOnWhichNoNamedStepRuns_IsRefused_NotPassed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: build
                run:
                  - [dotnet, --version]
              - name: bench
                manual: true
                runOn: [windows]
                needs: [build]
                successPattern: '^done'
                run:
                  - [dotnet, --info]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { Identity = Identity("linux"), ManualSteps = ["bench"] },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"leg '{Leg}' (linux)", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("would run only what they need there and pass", refusal.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// Two steps of one name that both run on a leg are refused as that, naming them, before anything
    /// keys the steps by their names: with inputs of their own, they ended the run as a defect in this
    /// tool - an item already added - rather than as the mistake in the file it was.
    /// </summary>
    [Fact]
    public async Task TwoStepsOfOneNameOnALeg_WithInputsOfTheirOwn_AreRefusedAsTheFilesMistake()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: bench
                inputs:
                  size:
                    default: '1'
                run:
                  - [dotnet, --version]
              - name: bench
                inputs:
                  size:
                    default: '2'
                run:
                  - [dotnet, --info]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("names step(s) bench more than once", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two steps whose names differ, and are kept as one log - every character a file name cannot carry is kept as a
    /// hyphen, and a file's name is told apart whatever its case - are refused before any step runs, naming both and the
    /// log: the second wrote the first's log over, and what the first printed was read from the second's.
    /// </summary>
    [Fact]
    public async Task TwoStepsWhoseNamesAreKeptAsOneLog_AreRefused_NamingBothAndTheLog()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: 'bench: fast'
                run:
                  - [dotnet, --version]
              - name: other
                run:
                  - [dotnet, --version]
              - name: 'Bench/ fast'
                run:
                  - [dotnet, --info]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            "Runner 'corpus' names steps that would keep one log between them: 'bench: fast' and 'Bench/ fast' as 'bench- fast.log'. "
            + "A character a file name cannot carry is kept as '-', and a file's name is told apart whatever its case, so each would "
            + "write the other's log over, and what one printed be read as the other's. Rename one.",
            refusal.Message);
    }

    /// <summary>
    /// A runner's own phases are held to the same: the file is read refusing only one name given twice, so two phases
    /// kept as one log are refused here, where the phases a leg runs are counted, before any of them runs.
    /// </summary>
    [Fact]
    public async Task TwoPhasesOfARunnersOwn_KeptAsOneLog_AreRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runner = new RunnerConfig { Phases = [Phase("bench: fast", "exit", ["0"]), Phase("Bench/ fast", "exit", ["0"])] };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.StartsWith(
            "Runner 'corpus' names steps that would keep one log between them: 'bench: fast' and 'Bench/ fast' as 'bench- fast.log'. ",
            refusal.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A step of several lines is a phase to each, named with its place among them - and one of those names can be kept
    /// as the log of a step named much like it, which no two steps' names alone would say: refused where the phases are
    /// counted.
    /// </summary>
    [Fact]
    public async Task ALineOfAStep_KeptAsTheLogOfAnotherStep_IsRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: bench
                run:
                  - [dotnet, --version]
                  - [dotnet, --info]
              - name: 'bench (1-2)'
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.StartsWith(
            "Runner 'corpus' names steps that would keep one log between them: 'bench (1/2)' and 'bench (1-2)' as 'bench (1-2).log'. ",
            refusal.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Two steps of one name that run on different systems are one step to each leg, which runs only its own: the
    /// Linux leg runs its own, and is not refused for the Windows one's, as a leg is refused for no step it does not run.
    /// </summary>
    [Fact]
    public async Task TwoStepsOfOneName_ForDifferentSystems_AreOneStepToEachLeg()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: measure
                runOn: [windows]
                run:
                  - [dotnet, --version]
              - name: measure
                runOn: [linux, macos]
                run:
                  - [dotnet, --info]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { Identity = Identity("linux") },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["measure"], result.Entry.SkippedSteps);
    }

    /// <summary>
    /// A leg left with only predefined steps runs nothing of the action's own: reading inputs settles
    /// what the steps after it run, and runs none. Refused like a leg left with no step at all, where
    /// it passed on "0 step(s) passed".
    /// </summary>
    [Fact]
    public async Task ALegLeftWithOnlyPredefinedSteps_IsRefused_NotPassed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              corpusRoot:
                default: corpus
            steps:
              - name: read
                uses: harness/read-inputs
              - name: msvc
                runOn: [windows]
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { Identity = Identity("linux") },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"leg '{Leg}' (linux)", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("would run nothing and pass", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step naming runOn needs a leg's operating system to be chosen by, and a run reaching no leg
    /// has none: refused rather than guessed, as a step asking for contention is.
    /// </summary>
    [Fact]
    public async Task AStepNamingRunOn_IsRefused_WhereTheRunReachesNoLeg()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: measure
                runOn: [linux]
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("names runOn", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A value given with --input wins over the runner's .env, as the .env wins over the input's own
    /// default. Each names a different program, so the program the policy was asked about is the
    /// value that won.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnInputGivenOnTheCommandLine_WinsOverTheRunnersValues_AndTheDefault(bool given)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "runner=wget\n");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              runner:
                default: curl
            steps:
              - name: version
                run:
                  - ['{runner}', --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(given ? new Dictionary<string, string> { ["runner"] = "dotnet" } : new Dictionary<string, string>()),
        };

        if (!given)
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(
                () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("'wget'", refusal.Message, StringComparison.Ordinal);

            return;
        }

        var result = await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// The machine a leg runs on holds an agent's values to more by its own, as the last line of defence: what an agent's
    /// call gives for an input this machine's .env supplies, or for one named as one of its secrets, is refused before the
    /// first step, naming each input and who gave it, nothing run - the same values a person gives win, as above.
    /// </summary>
    [Fact]
    public async Task AnAgentsValuesForInputsThisMachinesEnvOrSecretsSupply_AreRefusedBeforeTheFirstStep()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "runner=wget\n");
        WriteSecret(temp);

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              runner:
                default: curl
              harness_token:
                default: none
            steps:
              - name: version
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = ActionKit.ByAnAgent(new Dictionary<string, string> { ["runner"] = "dotnet", ["harness_token"] = "typed" }),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' declares what its inputs take, and this run's are not that: input 'runner', given by an agent's call, is "
                + "one the runner's .env supplies, which an agent's call never overrides: leave it out of the call; input "
                + "'harness_token', given by an agent's call, is named as one of the runner's secrets, which an agent's call never "
                + "gives a value in place of: leave it out of the call. Nothing was run.",
            refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A leg's runner holds a workflow's run step's values as their template read them, by its own machine's values: one
    /// read from what an agent produced is refused before the first step for an input this machine's .env or secrets supply,
    /// in the step's words; the same values read from the person's own configuration run, over the .env's, as a person's do.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunStepsValuesAnAgentProduced_ForInputsThisMachinesEnvOrSecretsSupply_AreRefusedBeforeTheFirstStep(bool agentMade)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "runner=wget\n");
        WriteSecret(temp);

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              runner:
                default: curl
              harness_token:
                default: none
            steps:
              - name: version
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Step(
                new Dictionary<string, string> { ["runner"] = "dotnet", ["harness_token"] = "typed" },
                agentMade ? ["runner", "harness_token"] : [],
                ActionKit.Anywhere),
        };

        if (!agentMade)
        {
            Assert.Equal(LegVerdict.Passed, (await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken)).Verdict.Verdict);
            return;
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' declares what its inputs take, and this run's are not that: input 'runner', read by the run step's inputs "
                + "from what an agent produced, is one the runner's .env supplies, which a value an agent produced never overrides: "
                + "give it none in the step's inputs; input 'harness_token', read by the run step's inputs from what an agent "
                + "produced, is named as one of the runner's secrets, which a value an agent produced never gives a value in place "
                + "of: give it none in the step's inputs. Nothing was run.",
            refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A required input with no value anywhere is refused before the first step, naming every place
    /// a value could have come from - --input among them, or for an agent's call its run_runner call's
    /// inputs - and one given with --input runs.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ARequiredInput_IsSatisfiedByTheCommandLine_AndRefusedWithoutAnyValue(bool given, bool agent)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              runner:
                required: true
            steps:
              - name: version
                run:
                  - ['{runner}', --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = ActionKit.GivenBy(agent ? InputsGivenBy.Agent : InputsGivenBy.Person, given ? new Dictionary<string, string> { ["runner"] = "dotnet" } : new Dictionary<string, string>()),
        };

        if (given)
        {
            var result = await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken);

            Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);

            return;
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains(
            $"requires input(s) runner, and none was given {(agent ? "in the run_runner call's inputs" : "with --input")}, found in "
            + $"{request.Layout.RunnerEnvDirectory} or declared as a default",
            refusal.Message,
            StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A leg's runner holds every input to what it declares as it starts, from the values its own machine holds - the last
    /// line of defence, for a leg whose machine's .env the run could not read before it placed the leg: a value given with
    /// --input that its pattern refuses and one the runner's .env gives holding too many items are refused together,
    /// before the first step and as a usage error, each named with where it came from; values each input takes run.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnInputsDeclaredValue_IsHeldAsTheLegsRunnerStarts_FromItsOwnMachinesValues(bool taken)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), taken ? "sources=a.c b.c\n" : "sources=a.c b.c  c.c\n");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              sources:
                separator: ' '
                maxItems: 2
              mode:
                pattern: 'fast|full'
            steps:
              - name: version
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string> { ["mode"] = taken ? "full" : "fastest" }),
        };

        if (taken)
        {
            var result = await Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken);

            Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
            return;
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' declares what its inputs take, and this run's are not that: input 'sources', from the runner's .env, "
                + "holds 3 item(s) parted by ' ', and it takes at most 2; input 'mode', given with --input, is 'fastest', which "
                + "its pattern 'fast|full' does not match. Nothing was run.",
            refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A value for an input the action does not declare, or given to a runner of phases, which has
    /// none, is refused with nothing run. 'run' refuses both before any leg starts; this is the same
    /// refusal where a leg reaches the runner anyway.
    /// </summary>
    [Theory]
    [InlineData(true, false, "--input names 'corpusRoot'")]
    [InlineData(false, false, "so --input has nothing to give a value to")]
    [InlineData(true, true, "the run_runner call's inputs name 'corpusRoot'")]
    [InlineData(false, true, "so the run_runner call's inputs have nothing to give a value to")]
    public async Task AnInputNothingDeclares_IsRefused_WithNothingRun(bool action, bool agent, string said)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            steps:
              - name: measure
                run:
                  - [dotnet, --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var runner = action
            ? new RunnerConfig { Action = "corpus/corpus.yml" }
            : new RunnerConfig { Phases = [new RunnerPhase { Name = "measure", Command = ["dotnet", "--version"] }] };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, runner) with
            {
                Inputs = ActionKit.GivenBy(agent ? InputsGivenBy.Agent : InputsGivenBy.Person, new Dictionary<string, string> { ["corpusRoot"] = "corpus" }),
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains(said, refusal.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// The stall bound a phase runs under is its own stallSeconds, else its runner's, else the
    /// repository's default, and 0 as the first of them set means none - as 'help runners' says. Pinned
    /// by where a phase that goes quiet is stopped. One that must be stopped goes on until it is, however late
    /// a busy machine lets the bound fire, a hang's bound the last to end it; one stopped by a bound not meant to apply says that
    /// one's seconds. One that must not be stopped lives three times a bound applied by mistake, and passes only if none was.
    /// </summary>
    [Theory]
    [InlineData(1, 60, 60, 1)]
    [InlineData(null, 1, 60, 1)]
    [InlineData(null, null, 1, 1)]
    [InlineData(0, 1, 1, null)]
    [InlineData(null, 0, 1, null)]
    public async Task AStallBound_IsThePhasesOwn_ElseItsRunners_ElseTheDefault(int? phase, int? runner, int defaults, int? stoppedAt)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var config = new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = defaults } };
        var runnerConfig = new RunnerConfig
        {
            Phases = [Phase("measure", "exit", ["0"]) with { StallSeconds = phase }],
            StallSeconds = runner,
        };

        var result = await Service(factory, new QuietProcessRunner(stoppedAt is null ? TimeSpan.FromSeconds(3) : TestBound.Hang.Span)).RunAsync(
            config,
            Request(temp, runnerConfig),
            TestContext.Current.CancellationToken);

        if (stoppedAt is { } seconds)
        {
            Assert.Contains($"hung: no output for {seconds}s", result.Verdict.Detail, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        }
    }

    /// <summary>
    /// A runner's own phase that names a step is reported under that step in ranSteps, once however many
    /// of its phases name it; one that names none is its own step.
    /// </summary>
    [Fact]
    public async Task APhasesStepName_IsTheStepItIsReportedUnder()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("warm", "exit", ["0"]) with { StepName = "measure" },
                Phase("time", "exit", ["0"]) with { StepName = "measure" },
                Phase("go", "exit", ["0"]),
            ],
        };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["measure", "go"], result.Entry.RanSteps);
    }

    /// <summary>
    /// An action's inputs, read by harness/read-inputs, reach its steps as INPUT_&lt;NAME&gt; over the
    /// runner's own environment and beneath a step's: the order 'help config' gives - in a person's run and in a leg
    /// tool's run in the tree given the commit alike, by the one layering of a step's variables
    /// (RunnerRunService.Starting).
    /// </summary>
    /// <param name="atTheCommit">Whether the run is given the commit of the tree's .harness-config, as a leg tool's run in the tree is.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnActionsInputs_ReachItsSteps_OverTheRunnersEnvironment_AndBeneathAStepsOwn(bool atTheCommit)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var action = $$"""
            name: corpus
            inputs:
              size:
                default: '7'
            steps:
              - name: read
                uses: harness/read-inputs
              - name: input
                workingDirectoryRoot: tree
                successPattern: '^7$'
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', INPUT_SIZE]
              - name: own
                workingDirectoryRoot: tree
                env:
                  INPUT_SIZE: step
                successPattern: '^step$'
                run:
                  - ['{{Child}}', '{{Exec}}', '{{Assembly}}', INPUT_SIZE]
            """;

        await WriteActionAsync(factory, temp, action);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        CommittedHarness? committed = null;

        if (atTheCommit)
        {
            committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared, own: temp.Combine("own"));
            Directory.CreateDirectory(Path.Combine(committed.ActionsDirectory, "corpus"));
            File.WriteAllText(Path.Combine(committed.ActionsDirectory, "corpus", "corpus.yml"), action);
        }

        var runner = new RunnerConfig
        {
            Action = "corpus/corpus.yml",
            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "print-env", ["INPUT_SIZE"] = "runner" },
        };

        var result = await Service(factory).RunAsync(config, Request(temp, runner) with { Committed = committed }, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["input", "own"], result.Entry.RanSteps);
    }

    /// <summary>
    /// A step naming an input the file declares, to which the run gave no value, is refused naming that
    /// input as declared - the step's own, or the action's - and how it can have one, before the first
    /// step runs, rather than as a name nothing fills in: RefuseInputsWithNoValue says why. A program
    /// written as one is refused so too, not as a program nobody declared.
    /// </summary>
    [Theory]
    [InlineData(".", "[dotnet, '{only}']", "run line", "only", "the step's own input")]
    [InlineData(".", "[dotnet, '{area}']", "run line", "area", "an input of the action")]
    [InlineData("{only}", "[dotnet, --version]", "workingDirectory", "only", "the step's own input")]
    [InlineData("{area}", "[dotnet, --version]", "workingDirectory", "area", "an input of the action")]
    [InlineData(".", "['{only}', --version]", "run line", "only", "the step's own input")]
    public async Task AStepNamingADeclaredInputWithNoValue_IsRefused_SayingHowItCanHaveOne(
        string workingDirectory,
        string runLine,
        string setting,
        string name,
        string owner)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            inputs:
              area:
                description: where the rows are staged
            steps:
              - name: first
                run:
                  - [dotnet, --version]
              - name: stage
                inputs:
                  only:
                    description: the one table to stage
                workingDirectory: '{{workingDirectory}}'
                run:
                  - {{runLine}}
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { NamedOnCommandLine = true };

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"'stage' {setting} names '{{{name}}}', {owner}, which has no value: give it one with --input {name}=<value> "
            + $"or in {request.Layout.RunnerEnvDirectory}, or declare a default for it.",
            refusal.Message);

        // Over the whole file, so the step before it never ran either.
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A runner a run check starts is given no --input, so its refusal of an input with no value offers
    /// only what reaches it: following an offer of --input, the named runner's command line refuses the
    /// name, or hands the value to the wrong runner. Started by an agent's run, it says so of its
    /// run_runner call's inputs, which the agent gives.
    /// </summary>
    [Fact]
    public async Task AnInputWithNoValue_OnARunnerARunCheckStarts_IsNotOfferedTheCommandLine()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              area:
                description: where the rows are staged
            steps:
              - name: stage
                run:
                  - [dotnet, '{area}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.Equal(
            "'stage' run line names '{area}', an input of the action, which has no value: give it one in "
            + $"{request.Layout.RunnerEnvDirectory}, or declare a default for it. A run check started this runner, "
            + "and --input reaches only the runner the command line names.",
            refusal.Message);

        var agents = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request with { Inputs = ActionKit.ByAnAgent(request.Inputs.Values) }, TestContext.Current.CancellationToken));

        Assert.Equal(
            "'stage' run line names '{area}', an input of the action, which has no value: give it one in "
            + $"{request.Layout.RunnerEnvDirectory}, or declare a default for it. A run check started this runner, "
            + "and a run_runner call's inputs reach only the runner it names.",
            agents.Message);
    }

    /// <summary>
    /// An input named like one of the runner's secrets has no value from it, since a secret never fills a
    /// run line. The refusal says so, and offers neither the command line, which would put the secret in
    /// the process table, nor the plain values, which refuse a name the secrets hold.
    /// </summary>
    [Fact]
    public async Task AnInputWithNoValue_NamedLikeASecret_IsToldASecretNeverFillsARunLine()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        WriteSecret(temp);

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              HARNESS_TOKEN:
                description: the credential
            steps:
              - name: stage
                run:
                  - [dotnet, '{HARNESS_TOKEN}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { NamedOnCommandLine = true },
            TestContext.Current.CancellationToken));

        Assert.Equal(
            "'stage' run line names '{HARNESS_TOKEN}', an input of the action, which has no value: 'HARNESS_TOKEN' is "
            + "one of the runner's secrets, and a secret never fills a run line, where the process table shows it to "
            + "anything on the machine. Its step reads it from its environment, as HARNESS_TOKEN.",
            refusal.Message);
    }

    /// <summary>
    /// A value the runner's .env holds under another spelling is not the input's, since a name is matched
    /// exactly: the refusal says which spelling it found, rather than asking for a value already there.
    /// </summary>
    [Fact]
    public async Task AnInputWithNoValue_SpeltOtherwiseInTheRunnersEnv_IsToldTheSpellingFound()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), "AREA=rows\n");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              area:
                description: where the rows are staged
            steps:
              - name: stage
                run:
                  - [dotnet, '{area}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { NamedOnCommandLine = true };

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.EndsWith(
            $"or in {request.Layout.RunnerEnvDirectory}, or declare a default for it. That directory holds 'AREA', "
            + "which is not 'area' as written.",
            refusal.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Only a step this leg runs is refused for naming an input with no value: a manual step the run did
    /// not name and a step for another system never run here, so a run leaving them out owes them
    /// nothing, and an input no step it runs names may have none.
    /// </summary>
    [Theory]
    [InlineData("manual: true")]
    [InlineData("runOn: [windows]")]
    public async Task AStepThisLegDoesNotRun_NamingAnInputWithNoValue_IsNotRefused(string leftOut)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            inputs:
              area:
                description: where the rows are staged
            steps:
              - name: build
                run:
                  - [dotnet, --version]
              - name: bench
                {{leftOut}}
                successPattern: '^done'
                inputs:
                  size:
                    description: how many rows
                run:
                  - [dotnet, --info, '{size}', '{area}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var result = await Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with { Identity = Identity("linux") },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["build"], result.Entry.RanSteps);
    }

    /// <summary>
    /// A misspelt name is refused as one nothing fills in, and the refusal lists the declared inputs with
    /// no value this run apart from the names it can fill: left out, the input the name meant read as
    /// one nobody declared.
    /// </summary>
    [Fact]
    public async Task AMisspeltName_IsRefused_SayingWhichDeclaredInputsHaveNoValue()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              area:
                description: where the rows are staged
            steps:
              - name: stage
                inputs:
                  only:
                    description: the one table to stage
                run:
                  - [dotnet, '{onlyy}']
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = "dotnet" });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.StartsWith("'stage' run line names '{onlyy}', which nothing here can fill in.", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("; {area}, {only} are declared as well, with no value this run.", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A name this leg has nothing for, in an argument of a later step - {product} on a leg built with no
    /// product - is refused before the first step runs: found only when its own step began, the steps
    /// before it had already run.
    /// </summary>
    [Fact]
    public async Task ANameThisLegHasNothingFor_InALaterStepsArgument_IsRefusedBeforeAnythingRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("harmless", "echo-args", ["one"]),
                Phase("late", "echo-args", ["--into", "{product}"]),
            ],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner) with { Built = true },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal("'late' run line names '{product}', and this leg has no build product.", refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// Each step writes its log among the leg's records, in the directory of the run it was given, as their one owner
    /// names a phase's log: what lists a leg's logs finds every one, with the name its step's log goes by, and the
    /// leg's record of what it has done lies beside them, in that same run directory.
    /// </summary>
    [Fact]
    public async Task EachStepsLog_IsFoundAmongTheLegsRecords_InTheRunDirectoryItWasGiven()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var factory = new HarnessFactory();
        var runs = elsewhere.Combine("runs", RunId);

        var runner = new RunnerConfig
        {
            Phases = [Phase("measure", "echo-args", ["one"]), Phase("census: all", "echo-args", ["two"])],
        };

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, runner) with { RunDirectory = runs },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);

        var records = new LegRecords(runs, Leg);

        Assert.Equal(
            [.. result.Phases.Select(phase => new PhaseLogFile(PhaseLogs.NameFor(phase.Phase), phase.LogFile)).OrderBy(log => log.Phase, StringComparer.Ordinal)],
            records.Logs(factory.FileSystem));
        Assert.Equal(2, records.Logs(factory.FileSystem).Count);
        Assert.True(File.Exists(RunSegments.RecordPath(runs, Leg)));

        // Nothing of the run is kept under the layout's own runs directory: the run directory is the one the work was given.
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs")));
    }

    /// <summary>
    /// A run line naming one of the leg's compilers is filled in with the program the leg's build identified, in an
    /// argument and as the line's own program alike: a runner's phase starts it as it starts any program, and its log
    /// names the whole path that ran.
    /// </summary>
    [Fact]
    public async Task ARunLineNamingTheLegsCompiler_IsFilledInWithWhatItsBuildIdentified()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var gxx = Path.Combine(temp.Path, "toolchain", "bin", "g++");

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("census", "echo-args", ["--cxx", "{compiler_CXX}"], successPattern: System.Text.RegularExpressions.Regex.Escape(gxx)),
                new RunnerPhase { Name = "version", Command = ["{compiler_C}", "--version"] },
            ],
        };

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                Built = true,
                BuildDirectory = temp.Combine("build", "x86_64-gcc-release"),
                Compilers = LegCompilers.Of(new Dictionary<string, LegCompiler>
                {
                    ["C"] = LegCompiler.Of(TestHost.DotnetExecutable),
                    ["CXX"] = LegCompiler.Of(gxx),
                }),
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["[--cxx]", $"[{gxx}]"], result.Phases[0].Output.Lines());
        Assert.Contains(
            $"# command {TestHost.DotnetExecutable} --version",
            File.ReadAllLines(temp.Combine(".harness-config", "runs", RunId, Leg, "version.log")).Select(line => line.Replace("\"", string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A step of an action written as the leg's compiler alone starts it though nothing declares it under 'tools' - the
    /// build that identified it ran it - where the run built the leg. Where it did not, the step is refused as any step
    /// reading the build is, naming it, and nothing a build left there earlier is read to fill the name in.
    /// </summary>
    [Fact]
    public async Task AStepStartingTheLegsCompiler_RunsWhereTheRunBuiltTheLeg_AndIsRefusedWhereItDidNot()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var config = new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = 0 } };
        var reads = 0;

        await WriteActionAsync(
            factory,
            temp,
            """
            name: corpus
            steps:
              - name: census
                run: [['{compiler_C}', --version]]
            """);

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            BuildDirectory = temp.Combine("build", "x86_64-gcc-release"),
            Compilers = LegCompilers.ReadBy(() =>
            {
                reads++;

                return new Dictionary<string, LegCompiler> { ["C"] = LegCompiler.Of(TestHost.DotnetExecutable) };
            }),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(config, request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal(
            $"Leg '{Leg}' was not built by this run, and runner 'corpus' reads the build - step 'census' names {{compiler_C}} - so "
            + "nothing was run: unbuilt, it would read whatever the last build left there.",
            refusal.Message);
        Assert.Equal(0, reads);

        var result = await Service(factory).RunAsync(config, request with { Built = true }, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(["census"], result.Phases.Select(phase => phase.Phase));
        Assert.Equal(1, reads);
    }

    /// <summary>
    /// A compiler's name nothing fills in - here one the build runs with a launcher's words after it - is refused before
    /// the first step runs, naming the line and why, as is one nothing was given to read: found when its own step began,
    /// the steps before it had already run.
    /// </summary>
    [Theory]
    [InlineData(true, "'late' run line names '{compiler_CXX}', and its build runs its CXX compiler as '/usr/bin/ccache' followed by 'g++'.")]
    [InlineData(false, "'late' run line names '{compiler_CXX}', and nothing here reads which compiler the leg's build identified: only a run line and a test invocation are filled in with one.")]
    public async Task ACompilersNameNothingFillsIn_IsRefusedBeforeAnythingRuns_SayingWhy(bool read, string said)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("harmless", "echo-args", ["one"]),
                Phase("late", "echo-args", ["--cxx", "{compiler_CXX}"]),
            ],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                Built = true,
                BuildDirectory = temp.Combine("build", "x86_64-gcc-release"),
                Compilers = read
                    ? LegCompilers.Of(new Dictionary<string, LegCompiler>
                    {
                        ["CXX"] = LegCompiler.None("its build runs its CXX compiler as '/usr/bin/ccache' followed by 'g++'"),
                    })
                    : null,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(said, refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
    }

    /// <summary>
    /// A secret a name fills in is refused as one written out, before the first step runs: the argument
    /// list the log header and the process table hold is the filled-in one, and the guard read it as
    /// written, where it held only the name.
    /// </summary>
    [Fact]
    public async Task ASecretANameFillsIn_IsRefusedAsOneWrittenOut()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        WriteSecret(temp);
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), $"DB_URL=https://reader:{Secret}@db\n");

        var runner = new RunnerConfig
        {
            Phases =
            [
                Phase("harmless", "echo-args", ["one"]),
                Phase("leak", "echo-args", ["{DB_URL}"]),
            ],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, runner),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("Step 'leak' of runner 'corpus' puts a secret in its argument list", refusal.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));
        Assert.DoesNotContain(Secret, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    private static LegIdentity Identity(string os)
        => new(Leg, os, "x86_64", "gcc", "release", "gcc-release", "local", RunId);

    /// <summary>
    /// A step's contention watch knows the repository's other trees on the machine, as a build's does: a shared tool working
    /// in another tree's build directory of this leg's variant while the step runs is named as that tree's leg's, never
    /// warned of as one no declared leg accounts for.
    /// </summary>
    [Fact]
    public async Task ASharedToolWorkingInAnotherTreesBuildDirectory_IsNamedAsThatTreesLeg_WhileAStepRuns()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, $"""
            name: corpus
            steps:
              - name: measure
                watchContention: true
                run:
                  - ['{Child}', --version]
            """);

        var config = Config();
        config.Tools.Add(new ToolConfig { Name = Child });
        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs[Leg] = new LegConfig { Os = factory.Platform.PlatformKey, Processor = factory.Platform.Processor, Config = "release" };
        config.Contention.SharedResourceTools.Add("toolcc");
        var variant = Core.Build.VariantKey.For(config, config.Legs[Leg], factory.Platform.PlatformKey);
        var theirs = variant.DirectoryUnder(other.Path);
        var table = new QuietProcessTable(new Core.Platform.SampledProcess(7001, 9999, "toolcc", DateTimeOffset.UnixEpoch, $"toolcc \"{Path.Combine(theirs, "a.o")}\""));

        var result = await Service(factory, processTable: table).RunAsync(
            config,
            Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
            {
                BuildDirectory = variant.DirectoryUnder(temp.Path),
                Beside = new Core.Worktrees.RepositoryTreesFound([new Core.Worktrees.RepositoryTree(other.Path, "worktree o1/xa")]),
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Contains($"working in the build directory of worktree o1/xa's leg '{Leg}'", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    private static RunnerRunService Service(
        HarnessFactory factory,
        IProcessRunner? phases = null,
        Core.Platform.IProcessTable? processTable = null,
        IWatchKind? watch = null,
        IFileSystem? files = null)
        => new(
            new PhaseRunner(phases ?? factory.ProcessRunner, factory.FileSystem, factory.Output),
            new ActionFileParser(factory.FileSystem, factory.Output, factory.Platform),
            new ActionToolPolicy(factory.Platform),
            new ActionValuesReader(factory.FileSystem, factory.Output),
            new ExpectedExceptionMatcher(factory.Output),
            new RunCheckGate(factory.Output),
            new RunSegments(factory.FileSystem, factory.Output),
            new PredefinedActionRunner(factory.GitClient, factory.Output),

            // This machine's own watcher, unless a test says what watches: one that will not start, say.
            watch is null
                ? new InputFingerprint(factory.FileSystem, factory.Platform, factory.Output)
                : new InputFingerprint(factory.FileSystem, factory.Platform, watch),
            new ProcessSampler(processTable ?? factory.ProcessTable, factory.Platform, factory.Output),
            factory.GitClient,
            factory.Platform,
            files ?? factory.FileSystem,
            factory.Output);

    private static HarnessConfig Config() => new()
    {
        Defaults = new HarnessDefaults { StallSeconds = 0 },
    };

    /// <summary>
    /// A cleanDirectories entry reached through a link the leg's isolated work planted above it cleans nothing: the link is
    /// refused and whatever it points to is left, the leg said which link it was - the one recursive delete held from the
    /// tree, never from the cleaned directory's own place, for a directory the leg's own work writes could else point it
    /// outside by a link no rule refused.
    /// </summary>
    [Fact]
    public async Task ACleanedDirectoryReachedThroughALink_IsRefused_AndNothingOutsideTheTreeIsRemoved()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var victim = Directory.CreateDirectory(temp.Combine("outside", "victim")).FullName;
        Directory.CreateDirectory(Path.Combine(victim, "scratch"));
        await File.WriteAllTextAsync(Path.Combine(victim, "scratch", "precious.txt"), "precious", TestContext.Current.CancellationToken);
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("linked"), victim));

        var runner = new RunnerConfig { CleanDirectories = ["linked/scratch"], Phases = [Phase("measure", "echo-args", ["measured"], successPattern: "measured")] };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.True(File.Exists(Path.Combine(victim, "scratch", "precious.txt")), "the link's target was deleted through the link");
    }

    /// <summary>
    /// A cleaned directory's name at which a link stands is cleaned of the link itself, wherever it leads: one to nothing goes,
    /// so the runner makes its directory there, and one to a directory goes with what it leads to left whole. Red where the
    /// clean asks whether a directory is where the link leads, and one to nothing stays.
    /// </summary>
    /// <param name="leadsToNothing">Whether what the link leads to is gone.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACleanedDirectoryThatIsALink_IsRemovedAsItself_WhereverItLeads(bool leadsToNothing)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var target = Directory.CreateDirectory(temp.Combine("target")).FullName;
        var kept = temp.WriteFile(Path.Combine("target", "kept.txt"), "kept");
        var link = temp.Combine("scratch");
        TestLinks.DirectoryLink(link, target);

        if (leadsToNothing)
        {
            File.Delete(kept);
            Directory.Delete(target);
        }

        var runner = new RunnerConfig { CleanDirectories = ["scratch"], Phases = [Phase("measure", "echo-args", ["measured"], successPattern: "measured")] };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(PathKind.None, factory.FileSystem.KindOf(link));
        Assert.Equal(!leadsToNothing, File.Exists(kept));
    }

    /// <summary>
    /// On Linux and macOS a file a step kept as <c>a\b.txt</c> is one file of that name, and is named so - the path
    /// <c>sync --pull</c> takes and a sync of the run's artifacts carries - beside one in a directory. Red where the kept
    /// files were named by the configuration's reading, the backslash a separator: then it was named <c>a/b.txt</c>, a file
    /// no copy holds.
    /// </summary>
    [Fact]
    public void OnLinuxAndMacOs_AKeptFileWithABackslashInItsName_IsNamedAsTheOneFileItIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a backslash parts the names of every path.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("kept", @"a\b.txt"), "one name");
        temp.WriteFile(Path.Combine("kept", "c", "d.txt"), "two names");

        Assert.Equal(
            [@"kept/a\b.txt", "kept/c/d.txt"],
            KeptOutputs.Under(new HarnessFactory().FileSystem, temp.Path, temp.Combine("kept")));
    }

    /// <summary>
    /// On Linux and macOS a cleaned directory configured with a backslash - <c>out\run</c> - is the directory the check of
    /// it at load reads, <c>out/run</c>, as the configuration reads every path it writes: emptied before the run, so a
    /// runner that writes nothing this time never reports the last run's output as its own. Red where the clean joined it
    /// as this machine spells a path: a directory literally named <c>out\run</c>, absent, so nothing was cleaned. (On
    /// Windows a backslash parts the names anyway.)
    /// </summary>
    [Fact]
    public async Task OnLinuxAndMacOs_ACleanedDirectoryConfiguredWithABackslash_IsTheOneItsCheckReads()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a backslash parts the names of every path.");

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var old = temp.WriteFile(Path.Combine("out", "run", "old.txt"), "the last run's");

        var runner = new RunnerConfig { CleanDirectories = [@"out\run"], Phases = [Phase("measure", "echo-args", ["measured"], successPattern: "measured")] };

        var result = await Service(factory).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.False(File.Exists(old), "the last run's output was kept");
    }

    /// <summary>
    /// A run of <paramref name="runner"/> on the one leg, in <paramref name="temp"/>, whose host keeps its programs - as a
    /// host's report says where they are, after its PATH - in the directory of the dotnet running this suite, so a line
    /// naming <see cref="Child"/> starts that one where no PATH names any.
    /// </summary>
    private static RunnerRunRequest Request(TempDirectory temp, RunnerConfig runner) => new()
    {
        RunnerName = "corpus",
        Runner = runner,
        Leg = Leg,
        Layout = new HarnessLayout(temp.Path, temp.Path),
        RunId = RunId,
        RunDirectory = new HarnessLayout(temp.Path, temp.Path).RunDirectory(RunId),
        SegmentId = "s1",
        TreeRoot = temp.Path,
        ResolvedLegs = [Leg],
        ProgramDirectories = Path.IsPathFullyQualified(TestHost.DotnetExecutable) ? ProgramDirectories.After([Path.GetDirectoryName(TestHost.DotnetExecutable)!]) : ProgramDirectories.None,
    };

    /// <summary>
    /// A phase that runs this assembly as a child in <paramref name="mode"/>, exactly as the process
    /// tests do, so what the step says and what it exits with are what the test decided.
    /// </summary>
    private static RunnerPhase Phase(
        string name,
        string mode,
        IReadOnlyList<string> arguments,
        string? successPattern = null,
        bool continueOnError = false)
        => new()
        {
            Name = name,
            ContinueOnError = continueOnError,
            Command = [TestHost.DotnetExecutable, "exec", TestHost.AssemblyPath, .. arguments],
            Env = new EnvironmentVariables
            {
                [TestHost.ChildModeVariable] = mode,
            },
            SuccessPattern = successPattern,
        };

    /// <summary>
    /// A runner carrying an entry for the failure its only step produces, gated on one check.
    /// </summary>
    private static RunnerConfig Excusable() => new()
    {
        Phases = [Phase("measure", "exit", ["7"])],
        ExpectedExceptions =
        [
            new ExpectedException
            {
                ExceptionType = RunnerRunService.StepFailureType,
                Messages = ["exited 7"],
                Success = true,
                Warning = true,
                ResultCode = 0,
                Message = "a known confound",
                EarnedOn = "lin-gcc-release",
                EarnedAt = "2026-09-16",
                Mechanism = "the fixture server refuses the seventh connection of a session",
                Anchor = "D-TEST-RUNNER-GATE",
                RunChecks =
                [
                    new RunCheck
                    {
                        PredefinedRunner = "reproduce",
                        Expects = new RunCheckExpectation { Success = true },
                        MinStepsInFailureWindow = 1,
                        MinStepSeconds = 0,
                    },
                ],
            },
        ],
    };

    private static async Task WriteActionAsync(
        HarnessFactory factory,
        TempDirectory temp,
        string yaml,
        bool ignoreBuild = true,
        bool ignoreArtifacts = true)
    {
        WriteActionFile(temp, yaml);
        await RepositoryAsync(factory, temp, ignoreBuild, ignoreArtifacts);
    }

    private static void WriteActionFile(TempDirectory temp, string yaml)
        => temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"), yaml);

    /// <summary>
    /// Makes <paramref name="temp"/> a repository that ignores what a run writes, as init leaves one
    /// - or leaves out a rule, for a test about a repository whose .gitignore predates it. A run
    /// asks git before it writes an action's scratch, and a run always happens inside a repository,
    /// whose commits are made under the identity every test repository has.
    /// </summary>
    private static async Task RepositoryAsync(HarnessFactory factory, TempDirectory temp, bool ignoreBuild, bool ignoreArtifacts)
    {
        if (!Directory.Exists(temp.Combine(".git")))
        {
            await factory.RunGitAsync(temp.Path, ["init", "--quiet", "."], TestContext.Current.CancellationToken);
            HarnessFactory.HoldStill(temp.Path);
        }

        var rules = new List<string>();

        if (ignoreBuild)
        {
            rules.Add(HarnessLayout.ActionScratchIgnoreRule(HarnessLayout.ActionBuildDirectoryName));
        }

        if (ignoreArtifacts)
        {
            rules.Add(HarnessLayout.ActionScratchIgnoreRule(HarnessLayout.ActionArtifactsDirectoryName));
        }

        temp.WriteFile(".gitignore", string.Join("\n", rules) + "\n");
    }

    private static void WriteSecret(TempDirectory temp)
        => temp.WriteFile(
            Path.Combine(".harness-config", "runner", ".secrets", "ci.env"),
            $"HARNESS_TOKEN={Secret}\n");
}
