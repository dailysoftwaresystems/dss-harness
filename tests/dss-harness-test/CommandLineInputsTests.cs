using DssHarness.Core.Application.Legs;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// What <c>run --input name=value</c> accepts, what it refuses before anything is read, and what a
/// host running one of the run's legs is handed so it runs with the same values.
/// </summary>
public sealed class CommandLineInputsTests
{
    /// <summary>
    /// Each pair is split at its first '=', so a value may hold one, and spaces are the value's own.
    /// </summary>
    [Fact]
    public void Parse_ReadsEachPair_SplittingAtTheFirstEquals()
    {
        var given = CommandLineInputs.Parse(["root=corpus", "filter=a=b c", "flag=--version"]);

        Assert.Equal(["root", "filter", "flag"], given.Keys);
        Assert.Equal(["corpus", "a=b c", "--version"], given.Values);
    }

    /// <summary>
    /// A pair that names nothing, gives nothing, or gives a name a second value is refused with every
    /// problem named at once: an empty value is what an unset variable produces, and read as a value
    /// it would override the runner's .env with nothing.
    /// </summary>
    [Theory]
    [InlineData(new[] { "root" }, "--input 'root' is not name=value.")]
    [InlineData(new[] { "=corpus" }, "--input '=corpus' names no input.")]
    [InlineData(new[] { "root=" }, "--input 'root=' gives 'root' no value; leave it out to use the value the input has without it.")]
    [InlineData(new[] { "root=a", "root=b" }, "--input gives 'root' a value more than once.")]
    [InlineData(new[] { "root=a", "root=b", "root=c", "x" }, "--input gives 'root' a value more than once; --input 'x' is not name=value.")]
    public void Parse_Refuses_APairThatGivesNoValueOrOneTwice(string[] pairs, string expected)
    {
        var refusal = Assert.Throws<HarnessException>(() => CommandLineInputs.Parse(pairs));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(expected, refusal.Message);
    }

    /// <summary>
    /// A value goes to an input the action declares, matched exactly as a run line names it: one
    /// for any other name would change nothing while the command line said it had. Refused in the
    /// words of who gave it: --input, or an agent's run_runner call's inputs.
    /// </summary>
    [Fact]
    public void RequireDeclared_Refuses_AnInputTheActionDoesNotDeclare_NamingWhatItDoes()
    {
        var file = new ActionFile(
            "actions/corpus/corpus.yml",
            "corpus",
            null,
            [new ActionInput("root", "corpus", Required: false, null), new ActionInput("filter", null, Required: false, null)],
            [new ActionStep { Name = "measure", Commands = [new ActionCommand(4, ["dotnet", "--version"])] }]);

        CommandLineInputs.RequireDeclared("corpus", file, InputsGiven.Person(new Dictionary<string, string> { ["root"] = "x", ["filter"] = "y" }));
        CommandLineInputs.RequireDeclared("corpus", null, InputsGiven.Person(new Dictionary<string, string>()));

        var unknown = Assert.Throws<HarnessException>(() => CommandLineInputs.RequireDeclared(
            "corpus",
            file,
            InputsGiven.Person(new Dictionary<string, string> { ["Root"] = "x", ["root"] = "y", ["depth"] = "3" })));

        Assert.Equal(HarnessExit.UsageError, unknown.ExitCode);
        Assert.Equal(
            "--input names 'Root', 'depth', which 'actions/corpus/corpus.yml' does not declare under inputs; it declares root, filter.",
            unknown.Message);

        var none = Assert.Throws<HarnessException>(() => CommandLineInputs.RequireDeclared(
            "corpus",
            file with { Inputs = [] },
            InputsGiven.Person(new Dictionary<string, string> { ["root"] = "x" })));

        Assert.EndsWith("it declares none.", none.Message, StringComparison.Ordinal);

        var agents = Assert.Throws<HarnessException>(() => CommandLineInputs.RequireDeclared(
            "corpus",
            file,
            ActionKit.ByAnAgent(new Dictionary<string, string> { ["depth"] = "3" })));

        Assert.Equal(
            "the run_runner call's inputs name 'depth', which 'actions/corpus/corpus.yml' does not declare under inputs; it declares root, filter.",
            agents.Message);
    }

