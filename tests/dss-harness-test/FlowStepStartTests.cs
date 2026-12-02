using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What the engine hands a step where it starts (slice 20a): the agent a create-agent step makes, named by the engine
/// with the model it is made for and written to the step's record before its runner is asked, never given twice and
/// named anew once spent; what a validate-plan step's items and scope read and the pull request's base an orient step
/// says; and the run the step belongs to.
/// </summary>
public sealed class FlowStepStartTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A runner that answers each step by its script, keeping every run it was asked.</summary>
    private sealed class Runner : IFlowStepRunner
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every run asked, in order.</summary>
        public List<FlowStepRun> Runs { get; } = [];

        /// <summary>What the records held of the step when its runner was asked: its record's agent and model.</summary>
        public List<(string? Made, string? Model)> RecordedWhenAsked { get; } = [];

        /// <summary>The records the runner reads back where it is asked, as a step's runner would read step.json.</summary>
        public Records? Records { get; set; }

        public Runner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Runs.Add(run);

            if (Records?.Last(run.Instance) is { } recorded)
            {
                RecordedWhenAsked.Add((recorded.Made, recorded.Model));
            }

            return Task.FromResult(_scripts.GetValueOrDefault(run.Step.Name, _ => FlowStepResult.Ended(passed: true, HarnessExit.Success))(run));
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>Records every write of a step's snapshot; names agents over the names it is told are on disk.</summary>
    private sealed class Records(params string[] onDisk) : IFlowRecords
    {
        private readonly List<FlowSnapshotStep> _written = [];

        /// <summary>Every name the engine asked to name over, by each ask.</summary>
        public List<IReadOnlyCollection<string>> Asked { get; } = [];

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            lock (_written)
            {
                if (instance is not null && snapshot.Steps.FirstOrDefault(step => step.Instance == instance) is { } step)
                {
                    _written.Add(step);
                }
            }
        }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
        }

        public void Updates(FlowUpdatesFile updates)
        {
        }

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
        {
        }

        public string NameAgent(IReadOnlyCollection<string> recorded)
        {
            Asked.Add(recorded);
            return OrchestrationRules.NextAgentName([.. recorded, .. onDisk]);
        }

        /// <summary>The last record written of <paramref name="instance"/>.</summary>
        public FlowSnapshotStep? Last(string instance)
        {
            lock (_written)
            {
                return _written.LastOrDefault(step => step.Instance == instance);
            }
        }

        /// <summary>Every record written of <paramref name="instance"/>, in order.</summary>
        public IReadOnlyList<FlowSnapshotStep> All(string instance)
        {
            lock (_written)
            {
                return [.. _written.Where(step => step.Instance == instance)];
            }
        }
    }

    private static FlowCoordinator Coordinator(WorkflowDefinition definition, Runner runner, IFlowRecords? records = null, IReadOnlyDictionary<string, string>? models = null, IReadOnlyDictionary<string, string>? inputs = null, FlowRunPlace? place = null, HarnessConfig? config = null, Func<string?, string, string>? workflowFile = null)
        => TestAdvice.Coordinator(definition, runner, new ConfiguredRunnerFacts(config ?? new HarnessConfig()), new JumpingClock(), inputs, records, runName: "r1", place: place, agentModels: models, workflowFile: workflowFile);

    /// <summary>
    /// A create-agent step is named a1 and given the model resolved for it, both written to its record before its runner
    /// is asked, and handed to the runner; the agent is the step's Made once it is done.
    /// </summary>
    [Fact]
    public async Task ACreateAgentStep_IsNamedWithItsModel_InItsRecord_BeforeItsRunnerIsAsked()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: worker.md
            """);
        var records = new Records();
        var runner = new Runner { Records = records }.On("work", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }));
        var coordinator = Coordinator(definition, runner, records, new Dictionary<string, string>(StringComparer.Ordinal) { ["work"] = "model-one" });

        var end = await coordinator.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(new FlowMadeAgent("a1", "model-one"), runner.Runs.Single().Made);
        Assert.Equal(("a1", "model-one"), runner.RecordedWhenAsked.Single());
        Assert.Equal("a1", coordinator.Instances["work"].Made);
        Assert.Equal("model-one", records.Last("work")!.Model);
    }

    /// <summary>
    /// The next name is one past the highest any step holds and any agent directory the run has, read by the records: a
    /// directory a8 makes the first agent a9 and the second a10.
    /// </summary>
    [Fact]
    public async Task AgentNames_GoOnePastTheHighest_OfTheStepsAndTheRunsDirectories()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: create-agent
                agent: worker.md
              - name: second
                type: create-agent
                agent: worker.md
                dependsOn: [first]
            """);
        var records = new Records("a8", "notes");
        var runner = new Runner();
        var coordinator = Coordinator(definition, runner, records);

        _ = await coordinator.RunAsync(Token);

        Assert.Equal(["a9", "a10"], runner.Runs.Select(run => run.Made!.Name));
        Assert.Equal(["a9"], records.Asked[1]);
    }

    /// <summary>A step run again after an attempt that did not finish is given the same agent: the record names it, and the next call asks for that one.</summary>
    [Fact]
    public async Task AnAttemptRunAgain_IsGivenTheSameAgent()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: worker.md
            """);
        var runner = new Runner().On("work", run => run.Attempt == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "made part way")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }));
        var coordinator = Coordinator(definition, runner, new Records());

        var end = await coordinator.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a1", "a1"], runner.Runs.Select(run => run.Made!.Name));
    }

    /// <summary>A name the runner says is spent is given again to none: the step's record drops it, and its next attempt is named anew.</summary>
    [Fact]
    public async Task ASpentName_IsDropped_AndTheNextAttemptIsNamedAnew()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: worker.md
            """);
        var runner = new Runner().On("work", run => run.Attempt == 1
            ? new FlowStepResult { Asked = null, Passed = false, Exit = HarnessExit.Incomplete, Error = "deleted", NameSpent = true }
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }));
        var coordinator = Coordinator(definition, runner);

        var end = await coordinator.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a1", "a2"], runner.Runs.Select(run => run.Made!.Name));
        Assert.Equal("a2", coordinator.Instances["work"].Made);
    }

    /// <summary>A create-agent step whose output names an agent other than the one the engine named fails, 70: the engine's own fault.</summary>
    [Fact]
    public async Task AnOutputNamingAnotherAgent_FailsTheStep_AsTheEnginesFault()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: worker.md
            """);
        var runner = new Runner().On("work", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = "a7" }));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        var work = coordinator.Instances["work"];
        Assert.Equal(FlowInstanceState.Failed, work.State);
        Assert.Equal(HarnessExit.InternalError, work.Exit);
        Assert.Equal("'work' answered that it made agent 'a7', and the engine named its agent 'a1'", work.Error);
    }

    /// <summary>A validate-plan step is handed what its items and scope read, where it starts; a step of another type, nothing of them.</summary>
    [Fact]
    public async Task AValidatePlanStep_IsHandedWhatItsItemsAndScopeRead()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: validate-plan
                dependsOn: [plan]
                items: 'plan.items'
                scope: 'plan.scope'
            """);
        var runner = new Runner().On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items": [{"name": "one"}], "scope": []}""")));
        var place = new FlowRunPlace("/repo", "r1", "abc", definition);
        var coordinator = Coordinator(definition, runner, place: place);

        _ = await coordinator.RunAsync(Token);

        var check = runner.Runs.Single(run => run.Instance == "check");
        Assert.Equal("""[{"name":"one"}]""", check.Read!["items"].ToNode()!.ToJsonString());
        Assert.Equal("[]", check.Read["scope"].ToNode()!.ToJsonString());
        Assert.Same(place, check.Place);
        Assert.Empty(runner.Runs.Single(run => run.Instance == "plan").Read!);
    }

    /// <summary>
    /// An anchor check's rows or paths, given as an expression, are read where it starts and handed on as names: one that
    /// reads nothing, or null, names none; one written out is the step's own and is not read; and one that yields anything
    /// but a list of names fails the step as an unreadable expression does, its runner never asked.
    /// </summary>
    [Fact]
    public async Task AnAnchorChecksRowsAndPaths_AreReadWhereItStarts()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: orient
              - name: balance
                type: anchor-balance
                dependsOn: [fold]
                rows: 'fold.rows'
              - name: empty
                type: anchor-balance
                dependsOn: [fold]
                rows: 'fold.none'
              - name: unread
                type: anchor-balance
                dependsOn: [fold]
                rows: 'fold.missing'
              - name: written
                type: anchor-balance
                dependsOn: [fold]
                rows: [A-ONE]
              - name: cites
                type: anchor-citations
                dependsOn: [fold]
                paths: 'fold.written'
              - name: wrong
                type: anchor-citations
                dependsOn: [fold]
                paths: 'fold.count'
            """);
        var runner = new Runner().On("fold", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"rows": ["A-ONE", "A-TWO"], "none": null, "written": ["src/a.cs"], "count": [1, 2]}""")));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        string Read(string instance, string key) => runner.Runs.Single(run => run.Instance == instance).Read![key].ToNode()!.ToJsonString();

        Assert.Equal("""["A-ONE","A-TWO"]""", Read("balance", "rows"));
        Assert.Equal("[]", Read("empty", "rows"));
        Assert.Equal("[]", Read("unread", "rows"));
        Assert.Equal("""["src/a.cs"]""", Read("cites", "paths"));
        Assert.Empty(runner.Runs.Single(run => run.Instance == "written").Read!);
        Assert.DoesNotContain(runner.Runs, run => run.Instance == "wrong");
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'paths' of 'wrong': 'fold.count' yields no list of names"),
            (coordinator.Instances["wrong"].State, coordinator.Instances["wrong"].Exit, coordinator.Instances["wrong"].Error));
    }

    /// <summary>
    /// A fold's keys given as expressions are read where it starts and handed on as names under their keys - within,
    /// allow.new and allow.merge. The ones a consent is given with may read nothing, and name none; within reads what it
    /// holds the fold to, and one that reads nothing fails the step as an unreadable expression does, its runner never asked.
    /// </summary>
    [Fact]
    public async Task TheFoldFamilysKeys_AreReadWhereTheStepStarts()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: find
                type: orient
              - name: made
                type: create-agent
                agent: worker.md
              - name: fold
                type: fold
                of: made
                dependsOn: [find, made]
                within: 'find.paths'
                allow:
                  new: 'find.rows'
                  merge: 'find.missing'
              - name: lenient
                type: fold
                of: made
                dependsOn: [find, made]
                allow:
                  new: 'find.missing'
              - name: blind
                type: fold
                of: made
                dependsOn: [fold]
                within: 'find.missing'
            """);
        var runner = new Runner().On("find", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"paths": ["src/a.cs"], "rows": ["A-ONE"], "none": null}""")));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        string Read(string instance, string key) => runner.Runs.Single(run => run.Instance == instance).Read![key].ToNode()!.ToJsonString();

        Assert.Equal("""["src/a.cs"]""", Read("fold", "within"));
        Assert.Equal("""["A-ONE"]""", Read("fold", "allow.new"));
        Assert.Equal("[]", Read("fold", "allow.merge"));
        Assert.Equal("[]", Read("lenient", "allow.new"));
        Assert.DoesNotContain(runner.Runs, run => run.Instance == "blind");
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid), (coordinator.Instances["blind"].State, coordinator.Instances["blind"].Exit));
        Assert.StartsWith("expression 'within' of 'blind': ", coordinator.Instances["blind"].Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reason step's <c>writes</c> given as an expression is read where the step starts and the names it yielded
    /// narrow the step as a written-out list does - the step its runner is handed carries them as its writes - while a
    /// list written out narrows as it always did; an expression that names no path fails the step, for an empty list
    /// would read as no narrowing and a step that owns no path cannot write.
    /// </summary>
    [Fact]
    public async Task AReasonStepsWritesGivenAsAnExpression_AreReadWhereItStarts_AndNarrowAsAListDoes()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: find
                type: orient
              - name: made
                type: create-agent
                agent: worker.md
              - name: narrow
                type: reason
                prompt: work.md
                outputs: work.json
                access: write
                in: made
                dependsOn: [find, made]
                writes: 'find.owned'
              - name: listed
                type: reason
                prompt: work.md
                outputs: work.json
                access: write
                in: made
                dependsOn: [find, made]
                writes: ['docs/**']
              - name: empty
                type: reason
                prompt: work.md
                outputs: work.json
                access: write
                in: made
                dependsOn: [find, made]
                writes: 'find.none'
            """);
        var runner = new Runner().On("find", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"owned": ["src/a.cs", "src/b.cs"], "none": null}""")));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        var narrowed = runner.Runs.Single(run => run.Instance == "narrow");
        Assert.Equal(["src/a.cs", "src/b.cs"], narrowed.Step.Writes!.Written);
        Assert.Null(narrowed.Step.Writes.Expression);
        Assert.False(narrowed.Read!.ContainsKey("writes"));
        Assert.Equal(["docs/**"], runner.Runs.Single(run => run.Instance == "listed").Step.Writes!.Written);
        Assert.DoesNotContain(runner.Runs, run => run.Instance == "empty");
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'writes' of 'empty': 'find.none' names no path"),
            (coordinator.Instances["empty"].State, coordinator.Instances["empty"].Exit, coordinator.Instances["empty"].Error));
    }

    /// <summary>
    /// A refresh's and a rebase's keys given as expressions are read where each starts, under their keys: a refresh's paths,
    /// except and stale, which name none where they read null, and the merge of either, which may read nothing.
    /// </summary>
    [Fact]
    public async Task ARefreshsAndARebasesKeys_AreReadWhereEachStarts()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: find
                type: orient
              - name: made
                type: create-agent
                agent: worker.md
              - name: refresh
                type: refresh
                of: made
                dependsOn: [find, made]
                paths: 'find.paths'
                except: 'find.none'
                stale: 'find.none'
                merge: 'find.missing'
              - name: rebase
                type: rebase
                of: made
                dependsOn: [refresh]
                merge: 'find.rows'
            """);
        var runner = new Runner().On("find", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"paths": ["src/a.cs"], "rows": ["A-ONE"], "none": null}""")));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        string Read(string instance, string key) => runner.Runs.Single(run => run.Instance == instance).Read![key].ToNode()!.ToJsonString();

        Assert.Equal("""["src/a.cs"]""", Read("refresh", "paths"));
        Assert.Equal("[]", Read("refresh", "except"));
        Assert.Equal("[]", Read("refresh", "stale"));
        Assert.Equal("[]", Read("refresh", "merge"));
        Assert.Equal("""["A-ONE"]""", Read("rebase", "merge"));
    }

    /// <summary>
    /// A refresh's paths, except and stale say what it weighs, so one that reads nothing fails the step as an unreadable
    /// expression does, its runner never asked.
    /// </summary>
    [Theory]
    [InlineData("paths")]
    [InlineData("except")]
    [InlineData("stale")]
    public async Task ARefreshsPathsExceptOrStaleReadingNothing_FailsTheStep(string key)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: find
                type: orient
              - name: made
                type: create-agent
                agent: worker.md
              - name: refresh
                type: refresh
                of: made
                dependsOn: [find, made]
                {{key}}: 'find.missing'
            """);
        var runner = new Runner().On("find", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"paths": ["src/a.cs"]}""")));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);
        var refresh = coordinator.Instances["refresh"];

        Assert.DoesNotContain(runner.Runs, run => run.Instance == "refresh");
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid), (refresh.State, refresh.Exit));
        Assert.StartsWith($"expression '{key}' of 'refresh': ", refresh.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A ci-wait that names no commit is handed the one the run last pushed - the sha of the push step that ended done
    /// last - and one that names its own, or of a run that pushed nothing, is handed none.
    /// </summary>
    [Fact]
    public async Task ACiWaitNamingNoCommit_IsHandedTheCommitTheRunLastPushed()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: early
                type: ci-wait
              - name: first
                type: push
                dependsOn: [early]
              - name: second
                type: push
                dependsOn: [first]
              - name: wait
                type: ci-wait
                dependsOn: [second]
              - name: named
                type: ci-wait
                dependsOn: [second]
                commit: abc
            """);
        var runner = new Runner()
            .On("first", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": true, "sha": "111"}""")))
            .On("second", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": true, "sha": "222"}""")));

        _ = await Coordinator(definition, runner).RunAsync(Token);

        Assert.Equal("222", runner.Runs.Single(run => run.Instance == "wait").Read!["commit"].AsTemplateText());
        Assert.False(runner.Runs.Single(run => run.Instance == "named").Read!.ContainsKey("commit"));
        Assert.False(runner.Runs.Single(run => run.Instance == "early").Read!.ContainsKey("commit"));
    }

    /// <summary>
    /// The commit the run last pushed is that of the push that ended done last, by when it ended - never where it is
    /// declared or when it started: of two pushes started together, the one that ended last; a push that failed, or
    /// answered no sha, is passed over, whenever it ended.
    /// </summary>
    [Fact]
    public async Task TheCommitTheRunLastPushed_IsThatOfThePushThatEndedDoneLast()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: second
                type: push
                dependsOn: [first]
              - name: first
                type: push
              - name: broken
                type: push
                dependsOn: [second]
                onFailure: continue
              - name: unsure
                type: push
                dependsOn: [broken]
              - name: wait
                type: ci-wait
                dependsOn: [unsure]
            """);
        var clock = new JumpingClock();
        FlowStepResult Pushed(FlowStepResult result)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            return result;
        }

        var runner = new Runner()
            .On("first", _ => Pushed(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": true, "sha": "111"}"""))))
            .On("second", _ => Pushed(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": true, "sha": "222"}"""))))
            .On("broken", _ => Pushed(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "rejected", output: JsonNode.Parse("""{"pushed": false, "sha": "999"}"""))))
            .On("unsure", _ => Pushed(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": false, "sha": null}"""))));

        _ = await TestAdvice.Coordinator(definition, runner, new ConfiguredRunnerFacts(new HarnessConfig()), clock, null, null, runName: "r1").RunAsync(Token);

        Assert.Equal("222", runner.Runs.Single(run => run.Instance == "wait").Read!["commit"].AsTemplateText());

        // Two pushes never run together - each writes the remote - but one that failed and is run again ends after a push
        // made since it began: the commit is the one pushed last, not the one whose step the run made first.
        var again = Parse("""
            name: flow
            steps:
              - name: early
                type: push
                onFailure: pause
              - name: late
                type: push
              - name: wait
                type: ci-wait
                dependsOn: [early, late]
            """);
        var later = new JumpingClock();
        var pushes = new Runner()
            .On("early", run => PushedLater(run.Attempt == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "rejected", output: JsonNode.Parse("""{"pushed": false, "sha": "lost"}"""))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": true, "sha": "early"}"""))))
            .On("late", _ => PushedLater(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"pushed": true, "sha": "late"}"""))));
        var coordinator = TestAdvice.Coordinator(again, pushes, new ConfiguredRunnerFacts(new HarnessConfig()), later, null, null, runName: "r1");

        _ = await coordinator.RunAsync(Token);
        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out _));
        _ = await coordinator.RunAsync(Token);

        Assert.Equal([("early", 1), ("late", 1), ("early", 2), ("wait", 1)], pushes.Runs.Select(run => (run.Instance, run.Attempt)));
        Assert.Equal("early", pushes.Runs.Single(run => run.Instance == "wait").Read!["commit"].AsTemplateText());

        FlowStepResult PushedLater(FlowStepResult result)
        {
            later.Advance(TimeSpan.FromSeconds(1));
            return result;
        }
    }

    /// <summary>
    /// A check that runs no legs and found red is read by its failOn: red - every check's default but ci-read's - fails it
    /// with the code its check gave; never ends it done with that code, its output kept either way.
    /// </summary>
    [Fact]
    public async Task ACheckWithNoLegsThatFoundRed_IsReadByItsFailOn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: balance
                type: anchor-balance
                onFailure: continue
              - name: cites
                type: anchor-citations
                failOn: never
              - name: read
                type: ci-read
              - name: gate
                type: ci-read
                failOn: red
                onFailure: continue
            """);
        static FlowStepResult Red(int code) => new() { Asked = null, Passed = true, Red = true, Exit = code, Error = "found red", Output = new JsonObject { ["passed"] = false } };
        var runner = new Runner()
            .On("balance", _ => Red(1))
            .On("cites", _ => Red(1))
            .On("read", _ => Red(2))
            .On("gate", _ => Red(2));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        (FlowInstanceState, int?, string?, bool) Ended(string instance)
        {
            var ended = coordinator.Instances[instance];
            return (ended.State, ended.Exit, ended.Error, ended.Output!["passed"]!.GetValue<bool>());
        }

        Assert.Equal((FlowInstanceState.Failed, 1, "found red", false), Ended("balance"));
        Assert.Equal((FlowInstanceState.Done, 1, "found red", false), Ended("cites"));
        Assert.Equal((FlowInstanceState.Done, 2, "found red", false), Ended("read"));
        Assert.Equal((FlowInstanceState.Failed, 2, "found red", false), Ended("gate"));
    }

    /// <summary>A validate-plan step whose items read nothing fails as an unreadable expression does, and its runner is never asked.</summary>
    [Fact]
    public async Task AValidatePlanStepWhoseItemsReadNothing_FailsUnreadable()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: validate-plan
                dependsOn: [plan]
                items: 'plan.items'
            """);
        var runner = new Runner();
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        var check = coordinator.Instances["check"];
        Assert.Equal(FlowInstanceState.Failed, check.State);
        Assert.Equal(HarnessExit.ConfigInvalid, check.Exit);
        Assert.Equal("expression 'items' of 'check': 'plan.items' reads nothing", check.Error);
        Assert.DoesNotContain(runner.Runs, run => run.Instance == "check");
    }

    /// <summary>A validate-plan step whose scope reads nothing is no update: it is handed nothing for it, and runs.</summary>
    [Fact]
    public async Task AValidatePlanStepWhoseScopeReadsNothing_RunsAsNoUpdate()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: validate-plan
                dependsOn: [plan]
                items: 'plan.items'
                scope: 'plan.scope'
            """);
        var runner = new Runner().On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items": [{"name": "one"}]}""")));
        var coordinator = Coordinator(definition, runner);

        var end = await coordinator.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.True(runner.Runs.Single(run => run.Instance == "check").Read!["scope"].IsMissing);
    }

    /// <summary>An orient step is handed the flow's pull request's base, filled from the run's inputs and its name; with no pull-request base, none.</summary>
    [Fact]
    public async Task AnOrientStep_IsHandedThePullRequestsBase_FilledFromTheInputsAndTheRunsName()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: target
                default: develop
            steps:
              - name: orient
                type: orient
              - name: pr
                type: pull-request
                dependsOn: [orient]
                title: the work
                body: body.md
                base: '{input.target}-{run.name}'
            """);
        var runner = new Runner();

        _ = await Coordinator(definition, runner).RunAsync(Token);

        Assert.Equal("develop-r1", runner.Runs.Single(run => run.Instance == "orient").Read!["base"].AsTemplateText());

        var without = Parse("""
            name: flow
            steps:
              - name: orient
                type: orient
            """);
        var bare = new Runner();

        _ = await Coordinator(without, bare).RunAsync(Token);

        Assert.False(bare.Runs.Single().Read!.ContainsKey("base"));
    }

    /// <summary>An orient step whose pull request's base reads nothing fails as an unreadable expression does, and its runner is never asked.</summary>
    [Fact]
    public async Task AnOrientStepWhosePullRequestsBaseReadsNothing_FailsUnreadable()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: orient
                type: orient
              - name: pr
                type: pull-request
                dependsOn: [orient]
                title: the work
                body: body.md
                base: '{input.x}'
            """);
        var runner = new Runner();
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        var orient = coordinator.Instances["orient"];
        Assert.Equal(FlowInstanceState.Failed, orient.State);
        Assert.Equal(HarnessExit.ConfigInvalid, orient.Exit);
        Assert.Equal("expression 'base' of 'orient': '{input.x}' reads nothing", orient.Error);
        Assert.Empty(runner.Runs);
    }

    /// <summary>
    /// A pull request's body is its file's text, read as the step starts and filled by the one grammar - the run's texts
    /// among what it reads, each 'none' where it names nothing - and handed to its runner under body.
    /// </summary>
    [Fact]
    public async Task APullRequestsBody_IsItsFileFilledWhereTheStepStarts()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: pr
                type: pull-request
                title: the work
                body: body.md
            """);
        var runner = new Runner();
        var asked = new List<string>();
        var coordinator = Coordinator(definition, runner, workflowFile: (owner, name) =>
        {
            asked.Add(name);
            return "# {run.name}\n\nchecked: {run.ran}; left: {run.leftover}; assumed: {run.assumptions}; found: {run.preExisting}\n";
        });

        _ = await coordinator.RunAsync(Token);

        Assert.Equal(["body.md"], asked);
        Assert.Equal("# r1\n\nchecked: none; left: none; assumed: none; found: none\n", FlowStepKeys.TextAtStart(runner.Runs.Single(), "body"));
    }

    /// <summary>
    /// A pull request's body that cannot be read - its file not there, a run that reads no file of its workflow - or that
    /// reads nothing fails the step as an unreadable expression does (12), and its runner is never asked.
    /// </summary>
    [Fact]
    public async Task APullRequestsBodyThatCannotBeRead_FailsTheStep_AndItsRunnerIsNeverAsked()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: pr
                type: pull-request
                title: the work
                body: body.md
            """);

        async Task<FlowInstance> PullRequestAsync(Func<string?, string, string>? workflowFile)
        {
            var runner = new Runner();
            var coordinator = Coordinator(definition, runner, workflowFile: workflowFile);

            _ = await coordinator.RunAsync(Token);

            Assert.Empty(runner.Runs);
            return coordinator.Instances["pr"];
        }

        var unread = await PullRequestAsync(null);
        var missing = await PullRequestAsync((owner, _) => throw new HarnessException(HarnessExit.ConfigInvalid, "'body.md', a pull request's body, is not there"));
        var empty = await PullRequestAsync((owner, _) => "{input.x}");

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'body' of 'pr': 'body.md', its body, is a file of the workflow, and this run reads none"),
            (unread.State, unread.Exit, unread.Error));
        Assert.Equal((FlowInstanceState.Failed, "expression 'body' of 'pr': 'body.md', a pull request's body, is not there"), (missing.State, missing.Error));
        Assert.Equal((FlowInstanceState.Failed, "expression 'body' of 'pr': '{input.x}' reads nothing"), (empty.State, empty.Error));
    }

    /// <summary>The next agent's name: one past the highest a&lt;N&gt; there, names of another shape counting for none.</summary>
    [Theory]
    [InlineData(new string[0], "a1")]
    [InlineData(new[] { "a1", "a2" }, "a3")]
    [InlineData(new[] { "a9", "a10", "a2" }, "a11")]
    [InlineData(new[] { "a01", "ab", "b7", "a", "a-1", "A5" }, "a1")]
    [InlineData(new[] { "a4", "a99999999999999999999", "a9223372036854775807" }, "a5")]
    public void TheNextAgentName_IsOnePastTheHighest(string[] taken, string next)
        => Assert.Equal(next, OrchestrationRules.NextAgentName(taken));

    /// <summary>
    /// A leg step is handed the agent its in names, as that step's create-agent made it, and its record says the tree is
    /// let go once every copy its legs work in is made - or the leg ended without one, its sync refused - and every leg
    /// in the tree itself has ended, and not before every leg is placed: one placed after a copy was made may work in the
    /// tree itself. A step whose legs never let it go says nothing of it.
    /// </summary>
    [Theory]
    [InlineData("copy made", true)]
    [InlineData("ended without its copy", true)]
    [InlineData("in the tree, still working", false)]
    [InlineData("a leg placed after a copy was made", false)]
    public async Task ALegStep_IsHandedItsAgent_AndItsRecordSaysWhenItsTreeIsLetGo(string legs, bool letGo)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: agents/worker.md
              - name: checks
                type: build
                in: work
                dependsOn: [work]
            """);
        var records = new Records();
        var runner = new Runner().On("checks", run =>
        {
            if (legs == "a leg placed after a copy was made")
            {
                run.Events.LegPlaced("far", inACopy: true);
                run.Events.LegCopyMade("far");
                run.Events.LegPlaced("here", inACopy: false);
                run.Events.EveryLegPlaced();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }

            run.Events.LegPlaced("far", inACopy: legs != "in the tree, still working");
            run.Events.EveryLegPlaced();

            if (legs == "copy made")
            {
                run.Events.LegCopyMade("far");
            }
            else if (legs == "ended without its copy")
            {
                run.Events.LegEnded("far");
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        _ = await Coordinator(definition, runner, records, models: new Dictionary<string, string> { ["work"] = "model-one" }).RunAsync(Token);

        Assert.Equal("a1", runner.Runs.Single(run => run.Instance == "checks").WorksIn);
        Assert.Null(runner.Runs.Single(run => run.Instance == "work").WorksIn);
        Assert.Equal(letGo, records.Last("checks")!.Copied);
    }

    /// <summary>
    /// A reason step that goes on with another's work works in that step's agent and holds that step's claims: it is
    /// handed the agent the resumed step's <c>in</c> names, and holds write on its tree, as the resumed step's access says.
    /// </summary>
    [Fact]
    public async Task AReasonStepThatResumesAnother_WorksInThatStepsAgent_AndHoldsItsClaims()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: agents/worker.md
              - name: think
                type: reason
                agent: agents/thinker.md
                prompt: think.md
                outputs: think.json
                in: work
                access: write
                dependsOn: [work]
              - name: again
                type: reason
                prompt: again.md
                outputs: again.json
                resume: think
                dependsOn: [think]
            """);
        FlowCoordinator? coordinator = null;
        List<FlowClaim>? held = null;
        var runner = new Runner().On("again", _ =>
        {
            held = [.. coordinator!.Instances["again"].HeldClaims];
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        Assert.Equal("a1", runner.Runs.Single(run => run.Instance == "again").WorksIn);
        Assert.Equal(runner.Runs.Single(run => run.Instance == "think").WorksIn, runner.Runs.Single(run => run.Instance == "again").WorksIn);
        Assert.Contains(new FlowClaim("a1", FlowClaimKind.Write), held!);
    }

    /// <summary>
    /// Each item of a forEach goes on with its own item's work: the step it resumes is found in its own item's scope,
    /// never a sibling's, so each works in the agent its item made.
    /// </summary>
    [Fact]
    public async Task EachItemsResume_WorksInItsOwnItemsAgent()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: work
                    type: create-agent
                    agent: agents/worker.md
                  - name: think
                    type: reason
                    agent: agents/thinker.md
                    prompt: think.md
                    outputs: think.json
                    in: work
                    access: write
                    dependsOn: [work]
                  - name: again
                    type: reason
                    prompt: again.md
                    outputs: again.json
                    resume: think
                    dependsOn: [think]
            """);
        var runner = new Runner().On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: System.Text.Json.Nodes.JsonNode.Parse("""{"list": ["x", "y"]}""")!.AsObject()));

        _ = await Coordinator(definition, runner).RunAsync(Token);

        string? WorksIn(string instance) => runner.Runs.Single(run => run.Instance == instance).WorksIn;

        Assert.Equal(WorksIn("items[0].think"), WorksIn("items[0].again"));
        Assert.Equal(WorksIn("items[1].think"), WorksIn("items[1].again"));
        Assert.NotNull(WorksIn("items[0].again"));
        Assert.NotEqual(WorksIn("items[0].again"), WorksIn("items[1].again"));
    }

    /// <summary>
    /// What an attempt said of its tree is its own: one run again after an attempt that let its tree go - once the step's
    /// failure is answered retry, and the record of the attempt waiting to start is written - has let nothing go until
    /// its own legs do, and no record of it says otherwise.
    /// </summary>
    [Fact]
    public async Task AnAttemptRunAgain_HasLetNothingGo_UntilItsOwnLegsDo()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: checks
                type: build
                onFailure: pause
            """);
        var records = new Records();
        var runner = new Runner().On("checks", run =>
        {
            if (run.Attempt == 1)
            {
                run.Events.LegPlaced("far", inACopy: true);
                run.Events.EveryLegPlaced();
                run.Events.LegCopyMade("far");
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "a leg failed");
            }

            run.Events.LegPlaced("here", inACopy: false);
            run.Events.EveryLegPlaced();
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var coordinator = Coordinator(definition, runner, records);

        _ = await coordinator.RunAsync(Token);

        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out _));
        Assert.Contains(records.All("checks"), step => step.Attempt == 2);

        _ = await coordinator.RunAsync(Token);

        Assert.Equal([1, 2], runner.Runs.Select(run => run.Attempt));
        Assert.Contains(records.All("checks"), step => step.Attempt == 1 && step.Copied);
        Assert.All(records.All("checks").Where(step => step.Attempt == 2), step => Assert.False(step.Copied));
    }

    /// <summary>
    /// A run step whose runner - or a runner its run checks name - writes the tree holds write on it, as the configuration
    /// says, and never lets it go while its legs work: its record never says the tree was let go.
    /// </summary>
    [Theory]
    [InlineData("tidy")]
    [InlineData("probe")]
    public async Task ARunStepWhoseRunWritesTheTree_NeverLetsItGo(string runner)
    {
        var definition = Parse($"""
            name: flow
            steps:
              - name: work
                type: create-agent
                agent: agents/worker.md
              - name: shape
                type: run
                runner: {runner}
                in: work
                dependsOn: [work]
            """);
        var config = new HarnessConfig
        {
            PredefinedRunners =
            {
                ["tidy"] = new RunnerConfig { WritesTree = true },
                ["probe"] = new RunnerConfig
                {
                    ExpectedExceptions =
                    [
                        new ExpectedException
                        {
                            ExceptionType = "Flake",
                            Messages = ["it flaked"],
                            Message = "excused: the device was busy",
                            EarnedOn = "2026-10-13",
                            EarnedAt = "local",
                            Mechanism = "the device is shared",
                            Anchor = "D-AREA-TOPIC-ONE",
                            RunChecks = [new RunCheck { PredefinedRunner = "TIDY" }],
                        },
                    ],
                },
            },
        };
        var records = new Records();
        var steps = new Runner().On("shape", run =>
        {
            run.Events.LegPlaced("here", inACopy: false);
            run.Events.EveryLegPlaced();
            run.Events.LegEnded("here");
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        _ = await Coordinator(definition, steps, records, models: new Dictionary<string, string> { ["work"] = "model-one" }, config: config).RunAsync(Token);

        Assert.False(records.Last("shape")!.Copied);
        Assert.Equal(FlowInstanceState.Done, records.Last("shape")!.State);
    }

    /// <summary>
    /// Every text a step hands on is filled where it starts, and the runner is given the step as it is to run: a test's
    /// exclusions and labels and a run's inputs, an exclusion or label that fills to nothing not given, and a test's filter
    /// as the units it reads; one that reads nothing fails the step as an unreadable expression does, and its runner is
    /// never asked.
    /// </summary>
    [Fact]
    public async Task AStepsTemplates_AreFilledWhereItStarts_AndOneFilledToNothingIsNotGiven()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: slow
                default: slow-suite
              - name: none
                default: ''
            steps:
              - name: verify
                type: test
                exclude: ['{input.slow}', '{input.none}', 'fixed']
                labels: ['{input.none}']
              - name: verify-some
                type: test
                filter: [only-slow-suite, only-fixed, only-slow-suite]
              - name: shape
                type: run
                runner: probe
                inputs:
                  target: '{input.slow}-{run.name}'
            """);
        var runner = new Runner();

        _ = await Coordinator(definition, runner).RunAsync(Token);

        var verify = runner.Runs.Single(run => run.Instance == "verify").Step;
        Assert.Null(verify.Filter);
        Assert.Equal(["slow-suite", "fixed"], verify.Exclude);
        Assert.Empty(verify.Labels);
        Assert.Equal(["only-slow-suite", "only-fixed"], runner.Runs.Single(run => run.Instance == "verify-some").Step.Filter!.Written);
        Assert.Equal("slow-suite-r1", runner.Runs.Single(run => run.Instance == "shape").Step.Inputs["target"]);

        var unreadable = Parse("""
            name: flow
            steps:
              - name: verify
                type: test
                labels: ['fast', '{input.missing}']
            """);
        var refused = new Runner();
        var coordinator = Coordinator(unreadable, refused);

        _ = await coordinator.RunAsync(Token);

        var step = coordinator.Instances["verify"];
        Assert.Equal(FlowInstanceState.Failed, step.State);
        Assert.Equal(HarnessExit.ConfigInvalid, step.Exit);
        Assert.Equal("expression 'labels' of 'verify': '{input.missing}' reads nothing", step.Error);
    }

    /// <summary>
    /// Each reviewer whose answer a route-findings step routes - every reason step of the group its findings read, which
    /// gathers the member it reads - is handed, where it starts, what the route will refuse of that member, over the
    /// classes the route reads from the item's plan and its record: so a wrong class is asked again at the reviewer's own
    /// answer. A reason step no route reads is handed nothing.
    /// </summary>
    [Fact]
    public async Task AReviewerWhoseFindingsARouteRoutes_IsHeldToWhatTheRouteTakes()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: plan
                type: orient
              - name: review
                gather: [findings]
                dependsOn: [plan]
                steps:
                  - name: correctness
                    type: reason
                    prompt: review.md
                    outputs: review.json
                    independent: true
                  - name: tests
                    type: reason
                    prompt: review.md
                    outputs: review.json
                    independent: true
              - name: route
                type: route-findings
                in: made
                findings: 'review.findings'
                classes: 'plan.classes'
                record: 'plan.record'
                dependsOn: [review, made]
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [route]
            """);
        var runner = new Runner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"classes":[{"id":"c-rate","home":{"path":"src/Home.cs","symbol":"Home"}}],"record":[{"class":"N1"}]}""")))
            .On("correctness", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"findings":[]}""")))
            .On("tests", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"findings":[]}""")));

        var coordinator = Coordinator(definition, runner);
        var end = await coordinator.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var answer = JsonNode.Parse("""{"findings":[{"class":"reopened","reopens":"C9","severity":"high"},{"class":"reopened","reopens":"N1","severity":"low"}]}""")!;

        foreach (var reviewer in new[] { "review.correctness", "review.tests" })
        {
            var holds = runner.Runs.Single(run => run.Instance == reviewer).AnswerHolds;

            Assert.NotNull(holds);
            Assert.Equal(["findings[0].reopens: 'C9' is no class of the item: the item's are 'c-rate', 'N1'; name one exactly, or class the finding introduced"], holds(answer));
        }

        Assert.Null(runner.Runs.Single(run => run.Instance == "other").AnswerHolds);
    }

    /// <summary>
    /// A reason step whose answer a check declared beside it judges is handed that check where it starts, as the run would
    /// start the check then: a class closure whose record reads the builder's latest closure - handed to the builder and to
    /// the step that goes on with its work alike - its record and arms filled from the answer and its classes read now, the
    /// agent its in names; and a plan check whose items and scope read the plan's latest output. A check declared in another
    /// scope, which reads the answer only once that scope has ended, is handed to nobody; a reason step no check judges is
    /// handed none.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseAnswerACheckBesideItJudges_IsHandedThatCheckWhereItStarts()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: orient
                type: orient
              - name: implement
                type: reason
                in: made
                prompt: work.md
                outputs: work.json
                dependsOn: [made, orient]
              - name: closure
                type: class-closure
                in: made
                classes: 'orient.classes'
                record: 'implement.latest.closure'
                arms: 'implement.latest.arms'
                dependsOn: [implement]
              - name: mend
                type: reason
                resume: implement
                dependsOn: [closure]
                prompt: work.md
                outputs: work.json
              - name: planning
                dependsOn: [mend]
                steps:
                  - name: plan
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    dependsOn: [plan]
                    items: 'plan.latest.items'
                    scope: 'plan.latest.scope'
              - name: late-check
                type: validate-plan
                items: 'planning.plan.latest.items'
                dependsOn: [planning]
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [late-check]
            """);
        var runner = new Runner()
            .On("orient", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"classes":[{"id":"c-rate"}]}""")))
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items":[],"scope":[]}""")))
            .On("implement", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"closure":[],"arms":[]}""")))
            .On("mend", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"closure":[],"arms":[]}""")));
        var place = new FlowRunPlace("/repo", "r1", "abc", definition);
        var coordinator = Coordinator(definition, runner, place: place);

        _ = await coordinator.RunAsync(Token);

        var made = coordinator.Instances["made"].Made;
        Assert.NotNull(made);

        // The builder and the step that goes on with its work are each handed the class closure, and nothing else.
        foreach (var builder in new[] { "implement", "mend" })
        {
            var check = Assert.Single(runner.Runs.Single(run => run.Instance == builder).AnswerChecks);

            Assert.Equal(("closure", "closure", made), (check.Run.Instance, check.Run.Path, check.Run.WorksIn));
            Assert.Same(place, check.Run.Place);
            Assert.Equal(["arms", "record"], check.Answered.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(["closure"], check.Answered["record"]);
            Assert.Equal(["arms"], check.Answered["arms"]);
            Assert.Equal(["classes"], check.Run.Read!.Keys);
            Assert.Equal("""[{"id":"c-rate"}]""", check.Run.Read["classes"].ToNode()!.ToJsonString());

            // What the check reads of an answer is the answer's own members, under the keys it reads them by.
            var read = check.ReadOf(JsonNode.Parse("""{"closure":[{"class":"c-rate"}],"arms":["a-1"]}""")!);
            Assert.Equal(("""[{"class":"c-rate"}]""", """["a-1"]""", """[{"id":"c-rate"}]"""), (read["record"].ToNode()!.ToJsonString(), read["arms"].ToNode()!.ToJsonString(), read["classes"].ToNode()!.ToJsonString()));
        }

        // The plan is handed the check beside it, which reads its items and its scope - and not the one after its group.
        var planCheck = Assert.Single(runner.Runs.Single(run => run.Instance == "planning.plan").AnswerChecks);

        Assert.Equal(("planning.check", "planning.check"), (planCheck.Run.Instance, planCheck.Run.Path));
        Assert.Equal(["items", "scope"], planCheck.Answered.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["items"], planCheck.Answered["items"]);
        Assert.Equal(["scope"], planCheck.Answered["scope"]);
        Assert.Empty(planCheck.Run.Read!);
        Assert.True(planCheck.ReadOf(JsonNode.Parse("""{"items":[{"name":"one"}]}""")!)["scope"].IsMissing);

        Assert.Empty(runner.Runs.Single(run => run.Instance == "other").AnswerChecks);
    }

    /// <summary>
    /// The reason step whose answer gives the form a shard-form step beside it keeps is handed that step where it starts:
    /// the form filled from the answer, the leg and the count read now, and no agent, for the one it works in is not made.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseFormAShardFormStepBesideItKeeps_IsHandedThatStepWhereItStarts()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: orient
                type: orient
              - name: find
                type: reason
                prompt: find.md
                outputs: find.json
                dependsOn: [orient]
              - name: made
                type: create-agent
                agent: worker.md
                dependsOn: [find]
              - name: keep
                type: shard-form
                in: made
                dependsOn: [made]
                leg: 'orient.leg'
                shards: 'orient.shards'
                form: 'find.latest.form'
            """);
        var runner = new Runner()
            .On("orient", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"leg":"native","shards":4}""")))
            .On("find", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"form":null}""")));

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        var check = Assert.Single(runner.Runs.Single(run => run.Instance == "find").AnswerChecks);
        var read = check.ReadOf(JsonNode.Parse("""{"form":{"list":["--list"]}}""")!);

        Assert.Equal(("keep", (string?)null), (check.Run.Instance, check.Run.WorksIn));
        Assert.Equal([ShardFormStepRunner.FormKey], check.Answered.Keys);
        Assert.Equal(
            ("native", "4", """{"list":["--list"]}"""),
            (
                read[ShardFormStepRunner.LegKey].AsTemplateText(),
                read[ShardSplit.ShardsKey].AsTemplateText(),
                read[ShardFormStepRunner.FormKey].ToNode()!.ToJsonString()));
    }
}
