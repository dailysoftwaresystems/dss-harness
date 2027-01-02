using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The runner of one type of step: a thin adapter over the service that owns the step's rule, asked one instance at a
/// time by <see cref="FlowStepRunners"/>.
/// </summary>
public interface IFlowStepTypeRunner
{
    /// <summary>The step type it runs, as a workflow spells it.</summary>
    string Type { get; }

    /// <summary>
    /// Whether the runner says where its step begins to write (<see cref="FlowStepRun.Write"/>), so one the machine did not
    /// answer before is run again as a step that only reads is (<see cref="FlowStepRunners"/>); false for a runner that says
    /// nothing of it, whose step ends by what the runner raised.
    /// </summary>
    bool TellsItsWrite => false;

    /// <summary>Runs one instance of a step of its type.</summary>
    /// <param name="run">The step, the instance, the run it belongs to and what the engine read for it.</param>
    /// <param name="cancellationToken">Stops the work, as <see cref="IFlowStepRunner.RunAsync"/> says.</param>
    Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken);
}

/// <summary>
/// The runner of a step type whose steps judge a reason step's answer - a <c>validate-plan</c> step a plan's work items, a
/// <c>class-closure</c> step a builder's closing record, a <c>shard-form</c> step the form it would keep
/// (<see cref="WorkflowStepTypes.StepType.JudgesAnswer"/>) - and so can say, at the answer itself, what such a step will find wrong with it: the agent is handed each problem in its own
/// conversation, as a schema's is, and puts it right before anything after the answer is paid for
/// (<see cref="FlowStepRun.AnswerChecks"/>). The step itself still runs at its own moment, records what it finds and gates
/// as it always did.
/// </summary>
public interface IFlowAnswerCheckRunner
{
    /// <summary>
    /// What a step of this type, run as <paramref name="check"/> is - its read holding what it reads of the answer - finds
    /// wrong that the answer's agent can put right: the problems its own run would answer, by the one judgement that run
    /// makes; none where it finds none, or where only its own moment can say.
    /// </summary>
    /// <param name="check">The check's run, as the engine would hand it the run as it stands, with what it reads of the answer.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    Task<IReadOnlyList<string>> AnswerProblemsAsync(FlowStepRun check, CancellationToken cancellationToken);
}

/// <summary>
/// The runner a run's steps are given: each step to the runner of its type, and a step of a type no runner serves yet
/// refused loudly as <see cref="NoStepRunner"/> refuses it - a run that says what it cannot do, never one that passes a
/// step over. The view of the run's codebase graph of a step that reads it (<see cref="ReadsViewAtStart"/>) is synced
/// where it starts, before its runner is asked; and a reason step whose answer the flow's checks judge is handed, before
/// its runner is asked, what those checks find wrong with an answer, each asked of the runner of its own type
/// (<see cref="IFlowAnswerCheckRunner"/>). A step of a type that only reads (<see cref="WorkflowStepTypes.StepType.OnlyReads"/>)
/// and that the machine did not answer ends unmeasured, to be run again, whatever it was asking (<see cref="Unanswered.Ending"/>),
/// and so does one that writes, until it begins to, where its runner says so (<see cref="IFlowStepTypeRunner.TellsItsWrite"/>).
/// </summary>
public sealed class FlowStepRunners : IFlowStepRunner, IFlowStreamAccount
{
    /// <summary>The step types this build serves, in the order help says them: the tool registers a runner for each, and none other.</summary>
    public static IReadOnlyList<string> Served { get; } =
        ["orient", "graphify-codebase", "validate-plan", "create-agent", "reason", "build", "test", "run", "check-mutations", WorkflowStepTypes.ShardForm, "anchor-balance", "anchor-citations", "class-closure", "route-findings", ReviewDeltaStepRunner.StepType, "ci-read", "ci-wait", "fold", "delete-agent", "refresh", "rebase", "commit", "push", "pull-request"];