    /// <summary>
    /// A step's own inputs are read by that step alone, so a run that does not run it gives them nowhere
    /// to go: named on a plain run, a manual step's input is refused, and said as that step's. The
    /// action's own inputs, which every step reads, and the inputs of a step the run does run, are taken.
    /// </summary>
    [Fact]
    public void AnInputOfAStepTheRunLeavesOut_IsRefused_NamingTheStep()
    {
        var file = new ActionFile(
            "actions/corpus/corpus.yml",
            "corpus",
            null,
            [new ActionInput("root", "corpus", Required: false, null)],
            [
                new ActionStep { Name = "build", Commands = [new ActionCommand(4, ["dotnet", "--version"])] },
                new ActionStep
                {
                    Name = "bench",
                    Manual = true,
                    SuccessPattern = "^done",
                    Inputs = [new ActionInput("size", "25", Required: false, null)],
                    Commands = [new ActionCommand(8, ["dotnet", "--info"])],
                },
            ]);

        var plain = StepSelection.Default.Apply("corpus", file);
        var benchmarking = new StepSelection { ManualSteps = ["bench"] }.Apply("corpus", file);

        CommandLineInputs.RequireRead("corpus", plain, InputsGiven.Person(new Dictionary<string, string> { ["root"] = "x" }));
        CommandLineInputs.RequireRead("corpus", benchmarking, InputsGiven.Person(new Dictionary<string, string> { ["root"] = "x", ["size"] = "5" }));

        var refusal = Assert.Throws<HarnessException>(() => CommandLineInputs.RequireRead(
            "corpus",
            plain,
            InputsGiven.Person(new Dictionary<string, string> { ["size"] = "5", ["depth"] = "3" })));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal(
            "--input names 'depth', which 'actions/corpus/corpus.yml' does not declare under inputs; "
            + "--input names 'size', which only step(s) 'bench' reads, and this run of runner 'corpus' does not run it; "
            + "the steps this run runs read root.",
            refusal.Message);

        var agents = Assert.Throws<HarnessException>(() => CommandLineInputs.RequireRead(
            "corpus",
            plain,
            ActionKit.ByAnAgent(new Dictionary<string, string> { ["size"] = "5" })));

        Assert.Equal(
            "the run_runner call's inputs name 'size', which only step(s) 'bench' reads, and this run of runner 'corpus' does not run it; "
            + "the steps this run runs read root.",
            agents.Message);
    }

    /// <summary>
    /// A runner of phases has no file, so no inputs: a value given for one is refused, not dropped - in the words of who
    /// gave it.
    /// </summary>
    [Theory]
    [InlineData(InputsGivenBy.Person, "--input has nothing to give a value to")]
    [InlineData(InputsGivenBy.Agent, "the run_runner call's inputs have nothing to give a value to")]
    public void RequireDeclared_Refuses_AnyInput_ForARunnerOfPhases(InputsGivenBy givenBy, string nothing)
    {
        var refusal = Assert.Throws<HarnessException>(() => CommandLineInputs.RequireDeclared(
            "bench",
            null,
            ActionKit.GivenBy(givenBy, new Dictionary<string, string> { ["root"] = "x" })));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal($"Runner 'bench' runs phases of its own, which declare no inputs, so {nothing}.", refusal.Message);
    }

    /// <summary>
    /// A host running one of the run's legs is handed the runner, --time where it was asked for, and
    /// every input as it was given, one pair per option - which it reads back to the same values. A
    /// leg on another machine running the default where the command line gave a value would be a
    /// verdict about a run nobody asked for.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHostIsHandedTheSameRun_InputsAndAll(bool time)
    {
        var given = CommandLineInputs.Parse(["root=corpus", "filter=a=b c"]);

        var forwarded = RunnerRunService.RemoteArguments("probe", time, InputsGiven.Person(given), manualSteps: null);

        Assert.Equal(
            ["probe", .. time ? new[] { "--time" } : [], "--input=root=corpus", "--input=filter=a=b c"],
            forwarded);

        var pairs = forwarded
            .Where(argument => argument.StartsWith(CommandLineInputs.Option + "=", StringComparison.Ordinal))
            .Select(argument => argument[(CommandLineInputs.Option.Length + 1)..])
            .ToList();

        Assert.Equal(given, CommandLineInputs.Parse(pairs));
    }

