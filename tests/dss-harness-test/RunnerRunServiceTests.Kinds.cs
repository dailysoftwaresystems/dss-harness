using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

public sealed partial class RunnerRunServiceTests
{
    /// <summary>
    /// A run line's word that names a kinded input alone reaches the program as the words its kind gives the value: each
    /// item of a list of paths a word of its own, as the whole absolute path in the leg's tree - whatever directory the
    /// step runs in - a boolean's word or none, a path's absolute path; a choice inside a longer word fills it as its text.
    /// </summary>
    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task AKindedInput_ReachesItsProgramAsTheWordsItsKindGivesIt(string verbose)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        TestHost.StartableProgram(temp.Combine("sub", "tools"), "measure");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              sources:
                kind: list
                items: path
              verbose:
                kind: boolean
                whenTrue: --verbose
                whenFalse: ''
              mode:
                kind: choice
                values: [fast, full]
              report:
                kind: path
            steps:
              - name: measure
                workingDirectory: sub
                run:
                  - [tools/measure, '{sources}', '{verbose}', '--mode={mode}', '{report}']
            """);

        var config = Config();
        var steps = new ArgumentsSeen();
        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["sources"] = "a/one.txt  b/two.txt",
                ["verbose"] = verbose,
                ["mode"] = "full",
                ["report"] = "out/report.json",
            }),
        };

        var result = await Service(factory, steps).RunAsync(config, request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal<IReadOnlyList<string>>(
            [
                [
                    temp.Combine("a", "one.txt"),
                    temp.Combine("b", "two.txt"),
                    .. verbose == "true" ? new[] { "--verbose" } : [],
                    "--mode=full",
                    temp.Combine("out", "report.json"),
                ],
            ],
            steps.Seen);
    }

    /// <summary>
    /// A commit an input names is asked of git in the leg's tree, and a path that declares it exists of the tree, as the
    /// leg's runner starts and whoever gave them: one the tree does not hold is refused, each named - a step's own with its
    /// step, as its input and step make the name (TakenInput.Named) - before the first step and as a usage error; a commit
    /// and a path it holds run.
    /// </summary>
    [Fact]
    public async Task ACommitOrAnExistingPathTheTreeDoesNotHold_IsRefusedBeforeTheFirstStep()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              base:
                kind: commit
            steps:
              - name: measure
                inputs:
                  corpus:
                    kind: path
                    exists: true
                run:
                  - [tools/measure, '{base}', '{corpus}']
            """);

        temp.WriteFile(Path.Combine("corpus", "small.json"), "{}");
        TestHost.StartableProgram(temp.Combine("tools"), "measure");
        await factory.CommitAllAsync(temp.Path, "base", TestContext.Current.CancellationToken);

        var head = await factory.GitClient.ResolveCommitAsync(temp.Path, "HEAD", TestContext.Current.CancellationToken);
        var config = Config();
        var absent = new string('0', 39) + "1";

        RunnerRunRequest Given(string commit, string corpus) => Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal) { ["base"] = commit, ["corpus"] = corpus }),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory, new ArgumentsSeen()).RunAsync(config, Given(absent, "corpus/large"), TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' declares what its inputs take, and this run's are not that: input 'base' names the commit '{absent}' in the tree "
                + $"at '{temp.Path}', which begins the id of no commit the repository holds; input 'corpus' of step 'measure' names 'corpus/large', which the tree at '{temp.Path}' does "
                + "not hold, and it declares that it exists. Nothing was run.",
            refusal.Message);
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "runs", RunId)));

        // One that is there and cannot be looked at is not one the tree does not hold: the look's own failure, before the first step.
        var unseen = new ArgumentsSeen();
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Service(factory, unseen, files: new UnlookedAt(factory.FileSystem, temp.Combine("corpus", "small.json")))
                .RunAsync(config, Given(head!, "corpus/small.json"), TestContext.Current.CancellationToken));

        Assert.Equal($"{UnlookedAt.Why}.", denied.Message);
        Assert.Empty(unseen.Seen);

        var steps = new ArgumentsSeen();
        var result = await Service(factory, steps).RunAsync(config, Given(head!, "corpus/small.json"), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal<IReadOnlyList<string>>([[head!, temp.Combine("corpus", "small.json")]], steps.Seen);
    }

    /// <summary>
    /// A commit input names a commit by its id or the start of it, read by the object's id alone: the step is given the full
    /// id of the one commit whose id begins with it - the action's input's and the step's own alike - and a branch spelled
    /// in hex - which git's own reading of a name takes before any object's id - never answers for one: no commit's id
    /// begins with it, so it is refused as a commit the tree does not hold.
    /// </summary>
    [Fact]
    public async Task ACommitsStart_FillsItsFullId_AndABranchSpelledInHexNeverAnswers()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              base:
                kind: commit
            steps:
              - name: measure
                inputs:
                  tip:
                    kind: commit
                run:
                  - [tools/measure, '{base}', '{tip}']
            """);

        TestHost.StartableProgram(temp.Combine("tools"), "measure");
        await factory.CommitAllAsync(temp.Path, "base", TestContext.Current.CancellationToken);

        var head = await factory.GitClient.ResolveCommitAsync(temp.Path, "HEAD", TestContext.Current.CancellationToken);
        const string Hex = "abcdef12";
        var branched = await factory.GitClient.RunAsync(temp.Path, ["branch", Hex], cancellationToken: TestContext.Current.CancellationToken);

        RunnerRunRequest Given(string commit) => Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal) { ["base"] = commit, ["tip"] = head![..8] }),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory, new ArgumentsSeen()).RunAsync(Config(), Given(Hex), TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));
        var steps = new ArgumentsSeen();
        var result = await Service(factory, steps).RunAsync(Config(), Given(head![..7]), TestContext.Current.CancellationToken);

        Assert.Equal((true, HarnessExit.UsageError, LegVerdict.Passed), (branched.Succeeded, refusal.ExitCode, result.Verdict.Verdict));
        Assert.Equal(
            $"'{path}' declares what its inputs take, and this run's are not that: input 'base' names the commit '{Hex}' in the tree "
                + $"at '{temp.Path}', which begins the id of no commit the repository holds. Nothing was run.",
            refusal.Message);
        Assert.Equal<IReadOnlyList<string>>([[head!, head!]], steps.Seen);
    }

    /// <summary>
    /// The runner's own env reaches every step its action runs: one of its variables that chooses what runs and hands code
    /// (GIT_SSH_COMMAND naming ssh) makes a kinded value among the words of any line refused as the run starts, before any
    /// step runs, the variable named; one that hands none (PAGER naming less) leaves the line plain, and it runs. Red where
    /// the runner's env is passed over as the run starts (ActionFileParser.RefuseHandedKinds, from VetStepsAsync).
    /// </summary>
    [Fact]
    public async Task AKindedValue_OnALineTheRunnersEnvHandsCode_IsRefusedBeforeAnyStepRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        TestHost.StartableProgram(temp.Combine("tools"), "measure");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              report:
                kind: path
            steps:
              - name: measure
                run:
                  - [tools/measure, '{report}']
            """);

        RunnerRunRequest Given(string name, string value) => Request(
            temp,
            new RunnerConfig
            {
                Action = "corpus/corpus.yml",
                Env = new EnvironmentVariables { [name] = value },
            }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal) { ["report"] = "out/report.json" }),
        };

        var steps = new ArgumentsSeen();
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory, steps).RunAsync(Config(), Given("GIT_SSH_COMMAND", "ssh -i key"), TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' has 1 problem(s):{Environment.NewLine}  - line 8: [\"tools/measure\", \"{{report}}\"] places {{report}} among the words of measure, "
                + "given GIT_SSH_COMMAND by its runner's env, which git runs as a program or a command line of its own - its ssh, editor, pager, askpass, "
                + "diff or proxy, a command line ssh reads; input 'report' is a path, whose value stands only as a word of its own, whole, after the name of "
                + "a program that runs none of its words as code or as a command.",
            refusal.Message);
        Assert.Empty(steps.Seen);

        var result = await Service(factory, steps).RunAsync(Config(), Given("PAGER", "less"), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal<IReadOnlyList<string>>([[temp.Combine("out", "report.json")]], steps.Seen);
    }

    /// <summary>
    /// A line's program word a name of the runner's .env fills is the program its value names as the run starts: a kinded
    /// value among the words of {PY}, the .env making it python, is refused before any step runs, the line and python named;
    /// the .env making it a plain program, the line runs with the value as a word of its own. The step runs on this
    /// machine's system alone, which the .env fills. Red where the run judges the line on its words as written
    /// (ActionFileParser.RefuseHandedKinds given the .env's values, from VetStepsAsync), or as another system's.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKindedValue_AmongTheWordsOfAProgramTheEnvFileNames_IsJudgedByThatProgram(bool python)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        TestHost.StartableProgram(temp.Combine("tools"), "measure");
        temp.WriteFile(Path.Combine(".harness-config", "runner", ".env", "ci.env"), python ? "PY=python\n" : "PY=tools/measure\n");

        await WriteActionAsync(factory, temp, $$"""
            name: corpus
            inputs:
              report:
                kind: path
            steps:
              - name: measure
                runOn: [{{factory.Platform.PlatformKey}}]
                run:
                  - ['{PY}', '{report}']
            """);

        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Identity = Identity(factory.Platform.PlatformKey),
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal) { ["report"] = "out/report.json" }),
        };
        var steps = new ArgumentsSeen();

        if (!python)
        {
            var result = await Service(factory, steps).RunAsync(Config(), request, TestContext.Current.CancellationToken);

            Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
            Assert.Equal<IReadOnlyList<string>>([[temp.Combine("out", "report.json")]], steps.Seen);
            return;
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory, steps).RunAsync(Config(), request, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("line 9: [\"{PY}\", \"{report}\"] places {report} among the words of '{PY}', which is python, which runs code its words hand it", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(steps.Seen);
    }

    /// <summary>
    /// A path an action's input names reaches its steps' environment - where a harness/read-inputs step hands the inputs
    /// there - as the whole absolute path in the leg's tree its words name, whatever directory the step runs in, and a list's
    /// items one to a line, a path's absolute; every other value as given (ActionInput.Handed, which PredefinedActionRunner
    /// asks).
    /// </summary>
    [Fact]
    public async Task AnActionsPathInput_ReachesItsStepsEnvironment_AsTheWholePathInTheTree_WhereverTheStepRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        TestHost.StartableProgram(temp.Combine("sub", "tools"), "measure");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              sources:
                kind: list
                items: path
              report:
                kind: path
              size:
                kind: integer
              note: {}
            steps:
              - name: read
                uses: harness/read-inputs
              - name: measure
                workingDirectory: sub
                run:
                  - [tools/measure, '{report}']
            """);

        var steps = new ArgumentsSeen();
        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = InputsGiven.Person(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["sources"] = "a/one.txt  b/two.txt",
                ["report"] = "out/report.json",
                ["size"] = "3",
                ["note"] = "a/one.txt",
            }),
        };

        var result = await Service(factory, steps).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal<IReadOnlyList<string>>([[temp.Combine("out", "report.json")]], steps.Seen);
        Assert.Equal<IReadOnlyList<string>>(
            [
                [
                    "INPUT_NOTE=a/one.txt",
                    "INPUT_REPORT=" + temp.Combine("out", "report.json"),
                    "INPUT_SIZE=3",
                    "INPUT_SOURCES=" + temp.Combine("a", "one.txt") + "\n" + temp.Combine("b", "two.txt"),
                ],
            ],
            steps.Inputs);
    }

    /// <summary>
    /// The place tables an agent's values are given with judge each path one names as each leg the runner runs starts too,
    /// before any step runs - the last line of defence, whatever was judged where the run was started: a path they refuse is
    /// refused naming it and why, nothing started; one they let through runs as a word of its own. A run step's value read
    /// from the person's own configuration is never asked of them. Red where the runner's run is handed the values without
    /// the tables they were given with (RunnerRunRequest.Inputs, asked by ActionInputs.Resolve through InputsGiven.Refusal).
    /// </summary>
    [Fact]
    public async Task AnAgentsPath_IsJudgedByItsPlaceTables_AsTheLegStarts()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        TestHost.StartableProgram(temp.Combine("tools"), "measure");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              report:
                kind: path
                access: write
            steps:
              - name: measure
                run:
                  - [tools/measure, '{report}']
            """);

        var asked = new List<(string, PathAccess)>();

        string? Kept(string path, PathAccess access)
        {
            asked.Add((path, access));
            return path.StartsWith("kept/", StringComparison.Ordinal) ? "the policy keeps it" : null;
        }

        // Each run an attempt of its own, under an id of its own: two sharing one would record their work into each other.
        var ids = new Queue<string>(["20260916-100000-0a1b2c3d", "20260916-100001-0a1b2c3d", "20260916-100002-0a1b2c3d"]);

        RunnerRunRequest Given(InputsGiven inputs)
        {
            var id = ids.Dequeue();

            return Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
            {
                Inputs = inputs,
                RunId = id,
                RunDirectory = new HarnessLayout(temp.Path, temp.Path).RunDirectory(id),
            };
        }

        var steps = new ArgumentsSeen();
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Service(factory, steps).RunAsync(Config(), Given(InputsGiven.Agent(new Dictionary<string, string> { ["report"] = "kept/report.json" }, Kept)), TestContext.Current.CancellationToken));
        var path = factory.FileSystem.ResolveLinks(temp.Combine(".harness-config", "runner", "actions", "corpus", "corpus.yml"));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            $"'{path}' declares what its inputs take, and this run's are not that: input 'report', given by an agent's call, names "
                + "'kept/report.json', which the agent may not write: the policy keeps it. Nothing was run.",
            refusal.Message);
        Assert.Empty(steps.Seen);

        var result = await Service(factory, steps).RunAsync(Config(), Given(InputsGiven.Agent(new Dictionary<string, string> { ["report"] = "out/report.json" }, Kept)), TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal<IReadOnlyList<string>>([[temp.Combine("out", "report.json")]], steps.Seen);
        Assert.Equal([("kept/report.json", PathAccess.Write), ("out/report.json", PathAccess.Write)], asked);

        asked.Clear();
        var configured = await Service(factory, steps).RunAsync(
            Config(),
            Given(InputsGiven.Step(new Dictionary<string, string> { ["report"] = "kept/report.json" }, [], Kept)),
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, 0), (configured.Verdict.Verdict, asked.Count));
    }

    /// <summary>
    /// An agent's empty list - no items, which ActionInput.ListValue writes as no text - is a value given: the run line's word
    /// that names it alone is filled with no word at all, never the input's default, as a host reading the value back runs it
    /// (CommandLineInputsTests.AnEmptyValueTheHarnessWrites_IsReadBackAsGivenOnAHost_APersonsIsRefused).
    /// </summary>
    [Fact]
    public async Task AnAgentsEmptyList_FillsTheWordNamingItWithNone()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        TestHost.StartableProgram(temp.Combine("tools"), "measure");

        await WriteActionAsync(factory, temp, """
            name: corpus
            inputs:
              sources:
                kind: list
                items: path
                default: a/one.txt
            steps:
              - name: measure
                run:
                  - [tools/measure, '{sources}', --end]
            """);

        var steps = new ArgumentsSeen();
        var request = Request(temp, new RunnerConfig { Action = "corpus/corpus.yml" }) with
        {
            Inputs = ActionKit.ByAnAgent(new Dictionary<string, string>(StringComparer.Ordinal) { ["sources"] = ActionInput.ListValue([], out _)! }),
        };

        var result = await Service(factory, steps).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal<IReadOnlyList<string>>([["--end"]], steps.Seen);
    }

    /// <summary>Records the arguments and the INPUT_ variables of each step it is asked to start, and starts none.</summary>
    private sealed class ArgumentsSeen : IProcessRunner
    {
        private readonly List<IReadOnlyList<string>> _seen = [];
        private readonly List<IReadOnlyList<string>> _inputs = [];

        /// <summary>Each step's arguments, in the order asked.</summary>
        public IReadOnlyList<IReadOnlyList<string>> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        /// <summary>Each step's INPUT_ variables, as <c>NAME=value</c> in ordinal order, in the order asked.</summary>
        public IReadOnlyList<IReadOnlyList<string>> Inputs
        {
            get
            {
                lock (_seen)
                {
                    return [.. _inputs];
                }
            }
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            lock (_seen)
            {
                _seen.Add(request.Arguments);
                _inputs.Add(
                [
                    .. request.Environment
                        .Where(variable => variable.Key.StartsWith(ActionInputs.VariableOf(string.Empty), StringComparison.Ordinal))
                        .Select(variable => $"{variable.Key}={variable.Value}")
                        .Order(StringComparer.Ordinal),
                ]);
            }

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
