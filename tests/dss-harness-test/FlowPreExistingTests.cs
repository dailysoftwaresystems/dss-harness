using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Pre-existing issues, in memory and on disk over fake step runners: each issue a reason step's answer reports
/// raises one instance of the triage step, never scheduled; the triage's answer is acted on - fix given to the
/// recovery, list added proven to the run's own file, duplicate and unproven recorded and not listed - and
/// <c>{run.preExisting}</c> says what became of each.
/// </summary>
public sealed class FlowPreExistingTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A runner that answers each step as its test scripted it, seeing the issue a raised instance triages.</summary>
    private sealed class FakeRunner : IFlowStepRunner
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource<FlowStepResult>> _gates = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, with the issue it was raised for, where one did.</summary>
        public List<(string Instance, string? Issue)> Started { get; } = [];

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by how often it has run.</summary>
        public FakeRunner On(string step, Func<int, FlowStepResult> script)
        {
            var asked = 0;
            _scripts[step] = _ => Task.FromResult(script(++asked));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by the issue its instance triages.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = run => Task.FromResult(script(run));
            return this;
        }

        public FakeRunner OnAsync(string step, Func<FlowStepRun, Task<FlowStepResult>> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it.</summary>
        public void Hold(string step)
        {
            var gate = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _scripts[step] = _ => gate.Task;
            _gates[step] = gate;
        }

        /// <summary>Completes a held <paramref name="step"/> as passed.</summary>
        public bool Release(string step)
            => _gates[step].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        /// <summary>Completes a held <paramref name="step"/> with <paramref name="result"/>.</summary>
        public bool Release(string step, FlowStepResult result)
            => _gates[step].TrySetResult(result);

        /// <summary>Completes a held <paramref name="step"/> as passed once <paramref name="when"/> completes.</summary>
        public void ReleaseWhen(string step, TaskCompletionSource when)
        {
            _ = when.Task.ContinueWith(
                _ => _gates[step].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
                TaskScheduler.Default);
        }

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add((run.Instance, run.Issue?.Title));

            // A held step hears the stop, as a machine step's runner does: one a stop or a pause that says all cancels
            // ends there, and is not left to run out the stop's drain bound.
            return await _scripts.GetValueOrDefault(run.Step.Name, _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))(run)
                .WaitAsync(cancellationToken);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>
    /// The run's records as a test watches them: each write passed on where the run keeps records, the last snapshot
    /// kept, and a signal once a snapshot holds what the test waits for - the one it was made with, and each it asks
    /// for later.
    /// </summary>
    private sealed class Watched(IFlowRecords? inner, Func<FlowSnapshot, bool> waitsFor) : IFlowRecords
    {
        private readonly TaskCompletionSource _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<(Func<FlowSnapshot, bool> Holds, TaskCompletionSource Seen)> _later = [];
        private readonly Lock _gate = new();
        private FlowSnapshot? _last;

        /// <summary>Completes once a snapshot written holds what the test waits for.</summary>
        public Task Seen => _seen.Task;

        /// <summary>The last snapshot written; null before the first.</summary>
        public FlowSnapshot? Last
        {
            get
            {
                lock (_gate)
                {
                    return _last;
                }
            }
        }

        /// <summary>Completes once a snapshot written holds <paramref name="holds"/> - the last one already, or a later one.</summary>
        public Task Until(Func<FlowSnapshot, bool> holds)
        {
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_gate)
            {
                if (_last is { } last && holds(last))
                {
                    _ = seen.TrySetResult();
                }
                else
                {
                    _later.Add((holds, seen));
                }
            }

            return seen.Task;
        }

        /// <inheritdoc/>
        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            inner?.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (waitsFor(snapshot))
            {
                _ = _seen.TrySetResult();
            }

            lock (_gate)
            {
                _last = snapshot;

                foreach (var met in _later.Where(wait => wait.Holds(snapshot)).ToList())
                {
                    _ = met.Seen.TrySetResult();
                    _ = _later.Remove(met);
                }
            }
        }

        /// <inheritdoc/>
        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
            => inner?.Question(questions, refused);

        public void Updates(FlowUpdatesFile updates)
            => inner?.Updates(updates);

        public void AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
            => inner?.AffectedTests(entries);

        public void Flush()
            => inner?.Flush();
    }

    /// <summary>Records that keep each detail the run's changes say, with the instance it is said of.</summary>
    private sealed class Said : IFlowRecords
    {
        public List<(string? Instance, string Detail)> Details { get; } = [];

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (detail is not null)
            {
                lock (Details)
                {
                    Details.Add((instance, detail));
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
    }

    /// <summary>Whether both triage instances of a run had ended done when <paramref name="snapshot"/> was written.</summary>
    private static bool BothTriaged(FlowSnapshot snapshot)
        => snapshot.Steps.Count(step => step.Step == "triage" && step.State == FlowInstanceState.Done) == 2;

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>One issue a reason step reports, as a test writes it.</summary>
    private static FlowPreExistingReport Issue(string title, bool blocks = false)
        => new(title, "what it is", "src/Parser.cs", "read the file and saw it", blocks);

    /// <summary>The triage's answer for one course, the issue where <paramref name="where"/> says - in the parser's file where it says nowhere.</summary>
    private static FlowStepResult Course(string course, string title, params string[] where)
    {
        var answer = new JsonObject
        {
            ["course"] = course,
            ["title"] = title,
            ["description"] = "what it is",
            ["why"] = "not related to the work",
            ["proof"] = new JsonObject
            {
                ["kind"] = "read",
                ["at"] = "abc123",
                ["file"] = "src/Parser.cs",
                ["lines"] = "10-14",
                ["quote"] = "the broken thing",
            },
        };
        answer["where"] = new JsonArray([.. (where.Length == 0 ? ["src/Parser.cs"] : where).Select(path => (JsonNode)path)]);

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer);
    }

    /// <summary>The triage's answer for <paramref name="course"/> that names, in <paramref name="field"/>, the issue <paramref name="id"/> - the one it repeats, or the one whose root cause it shares.</summary>
    private static FlowStepResult Naming(string course, string title, string field, string id, params string[] where)
    {
        var answer = Course(course, title, where);
        answer.Output![field] = id;

        return answer;
    }

    /// <summary>The triage's answer that joins its issue - where <paramref name="where"/> says - to the one <paramref name="id"/> names, whose root cause it shares.</summary>
    private static FlowStepResult Joins(string title, string id, params string[] where)
        => Naming("join", title, "joins", id, where);

    /// <summary>
    /// A flow whose recovery diagnoses before it mends, the diagnosis reading the issues joined to the one it fixes and,
    /// for an issue joined to a fix that was diagnosing, what that fix did; an always step asks what became of each issue.
    /// </summary>
    private const string OneCause = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: diagnose
              type: reason
              prompt: diagnose.md
              outputs: diagnosis.json
            - name: mend
              type: orient
              dependsOn: [diagnose]
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: tell
            type: pause
            always: true
            question: 'what was there before: {run.preExisting}'
            options: [ok, no]
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
        """;

    /// <summary>The prompts of <see cref="OneCause"/>, as its workflow's files hold them.</summary>
    private static string OneCausePrompt(string named)
        => named switch
        {
            "work.md" => "Do the work.",
            "diagnose.md" => "joined: {source.joined}; after: {source.joinedTo}",
            _ => "Triage it.",
        };

    /// <summary>
    /// Two issues of one root cause take one visit of the recovery: the second's triage joins it to the first, whose
    /// triage has not ended yet, and once that one sends its issue to fix, the visit's diagnosis is given the joined issue
    /// with its id; the visit's end settles both, and {run.preExisting} and the run's counts say each fixed, the joined
    /// one with the issue it joined.
    /// </summary>
    [Fact]
    public async Task TwoIssuesOfOneRootCause_TakeOneVisit_WhichSettlesBoth_AndTheTallyNamesEach()
    {
        var definition = Parse(OneCause);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage");
                }

                await joined.Task;
                return Course("fix", run.Issue.Title);
            })
            .On("diagnose", run =>
            {
                lock (prompts)
                {
                    prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(["recover"], coordinator.Instances.Keys.Where(id => id.StartsWith("recover", StringComparison.Ordinal) && !id.Contains('.', StringComparison.Ordinal)));
        Assert.Equal(
            """joined: [{"id":"triage+2","title":"the second hole","description":"what it is","where":"src/Parser.cs","proof":"read the file and saw it"}]; after: """,
            prompts["recover.diagnose"]);
        // In the order the issues were taken: the join's triage ended first.
        Assert.Equal(
            "what was there before: triage+2: fixed with triage - the second hole (src/Parser.cs); triage: fixed - the first hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        Assert.Equal(new WorkflowPreExisting(0, 2, 0, 0), watched.Last!.PreExisting);
    }

    /// <summary>
    /// An issue joined to one whose triage then lists it - it ends without a fix - is triaged again on its own: a triage
    /// of its own is raised for it, the run's records saying why, told the issues the run holds with the join left out,
    /// and what that triage answers is what becomes of it.
    /// </summary>
    [Fact]
    public async Task AnIssueJoinedToOneThatEndsWithoutAFix_IsTriagedAgainOnItsOwn()
    {
        var definition = Parse(OneCause);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                lock (prompts)
                {
                    prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                switch (run.Instance)
                {
                    case "triage+2":
                        return Joins(run.Issue!.Title, "triage");
                    case "triage":
                        await joined.Task;
                        return Course("list", run.Issue!.Title);
                    default:
                        return Course("list", run.Issue!.Title);
                }
            });
        var said = new Said();
        var watched = new Watched(said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal([("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("triage+3", "the second hole")], runner.Started);
        Assert.Contains(("triage+2", "the issue 'the second hole' is triaged again on its own: 'triage', whose root cause it joined, ended without a fix"), said.Details);
        Assert.Equal(
            "Triage it.\n\n<pre-existing>\nThe issues that were there before this run which it took before yours, each with its id, what became of it, its title and where it is - one taken after yours is triaged after it, and names yours where it repeats it:\n\n"
                + "- pe-1: listed - the first hole (src/Parser.cs)\n\n"
                + "Where yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended. No issue taken before yours is being triaged, being fixed or fixed, so yours joins none.\n</pre-existing>\n",
            prompts["triage+3"]);
        Assert.Equal(
            "what was there before: pe-1: listed - the first hole (src/Parser.cs); pe-2: listed - the second hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        Assert.DoesNotContain("recover", coordinator.Instances.Keys);
    }

    /// <summary>
    /// An issue joined to one whose visit is diagnosing already goes with no visit begun before it joined: it waits for
    /// that visit to end, and then takes a visit of its own, its diagnosis told what that visit fixed - the issue it
    /// joined, by its id, the visit and the remedy items it built - so the second fix starts from the tree the first left;
    /// the first visit's diagnosis was given no joined issue, and each is fixed on its own.
    /// </summary>
    [Fact]
    public async Task AnIssueJoinedWhileTheVisitItJoinsIsDiagnosing_TakesAVisitOfItsOwnOnceThatOneEnds_ToldWhatItFixed()
    {
        var definition = Parse(OneCause);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var diagnosing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                if (run.Issue!.Title == "the first hole")
                {
                    return Course("fix", run.Issue.Title);
                }

                await diagnosing.Task;
                return Joins(run.Issue.Title, "triage");
            })
            .OnAsync("diagnose", async run =>
            {
                lock (prompts)
                {
                    prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                if (run.Instance == "recover.diagnose")
                {
                    diagnosing.TrySetResult();
                    await joined.Task;
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var said = new Said();
        var watched = new Watched(said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.diagnose", null), ("recover.mend", null), ("recover+2.diagnose", null), ("recover+2.mend", null)],
            runner.Started);
        Assert.Equal("joined: []; after: ", prompts["recover.diagnose"]);
        Assert.Equal(
            """joined: []; after: {"id":"triage","title":"the first hole","where":"src/Parser.cs","visit":"recover","items":[]}""",
            prompts["recover+2.diagnose"]);
        Assert.Contains(("triage+2", "the issue 'the second hole' is given a visit of its own: 'triage', whose root cause it joined, was fixed by a visit whose diagnosis began before it joined"), said.Details);
        Assert.Equal(
            "what was there before: triage: fixed - the first hole (src/Parser.cs); triage+2: fixed - the second hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>
    /// A step an issue joined to another's fix stops runs again once that fix is done, sent back by the visit it went
    /// with - though the issue it joined stops nothing, and its own reporter stays as it ended.
    /// </summary>
    [Fact]
    public async Task AStepAJoinedIssueStops_RunsAgainOnceTheVisitItWentWithIsDone()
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
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
                dependsOn: [first]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole")]))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", async run =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage");
                }

                await joined.Task;
                return Course("fix", run.Issue.Title);
            });
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("recover", coordinator.Instances["second"].LeftBy);
        Assert.Equal(1, runner.Started.Count(started => started.Instance == "second+2"));
        Assert.Null(coordinator.Instances["first"].LeftBy);
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
    }

    /// <summary>
    /// A triage names, as the issue its own repeats or the one whose root cause it shares, only an issue taken before its
    /// own - so no two ever name each other and both vanish - and joins only an issue a triage of the run's holds: an
    /// answer that names one taken after it, itself, or none the run triages fails the triage step, saying so.
    /// </summary>
    [Theory]
    [InlineData("join", "joins", "triage+2", "its answer's joins names 'triage+2', which was not taken before its own issue: an issue names only one taken before it")]
    [InlineData("duplicate", "duplicates", "triage+2", "its answer's duplicates names 'triage+2', which was not taken before its own issue: an issue names only one taken before it")]
    [InlineData("join", "joins", "triage", "its answer's joins names 'triage', which was not taken before its own issue: an issue names only one taken before it")]
    [InlineData("join", "joins", "pe-7", "its answer joins 'pe-7', which names no triage of the run's: joins names the id of an issue being triaged, being fixed or fixed")]
    [InlineData("join", "joins", "", "its answer joins no issue: joins names the id of the one whose root cause its own shares")]
    public async Task ATriageNamingAnIssueItMayNot_FailsTheTriageStep(string course, string field, string named, string error)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => run.Instance == "triage" ? Naming(course, run.Issue!.Title, field, named) : Course("list", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var triage = coordinator.Instances["triage"];
        Assert.Equal(FlowInstanceState.Failed, triage.State);
        Assert.Equal(HarnessExit.ConfigInvalid, triage.Exit);
        Assert.Equal(error, triage.Error);
    }

    /// <summary>
    /// A triage that began after the issue it would join had ended without a fix may not join it - it was never being
    /// triaged or being fixed while this one looked - so an issue triaged again on its own never joins the same fix twice.
    /// </summary>
    [Fact]
    public async Task AJoinToAnIssueThatEndedWithoutAFixBeforeItBegan_FailsTheTriageStep()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => run.Instance == "triage" ? Course("list", run.Issue!.Title) : Joins(run.Issue!.Title, "triage"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var joining = coordinator.Instances["triage+2"];
        Assert.Equal(FlowInstanceState.Failed, joining.State);
        Assert.Equal(HarnessExit.ConfigInvalid, joining.Exit);
        Assert.Equal("its answer joins 'triage', which had ended without a fix before it began: an issue joins only one being triaged, being fixed or fixed", joining.Error);
    }

    /// <summary>A flow whose triage's failure is passed over, as a workflow may say: the run goes on without its answer.</summary>
    private const string TriageFailurePassedOver = """
        name: flow
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
            onFailure: continue
        """;

    /// <summary>
    /// A duplicate of an issue whose triage then ends without deciding - it fails, its failure passed over - is not lost
    /// with it: as a join is when the fix it joined ends without one, the duplicate's issue is triaged again on its own,
    /// told no issue it may name, the run's records saying why, and what that triage answers is what becomes of it - here
    /// listed, and counted listed, never a duplicate.
    /// </summary>
    [Fact]
    public async Task ADuplicateOfAnIssueWhoseTriageEndsWithoutDeciding_IsTriagedAgainOnItsOwn()
    {
        var definition = Parse(TriageFailurePassedOver);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var repeated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the first hole, worded otherwise")]))
            .OnAsync("triage", async run =>
            {
                lock (prompts)
                {
                    prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                switch (run.Instance)
                {
                    case "triage":
                        // The earlier fails once the later has named it as the issue its own repeats.
                        await repeated.Task;
                        return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the triage's agent failed");
                    case "triage+2":
                        return Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
                    default:
                        return Course("list", run.Issue!.Title);
                }
            });
        var said = new Said();
        var watched = new Watched(said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => repeated.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, _) => "Triage it.");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["triage"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage+2"].State);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the first hole, worded otherwise"), ("triage+3", "the first hole, worded otherwise")],
            runner.Started);
        Assert.Contains(("triage+2", "the issue 'the first hole, worded otherwise' is triaged again on its own: 'triage', whose issue it repeats, ended without triaging it"), said.Details);

        // Told nothing: the issue it repeated is held by no triage, and its own earlier duplicate is no issue to name.
        Assert.Equal("Triage it.", prompts["triage+3"]);
        Assert.Equal(new WorkflowPreExisting(1, 0, 0, 0), watched.Last!.PreExisting);
        Assert.Equal("the first hole, worded otherwise", Assert.Single(watched.Last.Issues!).Title);
    }

    /// <summary>
    /// A triage that began after the issue it would repeat had ended without a decision may not name it - it was never
    /// being triaged or triaged while this one looked - so an issue triaged again on its own never repeats the same one
    /// twice, and a duplicate that never holds is never raised round and round.
    /// </summary>
    [Fact]
    public async Task ADuplicateOfAnIssueWhoseTriageEndedWithoutDecidingBeforeItBegan_FailsTheTriageStep()
    {
        var definition = Parse(TriageFailurePassedOver.Replace("name: flow\n", "name: flow\nmaxReasoningAgents: 1\n", StringComparison.Ordinal));
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the first hole, worded otherwise")]))
            .On("triage", run => run.Instance switch
            {
                "triage" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the triage's agent failed"),
                "triage+2" => Naming("duplicate", run.Issue!.Title, "duplicates", "triage"),
                _ => Course("list", run.Issue!.Title),
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var repeating = coordinator.Instances["triage+2"];
        Assert.Equal(FlowInstanceState.Failed, repeating.State);
        Assert.Equal(HarnessExit.ConfigInvalid, repeating.Exit);
        Assert.Equal("its answer's duplicates names 'triage', which had ended without triaging its issue before it began: an issue repeats only one being triaged or triaged", repeating.Error);
        Assert.False(coordinator.Instances.ContainsKey("triage+3"));
    }

    /// <summary>The ids a triage's prompt offers it, in its order: each line of its <c>pre-existing</c> part that names an issue.</summary>
    private static List<string> OfferedIds(string prompt)
        => [.. prompt.Split('\n').Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..line.IndexOf(':', StringComparison.Ordinal)])];

    /// <summary>
    /// A triage is offered only the issues it may name - each taken before its own - so it is never told an id its answer
    /// would be refused for: of one issue reported twice in other words, the triages raised together, the earlier is
    /// offered none, takes its own course and ends done, and the later names it as the issue its own repeats - the pair
    /// resolves to the earlier, never two that name each other and both lost.
    /// </summary>
    [Fact]
    public async Task ATriagesPrompt_OffersNoIdItsAnswerWouldBeRefusedFor_SoAPairRaisedTogetherResolvesToTheEarlier()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var laterStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the first hole, worded otherwise")]))
            .OnAsync("triage", async run =>
            {
                var prompt = FlowTemplate.Joined(run.Prompts!["prompt"]);

                lock (prompts)
                {
                    prompts[run.Instance] = prompt;
                }

                // The earlier answers once the later is under way, so the later is told it being triaged.
                if (run.Instance == "triage")
                {
                    await laterStarted.Task;
                }
                else
                {
                    laterStarted.TrySetResult();
                }

                // Each takes the first id it is offered as the issue its own repeats, as an agent told so would.
                return OfferedIds(prompt) is [var offered, ..] ? Naming("duplicate", run.Issue!.Title, "duplicates", offered) : Course("list", run.Issue!.Title);
            });
        var watched = new Watched(null, BothTriaged);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, _) => "Triage it.");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("Triage it.", prompts["triage"]);
        Assert.Equal(
            "Triage it.\n\n<pre-existing>\nThe issues that were there before this run which it took before yours, each with its id, what became of it, its title and where it is - one taken after yours is triaged after it, and names yours where it repeats it:\n\n"
                + "- triage: being triaged - the first hole (src/Parser.cs)\n\n"
                + "Where yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended. Where yours is another issue whose root cause is that of one taken before it that is being triaged, being fixed or fixed - triage - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did.\n</pre-existing>\n",
            prompts["triage+2"]);

        // Neither answer was refused: the earlier listed its issue, the later is its duplicate, and nothing is lost.
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["triage"].State, coordinator.Instances["triage"].Error));
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["triage+2"].State, coordinator.Instances["triage+2"].Error));
        Assert.Equal(new WorkflowPreExisting(1, 0, 1, 0), watched.Last!.PreExisting);
    }

    /// <summary>
    /// A join to an issue fixed already is offered and taken: the triage is told that issue's id among those it may join,
    /// its join is accepted, and the joined issue is given a visit of its own, its diagnosis told what that fix did - the
    /// issue it joined, the visit and the remedy items - the run's records saying why; both end fixed.
    /// </summary>
    [Fact]
    public async Task AJoinToAnIssueFixedAlready_IsOfferedAndTaken_ItsIssueGivenAVisitOfItsOwnToldWhatThatFixDid()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  prompt: diagnose.md
                  outputs: diagnosis.json
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        string PromptOf(FlowStepRun run)
        {
            lock (prompts)
            {
                return prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
            }
        }

        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [asked == 1 ? Issue("the first hole", blocks: true) : Issue("the second hole")]))
            .On("triage", run => OfferedIds(PromptOf(run)) is [var offered, ..] ? Joins(run.Issue!.Title, offered) : Course("fix", run.Issue!.Title))
            .On("diagnose", run =>
            {
                _ = PromptOf(run);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var said = new Said();
        var watched = new Watched(said, _ => false);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            "Triage it.\n\n<pre-existing>\nThe issues that were there before this run which it took before yours, each with its id, what became of it, its title and where it is - one taken after yours is triaged after it, and names yours where it repeats it:\n\n"
                + "- triage: fixed - the first hole (src/Parser.cs)\n\n"
                + "Where yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended. "
                // The second hole was met after the first's fix: were it the first, that fix did not hold.
                + "The fix of triage was done before yours was met: where yours is one of those, that fix did not hold, and the course is fix, never duplicate - the run fixes it again. "
                + "Where yours is another issue whose root cause is that of one taken before it that is being triaged, being fixed or fixed - triage - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did.\n</pre-existing>\n",
            prompts["triage+2"]);
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["triage+2"].State, coordinator.Instances["triage+2"].Error));
        Assert.Same(coordinator.Instances["triage+2"], coordinator.Instances["recover+2"].RaisedBy);
        Assert.Equal("joined: []; after: ", prompts["recover.diagnose"]);
        Assert.Equal(
            """joined: []; after: {"id":"triage","title":"the first hole","where":"src/Parser.cs","visit":"recover","items":[]}""",
            prompts["recover+2.diagnose"]);
        Assert.Contains(("triage+2", "the issue 'the second hole' is given a visit of its own: 'triage', whose root cause it joined, was fixed by a visit whose diagnosis began before it joined"), said.Details);
        Assert.Equal(new WorkflowPreExisting(0, 2, 0, 0), watched.Last!.PreExisting);
    }

    /// <summary>Each issue a reason step's answer reports raises one instance of the triage step, which is never scheduled.</summary>
    [Fact]
    public async Task EachIssueAReasonStepReports_RaisesOneInstanceOfTheTriageStep()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a stale document")]))
            .On("triage", run => Course("unproven", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        // One instance of the triage step for each issue, each given its own - a new visit for each - and the
        // schedule never started it.
        Assert.Equal([("think", null), ("triage", "a broken test"), ("triage+2", "a stale document")], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage"));
    }

    /// <summary>
    /// Issues a step reports while a failure's stop is ending the run are not dropped: nothing is started for them then,
    /// and the next session raises their triage.
    /// </summary>
    [Fact]
    public async Task IssuesReportedWhileTheRunStops_AreOwedToTheNextSession()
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
              - name: broke
                type: ci-read
                onFailure: stop
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);

        // Both end at once, in declaration order: the failure has stopped the run when the issue is read.
        var runner = new FakeRunner()
            .On("broke", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the read failed"))
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", run => Course("unproven", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal([("broke", null), ("think", null)], runner.Started);

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The next session raises the triage the issue is owed - beside the failure that ended the run, which it runs
        // again as a new attempt.
        Assert.Equal([("broke", null), ("think", null), ("broke", null), ("triage", "a broken test")], runner.Started);
    }

    /// <summary>An issue the triage answers list for is added to the run's own file, proven, and {run.preExisting} says what became of each.</summary>
    [Fact]
    public async Task AnIssueAnsweredListIsAddedProven_AndRunPreExistingSaysIt()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 4
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: later
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
                dependsOn: [think]
              - name: tell
                type: pause
                dependsOn: [later]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a stale document")]));
        runner.Hold("later");
        runner.On("triage", run => Course(run.Issue!.Title == "a broken test" ? "list" : "unproven", run.Issue.Title));

        // Both issues' answers settle the tally: what waited on the reporter goes on only once the run has recorded
        // both triages ended - its own loop reads the release after them - so the run's words are settled when read.
        var watched = new Watched(null, BothTriaged);
        _ = watched.Seen.ContinueWith(_ => runner.Release("later"), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);

        // The listed one is in the run's words; the unproven one is never shown as a fact, only named as unproven.
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "pause");
        Assert.Equal("what was there before: pe-1: listed - a broken test (src/Parser.cs); triage+2: unproven - a stale document (src/Parser.cs)", asked.Problem);
    }

    /// <summary>An issue the triage answers fix for is given to the recovery, and where it blocks the reporting step that step runs again.</summary>
    [Fact]
    public async Task AnIssueAnsweredFix_GoesToTheRecovery_AndTheBlockingReporterRunsAgain()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
                  when: "issue.title == 'a hole in the parser' && issue.blocks"
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        // The issue went to the recovery, which read it as {issue}; its work done, the reporting step - whose work
        // the issue blocked - runs again as a new visit, and the run ends done.
        Assert.Equal([("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("think+2", null)], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["think+2"].State);
    }

    /// <summary>
    /// A refresh of the recovery's source, in a visit that fixes an issue, takes the fix into the tree of the reporter the
    /// issue stops - that reporter's own agent, one turn, never another open agent's - before the reporter runs again.
    /// </summary>
    [Fact]
    public async Task ARefreshOfTheSource_TakesTheFixIntoTheTreeOfTheReporterItsIssueStopped_BeforeItRunsAgain()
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
              - name: think
                type: reason
                in: two
                dependsOn: [two]
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("recover.take-in", null), ("think+2", null)],
            runner.Started.Where(started => started.Instance is not ("one" or "two")));
        Assert.Equal([new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["recover.take-in"].Targets);
    }

    /// <summary>
    /// A reporter that works in the engine's own agent, which only reads and is brought to the main checkout's HEAD as its
    /// step starts, raises no refresh of the recovery's source as it is sent back: no agent a create-agent step made is
    /// its, and the reporter runs again.
    /// </summary>
    [Fact]
    public async Task AReporterInTheEnginesOwnAgent_GivesARefreshOfTheSourceNoTarget()
    {
        var definition = Parse("""
            name: flow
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.NotNull(coordinator.Instances["think"].WorksIn);
        Assert.Equal([("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("think+2", null)], runner.Started);
        Assert.DoesNotContain("recover.take-in", coordinator.Instances.Keys);
    }

    /// <summary>
    /// A reporter whose duplicate of an issue is triaged only after the visit that fixed that issue has ended is sent
    /// back by that visit then - and a refresh of the recovery's source is raised for it at that moment, taking the fix
    /// into its own agent before it runs again, as the first reporter's agent took it in as the visit ended: never a list
    /// of the reporters the visit knew of when it ended.
    /// </summary>
    [Fact]
    public async Task AReporterWhoseDuplicateIsTriagedAfterTheFixEnded_TakesTheFixIn_AsItIsSentBack()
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
              - name: first
                type: reason
                in: one
                dependsOn: [two]
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: second
                type: reason
                in: two
                dependsOn: [two]
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var visitEnded = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        var takenIn = new List<(string Instance, string? Target)>();
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .OnAsync("triage", async run =>
            {
                if (run.Instance == "triage")
                {
                    return Course("fix", run.Issue!.Title);
                }

                // The duplicate is answered only once the fix's visit has ended and sent its first reporter back.
                await visitEnded.Seen;
                return Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
            })
            .On("take-in", (FlowStepRun run) =>
            {
                lock (takenIn)
                {
                    takenIn.Add((run.Instance, run.Target));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: visitEnded);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("recover.take-in", "a1"), ("recover.take-in+2", "a2")], takenIn);
        Assert.Same(coordinator.Instances["first"], coordinator.Instances["recover.take-in"].RaisedBy);
        Assert.Same(coordinator.Instances["second"], coordinator.Instances["recover.take-in+2"].RaisedBy);
        Assert.Equal("recover", coordinator.Instances["second"].LeftBy);

        // Each reporter ran again after the take-in raised for it, the second's after the duplicate was answered.
        var started = runner.Started.Select(started => started.Instance).ToList();
        Assert.True(started.IndexOf("recover.take-in") < started.IndexOf("first+2"), string.Join(", ", started));
        Assert.True(started.IndexOf("recover.take-in+2") < started.IndexOf("second+2"), string.Join(", ", started));
    }

    /// <summary>The recovery's steps read the issue they fix in a template as in an expression: a question reading {issue.title} is filled with it.</summary>
    [Fact]
    public async Task TheRecoverysSteps_ReadTheIssueTheyFix_InATemplate()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: confirm
                  type: pause
                  question: 'fix {issue.title} in {source.step}?'
                  options: [yes]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal("fix a hole in the parser in triage?", asked.Problem);
    }

    /// <summary>An issue that blocks nothing leaves the reporting step as it ended: the run simply goes on once the fix is done.</summary>
    [Fact]
    public async Task AnIssueThatBlocksNothing_LeavesTheReporterAsItEnded()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal([("think", null), ("triage", "a hole in the parser"), ("recover.mend", null)], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.False(coordinator.Instances.ContainsKey("think+2"));
    }

    /// <summary>
    /// Two issues triages sent to fix at once are the recovery's at once, each in a visit of its own beside the other:
    /// neither waits for the other's visit to end, for only an issue a step of a visit reported waits for that visit.
    /// </summary>
    [Fact]
    public async Task IssuesSentToFixAtOnce_AreFixedSideBySide()
    {
        var definition = Parse(TwoReporters);
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        runner.Hold("mend");
        var watched = new Watched(null, snapshot => BothTriaged(snapshot)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // Both visits work while the first's mend is held: the second issue was taken the moment its triage ended.
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover+2"].State);
        Assert.Equal(
            [("first", null), ("second", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("recover+2.mend", null)],
            runner.Started);

        _ = runner.Release("mend");
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("first", null), ("second", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("recover+2.mend", null)],
            runner.Started);
    }

    /// <summary>
    /// Visits side by side stay inside the run's own limits: every step of every visit counts against the pools the
    /// scheduler applies to any step - here one reasoning agent at a time - so the second visit's diagnosis waits for
    /// room, its record saying so, and never runs beside the first; both visits then finish.
    /// </summary>
    [Fact]
    public async Task VisitsSideBySide_CountAgainstTheRunsLimits()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  prompt: diagnose.md
                  outputs: diagnosis.json
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var diagnosing = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (running, most) = (0, 0);
        var counting = new Lock();
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async run =>
            {
                lock (counting)
                {
                    most = Math.Max(most, ++running);
                }

                try
                {
                    return run.Instance == "recover.diagnose" ? await diagnosing.Task : FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }
                finally
                {
                    lock (counting)
                    {
                        running--;
                    }
                }
            });
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.diagnose" && step.State == FlowInstanceState.Running)
            && snapshot.Steps.Any(step => step.Instance == "recover+2.diagnose" && step.State == FlowInstanceState.NotStarted && step.WaitsOn.Count > 0));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // Both visits are made, side by side; the second's diagnosis waits for the one reasoning agent the run allows.
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover+2"].State);
        Assert.Equal([FlowWaits.ReasoningAgents], watched.Last!.Steps.Single(step => step.Instance == "recover+2.diagnose").WaitsOn);

        _ = diagnosing.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(1, most);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2"].State);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.diagnose", null), ("recover+2.diagnose", null), ("recover.mend", null), ("recover+2.mend", null)],
            runner.Started);
    }

    /// <summary>
    /// A diagnostician's work goes on only for the thing its visit takes: the visits for two issues sent to fix at once
    /// each have a diagnostician of their own - its own agent, its own conversation begun anew - and diagnose side by
    /// side, while the visit a retry makes for the first issue goes on with that issue's diagnosis, in its agent.
    /// </summary>
    [Fact]
    public async Task VisitsForTwoIssues_EachHaveADiagnosticianOfTheirOwn_SideBySide_AndARetryGoesOnWithItsOwnIssues()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  resume: diagnose
                  prompt: diagnose.md
                  resumePrompt: rediagnose.md
                  outputs: diagnosis.json
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var diagnosed = new Dictionary<string, (string? Agent, IReadOnlyList<FlowWorkedFrom> GoesOnWith)>(StringComparer.Ordinal);
        var (running, most) = (0, 0);
        var counting = new Lock();
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async run =>
            {
                lock (counting)
                {
                    diagnosed[run.Instance] = (run.WorksIn, run.GoesOnWith);
                    most = Math.Max(most, ++running);
                }

                try
                {
                    // The first issue's diagnosis holds on until the second's has begun beside it - bounded, so a run that
                    // keeps the second waiting behind it ends all the same, and its asserts say so.
                    if (run.Instance == "recover.diagnose")
                    {
                        await Task.WhenAny(secondStarted.Task, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
                    }
                    else
                    {
                        secondStarted.TrySetResult();
                    }

                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }
                finally
                {
                    lock (counting)
                    {
                        running--;
                    }
                }
            })
            .On("mend", run => run.Instance == "recover.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named);
        var cancel = TestContext.Current.CancellationToken;

        var paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The first issue's remedy failed, and its visit asks; the second issue's visit is done.
        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(2, most);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2"].State);
        var first = diagnosed["recover.diagnose"];
        var second = diagnosed["recover+2.diagnose"];
        Assert.NotNull(first.Agent);
        Assert.NotNull(second.Agent);
        Assert.NotEqual(first.Agent, second.Agent);
        Assert.Equal([], first.GoesOnWith);
        Assert.Equal([], second.GoesOnWith);

        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "failure");
        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The retry is the first issue's second visit: its diagnosis goes on with the first's, in that agent, and with
        // nothing of the second issue's.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Same(coordinator.Instances["triage"], coordinator.Instances["recover+3"].RaisedBy);
        Assert.Equal(first.Agent, diagnosed["recover+3.diagnose"].Agent);
        Assert.Equal([new FlowWorkedFrom("recover.diagnose", first.Agent)], diagnosed["recover+3.diagnose"].GoesOnWith);
    }

    /// <summary>
    /// What the run knows to be red is red until the same work is seen green: a check of the visit for one issue that
    /// found problems stays in <c>{run.red}</c> though the same check of another issue's visit ended green after it, so
    /// the first issue's next visit is told what its own remedy got wrong.
    /// </summary>
    [Fact]
    public async Task ARedCheckOfOneIssuesVisit_IsRedStill_ThoughAnotherIssuesVisitPassedTheSameCheckAfterIt()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  prompt: diagnose.md
                  outputs: diagnosis.json
                - name: check
                  type: validate-plan
                  items: 'diagnose.items'
                  dependsOn: [diagnose]
                - name: mend
                  type: orient
                  dependsOn: [check]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var firstChecked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("diagnose", run =>
            {
                lock (prompts)
                {
                    prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": []}"""));
            })
            .OnAsync("check", async run =>
            {
                if (run.Instance == "recover.check")
                {
                    firstChecked.TrySetResult();
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false, "problems": ["the remedy misses the cause"], "items": []}"""));
                }

                // The second issue's check ends green after the first's ended red.
                await firstChecked.Task;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}"""));
            })
            .On("mend", run => run.Instance == "recover.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named == "diagnose.md" ? "red: {run.red}" : "Do it.");
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2"].State);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "retry", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);

        // The first issue's second visit is told its own check's red; the green that came after it was another issue's.
        Assert.Same(coordinator.Instances["triage"], coordinator.Instances["recover+3"].RaisedBy);
        Assert.Equal("red: recover.check (validate-plan) in the main tree: 1 problem(s)", prompts["recover+3.diagnose"]);
    }

    /// <summary>
    /// An issue a step of a visit of the recovery reported waits for that visit to end before the recovery takes it, the
    /// run's records saying so: the recovery never calls itself. Once the visit has ended, the issue's own visit is made.
    /// </summary>
    [Fact]
    public async Task AnIssueAStepOfARecoveryVisitReported_WaitsForThatVisitToEnd()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  prompt: diagnose.md
                  outputs: diagnosis.json
                  onPreExisting: triage
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: broke
                type: orient
                onFailure: recover
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("broke", asked => asked == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole the diagnosis met")])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", run => run.Instance == "recover.mend" ? mending.Task : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var said = new Said();
        var watched = new Watched(said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Done)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // The visit whose diagnosis reported the issue works on; the issue waits for it, and no visit of its own is made.
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
        Assert.Equal([("broke", null), ("recover.diagnose", null), ("triage", "a hole the diagnosis met"), ("recover.mend", null)], runner.Started);
        Assert.Contains(said.Details, said => said.Instance == "triage"
            && said.Detail == "the issue 'a hole the diagnosis met' waits for 'recover' to end, a step of which reported it: the recovery never calls itself");

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The visit ended done: the step it took runs again, and the issue's own visit is made and does its work.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Same(coordinator.Instances["triage"], coordinator.Instances["recover+2"].RaisedBy);
        Assert.Equal(
            [("broke+2", null), ("recover+2.diagnose", null), ("recover+2.mend", null)],
            runner.Started.Skip(4).OrderBy(started => started.Instance, StringComparer.Ordinal));
    }

    /// <summary>
    /// The one issue sent to fix for two steps it stopped is fixed once at a time: the second fix waits for the visit at
    /// work on it, the run's records saying so, and is diagnosed on the tree the first fix left - two visits side by side
    /// would build the same lines twice. Each step runs again once its own fix is done.
    /// </summary>
    [Fact]
    public async Task TheOneIssueSentToFixForTwoSteps_WaitsForTheVisitAtWorkOnIt()
    {
        var definition = Parse(TwoReporters);
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", run => run.Instance == "recover.mend" ? mending.Task : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var said = new Said();
        var watched = new Watched(said, snapshot => BothTriaged(snapshot)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
        Assert.Contains(said.Details, said => said.Instance == "triage+2"
            && said.Detail == "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped");

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The first fix done, the second is taken; each step its fix was for runs again.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Same(coordinator.Instances["triage+2"], coordinator.Instances["recover+2"].RaisedBy);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
    }

    /// <summary>
    /// A fix that waits for a visit at work on the same issue waits through that visit's failure until what the failure
    /// does is answered: a visit that ended failed and asks is still at work, so no second visit of the issue is made
    /// beside it. Answered retry, the issue's next visit is the one waited for, and the waiting fix is taken once that
    /// one is done - one visit of the issue at a time, three in all, each step its fix was for running again after.
    /// </summary>
    [Fact]
    public async Task AFixWaitingForAVisitWhoseFailureIsAsked_IsTakenOnlyOnceTheAnswerLetsItGo_OneVisitOfTheIssueAtATime()
    {
        var definition = Parse(TwoReporters);
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", run => run.Instance == "recover.mend" ? mending.Task : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var said = new Said();
        var watched = new Watched(said, snapshot => BothTriaged(snapshot)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);
        Assert.Contains(("triage+2", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped"), said.Details);

        // The first visit's remedy fails: the visit ends failed and asks, and the run pauses on that question alone.
        _ = mending.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red"));
        var paused = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "failure");
        Assert.Equal("recover", asked.Instance);
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
        Assert.False(coordinator.Instances.ContainsKey("second+2"));
        Assert.Equal([("first", null), ("second", null), ("triage", "a hole in the parser"), ("triage+2", "a hole in the parser"), ("recover.mend", null)], runner.Started);

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The retry is the issue's second visit, for the step it was first sent for; the waiting fix the third, after it.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("triage", 2), ("triage+2", 1)],
            new[] { "recover+2", "recover+3" }.Select(visit => (coordinator.Instances[visit].RaisedBy!.Id, coordinator.Instances[visit].Visit)));
        Assert.False(coordinator.Instances.ContainsKey("recover+4"));
        Assert.Equal(["recover.mend", "recover+2.mend", "recover+3.mend"], runner.Started.Select(started => started.Instance).Where(started => started.EndsWith(".mend", StringComparison.Ordinal)));
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
    }

    /// <summary>
    /// A step two issues stop runs again once, after every visit for an issue that stops it has ended: never while one
    /// of them still works, and never a second time when the second ends.
    /// </summary>
    [Fact]
    public async Task AStepTwoIssuesStop_RunsAgainOnce_AfterBothFixesEnded()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var mending = new Dictionary<string, TaskCompletionSource<FlowStepResult>>(StringComparer.Ordinal)
        {
            ["recover.mend"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ["recover+2.mend"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole", blocks: true), Issue("the second hole", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", run => mending[run.Instance].Task);
        var watched = new Watched(null, snapshot => new[] { "recover.mend", "recover+2.mend" }.All(mend => snapshot.Steps.Any(step => step.Instance == mend && step.State == FlowInstanceState.Running)));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        _ = mending["recover.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // The first fix is done and the second still works: the step they stop is not sent back yet.
        Assert.False(coordinator.Instances.ContainsKey("think+2"));
        Assert.Null(coordinator.Instances["think"].LeftBy);

        _ = mending["recover+2.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // Both ended: the step ran again once, sent back by the visit that ended last, and no more.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("recover+2.mend", null), ("think+2", null)],
            runner.Started);
        Assert.Equal("recover+2", coordinator.Instances["think"].LeftBy);
        Assert.False(coordinator.Instances.ContainsKey("think+3"));
    }

    /// <summary>
    /// A step two issues stop, the first fixed while the second is still being triaged, runs again once the second is
    /// settled - here listed, so no visit is made for it: the fix done waits for every issue of the step to settle, and
    /// the triage that settles the last sends the step back, once.
    /// </summary>
    [Fact]
    public async Task AStepWhoseOtherIssueIsSettledAfterAFix_RunsAgainOnceThatIssueIsSettled()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var triaging = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole", blocks: true), Issue("the second hole", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", run => run.Issue!.Title == "the second hole" ? triaging.Task : Task.FromResult(Course("fix", run.Issue.Title)));
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // The first issue is fixed, and the second is still being triaged: the step waits for it.
        Assert.False(coordinator.Instances.ContainsKey("think+2"));

        _ = triaging.TrySetResult(Course("list", "the second hole"));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("think+2", null)], runner.Started);
        Assert.Equal("recover", coordinator.Instances["think"].LeftBy);
        Assert.False(coordinator.Instances.ContainsKey("think+3"));
    }

    /// <summary>
    /// A flow whose work items each own the paths their plan gives them, beside the recovery: the plan waits for the test
    /// to let it go, the recovery's diagnosis gives a remedy item its check reads, its mend claims no tree - so an item's
    /// making of its agent, which takes the main tree, waits for nothing of it - and the <c>amend</c> block the
    /// definition is given names the items' three alternatives, which makes <c>items</c> the work-item group.
    /// </summary>
    private const string ItemsBesideAFix = """
        name: flow
        maxOpenAgents: 3
        inputs:
          - name: request
            default: ''
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: diagnose
              type: orient
            - name: remedy-check
              type: validate-plan
              items: 'diagnose.items'
              dependsOn: [diagnose]
            - name: mend
              type: ci-read
              dependsOn: [remedy-check]
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: plan
            type: orient
            dependsOn: [think]
          - name: replan
            type: reason
            prompt: plan-update.md
            outputs: plan.json
          - name: items
            dependsOn: [plan]
            forEach: 'plan.items'
            steps:
              - name: make
                type: create-agent
                agent: builder
              - name: build
                type: reason
                agent: builder
                in: make
                dependsOn: [make]
                prompt: build.md
                outputs: out.json
              - name: rebuild
                type: reason
                agent: builder
                in: make
                prompt: rebuild.md
                outputs: out.json
              - name: withdraw
                type: reason
                agent: builder
                in: make
                prompt: withdraw.md
                outputs: out.json
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
        """;

    /// <summary>A work item as a plan gives it: its name and the paths it owns.</summary>
    private static JsonObject WorkItem(string name, params string[] owned)
        => new() { ["name"] = name, ["ownedPaths"] = new JsonArray([.. owned.Select(path => (JsonNode)path)]) };

    /// <summary>
    /// An issue the recovery is fixing holds the files its triage's where names, and - once its diagnosis is checked - the
    /// paths its remedy items own: a work item that owns any of them waits for the visit to end, its record saying which
    /// fix holds which file, and starts after it, on the tree the fix left; an item that owns none starts at once, never
    /// held behind the one that waits - a root-level file it owns among them, which meets no path beneath another
    /// directory. A command the where names holds no file.
    /// </summary>
    [Fact]
    public async Task AWorkItemOwningAFileAnIssueBeingFixedHolds_StartsOnceTheFixEnded_AndOneOwningNoneStartsAtOnce()
    {
        var definition = Parse(ItemsBesideAFix) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "plan", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var planning = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var remedies = new JsonArray(WorkItem("mend-the-c-part", "src/c/remedy.c"));
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c", "make -C src/b"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = remedies.DeepClone() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = remedies.DeepClone() }))
            .OnAsync("plan", _ => planning.Task)
            .OnAsync("mend", _ => mending.Task);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the fix is at work, its remedy checked: its items open beside the fix.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**", "README.md"), WorkItem("c", "src/c/**")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[1].build" && step.State == FlowInstanceState.Done)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // The item that owns neither the file the triage named nor the remedy's went on at once and is built; the two that
        // own one wait, each saying for what.
        Assert.Equal(
            [("think", null), ("plan", null), ("triage", "a hole in the parser"), ("recover.diagnose", null), ("recover.remedy-check", null), ("recover.mend", null), ("items[1].make", null), ("items[1].build", null)],
            runner.Started);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[2].make"].State);
        var steps = watched.Last!.Steps;
        Assert.Equal([FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"])], steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        Assert.Equal(["the fix of 'a hole in the parser' (recover), which holds src/c/remedy.c"], steps.Single(step => step.Instance == "items[2].make").WaitsOn);

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The fix done, the two held items start on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("items[0].make", null), ("items[2].make", null), ("items[0].build", null), ("items[2].build", null)],
            runner.Started.Skip(8));
    }

    /// <summary>
    /// A work item that names an issue being fixed among those whose fix it needs - its <c>needs</c>, by the id
    /// <c>{run.preExisting}</c> gives the issue, its triage's, which the check its round opens with is handed among the
    /// issues the recovery takes - waits for that fix's visit to end whatever files it owns, its record saying it needs
    /// the fix, and starts after it, on the tree the fix left; one that needs it and owns a file it holds says both; one
    /// that needs no fix and owns none of its files starts at once.
    /// </summary>
    [Fact]
    public async Task AWorkItemThatNeedsTheFixOfAnIssueBeingFixed_StartsOnceTheFixEnded_WhateverFilesItOwns()
    {
        const string Unchecked = "  - name: items\n    dependsOn: [plan]\n    forEach: 'plan.items'\n";
        Assert.Contains(Unchecked, ItemsBesideAFix, StringComparison.Ordinal);
        var definition = Parse(ItemsBesideAFix.Replace(
            Unchecked,
            "  - name: check\n    type: validate-plan\n    items: 'plan.items'\n    dependsOn: [plan]\n  - name: items\n    dependsOn: [check]\n    forEach: 'check.items'\n",
            StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "check", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var planning = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        JsonNode? handed = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .On("check", run =>
            {
                handed = run.Read!["fixes"].ToNode()?.DeepClone();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read["items"].ToNode()!.DeepClone() });
            })
            .OnAsync("plan", _ => planning.Task)
            .OnAsync("mend", _ => mending.Task);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        JsonObject Needing(JsonObject item, params string[] issues)
        {
            item["needs"] = new JsonArray([.. issues.Select(issue => (JsonNode)issue)]);
            return item;
        }

        // The plan stands once the fix is at work: the first item builds on what the fix makes, in files of its own; the
        // third needs it too, and owns the file the triage named.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(Needing(WorkItem("a", "src/x/**"), "triage"), WorkItem("b", "src/b/**"), Needing(WorkItem("c", "src/a/**"), "triage", "triage")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[1].build" && step.State == FlowInstanceState.Done)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // The check the round opens with was handed the issue being fixed, by the id the items name.
        Assert.Equal("[\"triage\"]", handed?.ToJsonString());
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[2].make"].State);
        var steps = watched.Last!.Steps;
        Assert.Equal(["the fix of 'a hole in the parser' (recover), which it needs"], steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        Assert.Equal([FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"], needed: true)], steps.Single(step => step.Instance == "items[2].make").WaitsOn);
        Assert.Equal("the fix of 'a hole in the parser' (recover), which it needs and which holds src/a/main.c", FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"], needed: true));

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The fix done, the two held items start on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("items[0].make", null), ("items[2].make", null), ("items[0].build", null), ("items[2].build", null)],
            runner.Started.Skip(9));
    }

    /// <summary>
    /// A work item may name among those whose fix it needs an issue joined to one still being triaged - the check its round
    /// opens with is handed it among the issues the recovery takes - and the engine holds it for every issue its check let
    /// it name: it waits under the triage the join waits for, its record saying so, then, once that triage sends its issue
    /// to fix, under the visit of that fix, and starts once that visit has ended, on the tree the fix left; one that needs
    /// no fix starts at once. It never begins on the unfixed tree while the fix it needs may still come.
    /// </summary>
    [Fact]
    public async Task AWorkItemThatNeedsAnIssueJoinedToOneStillBeingTriaged_WaitsForThatTriage_ThenForTheFixItGoesWith()
    {
        const string Unchecked = "  - name: items\n    dependsOn: [plan]\n    forEach: 'plan.items'\n";
        const string Triage = "    raised: preExisting\n";
        Assert.Contains(Unchecked, ItemsBesideAFix, StringComparison.Ordinal);
        Assert.Contains(Triage, ItemsBesideAFix, StringComparison.Ordinal);

        // The triage may ask: the first one waits on its question - being triaged, and holding nothing - while the plan's
        // items start.
        var definition = Parse(ItemsBesideAFix
            .Replace(
                Unchecked,
                "  - name: check\n    type: validate-plan\n    items: 'plan.items'\n    dependsOn: [plan]\n  - name: items\n    dependsOn: [check]\n    forEach: 'check.items'\n",
                StringComparison.Ordinal)
            .Replace(Triage, $"{Triage}    ask: true\n", StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "check", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var planning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        JsonNode? handed = null;
        var needing = WorkItem("a", "src/x/**");
        needing["needs"] = new JsonArray("triage+2");
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => run.Issue!.Title == "the second hole"
                ? Joins(run.Issue.Title, "triage", "src/b/main.c")
                : run.Answers.Count == 0
                    ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["answer", "decide", "abort"])
                    {
                        AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                    })
                    : Course("fix", run.Issue.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .On("check", run =>
            {
                handed = run.Read!["fixes"].ToNode()?.DeepClone();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read["items"].ToNode()!.DeepClone() });
            })
            .OnAsync("plan", async _ =>
            {
                await planning.Task;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(needing.DeepClone(), WorkItem("b", "src/c/**")) });
            })
            .OnAsync("mend", _ => mending.Task);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => planning.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the second issue joined the first, whose triage waits on its question: the item that needs
        // the joined issue waits under that triage, the other is built, and the run waits on the question.
        var paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(["triage+2"], handed!.AsArray().Select(id => id!.GetValue<string>()));
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["triage"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items[1].build"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (triage), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // The triage answered, it sends its issue to fix: the item waits under the visit the joined issue goes with.
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "ask").Id, "answer", "the parser's", out var refused), refused);
        var session = coordinator.RunAsync(cancel);
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (recover), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        var before = runner.Started.Count;
        Assert.Equal(("recover.mend", null), runner.Started[^1]);

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The fix done, the held item starts on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("items[0].make", null), ("items[0].build", null)], runner.Started.Skip(before));
    }

    /// <summary>
    /// A work item that needs an issue joined to one still being triaged is held for it by the id it named, wherever the
    /// issue goes: where the triage it joined ends deciding no fix, the joined issue is triaged again on its own, and the
    /// item waits under that new triage while it decides, then under the visit of the fix it sends - its record saying so
    /// each time - and starts once that visit has ended, on the tree the fix left. It never begins on the unfixed tree
    /// while the fix it needs may still come.
    /// </summary>
    [Fact]
    public async Task AWorkItemThatNeedsAJoinWhoseIssueEndedWithoutAFix_WaitsForTheTriageItIsGivenAgain_ThenForThatFix()
    {
        const string Unchecked = "  - name: items\n    dependsOn: [plan]\n    forEach: 'plan.items'\n";
        const string Triage = "    raised: preExisting\n";
        var definition = Parse(ItemsBesideAFix
            .Replace(
                Unchecked,
                "  - name: check\n    type: validate-plan\n    items: 'plan.items'\n    dependsOn: [plan]\n  - name: items\n    dependsOn: [check]\n    forEach: 'check.items'\n",
                StringComparison.Ordinal)
            .Replace(Triage, $"{Triage}    ask: true\n", StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "check", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var planning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retriaging = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var needing = WorkItem("a", "src/x/**");
        needing["needs"] = new JsonArray("triage+2");
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))

            // The second issue joins the first, whose triage asks and then lists its issue: no fix. The second is triaged
            // again on its own, and that triage, once let go on, sends it to fix.
            .OnAsync("triage", async run =>
            {
                if (run.Instance == "triage+2")
                {
                    return Joins(run.Issue!.Title, "triage", "src/b/main.c");
                }

                if (run.Issue!.Title == "the second hole")
                {
                    await retriaging.Task;
                    return Course("fix", run.Issue.Title, "src/b/main.c");
                }

                return run.Answers.Count == 0
                    ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["answer", "decide", "abort"])
                    {
                        AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                    })
                    : Course("list", run.Issue.Title, "src/a/main.c");
            })
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read!["items"].ToNode()!.DeepClone() }))
            .OnAsync("plan", async _ =>
            {
                await planning.Task;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(needing.DeepClone(), WorkItem("b", "src/c/**")) });
            })
            .OnAsync("mend", _ => mending.Task);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => planning.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the second issue joined the first, whose triage waits on its question: the item that needs
        // the joined issue waits under that triage.
        var paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (triage), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // The first issue is listed, no fix: the joined one is triaged again on its own, and the item waits under that triage.
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "ask").Id, "answer", "the lexer's", out var refused), refused);
        var session = coordinator.RunAsync(cancel);
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage+3" && step.State == FlowInstanceState.Running)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        Assert.Equal("list", coordinator.Instances["triage"].Output!["course"]!.GetValue<string>());
        Assert.Equal("the second hole", coordinator.Instances["triage+3"].Issue!.Title);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (triage+3), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // That triage sends the issue to fix: the item waits under the fix's visit.
        _ = retriaging.TrySetResult();
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        Assert.Same(coordinator.Instances["triage+3"], coordinator.Instances["recover"].RaisedBy);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (recover), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        var before = runner.Started.Count;

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The fix done, the held item starts on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("items[0].make", null), ("items[0].build", null)], runner.Started.Skip(before));
    }

    /// <summary>
    /// An issue joined to another's fix holds the files its own triage's where names while that fix works, as the issue
    /// it joined holds its own: a work item that owns one waits for the visit it goes with, its record naming the joined
    /// issue; one that owns neither issue's file starts at once.
    /// </summary>
    [Fact]
    public async Task AWorkItemOwningAFileAJoinedIssueNames_WaitsForTheFixItWentWith()
    {
        var definition = Parse(ItemsBesideAFix) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "plan", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var planning = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage", "src/b/main.c");
                }

                await joined.Task;
                return Course("fix", run.Issue.Title, "src/a/main.c");
            })
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .OnAsync("plan", _ => planning.Task)
            .OnAsync("mend", _ => mending.Task);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the one fix of both issues is at work.
        var session = coordinator.RunAsync(cancel);
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**"), WorkItem("c", "src/c/**")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[2].build" && step.State == FlowInstanceState.Done)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[1].make"].State);
        var steps = watched.Last!.Steps;
        Assert.Equal([FlowWaits.Fix("the first hole", "recover", ["src/a/main.c"])], steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        Assert.Equal([FlowWaits.Fix("the second hole", "recover", ["src/b/main.c"])], steps.Single(step => step.Instance == "items[1].make").WaitsOn);
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items[1].build"].State);
    }

    /// <summary>An entry of a triage's where holds a file only where it is a path from the repository's root: never a command, a pattern, or a path outside the tree.</summary>
    [Theory]
    [InlineData("src/a/main.c", true)]
    [InlineData("Makefile", true)]
    [InlineData("src/", true)]
    [InlineData("make -C src/b", false)]
    [InlineData("src/*.c", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("../outside.c", false)]
    [InlineData("", false)]
    public void AnEntryOfWhere_HoldsAFile_OnlyWhereItIsAPathFromTheRoot(string entry, bool path)
        => Assert.Equal(path, FlowIssueHold.IsPath(entry));

    /// <summary>
    /// What an issue being fixed holds is read from the repository's root, as the plan's check reads what an item owns: a
    /// root-level file its where names, or its remedy owns, holds the item that owns that file and no other - an item
    /// owning the root's calc.c, calc.h and main.c starts at once beside a fix of the Makefile, and one owning src/click's
    /// types.py beside a fix whose remedy owns pyproject.toml, as the live runs' items did not - while a path the main tree
    /// holds as a directory - in the tree of the commit the run started from - holds what is beneath it, a pattern reaching
    /// there among it.
    /// </summary>
    [Fact]
    public async Task WhatAnIssueBeingFixedHolds_IsReadFromTheRoot_SoARootLevelFileHoldsOnlyTheItemOwningIt()
    {
        using var tree = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(tree.Path, TestContext.Current.CancellationToken);

        foreach (var file in new[] { "Makefile", "calc.c", "calc.h", "main.c", "pyproject.toml", "src/click/testing.py", "src/click/types.py" })
        {
            tree.WriteFile(file, "content\n");
        }

        await harness.CommitAllAsync(tree.Path, "the tree", TestContext.Current.CancellationToken);
        Func<string, bool> directories = (await harness.StartTreeAsync(tree.Path, TestContext.Current.CancellationToken)).Meeting;
        var makefile = FlowIssueHold.Of("triage", "the Makefile builds no mul", "recover", new JsonArray("Makefile"), [], directories);
        var testing = FlowIssueHold.Of("triage+2", "the runner leaks a stream", "recover", new JsonArray("src/click/testing.py"), [WorkItem("bump", "pyproject.toml")], directories);
        var package = FlowIssueHold.Of("triage+3", "the package imports itself", "recover", new JsonArray("src/click"), [], directories);

        Assert.Empty(makefile.Meeting(WorkItem("add-mul", "calc.c", "calc.h", "main.c")));
        Assert.Empty(makefile.Meeting(WorkItem("every-c-file", "**/*.c")));
        Assert.Equal(["Makefile"], makefile.Meeting(WorkItem("build", "Makefile")));
        Assert.Equal(["src/click/testing.py", "pyproject.toml"], testing.Paths);
        Assert.Empty(testing.Meeting(WorkItem("tuple-types", "src/click/types.py", "tests/test_types/test_Tuple.py")));
        Assert.Equal(["pyproject.toml"], testing.Meeting(WorkItem("release", "pyproject.toml")));
        Assert.Equal(["src/click/testing.py"], testing.Meeting(WorkItem("click", "src/click/**")));
        Assert.Equal(["src/click"], package.Meeting(WorkItem("tuple-types", "src/click/types.py")));
        Assert.Equal(["src/click"], package.Meeting(WorkItem("pythons", "**/*.py")));
        Assert.Empty(package.Meeting(WorkItem("packaging", "pyproject.toml")));
    }

    /// <summary>
    /// Every issue a run is told is triaged, however many: a triage is raised once for each, and the visits of the
    /// triage step are no loop, so no count of them bounds them - the hundred and fiftieth is triaged as the first was.
    /// </summary>
    [Fact]
    public async Task AHundredAndFiftyIssuesReportedInOneRun_AreEachTriaged()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var titles = Enumerable.Range(1, 150).Select(index => $"hole {index.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Issue(title))]))
            .On("triage", (FlowStepRun run) => Course("unproven", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(60), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var triages = coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").ToList();
        Assert.Equal(titles, triages.Select(triage => triage.Issue!.Title));
        Assert.All(triages, triage => Assert.Equal((FlowInstanceState.Done, (string?)null), (triage.State, triage.Error)));
        Assert.Equal(["triage", .. Enumerable.Range(2, 149).Select(visit => $"triage+{visit.ToString(System.Globalization.CultureInfo.InvariantCulture)}")], triages.Select(triage => triage.Id));
    }

    /// <summary>
    /// Fixes side by side are each counted once, in the place their issue was taken: being fixed when its triage ended,
    /// and fixed once the visit that took it ended - so {run.preExisting} says the issues in the order they were taken,
    /// whichever visit ended first.
    /// </summary>
    [Fact]
    public async Task FixesSideBySide_AreEachCountedOnce_InTheOrderTheirIssuesWereTaken()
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
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: tell
                type: pause
                always: true
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var mending = new Dictionary<string, TaskCompletionSource<FlowStepResult>>(StringComparer.Ordinal)
        {
            ["recover.mend"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ["recover+2.mend"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", run => mending[run.Instance].Task);
        var watched = new Watched(null, snapshot => new[] { "recover.mend", "recover+2.mend" }.All(mend => snapshot.Steps.Any(step => step.Instance == mend && step.State == FlowInstanceState.Running)));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The second issue's visit ends first.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        _ = mending["recover+2.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+2" && step.State == FlowInstanceState.Done)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
        _ = mending["recover.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            "what was there before: triage: fixed - the first hole (src/Parser.cs); triage+2: fixed - the second hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>
    /// An always step starts once no issue's triage or fix is at work beside it: one an always step's report raised in the
    /// always phase is waited for - its triage, and the visit of the recovery that fixes it - by the always step after
    /// it, so what that step is told of the run's issues is true when it is told, never "none" for an issue fixed moments
    /// later.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStep_StartsOnceTheIssuesWorkRaisedInTheAlwaysPhaseHasEnded()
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
              - name: work
                type: orient
              - name: audit
                type: reason
                always: true
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: tell
                type: pause
                always: true
                dependsOn: [audit]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var mending = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", _ => mending.Task);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // While the fix works, the step after the report waits for it, saying so, and has asked nothing.
        Assert.Equal([FlowWaits.IssueWork], watched.Last!.Steps.Single(step => step.Instance == "tell").WaitsOn);
        Assert.Empty(coordinator.OpenQuestions);

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            "what was there before: triage: fixed - a hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>
    /// The workflows help and the architecture say what the run tells of its issues: in the order they were taken, a
    /// resume's as before it, and to an always step only once no issue's triage or fix is at work beside it.
    /// </summary>
    [Fact]
    public void TheHelpAndTheArchitecture_SayTheRunsWordsOfItsIssuesAreTrueWhenTold()
    {
        var help = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "run.preExisting says each issue in the order it was taken - the order its triage ended, a resume's as before it - and an always step starts once no issue's triage or fix is at work beside it, one the always phase raised among them, so what it is told of the issues is true when it is told; one that waits on a person is said as it stands.",
            help,
            StringComparison.Ordinal);
        Assert.Contains(
            "the order its triage ended, which a resume rebuilds the tally in from each triage's recorded `endedIn`, a listed issue and one owed the next round under their files' own ids, so the words read after a resume as before it.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"its record's `waitsOn` saying `{FlowWaits.IssueWork}`, `FlowWaits.IssueWork`) - so what it is told of the run's issues is true when it is told;",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An always step that waits for an issue's work is never failed as stalled for it: where that work cannot start -
    /// a step of its fix waiting on a slot nothing frees - the work fails, saying so, and the always step starts once it
    /// has, told the issue as it stands.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStepWaitingForAnIssuesWork_IsNeverFailedAsStalled_WhenThatWorkCannotStart()
    {
        var definition = Parse("""
            name: flow
            maxOpenAgents: 1
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: make
                  type: create-agent
                  agent: mender.md
            steps:
              - name: keep
                type: create-agent
                agent: keeper.md
              - name: audit
                type: reason
                always: true
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: tell
                type: pause
                always: true
                dependsOn: [audit]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

        // The fix's making waits for the slot the kept agent holds, which nothing frees: it fails, and the recovery asks.
        var make = coordinator.Instances["recover.make"];
        Assert.Equal((FlowInstanceState.Failed, "it could not start: it waits on open agents, and nothing left in the run frees it"), (make.State, make.Error));
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["tell"].State);
        Assert.Equal(
            "what was there before: triage: being fixed - a hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>
    /// An issue the triage answers duplicate for is recorded and not listed, the listed one it repeats named as its
    /// answer's duplicates names it; the run's counts say what became of each.
    /// </summary>
    [Fact]
    public async Task AnIssueAnsweredDuplicate_IsRecordedAndNotListed()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: tell
                type: pause
                always: true
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("the same broken test")]))
            .On("triage", run =>
            {
                if (run.Issue!.Title == "a broken test")
                {
                    return Course("list", run.Issue.Title);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"course": "duplicate", "title": "the same broken test", "duplicates": "pe-1"}"""));
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            // The always step reads the run's words once every triage has answered.
            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "pause");
            Assert.Equal("what was there before: pe-1: listed - a broken test (src/Parser.cs); triage+2: duplicate of pe-1 - the same broken test (src/Parser.cs)", asked.Problem);
        }

        // The file holds the one listed issue, proven; the duplicate added nothing.
        var issues = store.ReadPreExistingIssues(layout);

        Assert.NotNull(issues);
        var listed = Assert.Single(issues.Issues);
        Assert.Equal("pe-1", listed.Id);
        Assert.Equal("a broken test", listed.Title);
        Assert.Equal("read", listed.Proof.Kind);
        Assert.Equal("abc123", listed.Proof.At);

        // The run's status counts what became of each.
        var status = store.ReadWorkflowStatus(layout);

        Assert.NotNull(status);
        Assert.Equal(new WorkflowPreExisting(1, 0, 1, 0), status.Progress.PreExisting);
    }

    /// <summary>
    /// An issue the triage answers next for is owed the run's next round, sized - never listed, never given to the
    /// recovery - and <c>{run.preExisting}</c> says so; the run's own file of next-round issues holds it with its size,
    /// and an answer whose size names no file the fix touches is refused, its course never taken.
    /// </summary>
    [Fact]
    public async Task AnIssueAnsweredNext_IsOwedTheRunsNextRound_Sized()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: tell
                type: pause
                always: true
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var answer = (JsonObject)Course("next", "a broken test").Output!.DeepClone();
        answer["size"] = new JsonObject
        {
            ["files"] = new JsonArray("src/Parser.cs"),
            ["build"] = "the leg the parser tests build",
            ["measureFirst"] = new JsonArray("the parser's cells of the universe"),
        };
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "pause");
            Assert.Equal("what was there before: nx-1: next round - a broken test (src/Parser.cs)", asked.Problem);
        }

        // The run's next round holds the issue, sized, by its id; its list of listed issues holds none.
        var owed = store.ReadNextRound(layout);

        Assert.NotNull(owed);
        var issue = Assert.Single(owed.Issues);
        Assert.Equal("nx-1", issue.Id);
        Assert.Equal("a broken test", issue.Title);
        Assert.Equal(["src/Parser.cs"], issue.Files);
        Assert.Equal("the leg the parser tests build", issue.Build);
        Assert.Equal(["the parser's cells of the universe"], issue.MeasureFirst);
        Assert.Empty(store.ReadPreExistingIssues(layout)!.Issues);

        var status = store.ReadWorkflowStatus(layout);

        Assert.NotNull(status);
        Assert.Equal(new WorkflowPreExisting(0, 0, 0, 0), status.Progress.PreExisting);
    }

    /// <summary>
    /// An issue the triage answers next for with no file its fix touches - none at all, or one whose name is blank - is
    /// refused, the triage failing: the course sizes the work, a size with no file sizes nothing, and the triage is held to
    /// the rules the run's file of the issues keeps, so it never ends done with an issue the next write could not keep.
    /// </summary>
    /// <param name="files">The files the size names, as JSON.</param>
    [Theory]
    [InlineData("[]")]
    [InlineData("[\" \"]")]
    [InlineData("[\"src/Parser.cs\", \"\"]")]
    public async Task AnIssueAnsweredNext_ByASizeThatNamesNoFile_IsRefused(string files)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var answer = (JsonObject)Course("next", "a broken test").Output!.DeepClone();
        answer["size"] = new JsonObject
        {
            ["files"] = JsonNode.Parse(files),
            ["build"] = "",
            ["measureFirst"] = new JsonArray(),
        };
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var triage = coordinator.Instances["triage"];

        Assert.Equal(FlowInstanceState.Failed, triage.State);
        Assert.Equal(HarnessExit.ConfigInvalid, triage.Exit);
        Assert.Equal(
            "its answer's issue does not read back: its size names no file the fix touches: a next round's item is sized by its files",
            triage.Error);
    }

    /// <summary>
    /// An issue a triage holds already - the same title at the same place, reported again by a later step, its other
    /// words different - raises nothing, and the run's records say which triage holds it: each found issue is triaged
    /// once, and a repeat worded differently stays the triage's to merge by the duplicate course.
    /// </summary>
    [Fact]
    public async Task AnIssueTheRunAlreadyRaisedATriageFor_IsNotRaisedAgain()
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
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success,
                preExisting:
                [
                    new FlowPreExistingReport("a broken test", "worded differently", "src/Parser.cs", "saw it again", false),
                    Issue("a stale document"),
                ]))
            .On("triage", run => Course("unproven", run.Issue!.Title));
        var said = new Said();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: said);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        // The re-reported issue raised no second triage, and the run's records say which triage holds it; the new issue
        // raised its one, and the run ends done.
        Assert.Equal([("first", null), ("second", null), ("triage", "a broken test"), ("triage+2", "a stale document")], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage"));
        Assert.Contains(("second", "pre-existing issue 'a broken test' (src/Parser.cs) reported again: triage triages it"), said.Details);
    }

    /// <summary>
    /// A step that reports issues is told, at the end of its prompt, every issue the run holds where it starts - each
    /// one's id, what became of it, its title and where it is, a duplicate left out for its issue is there under its own,
    /// and one whose triage has not ended being triaged - so a repeat it would word its own way raises no triage to merge
    /// it; a step the run holds none for is given its prompt as filled. A triage is told only the issues taken before its
    /// own, with the ids of those it may join - being triaged, being fixed or fixed - so it names the one its issue
    /// repeats, or the one whose root cause it shares, by its id; the first of those raised together is told none.
    /// </summary>
    [Fact]
    public async Task AStepThatReportsIssues_IsToldEveryIssueTheRunHoldsWhereItStarts()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: gate
                type: orient
                dependsOn: [think]
              - name: later
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
                dependsOn: [gate]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var laterStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var twoTriaged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watched = new Watched(null, BothTriaged);
        _ = watched.Seen.ContinueWith(_ => twoTriaged.TrySetResult(), TaskScheduler.Default);
        string PromptOf(FlowStepRun run)
        {
            lock (prompts)
            {
                return prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
            }
        }

        var runner = new FakeRunner()
            .On("think", run =>
            {
                _ = PromptOf(run);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a stale document"), Issue("a dead link")]);
            })
            .OnAsync("gate", async _ =>
            {
                await twoTriaged.Task;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("later", run =>
            {
                _ = PromptOf(run);
                laterStarted.TrySetResult();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("triage", async run =>
            {
                _ = PromptOf(run);

                switch (run.Issue!.Title)
                {
                    case "a broken test":
                        return Course("list", run.Issue.Title);
                    case "a stale document":
                        await thirdStarted.Task;
                        return Course("duplicate", run.Issue.Title);
                    default:
                        thirdStarted.TrySetResult();
                        await laterStarted.Task;
                        return Course("unproven", run.Issue.Title);
                }
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => named == "work.md" ? "Do the work." : "Triage it.");

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("Do the work.", prompts["think"]);
        Assert.Equal(
            "Do the work.\n\n<pre-existing>\nThe issues that were there before this run which its steps have reported already, each with its id, what became of it, its title and where it is:\n\n"
                + "- pe-1: listed - a broken test (src/Parser.cs)\n- triage+3: being triaged - a dead link (src/Parser.cs)\n\n"
                + "Report none of these again under preExisting, however you would word it, unless it stops your own work: a step of the run holds each one already.\n</pre-existing>\n",
            prompts["later"]);

        // Two reasoning agents at a time: the first two triages start together - the first told none, for every other was
        // taken after it, and the second the first, being triaged, which it may join - and the third once the first has
        // listed its issue: told that, and the second still being triaged, which it may join, as it may not the listed one.
        string Told(string held, string joins)
            => "Triage it.\n\n<pre-existing>\nThe issues that were there before this run which it took before yours, each with its id, what became of it, its title and where it is - one taken after yours is triaged after it, and names yours where it repeats it:\n\n"
                + held
                + "\nWhere yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended. "
                + joins
                + "\n</pre-existing>\n";
        Assert.Equal("Triage it.", prompts["triage"]);
        Assert.Equal(
            Told(
                "- triage: being triaged - a broken test (src/Parser.cs)\n",
                "Where yours is another issue whose root cause is that of one taken before it that is being triaged, being fixed or fixed - triage - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did."),
            prompts["triage+2"]);
        Assert.Equal(
            Told(
                "- pe-1: listed - a broken test (src/Parser.cs)\n- triage+2: being triaged - a stale document (src/Parser.cs)\n",
                "Where yours is another issue whose root cause is that of one taken before it that is being triaged, being fixed or fixed - triage+2 - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did."),
            prompts["triage+3"]);
    }

    /// <summary>
    /// The same title at another place is another issue, and raises its own triage: an issue is the same one only where
    /// its title and where it is both are.
    /// </summary>
    [Fact]
    public async Task AnIssueOfTheSameTitleAtAnotherPlace_RaisesItsOwnTriage()
    {
        var definition = Parse(TwoReporters);
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a null dereference")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success,
                preExisting: [new FlowPreExistingReport("a null dereference", "what it is", "src/Lexer.cs", "read the file and saw it", false)]))
            .On("triage", run => Course("unproven", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            ["src/Lexer.cs", "src/Parser.cs"],
            coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").Select(instance => instance.Issue!.Where).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A repeat that stops its reporter's own work is raised for that reporter, whatever triage another step's report
    /// of it raised: only a triage's own reporter runs again once the fix is done, so the step it stopped is not left
    /// with its work undone.
    /// </summary>
    [Fact]
    public async Task ARepeatThatStopsItsReportersWork_RaisesItsOwnTriage_AndTheReporterRunsAgainAfterTheFix()
    {
        var definition = Parse(TwoReporters);
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "unproven", run.Issue.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage"));
        Assert.Contains(("recover.mend", null), runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
    }

    /// <summary>
    /// Two steps the one issue stops each raise a triage of it, and the second's triage - told the first's, being triaged
    /// or being fixed - answers it a duplicate: that one fix settles both, as a join's does. The recovery takes the issue
    /// once, and once its visit ends done both steps run again, each from where the issue stopped it - the second's
    /// builder is never left with the work the issue stopped undone.
    /// </summary>
    [Fact]
    public async Task ADuplicateOfAnIssueBeingFixedThatStopsItsReporter_IsSettledByThatFix_AndItsReporterRunsAgainOnceItEnds()
    {
        var definition = Parse(TwoReporters);
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => run.Instance == "triage" ? Course("fix", run.Issue!.Title) : Naming("duplicate", run.Issue!.Title, "duplicates", "triage"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // One visit of the recovery fixed the one issue, and both steps it stopped ran again after it.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("duplicate", coordinator.Instances["triage+2"].Output!["course"]!.GetValue<string>());
        Assert.Equal(["recover"], coordinator.Instances.Keys.Where(id => id.StartsWith("recover", StringComparison.Ordinal) && !id.Contains('.', StringComparison.Ordinal)));
        Assert.Equal(1, runner.Started.Count(started => started.Instance == "recover.mend"));
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
        Assert.Equal("recover", coordinator.Instances["second"].LeftBy);
    }

    /// <summary>
    /// A step two issues stop - one it shares with another step, whose triage is still deciding it, which the step's own
    /// triage answers a duplicate of that one, and one of its own, sent to fix - waits once that fix is done, for the
    /// duplicate may still be fixed; and once the triage of the issue it repeats ends deciding no fix, that decision
    /// settles the duplicate too, and the step runs again after the fix of its other issue. The step that shared the
    /// issue, none of whose issues was fixed, stays as it ended.
    /// </summary>
    [Fact]
    public async Task AStepADuplicateAndAFixStop_RunsAgainOnceTheTriageOfTheIssueItRepeatsEndsDecidingNoFix()
    {
        var definition = Parse(TwoReporters);
        var deciding = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("first", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true), Issue("a test is red", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", run => run.Instance == "triage"
                ? deciding.Task
                : Task.FromResult(run.Issue!.Title == "a test is red" ? Course("fix", run.Issue.Title) : Naming("duplicate", run.Issue.Title, "duplicates", "triage")));
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        await coordinator.SettledAsync(cancel);

        // The second step's own issue is fixed, and the one it repeats is still being triaged: the step waits for it.
        Assert.Equal(("triage", "the build is broken"), runner.Started.Single(started => started.Instance == "triage"));
        Assert.Equal("duplicate", coordinator.Instances["triage+2"].Output!["course"]!.GetValue<string>());
        Assert.Equal("fix", coordinator.Instances["triage+3"].Output!["course"]!.GetValue<string>());
        Assert.False(coordinator.Instances.ContainsKey("second+2"));

        _ = deciding.TrySetResult(Course("list", "the build is broken"));
        var end = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
        Assert.Equal("recover", coordinator.Instances["second"].LeftBy);
        Assert.False(coordinator.Instances.ContainsKey("first+2"));
        Assert.Equal(1, runner.Started.Count(started => started.Instance == "recover.mend"));
    }

    /// <summary>
    /// A step that meets an issue again after its fix was done raises a triage of it anew, and that triage is told the
    /// fix did not hold for its issue: the fixed issue is listed as fixed, and the triage is told that where its issue is
    /// that one the course is fix, never duplicate. An answer that names it a duplicate all the same is refused, its step
    /// failing before it ends - a duplicate is settled by the fix of the issue it repeats, which was done already, and a
    /// fix that did not hold would be filed as a repeat of the fixed issue, the step it stops never run again.
    /// </summary>
    [Fact]
    public async Task ATriageOfAnIssueMetAgainAfterItsFix_IsToldThatFixDidNotHold_AndItsDuplicateOfTheFixedIssueIsRefused()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked <= 2 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", run =>
            {
                lock (prompts)
                {
                    prompts[run.Instance] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                return run.Instance == "triage" ? Course("fix", run.Issue!.Title) : Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, _) => "Triage it.");

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(
            "Triage it.\n\n<pre-existing>\nThe issues that were there before this run which it took before yours, each with its id, what became of it, its title and where it is - one taken after yours is triaged after it, and names yours where it repeats it:\n\n"
                + "- triage: fixed - a hole in the parser (src/Parser.cs)\n"
                + "\nWhere yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended. "
                + "The fix of triage was done before yours was met: where yours is one of those, that fix did not hold, and the course is fix, never duplicate - the run fixes it again. "
                + "Where yours is another issue whose root cause is that of one taken before it that is being triaged, being fixed or fixed - triage - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did."
                + "\n</pre-existing>\n",
            prompts["triage+2"]);
        var repeating = coordinator.Instances["triage+2"];
        Assert.Equal(FlowInstanceState.Failed, repeating.State);
        Assert.Equal(HarnessExit.ConfigInvalid, repeating.Exit);
        Assert.Equal(
            "its answer's duplicates names 'triage', whose fix was done before its issue was met: that fix did not hold, and the course of an issue met again after its fix is fix, never duplicate",
            repeating.Error);
    }

    /// <summary>
    /// A diagnostician's work goes on with what its visit puts right, apart from where the bound counts the visit: an
    /// issue met again after its fix did not hold takes the recovery's second visit of the issue - its bound counted from
    /// the fix that did not hold - and that visit's diagnosis goes on with the first one's conversation, in its agent, so
    /// it is told what the diagnosis before decided, though another triage sent the issue this time.
    /// </summary>
    [Fact]
    public async Task AnIssueMetAgainAfterItsFix_GoesOnWithTheFirstVisitsDiagnosis()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  resume: diagnose
                  prompt: diagnose.md
                  resumePrompt: rediagnose.md
                  outputs: diagnosis.json
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var diagnosed = new Dictionary<string, (string? Agent, IReadOnlyList<FlowWorkedFrom> GoesOnWith)>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked <= 2 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("diagnose", run =>
            {
                lock (diagnosed)
                {
                    diagnosed[run.Instance] = (run.WorksIn, run.GoesOnWith);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The fix did not hold: a second triage sent the issue again, and its visit is the issue's second.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Same(coordinator.Instances["triage+2"], coordinator.Instances["recover+2"].RaisedBy);
        Assert.Equal(2, coordinator.Instances["recover+2"].Visit);
        var first = diagnosed["recover.diagnose"];
        Assert.NotNull(first.Agent);
        Assert.Equal([], first.GoesOnWith);
        Assert.Equal(first.Agent, diagnosed["recover+2.diagnose"].Agent);
        Assert.Equal([new FlowWorkedFrom("recover.diagnose", first.Agent)], diagnosed["recover+2.diagnose"].GoesOnWith);
    }

    /// <summary>
    /// The same issue has one reading for the thread a diagnosis goes on in as for a fix that did not hold: an issue met
    /// again after its fix under the words a duplicate of it gave - another step's report, which that fix settled - is the
    /// issue that fix fixed, so the visit a new triage sends for it is the issue's second, and its diagnosis goes on with
    /// the first visit's conversation, in its agent, never a new one.
    /// </summary>
    [Fact]
    public async Task AnIssueMetAgainUnderADuplicatesWords_GoesOnWithTheDiagnosisOfTheFixThatDidNotHold()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  resume: diagnose
                  prompt: diagnose.md
                  resumePrompt: rediagnose.md
                  outputs: diagnosis.json
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        const string Hole = "a hole in the parser";
        const string Field = "the parser drops a field";
        var watched = new Watched(null, _ => false);
        var diagnosed = new Dictionary<string, (string? Agent, IReadOnlyList<FlowWorkedFrom> GoesOnWith)>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            // The step meets the issue, and once its fix is done meets it again, in the words another step gave it.
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked switch
            {
                1 => [Issue(Hole, blocks: true)],
                2 => [Issue(Field, blocks: true)],
                _ => [],
            }))

            // Another step reports it in its own words once the first triage has sent it to fix: a duplicate of that one.
            .OnAsync("other", async _ =>
            {
                await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Done));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Field)]);
            })
            .On("triage", run => run.Instance == "triage+2" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage") : Course("fix", run.Issue!.Title))

            // The first fix ends once the duplicate is settled by it.
            .OnAsync("diagnose", async run =>
            {
                if (run.Instance == "recover.diagnose")
                {
                    await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
                }

                lock (diagnosed)
                {
                    diagnosed[run.Instance] = (run.WorksIn, run.GoesOnWith);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => named);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The duplicate settled by the first fix, which did not hold: a third triage sent the issue again, in the
        // duplicate's words, and its visit is the issue's second.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("duplicate", coordinator.Instances["triage+2"].Output!["course"]!.GetValue<string>());
        Assert.Equal((Field, "fix"), (coordinator.Instances["triage+3"].Issue!.Title, coordinator.Instances["triage+3"].Output!["course"]!.GetValue<string>()));
        Assert.Same(coordinator.Instances["triage+3"], coordinator.Instances["recover+2"].RaisedBy);
        Assert.Equal(2, coordinator.Instances["recover+2"].Visit);
        var first = diagnosed["recover.diagnose"];
        Assert.NotNull(first.Agent);
        Assert.Equal([], first.GoesOnWith);
        Assert.Equal(first.Agent, diagnosed["recover+2.diagnose"].Agent);
        Assert.Equal([new FlowWorkedFrom("recover.diagnose", first.Agent)], diagnosed["recover+2.diagnose"].GoesOnWith);
        Assert.Equal(["recover", "recover+2"], coordinator.Instances.Keys.Where(id => id.StartsWith("recover", StringComparison.Ordinal) && !id.Contains('.', StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A flow of three reporting steps whose recovery diagnoses - going on with its own conversation across the visits
    /// of one thread - before it mends: what the threads of its visits are read from. Its limits let the reporters wait
    /// at work while the triages and the diagnoses run beside them.
    /// </summary>
    private const string ThreeReporters = """
        name: flow
        maxReasoningAgents: 6
        maxOpenAgents: 6
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: diagnose
              type: reason
              resume: diagnose
              prompt: diagnose.md
              resumePrompt: rediagnose.md
              outputs: diagnosis.json
            - name: mend
              type: orient
              dependsOn: [diagnose]
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: other
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: third
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
        """;

    /// <summary>
    /// The thread a visit of the recovery goes on in is decided as the visit is made, and a resume reads it as that session
    /// chose it: a visit sent for an issue no done visit had fixed then diagnoses in a thread and an agent of its own, and a
    /// duplicate that ends later naming the issue an earlier visit fixed - widening what that visit fixed to this issue's
    /// words - moves it to no other thread, before the resume or after it. Its diagnosis, run again after the resume, works
    /// in the same agent and goes on with no other visit's conversation, as it began; the visit's record keeps its thread,
    /// and a record an older build wrote without one reads it from the visits, duplicates and joins that had ended when the
    /// visit was made, never a later one.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AVisitsThread_IsTheOneItWasMadeIn_ADuplicateThatEndedLaterMovingItNeitherBeforeAResumeNorAfter(bool recorded)
    {
        using var temp = new TempDirectory();
        var definition = Parse(ThreeReporters);
        const string Hole = "a hole in the parser";
        const string Field = "the parser drops a field";
        var diagnosed = new Dictionary<string, (string? Agent, IReadOnlyList<FlowWorkedFrom> GoesOnWith)>(StringComparer.Ordinal);
        var thirdRan = 0;
        Watched? watching = null;
        Task Seen(Func<FlowSnapshot, bool> holds) => watching!.Until(holds);
        static bool Ended(FlowSnapshot snapshot, string instance) => snapshot.Steps.Any(step => step.Instance == instance && step.State == FlowInstanceState.Done);
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Hole)]))

            // Another step meets an issue in other words once the first fix is done: no done visit fixed it, so its visit
            // takes a thread of its own.
            .OnAsync("other", async _ =>
            {
                await Seen(snapshot => Ended(snapshot, "recover"));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Field)]);
            })

            // A third step, at work since before the first fix ended, meets that issue too once its visit is made - it
            // blocks this step, so a triage of its own takes it - and its triage names it a duplicate of the first issue,
            // so the first visit's fixes now hold its words; run again once that fix settles it, it meets nothing.
            .OnAsync("third", async _ =>
            {
                if (Interlocked.Increment(ref thirdRan) > 1)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                await Seen(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+2.diagnose" && step.State == FlowInstanceState.Running));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Field, blocks: true)]);
            })
            .On("triage", run => run.Instance == "triage+3" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage") : Course("fix", run.Issue!.Title))

            // The second visit's diagnosis is at work when the duplicate ends, and the pause comes while it is.
            .OnAsync("diagnose", async run =>
            {
                lock (diagnosed)
                {
                    diagnosed[run.Instance] = (run.WorksIn, run.GoesOnWith);
                }

                if (run.Instance == "recover+2.diagnose")
                {
                    await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;

        FlowResumeState taken;
        FlowRecoveryThread? made;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            watching = new Watched(records, _ => false);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watching, workflowFile: (_, named) => named);
            var session = coordinator.RunAsync(cancel);

            await Seen(snapshot => Ended(snapshot, "triage+3")).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);

            // The second visit took the thread of the issue's own words, apart from the first's; the duplicate ended after
            // it was made, and the first visit's fixes hold that issue now.
            made = coordinator.Instances["recover+2"].RecoveryThread;
            Assert.Equal(FlowRecoveryThread.OfIssue(string.Empty, Issue(Field)), made);
            Assert.Equal(FlowRecoveryThread.OfIssue(string.Empty, Issue(Hole)), coordinator.Instances["recover"].RecoveryThread);
            Assert.Equal("duplicate", coordinator.Instances["triage+3"].Output!["course"]!.GetValue<string>());
            Assert.Same(coordinator.Instances["triage+2"], coordinator.Instances["recover+2"].RaisedBy);

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        Assert.NotEqual(diagnosed["recover.diagnose"].Agent, diagnosed["recover+2.diagnose"].Agent);
        var before = diagnosed["recover+2.diagnose"];
        Assert.Equal([], before.GoesOnWith);

        // Each visit's own record keeps the thread it was made in, and no other record keeps one; an older build's kept none.
        Assert.Equal(
            [("recover", FlowRecoveryThread.OfIssue(string.Empty, Issue(Hole))), ("recover+2", made)],
            taken.File.Steps.Where(step => step.Thread is not null).Select(step => (step.Instance, step.Thread)));

        if (recorded)
        {
            // What the record keeps is the visit's thread, as it is: never weighed again over the visits around it.
            var kept = FlowRecoveryThread.OfIssue(string.Empty, Issue("a thread no visit's issues would choose"));
            var told = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => step.Instance == "recover+2" ? step with { Thread = kept } : step)] } };
            Assert.Equal(kept, TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, resume: told, workflowFile: (_, named) => named).Instances["recover+2"].RecoveryThread);
        }
        else
        {
            taken = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => step with { Thread = null })] } };
        }

        diagnosed.Clear();

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            watching = new Watched(again, _ => false);
            var second = new FakeRunner().On("diagnose", run =>
            {
                lock (diagnosed)
                {
                    diagnosed[run.Instance] = (run.WorksIn, run.GoesOnWith);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var resumed = TestAdvice.Coordinator(definition, second, new RunnerFacts(), clock, records: watching, resume: taken, workflowFile: (_, named) => named);

            // Read back, the thread is the one it was made in, and its diagnosis goes on as it began.
            Assert.Equal(made, resumed.Instances["recover+2"].RecoveryThread);
            Assert.Equal(FlowRunStatus.Done, (await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
            Assert.Equal(made, resumed.Instances["recover+2"].RecoveryThread);
        }

        Assert.Equal(["recover+2.diagnose"], diagnosed.Keys);
        Assert.Equal(before.Agent, diagnosed["recover+2.diagnose"].Agent);
        Assert.Equal(before.GoesOnWith, diagnosed["recover+2.diagnose"].GoesOnWith);
    }

    /// <summary>
    /// A visit an older build recorded without its thread reads it from what had ended when the visit was made, by the run's
    /// own order its records keep - never from what ended later, though it was made before: a duplicate whose triage began
    /// before the visit was made, and ended after, naming the issue an earlier visit fixed, leaves the visit in the thread of
    /// its own issue's words at the resume, as the session that made it chose.
    /// </summary>
    [Fact]
    public async Task AVisitRecordedWithoutItsThread_ReadsItFromWhatHadEndedWhenItWasMade_NotFromADuplicateMadeBeforeItThatEndedAfter()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ThreeReporters);
        const string Hole = "a hole in the parser";
        const string Field = "the parser drops a field";
        Watched? watching = null;
        Task Seen(Func<FlowSnapshot, bool> holds) => watching!.Until(holds);
        static bool Ended(FlowSnapshot snapshot, string instance) => snapshot.Steps.Any(step => step.Instance == instance && step.State == FlowInstanceState.Done);
        static bool Running(FlowSnapshot snapshot, string instance) => snapshot.Steps.Any(step => step.Instance == instance && step.State == FlowInstanceState.Running);
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Hole)]))

            // A step meets the second issue while the first is being fixed: its triage is made before the second visit is.
            .OnAsync("third", async _ =>
            {
                await Seen(snapshot => Ended(snapshot, "triage"));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Field)]);
            })

            // Another meets it once the first fix is done - it blocks this step, so a triage of its own takes it - and
            // sends it to fix: the second visit.
            .OnAsync("other", async _ =>
            {
                await Seen(snapshot => Ended(snapshot, "recover"));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Field, blocks: true)]);
            })

            // The earlier triage of the second issue answers only once the second visit diagnoses: a duplicate of the first.
            .OnAsync("triage", async run =>
            {
                if (run.Instance != "triage+2")
                {
                    return Course("fix", run.Issue!.Title);
                }

                await Seen(snapshot => Running(snapshot, "recover+2.diagnose"));
                return Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
            })
            .OnAsync("diagnose", async run =>
            {
                switch (run.Instance)
                {
                    case "recover.diagnose":
                        // The first fix holds until the second issue's first triage is made, so the ids come in one order.
                        await Seen(snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2"));
                        break;
                    case "recover+2.diagnose":
                        await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;
                        break;
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;

        FlowResumeState taken;
        FlowRecoveryThread? made;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            watching = new Watched(records, _ => false);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watching, workflowFile: (_, named) => named);
            var session = coordinator.RunAsync(cancel);

            await Seen(snapshot => Ended(snapshot, "triage+2")).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);

            Assert.Same(coordinator.Instances["triage+3"], coordinator.Instances["recover+2"].RaisedBy);
            Assert.Equal("duplicate", coordinator.Instances["triage+2"].Output!["course"]!.GetValue<string>());
            made = coordinator.Instances["recover+2"].RecoveryThread;
            Assert.Equal(FlowRecoveryThread.OfIssue(string.Empty, Issue(Field)), made);

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        // The duplicate's triage was made before the second visit - the records keep the order the run made them in - and
        // ended after the second visit's diagnosis began.
        List<string> order = [.. taken.File.Steps.Select(step => step.Instance)];
        Assert.True(order.IndexOf("triage+2") < order.IndexOf("recover+2"), string.Join(", ", order));
        var duplicate = taken.File.Steps.Single(step => step.Instance == "triage+2");
        var diagnosis = taken.File.Steps.Single(step => step.Instance == "recover+2.diagnose");
        Assert.True(duplicate.EndedIn > diagnosis.AttemptBegan, $"{duplicate.EndedIn} after {diagnosis.AttemptBegan}");

        // As an older build wrote it: no thread in any record.
        taken = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => step with { Thread = null })] } };

        using var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: again, resume: taken, workflowFile: (_, named) => named);

        Assert.Equal(FlowRecoveryThread.OfIssue(string.Empty, Issue(Hole)), resumed.Instances["recover"].RecoveryThread);
        Assert.Equal(made, resumed.Instances["recover+2"].RecoveryThread);
    }

    /// <summary>
    /// An issue reported again after its fix was done is one the fix did not hold, and is raised anew: the run's
    /// tally does not say fixed alone of an issue a later step still meets.
    /// </summary>
    [Fact]
    public async Task AnIssueReportedAgainAfterItsFix_IsRaisedAnew()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: asked == 1)]))
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "unproven", run.Issue.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        // The fix done, the reporter ran again and met the issue still: a second triage took it.
        Assert.Equal([("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("think+2", null), ("triage+2", "a hole in the parser")], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// A fix that never holds does not go round for ever: the issue's visits of the recovery are counted against one
    /// bound, whichever triage sent it to fix, and once it is spent the run asks rather than raising the issue again.
    /// </summary>
    [Fact]
    public async Task AFixThatNeverHolds_SpendsTheIssuesOneRecoveryBound_AndTheRunAsks()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // One visit of the recovery for the issue, its fix not holding; the second triage's fix finds the bound spent.
        Assert.Equal([("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("think+2", null), ("triage+2", "a hole in the parser")], runner.Started);
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "recoveryBound");
        Assert.Contains("'a hole in the parser' is to be fixed at its root, and the recovery has taken it 1 time without putting it right", asked.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// Steps the one issue stopped side by side each have it fixed for them, and none spends another's bound: each
    /// reported it before any fix of it was done, so each triage's visit of the recovery is counted for that triage
    /// alone, and with a bound of one visit both are fixed and both run again.
    /// </summary>
    [Fact]
    public async Task StepsTheOneIssueStoppedSideBySide_EachHaveItFixed_WithoutSpendingAnothersBound()
    {
        var definition = Parse(TwoReporters.Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal));
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.DoesNotContain(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
    }

    /// <summary>
    /// A configured answer to the recovery's bound is counted where the bound is, not by the triage that asked: a fix
    /// that never holds asks on a new triage each time, and the answer's count runs out all the same - its then ends
    /// the matter rather than the run going round again.
    /// </summary>
    [Fact]
    public async Task AConfiguredAnswerToTheRecoverysBound_RunsOut_AcrossTheTriagesAFixThatNeverHoldsRaises()
    {
        var definition = Parse("""
            name: flow
            answers:
              recoveryBound:
                answer: more
                times: 1
                then: abort
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The fix taken once, then once more the configuration gave, then the answer's then: two visits of the
        // recovery's mend and no more.
        Assert.Equal(2, runner.Started.Count(started => started.Instance.EndsWith(".mend", StringComparison.Ordinal)));
        Assert.NotEqual(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// Once a fix did not hold and the issue was triaged anew, the new triage holds it: a later step meeting it again is
    /// merged there and said in the run's records, not triaged once more for every report after the first fix.
    /// </summary>
    [Fact]
    public async Task AnIssueTriagedAnewAfterItsFix_IsHeldByTheNewTriage()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: review
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: asked == 1)]))
            .On("review", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "list", run.Issue.Title));
        var said = new Said();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: said);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The fix, its reporter met the issue again and a second triage listed it; the review the fix sent the run back
        // past met it after the fix too, and the second triage held it.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["triage", "triage+2"], coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").Select(instance => instance.Id).Order(StringComparer.Ordinal));
        Assert.Contains(said.Details, said => said.Instance == "review+2" && said.Detail == "pre-existing issue 'a hole in the parser' (src/Parser.cs) reported again: triage+2 triages it");
    }

    /// <summary>
    /// Items of one forEach are steps side by side: an item that met the issue before another item's fix was done has it
    /// fixed on its own bound, whatever that fix sent back in its own item - the visit a fix left counts only for later
    /// visits of the same step in the same item.
    /// </summary>
    [Fact]
    public async Task ItemsOfOneForEach_TheOneIssueStopped_EachHaveItFixed_OnTheirOwnBound()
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
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: work
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var fixedOnce = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Step.EndsWith("mend", StringComparison.Ordinal) && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => fixedOnce.TrySetResult(), TaskScheduler.Default);
        var blocked = FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a", "b"]}""")))
            .OnAsync("work", async run => run.Instance switch
            {
                "items[0].work" => blocked,

                // The second item met the issue before the first item's fix was done, and says so once that fix is.
                "items[1].work" => await fixedOnce.Task.ContinueWith(_ => blocked, TaskScheduler.Default),
                _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
            })
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.DoesNotContain(coordinator.OpenQuestions, question => question.Kind == "recoveryBound");
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items[0].work+2"].State);
        // The second item's fix is a first visit of the recovery on its own bound, not a second one on the first item's.
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2"].State);
        Assert.Equal(1, coordinator.Instances["recover+2"].Visit);
    }

    /// <summary>
    /// A step that began once the fix was done met the issue after it, though the clock reads both in the same second:
    /// the engine's own order says which came first, and the report is triaged anew rather than held by the fix.
    /// </summary>
    [Fact]
    public async Task AStepThatBeganOnceTheFixWasDone_InTheSameSecond_MetTheIssueAfterIt()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: gate
                type: orient
              - name: later
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [gate]
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var fixedOnce = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Step == "recover" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => fixedOnce.TrySetResult(), TaskScheduler.Default);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("gate", async _ =>
            {
                await fixedOnce.Task;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "list", run.Issue.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Contains(("triage+2", "a hole in the parser"), runner.Started);
        Assert.Same(coordinator.Instances["later"], coordinator.Instances["triage+2"].RaisedBy);
    }

    /// <summary>
    /// A step run again after a failure - a person answering it retry - met the issue in the attempt that reported
    /// it: one begun after the fix was done met it after the fix, though its first attempt began before, and the issue
    /// is triaged anew.
    /// </summary>
    [Fact]
    public async Task AnAttemptBegunAfterTheFix_MetTheIssueAfterIt_ThoughTheStepsFirstAttemptBeganBefore()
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
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: review
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var fixedOnce = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Step == "recover" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => fixedOnce.TrySetResult(), TaskScheduler.Default);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("review", async run =>
            {
                if (run.Attempt == 1)
                {
                    // The first attempt began before the fix and fails once it is done; the next begins after it.
                    await fixedOnce.Task;
                    return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the agent stopped");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]);
            })
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "list", run.Issue.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var first = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The review's first attempt failed once the fix was done, and a person answers retry: the next attempt begins.
        Assert.Equal(FlowRunStatus.Paused, first.Status);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "failure" && question.Instance == "review");
        Assert.True(coordinator.TryAnswer(asked.Id, "retry", null, out _));
        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, coordinator.Instances["review"].Attempt);
        Assert.Same(coordinator.Instances["review"], coordinator.Instances["triage+2"].RaisedBy);
    }

    /// <summary>
    /// A triage that failed triaged nothing and holds nothing: the issue it was raised for, reported again, raises a
    /// triage anew rather than being lost behind the failure.
    /// </summary>
    [Fact]
    public async Task AnIssueWhoseTriageFailed_IsRaisedAnewWhenReportedAgain()
    {
        var definition = Parse(TwoReporters.Replace("onAddress: recover", "onAddress: recover\n    onFailure: continue", StringComparison.Ordinal));
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                : Course("unproven", "a broken test"));
        runner.Hold("second");
        var watched = new Watched(null, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State == FlowInstanceState.Failed));
        _ = watched.Seen.ContinueWith(
            _ => runner.Release("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")])),
            TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["triage"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage+2"].State);
        Assert.Equal("a broken test", coordinator.Instances["triage+2"].Issue!.Title);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A flow of two reporting steps and the recovery, both naming the one triage.</summary>
    private const string TwoReporters = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: mend
              type: orient
        steps:
          - name: first
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: second
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
        """;

    /// <summary>A triage answer that says no course the engine takes - none at all, or one it does not know - fails the triage step, and the issue vanishes nowhere unsaid.</summary>
    [Theory]
    [InlineData("""{"title": "a broken test"}""", "its answer says no course: it is one of fix, list, next, duplicate, unproven, join")]
    [InlineData("""{"course": 7, "title": "a broken test"}""", "its answer says no course: it is one of fix, list, next, duplicate, unproven, join")]
    [InlineData("""{"course": "later", "title": "a broken test"}""", "its answer's course 'later' is none of fix, list, next, duplicate, unproven, join")]
    public async Task ATriageAnswerWithNoCourseTheEngineTakes_FailsTheTriageStep(string answer, string error)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output(answer)));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var triage = coordinator.Instances["triage"];
        Assert.Equal(FlowInstanceState.Failed, triage.State);
        Assert.Equal(HarnessExit.ConfigInvalid, triage.Exit);
        Assert.Equal(error, triage.Error);
    }

    /// <summary>
    /// A proof of two megabytes - a failing test's whole output - is kept whole in the run's list, as the triage gave it,
    /// and the issue is listed: a proof is never cut to a length, and a long one never fails the triage step.
    /// </summary>
    [Fact]
    public async Task ATwoMegabyteProof_IsKeptWhole()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: stop
            """);
        var quote = string.Join("\n", Enumerable.Range(1, 2 * 1024 * 1024 / 32).Select(line => $"FAIL test {line,8}: expected 1, was 2"));
        var answer = (JsonObject)Course("list", "a broken test").Output!.DeepClone();
        answer["proof"]!["quote"] = quote;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage"].State);
        }

        var issues = store.ReadPreExistingIssues(layout);

        Assert.NotNull(issues);
        Assert.True(quote.Length >= 2 * 1024 * 1024, $"{quote.Length} characters");
        Assert.Equal(quote, Assert.Single(issues.Issues).Proof.Quote);
    }

    /// <summary>A triage answer whose issue does not read back fails the triage step: a record is never guessed at.</summary>
    [Fact]
    public async Task ATriageAnswerWhoseIssueDoesNotReadBack_FailsTheTriageStep()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: stop
            """);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"course": "list", "title": "a broken test", "description": "what", "where": ["src/Parser.cs"], "why": "not related", "proof": {"kind": "read"}}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["triage"].State);
        Assert.Contains("does not read back", coordinator.Instances["triage"].Error, StringComparison.Ordinal);
    }

    /// <summary>The issues a run listed are its file's: a resume by another engine restores them, and its words are settled.</summary>
    [Fact]
    public async Task TheIssuesARunListed_AreRestoredAtAResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: later
                type: orient
                dependsOn: [think]
              - name: tell
                type: pause
                dependsOn: [later]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a stale document")]))
            .On("triage", run => Course("list", run.Issue!.Title));
        first.Hold("later");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        FlowResumeState taken;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records, BothTriaged);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            // Both issues are triaged - the pause is read by the run's own loop after both answers - and then it pauses.
            await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            coordinator.RequestPause("interrupt", all: true);
            var end = await session.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            var issues = store.ReadPreExistingIssues(layout);

            Assert.NotNull(issues);
            Assert.Equal(["pe-1", "pe-2"], issues.Issues.Select(issue => issue.Id));
            Assert.Equal(["a broken test", "a stale document"], issues.Issues.Select(issue => issue.Title));

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            var done = await resumed.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, done.Status);

            var asked = resumed.OpenQuestions.Single(question => question.Kind == "pause");
            Assert.Equal("what was there before: pe-1: listed - a broken test (src/Parser.cs); pe-2: listed - a stale document (src/Parser.cs)", asked.Problem);
        }
    }

    /// <summary>
    /// An ending a pause or a crash left waiting on its handlers is rebuilt by the resume as its raise made it: the visit of
    /// each handler its source's record holds raised - never the triage of an issue the source reported, which names the
    /// source as what raised it too. So a reviewer's failure is settled once its handler ends, as it is within a session,
    /// and what depends on the reviewer goes on while the triage still waits on its question; and the reviewer's record
    /// names its handler alone, then and once the triage has ended.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEndingAResumeRebuilds_WaitsForItsHandlersAlone_NeverForATriageItsSourceRaised(bool crashed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: review
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: fix
                type: orient
                on: {step: review, outcome: failure}
              - name: after
                type: orient
                dependsOn: [review]
              - name: triage
                type: reason
                ask: true
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);

        // The triage asks until it is answered, and then finds its issue unproven.
        FakeRunner Runner() => new FakeRunner()
            .On("review", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the change is wrong", preExisting: [Issue("a broken test")]))
            .On("triage", run => run.Answers.Count == 0
                ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["answer", "decide", "abort"])
                {
                    AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                })
                : Course("unproven", run.Issue!.Title));
        var first = Runner();
        first.Hold("fix");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        // A step's own record, in the directory of the agent it works in where it works in one.
        FlowStepRecord RecordOf(string instance)
            => store.ReadStepRecord(Path.Combine(layout.InstanceDirectory(instance, store.ReadFlow(layout)!.Steps.Single(step => step.Instance == instance).Agent), OrchestratorLayout.StepRecordFileName))!;

        // The handler is at work and the triage waits on its question when the session ends: paused, or cut off by a crash
        // at the write that holds both, nothing after it reaching the disk.
        static bool BothAtWork(FlowSnapshot run)
            => run.Steps.Any(step => step.Instance == "fix" && step.State == FlowInstanceState.Running)
                && run.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Paused);

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var crashing = new CrashingRecords(records, _ => false, picksRun: crashed ? BothAtWork : null);
            var watched = new Watched(crashing, BothAtWork);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);

            await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);

            if (crashed)
            {
                Assert.True(crashing.Ended);
                Assert.True(first.Release("fix"));
            }
            else
            {
                coordinator.RequestPause("interrupt", all: true);
            }

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
        }

        // On disk: the reviewer's failure waits on its one handler, raised, beside the triage it raised for its issue.
        Assert.Equal([new FlowHandlerState("fix", "raised")], RecordOf("review").Handlers);
        Assert.Equal("review", RecordOf("triage").RaisedBy);

        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        var again = Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);

            // The handler's end settles the failure, and what depends on the reviewer runs while the triage still waits.
            Assert.Equal(FlowRunStatus.Paused, (await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
            Assert.Equal([("fix", null), ("after", null)], again.Started);
            Assert.Equal("fix", resumed.Instances["review"].HandledBy);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["after"].State);
            Assert.Equal(FlowInstanceState.Paused, resumed.Instances["triage"].State);
            Assert.Equal([new FlowHandlerState("fix", "done")], RecordOf("review").Handlers);

            // The triage, answered, ends on its own: the reviewer's ending had settled, and its end settles nothing of it.
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "answer", "the parser's", out var refused), refused);
            var end = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: review, by fix", end.Summary);
            Assert.Equal([("fix", null), ("after", null), ("triage", "a broken test")], again.Started);
        }

        Assert.Equal([new FlowHandlerState("fix", "done")], RecordOf("review").Handlers);
    }

    /// <summary>
    /// A join is read again from the records at a resume: the issue joined to one whose visit a pause stopped goes with
    /// that visit still, takes no visit of its own, and is fixed with it once the visit ends in the next session.
    /// </summary>
    [Fact]
    public async Task AJoin_IsReadAgainAtAResume_AndSettledWithTheVisitItWentWith()
    {
        using var temp = new TempDirectory();
        var definition = Parse(OneCause);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage");
                }

                await joined.Task;
                return Course("fix", run.Issue.Title);
            });
        first.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        FlowResumeState taken;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
            _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched, workflowFile: (_, named) => OneCausePrompt(named));
            var session = coordinator.RunAsync(cancel);

            await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(again, _ => false);
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: watched, resume: taken, workflowFile: (_, named) => OneCausePrompt(named));
            var done = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

            // The always step asked as the resumed visit began; the run's counts, written as the visit ended, say both fixed.
            Assert.Equal(FlowRunStatus.Paused, done.Status);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["recover"].State);
            Assert.False(resumed.Instances.ContainsKey("recover+2"));
            Assert.Equal(new WorkflowPreExisting(0, 2, 0, 0), watched.Last!.PreExisting);
        }
    }

    /// <summary>
    /// A join names an issue only through a triage of the run's - an instance raised for an issue, which it holds - by the
    /// one reading of a triage that a duplicate's name and a join's refusal read too: where a resume finds that the
    /// instance a join named holds no issue - its record says none - the join leads to no triage, and its issue is triaged
    /// again on its own at once, the records saying why, rather than waiting on an instance that triages nothing.
    /// </summary>
    [Fact]
    public async Task AJoinToAnInstanceTheRecordsHoldNoIssueFor_LeadsToNoTriage_AndItsIssueIsTriagedAgainOnItsOwn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                ask: true
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeRunner Runner() => new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                switch (run.Instance)
                {
                    case "triage" when run.Answers.Count == 0:
                        return FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["answer", "decide", "abort"])
                        {
                            AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                        });
                    case "triage":
                        // Answered, it goes on, and stays at work until the test lets it end.
                        await answered.Task;
                        return Course("list", "the first hole");
                    case "triage+2":
                        return Joins(run.Issue!.Title, "triage");
                    default:
                        return Course("unproven", run.Issue!.Title);
                }
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        // The second issue joins the first, whose triage waits on its question: the run waits on it.
        FlowResumeState taken;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), clock, records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage+2"].State);
            Assert.False(coordinator.Instances.ContainsKey("triage+3"));

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        // The records of the instance the join named hold no issue.
        Assert.NotNull(taken.File.Steps.Single(step => step.Instance == "triage").Issue);
        taken = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => step.Instance == "triage" ? step with { Issue = null } : step)] } };

        // That instance is answered and goes on: the join is triaged again on its own beside it, not after it.
        var said = new Said();
        var watched = new Watched(said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+3" && step.State == FlowInstanceState.Done));
        var resumed = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), clock, records: watched, resume: taken);
        Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "answer", "the parser's", out var refused), refused);
        var session = resumed.RunAsync(cancel);

        await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        Assert.Equal(FlowInstanceState.Running, resumed.Instances["triage"].State);
        _ = answered.TrySetResult();
        _ = await session.WaitAsync(TimeSpan.FromSeconds(30), cancel);

        Assert.Equal("the second hole", resumed.Instances["triage+3"].Issue!.Title);
        Assert.Contains(("triage+2", "the issue 'the second hole' is triaged again on its own: 'triage', whose root cause it joined, leads to no triage of the run's"), said.Details);
    }

    /// <summary>
    /// An issue joined to another's fix and met again after that fix is counted against its own bound from the fix that
    /// did not hold, and a resume counts it so too - the joins read from the records before a visit is counted: its visit
    /// is the recovery's second, and once that one fails and is tried again the bound of two is met and the run asks,
    /// with no third visit, whether or not a pause and a resume came between.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AJoinedIssueMetAgainAfterItsFix_MeetsTheRecoverysBoundAtTheSameVisit_WithAResumeBetweenOrNot(bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 2
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red");
        var first = new FakeRunner()
            .On("think", asked => asked switch
            {
                1 => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole", blocks: true), Issue("the second hole", blocks: true)]),
                2 => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole", blocks: true)]),
                _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
            })
            .OnAsync("triage", async run =>
            {
                switch (run.Instance)
                {
                    case "triage+2":
                        return Joins(run.Issue!.Title, "triage");
                    case "triage":
                        await joined.Task;
                        return Course("fix", run.Issue!.Title);
                    default:
                        return Course("fix", run.Issue!.Title);
                }
            })
            .OnAsync("mend", run => run.Instance switch
            {
                "recover.mend" => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
                _ when resumed => held.Task,
                _ => Task.FromResult(failed),
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;
        var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var watched = new Watched(records, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = watched.Seen.ContinueWith(_ => joined.TrySetResult(), TaskScheduler.Default);
        var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
        var session = coordinator.RunAsync(cancel);

        if (resumed)
        {
            // The second visit is at work when the run pauses: the next session takes it up from the records alone.
            await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+2.mend" && step.State == FlowInstanceState.Running)).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
            records.Dispose();

            var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
            records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            coordinator = TestAdvice.Coordinator(definition, new FakeRunner().On("mend", failed), new RunnerFacts(), clock, records: records, resume: taken);
            session = coordinator.RunAsync(cancel);
        }

        using (records)
        {
            // The issue met again took the recovery's second visit, which failed: the run asks what its failure does.
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);
            Assert.Equal(("triage+3", 2), (coordinator.Instances["recover+2"].RaisedBy!.Id, coordinator.Instances["recover+2"].Visit));
            var failure = coordinator.OpenQuestions.Single(question => question.Kind == "failure");
            Assert.True(coordinator.TryAnswer(failure.Id, "retry", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);

            // Tried again, it is the issue's third visit, past its bound of two: the run asks, and makes none.
            var bound = coordinator.OpenQuestions.Single(question => question.Kind == "recoveryBound");
            Assert.Equal("triage+3", bound.Instance);
            Assert.Contains("'the second hole' is to be fixed at its root, and the recovery has taken it 2 times without putting it right", bound.Problem, StringComparison.Ordinal);
            Assert.False(coordinator.Instances.ContainsKey("recover+3"));
        }
    }

    /// <summary>
    /// The run's words of the classes its items closed are gathered by their one owner from the steps that judge and
    /// count them, known by their type: each item's record as its newest class-closure check that ended done judged it
    /// - a check run again after a rework is the one that stands - whole, and each class's claim alone; the hotspots
    /// that check named; the classes the item's newest routing says its reviews reopened, with how many rounds; and each
    /// item's counts, read from that record and those routings. A plan audit's own closure member is no item's record,
    /// and an item no check judged - one whose checks were skipped - has none; where the run holds none of these, each
    /// says none.
    /// </summary>
    [Fact]
    public async Task TheRunsWords_GatherEachItemsNewestJudgedRecord_ByTheStepsThatJudgeAndCountIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: audit
                type: reason
                prompt: work.md
                outputs: work.json
              - name: items
                forEach: 'audit.items'
                dependsOn: [audit]
                steps:
                  - name: make
                    type: create-agent
                    agent: worker.md
                    when: "item.name == 'a'"
                  - name: closing
                    type: class-closure
                    in: make
                    when: "item.name == 'a'"
                    dependsOn: [make]
                    classes: 'item.classes'
                    record: 'item.record'
                  - name: route
                    type: route-findings
                    in: make
                    when: "item.name == 'a'"
                    dependsOn: [closing]
                    findings: 'item.findings'
                    classes: 'item.classes'
                    record: 'item.record'
                  - name: reclosing
                    type: class-closure
                    in: make
                    when: "item.name == 'a'"
                    dependsOn: [route]
                    classes: 'item.classes'
                    record: 'item.record'
              - name: tell
                type: pause
                always: true
                question: |-
                  records: {run.closure}
                  claims: {run.claims}
                  reopened: {run.reopened}
                  hotspots: {run.hotspots}
                  counts: {run.counts}
                options: [ok]
            """);
        FlowStepResult Answer(JsonObject output) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);
        JsonObject Class(string @class, string claim) => new() { ["class"] = @class, ["claim"] = claim };
        JsonObject Closed(string @class, string claim)
        {
            var closed = Class(@class, claim);
            closed["sites"] = new JsonArray(new JsonObject { ["path"] = "src/Old.cs", ["after"] = "reads-home" }, new JsonObject { ["path"] = "docs/old.md", ["after"] = "deleted" });
            closed["universe"] = new JsonObject { ["axes"] = new JsonArray(), ["cellsPinned"] = 3, ["cellsArmed"] = 0 };
            closed["neighbours"] = new JsonArray(new JsonObject { ["cell"] = "md", ["result"] = "unmeasured", ["reason"] = "no reader" });
            return closed;
        }
        JsonObject Item(string name) => new() { ["name"] = name, ["classes"] = new JsonArray(), ["record"] = new JsonArray(), ["findings"] = new JsonArray() };
        JsonObject Checked(JsonArray record, JsonArray hotspots) => new()
        {
            ["passed"] = true,
            ["problems"] = new JsonArray(),
            ["hotspots"] = hotspots,
            ["touches"] = new JsonArray(),
            ["record"] = record,
        };
        var runner = new FakeRunner()
            .On("audit", (FlowStepRun _) => Answer(new JsonObject
            {
                ["items"] = new JsonArray(Item("a"), Item("b")),
                ["closure"] = new JsonArray(new JsonObject { ["class"] = "c-plan", ["missingSites"] = new JsonArray("src/Plan.cs"), ["missingCells"] = new JsonArray() }),
            }))
            .On("closing", (FlowStepRun _) => Answer(Checked(new JsonArray(Class("c-rate", "named a case: one format")), new JsonArray())))
            .On("route", (FlowStepRun _) => Answer(new JsonObject
            {
                ["rework"] = new JsonArray(),
                ["homeAudit"] = new JsonArray(),
                ["reopened"] = new JsonArray(new JsonObject { ["class"] = "c-rate", ["rounds"] = 2 }),
            }))
            .On("reclosing", (FlowStepRun _) => Answer(Checked(
                new JsonArray(Closed("c-rate", "the rate holds over every format"), Class("c-frame", "the frame's size is decided once")),
                new JsonArray(new JsonObject { ["class"] = "c-rate", ["path"] = "src/Rates/Home.cs", ["touches"] = 6 }))));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(
            "records: [{\"class\":\"c-rate\",\"claim\":\"the rate holds over every format\",\"sites\":[{\"path\":\"src/Old.cs\",\"after\":\"reads-home\"},{\"path\":\"docs/old.md\",\"after\":\"deleted\"}],"
                + "\"universe\":{\"axes\":[],\"cellsPinned\":3,\"cellsArmed\":0},\"neighbours\":[{\"cell\":\"md\",\"result\":\"unmeasured\",\"reason\":\"no reader\"}]},"
                + "{\"class\":\"c-frame\",\"claim\":\"the frame's size is decided once\"}]\n"
                + "claims: 'c-rate': the rate holds over every format; 'c-frame': the frame's size is decided once\n"
                + "reopened: 'c-rate' reopened in 2 round(s)\n"
                + "hotspots: 'c-rate' home 'src/Rates/Home.cs' touched 6 times\n"
                + "counts: 'items[0]': 1 review round(s), 0 home audit(s), classes 'c-rate' (1 site(s) consolidated, 1 deleted, 3 cell(s) pinned, "
                + "0 neighbour(s) measured, 1 unmeasured, sent back 2 time(s)), 'c-frame' (0 site(s) consolidated, 0 deleted, 0 cell(s) pinned, "
                + "0 neighbour(s) measured, 0 unmeasured, sent back 0 time(s))",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);

        // A run whose items no check judged says none of each.
        var none = TestAdvice.Coordinator(
            definition,
            new FakeRunner().On("audit", (FlowStepRun _) => Answer(new JsonObject { ["items"] = new JsonArray(Item("b")), ["closure"] = new JsonArray() })),
            new RunnerFacts(),
            new JumpingClock());

        _ = await none.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal("records: none\nclaims: none\nreopened: none\nhotspots: none\ncounts: none", none.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>The issues a run owes its next round are their file's too: a resume by another engine restores them, and the run's words say what became of each.</summary>
    [Fact]
    public async Task TheIssuesARunOwesItsNextRound_AreRestoredAtAResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: later
                type: orient
                dependsOn: [think]
              - name: tell
                type: pause
                dependsOn: [later]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var answer = (JsonObject)Course("next", "a broken test").Output!.DeepClone();
        answer["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer));
        first.Hold("later");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        FlowResumeState taken;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            coordinator.RequestPause("interrupt", all: true);
            var end = await session.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            var owed = store.ReadNextRound(layout);

            Assert.NotNull(owed);
            Assert.Equal(("nx-1", "a broken test", "src/Parser.cs"), (owed.Issues[0].Id, owed.Issues[0].Title, owed.Issues[0].Files[0]));

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            var done = await resumed.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, done.Status);

            var asked = resumed.OpenQuestions.Single(question => question.Kind == "pause");
            Assert.True(
                asked.Problem == "what was there before: nx-1: next round - a broken test (src/Parser.cs)",
                asked.Problem);
        }
    }

    /// <summary>
    /// A resume rebuilds the run's tally in the order its issues were taken - the order their triages ended, whatever
    /// each answered and in whatever order they were raised - so {run.preExisting} reads after the resume as it read
    /// before it: never the listed issues first, then the ones owed the next round, then the rest.
    /// </summary>
    [Fact]
    public async Task AResume_RebuildsTheTally_InTheOrderItsIssuesWereTaken()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 3
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: later
                type: orient
                dependsOn: [think]
              - name: tell
                type: pause
                dependsOn: [later]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var owing = (JsonObject)Course("next", "a slow build").Output!.DeepClone();
        owing["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
        var answers = new Dictionary<string, FlowStepResult>(StringComparer.Ordinal)
        {
            ["a broken test"] = Course("list", "a broken test"),
            ["a slow build"] = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: owing),
            ["a hole"] = Course("unproven", "a hole"),
        };
        var gates = answers.Keys.ToDictionary(title => title, _ => new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously), StringComparer.Ordinal);
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a slow build"), Issue("a hole")]))
            .OnAsync("triage", run => gates[run.Issue!.Title].Task);
        first.Hold("later");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        FlowResumeState taken;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records, snapshot => snapshot.Steps.Count(step => step.Step == "triage" && step.State == FlowInstanceState.Running) == 3);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);
            await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), cancel);

            // The triages end the other way round from how they were raised: the last raised first.
            foreach (var (title, ended) in new[] { ("a hole", 1), ("a slow build", 2), ("a broken test", 3) })
            {
                _ = gates[title].TrySetResult(answers[title]);
                await watched.Until(snapshot => snapshot.Steps.Count(step => step.Step == "triage" && step.State == FlowInstanceState.Done) == ended).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            }

            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), cancel)).Status);

            taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);
        }

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.RunAsync(cancel)).Status);

            Assert.Equal(
                "what was there before: triage+3: unproven - a hole (src/Parser.cs); nx-1: next round - a slow build (src/Parser.cs); pe-1: listed - a broken test (src/Parser.cs)",
                resumed.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }
    }

    /// <summary>
    /// An issue the run owes its next round is given to a reader as the schema that types <c>run.nextRound</c> says it
    /// is - each member that schema names, in order, every one present and of its type - for both are made from the one
    /// list of the value's members; what settled it is the run's file's, never the value's.
    /// </summary>
    [Fact]
    public void AnIssueOwed_IsGivenAsTheSchemaTypingRunNextRoundSays()
    {
        var issue = new FlowNextIssue("nx-1", "a broken test", "what it is", ["src/Parser.cs"], ["src/Parser.cs", "src/Lexer.cs"], "the parser", ["its cells"], "triage", DateTimeOffset.UnixEpoch) { SettledBy = "rounds#2.items[0]" };
        var schema = FlowNextIssue.ValueSchema();

        Assert.Empty(DssHarness.Core.Schemas.JsonSchemaSubset.SubsetProblems(schema));
        Assert.Empty(DssHarness.Core.Schemas.JsonSchemaSubset.Problems(schema, issue.Value()));
        Assert.Equal(
            """{"id":"nx-1","title":"a broken test","description":"what it is","where":["src/Parser.cs"],"files":["src/Parser.cs","src/Lexer.cs"],"build":"the parser","measureFirst":["its cells"]}""",
            issue.Value().ToJsonString());
        Assert.Equal(
            ["id", "title", "description", "where", "files", "build", "measureFirst"],
            [.. ((JsonArray)schema["required"]!).Select(member => member!.GetValue<string>())]);
        Assert.Equal(
            ["id", "title", "description", "where", "files", "build", "measureFirst"],
            [.. ((JsonObject)schema["properties"]!).Select(member => member.Key)]);
    }

    /// <summary>
    /// An issue the run owes its next round is owed still where the engine stopped after the triage's end was written
    /// and before the run's file of the issues was: the resume reads it from the triage's own recorded answer, the run's
    /// words say it, and the file holds it again.
    /// </summary>
    [Fact]
    public async Task AnIssueOwedTheNextRound_IsOwedStill_WhereTheEngineStoppedBeforeItsFileWasWritten()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: later
                type: orient
                dependsOn: [think]
              - name: tell
                type: pause
                dependsOn: [later]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var answer = (JsonObject)Course("next", "a broken test").Output!.DeepClone();
        answer["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer));
        first.Hold("later");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).Status);
        }

        // The engine stopped where the triage's end was written and the run's file of the issues was not: the file holds
        // what the session's start wrote, no issue.
        store.WriteNextRound(layout, new FlowNextRoundFile(1, "r1", clock.GetUtcNow(), []));
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.RunAsync(TestContext.Current.CancellationToken)).Status);

            Assert.Equal("what was there before: nx-1: next round - a broken test (src/Parser.cs)", resumed.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        var owed = Assert.Single(store.ReadNextRound(layout)!.Issues);
        Assert.Equal(("nx-1", "a broken test", "triage", (string?)null), (owed.Id, owed.Title, owed.FoundBy, owed.SettledBy));
    }

    /// <summary>
    /// An issue the run owes its next round is held to by the check that opens a round alone - a validate-plan beside
    /// the forEach that expands from it, in an iteration of a repeat - and never by another check, whose items are no
    /// round's; it is settled by the work item that names it in settles once that item ended done with a commit of its
    /// own made, whether the run takes plan updates or not: an item that ended done with nothing committed - as one a
    /// person skipped does - settles nothing, and the next round holds the issue again. The run's file says which item
    /// settled it and the run's words say it was fixed; and where the engine stopped after the item's end was written
    /// and before the file took the settling, the resume settles it again from the item's own records.
    /// </summary>
    [Fact]
    public async Task AnIssueOwedTheNextRound_IsHeldByTheRoundsCheckAlone_AndSettledByAnItemWhoseWorkLanded()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: side-check
                type: validate-plan
                items: 'think.items'
                dependsOn: [think]
              - name: rounds
                dependsOn: [think]
                repeat:
                  until: 'empty(run.nextRound)'
                  maxIterations: 3
                steps:
                  - name: plan
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                  - name: item-check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: items
                    forEach: 'item-check.items'
                    dependsOn: [item-check]
                    steps:
                      - name: checkpoint
                        type: commit
                        message: checkpoint
              - name: later
                type: orient
                dependsOn: [rounds, side-check]
              - name: tell
                type: pause
                dependsOn: [later]
                question: 'what was there before: {run.preExisting}'
                options: [ok, no]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var answer = (JsonObject)Course("next", "a broken test").Output!.DeepClone();
        answer["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
        var later = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        JsonNode Settling() => new JsonArray(new JsonObject { ["name"] = "fix-the-parser", ["settles"] = "nx-1" });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var given = new Dictionary<string, string?>(StringComparer.Ordinal);

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));

            // Every check, the rounds' and the other, starts once the issue is owed; each says what it was given.
            FlowStepResult Checked(FlowStepRun run, JsonNode items)
            {
                lock (given)
                {
                    given[run.Instance] = run.Read is { } read && read.TryGetValue("next", out var next) ? next.ToNode()?.ToJsonString() : null;
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = items });
            }

            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }, preExisting: [Issue("a broken test")]))
                .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer))
                .OnAsync("side-check", async run =>
                {
                    await watched.Seen;
                    return Checked(run, new JsonArray());
                })
                .OnAsync("plan", async run =>
                {
                    await watched.Seen;
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = Settling() });
                })
                .On("item-check", run => Checked(run, Settling()))

                // The first round's item lands nothing - its commit took no path - and the second's lands its fix.
                .On("checkpoint", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["committed"] = run.Instance.StartsWith("rounds#2.", StringComparison.Ordinal),
                    ["sha"] = run.Instance.StartsWith("rounds#2.", StringComparison.Ordinal) ? "0123456789abcdef0123456789abcdef01234567" : null,
                    ["paths"] = new JsonArray(),
                    ["ignored"] = new JsonArray(),
                }))

                // The step after the rounds holds the run until the test pauses it.
                .OnAsync("later", _ =>
                {
                    later.TrySetResult();
                    return new TaskCompletionSource<FlowStepResult>().Task;
                });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await later.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).Status);

            var owed = """[{"id":"nx-1","title":"a broken test","description":"what it is","where":["src/Parser.cs"],"files":["src/Parser.cs"],"build":"","measureFirst":[]}]""";

            Assert.Equal(
                new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["side-check"] = null,
                    ["rounds#1.item-check"] = owed,
                    ["rounds#2.item-check"] = owed,
                },
                given);
            Assert.DoesNotContain(runner.Started, started => started.Instance.StartsWith("rounds#3.", StringComparison.Ordinal));
        }

        Assert.Equal("rounds#2.items[0]", Assert.Single(store.ReadNextRound(layout)!.Issues).SettledBy);

        // The engine stopped where the item's end was written and the run's file of the issues was not.
        var file = store.ReadNextRound(layout)!;
        store.WriteNextRound(layout, file with { Issues = [.. file.Issues.Select(issue => issue with { SettledBy = null })] });
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)).Status);

            Assert.Equal("what was there before: nx-1: fixed in a later round - a broken test (src/Parser.cs)", resumed.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        Assert.Equal("rounds#2.items[0]", Assert.Single(store.ReadNextRound(layout)!.Issues).SettledBy);
    }

    /// <summary>
    /// An issue the run owes its next round is held to by every check whose list that round opens with, and so within the
    /// step that gives the list: the plan's check, while the round its plan opens is the first - and the plan step's own
    /// answer, held to the same check where the step starts - and the round's own check, through the self-audit's answer
    /// in the iteration before. An issue a triage of what the planner met sent to the next round after the plan step
    /// began is refused by the plan's check, and the planner's next plan, told it within its own conversation, settles
    /// it, so the round's check passes as it opens and raises no plan update; one sent there while the round builds is
    /// told to the self-audit within its step, whose items then settle it. Every check is the real one, so a plan check
    /// that took an unsettled plan would have the round's check raise an update, sent back through the planning (live,
    /// 2026-11-26).
    /// </summary>
    [Fact]
    public async Task AnIssueOwedARound_IsHeldWithinTheStepThatGivesItsItems_ThePlansCheckHoldingItAsTheRoundsDoes()
    {
        var harness = new HarnessFactory();
        using var repository = new TempDirectory();
        repository.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(repository.Path, TestContext.Current.CancellationToken);
        await harness.CommitAllAsync(repository.Path, "initial", TestContext.Current.CancellationToken);

        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                repeat:
                  until: 'check.ok'
                  maxIterations: 2
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    resume: plan
                    prompt: plan.md
                    outputs: plan.json
                    onPreExisting: triage
                  - name: survey
                    type: reason
                    agent: surveyor
                    prompt: survey.md
                    outputs: out.json
                    dependsOn: [plan]
                  - name: check
                    type: validate-plan
                    items: 'plan.latest.items'
                    scope: 'plan.latest.scope'
                    dependsOn: [survey]
                  - name: plan-update
                    type: reason
                    agent: planner
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
              - name: rounds
                dependsOn: [planning]
                repeat:
                  until: 'audit.clean && empty(run.nextRound)'
                  maxIterations: 2
                steps:
                  - name: item-check
                    type: validate-plan
                    items: 'previous.audit.items ?? planning.plan.latest.items'
                  - name: items
                    dependsOn: [item-check]
                    forEach: 'item-check.items'
                    steps:
                      - name: build
                        type: reason
                        agent: builder
                        prompt: build.md
                        outputs: out.json
                        onPreExisting: triage
                      - name: rebuild
                        type: reason
                        agent: builder
                        prompt: rebuild.md
                        outputs: out.json
                      - name: undo
                        type: reason
                        agent: builder
                        prompt: undo.md
                        outputs: out.json
                      - name: checkpoint
                        type: commit
                        message: checkpoint
                        dependsOn: [build]
                  - name: gate
                    type: reason
                    agent: surveyor
                    prompt: survey.md
                    outputs: out.json
                    dependsOn: [items]
                  - name: audit
                    type: reason
                    agent: auditor
                    prompt: audit.md
                    outputs: audit.json
                    dependsOn: [gate]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.plan-update", "check", "planning.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.undo", null),
        };
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var place = new FlowRunPlace(repository.Path, "r1", null, definition);
        var clock = new ManualClock();
        var check = new PlanCheckRunner(harness.ContextLoader, harness.Platform, new PlanValidator(harness.FileSystem, harness.PathBudget, harness.Platform));
        static JsonObject Settling(string name, string issue)
        {
            var item = WorkItem(name);
            item["settles"] = issue;
            return item;
        }

        static JsonObject Sized(string title)
        {
            var answer = (JsonObject)Course("next", title).Output!.DeepClone();
            answer["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
            return answer;
        }

        var checks = new List<string>();
        var told = new List<string>();

        using var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var watched = new Watched(records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));

        // Each check is the real one, run where the run's repository is; each says what it found.
        async Task<FlowStepResult> Checked(FlowStepRun run)
        {
            var result = await check.RunAsync(run with { Place = place }, TestContext.Current.CancellationToken);
            var output = result.Output!;

            lock (checks)
            {
                checks.Add($"{run.Instance} {(bool)output["ok"]!} [{string.Join("; ", output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()))}] {string.Join(",", output["items"]!.AsArray().Select(FlowWorkItems.NameOf))}");
            }

            return result;
        }

        // A reason step's answers as every client's gate reads them: each held to the checks the step was handed where it
        // started, by their own runner, what they find sent back - kept - until an answer holds; each problem it was told
        // said with the step, an answer that held as the step and nothing.
        async Task<JsonObject> Held(FlowStepRun run, params JsonObject[] answers)
        {
            foreach (var answer in answers)
            {
                var found = new List<string>();

                foreach (var judged in run.AnswerChecks)
                {
                    found.AddRange(await check.AnswerProblemsAsync(judged.Run with { Read = judged.ReadOf(answer) }, TestContext.Current.CancellationToken));
                }

                lock (told)
                {
                    told.Add($"{run.Instance} [{string.Join("; ", found)}]");
                }

                if (found.Count == 0)
                {
                    return answer;
                }
            }

            return answers[^1];
        }

        static JsonObject Plan(params JsonNode[] items) => new() { ["items"] = new JsonArray(items), ["scope"] = new JsonArray() };

        var runner = new FakeRunner()
            // The first plan meets an issue that was there before the run; the second, told the issue the check found
            // unsettled, settles it - within its own conversation, the plan step's answer held to the plan's check.
            .OnAsync("plan", async run => run.Instance == "planning#1.plan"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: await Held(run, Plan(WorkItem("one"))), preExisting: [Issue("a broken test")])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: await Held(run, Plan(WorkItem("one")), Plan(Settling("fix-the-parser", "nx-1"), WorkItem("one")))))
            .On("triage", (FlowStepRun run) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Sized(run.Issue!.Title)))

            // The step before the plan's check waits until the triage has sent the issue to the next round, so the plan's
            // first check starts owing it, and the plan step after it starts owing it too.
            .OnAsync("survey", async _ =>
            {
                await watched.Seen;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", Checked)
            .OnAsync("item-check", Checked)

            // The item that settles the parser's defect meets another, sent to the next round while the round builds.
            .On("build", (FlowStepRun run) => run.Instance == "rounds#1.items[0].build"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a slow build")])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))

            // Each item's work lands; the step before the self-audit waits until the second issue is owed, so the
            // self-audit starts owing it.
            .On("checkpoint", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["committed"] = true,
                ["sha"] = "0123456789abcdef0123456789abcdef01234567",
                ["paths"] = new JsonArray(),
                ["ignored"] = new JsonArray(),
            }))
            .OnAsync("gate", async _ =>
            {
                await watched.Until(snapshot => snapshot.Steps.Count(step => step.Step == "triage" && step.State == FlowInstanceState.Done) == 2);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })

            // The first round's self-audit leaves the second issue unsettled, is told so within its own step, and
            // answers with the item that settles it; the second round's finds nothing.
            .OnAsync("audit", async run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: run.Instance == "rounds#1.audit"
                ? await Held(
                    run,
                    new JsonObject { ["clean"] = false, ["items"] = new JsonArray(WorkItem("speed-up")) },
                    new JsonObject { ["clean"] = false, ["items"] = new JsonArray(WorkItem("speed-up"), Settling("settle-the-build", "nx-2")) })
                : await Held(run, new JsonObject { ["clean"] = true, ["items"] = new JsonArray() })));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "fix the tool" }, records: watched, place: place, updates: () => store.ReadFlowUpdates(layout));

        // Nothing in the run asks a person: each session goes on until the run is done or one is asked.
        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        for (var sessions = 1; end.Status != FlowRunStatus.Done && coordinator.OpenQuestions.Count == 0 && sessions < 5; sessions++)
        {
            end = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }

        Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", coordinator.OpenQuestions.Select(asked => $"{asked.Kind}: {asked.Problem}"))} | checks: {string.Join(" / ", checks)} | told: {string.Join(" / ", told)}");

        // The plan's check refused the plan that left the first issue unsettled; the second plan settled it, and every
        // check after passed, each round opening with the settling item first.
        Assert.Equal(
            [
                "planning#1.check False [the issue 'nx-1' (a broken test) is owed the next round, and no work item settles it] one",
                "planning#2.check True [] fix-the-parser,one",
                "rounds#1.item-check True [] fix-the-parser,one",
                "rounds#2.item-check True [] settle-the-build,speed-up",
            ],
            checks);

        // Each step that gave a round's items was told, within its own step, what the owed issues asked of its answer.
        Assert.Equal(
            [
                "planning#1.plan []",
                "planning#2.plan [the issue 'nx-1' (a broken test) is owed the next round, and no work item settles it]",
                "planning#2.plan []",
                "rounds#1.audit [the issue 'nx-2' (a slow build) is owed the next round, and no work item settles it]",
                "rounds#1.audit []",
                "rounds#2.audit []",
            ],
            told);

        // No check that opens a round found an issue unsettled, so none raised a plan update.
        Assert.Empty(store.ReadFlowUpdates(layout)?.Updates ?? []);

        // Each issue was settled by the item of the round it was owed, once its work landed.
        Assert.Equal(
            [("nx-1", "a broken test", "rounds#1.items[0]"), ("nx-2", "a slow build", "rounds#2.items[0]")],
            store.ReadNextRound(layout)!.Issues.Select(issue => (issue.Id, issue.Title, issue.SettledBy)));
    }

    /// <summary>
    /// A run whose reporter a redirect it owes is to reset as the reporter's fix ends: <c>report</c> reports an issue that
    /// stops it, which the recovery fixes; <c>fix</c>, raised in <c>work</c> by its check's failure, sends the run back to
    /// <c>make</c> - which <c>report</c> depends on, and whose agent is still open, so the redirect asks before it goes;
    /// and <c>back</c>, raised by <c>watch</c>'s failure, sends the run back to <c>work</c>, leaving <c>fix</c> - a
    /// redirect that waits while <c>long</c> runs in <c>work</c>.
    /// </summary>
    private const string ARedirectOwedOverTheReporter = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: mend
              type: orient
        steps:
          - name: make
            steps:
              - name: worker
                type: create-agent
                agent: maker
          - name: work
            dependsOn: [make]
            steps:
              - name: check
                type: orient
              - name: long
                type: orient
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: make
          - name: report
            type: reason
            prompt: report.md
            outputs: report.json
            dependsOn: [make]
            onPreExisting: triage
          - name: watch
            type: orient
            dependsOn: [make]
          - name: back
            type: orient
            on: {step: watch, outcome: failure}
            then: work
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
        """;

    /// <summary>The runner of <see cref="ARedirectOwedOverTheReporter"/>: the first check fails, and the first report reports an issue that stops it, which its triage sends to fix.</summary>
    private static FakeRunner OverTheReporter()
        => new FakeRunner()
            .On("check", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("report", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));

    /// <summary>
    /// A reporter a redirect the run owes is to reset is sent back by its fix all the same, the rerun waiting behind that
    /// redirect: where the redirect is given up by <c>stay</c> while the session goes on, the rerun is made in that
    /// session, and the reporter runs again once - never left as it ended for a redirect that never came, until a session
    /// that may never begin. The order is the test's: fix is held until the test lets it end, the mend until fix's
    /// redirect is owed asking, so the fix's rerun is decided behind it, and long until the stay is taken, so the session
    /// goes on over the answer. Each wait ends with the session whose work the test counts, never by a clock.
    /// </summary>
    [Fact]
    public async Task AReporterARedirectGivenUpByStayWasToReset_RunsAgainByItsFix()
    {
        var definition = Parse(ARedirectOwedOverTheReporter);
        var runner = OverTheReporter();
        runner.Hold("long");
        runner.Hold("fix");
        runner.Hold("mend");
        var watched = new Watched(null, run => run.Redirects?.Any(redirect => redirect is { Handler: "work.fix", Question: not null }) == true);
        var cancel = TestContext.Current.CancellationToken;
        using var counting = new SessionSteps(runner, cancel);
        var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: watched);

        // The worker, the check that fails, long, the report of the issue, watch, fix, the issue's triage, the mend, and
        // the report again.
        counting.WorkIs(9);
        var session = coordinator.RunAsync(counting.Token);

        // fix ends: its redirect back to make would leave the worker open, and asks. Then the mend ends with that redirect
        // owed: the fix sends the report back all the same, its rerun queued behind it.
        _ = runner.Release("fix");
        await watched.Seen.WaitAsync(counting.Token);
        _ = runner.Release("mend");
        await watched.Until(run => run.Steps.Any(step => step is { Instance: "recover", State: FlowInstanceState.Done })).WaitAsync(counting.Token);

        // The redirect is given up while long still runs: the rerun is made, and the report runs again in this session.
        var asked = watched.Last!.Redirects!.Single(redirect => redirect.Handler == "work.fix").Question!;
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAnswerAsync(asked, "stay").WaitAsync(counting.Token)).How);
        _ = runner.Release("long");
        _ = await counting.Ended(session);

        Assert.Equal(
            ["make.worker", "recover.mend", "report", "report+2", "triage", "watch", "work.check", "work.fix", "work.long"],
            runner.Started.Select(started => started.Instance).Order(StringComparer.Ordinal));
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal("recover", coordinator.Instances["report"].LeftBy);
        Assert.Null(coordinator.Instances["make"].LeftBy);
    }

    /// <summary>
    /// A reporter a redirect the run owes is to reset is sent back by its fix all the same, the rerun waiting behind that
    /// redirect: where the redirect is dropped with the handler that decided it - an earlier redirect leaves that handler -
    /// the rerun is made, and the reporter runs again once. The order is the test's: each of back, fix, the mend and long
    /// is held until the test lets it end, the next let go only once the records hold what the one before decided. Each
    /// wait ends with the session whose work the test counts, never by a clock.
    /// </summary>
    [Fact]
    public async Task AReporterARedirectDroppedWithItsHandlerWasToReset_RunsAgainByItsFix()
    {
        var definition = Parse(ARedirectOwedOverTheReporter);
        var runner = OverTheReporter()
            .On("watch", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        runner.Hold("long");
        runner.Hold("back");
        runner.Hold("fix");
        runner.Hold("mend");
        var watched = new Watched(null, run => run.Steps.Count(step => step is { Instance: "work.fix" or "work.long" or "back", State: FlowInstanceState.Running }) == 3);
        var cancel = TestContext.Current.CancellationToken;
        using var counting = new SessionSteps(runner, cancel);
        var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock(), records: watched);

        // The worker, the check that fails, long, the report of the issue, watch that fails, back, fix, the issue's triage
        // and the mend; then, once back's redirect leaves work, its check and long again, and the report again.
        counting.WorkIs(12);
        var session = coordinator.RunAsync(counting.Token);
        await watched.Seen.WaitAsync(counting.Token);

        // back ends while fix and long run in work: its redirect back to work waits for them.
        _ = runner.Release("back");
        await watched.Until(run => run.Redirects?.Any(redirect => redirect.Handler == "back") == true).WaitAsync(counting.Token);

        // fix ends: its redirect back to make would leave the worker open, and asks, behind back's.
        _ = runner.Release("fix");
        await watched.Until(run => run.Redirects?.Any(redirect => redirect is { Handler: "work.fix", Question: not null }) == true).WaitAsync(counting.Token);

        // The mend ends with both owed: the fix sends the report back all the same, its rerun queued behind them.
        _ = runner.Release("mend");
        await watched.Until(run => run.Steps.Any(step => step is { Instance: "recover", State: FlowInstanceState.Done })).WaitAsync(counting.Token);

        // long ends: back's redirect leaves work and fix with it, dropping fix's redirect and its question; the rerun goes.
        _ = runner.Release("long");
        _ = await counting.Ended(session);

        Assert.Equal(
            ["back", "make.worker", "recover.mend", "report", "report+2", "triage", "watch", "work+2.check", "work+2.long", "work.check", "work.fix", "work.long"],
            runner.Started.Select(started => started.Instance).Order(StringComparer.Ordinal));
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(("back", "recover"), (coordinator.Instances["work"].LeftBy, coordinator.Instances["report"].LeftBy));
        Assert.Null(coordinator.Instances["make"].LeftBy);
    }

    /// <summary>
    /// The rerun of a reporter a visit of the recovery decided is a fact of that visit's own record, written in the same
    /// write as the decision: the redirect that would send the reporter of a blocking issue back - and what depends on it,
    /// a group that made an agent still open - asks, the answer stay gives it up, and the session that takes the run up
    /// from the records decides it no more - no second question, no reset - where a rerun read again from what the redirect
    /// left would be decided again at every session's start, and asked again for ever.
    /// </summary>
    [Fact]
    public async Task AReportersRerunGivenUpByStay_IsDecidedOnce_ASessionThatTakesTheRunUpAsksNoMore()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: round
                dependsOn: [think]
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        runner.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            // The fix ends once the group that depends on the reporter has made its agent and ended: the redirect would
            // leave that agent open, and asks.
            var watched = new Watched(records, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done }));
            _ = watched.Seen.ContinueWith(_ => runner.Release("mend"), TaskScheduler.Default);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);

            var paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("openAgents", "recover"), (asked.Kind, asked.Instance));
            Assert.True(coordinator.TryAnswer(asked.Id, "stay", out var problem), problem);
        }

        var again = new FakeRunner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));
            var end = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", resumed.OpenQuestions.Select(question => $"{question.Kind}: {question.Problem}"))}");
            Assert.Empty(again.Started);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "round+2");
            Assert.Null(resumed.Instances["think"].LeftBy);
        }

        // One question asked over the whole run, by whichever session would have asked it.
        Assert.Single(store.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents");
    }

    /// <summary>
    /// A visit of the recovery an older build recorded, which fixed an issue that stops its reporter, keeps no list of what
    /// it sent the run back to - that build sent the reporter back as the visit ended, in the write after its done record,
    /// and never again at a resume - so the rerun is read from what that redirect left: the process ended between the two
    /// writes, the reporter neither left nor reset by a redirect owed, and no question asked of the agents the redirect would
    /// leave open, leaves it undecided, and the resume sends the run back to the reporter, once, what depends on it after -
    /// never the reporter of a fixed issue left as the issue stopped it.
    /// </summary>
    [Fact]
    public async Task AnOlderBuildsFixThatEndedDoneBeforeItsReportersRedirect_SendsTheRunBackToTheReporter_AtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: after
                type: orient
                dependsOn: [think]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            // The process ends at the write of the fix's done record, before the redirect back to the reporter.
            var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "recover" && to == nameof(FlowInstanceState.Done));
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.True(crashing.Ended);
        }

        // The records as the older build left them: the visit's record keeps no list of reruns.
        var flow = store.ReadFlow(layout)!;
        store.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step with { Reruns = null })] });
        RewriteRecord(store, layout, flow, "recover", record => record with { Reruns = null });
        Assert.True(flow.Redirects is null or []);
        Assert.Null(flow.Steps.Single(step => step.Instance == "think").LeftBy);

        var again = new FakeRunner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));
            var end = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["think+2", "after+2"], again.Started.Select(started => started.Instance));
            Assert.Equal("recover", resumed.Instances["think"].LeftBy);
        }

        Assert.Equal(["think"], store.ReadStepRecord(RecordOf(layout, flow, "recover"))!.Reruns);
    }

    /// <summary>
    /// A reporter's rerun a visit of the recovery an older build recorded gave up by <c>stay</c> is decided, though that
    /// build sent the reporter back as the visit ended, while another issue the reporter reported was still to be triaged,
    /// and its record keeps no list of reruns: the question it asked of the agents it would leave open says so. So when that
    /// other issue's triage ends, settling the last issue that stops the reporter, the question is not asked again and
    /// nothing is reset - the run ends as the stay left it.
    /// </summary>
    [Fact]
    public async Task AnOlderBuildsReporterRerunGivenUpByStay_IsNotAskedAgain_WhenAnotherTriageOfTheReporterEnds()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: round
                dependsOn: [think]
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        runner.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            // The fix ends once the group that depends on the reporter has made its agent and ended: the redirect would
            // leave that agent open, and asks; the answer stay gives it up.
            var watched = new Watched(records, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done }));
            _ = watched.Seen.ContinueWith(_ => runner.Release("mend"), TaskScheduler.Default);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);

            var paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("openAgents", "recover"), (asked.Kind, asked.Instance));
            Assert.True(coordinator.TryAnswer(asked.Id, "stay", out var problem), problem);
        }

        // The records as the older build left them: the visit's record keeps no list of reruns, and another issue that
        // stops the reporter is still owed its triage, which that build's redirect at the fix's end did not wait for.
        var flow = store.ReadFlow(layout)!;
        var other = Issue("a second hole in the parser", blocks: true);
        store.WriteFlow(layout, flow with
        {
            Steps = [.. flow.Steps.Select(step => step.Instance == "think" ? step with { IssuesOwed = [other] } : step with { Reruns = null })],
        });
        RewriteRecord(store, layout, flow, "recover", record => record with { Reruns = null });
        RewriteRecord(store, layout, flow, "think", record => record with { IssuesOwed = [other] });

        var again = new FakeRunner().On("triage", run => Course("list", run.Issue!.Title));

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));
            var end = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", resumed.OpenQuestions.Select(question => $"{question.Kind}: {question.Problem}"))}");
            Assert.Equal([("triage+2", "a second hole in the parser")], again.Started);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "round+2");
            Assert.Null(resumed.Instances["think"].LeftBy);
        }

        // One question asked over the whole run: the stay the older build was given stands.
        Assert.Single(store.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents");
    }

    /// <summary>
    /// A reporter's rerun a visit of the recovery an older build recorded decided asks of the agent it would leave open, and
    /// that build wrote the question before the redirect that names it: the process ended between the two leaves the fix
    /// done keeping no list of reruns, the question open naming it, and no redirect owed. The resume withdraws the question,
    /// which asks of nothing the run owes, and starts the visit's list, so the reporter's rerun reads as undecided - never as
    /// decided by the question it withdrew, the reporter left as the issue stopped it - and is decided again, asking anew.
    /// </summary>
    [Fact]
    public async Task AnOlderBuildsReporterRerunWhoseQuestionWasWrittenFirst_IsDecidedAgain_AtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: round
                dependsOn: [think]
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        runner.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            // The fix ends once the group that depends on the reporter has made its agent and ended: the redirect would
            // leave that agent open, and asks - and the process ends at the question's write, before the redirect's record.
            var crashing = new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Any(question => question.Kind == "openAgents"));
            var watched = new Watched(crashing, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done }));
            _ = watched.Seen.ContinueWith(_ => runner.Release("mend"), TaskScheduler.Default);
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched).RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.True(crashing.Ended);
        }

        // The records as the older build left them: the visit's record keeps no list of reruns, the question is open, and
        // no redirect is owed.
        var flow = store.ReadFlow(layout)!;
        store.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step with { Reruns = null })] });
        RewriteRecord(store, layout, flow, "recover", record => record with { Reruns = null });
        Assert.True(flow.Redirects is null or []);
        var first = Assert.Single(store.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents");
        Assert.Equal("open", first.State);

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));

            // The reporter's rerun is decided again: the redirect back to it asks anew, the question the process cut off
            // withdrawn.
            var paused = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(resumed.OpenQuestions);
            Assert.Equal(("openAgents", "recover"), (asked.Kind, asked.Instance));
            Assert.NotEqual(first.Id, asked.Id);
        }

        Assert.Equal(
            [(true, "withdrawn"), (false, "open")],
            store.ReadFlowQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => (question.Id == first.Id, question.State)));
        Assert.Equal<IEnumerable<string>>(["think"], store.ReadStepRecord(RecordOf(layout, flow, "recover"))!.Reruns!);
    }

    /// <summary>
    /// One visit of the recovery can owe two redirects that ask: it fixed an issue that stops one reporter and another
    /// joined to it that stops a second, and sending each reporter back would leave an agent open, so each asks - the
    /// first's question, then the second's, which the visit waits on. An answer to the first is carried out for that
    /// redirect - a <c>stay</c> gives it up, a <c>retry</c> asks again of the agent still open - and the visit still waits
    /// on the second's question, which no answer to the first ends. Where the process ended between the answer's write and
    /// the change it makes, the redirect's own record names that answered question, and the resume carries the answer out
    /// for that redirect - never through the one question the visit waits on, which is the second's, so the redirect is
    /// never made over the answer as if nobody had given one: after a stay nothing can run until the second's question is
    /// answered, so the resume is refused over it and a person's answer begins the session, and after a retry the resume
    /// asks again.
    /// </summary>
    /// <param name="answer">The answer given to the first redirect's question.</param>
    /// <param name="crashes">Whether the process ends at the answer's write, before the change it makes is recorded.</param>
    [Theory]
    [InlineData("stay", true)]
    [InlineData("retry", true)]
    [InlineData("stay", false)]
    [InlineData("retry", false)]
    public async Task AnAnswerToOneOfAVisitsTwoAskingRedirects_IsCarriedForThatRedirect_InTheSessionAndAtTheResume(string answer, bool crashes)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: desk
                type: create-agent
                agent: thinker
              - name: ponder
                type: reason
                agent: thinker
                in: desk
                dependsOn: [desk]
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: round
                dependsOn: [think]
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: other
                dependsOn: [ponder]
                steps:
                  - name: helper
                    type: create-agent
                    agent: helper
                  - name: verify
                    type: orient
                    dependsOn: [helper]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """) with { MaxOpenAgents = 4 };

        // The second reporter, in an agent's tree of its own, meets its issue once the first's is being triaged - that
        // triage asking, which holds nothing while it waits - and its triage joins it to that one; once answered, the first
        // triage sends its issue to fix, the join ended before: one visit fixes both, the join going with it, and settles
        // both at its end.
        var triaged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pondered = 0;
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("ponder", async _ =>
            {
                if (Interlocked.Increment(ref pondered) > 1)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                await triaged.Task;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a second hole in the parser", blocks: true)]);
            })
            .On("triage", run => run.Instance != "triage"
                ? Joins(run.Issue!.Title, "triage")
                : run.Answers.Count == 0
                    ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["answer", "decide", "abort"])
                    {
                        AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                    })
                    : Course("fix", run.Issue!.Title));
        runner.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;
        string first;
        string second;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            // The fix ends once both groups have made their agents and ended: each reporter's redirect would leave one
            // open, and asks, the first reporter's first. Where the process ends, it ends at the write of the answer.
            var crashing = new CrashingRecords(records, _ => false, picksQuestions: questions => crashes && questions.Any(question => question is { Kind: "openAgents", State: "answered" }));
            var watched = new Watched(crashing, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done })
                && run.Steps.Any(step => step is { Instance: "other", State: FlowInstanceState.Done }));
            _ = watched.Until(run => run.Steps.Any(step => step.Instance == "triage")).ContinueWith(_ => triaged.TrySetResult(), TaskScheduler.Default);
            _ = watched.Seen.ContinueWith(_ => runner.Release("mend"), TaskScheduler.Default);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);

            var paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            var ask = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("ask", "triage", FlowInstanceState.Done), (ask.Kind, ask.Instance, coordinator.Instances["triage+2"].State));
            Assert.True(coordinator.TryAnswer(ask.Id, "answer", "the parser's", out var refused), refused);

            paused = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            Assert.Equal([("openAgents", "recover"), ("openAgents", "recover")], coordinator.OpenQuestions.Select(asked => (asked.Kind, asked.Instance)));
            (first, second) = (coordinator.OpenQuestions[0].Id, coordinator.OpenQuestions[1].Id);
            Assert.Equal([("recover", "think", first), ("recover", "ponder", second)], watched.Last!.Redirects!.Select(redirect => (redirect.Handler, redirect.Steps[0], redirect.Question)));
            Assert.Equal(second, coordinator.Instances["recover"].WaitingQuestion);
            Assert.True(coordinator.TryAnswer(first, answer, out var problem), problem);
            Assert.Equal(crashes, crashing.Ended);

            // The visit waits on the second's question still - or, after a retry, on the one it asks again.
            Assert.Equal(answer == "stay" ? second : coordinator.OpenQuestions.Single(asked => asked.Id != second).Id, coordinator.Instances["recover"].WaitingQuestion);
        }

        if (crashes)
        {
            // On disk: the first question answered, the second open, and both redirects owed, each naming its own question.
            Assert.Equal(
                [(first, "answered"), (second, "open")],
                store.ReadFlowQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => (question.Id, question.State)));
            Assert.Equal([first, second], store.ReadFlow(layout)!.Redirects!.Select(redirect => redirect.Question!));
        }

        var rerun = new FakeRunner();

        if (answer == "stay")
        {
            // The stay given, nothing of the run can go on until the second's question is answered: the resume is refused
            // over it, having written nothing - and a person's answer to it begins the session that goes on.
            using (var refusedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var refusedResume = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: refusedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));
                var refused = await Assert.ThrowsAsync<HarnessException>(() => refusedResume.RunAsync(cancel));
                Assert.Equal(
                    (HarnessExit.Refused, "nothing of this run can run until the question of step 'recover' is answered; answer-orchestrator answers it"),
                    (refused.ExitCode, refused.Message));
                Assert.Equal([second], refusedResume.OpenQuestions.Select(asked => asked.Id));
            }

            using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var resumed = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));
                Assert.True(resumed.TryAnswer(second, "stay", out var problem), problem);
                var end = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

                // Neither reporter was sent back: each redirect was given up by its stay.
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                Assert.Empty(rerun.Started);
                Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "ponder+2" or "round+2" or "other+2");
            }

            Assert.True(store.ReadFlow(layout)!.Redirects is null or []);
            Assert.Equal(
                [(first, "answered"), (second, "answered")],
                store.ReadFlowQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => (question.Id, question.State)));
            return;
        }

        string again;

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition));
            var paused = await resumed.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(30), cancel);

            // Neither reporter was sent back: the first redirect asks again of the agent the retry found still open, and the
            // second waits on its own question.
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            Assert.Empty(rerun.Started);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "ponder+2" or "round+2" or "other+2");
            Assert.Equal(2, resumed.OpenQuestions.Count);
            Assert.Equal(second, resumed.OpenQuestions[0].Id);
            again = resumed.OpenQuestions[1].Id;
            Assert.NotEqual(first, again);
        }

        // The redirects the records owe now: the first's asking again, and the second's.
        Assert.Equal([("think", again), ("ponder", second)], store.ReadFlow(layout)!.Redirects!.Select(redirect => (redirect.Steps[0], redirect.Question!)));
    }

    /// <summary>The own record file of <paramref name="instance"/>, as <paramref name="flow"/> places it: in its agent's directory where it has one.</summary>
    private static string RecordOf(OrchestratorLayout layout, FlowFile flow, string instance)
        => Path.Combine(layout.InstanceDirectory(instance, flow.Steps.Single(step => step.Instance == instance).Agent), OrchestratorLayout.StepRecordFileName);

    /// <summary>Rewrites the own record of <paramref name="instance"/> as <paramref name="change"/> makes it: the record as another build left it.</summary>
    private static void RewriteRecord(OrchestrationStore store, OrchestratorLayout layout, FlowFile flow, string instance, Func<FlowStepRecord, FlowStepRecord> change)
    {
        var file = RecordOf(layout, flow, instance);
        store.WriteStepRecord(file, change(store.ReadStepRecord(file)!));
    }

    /// <summary>A work item of a plan, shaped as the real plan check reads one, owning paths of its own and reusing the repository's one file.</summary>
    private static JsonObject WorkItem(string name)
        => new()
        {
            ["name"] = name,
            ["title"] = $"The {name} item",
            ["instructions"] = $"Write the {name} item's code.",
            ["done"] = $"the {name} item ships",
            ["ownedPaths"] = new JsonArray($"src/{name}/**"),
            ["forbiddenPaths"] = new JsonArray(),
            ["reuses"] = new JsonArray(new JsonObject { ["path"] = "file.txt", ["what"] = "the content" }),
            ["creates"] = new JsonArray(),
            ["replaces"] = new JsonArray(),
            ["tests"] = new JsonArray("OneTests"),
            ["noTests"] = "",
            ["classes"] = new JsonArray(),
            ["noClass"] = $"the {name} item decides nothing: it adds a file",
        };
}