    /// <summary>
    /// Whether <paramref name="step"/>'s view of the run's codebase graph is synced where it starts, before its runner is
    /// asked: a reason step's, served the graph as it works; a class-closure check's, which reads what the agent's worktree
    /// still declares from its view after the work its builder did since that view was last synced; and a test step's whose
    /// units are its work item's changes' (<c>filterFrom: changes</c> or <c>both</c>), which asks what they affect of the
    /// view of the tree its tests run in.
    /// </summary>
    /// <param name="step">The step, its templates filled.</param>
    public static bool ReadsViewAtStart(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Type is "reason" or "class-closure" || step is { Type: "test", FiltersByChanges: true };
    }

    /// <summary>
    /// The question the person of a run is asked where a tree a step needs would hold a path too long for the machine it is on, this one or a host: which, by how much and what mends it, and that the step runs again once it is
    /// put right.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="what">What cannot be made or used, as a clause.</param>
    /// <param name="why">What was refused, in its own words.</param>
    /// <param name="also">What else puts it right in a run, as a clause; none where null.</param>
    /// <param name="underRoot">Whether the tree is one under <c>worktrees.root</c>, or in one, so a shorter root serves.</param>
    internal static FlowStepResult TooLong(FlowStepRun run, string what, string why, string? also, bool underRoot)
        => new()
        {
            Asked = new FlowQuestion(
                FlowQuestions.PathTooLong,
                FlowQuestions.PathTooLong,
                run.Instance,
                $"'{run.Spelling}': {what}, for a path in it would be too long for its machine. {ReportText.Sentence(why)} "
                    + "Put it right by what the line says; or set worktrees.pathLimit, where every tool its build runs takes longer paths"
                    + (also is null ? string.Empty : $"; or {also}")
                    + (underRoot ? "; or name a shorter worktrees.root, once no agent's worktree is kept under the one named now, for each is looked for where it was made" : string.Empty)
                    + ". Then answer retry, and the run goes on from here.",
                FlowQuestions.OptionsOf(FlowQuestions.PathTooLong, run.Step)),
            Passed = false,
            Exit = HarnessExit.Refused,
        };

    private readonly IReadOnlyDictionary<string, IFlowStepTypeRunner> _byType;
    private readonly FlowGraphSyncs _graph;
    private readonly NoStepRunner _none = new();

    /// <summary>Serves each step type by the runner registered for it.</summary>
    /// <param name="runners">The runners, one for each type they serve.</param>
    /// <param name="graph">The engine's own syncs of a run's codebase graph: the view of a step that reads it where it starts.</param>
    /// <exception cref="ArgumentException">Two runners serve one type.</exception>
    public FlowStepRunners(IEnumerable<IFlowStepTypeRunner> runners, FlowGraphSyncs graph)
    {
        ArgumentNullException.ThrowIfNull(runners);
        ArgumentNullException.ThrowIfNull(graph);

        _graph = graph;

        var byType = new Dictionary<string, IFlowStepTypeRunner>(StringComparer.Ordinal);

        foreach (var runner in runners)
        {
            if (!byType.TryAdd(runner.Type, runner))
            {
                throw new ArgumentException($"two runners serve steps of type '{runner.Type}'", nameof(runners));
            }
        }

        _byType = byType;
    }

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        // A person may have changed the main tree by hand, and an agent its own since its last step: a step that reads the
        // graph's view is served it as it stands where it starts.
        if (ReadsViewAtStart(run.Step))
        {
            await _graph.AtStartAsync(run, cancellationToken).ConfigureAwait(false);
        }

        // The checks that judge the step's answer, each asked by its own type's runner at the answer: the agent is handed
        // what they find in its own conversation, and the check after the answer finds none of it.
        if (run.AnswerChecks is [_, ..] checks && CorrectionsOf(checks, run.AnswerTurnsDown, cancellationToken) is { } corrections)
        {
            var turnsDown = run.AnswerTurnsDown;
            run = run with
            {
                AnswerCorrections = corrections,
                AnswerJudgedAfter = (output, member) => turnsDown?.Invoke(output) != true && Judging(checks).Any(judging => judging.Check.Reads(output, member)),
            };
        }