    /// <summary>
    /// An agent's call's inputs are handed to a host saying whose they are, so the machine its leg runs on holds them to what
    /// an agent may give, by its own .env and secrets; a person's are handed as given, saying nothing more.
    /// </summary>
    [Fact]
    public void AnAgentsInputs_AreHandedToAHostSayingSo()
    {
        var given = CommandLineInputs.Parse(["size=5"]);

        Assert.Equal(
            ["probe", "--input=size=5", "--inputs-of-an-agent"],
            RunnerRunService.RemoteArguments("probe", time: false, ActionKit.ByAnAgent(given), manualSteps: null));
        Assert.Equal(["probe", "--input=size=5"], RunnerRunService.RemoteArguments("probe", time: false, InputsGiven.Person(given), manualSteps: null));
    }

    /// <summary>
    /// A run step's inputs are handed to a host saying they are a step's, with each whose value an agent produced named on
    /// its own, so the machine its leg runs on holds those to what an agent may give, by its own values - and what the host
    /// reads back is the same givers. One that says none an agent produced is a step's all the same.
    /// </summary>
    [Fact]
    public void ARunStepsInputs_AreHandedToAHostSayingWhichAnAgentProduced_AndReadBackSo()
    {
        var given = CommandLineInputs.Parse(["size=5", "root=src"]);
        var forwarded = RunnerRunService.RemoteArguments("probe", time: false, ActionKit.GivenBy(InputsGivenBy.Step, given, "size"), manualSteps: null);

        Assert.Equal(["probe", "--input=size=5", "--input=root=src", "--inputs-of-a-step", "--agent-made-input=size"], forwarded);
        Assert.Equal("Step: size", Said(CommandLineInputs.Read(["size=5", "root=src"], agent: false, step: true, ["size", "size"])));
        Assert.Equal(
            ["probe", "--input=size=5", "--input=root=src", "--inputs-of-a-step"],
            RunnerRunService.RemoteArguments("probe", time: false, ActionKit.GivenBy(InputsGivenBy.Step, given), manualSteps: null));
        Assert.Equal("Step: ", Said(CommandLineInputs.Read(["size=5", "root=src"], agent: false, step: true, [])));
        Assert.Equal("Agent: size, root", Said(CommandLineInputs.Read(["size=5", "root=src"], agent: true, step: false, [])));
        Assert.Equal("Person: ", Said(CommandLineInputs.Read(["size=5", "root=src"], agent: false, step: false, [])));

        static string Said(InputsGiven read)
            => $"{read.By}: {string.Join(", ", read.AgentMade)}";
    }

    /// <summary>
    /// A run of a runner hands a host running one of its legs its inputs with who gave them, as its own request holds them:
    /// a run step's with the names an agent produced the values of, an agent's call's saying so, a person's saying nothing.
    /// </summary>
    [Fact]
    public void ARunnersRun_HandsAHostItsInputsWithWhoGaveThem()
    {
        var given = CommandLineInputs.Parse(["size=5"]);
        var request = new RunnerLegsRequest { Directory = "tree", Runner = "probe", Inputs = InputsGiven.Person(given), ManualSteps = ["deep"] };

        Assert.Equal(
            ["probe", "--input=size=5", "--inputs-of-a-step", "--agent-made-input=size", "--manual-step=deep"],
            (request with { Inputs = ActionKit.GivenBy(InputsGivenBy.Step, given, "size") }).RemoteArguments());
        Assert.Equal(["probe", "--input=size=5", "--inputs-of-an-agent", "--manual-step=deep"], (request with { Inputs = ActionKit.ByAnAgent(given) }).RemoteArguments());
        Assert.Equal(["probe", "--input=size=5", "--manual-step=deep"], request.RemoteArguments());
    }

