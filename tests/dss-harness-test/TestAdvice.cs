using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The advisor every workflow a run is started of names (V43) and every question the engine raises is recommended by,
/// for tests whose fixtures are about something else: the block a definition or a workflow file that names none is
/// given - the agent and prompt names init writes, on the configuration's default tier - with the files it names, the
/// providers init writes for it to run on, and a runner that answers every asking at once with no recommendation,
/// spending nothing - so a question is asked as it is in a run, its recommendation sought and said not obtained, and
/// nothing else of the test's run changes.
/// </summary>
internal static class TestAdvice
{
    /// <summary>The advisor block a test's definition is given where it names none: the agent and prompt init writes, its model the configuration's default tier.</summary>
    public static FlowAdvisor Advisor { get; } = new("advisor", "prompts/recommend.md", Tier: null, Model: null, Effort: null, Client: null);

    /// <summary>Why the test's advisor obtains no recommendation, as every question it is asked of says it.</summary>
    public const string NotObtained = "the test's advisor recommends nothing";

    /// <summary>The test's advisor as a workflow file names it at its top level: <see cref="Advisor"/>'s agent and prompt.</summary>
    public const string Block = "advisor:\n  agent: advisor\n  prompt: prompts/recommend.md\n";

    /// <summary>
    /// The files <see cref="Block"/> names, by their paths in the workflow's directory: an agent definition that only
    /// reads, and a prompt that reads the question - each as the definition's check holds it to be there.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["agents/advisor.md"] = "---\nname: advisor\ndescription: Recommends an answer to a question a run puts to a person\nwrites: false\n---\nYou recommend the answer you would give, and why.\n",
        ["prompts/recommend.md"] = "Recommend an answer to the question of {question.step}: {question.problem}\n\nThe answers: {question.answers}\n",
    };

    /// <summary>
    /// A configuration declaring <paramref name="workflows"/> and the agent providers init writes - their tiers and the
    /// default tier with them - as a repository init made holds them: the advisor every workflow names runs on a model,
    /// and a configuration that declares none refuses it (V38), as it refuses any agent of a workflow.
    /// </summary>
    /// <param name="workflows">The workflows the configuration declares.</param>
    public static DssHarness.Core.Configuration.HarnessConfig Config(params string[] workflows)
        => new()
        {
            Workflows = [.. workflows],
            Defaults = new() { AgentTier = AgentTier },
            Providers = Providers,
            TierConfig = TierConfig,
        };

    /// <summary>The default tier init writes (<see cref="Config"/>), for a test that builds its own configuration.</summary>
    public static string? AgentTier => DssHarness.Core.Agents.AgentProviderTemplates.Read().AgentTier;

    /// <summary>The agent providers init writes (<see cref="Config"/>), a list of the test's own each time.</summary>
    public static List<DssHarness.Core.Configuration.AgentProviderConfig> Providers => [.. DssHarness.Core.Agents.AgentProviderTemplates.Read().Providers];

    /// <summary>The tiers init writes (<see cref="Config"/>), a table of the test's own each time.</summary>
    public static Dictionary<string, List<string>> TierConfig
        => new(DssHarness.Core.Agents.AgentProviderTemplates.Read().TierConfig, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="workflow"/>, a workflow file's text, as a run is started of it: naming the test's advisor at its
    /// top level, after its name, where it names none (<see cref="NamesOne"/>), and as written where it names one.
    /// </summary>
    /// <param name="workflow">The file's text.</param>
    public static string Named(string workflow)
    {
        if (NamesOne(workflow))
        {
            return workflow;
        }

        var lines = workflow.Split('\n').ToList();
        var name = lines.FindIndex(line => line.StartsWith("name:", StringComparison.Ordinal));
        var end = workflow.Contains("\r\n", StringComparison.Ordinal) ? "\r" : string.Empty;
        lines.InsertRange(name + 1, Block.TrimEnd('\n').Split('\n').Select(line => line + end));
        return string.Join('\n', lines);
    }

    /// <summary>The files a run of <paramref name="workflow"/> reads of the test's advisor: <see cref="Files"/> where <see cref="Named(string)"/> names it, none where the workflow names its own.</summary>
    /// <param name="workflow">The file's text, as the test wrote it.</param>
    public static IReadOnlyDictionary<string, string> FilesOf(string workflow)
        => NamesOne(workflow) ? new Dictionary<string, string>(StringComparer.Ordinal) : Files;

    /// <summary>
    /// Writes <paramref name="workflow"/> as the file of the workflow <paramref name="name"/> in <paramref name="repository"/>'s
    /// workflows directory, as a run is started of it (<see cref="Named(string)"/>), with the files of the test's advisor beside it
    /// where that is the advisor it names.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="name">The workflow's name, which is its directory's and its file's.</param>
    /// <param name="workflow">The file's text, as the test wrote it.</param>
    public static void WriteWorkflow(TempDirectory repository, string name, string workflow)
    {
        repository.WriteFile($".harness-config/workflows/{name}/{name}.yml", Named(workflow));

        foreach (var (path, text) in FilesOf(workflow))
        {
            repository.WriteFile($".harness-config/workflows/{name}/{path}", text);
        }
    }

    /// <summary>
    /// Writes <paramref name="workflow"/> at <paramref name="file"/>, a workflow's file, as a run is started of it
    /// (<see cref="Named(string)"/>), with the files of the test's advisor in its directory where that is the advisor it names.
    /// </summary>
    /// <param name="file">The workflow's file, its full path.</param>
    /// <param name="workflow">The file's text, as the test wrote it.</param>
    public static void WriteWorkflowFile(string file, string workflow)
    {
        var directory = Path.GetDirectoryName(file)!;

        Directory.CreateDirectory(directory);
        File.WriteAllText(file, Named(workflow));

        foreach (var (path, text) in FilesOf(workflow))
        {
            var written = Path.Combine([directory, .. path.Split('/')]);

            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, text);
        }
    }

    /// <summary>Whether <paramref name="workflow"/> names an advisor of its own at its top level.</summary>
    /// <param name="workflow">The file's text.</param>
    public static bool NamesOne(string workflow)
        => workflow.Split('\n').Any(line => line.StartsWith("advisor:", StringComparison.Ordinal));

    /// <summary>A runner that answers every asking at once, recommending nothing and spending nothing.</summary>
    public static IFlowAdvisorRunner None { get; } = new Nothing();

    /// <summary>
    /// <paramref name="definition"/> as a run is started of it: with the test's advisor where it names none, its own
    /// where it names one.
    /// </summary>
    /// <param name="definition">A test's definition.</param>
    public static WorkflowDefinition Named(WorkflowDefinition definition)
        => definition.Advisor is null ? definition with { Advisor = Advisor } : definition;

    /// <summary>
    /// A run of <paramref name="definition"/> as a session of a run is built: its workflow naming an advisor - the test's,
    /// where it names none (<see cref="Named(WorkflowDefinition)"/>) - and given a runner for it - the test's own, where it gives one, else
    /// <see cref="None"/> - so every question its steps raise is recommended before it is asked, as a run's is. Every other
    /// argument is the coordinator's own, by the same names and in the same order; <paramref name="startAsking"/> starts its
    /// askings of the advisor (<see cref="FlowCoordinator.StartAsking"/>), on the thread pool where none is given;
    /// <paramref name="beforeTheDriveEnds"/> and <paramref name="beforeTheStopStands"/> are what a test does at those two
    /// moments (<see cref="FlowCoordinator.BeforeTheDriveEnds"/>, <see cref="FlowCoordinator.BeforeTheStopStands"/>); and
    /// <paramref name="leftWaiting"/> what it does with each step the loop decides not to start yet
    /// (<see cref="FlowCoordinator.LeftWaiting"/>); <paramref name="walkCounted"/> what it does with the work of each admission walk,
    /// of each look of the wait over a runner that outlived its attempt, of each ask whether the always phase begins, and of
    /// the schedule's turn as a failure begins to end the run and as the always phase begins
    /// (<see cref="FlowCoordinator.WalkCounted"/>); <paramref name="adviceCounted"/> what it does with the work of each pass's taking of what
    /// the loop read of its askings (<see cref="FlowCoordinator.AdviceCounted"/>); <paramref name="heldAsked"/> what it does with how many steps each asking of
    /// what holds them asks (<see cref="FlowCoordinator.HeldAsked"/>); and
    /// <paramref name="beforeTheAdviceIsWaitedFor"/> and
    /// <paramref name="beforeTheDeletionsAreWaitedFor"/> what it does as the session's end begins each of its two waits
    /// (<see cref="FlowCoordinator.BeforeTheAdviceIsWaitedFor"/>, <see cref="FlowCoordinator.BeforeTheDeletionsAreWaitedFor"/>);
    /// and <paramref name="beforeATakenAskIsMade"/> what it does between a poll's take and the engine's ask
    /// (<see cref="FlowCoordinator.BeforeATakenAskIsMade"/>); and <paramref name="fixPartMade"/> what it does with the place of each
    /// issue whose part of the holds of a fix is made (<see cref="FlowCoordinator.FixPartMade"/>).
    /// A <c>pause</c> step's question is advised at once, and where <paramref name="adviceMoment"/> says a time, once it has
    /// stood it (<see cref="FlowCoordinator.AdviceMoment"/>).
    /// Whatever it says of a step - to the step's agent, in an error, a question - is held to the step's spelling
    /// (<see cref="SaidKeys"/>).
    /// Every change it makes, with records or none, is held to the steps the changes before it said, and the engine, once the
    /// test is done with it, against the run read from nothing (<see cref="NothingUnsaid"/>) - each change at the cost of what
    /// it changed, the engine read whole once, so a run of any length is held so, a chain of handlers 100,000 long among them -
    /// and, written to a run's own records, whatever a row stands over them, read back as the run it holds
    /// (<see cref="StepsLogHeld"/>) - then told to <paramref name="taken"/>, as it was taken, where one is given; and everything
    /// its schedule does is held to its rules written plainly (<see cref="NothingOutOfTurn"/>), each turn at the cost of what
    /// the schedule looks at, then told to <paramref name="scheduled"/>, where one is given.
    /// </summary>
    public static FlowCoordinator Coordinator(
        WorkflowDefinition definition,
        IFlowStepRunner runner,
        IFlowRunnerFacts runnerFacts,
        TimeProvider? clock = null,
        IReadOnlyDictionary<string, string>? inputs = null,
        IFlowRecords? records = null,
        FlowResumeState? resume = null,
        string? runName = null,
        FlowRunPlace? place = null,
        IReadOnlyDictionary<string, string>? agentModels = null,
        Func<string?, string, string>? workflowFile = null,
        Func<string, string, CancellationToken, Task<DssHarness.Core.Results.CommandOutcome>>? deleteAgent = null,
        IFlowAdvisorRunner? advisor = null,
        IFlowStreamAccount? streamAccount = null,
        Func<FlowUpdatesFile?>? updates = null,
        Func<string, string?>? workflowFileIfThere = null,
        Func<FlowInstance, string, string?>? runFacts = null,
        Func<string, bool>? agentLive = null,
        Func<string, bool>? startTreeDirectories = null,
        Func<Func<Task<FlowAdvice>>, Task<FlowAdvice>>? startAsking = null,
        Action? beforeTheDriveEnds = null,
        Action? beforeTheStopStands = null,
        Action<FlowInstance, IReadOnlyList<string>>? leftWaiting = null,
        Action<long>? walkCounted = null,
        Action<int>? heldAsked = null,
        Action<long>? adviceCounted = null,
        Action? beforeTheAdviceIsWaitedFor = null,
        Action? beforeTheDeletionsAreWaitedFor = null,
        Action? beforeATakenAskIsMade = null,
        Action<FlowSnapshot>? taken = null,
        Action<FlowTurn, FlowCoordinator.ScheduleView>? scheduled = null,
        Action<int>? fixPartMade = null,
        Func<FlowInstance, Task>? earlyAnswerHeld = null,
        Func<string?>? newestCommit = null,
        Action<IReadOnlyList<FlowInstance>>? seatsLetGo = null,
        TimeSpan? adviceMoment = null,
        Action? asTheLoopsWaitTurns = null)
    {
        var named = Named(definition);

        if (runner is IKeepsStarts starts && records is RecordsOver { Crashes: { } crashing })
        {
            runner = new RunnerOfAProcess(runner, starts, crashing);
        }

        return Held(runner, (held, looks) => SaidKeys.Watch(new(
            named,
            SaidKeys.Held(held),
            runnerFacts,
            clock,
            inputs,
            records is null ? null : looks.Records!(records),
            resume,
            runName,
            place,
            named.ModelsOf(agentModels),
            workflowFile,
            deleteAgent,
            advisor ?? None,
            streamAccount,
            updates,
            workflowFileIfThere,
            runFacts,
            agentLive,
            startTreeDirectories,
            newestCommit)
        {
            StartAsking = startAsking ?? FlowCoordinator.OnThePool,
            Looks = looks with
            {
                BeforeTheDriveEnds = beforeTheDriveEnds + looks.BeforeTheDriveEnds,
                Taken = (snapshot, whole) =>
                {
                    looks.Taken!(snapshot, whole);
                    taken?.Invoke(snapshot);
                },
                Scheduled = looks.Scheduled + scheduled,
                AdviceMoment = adviceMoment ?? looks.AdviceMoment,
                AsTheLoopsWaitTurns = looks.AsTheLoopsWaitTurns + asTheLoopsWaitTurns,
            },
            BeforeTheStopStands = beforeTheStopStands,
            LeftWaiting = leftWaiting,
            WalkCounted = walkCounted,
            HeldAsked = heldAsked,
            SeatsLetGo = seatsLetGo,
            AdviceCounted = adviceCounted,
            BeforeTheAdviceIsWaitedFor = beforeTheAdviceIsWaitedFor,
            BeforeTheDeletionsAreWaitedFor = beforeTheDeletionsAreWaitedFor,
            BeforeATakenAskIsMade = beforeATakenAskIsMade,
            FixPartMade = fixPartMade,
            EarlyAnswerHeld = earlyAnswerHeld,
        }));
    }

    /// <summary>
    /// The engine <paramref name="make"/> makes with the looks made for it alone (<see cref="Looks"/>) and with
    /// <paramref name="runner"/> as they hold it (<see cref="FlowLooks.Runner"/>) - whose starts each wait of a row on the run
    /// is kept in - handed to them as made (<see cref="FlowLooks.Made"/>), so they read it whole once the test is done with it:
    /// the one way a test makes an engine, so none is looked at with its runner's starts unknown.
    /// </summary>
    /// <param name="runner">What runs the engine's steps, as the test wrote it.</param>
    /// <param name="make">Makes the engine with the runner and the looks it is handed: the looks its own, or with the test's beside them.</param>
    public static FlowCoordinator Held(IFlowStepRunner runner, Func<IFlowStepRunner, FlowLooks, FlowCoordinator> make)
    {
        var looks = Looks();
        var engine = make(looks.Runner!(runner), looks);
        looks.Made!(engine);
        return engine;
    }

    /// <summary>
    /// What holds one engine, made for that engine alone: each snapshot it takes against the steps the changes before it said,
    /// and the engine once the test is done with it against the run read from nothing (<see cref="NothingUnsaid"/>, read whole
    /// once: <see cref="SaidKeys.WholeRead"/>, handed the engine as it is made, <see cref="FlowLooks.Made"/>), each thing its schedule does against its rules written plainly
    /// (<see cref="NothingOutOfTurn"/>), the sets it keeps of its instances against a look at each instance a change said, and at
    /// the end against a look over every instance (<see cref="KeptLooks"/>, told of each change and each turn), and each write that reaches the run's own records against what a reader then reads
    /// (<see cref="StepsLogHeld"/>, and read whole as each drive ends, <see cref="StepsLogHeld.HoldWhole"/>), with what each step's runner is handed of the run's steps as it is asked
    /// (<see cref="StepsLogHeld.Asked"/>); and the starts the test's runner holds are told when each session of the engine begins
    /// and ends, so a row's wait for a start ends with the session it waits in, and each time what its loop waits on may have
    /// turned, so a row's wait fails once the run goes quiet without it (<see cref="StepStarts"/>). Every engine a test
    /// makes is held by it: here (<see cref="Held"/>), a row's own among them, and where <see cref="FlowService"/> makes one
    /// (<see cref="FlowService.Looks"/>).
    /// </summary>
    internal static FlowLooks Looks()
    {
        StepsLogHeld? held = null;
        StepStarts? starts = null;
        FlowCoordinator? made = null;
        var kept = new KeptLooks();
        var unsaid = new NothingUnsaid(kept.Said);
        var turns = new NothingOutOfTurn(kept);
        var whole = new SaidKeys.WholeRead(unsaid.End, kept.End, turns.End);

        return new(
            (taken, read) =>
            {
                whole.Looked();
                unsaid.Look(taken, read);
            },
            turns.Look,
            records =>
            {
                var over = StepsLogHeld.Over(records);
                held = StepsLogHeld.Beneath(over);
                return over;
            },
            runner =>
            {
                starts = StepStarts.Of(runner);
                return StepsLogHeld.Asking(runner, () => held);
            },
            engine =>
            {
                made = engine;
                Starts().Tells(engine);
                whole.Made(engine);
            },
            () =>
            {
                whole.DriveEnds();

                try
                {
                    held?.HoldWhole();
                }
                finally
                {
                    Starts().SessionEnded(made!);
                }
            },
            () => Starts().SessionBegan(made!, made!.LoopWaitsOn),
            () => Starts().LoopTurned(),
            KeptLooks.HoldTheAgents,
            AdviceMoment: TimeSpan.Zero);

        // An engine is handed to its looks once its runner was: its one maker hands them the runner first (Held).
        StepStarts Starts() => starts ?? throw new InvalidOperationException("an engine is made with the runner its looks hold (TestAdvice.Held)");
    }

    /// <summary>The runner <see cref="None"/> is: no recommendation, at once.</summary>
    private sealed class Nothing : IFlowAdvisorRunner
    {
        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
            => Task.FromResult(new FlowAdvice(Answer: null, Why: null, Text: null, NotObtained: NotObtained));
    }
}
