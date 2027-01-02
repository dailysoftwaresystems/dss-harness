using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A refresh or a rebase of <c>others</c>, and the questions a fold family step's dry run raises, as the coordinator holds
/// them over fake step runners, in memory: one turn for each target - every open agent of the run but the one
/// <c>others</c> names - in the order of their names, each admitted on its own against its own tree, retried on its own,
/// ended on its own; the step done, or failed with the code of the first target that failed, once each has had its turn.
/// </summary>
public sealed class FlowOthersTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Three agents made, and a refresh of every one of them but the first's.</summary>
    private static readonly WorkflowDefinition Others = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        maxOpenAgents: 4
        steps:
          - name: one
            type: create-agent
            agent: worker.md
          - name: two
            type: create-agent
            agent: worker.md
            dependsOn: [one]
          - name: three
            type: create-agent
            agent: worker.md
            dependsOn: [two]
          - name: refresh
            type: refresh
            others: one
            dependsOn: [three]
            onFailure: continue
        """);

    /// <summary>
    /// Each target has its turn alone, in the order of the agents' names, the one others names left out: the runner is
    /// given each target - never an agent it works in - and the step ends done once each did, its record saying so.
    /// </summary>
    [Fact]
    public async Task EachTargetHasItsTurnAlone_InTheOrderOfTheirNames_TheOneOthersNamesLeftOut()
    {
        var runner = new Runner().On("refresh", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(Others, runner, new Facts(), new JumpingClock());

        var end = await coordinator.EndsAsync(Token);
        var refresh = coordinator.Instances["refresh"];

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, refresh.State);
        Assert.Equal([("a2", null), ("a3", null)], runner.Runs.Where(run => run.Spelling == "refresh").Select(run => (run.Target, run.WorksIn)));
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)],
            refresh.Targets);
    }

    /// <summary>
    /// A target that fails ends its own turn and the others still have theirs; the step then ends failed with the code of
    /// the first, by the order of their names, that failed, saying which target and why.
    /// </summary>
    [Fact]
    public async Task ATargetThatFails_EndsItsTurn_TheOthersStillHaveTheirs_AndTheStepFailsWithTheFirstsCode()
    {
        var runner = new Runner().On("refresh", run => run.Target == "a2"
            ? FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "a key was filled wrong")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(Others, runner, new Facts(), new JumpingClock());

        _ = await coordinator.EndsAsync(Token);
        var refresh = coordinator.Instances["refresh"];

        Assert.Equal(FlowInstanceState.Failed, refresh.State);
        Assert.Equal(HarnessExit.ConfigInvalid, refresh.Exit);
        Assert.Equal("target 'a2': a key was filled wrong", refresh.Error);
        Assert.Equal([FlowTargetRecord.Failed, FlowTargetRecord.Done], refresh.Targets!.Select(target => target.State));
    }

    /// <summary>
    /// An incomplete target is run again by the retry table on its own count of attempts, never the step's - the next
    /// target begins at its first, with every retry the table gives still its own; a dry run refused for anything but
    /// conflicts ends that target 13 and the next has its turn.
    /// </summary>
    [Fact]
    public async Task ATargetIsRetriedOnItsOwnCount_AndARefusedDryRunEndsThatTargetAlone()
    {
        var (a2, a3) = (0, 0);
        var runner = new Runner().On("refresh", run => run.Target == "a2"
            ? ++a2 < 3 ? FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "stopped part way") : FlowStepResult.Ended(passed: true, HarnessExit.Success)
            : ++a3 < 3 ? FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "stopped part way")
            : FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Other], "refused for itself")));
        var clock = new JumpingClock();
        var coordinator = TestAdvice.Coordinator(Others, runner, new Facts(), clock);

        _ = await coordinator.EndsAsync(Token);
        var refresh = coordinator.Instances["refresh"];

        Assert.Equal([new FlowTargetRecord("a2", FlowTargetRecord.Done, 3, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Failed, 3, HarnessExit.Refused, "refused for itself")], refresh.Targets);
        Assert.Equal("target 'a3': refused for itself", refresh.Error);
        Assert.Empty(coordinator.OpenQuestions);
    }

    /// <summary>
    /// A step a fold's refusal ends says the fold's own lines beneath its words - each path it was refused for - wherever its
    /// failure is read: its record, the question a person is asked of it, and what the step that recovers it is given. Red
    /// where the summary alone is kept (FlowDryRun.Said): "1 of its paths cannot be folded", and no path anywhere.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedFold_NamesItsPaths_InItsRecord_ItsQuestion_AndWhatItsRecoveryIsGiven(bool recovers)
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", $"""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: stop
              steps:
                - name: mend
                  type: pause
                  question: '{"{source.error}"}'
                  options: [ok]
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: fold
                type: fold
                of: one
                dependsOn: [one]
                onFailure: {(recovers ? "recover" : "pause")}
            """);
        const string Said = "agent 'one' was not folded: 1 of its paths cannot be folded\n1 problem, and nothing was written:\n  'open/x.txt' lies in 'open'";
        var runner = new Runner().On("fold", _ => FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Other], "agent 'one' was not folded: 1 of its paths cannot be folded")
        {
            Lines = ["1 problem, and nothing was written:", "  'open/x.txt' lies in 'open'"],
            OfItsChange = true,
        }));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(Said, coordinator.Instances["fold"].Error);
        Assert.Equal(recovers ? Said : $"'fold' failed (13): {Said}\nWhat does the run do?", Assert.Single(coordinator.OpenQuestions).Problem);
    }

    /// <summary>
    /// A question a target's dry run raises names the target beside the step; answered fail, it ends that target with the
    /// kind's code, and the next target has its turn.
    /// </summary>
    [Fact]
    public async Task AQuestionOfATarget_NamesIt_AndAFailAnswerEndsThatTargetAlone()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: refresh
                type: refresh
                others: one
                dependsOn: [three]
                onFailure: continue
                answers:
                  foldConflicts: fail
            """);
        var runner = new Runner().On("refresh", run => run.Target == "a2"
            ? FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/a.cs"], Target = run.Target, Agent = run.Target })
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        _ = await coordinator.EndsAsync(Token);
        var refresh = coordinator.Instances["refresh"];
        var asked = Assert.Single(coordinator.Questions);

        Assert.Equal("foldConflicts", asked.Kind);
        Assert.StartsWith("'refresh' (target 'a2') was refused: paths both trees changed conflict in their three-way merge: src/a.cs", asked.Problem, StringComparison.Ordinal);
        Assert.Equal([FlowTargetRecord.Failed, FlowTargetRecord.Done], refresh.Targets!.Select(target => target.State));
        Assert.Equal(HarnessExit.Refused, refresh.Exit);
        Assert.Equal(("foldConflicts", "foldConflicts"), (refresh.Targets![0].EndedByQuestion, refresh.EndedByQuestion));
    }

    /// <summary>
    /// A consent a target's question is answered with by configuration is no attempt of its turn: the dry run is made
    /// again in the same one, and the target ends done after its first.
    /// </summary>
    [Fact]
    public async Task AnAnswerGivenATargetsQuestion_IsNoAttemptOfItsTurn()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: refresh
                type: refresh
                others: one
                dependsOn: [two]
                answers:
                  foldTwoChanges: merge
            """);
        var runner = new Runner().On("refresh", run => run.Answers.Count == 0
            ? FlowStepResult.Standing(new FlowDryRun(RequestStanding.NeedsConsent, [ConsentKind.FoldTwoChanges], [new FlowNamed(ConsentKind.FoldTwoChanges, ["src/a.cs"])], [], "lacks a merge") { Agent = run.Target, Target = run.Target })
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["refresh"].Targets);
        Assert.Equal(2, runner.Runs.Count(run => run.Spelling == "refresh"));
    }

    /// <summary>
    /// A step of others that failed and is run again - answered retry - gives each target that failed its turn again,
    /// whole, from its first attempt, and those done keep what they did; and a target that failed over a held lock gives
    /// the step that cause, which its code alone cannot say. The run stands and waits for that lock itself, its question open: only the lock's own retries pass at once here,
    /// so a person's answer comes before the run's own. Red where the session stands on for a question that is answered: this clock stands between its looks.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersRunAgain_GivesEachFailedTargetItsTurnAgain_AndAHeldLockIsTheStepsCause()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: refresh
                type: refresh
                others: one
                dependsOn: [three]
                onFailure: pause
            """);
        var held = true;
        var runner = new Runner().On("refresh", run => run.Target == "a2" && held
            ? FlowStepResult.Ended(passed: false, HarnessExit.Refused, "a run holds its tree") with { Cause = OutcomeCause.LockHeld }
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var asked = new Asked(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock { Only = LocksOwnWaits }, records: asked);

        var session = coordinator.RunAsync(Token);
        Assert.Equal(FlowRunStatus.Paused, await asked.Status);
        var refresh = coordinator.Instances["refresh"];

        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, OutcomeCause.LockHeld), (refresh.State, refresh.Exit, refresh.Cause));
        Assert.Equal(("failed", nameof(OutcomeCause.LockHeld)), (refresh.Targets![0].State, refresh.Targets[0].Cause));

        held = false;
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync(Assert.Single(coordinator.OpenQuestions).Id, "retry")));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("person", Assert.Single(coordinator.Questions).Given[^1].By);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)],
            coordinator.Instances["refresh"].Targets);
        Assert.Equal(1, runner.Runs.Count(run => run.Spelling == "refresh" && run.Target == "a3"));
    }

    /// <summary>
    /// A lock another program holds for an hour: the three retries a step has first, then the question of it stands open, saying who holds it, and the run tries again by itself after 2, 4, 8 and then each 15 minutes. Each
    /// of those turns of the target begins its own retries anew: 24 refused tries in six turns, and the one that goes through. Nothing else is run for it, the target that is done is done once, and the run goes on by itself once the lock is free. Red where a try follows the one before at once, where a
    /// recovery is begun, and where a target already done has its turn again.
    /// </summary>
    [Fact]
    public async Task ALockHeldForAnHour_IsTriedForEverLessOften_AndTheRunGoesOnByItselfOnceItIsFree()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: refresh
                type: refresh
                others: one
                dependsOn: [three]
                onFailure: recover
            """);
        var clock = new JumpingClock();
        var began = clock.GetUtcNow();
        var runner = new Runner().On("refresh", run => run.Target == "a2" && clock.GetUtcNow() - began < TimeSpan.FromHours(1)
            ? FlowStepResult.Ended(passed: false, HarnessExit.Refused, "run r2 holds its tree since 10:00") with { Cause = OutcomeCause.LockHeld }
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), clock);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["2", "4", "8", "15", "15", "15"], coordinator.Questions.Select(asked => System.Text.RegularExpressions.Regex.Match(asked.Problem, "tries the step again in ([0-9]+) minutes").Groups[1].Value));
        Assert.All(coordinator.Questions, asked => Assert.Contains("run r2 holds its tree since 10:00", asked.Problem, StringComparison.Ordinal));
        Assert.All(coordinator.Questions, asked => Assert.Equal(FlowQuestions.ByTheRun, asked.Given[^1].By));
        Assert.InRange(clock.GetUtcNow() - began, TimeSpan.FromHours(1), TimeSpan.FromMinutes(76));
        Assert.Equal(["one", "two", "three", "refresh"], runner.Runs.Select(run => run.Step.Name).Distinct());
        Assert.Equal((25, 1), (runner.Runs.Count(run => run.Step.Name == "refresh" && run.Target == "a2"), runner.Runs.Count(run => run.Step.Name == "refresh" && run.Target == "a3")));
    }

    /// <summary>The waits a step refused over a held lock is given before the run asks of it.</summary>
    private static IReadOnlyCollection<TimeSpan> LocksOwnWaits
        => [.. Enumerable.Range(0, 99).Select(attempt => FlowRetry.Wait(HarnessExit.Refused, OutcomeCause.LockHeld, attempt)).TakeWhile(wait => wait is not null).Select(wait => wait!.Value)];

    /// <summary>Tells how the run stands once a question of it waits for an answer.</summary>
    /// <param name="starts">What holds the run's calls.</param>
    private sealed class Asked(StepStarts starts) : RecordsOver(null)
    {
        private readonly TaskCompletionSource<FlowRunStatus> _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>How the run stood on its records then.</summary>
        public RunWait<FlowRunStatus> Status => starts.Until(_asked.Task, "no question of the run waited for an answer");

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (snapshot.Said() is { WaitingOn.Count: > 0 } said)
            {
                _ = _asked.TrySetResult(said.Status);
            }
        }
    }

    /// <summary>
    /// A person's retry of a step of others gives a target whose turn a fail answer ended its turn again, as it gives any
    /// target that failed - unlike a resume, which leaves an answer's ending standing - and those done keep what they did.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersRetriedByAPerson_GivesATargetAFailAnswerEndedItsTurnAgain()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: refresh
                type: refresh
                others: one
                dependsOn: [three]
                onFailure: pause
                answers:
                  foldConflicts: fail
            """);
        var conflicted = true;
        var runner = new Runner().On("refresh", run => run.Target == "a2" && conflicted
            ? FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/a.cs"], Target = run.Target, Agent = run.Target })
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        var paused = await coordinator.EndsAsync(Token);
        var refresh = coordinator.Instances["refresh"];

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal((FlowTargetRecord.Failed, "foldConflicts"), (refresh.Targets![0].State, refresh.Targets[0].EndedByQuestion));

        conflicted = false;
        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out var problem), problem);
        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)],
            coordinator.Instances["refresh"].Targets);
        Assert.Equal(2, runner.Runs.Count(run => run.Spelling == "refresh" && run.Target == "a2"));
        Assert.Equal(1, runner.Runs.Count(run => run.Spelling == "refresh" && run.Target == "a3"));
    }

    /// <summary>
    /// A pause that meets a step of others mid-turn lets the turn end, as it lets any machine step end, and starts no
    /// other target's: the target whose turn it was is recorded as it ended, the next has not begun, and the resume gives
    /// it its turn.
    /// </summary>
    [Fact]
    public async Task APauseMidTurn_LetsTheTurnEnd_AndTheNextTargetWaitsForTheResume()
    {
        var runner = new Runner();
        var a2 = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.Async("refresh", (run, stopped) =>
        {
            if (run.Target != "a2")
            {
                return null;
            }

            return a2.Hand(stopped);
        });
        var coordinator = TestAdvice.Coordinator(Others, runner, new Facts(), new JumpingClock());

        var session = coordinator.RunAsync(Token);
        await runner.Starts.WaitAsync("refresh");
        coordinator.RequestPause("command");
        a2.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var paused = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.NotStarted, 0)],
            coordinator.Instances["refresh"].Targets);
        Assert.DoesNotContain(runner.Runs, run => run.Target == "a3");

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)],
            coordinator.Instances["refresh"].Targets);
        Assert.Single(runner.Runs, run => run.Target == "a2");
    }

    /// <summary>
    /// A runner that answers a target's turn did not pass, with the code of success, is the engine's own fault: the target
    /// fails 70 saying what it answered - never failed with 0, which every record reads as done - and so does the step.
    /// </summary>
    [Fact]
    public async Task ATargetARunnerFailsWithTheCodeOfSuccess_Fails70_SayingSo()
    {
        var runner = new Runner().On("refresh", run => run.Target == "a2"
            ? FlowStepResult.Ended(passed: false, HarnessExit.Success, "it could not")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(Others, runner, new Facts(), new JumpingClock());

        _ = await coordinator.EndsAsync(Token);
        var refresh = coordinator.Instances["refresh"];
        var failed = refresh.Targets![0];

        Assert.Equal((FlowTargetRecord.Failed, HarnessExit.InternalError), (failed.State, failed.Exit));
        Assert.Equal("'refresh' answered that it did not pass, with 0, the code of success: it could not", failed.Error);
        Assert.Null(failed.Problem());
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.InternalError), (refresh.State, refresh.Exit));
    }

    /// <summary>
    /// A step of others run again by a retry claims the tree of the target it gives its turn again before it starts:
    /// while another step holds that tree, it waits on the claim, and runs the target once the tree is free.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersRetried_ClaimsTheTreeOfTheTargetItReopens()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [three]
                onFailure: pause
              - name: hold
                type: rebase
                of: two
                dependsOn: [three]
            """);
        var failed = 0;
        var runner = new Runner();
        var gate = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("rebase", run => run.Target == "a2" && Interlocked.Increment(ref failed) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "a key was filled wrong")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .Async("hold", (_, stopped) => gate.Hand(stopped));
        var records = new Watched(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock(), records: records);

        // The failure is answered once it is recommended - the test's advisor obtaining nothing - so the answer ends no
        // advice under way, and what the retry waits on is the tree's claim alone.
        var session = coordinator.RunAsync(Token);
        var asked = await records.Recommended;
        var retried = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "rebase" && step.Attempt == 3
            && (step.State == FlowInstanceState.Running || step.WaitsOn.Any(word => word != FlowWaits.NotWeighed))));
        _ = coordinator.OfferAnswerAsync(asked, "retry");
        var first = await retried;

        gate.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowInstanceState.NotStarted, first.State);
        Assert.Equal([FlowWaits.Claim], first.WaitsOn);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)],
            coordinator.Instances["rebase"].Targets);
    }

    /// <summary>
    /// A step of others claims the first target still open: one closed before its turn is never claimed, so the next is,
    /// and the step waits on that one's tree while another step holds it.
    /// </summary>
    [Fact]
    public async Task ATargetClosedBeforeItsTurn_IsNeverClaimed_TheNextOpenOneIs()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 5
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: four
                type: create-agent
                agent: worker.md
                dependsOn: [three]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [four]
              - name: gone
                type: delete-agent
                of: three
                dependsOn: [four]
              - name: hold
                type: rebase
                of: four
                dependsOn: [gone]
            """);
        var runner = new Runner();
        var first = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .Async("rebase", (run, stopped) => run.Target == "a2" ? first.Hand(stopped) : null)
            .Async("hold", (_, stopped) => held.Hand(stopped));
        var records = new Watched(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock(), records: records);

        var session = coordinator.RunAsync(Token);
        await runner.Starts.WaitAsync("hold");
        var next = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "rebase" && step.Attempt == 2
            && (step.State == FlowInstanceState.Running || step.WaitsOn is [var word] && word != FlowWaits.NotWeighed)));
        first.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var waiting = await next;

        held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowInstanceState.NotStarted, waiting.State);
        Assert.Equal([FlowWaits.Claim], waiting.WaitsOn);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("a2", FlowTargetRecord.Done), ("a3", FlowTargetRecord.PassedOver), ("a4", FlowTargetRecord.Done)],
            coordinator.Instances["rebase"].Targets!.Select(target => (target.Agent, target.State)));
    }

    /// <summary>
    /// A step of others waiting on its target's tree, which another step holds, waits holding nothing else: a step that
    /// writes another target's tree runs meanwhile, and the step takes each target in turn once its tree is free.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersWaitingOnItsTarget_HoldsNothingElse()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: hold
                type: rebase
                of: two
                dependsOn: [three]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [three]
              - name: other
                type: rebase
                of: three
                dependsOn: [three]
            """);
        var runner = new Runner();
        var gate = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.Async("hold", (_, stopped) => gate.Hand(stopped));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        var session = coordinator.RunAsync(Token);

        await runner.Ended("other");
        Assert.DoesNotContain(runner.Runs.ToArray(), run => run.Spelling == "rebase");

        gate.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a2", "a3"], runner.Runs.Where(run => run.Spelling == "rebase").Select(run => run.Target));
    }

    /// <summary>
    /// A step of others that waits in its queue on its first target's tree claims the next target's once the first is
    /// closed while it waits: it waits on that tree while another step holds it, never starting beside that step on a
    /// claim of the closed agent's tree - for a step of targets is asked again as an agent its target is read of closes.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersWhoseTargetClosesWhileItWaits_ClaimsTheNextTargetsTree()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: hold
                type: rebase
                of: two
                dependsOn: [three]
              - name: keep
                type: rebase
                of: three
                dependsOn: [three]
              - name: gone
                type: delete-agent
                of: two
                dependsOn: [three]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [three]
            """);
        var runner = new Runner();
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var kept = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .Async("hold", (_, stopped) => held.Hand(stopped))
            .Async("keep", (_, stopped) => kept.Hand(stopped));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        var session = coordinator.RunAsync(Token);
        await runner.Starts.WaitAsync("keep");
        held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await runner.Ended("gone");
        await coordinator.SettledAsync(Token);

        // a2 was deleted while the step waited on its tree: its target is a3 now, whose tree keep holds.
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["rebase"].State);
        Assert.DoesNotContain(runner.Runs.ToArray(), run => run.Spelling == "rebase");

        kept.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["rebase"].Targets);
    }

    /// <summary>
    /// Steps of others that wait on their first target's tree are asked again as an agent opens that comes before that target,
    /// and as none that opens after it does: as many such steps wait as agents open after their target, and the steps asked of
    /// what holds them, over the whole run, are as many more as the two grow by. Counted, at three sizes, never by a clock. Red
    /// where every agent that opens has each step of others that waits asked again.
    /// </summary>
    [Fact]
    public async Task StepsOfOthersThatWait_AreNotAskedAgain_AsAgentsOpenAfterTheirTarget()
    {
        var asked = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            asked[size] = await Asked(size);
        }

        _ = LinearWork.Grows(size => asked[size], 10, "the steps asked of what holds them, as many steps of others waiting as agents open after their target");

        // How many steps were asked of what holds them until as many agents as steps of others opened, one after another, after
        // the target those steps wait on.
        static async Task<long> Asked(int size)
        {
            var flow = new System.Text.StringBuilder($"name: flow\nmaxOpenAgents: {size + 2}\nsteps:\n  - name: zero\n    type: create-agent\n    agent: worker.md\n  - name: one\n    type: create-agent\n    agent: worker.md\n    dependsOn: [zero]\n  - name: hold\n    type: rebase\n    of: one\n    dependsOn: [one]\n");

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: rebase-{at}\n    type: rebase\n    others: zero\n    dependsOn: [one]\n");
            }

            _ = flow.Append("  - name: gate\n    type: orient\n    dependsOn: [one]\n");

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: more-{at}\n    type: create-agent\n    agent: worker.md\n    dependsOn: [{(at == 0 ? "gate" : $"more-{at - 1}")}]\n");
            }

            _ = flow.Append($"  - name: last\n    type: orient\n    dependsOn: [more-{size - 1}]\n");

            var runner = new Runner();
            var held = new StepStarts.Gate<FlowStepResult>(runner.Starts);
            var gate = new StepStarts.Gate<FlowStepResult>(runner.Starts);
            var ended = new StepStarts.Gate<FlowStepResult>(runner.Starts);
            _ = runner
                .Async("hold", (_, stopped) => held.Hand(stopped))
                .Async("gate", (_, stopped) => gate.Hand(stopped))
                .Async("last", (_, stopped) => ended.Hand(stopped));
            var sum = 0L;
            var coordinator = TestAdvice.Coordinator(WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.ToString()), runner, new Facts(), new JumpingClock(), heldAsked: count => sum += count);

            var session = coordinator.RunAsync(Token);
            await runner.Starts.WaitAsync("gate");
            await coordinator.SettledAsync(Token);
            Assert.Equal(size, coordinator.Instances.Values.Count(step => step is { Step.Type: "rebase", State: FlowInstanceState.NotStarted }));
            var before = sum;

            gate.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await runner.Starts.WaitAsync("last");
            await coordinator.SettledAsync(Token);
            var over = sum - before;

            // Every agent is open, and the steps of others wait still on the first target's tree.
            Assert.Equal(size + 2, coordinator.Instances.Values.Count(step => step is { Step.Type: "create-agent", State: FlowInstanceState.Done }));
            Assert.Equal(size, coordinator.Instances.Values.Count(step => step is { Step.Type: "rebase", State: FlowInstanceState.NotStarted }));

            coordinator.RequestStop();
            held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            ended.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);
            return over;
        }
    }

    /// <summary>
    /// A step of others that waits in its queue on its first target's tree claims an earlier-named agent's once that one
    /// opens while it waits - its create-agent step failed, and was run again after a later-named agent opened: it starts on
    /// that agent holding its tree, so a step that writes the same tree waits for it and never works beside it. Red where
    /// an agent that opens is taken to order after every one open.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersThatWaits_ClaimsTheTreeOfAnEarlierNamedAgentThatOpensLater()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: zero
                type: create-agent
                agent: worker.md
              - name: one
                type: create-agent
                agent: worker.md
                dependsOn: [zero]
                onFailure: pause
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [zero]
              - name: hold
                type: rebase
                of: two
                dependsOn: [two]
              - name: rebase
                type: rebase
                others: zero
                dependsOn: [two]
              - name: touch
                type: rebase
                of: one
                dependsOn: [one]
            """);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Runner();
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var rebasing = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("one", run => run.Attempt == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it could not be made") : null)
            .Async("hold", (_, stopped) => held.Hand(stopped))
            .Async("rebase", (run, stopped) =>
            {
                writing.TrySetResult();
                return run.Target == "a2" ? rebasing.Hand(stopped) : null;
            })
            .On("touch", _ =>
            {
                writing.TrySetResult();
                return null;
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        // one took the name a2 and failed, and two made a3, whose tree hold writes: the step of others waits on that tree.
        var session = coordinator.RunAsync(Token);
        await runner.Starts.WaitAsync("hold");
        await coordinator.SettledAsync(Token);
        Assert.Equal(["a1", "a2", "a3"], new[] { "zero", "one", "two" }.Select(name => coordinator.Instances[name].Made));
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["rebase"].State);

        // Run again, one opens a2, which comes before a3: the step of others takes it as its first target and holds its tree,
        // and touch, drawn after it, waits on that tree.
        _ = coordinator.OfferAnswerAsync(Assert.Single(coordinator.OpenQuestions).Id, "retry");
        await runner.Starts.Until(writing.Task, "neither 'rebase' nor 'touch' was started");
        await coordinator.SettledAsync(Token);

        Assert.Equal([("hold", (string?)null), ("rebase", "a2")], runner.Runs.Where(run => run.Step.Type == "rebase").Select(run => (run.Spelling, run.Target)));
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["touch"].State);

        rebasing.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.Done, 1, HarnessExit.Success)],
            coordinator.Instances["rebase"].Targets);
    }

    /// <summary>
    /// A step of others that waits in its queue with no target open claims the tree of the agent that opens while it
    /// waits: it starts on that agent holding its tree, so a step that writes the same tree waits for it - for a step of
    /// others with no target is asked again as any agent opens.
    /// </summary>
    [Fact]
    public async Task AStepOfOthersThatWaitsWithNoTarget_ClaimsTheTreeOfTheAgentThatOpens()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: refresh
                type: refresh
                others: one
                dependsOn: [one]
              - name: touch
                type: rebase
                of: two
                dependsOn: [two]
            """);
        var runner = new Runner();
        var gate = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.Async("refresh", (_, stopped) => gate.Hand(stopped));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        var session = coordinator.RunAsync(Token);
        await runner.Starts.WaitAsync("refresh");
        await coordinator.SettledAsync(Token);

        // The refresh waited on the main tree two wrote as it made a2, with no target open then: it took a2 as its target
        // and holds its tree, so touch waits on it.
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["touch"].State);
        Assert.Equal(["refresh"], runner.Runs.Where(run => run.Spelling is "refresh" or "touch").Select(run => run.Spelling));

        gate.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["refresh"].Targets);
        Assert.Equal(["refresh", "touch"], runner.Runs.Where(run => run.Spelling is "refresh" or "touch").Select(run => run.Spelling));
    }

    /// <summary>
    /// A target is claimed on its own tree - a rebase's that alone, a refresh's beside the main tree it reads - and with no
    /// target named, nothing.
    /// </summary>
    [Fact]
    public void AStepOfOthers_ClaimsItsTargetsTree_NeverTheMainTreesForIt()
    {
        var rebase = new WorkflowStep { Name = "rebase", Type = "rebase", Others = "one" };
        var refresh = new WorkflowStep { Name = "refresh", Type = "refresh", Others = "one" };

        Assert.Equal([new FlowClaim("a2", FlowClaimKind.Write)], FlowClaims.Of(rebase, new Facts(), "a2"));
        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read), new FlowClaim("a3", FlowClaimKind.Write)], FlowClaims.Of(refresh, new Facts(), "a3"));
        Assert.Empty(FlowClaims.Of(rebase, new Facts(), agent: null));
    }

    /// <summary>
    /// A refresh or a rebase of the recovery's source is a step of targets as one of others is: it claims the tree of the
    /// target whose turn it is, and with none named nothing of any agent's - never a tree named after the word it says.
    /// </summary>
    [Fact]
    public void AStepOfTheRecoverysSource_ClaimsItsTargetsTree_AndNoTreeNamedSource()
    {
        var rebase = new WorkflowStep { Name = "take-in", Type = "rebase", Of = WorkflowStep.OfSource };
        var refresh = new WorkflowStep { Name = "take-in", Type = "refresh", Of = WorkflowStep.OfSource };

        Assert.True(rebase.WorksOnTargets);
        Assert.Null(rebase.AgentStep);
        Assert.Equal([new FlowClaim("a2", FlowClaimKind.Write)], FlowClaims.Of(rebase, new Facts(), "a2"));
        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read), new FlowClaim("a3", FlowClaimKind.Write)], FlowClaims.Of(refresh, new Facts(), "a3"));
        Assert.Empty(FlowClaims.Of(rebase, new Facts(), agent: null));
        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read)], FlowClaims.Of(refresh, new Facts(), agent: null));
    }

    /// <summary>A run takes its agents in turn by the number each name carries - a2 before a10 - and every other name after them.</summary>
    [Fact]
    public void AgentsAreTakenInTheOrderOfTheirNumbers()
        => Assert.Equal(["a1", "a2", "a10", "a01", "b"], new[] { "b", "a10", "a01", "a2", "a1" }.Order(OrchestrationRules.AgentNameOrder));

    /// <summary>
    /// A target closed before its turn - deleted by a step that ran meanwhile, beside a rebase that holds its target alone - is passed over, saying why, and the step
    /// does not fail for it: it has no turn to fail.
    /// </summary>
    [Fact]
    public async Task ATargetClosedBeforeItsTurn_IsPassedOver_SayingWhy()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxOpenAgents: 4
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: three
                type: create-agent
                agent: worker.md
                dependsOn: [two]
              - name: rebase
                type: rebase
                others: one
                dependsOn: [three]
              - name: gone
                type: delete-agent
                of: three
                dependsOn: [three]
            """);
        var runner = new Runner();
        var gate = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("rebase", run => run.Target == "a2" ? null : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .Async("rebase", (run, stopped) => run.Target == "a2" ? gate.Hand(stopped) : null)
            .On("gone", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new Facts(), new JumpingClock());

        var session = coordinator.RunAsync(Token);

        // The deletion of a3 ends while a2 has its turn - a rebase holds its target alone, and the deletion a3 and the main
        // tree - so a3 is closed before its own.
        await runner.Ended("gone");
        gate.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);
        var rebase = coordinator.Instances["rebase"];

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, rebase.State);
        Assert.Equal(
            [new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success), new FlowTargetRecord("a3", FlowTargetRecord.PassedOver, 0, Error: "agent 'a3' was closed before its turn")],
            rebase.Targets);
    }

    /// <summary>A fold family step's dry run raises the question the one rule names, with what it is about, a consent's by its kind.</summary>
    [Fact]
    public void TheFoldQuestion_IsTheOneRules_RefusedThenOutsideThenAConsent_APersonsFirst()
    {
        var lacking = new FlowDryRun(
            RequestStanding.NeedsConsent,
            [ConsentKind.FoldNewRows, ConsentKind.FoldLostRows],
            [new FlowNamed(ConsentKind.FoldNewRows, ["R-1"]), new FlowNamed(ConsentKind.FoldLostRows, ["R-2:closing"])],
            [],
            "lacks two")
        {
            Agent = "a1",
        };

        Assert.Equal(new FlowFoldQuestion("foldLostRows", ["R-2:closing"]).Kind, FlowQuestions.FoldQuestionOf(lacking)!.Kind);
        Assert.Equal(["R-2:closing"], FlowQuestions.FoldQuestionOf(lacking)!.Named);
        Assert.Equal("foldOutside", FlowQuestions.FoldQuestionOf(lacking with { Outside = ["c.txt"] })!.Kind);
        Assert.Equal(
            "'fold' was not applied: it lacks what nobody gave (foldLostRows) for 'R-2:closing': lacks two",
            FlowQuestions.FoldProblemOf("fold", lacking, FlowQuestions.FoldQuestionOf(lacking)!));
        Assert.Null(FlowQuestions.FoldQuestionOf(lacking with { Standing = RequestStanding.Refused, Refusals = [RefusalKind.Conflict, RefusalKind.Other], Outside = ["c.txt"] }));

        var conflicts = lacking with { Standing = RequestStanding.Refused, Refusals = [RefusalKind.Conflict], Conflicting = ["src/a.cs"], Lines = ["  src/a.cs   (conflicts)"], Outside = ["c.txt"] };

        Assert.Equal(new FlowFoldQuestion("foldConflicts", ["src/a.cs"]).Kind, FlowQuestions.FoldQuestionOf(conflicts)!.Kind);
        Assert.Equal(
            "'fold' was refused: paths both trees changed conflict in their three-way merge: src/a.cs\n  src/a.cs   (conflicts)",
            FlowQuestions.FoldProblemOf("fold", conflicts, FlowQuestions.FoldQuestionOf(conflicts)!));
    }

    /// <summary>A runner that answers each step as its test scripted it, recording every run it was asked and saying each start to its starts (<see cref="StepStarts"/>).</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly StepStarts _starts = new();
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult?>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>?>> _held = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _ended = new(StringComparer.Ordinal);

        /// <summary>Every run asked, whole, in order.</summary>
        public List<FlowStepRun> Runs { get; } = [];

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        public Runner On(string step, Func<FlowStepRun, FlowStepResult?> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Holds a run of <paramref name="step"/> on the task its script gives, where it gives one: handed what ends the run besides, so a hand it is held on lets it go then.</summary>
        public Runner Async(string step, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>?> script)
        {
            _held[step] = script;
            return this;
        }

        /// <summary>Waits until a run of <paramref name="step"/> has answered, failing once the run goes quiet or its session ends without it (<see cref="StepStarts"/>).</summary>
        public RunWait<bool> Ended(string step) => _starts.Until(EndOf(step).Task, $"no run of '{step}' answered");

        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (Runs)
            {
                Runs.Add(run);
            }

            var held = _held.GetValueOrDefault(run.Step.Name);
            var script = _scripts.GetValueOrDefault(run.Step.Name);

            // What the runner keeps for its test, spelt as no step of what a row counts: the engine's own work is.
            _starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            var result = held?.Invoke(run, cancellationToken) is { } waiting
                ? await waiting.ConfigureAwait(false)
                : script?.Invoke(run) ?? FlowStepResult.Ended(passed: true, HarnessExit.Success);

            EndOf(run.Step.Name).TrySetResult();
            return result;
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        private TaskCompletionSource EndOf(string step)
        {
            lock (_ended)
            {
                if (!_ended.TryGetValue(step, out var ended))
                {
                    ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _ended[step] = ended;
                }

                return ended;
            }
        }
    }

    private sealed class Facts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// The run's records, watched and kept nowhere: a test waits on the first question recommended, or on a change it times,
    /// each held by the starts of the run's runner (<see cref="StepStarts"/>).
    /// </summary>
    /// <param name="starts">The starts of the run's runner (<see cref="Runner.Starts"/>).</param>
    private sealed class Watched(StepStarts starts) : IFlowRecords
    {
        private readonly List<(Func<FlowSnapshot, bool> Holds, TaskCompletionSource<FlowSnapshotStep> Seen)> _waits = [];
        private readonly TaskCompletionSource<string> _recommended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// The id of the first question the run asked, once the advisor has recommended on it: an answer given from then on
        /// ends no advice under way, so nothing the answer starts waits on one. Each read is a wait of its own.
        /// </summary>
        public RunWait<string> Recommended => starts.Until(_recommended.Task, "no question the run asked was recommended on");

        /// <summary>The step of rebase as the first change written after this call whose snapshot <paramref name="holds"/> says left it.</summary>
        /// <param name="holds">What the snapshot holds.</param>
        /// <param name="said">What the snapshot holds, as the call spelt it.</param>
        public RunWait<FlowSnapshotStep> SeenAsync(Func<FlowSnapshot, bool> holds, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(holds))] string said = "")
        {
            var seen = new TaskCompletionSource<FlowSnapshotStep>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_waits)
            {
                _waits.Add((holds, seen));
            }

            return starts.Written(seen.Task, said);
        }

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            snapshot = snapshot.Said();

            lock (_waits)
            {
                foreach (var (holds, seen) in _waits.Where(wait => wait.Holds(snapshot)))
                {
                    seen.TrySetResult(snapshot.Steps.Single(step => step.Instance == "rebase"));
                }
            }
        }

        /// <inheritdoc/>
        public bool Owes(string instance) => false;

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            if (questions is [{ Recommendation.State: "given" or "notObtained" } first, ..])
            {
                _recommended.TrySetResult(first.Id);
            }
        }

        public void Updates(FlowUpdatesFile updates)
        {
        }

        public void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid)
        {
        }
    }

    /// <summary>A graph step reads the main tree, and - where its <c>in</c> names an agent - that agent's tree too.</summary>
    [Fact]
    public void AGraphStep_ReadsTheMainTree_AndTheTreeItsInNames()
    {
        var main = new WorkflowStep { Name = "map", Type = "graphify-codebase" };
        var agents = main with { In = "make" };

        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read)], FlowClaims.Of(main, new Facts()));
        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read), new FlowClaim("a4", FlowClaimKind.Read)], FlowClaims.Of(agents, new Facts(), "a4"));
        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read), new FlowClaim("make", FlowClaimKind.Read)], FlowClaims.Of(agents, new Facts(), agent: null));
    }

    /// <summary>
    /// A sweep runs on the tree it works in - the main tree, or the agent's its <c>in</c> names - and one whose
    /// <c>base</c> names a commit, the item's own or one written out, holds no tree at all: it runs on a copy of its own,
    /// so no fold and no other sweep waits for it.
    /// </summary>
    [Fact]
    public void ASweep_RunsTheTreeItWorksIn_AndOneOfACommit_HoldsNoTree()
    {
        var main = new WorkflowStep { Name = "sweep", Type = "check-mutations" };
        var agents = main with { In = "make" };

        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Run)], FlowClaims.Of(main, new Facts()));
        Assert.Equal([new FlowClaim("a4", FlowClaimKind.Run)], FlowClaims.Of(agents, new Facts(), "a4"));
        Assert.Empty(FlowClaims.Of(main with { Base = "item" }, new Facts()));
        Assert.Empty(FlowClaims.Of(main with { Base = "0123abc" }, new Facts()));
        Assert.Empty(FlowClaims.Of(agents with { Base = "item" }, new Facts(), "a4"));
    }
}
