using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What the engine hands a step where it starts: the agent a create-agent step makes, named by the engine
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

            if (Records?.Last(run.Spelling) is { } recorded)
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

        /// <summary>What followed every name the engine asked to name over, by each ask.</summary>
        public List<string> Asked { get; } = [];

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            lock (_written)
            {
                if (snapshot.Said(instance) is { } spelt && snapshot.Said().Steps.FirstOrDefault(step => step.Instance == spelt) is { } step)
                {
                    _written.Add(step);
                }
            }
        }

        /// <inheritdoc/>
        public bool Owes(string instance) => false;

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
        }

        public void Updates(FlowUpdatesFile updates)
        {
        }

        public void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid)
        {
        }

        public string NameAgent(OrchestrationRules.AgentNames names)
        {
            Asked.Add(names.Following);

            foreach (var held in onDisk)
            {
                names.Take(held);
            }

            return names.Give();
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
        Assert.Equal(["a1", "a10"], records.Asked);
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

        var check = runner.Runs.Single(run => run.Spelling == "check");
        Assert.Equal("""[{"name":"one"}]""", check.Read!["items"].ToNode()!.ToJsonString());
        Assert.Equal("[]", check.Read["scope"].ToNode()!.ToJsonString());
        Assert.Same(place, check.Place);
        Assert.Empty(runner.Runs.Single(run => run.Spelling == "plan").Read!);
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

        string Read(string instance, string key) => runner.Runs.Single(run => run.Spelling == instance).Read![key].ToNode()!.ToJsonString();

        Assert.Equal("""["A-ONE","A-TWO"]""", Read("balance", "rows"));
        Assert.Equal("[]", Read("empty", "rows"));
        Assert.Equal("[]", Read("unread", "rows"));
        Assert.Equal("""["src/a.cs"]""", Read("cites", "paths"));
        Assert.Empty(runner.Runs.Single(run => run.Spelling == "written").Read!);
        Assert.DoesNotContain(runner.Runs, run => run.Spelling == "wrong");
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'paths' of 'wrong': 'fold.count' yields no list of names"),
            (coordinator.Instances["wrong"].State, coordinator.Instances["wrong"].Exit, coordinator.Instances["wrong"].Error));
    }

    /// <summary>
    /// An anchor check's paths yielded where it starts are held to the rule its paths written out are: one with a '.' segment
    /// or a doubled separator fails the step as an unreadable expression does, naming the spelling to write, its runner never
    /// asked - read as yielded, it held the check to a file no citation names, and the check passed. Red where the yielded
    /// paths were handed on with no spelling asked.
    /// </summary>
    [Fact]
    public async Task AnAnchorChecksPathYieldedWithADotOrADoubledSeparator_FailsTheStep_NamingTheSpellingToWrite()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: orient
              - name: kept
                type: anchor-citations
                dependsOn: [fold]
                paths: 'fold.kept'
              - name: dotted
                type: anchor-citations
                dependsOn: [fold]
                paths: 'fold.dotted'
                onFailure: continue
              - name: doubled
                type: anchor-citations
                dependsOn: [fold]
                paths: 'fold.doubled'
                onFailure: continue
            """);
        var runner = new Runner().On("fold", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"dotted": ["src/b/a.cs", "src/./b/c.cs"], "doubled": ["src//b/c.cs"], "kept": ["src/b/c.cs"]}""")));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        (FlowInstanceState, int?, string?) Ended(string instance)
            => (coordinator.Instances[instance].State, coordinator.Instances[instance].Exit, coordinator.Instances[instance].Error);

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'paths' of 'dotted': 'fold.dotted' yields 'src/./b/c.cs', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'"),
            Ended("dotted"));
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'paths' of 'doubled': 'fold.doubled' yields 'src//b/c.cs', which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'"),
            Ended("doubled"));
        Assert.Equal(["fold", "kept"], runner.Runs.Select(run => run.Spelling));
        Assert.Equal("""["src/b/c.cs"]""", runner.Runs.Single(run => run.Spelling == "kept").Read!["paths"].ToNode()!.ToJsonString());
    }

    /// <summary>
    /// An anchor check's path yielded where it starts that is no path from the tree's root - rooted on any system, holding a
    /// '..' segment, or naming nothing - fails the step by the rule a path written out is held to, naming the spelling to
    /// write where there is one, its runner never asked: handed on, it held the check to a file no citation names, and the
    /// check passed. Red where the rule asked the '.' segments and doubled separators alone.
    /// </summary>
    /// <param name="path">The path, as the expression yields it.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("/repo/src/b.cs", "is rooted, where a citation names its file by its path from the tree's root; write that path")]
    [InlineData(@"C:\repo\src\b.cs", "is rooted, where a citation names its file by its path from the tree's root; write that path")]
    [InlineData("src/../src/b/c.cs", "holds a '..' segment, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'")]
    [InlineData("src/x/../b/c.cs", "holds a '..' segment, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'")]
    [InlineData("../b/c.cs", "climbs out of the tree, where no citation names a file; name a file inside it")]
    [InlineData("./", "names no file of the tree; name the file whose citations the check is held to")]
    [InlineData(".", "names no file of the tree; name the file whose citations the check is held to")]
    public async Task AnAnchorChecksPathYieldedRootedClimbingOrNamingNothing_FailsTheStep_NamingTheSpellingToWriteWhereThereIsOne(string path, string why)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fold
                type: orient
              - name: yielded
                type: anchor-citations
                dependsOn: [fold]
                paths: 'fold.paths'
                onFailure: continue
            """);
        var runner = new Runner().On("fold", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["paths"] = new JsonArray("src/b/a.cs", path) }));
        var coordinator = Coordinator(definition, runner);

        _ = await coordinator.RunAsync(Token);

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, $"expression 'paths' of 'yielded': 'fold.paths' yields '{path}', which {why}"),
            (coordinator.Instances["yielded"].State, coordinator.Instances["yielded"].Exit, coordinator.Instances["yielded"].Error));
        Assert.Equal(["fold"], runner.Runs.Select(run => run.Spelling));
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

        string Read(string instance, string key) => runner.Runs.Single(run => run.Spelling == instance).Read![key].ToNode()!.ToJsonString();

        Assert.Equal("""["src/a.cs"]""", Read("fold", "within"));
        Assert.Equal("""["A-ONE"]""", Read("fold", "allow.new"));
        Assert.Equal("[]", Read("fold", "allow.merge"));
        Assert.Equal("[]", Read("lenient", "allow.new"));
        Assert.DoesNotContain(runner.Runs, run => run.Spelling == "blind");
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

        var narrowed = runner.Runs.Single(run => run.Spelling == "narrow");
        Assert.Equal(["src/a.cs", "src/b.cs"], narrowed.Step.Writes!.Written);
        Assert.Null(narrowed.Step.Writes.Expression);
        Assert.False(narrowed.Read!.ContainsKey("writes"));
        Assert.Equal(["docs/**"], runner.Runs.Single(run => run.Spelling == "listed").Step.Writes!.Written);
        Assert.DoesNotContain(runner.Runs, run => run.Spelling == "empty");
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

        string Read(string instance, string key) => runner.Runs.Single(run => run.Spelling == instance).Read![key].ToNode()!.ToJsonString();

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

        Assert.DoesNotContain(runner.Runs, run => run.Spelling == "refresh");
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

        Assert.Equal("222", runner.Runs.Single(run => run.Spelling == "wait").Read!["commit"].AsTemplateText());
        Assert.False(runner.Runs.Single(run => run.Spelling == "named").Read!.ContainsKey("commit"));
        Assert.False(runner.Runs.Single(run => run.Spelling == "early").Read!.ContainsKey("commit"));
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

        Assert.Equal("222", runner.Runs.Single(run => run.Spelling == "wait").Read!["commit"].AsTemplateText());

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

        Assert.Equal([("early", 1), ("late", 1), ("early", 2), ("wait", 1)], pushes.Runs.Select(run => (run.Spelling, run.Attempt)));
        Assert.Equal("early", pushes.Runs.Single(run => run.Spelling == "wait").Read!["commit"].AsTemplateText());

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
        Assert.DoesNotContain(runner.Runs, run => run.Spelling == "check");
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
        Assert.True(runner.Runs.Single(run => run.Spelling == "check").Read!["scope"].IsMissing);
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

        Assert.Equal("develop-r1", runner.Runs.Single(run => run.Spelling == "orient").Read!["base"].AsTemplateText());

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
    /// reads nothing fails the step as an unreadable expression does (12), and its runner is never asked; so does one changed
    /// after the check that reads the run's own with no name after them, which the check refuses, saying what they are -
    /// never read as the run's values whole - and one that holds such a read, or a text with no name, on the side of a ?? the
    /// run would pass over: it is refused from what it reads, before it reads anything of that placeholder - a text of a name
    /// the workflow declares none of among them. Red where such a read is read whole (FlowRunValues.ReadBy), or passed over
    /// (FlowRefusedReads.Checked).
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
        var whole = await PullRequestAsync((owner, _) => "# {run}");
        var passedOver = await PullRequestAsync((owner, _) => "# {run.status ?? run}");
        var textPassedOver = await PullRequestAsync((owner, _) => "# {run.status ?? text}");
        var undeclaredPassedOver = await PullRequestAsync((owner, _) => "# {run.status ?? text.nope}");

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'body' of 'pr': 'body.md', its body, is a file of the workflow, and this run reads none"),
            (unread.State, unread.Exit, unread.Error));
        Assert.Equal((FlowInstanceState.Failed, "expression 'body' of 'pr': 'body.md', a pull request's body, is not there"), (missing.State, missing.Error));
        Assert.Equal((FlowInstanceState.Failed, "expression 'body' of 'pr': '{input.x}' reads nothing"), (empty.State, empty.Error));
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, $"expression 'body' of 'pr': '{{run}}': the run's own are read by name alone, and this names none: {FlowRunValues.Own}"),
            (whole.State, whole.Exit, whole.Error));
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, $"expression 'body' of 'pr': '{{run.status ?? run}}': the run's own are read by name alone, and this names none: {FlowRunValues.Own}"),
            (passedOver.State, passedOver.Exit, passedOver.Error));
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'body' of 'pr': '{run.status ?? text}': a text is read by its name alone: {text.<name>} with nothing under it"),
            (textPassedOver.State, textPassedOver.Exit, textPassedOver.Error));
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, "expression 'body' of 'pr': '{run.status ?? text.nope}': the workflow 'flow' declares no text 'nope'"),
            (undeclaredPassedOver.State, undeclaredPassedOver.Exit, undeclaredPassedOver.Error));
    }

    /// <summary>The next agent's name: one past the highest a&lt;N&gt; there, names of another shape counting for none.</summary>
    [Theory]
    [InlineData(new string[0], "a1")]
    [InlineData(new[] { "a1", "a2" }, "a3")]
    [InlineData(new[] { "a9", "a10", "a2" }, "a11")]
    [InlineData(new[] { "a01", "ab", "b7", "a", "a-1", "A5" }, "a1")]
    [InlineData(new[] { "a4", "a99999999999999999999", "a9223372036854775807" }, "a5")]
    public void TheNextAgentName_IsOnePastTheHighest(string[] taken, string next)
    {
        var names = new OrchestrationRules.AgentNames("r1");

        foreach (var name in taken)
        {
            names.Take(name);
        }

        Assert.Equal(next, names.Following);
        Assert.Equal(next, names.Give());
        Assert.NotEqual(next, names.Give());
    }

    /// <summary>
    /// A run's agents pass over the run's own name, where it is one the run would give, and over nothing else: the names begin
    /// and go on as in any run, and the longest a run may give counts the one passed over. Red where the run's name is not asked
    /// (OrchestrationRules.AgentNames), or raises the numbers with it.
    /// </summary>
    [Theory]
    [InlineData("a1", new string[0], "a2", "a3")]
    [InlineData("a2", new string[0], "a1", "a3")]
    [InlineData("a5", new[] { "a4" }, "a6", "a7")]
    [InlineData("a900", new string[0], "a1", "a2")]
    [InlineData("a01", new string[0], "a1", "a2")]
    public void AnAgentsName_PassesOverItsRunsOwn_AndNothingElse(string run, string[] taken, string first, string second)
    {
        var names = new OrchestrationRules.AgentNames(run);

        foreach (var name in taken)
        {
            names.Take(name);
        }

        Assert.Equal((first, second), (names.Give(), names.Give()));
        Assert.Equal((2, 3, 3), (OrchestrationRules.LongestGeneratedAgentName(9, "r1"), OrchestrationRules.LongestGeneratedAgentName(9, "a9"), OrchestrationRules.LongestGeneratedAgentName(9)));
        Assert.Equal(2, OrchestrationRules.LongestGeneratedAgentName(9, "a10"));
    }

    /// <summary>
    /// A run names each of its agents by one look, however many it named before and however many its steps held as the session
    /// took it up: of none of them is asked twice.
    /// </summary>
    [Fact]
    public void ARunsAgents_AreNamedByOneLookEach_HoweverManyWereNamedBefore()
        => LinearWork.Holds(
            size => () =>
            {
                var names = new OrchestrationRules.AgentNames("r1");

                for (var at = 0; at < size; at++)
                {
                    names.Take(names.Give());
                }
            },
            500);

    /// <summary>
    /// A run with records names each agent its create-agent steps make by one look, however many agents the run held as the
    /// session took it up: the engine hands the records the one set of names it keeps, never one rebuilt at each name, and
    /// the records list the run's agents once - so naming n agents over n held costs work linear in n, each name one past
    /// the highest held. The run allows as many open agents as it holds and makes, for none is let go.
    /// </summary>
    [Fact]
    public async Task ARunsAgentsWithRecords_AreNamedByOneLookEach_OverTheOneSetOfNamesTheEngineKeeps()
    {
        var counted = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var temp = new TempDirectory();
            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");

            // Room for every agent the run holds and every one it makes: the run's agents count against its open agents, and
            // none of these is ever let go, so a run allowed fewer never frees the rest.
            var definition = Parse($"name: flow\nmaxOpenAgents: {2 * size}\nsteps:\n" + string.Concat(Enumerable.Range(1, size).Select(at => $"  - name: w{at}\n    type: create-agent\n    agent: worker.md\n")));

            for (var at = 1; at <= size; at++)
            {
                _ = Directory.CreateDirectory(layout.AgentDirectory($"a{at}"));
            }

            var runner = new Runner();

            using (var inner = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), new JumpingClock()))
            {
                var records = new NamingCounted(inner);
                var coordinator = Coordinator(definition, runner, records);
                var end = await coordinator.RunAsync(Token);

                Assert.True(FlowRunStatus.Done == end.Status, string.Join("\n", coordinator.Instances.Values.Where(instance => instance.Error is not null).Select(instance => $"{instance.Id}: {instance.Error}")));
                Assert.Equal(1, records.Sets);
                Assert.Equal(Enumerable.Range(size + 1, size).Select(at => $"a{at}").Order(StringComparer.Ordinal), runner.Runs.Select(run => run.Made!.Name).Order(StringComparer.Ordinal));
                counted[size] = records.Work;
            }
        }

        _ = LinearWork.Grows(size => counted[size], 10, "the naming of a run's agents");
    }

    /// <summary>
    /// The run's records, counting the work of each naming of an agent and the sets of names the engine hands them.
    /// </summary>
    private sealed class NamingCounted(IFlowRecords inner) : RecordsOver(inner)
    {
        private readonly HashSet<OrchestrationRules.AgentNames> _sets = new(ReferenceEqualityComparer.Instance);
        private long _work;

        /// <summary>How many sets of names the engine handed.</summary>
        public int Sets
        {
            get
            {
                lock (_sets)
                {
                    return _sets.Count;
                }
            }
        }

        /// <summary>The work every naming took.</summary>
        public long Work => Interlocked.Read(ref _work);

        public override string NameAgent(OrchestrationRules.AgentNames names)
        {
            lock (_sets)
            {
                _ = _sets.Add(names);
            }

            var name = string.Empty;
            _ = Interlocked.Add(ref _work, DssHarness.Core.Work.Counted(() => name = base.NameAgent(names)));
            return name;
        }
    }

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

        Assert.Equal("a1", runner.Runs.Single(run => run.Spelling == "checks").WorksIn);
        Assert.Null(runner.Runs.Single(run => run.Spelling == "work").WorksIn);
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

        Assert.Equal("a1", runner.Runs.Single(run => run.Spelling == "again").WorksIn);
        Assert.Equal(runner.Runs.Single(run => run.Spelling == "think").WorksIn, runner.Runs.Single(run => run.Spelling == "again").WorksIn);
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

        string? WorksIn(string instance) => runner.Runs.Single(run => run.Spelling == instance).WorksIn;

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

        var verify = runner.Runs.Single(run => run.Spelling == "verify").Step;
        Assert.Null(verify.Filter);
        Assert.Equal(["slow-suite", "fixed"], verify.Exclude);
        Assert.Empty(verify.Labels);
        Assert.Equal(["only-slow-suite", "only-fixed"], runner.Runs.Single(run => run.Spelling == "verify-some").Step.Filter!.Written);
        Assert.Equal("slow-suite-r1", runner.Runs.Single(run => run.Spelling == "shape").Step.Inputs["target"]);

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
    /// answer. The classes are read where the route stands, never where the reviewer does, so a step of the group named as the
    /// one that gives them hides nothing. A reason step no route reads is handed nothing.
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
                dependsOn: [made]
              - name: review
                gather: [findings]
                dependsOn: [plan]
                steps:
                  - name: plan
                    type: orient
                  - name: correctness
                    type: reason
                    prompt: review.md
                    outputs: review.json
                    independent: true
                    dependsOn: [plan]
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
            .On("plan", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(run.Spelling == "plan"
                ? """{"classes":[{"id":"c-rate","home":{"path":"src/Home.cs","symbol":"Home"}}],"record":[{"class":"N1"}]}"""
                : """{"classes":[{"id":"C9","home":{"path":"src/Home.cs","symbol":"Home"}}],"record":[]}""")))
            .On("correctness", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"findings":[]}""")))
            .On("tests", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"findings":[]}""")));

        var coordinator = Coordinator(definition, runner);
        var end = await coordinator.RunAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var answer = JsonNode.Parse("""{"findings":[{"class":"reopened","reopens":"C9","severity":"high"},{"class":"reopened","reopens":"N1","severity":"low"}]}""")!;

        foreach (var reviewer in new[] { "review.correctness", "review.tests" })
        {
            var holds = runner.Runs.Single(run => run.Spelling == reviewer).AnswerHolds;

            Assert.NotNull(holds);
            Assert.Equal(["findings[0].reopens: 'C9' is no class of the item: the item's are 'c-rate', 'N1'; name one exactly, or name none where the change made the defect"], holds(answer));
        }

        Assert.Null(runner.Runs.Single(run => run.Spelling == "other").AnswerHolds);
    }

    /// <summary>The flow of <paramref name="steps"/> after an agent's making and an orientation that gives the class C1, run to its end, and what each reason step was held to.</summary>
    private static async Task<Func<string, int, IReadOnlyList<string>?>> HeldInAsync(string steps, Runner runner)
    {
        var definition = Parse($"""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: orient
                type: orient
                dependsOn: [made]
            {steps}
            """);

        FlowStepResult Gives(string output) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(output));

        runner.On("orient", _ => Gives("""{"classes":[{"id":"C1","home":{"path":"src/Home.cs","symbol":"Home"}}]}"""));

        foreach (var reason in FlowScope.Of(definition).Declared.Where(placed => placed.Step.Type == "reason"))
        {
            runner.On(reason.Name, _ => Gives("""{"findings":[],"classes":[{"id":"C1","home":{"path":"src/Home.cs","symbol":"Home"}},{"id":"C2","home":{"path":"src/Home.cs","symbol":"Home"}}],"closure":[{"class":"C2"}]}"""));
        }

        _ = await Coordinator(definition, runner).RunAsync(Token);

        return (step, visit) => runner.Runs.Where(run => run.Step.Name == step).ElementAt(visit).AnswerHolds?.Invoke(JsonNode.Parse("""{"findings":[{"class":"reopened","reopens":"C2","severity":"high"}]}""")!);
    }

    /// <summary>What a reviewer that reopens the class C2 is told where the route takes C1 alone.</summary>
    private static readonly string[] UnknownClass = ["findings[0].reopens: 'C2' is no class of the item: the item's are 'C1'; name one exactly, or name none where the change made the defect"];

    /// <summary>
    /// A step that goes on with a reviewer's work after the route, which has read the reviewer's answer, is held to nothing -
    /// one that sends the run back to the route too, whose answer is the route's own to refuse - and holds nothing of the
    /// reviewer's off. Red where every step that goes on with the work is held.
    /// </summary>
    [Fact]
    public async Task AStepThatGoesOnWithAReviewersWorkAfterTheRoute_IsHeldToNothing()
    {
        const string Route = """
              - name: review
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [orient]
              - name: route
                type: route-findings
                in: made
                findings: 'review.findings'
                classes: 'orient.classes'
                record: 'orient.record'
                dependsOn: [review]
              - name: again
                type: reason
                resume: review
                prompt: review.md
                outputs: review.json

            """;

        var after = await HeldInAsync(Route + "    dependsOn: [route]", new Runner());

        Assert.Equal(UnknownClass, after("review", 0));
        Assert.Null(after("again", 0));

        var routed = 0;
        var back = await HeldInAsync(
            Route + "    on: {step: route, outcome: failure}\n    then: route",
            new Runner().On("route", _ => routed++ == 0
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "red")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        Assert.Equal(2, routed);
        Assert.Equal(UnknownClass, back("review", 0));
        Assert.Null(back("again", 0));
    }

    /// <summary>
    /// Each reviewer is held to the route straight after it, by that route's own classes: a step that goes on with the first
    /// reviewer's work to those of the route it comes before. One two routes read is left to them. Red where an answer is held
    /// to a route that is not straight after it.
    /// </summary>
    [Fact]
    public async Task AReviewer_IsHeldToTheRouteStraightAfterIt_AndToNoneWhereTwoAre()
    {
        var held = await HeldInAsync(
            """
              - name: review
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [orient]
              - name: route-1
                type: route-findings
                in: made
                findings: 'review.findings'
                classes: 'orient.classes'
                record: 'orient.record'
                dependsOn: [review]
              - name: replan
                type: reason
                prompt: plan.md
                outputs: plan.json
                dependsOn: [route-1]
              - name: again
                type: reason
                resume: review
                prompt: review.md
                outputs: review.json
                dependsOn: [replan]
              - name: route-2
                type: route-findings
                in: made
                findings: 'again.findings'
                classes: 'replan.classes'
                record: 'orient.record'
                dependsOn: [again]
              - name: both
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [route-2]
              - name: route-3
                type: route-findings
                in: made
                findings: 'both.findings'
                classes: 'replan.classes'
                record: 'orient.record'
                dependsOn: [both]
              - name: route-4
                type: route-findings
                in: made
                findings: 'both.findings'
                classes: 'orient.classes'
                record: 'orient.record'
                dependsOn: [both]
            """,
            new Runner());

        Assert.Equal(UnknownClass, held("review", 0));
        Assert.Empty(held("again", 0)!);
        Assert.Null(held("both", 0));
    }

    /// <summary>
    /// The classes and the record are read as they stand where the reviewer starts: classes of a plan made before it are
    /// taken, a record a step after the route gives is none yet, and classes that cannot be read are the route's to refuse.
    /// Red where classes that cannot be read are taken for none.
    /// </summary>
    [Theory]
    [InlineData("orient.none", "orient.record", "left")]
    [InlineData("orient.classes", "later.closure", "refused")]
    [InlineData("plan.classes", "orient.record", "taken")]
    public async Task WhatARouteReads_IsReadWhereItsReviewerStarts(string classes, string record, string expected)
    {
        var held = await HeldInAsync(
            $$"""
              - name: plan
                type: reason
                prompt: plan.md
                outputs: plan.json
                dependsOn: [orient]
              - name: review
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [plan]
              - name: route
                type: route-findings
                in: made
                findings: 'review.findings'
                classes: '{{classes}}'
                record: '{{record}}'
                dependsOn: [review]
              - name: later
                type: reason
                prompt: plan.md
                outputs: plan.json
                dependsOn: [route]
            """,
            new Runner());

        var said = held("review", 0);

        Assert.Equal(expected, said is null ? "left" : said.Count == 0 ? "taken" : "refused");
        Assert.True(said is null or [] || said.SequenceEqual(UnknownClass));
    }

    /// <summary>
    /// A reviewer is held to a route with a <c>when</c> where that, read as the route's classes are, holds as the reviewer
    /// starts: one that does not, that cannot be read, or that the reviewer's own answer decides leaves the answer to
    /// the route, which may never run. Red where a route's <c>when</c> is not read, or is read as it stands before what decides it.
    /// </summary>
    [Theory]
    [InlineData("!empty(orient.classes)", true)]
    [InlineData("empty(orient.classes)", false)]
    [InlineData("orient.none", false)]
    [InlineData("review.clean ?? true", false)]
    public async Task ARoutesWhen_IsReadWhereAReviewerStarts_AndLeavesTheAnswerWhereItDoesNotHold(string when, bool held)
    {
        var said = await HeldInAsync(
            $$"""
              - name: review
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [orient]
              - name: route
                type: route-findings
                in: made
                when: '{{when}}'
                findings: 'review.findings'
                classes: 'orient.classes'
                record: 'orient.record'
                dependsOn: [review]
            """,
            new Runner());

        Assert.Equal(held ? UnknownClass : null, said("review", 0));
    }

    /// <summary>
    /// A check judged at the answer for the iteration after reads its other keys as that iteration will: what it reads through
    /// <c>previous</c> is what this iteration's step gave, never the one before's, and a step outside the loop as it stands;
    /// one that reads a step of the loop by its name, or through <c>previous</c> one the reasoner does not wait for - a later
    /// one, or one raised by the success of a step it waits for, which may still run - is left to its own start. Red where
    /// its keys are read as they stand now.
    /// </summary>
    [Fact]
    public async Task ACheckOfTheIterationAfter_ReadsItsOtherKeysAsThatIterationWill()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: orient
                type: orient
              - name: rounds
                dependsOn: [orient]
                repeat:
                  until: audit.clean
                  maxIterations: 2
                steps:
                  - name: plan
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                  - name: audit
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                    dependsOn: [plan]
                  - name: ended
                    type: validate-plan
                    when: 'iteration == 2'
                    items: 'previous.audit.items'
                    scope: 'previous.plan.scope'
                    dependsOn: [audit]
                  - name: outside
                    type: validate-plan
                    when: 'iteration == 2'
                    items: 'previous.audit.items'
                    scope: 'orient.scope'
                    dependsOn: [ended]
                  - name: anew
                    type: validate-plan
                    when: 'iteration == 2'
                    items: 'previous.audit.items'
                    scope: 'plan.scope'
                    dependsOn: [outside]
                  - name: to-come
                    type: validate-plan
                    when: 'iteration == 2'
                    items: 'previous.audit.items'
                    scope: 'previous.after.scope'
                    dependsOn: [anew]
                  - name: noted
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                    on: {step: plan, outcome: success}
                  - name: raised
                    type: validate-plan
                    when: 'iteration == 2'
                    items: 'previous.audit.items'
                    scope: 'previous.noted.scope'
                    dependsOn: [to-come]
                  - name: after
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                    dependsOn: [to-come]
            """);
        FlowStepResult Gives(FlowStepRun run) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse($$"""{"clean":{{(run.Iteration == 2 ? "true" : "false")}},"items":[],"scope":["{{run.Step.Name}} {{run.Iteration ?? 0}}"]}"""));
        var runner = new Runner().On("orient", Gives).On("plan", Gives).On("audit", Gives).On("noted", Gives).On("after", Gives);

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        var audits = runner.Runs.Where(run => run.Step.Name == "audit").Select(run => string.Join("; ", run.AnswerChecks.Select(check => $"{check.Run.Step.Name} {check.Run.Read!["scope"].ToNode()!.ToJsonString()}")));

        Assert.Equal(["""ended ["plan 1"]; outside ["orient 0"]""", """ended ["plan 2"]; outside ["orient 0"]"""], audits);
    }

    /// <summary>
    /// A check whose keys read what raised it, or its visit, is left to its own start: what raised the reason step beside it
    /// may be another ending. Red where they are read as the reason step stands.
    /// </summary>
    [Fact]
    public async Task ACheckThatReadsWhatRaisedIt_IsLeftToItsOwnStart()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: verify
                type: orient
              - name: mend
                on: {step: verify, outcome: failure}
                steps:
                  - name: plan
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                  - name: judged
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: raised
                    type: validate-plan
                    items: 'plan.items'
                    scope: 'source.scope'
                    dependsOn: [judged]
            """);
        var runner = new Runner()
            .On("verify", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "red", output: JsonNode.Parse("""{"scope":[]}""")))
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items":[]}""")));

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        Assert.Equal(["judged"], runner.Runs.Single(run => run.Step.Name == "plan").AnswerChecks.Select(check => check.Run.Step.Name));
    }

    /// <summary>
    /// A reviewer is held to the findings the route's own expression takes of its answer: both lists a <c>union</c> joins,
    /// each problem at its place in the answer, and of a <c>??</c> the side it reads alone, so a wrong finding the route will
    /// never read sends no answer back. Of two reviewers an expression joins, the one straight before the route is held to its
    /// own and the other is left to the route; and one read where the iteration before gave none is held. An expression the answer leaves unreadable - a <c>union</c> of a list it holds nothing by - is the
    /// route's to refuse. Red where one path of the expression is taken for it, or every path is.
    /// </summary>
    [Theory]
    [InlineData("union(first.x, first.y)", "x[0] y[1]", "", "-")]
    [InlineData("first.x ?? first.y", "x[0]", "y[1]", "-")]
    [InlineData("union(first.x, second.y)", "x[0]", "", "-")]
    [InlineData("first.x ?? second.y", "x[0]", "", "-")]
    [InlineData("second.y ?? first.x", "", "", "-")]
    [InlineData("previous.first.x ?? first.y", "y[1]", "y[1]", "-")]
    public async Task AReviewer_IsHeldToTheFindingsTheRoutesExpressionTakes(string findings, string whole, string withoutX, string second)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: orient
                type: orient
              - name: first
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [second]
              - name: second
                type: reason
                prompt: review.md
                outputs: review.json
                dependsOn: [orient, made]
              - name: route
                type: route-findings
                in: made
                findings: '{{findings}}'
                classes: 'orient.classes'
                record: 'orient.record'
                dependsOn: [first]
            """);
        const string X = """[{"class":"reopened","reopens":"C1","severity":"high"}]""";
        const string Y = """[{"class":"introduced","severity":"low"},{"class":"reopened","reopens":"C2","severity":"high"}]""";
        var runner = new Runner()
            .On("orient", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"classes":[{"id":"c-rate","home":{"path":"src/Home.cs","symbol":"Home"}}]}""")))
            .On("first", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"x":[]}""")));

        _ = await Coordinator(definition, runner).RunAsync(Token);

        // The places the problems name, or '-' for a step no route reads.
        string Places(string reviewer, string answer)
            => runner.Runs.Single(run => run.Spelling == reviewer).AnswerHolds is { } holds
                ? string.Join(' ', holds(JsonNode.Parse(answer)!).Select(problem => problem[..problem.IndexOf(".reopens: 'C", StringComparison.Ordinal)]))
                : "-";

        Assert.Equal(whole, Places("first", $$"""{"x":{{X}},"y":{{Y}}}"""));
        Assert.Equal(withoutX, Places("first", $$"""{"y":{{Y}}}"""));
        Assert.Equal(second, Places("second", $$"""{"x":{{X}},"y":{{Y}}}"""));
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
            var check = Assert.Single(runner.Runs.Single(run => run.Spelling == builder).AnswerChecks);

            Assert.Equal(("closure", "closure", made), (check.Run.Spelling, check.Run.Declared!.Path, check.Run.WorksIn));
            Assert.Same(place, check.Run.Place);
            Assert.Equal(["arms", "record"], check.Answered.Select(key => key.Key).Order(StringComparer.Ordinal));
            Assert.Equal(["classes"], check.Run.Read!.Keys);
            Assert.Equal("""[{"id":"c-rate"}]""", check.Run.Read["classes"].ToNode()!.ToJsonString());

            // What the check reads of an answer is the answer's own members, under the keys it reads them by.
            var read = check.ReadOf(JsonNode.Parse("""{"closure":[{"class":"c-rate"}],"arms":["a-1"]}""")!)!;
            Assert.Equal(("""[{"class":"c-rate"}]""", """["a-1"]""", """[{"id":"c-rate"}]"""), (read["record"].ToNode()!.ToJsonString(), read["arms"].ToNode()!.ToJsonString(), read["classes"].ToNode()!.ToJsonString()));
        }

        // The plan is handed the check beside it, which reads its items and its scope - and not the one after its group.
        var planCheck = Assert.Single(runner.Runs.Single(run => run.Spelling == "planning.plan").AnswerChecks);

        Assert.Equal(("planning.check", "planning.check"), (planCheck.Run.Spelling, planCheck.Run.Declared!.Path));
        Assert.Equal(["items", "scope"], planCheck.Answered.Select(key => key.Key).Order(StringComparer.Ordinal));
        Assert.Empty(planCheck.Run.Read!);
        Assert.True(planCheck.ReadOf(JsonNode.Parse("""{"items":[{"name":"one"}]}""")!)!["scope"].IsMissing);

        // An answer that holds nothing where the judged key reads decides nothing: the check's own start says so.
        Assert.Null(planCheck.ReadOf(JsonNode.Parse("""{"scope":[]}""")!));

        // Nor does one member of which, or of one it reads beside it, does not read; one it reads nothing of takes nothing from it.
        Assert.Null(planCheck.ReadOf(JsonNode.Parse("""{"scope":[]}""")!, new HashSet<string> { "items" }));
        Assert.Null(planCheck.ReadOf(JsonNode.Parse("""{"items":[{"name":"one"}]}""")!, new HashSet<string> { "scope" }));
        Assert.Equal("""[{"name":"one"}]""", planCheck.ReadOf(JsonNode.Parse("""{"items":[{"name":"one"}]}""")!, new HashSet<string> { "notes" })!["items"].ToNode()!.ToJsonString());

        Assert.Empty(runner.Runs.Single(run => run.Spelling == "other").AnswerChecks);
    }

    /// <summary>
    /// A check whose key goes on past an index, or ends in one, judges what its own start will read there: the first phase's
    /// items, the first batch, a result's closure record - by name, through <c>latest</c> and through <c>previous</c> alike -
    /// so a right answer is never handed back as wrong for what stands around it. A route's findings past an index are held
    /// there too. Red where the way down the answer is cut at its first index, or its indexes are left out.
    /// </summary>
    [Fact]
    public async Task ACheckThatReadsAnAnswerPastAnIndex_JudgesWhatItWillReadThere()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: orient
                type: orient
              - name: plan
                type: reason
                prompt: plan.md
                outputs: plan.json
                dependsOn: [orient, made]
              - name: phase-check
                type: validate-plan
                items: 'plan.phases[0].items'
                scope: 'plan.latest.phases[1].items'
                dependsOn: [plan]
              - name: batch-check
                type: validate-plan
                items: 'plan.batches[0]'
                dependsOn: [phase-check]
              - name: build
                type: reason
                in: made
                prompt: work.md
                outputs: work.json
                dependsOn: [batch-check]
              - name: closure
                type: class-closure
                in: made
                classes: 'orient.classes'
                record: 'build.results[0].closure'
                dependsOn: [route]
              - name: route
                type: route-findings
                in: made
                findings: 'build.results[0].findings'
                classes: 'orient.classes'
                record: 'orient.record'
                dependsOn: [build]
              - name: later-check
                type: validate-plan
                items: 'previous.plan.phases[1].items'
                dependsOn: [route]
            """);
        const string Plan = """{"phases":[{"items":[{"name":"one"}]},{"items":[{"name":"two"}]}],"batches":[[{"name":"first"}],[{"name":"second"}]]}""";
        const string Built = """{"results":[{"closure":[{"class":"c-rate"}],"findings":[{"class":"reopened","reopens":"C9","severity":"high"}]}]}""";
        var runner = new Runner()
            .On("orient", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"classes":[{"id":"c-rate","home":{"path":"src/Home.cs","symbol":"Home"}}],"record":[]}""")))
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(Plan)))
            .On("build", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(Built)));

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        var checks = runner.Runs.Single(run => run.Spelling == "plan").AnswerChecks.ToDictionary(check => check.Run.Spelling, check => check.ReadOf(JsonNode.Parse(Plan)!)!, StringComparer.Ordinal);

        Assert.Equal(["batch-check", "later-check", "phase-check"], checks.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("""[{"name":"one"}]""", checks["phase-check"]["items"].ToNode()!.ToJsonString());
        Assert.Equal("""[{"name":"two"}]""", checks["phase-check"]["scope"].ToNode()!.ToJsonString());
        Assert.Equal("""[{"name":"first"}]""", checks["batch-check"]["items"].ToNode()!.ToJsonString());
        Assert.Equal("""[{"name":"two"}]""", checks["later-check"]["items"].ToNode()!.ToJsonString());

        var build = runner.Runs.Single(run => run.Spelling == "build");

        Assert.Equal("""[{"class":"c-rate"}]""", Assert.Single(build.AnswerChecks).ReadOf(JsonNode.Parse(Built)!)!["record"].ToNode()!.ToJsonString());
        Assert.Equal(["results[0].findings[0].reopens: 'C9' is no class of the item: the item's are 'c-rate'; name one exactly, or name none where the change made the defect"], build.AnswerHolds!(JsonNode.Parse(Built)!));
    }

    /// <summary>
    /// A check's key is read of an answer by its own expression, as the check's start will read it: a join of two of the
    /// answer's lists is judged whole, never by the first of them; one that takes the answer's side of a <c>??</c> is judged,
    /// and one that reads another step's output beside the answer is not judged there at all, nor is one whose value the
    /// answer leaves to the other side. Red where the first read of the answer in a key is taken for the key.
    /// </summary>
    [Fact]
    public async Task ACheckOfAnAnswer_ReadsItsKeysOwnExpressionOverIt_AndLeavesWhatTheAnswerDoesNotDecide()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: orient
                type: orient
              - name: plan
                type: reason
                prompt: plan.md
                outputs: plan.json
                dependsOn: [orient]
              - name: joined
                type: validate-plan
                items: 'union(plan.first, plan.second)'
                dependsOn: [plan]
              - name: taken
                type: validate-plan
                items: 'plan.first ?? orient.items'
                dependsOn: [joined]
              - name: beside
                type: validate-plan
                items: 'union(plan.first, orient.items)'
                dependsOn: [taken]
              - name: over
                type: validate-plan
                items: 'orient.items ?? plan.first'
                dependsOn: [beside]
            """);
        const string Plan = """{"first":[{"name":"one"}],"second":[{"name":"two"}]}""";
        var runner = new Runner()
            .On("orient", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items":[{"name":"zero"}]}""")))
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(Plan)));

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        var checks = runner.Runs.Single(run => run.Spelling == "plan").AnswerChecks.ToDictionary(check => check.Run.Spelling, StringComparer.Ordinal);

        Assert.Equal("""[{"name":"one"},{"name":"two"}]""", checks["joined"].ReadOf(JsonNode.Parse(Plan)!)!["items"].ToNode()!.ToJsonString());
        Assert.Equal("""[{"name":"one"}]""", checks["taken"].ReadOf(JsonNode.Parse(Plan)!)!["items"].ToNode()!.ToJsonString());
        Assert.Null(checks["taken"].ReadOf(JsonNode.Parse("""{"second":[]}""")!));
        Assert.Null(checks["beside"].ReadOf(JsonNode.Parse(Plan)!));
        Assert.Null(checks["over"].ReadOf(JsonNode.Parse(Plan)!));
    }

    /// <summary>
    /// A judged key that reads this answer both now and through <c>previous</c> is judged at the answer in whichever of the
    /// two moments the answer decides it, whatever order its paths are written in, and at one of them alone: the check is
    /// handed for each, and reads something in one. Red where the moment is taken from the first path met.
    /// </summary>
    [Fact]
    public async Task ACheckWhoseKeyReadsTheAnswerNowAndInTheIterationAfter_IsJudgedAtTheMomentTheAnswerDecides()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: plan.md
                outputs: plan.json
              - name: carried
                type: validate-plan
                items: 'previous.revise.items ?? plan.latest.items'
                dependsOn: [plan]
              - name: own
                type: validate-plan
                items: 'plan.items ?? previous.plan.items'
                dependsOn: [carried]
              - name: revise
                type: reason
                resume: plan
                prompt: plan.md
                outputs: plan.json
                dependsOn: [own]
            """);
        const string Items = """{"items":[{"name":"one"}]}""";
        var runner = new Runner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(Items)))
            .On("revise", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse(Items)));

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        // What each check handed the reason step reads of an answer, this iteration's moment before the one after.
        IEnumerable<(string Check, string? Items)> Read(string reason, string answer)
            => runner.Runs.Single(run => run.Spelling == reason).AnswerChecks
                .Select(check => (check.Run.Spelling, check.ReadOf(JsonNode.Parse(answer)!)?["items"].ToNode()!.ToJsonString()));

        Assert.Equal([("carried", null), ("carried", """[{"name":"one"}]""")], Read("revise", Items));
        Assert.Equal([("carried", null), ("own", """[{"name":"one"}]"""), ("own", null)], Read("plan", Items));
        Assert.Equal([("carried", null), ("own", null), ("own", null)], Read("plan", """{"scope":[]}"""));
    }

    /// <summary>
    /// A check that reads this answer in the iteration after, and by another of its keys the answer that iteration gives, is
    /// left to its own start, for no answer holds that yet: judged here without its scope, it would send a right answer back.
    /// One whose every such key reads through <c>previous</c> is handed. Red where the second key is read as the run stands now.
    /// </summary>
    [Fact]
    public async Task ACheckThatReadsTheNextIterationsAnswerToo_IsLeftToItsOwnStart()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: plan.md
                outputs: plan.json
              - name: mixed
                type: validate-plan
                items: 'previous.plan.items'
                scope: 'plan.scope'
                dependsOn: [plan]
              - name: whole
                type: validate-plan
                items: 'previous.plan.items'
                scope: 'previous.plan.scope'
                dependsOn: [mixed]
            """);
        var runner = new Runner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items":[],"scope":[]}""")));

        _ = await Coordinator(definition, runner, place: new FlowRunPlace("/repo", "r1", "abc", definition)).RunAsync(Token);

        Assert.Equal(["whole"], runner.Runs.Single(run => run.Spelling == "plan").AnswerChecks.Select(check => check.Run.Spelling));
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

        var check = Assert.Single(runner.Runs.Single(run => run.Spelling == "find").AnswerChecks);
        var read = check.ReadOf(JsonNode.Parse("""{"form":{"list":["--list"]}}""")!)!;

        Assert.Equal(("keep", (string?)null), (check.Run.Spelling, check.Run.WorksIn));
        Assert.Equal([ShardFormStepRunner.FormKey], check.Answered.Select(key => key.Key));
        Assert.Equal(
            ("native", "4", """{"list":["--list"]}"""),
            (
                read[ShardFormStepRunner.LegKey].AsTemplateText(),
                read[ShardSplit.ShardsKey].AsTemplateText(),
                read[ShardFormStepRunner.FormKey].ToNode()!.ToJsonString()));
    }
}