        var runner = run.Step.Type is { } type ? _byType.GetValueOrDefault(type) : null;
        var onlyReads = run.Step.Type is { } asked && WorkflowStepTypes.Find(asked) is { OnlyReads: true };

        // This attempt's own: what one before it wrote is no write of this one's.
        var write = new FlowStepWrite();
        run = run with { Write = write };

        try
        {
            return await (runner?.RunAsync(run, cancellationToken) ?? _none.RunAsync(run, cancellationToken)).ConfigureAwait(false);
        }
        catch (Exception raised) when ((onlyReads || (runner?.TellsItsWrite == true && !write.Begun))
            && (KnownCauses.Answerable(raised) || raised is ProgramStartException) && Unanswered.Ending(raised) is { } ending)
        {
            // Whichever of its questions it was, the step had written nothing: it says nothing of the work, and is run again.
            throw ending;
        }
    }

    /// <summary>
    /// What <paramref name="checks"/> find wrong with an answer's output: each check run, as at its own start, by the runner
    /// of its type (<see cref="IFlowAnswerCheckRunner"/>), its read holding, under each key it reads of the answer, what the
    /// output holds there (<see cref="FlowAnswerCheck.ReadOf"/>) - one that reads what the answer does not decide finds
    /// nothing here, and is left to its own start, as is one that reads a member of the answer's that does not read - and its view of the codebase graph synced first where its
    /// type reads one where it starts - the tree as the answer leaves it - every problem any of them finds, in their order,
    /// each said once. Null where no runner of their types judges answers.
    /// </summary>
    /// <param name="checks">The checks that judge the answer.</param>
    /// <param name="turnsDown">Whether an answer holds no plan to judge (<see cref="FlowStepRun.AnswerTurnsDown"/>); null where every answer is judged.</param>
    /// <param name="cancellationToken">Stops the checks: the reason step's own.</param>
    private Func<Agents.AgentOutputJudged, Task<IReadOnlyList<string>>>? CorrectionsOf(IReadOnlyList<FlowAnswerCheck> checks, Func<System.Text.Json.Nodes.JsonNode, bool>? turnsDown, CancellationToken cancellationToken)
    {
        var judging = Judging(checks);

        if (judging.Count == 0)
        {
            return null;
        }

        return async answer =>
        {
            // Whether an answer holds a plan is told by what it says of it, which one that does not read whole may not say.
            if (turnsDown is not null && (answer.Unread.Count > 0 || turnsDown(answer.Output)))
            {
                return [];
            }

            var problems = new List<string>();

            foreach (var (check, runner) in judging)
            {
                if (check.ReadOf(answer.Output, answer.Unread) is not { } read)
                {
                    continue;
                }

                var run = check.Run with { Read = read };

                if (ReadsViewAtStart(run.Step))
                {
                    await _graph.AtStartAsync(run, cancellationToken).ConfigureAwait(false);
                }

                problems.AddRange(await runner.AnswerProblemsAsync(run, cancellationToken).ConfigureAwait(false));
            }

            return [.. problems.Distinct(StringComparer.Ordinal)];
        };
    }

    /// <summary>Those of <paramref name="checks"/> whose type's runner judges an answer, each with it.</summary>
    private List<(FlowAnswerCheck Check, IFlowAnswerCheckRunner Runner)> Judging(IReadOnlyList<FlowAnswerCheck> checks)
        =>
        [
            .. checks
                .Select(check => (Check: check, Runner: check.Run.Step.Type is { } type && _byType.TryGetValue(type, out var runner) ? runner as IFlowAnswerCheckRunner : null))
                .Where(pair => pair.Runner is not null)
                .Select(pair => (pair.Check, pair.Runner!)),
        ];

    /// <inheritdoc/>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        => run.Step.Type is { } type && _byType.TryGetValue(type, out var runner) && runner is IFlowHandoffRunner handoff
            ? handoff.HandoffAsync(run, cancellationToken)
            : _none.HandoffAsync(run, cancellationToken);

    /// <inheritdoc/>
    public string? Account(FlowStepRun run)
        => run.Step.Type is { } type && _byType.TryGetValue(type, out var runner) && runner is IFlowHandoffRunner handoff
            ? handoff.Account(run)
            : _none.Account(run);

    /// <inheritdoc/>
    public async Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
        => run.Step.Type is { } type && _byType.TryGetValue(type, out var runner) && runner is IFlowHandoffRunner handoff
            ? await handoff.AttemptOf(run, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>
    /// A step's ending where a call that finishes what one before it left, or that wrote nothing, did not succeed:
    /// unmeasured, to be tried again, where git did not answer it (<see cref="Unanswered.Ending"/>), else as the call ended
    /// (<see cref="FlowStepResult.Failed"/>).
    /// </summary>
    /// <param name="outcome">What the call answered.</param>
    /// <param name="error">What the step says of it; null for the answer's own words.</param>
    internal static FlowStepResult Ended(CommandOutcome outcome, string? error = null)
        => outcome.GitFailed && Unanswered.Ending(KnownCauses.RefusalOf(outcome, FlowStepResult.Said(error ?? outcome.Message, outcome.Details))) is { } ending
            ? FlowStepResult.Refused(ending)
            : FlowStepResult.Failed(outcome, error);

    /// <summary>
    /// The run <paramref name="run"/>'s step belongs to, and the repository's context loaded from its main checkout, as
    /// every command over the orchestrator loads it.
    /// </summary>
    /// <param name="run">The step's run.</param>
    /// <param name="contextLoader">Finds the repository and its configuration.</param>
    /// <param name="platform">This machine.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <exception cref="HarnessException">
    /// The run is held in memory alone, with no repository to work in (<see cref="HarnessExit.InternalError"/>); or the
    /// repository could not be loaded - unmeasured where git gave no answer or the system had no room to
    /// start it (<see cref="Unanswered.Ending"/>), so the step is run again and never read as its work failing.
    /// </exception>
    public static Task<(FlowRunPlace Place, HarnessContext Context)> PlaceOf(
        FlowStepRun run,
        IHarnessContextLoader contextLoader,
        IHostPlatform platform,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        return PlaceOf(run.Place, () => $"'{run.Spelling}' is a {run.Step.Type} step", contextLoader, platform, cancellationToken);
    }

    /// <summary>
    /// The run <paramref name="place"/> says, and the repository's context loaded from its main checkout, for what works
    /// for a run and is no step of it - its advisor, an agent that reads its records - as for each of its steps.
    /// </summary>
    /// <param name="place">Where the run works; null for a run held in memory alone.</param>
    /// <param name="who">What works for the run, as the refusal of one held in memory alone says it: "'x' is a push step".</param>
    /// <param name="contextLoader">Finds the repository and its configuration.</param>
    /// <param name="platform">This machine.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <exception cref="HarnessException">
    /// The run is held in memory alone, with no repository to work in (<see cref="HarnessExit.InternalError"/>); or the
    /// repository could not be loaded - unmeasured where git gave no answer or the system had no room to
    /// start it (<see cref="Unanswered.Ending"/>), so the step is run again and never read as its work failing.
    /// </exception>
    public static async Task<(FlowRunPlace Place, HarnessContext Context)> PlaceOf(
        FlowRunPlace? place,
        Func<string> who,
        IHarnessContextLoader contextLoader,
        IHostPlatform platform,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(who);

        if (place is null)
        {
            throw new HarnessException(HarnessExit.InternalError, $"{who()} of a run held in memory alone, which has no repository for it to work in");
        }

        try
        {
            return (place, await MainTree.LoadAsync(contextLoader, platform, place.Repository, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception raised) when ((KnownCauses.Answerable(raised) || raised is ProgramStartException) && Unanswered.Ending(raised) is { } ending)
        {
            throw ending;
        }
    }
}
