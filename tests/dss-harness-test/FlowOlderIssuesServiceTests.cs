using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The issues that were there before a run, and the plans its questions are answered with, through the service that starts,
/// answers and tells runs: what one run's triage is told of the runs before it, read off the disk, and what each command a
/// person asks a run with says of an issue that blocks the work and of a plan that was made.
/// </summary>
public sealed class FlowOlderIssuesServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A flow two steps of which report issues, one after the other, each triaged; the recovery asks before it mends.</summary>
    private const string Reports = """
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: mend
              type: pause
              question: 'mended?'
              options: [ok]
        steps:
          - name: first
            type: reason
            agent: worker
            prompt: ask.md
            outputs: said.json
            onPreExisting: triage
          - name: second
            type: reason
            agent: worker
            prompt: ask.md
            outputs: said.json
            onPreExisting: triage
            dependsOn: [first]
          - name: triage
            type: reason
            agent: worker
            prompt: ask.md
            outputs: said.json
            raised: preExisting
            onAddress: recover
        """;

    /// <summary>
    /// A triage's lookup reads what every other run of the repository decided of its issues, off their own records: a decided
    /// one by its run's id, never one that run only listed, and none of the asking run's own as an earlier run's; and a run
    /// whose list does not read is named with why, whatever the lookup asked for. Red where the lookup reads no run, takes the
    /// asking run for an earlier one, or tells a list it could not read as holding nothing.
    /// </summary>
    [Fact]
    public async Task ATriagesLookup_TellsWhatEveryOtherRunDecided_AndNamesOneWhoseListDoesNotRead()
    {
        IReadOnlyList<string> looked = [];
        string? text = null;
        var runner = new Scripted(async (run, over) =>
        {
            switch (run.Step.Name)
            {
                case "first":
                    return Reporting("a hole in the parser", blocks: false);
                case "second":
                    return Reporting("a slow start", blocks: false);
                case "triage":
                    // Two triages may look at once: each look's answer is kept whole.
                    looked = [.. (await run.Issues!(text, over)).Where(line => line.Contains("earlier run", StringComparison.Ordinal) || line.StartsWith("what run ", StringComparison.Ordinal))];
                    return Triaged(run.Issue!.Title == "a hole in the parser" ? "ask" : "list", run.Issue.Title);
                default:
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }
        });
        var (repository, service) = await PreparedAsync(Reports, runner);
        using var disposed = repository;

        async Task RunWholeAsync(string run)
        {
            Assert.Equal(FlowExit.Paused, (await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run, inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token)).ExitCode);
            Assert.Equal(HarnessExit.Success, (await service.AnswerAsync(repository.Path, run, "ignore", question: null, text: null, textFile: null, again: false, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token)).ExitCode);
        }

        await RunWholeAsync("r1");
        Assert.Empty(looked);

        var store = repository.Harness.OrchestrationStore;
        var one = FlowServiceTests.RunOf(repository, "r1");
        var kept = store.ReadPreExistingIssues(one)!.Issues;
        var decided = Assert.Single(kept, issue => issue.Decided is not null);
        Assert.Equal(["a hole in the parser", "a slow start"], kept.Select(issue => issue.Title).Order(StringComparer.Ordinal));

        // The second run ignores the same issue, and its later triage is told of the first run's alone.
        await RunWholeAsync("r2");
        Assert.Equal([new FlowEarlierIssue("r1", decided).Said], looked);

        // The first run's list no longer reads: a lookup for what neither run holds names it, and nothing else.
        await File.WriteAllTextAsync(one.PreExistingIssuesFile, "{ torn\n", Token);
        var why = Assert.Throws<HarnessException>(() => store.ReadPreExistingIssues(one)).Message;
        text = "nothing any issue says";

        await RunWholeAsync("r3");
        Assert.Equal([$"what run 'r1' decided of the issues it met could not be read: {why}"], looked);
    }

    /// <summary>
    /// An issue that blocks the work is told by each command a person asks a run with: the session that ends beside it, the
    /// status, first after its header and typed in its document, and the listing - and by none of them once its step ran again.
    /// So is one that is critical and holds no step, as that, while its fix is made.
    /// Red where any of them leaves it out.
    /// </summary>
    /// <param name="blocks">Whether it blocks; else it is critical.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnIssueThatBlocksTheWork_IsToldByTheSession_TheStatusAndTheListing(bool blocks)
    {
        var (told, other) = blocks ? ("blocking", "critical") : ("critical", "blocking");
        var mended = false;
        var runner = new Scripted((run, _) => Task.FromResult(run.Step.Name switch
        {
            "first" when !mended => Reporting("a hole in the parser", blocks: blocks),
            "triage" => Critical(Triaged("fix", run.Issue!.Title, blocks: blocks), critical: !blocks),
            _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
        }));
        var (repository, service) = await PreparedAsync(Reports, runner);
        using var disposed = repository;

        static FlowStepResult Critical(FlowStepResult answer, bool critical)
        {
            answer.Output!["critical"] = critical;
            return answer;
        }

        var typed = $$"""[{"step":{{(blocks ? "\"first\"" : "null")}},"why":"the parser stops","title":"a hole in the parser","solution":"Parse each line once","days":2}]""";
        var session = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, "r1", inputs: null, json: true, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal(FlowExit.Paused, session.ExitCode);
        Assert.Equal(typed, Document(session)[told]!.ToJsonString());

        Assert.Equal("[]", Document(session)[other]!.ToJsonString());

        var status = Document(await service.AskStatusAsync(repository.Path, "r1", json: true, Token).WaitAsync(FlowServiceTests.Bound, Token));
        Assert.Equal((typed, "[]"), (status[told]!.ToJsonString(), status["plans"]!.ToJsonString()));
        Assert.Equal(
            $"{(blocks ? "blocks    a hole in the parser. This blocks the work: it has to be fixed before the run can go on. It holds 'first'" : "critical  a hole in the parser. This is critical")}: the parser stops. The run fixes it at once, by its long-term solution: Parse each line once. Estimate: 2 days of a person's work.",
            status["facts"]!.GetValue<string>().Split('\n')[1]);
        Assert.Equal(typed, (await ListedAsync(repository))[told]!.ToJsonString());

        // The step it stopped ended done, and is said to wait for it all the same: nothing goes on past it.
        Assert.Equal(blocks, status["facts"]!.GetValue<string>().Contains("first waits for the issue 'a hole in the parser' (triage), which stops it", StringComparison.Ordinal));

        mended = true;
        var ended = await service.AnswerAsync(repository.Path, "r1", "ok", question: null, text: null, textFile: null, again: false, json: true, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal((HarnessExit.Success, "[]"), (ended.ExitCode, Document(ended)[told]!.ToJsonString()));
        status = Document(await service.AskStatusAsync(repository.Path, "r1", json: true, Token).WaitAsync(FlowServiceTests.Bound, Token));
        Assert.Equal("[]", status[told]!.ToJsonString());
        Assert.StartsWith("running   ", status["facts"]!.GetValue<string>().Split('\n')[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// An answer given to a question already withdrawn, for the issue it asked about was fixed at once, is refused by the command
    /// with why it was withdrawn, and the run's questions keep that. Red where a person is told only that it is
    /// withdrawn.
    /// </summary>
    [Fact]
    public async Task AnAnswerToAWithdrawnQuestion_IsRefusedWithWhyItWent()
    {
        var runner = new Scripted((run, _) => Task.FromResult(run.Step.Name switch
        {
            "first" => Reporting("a hole in the parser", blocks: false),
            "second" => Reporting("a hole in the parser", blocks: true),
            "triage" => Triaged(run.Issue!.Blocks ? "fix" : "ask", run.Issue.Title, blocks: run.Issue.Blocks),
            _ => FlowStepResult.Ended(passed: true, HarnessExit.Success),
        }));
        var (repository, service) = await PreparedAsync(Reports, runner);
        using var disposed = repository;
        const string Why = "what it asks about was found to stop 'second': the parser stops. It was sent to be fixed at once, by its long-term solution: Parse each line once. Estimate: 2 days of a person's work.";

        Assert.Equal(FlowExit.Paused, (await service.RunAsync(repository.Path, FlowServiceTests.Workflow, "r1", inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token)).ExitCode);
        var asked = repository.Harness.OrchestrationStore.ReadFlowQuestions(FlowServiceTests.RunOf(repository))!.Questions;
        Assert.Equal([("q1", "withdrawn", Why), ("q2", "open", null)], asked.Select(question => (question.Id, question.State, question.Withdrawn)));
        var refused = await service.AnswerAsync(repository.Path, "r1", "ignore", question: "q1", text: null, textFile: null, again: false, json: true, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains($"question 'q1' was withdrawn and takes no answer: {Why}", Document(refused).ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), StringComparison.Ordinal);
    }

    /// <summary>
    /// The plan a question was answered with is named by its path by each command a person asks a run with: the session, on
    /// its question and among its records; the status, in its facts and typed; and the listing, asked for no question. Red
    /// where a person has to ask for every question to find the file they asked for.
    /// </summary>
    [Fact]
    public async Task APlanThatWasMade_IsNamedByTheSession_TheStatusAndTheListing()
    {
        var runner = new Scripted((run, _) => Task.FromResult(run.Step.Name == "fix-plan"
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["title"] = "Parse once", ["days"] = 3, ["plan"] = "Read it." })
            : FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var (repository, service) = await PreparedAsync(
            """
            name: flow
            steps:
              - name: gate
                type: pause
                question: which way?
                options: [left, right]
              - name: fix-plan
                type: reason
                agent: worker
                prompt: ask.md
                outputs: plan.json
                raised: plan
            """,
            runner);
        using var disposed = repository;

        var begun = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, "r1", inputs: null, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        Assert.True(begun.ExitCode == FlowExit.Paused, $"{begun.Message} {string.Join(" | ", begun.Details ?? [])}");
        Assert.Equal("[]", (await ListedAsync(repository))["plans"]!.ToJsonString());

        var session = await service.AnswerAsync(repository.Path, "r1", "plan", question: null, text: "Parse each line once", textFile: null, again: false, json: true, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        var run = FlowServiceTests.RunOf(repository, "r1");
        var asked = Assert.Single(repository.Harness.OrchestrationStore.ReadFlowQuestions(run)!.Questions);
        var file = run.FixPlanFile(asked.Plan!);
        var named = new JsonArray(new JsonObject { ["question"] = asked.Id, ["kind"] = "pause", ["plan"] = file }).ToJsonString();

        Assert.True(File.Exists(file));
        Assert.Equal(FlowExit.Paused, session.ExitCode);
        Assert.Equal(file, Assert.Single(Document(session)["questions"]!.AsArray())!["plan"]!.GetValue<string>());
        Assert.Equal(file, Document(session)["records"]![asked.Plan!]!.GetValue<string>());

        var status = Document(await service.AskStatusAsync(repository.Path, "r1", json: true, Token).WaitAsync(FlowServiceTests.Bound, Token));
        Assert.Equal(named, status["plans"]!.ToJsonString());
        Assert.Contains($"plans     fix plan made for question {asked.Id} (pause): {file}", status["facts"]!.GetValue<string>().Split('\n'));
        Assert.Equal(named, (await ListedAsync(repository))["plans"]!.ToJsonString());

        // Said once: by its own line, or, where every question is listed, under its question.
        async Task<IReadOnlyList<string>> LinesAsync(bool questions)
            => [.. ((await repository.Harness.OrchestratorService.ListAsync(repository.Path, "r1", steps: false, questions, json: false, Token)).Details ?? []).Where(line => line.Contains(file, StringComparison.Ordinal) && line.Contains("fix plan", StringComparison.Ordinal)).Select(line => line.Trim())];

        Assert.Equal([$"fix plan made for question {asked.Id} (pause): {file}"], await LinesAsync(questions: false));
        Assert.Equal([$"fix plan: {file}"], await LinesAsync(questions: true));
    }

    /// <summary>The one document a command answered with.</summary>
    private static JsonNode Document(CommandOutcome outcome) => JsonNode.Parse(Assert.Single(outcome.Data))!;

    /// <summary>Run <c>r1</c> as the listing's document holds it, no question asked for.</summary>
    private static async Task<JsonNode> ListedAsync(FlowServiceTests.Repository repository)
        => Document(await repository.Harness.OrchestratorService.ListAsync(repository.Path, "r1", steps: false, questions: false, json: true, Token))["orchestrators"]![0]!["run"]!;

    /// <summary>A step's answer that reports one issue.</summary>
    private static FlowStepResult Reporting(string title, bool blocks)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport(title, "it drops a line", "file.txt", "read the file and saw it", blocks)]);

    /// <summary>A triage's answer of <paramref name="course"/>, with the solution and the days a fix or a question is held to.</summary>
    private static FlowStepResult Triaged(string course, string title, bool blocks = false)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["course"] = course,
            ["title"] = title,
            ["description"] = "it drops a line",
            ["where"] = new JsonArray("file.txt"),
            ["why"] = "the parser stops",
            ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "file.txt", ["lines"] = "1", ["quote"] = "content" },
            ["solution"] = "Parse each line once",
            ["days"] = 2,
            ["size"] = new JsonObject { ["files"] = new JsonArray("file.txt"), ["build"] = "", ["measureFirst"] = new JsonArray() },
            ["priority"] = "P2",
            ["workaround"] = new JsonObject { ["does"] = "", ["days"] = 0, ["leaves"] = "" },
            ["blocks"] = blocks,
            ["critical"] = false,
        });

    /// <summary>A repository that declares <paramref name="flow"/>, with the files its reasoning steps name, and the service over it.</summary>
    private static async Task<(FlowServiceTests.Repository Repository, HeldFlowService Service)> PreparedAsync(string flow, IFlowStepRunner runner)
    {
        var agents = AgentProviderTemplates.Read();
        var (repository, _) = await FlowServiceTests.RepositoryAsync(
            flow,
            new HarnessConfig
            {
                Workflows = [FlowServiceTests.Workflow],
                Defaults = new() { AgentTier = agents.AgentTier },
                Providers = [.. agents.Providers],
                TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase),
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["agents/worker.md"] = "---\nname: worker\ndescription: works\n---\nYou work.\n",
                ["ask.md"] = "Do it.\n",
                ["said.json"] = """{ "type": "object", "additionalProperties": false, "properties": { } }""",
                ["plan.json"] = """{ "type": "object", "additionalProperties": false, "required": ["title", "plan"], "properties": { "title": { "type": "string" }, "plan": { "type": "string" } } }""",
            });

        return (repository, FlowServiceTests.Service(repository.Harness, runner));
    }

    /// <summary>A runner whose every step is answered by one script, which sees the whole run.</summary>
    /// <param name="script">What a step's run ends as.</param>
    private sealed class Scripted(Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> script) : IFlowStepRunner
    {
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => script(run, cancellationToken);

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}