    /// <summary>
    /// What no line the harness writes says is refused as it is read: an agent's call and a step at once, a name an agent
    /// produced the value of without a step's, and one to which --input gives no value - each naming what it says.
    /// </summary>
    [Fact]
    public void GiversNoLineTheHarnessWritesSays_AreRefused()
    {
        string Refused(bool agent, bool step, string[] made)
        {
            var refusal = Assert.Throws<HarnessException>(() => CommandLineInputs.Read(["size=5"], agent, step, made));
            Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
            return refusal.Message;
        }

        Assert.Equal(
            "--inputs-of-an-agent and --inputs-of-a-step say two givers of one run's values, and a run's values have one.",
            Refused(agent: true, step: true, []));
        Assert.Equal(
            "--agent-made-input names an input whose value a run step read from what an agent produced, and only --inputs-of-a-step says the values are a run step's.",
            Refused(agent: false, step: false, ["size"]));
        Assert.Equal(
            "--agent-made-input names 'depth', 'root', to which --input gives no value.",
            Refused(agent: false, step: true, ["size", "depth", "root", "depth"]));
    }

    /// <summary>
    /// An empty value on a line the harness writes for an agent's call or a run step - an agent's empty list, which
    /// ActionInput.ListValue writes as no text - reaches a host as given and is read back as that there, so the leg there runs
    /// with no items as a leg here does; the same pair on a person's line is refused, as Parse refuses it.
    /// </summary>
    [Theory]
    [InlineData(InputsGivenBy.Agent, new[] { "--inputs-of-an-agent" })]
    [InlineData(InputsGivenBy.Step, new[] { "--inputs-of-a-step", "--agent-made-input=sources" })]
    public void AnEmptyValueTheHarnessWrites_IsReadBackAsGivenOnAHost_APersonsIsRefused(InputsGivenBy givenBy, string[] givers)
    {
        IReadOnlyDictionary<string, string> given = new Dictionary<string, string>(StringComparer.Ordinal) { ["sources"] = ActionInput.ListValue([], out _)!, ["size"] = "5" };
        string[] made = givenBy == InputsGivenBy.Step ? ["sources"] : [];
        var forwarded = RunnerRunService.RemoteArguments("probe", time: false, ActionKit.GivenBy(givenBy, given, made), manualSteps: null);
        List<string> pairs =
        [
            .. forwarded
                .Where(argument => argument.StartsWith(CommandLineInputs.Option + "=", StringComparison.Ordinal))
                .Select(argument => argument[(CommandLineInputs.Option.Length + 1)..]),
        ];

        var read = CommandLineInputs.Read(pairs, givenBy == InputsGivenBy.Agent, givenBy == InputsGivenBy.Step, made);
        var refusal = Assert.Throws<HarnessException>(() => CommandLineInputs.Read(pairs, agent: false, step: false, []));

        Assert.Equal(["probe", "--input=sources=", "--input=size=5", .. givers], forwarded);
        Assert.Equal(given, read.Values);
        Assert.Equal(givenBy, read.By);
        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Equal("--input 'sources=' gives 'sources' no value; leave it out to use the value the input has without it.", refusal.Message);
    }

    /// <summary>
    /// A host running one of the run's legs is handed the manual steps too, one option each, the option and its
    /// value one word as the tool writes every option it hands another of its processes (ToolCommandLine.Valued) -
    /// which it reads back to the same steps. A leg there running the runner's own steps where the command line
    /// named others would report on work nobody asked it to do.
    /// </summary>
    [Fact]
    public void AHostIsHandedTheManualStepsNamed()
    {
        var named = StepSelection.Names(["bench,profile"]);

        var forwarded = RunnerRunService.RemoteArguments("probe", time: false, InputsGiven.Person(CommandLineInputs.Parse(["size=5"])), named);

        Assert.Equal(["probe", "--input=size=5", "--manual-step=bench", "--manual-step=profile"], forwarded);

        var steps = forwarded
            .Where(argument => argument.StartsWith($"{StepSelection.Option}=", StringComparison.Ordinal))
            .Select(argument => argument[(StepSelection.Option.Length + 1)..])
            .ToList();

        Assert.Equal(named, StepSelection.Names(steps));
    }
}
