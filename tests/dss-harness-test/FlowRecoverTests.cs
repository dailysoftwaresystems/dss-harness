using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The recovery in memory, over fake step runners: a failure no handler takes given to <c>recover</c> where the
/// <c>onFailure</c> that decides says so, the hand-over stopping at a loop's member and at a top-level step; the step
/// that gave it the failure running again from where it stopped; a failure of the recovery's own work; the recovery
/// sustaining itself; and its bound asked with a recommended fix, <c>fix</c> handing its text to the next visit.
/// </summary>
public sealed class FlowRecoverTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>
    /// A fold put right again and again costs each visit of the recovery the same, however many there were: the last is told every
    /// visit of the fold, for the part one was cut off in is its work too, and the telling is shared, never made anew. Red where
    /// each step of the recovery is given a list of its own of them.
    /// </summary>
    [Fact]
    public async Task AFoldPutRightAgainAndAgain_IsToldToEachStepThatDoes_InWorkLinearInItsVisits()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var told = new List<IEnumerable<string>>();
                var runner = new FakeRunner()
                    .On("fold", asked => asked <= size ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                    .On("mender", (FlowStepRun run) =>
                    {
                        told.Add(run.Mends);
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                    });
                var coordinator = TestAdvice.Coordinator(
                    Parse($"""
                        name: flow
                        recover:
                          onSuccess: failed-step
                          onFailure: pause
                          maxVisits: {size + 1}
                          steps:
                            - name: mender
                              type: create-agent
                              agent: worker.md
                        steps:
                          - name: made
                            type: create-agent
                            agent: worker.md
                          - name: fold
                            type: fold
                            of: made
                            onFailure: recover
                            dependsOn: [made]
                        """),
                    runner,
                    new RunnerFacts(),
                    new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(Enumerable.Range(1, size), told.Select(mends => mends.Distinct().Count()));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>A runner that answers each step as its test scripted it.</summary>
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees how often the step has run.</summary>
        public FakeRunner On(string step, Func<int, FlowStepResult> script)
        {
            var asked = 0;
            _scripts[step] = _ => Task.FromResult(script(++asked));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = run => Task.FromResult(script(run));
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            return script(run);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>The one open question that fits, or a failure that says there is not exactly one.</summary>
    private static FlowQuestion One(IReadOnlyList<FlowQuestion> open, Func<FlowQuestion, bool> fits)
    {
        var asked = open.Where(fits).ToList();

        if (asked.Count != 1)
        {
            throw new InvalidOperationException($"expected exactly one open question to fit, found {asked.Count}");
        }

        return asked[0];
    }

    /// <summary>
    /// The recovery takes the failures of any number of steps, each its own: its maxVisits bounds the visits it makes
    /// for one step's failures - the loop of that step and the recovery - and nothing counts the visits it makes for
    /// different steps against one another, so a hundred and fifty steps of one scope that each fail once each take a
    /// visit, and each runs again done.
    /// </summary>
    [Fact]
    public async Task TheFailuresOfAHundredAndFiftyStepsOfOneScope_EachTakeAVisitOfTheRecovery()
    {
        const int count = 150;
        var names = Enumerable.Range(1, count).Select(index => $"step-{index.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        var definition = Parse(
            "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  maxVisits: 1\n  steps:\n    - name: mend\n      type: orient\nsteps:\n"
            + string.Concat(names.Select(name => $"  - name: {name}\n    type: orient\n    onFailure: recover\n")));
        var runner = new FakeRunner().On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        foreach (var name in names)
        {
            _ = runner.On(name, (FlowStepRun run) => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }

        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(coordinator.OpenQuestions);

        // One visit of the recovery for each step, each its first for that step, each done.
        var visits = coordinator.Instances.Values.Where(instance => instance.Step.Name == FlowScope.Recovery).ToList();
        Assert.Equal(names.Order(StringComparer.Ordinal), visits.Select(visit => visit.RaisedBy!.Step.Name).Order(StringComparer.Ordinal));
        Assert.All(visits, visit => Assert.Equal((FlowInstanceState.Done, 1), (visit.State, visit.Visit)));
        Assert.All(names, name => Assert.Equal(FlowInstanceState.Done, coordinator.Instances[$"{name}+2"].State));
    }

    /// <summary>A failure whose onFailure says recover is given to the recovery, and the step that failed runs again from where it stopped.</summary>
    [Fact]
    public async Task AFailureSayingRecoverIsGivenToTheRecovery_AndTheFailedStepRunsAgain()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build", "recover.mend", "build+2", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["build"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["build+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// A refresh of the recovery's source is raised as the visit sends the run back to the failed step, and takes what the
    /// visit put right into the tree that step works in before it runs again: its own agent - one turn, never another open
    /// agent's. Where the failed step works in the main tree none is raised.
    /// </summary>
    [Fact]
    public async Task ARefreshOfTheSource_TakesTheFixIntoTheTreeOfTheStepThatRunsAgain_AndNothingWhereItWorksInTheMainTree()
    {
        var definition = Parse("""
            name: flow
            maxOpenAgents: 3
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
                - name: take-in
                  type: refresh
                  of: source
                  all: true
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: two
                type: create-agent
                agent: worker.md
                dependsOn: [one]
              - name: check
                type: build
                in: two
                dependsOn: [two]
                onFailure: recover
              - name: gate
                type: build
                dependsOn: [check]
                onFailure: recover
            """);
        var failed = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");
        var targets = new List<(string Instance, string? Target, string? WorksIn)>();
        var runner = new FakeRunner()
            .On("check", (FlowStepRun run) => run.Visit == 1 ? failed : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("gate", (FlowStepRun run) => run.Visit == 1 ? failed : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("take-in", (FlowStepRun run) =>
            {
                targets.Add((run.Spelling, run.Target, run.WorksIn));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        // The check's agent took the fix in before the check ran again; the gate's visit raised no take-in.
        Assert.Equal(
            ["check", "recover.mend", "recover.take-in", "check+2", "gate", "recover+2.mend", "gate+2"],
            runner.Started.Where(instance => instance is not ("one" or "two")));
        Assert.Equal([("recover.take-in", "a2", null)], targets);
        Assert.Equal([new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["recover.take-in"].Targets);
        Assert.Same(coordinator.Instances["check"], coordinator.Instances["recover.take-in"].RaisedBy);
        Assert.DoesNotContain("recover+2.take-in", coordinator.Instances.Keys);
    }

    /// <summary>
    /// A step that failed over what the configuration alone can say - each leg that failed it lacks its project's outputs, or
    /// the compiler its toolchain names - is taken to no recovery: a person is asked, the engine recommending the answer
    /// itself. One of them failing for anything else goes to the recovery.
    /// </summary>
    [Theory]
    [InlineData(BuildLacks.Undeclared, BuildLacks.Compiler, true)]
    [InlineData(BuildLacks.Undeclared, BuildLacks.Missing, false)]
    [InlineData(BuildLacks.Undeclared, null, false)]
    public async Task WhatTheConfigurationLacks_IsAskedOfAPerson_NeverTakenToTheRecovery(BuildLacks one, BuildLacks? other, bool asks)
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: diagnose
                  type: orient
            steps:
              - name: build
                type: build
                onFailure: recover
            """);
        var failed = new FlowStepResult
        {
            Asked = null,
            Passed = false,
            Exit = LegExit.Unwitnessed,
            Legs = [new FlowLeg("here", LegVerdict.Unwitnessed) { Lacks = one }, new FlowLeg("there", LegVerdict.Unwitnessed) { Lacks = other }],
        };
        var runner = new FakeRunner()
            .On("build", at => at == 1 ? failed : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        if (!asks)
        {
            Assert.Equal((FlowRunStatus.Done, true), (end.Status, runner.Started.Contains("recover.diagnose")));
            return;
        }

        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(("failure", OutcomeCause.Configuration), (asked.Kind, coordinator.Instances["build"].Cause));
        Assert.Equal(
            new FlowRecommendation("given", "retry", Why: "the leg's line says what config.json is to say: put it right, commit it, and the step runs again", By: "engine"),
            asked.Recommendation);
        Assert.Equal(["build"], runner.Started);

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
    }

    /// <summary>A leg red for another compiler than its toolchain declares is the configuration's alone; beside a leg red for the code, or lacking a file its build was to make, it is not.</summary>
    [Theory]
    [InlineData(LegVerdict.Passed, null, false)]
    [InlineData(LegVerdict.Failed, null, true)]
    [InlineData(LegVerdict.Unwitnessed, BuildLacks.Missing, true)]
    public async Task ALegRedForItsCompilerAlone_IsTakenToNoRecovery(LegVerdict verdict, BuildLacks? lacks, bool recovers)
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: diagnose
                  type: orient
            steps:
              - name: build
                type: build
                onFailure: recover
            """);
        var failed = new FlowStepResult
        {
            Asked = null,
            Passed = false,
            Exit = HarnessExit.CommandFailed,
            Legs = [new FlowLeg("here", LegVerdict.Failed) { OtherCompiler = true }, new FlowLeg("there", verdict) { Lacks = lacks }],
        };
        var runner = new FakeRunner()
            .On("build", at => at == 1 ? failed : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal((recovers, recovers ? 0 : 1), (runner.Started.Contains("recover.diagnose"), coordinator.OpenQuestions.Count(asked => asked.Kind == "failure")));
    }

    /// <summary>The recovery reads the step whose failure it took as source: its code, its error, and the fix a person gave.</summary>
    [Fact]
    public async Task TheRecoveryReadsItsSource_CodeErrorAndThePersonsFix()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: diagnose
                  type: orient
                  when: "source.code == 20 && source.direction == 'write the schema by hand'"
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var first = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The recovery's visit 1 is spent with its diagnose never raised - its when read false, for no person had
        // given a fix - and the step failed again: at its bound the run asks, and a fix hands the person's
        // fix to the next visit.
        Assert.Equal(FlowRunStatus.Paused, first.Status);
        Assert.Equal(["build", "build+2"], runner.Started);
        var asked = One(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
        Assert.Equal("fix, more, abort", string.Join(", ", asked.Options));

        Assert.True(coordinator.TryAnswer(asked.Id, "fix", "write the schema by hand", out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The second visit's diagnose reads the person's fix as source.direction, and only for that is it raised.
        Assert.Equal(["build", "build+2", "recover+2.diagnose", "build+3"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2.diagnose"].State);

        // build+3 failed once more, and the bound comes again.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Contains(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
    }

    /// <summary>
    /// The recovery's steps - however deep in it - read, in a template as in an expression, the step that gave the
    /// failure ({source.step}), the recovery's own visit for it ({visit}), and the fix a person gave for that visit
    /// alone ({source.direction}): empty on every other visit.
    /// </summary>
    [Fact]
    public async Task TheRecoverysSteps_ReadTheirSource_TheirVisit_AndAFixGivenForThatVisitAlone()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: inner
                  steps:
                    - name: say
                      type: pause
                      question: 'visit {visit} of {source.step}, told [{source.direction}]'
                      options: [ok]
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(cancel);
        var first = One(coordinator.OpenQuestions, question => question.Kind == "pause");
        Assert.Equal("visit 1 of build, told []", first.Problem);
        Assert.True(coordinator.TryAnswer(first.Id, "ok", out _));

        _ = await coordinator.EndsAsync(cancel);
        var bound = One(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
        Assert.True(coordinator.TryAnswer(bound.Id, "fix", "use the cache", out _));

        _ = await coordinator.EndsAsync(cancel);
        var second = One(coordinator.OpenQuestions, question => question.Kind == "pause");
        Assert.Equal("visit 2 of build+2, told [use the cache]", second.Problem);
        Assert.True(coordinator.TryAnswer(second.Id, "ok", out _));

        _ = await coordinator.EndsAsync(cancel);
        var again = One(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
        Assert.True(coordinator.TryAnswer(again.Id, "more", out _));

        _ = await coordinator.EndsAsync(cancel);
        var third = One(coordinator.OpenQuestions, question => question.Kind == "pause");
        Assert.Equal("visit 3 of build+3, told []", third.Problem);
    }

    /// <summary>A step that fails again is recovered again, until it passes or a person is asked.</summary>
    [Fact]
    public async Task AStepThatFailsAgainIsRecoveredAgain_UntilItPasses()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var runner = new FakeRunner()
            .On("build", asked => asked == 3
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
                : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build", "recover.mend", "build+2", "recover+2.mend", "build+3"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["build+3"].State);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A failure of the recovery's own work, past its steps' retries, does what its onFailure says: a pause asks.</summary>
    [Fact]
    public async Task AFailureOfTheRecoverysOwnWork_PausesWhereItsOnFailureSays()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("mend", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the remedy stayed red"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = One(coordinator.OpenQuestions, question => question.Kind == "failure");
        Assert.Equal("recover", asked.AskedBy(coordinator));
    }

    /// <summary>
    /// retry, answered to the failure of the recovery's own work, runs the recovery again for the same failure: its next
    /// visit, and once it is done the failed step runs again - never a recovery left stranded.
    /// </summary>
    [Fact]
    public async Task ARetryOfTheRecoverysOwnFailure_RunsTheRecoveryAgain_AndThenTheFailedStep()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var runner = new FakeRunner()
            .On("build", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("mend", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the remedy stayed red")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = One(coordinator.OpenQuestions, question => question.Kind == "failure");
        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "recover.mend", "recover+2.mend", "build+2"], runner.Started);
        Assert.Equal(2, coordinator.Instances["recover+2"].Visit);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["build+2"].State);
    }

    /// <summary>A failure of the recovery's own work ends the run where its onFailure says stop.</summary>
    [Fact]
    public async Task AFailureOfTheRecoverysOwnWork_EndsTheRunWhereItsOnFailureSaysStop()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: stop
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("mend", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the remedy stayed red"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(["build", "recover.mend"], runner.Started);
    }

    /// <summary>A handler at its bound after a failure is not asked about in a workflow that declares a recovery: the failure is left unhandled and the recovery takes it.</summary>
    [Fact]
    public async Task AHandlerAtItsBoundAfterFailure_HandsToTheRecoveryAndAsksNothing()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
            """);
        var runner = new FakeRunner()
            .On("build", asked => asked == 3
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
                : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // build failed, fix answered it once, build+2 failed again: fix is at its bound, and the recovery takes the
        // failure without a question.
        Assert.Equal(["build", "fix", "build+2", "recover.mend", "build+3"], runner.Started);
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A member's failure whose hand-over meets a loop that says recover is taken by the recovery for that step, and the loop's other items go on.</summary>
    [Fact]
    public async Task ALoopMembersFailureIsTakenForThatStep_TheLoopsOtherItemsGoOn()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                onFailure: recover
                steps:
                  - name: work
                    type: orient
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a", "b"]}""")))
            .On("work", (FlowStepRun run) => run.Spelling == "items[0].work"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["plan", "items[0].work", "items[1].work", "items[0].recover.mend", "items[0].work+2"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items"].State);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// A step of the recovery taken for a member's failure runs with an id nested in the failing scope, and is declared at
    /// the recovery's own path: its runner is handed that path, which every reading of its declaration starts from - the id's
    /// path names no declaration.
    /// </summary>
    [Fact]
    public async Task ARecoveryStepTakenInsideAGroup_IsHandedItsDeclarationsPath()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                onFailure: recover
                steps:
                  - name: work
                    type: orient
            """);
        var handed = new List<(string Instance, string Declared)>();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("work", (FlowStepRun run) =>
            {
                handed.Add((run.Spelling, run.Declared!.Path));
                return run.Spelling == "items[0].work"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("mend", (FlowStepRun run) =>
            {
                handed.Add((run.Spelling, run.Declared!.Path));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("items[0].work", "items.work"), ("items[0].recover.mend", "recover.mend"), ("items[0].work+2", "items.work")], handed);
    }

    /// <summary>A failure nothing decides, at the top level of a workflow that declares a recovery, pauses: a person is asked.</summary>
    [Fact]
    public async Task ATopLevelFailureNothingDecides_PausesWhereARecoveryIsDeclared()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = One(coordinator.OpenQuestions, question => question.Kind == "failure");
        Assert.Equal("build", asked.AskedBy(coordinator));
    }

    /// <summary>At the recovery's bound the run asks with the advisor's recommendation carried as every question's is; skip skips the step where it is skippable, a skip a person's answer to its failure made.</summary>
    [Fact]
    public async Task AtTheRecoverysBoundTheRunAsks_AndSkipSkipsASkippableStep()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
                skippable: true
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var first = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, first.Status);
        var asked = One(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
        Assert.Contains("'build' failed, and the recovery took it once without putting it right (20", asked.Problem, StringComparison.Ordinal);
        Assert.Equal("more, skip, abort", string.Join(", ", asked.Options));

        Assert.True(coordinator.TryAnswer(asked.Id, "skip", out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["build+2"].State);
        Assert.Equal("skipped by the answer to its bound", coordinator.Instances["build+2"].SkippedBecause);
        Assert.True(coordinator.Instances["build+2"].SkippedOverItsFailure);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>
    /// A skip at the recovery's bound re-decides an ending where it stands: the visit had ended failed and stood on the
    /// question, at work up to that failure and no further, so it keeps its place in the run's order of endings
    /// (<c>FlowCoordinator.StandsEnded</c>) - where a group stopped taking failures (<c>FlowCoordinator.TakingUntil</c>) never
    /// moves with the answer, and a resume reads which group took a failure handed past it as the hand-over did. Red where
    /// the skip gives the visit a new place, after every ending that came while the question waited.
    /// </summary>
    [Fact]
    public async Task ASkipAtTheRecoverysBound_KeepsTheFailedVisitsPlaceInTheRunsOrderOfEndings()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
                skippable: true
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        var failed = coordinator.Instances["build+2"];
        Assert.Equal(FlowInstanceState.Failed, failed.State);
        var place = failed.EndedIn;
        Assert.True(place > 0, $"'build+2' ended at {place}");

        Assert.True(coordinator.TryAnswer(One(coordinator.OpenQuestions, question => question.Kind == "recoveryBound").Id, "skip", out var refused), refused);
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal((FlowInstanceState.Skipped, true, place), (failed.State, failed.SkippedOverItsFailure, failed.EndedIn));
        Assert.True(coordinator.Instances["after"].AttemptBegan > place, $"'after' began at {coordinator.Instances["after"].AttemptBegan}, before 'build+2' ended at {place}");
    }

    /// <summary>
    /// A handler whose failure the recovery takes holds what depends on the step it answers while the recovery works, and
    /// once the recovery is done runs again from where it stopped - a new visit raised by the ending it answers, for no
    /// redirect resets a handler - which that ending then waits on: the step it answers counts handled once the new visit
    /// has ended, never at the failed one's end.
    /// </summary>
    [Fact]
    public async Task AHandlerTheRecoveryTakes_RunsAgainForItsEnding_WhatDependsOnItsSourceWaiting()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: fold
                type: orient
              - name: reconcile
                type: orient
                on: {step: fold, outcome: failure}
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [fold]
            """);
        FlowCoordinator? coordinator = null;
        FlowInstanceState? againAtAfter = null;
        var runner = new FakeRunner()
            .On("fold", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("reconcile", (FlowStepRun run) => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("after", (FlowStepRun _) =>
            {
                againAtAfter = coordinator!.Instances.TryGetValue("reconcile+2", out var again) ? again.State : null;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: fold, by reconcile", end.Summary);
        Assert.Equal(["fold", "reconcile", "recover.mend", "reconcile+2", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, againAtAfter);
        var again = coordinator.Instances["reconcile+2"];
        Assert.Equal((FlowInstanceState.Done, 2), (again.State, again.Visit));
        Assert.Same(coordinator.Instances["fold"], again.RaisedBy);
        Assert.Equal("reconcile", coordinator.Instances["fold"].HandledBy);
    }

    /// <summary>
    /// A rerun of what the recovery put right that an answer gave up stays given up: the redirect that would leave an agent
    /// open asked, stay counted the step handled by the recovery, and the session that goes on - whose start makes every
    /// rerun its records still owe - finds none owed, for the step's record says what took its failure, and the run ends
    /// done without asking again.
    /// </summary>
    [Fact]
    public async Task ARecoveryRerunGivenUpByStay_IsNeverOwedAgain_AtTheNextSessionsStart()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: round
                onFailure: recover
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
            """);
        var runner = new FakeRunner()
            .On("worker", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"agent": "a1"}""")))
            .On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var paused = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        var asked = One(coordinator.OpenQuestions, question => question.Kind == "openAgents");
        Assert.Equal("recover", asked.AskedBy(coordinator));
        Assert.True(coordinator.TryAnswer(asked.Id, "no", out _));

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal("recover", coordinator.Instances["round"].HandledBy);
        Assert.Equal(["round.worker", "round.check", "recover.mend"], runner.Started);
        Assert.DoesNotContain(coordinator.Instances.Keys, id => id == "round+2");
    }
}
