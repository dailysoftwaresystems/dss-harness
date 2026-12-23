using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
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
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, with the issue it was raised for, where one did.</summary>
        public List<(string Instance, string? Issue)> Started { get; } = [];

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = (_, _) => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by how often it has run.</summary>
        public FakeRunner On(string step, Func<int, FlowStepResult> script)
        {
            var asked = 0;
            _scripts[step] = (_, _) => Task.FromResult(script(++asked));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by the issue its instance triages.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = (run, _) => Task.FromResult(script(run));
            return this;
        }

        public FakeRunner OnAsync(string step, Func<FlowStepRun, Task<FlowStepResult>> script)
            => OnAsync(step, (run, _) => script(run));

        /// <summary>
        /// Answers <paramref name="step"/> by its script, which sees the whole run and what tells its call has ended besides -
        /// by a stop, or its handoff's turn - so a hand the script is held on lets the call go then (<see cref="StepStarts"/>).
        /// </summary>
        public FakeRunner OnAsync(string step, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it.</summary>
        public void Hold(string step)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(_starts);
            _scripts[step] = (_, ended) => gate.Hand(ended);
            _gates[step] = gate;
        }

        /// <summary>Completes a held <paramref name="step"/> as passed.</summary>
        public bool Release(string step)
            => _gates[step].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        /// <summary>Completes a held <paramref name="step"/> with <paramref name="result"/>.</summary>
        public bool Release(string step, FlowStepResult result)
            => _gates[step].TrySetResult(result);

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            // What the runner keeps for its test, spelt as no step of what a row counts: the engine's own work is.
            Started.Add((DssHarness.Core.Work.Uncounted(() => run.Spelling), run.Issue?.Title));
            _starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            // A held step hears the stop, as a machine step's runner does: one a stop or a pause that says all cancels
            // ends there, and is not left to run out the stop's drain bound. A reason step's agent answers the handoff the
            // engine asks for, as a client does: its turn ends where it stands and the attempt ends handed off, never left
            // to run out the handoff's bound. However the call ends, a hand it was held on lets it go before it does.
            return await _starts.UnlessAsked(
                run.Telling?.Handoff,
                over => _scripts.GetValueOrDefault(run.Step.Name, (_, _) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))(run, over),
                _ => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true },
                cancellationToken);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>
    /// The run's records as a test watches them: each write passed on where the run keeps records, the last snapshot
    /// kept, and a signal once a snapshot holds what the test waits for - the one it was made with, and each it asks
    /// for later, as a wait the starts of the run's runner hold (<see cref="StepStarts.Written"/>).
    /// </summary>
    /// <param name="starts">The starts of the run's runner.</param>
    /// <param name="inner">The run's records; null where it keeps none.</param>
    /// <param name="waitsFor">What the snapshot the test waits for first holds.</param>
    private sealed class Watched(StepStarts starts, IFlowRecords? inner, Func<FlowSnapshot, bool> waitsFor) : RecordsOver(inner)
    {
        private readonly TaskCompletionSource<bool> _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<(Func<FlowSnapshot, bool> Holds, TaskCompletionSource<bool> Seen)> _later = [];
        private readonly Lock _gate = new();
        private FlowSnapshot? _last;

        /// <summary>Completes once a snapshot written holds what the test waits for: each read is a wait of its own, held by the starts of the run's runner (<see cref="StepStarts"/>).</summary>
        public RunWait<bool> Seen => starts.Until(_seen.Task, "no snapshot written held what the test watches for");

        /// <summary>
        /// Has the test do <paramref name="act"/> once a snapshot written holds what it waits for, in a flow of the test beside
        /// its own (<see cref="StepStarts.Beside"/>).
        /// </summary>
        /// <param name="act">What the test does then, such as opening a hand.</param>
        public void Once(Action act)
            => _ = starts.Beside(async () =>
            {
                await Seen;
                act();
            });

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
        /// <param name="holds">What the snapshot holds.</param>
        /// <param name="said">How the test's call spelt it.</param>
        public RunWait<bool> Until(Func<FlowSnapshot, bool> holds, [CallerArgumentExpression(nameof(holds))] string said = "")
        {
            var seen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_gate)
            {
                if (_last is { } last && holds(last))
                {
                    _ = seen.TrySetResult(true);
                }
                else
                {
                    _later.Add((holds, seen));
                }
            }

            return starts.Written(seen.Task, said);
        }

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            snapshot = snapshot.Said();

            if (waitsFor(snapshot))
            {
                _ = _seen.TrySetResult(true);
            }

            lock (_gate)
            {
                _last = snapshot;

                foreach (var met in _later.Where(wait => wait.Holds(snapshot)).ToList())
                {
                    _ = met.Seen.TrySetResult(true);
                    _ = _later.Remove(met);
                }
            }
        }
    }

    /// <summary>
    /// Records that keep each detail the run's changes say, with the instance it is said of - each write passed on to the
    /// run's own records, where it has them (<paramref name="inner"/>).
    /// </summary>
    /// <param name="inner">The run's records; null where it keeps none.</param>
    private sealed class Said(IFlowRecords? inner = null) : RecordsOver(inner)
    {
        public List<(string? Instance, string Detail)> Details { get; } = [];

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (detail is not null)
            {
                lock (Details)
                {
                    Details.Add((snapshot.Said(instance), detail));
                }
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>The run's records, each write passed on and then shown to the test on the loop's own thread, as it is made.</summary>
    /// <param name="inner">The run's records; null where it keeps none.</param>
    /// <param name="after">
    /// Shown each change - its kind, the instance it is of, by its whole spelling as a row names it (the run's records name
    /// it by its key), and the state it went to - once it is written.
    /// </param>
    private sealed class Acting(IFlowRecords? inner, Action<FlowChangeKind, string?, string?> after) : RecordsOver(inner)
    {
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            after(kind, snapshot.Said(instance), to);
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
    internal static FlowPreExistingReport Issue(string title, bool blocks = false)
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
    /// The part a triage's prompt ends with where a look of its may find an issue the run took before its own, whole: the
    /// same words in every run, however many issues it holds, sending it to search_issues and saying what its marks mean.
    /// </summary>
    private const string TriageLooks =
        "\n\n<pre-existing>\nThe issues that were there before this run which it took before yours are looked up with search_issues, each with its id, what became of it, its title and where it is - one taken after yours is not among them: it is triaged after yours, and names yours where it repeats it.\n\n"
        + "Where yours is one of these, the course is duplicate, and duplicates names its id: what that one's triage decides settles yours, and where it fixes it, a step yours stops runs again once that fix has ended - save one marked [fixed before yours was met]: its fix was done before yours was met, and where yours is that one, that fix did not hold, and the course is fix, never duplicate - the run fixes it again. One marked [worked around before yours was met] is still open, by a person's choice, and is no fix that failed: the course is duplicate, and what was decided stands - unless yours stops a step or is critical, where the answer says so and that one's long-term solution is built. One that is only listed was asked of nobody: where yours is that one, and blocks, is critical or is worth asking a person about, the course is fix, or ask where your task has you answer that, and duplicates names its id. "
        + "Where yours is another issue whose root cause is that of one marked [may join] - being triaged, being fixed or fixed - the course is join, and joins names that one's id: its fix is that issue's, which settles both; where that fix is done already, yours is given a fix of its own, told what that one did. Yours joins no other."
        + "\n</pre-existing>\n";

    /// <summary>The part a step that reports issues ends its prompt with where a look of its may find one, whole: the same words in every run.</summary>
    private const string ReporterLooks =
        "\n\n<pre-existing>\nThe issues that were there before this run which its steps have reported already are looked up with search_issues, each with its id, what became of it, its title and where it is. "
        + "Report none of these again under preExisting, however you would word it, unless it stops your own work: a step of the run holds each one already."
        + "\n</pre-existing>\n";

    /// <summary>The ids a look of a triage's finds, in its order: each line's, up to its colon.</summary>
    private static List<string> OfferedIds(IReadOnlyList<string> lines)
        => [.. lines.Select(line => line[..line.IndexOf(':', StringComparison.Ordinal)])];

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

    /// <summary>The runners a workflow names, in a repository that keeps issues.</summary>
    /// <param name="earlier">What earlier runs decided of their issues.</param>
    private sealed class KeepingIssues(params FlowEarlierIssue[] earlier) : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public IReadOnlyList<FlowEarlierIssue> EarlierIssues() => earlier;

        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;

        /// <inheritdoc/>
        public bool KeepsIssues => true;
    }

    /// <summary>A flow whose work goes on after the step that reports, and whose end takes the issues.</summary>
    private const string AsksAPerson = """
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
          - name: goes-on
            type: orient
            dependsOn: [think]
          - name: notes
            type: create-agent
            agent: scribe
            takesIssues: true
            dependsOn: [goes-on]
          - name: tell
            type: orient
            dependsOn: [notes]
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
          - name: plans
            type: reason
            prompt: plan.md
            outputs: plan.json
            raised: plan
            onPreExisting: triage
        """;

    /// <summary>The triage's answer that has a person asked about its issue.</summary>
    /// <param name="title">The issue.</param>
    /// <param name="workaround">Whether it gives a workaround beside the solution.</param>
    internal static FlowStepResult AsksAbout(string title, bool workaround = false)
    {
        var answer = Course("ask", title);
        answer.Output!["solution"] = "Parse each line once";
        answer.Output["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs", "src/Lines.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
        answer.Output["priority"] = "P2";
        answer.Output["days"] = 2.5;
        answer.Output["workaround"] = new JsonObject
        {
            ["does"] = workaround ? "Skip the second parse" : "",
            ["days"] = workaround ? 0.5 : 0,
            ["leaves"] = workaround ? "The last line is still dropped" : "",
        };
        answer.Output["blocks"] = false;
        answer.Output["critical"] = false;

        return answer;
    }

    /// <summary>The triage's answer that sends its issue to the run's next round.</summary>
    private static FlowStepResult OwesNext(string title)
    {
        var next = Course("next", title);
        next.Output!["size"] = new JsonObject { ["files"] = new JsonArray("src/Build.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };

        return next;
    }

    /// <summary>What a step that makes a plan answers.</summary>
    private static FlowStepResult APlan
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["title"] = "Parse each line once", ["days"] = 3, ["plan"] = "Read it.\nThen write it." });

    /// <summary>
    /// An older issue in no step's way and not critical is asked of a person in the triage's own words, with what the solution
    /// and the workaround cost and what the workaround leaves, and holds the run's end alone: the work after the step that met
    /// it goes on, and the step that takes the issues waits, saying so. Answered <c>fix</c>, the recovery builds the solution
    /// before that step starts, or the one the answer gives; <c>workaround</c>, the workaround, what it leaves handed to that
    /// step to file and listed as still open; <c>plan</c>, a plan is made before it, its file named on the question, and no
    /// fix; <c>ignore</c>, nothing is built, planned or handed to it, and the run's list says who ignored it - each the same
    /// where another session takes the run up between the question and its answer, and in what a session after the run's end
    /// says of the issue. Red where the triage ends before the answer, where the end does not wait for the fix or the plan,
    /// and where what a resume reads of the triage is still <c>ask</c>.
    /// </summary>
    /// <param name="answer">What the person answers.</param>
    /// <param name="text">What they give with it; null for none.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records before the answer, and as the plan is under way.</param>
    [Theory]
    [InlineData("fix", null, false)]
    [InlineData("fix", "Parse none", true)]
    [InlineData("workaround", null, false)]
    [InlineData("workaround", null, true)]
    [InlineData("plan", null, false)]
    [InlineData("plan", "Parse none", true)]
    [InlineData("ignore", null, false)]
    [InlineData("ignore", null, true)]
    public async Task AnOlderIssue_IsAskedOfAPerson_AndHoldsTheRunsEndAlone(string answer, string? text, bool resumed)
    {
        IReadOnlyList<FlowIssueToFile> handed = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => AsksAbout(run.Issue!.Title, workaround: true))
            .On("plans", APlan)
            .On("notes", (FlowStepRun run) =>
            {
                handed = run.ToFile;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["agent"] = run.Made!.Name,
                    ["filed"] = new JsonArray([.. handed.Select(issue => (JsonNode)new JsonObject { ["issue"] = issue.Issue, ["id"] = "D-A-HOLE" })]),
                });
            });
        var definition = Parse(AsksAPerson
            .Replace("  - name: tell\n    type: orient\n    dependsOn: [notes]\n", "  - name: tell\n    type: pause\n    dependsOn: [notes]\n    question: '{run.preExisting}'\n    options: [ok]\n", StringComparison.Ordinal));

        using var flow = new OverSessions(definition, runner, new KeepingIssues());

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var asked = Assert.Single(flow.Engine.OpenQuestions);
        Assert.Equal((FlowQuestions.OlderIssue, "triage"), (asked.Kind, asked.AskedBy(flow.Engine)));
        Assert.Equal(
            "An older problem was found beside this work. What should become of it?\n"
                + "What is wrong: a hole in the parser. what it is.\n"
                + "Where: src/Parser.cs. It was there before this run, and stops nothing of it.\n"
                + "Best long-term solution: Parse each line once. Estimate: 2.5 days of a person's work.\n"
                + "Size: 2 file(s) (src/Parser.cs, src/Lines.cs).\n"
                + "A quick win, which is a workaround and not a solution: Skip the second parse. Estimate: 0.5 days of a person's work. It leaves unsolved: The last line is still dropped.",
            asked.Problem);
        Assert.Equal(["fix", "workaround", "plan", "ignore", "abort", "idea"], asked.Held.Select(option => option.Answer));
        Assert.Equal([(2.5m, null), (0.5m, "The last line is still dropped")], asked.Held.Take(2).Select(option => (option.Days, option.Leaves)));
        Assert.Null(asked.Blocks);
        Assert.Equal([FlowWaits.IssuesDecided], flow.Flow.Steps.Single(step => step.Instance == "notes").WaitsOn);

        if (resumed)
        {
            flow.Resume();
        }

        _ = flow.Answer(FlowQuestions.OlderIssue, "triage", answer, text);
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        var triage = flow.Engine.Instances["triage"].Output!;
        Assert.Equal(answer == "workaround" ? "fix" : answer, triage["course"]!.GetValue<string>());
        Assert.Equal(
            answer switch { "fix" or "workaround" => ["recover.mend", "notes"], "plan" => ["plans", "notes"], _ => ["notes"] },
            runner.Started.Skip(3).Select(started => started.Instance));
        Assert.Equal(text ?? (answer == "workaround" ? "Skip the second parse" : "Parse each line once"), triage["solution"]!.GetValue<string>());

        var question = Assert.Single(flow.Questions, question => question.Kind == FlowQuestions.OlderIssue);

        if (answer == "plan")
        {
            var file = flow.Layout.FixPlanFile(question.Plan!);
            Assert.Equal(
                "# Parse each line once\n\nEstimate: 3 days of a person's work.\n\nRead it.\nThen write it.\n\n## What it answers\n\n" + asked.Problem + $"\n\nThe solution planned: {text ?? "Parse each line once"}\n",
                flow.TextOf(file));

            // Its path is given where a person looks: the status, in words and as its document, and what is left for them.
            Assert.Contains($"fix plan: {file}", flow.Status(json: false).Details!.Select(line => line.Trim()));
            Assert.Equal(
                file,
                JsonNode.Parse(flow.Status(json: true).Data[0])!["orchestrators"]![0]!["run"]!["questions"]!.AsArray().Single(said => said!["id"]!.GetValue<string>() == question.Id)!["plan"]!.GetValue<string>());
            Assert.Contains(
                $"the fix plan question {question.Id} was answered with is made, no code changed for it: {file}",
                FlowReports.LeftForAPerson(flow.Layout, flow.Flow, new FlowQuestionsFile(FlowFile.CurrentSchema, "r1", DateTimeOffset.UnixEpoch, [question]), FlowEngineState.NoEngine));
        }
        else
        {
            Assert.Null(question.Plan);
        }

        if (answer == "workaround")
        {
            var filed = Assert.Single(handed);
            Assert.Equal(("triage", "a hole in the parser", "Parse each line once", "P2"), (filed.Issue, filed.Title, filed.Solution, filed.Priority));
            Assert.Equal("what it is. A workaround was built, not a solution: Skip the second parse. It leaves unsolved: The last line is still dropped.", filed.Problem);
            Assert.Equal(["src/Parser.cs"], filed.Places);
        }
        else
        {
            Assert.Empty(handed);
        }

        Assert.Equal(
            answer switch
            {
                "fix" => [],
                "workaround" => [new PreExistingDecision("workaround", "a person", Leaves: "The last line is still dropped")],
                "plan" => [new PreExistingDecision("plan", "a person", Plan: question.Plan)],
                _ => [new PreExistingDecision("ignore", "a person")],
            },
            flow.Listed.Select(listed => listed.Decided!));

        var told = Assert.Single(flow.Engine.OpenQuestions).Problem;
        Assert.Equal(
            answer switch
            {
                "fix" => "triage: fixed - a hole in the parser (src/Parser.cs)",
                "workaround" => "triage: fixed, by a workaround and not a solution; still open, filed as D-A-HOLE: The last line is still dropped - a hole in the parser (src/Parser.cs)",
                "plan" => $"pe-1: planned by a person, in {question.Plan} - a hole in the parser (src/Parser.cs)",
                _ => "pe-1: ignored by a person - a hole in the parser (src/Parser.cs)",
            },
            told.Trim());

        // What a session that takes the run up reads of the records is the same.
        flow.Resume();
        Assert.Equal(1, flow.Listed.Count + (answer == "fix" ? 1 : 0));
        _ = flow.Answer("pause", "tell", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(1, flow.Listed.Count + (answer == "fix" ? 1 : 0));
        Assert.Single(runner.Started, started => started.Instance == "notes");
        Assert.Equal(answer == "plan" ? 1 : 0, runner.Started.Count(started => started.Instance == "plans"));

        // The answer is carried out: it is no answer a later change may take back.
        Assert.Null(FlowAnswerRules.LastSetAnswered([question]));
    }

    /// <summary>
    /// A plan asked for is made and given once, wherever a crash cuts the run's writes: the process ending at each write of a
    /// step in turn, that write never landing, the session that takes the run up makes the plan's step once, gives its file
    /// and goes on to its end. Red where the step is raised on an answer the disk does not hold, raised again, or where its
    /// file is not given by the session after.
    /// </summary>
    [Fact]
    public async Task APlan_IsMadeAndGivenOnce_WhereverACrashCutsTheRunsWrites()
    {
        var definition = Parse(AsksAPerson.Replace("onAddress: recover", "onAddress: recover\n    answers:\n      olderIssue: plan", StringComparison.Ordinal));

        for (var cut = 0; ; cut++)
        {
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
                .On("plans", APlan)
                .On("triage", run => AsksAbout(run.Issue!.Title));
            using var flow = new OverSessions(definition, runner, new KeepingIssues());
            flow.CutAt(cut, questionsToo: true);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                status = await flow.SessionAsync();
            }

            var steps = string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"));
            var question = Assert.Single(flow.Questions, question => question.State != "withdrawn");
            Assert.True(
                status == FlowRunStatus.Done
                    && question.Plan is { } plan
                    && flow.TextOf(flow.Layout.FixPlanFile(plan)).StartsWith("# Parse each line once\n", StringComparison.Ordinal)
                    && flow.Engine.Instances.Values.Count(step => step.Step.Name == "plans") == 1
                    && Assert.Single(flow.Listed).Decided is { Answer: "plan", Plan: not null },
                $"cut at write {cut}: {status}, plan '{question.Plan}', {flow.Listed.Count} listed, {steps}");

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>
    /// A step two issues stopped runs again, once, where one was fixed and a person has a plan made of the other after: over a
    /// crash at each write from that answer on too. Red where the plan, made, settles its issue and the step is left as it ended.
    /// </summary>
    [Fact]
    public async Task AStepTwoIssuesStopped_RunsAgainOnceThePlanOfTheOtherIsMade_WhereverACrashCutsTheRunsWrites()
    {
        var definition = Parse(AsksAPerson);

        for (var cut = 0; ; cut++)
        {
            var runner = new FakeRunner()
                .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a line dropped", blocks: true), Issue("a hole in the parser", blocks: true)] : []))
                .On("plans", APlan)
                .On("triage", run => run.Issue!.Title == "a line dropped" ? Course("fix", run.Issue.Title) : AsksAbout(run.Issue.Title));
            using var flow = new OverSessions(definition, runner, new KeepingIssues());

            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.False(flow.Engine.Instances.ContainsKey("think+2"));
            _ = flow.Answer(FlowQuestions.OlderIssue, "triage+2", "plan");
            flow.CutAt(cut, questionsToo: true);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                status = await flow.SessionAsync();
            }

            Assert.True(
                status == FlowRunStatus.Done && flow.Engine.Instances.Values.Count(step => step.Step.Name == "think") == 2,
                $"cut at write {cut}: {status}, {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>
    /// What a workaround leaves is listed once and filed under one id, wherever a crash cuts the run's writes: the process ending
    /// at each write of a step in turn, the session that takes the run up builds it once and says it still open. Red where the
    /// list, written after the fix that made it so, loses what was left, or holds it twice.
    /// </summary>
    [Fact]
    public async Task WhatAWorkaroundLeaves_IsListedAndFiledOnce_WhereverACrashCutsTheRunsWrites()
    {
        var definition = Parse(AsksAPerson.Replace("onAddress: recover", "onAddress: recover\n    answers:\n      olderIssue: workaround", StringComparison.Ordinal));

        for (var cut = 0; ; cut++)
        {
            var handed = 0;
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
                .On("triage", run => AsksAbout(run.Issue!.Title, workaround: true))
                .On("notes", (FlowStepRun run) =>
                {
                    handed = run.ToFile.Count;
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                    {
                        ["agent"] = run.Made!.Name,
                        ["filed"] = new JsonArray([.. run.ToFile.Select(issue => (JsonNode)new JsonObject { ["issue"] = issue.Issue, ["id"] = "D-A-HOLE" })]),
                    });
                });
            using var flow = new OverSessions(definition, runner, new KeepingIssues());
            flow.CutAt(cut, questionsToo: true);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                status = await flow.SessionAsync();
            }

            Assert.True(
                status == FlowRunStatus.Done
                    && handed == 1
                    && flow.VisitsRaisedBy().SequenceEqual(["triage"])
                    && flow.Listed is [{ Decided: { Answer: "workaround", Leaves: "The last line is still dropped" } }]
                    && flow.Engine.Instances["triage"].Output!["filedAs"]?.GetValue<string>() == "D-A-HOLE",
                $"cut at write {cut}: {status}, {handed} handed, {flow.Listed.Count} listed, {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>
    /// A plan asked for of a failure is made and given once, and its question answered after, wherever a crash cuts the run's
    /// writes: the process ending at each write of a step, or of the questions, in turn from the answer on, the session that takes the run up makes
    /// the plan's step once, leaves the question open with its file, and goes on by the answer given then. Red where the plan
    /// is lost with the process, made twice, or the question closed over it.
    /// </summary>
    [Fact]
    public async Task APlanOfAFailure_IsMadeOnce_AndItsQuestionAnsweredAfter_WhereverACrashCutsTheRunsWrites()
    {
        var definition = Parse("name: flow\nsteps:\n  - name: work\n    type: orient\n    onFailure: pause\n  - name: plans\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n");

        for (var cut = 0; ; cut++)
        {
            var ran = 0;
            var runner = new FakeRunner()
                .On("work", (FlowStepRun _) => ++ran == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                .On("plans", APlan);
            using var flow = new OverSessions(definition, runner);
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            flow.CutAt(cut, questionsToo: true);
            _ = flow.Answer("failure", "work", "plan");
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                var left = Assert.Single(flow.Questions);

                if (left.Options.Any(option => option.Answer == "plan"))
                {
                    // The answer itself never reached the disk: it is the person's to give again.
                    _ = flow.Answer("failure", "work", "plan");
                }

                // Where the plan was given before the process ended, nothing is left but the question, and no session runs.
                status = left.Plan is null ? await flow.SessionAsync() : FlowRunStatus.Paused;
            }

            var question = Assert.Single(flow.Questions);
            Assert.True(
                (status, question.State) == (FlowRunStatus.Paused, "open")
                    && question.Plan is { } plan
                    && flow.TextOf(flow.Layout.FixPlanFile(plan)).StartsWith("# Parse each line once\n", StringComparison.Ordinal)
                    && question.Options.All(option => option.Answer != "plan")
                    && flow.Engine.Instances.Values.Count(step => step.Step.Name == "plans") == 1,
                $"cut at write {cut}: {status}, question {question.State}, plan '{question.Plan}', {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");

            flow.CutAt(0);
            _ = flow.Answer("failure", "work", "retry");
            Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>
    /// An issue a person decided is found by the id the run's list gave it, in the session that listed it and in one that takes
    /// the run up: a step that stops on it later has a planned one fixed, by the triage's own long-term solution and never the
    /// text the plan was asked with; and one built by a workaround before has that solution built after it, one fix more, what was
    /// decided of it taken back. Red where the listed id leads to nothing, for the stopped step is then settled by a fix nobody makes.
    /// </summary>
    /// <param name="answer">What the person answered.</param>
    /// <param name="text">What they gave with it; null for none.</param>
    /// <param name="resumed">Whether another engine takes the run up before the step stops.</param>
    [Theory]
    [InlineData("plan", "Parse none", false)]
    [InlineData("plan", "Parse none", true)]
    [InlineData("workaround", null, false)]
    [InlineData("workaround", null, true)]
    public async Task AnIssueAPersonDecided_IsFoundByItsListedId_WhereAStepStopsOnItLater(string answer, string? text, bool resumed)
    {
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "pe-1");
        repeat.Output!["blocks"] = true;
        repeat.Output["solution"] = "Read each line whole";
        repeat.Output["days"] = 4;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("plans", APlan)
            .On("triage", run => run.Issue!.Blocks ? repeat : AsksAbout(run.Issue.Title, workaround: true));
        using var flow = new OverSessions(
            Parse(TwoReporters
                .Replace("      type: orient\n      when: ", "      type: pause\n      question: '{source.solution}'\n      options: [ok]\n      when: ", StringComparison.Ordinal)
                .Replace("  - name: second\n", "  - name: hold\n    type: pause\n    dependsOn: [first]\n    question: go on?\n    options: [ok]\n  - name: second\n    dependsOn: [hold]\n", StringComparison.Ordinal)
                .Replace("  - name: triage", "  - name: plans\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n    onPreExisting: triage\n  - name: triage", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer(FlowQuestions.OlderIssue, "triage", answer, text);
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        if (answer == "workaround")
        {
            Assert.Equal("Skip the second parse", Assert.Single(flow.Engine.OpenQuestions, question => question.AskedBy(flow.Engine) == "recover.mend").Problem);
            _ = flow.Answer("pause", "recover.mend", "ok");
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        }

        Assert.Equal([("pe-1", answer)], flow.Listed.Select(listed => (listed.Id, listed.Decided!.Answer)));

        if (resumed)
        {
            flow.Resume();
        }

        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        var built = Assert.Single(flow.Engine.OpenQuestions);
        Assert.Equal("Parse each line once", built.Problem);
        _ = flow.Answer("pause", built.AskedBy(flow.Engine)!, "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(answer == "workaround" ? ["triage", "triage"] : ["triage"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["second+2"].State);
        Assert.Null(Assert.Single(flow.Listed).Decided);
    }

    /// <summary>
    /// An issue a triage only listed, as unrelated, and a later one finds worth asking about, is asked of a person, once, though
    /// the run held it already, and though the later step said it stops it, which its triage did not find - met by the same title, or by another whose triage names it by its listed id: the listed one then
    /// says it is the asked one, whichever session reads it, and what the person decides settles both, asked of nobody again.
    /// Red where what a triage alone listed stands for a person's decision, for the question is then never raised.
    /// </summary>
    /// <param name="title">What the later step calls it.</param>
    /// <param name="answer">What the person answers.</param>
    /// <param name="resumed">Whether another engine takes the run up before the answer.</param>
    [Theory]
    [InlineData("a hole in the parser", "ignore", false)]
    [InlineData("a hole in the parser", "ignore", true)]
    [InlineData("a hole in the parser", "fix", false)]
    [InlineData("a hole in the parser", "fix", true)]
    [InlineData("the last line is dropped", "ignore", false)]
    [InlineData("the last line is dropped", "ignore", true)]
    [InlineData("the last line is dropped", "fix", true)]
    public async Task AnIssueOnlyListed_FoundRelatedLater_IsAskedOnce(string title, string answer, bool resumed)
    {
        var asks = AsksAbout(title);
        asks.Output!["related"] = true;

        if (title != "a hole in the parser")
        {
            asks.Output["duplicates"] = "pe-1";
        }

        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue(title, blocks: true)] : []))

            // Met again after its fix it is one whose fix did not hold, which is asked about anew: so only where nothing was fixed.
            .On("third", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: answer == "ignore" ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", run => run.Spelling switch
            {
                "triage" => Course("list", run.Issue!.Title),
                "triage+2" => asks,
                _ => AsksAbout(run.Issue!.Title),
            });
        using var flow = new OverSessions(
            Parse(TwoReporters
                .Replace("  - name: second\n", "  - name: listed\n    type: pause\n    dependsOn: [first]\n    question: go on?\n    options: [ok]\n  - name: second\n    dependsOn: [listed]\n", StringComparison.Ordinal)
                .Replace("  - name: triage", "  - name: hold\n    type: pause\n    dependsOn: [second]\n    question: go on?\n    options: [ok]\n  - name: third\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [hold]\n  - name: triage", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "listed", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var asked = Assert.Single(flow.Engine.OpenQuestions, question => question.Kind == FlowQuestions.OlderIssue);
        Assert.Equal("triage+2", asked.AskedBy(flow.Engine));

        if (resumed)
        {
            flow.Resume();
        }

        var listed = flow.Engine.Instances["triage"].Output!;
        Assert.Equal(("duplicate", "triage+2", "list"), (listed["course"]!.GetValue<string>(), listed["duplicates"]!.GetValue<string>(), listed["was"]!.GetValue<string>()));

        _ = flow.Answer(FlowQuestions.OlderIssue, "triage+2", answer);

        // The run asks nothing more but whether to go on, once for each visit of the step that waits.
        for (var goesOn = 0; await flow.SessionAsync() is var status && status != FlowRunStatus.Done; goesOn++)
        {
            Assert.Equal((FlowRunStatus.Paused, true), (status, goesOn < 3));
            var open = Assert.Single(flow.Engine.OpenQuestions);
            Assert.True(open.Kind == "pause", $"{open.Kind} of {open.AskedBy(flow.Engine)}: {open.Problem}; {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");
            _ = flow.Answer(open.Kind, open.AskedBy(flow.Engine)!, "ok");
        }

        Assert.Single(flow.Questions, question => question.Kind == FlowQuestions.OlderIssue);
        Assert.Equal(answer == "fix" ? ["triage+2"] : [], flow.VisitsRaisedBy());
    }

    /// <summary>A flow whose second step begins once a person says so, and whose fix waits for one, telling what it is given.</summary>
    /// <param name="answers">What the configuration answers of an older issue; null where a person does.</param>
    /// <param name="holds">Whether the second step waits for a person first.</param>
    private static string AroundAWorkaround(string? answers, bool holds)
        => TwoReporters
            .Replace("      type: orient\n      when: ", "      type: pause\n      question: '{source.solution} closes [{source.filedAs}]'\n      options: [ok]\n      when: ", StringComparison.Ordinal)
            .Replace("  - name: second\n", (holds ? "  - name: hold\n    type: pause\n    dependsOn: [first]\n    question: go on?\n    options: [ok]\n" : string.Empty) + $"  - name: second\n    dependsOn: [{(holds ? "hold" : "first")}]\n", StringComparison.Ordinal)
            .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123" + (answers is null ? string.Empty : $"\n    answers:\n      olderIssue: {answers}"), StringComparison.Ordinal);

    /// <summary>
    /// A repeat of an issue a person had a workaround built of, that stops nothing and is not critical, follows what they
    /// decided: its triage finds the issue marked as worked around, never as a fix that failed, answers it a duplicate, and
    /// nothing is fixed nor asked again. Red where what a workaround leaves is taken for a fix that did not hold.
    /// </summary>
    [Fact]
    public async Task ARepeatOfAnIssueAWorkaroundWasBuiltOf_FollowsWhatWasDecided()
    {
        IReadOnlyList<string> found = [];
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the last line is dropped")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "a hole in the parser")
                {
                    return AsksAbout(run.Issue.Title, workaround: true);
                }

                found = await run.Issues!(null, over);
                return Naming("duplicate", run.Issue.Title, "duplicates", "triage");
            });
        using var flow = new OverSessions(Parse(AroundAWorkaround("workaround", holds: true)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Equal(["triage: fixed, by a workaround and not a solution; still open: The last line is still dropped - a hole in the parser (src/Parser.cs) [may join] [worked around before yours was met]"], found);
        Assert.Null(flow.Engine.Instances["triage+2"].Error);
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.Equal("workaround", Assert.Single(flow.Listed).Decided!.Answer);
        Assert.Single(flow.Questions, question => question.Kind == FlowQuestions.OlderIssue);
    }

    /// <summary>
    /// A step stops, or finds the issue critical, while the workaround of it a person chose is being built: that visit ends as it
    /// began, then the long-term solution has a visit of its own, told to every form, and only then does the stopped step run
    /// again. Red where a workaround settles an urgent issue.
    /// </summary>
    /// <param name="course">What the later triage answers.</param>
    /// <param name="field">The member that names the issue.</param>
    /// <param name="urgent">Which of the two it says.</param>
    /// <param name="resumed">Whether another engine takes the run up while the workaround is built.</param>
    [Theory]
    [InlineData("duplicate", "duplicates", "blocks", false)]
    [InlineData("duplicate", "duplicates", "blocks", true)]
    [InlineData("duplicate", "duplicates", "critical", false)]
    [InlineData("join", "joins", "blocks", false)]
    [InlineData("join", "joins", "critical", true)]
    public async Task AnUrgentRepeatOfAnIssueAWorkaroundIsBuiltOf_HasItsSolutionBuiltAfterIt(string course, string field, string urgent, bool resumed)
    {
        var blocks = urgent == "blocks";
        var repeat = Naming(course, "the parser stops here", field, "triage");
        repeat.Output![urgent] = true;
        repeat.Output["solution"] = "Read each line whole";
        repeat.Output["days"] = 4;
        repeat.Output["why"] = "nothing is read";
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", run => run.Spelling == "second"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: blocks)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => run.Issue!.Title == "a hole in the parser" ? AsksAbout(run.Issue.Title, workaround: true) : repeat);
        using var flow = new OverSessions(Parse(AroundAWorkaround("workaround", holds: true)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal("Skip the second parse closes []", Assert.Single(flow.Engine.OpenQuestions).Problem);
        Assert.Equal(["triage"], flow.VisitsRaisedBy());

        if (resumed)
        {
            flow.Resume();
        }

        // What a person is told while it is so, by its own solution: the one that is built.
        FlowBlocker told = new(blocks ? "second" : null, "nothing is read", "the parser stops here", "Parse each line once", 2.5m);
        Assert.Equal([told], blocks ? FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)) : FlowBlocker.Critical(flow.Flow));

        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal("Parse each line once closes []", Assert.Single(flow.Engine.OpenQuestions).Problem);
        Assert.False(flow.Engine.Instances.ContainsKey("second+2"));
        Assert.Contains(flow.Said.Details, said => said.Detail.StartsWith($"{told.Whole()} the issue 'triage' was sent to fix", StringComparison.Ordinal));

        flow.Resume();
        _ = flow.Answer("pause", Assert.Single(flow.Engine.OpenQuestions).AskedBy(flow.Engine)!, "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", "triage"], flow.VisitsRaisedBy());
        Assert.Equal(blocks, flow.Engine.Instances.ContainsKey("second+2"));
        Assert.All(flow.Listed, listed => Assert.Null(listed.Decided));
        Assert.Empty(FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)).Concat(FlowBlocker.Critical(flow.Flow)));
    }

    /// <summary>
    /// The solution an urgent repeat asks for after a workaround is built once, wherever a crash cuts the run's writes: the
    /// process ending at each write of a step in turn, the session that takes the run up builds the workaround and then the
    /// solution, each once, and has the stopped step run again. Red where the solution owed is said nowhere, for a visit of
    /// the triage is done already.
    /// </summary>
    [Fact]
    public async Task TheSolutionAfterAWorkaround_IsBuiltOnce_WhereverACrashCutsTheRunsWrites()
    {
        var definition = Parse(TwoReporters
            .Replace("  - name: second\n", "  - name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true\n    dependsOn: [first]\n  - name: second\n    dependsOn: [notes]\n", StringComparison.Ordinal)
            .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123\n    answers:\n      olderIssue: workaround", StringComparison.Ordinal));
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "triage");
        repeat.Output!["blocks"] = true;

        for (var cut = 0; ; cut++)
        {
            var runner = new FakeRunner()
                .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))

                // The step that takes the issues waits for the workaround's visit, and the second begins after it.
                .On("notes", (FlowStepRun run) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["agent"] = run.Made!.Name,
                    ["filed"] = new JsonArray([.. run.ToFile.Select(issue => (JsonNode)new JsonObject { ["issue"] = issue.Issue, ["id"] = "D-A-HOLE" })]),
                }))
                .On("second", run => run.Spelling == "second"
                    ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                .On("triage", run => run.Issue!.Blocks ? repeat : AsksAbout(run.Issue.Title, workaround: true));
            using var flow = new OverSessions(definition, runner, new KeepingIssues());
            flow.CutAt(cut);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                status = await flow.SessionAsync();
            }

            var triage = flow.Engine.Instances["triage"].Output!;
            Assert.True(
                (status, string.Join(", ", flow.VisitsRaisedBy()), triage["solution"]!.GetValue<string>(), triage["filedAs"]?.GetValue<string>()) == (FlowRunStatus.Done, "triage, triage", "Parse each line once", "D-A-HOLE")
                    && flow.Engine.Instances["second+2"].State == FlowInstanceState.Done
                    && flow.Listed is [{ Decided: null }],
                $"cut at write {cut}: {status}, visits for [{string.Join(", ", flow.VisitsRaisedBy())}], {triage["solution"]}, {flow.Listed.Count} listed, {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");

            if (cut > 0 && !wasCut)
            {
                break;
            }
        }
    }

    /// <summary>
    /// What a workaround left, filed as the run's end began, goes by its id to the fix that settles the issue later in the run,
    /// which closes it; the run's list says it open no more. So it is where the later triage, meeting the same issue, answers
    /// <c>fix</c> of its own. Red where the entry filed stays open of an issue that is solved.
    /// </summary>
    /// <param name="course">What the later triage answers.</param>
    [Theory]
    [InlineData("duplicate")]
    [InlineData("fix")]
    public async Task WhatAWorkaroundLeftFiled_GoesByItsIdToTheFixThatSettlesIt(string course)
    {
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", run => run.Spelling == "second"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("notes", (FlowStepRun run) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["agent"] = run.Made!.Name,
                ["filed"] = new JsonArray([.. run.ToFile.Select(issue => (JsonNode)new JsonObject { ["issue"] = issue.Issue, ["id"] = "D-A-HOLE" })]),
            }))
            .On("triage", run =>
            {
                if (!run.Issue!.Blocks)
                {
                    return AsksAbout(run.Issue.Title, workaround: true);
                }

                var again = course == "fix" ? Course("fix", run.Issue.Title) : Naming("duplicate", run.Issue.Title, "duplicates", "triage");
                again.Output!["blocks"] = true;
                again.Output["solution"] = "Read each line whole";
                again.Output["days"] = 4;
                return again;
            });
        using var flow = new OverSessions(
            Parse(AroundAWorkaround("workaround", holds: true).Replace("  - name: second\n    dependsOn: [hold]", "  - name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true\n    dependsOn: [hold]\n  - name: second\n    dependsOn: [notes]", StringComparison.Ordinal)),
            runner,
            new KeepingIssues());

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        var asked = Assert.Single(flow.Engine.OpenQuestions);
        Assert.Equal("Parse each line once closes [D-A-HOLE]", asked.Problem);
        _ = flow.Answer("pause", asked.AskedBy(flow.Engine)!, "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", "triage"], flow.VisitsRaisedBy());
        Assert.Null(Assert.Single(flow.Listed).Decided);
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["second+2"].State);
    }

    /// <summary>
    /// A step that stops on an issue which repeats one that repeats an issue ignored in an earlier run has it fixed, and runs
    /// again: the first repeat holds the issue for the run. Red where its chain of names ends in no triage of the run's, for the
    /// issue is then neither fixed nor asked about.
    /// </summary>
    [Fact]
    public async Task AnUrgentRepeatOfOneIgnoredInAnEarlierRun_HasItFixed()
    {
        var ignored = new FlowEarlierIssue("r0", new PreExistingIssue("pe-1", "a hole in the parser", "It drops a line.", ["src/Parser.cs"], new("read", "abc"), "none held", "think", DateTimeOffset.UnixEpoch, new("ignore", "a person")));
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "triage");
        repeat.Output!["blocks"] = true;
        repeat.Output["solution"] = "Read each line whole";
        repeat.Output["days"] = 4;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", run => run.Spelling == "second"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => run.Issue!.Blocks ? repeat : Naming("duplicate", run.Issue.Title, "duplicates", "r0/pe-1"));
        using var flow = new OverSessions(Parse(AroundAWorkaround(null, holds: true)), runner, new KeepingIssues(ignored));

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal("Read each line whole closes []", Assert.Single(flow.Engine.OpenQuestions).Problem);
        flow.Resume();
        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["second+2"].State);
    }

    /// <summary>
    /// An issue decided otherwise and fixed after all is taken back from the run's files at a resume where the process ended with
    /// its triage's record written and the file, written after it, not: what was decided of a listed one is gone, and one owed the
    /// next round is settled by the fix. Red where a later run finds it ignored, or the next round builds it again.
    /// </summary>
    /// <param name="next">Whether it was owed the next round, rather than ignored.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIssueFixedAfterAll_IsTakenBackAtAResume_WhereItsFileWasNotWritten(bool next)
    {
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "triage");
        repeat.Output!["blocks"] = true;
        repeat.Output["solution"] = "Read each line whole";
        repeat.Output["days"] = 4;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", run => run.Spelling == "second"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => run.Issue!.Blocks ? repeat : next ? OwesNext(run.Issue.Title) : AsksAbout(run.Issue.Title));
        using var flow = new OverSessions(Parse(AroundAWorkaround(next ? null : "ignore", holds: true)), runner);
        var file = next ? flow.Layout.NextRoundFile : flow.Layout.PreExistingIssuesFile;

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var before = flow.TextOf(file);
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.NotEqual(before, flow.TextOf(file));

        // As the process that ended between the two writes left it.
        flow.LetGo();
        await File.WriteAllTextAsync(file, before, TestContext.Current.CancellationToken);
        flow.Resume();
        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.All(flow.Listed, listed => Assert.Null(listed.Decided));
        Assert.All(flow.Owed, owed => Assert.Equal("triage", owed.SettledBy));
        Assert.Equal(1, flow.Listed.Count + flow.Owed.Count);
    }

    /// <summary>
    /// A blocker is said to hold the run only while it does: not once a person had its fix skipped, nor where the triage could
    /// not prove it. Red where a finished run says for ever that it has to be fixed before the run can go on.
    /// </summary>
    /// <param name="skipped">Whether the fix did not hold, and the next was skipped at its bound; else the triage answers <c>unproven</c>.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABlockerTheRunWentPast_IsSaidToHoldNothing(bool skipped)
    {
        var answer = Course(skipped ? "fix" : "unproven", "a hole in the parser");
        answer.Output!["blocks"] = true;
        answer.Output["solution"] = "Parse each line once";
        answer.Output["days"] = 1;
        var runner = new FakeRunner()
            .On("think", asked => asked <= 2 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", answer);
        using var flow = new OverSessions(
            Parse(AsksAPerson.Replace("  onFailure: pause\n  steps:", "  onFailure: pause\n  maxVisits: 1\n  steps:", StringComparison.Ordinal).Replace("onAddress: recover", "onAddress: recover\n    skippable: true", StringComparison.Ordinal)),
            runner);
        var status = await flow.SessionAsync();

        if (skipped)
        {
            Assert.Equal(FlowRunStatus.Paused, status);
            Assert.Equal(["think+2"], FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)).Select(blocker => blocker.Step));
            _ = flow.Answer("recoveryBound", "triage+2", "skip");
            status = await flow.SessionAsync();
        }

        Assert.Equal(FlowRunStatus.Done, status);
        Assert.Empty(FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)));

        // One whose fix was given up is there still, and is said to whoever reads what is left for them.
        Assert.Equal(
            skipped ? ["an older issue is still there, its fix given up by a person: 'a hole in the parser' (src/Parser.cs): what it is. Its long-term solution: Parse each line once. Estimate: 1 day of a person's work. Its triage is 'triage+2'"] : [],
            flow.LeftForAPerson);
    }

    /// <summary>
    /// A blocker whose reporter stands in a group a redirect left, while its fix is made still, holds nothing: the group's new
    /// visit goes on without waiting for it. Red where only the reporter's own record is asked, for the redirect is kept on the
    /// group's, or where nothing of the triage turns as its reporter is left.
    /// </summary>
    /// <param name="critical">Whether it is critical too, and is told so from then, for its fix is made still.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABlockerWhoseReportersGroupWasLeft_IsSaidToHoldNothing_ThoughItsFixIsMadeStill(bool critical)
    {
        var answer = Course("fix", "a hole in the parser");
        answer.Output!["blocks"] = true;
        answer.Output["solution"] = "Parse each line once";
        answer.Output["days"] = 1;
        answer.Output["critical"] = critical;
        IReadOnlyList<string?> held = [];
        OverSessions flow = null!;
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("check", async (run, over) =>
            {
                if (run.Spelling != "work.check")
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                var failed = await flow.AfterAsync(over, "recover.mend", FlowInstanceState.Paused, FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it is red"));
                held = [.. FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)).Select(blocker => blocker.Step)];
                return failed;
            })
            .On("triage", answer);
        using var made = flow = new OverSessions(
            Parse("""
                name: flow
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: mend
                      type: pause
                      question: is it mended?
                      options: [ok]
                steps:
                  - name: work
                    steps:
                      - name: think
                        type: reason
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                      - name: check
                        type: orient
                        dependsOn: [think]
                  - name: back
                    type: orient
                    on: {step: work, outcome: failure}
                    then: work
                  - name: triage
                    type: reason
                    prompt: triage.md
                    outputs: pre-existing.json
                    raised: preExisting
                    onAddress: recover
                    commit: abc123
                """),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(["work.think"], held);
        Assert.NotNull(flow.Engine.Instances["work"].LeftBy);
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["work+2"].State);
        Assert.Equal("recover.mend", Assert.Single(flow.Engine.OpenQuestions).AskedBy(flow.Engine));
        Assert.Empty(FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)));
        Assert.Equal(critical ? ["a hole in the parser"] : [], FlowBlocker.Critical(flow.Flow).Select(told => told.Title));

        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// A question withdrawn for an issue that stopped a step keeps why, though a redirect went past that step before the triage
    /// that says so ended: nothing is said to hold the run by then, the issue is fixed all the same, and an answer that comes
    /// after is told why it is not taken. Red where the reason is that of a step still held alone.
    /// </summary>
    [Fact]
    public async Task AQuestionWithdrawnForAStepTheRunWentPast_KeepsWhy()
    {
        var answer = Course("fix", "a hole in the parser");
        answer.Output!["blocks"] = true;
        answer.Output["solution"] = "Parse each line once";
        answer.Output["days"] = 1;
        OverSessions flow = null!;
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("early", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .OnAsync("think", async (run, over) => run.Spelling == "work.think"
                ? await flow.AfterAsync(over, "triage", FlowInstanceState.Paused, FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]))
                : ended)
            .OnAsync("check", async (run, over) => run.Spelling == "work.check"
                ? await flow.AfterAsync(over, "triage+2", FlowInstanceState.Running, FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it is red"))
                : ended)
            .OnAsync("triage", async (run, over) => run.Issue!.Blocks ? await flow.AfterAsync(over, "work+2.check", FlowInstanceState.Done, answer) : AsksAbout(run.Issue.Title));
        using var made = flow = new OverSessions(
            Parse("""
                name: flow
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: mend
                      type: orient
                steps:
                  - name: early
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
                  - name: work
                    dependsOn: [early]
                    steps:
                      - name: think
                        type: reason
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                      - name: check
                        type: orient
                        dependsOn: [think]
                  - name: back
                    type: orient
                    on: {step: work, outcome: failure}
                    then: work
                  - name: triage
                    type: reason
                    prompt: triage.md
                    outputs: pre-existing.json
                    raised: preExisting
                    onAddress: recover
                    commit: abc123
                """),
            runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.NotNull(flow.Engine.Instances["work"].LeftBy);
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        var asked = Assert.Single(flow.Questions);
        Assert.Equal(
            ("withdrawn", "what it asks about was found to stop 'work.think': not related to the work. It was sent to be fixed at once, by its long-term solution: Parse each line once. Estimate: 2.5 days of a person's work."),
            (asked.State, asked.Withdrawn));

        // Its problem says of no step that the run is held at it: the run had gone past that one.
        Assert.Null(asked.Blocks);
        Assert.False(flow.Engine.TryAnswer(asked.Id, "ignore", null, out var problem));
        Assert.Equal($"question '{asked.Id}' was withdrawn and takes no answer: {asked.Withdrawn}", problem);
    }

    /// <summary>
    /// A step stops on an issue whose workaround failed and whose bound a person is asked of: the visit their <c>more</c> gives
    /// builds the solution, not the workaround again, and settles both; their <c>skip</c> gives the fix up, and the stopped
    /// step's issue has a triage and a fix of its own. Red where the answer builds the workaround once more, or the step is left.
    /// </summary>
    /// <param name="answer">What the bound is answered.</param>
    /// <param name="resumed">Whether another engine takes the run up before the answer.</param>
    [Theory]
    [InlineData("more", false)]
    [InlineData("more", true)]
    [InlineData("skip", false)]
    [InlineData("skip", true)]
    public async Task AnUrgentRepeatOfAnIssueWhoseWorkaroundIsAskedOfAtItsBound_HasTheSolutionBuilt(string answer, bool resumed)
    {
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", run => run.Spelling == "second"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("try", asked => asked == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run =>
            {
                if (!run.Issue!.Blocks)
                {
                    return AsksAbout(run.Issue.Title, workaround: true);
                }

                var urgent = run.Spelling == "triage+2" ? Naming("duplicate", run.Issue.Title, "duplicates", "triage") : Course("fix", run.Issue.Title);
                urgent.Output!["blocks"] = true;
                urgent.Output["solution"] = "Read each line whole";
                urgent.Output["days"] = 4;
                return urgent;
            });
        var text = AroundAWorkaround("workaround", holds: true)
            .Replace("  onFailure: pause\n", "  onFailure: pause\n  maxVisits: 1\n", StringComparison.Ordinal)
            .Replace("    - name: mend\n", "    - name: try\n      type: orient\n    - name: mend\n      dependsOn: [try]\n", StringComparison.Ordinal)
            .Replace("onAddress: recover", "onAddress: recover\n    skippable: true", StringComparison.Ordinal);
        using var flow = new OverSessions(Parse(text), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("failure", "recover", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        // The bound is asked still, and what is said to hold the step is fixed by its solution.
        Assert.Equal(("recoveryBound", "triage"), (Assert.Single(flow.Engine.OpenQuestions).Kind, Assert.Single(flow.Engine.OpenQuestions).AskedBy(flow.Engine)));
        Assert.Equal([("second", "Parse each line once")], FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)).Select(blocker => (blocker.Step, blocker.Solution)));

        if (resumed)
        {
            flow.Resume();
            Assert.Equal(["triage"], flow.VisitsRaisedBy());
        }

        _ = flow.Answer("recoveryBound", "triage", answer);
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal($"{(answer == "more" ? "Parse each line once" : "Read each line whole")} closes []", Assert.Single(flow.Engine.OpenQuestions).Problem);
        _ = flow.Answer("pause", Assert.Single(flow.Engine.OpenQuestions).AskedBy(flow.Engine)!, "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", answer == "more" ? "triage" : "triage+3"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["second+2"].State);
        Assert.Empty(flow.Listed);
        Assert.Empty(FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)));
    }

    /// <summary>Every decision an issue stands under when a step meets it again, by when that is, how its triage names it, whether it stops the step, and whether another engine takes the run up at every pause.</summary>
    public static TheoryData<string, string, string, bool, bool> WhatStands()
    {
        var rows = new TheoryData<string, string, string, bool, bool>();

        foreach (var (decision, when, id) in new[]
        {
            ("asked", "waiting", null),
            ("ignore", "done", "pe-1"),
            ("plan", "done", "pe-1"),
            ("list", "done", "pe-1"),
            ("next", "done", "nx-1"),
            ("workaround", "at work", null),
            ("workaround", "done", "pe-1"),
            ("workaround", "skipped", null),
            ("fix", "at work", null),
            ("failed", "done", null),
        })
        {
            // A triage that ended without a decision is named by none: the door refuses it, so its issue is met by itself.
            string[] ways = decision == "failed" || when == "skipped" ? ["itself"] : id is null ? ["triage", "repeat", "itself", "its repeat's title"] : ["triage", id, "repeat", "itself", "its repeat's title"];

            foreach (var way in ways)
            {
                foreach (var urgent in new[] { true, false })
                {
                    // Two fixes of one issue are two, the later told what the first built: a row of its own holds that.
                    if (!(decision == "fix" && way is "itself" or "its repeat's title" && urgent))
                    {
                        rows.Add(decision, when, way, urgent, false);
                        rows.Add(decision, when, way, urgent, true);
                    }
                }
            }
        }

        return rows;
    }

    /// <summary>
    /// Whatever stands for an issue, however its triage names it, one that stops a step is fixed by its solution, once, and the
    /// step runs again; one that does not follows what was decided, and nobody is asked twice; and the run ends, each issue
    /// triaged once for each report. An issue whose triage ended without a decision, or whose fix was skipped, stands for nothing:
    /// it is fixed, or asked about, of its own. Red where any pair of them is lost, fixed twice, asked twice, or goes round.
    /// </summary>
    /// <param name="decision">What became of the issue first.</param>
    /// <param name="when">Where its fix stands as the step meets it again.</param>
    /// <param name="way">How the later triage names it: by the first triage, by the id it is told by, by a repeat of it, or not at all, meeting the same title at the same place, its own or that of a repeat.</param>
    /// <param name="urgent">Whether it stops the step that meets it again.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records at every pause.</param>
    [Theory]
    [MemberData(nameof(WhatStands))]
    public async Task AnIssueMetAgain_IsFixedOnceOrFollowsWhatStands_AndTheRunEnds(string decision, string when, string way, bool urgent, bool resumed)
    {
        const string Hole = "a hole in the parser";
        const string Repeated = "the last line is dropped";
        var own = way is "itself" or "its repeat's title";
        var repeats = way is "repeat" or "its repeat's title";
        var named = way == "repeat" || own ? "triage" : way;
        var last = way == "itself" ? Hole : own ? Repeated : "the parser stops here";

        // Where it is met by itself its report stops the step, or the first triage holds it and none is raised; whether it is urgent is then the triage's to say.
        var blocks = urgent || own;
        var tried = 0;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(Hole)]))
            .On("again", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: repeats ? [Issue(Repeated)] : []))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue(last, blocks)] : []))
            .On("plans", APlan)
            .On("try", (FlowStepRun _) => when == "skipped" && ++tried == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run =>
            {
                if (run.Spelling == "triage")
                {
                    return decision switch
                    {
                        "failed" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed"),
                        "list" => Course("list", Hole),
                        "next" => OwesNext(Hole),
                        "fix" => Solved(Course("fix", Hole)),
                        _ => AsksAbout(Hole, workaround: true),
                    };
                }

                if (repeats && run.Spelling == "triage+2")
                {
                    // Named by the id the run tells the issue by, where it has one.
                    return Naming("duplicate", run.Issue!.Title, "duplicates", decision switch { "ignore" or "plan" or "list" => "pe-1", "next" => "nx-1", "workaround" when when == "done" => "pe-1", _ => "triage" });
                }

                var answer = own ? urgent ? Course("fix", last) : AsksAbout(last) : Naming("duplicate", last, "duplicates", way == "repeat" ? "triage+2" : named);
                answer.Output!["blocks"] = urgent;
                return Solved(answer);

                static FlowStepResult Solved(FlowStepResult solved)
                {
                    solved.Output!["solution"] ??= "Read each line whole";
                    solved.Output["days"] ??= 4;
                    return solved;
                }
            });
        using var flow = new OverSessions(
            Parse(AroundAWorkaround(null, holds: true)
                .Replace("  onFailure: pause\n", "  onFailure: pause\n  maxVisits: 1\n", StringComparison.Ordinal)
                .Replace("    - name: mend\n", "    - name: try\n      type: orient\n    - name: mend\n      dependsOn: [try]\n", StringComparison.Ordinal)
                .Replace("  - name: second\n    dependsOn: [hold]", "  - name: again\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [hold]\n  - name: settled\n    type: pause\n    question: and now?\n    options: [ok]\n    dependsOn: [again]\n  - name: second\n    dependsOn: [settled]", StringComparison.Ordinal)
                .Replace("onAddress: recover", "onAddress: recover\n    skippable: true\n    onFailure: continue", StringComparison.Ordinal)
                + "\n  - name: plans\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n    onPreExisting: triage\n"),
            runner);

        var built = new List<string>();
        var asked = 0;
        var status = await flow.SessionAsync();

        // The person: each answer in turn, those that let the later step begin before the fix ends where it is to be at work.
        for (var answered = 0; status == FlowRunStatus.Paused; answered++)
        {
            if (resumed)
            {
                flow.Resume();
            }

            Assert.True(answered < 14, $"the run goes round: {string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"))}");
            var open = flow.Engine.OpenQuestions.OrderBy(Turn).First();
            var by = open.AskedBy(flow.Engine)!;

            switch (open.Kind)
            {
                case FlowQuestions.OlderIssue:
                    asked++;
                    _ = flow.Answer(open.Kind, by, decision is "plan" or "workaround" && by == "triage" ? decision : "ignore");
                    break;
                case "failure":
                    _ = flow.Answer(open.Kind, by, "retry");
                    break;
                case "recoveryBound":
                    _ = flow.Answer(open.Kind, by, when == "skipped" && by == "triage" ? "skip" : "more");
                    break;
                default:
                    if (by.EndsWith(".mend", StringComparison.Ordinal))
                    {
                        built.Add(open.Problem);
                    }

                    _ = flow.Answer(open.Kind, by, "ok");
                    break;
            }

            status = await flow.SessionAsync();
        }

        var steps = string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State} {step.Error}"));
        Assert.True(status == FlowRunStatus.Done, $"{status}: {steps}");

        // Asked about of its own, for a triage alone had listed the issue or put it off.
        var askedAfterAll = own && !urgent && decision is ("list" or "next");

        var workarounds = built.Count(problem => problem.StartsWith("Skip the second parse", StringComparison.Ordinal));
        var ownOne = decision == "failed" || when == "skipped";
        Assert.Equal(
            (urgent || decision == "fix" ? 1 : 0, decision == "workaround" && !ownOne ? 1 : 0),
            (built.Count - workarounds, workarounds));

        // Asked about once: the first time where that is what stood, and of its own where nothing stood for it, or a triage alone listed it.
        Assert.Equal((decision is "asked" && !urgent || decision is "ignore" or "plan" or "workaround" ? 1 : 0) + ((ownOne && !urgent) || askedAfterAll ? 1 : 0), asked);
        Assert.Equal(repeats ? 3 : 2, flow.Engine.Instances.Values.Count(step => step.Step.Name == "triage"));

        // One its own report says is stopped runs again too once a fix it was held for is made, whatever its triage says of it.
        Assert.Equal(urgent || (own && when == "at work"), flow.Engine.Instances.ContainsKey("second+2"));

        // What is kept as decided is kept where it stands so alone.
        Assert.Equal(!urgent && decision is not ("failed" or "fix" or "list" or "next") ? 1 : (!urgent && decision == "failed") || askedAfterAll ? 1 : 0, flow.Listed.Count(listed => listed.Decided is not null));
        Assert.All(flow.Owed, owed => Assert.Equal(urgent || askedAfterAll, owed.SettledBy is not null));

        int Turn(FlowQuestion question)
            => question.Kind == FlowQuestions.OlderIssue ? (decision == "asked" && question.AskedBy(flow.Engine) == "triage" ? 9 : 0)
                : question.Kind is "failure" or "recoveryBound" ? 1
                : question.AskedBy(flow.Engine)!.EndsWith(".mend", StringComparison.Ordinal) ? (when == "at work" && !flow.Engine.Instances.ContainsKey(repeats ? "triage+3" : "triage+2") ? 5 : 2)
                : 3;
    }

    /// <summary>
    /// A triage's <c>fix</c> of an issue only listed, or put off, has it fixed though it says nothing is urgent, and the step its
    /// report stopped runs again: only a person's decision outranks a fix. Red where it follows the list and the step is left.
    /// </summary>
    /// <param name="first">What became of the issue first.</param>
    /// <param name="ignored">Whether a person had decided it, whose decision stands.</param>
    [Theory]
    [InlineData("list", false)]
    [InlineData("next", false)]
    [InlineData("ask", true)]
    public async Task AFixOfAnIssueOnlyListed_IsMade_ThoughNothingIsUrgent(string first, bool ignored)
    {
        var fix = Course("fix", "a hole in the parser");
        fix.Output!["related"] = true;
        fix.Output["blocks"] = false;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", run => run.Spelling != "triage" ? fix : first switch { "list" => Course("list", run.Issue!.Title), "next" => OwesNext(run.Issue!.Title), _ => AsksAbout(run.Issue!.Title) });
        using var flow = new OverSessions(Parse(TwoReporters.Replace("  - name: second\n", "  - name: second\n    dependsOn: [first]\n", StringComparison.Ordinal).Replace("onAddress: recover", "onAddress: recover\n    commit: abc123\n    answers:\n      olderIssue: ignore", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(ignored ? [] : ["triage"], flow.VisitsRaisedBy());
        Assert.Equal(!ignored, flow.Engine.Instances.ContainsKey("second+2"));
        Assert.Equal("duplicate", flow.Engine.Instances["triage+2"].Output!["course"]!.GetValue<string>());
    }

    /// <summary>
    /// An issue a person is asked of follows the fix of another its own title is found to repeat, or to share the cause of: its
    /// question is withdrawn, kept with why, and one fix settles both - over a resume too. One a person ignored stays so where
    /// nothing is urgent, and is fixed after the other where it is. Red where the question stands while the issue is fixed.
    /// </summary>
    /// <param name="course">What the later triage answers of it.</param>
    /// <param name="field">The member that names the other issue.</param>
    /// <param name="decided">Whether a person decided on it before.</param>
    /// <param name="urgent">Whether it stops the step that meets it again.</param>
    [Theory]
    [InlineData("duplicate", "duplicates", false, false)]
    [InlineData("duplicate", "duplicates", false, true)]
    [InlineData("join", "joins", false, false)]
    [InlineData("duplicate", "duplicates", true, false)]
    [InlineData("duplicate", "duplicates", true, true)]
    public async Task AnIssueFoundToBeAnother_FollowsItsFix(string course, string field, bool decided, bool urgent)
    {
        var fix = Course("fix", "a line dropped");
        fix.Output!["critical"] = true;
        fix.Output["solution"] = "Read each line whole";
        fix.Output["days"] = 1;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("other", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a line dropped")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", run =>
            {
                if (run.Issue!.Title == "a line dropped")
                {
                    return fix;
                }

                if (!run.Issue.Blocks)
                {
                    return AsksAbout(run.Issue.Title);
                }

                var named = Naming(course, run.Issue.Title, field, "triage+2");
                named.Output!["blocks"] = urgent;
                named.Output["solution"] = "Parse each line once";
                named.Output["days"] = 2;
                return named;
            });
        using var flow = new OverSessions(
            Parse(AroundAWorkaround(null, holds: true).Replace("  - name: second\n    dependsOn: [hold]", "  - name: other\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [hold]\n  - name: go\n    type: pause\n    question: and now?\n    options: [ok]\n    dependsOn: [other]\n  - name: second\n    dependsOn: [go]", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var question = flow.Engine.OpenQuestions.Single(open => open.Kind == FlowQuestions.OlderIssue).Id;

        if (decided)
        {
            _ = flow.Answer(FlowQuestions.OlderIssue, "triage", "ignore");
        }

        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        flow.Resume();
        _ = flow.Answer("pause", "go", "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        for (var fixes = 0; flow.Engine.OpenQuestions.FirstOrDefault(open => open.Kind == "pause") is { } mend && fixes < 4; fixes++)
        {
            _ = flow.Answer("pause", mend.AskedBy(flow.Engine)!, "ok");
            _ = await flow.SessionAsync();
        }

        Assert.Equal(FlowRunStatus.Done, flow.Engine.Status);

        // A join that came while the fix it joins was at work has a visit of its own, told what that fix did: one for both.
        Assert.Equal(decided && urgent ? ["triage+2", "triage"] : course == "join" ? ["triage+2", "triage+3"] : ["triage+2"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances.ContainsKey("second+2"));
        var kept = flow.Questions.Single(asked => asked.Id == question);
        Assert.Equal(
            decided ? ("answered", null) : ("withdrawn", "what it asks about is what 'a line dropped' ('triage+2') is, or has its cause, which was sent to be fixed: one fix settles both."),
            (kept.State, kept.Withdrawn));
        Assert.Equal(decided ? urgent ? "fix" : "ignore" : "duplicate", flow.Engine.Instances["triage"].Output!["course"]!.GetValue<string>());
        Assert.False(flow.Engine.TryAnswer(question, "fix", null, out var problem));
        Assert.Equal(decided ? $"'{question}' is not a question this run leaves open" : $"question '{question}' was withdrawn and takes no answer: {kept.Withdrawn}", problem);
    }

    /// <summary>
    /// A fix that began goes on, though what it fixes turns out to be what a person ignored under another title meanwhile: its next
    /// visit comes of what they answer about that very fix, and the ignored one is given none of its own and stays ignored. Red where
    /// the fix is dropped half made, or the ignored issue is fixed too.
    /// </summary>
    /// <param name="bound">Whether the fix is at its bound, so that a person gives it one visit more.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFixThatBegan_GoesOnByWhatAPersonAnswersOfIt_ThoughItsIssueWasIgnoredUnderAnotherTitle(bool bound)
    {
        OverSessions flow = null!;
        var red = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red");
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("other", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a line dropped")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .OnAsync("mend", (run, over) => run.Spelling == "recover.mend" ? flow.AfterAsync(over, "triage+3", FlowInstanceState.Done, red) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .On("triage", run => run.Spelling switch
            {
                "triage" => AsksAbout(run.Issue!.Title),
                "triage+2" => Course("fix", run.Issue!.Title),
                _ => Naming("duplicate", run.Issue!.Title, "duplicates", "triage+2"),
            });
        using var made = flow = new OverSessions(
            Parse(TwoReporters
                .Replace("  onFailure: pause\n", $"  onFailure: pause\n  maxVisits: {(bound ? 1 : 2)}\n", StringComparison.Ordinal)
                .Replace("  - name: second\n", "  - name: other\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [first]\n  - name: second\n    dependsOn: [other]\n", StringComparison.Ordinal)
                .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123\n    answers:\n      olderIssue: ignore", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal("duplicate", flow.Engine.Instances["triage+3"].Output!["course"]!.GetValue<string>());
        _ = flow.Answer("failure", "recover", "retry");

        if (bound)
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            _ = flow.Answer("recoveryBound", "triage+2", "more");
        }

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage+2", "triage+2"], flow.VisitsRaisedBy());
        Assert.Equal("ignore", flow.Engine.Instances["triage"].Output!["course"]!.GetValue<string>());
    }

    /// <summary>
    /// A fix that waits has built nothing yet: sent for a step the issue stopped beside another, and found meanwhile to be what a
    /// person had ignored under another title, it is not made as its turn comes, for nothing is urgent, and follows the one that was.
    /// Red where it starts for having been let wait.
    /// </summary>
    [Fact]
    public async Task AFixThatWaited_IsNotMade_WhereItsIssueWasFoundToBeOneAPersonIgnoredMeanwhile()
    {
        OverSessions flow = null!;
        FlowStepResult Reports(string title, bool blocks) => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: blocks)]);
        var nothing = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var sent = string.Empty;
        var runner = new FakeRunner()
            .On("first", Reports("a hole in the parser", blocks: false))
            .On("other", Reports("a line dropped", blocks: false))
            .On("third", asked => asked == 1 ? Reports("a line dropped", blocks: true) : nothing)
            .On("second", asked => asked == 1 ? Reports("a hole in the parser", blocks: true) : nothing)
            .OnAsync("mend", (_, over) => flow.AfterAsync(over, "triage+4", FlowInstanceState.Done, nothing))
            .OnAsync("triage", async (run, over) =>
            {
                switch (run.Spelling)
                {
                    case "triage":
                        return AsksAbout(run.Issue!.Title);
                    case "triage+4":
                        _ = await flow.AfterAsync(over, "triage+3", FlowInstanceState.Done, nothing);
                        sent = flow.Engine.Instances["triage+3"].Output!["course"]!.GetValue<string>();
                        return Naming("duplicate", run.Issue!.Title, "duplicates", "triage+2");
                    default:
                        return Course("fix", run.Issue!.Title);
                }
            });
        static string After(string name, string before) => $"  - name: {name}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [{before}]\n";
        using var made = flow = new OverSessions(
            Parse(TwoReporters
                .Replace("  - name: second\n", After("other", "first") + After("third", "other") + "  - name: second\n    dependsOn: [third]\n", StringComparison.Ordinal)
                .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123\n    answers:\n      olderIssue: ignore", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        var waited = flow.Engine.Instances["triage+3"];

        // It was sent to fix, and waited behind the first.
        Assert.Equal("fix", sent);
        Assert.Equal(["triage+2"], flow.VisitsRaisedBy());
        Assert.Equal(("duplicate", "triage+2"), (waited.Output!["course"]!.GetValue<string>(), waited.Output["duplicates"]!.GetValue<string>()));
        Assert.Equal("ignore", flow.Engine.Instances["triage"].Output!["course"]!.GetValue<string>());
        Assert.True(flow.Engine.Instances.ContainsKey("third+2"));

        // Nor is the fix of an issue ever started as a failure, for which nothing is asked of what stands.
        Assert.Contains("never as a failure", Assert.Throws<InvalidOperationException>(() => FlowCoordinator.FixLeave.Unasked(waited, FlowCoordinator.FixLeave.For.AFailure)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An issue joined to another whose own fix a person gave up at its bound is told and counted no more, whatever becomes of the
    /// one it joined - in the session that was answered, and in one that takes the run up. Red where its words go on with that
    /// one's fix: the run tells it as being fixed, and what it keeps of its issues misses the turn (held by the read of the whole as the test ends).
    /// </summary>
    [Fact]
    public async Task AJoinWhoseOwnFixWasGivenUp_IsToldNoMore_WhateverBecomesOfTheIssueItJoined()
    {
        OverSessions flow = null!;
        const string hole = "a hole in the parser";
        var nothing = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        Task<FlowStepResult> Meets(int asked) => Task.FromResult(asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(hole, blocks: true)]) : nothing);
        var runner = new FakeRunner()
            .On("first", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(hole, blocks: true), Issue("a line dropped", blocks: true)]) : nothing)
            .OnAsync("wait", (_, over) => flow.AfterAsync(over, "first+2", FlowInstanceState.Done, nothing))
            .OnAsync("second", (run, _) => Meets(run.Spelling == "second" ? 1 : 2))
            .OnAsync("third", async (run, over) => run.Spelling == "third" ? await flow.AfterAsync(over, "triage+3", FlowInstanceState.Running, await Meets(1)) : nothing)
            .OnAsync("triage", async (run, over) => run.Spelling switch
            {
                "triage+3" => await flow.AfterAsync(over, "triage+4", FlowInstanceState.Done, Joins(hole, "triage+2")),
                "triage+4" => Joins(hole, "triage+3"),
                _ => Course("fix", run.Issue!.Title),
            });
        using var made = flow = new OverSessions(
            Parse(TwoReporters
                .Replace("  onFailure: pause\n", "  onFailure: pause\n  maxVisits: 1\n", StringComparison.Ordinal)
                .Replace("  - name: second\n", "  - name: wait\n    type: orient\n  - name: third\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [wait]\n  - name: second\n    dependsOn: [wait]\n", StringComparison.Ordinal)
                .Replace("onAddress: recover", "onAddress: recover\n    skippable: true\n    commit: abc123", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("recoveryBound", "triage+4", "skip");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(["triage+2: fixed", "triage+3: being fixed", "triage: fixed"], Told());
        Assert.StartsWith("an older issue is still there, its fix given up by a person: 'a hole in the parser' (src/Parser.cs)", Assert.Single(flow.LeftForAPerson, line => line.Contains("older issue", StringComparison.Ordinal)), StringComparison.Ordinal);
        flow.Resume();
        Assert.Equal(["triage+2: fixed", "triage+3: being fixed", "triage: fixed"], Told());
        _ = flow.Answer("recoveryBound", "triage+3", "more");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage+2: fixed", "triage+3: fixed", "triage: fixed"], Told());

        // Fixed since for the other step it stopped: it is there no more.
        Assert.Empty(flow.LeftForAPerson);

        IEnumerable<string> Told() => new FlowCoordinator.ScheduleView(flow.Engine).IssuesTold.Select(line => line[..line.IndexOf(" - ", StringComparison.Ordinal)].Split(',')[0]);
    }

    /// <summary>
    /// What repeats an issue whose fix the configuration gives up, with nobody asked, is triaged again on its own, and a person is
    /// asked of it, or it is fixed where it stops its step; and the step, stopped by another issue
    /// too, which was fixed, runs again.
    /// </summary>
    /// <param name="blocks">Whether the repeat stops its step.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatRepeatsAnIssueWhoseFixTheConfigurationGaveUp_IsTriagedAgain_WithNobodyAskedBefore(bool blocks)
    {
        OverSessions flow = null!;
        var nothing = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", asked => asked <= 2 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : nothing)
            .OnAsync("wait", (_, over) => flow.AfterAsync(over, "recover", FlowInstanceState.Done, nothing))
            .OnAsync("second", async (run, over) => run.Spelling == "second"
                ? await flow.AfterAsync(over, "triage+2", FlowInstanceState.Running, FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a line dropped", blocks: true), Issue("the parser stops here", blocks: blocks)]))
                : nothing)
            .OnAsync("triage", async (run, over) =>
            {
                switch (run.Spelling)
                {
                    case "triage+2":
                        return await flow.AfterAsync(over, "triage+4", FlowInstanceState.Done, Course("fix", run.Issue!.Title));
                    case "triage+4":
                        return Naming("duplicate", run.Issue!.Title, "duplicates", "triage+2");
                    case "triage+5":
                        var asks = AsksAbout(run.Issue!.Title);
                        asks.Output!["blocks"] = blocks;
                        return asks;
                    default:
                        return Course("fix", run.Issue!.Title);
                }
            });
        using var made = flow = new OverSessions(
            Parse(TwoReporters
                .Replace("name: flow\n", "name: flow\nanswers:\n  recoveryBound: skip\n", StringComparison.Ordinal)
                .Replace("  - name: second\n", "  - name: wait\n    type: orient\n  - name: second\n    dependsOn: [wait]\n", StringComparison.Ordinal)
                .Replace("  onFailure: pause\n", "  onFailure: pause\n  maxVisits: 1\n", StringComparison.Ordinal)
                .Replace("onAddress: recover", "onAddress: recover\n    skippable: true\n    commit: abc123", StringComparison.Ordinal)),
            runner);

        var status = await flow.SessionAsync();

        // The second fix of the hole was given up by the configuration, and nobody had been asked of anything till then.
        Assert.Equal(FlowInstanceState.Skipped, flow.Engine.Instances["triage+2"].State);
        Assert.Equal(("configuration", "skip"), Assert.Single(flow.Engine.Questions, asked => asked.Kind == "recoveryBound").Given.Select(given => (given.By, given.Answer)).Single());
        Assert.Equal(("the parser stops here", "duplicate"), (flow.Engine.Instances["triage+5"].Issue!.Title, flow.Engine.Instances["triage+4"].Output!["course"]!.GetValue<string>()));
        Assert.Equal(blocks ? [] : [(FlowQuestions.OlderIssue, "triage+5")], flow.Engine.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(flow.Engine))));

        if (!blocks)
        {
            Assert.Equal(FlowRunStatus.Paused, status);
            _ = flow.Answer(FlowQuestions.OlderIssue, "triage+5", "ignore");
            status = await flow.SessionAsync();
        }

        Assert.Equal(FlowRunStatus.Done, status);
        Assert.Equal(blocks ? ["triage", "triage+3", "triage+5"] : ["triage", "triage+3"], flow.VisitsRaisedBy());
        Assert.Equal(["second", "second+2"], flow.Engine.Instances.Values.Where(step => step.Step.Name == "second").OrderBy(step => step.MadeAt).Select(step => step.Spelling));
    }

    /// <summary>
    /// A fix whose failure ends the run with nobody asked (<c>onFailure: stop</c>) is made again by the session that takes the run
    /// up: what repeats its issue, its triage ended while the run was ending, goes with it, not triaged again, and what was asked of it as the run ended is withdrawn.
    /// </summary>
    [Fact]
    public async Task WhatRepeatsAnIssueWhoseFailedFixEndedTheRun_GoesWithTheFixTheNextSessionMakes()
    {
        OverSessions flow = null!;
        var nothing = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var asks = AsksAbout("the parser stops here");
        asks.Output!["duplicates"] = "triage";
        var runner = new FakeRunner()
            .On("first", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : nothing)
            .OnAsync("second", async (run, over) => await flow.AfterAsync(over, "triage", FlowInstanceState.Running, FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here")])))
            .OnAsync("mend", async (_, over) => flow.Engine.Instances["triage+2"].State == FlowInstanceState.Done
                ? nothing
                : await flow.AfterAsync(over, "triage+2", FlowInstanceState.Running, FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it is red")))
            .OnAsync("triage", async (run, over) => run.Spelling == "triage"
                ? await flow.AfterAsync(over, "second", FlowInstanceState.Done, Course("fix", run.Issue!.Title))
                : await flow.AfterAsync(over, "recover", FlowInstanceState.Failed, asks));
        using var made = flow = new OverSessions(
            Parse(TwoReporters
                .Replace("  onFailure: pause\n", "  onFailure: stop\n", StringComparison.Ordinal)
                .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Failed, await flow.SessionAsync());
        flow.Resume();
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        // It was asked of as the run ended, when nothing was to fix it, and is asked no more once something is.
        Assert.Equal(["withdrawn"], flow.Engine.Questions.Select(asked => asked.State));
        Assert.Equal(["triage"], flow.VisitsRaisedBy().Distinct());
        Assert.Equal(["triage", "triage+2"], flow.Engine.Instances.Values.Where(step => step.Step.Name == "triage").OrderBy(step => step.MadeAt).Select(step => step.Spelling));
    }

    /// <summary>
    /// An issue met by its own title, which an earlier triage joined to one a person is asked of, or had a workaround of, has
    /// that one fixed where it stops a step, once. Red where the look by title stops at the join, and the question stands
    /// beside the fix.
    /// </summary>
    [Fact]
    public async Task AnIssueMetByTheTitleOfAJoin_HasTheOneItJoinedFixed()
    {
        OverSessions flow = null!;
        var fix = Course("fix", "a line dropped");
        fix.Output!["blocks"] = true;
        fix.Output["solution"] = "Read each line whole";
        fix.Output["days"] = 1;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser"), Issue("a line dropped")]))
            .OnAsync("wait", (_, over) => flow.AfterAsync(over, "triage+2", FlowInstanceState.Done, FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a line dropped", blocks: true)] : []))
            .On("triage", run => run.Issue!.Blocks ? fix : run.Issue.Title == "a line dropped" ? Joins(run.Issue.Title, "triage") : AsksAbout(run.Issue.Title));
        using var made = flow = new OverSessions(Parse(TwoReporters.Replace("  - name: second\n", "  - name: wait\n    type: orient\n    dependsOn: [first]\n  - name: second\n    dependsOn: [wait]\n", StringComparison.Ordinal).Replace("onAddress: recover", "onAddress: recover\n    commit: abc123", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.Equal("withdrawn", Assert.Single(flow.Questions).State);
        Assert.True(flow.Engine.Instances.ContainsKey("second+2"));
    }

    /// <summary>
    /// A repeat a record of an earlier release keeps by the id the run's list told the issue by is read back as one of its
    /// triage, so an urgent repeat of that repeat has the issue fixed. Red where the chain ends at the list's id.
    /// </summary>
    [Fact]
    public async Task ARepeatAnEarlierReleaseKeptByAListedId_LeadsToItsTriage()
    {
        var urgent = Naming("duplicate", "the parser stops here", "duplicates", "triage+2");
        urgent.Output!["blocks"] = true;
        urgent.Output["solution"] = "Read each line whole";
        urgent.Output["days"] = 1;
        var runner = new FakeRunner()
            .On("first", (int _) => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser"), Issue("a line dropped")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("the parser stops here", blocks: true)] : []))
            .On("triage", run => run.Issue!.Blocks ? urgent : run.Issue.Title == "a line dropped" ? Naming("duplicate", run.Issue.Title, "duplicates", "triage") : Course("list", run.Issue.Title));
        using var flow = new OverSessions(
            Parse(TwoReporters.Replace("name: flow\n", "name: flow\nmaxReasoningAgents: 1\n", StringComparison.Ordinal).Replace("  - name: second\n", "  - name: hold\n    type: pause\n    dependsOn: [first]\n    question: go on?\n    options: [ok]\n  - name: second\n    dependsOn: [hold]\n", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        flow.LetGo();
        var kept = 0;

        foreach (var file in Directory.EnumerateFiles(flow.Layout.Directory, "*", SearchOption.AllDirectories))
        {
            var text = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
            var older = System.Text.RegularExpressions.Regex.Replace(text, "(\"duplicates\":\\s*)\"triage\"", "$1\"pe-1\"  ");

            if (older != text)
            {
                kept++;
                await File.WriteAllTextAsync(file, older, TestContext.Current.CancellationToken);
            }
        }

        Assert.True(kept > 0, "no record keeps the repeat by its triage");
        flow.Resume();
        _ = flow.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances.ContainsKey("second+2"));
    }

    /// <summary>A repeat of an id nothing of the run is told by fails its triage, whether or not it is urgent: it is not an answer that loses the issue.</summary>
    /// <param name="urgent">Whether it stops the step that met it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARepeatOfAnIdNothingHas_FailsItsTriage(bool urgent)
    {
        var answer = Naming("duplicate", "a hole in the parser", "duplicates", "pe-9");
        answer.Output!["blocks"] = urgent;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: urgent)]))
            .On("triage", answer);
        using var flow = new OverSessions(Parse(AsksAPerson), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal("its answer's duplicates names 'pe-9', which no issue of the run's has: an issue repeats only one the run holds, or one ignored in an earlier run", flow.Engine.Instances["triage"].Error);
    }

    /// <summary>
    /// A person is not asked about an issue another step's triage is having fixed: the one asked for first ends as a repeat of it,
    /// though it was taken before. Red where its question stands while the issue is fixed, and its answer has it fixed again.
    /// </summary>
    [Fact]
    public async Task AnIssueATriageWouldAskAbout_WhileAnotherHasItFixed_IsAskedOfNobody()
    {
        OverSessions flow = null!;
        var answer = Course("fix", "a hole in the parser");
        answer.Output!["blocks"] = true;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .OnAsync("triage", async (run, over) => run.Issue!.Blocks ? answer : await flow.AfterAsync(over, "triage+2", FlowInstanceState.Done, AsksAbout(run.Issue.Title)));
        using var made = flow = new OverSessions(Parse(TwoReporters.Replace("  - name: second\n", "  - name: second\n    dependsOn: [first]\n", StringComparison.Ordinal).Replace("onAddress: recover", "onAddress: recover\n    commit: abc123", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Empty(flow.Questions);
        Assert.Equal(["triage+2"], flow.VisitsRaisedBy());
        Assert.Equal(("duplicate", "triage+2"), (flow.Engine.Instances["triage"].Output!["course"]!.GetValue<string>(), flow.Engine.Instances["triage"].Output!["duplicates"]!.GetValue<string>()));
    }

    /// <summary>
    /// The fix of an issue that waited for another step's fix of the same issue is told what that built, and a person's answer
    /// that comes after its question was withdrawn is refused by why it was. Red where the second diagnosis is left to build
    /// the same again, or an answer is refused as of a question never asked.
    /// </summary>
    [Fact]
    public async Task ASecondFixOfOneIssue_IsToldWhatTheFirstBuilt_AndALateAnswerWhyItsQuestionWent()
    {
        var answer = Course("fix", "a hole in the parser");
        answer.Output!["blocks"] = true;
        answer.Output["solution"] = "Parse each line once";
        answer.Output["days"] = 1;
        FakeRunner Stopped() => new FakeRunner()
            .On("first", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", answer);
        using (var flow = new OverSessions(Parse(TwoReporters.Replace("      type: orient\n      when: ", "      type: pause\n      question: 'built: [{source.builtBefore}]'\n      options: [ok]\n      when: ", StringComparison.Ordinal)), Stopped()))
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Equal("built: []", Assert.Single(flow.Engine.OpenQuestions).Problem);
            _ = flow.Answer("pause", "recover.mend", "ok");
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Equal("""built: [{"visit":"recover","triage":"triage","solution":"Parse each line once","workaround":false,"items":[]}]""", Assert.Single(flow.Engine.OpenQuestions).Problem);
        }

        await ToldAfterAsync("workaround");
        await ToldAfterAsync("another title");
        await ToldAfterAsync("did not hold");

        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: true)] : []))
            .On("triage", run => run.Issue!.Blocks ? answer : AsksAbout(run.Issue.Title));
        using var late = new OverSessions(Parse(AroundAWorkaround(null, holds: true)), runner);

        Assert.Equal(FlowRunStatus.Paused, await late.SessionAsync());
        var question = late.Engine.OpenQuestions.Single(open => open.Kind == FlowQuestions.OlderIssue).Id;
        _ = late.Answer("pause", "hold", "ok");
        Assert.Equal(FlowRunStatus.Paused, await late.SessionAsync());
        Assert.False(late.Engine.TryAnswer(question, "ignore", null, out var problem));
        Assert.Equal(
            $"question '{question}' was withdrawn and takes no answer: what it asks about was found to stop 'second': not related to the work. It was sent to be fixed at once, by its long-term solution: Parse each line once. Estimate: 2.5 days of a person's work.",
            problem);

        // Kept with the question, so an engine that takes the run up refuses it with the same words.
        late.Resume();
        Assert.False(late.Engine.TryAnswer(question, "ignore", null, out var again));
        Assert.Equal(problem, again);
    }

    /// <summary>
    /// Holds what the second fix of an issue is told of the one before it: a workaround as one, a fix made under another title of
    /// the same issue as its own would be, and nothing of a fix that did not hold.
    /// </summary>
    /// <param name="before">What was built before.</param>
    private static async Task ToldAfterAsync(string before)
    {
        var fix = Course("fix", "a hole in the parser");
        fix.Output!["blocks"] = true;
        fix.Output["solution"] = "Parse each line once";
        fix.Output["days"] = 1;
        var repeat = Naming("duplicate", "a line dropped", "duplicates", "triage");
        OverSessions flow = null!;
        var runner = new FakeRunner()
            .On("first", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked > 1 ? [] : before == "another title" ? [Issue("a hole in the parser", blocks: true), Issue("a line dropped")] : [Issue("a hole in the parser", blocks: before == "did not hold")]))
            .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked > 1 ? [] : [Issue(before == "another title" ? "a line dropped" : "a hole in the parser", blocks: true)]))
            .On("triage", run => run.Issue!.Title == "a line dropped" && !run.Issue.Blocks ? repeat : before == "workaround" && !run.Issue.Blocks ? AsksAbout(run.Issue.Title, workaround: true) : fix);
        var text = AroundAWorkaround("workaround", holds: before != "another title").Replace("question: '{source.solution} closes [{source.filedAs}]'", "question: 'built: [{source.builtBefore}]'", StringComparison.Ordinal);
        using var made = flow = new OverSessions(Parse(before == "another title" ? text.Replace("    dependsOn: [first]\n", "    dependsOn: [reads]\n", StringComparison.Ordinal).Replace("  - name: second\n", "  - name: reads\n    type: pause\n    question: go on?\n    options: [ok]\n  - name: second\n", StringComparison.Ordinal) : text), runner);
        var told = new List<string>();
        var status = await flow.SessionAsync();

        for (var answered = 0; status == FlowRunStatus.Paused && answered < 8; answered++)
        {
            // The hold and the first fix are answered so that the second meets the issue where the case says: while the fix of the
            // other title is at work, or once the first is made.
            var open = flow.Engine.OpenQuestions.OrderBy(question => question.AskedBy(flow.Engine)!.EndsWith(".mend", StringComparison.Ordinal) == (before == "another title")).First();

            if (open.AskedBy(flow.Engine)!.EndsWith(".mend", StringComparison.Ordinal))
            {
                told.Add(open.Problem);
            }

            _ = flow.Answer(open.Kind, open.AskedBy(flow.Engine)!, "ok");
            status = await flow.SessionAsync();
        }

        Assert.Equal(FlowRunStatus.Done, status);
        Assert.Equal(
            ["built: []", before switch
            {
                "workaround" => """built: [{"visit":"recover","triage":"triage","solution":"Skip the second parse","workaround":true,"items":[]}]""",
                "another title" => """built: [{"visit":"recover","triage":"triage","solution":"Parse each line once","workaround":false,"items":[]}]""",
                _ => "built: []",
            }],
            told);
    }

    /// <summary>
    /// A resume of k issues whose workarounds were built matches each to its entry in the run's list, and each build keeps its own,
    /// in work linear in k. Red where an entry is looked for by going over the list.
    /// </summary>
    [Fact]
    public async Task WorkaroundsBuiltOfManyIssues_AreListedAndReadBack_InWorkLinearInThem()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var definition = Parse(AsksAPerson.Replace("onAddress: recover", "onAddress: recover\n    answers:\n      olderIssue: workaround", StringComparison.Ordinal).Replace("name: flow\n", "name: flow\nmaxReasoningAgents: 1\n", StringComparison.Ordinal));
                var flow = new OverSessions(
                    definition,
                    new FakeRunner()
                        .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]))
                        .On("triage", run => AsksAbout(run.Issue!.Title, workaround: true)));

                return async () =>
                {
                    var status = await flow.SessionAsync();
                    flow.Resume();

                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, status);
                        Assert.Equal(size, flow.Listed.Count);
                        flow.Dispose();
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// An issue fixed with nobody asked - its course fix, or urgent whatever its course - is held to the long-term solution the
    /// recovery starts from and the person is told, and to its days, where its schema asks for them. Red where the diagnosis is
    /// handed no solution.
    /// </summary>
    [Theory]
    [InlineData("fix", " ", 1, "its answer's issue cannot be given to the recovery: its solution says nothing")]
    [InlineData("fix", "Parse each line once", 0, "its answer's issue cannot be given to the recovery: its days are not more than none: they are what the solution costs a person, in working days")]
    [InlineData("list", "", 0, "its answer's issue cannot be given to the recovery: its solution says nothing")]
    [InlineData("fix", "Parse each line once", 1, null)]
    public async Task AnIssueFixedWithNobodyAsked_IsHeldToItsLongTermSolution(string course, string solution, int days, string? error)
    {
        var answer = Course(course, "a hole in the parser");
        answer.Output!["blocks"] = true;
        answer.Output["solution"] = solution;
        answer.Output["days"] = days;
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", answer);
        using var flow = new OverSessions(Parse(AsksAPerson), runner);

        Assert.Equal(error is null ? FlowRunStatus.Done : FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(error, flow.Engine.Instances["triage"].Error);
    }

    /// <summary>
    /// An answer that is no plan fails the step that makes it, saying what it lacks; and a workflow with no such step does not
    /// offer the answer. Red where a person is given a file that says nothing.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatIsNoPlan_FailsItsStep_AndNoneIsOfferedWhereNoStepMakesIt()
    {
        var empty = APlan;
        empty.Output!["plan"] = " \n";
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("plans", empty)
            .On("triage", run => AsksAbout(run.Issue!.Title));
        using var flow = new OverSessions(Parse(AsksAPerson.Replace("onAddress: recover", "onAddress: recover\n    answers:\n      olderIssue: plan", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal((HarnessExit.ConfigInvalid, "its answer is no plan: its plan says nothing"), (flow.Engine.Instances["plans"].Exit, flow.Engine.Instances["plans"].Error));

        using var without = new OverSessions(Parse(AsksAPerson[..AsksAPerson.IndexOf("  - name: plans", StringComparison.Ordinal)]), runner);
        Assert.Equal(FlowRunStatus.Paused, await without.SessionAsync());
        Assert.Equal(["fix", "ignore", "abort"], Assert.Single(without.Engine.OpenQuestions).Options);
    }

    /// <summary>
    /// An issue a person ignored in an earlier run is found by the triage's lookup, with who ignored it and what was wrong then,
    /// and answered as its repeat it is asked of nobody; one that stops a step is fixed all the same; and a repeat of what no
    /// earlier run ignored - planned there, or by an id nothing has - fails the triage. Red where a later run asks again about
    /// what was ignored, or leaves an urgent one.
    /// </summary>
    /// <param name="names">The id the triage's answer names.</param>
    /// <param name="blocks">Whether the issue stops the step that met it.</param>
    /// <param name="error">What the triage fails for; null where it does not.</param>
    [Theory]
    [InlineData("r0/pe-1", false, null)]
    [InlineData("r0/pe-1", true, null)]
    [InlineData("r0/pe-2", false, "its answer's duplicates names 'r0/pe-2', which no earlier run kept as ignored: an issue repeats only one ignored there, and any other is asked about again")]
    [InlineData("r9/pe-1", false, "its answer's duplicates names 'r9/pe-1', which no earlier run kept as ignored: an issue repeats only one ignored there, and any other is asked about again")]
    [InlineData("r9/pe-1", true, "its answer's duplicates names 'r9/pe-1', which no earlier run kept as ignored: an issue repeats only one ignored there, and any other is asked about again")]
    public async Task AnIssueIgnoredInAnEarlierRun_IsNotAskedAgain(string names, bool blocks, string? error)
    {
        FlowEarlierIssue Earlier(string id, PreExistingDecision decided)
            => new("r0", new PreExistingIssue(id, "a hole in the parser", "It drops a line.", ["src/Parser.cs"], new("read", "abc"), "none held", "think", DateTimeOffset.UnixEpoch, decided));

        IReadOnlyList<string> found = [];
        var answer = Naming("duplicate", "a hole in the parser", "duplicates", names);
        answer.Output!["blocks"] = blocks;
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: blocks)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", async (run, over) =>
            {
                found = await run.Issues!("HOLE", over);
                return answer;
            });
        using var flow = new OverSessions(
            Parse(AsksAPerson),
            runner,
            new KeepingIssues(Earlier("pe-1", new("ignore", "a person")), Earlier("pe-2", new("plan", "a person", Plan: "fix-q1.md")), new FlowEarlierIssue("r8", null, "its log is torn")));

        Assert.Equal(error is null ? FlowRunStatus.Done : FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(
            [
                "r0/pe-1: in an earlier run, ignored by a person - a hole in the parser (src/Parser.cs): It drops a line.",
                "r0/pe-2: in an earlier run, planned by a person, in fix-q1.md - a hole in the parser (src/Parser.cs): It drops a line.",
                "what run 'r8' decided of the issues it met could not be read: its log is torn",
            ],
            found);
        Assert.Equal(error, flow.Engine.Instances["triage"].Error);
        Assert.DoesNotContain(flow.Questions, question => question.Kind == FlowQuestions.OlderIssue);
        Assert.Equal(blocks && error is null ? ["triage"] : [], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// An urgent repeat reached through a join has the issue fixed: a third step stops on an issue whose triage joined it to
    /// one a person is asked about, or, that one ignored since, to nothing any more, so it has a triage of its own; the triage
    /// that holds the issue now is sent to fix, and the stopped step runs again. Red where the repeat is held against the
    /// triage it names alone.
    /// </summary>
    /// <param name="ignored">Whether the first issue was ignored before the third step stops.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUrgentRepeatOfAJoinedIssue_HasTheOneThatHoldsItFixed(bool ignored)
    {
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "triage+2");
        repeat.Output!["blocks"] = true;
        var ran = 0;
        OverSessions flow = null!;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a line dropped")]))
            .OnAsync("wait", (_, over) => flow.AfterAsync(over, ignored ? "triage+3" : "triage+2", FlowInstanceState.Done, FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .On("third", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", async (run, over) => run.Issue!.Title switch
            {
                "a hole in the parser" when ignored => await flow.AfterAsync(over, "triage+2", FlowInstanceState.Done, AsksAbout(run.Issue.Title)),
                "a hole in the parser" => AsksAbout(run.Issue.Title),
                "a line dropped" => ++ran == 1 ? Joins(run.Issue.Title, "triage") : AsksAbout(run.Issue.Title),
                _ => repeat,
            });
        var text = TwoReporters
            .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123" + (ignored ? "\n    answers:\n      olderIssue: ignore" : string.Empty), StringComparison.Ordinal)
            .Replace("  - name: second\n", "  - name: second\n    dependsOn: [first]\n", StringComparison.Ordinal)
            .Replace("  - name: triage", "  - name: wait\n    type: orient\n    dependsOn: [second]\n  - name: third\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [wait]\n  - name: triage", StringComparison.Ordinal);
        using var made = flow = new OverSessions(Parse(text), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal([ignored ? "triage+3" : "triage"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["third+2"].State);
        Assert.Equal(ignored ? ["ignored by the configuration"] : [], flow.Listed.Select(listed => listed.Decided?.Said).OfType<string>());
    }

    /// <summary>
    /// A join that was given a triage of its own, for the issue it joined ended without a fix, stays that triage's where the
    /// issue it joined is sent to fix after all: the fix is handed nothing of it, and the run says it once. Red where one
    /// issue is fixed with the one it joined and decided by its own triage as well.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up before the last answer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AJoinTriagedAgain_StaysGivenUp_WhereTheIssueItJoinedIsFixedAfterAll(bool resumed)
    {
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "triage");
        repeat.Output!["blocks"] = true;
        var ran = 0;
        OverSessions flow = null!;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a line dropped")]))
            .OnAsync("wait", (_, over) => flow.AfterAsync(over, "triage+3", FlowInstanceState.Paused, FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .On("third", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", async (run, over) => run.Issue!.Title switch
            {
                "a hole in the parser" => await flow.AfterAsync(over, "triage+2", FlowInstanceState.Done, Course("list", run.Issue.Title)),
                "a line dropped" => ++ran == 1 ? Joins(run.Issue.Title, "triage") : AsksAbout(run.Issue.Title),
                _ => repeat,
            });
        var text = TwoReporters
            .Replace("      type: orient\n      when: ", "      type: pause\n      question: 'joined: {source.joined}.'\n      options: [ok]\n      when: ", StringComparison.Ordinal)
            .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123", StringComparison.Ordinal)
            .Replace("  - name: second\n", "  - name: second\n    dependsOn: [first]\n", StringComparison.Ordinal)
            .Replace("  - name: triage", "  - name: wait\n    type: orient\n    dependsOn: [second]\n  - name: third\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n    dependsOn: [wait]\n  - name: triage", StringComparison.Ordinal);
        using var made = flow = new OverSessions(Parse(text), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        if (resumed)
        {
            flow.Resume();
        }

        Assert.Equal("joined: [].", Assert.Single(flow.Engine.OpenQuestions, question => question.Kind == "pause").Problem);
        _ = flow.Answer("pause", "recover.mend", "ok");
        _ = flow.Answer(FlowQuestions.OlderIssue, "triage+3", "ignore");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.Equal(["a line dropped"], flow.Listed.Where(listed => listed.Decided is not null).Select(listed => listed.Title));
    }

    /// <summary>
    /// An issue that stops a step is said to block the work wherever a person is shown it: as its fix begins, in the run's
    /// words of its issues, in what is left for a person and in the run's report while the step is held, as a typed member
    /// beside the words - by what the triage's answer types, and never where it says blocks: false. A critical one that holds no
    /// step is said critical in each of them, with why, its solution and its days, while its fix is made. Red where a person has to
    /// read out of the issue's own prose that it holds the run.
    /// </summary>
    /// <param name="blocks">What the triage's answer says.</param>
    /// <param name="critical">Whether it says the issue critical.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AnIssueThatBlocksTheWork_IsSaidToWhereverItIsShown(bool blocks, bool critical)
    {
        var answer = Course("fix", "a hole in the parser");
        answer.Output!["blocks"] = blocks;
        answer.Output["critical"] = critical;
        answer.Output["why"] = "the parser stops, and it blocks everything";
        answer.Output["solution"] = "Parse each line once";
        answer.Output["days"] = 1;
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", answer);
        using var flow = new OverSessions(
            Parse(AsksAPerson.Replace("      type: orient\nsteps:", "      type: pause\n      question: '{run.preExisting} To build: {source.solution}.'\n      options: [ok]\nsteps:", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.EndsWith(" To build: Parse each line once.", Assert.Single(flow.Engine.OpenQuestions).Problem, StringComparison.Ordinal);

        const string Said = "This blocks the work: it has to be fixed before the run can go on. It holds 'think': the parser stops, and it blocks everything. The run fixes it at once, by its long-term solution: Parse each line once. Estimate: 1 day of a person's work.";
        var state = flow.Flow;
        var ids = FlowInstanceTree.Of(state);
        var held = FlowBlocker.Holding(state, ids);
        var report = FlowRunReport.Of(new FlowRunReportSource(flow.Layout, state));

        Assert.Equal(blocks ? [("think", "the parser stops, and it blocks everything", "a hole in the parser")] : [], held.Select(blocker => (blocker.Step, blocker.Why, blocker.Title)));
        Assert.Equal(blocks, flow.Said.Details.Any(said => said.Detail.StartsWith($"a hole in the parser. {Said} ", StringComparison.Ordinal)));
        Assert.Equal(blocks, Assert.Single(flow.Engine.OpenQuestions).Problem.Contains("being fixed, blocked the work of 'think' - ", StringComparison.Ordinal));
        Assert.Equal(blocks, FlowReports.LeftForAPerson(flow.Layout, state, null, FlowEngineState.NoEngine).Contains($"a hole in the parser. {Said}", StringComparer.Ordinal));
        Assert.Equal(blocks ? 1 : 0, report["blocking"]!.AsArray().Count);
        Assert.Equal(blocks, FlowRunReport.Text(report).Contains($"blocking the work:\n  a hole in the parser. {Said}", StringComparison.Ordinal));

        // The status, in words and as its document, and what a session answers with.
        var typed = blocks ? """[{"step":"think","why":"the parser stops, and it blocks everything","title":"a hole in the parser","solution":"Parse each line once","days":1}]""" : "[]";
        Assert.Equal(blocks, flow.Status(json: false).Details!.Any(line => line.Trim() == $"a hole in the parser. {Said}"));
        Assert.Equal(typed, JsonNode.Parse(flow.Status(json: true).Data[0])!["orchestrators"]![0]!["run"]!["blocking"]!.ToJsonString());
        Assert.Equal(typed, JsonNode.Parse(FlowReports.Document(FlowRunResult.Empty(HarnessExit.Success, "done") with { Blocking = held }))!["blocking"]!.ToJsonString());

        const string Urgent = "a hole in the parser. This is critical: the parser stops, and it blocks everything. The run fixes it at once, by its long-term solution: Parse each line once. Estimate: 1 day of a person's work.";
        typed = critical ? """[{"step":null,"why":"the parser stops, and it blocks everything","title":"a hole in the parser","solution":"Parse each line once","days":1}]""" : "[]";
        Assert.Equal(critical, flow.Said.Details.Any(said => said.Detail.StartsWith($"{Urgent} the issue", StringComparison.Ordinal)));
        Assert.Equal(critical, FlowReports.LeftForAPerson(flow.Layout, state, null, FlowEngineState.NoEngine).Contains(Urgent, StringComparer.Ordinal));
        Assert.Equal(critical, FlowRunReport.Text(report).Contains($"critical, and fixed at once:\n  {Urgent}", StringComparison.Ordinal));
        Assert.Equal(critical, flow.Status(json: false).Details!.Any(line => line.Trim() == Urgent));
        Assert.Equal(typed, report["critical"]!.ToJsonString());
        Assert.Equal(typed, JsonNode.Parse(flow.Status(json: true).Data[0])!["orchestrators"]![0]!["run"]!["critical"]!.ToJsonString());
        Assert.Equal(typed, JsonNode.Parse(FlowReports.Document(FlowRunResult.Empty(HarnessExit.Success, "done") with { Critical = FlowBlocker.Critical(state) }))!["critical"]!.ToJsonString());

        _ = flow.Answer("pause", "recover.mend", "ok");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Empty(FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)));
        Assert.Empty(FlowBlocker.Critical(flow.Flow));
    }

    /// <summary>
    /// The configuration answers the question beforehand, and nobody is asked: the run goes on to its end with no pause. Red
    /// where <c>answers</c> does not take the kind.
    /// </summary>
    [Theory]
    [InlineData("fix")]
    [InlineData("workaround")]
    [InlineData("plan")]
    [InlineData("ignore")]
    public async Task AnOlderIssueTheConfigurationAnswers_IsAskedOfNobody(string answer)
    {
        var definition = Parse(AsksAPerson.Replace("onAddress: recover", "onAddress: recover\n    answers:\n      olderIssue: " + answer, StringComparison.Ordinal));
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("plans", APlan)
            .On("triage", run => AsksAbout(run.Issue!.Title, workaround: true));
        using var flow = new OverSessions(definition, runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Empty(flow.Engine.OpenQuestions);
        Assert.Equal(answer is "fix" or "workaround", runner.Started.Any(started => started.Instance == "recover.mend"));
        Assert.Equal(answer == "plan", Assert.Single(flow.Questions).Plan is not null);
        Assert.Equal(
            answer switch
            {
                "fix" => [],
                "workaround" => [("workaround", "the configuration")],
                _ => [(answer, "the configuration")],
            },
            flow.Listed.Select(listed => (listed.Decided!.Answer, listed.Decided.By)));
    }

    /// <summary>
    /// An issue asked of a person is fixed at once, its question withdrawn, where a step then stops on the same issue: the
    /// later triage names it, as its duplicate or as one of the same cause. Red where the stopped step would wait for a
    /// person nobody has to ask any more.
    /// </summary>
    /// <param name="course">What the later triage answers.</param>
    /// <param name="field">The member that names the issue.</param>
    [Theory]
    [InlineData("duplicate", "duplicates")]
    [InlineData("join", "joins")]
    public async Task AnIssueAskedOfAPerson_IsFixedAtOnce_WhereItStopsAStepAfterAll(string course, string field)
    {
        var blocked = Naming(course, "the parser stops here", field, "triage");
        blocked.Output!["blocks"] = true;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => run.Issue!.Blocks ? blocked : AsksAbout(run.Issue.Title));
        using var flow = new OverSessions(Parse(TwoReporters.Replace("onPreExisting: triage\n  - name: triage", "onPreExisting: triage\n    dependsOn: [first]\n  - name: triage", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        var withdrawn = Assert.Single(flow.Questions);
        Assert.Equal(("withdrawn", "second"), (withdrawn.State, withdrawn.Blocks?.Step));
        const string Told = "This blocks the work: it has to be fixed before the run can go on. It holds 'second': not related to the work. The run fixes it at once, by its long-term solution: Parse each line once. Estimate: 2.5 days of a person's work.";
        Assert.StartsWith($"{Told}\nAn older problem", withdrawn.ProblemShown!.Happened, StringComparison.Ordinal);
        Assert.Contains("It was there before this run.\n", withdrawn.ProblemShown.Happened, StringComparison.Ordinal);
        Assert.DoesNotContain("stops nothing", withdrawn.ProblemShown.Happened, StringComparison.Ordinal);
        Assert.Contains(flow.Said.Details, said => said.Detail.StartsWith($"the parser stops here. {Told} the issue 'triage' was sent to fix", StringComparison.Ordinal));
        Assert.Equal("fix", flow.Engine.Instances["triage"].Output!["course"]!.GetValue<string>());
        Assert.Equal(["triage"], flow.VisitsRaisedBy().Distinct());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["second+2"].State);
    }

    /// <summary>
    /// An issue that ended ignored, answered with a plan, listed or sent to the next round is fixed after all where a step then stops on it, or one finds it critical: the
    /// later triage names it as its duplicate, the one fix settles both and the stopped step runs again - whether it was answered before the later triage began, while that one ran, or after that one ended. The run says
    /// it fixed, and a session that takes the run up says the same. Red where a repeat is settled by the decision alone, for the
    /// step then stays stopped, and where a resume says the issue listed as well.
    /// </summary>
    /// <param name="answered">When the first triage's issue was decided against the later one.</param>
    /// <param name="urgent">Which of the two the later triage says.</param>
    [Theory]
    [InlineData("before", "blocks")]
    [InlineData("before", "critical")]
    [InlineData("while", "blocks")]
    [InlineData("after", "blocks")]
    [InlineData("listed", "blocks")]
    [InlineData("listed", "critical")]
    [InlineData("listed after", "blocks")]
    [InlineData("next", "blocks")]
    [InlineData("planned", "blocks")]
    public async Task AnIssueIgnoredOrListed_IsFixedAfterAll_WhereAStepStopsOnIt(string answered, string urgent)
    {
        const string Tells = """
              - name: notes
                type: create-agent
                agent: scribe
                takesIssues: true
                dependsOn: [second]
              - name: tell
                type: pause
                dependsOn: [notes]
                question: '{run.preExisting}'
                options: [ok]
              - name: tell-again
                type: pause
                dependsOn: [tell]
                question: '{run.preExisting}'
                options: [ok]
              - name: triage
            """;
        var blocks = urgent == "blocks";
        var text = TwoReporters
            .Replace("  - name: triage", Tells, StringComparison.Ordinal)
            // Its tree is the commit it names, as the shipped triage's is: one that held a read of the main tree would keep the
            // step that makes the scribe from it, and that one, waiting to write it, the second triage the first waits for.
            .Replace("onAddress: recover", "onAddress: recover\n    commit: abc123" + (answered == "while" ? string.Empty : $"\n    answers:\n      olderIssue: {(answered == "planned" ? "plan" : "ignore")}")
                + "\n  - name: plans\n    type: reason\n    prompt: plan.md\n    outputs: plan.json\n    raised: plan\n    onPreExisting: triage", StringComparison.Ordinal);

        if (answered is "before" or "listed" or "next" or "planned")
        {
            text = text.Replace("  - name: second\n", "  - name: second\n    dependsOn: [first, wait]\n", StringComparison.Ordinal)
                .Replace("  - name: second\n", "  - name: wait\n    type: orient\n    dependsOn: [first]\n  - name: second\n", StringComparison.Ordinal);
        }

        var repeat = Naming("duplicate", "the parser stops here", "duplicates", answered switch { "listed" => "pe-1", "next" => "nx-1", _ => "triage" });
        repeat.Output![urgent] = true;
        repeat.Output["solution"] = "Read each line whole";
        repeat.Output["days"] = 4;
        var handed = -1;
        OverSessions flow = null!;
        var runner = new FakeRunner()
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .OnAsync("wait", (_, over) => flow.AfterAsync(over, "triage", FlowInstanceState.Done, FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .On("plans", APlan)
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: blocks)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("notes", (FlowStepRun run) =>
            {
                handed = run.ToFile.Count;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
            })
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "a hole in the parser")
                {
                    var first = answered.StartsWith("listed", StringComparison.Ordinal) ? Course("list", run.Issue.Title)
                        : answered == "next" ? OwesNext(run.Issue.Title)
                        : AsksAbout(run.Issue.Title);
                    return answered is "after" or "listed after" ? await flow.AfterAsync(over, "triage+2", FlowInstanceState.Done, first) : first;
                }

                return answered == "while" ? await flow.AfterAsync(over, "triage", FlowInstanceState.Done, repeat) : repeat;
            });

        if (answered is "while" or "after" or "listed after")
        {
            // The first triage is the first made: the second reports once it runs.
            text = text.Replace("  - name: second\n", "  - name: second\n    dependsOn: [first]\n", StringComparison.Ordinal);
        }

        using var made = flow = new OverSessions(Parse(text), runner, new KeepingIssues());
        var session = flow.Begun();

        if (answered == "while")
        {
            await flow.Watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Paused)
                && snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Running));
            // Offered to the loop, which is under way: an answer given it at once would change the run beside its turn.
            var older = Assert.Single(flow.Engine.OpenQuestions, question => question.Kind == FlowQuestions.OlderIssue && question.AskedBy(flow.Engine) == "triage");
            Assert.Equal(FlowHandedOver.Taken, (await flow.Engine.Weighed(flow.Engine.OfferAnswerAsync(older.Id, "ignore"))).How);
        }

        Assert.Equal(FlowRunStatus.Paused, (await flow.Engine.Ends(session)).Status);
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.Equal(("fix", "triage+2"), (Said("course"), Said("fixedFor")));
        Assert.Equal(answered is "listed" or "listed after" or "next" ? "Read each line whole" : "Parse each line once", Said("solution"));
        Assert.Equal(blocks, flow.Engine.Instances.ContainsKey("second+2"));

        // Said as its fix begins by the repeat's step and reason, and the solution that is built.
        Assert.Contains(flow.Said.Details, said => said.Detail.StartsWith(
            $"the parser stops here. {(blocks ? "This blocks the work: it has to be fixed before the run can go on. It holds 'second'" : "This is critical")}: not related to the work. The run fixes it at once, by its long-term solution: {Said("solution")}. Estimate: {(Said("solution") == "Read each line whole" ? "4" : "2.5")} days of a person's work. the issue 'triage' was sent to fix",
            StringComparison.Ordinal));

        // Nothing of it is handed to be filed, so no issue is filed that a fix has mended: what a workaround leaves alone is.
        Assert.Equal(0, handed);
        Assert.Null(flow.Engine.Instances["triage"].Output!["filedAs"]);

        // The steps after the one stopped ran again after it, so the question may be a later visit's.
        var tells = Assert.Single(flow.Engine.OpenQuestions);
        var (told, by) = (tells.Problem, tells.AskedBy(flow.Engine)!);
        Assert.Contains($"triage: fixed{(blocks ? ", blocked the work of 'second'" : string.Empty)} - a hole in the parser", told, StringComparison.Ordinal);
        Assert.DoesNotContain("listed", told, StringComparison.Ordinal);
        Assert.DoesNotContain("ignored", told, StringComparison.Ordinal);
        Assert.All(flow.Listed, listed => Assert.Null(listed.Decided));
        Assert.All(flow.Owed, owed => Assert.Equal("triage", owed.SettledBy));

        flow.Resume();
        _ = flow.Answer("pause", by, "ok");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(told, Assert.Single(flow.Engine.OpenQuestions).Problem);

        string Said(string member) => flow.Engine.Instances["triage"].Output![member]!.GetValue<string>();
    }

    /// <summary>
    /// The fix an urgent repeat asks of the issue it names is made, and once, wherever a crash cuts the run's writes - the issue
    /// asked of a person still, or answered <c>ignore</c> - the process ending at each write of a step in turn, that write never
    /// landing: the session that takes the run up fixes the issue and has the stopped step run again, as the run
    /// never cut does. Red where the fix is begun on a change the disk does not hold, or is lost between the question's
    /// withdrawal and the triage's end.
    /// </summary>
    /// <param name="answered">Whether the configuration answers the question <c>ignore</c>, rather than leaving it to a person.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUrgentRepeatsFix_IsMadeOnce_WhereverACrashCutsTheRunsWrites(bool answered)
    {
        var text = TwoReporters
            .Replace("  - name: second\n", "  - name: second\n    dependsOn: [first]\n", StringComparison.Ordinal)
            .Replace("  - name: triage", "  - name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true\n    dependsOn: [second]\n  - name: triage", StringComparison.Ordinal);
        var definition = Parse(answered ? text.Replace("onAddress: recover", "onAddress: recover\n    answers:\n      olderIssue: ignore", StringComparison.Ordinal) : text);
        var repeat = Naming("duplicate", "the parser stops here", "duplicates", "triage");
        repeat.Output!["blocks"] = true;

        for (var cut = 0; ; cut++)
        {
            var handed = 0;
            var runner = new FakeRunner()
                .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
                .On("second", run => run.Spelling == "second"
                    ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the parser stops here", blocks: true)])
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                .On("triage", run => run.Issue!.Blocks ? repeat : AsksAbout(run.Issue.Title))
                .On("notes", (FlowStepRun run) =>
                {
                    handed += run.ToFile.Count;
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
                });
            using var flow = new OverSessions(definition, runner, new KeepingIssues());
            flow.CutAt(cut);
            var status = await flow.SessionAsync();
            var wasCut = flow.Cut;

            if (wasCut)
            {
                flow.Resume();
                status = await flow.SessionAsync();
            }

            var visits = string.Join(", ", flow.VisitsRaisedBy());
            var steps = string.Join(", ", flow.Engine.Instances.Values.Select(step => $"{step.Spelling} {step.State}"));
            Assert.True(
                (status, visits, handed) == (FlowRunStatus.Done, "triage", 0)
                    && flow.Engine.Instances["triage"].Output!["course"]!.GetValue<string>() == "fix"
                    && flow.Engine.Instances["second+2"].State == FlowInstanceState.Done
                    && flow.Questions.All(question => question.State != "open"),
                $"cut at write {cut}: {status}, visits for [{visits}], {handed} filed, {steps}");

            if (cut > 0 && !wasCut)
            {
                // Every write of a step the run makes was cut at, in turn.
                break;
            }
        }
    }

    /// <summary>
    /// An answer that lists an issue it says stops a step, or is critical, has it fixed, as one that asks does: nothing urgent
    /// is left for later. Red where only <c>ask</c> is turned to a fix.
    /// </summary>
    [Theory]
    [InlineData("blocks")]
    [InlineData("critical")]
    public async Task AnUrgentIssueItsTriageLists_IsFixed(string urgent)
    {
        var answer = Course("list", "a hole in the parser");
        answer.Output![urgent] = true;
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: urgent == "blocks")] : []))
            .On("triage", answer);
        using var flow = new OverSessions(Parse(AsksAPerson), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Empty(flow.Listed);
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// An issue only its triage says stops the step, which the step's own report denies, holds nothing: the run waits by the
    /// report, so a person is asked as of any other. Critical beside it, it is fixed at once and told as critical, never as
    /// what holds the step. Red where a person is told that the run cannot go on for a step that went on.
    /// </summary>
    /// <param name="critical">Whether the triage says it critical too.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIssueOnlyItsTriageSaysBlocks_HoldsNoStep(bool critical)
    {
        var answer = AsksAbout("a hole in the parser");
        answer.Output!["blocks"] = true;
        answer.Output["critical"] = critical;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", answer);
        using var flow = new OverSessions(Parse(AsksAPerson.Replace("      type: orient\nsteps:", "      type: pause\n      question: is it mended?\n      options: [ok]\nsteps:", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(critical ? "pause" : FlowQuestions.OlderIssue, Assert.Single(flow.Engine.OpenQuestions).Kind);
        Assert.Empty(FlowBlocker.Holding(flow.Flow, FlowInstanceTree.Of(flow.Flow)));
        Assert.Equal(critical ? 1 : 0, FlowBlocker.Critical(flow.Flow).Count);
        Assert.DoesNotContain(flow.Said.Details, said => said.Detail.Contains("blocks the work", StringComparison.Ordinal));
    }

    /// <summary>
    /// The recovery reads the solution a person said yes to, its size, and that they did; of an issue fixed with nobody asked,
    /// the same solution, approved by none. Red where the diagnosis is left to work out another remedy than the approved one.
    /// </summary>
    /// <param name="critical">Whether the issue is critical, so nobody is asked.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRecovery_ReadsTheSolutionAPersonApproved(bool critical)
    {
        var answer = AsksAbout("a hole in the parser");
        answer.Output!["critical"] = critical;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", answer);
        using var flow = new OverSessions(
            Parse(AsksAPerson.Replace("      type: orient\nsteps:", "      type: pause\n      question: 'build: {source.solution}; at {source.size}; approved: {source.approved}; leaves: {source.leaves}.'\n      options: [ok]\nsteps:", StringComparison.Ordinal)),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        if (!critical)
        {
            _ = flow.Answer(FlowQuestions.OlderIssue, "triage", "fix");
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        }

        var told = Prose.Words(Assert.Single(flow.Engine.OpenQuestions).Problem);
        Assert.StartsWith("build: Parse each line once; at ", told, StringComparison.Ordinal);
        Assert.Contains("src/Lines.cs", told, StringComparison.Ordinal);
        Assert.EndsWith($"approved: {(critical ? "false" : "true")}; leaves: .", told, StringComparison.Ordinal);
    }

    /// <summary>
    /// An issue met after the step that takes the run's issues began holds what sends the work on - the commit, the push and
    /// the pull request after it - until it is decided and its fix ended, and nothing else. Red where the pull request opens
    /// while the question stands, or before the fix it is answered with.
    /// </summary>
    [Fact]
    public async Task AnIssueMetAfterTheTakerBegan_HoldsTheCommitThePushAndThePullRequest()
    {
        var definition = Parse(AsksAPerson.Replace(
            "  - name: tell\n    type: orient\n    dependsOn: [notes]\n",
            """
              - name: tell
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
                dependsOn: [notes]
              - name: beside
                type: orient
                dependsOn: [tell]
              - name: send
                type: commit
                message: done
                dependsOn: [beside]
              - name: out
                type: push
                dependsOn: [send]

            """,
            StringComparison.Ordinal));
        var runner = new FakeRunner()
            .On("tell", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => AsksAbout(run.Issue!.Title));
        using var flow = new OverSessions(definition, runner, new KeepingIssues());

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Contains("beside", runner.Started.Select(started => started.Instance));
        Assert.Equal([FlowWaits.IssuesDecided], flow.Flow.Steps.Single(step => step.Instance == "send").WaitsOn);

        _ = flow.Answer(FlowQuestions.OlderIssue, "triage", "fix");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["recover.mend", "send", "out"], runner.Started.TakeLast(3).Select(started => started.Instance));
    }

    /// <summary>
    /// A triage is handed what its answer would have filed, for the registries' door to judge as it answers: an answer that asks
    /// and gives a workaround gives what that leaves of the issue, one that gives none has nothing to file, and one whose issue is fixed whatever it asks gives none; where the run files nothing, no triage is
    /// handed it. Red where a person is asked about an issue nothing could file.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATriage_IsHandedWhatItsAnswerWouldFile_WhereTheRunFilesIssues(bool keeps)
    {
        FlowStepRun? asked = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", (FlowStepRun run) =>
            {
                asked = run;
                return AsksAbout(run.Issue!.Title);
            });
        using var flow = new OverSessions(Parse(AsksAPerson), runner, keeps ? new KeepingIssues() : null);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(keeps, asked!.MayFile is not null);

        if (asked.MayFile is { } mayFile)
        {
            Assert.Null(mayFile(AsksAbout("a hole in the parser").Output!));
            var answer = AsksAbout("a hole in the parser", workaround: true).Output!;
            Assert.Equal(("a hole in the parser", "Parse each line once"), (mayFile(answer)!.Title, mayFile(answer)!.Solution));
            answer["critical"] = true;
            Assert.Null(mayFile(answer));
        }
    }

    /// <summary>
    /// An issue whose triage says it stops a step, or is critical, is fixed with nobody asked, whatever course it gives; and
    /// one a person could not decide by - with no solution, no file, no days, a workaround that says not what it leaves - fails the triage, saying which.
    /// </summary>
    [Theory]
    [InlineData("critical", "true", null)]
    [InlineData("blocks", "true", null)]
    [InlineData("solution", "\" - \"", "its answer's issue cannot be asked of a person: its solution says nothing")]
    [InlineData("days", "0", "its answer's issue cannot be asked of a person: its days are not more than none: they are what the solution costs a person, in working days")]
    [InlineData("workaround", """{"does": "skip it", "days": 1, "leaves": " "}""", "its answer's issue cannot be asked of a person: its workaround says not what it leaves unsolved")]
    [InlineData("workaround", """{"does": "skip it", "days": 0, "leaves": "the line"}""", "its answer's issue cannot be asked of a person: its workaround's days are not more than none: they are what it costs a person, in working days")]
    [InlineData("size", """{"files": []}""", "its answer's issue cannot be asked of a person: its size names no file the solution touches")]
    [InlineData("priority", "\"high\"", "its answer's issue cannot be asked of a person: its priority is none of P0, P1, P2, P3, P4, P5")]
    public async Task AnAnswerThatAsks_IsHeldToWhatAPersonDecidesBy(string member, string value, string? error)
    {
        var answer = AsksAbout("a hole in the parser");
        answer.Output![member] = Output(value);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("a hole in the parser", blocks: member == "blocks")] : []))
            .On("triage", answer);
        using var flow = new OverSessions(Parse(AsksAPerson), runner);

        Assert.Equal(error is null ? FlowRunStatus.Done : FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(error, flow.Engine.Instances["triage"].Error);
        Assert.DoesNotContain(flow.Questions, question => question.Kind == FlowQuestions.OlderIssue);
        Assert.Equal(error is null, flow.Engine.Instances.ContainsKey("recover"));
    }

    /// <summary>
    /// A repository's older copy of the workflow - its triage answering no <c>solution</c>, no <c>days</c> and never
    /// <c>ask</c>, its step at the run's end taking no issues - runs as it did: an issue answered <c>fix</c> for being related
    /// alone is fixed, one answered <c>next</c> is owed the next round and one answered <c>list</c> is listed, with nobody asked,
    /// no answer refused and nothing filed. Red where one of the three courses is held to what only an answer that asks says.
    /// </summary>
    [Fact]
    public async Task AnOlderCopyOfTheWorkflow_WhoseTriageNeverAsks_RunsAsItDid()
    {
        var related = Course("fix", "a hole in the parser");
        related.Output!["blocks"] = false;
        related.Output["related"] = true;
        related.Output["critical"] = false;
        var next = OwesNext("a slow build");
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser"), Issue("a slow build"), Issue("a stale page")]))
            .On("triage", run => run.Issue!.Title switch
            {
                "a hole in the parser" => related,
                "a slow build" => next,
                _ => Course("list", run.Issue.Title),
            });
        var handed = -1;
        _ = runner.On("notes", (FlowStepRun run) =>
        {
            handed = run.ToFile.Count;
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
        });
        using var flow = new OverSessions(Parse(AsksAPerson.Replace("    takesIssues: true\n", string.Empty, StringComparison.Ordinal)), runner, new KeepingIssues());

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Empty(flow.Questions);
        Assert.All(flow.Engine.Instances.Values, instance => Assert.Equal((FlowInstanceState.Done, (string?)null), (instance.State, instance.Error)));
        Assert.Single(runner.Started, started => started.Instance == "recover.mend");
        Assert.Equal("a stale page", Assert.Single(flow.Listed).Title);
        Assert.Equal("a slow build", Assert.Single(flow.Owed).Title);
        Assert.Equal(0, handed);
    }

    /// <summary>
    /// Whether an issue of the run is undecided is asked of the issues that turned alone: a step reports k issues, all listed
    /// but the last, which a person is asked about, then k steps run one after another while the step that takes the issues
    /// waits for the answer - in work linear in k, counted by operations of the ordered sets admission keeps. One reasoning
    /// agent works at a time, so what is counted is the same every time. Red where each step's end judges every issue the run
    /// took again (FlowCoordinator.IssuesUndecided over every triage): k ends, each looking past k - 1 decided ones.
    /// </summary>
    [Fact]
    public async Task WhetherAnIssueIsUndecided_IsAskedOfWhatTurned_InWorkLinearInTheIssuesAndTheSteps()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var definition = Parse(
                    "name: flow\nmaxReasoningAgents: 1\nsteps:\n"
                    + "  - name: think\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n"
                    + string.Concat(Enumerable.Range(1, size).Select(at => $"  - name: {DeepFlow.Name("s", at)}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n"
                        + $"    dependsOn: [{(at == 1 ? "think" : DeepFlow.Name("s", at - 1))}]\n    onPreExisting: triage\n"))
                    + "  - name: notes\n    type: create-agent\n    agent: scribe\n    takesIssues: true\n    dependsOn: [think]\n"
                    + "  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
                var last = $"hole {size}";
                var runner = new FakeRunner()
                    .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]))
                    .On("triage", run => run.Issue!.Title == last ? AsksAbout(last) : Course("list", run.Issue.Title));

                // The advisor's answer comes where it is asked for, never beside the steps that go on, whose ends it would join or not.
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), startAsking: asking => asking());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Paused, end.Status);
                        Assert.Equal(FlowQuestions.OlderIssue, Assert.Single(coordinator.OpenQuestions).Kind);
                        Assert.Equal(FlowInstanceState.Done, coordinator.Instances[DeepFlow.Name("s", size)].State);
                        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["notes"].State);
                        Assert.Equal(size - 1, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Done));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// Whether an urgent repeat of an issue has one decided on fixed is asked of the one fix that could: k urgent repeats of an
    /// issue whose fix is done, the issue met again after it and ignored, then k repeats of that - in work linear in k, each
    /// operation of an ordered set one step. Red where each end of a repeat walks every urgent one of the issue: k times k.
    /// </summary>
    [Fact]
    public async Task RepeatsOfAnIssueIgnoredAfterItsFix_AreSettledPastItsUrgentOnes_InWorkLinearInBoth()
        => _ = await LinearWork.HoldsAsync(
            size =>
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
                      - name: third
                        type: reason
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                        dependsOn: [second]
                      - name: triage
                        type: reason
                        prompt: triage.md
                        outputs: pre-existing.json
                        raised: preExisting
                        onAddress: recover
                        answers:
                          olderIssue: ignore
                    """);
                var met = $"triage+{(size + 2).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                var runner = new FakeRunner()
                    .On("first", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 1 ? [Issue("the hole", blocks: true), .. Enumerable.Range(1, size).Select(at => Issue($"urgent {at}"))] : []))
                    // The steps after it run again once it is fixed, and meet the issues then.
                    .On("second", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 2 ? [Issue("the hole")] : []))
                    .On("third", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked == 2 ? [.. Enumerable.Range(1, size).Select(at => Issue($"more {at}"))] : []))
                    .On("triage", run =>
                    {
                        if (run.Issue!.Title == "the hole")
                        {
                            return run.Spelling == met ? AsksAbout("the hole") : Course("fix", "the hole");
                        }

                        var urgent = run.Issue.Title.StartsWith("urgent", StringComparison.Ordinal);
                        var repeat = Naming("duplicate", run.Issue.Title, "duplicates", urgent ? "triage" : met);
                        repeat.Output!["critical"] = urgent;
                        repeat.Output["solution"] = "Read each line whole";
                        repeat.Output["days"] = 1;
                        return repeat;
                    });
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), startAsking: asking => asking());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.True(end.Status == FlowRunStatus.Done, string.Join("; ", coordinator.OpenQuestions.Select(question => $"{question.Kind} of {question.Instance}: {question.Problem}")));
                        Assert.Equal("ignore", coordinator.Instances[met].Output!["course"]!.GetValue<string>());
                        Assert.Equal((2 * size) + 2, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Done));
                        Assert.Equal(1, coordinator.Instances.Values.Count(instance => instance.Place.IsRecovery));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// A repository that keeps no issues has what a workaround leaves in the run's own list alone, with the best solution and what
    /// is still open. Red where that is said nowhere for want of a registry, or the step at the run's end is handed what it cannot file.
    /// </summary>
    [Fact]
    public async Task WhereTheRepositoryKeepsNoIssues_WhatAWorkaroundLeaves_IsInTheRunsList_WithItsSolution()
    {
        var handed = -1;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => AsksAbout(run.Issue!.Title, workaround: true))
            .On("notes", (FlowStepRun run) =>
            {
                handed = run.ToFile.Count;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
            });
        using var flow = new OverSessions(Parse(AsksAPerson), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer(FlowQuestions.OlderIssue, "triage", "workaround");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(0, handed);
        var listed = Assert.Single(flow.Listed);
        Assert.Equal("what it is. Best solution: Parse each line once.", listed.Description);
        Assert.Equal(new PreExistingDecision("workaround", "a person", Leaves: "The last line is still dropped"), listed.Decided);
        Assert.Null(flow.Engine.Instances["triage"].Output!["filedAs"]);
    }

    /// <summary>
    /// A triage whose tree is the commit it names holds nothing of the main tree, so a fold goes on beside it: it reads that
    /// commit alone, whatever the fold writes. Red where the claim is back, for a finished item's fold then waits for the
    /// triage of an issue it has nothing to do with.
    /// </summary>
    [Fact]
    public void AStepWhoseTreeIsTheCommitItNames_ClaimsNoReadOfTheMainTree()
    {
        var step = new WorkflowStep { Name = "triage", Type = "reason" };

        Assert.Equal([new FlowClaim(FlowClaims.Main, FlowClaimKind.Read), new FlowClaim("a1", FlowClaimKind.Write)], FlowClaims.Of(step, new RunnerFacts(), "a1"));
        Assert.Equal([new FlowClaim("a1", FlowClaimKind.Write)], FlowClaims.Of(step with { Commit = "abc123" }, new RunnerFacts(), "a1"));
    }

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
        var runner = new FakeRunner();
        var joined = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage");
                }

                await joined.Hand(over);
                return Course("fix", run.Issue.Title);
            })
            .On("diagnose", run =>
            {
                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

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
    /// of its own is raised for it, the run's records saying why, finding the issues the run holds with the join left out
    /// where it looks them up, and what that triage answers is what becomes of it.
    /// </summary>
    [Fact]
    public async Task AnIssueJoinedToOneThatEndsWithoutAFix_IsTriagedAgainOnItsOwn()
    {
        var definition = Parse(OneCause);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        IReadOnlyList<string>? found = null;
        var runner = new FakeRunner();
        var joined = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                switch (run.Spelling)
                {
                    case "triage+2":
                        return Joins(run.Issue!.Title, "triage");
                    case "triage":
                        await joined.Hand(over);
                        return Course("list", run.Issue!.Title);
                    default:
                        found = await run.Issues!(null, TestContext.Current.CancellationToken);
                        return Course("list", run.Issue!.Title);
                }
            });
        var said = new Said();
        var watched = new Watched(runner.Starts, said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal([("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("triage+3", "the second hole")], runner.Started);
        Assert.Contains(("triage+2", "the issue 'the second hole' is triaged again on its own: 'triage', whose root cause it joined, ended without a fix"), said.Details);
        Assert.Equal("Triage it." + TriageLooks, prompts["triage+3"]);

        // The listed issue is found unmarked - it ended without a fix, so it may not be joined - and the join is left out.
        Assert.Equal(["pe-1: listed - the first hole (src/Parser.cs)"], found);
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
        var runner = new FakeRunner();
        var diagnosing = new StepStarts.Gate(runner.Starts);
        var joined = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "the first hole")
                {
                    return Course("fix", run.Issue.Title);
                }

                await diagnosing.Hand(over);
                return Joins(run.Issue.Title, "triage");
            })
            .OnAsync("diagnose", async (run, over) =>
            {
                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                if (run.Spelling == "recover.diagnose")
                {
                    diagnosing.TrySetResult();
                    await joined.Hand(over);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var said = new Said();
        var watched = new Watched(runner.Starts, said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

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
        var runner = new FakeRunner();
        var joined = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole")]))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage");
                }

                await joined.Hand(over);
                return Course("fix", run.Issue.Title);
            });
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("recover", coordinator.Said(coordinator.Instances["second"].LeftBy));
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
            .On("triage", run => run.Spelling == "triage" ? Naming(course, run.Issue!.Title, field, named) : Course("list", run.Issue!.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var triage = coordinator.Instances["triage"];
        Assert.Equal(FlowInstanceState.Failed, triage.State);
        Assert.Equal(HarnessExit.ConfigInvalid, triage.Exit);
        Assert.Equal(error, triage.Error);
    }

    /// <summary>
    /// A reason step that reports issues and a triage look the issues the run holds up as they work (search_issues): a
    /// triage only those taken before its own - one still being triaged with its triage's id, marked as one it may join -
    /// those whose line as it reads it, its marks among it, holds the text it gives, case folded, and none where none does;
    /// the first triage, and the step that reported them before either was taken, find none - nor does the first triage
    /// once the later has ended and the tally holds its issue listed, for it was taken after the first. Red where the
    /// tally's lines are given whatever triage took them (TakenIssues.Lines without WasTakenBefore), or the text is matched
    /// against a line without its marks, so a look for 'may join' finds nothing the agent was shown marked so.
    /// </summary>
    [Fact]
    public async Task AReportingStepAndATriage_LookUpTheIssuesTheRunHolds_ATriageThoseTakenBeforeItsOwn()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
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
        var cancel = TestContext.Current.CancellationToken;
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var runner = new FakeRunner();
        var looked = new StepStarts.Gate(runner.Starts);
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        _ = runner
            .OnAsync("think", async run =>
            {
                found["think"] = await run.Issues!(null, cancel);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]);
            })
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Spelling == "triage")
                {
                    found["triage"] = await run.Issues!(null, cancel);
                    await looked.Hand(over);

                    // The later has ended, its issue listed in the tally: taken after this one's, it is not found.
                    await watched.Seen.WaitAsync(over);
                    found["again"] = await run.Issues!(null, cancel);
                }
                else
                {
                    found[run.Spelling] = await run.Issues!(null, cancel);
                    found["FIRST"] = await run.Issues!("FIRST", cancel);
                    found["third"] = await run.Issues!("third", cancel);
                    found["MAY JOIN"] = await run.Issues!("MAY JOIN", cancel);
                    looked.SetResult();
                }

                return Course("list", run.Issue!.Title);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

        const string first = "triage: being triaged - the first hole (src/Parser.cs) [may join]";
        Assert.Equal([], found["think"]);
        Assert.Equal([], found["triage"]);
        Assert.Equal([], found["again"]);
        Assert.Equal("list", coordinator.Instances["triage+2"].Output?["course"]?.GetValue<string>());
        Assert.Equal([first], found["triage+2"]);
        Assert.Equal([first], found["FIRST"]);
        Assert.Equal([], found["third"]);
        Assert.Equal([first], found["MAY JOIN"]);
    }

    /// <summary>
    /// A look marks an issue '[may join]' by the door's own rule for the id its line shows: of two triages taken before the
    /// asking one, one listing its issue and one owing it the next round, both ending after the asking one's attempt began,
    /// the look finds each under the id the run gave it - pe-1, nx-1 - with no mark, for no triage holds either, and an
    /// answer joining that id fails the asking triage's step, saying so. Red where the mark is read from the triage that
    /// took the issue, which had not ended as the asking one began, so the agent is told to join an id the door refuses.
    /// </summary>
    /// <param name="joins">The id the asking triage's answer joins.</param>
    [Theory]
    [InlineData("pe-1")]
    [InlineData("nx-1")]
    public async Task AnIssueListedOrOwedTheNextRound_AfterTheAskingTriageBegan_IsFoundWithNoMark_AndAJoinToItsIdIsRefused(string joins)
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 3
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
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var askerBegan = new StepStarts.Gate(runner.Starts);
        var watched = new Watched(runner.Starts, null, _ => false);
        IReadOnlyList<string> found = [];
        var next = (JsonObject)Course("next", "a slow build").Output!.DeepClone();
        next["size"] = new JsonObject
        {
            ["files"] = new JsonArray("src/Parser.cs"),
            ["build"] = "the leg the parser tests build",
            ["measureFirst"] = new JsonArray("the parser's cells of the universe"),
        };
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a slow build"), Issue("a dead link")]))
            .OnAsync("triage", async (run, over) =>
            {
                switch (run.Spelling)
                {
                    case "triage":
                        // Both earlier triages end once the asking one's attempt has begun, the listing one first.
                        await askerBegan.Hand(over);
                        return Course("list", run.Issue!.Title);
                    case "triage+2":
                        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Done)).WaitAsync(cancel);
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: next.DeepClone());
                    default:
                        askerBegan.SetResult();
                        await watched.Until(BothTriaged).WaitAsync(cancel);
                        found = await run.Issues!(null, cancel);
                        return Joins(run.Issue!.Title, joins);
                }
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

        Assert.Equal(["pe-1: listed - a broken test (src/Parser.cs)", "nx-1: next round - a slow build (src/Parser.cs)"], found);
        var asking = coordinator.Instances["triage+3"];
        Assert.Equal(
            (FlowInstanceState.Failed, (int?)HarnessExit.ConfigInvalid, $"its answer joins '{joins}', which names no triage of the run's: joins names the id of an issue being triaged, being fixed or fixed"),
            (asking.State, asking.Exit, asking.Error));
    }

    /// <summary>
    /// No issue is pushed into a triage's prompt: k issues one step reports, each triaged by a reason step one after
    /// another, give prompts that grow by the same words for each triage - the fixed words that send it to search_issues -
    /// in the engine's work linear in k. Red where each triage is told, at the end of its prompt, every issue taken before
    /// its own: the words, and the work that writes them, grow with k for each.
    /// </summary>
    [Fact]
    public async Task TheTriagesOfManyIssues_AreSentToLookThemUp_InWordsAndWorkLinearInTheIssues()
    {
        var words = new Dictionary<int, long>();

        _ = await LinearWork.HoldsAsync(
            size =>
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
                long told = 0;
                var runner = new FakeRunner()
                    .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]))
                    .On("triage", run =>
                    {
                        // What the row reads of a prompt is no step of the engine's.
                        _ = Interlocked.Add(ref told, DssHarness.Core.Work.Uncounted(() => FlowTemplate.Joined(run.Prompts!["prompt"]).Length));
                        return Course("list", run.Issue!.Title);
                    });
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named == "work.md" ? "Do the work." : "Triage it.");

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(size, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Done));
                        words[size] = Interlocked.Read(ref told);
                        return true;
                    });
                };
            },
            10,
            operations: true);

        // The first triage is sent to look by nothing - none was taken before it - and every other by the same words.
        Assert.Equal(new long[] { 10 * "Triage it.".Length + 9 * TriageLooks.Length, 20 * "Triage it.".Length + 19 * TriageLooks.Length, 30 * "Triage it.".Length + 29 * TriageLooks.Length }, LinearWork.Grows(size => words[size], 10, "the words of the triages' prompts"));
    }

    /// <summary>
    /// Whether a visit at work fixes the issue a triage sends to fix already is asked of what holds that issue: k issues one
    /// step reports, each sent to fix, whose visits all stand at work side by side - each diagnosis waiting for the one
    /// reasoning agent, which the triages take first - cost the run work linear in k. Red where each fix sent goes over every
    /// visit at work and the issues each fixes (FlowCoordinator.FixWaitsFor asking FlowRunKept.FixingIssue alone): k fixes, each meeting
    /// up to k visits.
    /// </summary>
    [Fact]
    public async Task WhetherAVisitAtWorkFixesAnIssueAlready_IsAskedOfWhatHoldsTheIssue_InWorkLinearInTheFixes()
        => _ = await LinearWork.HoldsAsync(
            size =>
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
                    .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]))
                    .On("triage", run => Course("fix", run.Issue!.Title));
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's: every triage began before any
                    // diagnosis did, so each fix was sent while the visits of all before it stood at work.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(
                            [.. Enumerable.Repeat("triage", size), .. Enumerable.Repeat("diagnose", size)],
                            runner.Started.Select(started => started.Instance.Contains("diagnose", StringComparison.Ordinal) ? "diagnose" : started.Instance.Split('+')[0]).Where(started => started != "think"));
                        Assert.Equal(size, coordinator.Instances.Values.Count(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// Fixes that wait cost the run work linear in how many wait, however many passes they wait through: k steps that report
    /// one issue, each sent to fix, taken one visit after another; and two steps that each report the same k issues, each
    /// issue's second fix waiting for its first. Every one is taken, one visit of an issue at a time. Red where each pass
    /// asks every fix that waits (FlowCoordinator.DrainPendingFixes): k passes, each over up to k fixes; and, of one issue,
    /// where a visit is counted or finds what it goes on from over every triage that holds the issue
    /// (FlowCoordinator.MetAfterItsFix, FlowCoordinator.ThreadOf): k visits, each over k triages; and where what a fix waits
    /// for is asked of every triage that holds its issue (FlowCoordinator.FixWaitsFor), not of the visits kept by the issue;
    /// and where each reporter sent back has what depends on every step of the flow read again (FlowCoordinator.ResetBy).
    /// Each is taken in the order its triage ended.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FixesThatWait_AreAskedAgainAsTheVisitEachWaitsForTurns_InWorkLinearInTheFixes(bool oneIssue)
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var (reporters, issues) = oneIssue ? (size, 1) : (2, size);
                var runner = new FakeRunner().On("triage", run => Course("fix", run.Issue!.Title));

                foreach (var at in Enumerable.Range(1, reporters))
                {
                    _ = runner.On($"think{at}", asked => asked == 1
                        ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, issues).Select(of => Issue($"hole {of}", blocks: true))])
                        : FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                var coordinator = TestAdvice.Coordinator(Parse(Reporters(reporters)), runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        var visits = coordinator.Instances.Values.Where(instance => instance.Place.IsRecovery && instance.Step.IsGroup).ToList();
                        Assert.Equal(reporters * issues, visits.Count(visit => visit.State == FlowInstanceState.Done));
                        Assert.Equal(visits.Count, visits.Select(visit => visit.RaisedBy).Distinct().Count());

                        // Each visit was raised by the triage that ended next of those whose fix was still to be taken.
                        var raised = visits.OrderBy(visit => visit.MadeAt).Select(visit => visit.RaisedBy!.EndedIn).ToList();
                        Assert.Equal(raised.Order(), raised);
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// Fixes of several issues that each mend one more issue, the same - k triages of it repeat k other issues, one each -
    /// are taken one at a time, in the order their triages ended, in work linear in k: each was visited once, failed and was
    /// answered retry, and one session takes them all. The 2k reports are the items of one forEach, so the flow is the same at
    /// every k and what is counted is what waits, never what the definition declares. Red where every one of them is asked again as each visit ends
    /// (FlowCoordinator.FixTurns): k visits, each over k fixes; and where a fix looks for a visit at work on its own issue
    /// alone (FlowCoordinator.FixWaitsFor): all are at work at once.
    /// </summary>
    [Fact]
    public async Task FixesThatEachMendOneMoreIssue_TakeTurnsAtIt_InWorkLinearInTheFixes()
    {
        var opened = new List<OverSessions>();

        try
        {
            _ = await LinearWork.HoldsMadeAsync(
                async size =>
                {
                    var triaged = new List<string>();
                    var (repeated, diagnosed) = (0, 0);
                    var runner = new FakeRunner()
                        .On("triage", run =>
                        {
                            if (run.Issue!.Title == "a hole in the parser")
                            {
                                return Naming("duplicate", run.Issue.Title, "duplicates", triaged[repeated++]);
                            }

                            triaged.Add(run.Spelling);
                            return Course("fix", run.Issue.Title);
                        })
                        .On("diagnose", (FlowStepRun _) => ++diagnosed <= size
                            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found")
                            : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                        .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Listed(2 * size)))
                        .On("think", (FlowStepRun run) => run.Visit == 1
                            ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(run.Index < size ? $"hole {run.Index + 1}" : "a hole in the parser", blocks: true)])
                            : FlowStepResult.Ended(passed: true, HarnessExit.Success));

                    var flow = new OverSessions(Parse(ItemReporters(0)), runner);
                    opened.Add(flow);
                    Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
                    Assert.Equal((size, size), (triaged.Count, repeated));

                    foreach (var asking in flow.Engine.OpenQuestions.Select(question => question.AskedBy(flow.Engine)!).ToList())
                    {
                        _ = flow.Answer("failure", asking, "retry");
                    }

                    return async () =>
                    {
                        var ended = await flow.SessionAsync();

                        _ = DssHarness.Core.Work.Uncounted(() =>
                        {
                            Assert.Equal(FlowRunStatus.Done, ended);
                            Assert.Equal(triaged.Concat(triaged), flow.VisitsRaisedBy());

                            var again = flow.Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).OrderBy(visit => visit.MadeAt).Skip(size).ToList();
                            Assert.All(again.Skip(1).Zip(again), pair => Assert.True(pair.Second.EndedIn < flow.Engine.Instances[$"{pair.First.Spelling}.diagnose"].AttemptBegan));
                            return true;
                        });
                    };
                },
                10,
                operations: true);
        }
        finally
        {
            foreach (var flow in opened)
            {
                flow.Dispose();
            }
        }
    }

    /// <summary>
    /// A fix waits for a visit at work on an issue its own visit would mend too, though its own issue is another: the lexer's
    /// fix mends the parser, whose second report repeats it, and the parser's own visit still stands, asked about, as the
    /// lexer's is answered retry - so the lexer's next waits for that visit, its record saying for what, and, once both are
    /// answered, the parser's is taken first, its triage the first to end, and the lexer's once it is over. The same over a
    /// resume. Red where a fix waits only for a visit on its own issue (FlowCoordinator.FixWaitsFor over
    /// NamedFixes.OfSource): the lexer's visit is made beside the parser's.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records once the fix waits.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFixThatMendsAnotherIssueToo_WaitsForTheVisitAtWorkOnThatIssue(bool resumed)
    {
        static Func<int, FlowStepResult> Blocked(string title)
            => asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("think1", Blocked("a hole in the parser"))
            .On("think2", Blocked("a hole in the lexer"))
            .On("think3", Blocked("a hole in the parser"))
            .On("triage", run => run.Spelling == "triage+3" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage+2") : Course("fix", run.Issue!.Title))
            .On("diagnose", run => run.Spelling is "recover.diagnose" or "recover+2.diagnose" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var flow = new OverSessions(Parse(Reporters(3)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(["triage", "triage+2"], flow.VisitsRaisedBy());
        Assert.Contains(("triage+2", "the issue 'a hole in the lexer' waits for 'recover' to end, which fixes 'a hole in the parser' already, as its own visit would too"), flow.Said.Details);

        if (resumed)
        {
            flow.Resume();
        }

        _ = flow.Answer("failure", "recover", "retry");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+2", "triage", "triage+2"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+3"].EndedIn < flow.Engine.Instances["recover+4.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// A fix that waits whose visit would mend another issue too - a triage of that issue joined it - goes before a fix of
    /// that issue whose triage ended later, though nothing at work holds the later one: the lexer's second fix waits for its
    /// first visit, a triage of the parser joins that second fix, and a later triage of the parser, which joined the first
    /// fix while it was diagnosing, is given a visit of its own as that first visit ends - in the very pass that frees the
    /// lexer's second. The two are taken in the order their triages ended, the parser's waiting for the lexer's, in the
    /// session that drives the run and in one that takes it up from its records alike. Red where a fix is filed beside one
    /// that waits only where its own visit would fix that one's issue, never where that one's visit would fix its own
    /// (FlowCoordinator.MendsBesideAFixThatWaits over IssueNamedFixes.Waiting): the parser's visit is made at once, and the
    /// lexer's waits for it.
    /// </summary>
    /// <param name="resumed">Whether the run pauses as the first visit ends and another engine takes it up from its records.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFixThatWaitsAndWouldMendAnIssueToo_GoesBeforeALaterFixOfThatIssue(bool resumed)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        static FlowStepResult Reports(string title)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)]);
        OverSessions? flow = null;

        // The lexer's first fix diagnoses while its second waits for it, a triage of the parser joins the second, and
        // another joins the first: the first's diagnosis ends once all four have ended.
        var runner = new FakeRunner()
            .On("think1", run => run.Spelling == "think1" ? Reports("a hole in the lexer") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "recover.diagnose", FlowInstanceState.Running, Reports("a hole in the lexer")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "triage+2", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .OnAsync("think4", async (run, over) => run.Spelling == "think4" ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .On("triage", run => run.Spelling switch
            {
                "triage+3" => Joins(run.Issue!.Title, "triage+2"),
                "triage+4" => Joins(run.Issue!.Title, "triage"),
                _ => Course("fix", run.Issue!.Title),
            })
            .OnAsync("diagnose", async (run, over) => run.Spelling == "recover.diagnose" ? await flow!.AfterAsync(over, "triage+4", FlowInstanceState.Done, ended) : ended)
            .On("mend", run =>
            {
                if (resumed && run.Spelling == "recover.mend")
                {
                    flow!.Engine.RequestPause("interrupt");
                }

                return ended;
            });
        using var sessions = flow = new OverSessions(Parse(MendingReporters(4)), runner);
        var waits = ("triage+2", "the issue 'a hole in the lexer' waits for 'recover' to end, which fixes it already for another step it stopped");

        if (resumed)
        {
            // The first visit ends as the run pauses: nothing is given to the recovery until the next session.
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Contains(waits, flow.Said.Details);
            Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["recover"].State);
            Assert.Equal(["triage"], flow.VisitsRaisedBy());
            flow.Resume();
        }

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        if (!resumed)
        {
            Assert.Contains(waits, flow.Said.Details);
        }

        // The later triage of the parser is given its own visit as the first ends, and filed beside the lexer's second,
        // which would fix its issue too: never taken before it.
        Assert.Contains(("triage+4", "the issue 'a hole in the parser' is given a visit of its own: 'triage', whose root cause it joined, was fixed by a visit whose diagnosis began before it joined"), flow.Said.Details);
        Assert.Contains(("triage+4", "the issue 'a hole in the parser' waits to be given to the recovery, in the order the triages of what it fixes ended"), flow.Said.Details);
        Assert.Equal(["triage", "triage+2", "triage+4"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+2"].EndedIn < flow.Engine.Instances["recover+3.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// Two fixes that each mend the same two issues more never hold one while they wait for the other: the lexer's and the
    /// scanner's fixes are each repeated by a report of the parser and one of the printer, both visits failed, and the
    /// scanner's is answered retry first - the lexer's triage ended first, so its visit goes first at both issues, and the
    /// scanner's once it is over: where it ends done, where it fails again and the one more it is asked for is past its
    /// bound, so no visit of it is at work, and where the run is stopped while it works - the stop gives the scanner's none,
    /// for the visit it stopped runs again, and the session that takes the run up ends that one before the scanner's. The
    /// same between two sessions and over a resume. Red where a fix waits only for a visit on its own issue (FlowCoordinator.FixWaitsFor),
    /// and where what waits is not asked again as a failed visit is answered (PendingFixes.TurnedBy): the scanner's is made beside
    /// the lexer's, or never.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records once both were asked for.</param>
    /// <param name="first">What becomes of the visit that goes first: it ends <c>done</c>, <c>fails</c> again, the last its bound allows, or <c>stops</c> with the run.</param>
    [Theory]
    [InlineData(false, "done")]
    [InlineData(false, "fails")]
    [InlineData(false, "stops")]
    [InlineData(true, "done")]
    [InlineData(true, "fails")]
    [InlineData(true, "stops")]
    public async Task TwoFixesThatMendTheSameTwoIssues_GoOneAfterTheOther_WhicheverWasAskedForFirst(bool resumed, string first)
    {
        var stopped = false;
        OverSessions? run = null;
        string[] issues = ["a hole in the lexer", "a hole in the scanner", "a hole in the parser", "a hole in the printer", "a hole in the printer", "a hole in the parser"];
        var runner = new FakeRunner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("triage", triage => triage.Spelling switch
            {
                // The parser and the printer each repeat the lexer's issue, then the scanner's, met in opposite orders.
                "triage+3" or "triage+4" => Naming("duplicate", triage.Issue!.Title, "duplicates", "triage"),
                "triage+5" or "triage+6" => Naming("duplicate", triage.Issue!.Title, "duplicates", "triage+2"),
                _ => Course("fix", triage.Issue!.Title),
            })
            .OnAsync("diagnose", async (diagnosis, ended) =>
            {
                if (first == "stops" && diagnosis.Spelling == "recover+3.diagnose" && !stopped)
                {
                    // The run is stopped while the visit is at work; what its step would answer never comes.
                    stopped = true;
                    run!.Engine.RequestStop();
                    return await never.Hand(ended);
                }

                return diagnosis.Spelling is "recover.diagnose" or "recover+2.diagnose" || first == "fails" && diagnosis.Spelling == "recover+3.diagnose"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found")
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        foreach (var (at, title) in issues.Index())
        {
            _ = runner.On($"think{at + 1}", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }

        using var flow = run = new OverSessions(Parse(Reporters(issues.Length).Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 2", StringComparison.Ordinal)), runner);
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+2"], flow.VisitsRaisedBy());
        Assert.Equal(issues.Length, flow.Engine.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Done));

        // The scanner's is answered first, and the lexer's visit stands asked about: it waits for that one.
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(["triage", "triage+2"], flow.VisitsRaisedBy());
        _ = flow.Answer("failure", "recover", "retry");

        if (resumed)
        {
            flow.Resume();
        }

        if (first == "stops")
        {
            // The lexer's, stopped, runs again: it is the one at both issues still, and the scanner's is given none.
            Assert.Equal(FlowRunStatus.Stopped, await flow.SessionAsync());
            Assert.Equal(["triage", "triage+2", "triage"], flow.VisitsRaisedBy());
            flow.Resume();
        }

        if (first == "fails")
        {
            // The lexer's fails again, at work until a person says what that does; the scanner's goes on waiting.
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Equal(["triage", "triage+2", "triage"], flow.VisitsRaisedBy());
            _ = flow.Answer("failure", "recover+3", "retry");
        }

        // Where the lexer's is past its bound, the run still ends on that question once the scanner's is done.
        Assert.Equal(first == "fails" ? FlowRunStatus.Paused : FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(first == "fails" ? ["recoveryBound by triage"] : Array.Empty<string>(), flow.Engine.OpenQuestions.Select(asked => $"{asked.Kind} by {asked.AskedBy(flow.Engine)}"));
        Assert.Equal(["triage", "triage+2", "triage", "triage+2"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+3"].EndedIn < flow.Engine.Instances["recover+4.diagnose"].AttemptBegan);
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["recover+4"].State);
    }

    /// <summary>
    /// What a fix waits for asks each fix the issue's triages lead to once, however many of them lead there: one step reports
    /// an issue, sent to fix, and 2k steps another, every second triage of it repeating the first issue and every other sent
    /// to fix, each of which waits its turn - work linear in k. Red where each asking goes over every triage of the issue that
    /// named another's (FlowCoordinator.NamedFixesOf giving a fix once for each of them): k askings, each over k triages.
    /// </summary>
    [Fact]
    public async Task FixesThatWaitBesideTriagesThatRepeatAnothersIssue_AskThatIssuesFixOnce_InWorkLinearInBoth()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var runner = new FakeRunner()
                    .On("triage", run => run.Issue!.Title == "a hole in the lexer" || run.Visit % 2 == 0 ? Course("fix", run.Issue.Title) : Naming("duplicate", run.Issue.Title, "duplicates", "triage"));

                foreach (var at in Enumerable.Range(1, (2 * size) + 1))
                {
                    _ = runner.On($"think{at}", asked => asked == 1
                        ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(at == 1 ? "a hole in the lexer" : "a hole in the parser", blocks: true)])
                        : FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                var coordinator = TestAdvice.Coordinator(Parse(Reporters((2 * size) + 1)), runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        var triages = coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").ToList();
                        Assert.Equal((2 * size) + 1, triages.Count);
                        Assert.Equal(size, triages.Count(triage => triage.Output?["duplicates"]?.GetValue<string>() == "triage"));
                        Assert.Equal(size + 1, coordinator.Instances.Values.Count(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// A resume reads where the visits of one issue are counted by the visits kept by the issue: k steps report one issue,
    /// each sent to fix and fixed by a visit of its own, the run paused once all are done - and the engine made from its
    /// records costs work linear in k. Red where each source asks every triage that holds the issue whether its visits were
    /// done before the report (FlowCoordinator.MetAfterItsFix over FlowRunKept.OfIssue): k of them, each over k triages.
    /// </summary>
    [Fact]
    public async Task AResumeOfOneIssueFixedManyTimes_ReadsItsVisitsByTheIssue_InWorkLinearInTheFixes()
    {
        var cancel = TestContext.Current.CancellationToken;
        var made = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            made[size] = await ResumedAsync(size);
        }

        _ = LinearWork.Grows(size => made[size], 10, "the steps of the engine's making from the records of a run that fixed one issue many times");

        async Task<long> ResumedAsync(int size)
        {
            using var temp = new TempDirectory();
            var definition = Parse(Reporters(size)
                + $"\n  - name: gate\n    type: pause\n    question: go on?\n    options: [go]\n    dependsOn: [{string.Join(", ", Enumerable.Range(1, size).Select(at => $"think{at}"))}]");
            var runner = new FakeRunner().On("triage", run => Course("fix", run.Issue!.Title));

            foreach (var at in Enumerable.Range(1, size))
            {
                _ = runner.On($"think{at}", asked => asked == 1
                    ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success));
            }

            var harness = new HarnessFactory();
            var store = new OrchestrationStore(harness.FileSystem, harness.Output);
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var clock = new JumpingClock();

            using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var first = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
                Assert.Equal(FlowRunStatus.Paused, (await first.EndsAsync(cancel)).Status);
                // Each reporter sent back draws what depends on it again, the step that asks among it.
                Assert.Equal($"gate+{size + 1}", Assert.Single(first.OpenQuestions).AskedBy(first));
                Assert.Equal(size, first.Instances.Values.Count(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done));
            }

            using var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            var state = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);
            FlowCoordinator? resumed = null;
            var steps = DssHarness.Core.Work.Counted(() => resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: again, resume: state));

            Assert.Equal(size, resumed!.Instances.Values.Count(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done));
            return steps;
        }
    }

    /// <summary>
    /// Whether the issue a triage's answer names was taken before its own is asked of that issue alone: k issues one step
    /// reports, each listed, and k more a later step reports, each triage of those naming the newest of the first k as the
    /// one its issue repeats - one listed, so no repeat names a repeat - are decided in work linear in k. Red where the
    /// door goes over the issues taken before the answering triage's to find the one it names (TakenIssues.Naming over
    /// TakenBefore), which passes every issue of the first k before it meets their newest.
    /// </summary>
    [Fact]
    public async Task WhetherANamedIssueWasTakenBefore_IsAskedOfItAlone_InWorkLinearInTheIssues()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var definition = Parse("""
                    name: flow
                    steps:
                      - name: think
                        type: reason
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                      - name: again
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
                        onFailure: continue
                    """);
                var newest = size == 1 ? "triage" : $"triage+{size.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                var runner = new FakeRunner()
                    .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]))
                    .On("again", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"leak {at}"))]))
                    .On("triage", run => run.Issue!.Title.StartsWith("hole", StringComparison.Ordinal) ? Course("list", run.Issue.Title) : Naming("duplicate", run.Issue.Title, "duplicates", newest));
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(2 * size, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Done));
                        Assert.Equal(
                            size,
                            coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage"
                                && instance.Output?["course"]?.GetValue<string>() == "duplicate"
                                && instance.Output?["duplicates"]?.GetValue<string>() == newest));
                        Assert.Equal(($"hole {size.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "list"), (coordinator.Instances[newest].Issue!.Title, coordinator.Instances[newest].Output?["course"]?.GetValue<string>()));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// Whether the issues that stop a step may yet be fixed is asked of what turned alone: a step reports k issues, each
    /// stopping it and each a repeat of one issue listed before - settled at once, none fixed, so the step stays as it
    /// ended - and the run ends in work linear in k. Red where each triage's end walks every issue the step reported to ask
    /// whether any may yet be fixed (FlowCoordinator.RunTheReporterAgain over every instance the step raised, MayStillFix
    /// asked of each): k ends, each walking up to k.
    /// </summary>
    [Fact]
    public async Task WhetherTheIssuesThatStopAStepMayYetBeFixed_IsAskedOfWhatTurned_InWorkLinearInTheIssues()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var definition = Parse("""
                    name: flow
                    steps:
                      - name: think
                        type: reason
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                      - name: again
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
                        onFailure: continue
                    """);
                var runner = new FakeRunner()
                    .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("hole")]))
                    .On("again", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"leak {at}", blocks: true))]))
                    .On("triage", run => run.Issue!.Title == "hole" ? Course("list", run.Issue.Title) : Naming("duplicate", run.Issue.Title, "duplicates", "triage"));
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(
                            size,
                            coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage"
                                && instance.State == FlowInstanceState.Done
                                && instance.Issue!.Blocks
                                && instance.Output?["duplicates"]?.GetValue<string>() == "triage"));
                        Assert.Equal((FlowInstanceState.Done, 1), (coordinator.Instances["again"].State, coordinator.Instances.Values.Count(instance => instance.Step.Name == "again")));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// A look's lines and marks are read of what the run keeps of where each name leads, never of a chain walked for each
    /// line: an issue sent to fix whose visit of the recovery waits behind the triages, then k issues each joining the one
    /// before, are looked up by a later triage - each line saying the issue it is fixed with, each marked as one it may
    /// join - and a second look costs work linear in k. Red where a line's root, or the mark read from it, walks the chain
    /// of joins from that line's issue (FlowCoordinator.RootFrom and NotFixedIn as walks): k lines, each walking up to k.
    /// </summary>
    [Fact]
    public async Task TheIssuesJoinedEachToTheOneBefore_AreLookedUpByALaterTriage_InWorkLinearInTheChain()
    {
        var cancel = TestContext.Current.CancellationToken;
        var look = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            var once = await DssHarness.Core.Work.CountedAsync(() => Looked(size, looks: 1));
            var twice = await DssHarness.Core.Work.CountedAsync(() => Looked(size, looks: 2));
            look[size] = twice - once;
        }

        _ = LinearWork.Grows(size => look[size], 10, "the steps of a look at the issues");

        // A run in which the triage after the k joins looks the issues up as many times as given: what one look more costs
        // is what a look costs, all else of the two runs alike.
        async Task Looked(int size, int looks)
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
            IReadOnlyList<string> found = [];
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size + 2).Select(at => Issue(Hole(at)))]))
                .OnAsync("triage", async run =>
                {
                    var at = int.Parse(run.Issue!.Title["hole ".Length..], System.Globalization.CultureInfo.InvariantCulture);

                    if (at == 1)
                    {
                        return Course("fix", run.Issue.Title);
                    }

                    if (at <= size + 1)
                    {
                        return Joins(run.Issue.Title, Spelling(at - 1));
                    }

                    for (var each = 0; each < looks; each++)
                    {
                        found = await run.Issues!(null, cancel);
                    }

                    return Course("list", run.Issue.Title);
                });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

            var end = await coordinator.EndsAsync(cancel);

            // What the row reads of the run once it ended is no step of the engine's: the issue sent to fix, then each
            // join being fixed with it - its visit waited behind the triages - each marked as one the later may join.
            _ = DssHarness.Core.Work.Uncounted(() =>
            {
                Assert.Equal(FlowRunStatus.Done, end.Status);
                Assert.Equal(
                    [
                        "triage: being fixed - hole 1 (src/Parser.cs) [may join]",
                        .. Enumerable.Range(2, size).Select(at => $"{Spelling(at)}: being fixed with triage - {Hole(at)} (src/Parser.cs) [may join]"),
                    ],
                    found);
                return true;
            });
        }

        static string Hole(int at) => $"hole {at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

        static string Spelling(int at) => at == 1 ? "triage" : $"triage+{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Which triage holds each issue a report names asks the fix of each once for the report: k issues joined to one fix of
    /// v done visits, met again by their reporter after that fix - so it did not hold for any of them, and each is triaged
    /// anew - cost the report's decision work linear in k + v, the fix's done visits walked once for the report however
    /// many of its triages are asked, never once for each. The work counted is what the v visits add, a run with one done
    /// visit of the fix taken from a run with v, each operation of admission's queues one step. Red where each triage asked walks the fix's visits again: k times v
    /// (FlowCoordinator.HolderOf asking TakenIssues.FixesMetFor's one reading for the report).
    /// </summary>
    [Fact]
    public async Task TriagesJoiningOneFixThatDidNotHold_ShareOneWalkOfItsVisits_ForTheReport()
    {
        var cancel = TestContext.Current.CancellationToken;
        var added = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            added[size] = await FixMetAgain(size, visits: size, "list", cancel) - await FixMetAgain(size, visits: 1, "list", cancel);
        }

        _ = LinearWork.Grows(size => added[size], 10, "the steps the done visits of one fix add to a report of the issues joined to it");
    }

    /// <summary>
    /// Fixes of an issue whose other triages each repeat another issue, with a fix of its own, ask what those fixes have done
    /// and do by what is kept of them for the issue: k issues each sent to fix, k triages of one more that each repeat one of
    /// them, and k that send it to fix - which wait for the k visits at work, one after another, and are then each counted,
    /// and go on in a thread, beside all of them - cost the run work linear in k; and so does the engine made from its
    /// records. The one more issue's 2k
    /// reports are the items of one forEach, so the flow is the same at every k and what is counted is what its fixes do,
    /// never what the definition declares. Red where what a fix waits
    /// for, whether its issue was met after a fix of it, or what its visit goes on from is asked of every fix the issue's
    /// triages ever led to (FlowCoordinator.FixWaitsFor, MetAfterItsFix and ThreadOf over FlowCoordinator.NamedFixes): k
    /// askings, each over k fixes.
    /// </summary>
    /// <param name="counted">What is counted: the <c>run</c>, or the engine's making from its records (<c>threads</c>).</param>
    [Theory]
    [InlineData("run")]
    [InlineData("threads")]
    public async Task FixesBesideTriagesThatEachRepeatAnotherIssue_AskWhatTheirFixesDo_InWorkLinearInThem(string counted)
    {
        var cancel = TestContext.Current.CancellationToken;
        var made = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            made[size] = await CountedAsync(size);
        }

        _ = LinearWork.Grows(size => made[size], 10, counted == "run" ? "the steps of the run" : "the steps of the engine's making from its records");

        async Task<long> CountedAsync(int size)
        {
            static string Triage(int visit) => visit == 1 ? "triage" : $"triage+{visit.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

            using var temp = new TempDirectory();
            var definition = Parse(ItemReporters(1)
                + $"\n  - name: gate\n    type: pause\n    question: go on?\n    options: [go]\n    dependsOn: [think1]");
            var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);

            // One reasoning agent: every triage ends before any diagnosis begins, the first k of them the other issues'.
            var runner = new FakeRunner()
                .On("triage", run => run.Visit > size && run.Visit <= 2 * size ? Naming("duplicate", run.Issue!.Title, "duplicates", Triage(run.Visit - size)) : Course("fix", run.Issue!.Title))
                .On("think1", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]) : ended)
                .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Listed(2 * size)))
                .On("think", (FlowStepRun run) => run.Visit == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : ended);

            var harness = new HarnessFactory();
            var store = new OrchestrationStore(harness.FileSystem, harness.Output);
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var clock = new JumpingClock();
            long ran;

            using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var first = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
                ran = await DssHarness.Core.Work.CountedAsync(async () => _ = await first.EndsAsync(cancel), operations: true);
                Assert.Equal("gate", Assert.Single(first.OpenQuestions).AskedBy(first));
                Assert.Equal(size, first.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.Output?["duplicates"] is not null));

                // The other issues' visits first, and then those of the one their triages' names fixed, one after another.
                Assert.Equal(
                    [.. Enumerable.Range(1, size).Concat(Enumerable.Range((2 * size) + 1, size)).Select(Triage)],
                    first.Instances.Values.Where(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done).OrderBy(visit => visit.MadeAt).Select(visit => visit.RaisedBy!.Spelling));
            }

            if (counted == "run")
            {
                return ran;
            }

            using var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            var state = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);
            FlowCoordinator? resumed = null;
            var steps = DssHarness.Core.Work.Counted(() => resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: again, resume: state));
            Assert.Equal(2 * size, resumed!.Instances.Values.Count(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done));
            return steps;
        }
    }

    /// <summary>
    /// A redirect the run owes asks again only the steps it keeps from starting, however many wait beside them in their scope:
    /// k issues each sent to fix and 2k steps of one scope that each report one more, which their triages' names have the
    /// k fixes mend too - so the visits send the reporters back one after another, the steps sent back waiting side by side
    /// for the one reasoning agent - cost the run work linear in k. No records are written: what is counted is the engine's
    /// own, never the status that goes over every place the definition declares. Red where each redirect decided has every
    /// step its scope holds asked again (FlowCoordinator.OwedRedirects.InsertItem asking FlowHolds.Again of the whole scope for a
    /// redirect that keeps a few names of it): k redirects, each over the steps sent back before it.
    /// </summary>
    [Fact]
    public async Task RedirectsOwedInOneScope_AskAgainOnlyTheStepsEachKeepsFromStarting_InWorkLinearInThem()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                static string Triage(int visit) => visit == 1 ? "triage" : $"triage+{visit.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                var definition = Parse(Reporters((2 * size) + 1)
                    + $"\n  - name: gate\n    type: pause\n    question: go on?\n    options: [go]\n    dependsOn: [think1]");
                var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
                var runner = new FakeRunner()
                    .On("triage", run => run.Visit > size && run.Visit <= 2 * size ? Naming("duplicate", run.Issue!.Title, "duplicates", Triage(run.Visit - size)) : Course("fix", run.Issue!.Title))
                    .On("think1", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at}"))]) : ended);

                foreach (var at in Enumerable.Range(2, 2 * size))
                {
                    _ = runner.On($"think{at}", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : ended);
                }

                // The gate's asking of the advisor ends on the loop's own turn, so no wake takes it beside a step's end at one
                // size and apart from it at another.
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), startAsking: asking => asking());

                return async () =>
                {
                    _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal("gate", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
                        Assert.Equal(
                            [.. Enumerable.Range(1, size).Concat(Enumerable.Range((2 * size) + 1, size)).Select(Triage)],
                            coordinator.Instances.Values.Where(instance => instance.Place.IsRecovery && instance.State == FlowInstanceState.Done).OrderBy(visit => visit.MadeAt).Select(visit => visit.RaisedBy!.Spelling));
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// Triages met again after their fix take fixes of their own, each counted against its issue's own bound - read of the
    /// fix's visits alone: k issues joined to one fix that was done k times, met again by their reporter after it and each sent
    /// to fix anew, cost the session work linear in k, whether each was met after the fix asked of where that fix was first
    /// done, never of each time it was nor of every issue each of them fixed. The work counted is what sending them to fix adds, a session whose triages
    /// answer list taken from one whose triages answer fix, each operation of admission's queues one step. Red where whether a report met its issue after the fix walks
    /// each done visit of it, or the joins of each: k times k (FlowCoordinator.MetAfterItsFix, which reads FlowRunKept.FixedIssue and NamedFixesOf, never TriagesFixedBy).
    /// </summary>
    [Fact]
    public async Task TriagesMetAgainAfterTheFixOfTheirJoins_TakeFixesOfTheirOwn_InWorkLinearInTheJoins()
    {
        var cancel = TestContext.Current.CancellationToken;
        var added = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            added[size] = await FixMetAgain(size, visits: size, "fix", cancel) - await FixMetAgain(size, visits: size, "list", cancel);
        }

        _ = LinearWork.Grows(size => added[size], 10, "the steps the fixes of the issues met again after the fix of their joins add");
    }

    /// <summary>
    /// A run in which the k issues its reporter stopped for joined the first one's fix, and that fix's visit ended done,
    /// paused as the reporter runs again; its records left as an earlier release wrote them with that fix's visit done there
    /// as many times as given; then taken up by an engine whose reporter meets the k issues again, each triaged anew and
    /// answered as given: the steps its session takes, counted with each operation of an ordered set as one step (<see cref="DssHarness.Core.Work.Operation"/>), for it
    /// goes through admission's queues, which deepen with the issues they hold; what its records' writes cost the disk is not
    /// counted (<see cref="RecordsUncounted"/>).
    /// </summary>
    /// <param name="size">How many issues the reporter meets: k.</param>
    /// <param name="visits">How many done visits the fix has in the records: v.</param>
    /// <param name="answer">What each triage of the issues met again answers: list, or fix.</param>
    /// <param name="cancel">The test's cancellation.</param>
    private static async Task<long> FixMetAgain(int size, int visits, string answer, CancellationToken cancel)
    {
        using var temp = new TempDirectory();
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
        IReadOnlyList<FlowPreExistingReport> holes = [.. Enumerable.Range(1, size).Select(at => Issue(JoinedHole(at), blocks: true))];
        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thought = 0;
        var first = new FakeRunner();
        var never = new StepStarts.Gate<FlowStepResult>(first.Starts);
        _ = first
            .OnAsync("think", async (_, ended) =>
            {
                if (Interlocked.Increment(ref thought) == 1)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: holes);
                }

                again.TrySetResult();
                return await never.Hand(ended);
            })
            .On("triage", run => run.Issue!.Title == JoinedHole(1) ? Course("fix", run.Issue.Title) : Joins(run.Issue!.Title, "triage"));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: records);
        var session = coordinator.RunAsync(cancel);

        await again.Task.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        coordinator.RequestPause("interrupt", all: true);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        records.Dispose();

        // The run's records as an earlier release wrote them, with the fix's visit that ended done there as many times as
        // given: each a visit of the one fix, raised by the first triage, ended done before the reporter met the issues
        // again.
        _ = EarlierRelease.NamesOf072(layout);
        var flow = store.ReadFlow(layout)!;
        var visit = flow.Steps.Single(step => step.RaisedBy == "triage" && step.Group);
        var members = flow.Steps.Where(step => step.Instance.StartsWith(visit.Instance + ".", StringComparison.Ordinal)).ToList();

        // The one visit of the recovery the run made: every joined issue goes with it, for its diagnosis waited for the one
        // reasoning agent, which the triages take first.
        Assert.DoesNotContain(flow.Steps, step => step.Instance.StartsWith(visit.Instance + "+", StringComparison.Ordinal));
        List<FlowStepRecord> copies = [];

        for (var at = 2; at <= visits; at++)
        {
            var id = $"{visit.Instance}+{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            copies.Add(visit with { Instance = id, Visit = at });
            copies.AddRange(members.Select(member => member with { Instance = id + member.Instance[visit.Instance.Length..] }));
        }

        store.WriteFlow(layout, flow with { Steps = [.. flow.Steps, .. copies] });

        foreach (var one in copies)
        {
            var from = one.Instance.Contains('.', StringComparison.Ordinal) ? visit.Instance + one.Instance[one.Instance.IndexOf('.', StringComparison.Ordinal)..] : visit.Instance;

            if (store.ReadStepRecord(layout.OwnStepRecordFile(from)) is { } own)
            {
                store.WriteStepRecord(layout.OwnStepRecordFile(one.Instance), own with { Instance = one.Instance, Visit = one.Visit });
            }
        }

        // The reporter meets the k issues again, once; each triaged anew is answered as given.
        var resumedRunner = new FakeRunner()
            .On("think", asked => asked <= 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: holes)
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course(answer, run.Issue!.Title));
        using var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var state = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);
        FlowCoordinator? resumed = null;
        FlowSessionEnd? end = null;

        // The engine is made from the records first, which is none of the session's work it then runs.
        _ = DssHarness.Core.Work.Uncounted(() => resumed = TestAdvice.Coordinator(definition, resumedRunner, new RunnerFacts(), clock, records: new RecordsUncounted(resumedRecords), resume: state));
        var ran = await DssHarness.Core.Work.CountedAsync(async () => end = await resumed!.EndsAsync(cancel), operations: true);

        // What the row reads of the run once it ended is no step of the engine's: the fix's visits done as given, none made
        // for a joined issue, each of the k issues triaged anew, for its fix did not hold for the report, and where each is
        // sent to fix, its own fix done.
        Assert.NotNull(end);
        Assert.Equal(visits, resumed!.Instances.Values.Count(instance => instance.RaisedBy?.Spelling == "triage" && instance.Step.IsGroup && instance.State == FlowInstanceState.Done));
        Assert.Equal(answer == "fix" ? size : 0, resumed.Instances.Values.Count(instance => instance.RaisedBy is { Spelling: not "triage" } source && source.Step.Name == "triage" && instance.Step.IsGroup && instance.State == FlowInstanceState.Done));
        Assert.Equal(2 * size, resumed.Instances.Values.Count(instance => instance.Step.Name == "triage"));
        return ran;
    }

    /// <summary>The title of the issue at <paramref name="at"/>.</summary>
    private static string JoinedHole(int at) => $"hole {at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The run's one reader of the issues taken before a triage's own owns the reading of a fix that did not hold for a
    /// report: the one walk of a fix's done visits for a report is its own type, which nothing outside it makes, and which
    /// triage holds a report asks it for that reading, as its door and its looks do - the run declares neither the walk nor
    /// a maker of it. Red where the run makes the walk itself (FlowCoordinator.TakenIssues.FixesMetFor).
    /// </summary>
    [Fact]
    public void AFixThatDidNotHold_IsReadByTheOneReaderOfTheIssuesTaken_WhichAloneMakesItsWalk()
    {
        const System.Reflection.BindingFlags Declared = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        var reader = typeof(FlowCoordinator).GetNestedType("TakenIssues", System.Reflection.BindingFlags.NonPublic)!;
        var walk = reader.GetNestedType("FixesMet", System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(walk);
        Assert.Null(typeof(FlowCoordinator).GetNestedType("FixesMet", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public));
        Assert.DoesNotContain(typeof(FlowCoordinator).GetMethods(Declared), method => method.Name == "FixesMetFor" || method.ReturnType == walk);
        Assert.Equal(typeof(Func<FlowInstance, bool>), reader.GetMethod("FixesMetFor", Declared)!.ReturnType);
    }

    /// <summary>
    /// Where an issue's fix stands is made by its one maker alone, in its one pass over the fix's visits - where it ended
    /// without a fix among what that pass reads - and by nothing else: it holds no constructor but its own private one, no
    /// copy a <c>with</c> could make one by, and no positional parts. Red where it is a positional record, which anyone in
    /// the run could construct or copy with a part of its own (FlowCoordinator.IssueStanding.Of).
    /// </summary>
    [Fact]
    public void WhereAnIssuesFixStands_IsMadeByItsOneMakerAlone_InItsOnePass()
    {
        const System.Reflection.BindingFlags Declared = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        var standing = typeof(FlowCoordinator).GetNestedType("IssueStanding", System.Reflection.BindingFlags.NonPublic)!;

        Assert.All(standing.GetConstructors(Declared), made => Assert.True(made.IsPrivate, made.ToString()));
        Assert.DoesNotContain(standing.GetMethods(Declared), method => method.Name is "<Clone>$" or "Deconstruct");
        Assert.Equal(["Of"], standing.GetMethods(Declared).Where(method => method.IsStatic && method.ReturnType == standing).Select(method => method.Name));
        Assert.Equal(["fate", "triageEndedIn", "visits", "withKey"], standing.GetMethod("Of", Declared)!.GetParameters().Select(parameter => parameter.Name));
    }

    /// <summary>
    /// Whether a fix held for a report is read of what the run keeps of where that fix stands, never of its visits walked
    /// for each line: an issue sent to fix, k issues joined to it, and a triage that looks them up once the fix is done -
    /// the fix's k visits that ended done read from the records as an earlier release left them, each before that triage's
    /// report was met, so none says its fix did not hold - and a second look costs work linear in k. Red where each line
    /// asks of each done visit of its fix whether the report was met after it (TakenIssues.FixDidNotHold over the visits,
    /// as TakenIssues.FixesMet reads them once for a look): k lines, each walking k visits.
    /// </summary>
    [Fact]
    public async Task AFixOfManyVisits_IsAskedOnceByALookAtTheIssuesJoinedToIt_InWorkLinearInTheVisits()
    {
        var cancel = TestContext.Current.CancellationToken;
        var look = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            var once = await Looked(size, looks: 1);
            var twice = await Looked(size, looks: 2);
            look[size] = twice - once;
        }

        _ = LinearWork.Grows(size => look[size], 10, "the steps of a look at the issues joined to a fix of many visits");

        // A run in which the k issues joined the first one's fix and that fix's visit ended done, paused while the last
        // triage holds, its records left as an earlier release wrote them with k done visits of that fix, and then taken up
        // by a session whose triage looks the issues up as many times as given: the steps that session takes, counted.
        async Task<long> Looked(int size, int looks)
        {
            using var temp = new TempDirectory();
            var definition = Parse("""
                name: flow
                maxReasoningAgents: 1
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
            var asking = Spelling(size + 2);
            var first = new FakeRunner();
            var fixedOnce = new StepStarts.Gate(first.Starts);
            var held = new StepStarts.Gate<FlowStepResult>(first.Starts);
            _ = first
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. Enumerable.Range(1, size + 2).Select(at => Issue(Hole(at)))]))
                .OnAsync("triage", async (run, ended) =>
                {
                    var at = int.Parse(run.Issue!.Title["hole ".Length..], System.Globalization.CultureInfo.InvariantCulture);

                    if (at == 1)
                    {
                        return Course("fix", run.Issue.Title);
                    }

                    if (at <= size + 1)
                    {
                        return Joins(run.Issue.Title, "triage");
                    }

                    await fixedOnce.Hand(ended);
                    return await held.Hand(ended);
                });
            var harness = new HarnessFactory();
            var store = new OrchestrationStore(harness.FileSystem, harness.Output);
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var clock = new JumpingClock();
            var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
            watched.Once(() => fixedOnce.TrySetResult());
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);

            await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done)
                    && snapshot.Steps.Any(step => step.Instance == asking && step.State == FlowInstanceState.Running))
                ;
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            records.Dispose();

            // The run's records as an earlier release wrote them, with the fix's visit that ended done there k times: each
            // a visit of the one fix, raised by the first triage, ended done before the last triage's report was met.
            _ = EarlierRelease.NamesOf072(layout);
            var flow = store.ReadFlow(layout)!;
            var visit = flow.Steps.Single(step => step.RaisedBy == "triage" && step.Group);
            var members = flow.Steps.Where(step => step.Instance.StartsWith(visit.Instance + ".", StringComparison.Ordinal)).ToList();

            // The visits the run made of the recovery for the joined issues hold its places up to the highest: the visits added
            // are placed after them.
            var taken = flow.Steps.Count(step => step.Instance.StartsWith(visit.Instance + "+", StringComparison.Ordinal) && !step.Instance.Contains('.', StringComparison.Ordinal));
            List<FlowStepRecord> visits = [];

            for (var at = 2; at <= size; at++)
            {
                var id = $"{visit.Instance}+{(taken + at).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                visits.Add(visit with { Instance = id, Visit = at });
                visits.AddRange(members.Select(member => member with { Instance = id + member.Instance[visit.Instance.Length..] }));
            }

            store.WriteFlow(layout, flow with { Steps = [.. flow.Steps, .. visits] });

            foreach (var made in visits)
            {
                var from = made.Instance.Contains('.', StringComparison.Ordinal) ? visit.Instance + made.Instance[made.Instance.IndexOf('.', StringComparison.Ordinal)..] : visit.Instance;

                if (store.ReadStepRecord(layout.OwnStepRecordFile(from)) is { } own)
                {
                    store.WriteStepRecord(layout.OwnStepRecordFile(made.Instance), own with { Instance = made.Instance, Visit = made.Visit });
                }
            }

            IReadOnlyList<string> found = [];
            var again = new FakeRunner().OnAsync("triage", async run =>
            {
                for (var each = 0; each < looks; each++)
                {
                    found = await run.Issues!(null, cancel);
                }

                return Course("list", run.Issue!.Title);
            });
            using var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
            FlowSessionEnd? end = null;

            var steps = await DssHarness.Core.Work.CountedAsync(async () => end = await resumed.EndsAsync(cancel));

            // What the row reads of the run once it ended is no step of the engine's: the fix's k visits done, and each of the
            // k + 1 issues looked up, none marked as fixed before the report was met.
            Assert.True(end is { Status: FlowRunStatus.Done }, end?.Summary);
            Assert.Equal(size, resumed.Instances.Values.Count(instance => instance.RaisedBy?.Spelling == "triage" && instance.Step.IsGroup && instance.State == FlowInstanceState.Done));
            Assert.Equal(size + 1, found.Count);
            Assert.DoesNotContain(found, line => line.Contains("[fixed before yours was met]", StringComparison.Ordinal));
            return steps;
        }

        static string Hole(int at) => $"hole {at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

        static string Spelling(int at) => at == 1 ? "triage" : $"triage+{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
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
            .On("triage", run => run.Spelling == "triage" ? Course("list", run.Issue!.Title) : Joins(run.Issue!.Title, "triage"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
    /// its look finding no issue it may name, the run's records saying why, and what that triage answers is what becomes of
    /// it - here listed, and counted listed, never a duplicate.
    /// </summary>
    [Fact]
    public async Task ADuplicateOfAnIssueWhoseTriageEndsWithoutDeciding_IsTriagedAgainOnItsOwn()
    {
        var definition = Parse(TriageFailurePassedOver);
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var runner = new FakeRunner();
        var repeated = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the first hole, worded otherwise")]))
            .OnAsync("triage", async (run, over) =>
            {
                var looked = await run.Issues!(null, TestContext.Current.CancellationToken);

                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                    found[run.Spelling] = looked;
                }

                switch (run.Spelling)
                {
                    case "triage":
                        // The earlier fails once the later has named it as the issue its own repeats.
                        await repeated.Hand(over);
                        return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the triage's agent failed");
                    case "triage+2":
                        return Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
                    default:
                        return Course("list", run.Issue!.Title);
                }
            });
        var said = new Said();
        var watched = new Watched(runner.Starts, said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => repeated.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, _) => "Triage it.");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["triage"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage+2"].State);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the first hole, worded otherwise"), ("triage+3", "the first hole, worded otherwise")],
            runner.Started);
        Assert.Contains(("triage+2", "the issue 'the first hole, worded otherwise' is triaged again on its own: 'triage', whose issue it repeats, ended without triaging it"), said.Details);

        // Its look finds nothing: the issue it repeated is held by no triage, and its own earlier duplicate is no issue to
        // name. Triages were taken before its own, so it is sent to look, in the words every triage is.
        Assert.Equal("Triage it." + TriageLooks, prompts["triage+3"]);
        Assert.Empty(found["triage+3"]);
        Assert.Equal(new WorkflowPreExisting(1, 0, 0, 0), watched.Last!.PreExisting);
        Assert.Equal("the first hole, worded otherwise", Assert.Single(watched.Last.Issues!).Title);
    }

    /// <summary>
    /// An issue triaged again on its own is asked of the cap on the run's instances as its first triage was: where the cap
    /// leaves no room, its new triage is refused, never run, and its failure is decided by the triage's own policy. Red where
    /// a triage raised again is never asked (FlowCoordinator.SettleNamedIssues).
    /// </summary>
    [Fact]
    public async Task AnIssueTriagedAgainOnItsOwn_IsRefusedWhereTheCapLeavesNoRoom()
    {
        var definition = Parse(TriageFailurePassedOver.Replace("name: flow\n", "name: flow\nmaxInstances: 3\n", StringComparison.Ordinal));
        var runner = new FakeRunner();
        var repeated = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the first hole, worded otherwise")]))
            .OnAsync("triage", async (run, over) =>
            {
                switch (run.Spelling)
                {
                    case "triage":
                        await repeated.Hand(over);
                        return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the triage's agent failed");
                    case "triage+2":
                        return Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
                    default:
                        return Course("list", run.Issue!.Title);
                }
            });
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => repeated.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, _) => "Triage it.");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        // Held: think and its two triages; the third would bring four.
        Assert.Equal([("think", null), ("triage", "the first hole"), ("triage+2", "the first hole, worded otherwise")], runner.Started);
        var again = coordinator.Instances["triage+3"];
        Assert.Equal(
            (FlowInstanceState.Failed, (int?)HarnessExit.Refused, "step 'triage+3' would bring this run to 4 step instances, and at most 3 are allowed (maxInstances). A step instance is one run of a step: one for each work item, each iteration and each visit. Raise maxInstances, or lower a loop's bounds"),
            (again.State, again.Exit, again.Error));
        Assert.Equal(FlowRunStatus.Done, end.Status);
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
            .On("triage", run => run.Spelling switch
            {
                "triage" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the triage's agent failed"),
                "triage+2" => Naming("duplicate", run.Issue!.Title, "duplicates", "triage"),
                _ => Course("list", run.Issue!.Title),
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var repeating = coordinator.Instances["triage+2"];
        Assert.Equal(FlowInstanceState.Failed, repeating.State);
        Assert.Equal(HarnessExit.ConfigInvalid, repeating.Exit);
        Assert.Equal("its answer's duplicates names 'triage', which had ended without triaging its issue before it began: an issue repeats only one being triaged or triaged", repeating.Error);
        Assert.False(coordinator.Instances.ContainsKey("triage+3"));
    }

    /// <summary>
    /// A look still unread as a session ends by its token is answered as the run stands, never cancelled into a failure of
    /// the agent's tool, for a look only reads: think looks while it runs, its look reaching the loop as the loop takes what
    /// ended beside it and the session's token ends the session there - the next pass meets the token and the look is in the
    /// channel as the session hands back what is left. Red where the hand-back cancels it.
    /// </summary>
    [Fact]
    public async Task ALookUnreadAsASessionEndsByItsToken_IsAnsweredAsTheRunStands_NeverCancelled()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: beside
                type: orient
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        Func<string?, CancellationToken, Task<IReadOnlyList<string>>>? issues = null;
        var runner = new FakeRunner();
        var holding = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("think", (run, ended) =>
        {
            issues = run.Issues;
            return holding.Hand(ended);
        });
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<IReadOnlyList<string>>? look = null;
        var records = new Acting(null, (kind, instance, to) =>
        {
            if (kind == FlowChangeKind.Step && instance == "beside" && to == nameof(FlowInstanceState.Done))
            {
                // On the loop's thread, as it takes beside's ending: think looks, and the session's token comes.
                look = issues!(null, CancellationToken.None);
                ending.Cancel();
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, workflowFile: (_, _) => "Work.");

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await coordinator.EndsAsync(ending.Token)).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.NotNull(look);
        Assert.Equal([], await look.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["think"].State);
        _ = holding.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
    }

    /// <summary>
    /// A triage is offered only the issues it may name - each taken before its own - so it never finds an id its answer
    /// would be refused for: of one issue reported twice in other words, the triages raised together, the earlier finds
    /// none and is sent to look by nothing at its prompt's end, takes its own course and ends done, and the later finds it,
    /// being triaged, as one it may join, and names it as the issue its own repeats - the pair resolves to the earlier,
    /// never two that name each other and both lost.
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
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var runner = new FakeRunner();
        var laterLooked = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the first hole, worded otherwise")]))
            .OnAsync("triage", async (run, over) =>
            {
                var looked = await run.Issues!(null, TestContext.Current.CancellationToken);

                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                    found[run.Spelling] = looked;
                }

                // The earlier answers once the later has looked, so the later finds it being triaged.
                if (run.Spelling == "triage")
                {
                    await laterLooked.Hand(over);
                }
                else
                {
                    laterLooked.TrySetResult();
                }

                // Each takes the first id it finds as the issue its own repeats, as an agent told so would.
                return OfferedIds(looked) is [var offered, ..] ? Naming("duplicate", run.Issue!.Title, "duplicates", offered) : Course("list", run.Issue!.Title);
            });
        var watched = new Watched(runner.Starts, null, BothTriaged);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, _) => "Triage it.");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("Triage it.", prompts["triage"]);
        Assert.Equal([], found["triage"]);
        Assert.Equal("Triage it." + TriageLooks, prompts["triage+2"]);
        Assert.Equal(["triage: being triaged - the first hole (src/Parser.cs) [may join]"], found["triage+2"]);

        // Neither answer was refused: the earlier listed its issue, the later is its duplicate, and nothing is lost.
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["triage"].State, coordinator.Instances["triage"].Error));
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["triage+2"].State, coordinator.Instances["triage+2"].Error));
        Assert.Equal(new WorkflowPreExisting(1, 0, 1, 0), watched.Last!.PreExisting);
    }

    /// <summary>
    /// A join to an issue fixed already is offered and taken: the triage finds that issue marked as one it may join,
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
                return prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
            }
        }

        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [asked == 1 ? Issue("the first hole", blocks: true) : Issue("the second hole")]))
            .OnAsync("triage", async run =>
            {
                _ = PromptOf(run);
                var looked = found[run.Spelling] = await run.Issues!(null, TestContext.Current.CancellationToken);
                return OfferedIds(looked) is [var offered, ..] ? Joins(run.Issue!.Title, offered) : Course("fix", run.Issue!.Title);
            })
            .On("diagnose", run =>
            {
                _ = PromptOf(run);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var said = new Said();
        var watched = new Watched(runner.Starts, said, _ => false);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => OneCausePrompt(named));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("Triage it.", prompts["triage"]);
        Assert.Equal([], found["triage"]);
        Assert.Equal("Triage it." + TriageLooks, prompts["triage+2"]);

        // The second hole was met after the first's fix: were it the first, that fix did not hold.
        Assert.Equal(["triage: fixed - the first hole (src/Parser.cs) [may join] [fixed before yours was met]"], found["triage+2"]);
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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal([("broke", null), ("think", null)], runner.Started);

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var watched = new Watched(runner.Starts, null, BothTriaged);
        watched.Once(() => runner.Release("later"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("recover.take-in", null), ("think+2", null)],
            runner.Started.Where(started => started.Instance is not ("one" or "two")));
        Assert.Equal([new FlowTargetRecord("a2", FlowTargetRecord.Done, 1, HarnessExit.Success)], coordinator.Instances["recover.take-in"].Targets);
    }

    /// <summary>
    /// The take-ins a visit of the recovery owes a reporter it sends back are found, and waited for, without a walk of all the
    /// reporter raised for each: a reporter on its own agent reports one blocking issue and k others, each triaged, and the
    /// recovery that fixes the first declares k take-ins of its source, which run one at a time on that agent before the
    /// reporter runs again - in work linear in k. Red where each pass while the take-ins run walks everything the reporter
    /// raised (FlowCoordinator.TakenIn), where each take-in owed is looked for among everything it raised
    /// (FlowCoordinator.TakeInsOwed), and where the take-ins waiting are asked at every walk rather than filed in their queue
    /// on their target's tree (FlowCoordinator.Queue). Counted in operations, for they wait in admission's queues, whose
    /// ordered sets deepen with what they hold.
    /// </summary>
    [Fact]
    public async Task TheTakeInsOwedAReporterThatRaisedManyTriages_AreFoundAndWaitedFor_InWorkLinearInBoth()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var takeIns = Enumerable.Range(1, size).Select(at => DeepFlow.Name("take-in", at)).ToList();
                var definition = Parse(
                    "name: flow\nmaxOpenAgents: 3\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n"
                    + string.Concat(takeIns.Select(name => $"    - name: {name}\n      type: refresh\n      of: source\n      all: true\n"))
                    + "steps:\n  - name: one\n    type: create-agent\n    agent: worker.md\n  - name: two\n    type: create-agent\n    agent: worker.md\n    dependsOn: [one]\n"
                    + "  - name: think\n    type: reason\n    in: two\n    dependsOn: [two]\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n"
                    + "  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
                List<FlowPreExistingReport> reported = [Issue("a hole in the parser", blocks: true), .. Enumerable.Range(1, size).Select(at => Issue(DeepFlow.Name("a stale note", at)))];
                var runner = new FakeRunner()
                    .On("think", asked => asked == 1
                        ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: reported)
                        : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                    .On("triage", run => Course(string.Equals(run.Issue!.Title, "a hole in the parser", StringComparison.Ordinal) ? "fix" : "list", run.Issue.Title));
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's: every take-in ran, one at a time
                    // on the reporter's agent, before the reporter ran again.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(
                            [.. takeIns.Select(name => ($"recover.{name}", (string?)null)), ("think+2", null)],
                            runner.Started.Where(started => started.Instance.StartsWith("recover.take-in", StringComparison.Ordinal) || string.Equals(started.Instance, "think+2", StringComparison.Ordinal)));
                        Assert.Equal(size + 1, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Done));
                        return true;
                    });
                };
            },
            10,
            operations: true);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var runner = new FakeRunner();
        var visitEnded = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        var takenIn = new List<(string Instance, string? Target)>();
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        _ = runner
            .On("first", Blocked)
            .On("second", Blocked)
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Spelling == "triage")
                {
                    return Course("fix", run.Issue!.Title);
                }

                // The duplicate is answered only once the fix's visit has ended and sent its first reporter back.
                await visitEnded.Seen.WaitAsync(over);
                return Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
            })
            .On("take-in", (FlowStepRun run) =>
            {
                lock (takenIn)
                {
                    takenIn.Add((run.Spelling, run.Target));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: visitEnded);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("recover.take-in", "a1"), ("recover.take-in+2", "a2")], takenIn);
        Assert.Same(coordinator.Instances["first"], coordinator.Instances["recover.take-in"].RaisedBy);
        Assert.Same(coordinator.Instances["second"], coordinator.Instances["recover.take-in+2"].RaisedBy);
        Assert.Equal("recover", coordinator.Said(coordinator.Instances["second"].LeftBy));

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var watched = new Watched(runner.Starts, null, snapshot => BothTriaged(snapshot)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);

        // Both visits work while the first's mend is held: the second issue was taken the moment its triage ended.
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover+2"].State);
        Assert.Equal(
            [("first", null), ("second", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("recover+2.mend", null)],
            runner.Started);

        _ = runner.Release("mend");
        var end = await coordinator.Ends(session);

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
        var (running, most) = (0, 0);
        var counting = new Lock();
        var runner = new FakeRunner();
        var diagnosing = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, ended) =>
            {
                lock (counting)
                {
                    most = Math.Max(most, ++running);
                }

                try
                {
                    return run.Spelling == "recover.diagnose" ? await diagnosing.Hand(ended) : FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }
                finally
                {
                    lock (counting)
                    {
                        running--;
                    }
                }
            });
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.diagnose" && step.State == FlowInstanceState.Running)
            && snapshot.Steps.Any(step => step.Instance == "recover+2.diagnose" && step.State == FlowInstanceState.NotStarted && step.WaitsOn.Count > 0));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);

        // Both visits are made, side by side; the second's diagnosis waits for the one reasoning agent the run allows.
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover+2"].State);
        Assert.Equal([FlowWaits.ReasoningAgents], watched.Last!.Steps.Single(step => step.Instance == "recover+2.diagnose").WaitsOn);

        _ = diagnosing.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(1, most);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2"].State);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.diagnose", null), ("recover+2.diagnose", null), ("recover.mend", null), ("recover+2.mend", null)],
            runner.Started);
    }

    /// <summary>
    /// A visit's diagnosis that waits for room, in the one agent its issue's visits share, names that agent's tree in its record
    /// by the declared step's number and the name of the thread its visit takes - never by the issue's words or a step's key
    /// within a text, though the agent is not made yet.
    /// </summary>
    [Fact]
    public async Task AVisitsDiagnosisWaitingForRoom_NamesTheTreeItsIssuesVisitsShare_ByItsThreadsName()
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
                  resume: diagnose
                  prompt: diagnose.md
                  outputs: diagnosis.json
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
        var runner = new FakeRunner();
        var diagnosing = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole"), Issue("the third hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, ended) => run.Spelling == "recover.diagnose" ? await diagnosing.Hand(ended) : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Recorded.Any(step => step is { Instance: "recover+3.diagnose", OwnTree: not null }));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;

        var waiting = watched.Last!.Recorded.Single(step => step.Instance == "recover+3.diagnose");
        Assert.Equal(
            new FlowStepOwnTree($"the agent of {waiting.Place.Index} for {FlowRecoveryThread.OfIssue(string.Empty, Issue("the third hole")).Name()}", "write"),
            waiting.OwnTree);

        _ = diagnosing.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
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
                    diagnosed[run.Spelling] = (run.WorksIn, SpeltRun.Spelt(run.GoesOnWith, run.Ids));
                    most = Math.Max(most, ++running);
                }

                try
                {
                    // The first issue's diagnosis holds on until the second's has begun beside it - bounded, so a run that
                    // keeps the second waiting behind it ends all the same, and its asserts say so.
                    if (run.Spelling == "recover.diagnose")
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
            .On("mend", run => run.Spelling == "recover.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named);
        var cancel = TestContext.Current.CancellationToken;

        var paused = await coordinator.EndsAsync(cancel);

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
        var end = await coordinator.EndsAsync(cancel);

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
        var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
        var runner = new FakeRunner();
        var firstChecked = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("diagnose", run =>
            {
                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": []}"""));
            })
            .OnAsync("check", async (run, over) =>
            {
                if (run.Spelling == "recover.check")
                {
                    firstChecked.TrySetResult();
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false, "problems": ["the remedy misses the cause"], "items": []}"""));
                }

                // The second issue's check ends green after the first's ended red.
                await firstChecked.Hand(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}"""));
            })
            .On("mend", run => run.Spelling == "recover.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named == "diagnose.md" ? "red: {run.red}" : "Do it.");
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover+2"].State);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "retry", out _));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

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
        var runner = new FakeRunner();
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("broke", asked => asked == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole the diagnosis met")])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", (run, ended) => run.Spelling == "recover.mend" ? mending.Hand(ended) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var said = new Said();
        var watched = new Watched(runner.Starts, said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Done)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);

        // The visit whose diagnosis reported the issue works on; the issue waits for it, and no visit of its own is made.
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
        Assert.Equal([("broke", null), ("recover.diagnose", null), ("triage", "a hole the diagnosis met"), ("recover.mend", null)], runner.Started);
        Assert.Contains(said.Details, said => said.Instance == "triage"
            && said.Detail == "the issue 'a hole the diagnosis met' waits for 'recover' to end, a step of which reported it: the recovery never calls itself");

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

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
        var runner = new FakeRunner();
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", (run, ended) => run.Spelling == "recover.mend" ? mending.Hand(ended) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var said = new Said();
        var watched = new Watched(runner.Starts, said, snapshot => BothTriaged(snapshot)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);

        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
        Assert.Contains(said.Details, said => said.Instance == "triage+2"
            && said.Detail == "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped");

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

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
        var runner = new FakeRunner();
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", (run, ended) => run.Spelling == "recover.mend" ? mending.Hand(ended) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var said = new Said();
        var watched = new Watched(runner.Starts, said, snapshot => BothTriaged(snapshot)
            && snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);
        Assert.Contains(("triage+2", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped"), said.Details);

        // The first visit's remedy fails: the visit ends failed and asks, and the run pauses on that question alone.
        _ = mending.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red"));
        var paused = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "failure");
        Assert.Equal("recover", asked.AskedBy(coordinator));
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));
        Assert.False(coordinator.Instances.ContainsKey("second+2"));
        Assert.Equal([("first", null), ("second", null), ("triage", "a hole in the parser"), ("triage+2", "a hole in the parser"), ("recover.mend", null)], runner.Started);

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        var end = await coordinator.EndsAsync(cancel);

        // The retry is the issue's second visit, for the step it was first sent for; the waiting fix the third, after it.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("triage", 2), ("triage+2", 1)],
            new[] { "recover+2", "recover+3" }.Select(visit => (coordinator.Instances[visit].RaisedBy!.Spelling, coordinator.Instances[visit].Visit)));
        Assert.False(coordinator.Instances.ContainsKey("recover+4"));
        Assert.Equal(["recover.mend", "recover+2.mend", "recover+3.mend"], runner.Started.Select(started => started.Instance).Where(started => started.EndsWith(".mend", StringComparison.Ordinal)));
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
    }

    /// <summary>
    /// One more visit a person gives an issue at its bound goes by the one door of them: answered while a visit for another
    /// step the issue stopped is at work on it, it waits for that one's end, the run's records saying so and what the answer
    /// gave the visit kept with it - over a resume as well - and is made once no visit of the issue is at work, before the
    /// next of the other step's, whose triage ended later. Answered for both steps, the issue still has one visit at a time.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records once the answer waits.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneMoreVisitGivenAnIssueAtItsBound_WaitsForTheVisitAtWorkOnIt_WithWhatTheAnswerGaveIt(bool resumed)
    {
        FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", run => run.Spelling is "recover.mend" or "recover+2.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var flow = new OverSessions(Parse(TwoReporters.Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal)), runner);

        // The first step's visit fails and is retried, past its bound, which is asked; the second step's visit, freed, fails
        // in its turn and asks.
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("failure", "recover", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Same(flow.Engine.Instances["triage+2"], flow.Engine.Instances["recover+2"].RaisedBy);

        // One more visit for the first step, with the fix a person gives it, while the second step's is at work still.
        var bound = flow.Answer("recoveryBound", "triage", "fix", "close the scanner first");
        Assert.False(flow.Engine.Instances.ContainsKey("recover+3"));
        Assert.Contains(("triage", "the issue 'a hole in the parser' waits for 'recover+2' to end, which fixes it already for another step it stopped"), flow.Said.Details);
        Assert.Equal(bound, flow.Flow.Steps.Single(step => step.Instance == "triage").Question);

        if (resumed)
        {
            flow.Resume();
        }

        // The second step's is retried: the first step's, whose triage ended first, is the one visit of the issue now, and
        // the retry, past its own bound, asks it once that one is done, and is given one more too.
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Same(flow.Engine.Instances["triage"], flow.Engine.Instances["recover+3"].RaisedBy);
        Assert.False(flow.Engine.Instances.ContainsKey("recover+4"));
        _ = flow.Answer("recoveryBound", "triage+2", "more");

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        // The first step's was made with the fix its answer gave, and the second step's once it ended.
        Assert.Equal(
            [("triage", 2, "close the scanner first"), ("triage+2", 2, null)],
            new[] { "recover+3", "recover+4" }.Select(visit => flow.Engine.Instances[visit]).Select(visit => (visit.RaisedBy!.Spelling, visit.Visit, visit.Direction)));
        Assert.False(flow.Engine.Instances.ContainsKey("recover+5"));
        Assert.True(flow.Engine.Instances["recover+3"].EndedIn < flow.Engine.Instances["recover+4.mend"].AttemptBegan);
        Assert.Null(flow.Flow.Steps.Single(step => step.Instance == "triage").Question);
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["second+2"].State);
    }

    /// <summary>
    /// An issue a triage named another's for is fixed by that other's visit, so a later triage that sends the same issue to
    /// fix waits for that visit too - where the triage between repeated the other issue, and where it joined it - the run's
    /// records saying which it waits for: no second visit is made while that one works, and the issue's own is made once it
    /// ended.
    /// </summary>
    /// <param name="course">How the triage between named the other issue.</param>
    /// <param name="field">The member of its answer that names it.</param>
    [Theory]
    [InlineData("duplicate", "duplicates")]
    [InlineData("join", "joins")]
    public async Task AnIssueSentToFix_WaitsForTheVisitOfAnIssueAnotherOfItsTriagesNamed(string course, string field)
    {
        OverSessions? flow = null;

        // The lexer is sent to fix and the parser names it, both before the lexer's diagnosis begins, for one reasoning agent
        // is left beside the second reporter, which waits for that diagnosis to report the parser again.
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the lexer", blocks: true), Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("think2", async (run, over) => run.Spelling == "think2"
                ? await flow!.AfterAsync(over, "recover.diagnose", FlowInstanceState.Running, FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => run.Spelling == "triage+2" ? Naming(course, run.Issue!.Title, field, "triage") : Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, over) => run.Spelling == "recover.diagnose"
                ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, FlowStepResult.Ended(passed: true, HarnessExit.Success))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var sessions = flow = new OverSessions(Parse(Reporters(2).Replace("maxReasoningAgents: 1", "maxReasoningAgents: 2", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Contains(("triage+3", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped"), flow.Said.Details);
        Assert.Equal(["triage", "triage+3"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover"].EndedIn < flow.Engine.Instances["recover+2.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// Where several triages of an issue joined one fix, the join that ended first says which of its visits fix the issue: a
    /// triage that joined the lexer's before its diagnosis began and one that joined while it ran, whose own wait makes a
    /// visit after it - a third that sends the issue to fix waits for the lexer's visit all the same, and then for its turn.
    /// Red where another join stands for the fix (FlowCoordinator.NamedFixes): the third is given a visit beside it.
    /// </summary>
    [Fact]
    public async Task AnIssueSentToFix_WaitsForTheVisitTheFirstOfItsJoinsGoesWith_WhateverALaterJoinMissed()
    {
        OverSessions? flow = null;
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        static FlowStepResult Reports(params string[] titles)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Issue(title, blocks: true))]);

        // One reasoning agent is left beside the two reporters that wait, which the first two triages take before the diagnosis.
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? Reports("a hole in the lexer", "a hole in the parser") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "recover.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .On("triage", run => run.Spelling is "triage+2" or "triage+3" ? Joins(run.Issue!.Title, "triage") : Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, over) => run.Spelling == "recover.diagnose" ? await flow!.AfterAsync(over, "triage+4", FlowInstanceState.Done, ended) : ended);
        using var sessions = flow = new OverSessions(Parse(Reporters(3).Replace("maxReasoningAgents: 1", "maxReasoningAgents: 3", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Contains(("triage+4", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped"), flow.Said.Details);
        Assert.Equal(["triage", "triage+3", "triage+4"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover"].EndedIn < flow.Engine.Instances["recover+2.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// Where two visits at work fix an issue sent to fix - one for a triage of the issue, and one made before it, of another
    /// issue a triage of this one repeats - the fix waits for the one the run made first, and then for the other: its own
    /// visit is made once neither is at work.
    /// </summary>
    [Fact]
    public async Task AnIssueTwoVisitsAtWorkFix_WaitsForTheOneMadeFirst_ThenForTheOther()
    {
        OverSessions? flow = null;
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        FlowStepResult Reports(params string[] titles)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Issue(title, blocks: true))]);
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? Reports("a hole in the lexer", "a hole in the parser") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "recover+2.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .OnAsync("triage", async (run, over) => run.Spelling switch
            {
                "triage+2" => await flow!.AfterAsync(over, "recover.diagnose", FlowInstanceState.Running, Course("fix", run.Issue!.Title)),
                "triage+3" => Naming("duplicate", run.Issue!.Title, "duplicates", "triage"),
                _ => Course("fix", run.Issue!.Title),
            })
            .OnAsync("diagnose", async (run, over) => run.Spelling switch
            {
                "recover.diagnose" => await flow!.AfterAsync(over, "triage+4", FlowInstanceState.Done, ended),
                "recover+2.diagnose" => await flow!.AfterAsync(over, "recover", FlowInstanceState.Done, ended),
                _ => ended,
            });
        using var sessions = flow = new OverSessions(Parse(Reporters(3).Replace("maxReasoningAgents: 1", "maxReasoningAgents: 8", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Contains(("triage+4", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped"), flow.Said.Details);
        Assert.Equal(["triage", "triage+2", "triage+4"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+2"].EndedIn < flow.Engine.Instances["recover+3.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// The fixes of the issues a step of a visit of the recovery reported wait for that visit, and as it ends each is asked
    /// on its own: one whose issue another visit fixes by then waits for that one, at its place among the fixes of its issue
    /// - before one whose triage ended after it, though that one waited there first - and the next is taken at once.
    /// </summary>
    [Fact]
    public async Task AFixWhoseReportersVisitEnded_WaitsForTheVisitOfItsIssue_AtItsPlace_AndTheNextIsTakenAtOnce()
    {
        OverSessions? flow = null;
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        FlowStepResult Reports(params string[] titles)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Issue(title, blocks: true))]);
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? Reports("a hole in the lexer") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "recover+2.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")) : ended)
            .OnAsync("triage", async (run, over) => run.Spelling == "triage+3"
                ? await flow!.AfterAsync(over, "triage+2", FlowInstanceState.Done, Course("fix", run.Issue!.Title))
                : Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, over) => run.Spelling switch
            {
                "recover.diagnose" => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser"), Issue("a hole in the scanner")]),
                "recover+2.diagnose" => await flow!.AfterAsync(over, "recover+3", FlowInstanceState.Done, ended),
                _ => ended,
            })
            .OnAsync("mend", async (run, over) => run.Spelling == "recover.mend" ? await flow!.AfterAsync(over, "triage+5", FlowInstanceState.Done, ended) : ended);
        using var sessions = flow = new OverSessions(Parse(MendingReporters(3)), runner);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Equal(
            [
                ("triage+2", "the issue 'a hole in the parser' waits for 'recover' to end, a step of which reported it: the recovery never calls itself"),
                ("triage+3", "the issue 'a hole in the scanner' waits for 'recover' to end, a step of which reported it: the recovery never calls itself"),
                ("triage+5", "the issue 'a hole in the parser' waits for 'recover+2' to end, which fixes it already for another step it stopped"),
            ],
            flow.Said.Details.Where(said => said.Detail.Contains(" waits for ", StringComparison.Ordinal)));

        // The scanner's visit is made as the first ends, beside the parser's at work; then the parser's, one at a time.
        Assert.Equal(["triage", "triage+4", "triage+3", "triage+2", "triage+5"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+2"].EndedIn < flow.Engine.Instances["recover+4.diagnose"].AttemptBegan);
        Assert.True(flow.Engine.Instances["recover+4"].EndedIn < flow.Engine.Instances["recover+5.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// The fixes of several issues freed at once are taken in the order their triages ended, whichever queue each waits in:
    /// the three issues a step of a visit reported, that visit ended as the run pauses, are each given theirs in that order
    /// by the session that takes the run up, where each waits in a queue of its own issue.
    /// </summary>
    [Fact]
    public async Task TheFixesOfSeveralIssuesFreedAtOnce_AreTakenInTheOrderTheirTriagesEnded()
    {
        OverSessions? flow = null;
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        string[] holes = ["a hole in the parser", "a hole in the scanner", "a hole in the binder"];
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the lexer", blocks: true)]) : ended)
            .OnAsync("triage", async (run, over) => run.Spelling switch
            {
                "triage+2" => await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Course("fix", run.Issue!.Title)),
                "triage+3" => await flow!.AfterAsync(over, "triage+4", FlowInstanceState.Done, Course("fix", run.Issue!.Title)),
                _ => Course("fix", run.Issue!.Title),
            })
            .On("diagnose", run => run.Spelling == "recover.diagnose" ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. holes.Select(hole => Issue(hole))]) : ended)
            .OnAsync("mend", async run =>
            {
                if (run.Spelling == "recover.mend")
                {
                    await flow!.Watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
                    flow.Engine.RequestPause("interrupt");
                }

                return ended;
            });
        using var sessions = flow = new OverSessions(Parse(MendingReporters(1)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(["triage"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["recover"].State);

        flow.Resume();
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+4", "triage+3", "triage+2"], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// The fixes that wait for one issue are taken in the order their triages ended, whenever each came to wait: a join
    /// whose fix comes to wait only once the fix it joined is done, behind a later triage's that waited before it, is taken
    /// before that one - in the session both wait in, and in one that takes the run up from its records alike.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records while both wait.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixesThatWaitForOneIssue_AreTakenInTheOrderTheirTriagesEnded_WheneverEachCameToWait(bool resumed)
    {
        static FlowStepResult Reports(string title)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)]);
        OverSessions? flow = null;

        // The parser's first fix fails and asks, at work still. The lexer's is diagnosing as a triage of the parser joins
        // it, so that one takes a fix of its own once the lexer's is done; a later triage of the parser sends it to fix
        // before that, and waits at once.
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? Reports("a hole in the parser") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("think2", async (run, over) => run.Spelling != "think2" ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : await flow!.AfterAsync(over, "recover", FlowInstanceState.Failed, Reports("a hole in the lexer")))
            .OnAsync("think3", async (run, over) => run.Spelling != "think3" ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : await flow!.AfterAsync(over, "recover+2.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")))
            .OnAsync("think4", async (run, over) => run.Spelling != "think4" ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")))
            .On("triage", run => run.Spelling == "triage+3" ? Joins(run.Issue!.Title, "triage+2") : Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, over) => run.Spelling switch
            {
                "recover.diagnose" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found"),
                "recover+2.diagnose" => await flow!.AfterAsync(over, "triage+4", FlowInstanceState.Done, FlowStepResult.Ended(passed: true, HarnessExit.Success)),
                _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
            });
        using var sessions = flow = new OverSessions(Parse(Reporters(4).Replace("maxReasoningAgents: 1", "maxReasoningAgents: 8", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Contains(("triage+3", "the issue 'a hole in the parser' is given a visit of its own: 'triage+2', whose root cause it joined, was fixed by a visit whose diagnosis began before it joined"), flow.Said.Details);
        Assert.Equal(
            [("triage+4", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped"), ("triage+3", "the issue 'a hole in the parser' waits for 'recover' to end, which fixes it already for another step it stopped")],
            flow.Said.Details.Where(said => said.Detail.Contains(" waits for ", StringComparison.Ordinal)));

        if (resumed)
        {
            flow.Resume();
        }

        _ = flow.Answer("failure", "recover", "retry");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(
            ["triage", "triage+2", "triage", "triage+3", "triage+4"],
            flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+4"].EndedIn < flow.Engine.Instances["recover+5.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// The same order holds where what the fixes waited for ended as the run paused, so none is taken before the next session:
    /// the join, whose fix came to wait last, is taken before the later triage's, by the engine that paused and by one that
    /// takes the run up from its records alike. Red where a session's start takes the fixes that wait before every one owed
    /// waits (FlowCoordinator.GoOnWhereTheRunStood): the join's, which its record alone does not say owed, comes behind.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixesFreedAsTheRunPaused_AreTakenInTheOrderTheirTriagesEnded_AJoinsAmongThem(bool resumed)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        static FlowStepResult Reports(string title)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)]);
        OverSessions? flow = null;

        // The parser's first fix is at its last step. The lexer's is diagnosing as a triage of the parser joins it, and a
        // later triage of the parser sends it to fix: both wait for the first as the run pauses, and that one ends then.
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? Reports("a hole in the parser") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "recover.mend", FlowInstanceState.Running, Reports("a hole in the lexer")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "recover+2.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")) : ended)
            .OnAsync("think4", async (run, over) => run.Spelling == "think4" ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .On("triage", run => run.Spelling == "triage+3" ? Joins(run.Issue!.Title, "triage+2") : Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, over) => run.Spelling == "recover+2.diagnose" ? await flow!.AfterAsync(over, "triage+4", FlowInstanceState.Done, ended) : ended)
            .OnAsync("mend", async run =>
            {
                if (run.Spelling == "recover.mend")
                {
                    await flow!.Watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+2" && step.State == FlowInstanceState.Done));
                    flow.Engine.RequestPause("interrupt");
                }

                return ended;
            });
        using var sessions = flow = new OverSessions(Parse(MendingReporters(4)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+2"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["recover"].State);

        if (resumed)
        {
            flow.Resume();
        }

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+2", "triage+3", "triage+4"], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// The visit a <c>retry</c> asks for takes its turn among the fixes of its issue that wait, by where its triage ended: a
    /// join's, whose triage ended first, is taken before it - where the answer comes while a session drives the run, where it
    /// comes between two, and where the session that takes the run up from its records carries it out alike. Red where a fix
    /// that nothing at work holds is taken at once though another of its issue waits (FlowCoordinator.FixOf), and where one is
    /// taken as the run starts, before every one owed waits.
    /// </summary>
    /// <param name="when">When the retry is answered: <c>driven</c>, <c>between</c> two sessions, or <c>resumed</c>.</param>
    [Theory]
    [InlineData("driven")]
    [InlineData("between")]
    [InlineData("resumed")]
    public async Task ARetryOfAnIssuesVisit_TakesItsTurnAmongTheFixesOfItsIssueThatWait(string when)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        static FlowStepResult Reports(string title)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)]);
        OverSessions? flow = null;

        // The lexer's fix is diagnosing as a triage of the parser joins it and a later one sends the parser to fix: that
        // one's visit fails and asks, at work still, and the join, owed a visit of its own once the lexer's is done, waits.
        var runner = new FakeRunner();
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think1", asked => asked == 1 ? Reports("a hole in the lexer") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "recover.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "triage+2", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .OnAsync("think4", async (_, over) => when == "driven" ? await beside.Hand(over) : ended)
            .On("triage", run => run.Spelling == "triage+2" ? Joins(run.Issue!.Title, "triage") : Course("fix", run.Issue!.Title))
            .OnAsync("diagnose", async (run, over) => run.Spelling switch
            {
                "recover.diagnose" => await flow!.AfterAsync(over, "recover+2", FlowInstanceState.Failed, ended),
                "recover+2.diagnose" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found"),
                _ => ended,
            });
        using var sessions = flow = new OverSessions(Parse(Reporters(4).Replace("maxReasoningAgents: 1", "maxReasoningAgents: 8", StringComparison.Ordinal)), runner);
        var waits = ("triage+2", "the issue 'a hole in the parser' waits for 'recover+2' to end, which fixes it already for another step it stopped");

        if (when == "driven")
        {
            var session = flow.Begun();
            await flow.Watched.Until(_ => flow.Said.Details.Contains(waits));
            await flow.Engine.SettledAsync(TestContext.Current.CancellationToken);
            var asked = flow.Engine.OpenQuestions.Single();
            Assert.Equal(FlowHandedOver.Taken, (await flow.Engine.Weighed(flow.Engine.OfferAnswerAsync(asked.Id, "retry"))).How);
            await flow.Watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+4" && step.State == FlowInstanceState.Done));
            beside.SetResult(ended);
            Assert.Equal(FlowRunStatus.Done, (await flow.Engine.Ends(session)).Status);
        }
        else
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Contains(waits, flow.Said.Details);

            if (when == "resumed")
            {
                flow.Resume();
            }

            _ = flow.Answer("failure", "recover+2", "retry");
            Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        }

        Assert.Equal(["triage", "triage+3", "triage+2", "triage+3"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+3"].EndedIn < flow.Engine.Instances["recover+4.diagnose"].AttemptBegan);
    }

    /// <summary>
    /// A visit of the recovery answered <c>retry</c> goes by the same door: where a triage of its issue repeats another
    /// issue whose visit is at work, the next visit waits for that one's end, the failed visit's record saying its next is
    /// owed - over a resume as well. That one failed too and was answered retry: both fix the issue, so they are taken one
    /// after the other, the one whose triage ended first before - where the answers come between two sessions, where the
    /// session that takes the run up carries the second out, and where both come while a session drives the run. Red in the
    /// last where a fix whose own visit would fix beside its issue one whose fix waits is taken at once, nothing at work
    /// holding it (FlowCoordinator.MendsBesideAFixThatWaits over IssuesMendedBy): the lexer's next is made before the parser's.
    /// </summary>
    /// <param name="when">When the answers come: <c>between</c> two sessions, the second carried out by the session that takes the run up once the retry waits (<c>resumed</c>), or while one session drives the run (<c>driven</c>).</param>
    [Theory]
    [InlineData("between")]
    [InlineData("resumed")]
    [InlineData("driven")]
    public async Task AVisitRetriedWhileAnotherFixesItsIssue_WaitsForThatOne_ItsRecordSayingItsNextIsOwed(string when)
    {
        static Func<int, FlowStepResult> Blocked(string title)
            => asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner();
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think1", Blocked("a hole in the parser"))
            .On("think2", Blocked("a hole in the lexer"))
            .On("think3", Blocked("a hole in the parser"))
            .On("triage", run => run.Spelling == "triage+3" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage+2") : Course("fix", run.Issue!.Title))
            .On("diagnose", run => run.Spelling is "recover.diagnose" or "recover+2.diagnose" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("beside", (_, ended) => when == "driven" ? beside.Hand(ended) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        using var flow = new OverSessions(
            Parse(Reporters(3).Replace("type: reason\n      prompt: diagnose.md\n      outputs: diagnosis.json", "type: orient", StringComparison.Ordinal) + "\n  - name: beside\n    type: orient"),
            runner);
        var waits = ("triage", "the issue 'a hole in the parser' waits for 'recover+2' to end, which fixes it already for another step it stopped");
        var cancel = TestContext.Current.CancellationToken;

        // Both visits fail and ask; the third step's triage repeats the second's issue, which the second visit fixes. Where
        // a session drives the run, a step beside them keeps it going until both fixes are done.
        var session = when == "driven" ? flow.Begun() : null;

        if (session is null)
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        }
        else
        {
            await flow.Watched.Until(snapshot => snapshot.Steps.Count(step => step.Instance is "recover" or "recover+2" && step.State == FlowInstanceState.Paused) == 2
                && snapshot.Steps.Any(step => step.Instance == "triage+3" && step.State == FlowInstanceState.Done));
            await flow.Engine.SettledAsync(cancel);
        }

        Assert.Equal(["recover", "recover+2"], flow.Engine.OpenQuestions.Select(question => question.AskedBy(flow.Engine)).Order(StringComparer.Ordinal));
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["triage+3"].State);

        await RetryAsync("recover");
        Assert.False(flow.Engine.Instances.ContainsKey("recover+3"));
        Assert.Contains(waits, flow.Said.Details);
        Assert.Equal((bool?)true, flow.Flow.Steps.Single(step => step.Instance == "recover").Retried);

        if (when == "resumed")
        {
            flow.Resume();
        }

        await RetryAsync("recover+2");

        if (session is null)
        {
            Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        }
        else
        {
            // The parser's fix, whose triage ended first, is taken as the lexer's is asked for, and the lexer's waits for it.
            await flow.Watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+4" && step.State == FlowInstanceState.Done));
            beside.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Done, (await flow.Engine.Ends(session)).Status);
        }

        Assert.Equal(
            [("triage", 2), ("triage+2", 2)],
            new[] { "recover+3", "recover+4" }.Select(visit => flow.Engine.Instances[visit]).Select(visit => (visit.RaisedBy!.Spelling, visit.Visit)));
        Assert.False(flow.Engine.Instances.ContainsKey("recover+5"));
        Assert.True(flow.Engine.Instances["recover+3"].EndedIn < flow.Engine.Instances["recover+4.diagnose"].AttemptBegan);
        Assert.Null(flow.Flow.Steps.Single(step => step.Instance == "recover").Retried);

        // Between two sessions an answer is taken as it is given; while one drives the run, by the loop that drives it.
        async Task RetryAsync(string visit)
        {
            if (session is null)
            {
                _ = flow.Answer("failure", visit, "retry");
                return;
            }

            var asked = Assert.Single(flow.Engine.OpenQuestions, question => question.Kind == "failure" && question.AskedBy(flow.Engine) == visit);
            Assert.Equal(FlowHandedOver.Taken, (await flow.Engine.Weighed(flow.Engine.OfferAnswerAsync(asked.Id, "retry"))).How);
            await flow.Engine.SettledAsync(cancel);
        }
    }

    /// <summary>
    /// The visit a join was given of its own, answered <c>retry</c> while another visit fixes its issue, waits the same way, its
    /// next owed over a resume as over the session that answered. Red where a resume files the waiting retry of a triage that
    /// answered <c>fix</c> alone (FlowCoordinator.Replay): the join's issue is left with no visit made for it.
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records once the retry waits.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AJoinsOwnVisitRetriedWhileAnotherFixesItsIssue_WaitsForThatOne_ItsNextOwedOverAResume(bool resumed)
    {
        OverSessions? flow = null;
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        static FlowStepResult Reports(string title)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)]);

        // The parser joins the lexer's fix while that one is diagnosed, so it is given a visit of its own, which fails; the
        // scanner's fails too, and a later triage of the parser repeats the scanner's issue.
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? Reports("a hole in the lexer") : ended)
            .OnAsync("think2", async (run, over) => run.Spelling == "think2" ? await flow!.AfterAsync(over, "recover.diagnose", FlowInstanceState.Running, Reports("a hole in the parser")) : ended)
            .OnAsync("think3", async (run, over) => run.Spelling == "think3" ? await flow!.AfterAsync(over, "recover+2", FlowInstanceState.Failed, Reports("a hole in the scanner")) : ended)
            .OnAsync("think4", async (run, over) => run.Spelling == "think4" ? await flow!.AfterAsync(over, "triage+3", FlowInstanceState.Done, Reports("a hole in the parser")) : ended)
            .On("triage", run => run.Spelling switch
            {
                "triage+2" => Joins(run.Issue!.Title, "triage"),
                "triage+4" => Naming("duplicate", run.Issue!.Title, "duplicates", "triage+3"),
                _ => Course("fix", run.Issue!.Title),
            })
            .OnAsync("diagnose", async (run, over) => run.Spelling switch
            {
                "recover.diagnose" => await flow!.AfterAsync(over, "triage+2", FlowInstanceState.Done, ended),
                "recover+2.diagnose" or "recover+3.diagnose" => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found"),
                _ => ended,
            });
        using var sessions = flow = new OverSessions(Parse(Reporters(4).Replace("maxReasoningAgents: 1", "maxReasoningAgents: 8", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+2", "triage+3"], flow.VisitsRaisedBy());
        Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["triage+4"].State);

        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.False(flow.Engine.Instances.ContainsKey("recover+4"));
        Assert.Contains(("triage+2", "the issue 'a hole in the parser' waits for 'recover+3' to end, which fixes it already for another step it stopped"), flow.Said.Details);
        Assert.Equal((bool?)true, flow.Flow.Steps.Single(step => step.Instance == "recover+2").Retried);

        if (resumed)
        {
            flow.Resume();
        }

        _ = flow.Answer("failure", "recover+3", "retry");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Equal(["triage", "triage+2", "triage+3", "triage+2", "triage+3"], flow.VisitsRaisedBy());
        Assert.True(flow.Engine.Instances["recover+4"].EndedIn < flow.Engine.Instances["recover+5.diagnose"].AttemptBegan);
        Assert.Null(flow.Flow.Steps.Single(step => step.Instance == "recover+2").Retried);
    }

    /// <summary>
    /// An issue met again after its fix, whose bound is asked before any visit of its new triage was made, is decided by that
    /// question alone once another engine takes the run up: answered <c>more</c>, it is given that one visit, and its bound
    /// is never asked again for a fix read as owed beside the question.
    /// </summary>
    [Fact]
    public async Task AnIssueWhoseBoundIsAskedBeforeItsTriageHadAVisit_IsDecidedByThatAnswerAlone_AfterAResume()
    {
        var runner = new FakeRunner()
            .On("first", asked => asked <= 2
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        using var flow = new OverSessions(Parse(TwoReporters.Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        flow.Resume();
        _ = flow.Answer("recoveryBound", "triage+2", "more");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Single(flow.Engine.Questions);
        Assert.Equal(["recover", "recover+2"], flow.Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).Select(visit => visit.Spelling).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What asks for a visit of the recovery has that visit made, and once, wherever a crash cuts the run's writes: an issue
    /// two steps stopped for, each of its fixes failing once, retried past its bound and given one more visit there - the
    /// first waiting for the other's, with the fix a person gave it - and a step that fails past its bound and is given one
    /// more; the process ends at each write of a step in turn, that write never landing. The session that takes the run up
    /// ends it as the run never cut does: the same visits for the same sources, each with the fix it was given, and the same
    /// questions asked, each once. Red where the source of a visit is written before the visit (FlowCoordinator.TakeRecoveryOf):
    /// an answer whose question no record names any more, or a failure none owes, is lost with its visit; where the visit
    /// made is not found again (FlowCoordinator.HasItsVisit), it is made twice; and where a retry carried out again asks the
    /// bound its source asks already (FlowCoordinator.Retry), that is asked twice.
    /// </summary>
    /// <param name="what">What the visits are for: an <c>issue</c>, or a step's <c>failure</c>.</param>
    [Theory]
    [InlineData("issue")]
    [InlineData("failure")]
    public async Task EachVisitOfTheRecoveryAskedFor_IsMadeOnce_WhereverACrashCutsTheRunsWrites(string what)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var failed = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it stayed red");
        var definition = Parse(TwoReporters.Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal));
        (string Kind, string By, string Answer, string? Text)[] answers = what == "issue"
            ? [("failure", "recover", "retry", null), ("recoveryBound", "triage", "fix", "close the scanner first"), ("failure", "recover+2", "retry", null), ("recoveryBound", "triage+2", "more", null)]
            : [("recoveryBound", "broke+2", "fix", "close the scanner first")];

        if (what == "failure")
        {
            definition = Parse("""
                name: flow
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  maxVisits: 1
                  steps:
                    - name: mend
                      type: orient
                      when: "source.direction != 'none'"
                steps:
                  - name: broke
                    type: orient
                    onFailure: recover
                """);
        }

        FakeRunner Scripted()
            => new FakeRunner()
                .On("first", run => run.Spelling == "first" ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : ended)
                .On("second", run => run.Spelling == "second" ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : ended)
                .On("triage", run => Course("fix", run.Issue!.Title))
                .On("broke", run => run.Spelling == "broke+3" ? ended : failed)
                .On("mend", run => what == "issue" && run.Spelling is "recover.mend" or "recover+2.mend" ? failed : ended);

        (string Visits, string Asked, string Steps)? whole = null;

        for (var cut = 0; ; cut++)
        {
            using var flow = new OverSessions(definition, Scripted());
            flow.CutAt(cut);
            var was = flow.Engine;
            var status = await flow.SessionAsync();

            // Each question open is answered in the order given, the process that ended taken up by another first.
            while (status != FlowRunStatus.Done || flow.Cut)
            {
                if (flow.Cut)
                {
                    flow.Resume();
                }
                else
                {
                    var next = answers.FirstOrDefault(answer => flow.Engine.OpenQuestions.Any(question => question.Kind == answer.Kind && question.AskedBy(flow.Engine) == answer.By));
                    Assert.True(next.Kind is not null, $"cut at write {cut}: the run stands {status}, asking {string.Join(", ", flow.Engine.OpenQuestions.Select(question => $"{question.Kind} by {question.AskedBy(flow.Engine)}"))}");
                    _ = flow.Answer(next.Kind, next.By, next.Answer, next.Text);
                }

                try
                {
                    status = await flow.SessionAsync();
                }
                catch (HarnessException refused) when (refused.Message.StartsWith("nothing of this run can run until the question of step", StringComparison.Ordinal))
                {
                    // The crash came once nothing but a question was left: the run goes on with its answer.
                    status = FlowRunStatus.Paused;
                }
            }

            if (cut > 0 && ReferenceEquals(was, flow.Engine))
            {
                // Every write of a step the run makes was cut at, in turn.
                break;
            }

            var stands = (
                Visits: string.Join("; ", flow.Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).Select(visit => $"{visit.RaisedBy!.Spelling} {visit.Visit} {visit.State} '{visit.Direction}'").Order(StringComparer.Ordinal)),
                Asked: string.Join("; ", flow.Engine.Questions.Select(question => $"{question.Kind} by {question.AskedBy(flow.Engine)}: {string.Join(", ", question.Given.Select(given => given.Answer))}").Order(StringComparer.Ordinal)),
                Steps: string.Join("; ", flow.Engine.Instances.Values.Where(instance => !instance.Place.IsRecovery && instance.Step.Name is "first" or "second" or "broke").Select(step => $"{step.Spelling} {step.State}").Order(StringComparer.Ordinal)));

            if (whole is null)
            {
                Assert.Equal(
                    what == "issue"
                        ? ("triage 1 Failed ''; triage 2 Done 'close the scanner first'; triage+2 1 Failed ''; triage+2 2 Done ''",
                            "failure by recover+2: retry; failure by recover: retry; recoveryBound by triage+2: more; recoveryBound by triage: fix",
                            "first Done; first+2 Done; second Done; second+2 Done")
                        : ("broke 1 Done ''; broke+2 2 Done 'close the scanner first'", "recoveryBound by broke+2: fix", "broke Failed; broke+2 Failed; broke+3 Done"),
                    stands);
                whole = stands;
            }
            else
            {
                Assert.True(whole.Value == stands, $"cut at write {cut}: {stands} and not {whole.Value}");
            }
        }
    }

    /// <summary>
    /// A retry that waits says so in every record from the first its answer makes: the write that says its source waits for
    /// another's visit holds the failed visit with its next owed, where a reader of the run between its sessions meets it,
    /// and the session that takes the run up there makes that next visit, once. Red where the visit is said retried only once
    /// its fix came to wait (FlowCoordinator.Retry).
    /// </summary>
    [Fact]
    public async Task ARetryThatWaits_IsSaidOwedByTheWriteThatSaysItWaits()
    {
        static Func<int, FlowStepResult> Blocked(string title)
            => asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue(title, blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("think1", Blocked("a hole in the parser"))
            .On("think2", Blocked("a hole in the lexer"))
            .On("think3", Blocked("a hole in the parser"))
            .On("triage", run => run.Spelling == "triage+3" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage+2") : Course("fix", run.Issue!.Title))
            .On("diagnose", run => run.Spelling is "recover.diagnose" or "recover+2.diagnose" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var flow = new OverSessions(Parse(Reporters(3).Replace("type: reason\n      prompt: diagnose.md\n      outputs: diagnosis.json", "type: orient", StringComparison.Ordinal)), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        // The process ends at the answer's second write of a step: the one that says the parser's fix waits is its last.
        flow.CutAt(2);
        _ = flow.Answer("failure", "recover", "retry");
        Assert.True(flow.Cut);
        Assert.Equal((nameof(FlowInstanceState.Failed), (bool?)true), flow.Flow.Steps.Where(step => step.Instance == "recover").Select(step => (step.State, step.Retried)).Single());

        flow.Resume();
        Assert.False(flow.Engine.Instances.ContainsKey("recover+3"));
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(["triage", "triage+2", "triage", "triage+2"], flow.VisitsRaisedBy());
    }

    /// <summary>
    /// One more visit an answer gives at the recovery's bound is that answer's alone: where two triages meet an issue again
    /// after the fix its bound allowed, the first's retry past its own answer's visit asks its own
    /// bound, though the second's answer waits for that visit's end, and the second's is made after, with the fix a person
    /// gave it - the second having had no visit before -, its bound asked once. Over a resume while the answer waits too.
    /// Red where what an answer gives adds to what the issue's bound allows whoever takes it (FlowCoordinator.TakeRecoveryOf),
    /// and where a triage whose answer is carried out at the start is owed its fix beside it (FlowCoordinator.NamedBy).
    /// </summary>
    /// <param name="resumed">Whether another engine takes the run up from its records once the answer waits.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneMoreVisitAnAnswerGives_IsThatAnswersAlone_WhereAnotherTriageIsCountedBesideIt(bool resumed)
    {
        static FlowStepResult Blocked(bool blocked)
            => blocked
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);

        // The two steps after it run as it ends, and again as its fix sends it back: each reports the issue that second time.
        var zero = 0;
        var said = new HashSet<string>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("zero", (int asked) => Blocked((zero = asked) == 1))
            .On("first", (int _) => Blocked(zero > 1 && said.Add("first")))
            .On("second", (int _) => Blocked(zero > 1 && said.Add("second")))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", run => run.Spelling == "recover+2.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var flow = new OverSessions(
            Parse(TwoReporters
                .Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal)
                .Replace("steps:\n  - name: first\n", "steps:\n  - name: zero\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n  - name: first\n    dependsOn: [zero]\n", StringComparison.Ordinal)
                .Replace("  - name: second\n", "  - name: second\n    dependsOn: [zero]\n", StringComparison.Ordinal)),
            runner);

        string TriageOf(string reporter) => flow.Engine.Instances.Values.Single(instance => instance.Step.Name == "triage" && instance.RaisedBy!.Step.Name == reporter).Spelling;

        // The issue was fixed once, for the step before them, which is its bound; both meet it again after, and each asks it.
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var (first, second) = (TriageOf("first"), TriageOf("second"));
        Assert.Equal(2, zero);
        Assert.Equal(["first+2", "second+2"], new[] { first, second }.Select(triage => flow.Engine.Instances[triage].RaisedBy!.Spelling));
        Assert.Equal(
            new[] { first, second }.Order(StringComparer.Ordinal),
            flow.Engine.OpenQuestions.Where(asked => asked.Kind == "recoveryBound").Select(asked => asked.AskedBy(flow.Engine)).Order(StringComparer.Ordinal));

        // The first's visit is at work, failed and asked about, as the second is given one more, which waits for it.
        _ = flow.Answer("recoveryBound", first, "more");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("recoveryBound", second, "fix", "close the scanner first");
        Assert.False(flow.Engine.Instances.ContainsKey("recover+3"));

        if (resumed)
        {
            flow.Resume();
        }

        // The first's is retried, and the one its answer gave is spent: it asks its own bound, and the second's is made.
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("recoveryBound", first, "more");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Equal(
            [("triage", null), (first, null), (second, "close the scanner first"), (first, null)],
            flow.Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).OrderBy(visit => visit.MadeAt).Select(visit => (visit.RaisedBy!.Spelling, visit.Direction)));
        Assert.Equal(
            [(first, "more"), (first, "more"), (second, "fix")],
            flow.Engine.Questions.Where(asked => asked.Kind == "recoveryBound").Select(asked => (asked.AskedBy(flow.Engine), asked.Given.Single().Answer)).OrderBy(asked => asked.Item1 == second));
    }

    /// <summary>A flow of two reporting steps whose last answer a person gave may be changed: nothing is planned for it, for the plan has not begun.</summary>
    private static readonly string TwoReportersWhoseAnswersChange = TwoReporters
        .Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal)
        .Replace("onAddress: recover", "onAddress: recover\n    skippable: true", StringComparison.Ordinal)
        .Replace("steps:\n  - name: first\n", $"{ChangedAnswers}\nsteps:\n  - name: first\n", StringComparison.Ordinal)
        + "\n  - name: planning\n    dependsOn: [first, second]\n    steps:\n      - name: settle\n        type: orient\n      - name: plan\n        type: orient";

    /// <summary>The block that has a run take a changed answer, planned by a step of the group <c>planning</c>.</summary>
    private const string ChangedAnswers = """
        amend:
          changedAnswerMinutes: 10
          step: planning.plan
          scope: 'plan.scope'
          whenAddScope: planning.settle
          whenChangeScope: planning.settle
          whenRemoveScope: planning.settle
        """;

    /// <summary>
    /// The answer that gave an issue one more visit is read as the visit is made, so one changed while that visit waits is
    /// the one that counts: another fix given with it is the visit's, and an answer that gives no visit takes the visit out
    /// of what waits and is carried out instead - in the run that took the change as over a resume. Red where the waiting
    /// visit keeps the answer it was given first (FlowCoordinator.TakeRecoveryOf, FlowCoordinator.FinishTheChange).
    /// </summary>
    /// <param name="answer">The answer first given.</param>
    /// <param name="changed">What it is changed to.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records once it was changed.</param>
    [Theory]
    [InlineData("fix", "fix", false)]
    [InlineData("fix", "fix", true)]
    [InlineData("fix", "more", false)]
    [InlineData("fix", "more", true)]
    [InlineData("more", "skip", false)]
    [InlineData("more", "skip", true)]
    public async Task AnAnswerChangedWhileTheVisitItGaveWaits_IsTheOneTheVisitIsMadeOn(string answer, string changed, bool resumed)
    {
        static FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", run => run.Spelling is "recover.mend" or "recover+2.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var flow = new OverSessions(Parse(TwoReportersWhoseAnswersChange), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("failure", "recover", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var bound = flow.Answer("recoveryBound", "triage", answer, answer == "fix" ? "close the scanner first" : null);
        Assert.False(flow.Engine.Instances.ContainsKey("recover+3"));

        Assert.True(flow.Engine.TryChangeAnswer(changed, changed == "fix" ? "read the file whole" : null, out var problem, "answer-orchestrator", bound), problem);

        if (resumed)
        {
            flow.Resume();
        }

        // Nothing waits any more where the answer gives no visit; else the visit waits, its question named, as it did.
        var triage = flow.Flow.Steps.Single(step => step.Instance == "triage");
        Assert.Equal(changed == "skip" ? (nameof(FlowInstanceState.Skipped), null) : (nameof(FlowInstanceState.Done), bound), (triage.State, triage.Question));

        // The visit that waits goes before the retry, its triage the first to end; the retry asks its own bound in its turn.
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("recoveryBound", "triage+2", "more");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(
            changed == "skip"
                ? [("triage", null), ("triage+2", null), ("triage+2", null)]
                : [("triage", null), ("triage+2", null), ("triage", changed == "fix" ? "read the file whole" : null), ("triage+2", null)],
            flow.Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).OrderBy(visit => visit.MadeAt).Select(visit => (visit.RaisedBy!.Spelling, visit.Direction)));
        Assert.Equal([answer, changed], flow.Engine.Questions.Single(asked => asked.Id == bound).Given.Select(given => given.Answer));
    }

    /// <summary>
    /// The next visit a <c>fix</c> of a failed visit of the recovery gives is made on that answer as it stands then: changed
    /// while it waits, the solution given last is told, and one changed to <c>retry</c> gives no visit past the bound, which is
    /// asked about - in the run that took the change as over a resume. Red where the visit is made on the answer the failed
    /// visit's own record keeps (FlowCoordinator.TheFixOwedAfter).
    /// </summary>
    /// <param name="changed">What the answer is changed to.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records once it was changed.</param>
    [Theory]
    [InlineData("fix", false)]
    [InlineData("fix", true)]
    [InlineData("retry", false)]
    [InlineData("retry", true)]
    public async Task AFixOfAFailedVisitChangedWhileItsNextWaits_IsTheAnswerThatVisitIsMadeOn(string changed, bool resumed)
    {
        var ended = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]) : ended)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", run => run.Spelling == "recover.mend" ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red") : ended);
        using var flow = new OverSessions(Parse(TwoReportersWhoseAnswersChange), runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var asked = flow.Answer("failure", "recover", "fix", "close the scanner first");
        Assert.False(flow.Engine.Instances.ContainsKey("recover+2"));

        // Every step of it ended, and the visit the answer gives is still to be made: the run is not done, on disk either.
        Assert.Equal((FlowRunStatus.Paused, nameof(FlowRunStatus.Paused)), (flow.Engine.Status, flow.Flow.Status));
        Assert.True(flow.Engine.TryChangeAnswer(changed, changed == "fix" ? "read the file whole" : null, out var problem, "answer-orchestrator", asked), problem);

        if (resumed)
        {
            flow.Resume();
            Assert.Equal(FlowRunStatus.Paused, flow.Engine.Status);
        }

        if (changed == "retry")
        {
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            _ = flow.Answer("recoveryBound", "triage", "more");
        }

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Equal(
            [("triage", null), ("triage", changed == "fix" ? "read the file whole" : null)],
            flow.Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).OrderBy(visit => visit.MadeAt).Select(visit => (visit.RaisedBy!.Spelling, visit.Direction)));
        Assert.Equal(["fix", changed], flow.Engine.Questions.Single(question => question.Id == asked).Given.Select(given => given.Answer));
    }

    /// <summary>
    /// What an answer to a loop's bound granted as it was carried out stands whatever the answer is changed to, and the
    /// change grants nothing: the same in the run that took the change as over a resume - so an iteration made on a
    /// <c>more</c> changed since is still one the loop was given, and the next <c>more</c> gives one past it. Red where a
    /// resume counts both answers, or the one that stands alone (FlowGrants.Grants).
    /// </summary>
    /// <param name="answer">The answer first given.</param>
    /// <param name="changed">What it is changed to.</param>
    /// <param name="granted">How many iterations past its bound the loop was given.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records once it was changed.</param>
    [Theory]
    [InlineData("more", "accept", 1, false)]
    [InlineData("more", "accept", 1, true)]
    [InlineData("accept", "more", 0, false)]
    [InlineData("accept", "more", 0, true)]
    public async Task WhatAnAnswerToALoopsBoundGranted_StandsWhateverItIsChangedTo(string answer, string changed, int granted, bool resumed)
    {
        var runner = new FakeRunner().On("review", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["clean"] = run.Iteration == 3 }));
        using var flow = new OverSessions(
            Parse($$"""
                name: flow
                {{ChangedAnswers}}
                steps:
                  - name: rounds
                    repeat:
                      until: review.clean
                      maxIterations: 1
                    steps:
                      - name: review
                        type: orient
                  - name: hold
                    type: pause
                    question: go on?
                    options: [go]
                  - name: planning
                    dependsOn: [rounds, hold]
                    steps:
                      - name: settle
                        type: orient
                      - name: plan
                        type: orient
                """),
            runner);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var bound = flow.Answer("loopBound", "rounds", answer);
        Assert.True(flow.Engine.TryChangeAnswer(changed, null, out var problem, "answer-orchestrator", bound), problem);

        if (resumed)
        {
            flow.Resume();
        }

        Assert.Equal(granted, flow.Engine.Instances["rounds"].ExtraIterations);

        if (answer == "more")
        {
            // Its second iteration is made and asks the bound again, and one more gives the third.
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            _ = flow.Answer("loopBound", "rounds", "more");
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances["rounds"].State);
            Assert.Equal(["rounds#1.review", "rounds#2.review", "rounds#3.review"], flow.Engine.Instances.Values.Where(instance => instance.Step.Name == "review").Select(instance => instance.Spelling));
        }
    }

    /// <summary>
    /// Two answers that gave their issues visits both waiting, taken up by a session that ends at any write of its start:
    /// every record it wrote names both questions still, so a reader of the run, and the session after, find both visits
    /// given. Red where the question of an answer still to be carried out at the start is not named by a write made before
    /// (FlowCoordinator.QuestionStillNamed, FlowCoordinator.AnswersToCarry).
    /// </summary>
    [Fact]
    public async Task TwoAnswersThatWait_AreBothNamed_WhereverTheNextSessionsStartIsCut()
    {
        static FlowStepResult Blocked(int asked)
            => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("first", Blocked)
            .On("second", Blocked)
            .On("third", Blocked)
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red"))
            .On("broken", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        using var flow = new OverSessions(
            Parse(TwoReporters.Replace("onFailure: pause", "onFailure: pause\n  maxVisits: 1", StringComparison.Ordinal)
                + "\n  - name: third\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage"
                + "\n  - name: broken\n    type: orient\n    onFailure: pause"),
            runner);

        // The first two's visits fail and are retried past their bound; the third's is at work, its failure asked about, as
        // both are given one more, each of which waits for it.
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("failure", "recover", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        _ = flow.Answer("failure", "recover+2", "retry");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        var asked = new[] { "triage", "triage+2" }.ToDictionary(triage => triage, triage => flow.Answer("recoveryBound", triage, "fix", $"as {triage} needs it"));

        var cut = 1;

        for (; ; cut++)
        {
            flow.Resume();

            // A step that fails each time it runs, retried each time it asks, is what each session goes on for.
            _ = flow.Answer("failure", "broken", "retry");
            flow.CutAt(cut);
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            BothNamed();

            if (!flow.Cut)
            {
                break;
            }

            // The session after the one cut ends as the run stands: what the step that fails asks then has the
            // recommendation a question cut off before it had none, so a person may answer it.
            flow.Resume();
            Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
            BothNamed();
        }

        Assert.True(cut > 2);
        Assert.Equal(3, flow.VisitsRaisedBy().Count());

        void BothNamed()
            => Assert.Equal(
                asked.Select(one => (one.Key, (string?)one.Value)),
                flow.Flow.Steps.Where(step => asked.ContainsKey(step.Instance)).Select(step => (step.Instance, step.Question)));
    }

    /// <summary>One run over its sessions: an engine that keeps its records on disk, and the next made from them alone.</summary>
    private sealed class OverSessions : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();
        private readonly JumpingClock _clock = new();
        private readonly WorkflowDefinition _definition;
        private readonly FakeRunner _runner;
        private readonly OrchestrationStore _store;
        private readonly OrchestratorLayout _layout;
        private readonly IFlowRunnerFacts _facts;
        private FlowRunRecords _records;
        private CrashingRecords _crashing;
        private int _writes;
        private int _cutAt;
        private bool _questionsToo;
        private bool _let;

        /// <summary>A run of <paramref name="definition"/>, not begun.</summary>
        /// <param name="definition">The flow.</param>
        /// <param name="runner">What runs its steps, in every session.</param>
        /// <param name="facts">What the repository says of its runners and its issues; null where it keeps no issues.</param>
        public OverSessions(WorkflowDefinition definition, FakeRunner runner, IFlowRunnerFacts? facts = null)
        {
            (_definition, _runner, _facts) = (definition, runner, facts ?? new RunnerFacts());
            _store = new(_harness.FileSystem, _harness.Output);
            _layout = OrchestratorLayout.Of(new HarnessLayout(_temp.Path, _temp.Path), "r1");
            (_records, _crashing, Said, Watched, Engine) = Made(resume: null);
        }

        /// <summary>Whether the process that held the run ended where <see cref="CutAt"/> said: nothing its engine does since reaches the disk.</summary>
        public bool Cut => _crashing.Ended;

        /// <summary>Ends the process that holds the run at a write of a step, which never lands, nor anything after it.</summary>
        /// <param name="write">Which write of a step from here on, the first one 1; 0 for none.</param>
        /// <param name="questionsToo">Whether each write of the run's questions is counted, and may be the one, as well.</param>
        public void CutAt(int write, bool questionsToo = false) => (_writes, _cutAt, _questionsToo) = (0, write, questionsToo);

        /// <summary>The run's directory: what its records are kept in.</summary>
        public OrchestratorLayout Layout => _layout;

        /// <summary>Lets the engine that holds the run go, as its process does: its records closed, once.</summary>
        public void LetGo()
        {
            if (!_let)
            {
                _records.Dispose();
                _let = true;
            }
        }

        /// <summary>Takes the run up from its records as a resume does, the engine that held it let go first; nothing is made of it.</summary>
        public FlowResumeState TakeUp()
        {
            LetGo();
            return new FlowResume(_store, _layout, _harness.FileSystem).Load(_definition, _store.ReadDefinition(_layout)!);
        }

        /// <summary>The engine that holds the run now.</summary>
        public FlowCoordinator Engine { get; private set; }

        /// <summary>What that engine said with each change.</summary>
        public Said Said { get; private set; }

        /// <summary>What that engine writes, as a test waits for it.</summary>
        public Watched Watched { get; private set; }

        /// <summary>The run's state as its records hold it, its instances spelled.</summary>
        public FlowFile Flow => _store.ReadSpeltFlow(_layout)!;

        /// <summary>What a file of the run holds.</summary>
        public string TextOf(string file) => File.ReadAllText(file);

        /// <summary>The run's questions as its records hold them, none where it asked none.</summary>
        public IReadOnlyList<FlowQuestionEntry> Questions => _store.ReadSpeltQuestions(_layout)?.Questions ?? [];

        /// <summary>What the run leaves for a person, no engine holding it.</summary>
        public IReadOnlyList<string> LeftForAPerson => FlowReports.LeftForAPerson(_layout, Flow, _store.ReadSpeltQuestions(_layout), FlowEngineState.NoEngine);

        /// <summary>The run as its orchestrator's status shows it, its questions among it, no engine holding it.</summary>
        /// <param name="json">Whether as its document.</param>
        public CommandOutcome Status(bool json)
            => OrchestrationReports.List(
                [new OrchestratorInventory(
                    _layout,
                    new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = _clock.GetUtcNow(), Parallel = 4 },
                    [],
                    [],
                    [],
                    new FlowRunInventory(_store.ReadFlow(_layout)!, _store.ReadFlowQuestions(_layout), FlowEngineState.NoEngine))],
                questions: true,
                json);

        /// <summary>The issues the run lists, as its records hold them.</summary>
        public IReadOnlyList<PreExistingIssue> Listed => _store.ReadSpeltPreExistingIssues(_layout)?.Issues ?? [];

        /// <summary>The issues the run owes its next round, as its records hold them.</summary>
        public IReadOnlyList<FlowNextIssue> Owed => _store.ReadSpeltNextRound(_layout)?.Issues ?? [];

        /// <summary>Begins a session of the run the row acts beside: it waits for its end itself (<see cref="FlowSessionEnds.Ends"/>), once it has nothing more to do.</summary>
        public Task<FlowSessionEnd> Begun() => Engine.RunAsync(TestContext.Current.CancellationToken);

        /// <summary>Runs one session of the run to its end, awaited where it is asked for: the row does nothing beside it (<see cref="Begun"/>). How it ended.</summary>
        public async Task<FlowRunStatus> SessionAsync()
        {
            var cancel = TestContext.Current.CancellationToken;
            try
            {
                return (await Engine.EndsAsync(cancel)).Status;
            }
            catch (Xunit.Sdk.FailException quiet)
            {
                // How the run stood as last written, for a run that goes nowhere says nothing of itself.
                throw Xunit.Sdk.FailException.ForFailure($"{quiet.Message}; as last written: {string.Join("; ", Watched.Last?.Steps.Select(step => $"{step.Instance} {step.State} [{string.Join(", ", step.WaitsOn)}]") ?? [])}");
            }
        }

        /// <summary>Answers the one open question of <paramref name="kind"/> that <paramref name="by"/> asks; its id.</summary>
        /// <param name="kind">The question's kind.</param>
        /// <param name="by">The instance it is about.</param>
        /// <param name="answer">The answer.</param>
        /// <param name="text">Its text; null for none.</param>
        public string Answer(string kind, string by, string answer, string? text = null)
        {
            var asked = Assert.Single(Engine.OpenQuestions, question => question.Kind == kind && question.AskedBy(Engine) == by);
            Assert.True(Engine.TryAnswer(asked.Id, answer, text, out var problem), problem);
            return asked.Id;
        }

        /// <summary>Answers <paramref name="result"/> once the engine wrote <paramref name="instance"/> in <paramref name="state"/>.</summary>
        /// <param name="over">What tells the call that waits has ended besides.</param>
        /// <param name="instance">The instance waited for.</param>
        /// <param name="state">The state it is waited for in.</param>
        /// <param name="result">What the step that waits answers.</param>
        public async Task<FlowStepResult> AfterAsync(CancellationToken over, string instance, FlowInstanceState state, FlowStepResult result)
        {
            await Watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == instance && step.State == state)).WaitAsync(over);
            return result;
        }

        /// <summary>What raised each visit of the recovery, in the order the run made them.</summary>
        public IEnumerable<string> VisitsRaisedBy()
            => Engine.Instances.Values.Where(instance => instance.Place.IsRecovery).OrderBy(visit => visit.MadeAt).Select(visit => visit.RaisedBy!.Spelling);

        /// <summary>Lets the engine go and makes another from the run's records, which no write ends.</summary>
        public void Resume()
        {
            var taken = TakeUp();
            CutAt(0);
            (_records, _crashing, Said, Watched, Engine) = Made(taken);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            LetGo();
            _temp.Dispose();
        }

        private (FlowRunRecords Records, CrashingRecords Crashing, Said Said, Watched Watched, FlowCoordinator Engine) Made(FlowResumeState? resume)
        {
            _let = false;
            var records = new FlowRunRecords(_harness.FileSystem, _store, _layout, FlowRunContext.Of("r1", _definition, startedAt: _clock.GetUtcNow()), _clock);
            var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (_, _) => _cutAt > 0 && ++_writes == _cutAt, picksQuestions: _ => _questionsToo && _cutAt > 0 && ++_writes == _cutAt);
            var said = new Said(crashing);
            var watched = new Watched(_runner.Starts, said, _ => false);
            return (records, crashing, said, watched, TestAdvice.Coordinator(_definition, _runner, _facts, _clock, records: watched, resume: resume));
        }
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
        var runner = new FakeRunner();
        var mending = new Dictionary<string, StepStarts.Gate<FlowStepResult>>(StringComparer.Ordinal)
        {
            ["recover.mend"] = new(runner.Starts),
            ["recover+2.mend"] = new(runner.Starts),
        };
        _ = runner
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole", blocks: true), Issue("the second hole", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", (run, ended) => mending[run.Spelling].Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => new[] { "recover.mend", "recover+2.mend" }.All(mend => snapshot.Steps.Any(step => step.Instance == mend && step.State == FlowInstanceState.Running)));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        _ = mending["recover.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        await coordinator.SettledAsync(cancel);

        // The first fix is done and the second still works: the step they stop is not sent back yet.
        Assert.False(coordinator.Instances.ContainsKey("think+2"));
        Assert.Null(coordinator.Instances["think"].LeftBy);

        _ = mending["recover+2.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        // Both ended: the step ran again once, sent back by the visit that ended last, and no more.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("recover+2.mend", null), ("think+2", null)],
            runner.Started);
        Assert.Equal("recover+2", coordinator.Said(coordinator.Instances["think"].LeftBy));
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
        var runner = new FakeRunner();
        var triaging = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole", blocks: true), Issue("the second hole", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", (run, ended) => run.Issue!.Title == "the second hole" ? triaging.Hand(ended) : Task.FromResult(Course("fix", run.Issue.Title)));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);

        // The first issue is fixed, and the second is still being triaged: the step waits for it.
        Assert.False(coordinator.Instances.ContainsKey("think+2"));

        _ = triaging.TrySetResult(Course("list", "the second hole"));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("think", null), ("triage", "the first hole"), ("triage+2", "the second hole"), ("recover.mend", null), ("think+2", null)], runner.Started);
        Assert.Equal("recover", coordinator.Said(coordinator.Instances["think"].LeftBy));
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
        var remedies = new JsonArray(WorkItem("mend-the-c-part", "src/c/remedy.c"));
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c", "make -C src/b"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = remedies.DeepClone() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = remedies.DeepClone() }))
            .OnAsync("plan", (_, ended) => planning.Hand(ended))
            .OnAsync("mend", (_, ended) => mending.Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the fix is at work, its remedy checked: its items open beside the fix.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**", "README.md"), WorkItem("c", "src/c/**")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[1].build" && step.State == FlowInstanceState.Done));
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
        var end = await coordinator.Ends(session);

        // The fix done, the two held items start on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("items[0].make", null), ("items[2].make", null), ("items[0].build", null), ("items[2].build", null)],
            runner.Started.Skip(8));
    }

    /// <summary>
    /// A fix holds the paths of the checks that stand in its visit, never those of one a redirect inside the visit left: the
    /// recovery checks its diagnosis - in a group, or alone - <c>watch</c> fails, and <c>back</c> sends the visit back to the
    /// group or to the check itself. The check that ended done there, whose remedy item owns a file, stands in the visit no
    /// more, so the plan that stands while the visit works again opens the item owning that file at once, beside the fix, and
    /// only the item owning the triage's file waits. Red where a done check a redirect left - itself, or a group around it -
    /// is kept among the visit's checks (<c>FlowCoordinator.VisitMarks</c>): the fix then holds the left remedy's file, and
    /// that item waits for the visit. The visit is held at work on <c>watch</c>'s second run, a step that claims no tree: the
    /// making of each item's agent takes the main tree whole, which a diagnosis or a check held at work there reads.
    /// </summary>
    /// <param name="sentBackTo">The step of the recovery <c>back</c> sends the visit back to.</param>
    [Theory]
    [InlineData("checking")]
    [InlineData("remedy-check")]
    public async Task AFixHoldsThePathsOfTheChecksStandingInItsVisit_NeverOfOneARedirectLeft(string sentBackTo)
    {
        var checking = sentBackTo == "checking"
            ? """
                - name: checking
                  steps:
                    - name: diagnose
                      type: orient
                    - name: remedy-check
                      type: validate-plan
                      items: 'diagnose.items'
                      dependsOn: [diagnose]
            """
            : """
                - name: diagnose
                  type: orient
                - name: remedy-check
                  type: validate-plan
                  items: 'diagnose.items'
                  dependsOn: [diagnose]
            """;
        var definition = Parse(ItemsBesideAFix.Replace(
            """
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
            """,
            $"""
              steps:
            {checking}
                - name: watch
                  type: ci-read
                  dependsOn: [{sentBackTo}]
                - name: back
                  type: orient
                  on: {"{"}step: watch, outcome: failure{"}"}
                  then: {sentBackTo}
                - name: mend
                  type: ci-read
                  dependsOn: [watch]
            """,
            StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "plan", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var left = new JsonArray(WorkItem("mend-the-c-part", "src/c/remedy.c"));
        var standing = new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray(WorkItem("mend-the-docs", "docs/remedy.md")) };
        var diagnosed = 0;
        var checkedAt = 0;
        var watched = 0;
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var again = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .OnAsync("diagnose", _ => Task.FromResult(++diagnosed == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = left.DeepClone() })
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: standing.DeepClone().AsObject())))
            .OnAsync("remedy-check", _ => Task.FromResult(++checkedAt == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = left.DeepClone() })
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: standing.DeepClone().AsObject())))
            .OnAsync("watch", (_, ended) => ++watched == 1
                ? Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
                : again.Hand(ended))
            .OnAsync("plan", (_, ended) => planning.Hand(ended));

        // The visit works again past the check that stands in it now, held at work on watch's second run.
        var seen = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == $"recover.{sentBackTo}" && step.LeftBy is not null)
            && snapshot.Steps.Any(step => step.Instance == "recover.watch+2" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: seen);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once back has sent the visit back past its done check, the visit at work again.
        var session = coordinator.RunAsync(cancel);
        await seen.Seen;
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances[sentBackTo == "checking" ? "recover.checking.remedy-check" : "recover.remedy-check"].State);
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**"), WorkItem("c", "src/c/**")),
        }));
        await seen.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[2].build" && step.State == FlowInstanceState.Done));
        await coordinator.SettledAsync(cancel);

        // The item owning the left check's file went on with the one owning neither; the one owning the triage's file waits.
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items[1].build"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal([FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"])], seen.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        _ = again.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items[0].build"].State);
    }

    /// <summary>
    /// A fix a resume reads back holds the paths its remedy items own as the session before held them: the visit's check
    /// ended done before the pause, and the plan that stands after the resume opens an item owning a remedy file, which
    /// waits for the visit to end, its record saying which fix holds which file, and one owning none starts at once. Red
    /// where the resume does not read a visit's finished checks back (<c>FlowCoordinator.VisitMarks</c>): the fix then
    /// holds the triage's file alone, and the item owning the remedy file starts beside it.
    /// </summary>
    [Fact]
    public async Task AFixAResumeReadsBack_HoldsThePathsItsCheckedRemedyItemsOwn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ItemsBesideAFix) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "plan", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var remedies = new JsonArray(WorkItem("mend-the-c-part", "src/c/remedy.c"));
        var first = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = remedies.DeepClone() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = remedies.DeepClone() }));
        first.Hold("plan");
        first.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;

        // The fix is at work, its remedy checked, when the session pauses; the plan has not stood yet.
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);
            await watched.Seen;
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);
        var again = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**"), WorkItem("c", "src/c/**")) }));
        again.Hold("mend");

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(again.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "items[1].build" && step.State == FlowInstanceState.Done));
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: watched, resume: taken);
            var session = resumed.RunAsync(cancel);
            await watched.Seen;
            await resumed.SettledAsync(cancel);

            // The item that owns neither file went on; the two that own one wait, each saying which file of which fix.
            Assert.Equal(FlowInstanceState.NotStarted, resumed.Instances["items[0].make"].State);
            Assert.Equal(FlowInstanceState.NotStarted, resumed.Instances["items[2].make"].State);
            var steps = watched.Last!.Steps;
            Assert.Equal([FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"])], steps.Single(step => step.Instance == "items[0].make").WaitsOn);
            Assert.Equal(["the fix of 'a hole in the parser' (recover), which holds src/c/remedy.c"], steps.Single(step => step.Instance == "items[2].make").WaitsOn);

            Assert.True(again.Release("mend"));
            Assert.Equal(FlowRunStatus.Done, (await resumed.Ends(session)).Status);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["items[2].build"].State);
        }
    }

    /// <summary>
    /// A work item that began goes on beside a fix that holds a file it owns: its item's first step started before the
    /// issue was reported, so its next step starts while the fix's visit is at work, never held for it - an item leaves
    /// what the holds of a fix are kept against as it begins (<see cref="Scope.Began"/>). Red where a begun item is kept
    /// among them, which holds its next step until the fix ends. The reporter starts once the item's agent is made - a gate
    /// that holds no tree lets it go - for a reason step reads the main tree, which the making of an agent takes whole.
    /// </summary>
    [Fact]
    public async Task AWorkItemThatBegan_GoesOnBesideAFixThatHoldsAFileItOwns()
    {
        var definition = Parse(ItemsBesideAFix
            .Replace("  - name: think\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n  - name: plan\n    type: orient\n    dependsOn: [think]\n", "  - name: plan\n    type: orient\n  - name: gate\n    type: ci-read\n    dependsOn: [plan]\n  - name: think\n    type: reason\n    dependsOn: [gate]\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n", StringComparison.Ordinal)
            .Replace("        prompt: build.md\n        outputs: out.json\n", "        prompt: build.md\n        outputs: out.json\n      - name: check\n        type: reason\n        agent: builder\n        in: make\n        dependsOn: [build]\n        prompt: check.md\n        outputs: out.json\n", StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "replan", "plan", "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var remedies = new JsonArray(WorkItem("mend-the-docs", "docs/remedy.md"));
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(WorkItem("a", "src/a/**")) }))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = remedies.DeepClone() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = remedies.DeepClone() }));
        runner.Hold("gate");
        runner.Hold("think");
        runner.Hold("build");
        runner.Hold("mend");
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].build" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The item begins - its build runs - before the issue is reported; then the fix is at work.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        _ = runner.Release("gate");
        _ = runner.Release("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));

        // Its build done, its check starts and ends while the fix that holds a file it owns is still at work.
        _ = runner.Release("build");
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].check" && step.State == FlowInstanceState.Done));
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover.mend"].State);

        _ = runner.Release("mend");
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            ["gate", "items[0].build", "items[0].check", "items[0].make", "plan", "recover.diagnose", "recover.mend", "recover.remedy-check", "think", "triage"],
            runner.Started.Select(started => started.Instance).Order(StringComparer.Ordinal));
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
        JsonNode? handed = null;
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .On("check", run =>
            {
                handed = run.Read!["fixes"].ToNode()?.DeepClone();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read["items"].ToNode()!.DeepClone() });
            })
            .OnAsync("plan", (_, ended) => planning.Hand(ended))
            .OnAsync("mend", (_, ended) => mending.Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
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
        await watched.Seen;
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(Needing(WorkItem("a", "src/x/**"), "triage"), WorkItem("b", "src/b/**"), Needing(WorkItem("c", "src/a/**"), "triage", "triage")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[1].build" && step.State == FlowInstanceState.Done));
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
        var end = await coordinator.Ends(session);

        // The fix done, the two held items start on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [("items[0].make", null), ("items[2].make", null), ("items[0].build", null), ("items[2].build", null)],
            runner.Started.Skip(9));
    }

    /// <summary>
    /// A check whose items a round opens with is handed the issues the recovery takes as a look at those the run keeps, and the
    /// issues owed the next round less those settled: one such check more in a run costs the same steps after 20 issues, 200
    /// and 2,000, each taken by the recovery - the first sent to fix, every other joined to it. Counted, never by a clock: what a
    /// run of two checks takes past one of one. Red where the ids are gathered of every issue the run took at each check.
    /// </summary>
    [Fact]
    public async Task ACheckARoundOpensWith_CostsTheSame_HoweverManyIssuesTheRecoveryTook()
    {
        var cancel = TestContext.Current.CancellationToken;
        var costs = new List<long>();

        foreach (var size in new[] { 20, 200, 2_000 })
        {
            costs.Add(await After(size, checks: 2) - await After(size, checks: 1));
        }

        Assert.True(costs[0] > 0, "a check more costs nothing");
        Assert.Equal([costs[0], costs[0], costs[0]], costs);

        // The steps of the session that takes the run up once its issues are triaged and fixed, through its checks of the one
        // list its round opens with, the last of them the one that opens it.
        async Task<long> After(int size, int checks)
        {
            // One reason step at a time, so the visit of the fix begins once every triage has ended, and takes every join with it.
            var flow = new System.Text.StringBuilder("""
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
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
                  - name: ask
                    type: pause
                    question: go on?
                    options: [stay, go]
                    dependsOn: [think]
                  - name: triage
                    type: reason
                    prompt: triage.md
                    outputs: pre-existing.json
                    raised: preExisting
                    onAddress: recover
                """);

            for (var at = 1; at <= checks; at++)
            {
                _ = flow.Append($"\n  - name: check-{at}\n    type: validate-plan\n    items: 'think.items'\n    dependsOn: [{(at == 1 ? "ask" : $"check-{at - 1}")}]");
            }

            _ = flow.Append($"\n  - name: replan\n    type: reason\n    prompt: plan-update.md\n    outputs: plan.json\n  - name: items\n    dependsOn: [check-{checks}]\n    forEach: 'check-{checks}.items'\n    steps:\n      - name: build\n        type: orient");

            var handed = new List<(bool First, bool Last, bool Other)>();
            var last = $"triage+{size.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(WorkItem("a", "src/x/**")) }, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at.ToString(System.Globalization.CultureInfo.InvariantCulture)}"))]))
                .On("triage", run => run.Issue!.Title == "hole 1" ? Course("fix", run.Issue.Title) : Joins(run.Issue.Title, "triage"));

            for (var at = 1; at <= checks; at++)
            {
                _ = runner.On($"check-{at}", run =>
                {
                    var fixes = run.Read!["fixes"].AsNames()!;
                    handed.Add((fixes.Holds("triage"), fixes.Holds(last), fixes.Holds("think")));
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read["items"].ToNode()!.DeepClone() });
                });
            }

            var definition = Parse(flow.ToString()) with
            {
                Amend = new FlowAmend("request", 5, null, "replan", $"check-{checks}", "replan.latest.scope", "items.build", "items.build", "items.build", null),
            };
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);

            FlowSessionEnd? end = null;
            var cost = await DssHarness.Core.Work.CountedAsync(async () => end = await coordinator.EndsAsync(cancel), operations: true);

            Assert.True(FlowRunStatus.Done == end!.Status, $"{end.Summary} {string.Join("; ", coordinator.OpenQuestions.Select(asked => asked.Problem))}");
            Assert.Equal(Enumerable.Repeat((true, true, false), checks), handed);
            return cost;
        }
    }

    /// <summary>
    /// A check whose items a round opens with is handed the issues the run owes its next round that no work item settled, as
    /// the engine keeps them while each is owed and settled: one such check more in a run costs the same steps after 20 issues
    /// owed, 200 and 2,000, each settled before it by a work item whose work landed - never a walk of every issue the run owed
    /// at each look. Counted, never by a clock: what a run of two checks takes past one of one. Red where the issues left
    /// unsettled are gathered of every issue owed at each look (<c>FlowCoordinator.UnsettledNext</c>).
    /// </summary>
    [Fact]
    public async Task ACheckARoundOpensWith_CostsTheSame_HoweverManyIssuesOwedTheNextRoundWereSettled()
    {
        var cancel = TestContext.Current.CancellationToken;
        var costs = new List<long>();

        foreach (var size in new[] { 20, 200, 2_000 })
        {
            costs.Add(await After(size, checks: 2) - await After(size, checks: 1));
        }

        Assert.True(costs[0] > 0, "a check more costs nothing");
        Assert.Equal([costs[0], costs[0], costs[0]], costs);

        // The steps of the session that takes the run up once its issues are owed the next round and each is settled, through
        // its checks of the one list its round opens with, the last of them the one that opens it.
        async Task<long> After(int size, int checks)
        {
            // One reason step at a time, so every triage has ended, its issue owed, before the items that settle them start.
            var flow = new System.Text.StringBuilder("""
                name: flow
                maxReasoningAgents: 1
                maxInstances: 20000
                steps:
                  - name: think
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    onPreExisting: triage
                  - name: ask
                    type: pause
                    question: go on?
                    options: [stay, go]
                    dependsOn: [think]
                  - name: before
                    type: validate-plan
                    items: 'think.items'
                    dependsOn: [ask]
                  - name: settle
                    forEach: 'think.settling'
                    dependsOn: [before]
                    steps:
                      - name: checkpoint
                        type: commit
                        message: checkpoint
                  - name: settled
                    type: pause
                    question: settled?
                    options: [stay, go]
                    dependsOn: [settle]
                  - name: triage
                    type: reason
                    prompt: triage.md
                    outputs: pre-existing.json
                    raised: preExisting
                """);

            for (var at = 1; at <= checks; at++)
            {
                _ = flow.Append($"\n  - name: check-{at}\n    type: validate-plan\n    items: 'think.items'\n    dependsOn: [{(at == 1 ? "settled" : $"check-{at - 1}")}]");
            }

            _ = flow.Append($"\n  - name: replan\n    type: reason\n    prompt: plan-update.md\n    outputs: plan.json\n  - name: items\n    dependsOn: [check-{checks}]\n    forEach: 'check-{checks}.items'\n    steps:\n      - name: build\n        type: orient");

            var handed = new List<(string Check, bool First, bool Last)>();
            var last = $"nx-{size.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var settling = new JsonArray([.. Enumerable.Range(1, size).Select(at => (JsonNode)new JsonObject
            {
                ["name"] = $"settle-{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                ["ownedPaths"] = new JsonArray(),
                ["settles"] = $"nx-{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            })]);
            var runner = new FakeRunner()
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(WorkItem("a", "src/x/**")), ["settling"] = settling }, preExisting: [.. Enumerable.Range(1, size).Select(at => Issue($"hole {at.ToString(System.Globalization.CultureInfo.InvariantCulture)}"))]))
                .On("triage", run =>
                {
                    var answer = (JsonObject)Course("next", run.Issue!.Title).Output!.DeepClone();
                    answer["size"] = new JsonObject { ["files"] = new JsonArray("src/Parser.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer);
                })
                .On("checkpoint", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["committed"] = true,
                    ["sha"] = "0123456789abcdef0123456789abcdef01234567",
                    ["paths"] = new JsonArray(),
                    ["ignored"] = new JsonArray(),
                }));

            foreach (var check in new[] { "before" }.Concat(Enumerable.Range(1, checks).Select(at => $"check-{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}")))
            {
                _ = runner.On(check, run =>
                {
                    var settleable = run.Read!["settleable"].AsNames()!;
                    handed.Add((check, settleable.Holds("nx-1"), settleable.Holds(last)));
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read["items"].ToNode()!.DeepClone() });
                });
            }

            var definition = Parse(flow.ToString()) with
            {
                Amend = new FlowAmend("request", 5, null, "replan", $"check-{checks}", "replan.latest.scope", "items.build", "items.build", "items.build", null),
            };
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

            // The issues are triaged and owed; then the items that settle them land, before the checks.
            var owed = await coordinator.EndsAsync(cancel);
            Assert.True(FlowRunStatus.Paused == owed.Status, owed.Summary);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            var settled = await coordinator.EndsAsync(cancel);
            Assert.True(FlowRunStatus.Paused == settled.Status, settled.Summary);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out refused), refused);

            FlowSessionEnd? end = null;
            var cost = await DssHarness.Core.Work.CountedAsync(async () => end = await coordinator.EndsAsync(cancel), operations: true);

            Assert.True(FlowRunStatus.Done == end!.Status, $"{end.Summary} {string.Join("; ", coordinator.OpenQuestions.Select(asked => asked.Problem))}");
            Assert.Equal([("before", true, true), .. Enumerable.Range(1, checks).Select(at => ($"check-{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", false, false))], handed);
            return cost;
        }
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
        JsonNode? handed = null;
        var needing = WorkItem("a", "src/x/**");
        needing["needs"] = new JsonArray("triage+2");
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .On("triage", run => run.Issue!.Title == "the second hole"
                ? Joins(run.Issue.Title, "triage", "src/b/main.c")
                : run.Answers.Count == 0
                    ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["decide", "abort"])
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
            .OnAsync("plan", async (_, over) =>
            {
                await planning.Hand(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(needing.DeepClone(), WorkItem("b", "src/c/**")) });
            })
            .OnAsync("mend", (_, ended) => mending.Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => planning.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the second issue joined the first, whose triage waits on its question: the item that needs
        // the joined issue waits under that triage, the other is built, and the run waits on the question.
        var paused = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(["triage+2"], handed!.AsArray().Select(id => id!.GetValue<string>()));
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["triage"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items[1].build"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (triage), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // The triage answered, it sends its issue to fix: the item waits under the visit the joined issue goes with.
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "ask").Id, "idea", "the parser's", out var refused), refused);
        var session = coordinator.RunAsync(cancel);
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        await coordinator.SettledAsync(cancel);

        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (recover), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        var before = runner.Started.Count;
        Assert.Equal(("recover.mend", null), runner.Started[^1]);

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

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
        var needing = WorkItem("a", "src/x/**");
        needing["needs"] = new JsonArray("triage+2");
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate(runner.Starts);
        var retriaging = new StepStarts.Gate(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))

            // The second issue joins the first, whose triage asks and then lists its issue: no fix. The second is triaged
            // again on its own, and that triage, once let go on, sends it to fix.
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Spelling == "triage+2")
                {
                    return Joins(run.Issue!.Title, "triage", "src/b/main.c");
                }

                if (run.Issue!.Title == "the second hole")
                {
                    await retriaging.Hand(over);
                    return Course("fix", run.Issue.Title, "src/b/main.c");
                }

                return run.Answers.Count == 0
                    ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["decide", "abort"])
                    {
                        AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                    })
                    : Course("list", run.Issue.Title, "src/a/main.c");
            })
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read!["items"].ToNode()!.DeepClone() }))
            .OnAsync("plan", async (_, over) =>
            {
                await planning.Hand(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(needing.DeepClone(), WorkItem("b", "src/c/**")) });
            })
            .OnAsync("mend", (_, ended) => mending.Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => planning.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the second issue joined the first, whose triage waits on its question: the item that needs
        // the joined issue waits under that triage.
        var paused = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (triage), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // The first issue is listed, no fix: the joined one is triaged again on its own, and the item waits under that triage.
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "ask").Id, "idea", "the lexer's", out var refused), refused);
        var session = coordinator.RunAsync(cancel);
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage+3" && step.State == FlowInstanceState.Running));
        await coordinator.SettledAsync(cancel);

        Assert.Equal("list", coordinator.Instances["triage"].Output!["course"]!.GetValue<string>());
        Assert.Equal("the second hole", coordinator.Instances["triage+3"].Issue!.Title);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (triage+3), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // That triage sends the issue to fix: the item waits under the fix's visit.
        _ = retriaging.TrySetResult();
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        await coordinator.SettledAsync(cancel);

        Assert.Same(coordinator.Instances["triage+3"], coordinator.Instances["recover"].RaisedBy);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(["the fix of 'the second hole' (recover), which it needs"], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        var before = runner.Started.Count;

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        // The fix done, the held item starts on the tree it left, and the run ends done.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([("items[0].make", null), ("items[0].build", null)], runner.Started.Skip(before));
    }

    /// <summary>
    /// A work item a plan update gives another work item is met by the holds of a fix as that item stands: the item owning
    /// the file the triage names waits for the fix, and an update that changes it to own another directory, placed in the
    /// waiting instance, lets it go on beside the fix - its carrier built while the fix's visit still works. Red where an
    /// item given another work item is not told to the holds of a fix (<c>Scope.Item</c>'s tell to the run's schedule): the
    /// holds then meet the item the plan first gave, and it waits for the fix to end.
    /// </summary>
    [Fact]
    public async Task AWaitingItemAnUpdateGivesAnotherWorkItem_IsMetByTheHoldsOfAFixAsItNowStands()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ItemsBesideAFix) with
        {
            // No then: a then going back to the plan would reset every item and ask of the agents made in them, which
            // are open (openAgents) - the update's pieces are placed where its plan stands, which is what this row reads.
            Amend = new FlowAmend("request", 5, null, "replan", null, "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var moved = WorkItem("a", "src/z/**");
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .OnAsync("plan", (_, ended) => planning.Hand(ended))
            .OnAsync("mend", (_, ended) => mending.Hand(ended))
            .On("replan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["items"] = new JsonArray(moved.DeepClone(), WorkItem("b", "src/b/**")),
                ["scope"] = new JsonArray(new JsonObject
                {
                    ["kind"] = "changed",
                    ["item"] = moved.DeepClone(),
                    ["changed"] = "the a item owns another directory",
                    ["keep"] = "what stays",
                    ["undo"] = "what is taken back",
                    ["instead"] = "what is done instead",
                }),
            }));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;
        using var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "fix the tool" }, records: watched, updates: () => store.ReadFlowUpdates(layout));

        // The plan stands once the fix is at work: the item owning the triage's file waits for it, the other is built.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[1].build" && step.State == FlowInstanceState.Done));
        await coordinator.SettledAsync(cancel);
        Assert.Equal([FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"])], watched.Last!.Steps.Single(step => step.Instance == "items[0].make").WaitsOn);

        // The update gives the waiting item a work item owning another directory: it goes on beside the fix, its carrier -
        // the step that does a changed item again, run in the add step's name - built while the fix's visit still works.
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("the a item owns another directory")));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].build" && step.State == FlowInstanceState.Done));
        Assert.Equal("rebuild", coordinator.Instances["items[0].build"].Step.Name);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover.mend"].State);

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
    }

    /// <summary>
    /// A waiting work item a plan update gives a work item a fix's holds meet waits for that fix, though the item it was
    /// first given met none: the run keeps one agent open at a time, the item owning another directory waits for the slot
    /// the other item's agent holds, the update changes it to own the directory of the file the triage names, and once that
    /// agent is let go the item's carrier waits for the fix rather than start beside it. Red where an item given another
    /// work item is not told to the holds of a fix (<c>Scope.Item</c>'s tell to the run's schedule): the holds then meet the
    /// item the plan first gave, and it is built while the fix's visit still works.
    /// </summary>
    [Fact]
    public async Task AWaitingItemAnUpdateGivesAWorkItemAFixHolds_WaitsForThatFix_ThoughItsFirstMetNone()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ItemsBesideAFix
            .Replace("maxOpenAgents: 3\n", "maxOpenAgents: 1\n", StringComparison.Ordinal)
            .Replace(
                "        prompt: withdraw.md\n        outputs: out.json\n",
                "        prompt: withdraw.md\n        outputs: out.json\n      - name: drop\n        type: delete-agent\n        of: make\n        dependsOn: [build]\n",
                StringComparison.Ordinal)) with
        {
            // No then: a then going back to the plan would reset every item and ask of the agents made in them, which
            // are open (openAgents) - the update's pieces are placed where its plan stands, which is what this row reads.
            Amend = new FlowAmend("request", 5, null, "replan", null, "replan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var moved = WorkItem("a", "src/a/**");
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var building = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course("fix", run.Issue!.Title, "src/a/main.c"))
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .OnAsync("plan", (_, ended) => planning.Hand(ended))
            .OnAsync("mend", (_, ended) => mending.Hand(ended))
            .OnAsync("build", (_, ended) => building.Hand(ended))
            .On("replan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["items"] = new JsonArray(WorkItem("b", "src/b/**"), moved.DeepClone()),
                ["scope"] = new JsonArray(new JsonObject
                {
                    ["kind"] = "changed",
                    ["item"] = moved.DeepClone(),
                    ["changed"] = "the a item owns the parser's directory",
                    ["keep"] = "what stays",
                    ["undo"] = "what is taken back",
                    ["instead"] = "what is done instead",
                }),
            }));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;
        using var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "fix the tool" }, records: watched, updates: () => store.ReadFlowUpdates(layout));

        // The plan stands once the fix is at work: the first item's agent takes the one slot, and the item owning another
        // directory waits for it - for nothing the fix holds.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("b", "src/b/**"), WorkItem("a", "src/z/**")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].build" && step.State == FlowInstanceState.Running));
        await coordinator.SettledAsync(cancel);
        Assert.Equal([FlowWaits.OpenAgents], watched.Last!.Steps.Single(step => step.Instance == "items[1].make").WaitsOn);

        // The update gives the waiting item a work item owning the parser's directory, placed in its waiting instance.
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("the a item owns the parser's directory")));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "replan" && step.State == FlowInstanceState.Done));
        await coordinator.SettledAsync(cancel);

        // The slot is let go: the item now owns what the fix holds, and waits for the fix, never built beside it.
        _ = building.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].drop" && step.State == FlowInstanceState.Done));
        await coordinator.SettledAsync(cancel);
        Assert.Equal([FlowWaits.Fix("a hole in the parser", "recover", ["src/a/main.c"])], watched.Last!.Steps.Single(step => step.Instance == "items[1].make").WaitsOn);
        Assert.Equal((FlowInstanceState.NotStarted, FlowInstanceState.Running), (coordinator.Instances["items[1].make"].State, coordinator.Instances["recover.mend"].State));

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        _ = await coordinator.Ends(session);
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
        var runner = new FakeRunner();
        var joined = new StepStarts.Gate(runner.Starts);
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage", "src/b/main.c");
                }

                await joined.Hand(over);
                return Course("fix", run.Issue.Title, "src/a/main.c");
            })
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }))
            .On("remedy-check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = new JsonArray() }))
            .OnAsync("plan", (_, ended) => planning.Hand(ended))
            .OnAsync("mend", (_, ended) => mending.Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The plan stands once the one fix of both issues is at work.
        var session = coordinator.RunAsync(cancel);
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["items"] = new JsonArray(WorkItem("a", "src/a/**"), WorkItem("b", "src/b/**"), WorkItem("c", "src/c/**")),
        }));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "items[2].build" && step.State == FlowInstanceState.Done));
        await coordinator.SettledAsync(cancel);

        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[0].make"].State);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["items[1].make"].State);
        var steps = watched.Last!.Steps;
        Assert.Equal([FlowWaits.Fix("the first hole", "recover", ["src/a/main.c"])], steps.Single(step => step.Instance == "items[0].make").WaitsOn);
        Assert.Equal([FlowWaits.Fix("the second hole", "recover", ["src/b/main.c"])], steps.Single(step => step.Instance == "items[1].make").WaitsOn);
        Assert.False(coordinator.Instances.ContainsKey("recover+2"));

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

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
        Assert.Equal(["triage", .. Enumerable.Range(2, 149).Select(visit => $"triage+{visit.ToString(System.Globalization.CultureInfo.InvariantCulture)}")], triages.Select(triage => triage.Spelling));
    }

    /// <summary>
    /// What the issues being fixed hold is made again issue by issue: a run told 10 issues and one told 40, each issue sent
    /// to fix by its own triage, make each issue's part of the holds as often as each other - as it is taken and as its own
    /// triage and visits turn - never again for another issue's turn. Red where every part is made again at each look
    /// (<see cref="FlowReadsKept{TAnswer}.Refresh"/>), which makes the first issue's part as often as the issues after it
    /// turn.
    /// </summary>
    [Fact]
    public async Task EachIssuesPartOfTheHolds_IsMadeAgainOnlyAsWhatItReadTurns_HoweverManyIssuesTheRunHolds()
    {
        Assert.Equal(await TimesEachPartIsMade(10, 1), await TimesEachPartIsMade(40, 1));
    }

    /// <summary>
    /// An issue's part of the holds costs one look at its visit however many steps the visit holds: a visit of 2 steps and
    /// one of 20, each step beginning and ending in turn, make the issue's part as often as each other - its visit's own
    /// turns, its diagnosis beginning and a check ending tell it, never every step that begins or ends in it (the visit's
    /// marks, <c>FlowCoordinator.VisitMarks</c>). Red where every step of a visit tells the issue its part's read turned,
    /// which makes it again as often as the visit has steps.
    /// </summary>
    [Fact]
    public async Task AnIssuesPartOfTheHolds_IsMadeAsOftenHoweverManyStepsItsVisitHolds()
    {
        Assert.Equal(await TimesEachPartIsMade(3, 2), await TimesEachPartIsMade(3, 20));
    }

    /// <summary>
    /// How many times each issue's part of the holds is made, as the distinct counts over the issues, in a run told
    /// <paramref name="size"/> issues, each sent to fix by its own triage and fixed by a visit of <paramref name="steps"/>
    /// steps, one after another.
    /// </summary>
    private static async Task<int[]> TimesEachPartIsMade(int size, int steps)
    {
        var mends = string.Concat(Enumerable.Range(1, steps).Select(at => $"    - name: mend{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n      type: orient\n" + (at > 1 ? $"      dependsOn: [mend{(at - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}]\n" : string.Empty)));
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
            """ + "\n" + mends + """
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
        var titles = Enumerable.Range(1, size).Select(index => $"hole {index.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Issue(title))]))
            .On("triage", (FlowStepRun run) => Course("fix", run.Issue!.Title));
        var made = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), fixPartMade: at => made.AddOrUpdate(at, 1, (_, count) => count + 1));
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.RunAsync(cancel).WaitAsync(TimeSpan.FromSeconds(60), cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(size * steps, coordinator.Instances.Values.Count(instance => instance.Step.Name.StartsWith("mend", StringComparison.Ordinal) && instance.State == FlowInstanceState.Done));
        Assert.Equal([.. Enumerable.Range(0, size)], made.Keys.Order());
        return [.. made.Values.Distinct().Order()];
    }

    /// <summary>
    /// An issue is told as it is when it is asked, from its fix's fold on: being fixed until every remedy is folded, then
    /// fixed by the agents that folded it, in the commits once they are made, closed when the fix's last steps end, and fixed
    /// with nothing left once they have - the same to a step that looks it up, to the handoff's {run.preExisting}, and of an
    /// issue joined to that fix. Red where the state waits for the visit's end: the run's handoff then told a person that a fix folded and
    /// committed minutes before was still to be settled (FlowCoordinator.ToldAs).
    /// </summary>
    [Fact]
    public async Task AnIssueWhoseFixIsFolded_IsToldFixed_ByItsCommitAndAgent_WhileTheFixsLastStepsRun()
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: remedies
                  dependsOn: [diagnose]
                  forEach: diagnose.items
                  steps:
                    - name: made
                      type: create-agent
                      agent: worker.md
                    - name: turn
                      type: ci-read
                      dependsOn: [made]
                    - name: fold
                      type: fold
                      of: made
                      dependsOn: [turn]
                    - name: checkpoint
                      type: commit
                      message: checkpoint
                      dependsOn: [fold]
                    - name: review
                      type: reason
                      dependsOn: [checkpoint]
                      prompt: work.md
                      outputs: work.json
                      onPreExisting: triage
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
        List<IReadOnlyList<string>> told = [];
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var joined = new StepStarts.Gate(runner.Starts);
        var firstLooked = new StepStarts.Gate(runner.Starts);
        static bool Second(FlowStepRun run) => run.Spelling.Contains("[1]", StringComparison.Ordinal);
        _ = runner
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Spelling == "triage+2")
                {
                    return Joins(run.Issue!.Title, "triage");
                }

                await joined.Hand(over);
                return Course("fix", run.Issue!.Title);
            })
            .On("diagnose", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"items": ["x", "y"]}""")))
            .OnAsync("turn", async (run, over) =>
            {
                // The second remedy folds once the first, committed, was looked at: held by a step that holds nothing of the
                // main tree, for a fold held so would keep the first one's commit from it.
                if (Second(run))
                {
                    await firstLooked.Hand(over);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("checkpoint", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["committed"] = true,
                ["sha"] = new string(Second(run) ? 'b' : 'a', 40),
            }))
            .OnAsync("review", async run =>
            {
                told.Add(await run.Issues!(null, cancel));

                if (!Second(run))
                {
                    _ = firstLooked.TrySetResult();
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var agents = string.Join(", ", coordinator.Instances.Values.Where(step => step.Step.Type == "fold").OrderBy(step => step.MadeAt).Select(step => step.WorksIn));
        var landed = $"in {AgentCommit.Short(new string('a', 40))}, {AgentCommit.Short(new string('b', 40))} by agents {agents}";
        Assert.Equal(2, told.Count);
        Assert.Equal(
            ["triage+2: being fixed with triage - the second hole (src/Parser.cs)", "triage: being fixed - the first hole (src/Parser.cs)"],
            told[0]);
        Assert.Equal(
            [
                $"triage+2: fixed with triage {landed}, closed when the fix's last steps end - the second hole (src/Parser.cs)",
                $"triage: fixed {landed}, closed when the fix's last steps end - the first hole (src/Parser.cs)",
            ],
            told[1]);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem;
        Assert.Contains($"triage: fixed {landed} - the first hole (src/Parser.cs)", asked, StringComparison.Ordinal);
        Assert.Contains($"triage+2: fixed with triage {landed} - the second hole (src/Parser.cs)", asked, StringComparison.Ordinal);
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
        var runner = new FakeRunner();
        var mending = new Dictionary<string, StepStarts.Gate<FlowStepResult>>(StringComparer.Ordinal)
        {
            ["recover.mend"] = new(runner.Starts),
            ["recover+2.mend"] = new(runner.Starts),
        };
        _ = runner
            .On("first", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole")]))
            .On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", (run, ended) => mending[run.Spelling].Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => new[] { "recover.mend", "recover+2.mend" }.All(mend => snapshot.Steps.Any(step => step.Instance == mend && step.State == FlowInstanceState.Running)));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        // The second issue's visit ends first.
        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        _ = mending["recover+2.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+2" && step.State == FlowInstanceState.Done));
        _ = mending["recover.mend"].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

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
        var runner = new FakeRunner();
        var mending = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .OnAsync("mend", (_, ended) => mending.Hand(ended));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;

        // While the fix works, the step after the report waits for it, saying so, and has asked nothing.
        Assert.Equal([FlowWaits.IssueWork], watched.Last!.Steps.Single(step => step.Instance == "tell").WaitsOn);
        Assert.Empty(coordinator.OpenQuestions);

        _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            "what was there before: triage: fixed - a hole (src/Parser.cs)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
    }

    /// <summary>
    /// An always step an issue's work holds says so from the triage to the end of the fix it asked for, in every record until the
    /// walk that lets it go, which starts it: a record made between the two steps of that work finds the next not made yet, and
    /// never says the step let go. Red where such a record says that work is over (FlowCoordinator.AskTheHeld): the step is said
    /// not yet weighed and held again.
    /// </summary>
    [Fact]
    public async Task AStepAnIssuesWorkHolds_IsSaidHeldFromItsTriageToTheEndOfItsFix()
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
              - name: audit
                type: reason
                always: true
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: tell
                type: orient
                always: true
                dependsOn: [audit]
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner()
            .On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var said = new List<string>();
        var watched = new Watched(runner.Starts, null, snapshot =>
        {
            // What tell waits on at each change from where it is held on, each word once as it turns.
            if (snapshot.Steps.SingleOrDefault(step => step.Instance == "tell") is { State: FlowInstanceState.NotStarted, WaitsOn: { Count: > 0 } words }
                && (said.Count > 0 || words.Contains(FlowWaits.IssueWork))
                && said.LastOrDefault() != string.Join(", ", words))
            {
                said.Add(string.Join(", ", words));
            }

            return false;
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

        // One word through both, and started only once the fix is in.
        Assert.Equal([FlowWaits.IssueWork], said);
        Assert.True(coordinator.Instances["recover.mend"].EndedIn < coordinator.Instances["tell"].AttemptBegan);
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

        var end = await coordinator.EndsAsync(cancel);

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
    /// The step of a fix that waits as the run is taken up from its records is an issue's work still: the run pauses as the
    /// fix's making waits for the slot a kept agent holds and another issue is triaged; the session that takes it up ends that
    /// triage, begins the always phase, and the always step it runs again waits for the fix, whose making fails as nothing
    /// frees the slot - and starts only then, as in a session that raised the fix itself
    /// (<see cref="AnAlwaysStepWaitingForAnIssuesWork_IsNeverFailedAsStalled_WhenThatWorkCannotStart"/>). Red where the steps
    /// of a visit of the recovery are counted only as each turns itself (FlowCoordinator.SettlingTurned): placed before the
    /// visit is given its source, the making is counted for no issue's, and the always step starts beside it.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStepOfARunTakenUp_WaitsForTheStepOfAFixThatWaitedInItsRecords()
    {
        var again = new FakeRunner().On("triage", run => Course("unproven", run.Issue!.Title));
        await TakenUpAfterAPauseAsync(
            """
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
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """,
            new FakeRunner().On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole"), Issue("another hole")])),
            held: "recover.make",
            again,
            (resumed, status) =>
            {
                var (make, audit) = (resumed.Instances["recover.make"], resumed.Instances["audit+2"]);

                Assert.Equal(FlowRunStatus.Paused, status);
                Assert.Equal((FlowInstanceState.Failed, "it could not start: it waits on open agents, and nothing left in the run frees it"), (make.State, make.Error));
                Assert.Equal(FlowInstanceState.Done, audit.State);
                Assert.True(make.EndedIn < audit.AttemptBegan, $"the always step began at {audit.AttemptBegan}, before the fix's making ended at {make.EndedIn}");
                Assert.Equal(["triage+2", "audit+2"], again.Started.Select(start => start.Instance));
            });
    }

    /// <summary>
    /// A step that waits for one this session runs again is not failed as stalled with it: <c>told</c> was drawn as
    /// <c>first</c> and <c>audit</c> had ended, and waited for an issue's triage as the run was paused; the session that takes
    /// the run up runs the always steps again, and <c>first</c> cannot start, its slot the kept agent's since. It alone fails,
    /// and is passed over; <c>told</c> starts once it and <c>audit</c> have ended. Red where every step left waiting is failed
    /// at once (FlowCoordinator.FailStalled over FlowHolds.HeldBy).
    /// </summary>
    [Fact]
    public async Task AStepThatWaitsForOneThatCannotStart_IsNotFailedWithIt()
    {
        var again = new FakeRunner().On("triage", run => Course("unproven", run.Issue!.Title));
        await TakenUpAfterAPauseAsync(
            """
            name: flow
            maxOpenAgents: 1
            steps:
              - name: first
                type: create-agent
                agent: mender.md
                always: true
                onFailure: continue
              - name: keep
                type: create-agent
                agent: keeper.md
                always: true
                dependsOn: [first]
              - name: audit
                type: reason
                always: true
                dependsOn: [keep]
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: told
                type: reason
                always: true
                dependsOn: [first, audit]
                prompt: told.md
                outputs: told.json
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
            """,
            new FakeRunner()
                .On("first", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no agent was made"))
                .On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("another hole")])),
            held: "told",
            again,
            (resumed, status) =>
            {
                var (first, told) = (resumed.Instances["first+2"], resumed.Instances["told"]);

                Assert.Equal((FlowInstanceState.Failed, "it could not start: it waits on open agents, and nothing left in the run frees it"), (first.State, first.Error));
                Assert.Equal((FlowInstanceState.Done, (string?)null), (told.State, told.Error));
                Assert.Equal(FlowRunStatus.Done, status);
                Assert.Equal(["triage", "audit+2", "told"], again.Started.Select(start => start.Instance));
            });
    }

    /// <summary>
    /// k always steps that cannot start, each drawn as the one before it failed, beside k that wait for the last of them, fail
    /// in work linear in k: the session that takes the run up fails them one after another, and goes over what waits for them
    /// only as it is free. Red where every step left waiting is gone over as each fails (FlowCoordinator.FailStalled over
    /// FlowHolds.Held): k passes, each over the k that wait.
    /// </summary>
    [Fact]
    public async Task StepsThatCannotStart_FailInWorkLinearInThemAndInWhatWaitsForThem()
    {
        var opened = new List<OverSessions>();

        try
        {
            _ = await LinearWork.HoldsMadeAsync(
                async size =>
                {
                    OverSessions? flow = null;
                    var runner = new FakeRunner()
                        .On("audit", run => run.Visit == 1
                            ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")])
                            : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                        .On("triage", run =>
                        {
                            flow!.Engine.RequestPause("interrupt", all: true);
                            return Course("unproven", run.Issue!.Title);
                        });

                    foreach (var at in Enumerable.Range(1, size))
                    {
                        _ = runner.On($"make-{at}", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no agent was made"));
                    }

                    flow = new OverSessions(Parse(ManyThatCannotStart(size)), runner);
                    opened.Add(flow);
                    Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
                    Assert.All(Enumerable.Range(1, size), at => Assert.Equal(FlowInstanceState.NotStarted, flow.Engine.Instances[$"told-{at}"].State));
                    flow.Resume();

                    return async () =>
                    {
                        var ended = await flow.SessionAsync();

                        _ = Core.Work.Uncounted(() =>
                        {
                            Assert.Equal(FlowRunStatus.Done, ended);
                            Assert.All(Enumerable.Range(1, size), at =>
                            {
                                Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused), (flow.Engine.Instances[$"make-{at}+2"].State, flow.Engine.Instances[$"make-{at}+2"].Exit));
                                Assert.Equal(FlowInstanceState.Done, flow.Engine.Instances[$"told-{at}"].State);
                            });
                            return true;
                        });
                    };
                },
                10,
                operations: true);
        }
        finally
        {
            foreach (var flow in opened)
            {
                flow.Dispose();
            }
        }

        static string ManyThatCannotStart(int size)
            => string.Join('\n',
                [
                    "name: flow",
                    "maxOpenAgents: 1",
                    "steps:",
                    .. Enumerable.Range(1, size).Select(at =>
                        $"  - {{ name: make-{at}, type: create-agent, agent: mender.md, always: true, onFailure: continue{(at > 1 ? $", dependsOn: [make-{at - 1}]" : "")} }}"),
                    $"  - {{ name: keep, type: create-agent, agent: keeper.md, always: true, dependsOn: [make-{size}] }}",
                    "  - { name: audit, type: reason, always: true, prompt: work.md, outputs: work.json, onPreExisting: triage, dependsOn: [keep] }",
                    .. Enumerable.Range(1, size).Select(at =>
                        $"  - {{ name: told-{at}, type: reason, always: true, prompt: told.md, outputs: told.json, dependsOn: [make-{size}, audit] }}"),
                    "  - { name: triage, type: reason, prompt: triage.md, outputs: pre-existing.json, raised: preExisting }",
                ]);
    }

    /// <summary>
    /// The k steps of an issue's fix that cannot start, each drawn as the one before it failed, fail in work linear in k beside
    /// k always steps that wait for that fix, and those start only once the last has failed. Red where the always steps an
    /// issue's work holds are gone over as each step of it fails (FlowCoordinator.FailStalled over QueueWalk.Undecided of every class): k
    /// passes, each over the k that wait; and where a record made between two of those steps says that work is over
    /// (FlowCoordinator.AskTheHeld): the k are let go and held again at each.
    /// </summary>
    [Fact]
    public async Task StepsOfAFixThatCannotStart_FailInWorkLinearInThemAndInTheAlwaysStepsThatWaitForIt()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var runner = new FakeRunner()
                    .On("audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")]))
                    .On("triage", run => Course("fix", run.Issue!.Title));
                var definition = Parse(string.Join('\n',
                [
                    "name: flow",
                    "maxOpenAgents: 1",
                    "recover:",
                    "  onSuccess: failed-step",
                    "  onFailure: pause",
                    "  steps:",
                    .. Enumerable.Range(1, size).Select(at =>
                        $"    - {{ name: make-{at}, type: create-agent, agent: mender.md, onFailure: continue{(at > 1 ? $", dependsOn: [make-{at - 1}]" : "")} }}"),
                    "steps:",
                    "  - { name: keep, type: create-agent, agent: keeper.md }",
                    "  - { name: audit, type: reason, always: true, prompt: work.md, outputs: work.json, onPreExisting: triage }",
                    .. Enumerable.Range(1, size).Select(at =>
                        $"  - {{ name: told-{at}, type: reason, always: true, prompt: told.md, outputs: told.json, dependsOn: [audit] }}"),
                    "  - { name: triage, type: reason, prompt: triage.md, outputs: pre-existing.json, raised: preExisting, onAddress: recover }",
                ]));
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    _ = Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        var last = coordinator.Instances[$"recover.make-{size}"];
                        Assert.All(Enumerable.Range(1, size), at =>
                        {
                            var (make, told) = (coordinator.Instances[$"recover.make-{at}"], coordinator.Instances[$"told-{at}"]);
                            Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused), (make.State, make.Exit));
                            Assert.Equal(FlowInstanceState.Done, told.State);
                            Assert.True(last.EndedIn < told.AttemptBegan);
                        });
                        return true;
                    });
                };
            },
            10,
            operations: true);

    /// <summary>
    /// Runs <paramref name="text"/> until the triage of "another hole" runs and <paramref name="held"/> waits to start, pauses
    /// it there, all, and takes it up from its records with <paramref name="again"/>; <paramref name="holds"/> is asked of the
    /// second session as it ended. The triage of any other issue answers fix.
    /// </summary>
    /// <param name="text">The definition.</param>
    /// <param name="first">What runs the first session's steps; its triages are scripted here.</param>
    /// <param name="held">The step that waits as the run is paused.</param>
    /// <param name="again">What runs the second session's.</param>
    /// <param name="holds">What the second session's engine, and how it ended, are held to.</param>
    private static async Task TakenUpAfterAPauseAsync(string text, FakeRunner first, string held, FakeRunner again, Action<FlowCoordinator, FlowRunStatus> holds)
    {
        using var temp = new TempDirectory();
        var definition = Parse(text);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;
        var triaging = new StepStarts.Gate<FlowStepResult>(first.Starts);
        _ = first.OnAsync("triage", (run, ended) => run.Issue!.Title == "another hole" ? triaging.Hand(ended) : Task.FromResult(Course("fix", run.Issue.Title)));
        FlowRunRecords Records() => new(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);

        using (var records = Records())
        {
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == held && step.State == FlowInstanceState.NotStarted)
                && snapshot.Steps.Any(step => step.Step == "triage" && step.State == FlowInstanceState.Running && step.Issue?.Title == "another hole"));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);
            await watched.Seen;
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances[held].State);
        }

        using (var records = Records())
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: records, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
            holds(resumed, (await resumed.EndsAsync(cancel)).Status);
        }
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

            _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            // The always step reads the run's words once every triage has answered.
            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "pause");
            Assert.Equal("what was there before: pe-1: listed - a broken test (src/Parser.cs); triage+2: duplicate of pe-1 - the same broken test (src/Parser.cs)", asked.Problem);
        }

        // The file holds the one listed issue, proven; the duplicate added nothing.
        var issues = store.ReadSpeltPreExistingIssues(layout);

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

            _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "pause");
            Assert.Equal("what was there before: nx-1: next round - a broken test (src/Parser.cs)", asked.Problem);
        }

        // The run's next round holds the issue, sized, by its id; its list of listed issues holds none.
        var owed = store.ReadSpeltNextRound(layout);

        Assert.NotNull(owed);
        var issue = Assert.Single(owed.Issues);
        Assert.Equal("nx-1", issue.Id);
        Assert.Equal("a broken test", issue.Title);
        Assert.Equal(["src/Parser.cs"], issue.Files);
        Assert.Equal("the leg the parser tests build", issue.Build);
        Assert.Equal(["the parser's cells of the universe"], issue.MeasureFirst);
        Assert.Empty(store.ReadSpeltPreExistingIssues(layout)!.Issues);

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

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The re-reported issue raised no second triage, and the run's records say which triage holds it; the new issue
        // raised its one, and the run ends done.
        Assert.Equal([("first", null), ("second", null), ("triage", "a broken test"), ("triage+2", "a stale document")], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage"));
        Assert.Contains(("second", "pre-existing issue 'a broken test' (src/Parser.cs) reported again: triage triages it"), said.Details);
    }

    /// <summary>
    /// One report that names one issue twice raises one triage for it, asked of the run's cap once, and the run's records
    /// say the second is held by it: below the cap the triage runs; at the cap it is refused, one record of it and no second,
    /// and the record says the triage raised for it was refused. Red where the second is decided again once the first was
    /// raised or refused, and a refused triage, which holds nothing, has a second refused beside it
    /// (FlowCoordinator.RaiseIssues, FlowCoordinator.OutcomesOf).
    /// </summary>
    /// <param name="most">The run's cap on its instances.</param>
    /// <param name="state">How the triage ends.</param>
    /// <param name="does">What the run's records say of the triage that holds the issue named again.</param>
    [Theory]
    [InlineData(2, FlowInstanceState.Done, "triages it")]
    [InlineData(1, FlowInstanceState.Paused, "was raised for it and refused at the cap on the run's instances")]
    public async Task AnIssueOneReportNamesTwice_RaisesOneTriage_AtTheCapAndBelowIt(int most, FlowInstanceState state, string does)
    {
        var definition = Parse($"""
            name: flow
            maxInstances: {most}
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
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success,
                preExisting:
                [
                    Issue("a broken test"),
                    new FlowPreExistingReport("a broken test", "worded differently", "src/Parser.cs", "saw it again", false),
                ]))
            .On("triage", run => Course("unproven", run.Issue!.Title));
        var said = new Said();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: said);

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            [("triage", state)],
            coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").Select(instance => (instance.Spelling, instance.State)));
        Assert.Equal(state == FlowInstanceState.Done, coordinator.Instances["triage"].Exit is not HarnessExit.Refused);
        Assert.Contains(("think", $"pre-existing issue 'a broken test' (src/Parser.cs) reported again: triage {does}"), said.Details);
    }

    /// <summary>
    /// An issue one report names twice, whose triage was refused at the cap, is decided once across a crash that came before
    /// the report was written raised: the process ends at the refused triage's first record, its failure owed, and the session
    /// that takes the run up decides that failure first - <c>continue</c>, so the triage holds nothing of its own any more -
    /// then claims it for the first issue, and the claimed triage holds the second as it did: one triage, refused, no second
    /// refused, no second failure decided, and the run's records say the second was raised for and refused. Red where a
    /// claimed triage holds nothing named after it, so the second is raised again and refused again
    /// (FlowCoordinator.OutcomesOf).
    /// </summary>
    [Fact]
    public async Task AnIssueNamedTwice_WhoseTriageWasRefusedAtTheCap_IsDecidedOnce_AcrossACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxInstances: 1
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
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success,
                preExisting:
                [
                    Issue("a broken test"),
                    new FlowPreExistingReport("a broken test", "worded differently", "src/Parser.cs", "saw it again", false),
                ]));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            // The process ends at the refused triage's first record, which lands: its failure owed, and the reporter's record
            // still owing its issues.
            var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "triage" && to == nameof(FlowInstanceState.Failed));
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: crashing).EndsAsync(cancel);
            Assert.True(crashing.Ended);
        }

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            var said = new Said(records);
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: said, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));

            var end = await resumed.EndsAsync(cancel);

            // One triage, refused, its failure passed over once; the second naming held by it, never raised nor refused again.
            Assert.Equal(
                [("triage", FlowInstanceState.Failed, (int?)HarnessExit.Refused, (FlowFailure?)FlowFailure.PassedOver)],
                resumed.Instances.Values.Where(instance => instance.Step.Name == "triage").Select(instance => (instance.Spelling, instance.State, instance.Exit, instance.Failure)));
            Assert.Empty(resumed.OpenQuestions);
            Assert.Equal(["triage"], end.PassedOver);
            Assert.Contains(("think", "pre-existing issue 'a broken test' (src/Parser.cs) reported again: triage was raised for it and refused at the cap on the run's instances"), said.Details);
        }
    }

    /// <summary>
    /// An issue that blocks is held only by a triage that blocks: a report naming one issue first as not blocking, then twice
    /// as blocking, raises two triages - the first holds what does not block, the second what blocks - and the third naming
    /// is held by the second, never by the first. Red where an issue named again is held by the first triage of its title
    /// and place whatever it blocks (FlowCoordinator.OutcomesOf).
    /// </summary>
    [Fact]
    public void AnIssueThatBlocks_IsHeldOnlyByATriageThatBlocks()
    {
        var issues = new[] { false, true, true }
            .Select(blocks => new FlowPreExistingReport("a hole", "what it is", "src/Parser.cs", "read the file and saw it", blocks))
            .ToList();

        var decided = FlowCoordinator.OutcomesOf(issues, _ => null, _ => null, out var raising);

        Assert.Equal(2, raising);
        Assert.Equal(
            [
                (FlowCoordinator.IssueOutcome.Raised, (FlowInstance?)null, 0),
                (FlowCoordinator.IssueOutcome.Raised, null, 1),
                (FlowCoordinator.IssueOutcome.NamedAgain, null, 1),
            ],
            decided);
    }

    /// <summary>
    /// What one report decides of the issues it names is decided in one pass, each issue looked up and never looked for among
    /// the others: k issues, each title named twice and one in three blocking, take steps linear in k. Red where an issue named
    /// again is found by going through those raised before it (FlowCoordinator.OutcomesOf).
    /// </summary>
    [Fact]
    public void WhatOneReportDecidesOfItsIssues_TakesWorkLinearInThem()
        => _ = LinearWork.Holds(
            size =>
            {
                var issues = Enumerable.Range(0, size)
                    .Select(at => new FlowPreExistingReport($"issue {at / 2}", "what it is", "src/Parser.cs", "read the file and saw it", at % 3 == 0))
                    .ToList();
                return () => Assert.Equal(size, FlowCoordinator.OutcomesOf(issues, _ => null, _ => null, out _).Length);
            },
            1_000);

    /// <summary>
    /// However many triages of one issue failed, a report of it is decided without going through them: reporters, each after
    /// the one before, that each name the issue once the triage raised for the one before has failed - which holds it no
    /// more - raise a triage each, every one failing, in work linear in how many there are. Each reporter begins once the one
    /// before has ended, so it and the triage it waits for are the two reasoning agents the run has at once. Red where the triage that holds an issue is looked for among
    /// every triage of its title and place, each report going through all that failed before it (FlowCoordinator.HolderOf,
    /// FlowRunKept.HoldingIssue).
    /// </summary>
    [Fact]
    public async Task EachReportOfAnIssueWhoseTriagesFailed_IsDecidedWithoutGoingThroughThem()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var reporters = Enumerable.Range(1, size).Select(at => DeepFlow.Name("r", at)).ToList();
                var definition = Parse(
                    "name: flow\nsteps:\n"
                    + string.Concat(reporters.Select((name, at) => $"  - name: {name}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n"
                        + (at > 0 ? $"    dependsOn: [{reporters[at - 1]}]\n" : string.Empty)
                        + "    onPreExisting: triage\n"))
                    + "  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n    onFailure: continue\n");

                // The triage raised for each report fails, and the next reporter reports once it has.
                var runner = new FakeRunner().On("triage", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the triage failed"));
                var failed = Enumerable.Range(0, size + 1).Select(_ => new StepStarts.Gate(runner.Starts)).ToArray();
                failed[0].SetResult();

                foreach (var (name, at) in reporters.Select((name, at) => (name, at)))
                {
                    var before = failed[at];
                    _ = runner.OnAsync(name, async (_, over) =>
                    {
                        await before.Hand(over).ConfigureAwait(false);
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole")]);
                    });
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), taken: snapshot => _ = DssHarness.Core.Work.Uncounted(() =>
                {
                    lock (seen)
                    {
                        return snapshot.About is { State: FlowInstanceState.Failed } about && about.Place.Step.Name == "triage" && seen.Add(about.Instance) && failed[seen.Count].TrySetResult();
                    }
                }));

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                    // What the row reads of the run once it ended is no step of the engine's.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(size, coordinator.Instances.Values.Count(instance => instance.Step.Name == "triage" && instance.State == FlowInstanceState.Failed));
                        Assert.Equal(size, runner.Started.Count(started => started.Issue == "a hole"));
                        Assert.NotEqual(FlowRunStatus.Paused, end.Status);
                        return true;
                    });
                };
            },
            10);

    /// <summary>
    /// A step that reports issues looks up every issue the run holds - each one's id, what became of it, its title and
    /// where it is, a duplicate left out for its issue is there under its own, and one whose triage has not ended being
    /// triaged - sent there by the fixed words at its prompt's end, so a repeat it would word its own way raises no triage
    /// to merge it; a step the run holds none for is given its prompt as filled. A triage looks up only the issues taken
    /// before its own, each marked where it may join it - being triaged, being fixed or fixed - so it names the one its
    /// issue repeats, or the one whose root cause it shares, by its id; the first of those raised together finds none and
    /// is sent to look by nothing. No issue is pushed into any prompt.
    /// </summary>
    [Fact]
    public async Task AStepThatReportsIssues_LooksUpEveryIssueTheRunHolds()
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
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var runner = new FakeRunner();
        var laterStarted = new StepStarts.Gate(runner.Starts);
        var thirdStarted = new StepStarts.Gate(runner.Starts);
        var secondLooked = new StepStarts.Gate(runner.Starts);
        var twoTriaged = new StepStarts.Gate(runner.Starts);
        var watched = new Watched(runner.Starts, null, BothTriaged);
        watched.Once(() => twoTriaged.TrySetResult());
        string PromptOf(FlowStepRun run)
        {
            lock (prompts)
            {
                return prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
            }
        }

        async Task LookAsync(FlowStepRun run)
        {
            var looked = await run.Issues!(null, TestContext.Current.CancellationToken);

            lock (prompts)
            {
                found[run.Spelling] = looked;
            }
        }

        _ = runner
            .OnAsync("think", async run =>
            {
                _ = PromptOf(run);
                await LookAsync(run);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a stale document"), Issue("a dead link")]);
            })
            .OnAsync("gate", async (_, over) =>
            {
                await twoTriaged.Hand(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("later", async run =>
            {
                _ = PromptOf(run);
                await LookAsync(run);
                laterStarted.TrySetResult();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("triage", async (run, over) =>
            {
                _ = PromptOf(run);
                await LookAsync(run);

                // Each looks before what it waits for lets the run go on, so it finds the run as the row says.
                switch (run.Issue!.Title)
                {
                    case "a broken test":
                        await secondLooked.Hand(over);
                        return Course("list", run.Issue.Title);
                    case "a stale document":
                        secondLooked.TrySetResult();
                        await thirdStarted.Hand(over);
                        return Naming("duplicate", run.Issue.Title, "duplicates", "triage");
                    default:
                        thirdStarted.TrySetResult();
                        await laterStarted.Hand(over);
                        return Course("unproven", run.Issue.Title);
                }
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => named == "work.md" ? "Do the work." : "Triage it.");

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("Do the work.", prompts["think"]);
        Assert.Equal([], found["think"]);
        Assert.Equal("Do the work." + ReporterLooks, prompts["later"]);
        Assert.Equal(["pe-1: listed - a broken test (src/Parser.cs)", "triage+3: being triaged - a dead link (src/Parser.cs)"], found["later"]);

        // Two reasoning agents at a time: the first two triages start together - the first finding none, for every other
        // was taken after it, and the second the first, being triaged, which it may join - and the third once the first has
        // listed its issue: finding that, and the second still being triaged, which it may join, as it may not the listed one.
        Assert.Equal("Triage it.", prompts["triage"]);
        Assert.Equal([], found["triage"]);
        Assert.Equal("Triage it." + TriageLooks, prompts["triage+2"]);
        Assert.Equal(["triage: being triaged - a broken test (src/Parser.cs) [may join]"], found["triage+2"]);
        Assert.Equal("Triage it." + TriageLooks, prompts["triage+3"]);
        Assert.Equal(["pe-1: listed - a broken test (src/Parser.cs)", "triage+2: being triaged - a stale document (src/Parser.cs) [may join]"], found["triage+3"]);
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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
            .On("triage", run => run.Spelling == "triage" ? Course("fix", run.Issue!.Title) : Naming("duplicate", run.Issue!.Title, "duplicates", "triage"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // One visit of the recovery fixed the one issue, and both steps it stopped ran again after it.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("duplicate", coordinator.Instances["triage+2"].Output!["course"]!.GetValue<string>());
        Assert.Equal(["recover"], coordinator.Instances.Keys.Where(id => id.StartsWith("recover", StringComparison.Ordinal) && !id.Contains('.', StringComparison.Ordinal)));
        Assert.Equal(1, runner.Started.Count(started => started.Instance == "recover.mend"));
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["first+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
        Assert.Equal("recover", coordinator.Said(coordinator.Instances["second"].LeftBy));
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
        var runner = new FakeRunner();
        var deciding = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("first", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("second", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the build is broken", blocks: true), Issue("a test is red", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("triage", (run, ended) => run.Spelling == "triage"
                ? deciding.Hand(ended)
                : Task.FromResult(run.Issue!.Title == "a test is red" ? Course("fix", run.Issue.Title) : Naming("duplicate", run.Issue.Title, "duplicates", "triage")));
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Instance == "recover" && step.State == FlowInstanceState.Done));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);
        var cancel = TestContext.Current.CancellationToken;

        var session = coordinator.RunAsync(cancel);
        await watched.Seen;
        await coordinator.SettledAsync(cancel);

        // The second step's own issue is fixed, and the one it repeats is still being triaged: the step waits for it.
        Assert.Equal(("triage", "the build is broken"), runner.Started.Single(started => started.Instance == "triage"));
        Assert.Equal("duplicate", coordinator.Instances["triage+2"].Output!["course"]!.GetValue<string>());
        Assert.Equal("fix", coordinator.Instances["triage+3"].Output!["course"]!.GetValue<string>());
        Assert.False(coordinator.Instances.ContainsKey("second+2"));

        _ = deciding.TrySetResult(Course("list", "the build is broken"));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["second+2"].State);
        Assert.Equal("recover", coordinator.Said(coordinator.Instances["second"].LeftBy));
        Assert.False(coordinator.Instances.ContainsKey("first+2"));
        Assert.Equal(1, runner.Started.Count(started => started.Instance == "recover.mend"));
    }

    /// <summary>
    /// A step that meets an issue again after its fix was done raises a triage of it anew, and that triage finds the fix
    /// did not hold for its issue: the fixed issue is found fixed, marked as fixed before its own was met, and the triage
    /// is told that where its issue is one so marked the course is fix, never duplicate. An answer that names it a duplicate all the same is refused, its step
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
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("think", asked => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: asked <= 2 ? [Issue("a hole in the parser", blocks: true)] : []))
            .OnAsync("triage", async run =>
            {
                var looked = await run.Issues!(null, TestContext.Current.CancellationToken);

                lock (prompts)
                {
                    prompts[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
                    found[run.Spelling] = looked;
                }

                return run.Spelling == "triage" ? Course("fix", run.Issue!.Title) : Naming("duplicate", run.Issue!.Title, "duplicates", "triage");
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, _) => "Triage it.");

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Triage it." + TriageLooks, prompts["triage+2"]);
        Assert.Equal(["triage: fixed - a hole in the parser (src/Parser.cs) [may join] [fixed before yours was met]"], found["triage+2"]);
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
                    diagnosed[run.Spelling] = (run.WorksIn, SpeltRun.Spelt(run.GoesOnWith, run.Ids));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, named) => named);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var runner = new FakeRunner();
        var watched = new Watched(runner.Starts, null, _ => false);
        var diagnosed = new Dictionary<string, (string? Agent, IReadOnlyList<FlowWorkedFrom> GoesOnWith)>(StringComparer.Ordinal);
        _ = runner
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
            .On("triage", run => run.Spelling == "triage+2" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage") : Course("fix", run.Issue!.Title))

            // The first fix ends once the duplicate is settled by it.
            .OnAsync("diagnose", async run =>
            {
                if (run.Spelling == "recover.diagnose")
                {
                    await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
                }

                lock (diagnosed)
                {
                    diagnosed[run.Spelling] = (run.WorksIn, SpeltRun.Spelt(run.GoesOnWith, run.Ids));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched, workflowFile: (_, named) => named);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
    /// read back as it is, never weighed again over the visits around it.
    /// </summary>
    [Fact]
    public async Task AVisitsThread_IsTheOneItWasMadeIn_ADuplicateThatEndedLaterMovingItNeitherBeforeAResumeNorAfter()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ThreeReporters);
        const string Hole = "a hole in the parser";
        const string Field = "the parser drops a field";
        var diagnosed = new Dictionary<string, (string? Agent, IReadOnlyList<FlowWorkedFrom> GoesOnWith)>(StringComparer.Ordinal);
        var thirdRan = 0;
        Watched? watching = null;
        RunWait<bool> Seen(Func<FlowSnapshot, bool> holds, [CallerArgumentExpression(nameof(holds))] string said = "") => watching!.Until(holds, said);
        static bool Ended(FlowSnapshot snapshot, string instance) => snapshot.Steps.Any(step => step.Instance == instance && step.State == FlowInstanceState.Done);
        var first = new FakeRunner();
        _ = first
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
            .On("triage", run => run.Spelling == "triage+3" ? Naming("duplicate", run.Issue!.Title, "duplicates", "triage") : Course("fix", run.Issue!.Title))

            // The second visit's diagnosis is at work when the duplicate ends, and the pause comes while it is.
            .OnAsync("diagnose", async (run, over) =>
            {
                lock (diagnosed)
                {
                    diagnosed[run.Spelling] = (run.WorksIn, SpeltRun.Spelt(run.GoesOnWith, run.Ids));
                }

                if (run.Spelling == "recover+2.diagnose")
                {
                    _ = await new StepStarts.Gate(first.Starts).Hand(over);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var cancel = TestContext.Current.CancellationToken;

        FlowRecoveryThread? made;
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            watching = new Watched(first.Starts, records, _ => false);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watching, workflowFile: (_, named) => named);
            var session = coordinator.RunAsync(cancel);

            await Seen(snapshot => Ended(snapshot, "triage+3"));
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

            // The second visit took the thread of the issue's own words, apart from the first's; the duplicate ended after
            // it was made, and the first visit's fixes hold that issue now.
            made = coordinator.Instances["recover+2"].RecoveryThread;
            Assert.Equal(FlowRecoveryThread.OfIssue(string.Empty, Issue(Field)), made);
            Assert.Equal(FlowRecoveryThread.OfIssue(string.Empty, Issue(Hole)), coordinator.Instances["recover"].RecoveryThread);
            Assert.Equal("duplicate", coordinator.Instances["triage+3"].Output!["course"]!.GetValue<string>());
            Assert.Same(coordinator.Instances["triage+2"], coordinator.Instances["recover+2"].RaisedBy);
        }

        // The session before has let the run go, as its process does: only then is it taken up.
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        Assert.NotEqual(diagnosed["recover.diagnose"].Agent, diagnosed["recover+2.diagnose"].Agent);
        var before = diagnosed["recover+2.diagnose"];
        Assert.Equal([], before.GoesOnWith);

        // Each visit's own record keeps the thread it was made in, and no other record keeps one.
        Assert.Equal(
            [("recover", FlowRecoveryThread.OfIssue(string.Empty, Issue(Hole))), ("recover+2", made)],
            taken.Said().File.Steps.Where(step => step.Thread is not null).Select(step => (step.Instance, step.Thread)));

        // What the record keeps is the visit's thread, as it is: never weighed again over the visits around it.
        var kept = FlowRecoveryThread.OfIssue(string.Empty, Issue("a thread no visit's issues would choose"));
        var visit = Assert.Single(taken.File.Steps, step => step.Is("recover+2"));
        var told = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => ReferenceEquals(step, visit) ? step with { Thread = kept } : step)] } };
        Assert.Equal(kept, TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, resume: told, workflowFile: (_, named) => named).Instances["recover+2"].RecoveryThread);

        diagnosed.Clear();

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var second = new FakeRunner().On("diagnose", run =>
            {
                lock (diagnosed)
                {
                    diagnosed[run.Spelling] = (run.WorksIn, SpeltRun.Spelt(run.GoesOnWith, run.Ids));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            watching = new Watched(second.Starts, again, _ => false);
            var resumed = TestAdvice.Coordinator(definition, second, new RunnerFacts(), clock, records: watching, resume: taken, workflowFile: (_, named) => named);

            // Read back, the thread is the one it was made in, and its diagnosis goes on as it began.
            Assert.Equal(made, resumed.Instances["recover+2"].RecoveryThread);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
            Assert.Equal(made, resumed.Instances["recover+2"].RecoveryThread);
        }

        Assert.Equal(["recover+2.diagnose"], diagnosed.Keys);
        Assert.Equal(before.Agent, diagnosed["recover+2.diagnose"].Agent);
        Assert.Equal(before.GoesOnWith, diagnosed["recover+2.diagnose"].GoesOnWith);
    }

    /// <summary>
    /// A visit of the recovery whose record keeps no thread - which only a release older than 0.7.2 wrote, every release from
    /// 0.7.0 on writing it with the visit's first record - refuses the take-up (13), naming the run and the visit, in the one
    /// wording of a record such a release wrote: this build takes up no such record, and reads none by a path of its own.
    /// Nothing of the run is changed. Red where the take-up reads such a visit (FlowResume.Load).
    /// </summary>
    [Fact]
    public async Task AVisitRecordedWithoutItsThread_RefusesTheTakeUp_AsOneOnlyAReleaseOlderThan072Wrote_NothingChanged()
    {
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the lexer", blocks: true)]) : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        using var flow = new OverSessions(Parse(Reporters(1)), runner);
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        flow.LetGo();

        // As only a release older than 0.7.2 wrote it: no thread in the visit's records.
        Assert.True(EarlierRelease.Unwritten(flow.Layout, "recover", "thread") > 0);
        List<(string Path, string Bytes)> Files() => [.. Directory.EnumerateFiles(flow.Layout.Directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(path => (path, Convert.ToBase64String(File.ReadAllBytes(path))))];
        var before = Files();

        var refused = Assert.Throws<HarnessException>(() => flow.TakeUp());

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "run 'r1' cannot be read: 'recover', a visit of its recovery whose record keeps no thread, was written by a release older than 0.7.2, and this build reads no record in a shape only such a release wrote; "
                + "run-orchestrator flow starts a new run of it. Nothing of run 'r1' was changed.",
            refused.Message);
        Assert.Equal(before, Files());
    }

    /// <summary>
    /// A visit of the recovery whose record keeps no thread and says it is no group is read as a visit by its place, as the
    /// engine reads it, and refuses the take-up (13) in the one wording of a record only a release older than 0.7.2 wrote:
    /// what a record says of its own kind never decides whether it is a visit, so the engine is never handed one it fails on.
    /// Nothing of the run is changed. Red where the take-up asks the record's own kind (FlowScope.Placed.IsRecoveryVisit).
    /// </summary>
    [Fact]
    public async Task AVisitRecordedWithoutItsThread_ThatSaysItIsNoGroup_IsReadAsAVisitByItsPlace_AndRefusesTheTakeUp_NothingChanged()
    {
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the lexer", blocks: true)]) : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("diagnose", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no cause found"));
        using var flow = new OverSessions(Parse(Reporters(1)), runner);

        // The visit fails and asks: it is left at work, so its record holds nothing only a visit's own record may.
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        flow.LetGo();

        // No thread in the visit's records, and each says it is no group, as no release wrote it.
        Assert.True(EarlierRelease.Unwritten(flow.Layout, "recover", "thread") > 0);
        Assert.Equal(2, EarlierRelease.Edited(flow.Layout, "recover", "group", JsonValue.Create(false)));
        List<(string Path, string Bytes)> Files() => [.. Directory.EnumerateFiles(flow.Layout.Directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(path => (path, Convert.ToBase64String(File.ReadAllBytes(path))))];
        var before = Files();

        var refused = Assert.Throws<HarnessException>(() => flow.TakeUp());

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "run 'r1' cannot be read: 'recover', a visit of its recovery whose record keeps no thread, was written by a release older than 0.7.2, and this build reads no record in a shape only such a release wrote; "
                + "run-orchestrator flow starts a new run of it. Nothing of run 'r1' was changed.",
            refused.Message);
        Assert.Equal(before, Files());
    }

    /// <summary>
    /// An engine handed a state no take-up read - a visit of the recovery in it keeping no thread, which the take-up refuses -
    /// fails as a defect, naming the visit: the thread its work goes on in is never guessed at. Red where the engine takes
    /// up such a visit in a thread of none (the coordinator's take-up of a resume).
    /// </summary>
    [Fact]
    public async Task AnEngineHandedAVisitThatKeepsNoThread_FailsAsADefect_NeverGuessingItsThread()
    {
        var runner = new FakeRunner()
            .On("think1", asked => asked == 1 ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the lexer", blocks: true)]) : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Course("fix", run.Issue!.Title));
        var definition = Parse(Reporters(1));
        using var flow = new OverSessions(definition, runner);
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        var taken = flow.TakeUp();
        var threadless = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => step with { Thread = null })] } };

        var defect = Assert.Throws<InvalidOperationException>(() => TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), resume: threadless));

        Assert.Equal("'recover' is a visit of the recovery whose record keeps no thread: a state no take-up read, which refuses it (FlowResume.Load).", defect.Message);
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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // One visit of the recovery for the issue, its fix not holding; the second triage's fix finds the bound spent.
        Assert.Equal([("think", null), ("triage", "a hole in the parser"), ("recover.mend", null), ("think+2", null), ("triage+2", "a hole in the parser")], runner.Started);
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "recoveryBound");
        Assert.Contains("'a hole in the parser' is to be fixed at its root, and the recovery has taken it once without putting it right", asked.Problem, StringComparison.Ordinal);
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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The fix, its reporter met the issue again and a second triage listed it; the review the fix sent the run back
        // past met it after the fix too, and the second triage held it.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["triage", "triage+2"], coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").Select(instance => instance.Spelling).Order(StringComparer.Ordinal));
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
        var runner = new FakeRunner();
        var fixedOnce = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Step.EndsWith("mend", StringComparison.Ordinal) && step.State == FlowInstanceState.Done));
        var blocked = FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]);
        watched.Once(() => fixedOnce.TrySetResult(blocked));
        _ = runner
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a", "b"]}""")))
            .OnAsync("work", async (run, over) => run.Spelling switch
            {
                "items[0].work" => blocked,

                // The second item met the issue before the first item's fix was done, and says so once that fix is.
                "items[1].work" => await fixedOnce.Hand(over),
                _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
            })
            .On("triage", run => Course("fix", run.Issue!.Title))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var runner = new FakeRunner();
        var fixedOnce = new StepStarts.Gate(runner.Starts);
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Step == "recover" && step.State == FlowInstanceState.Done));
        watched.Once(() => fixedOnce.TrySetResult());
        _ = runner
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("gate", async (_, over) =>
            {
                await fixedOnce.Hand(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]))
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "list", run.Issue.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var runner = new FakeRunner();
        var fixedOnce = new StepStarts.Gate(runner.Starts);
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Step == "recover" && step.State == FlowInstanceState.Done));
        watched.Once(() => fixedOnce.TrySetResult());
        _ = runner
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("review", async (run, over) =>
            {
                if (run.Attempt == 1)
                {
                    // The first attempt began before the fix and fails once it is done; the next begins after it.
                    await fixedOnce.Hand(over);
                    return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the agent stopped");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser")]);
            })
            .On("triage", run => Course(run.Issue!.Blocks ? "fix" : "list", run.Issue.Title));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var first = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The review's first attempt failed once the fix was done, and a person answers retry: the next attempt begins.
        Assert.Equal(FlowRunStatus.Paused, first.Status);
        var asked = coordinator.OpenQuestions.Single(question => question.Kind == "failure" && question.AskedBy(coordinator) == "review");
        Assert.True(coordinator.TryAnswer(asked.Id, "retry", null, out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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
        var watched = new Watched(runner.Starts, null, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State == FlowInstanceState.Failed));
        watched.Once(() => runner.Release("second", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")])));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: watched);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["triage"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage+2"].State);
        Assert.Equal("a broken test", coordinator.Instances["triage+2"].Issue!.Title);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// A report claims only the triages raised for it: a step's first attempt reports an issue and fails, the triage raised
    /// for that report fails too, and a person answers the step retry - its next attempt reports the same issue, which is
    /// triaged anew, never claimed by the triage the first attempt's report raised. Red where every triage the step ever
    /// raised for the issue is claimed, which leaves the issue reported again never triaged and the report's record silent
    /// (FlowCoordinator.RaiseIssues, FlowInstance.RaisedForTheReportOf).
    /// </summary>
    [Fact]
    public async Task AnIssueALaterAttemptReportsAgain_IsTriagedAnew_NeverClaimedByTheTriageAnEarlierAttemptsReportRaised()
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
        var runner = new FakeRunner()
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the agent stopped", preExisting: [Issue("a broken test")])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]))
            .On("triage", asked => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the triage failed")
                : Course("unproven", "a broken test"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        // The first attempt failed and its triage failed beside it; a person answers the step retry.
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "retry", null, out var refused), refused);
        var end = await coordinator.EndsAsync(cancel);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal([("think", null), ("triage", "a broken test"), ("think", null), ("triage+2", "a broken test")], runner.Started);
        Assert.Equal(
            [("triage", FlowInstanceState.Failed), ("triage+2", FlowInstanceState.Done)],
            coordinator.Instances.Values.Where(instance => instance.Step.Name == "triage").Select(instance => (instance.Spelling, instance.State)));
    }

    /// <summary>
    /// A triage whose record names no attempt of the report it was raised for is one only a release older than 0.7.0 wrote:
    /// the take-up refuses the run (13), naming it and the triage, never guessing which report raised it. Red where the
    /// take-up reads such a record by a path of its own (FlowStepRecord.OnlyOlderReleasesWrote).
    /// </summary>
    [Fact]
    public async Task ATriageWhoseRecordNamesNoAttemptOfItsReport_IsRefusedByTheTakeUp()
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
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """);
        var runner = new FakeRunner().On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test")]));
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition)))
        {
            // The process ends at the triage's first record, which lands: the reporter's record still owes its issue.
            var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, _) => instance == "triage");
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: crashing).EndsAsync(cancel);
            Assert.True(crashing.Ended);
        }

        // The triage's record as only such a release wrote it: no attempt of the report it was raised for.
        _ = EarlierRelease.NamesOf072(layout);
        var flow = store.ReadFlow(layout)!;
        Assert.True(flow.Steps.Single(step => step.Instance == "triage").ReportedIn > 0);
        store.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == "triage" ? step with { ReportedIn = null } : step)] });
        var triageFile = layout.OwnStepRecordFile("triage");
        store.WriteStepRecord(triageFile, store.ReadStepRecord(triageFile)! with { ReportedIn = null });

        var refused = Assert.Throws<HarnessException>(() => new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));

        Assert.Equal(
            (HarnessExit.Refused, "run 'r1' cannot be read: 'triage', a triage whose record names no attempt of the step that reported its issue, was written by a release older than 0.7.2, and this build reads no record in a shape only such a release wrote; "
                + "run-orchestrator flow starts a new run of it. Nothing of run 'r1' was changed."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A workflow of <paramref name="count"/> reasoning steps, <c>think1</c> on, whose issues one triage step takes, with a
    /// recovery that diagnoses: one reasoning agent at a time, which the triages take before any diagnosis.
    /// </summary>
    private static string Reporters(int count)
        => """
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
            steps:
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """ + string.Concat(Enumerable.Range(1, count).Select(at => $"\n  - name: think{at}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage"));

    /// <summary>
    /// The flow of <see cref="Reporters"/> with <paramref name="count"/> reasoning steps, and more reporters that are the items
    /// of one forEach: as many as <c>plan</c> lists (<see cref="Listed"/>), each item's <c>think</c> a reasoning step whose issues
    /// the one triage takes - a flow of the same size however many items report.
    /// </summary>
    /// <param name="count">How many reasoning steps report beside the forEach, <c>think1</c> on.</param>
    private static string ItemReporters(int count)
        => Reporters(count)
            + "\n  - name: plan\n    type: orient\n  - name: items\n    forEach: plan.list\n    dependsOn: [plan]\n    steps:"
            + "\n      - name: think\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage";

    /// <summary>The output of a <c>plan</c> whose <c>list</c> holds <paramref name="count"/> items, 0 on.</summary>
    /// <param name="count">How many items.</param>
    private static JsonNode? Listed(int count)
        => new JsonObject { ["list"] = new JsonArray([.. Enumerable.Range(0, count).Select(at => JsonValue.Create(at))]) };

    /// <summary>
    /// The flow of <see cref="Reporters"/> whose reasoning steps run side by side and whose recovery's diagnosis reports
    /// issues too, and then mends.
    /// </summary>
    /// <param name="count">How many steps report.</param>
    private static string MendingReporters(int count)
        => Reporters(count)
            .Replace("maxReasoningAgents: 1", "maxReasoningAgents: 8", StringComparison.Ordinal)
            .Replace(
                "      outputs: diagnosis.json\n",
                "      outputs: diagnosis.json\n      onPreExisting: triage\n    - name: mend\n      type: orient\n      dependsOn: [diagnose]\n",
                StringComparison.Ordinal);

    /// <summary>A flow of two reporting steps and the recovery, both naming the one triage.</summary>
    private const string TwoReporters = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: mend
              type: orient
              when: "source.direction != 'none'"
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

    /// <summary>
    /// A triage answer the engine cannot take - no course at all, one it does not know, or an issue its own is said to be beside a
    /// course that cannot say it - fails the triage step, and the issue vanishes nowhere unsaid.
    /// </summary>
    [Theory]
    [InlineData("""{"title": "a broken test"}""", "its answer says no course: it is one of fix, ask, list, next, duplicate, unproven, join")]
    [InlineData("""{"course": 7, "title": "a broken test"}""", "its answer says no course: it is one of fix, ask, list, next, duplicate, unproven, join")]
    [InlineData("""{"course": "later", "title": "a broken test"}""", "its answer's course 'later' is none of fix, ask, list, next, duplicate, unproven, join")]
    [InlineData("""{"course": "join", "title": "a broken test", "joins": "triage", "duplicates": "triage"}""", "its answer's duplicates names 'triage', and its course is join: duplicates says which issue its own is, which a join, another issue of the same cause, is not")]
    [InlineData("""{"course": "unproven", "title": "a broken test", "duplicates": "triage"}""", "its answer's duplicates names 'triage', and its course is unproven: duplicates says which issue its own is, which one not proved cannot say")]
    public async Task ATriageAnswerTheEngineCannotTake_FailsTheTriageStep(string answer, string error)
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

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var triage = coordinator.Instances["triage"];
        Assert.Equal(FlowInstanceState.Failed, triage.State);
        Assert.Equal(HarnessExit.ConfigInvalid, triage.Exit);
        Assert.Equal(error, triage.Error);
    }

    /// <summary>
    /// A proof given as the call that shows the issue is kept whole for the run's list: the tool and what it was asked from the
    /// call's own record, the words that show it, and the commit the run began at; one that names no call lists nothing. Red
    /// where the triage must write again what the call was asked, or the commit its tree is.
    /// </summary>
    [Theory]
    [InlineData("""{"call":{"call":3,"tool":"view_file","asked":"{\"path\":\"src/Parser.cs\"}","found":"40 lines"},"shows":"the broken thing"}""", true)]
    [InlineData("""{"shows":"nothing I tried shows it"}""", false)]
    public async Task AProofThatNamesItsCall_IsKeptWithWhatTheCallWasAsked(string proof, bool listed)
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
        var answer = (JsonObject)Course("list", "a broken test").Output!.DeepClone();
        answer["proof"] = JsonNode.Parse(proof);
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

            await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(listed ? FlowInstanceState.Done : FlowInstanceState.Failed, coordinator.Instances["triage"].State);
        }

        var issues = store.ReadSpeltPreExistingIssues(layout)?.Issues ?? [];

        if (listed)
        {
            Assert.Equal(
                new PreExistingProof("ran", "the commit the run began at", Command: """view_file {"path":"src/Parser.cs"}""", Output: "the broken thing"),
                Assert.Single(issues).Proof);
        }
        else
        {
            Assert.Empty(issues);
        }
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

            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage"].State);
        }

        var issues = store.ReadSpeltPreExistingIssues(layout);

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

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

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

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(first.Starts, records, BothTriaged);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            // Both issues are triaged - the pause is read by the run's own loop after both answers - and then it pauses.
            await watched.Seen;
            coordinator.RequestPause("interrupt", all: true);
            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            var issues = store.ReadSpeltPreExistingIssues(layout);

            Assert.NotNull(issues);
            Assert.Equal(["pe-1", "pe-2"], issues.Issues.Select(issue => issue.Id));
            Assert.Equal(["a broken test", "a stale document"], issues.Issues.Select(issue => issue.Title));
        }

        // The session before has let the run go, as its process does: only then is it taken up.
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            var done = await resumed.EndsAsync(TestContext.Current.CancellationToken);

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
                ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["decide", "abort"])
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
            => store.ReadSpeltStepRecord(layout, Path.Combine(layout.InstanceDirectory(instance, store.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == instance).Agent), OrchestratorLayout.StepRecordFileName))!;

        // The handler is at work and the triage waits on its question when the session ends: paused, or cut off by a crash
        // at the write that holds both, nothing after it reaching the disk.
        static bool BothAtWork(FlowSnapshot run)
            => run.Steps.Any(step => step.Instance == "fix" && step.State == FlowInstanceState.Running)
                && run.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Paused);

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var crashing = new CrashingRecords(records, _ => false, picksRun: crashed ? BothAtWork : null);
            var watched = new Watched(first.Starts, crashing, BothAtWork);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);

            await watched.Seen;

            if (crashed)
            {
                Assert.True(crashing.Ended);
                Assert.True(first.Release("fix"));
            }
            else
            {
                coordinator.RequestPause("interrupt", all: true);
            }

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // On disk: the reviewer's failure waits on its one handler, raised, beside the triage it raised for its issue.
        Assert.Equal([new FlowHandlerState("fix", "raised")], RecordOf("review").Handlers);
        Assert.Equal("review", RecordOf("triage").RaisedBy);

        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);
        var again = Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);

            // The handler's end settles the failure, and what depends on the reviewer runs while the triage still waits.
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(cancel)).Status);
            Assert.Equal([("fix", null), ("after", null)], again.Started);
            Assert.Equal("fix", resumed.Instances["review"].HandledBy);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["after"].State);
            Assert.Equal(FlowInstanceState.Paused, resumed.Instances["triage"].State);
            Assert.Equal([new FlowHandlerState("fix", "done")], RecordOf("review").Handlers);

            // The triage, answered, ends on its own: the reviewer's ending had settled, and its end settles nothing of it.
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "idea", "the parser's", out var refused), refused);
            var end = await resumed.EndsAsync(cancel);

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
        var first = new FakeRunner();
        var joined = new StepStarts.Gate(first.Starts);
        _ = first
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "the second hole")
                {
                    return Joins(run.Issue.Title, "triage");
                }

                await joined.Hand(over);
                return Course("fix", run.Issue.Title);
            });
        first.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
            watched.Once(() => joined.TrySetResult());
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched, workflowFile: (_, named) => OneCausePrompt(named));
            var session = coordinator.RunAsync(cancel);

            await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover.mend" && step.State == FlowInstanceState.Running));
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The session before has let the run go, as its process does: only then is it taken up.
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var rerun = new FakeRunner();
            var watched = new Watched(rerun.Starts, again, _ => false);
            var resumed = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: watched, resume: taken, workflowFile: (_, named) => OneCausePrompt(named));
            var done = await resumed.EndsAsync(cancel);

            // The always step asked as the resumed visit began; the run's counts, written as the visit ended, say both fixed.
            Assert.Equal(FlowRunStatus.Paused, done.Status);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["recover"].State);
            Assert.False(resumed.Instances.ContainsKey("recover+2"));
            Assert.Equal(new WorkflowPreExisting(0, 2, 0, 0), watched.Last!.PreExisting);
        }
    }

    /// <summary>
    /// Where a visit's diagnosis began is the first attempt any of its steps ever began, in every session: an issue joined
    /// while the visit's diagnosis ran waits for that visit, though a pause stopped the diagnosis, the next session ran it
    /// again - past the join's end - and another pause stopped it once more; the third session reads where its first
    /// attempt began from its record, never its latest, so the join still takes a visit of its own once that visit ends,
    /// as one session would have it. Red where a resume reads the latest attempt. The first pause's always phase asks the
    /// always pause step its question with the issues as they stood then, and that question, left to its answer, is the
    /// one the run still waits on in the third session - never asked again.
    /// </summary>
    [Fact]
    public async Task AJoinThatCameWhileAVisitWasDiagnosing_WaitsForThatVisit_ThoughResumesRanItsDiagnosisAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(OneCause);
        var runAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new FakeRunner();
        var diagnosing = new StepStarts.Gate(first.Starts);
        var never = new StepStarts.Gate<FlowStepResult>(first.Starts);
        _ = first
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "the first hole")
                {
                    return Course("fix", run.Issue.Title);
                }

                await diagnosing.Hand(over);
                return Joins(run.Issue.Title, "triage");
            })
            .OnAsync("diagnose", (_, ended) =>
            {
                diagnosing.TrySetResult();
                return never.Hand(ended);
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;
        long began;

        // The first session: the visit's diagnosis begins, the second issue's triage joins it and ends, and a pause stops
        // the diagnosis.
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched, workflowFile: (_, named) => OneCausePrompt(named));
            var session = coordinator.RunAsync(cancel);

            await watched.Seen;
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            began = coordinator.Instances["recover.diagnose"].AttemptBegan;
            Assert.True(coordinator.Instances["triage+2"].EndedIn > began, "the join ended after the diagnosis began");

            // The pause's always phase asked the always step its question, the issues as they stand: both being fixed.
            Assert.Equal(AskedAtTheFirstPause, coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        // The second session runs the diagnosis again, past where the join ended, and a pause stops it once more.
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var second = new FakeRunner().OnAsync("diagnose", (_, ended) =>
            {
                runAgain.TrySetResult();
                return never.Hand(ended);
            });
            var coordinator = TestAdvice.Coordinator(definition, second, new RunnerFacts(), clock, records: records, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), workflowFile: (_, named) => OneCausePrompt(named));
            var session = coordinator.RunAsync(cancel);

            await runAgain.Task.WaitAsync(TimeSpan.FromSeconds(30), cancel);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal([("recover.diagnose", null)], second.Started);

            // Its record keeps where the first attempt began beside the latest's, which came after the join ended.
            var diagnosed = store.ReadSpeltStepRecord(layout, layout.OwnStepRecordFile("recover.diagnose"))!;
            Assert.Equal((long?)began, diagnosed.FirstAttemptBegan);
            Assert.True(diagnosed.AttemptBegan > coordinator.Instances["triage+2"].EndedIn, "the diagnosis ran again after the join ended");
        }

        // The third session: the visit ends, and the join that came while it diagnosed takes a visit of its own.
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var said = new Said(records);
            var third = new FakeRunner();
            var coordinator = TestAdvice.Coordinator(definition, third, new RunnerFacts(), clock, records: said, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), workflowFile: (_, named) => OneCausePrompt(named));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
            Assert.Equal([("recover.diagnose", null), ("recover.mend", null), ("recover+2.diagnose", null), ("recover+2.mend", null)], third.Started);
            Assert.Contains(("triage+2", "the issue 'the second hole' is given a visit of its own: 'triage', whose root cause it joined, was fixed by a visit whose diagnosis began before it joined"), said.Details);

            // The always step's question stays the one the first pause asked, left to its answer.
            Assert.Equal(AskedAtTheFirstPause, coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }
    }

    /// <summary>
    /// What the always pause step of <see cref="OneCause"/> asks in the always phase of the first pause of
    /// <see cref="AJoinThatCameWhileAVisitWasDiagnosing_WaitsForThatVisit_ThoughResumesRanItsDiagnosisAgain"/>: the first
    /// issue's visit diagnosing, the second joined to it after its diagnosis began.
    /// </summary>
    private const string AskedAtTheFirstPause
        = "what was there before: triage: being fixed - the first hole (src/Parser.cs); triage+2: being fixed after triage - the second hole (src/Parser.cs)";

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

        // The runner of a session, and the hand its first triage is held on once answered.
        static FakeRunner Runner(out StepStarts.Gate answered)
        {
            var runner = new FakeRunner();
            var held = answered = new StepStarts.Gate(runner.Starts);

            return runner
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole"), Issue("the second hole")]))
                .OnAsync("triage", async (run, over) =>
                {
                    switch (run.Spelling)
                    {
                        case "triage" when run.Answers.Count == 0:
                            return FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["decide", "abort"])
                            {
                                AgentQuestions = [new AgentQuestion("is it the parser's?", "two places hold it", "the file", "where the fix goes", ["the parser", "the lexer"], "the parser", "the proof reads it there")],
                            });
                        case "triage":
                            // Answered, it goes on, and stays at work until the test lets it end.
                            await held.Hand(over);
                            return Course("list", "the first hole");
                        case "triage+2":
                            return Joins(run.Issue!.Title, "triage");
                        default:
                            return Course("unproven", run.Issue!.Title);
                    }
                });
        }

        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        // The second issue joins the first, whose triage waits on its question: the run waits on it.
        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, Runner(out _), new RunnerFacts(), clock, records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["triage+2"].State);
            Assert.False(coordinator.Instances.ContainsKey("triage+3"));
        }

        // The session before has let the run go, as its process does: only then is it taken up.
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        // The records of the instance the join named hold no issue.
        var joined = Assert.Single(taken.File.Steps, step => step.Is("triage"));
        Assert.NotNull(joined.Issue);
        taken = taken with { File = taken.File with { Steps = [.. taken.File.Steps.Select(step => ReferenceEquals(step, joined) ? step with { Issue = null } : step)] } };

        // That instance is answered and goes on: the join is triaged again on its own beside it, not after it.
        var said = new Said();
        var again = Runner(out var answered);
        var watched = new Watched(again.Starts, said, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+3" && step.State == FlowInstanceState.Done));
        var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: watched, resume: taken);
        Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "idea", "the parser's", out var refused), refused);
        var session = resumed.RunAsync(cancel);

        await watched.Seen;

        // Answered in the person's own words, it goes on once the advisor has weighed them, which waits for no step.
        await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "triage" && step.State == FlowInstanceState.Running));
        Assert.Equal(FlowInstanceState.Running, resumed.Instances["triage"].State);
        _ = answered.TrySetResult();
        _ = await resumed.Ends(session);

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
        var failed = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red");
        var first = new FakeRunner();
        var joined = new StepStarts.Gate(first.Starts);
        var held = new StepStarts.Gate<FlowStepResult>(first.Starts);
        _ = first
            .On("think", asked => asked switch
            {
                1 => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the first hole", blocks: true), Issue("the second hole", blocks: true)]),
                2 => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("the second hole", blocks: true)]),
                _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
            })
            .OnAsync("triage", async (run, over) =>
            {
                switch (run.Spelling)
                {
                    case "triage+2":
                        return Joins(run.Issue!.Title, "triage");
                    case "triage":
                        await joined.Hand(over);
                        return Course("fix", run.Issue!.Title);
                    default:
                        return Course("fix", run.Issue!.Title);
                }
            })
            .OnAsync("mend", (run, ended) => run.Spelling switch
            {
                "recover.mend" => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
                _ when resumed => held.Hand(ended),
                _ => Task.FromResult(failed),
            });
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;
        var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "triage+2" && step.State == FlowInstanceState.Done));
        watched.Once(() => joined.TrySetResult());
        var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
        var session = coordinator.RunAsync(cancel);

        if (resumed)
        {
            // The second visit is at work when the run pauses: the next session takes it up from the records alone.
            await watched.Until(snapshot => snapshot.Steps.Any(step => step.Instance == "recover+2.mend" && step.State == FlowInstanceState.Running));
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            records.Dispose();

            var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);
            records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            coordinator = TestAdvice.Coordinator(definition, new FakeRunner().On("mend", failed), new RunnerFacts(), clock, records: records, resume: taken);
            session = coordinator.RunAsync(cancel);
        }

        using (records)
        {
            // The issue met again took the recovery's second visit, which failed: the run asks what its failure does.
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal(("triage+3", 2), (coordinator.Instances["recover+2"].RaisedBy!.Spelling, coordinator.Instances["recover+2"].Visit));
            var failure = coordinator.OpenQuestions.Single(question => question.Kind == "failure");
            Assert.True(coordinator.TryAnswer(failure.Id, "retry", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);

            // Tried again, it is the issue's third visit, past its bound of two: the run asks, and makes none.
            var bound = coordinator.OpenQuestions.Single(question => question.Kind == "recoveryBound");
            Assert.Equal("triage+3", bound.AskedBy(coordinator));
            Assert.Contains("'the second hole' is to be fixed at its root, and the recovery has taken it twice without putting it right", bound.Problem, StringComparison.Ordinal);
            Assert.False(coordinator.Instances.ContainsKey("recover+3"));
        }
    }

    /// <summary>
    /// The run's words of the classes its items closed are gathered by their one owner from the steps that judge and
    /// count them, known by their type: each item's record as its newest class-closure check that ended done judged it
    /// - a check run again after a rework is the one that stands - whole, and each class's claim alone; the hotspots
    /// that check named; the classes the item's newest routing says its reviews reopened, with how many rounds; and each
    /// item's counts, read from that record and those routings. An entry of the record naming no class is no class's claim:
    /// the record whole holds it, the claims leave it out, as the counts do - never said as the claim of a class ''; a
    /// claim that is no text is said empty, by the record's own reading, as the report says it
    /// (<see cref="FlowRunReportTests.AClaimThatIsNoText_IsSaidEmptyInTheReport_AsTheRunsWordsSayIt"/>). A plan
    /// audit's own closure member is no item's record, and an item no check judged - one whose checks were skipped - has
    /// none; where the run holds none of these, each says none.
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
                new JsonArray(Closed("c-rate", "the rate holds over every format"), new JsonObject { ["class"] = "c-count", ["claim"] = 7 }, Class("c-frame", "the frame's size is decided once"), new JsonObject { ["claim"] = "it names no class" }),
                new JsonArray(new JsonObject { ["class"] = "c-rate", ["path"] = "src/Rates/Home.cs", ["touches"] = 2 }))));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            "records: [{\"class\":\"c-rate\",\"claim\":\"the rate holds over every format\",\"sites\":[{\"path\":\"src/Old.cs\",\"after\":\"reads-home\"},{\"path\":\"docs/old.md\",\"after\":\"deleted\"}],"
                + "\"universe\":{\"axes\":[],\"cellsPinned\":3,\"cellsArmed\":0},\"neighbours\":[{\"cell\":\"md\",\"result\":\"unmeasured\",\"reason\":\"no reader\"}]},"
                + "{\"class\":\"c-count\",\"claim\":7},{\"class\":\"c-frame\",\"claim\":\"the frame's size is decided once\"},{\"claim\":\"it names no class\"}]\n"
                + "claims: 'c-rate': the rate holds over every format; 'c-count': ; 'c-frame': the frame's size is decided once\n"
                + "reopened: 'c-rate' reopened in 2 round(s)\n"
                + "hotspots: 'c-rate' home 'src/Rates/Home.cs' touched twice\n"
                + "counts: 'items[0]': 1 review round(s), 0 home audit(s), classes 'c-rate' (1 site(s) consolidated, 1 deleted, 3 cell(s) pinned, "
                + "0 neighbour(s) measured, 1 unmeasured, sent back twice), 'c-count' (0 site(s) consolidated, 0 deleted, 0 cell(s) pinned, "
                + "0 neighbour(s) measured, 0 unmeasured, never sent back), 'c-frame' (0 site(s) consolidated, 0 deleted, 0 cell(s) pinned, "
                + "0 neighbour(s) measured, 0 unmeasured, never sent back)",
            coordinator.OpenQuestions.Single(question => question.Kind == "pause").Problem);

        // A run whose items no check judged says none of each.
        var none = TestAdvice.Coordinator(
            definition,
            new FakeRunner().On("audit", (FlowStepRun _) => Answer(new JsonObject { ["items"] = new JsonArray(Item("b")), ["closure"] = new JsonArray() })),
            new RunnerFacts(),
            new JumpingClock());

        _ = await none.EndsAsync(TestContext.Current.CancellationToken);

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

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen;
            coordinator.RequestPause("interrupt", all: true);
            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            var owed = store.ReadSpeltNextRound(layout);

            Assert.NotNull(owed);
            Assert.Equal(("nx-1", "a broken test", "src/Parser.cs"), (owed.Issues[0].Id, owed.Issues[0].Title, owed.Issues[0].Files[0]));
        }

        // The session before has let the run go, as its process does: only then is it taken up.
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            var done = await resumed.EndsAsync(TestContext.Current.CancellationToken);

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
        var first = new FakeRunner();
        var gates = answers.Keys.ToDictionary(title => title, _ => new StepStarts.Gate<FlowStepResult>(first.Starts), StringComparer.Ordinal);
        _ = first
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a broken test"), Issue("a slow build"), Issue("a hole")]))
            .OnAsync("triage", (run, ended) => gates[run.Issue!.Title].Hand(ended));
        first.Hold("later");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Count(step => step.Step == "triage" && step.State == FlowInstanceState.Running) == 3);
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(cancel);
            await watched.Seen;

            // The triages end the other way round from how they were raised: the last raised first.
            foreach (var (title, ended) in new[] { ("a hole", 1), ("a slow build", 2), ("a broken test", 3) })
            {
                _ = gates[title].TrySetResult(answers[title]);
                await watched.Until(snapshot => snapshot.Steps.Count(step => step.Step == "triage" && step.State == FlowInstanceState.Done) == ended);
            }

            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The session before has let the run go, as its process does: only then is it taken up.
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(cancel)).Status);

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
            var watched = new Watched(first.Starts, records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));
            var coordinator = TestAdvice.Coordinator(definition, first, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen;
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The engine stopped where the triage's end was written and the run's file of the issues was not: the file holds
        // what the session's start wrote, no issue.
        File.WriteAllText(layout.NextRoundFile, File.ReadLines(layout.NextRoundFile).First() + "\n");
        Assert.Empty(store.ReadNextRound(layout)!.Issues);
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success)), new RunnerFacts(), clock, records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(TestContext.Current.CancellationToken)).Status);

            Assert.Equal("what was there before: nx-1: next round - a broken test (src/Parser.cs)", resumed.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        var owed = Assert.Single(store.ReadSpeltNextRound(layout)!.Issues);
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
                      - name: review
                        type: reason
                        dependsOn: [checkpoint]
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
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
        List<string> told = [];
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var given = new Dictionary<string, string?>(StringComparer.Ordinal);

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var runner = new FakeRunner();
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));

            // Every check, the rounds' and the other, starts once the issue is owed; each says what it was given.
            FlowStepResult Checked(FlowStepRun run, JsonNode items)
            {
                lock (given)
                {
                    given[run.Spelling] = run.Read is { } read && read.TryGetValue("next", out var next) ? next.ToNode()?.ToJsonString() : null;
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = items });
            }

            _ = runner
                .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray() }, preExisting: [Issue("a broken test")]))
                .On("triage", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer))
                .OnAsync("side-check", async (run, over) =>
                {
                    await watched.Seen.WaitAsync(over);
                    return Checked(run, new JsonArray());
                })
                .OnAsync("plan", async (run, over) =>
                {
                    await watched.Seen.WaitAsync(over);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = Settling() });
                })
                .On("item-check", run => Checked(run, Settling()))

                // The first round's item lands nothing - its commit took no path - and the second's lands its fix.
                .On("checkpoint", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["committed"] = run.Spelling.StartsWith("rounds#2.", StringComparison.Ordinal),
                    ["sha"] = run.Spelling.StartsWith("rounds#2.", StringComparison.Ordinal) ? "0123456789abcdef0123456789abcdef01234567" : null,
                    ["paths"] = new JsonArray(),
                    ["ignored"] = new JsonArray(),
                }))

                // Each round's item, its commit ended, still at work: what the issue it settles is told as.
                .OnAsync("review", async run =>
                {
                    told.AddRange(await run.Issues!(null, TestContext.Current.CancellationToken));
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject());
                })

                // The step after the rounds holds the run until the test pauses it.
                .OnAsync("later", (_, ended) =>
                {
                    later.TrySetResult();
                    return new StepStarts.Gate<FlowStepResult>(runner.Starts).Hand(ended);
                });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await later.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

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
            Assert.Equal(
                [
                    "nx-1: next round - a broken test (src/Parser.cs)",
                    $"nx-1: fixed in a later round in {AgentCommit.Short("0123456789abcdef0123456789abcdef01234567")}, closed when its work item ends - a broken test (src/Parser.cs)",
                ],
                told);
        }

        Assert.Equal("rounds#2.items[0]", Assert.Single(store.ReadSpeltNextRound(layout)!.Issues).SettledBy);

        // The engine stopped where the item's end was written and the run's file of the issues was not.
        var file = store.ReadNextRound(layout)!;
        store.WriteNextRound(layout, file with { Issues = [.. file.Issues.Select(issue => issue with { SettledBy = null })] });
        var taken = new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(TestContext.Current.CancellationToken)).Status);

            Assert.Equal($"what was there before: nx-1: fixed in a later round in {AgentCommit.Short("0123456789abcdef0123456789abcdef01234567")} - a broken test (src/Parser.cs)", resumed.OpenQuestions.Single(question => question.Kind == "pause").Problem);
        }

        Assert.Equal("rounds#2.items[0]", Assert.Single(store.ReadSpeltNextRound(layout)!.Issues).SettledBy);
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
        var runner = new FakeRunner();
        var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Step == "triage" && step.State is FlowInstanceState.Done or FlowInstanceState.Failed));

        // Each check is the real one, run where the run's repository is; each says what it found.
        async Task<FlowStepResult> Checked(FlowStepRun run)
        {
            var result = await check.RunAsync(run with { Place = place }, TestContext.Current.CancellationToken);
            var output = result.Output!;

            lock (checks)
            {
                checks.Add($"{run.Spelling} {(bool)output["ok"]!} [{string.Join("; ", output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()))}] {string.Join(",", output["items"]!.AsArray().Select(FlowWorkItems.NameOf))}");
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
                    told.Add($"{run.Spelling} [{string.Join("; ", found)}]");
                }

                if (found.Count == 0)
                {
                    return answer;
                }
            }

            return answers[^1];
        }

        static JsonObject Plan(params JsonNode[] items) => new() { ["items"] = new JsonArray(items), ["scope"] = new JsonArray() };

        _ = runner
            // The first plan meets an issue that was there before the run; the second, told the issue the check found
            // unsettled, settles it - within its own conversation, the plan step's answer held to the plan's check.
            .OnAsync("plan", async run => run.Spelling == "planning#1.plan"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: await Held(run, Plan(WorkItem("one"))), preExisting: [Issue("a broken test")])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: await Held(run, Plan(WorkItem("one")), Plan(Settling("fix-the-parser", "nx-1"), WorkItem("one")))))
            .On("triage", (FlowStepRun run) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Sized(run.Issue!.Title)))

            // The step before the plan's check waits until the triage has sent the issue to the next round, so the plan's
            // first check starts owing it, and the plan step after it starts owing it too.
            .OnAsync("survey", async (_, over) =>
            {
                await watched.Seen.WaitAsync(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", Checked)
            .OnAsync("item-check", Checked)

            // The item that settles the parser's defect meets another, sent to the next round while the round builds.
            .On("build", (FlowStepRun run) => run.Spelling == "rounds#1.items[0].build"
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
            .OnAsync("audit", async run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: run.Spelling == "rounds#1.audit"
                ? await Held(
                    run,
                    new JsonObject { ["clean"] = false, ["items"] = new JsonArray(WorkItem("speed-up")) },
                    new JsonObject { ["clean"] = false, ["items"] = new JsonArray(WorkItem("speed-up"), Settling("settle-the-build", "nx-2")) })
                : await Held(run, new JsonObject { ["clean"] = true, ["items"] = new JsonArray() })));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "fix the tool" }, records: watched, place: place, updates: () => store.ReadFlowUpdates(layout));

        // Nothing in the run asks a person: each session goes on until the run is done or one is asked.
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        for (var sessions = 1; end.Status != FlowRunStatus.Done && coordinator.OpenQuestions.Count == 0 && sessions < 5; sessions++)
        {
            end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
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
        Assert.Empty(store.ReadSpeltUpdates(layout)?.Updates ?? []);

        // Each issue was settled by the item of the round it was owed, once its work landed.
        Assert.Equal(
            [("nx-1", "a broken test", "rounds#1.items[0]"), ("nx-2", "a slow build", "rounds#2.items[0]")],
            store.ReadSpeltNextRound(layout)!.Issues.Select(issue => (issue.Id, issue.Title, issue.SettledBy)));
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
        var watched = new Watched(runner.Starts, null, run => run.Redirects?.Any(redirect => redirect is { Handler: "work.fix", Question: not null }) == true);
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
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked, "no")).WaitAsync(counting.Token)).How);
        _ = runner.Release("long");
        _ = await counting.Ended(session);

        Assert.Equal(
            ["make.worker", "recover.mend", "report", "report+2", "triage", "watch", "work.check", "work.fix", "work.long"],
            runner.Started.Select(started => started.Instance).Order(StringComparer.Ordinal));
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal("recover", coordinator.Said(coordinator.Instances["report"].LeftBy));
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
        var watched = new Watched(runner.Starts, null, run => run.Steps.Count(step => step is { Instance: "work.fix" or "work.long" or "back", State: FlowInstanceState.Running }) == 3);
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
        Assert.Equal(("back", "recover"), (coordinator.Said(coordinator.Instances["work"].LeftBy), coordinator.Said(coordinator.Instances["report"].LeftBy)));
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
            var watched = new Watched(runner.Starts, records, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done }));
            watched.Once(() => runner.Release("mend"));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);

            var paused = await coordinator.EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("openAgents", "recover"), (asked.Kind, asked.AskedBy(coordinator)));
            Assert.True(coordinator.TryAnswer(asked.Id, "no", out var problem), problem);
        }

        var again = new FakeRunner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", resumed.OpenQuestions.Select(question => $"{question.Kind}: {question.Problem}"))}");
            Assert.Empty(again.Started);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "round+2");
            Assert.Null(resumed.Instances["think"].LeftBy);
        }

        // One question asked over the whole run, by whichever session would have asked it.
        Assert.Single(store.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
    }

    /// <summary>
    /// A rerun whose step's agent takes the main tree in first, and whose redirect would leave an agent open: the write that
    /// first holds the redirect holds the question it asks, the take-in and the visit's record of the decision too. So a
    /// process that ends at the first state holding the redirect leaves a run whose next session waits on that one question,
    /// decides no rerun again and makes no redirect over the agent; a <c>stay</c> then ends it, the reporter never sent back.
    /// So does one whose visit's own record could not be written after that state: the redirect says the rerun decided. Red
    /// where the take-in's own record is written first: that state holds a redirect that asks nothing
    /// (FlowCoordinator.DecideRedirectOf).
    /// </summary>
    /// <param name="recordWritten">Whether the visit's own record of the decision is written.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARerunThatTakesTheTreeInAndAsks_IsHeldWithItsQuestionByTheFirstWriteOfItsRedirect(bool recordWritten)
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
                - name: take-in
                  type: refresh
                  of: source
                  all: true
            steps:
              - name: home
                type: create-agent
                agent: thinker
              - name: think
                type: reason
                in: home
                dependsOn: [home]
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
            """) with { MaxOpenAgents = 4 };
        var runner = new FakeRunner()
            .On("think", (int _) => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)]))
            .On("triage", run => Course("fix", run.Issue!.Title));
        runner.Hold("mend");
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new ManualClock();
        var cancel = TestContext.Current.CancellationToken;

        var files = new WritesHeld(harness.FileSystem, OrchestratorLayout.StepRecordFileName, record => !recordWritten && record["reruns"] is JsonArray { Count: > 0 });

        using (var records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var crashing = new CrashingRecords(records, _ => false, picksRun: run => recordWritten && run.Redirects?.Any(redirect => redirect.Handler == "recover") == true);
            var watched = new Watched(runner.Starts, crashing, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done }));
            watched.Once(() => runner.Release("mend"));
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched).EndsAsync(cancel);

            if (recordWritten)
            {
                _ = await session;
                Assert.True(crashing.Ended);
            }
            else
            {
                Assert.Contains(files.Failure, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await session)));
            }
        }

        // On disk: the redirect naming its question, open; the rerun decided; the take-in raised.
        var asked = Assert.Single(store.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
        var flow = store.ReadSpeltFlow(layout)!;
        Assert.Equal((asked.Id, "open"), (Assert.Single(flow.Redirects!).Question, asked.State));
        Assert.Equal(["think"], flow.Steps.Single(step => step.Instance == "recover").Reruns);
        Assert.Contains(flow.Steps, step => step.Instance == "recover.take-in");

        var again = new FakeRunner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
            var paused = await resumed.EndsAsync(cancel);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            Assert.Equal(asked.Id, Assert.Single(resumed.OpenQuestions).Id);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "round+2");
            Assert.True(resumed.TryAnswer(asked.Id, "no", out var problem), problem);

            var end = await resumed.EndsAsync(cancel);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "round+2");
        }

        Assert.Single(store.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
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
    [InlineData("no", true)]
    [InlineData("yes", true)]
    [InlineData("no", false)]
    [InlineData("yes", false)]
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

        var pondered = 0;
        var runner = new FakeRunner();
        // The second reporter, in an agent's tree of its own, meets its issue once the first's is being triaged - that
        // triage asking, which holds nothing while it waits - and its triage joins it to that one; once answered, the first
        // triage sends its issue to fix, the join ended before: one visit fixes both, the join going with it, and settles
        // both at its end.
        var triaged = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("think", asked => asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a hole in the parser", blocks: true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("ponder", async (_, over) =>
            {
                if (Interlocked.Increment(ref pondered) > 1)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                await triaged.Hand(over);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Issue("a second hole in the parser", blocks: true)]);
            })
            .On("triage", run => run.Spelling != "triage"
                ? Joins(run.Issue!.Title, "triage")
                : run.Answers.Count == 0
                    ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", run.Instance, "the agent asked", ["decide", "abort"])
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
            var watched = new Watched(runner.Starts, crashing, run => run.Steps.Any(step => step is { Instance: "round", State: FlowInstanceState.Done })
                && run.Steps.Any(step => step is { Instance: "other", State: FlowInstanceState.Done }));
            _ = runner.Starts.Beside(async () =>
            {
                await watched.Until(run => run.Steps.Any(step => step.Instance == "triage"));
                triaged.TrySetResult();
            });
            watched.Once(() => runner.Release("mend"));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);

            var paused = await coordinator.EndsAsync(cancel);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            var ask = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("ask", "triage", FlowInstanceState.Done), (ask.Kind, ask.AskedBy(coordinator), coordinator.Instances["triage+2"].State));
            Assert.True(coordinator.TryAnswer(ask.Id, "idea", "the parser's", out var refused), refused);

            paused = await coordinator.EndsAsync(cancel);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            Assert.Equal([("openAgents", "recover"), ("openAgents", "recover")], coordinator.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(coordinator))));
            (first, second) = (coordinator.OpenQuestions[0].Id, coordinator.OpenQuestions[1].Id);
            Assert.Equal([("recover", "think", first), ("recover", "ponder", second)], watched.Last!.Redirects!.Select(redirect => (redirect.Handler, redirect.Steps[0], redirect.Question)));
            Assert.Equal(second, coordinator.Instances["recover"].WaitingQuestion);
            Assert.True(coordinator.TryAnswer(first, answer, out var problem), problem);
            Assert.Equal(crashes, crashing.Ended);

            // The visit waits on the second's question still - or, after a retry, on the one it asks again.
            Assert.Equal(answer == "no" ? second : coordinator.OpenQuestions.Single(asked => asked.Id != second).Id, coordinator.Instances["recover"].WaitingQuestion);
        }

        if (crashes)
        {
            // On disk: the first question answered, the second open, and both redirects owed, each naming its own question.
            Assert.Equal(
                [(first, "answered"), (second, "open")],
                store.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => (question.Id, question.State)));
            Assert.Equal([first, second], store.ReadSpeltFlow(layout)!.Redirects!.Select(redirect => redirect.Question!));
        }

        if (crashes && answer == "yes")
        {
            // A visit of the recovery may owe one redirect that asks nothing beside another that asked again after a retry,
            // the process ended before the record that would name that question: no shape of an older release, whichever of
            // the two owed it - the take-up reads it, and what asked again waits on its question. Red where the refusal of a
            // redirect naming not the question its handler asked reads the recovery's too (FlowStepRecord.OnlyOlderReleasesWrote).
            var written = File.ReadAllText(layout.FlowFile);
            var state = JsonNode.Parse(written)!;
            Assert.True(state["redirects"]![1]!.AsObject().Remove("question"));
            File.WriteAllText(layout.FlowFile, state.ToJsonString());
            var taken = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
            Assert.Equal([second], taken.OpenQuestions.Select(asked => asked.Id));
            File.WriteAllText(layout.FlowFile, written);
        }

        var rerun = new FakeRunner();

        if (answer == "no")
        {
            // The stay given, nothing of the run can go on until the second's question is answered: the resume is refused
            // over it, having written nothing - and a person's answer to it begins the session that goes on.
            using (var refusedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var refusedResume = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: refusedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
                var refused = await Assert.ThrowsAsync<HarnessException>(async () => await refusedResume.EndsAsync(cancel));
                Assert.Equal(
                    (HarnessExit.Refused, "nothing of this run can run until the question of step 'recover' is answered; answer-orchestrator answers it"),
                    (refused.ExitCode, refused.Message));
                Assert.Equal([second], refusedResume.OpenQuestions.Select(asked => asked.Id));
            }

            using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var resumed = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
                Assert.True(resumed.TryAnswer(second, "no", out var problem), problem);
                var end = await resumed.EndsAsync(cancel);

                // Neither reporter was sent back: each redirect was given up by its stay.
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                Assert.Empty(rerun.Started);
                Assert.DoesNotContain(resumed.Instances.Keys, id => id is "think+2" or "ponder+2" or "round+2" or "other+2");
            }

            Assert.True(store.ReadSpeltFlow(layout)!.Redirects is null or []);
            Assert.Equal(
                [(first, "answered"), (second, "answered")],
                store.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => (question.Id, question.State)));
            return;
        }

        string again;

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, rerun, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!));
            var paused = await resumed.EndsAsync(cancel);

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
        Assert.Equal([("think", again), ("ponder", second)], store.ReadSpeltFlow(layout)!.Redirects!.Select(redirect => (redirect.Steps[0], redirect.Question!)));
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
