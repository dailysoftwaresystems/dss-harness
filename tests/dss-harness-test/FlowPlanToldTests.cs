using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The telling, the loops and what the run says of a plan update: every told piece's message sent - to a reason step
/// in flight in one message into the conversation it is in, to one that waits on a question of its own with the
/// answer, to one that starts later in work a piece names in its prompt's own part - who was not concerned and what
/// was not delivered recorded; work owed to a loop carried to its next iteration whatever its until says, an
/// iteration added at the loop's bound for the update, and work owed to a work-item group with no loop around it
/// carried by a round of the group added for it, or the update given up where the run has none left to add; and the
/// report and list-orchestrator saying every piece, where it was carried out and how that ended, and the iteration or
/// round added. All over fake step runners and the run's real records in a directory of their own.
/// </summary>
public sealed class FlowPlanToldTests
{
    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The flow these tests tell of: a planning block whose <c>planupdate</c> step is raised by an update alone, beside
    /// <c>plan</c>, the <c>check</c> its <c>then</c> names, and two watchers that start once <c>plan</c> has ended; and
    /// a round of work items: <c>item-check</c> opens it, <c>items</c> expands from what it checked, and each item is
    /// built by one of the three alternatives the <c>amend</c> block names, asked at a <c>probe</c> after the build,
    /// and closed by a <c>drop</c> when it is over.
    /// </summary>
    private const string Flow = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            steps:
              - name: plan
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'planning.plan.latest.items'
                scope: 'planning.plan.latest.scope'
                dependsOn: [plan]
              - name: watch
                type: reason
                agent: watcher
                ask: true
                prompt: watch.md
                outputs: out.json
                dependsOn: [plan]
              - name: beside
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
                dependsOn: [plan]
          - name: rounds
            dependsOn: [planning]
            steps:
              - name: item-check
                type: validate-plan
                items: 'planning.plan.latest.items'
              - name: items
                dependsOn: [item-check]
                forEach: 'item-check.items'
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
                  - name: probe
                    type: pause
                    question: '{piece.kind}|{piece.changed}'
                    options: [go, stop]
                    dependsOn: [build]
                  - name: drop
                    type: delete-agent
                    of: make
                    dependsOn: [probe]
        """;

    /// <summary>The flow of <see cref="Flow"/> whose round of work items sits in a repeat at its bound while its until reads false.</summary>
    private static string Looped()
        => Flow.Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: rounds\n    dependsOn: [planning]\n    repeat:\n      until: 'false'\n      maxIterations: 1\n    steps:",
            StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="Flow"/> whose round of work items sits in a repeat of at most three iterations that ends
    /// at its first - its until reads true - and an audit after it, where a plan update finds the loop ended done.
    /// </summary>
    private static string EndedLoop()
        => Flow.Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: rounds\n    dependsOn: [planning]\n    repeat:\n      until: 'true'\n      maxIterations: 3\n    steps:",
            StringComparison.Ordinal)
            + "\n  - name: audit\n    type: pause\n    question: anything else?\n    options: [stay, go]\n    dependsOn: [rounds]";

    /// <summary>
    /// The flow of <see cref="Flow"/> whose round of work items has no loop around it, and an audit after it, where a
    /// plan update finds the round ended.
    /// </summary>
    private static string Ended()
        => Flow + "\n  - name: audit\n    type: pause\n    question: anything else?\n    options: [stay, go]\n    dependsOn: [rounds]";

    /// <summary>
    /// The flow of <see cref="Ended"/> whose work-item group passes a failure over, so a round whose work item failed
    /// ends failed and the run goes on.
    /// </summary>
    private static string PassedOver()
        => Ended().Replace(
            "      - name: items\n        dependsOn: [item-check]\n",
            "      - name: items\n        dependsOn: [item-check]\n        onFailure: continue\n",
            StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="Ended"/> whose round of work items hands a failure to the group around it, and that group
    /// passes it over, so a round whose work item failed fails the group around it too and the run goes on.
    /// </summary>
    private static string AroundPassesOver()
        => Ended().Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: rounds\n    dependsOn: [planning]\n    onFailure: continue\n    steps:",
            StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="Ended"/> whose round opens through the three steps the shipped implementation workflow
    /// opens one through: the check, a pause asked only where the check found problems, and the work-item group, which
    /// depends on that pause.
    /// </summary>
    private static string ThroughAPause()
        => Ended().Replace(
            "      - name: items\n        dependsOn: [item-check]\n",
            "      - name: item-problems\n        type: pause\n        dependsOn: [item-check]\n        when: '!item-check.ok'\n        question: problems?\n        options: [continue, stop]\n      - name: items\n        dependsOn: [item-problems]\n",
            StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="Flow"/> asking nothing in a round - each item's agent dropped once it is built, no probe asked
    /// first, so a round added later finds an agent to open - whose group around the round holds two members beside it:
    /// <c>side</c>, run after the round, and <c>slow</c>, at work from the group's start - so a failure of <c>side</c> is
    /// taken by that group while <c>slow</c> is still at work, after the round has ended. <c>slow</c> holds no tree, so the
    /// making of each item's agent, which takes the main tree whole, never waits for it.
    /// </summary>
    private static string FailingAroundTheRound()
        => Flow
            .Replace(
                "\n          - name: probe\n            type: pause\n            question: '{piece.kind}|{piece.changed}'\n            options: [go, stop]\n            dependsOn: [build]\n          - name: drop\n            type: delete-agent\n            of: make\n            dependsOn: [probe]",
                "\n          - name: drop\n            type: delete-agent\n            of: make\n            dependsOn: [build]",
                StringComparison.Ordinal)
            .Replace(
                "      - name: items\n        dependsOn: [item-check]\n",
                "      - name: side\n        type: orient\n        dependsOn: [items]\n      - name: slow\n        type: ci-read\n      - name: items\n        dependsOn: [item-check]\n",
                StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="FailingAroundTheRound"/> whose group around the round asks a person over the failure it takes,
    /// and may be skipped: a person's <c>skip</c> settles that failure with the group's visit kept.
    /// </summary>
    private static string SkippedAroundTheRound()
        => FailingAroundTheRound().Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: rounds\n    dependsOn: [planning]\n    onFailure: pause\n    skippable: true\n    steps:",
            StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="Flow"/> whose round of work items sits in a repeat that runs three iterations, each
    /// ending at a review after its work items, where a plan update finds the round of the iteration ended and the loop
    /// still running, below its bound.
    /// </summary>
    private static string Reviewed()
        => Flow.Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: rounds\n    dependsOn: [planning]\n    repeat:\n      until: 'false'\n      maxIterations: 3\n    steps:",
            StringComparison.Ordinal)
            + "\n      - name: review\n        type: pause\n        question: reviewed?\n        options: [stay, go]\n        dependsOn: [items]";

    /// <summary>
    /// The flow of <see cref="Reviewed"/> whose loop runs two iterations, and whose round from the second iteration on
    /// opens through a pause between the check that opens it and the work-item group - the shipped flow's audit of a
    /// later round's items - so the check has joined the owed work and the group has not expanded while the pause waits.
    /// </summary>
    private static string AuditedLater()
        => Reviewed()
            .Replace("maxIterations: 3", "maxIterations: 2", StringComparison.Ordinal)
            .Replace(
                "      - name: items\n        dependsOn: [item-check]\n",
                "      - name: item-audit\n        type: pause\n        dependsOn: [item-check]\n        when: 'iteration != 1'\n        question: audited?\n        options: [go, stop]\n      - name: items\n        dependsOn: [item-check, item-audit]\n",
                StringComparison.Ordinal);

    /// <summary>
    /// <see cref="AuditedLater"/> whose audit between the check and the round's work-item group stands in a group that first
    /// makes an agent it never deletes: a redirect to the check leaves that agent open, and asks of it - answered
    /// <c>stay</c> by the workflow beforehand where <paramref name="configured"/>.
    /// </summary>
    /// <param name="configured">Whether the workflow answers the question of open agents beforehand.</param>
    private static string AuditedWithAnOpenAgent(bool configured)
    {
        const string Was = "      - name: item-audit\n        type: pause\n        dependsOn: [item-check]\n        when: 'iteration != 1'\n        question: audited?\n        options: [go, stop]\n      - name: items\n        dependsOn: [item-check, item-audit]\n";
        var flow = AuditedLater();
        Assert.Contains(Was, flow, StringComparison.Ordinal);
        flow = flow.Replace(
            Was,
            "      - name: prep\n        dependsOn: [item-check]\n        when: 'iteration != 1'\n        steps:\n          - name: scratch\n            type: create-agent\n            agent: builder\n          - name: item-audit\n            type: pause\n            dependsOn: [scratch]\n            question: audited?\n            options: [go, stop]\n      - name: items\n        dependsOn: [item-check, prep]\n",
            StringComparison.Ordinal);
        return configured ? flow + "\nanswers:\n  openAgents: 'no'\n" : flow;
    }

    /// <summary>
    /// <paramref name="flow"/>, a flow of <see cref="Flow"/>'s items, whose items make no agent: each builds in the main tree, so
    /// a round that failed leaves no agent open, and the handler that sends it back asks of none.
    /// </summary>
    private static string WithNoAgent(string flow)
    {
        foreach (var (was, now) in new[]
        {
            ("            type: create-agent\n            agent: builder\n", "            type: orient\n"),
            ("            agent: builder\n            in: make\n", ""),
            ("            type: delete-agent\n            of: make\n", "            type: orient\n"),
        })
        {
            Assert.Contains(was, flow, StringComparison.Ordinal);
            flow = flow.Replace(was, now, StringComparison.Ordinal);
        }

        return flow;
    }

    /// <summary>
    /// <paramref name="flow"/>, a flow of <see cref="Flow"/>'s rounds, whose check is handed each iteration's own list, as a
    /// step of that iteration makes it (<see cref="ListingItsOwn"/>), in the place of the plan's.
    /// </summary>
    private static string WithItsOwnList(string flow)
    {
        const string was = "      - name: item-check\n        type: validate-plan\n        items: 'planning.plan.latest.items'\n";
        Assert.Contains(was, flow, StringComparison.Ordinal);
        return flow.Replace(
            was,
            "      - name: list\n        type: reason\n        agent: lister\n        prompt: list.md\n        outputs: out.json\n      - name: item-check\n        type: validate-plan\n        dependsOn: [list]\n        items: 'list.items'\n",
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A flow whose planner is declared in the same repeat iteration as the work-item group it plans: each iteration
    /// plans, checks and expands its round, so a plan update is planned in the iteration whose round it changes.
    /// </summary>
    private const string Planned = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: rounds
            dependsOn: [ask]
            repeat:
              until: 'true'
              maxIterations: 2
            steps:
              - name: plan
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'rounds.plan.latest.items'
                dependsOn: [plan]
              - name: items
                dependsOn: [check]
                forEach: 'check.items'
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
                  - name: probe
                    type: pause
                    question: '{piece.kind}|{piece.changed}'
                    options: [go, stop]
                    dependsOn: [build]
                  - name: drop
                    type: delete-agent
                    of: make
                    dependsOn: [probe]
        """;

    /// <summary>
    /// The flow of <see cref="Flow"/> whose second watcher starts only once the first has ended, so it reads what a
    /// plan update told the planning scope in the part of its own prompt.
    /// </summary>
    private static string Later()
        => Flow.Replace(
            "        outputs: out.json\n        dependsOn: [plan]\n  - name: rounds",
            "        outputs: out.json\n        dependsOn: [watch]\n  - name: rounds",
            StringComparison.Ordinal);

    /// <summary>
    /// The flow of <see cref="Flow"/> whose work items sit inside the planning block itself, each asking at its probe
    /// before the three alternatives, so one of them can be under way when an update places its piece against it.
    /// </summary>
    private const string Inside = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            steps:
              - name: plan
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'planning.plan.latest.items'
                scope: 'planning.plan.latest.scope'
                dependsOn: [plan]
              - name: items
                dependsOn: [check]
                forEach: 'check.items'
                steps:
                  - name: make
                    type: create-agent
                    agent: builder
                  - name: probe
                    type: pause
                    question: '{piece.kind}|{piece.changed}'
                    options: [go, stop]
                    dependsOn: [make]
                  - name: build
                    type: reason
                    agent: builder
                    in: make
                    dependsOn: [probe]
                    prompt: build.md
                    outputs: out.json
                  - name: rebuild
                    type: reason
                    agent: builder
                    in: make
                    dependsOn: [probe]
                    prompt: rebuild.md
                    outputs: out.json
                  - name: withdraw
                    type: reason
                    agent: builder
                    in: make
                    dependsOn: [probe]
                    prompt: withdraw.md
                    outputs: out.json
                  - name: drop
                    type: delete-agent
                    of: make
                    dependsOn: [build]
        """;

    private static WorkflowDefinition Parse(string text = Flow, string add = "rounds.items.build", string change = "rounds.items.rebuild", string remove = "rounds.items.withdraw", string? then = "check")
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", then, "planning.plan.latest.scope", add, change, remove, null),
        };

    /// <summary>A work item of the plan, shaped as the real plan check reads one.</summary>
    private static JsonObject Item(string name)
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

    /// <summary>One piece of the plan's scope that tells work under way, as the planning step concluded it.</summary>
    private static JsonObject Told(string forId, string changed)
        => new() { ["kind"] = "told", ["for"] = forId, ["changed"] = changed, ["keep"] = "what stays", ["undo"] = "what is taken back", ["instead"] = "what is done instead" };

    /// <summary>One piece of the plan's scope that carries a work item out, as the planning step concluded it.</summary>
    private static JsonObject Piece(string kind, JsonNode item, string changed)
        => new() { ["kind"] = kind, ["item"] = item, ["changed"] = changed, ["keep"] = "what stays", ["undo"] = "what is taken back", ["instead"] = "what is done instead" };

    /// <summary>What a planning step concluded: the plan's items, and the pieces of its scope.</summary>
    private static JsonNode? Concluded(JsonArray scope, params JsonNode?[] items)
        => new JsonObject { ["items"] = new JsonArray(items), ["scope"] = scope };

    /// <summary>What a planning step concluded with no piece of its scope.</summary>
    private static JsonNode? Concluded(params JsonNode?[] items)
        => Concluded([], items);

    /// <summary>The run's records in a directory of their own.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of(run, definition)));
    }

    /// <summary>The run's updates, read whole from the store.</summary>
    private static FlowUpdatesFile UpdatesOf(HarnessFactory harness, OrchestratorLayout layout)
        => harness.OrchestrationStore.ReadSpeltUpdates(layout)!;

    /// <summary>Waits until the run's first update stands in <paramref name="state"/>, bounded as a session is.</summary>
    private static async Task<FlowUpdateEntry> UntilAsync(HarnessFactory harness, OrchestratorLayout layout, string state)
    {
        FlowUpdateEntry? found = null;
        await UntilAsync(() => (found = UpdatesOf(harness, layout).Updates.FirstOrDefault()) is { State: var held } && held == state, $"the update never became {state}");
        return found!;
    }

    /// <summary>Waits until <paramref name="holds"/> holds of the run's records as they are read again, bounded as a session is.</summary>
    /// <param name="holds">What is waited for.</param>
    /// <param name="never">What is said where it never holds.</param>
    private static async Task UntilAsync(Func<bool> holds, string never = "what was waited for never held")
    {
        for (var at = 0; !holds(); at++)
        {
            if (at > 3000)
            {
                throw new TimeoutException(never);
            }

            await Task.Delay(10, Token);
        }
    }

    /// <summary>Waits until the run's records hold <paramref name="instance"/> standing in <paramref name="state"/>, bounded as a session is.</summary>
    private static async Task UntilStepAsync(HarnessFactory harness, OrchestratorLayout layout, string instance, string state)
    {
        for (var at = 0; ; at++)
        {
            if (harness.OrchestrationStore.ReadSpeltFlow(layout)?.Steps.Any(step => step.Instance == instance && step.State == state) == true)
            {
                return;
            }

            if (at > 3000)
            {
                throw new TimeoutException($"'{instance}' never stood {state}");
            }

            await Task.Delay(10, Token);
        }
    }

    /// <summary>Drives the run on, answering every question it reaches but the one of its kind <paramref name="held"/>, until it is done or only that one is left.</summary>
    private static async Task<FlowSessionEnd> DriveAsync(FlowCoordinator coordinator, string? held = null)
    {
        for (var sessions = 0; ; sessions++)
        {
            // A run that asks without end fails the test, saying what it kept asking, rather than holding it for ever.
            Assert.True(sessions < 50, $"the run kept asking: {string.Join("; ", coordinator.OpenQuestions.Select(asked => $"{asked.Id} ({asked.Kind}) {asked.Problem}"))}");

            var end = await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token));

            if (end.Status == FlowRunStatus.Done)
            {
                return end;
            }

            var open = coordinator.OpenQuestions.Where(asked => asked.Kind != held).ToList();

            if (open.Count == 0)
            {
                return end;
            }

            foreach (var asked in open)
            {
                Assert.True(coordinator.TryAnswer(asked.Id, asked.Kind == "loopBound" ? "accept" : "go", null, out _), asked.Problem);
            }
        }
    }

    /// <summary>
    /// A runner that answers each step as its test scripted it, holds one open where the test asks, tells the test each
    /// start, and keeps what the engine handed it to tell each attempt's agent with.
    /// </summary>
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>>> _slow = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate> _instanceGates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();
        private readonly HashSet<string> _beforeItsLaunch = new(StringComparer.Ordinal);
        private Action<FlowStepRun>? _look;

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

        /// <summary>What the engine handed each instance it asked, to tell its attempt's agent with; null where none was.</summary>
        public Dictionary<string, FlowTelling?> Tellings { get; } = new(StringComparer.Ordinal);

        /// <summary>What a plan update that told the work of each instance asked said, for the part of its own its prompt holds; null where none did.</summary>
        public Dictionary<string, string?> PlanTolds { get; } = new(StringComparer.Ordinal);

        /// <summary>Every run of a step that answers by an async script, with the path its script took.</summary>
        public List<(string Instance, string Path)> AsyncRuns { get; } = [];

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once in <paramref name="session"/>, driven on another thread, failing as soon as it ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance, Task session)
            => _starts.WaitAsync(instance, session);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        /// <summary>Answers <paramref name="step"/> by its script, every time it is asked, in the place of any script it had.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            _ = _slow.Remove(step);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
            => On(step, _ => result);

        /// <summary>Answers <paramref name="step"/> by an async script that sees the cancellation a stop raises, in the place of any script it had.</summary>
        public FakeRunner OnAsync(string step, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> script)
        {
            _slow[step] = script;
            _ = _scripts.Remove(step);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> as a runner that refuses before any launch of its agent begins: it never says its prompt was given.</summary>
        public FakeRunner BeforeItsLaunch(string step)
        {
            _ = _beforeItsLaunch.Add(step);
            return this;
        }

        /// <summary>Has <paramref name="look"/> look at the run as each instance starts, before its script answers it.</summary>
        public FakeRunner Looking(Action<FlowStepRun> look)
        {
            _look = look;
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it, or a stop cancels it.</summary>
        public StepStarts.Gate<FlowStepResult> Hold(string step)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(_starts);
            _gates[step] = gate;
            return gate;
        }

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);
            Tellings[run.Spelling] = run.Telling;
            PlanTolds[run.Spelling] = run.PlanTold;
            var look = _look;
            var launches = !_beforeItsLaunch.Contains(run.Step.Name);
            var answers = Answers(run, cancellationToken);

            _starts.Made(run.Spelling);
            look?.Invoke(run);

            try
            {
                return await answers().ConfigureAwait(false);
            }
            finally
            {
                // A launch began on the prompt that holds what plan updates told the work, but where the step answers
                // before any launch of its agent: a reason step's runner says so as its run ends, answered or raised, just
                // before the engine is handed what it came to.
                if (run.PlanTold is not null && launches)
                {
                    run.Events.PlanToldTaken();
                }
            }
        }

        /// <summary>
        /// Holds the run of the instance <paramref name="instance"/> until the test lets it go, or a stop cancels it, and then
        /// answers it as its step is scripted: the instance at work while the test does what comes between.
        /// </summary>
        public StepStarts.Gate HoldInstance(string instance)
        {
            var gate = new StepStarts.Gate(_starts);
            _instanceGates[instance] = gate;
            return gate;
        }

        /// <summary>What answers one run, as its step is scripted, or held, when this is called.</summary>
        private Func<Task<FlowStepResult>> Answers(FlowStepRun run, CancellationToken cancellationToken)
        {
            var held = _instanceGates.GetValueOrDefault(run.Spelling);
            var script = _scripts.GetValueOrDefault(run.Step.Name);
            var slow = _slow.GetValueOrDefault(run.Step.Name);
            var gate = _gates.GetValueOrDefault(run.Step.Name);

            return async () =>
            {
                if (held is not null)
                {
                    _ = await held.Hand(cancellationToken).ConfigureAwait(false);
                }

                if (script is not null)
                {
                    return script(run);
                }

                if (slow is not null)
                {
                    try
                    {
                        return await slow(run, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException($"the async script of '{run.Spelling}' threw: {ex.GetType().Name}: {ex.Message}", ex);
                    }
                }

                return gate is not null
                    ? await gate.Hand(cancellationToken).ConfigureAwait(false)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            };
        }

        /// <summary>What a step's run does as its handoff turn runs, before the turn answers; null where it does nothing.</summary>
        public Action<FlowStepRun>? Handing { get; set; }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Handing?.Invoke(run);
            return Task.FromResult<string?>("what I did, what is left, what I was in the middle of");
        }
    }

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>The one list the check that opens a round answers: its own items and every work item plan updates owe it, none named twice.</summary>
    private static JsonNode UnionOf(FlowStepRun run)
    {
        var items = (run.Read!["items"]!.ToNode() as JsonArray)!;
        var owed = run.Read.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : null;

        if (owed is null)
        {
            return items.DeepClone();
        }

        var names = items.Select(item => (item as JsonObject)?["name"]?.GetValue<string>()).ToList();
        return new JsonArray([.. items.Select(item => item?.DeepClone()), .. owed.Where(item => (item as JsonObject)?["name"]?.GetValue<string>() is { } named && !names.Contains(named, StringComparer.Ordinal)).Select(item => item?.DeepClone())]);
    }

    /// <summary>
    /// A told piece is sent to the reason step it names where that step is in flight: one message, into the
    /// conversation the attempt is in, with what changed the plan quoted and the piece's lines as the plan gave them.
    /// A reason step in flight that no piece names is sent nothing and listed as not concerned.
    /// </summary>
    [Fact]
    public async Task AToldPiece_IsSentToAReasonStepInFlight_InOneMessageIntoItsConversation()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The session starts the plan, held open by the test, and the amendment is handed to it while it runs: the
            // update is under way, its planning step raised ahead of everything else, the run held.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            // The plan ends, and what its release wakes draws the watchers - beside the raised planning step, inside
            // the scope the update is planned in - so both are in flight when the pieces are placed.
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var update = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            // The message is in the conversation the attempt is in: what changed the plan quoted, the piece's lines,
            // and the one sentence that its work goes on from here with this.
            var telling = runner.Tellings["planning.watch"]!;
            Assert.True(telling.Messages.TryTake(out var message), "the message was not posted");
            Assert.Equal(
                """
                The plan this work follows was updated while you worked.
                What changed it: the request was amended on 2026-09-30 16:32:14: "tell the watcher"
                For your work (planning.watch):
                - What changed: the watcher reads this
                - Keep: what stays
                - Undo: what is taken back
                - Do instead: what is done instead
                Go on from here, with this.
                """,
                message.Text);

            // The watcher beside it was sent nothing, and the update's record says so.
            Assert.False(runner.Tellings["planning.beside"]!.Messages.TryTake(out _));
            Assert.Equal(["planning.beside"], update.NotConcerned);
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", "by a message into its conversation")],
                update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Empty(update.NotDelivered ?? []);

            // The step's own record says what it was told, and by what way.
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal([("u1", "a message")], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside"));

            // The watchers end, and the run goes on to its round and done.
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.Ends(session);

            var driven = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == driven.Status, $"{driven.Status}: {driven.Summary}");

            // The message was taken, so the step's end leaves it said by a message, in the step's record as in the update's.
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.watch").State);
            Assert.Equal([("u1", "a message")], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
            Assert.Equal([("planning.watch", "by a message into its conversation")], (await UntilAsync(harness, layout, FlowUpdateStates.Done)).Told!.Select(one => (one.Who, one.How)));
        }
    }

    /// <summary>
    /// What a step was told stands across sessions as its records keep it: a step told by a message it took, stopped and
    /// taken up by the next session, holds that telling again from its log - its next attempt, whose prompt reads the same
    /// update, records none again - so the log still says the step was told by the message, never in a prompt in its place.
    /// Red where the resume holds none of what the step was told (<c>FlowInstance.ToldFrom</c>, at the resume).
    /// </summary>
    [Fact]
    public async Task WhatAStepWasTold_IsHeldAgainByTheResume_FromItsLog()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);

        FakeRunner Scripted(FakeRunner made, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> held) => made
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", held)
            .OnAsync("beside", held);

        _ = Scripted(runner, (run, cancellationToken) => never.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            // The watcher's agent takes the message, and the run is stopped with the watcher in flight.
            Assert.True(runner.Tellings["planning.watch"]!.Messages.TryTake(out _), "the message was not posted");
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }

        Assert.Equal([("u1", FlowStepTold.ByMessage)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = Scripted(new FakeRunner(), (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, resumedRunner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // The watcher ran again, its prompt reading the update, and what it was told stands as it was.
        Assert.Contains("planning.watch", resumedRunner.Started);
        Assert.NotNull(resumedRunner.PlanTolds["planning.watch"]);
        Assert.Equal([("u1", FlowStepTold.ByMessage)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
    }

    /// <summary>
    /// The tellings an earlier build kept inside a step's record stand across the resume that takes the run up, though the
    /// step is never written again: the resume makes the step's log whole of them once, its own record and the run's log of
    /// its steps naming the log, so the session's writes about every other step leave the step's tellings read as they were.
    /// Red where the resume holds them and leaves the log unmade, the session's first write saying the step was told
    /// nothing (<c>FlowResume.Load</c>).
    /// </summary>
    [Fact]
    public async Task TellingsAnEarlierBuildKeptInAStepsRecord_StandAcrossTheResume_ThoughTheStepIsNeverWrittenAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, told, recordFile) = await WatcherToldByAMessageAsync(temp, definition);

        // The watcher's own record made as an earlier build wrote it: its tellings inside it, and no log of them.
        var record = harness.OrchestrationStore.ReadStepRecord(recordFile)!;
        var tellings = harness.OrchestrationStore.ReadStepTold(layout, record, KeysOf(harness, layout)).Told;
        Assert.Equal([("u1", FlowStepTold.ByMessage)], tellings.Select(one => (one.Update, one.How)));
        File.Delete(told);
        harness.OrchestrationStore.WriteStepRecord(recordFile, record with { Told = tellings, ToldKept = null });

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = new FakeRunner();
        _ = WatcherRunner(
            resumedRunner,
            new StepStarts.Gate<FlowStepResult>(resumedRunner.Starts),
            (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
            (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, resumedRunner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // The watcher never ran again; the run's log of its steps and its own record name its log, which holds the telling.
        Assert.DoesNotContain("planning.watch", resumedRunner.Started);
        Assert.Equal([("u1", FlowStepTold.ByMessage)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
        var own = harness.OrchestrationStore.ReadStepRecord(recordFile)!;
        Assert.Null(own.Told);
        Assert.Equal(new FlowStepToldKept(1, new FileInfo(told).Length), own.ToldKept);
        Assert.Equal([("u1", FlowStepTold.ByMessage)], harness.OrchestrationStore.ReadStepTold(layout, own, KeysOf(harness, layout)).Told.Select(one => (one.Update, one.How)));
    }

    /// <summary>
    /// A resume that makes a step's log whole of the tellings an earlier build kept in its record, and fails as it writes
    /// the second of its two files, leaves what the next resume holds again exactly: the log is made before the record
    /// that names it, so a failure between them leaves the record holding the tellings and naming no log, and the next
    /// resume makes the log whole once more - the telling held once, never twice and never lost. Red where the record
    /// naming the log is written before the log is made, the next resume refusing a record that names a log not there
    /// (FlowResume.ToldWhole, its order).
    /// </summary>
    [Fact]
    public async Task AResumeThatFailsBetweenMakingAStepsLogWholeAndItsRecord_LeavesTheNextResumeHoldingTheTellingOnce()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, told, recordFile) = await WatcherToldByAMessageAsync(temp, definition);

        // The watcher's own record made as an earlier build wrote it: its tellings inside it, and no log of them.
        var record = harness.OrchestrationStore.ReadStepRecord(recordFile)!;
        var tellings = harness.OrchestrationStore.ReadStepTold(layout, record, KeysOf(harness, layout)).Told;
        File.Delete(told);
        harness.OrchestrationStore.WriteStepRecord(recordFile, record with { Told = tellings, ToldKept = null });

        // The first resume's second file written in the watcher's directory fails, as a full disk would.
        var failing = new SecondWriteInFails(harness.FileSystem, Path.GetDirectoryName(recordFile)!);
        var store = new OrchestrationStore(failing, harness.Output);
        var failed = Assert.Throws<IOException>(() => new FlowResume(store, layout, failing).Load(definition, store.ReadDefinition(layout)!));
        Assert.Equal(SecondWriteInFails.Why, failed.Message);
        Assert.True(File.Exists(told));
        Assert.Null(harness.OrchestrationStore.ReadStepRecord(recordFile)!.ToldKept);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = new FakeRunner();
        _ = WatcherRunner(
            resumedRunner,
            new StepStarts.Gate<FlowStepResult>(resumedRunner.Starts),
            (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
            (run, cancellationToken) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, resumedRunner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal([("u1", FlowStepTold.ByMessage)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
        Assert.Single(File.ReadAllLines(told));
        Assert.Equal(new FlowStepToldKept(1, new FileInfo(told).Length), harness.OrchestrationStore.ReadStepRecord(recordFile)!.ToldKept);
    }

    /// <summary>
    /// The real file system, save that the second file written whole into <paramref name="directory"/> fails, as a full disk
    /// would, and nothing of it is written: whichever of a step's files is written second.
    /// </summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="directory">The directory the second whole write into fails.</param>
    private sealed class SecondWriteInFails(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        /// <summary>What the failed write raises.</summary>
        public const string Why = "There is not enough space on the disk.";

        private int _written;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Writing(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Writing(path);
            base.WriteAtomicIntoExisting(path, write, cancellationToken);
        }

        private void Writing(string path)
        {
            if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(directory), StringComparison.Ordinal) && ++_written == 2)
            {
                throw new IOException(Why);
            }
        }
    }

    /// <summary>
    /// A step's log of tellings that does not hold what its record names refuses the resume (13) before anything is
    /// written, in words that name the log, the step and what is wrong: a log removed, or cut short of the byte its record
    /// names; one holding another count of lines than the record names; a line that takes out a telling none stands for; a
    /// line that holds no telling; a line that would change a telling into another way, which no line does - a telling is
    /// added or taken out -, one that adds a telling by a blank way or by none, and one that takes out a telling of a blank
    /// way (FlowStepToldLine.Problem); and a record that names a log of no line. Red where any of those is
    /// believed.
    /// </summary>
    /// <param name="spoilt">What is done to the log or the record.</param>
    /// <param name="said">The refusal's words: {told} the log, {record} the record, {step} the step as a person reads it, {bytes} where the record says the log ends.</param>
    [Theory]
    [InlineData("removed", "'{told}' does not read as the tellings of step '{step}': it is not there, and the step's record names {bytes} byte(s) of it; nothing was changed, and a telling is never guessed at")]
    [InlineData("cut", "'{told}' does not read as the tellings of step '{step}': it does not hold the {bytes} byte(s) the step's record names; nothing was changed, and a telling is never guessed at")]
    [InlineData("miscounted", "'{told}' does not read as the tellings of step '{step}': it holds 1 line(s), and the step's record names 2; nothing was changed, and a telling is never guessed at")]
    [InlineData("unfolding", "'{told}' does not read as the tellings of step '{step}': line 1: it takes out a telling of '{update}' that reached the step by a prompt, and none stands; nothing was changed, and a telling is never guessed at")]
    [InlineData("null", "'{told}' does not read as the tellings of step '{step}': line 1: it holds null; nothing was changed, and a telling is never guessed at")]
    [InlineData("changing", "'{told}' does not read as the tellings of step '{step}': line 2: it both adds a telling and takes one out; nothing was changed, and a telling is never guessed at")]
    [InlineData("addingBlank", "'{told}' does not read as the tellings of step '{step}': line 1: it names no way the telling reached the step; nothing was changed, and a telling is never guessed at")]
    [InlineData("addingNoWay", "'{told}' does not read as the tellings of step '{step}': line 1: it adds a telling that reached the step no way; nothing was changed, and a telling is never guessed at")]
    [InlineData("takingOutBlank", "'{told}' does not read as the tellings of step '{step}': line 1: it takes out a telling that reached the step no way; nothing was changed, and a telling is never guessed at")]
    [InlineData("none", "'{record}' is a step's own record, and does not read as one: its log of tellings: it names 0 line(s) ending at byte 0, and a step told anything holds one at least. Nothing was changed: a record is never guessed at.")]
    public async Task AStepsLogOfTellingsThatHoldsNotWhatItsRecordNames_RefusesTheResume_BeforeAnythingIsWritten(string spoilt, string said)
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, told, recordFile) = await WatcherToldByAMessageAsync(temp, definition);
        var record = harness.OrchestrationStore.ReadStepRecord(recordFile)!;
        var kept = record.ToldKept!;
        var line = harness.OrchestrationStore.ReadStepTold(layout, record, KeysOf(harness, layout)).Lines.Single();

        switch (spoilt)
        {
            case "removed":
                File.Delete(told);
                break;
            case "cut":
                File.WriteAllBytes(told, File.ReadAllBytes(told)[..^1]);
                break;
            case "miscounted":
                harness.OrchestrationStore.WriteStepRecord(recordFile, record with { ToldKept = kept with { Lines = 2 } });
                break;
            case "unfolding":
                LogOf(line with { How = null, Was = FlowStepTold.InAPrompt });
                break;
            case "null":
                LogOf([null]);
                break;
            case "changing":
                LogOf(line, line with { How = FlowStepTold.InAPrompt, Was = FlowStepTold.ByMessage });
                break;
            case "addingBlank":
                LogOf(line with { How = " " });
                break;
            case "addingNoWay":
                LogOf(line with { How = null });
                break;
            case "takingOutBlank":
                LogOf(line with { How = null, Was = " " });
                break;
            default:
                var node = JsonNode.Parse(File.ReadAllText(recordFile))!.AsObject();
                node["toldKept"] = new JsonObject { ["lines"] = 0, ["bytes"] = 0 };
                File.WriteAllText(recordFile, node.ToJsonString());
                break;
        }

        var files = Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => (file, File.ReadAllText(file))).ToList();

        var refused = Assert.Throws<HarnessException>(() => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            said.Replace("{told}", told, StringComparison.Ordinal)
                .Replace("{record}", recordFile, StringComparison.Ordinal)
                .Replace("{step}", "planning.watch", StringComparison.Ordinal)
                .Replace("{update}", line.Update, StringComparison.Ordinal)
                .Replace("{bytes}", kept.Bytes.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
            refused.Message);
        Assert.Equal(files, Directory.EnumerateFiles(temp.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => (file, File.ReadAllText(file))));

        // The log made of the lines in the place of what it held, and the record naming it whole.
        void LogOf(params FlowStepToldLine?[] lines)
        {
            File.WriteAllText(told, string.Concat(lines.Select(one => JsonSerializer.Serialize(one, JsonStateFile.LineOptions) + "\n")));
            harness.OrchestrationStore.WriteStepRecord(recordFile, record with { ToldKept = new FlowStepToldKept(lines.Length, new FileInfo(told).Length) });
        }
    }

    /// <summary>
    /// A run whose watcher took the message an update told it by, and ended done, stopped with the step beside it in flight:
    /// the run, the watcher's log of tellings, and its own record beside it.
    /// </summary>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, string Told, string RecordFile)> WatcherToldByAMessageAsync(TempDirectory temp, WorkflowDefinition definition)
    {
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = WatcherRunner(runner, plan, (run, cancellationToken) => watch.Hand(), (run, cancellationToken) => never.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            // The watcher's agent takes the message and the watcher ends done; the run is stopped with the other in flight.
            Assert.True(runner.Tellings["planning.watch"]!.Messages.TryTake(out _), "the message was not posted");
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await UntilStepAsync(harness, layout, "planning.watch", nameof(FlowInstanceState.Done));
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }

        var told = Directory.EnumerateFiles(temp.Path, OrchestratorLayout.StepToldFileName, SearchOption.AllDirectories).Single();
        return (harness, layout, told, Path.Combine(Path.GetDirectoryName(told)!, OrchestratorLayout.StepRecordFileName));
    }

    /// <summary>Scripts <paramref name="runner"/> for the flow whose update tells the watcher: the planner waits on <paramref name="plan"/>; the watcher and the step beside it run as given.</summary>
    private static FakeRunner WatcherRunner(FakeRunner runner, StepStarts.Gate<FlowStepResult> plan, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> watching, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> besides) => runner
        .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
        .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
            new JsonArray(Told("planning.watch", "the watcher reads this")),
            Item("one"))))
        .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["ok"] = true,
            ["problems"] = new JsonArray(),
            ["items"] = UnionOf(run),
        }))
        .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["ok"] = true,
            ["problems"] = new JsonArray(),
            ["items"] = UnionOf(run),
        }))
        .OnAsync("watch", watching)
        .OnAsync("beside", besides);

    /// <summary>
    /// The updates an attempt's run never took are named by the ids their messages were posted under, whatever order they
    /// were taken and given back in: the first of two taken and given back unsaid while the second reached the agent is the
    /// one untold, never the last posted. Red where what was never taken is matched to its update by how many there were
    /// (FlowTelling.Untold, AgentMessages.Untaken).
    /// </summary>
    [Fact]
    public void TheUpdatesARunNeverTook_AreNamedByTheirMessagesIds_NeverByHowMany()
    {
        var telling = new FlowTelling(1, TimeSpan.FromSeconds(30));

        Assert.True(telling.Post(1, "update-1", "The plan changed: first."));
        Assert.True(telling.Post(1, "update-2", "The plan changed: second."));
        Assert.False(telling.Post(2, "update-3", "The plan changed: for another attempt."));
        Assert.True(telling.Messages.TryTake(out var first));
        Assert.True(telling.Messages.TryTake(out var second));
        Assert.Equal(("update-1", "update-2"), (first.Id, second.Id));

        telling.Messages.GiveBack([first]);
        telling.Messages.Close();
        Assert.Equal([new DssHarness.Core.Agents.AgentMessage("The plan changed: first.", "update-1")], telling.Messages.Untaken);

        Assert.Equal(["update-1"], telling.Untold());

        // Two updates, the first taken and the second never: the second is the one untold.
        var next = new FlowTelling(2, TimeSpan.FromSeconds(30));
        Assert.True(next.Post(2, "update-4", "The plan changed: fourth."));
        Assert.True(next.Post(2, "update-5", "The plan changed: fifth."));
        Assert.True(next.Messages.TryTake(out var taken));
        Assert.Equal("update-4", taken.Id);
        next.Messages.Close();
        Assert.Equal([new DssHarness.Core.Agents.AgentMessage("The plan changed: fifth.", "update-5")], next.Messages.Untaken);

        Assert.Equal(["update-5"], next.Untold());
    }

    /// <summary>
    /// A told piece whose message the step's run never took - posted after its agent's last look, handed back as its end
    /// was decided (<c>AgentMessages.Close</c>) - is recorded as told in its prompt once the attempt answers, never by a
    /// message: the update's entry says so, and the step's own record holds no message of it, so the attempt that next
    /// reads it in its prompt records that. Red where the engine leaves the message recorded as told
    /// (FlowCoordinator.UntakenBy).
    /// </summary>
    [Fact]
    public async Task AToldPieceWhoseMessageTheRunNeverTook_IsRecordedAsToldInItsPrompt()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The watcher's run ends without its agent ever taking the message: its end hands it back, as a runner's does.
            var telling = runner.Tellings["planning.watch"]!;
            telling.Messages.Close();
            _ = Assert.Single(telling.Messages.Untaken);
            Assert.Equal([told.Id], telling.Untold());

            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.Ends(session);

            // Told in its prompt, as a step whose conversation had ended is: the entry's way, and no message on the step's record.
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Empty(update.NotDelivered ?? []);
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch"));

            var driven = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == driven.Status, $"{driven.Status}: {driven.Summary}");
        }
    }

    /// <summary>
    /// A told piece posted to a reason step whose runner then refuses before any agent runs - so no run ever closes the
    /// attempt's messages - is recorded as told in its prompt as that answer is read, never by a message: the engine closes
    /// the attempt's messages itself before it records what they hold untaken. Red where the answer's reading records
    /// only what a run closed (FlowCoordinator.UntoldBy through UntellTheAttempt).
    /// </summary>
    [Fact]
    public async Task AToldPiecePostedAsItsRunnerRefusesBeforeItsAgent_IsRecordedAsToldInItsPrompt()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The watcher's runner refuses before its agent: nothing closed its messages, and the message still waits.
            var telling = runner.Tellings["planning.watch"]!;
            watch.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "the prompt cannot be read"));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.False(telling.Messages.Post("too late"));
            Assert.Equal([told.Id], telling.Untold());
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch") ?? [], one => one.How == FlowStepTold.ByMessage);
        }
    }

    /// <summary>
    /// A told piece whose message the step's run never took, its step's log of tellings removed under the session before
    /// the attempt answers: the write of the step's record the untaken message changes is refused (13), and the update's
    /// entry still says the step was told by a message - the step's record is written before the entry, so nothing of the
    /// change is written where its log refuses it. Red where the update's entry is written before the step's record
    /// (FlowCoordinator.UntakenBy).
    /// </summary>
    [Fact]
    public async Task AToldPieceWhoseMessageTheRunNeverTook_ItsStepsLogRemoved_LeavesTheUpdatesEntryAsItWas()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken))
            .On("beside", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The watcher's log of tellings removed under the session; its run ends without its agent taking the message.
            File.Delete(Directory.EnumerateFiles(temp.Path, OrchestratorLayout.StepToldFileName, SearchOption.AllDirectories).Single());
            var telling = runner.Tellings["planning.watch"]!;
            telling.Messages.Close();
            Assert.Equal([told.Id], telling.Untold());
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            var ended = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.Ends(session));

            Assert.Equal(HarnessExit.Refused, ended.ExitCode);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], UpdatesOf(harness, layout).Updates.Single().Told!.Select(one => (one.Who, one.How)));
        }
    }

    /// <summary>
    /// A told piece posted to a reason step whose attempt answers before its runner is asked - a read at its start that
    /// fails, its prompt file named by an input the run has not - is recorded as told in its prompt: that answer carries
    /// the attempt's telling, so its messages are closed as it is read and what waits untaken is recorded. The update is
    /// placed while the answer is held (<c>FlowCoordinator.EarlyAnswerHeld</c>), never by a wait on the clock. Red where
    /// such an answer carries no telling (<c>FlowCoordinator.EarlyAnswerAsync</c>).
    /// </summary>
    [Fact]
    public async Task AToldPiecePostedAsItsAttemptAnswersBeforeItsRunnerIsAsked_IsRecordedAsToldInItsPrompt()
    {
        using var temp = new TempDirectory();
        var watching = Flow.Replace("        ask: true\n        prompt: watch.md\n", "        ask: true\n        prompt: 'watch-{input.missing}.md'\n", StringComparison.Ordinal);
        Assert.NotEqual(Flow, watching);
        var definition = Parse(watching);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var answering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var held = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                new JumpingClock(),
                inputs: new Dictionary<string, string> { ["request"] = "build the tool" },
                records: records,
                workflowFile: (_, _) => "Do the work.",
                updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout),
                earlyAnswerHeld: instance =>
                {
                    if (!string.Equals(instance.Spelling, "planning.watch", StringComparison.Ordinal))
                    {
                        return Task.CompletedTask;
                    }

                    answering.TrySetResult();
                    return held.Hand();
                });

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            // The plan ends: the watcher's prompt file names an input the run has not, and its answer waits on the hold
            // while the update is planned and placed - its message posted into the attempt that answered.
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await answering.Task.WaitAsync(Bound, Token);
            await runner.StartedAsync("planning.beside");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            held.TrySetResult();
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.DoesNotContain("planning.watch", runner.Started);
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch"));
        }
    }

    /// <summary>
    /// An attempt whose prompt would hold a plan update, and that answers before its prompt is built - its prompt file
    /// named by an input the run has not - records no telling: no prompt was ever sent, so the step's record says nothing
    /// was told it in one. The update is placed while the first attempt's answer is held (<c>FlowCoordinator.EarlyAnswerHeld</c>),
    /// and a person's retry begins the second after it. Red where an attempt's start records what its prompt reads before
    /// the prompt is built (<c>FlowCoordinator</c>'s AskRunner).
    /// </summary>
    [Fact]
    public async Task AnAttemptThatAnswersBeforeItsPromptIsBuilt_RecordsNoTellingInAPrompt()
    {
        using var temp = new TempDirectory();
        var watching = Flow.Replace("        ask: true\n        prompt: watch.md\n", "        ask: true\n        onFailure: pause\n        prompt: 'watch-{input.missing}.md'\n", StringComparison.Ordinal);
        Assert.NotEqual(Flow, watching);
        var definition = Parse(watching);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var answering = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answered = 0;

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var held = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                new JumpingClock(),
                inputs: new Dictionary<string, string> { ["request"] = "build the tool" },
                records: records,
                workflowFile: (_, _) => "Do the work.",
                updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout),
                earlyAnswerHeld: instance =>
                {
                    if (!string.Equals(instance.Spelling, "planning.watch", StringComparison.Ordinal) || ++answered > 1)
                    {
                        return Task.CompletedTask;
                    }

                    answering.TrySetResult();
                    return held.Hand();
                });

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            // The plan ends: the watcher's first answer waits on the hold while the update is planned and placed.
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await answering.Task.WaitAsync(Bound, Token);
            await runner.StartedAsync("planning.beside");
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            held.TrySetResult();
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch"));

            // A person's retry begins the second attempt, whose prompt would read the update: it answers before its prompt
            // is built, as the first did.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            Assert.Equal(2, answered);
            Assert.DoesNotContain("planning.watch", runner.Started);
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch"));
        }
    }

    /// <summary>
    /// A told piece whose message waits untaken when the run is stopped, or paused in order, is recorded as told in its
    /// prompt as the engine stops the step's work, though its runner never ends within the drain and never answers: the
    /// engine closes the attempt's messages where it stops its work - a stop, the handoff a pause asks - so a run being
    /// stopped takes none, and records what they hand back of that attempt's own telling at once. Red where only an answer
    /// read records it (FlowCoordinator.Untell in StopWork and AskTheHandoff).
    /// </summary>
    /// <param name="paused">Whether the run is paused in order, its agent asked for a handoff; else it is stopped.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AToldPieceWaitingAsTheRunIsStopped_IsRecordedAsToldInItsPrompt_ThoughItsRunnerNeverEnds(bool paused)
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand())
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The run is stopped, or paused, with the message still waiting, and the watcher's runner hears no stop.
            if (paused)
            {
                coordinator.RequestPause("command");
            }
            else
            {
                coordinator.RequestStop();
            }

            _ = await coordinator.Ends(session);

            var telling = runner.Tellings["planning.watch"]!;
            Assert.True(telling.Messages.Ended.IsCompleted);
            Assert.False(telling.Messages.Post("too late"));
            Assert.Equal([told.Id], telling.Untold());

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch"));
            Assert.Equal(nameof(FlowInstanceState.Stopped), steps["planning.watch"].State);
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }
    }

    /// <summary>
    /// A told piece whose message the step's run took and gives back as its handoff turn runs - after the pause closed the
    /// attempt's messages - is recorded as told in its prompt as the turn is over, though its runner never ends: the engine
    /// waits for that runner no longer, and records what it gave back by then. Red where the end of a handoff turn whose
    /// runner goes on records nothing (FlowCoordinator.AfterTheHandoffTurn, Untell).
    /// </summary>
    [Fact]
    public async Task AToldPieceGivenBackAsItsHandoffTurnRuns_IsRecordedAsToldInItsPrompt_ThoughItsRunnerNeverEnds()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        DssHarness.Core.Agents.AgentMessage? taken = null;

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand())
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        // The watcher's launch gives back what it took as its handoff turn runs: the pause closed its messages before.
        runner.Handing = run =>
        {
            if (run.Spelling == "planning.watch" && taken is { } took)
            {
                Assert.True(run.Telling!.Messages.Ended.IsCompleted);
                run.Telling.Messages.GiveBack([took]);
            }
        };

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The watcher's launch takes the message, and never gives it to its agent; the run is paused in order.
            var telling = runner.Tellings["planning.watch"]!;
            Assert.True(telling.Messages.TryTake(out var took));
            taken = took;
            coordinator.RequestPause("command");
            _ = await coordinator.Ends(session);

            Assert.Equal([told.Id], telling.Untold());
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch"));
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }
    }

    /// <summary>
    /// A told piece whose message the step's run took and never gave its agent is recorded as told in its prompt however
    /// late its launch gives it back as the run is stopped: at its stop, on the stop's own thread, before the engine closes
    /// the attempt's messages; after that close and before the drain's bound passes, its runner never answering; or after
    /// the drain, its runner answering in the next session. Red where the engine records only what the close finds - not
    /// again as it stops waiting for the runner (FlowCoordinator's drain wake, Untell) nor as it reads an outlived runner's
    /// answer (FlowCoordinator.TakeMessage, UntoldBy).
    /// </summary>
    /// <param name="givenBack">When the launch gives the message back: "atTheStop", "afterTheClose" or "outlived".</param>
    [Theory]
    [InlineData("atTheStop")]
    [InlineData("afterTheClose")]
    [InlineData("outlived")]
    public async Task AToldPieceTakenAndGivenBackAsTheRunIsStopped_IsRecordedAsToldInItsPrompt_HoweverLateItsRunnerAnswers(string givenBack)
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new TimerClock([DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain]);
        DssHarness.Core.Agents.AgentMessage? taken = null;

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", async (run, cancellationToken) =>
            {
                // A launch that gives back what it took as its stop is raised, on the stop's own thread, as Claude Code's does.
                using var stopped = cancellationToken.Register(() =>
                {
                    if (givenBack == "atTheStop" && taken is { } took)
                    {
                        run.Telling!.Messages.GiveBack([took]);
                    }
                });

                return await watch.Hand().ConfigureAwait(false);
            })
            .OnAsync("beside", (run, cancellationToken) => beside.Hand());

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The watcher's launch takes the message, and never gives it to its agent.
            var telling = runner.Tellings["planning.watch"]!;
            Assert.True(telling.Messages.TryTake(out var took));
            taken = took;

            // Stopped, both runners going on: the close of the attempt's messages comes first, then each drain's bound.
            coordinator.RequestStop();
            await telling.Messages.Ended.WaitAsync(Bound, Token);

            if (givenBack == "afterTheClose")
            {
                telling.Messages.GiveBack([took]);
            }

            await clock.WaitingAsync(2).WaitAsync(Bound, Token);
            await clock.AdvanceAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            _ = await coordinator.Ends(session);

            if (givenBack == "outlived")
            {
                // Given back after the drain, and answered after the session: the next session reads the answer.
                telling.Messages.GiveBack([took]);
                watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                _ = await coordinator.EndsAsync(Token);
            }

            Assert.Equal([told.Id], telling.Untold());
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch") ?? [], one => one.How == FlowStepTold.ByMessage);
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }
    }

    /// <summary>
    /// A told piece whose message the step's run took and gives back only after the drain's bound - the attempt past its
    /// time limit, its runner going on, failed and retried by a person's answer: the later attempt waits on the claim the
    /// outlived runner keeps on the agent's tree, and begins only once that runner answers. Its answer takes the step's
    /// telling by the message out; the later attempt's prompt then reads the piece and records that it held it, and the
    /// update's entry says the step was told in its prompt. Red where a later attempt begins under a runner that outlived
    /// its attempt (FlowCoordinator.KeepInRoom, FlowInstance.Lingering) - its prompt then built while the message stood,
    /// passing the update by, and the answer that takes the message out leaves the step told no way - and where the walk
    /// that weighed the later attempt, put in its queue as the session began, is told by no record before the loop waits
    /// on that runner (FlowCoordinator.WaitNextAsync): its record would say all that while that no walk weighed it.
    /// </summary>
    [Fact]
    public async Task AToldPieceGivenBackByARunnerThatOutlivedItsAttempt_IsRecordedInTheLaterAttemptsPrompt_WhichWaitsForThatRunner()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow.Replace("        ask: true\n", "        ask: true\n        timeoutMinutes: 1\n        onFailure: pause\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var second = new TaskCompletionSource<FlowTelling>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new TimerClock([TimeSpan.FromMinutes(1), DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain]);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var first = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", async (run, cancellationToken) =>
            {
                // The first attempt's runner hears no stop and goes on; the second runs until the run is stopped.
                if (run.Attempt == 1)
                {
                    return await first.Hand().ConfigureAwait(false);
                }

                second.TrySetResult(run.Telling!);
                await new StepStarts.Gate(runner.Starts).Hand(cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("beside", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");

            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            // The watcher's first launch takes the message, and never gives it to its agent.
            var telling = runner.Tellings["planning.watch"]!;
            Assert.True(telling.Messages.TryTake(out var took));

            // Past its time limit: the attempt's messages are closed, holding nothing untaken; past the drain's bound, its
            // runner still going, the step fails and asks.
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            await clock.AdvanceAsync(TimeSpan.FromMinutes(1));
            await telling.Messages.Ended.WaitAsync(Bound, Token);
            Assert.Empty(telling.Untold());
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            await clock.AdvanceAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

            // A person's retry makes the second attempt, which waits on the claim the first's runner keeps: nothing of it
            // begins, and the step's record still says the message.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out _));
            session = coordinator.RunAsync(Token);
            await UntilAsync(() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.watch") is { State: nameof(FlowInstanceState.NotStarted), WaitsOn: ["a claim"] }, "the second attempt never waited on the first runner's claim");

            Assert.False(second.Task.IsCompleted);
            Assert.Equal([(told.Id, FlowStepTold.ByMessage)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));

            // The first launch gives the message back, and its runner answers: the second attempt begins, its prompt reading
            // the piece.
            telling.Messages.GiveBack([took]);
            first.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var again = await second.Task.WaitAsync(Bound, Token);

            Assert.Equal(2, again.Attempt);
            Assert.Contains("the watcher reads this", runner.PlanTolds["planning.watch"], StringComparison.Ordinal);

            // Its runner says the prompt was given as its run ends, which the stop ends.
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);

            Assert.Equal([told.Id], telling.Untold());
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", FlowUpdateTold.InItsPrompt)], update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Equal([(told.Id, FlowStepTold.InAPrompt)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
        }
    }

    /// <summary>
    /// A retry that waits on the claim a runner that outlived the attempt before it keeps, left never run by a failure's
    /// <c>stop</c> and drawn again by the session of the same engine that goes on, still waits on that claim: the visit
    /// drawn in its place takes what the outlived runner holds, and the room keeps it across the redraw, so the retry
    /// begins only once that runner answers - its answer, which comes for the visit taken back, read for the one drawn in
    /// its place. Red where a visit drawn again takes none of what a runner that outlived its attempt holds, or the redraw
    /// takes that runner's claims out of the room (FlowInstance.TakeTheAttemptsOf, FlowCoordinator.RedrawWhatTheStopLeft).
    /// </summary>
    [Fact]
    public async Task ARetryWaitingOnAnOutlivedRunnersClaim_DrawnAgainAfterAStop_StillWaitsForThatRunner()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow
            .Replace("        ask: true\n", "        ask: true\n        timeoutMinutes: 1\n        onFailure: pause\n", StringComparison.Ordinal)
            .Replace(
                "  - name: rounds\n",
                "      - name: gate\n        type: pause\n        question: 'break?'\n        options: [go]\n        dependsOn: [plan]\n"
                    + "      - name: breaker\n        type: orient\n        dependsOn: [gate]\n        onFailure: stop\n"
                    + "  - name: rounds\n",
                StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var second = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new TimerClock([TimeSpan.FromMinutes(1), DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain]);
        var breaks = 0;

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var first = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", async (run, cancellationToken) =>
            {
                // The first attempt's runner hears no stop and goes on; a later one runs until the run is stopped.
                if (run.Attempt == 1)
                {
                    return await first.Hand().ConfigureAwait(false);
                }

                second.TrySetResult(run.Attempt);
                await new StepStarts.Gate(runner.Starts).Hand(cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("beside", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("breaker", _ => Interlocked.Increment(ref breaks) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "the breaker breaks once")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The watcher's first attempt passes its time limit and the drain's bound, its runner going on: it fails and asks.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            await clock.AdvanceAsync(TimeSpan.FromMinutes(1));
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            await clock.AdvanceAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

            // A person's retry makes the second attempt, which waits on the claim the first's runner keeps; the gate
            // answered meanwhile, the breaker fails and its stop ends the run, the second attempt never run.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "retry", null, out _));
            session = coordinator.RunAsync(Token);
            await UntilAsync(() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.watch") is { State: nameof(FlowInstanceState.NotStarted), WaitsOn: ["a claim"] }, "the second attempt never waited on the first runner's claim");

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync(coordinator.OpenQuestions.Single(question => question.Kind == "pause").Id, "go")));
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
            Assert.Equal(nameof(FlowInstanceState.NotRun), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.watch").State);

            // The same engine goes on: the breaker runs again, and the watcher is drawn again as its second attempt, which
            // still waits on the claim the first's runner keeps.
            session = coordinator.RunAsync(Token);
            await UntilAsync(() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.watch") is { State: nameof(FlowInstanceState.NotStarted), WaitsOn: ["a claim"] }, "the watcher drawn again never waited on the first runner's claim");
            Assert.False(second.Task.IsCompleted);

            // The first runner answers: the claim is given back, and the second attempt begins.
            first.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(2, await second.Task.WaitAsync(Bound, Token));
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }
    }

    /// <summary>
    /// A told piece to a reason step that waits on a question of its own is given with the answer: the attempt the
    /// answer begins carries the same text, as the part of its own its first message holds, and the update's record
    /// and the step's own say it that way.
    /// </summary>
    [Fact]
    public async Task AToldPieceToAStepWaitingOnAQuestion_IsGivenWithTheAnswer()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this too")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("watch", run => run.Answers.Count == 0
                ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", "planning.watch", "the watcher asked", ["go", "stop"]))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the watcher's own question, which the run pauses on: the planning scope has begun, and the amendment
            // is taken while the watcher waits on it.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var paused = await DriveAsync(coordinator, held: "ask");
            var waiting = coordinator.OpenQuestions.Single(asked => asked.Kind == "ask");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("tell the waiting watcher", "amend-orchestrator-request", out var problem), problem ?? "taken");

            // The next session plans the update whole - the watcher still waiting on its question, nothing else to
            // hold - and once it is done the answer begins the attempt that carries the telling.
            _ = await DriveAsync(coordinator, held: "ask");
            var update = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", "the change of 'planning.watch'", "with the answer")],
                update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Empty(update.NotDelivered ?? []);

            // The answer begins the attempt that carries the same text in the part of its own, and the step's own
            // record says it that way.
            Assert.True(coordinator.TryAnswer(waiting.Id, "go", null, out _));
            var driven = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == driven.Status, $"{driven.Status}: {driven.Summary}");

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal([("u1", "the answer")], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.watch")!.Select(one => (one.Update, one.How)));
            Assert.Equal(
                """
                The plan this work follows was updated before this work began.
                What changed it: the request was amended on 2026-09-30 16:32:14: "tell the waiting watcher"
                For your work (planning.watch):
                - What changed: the watcher reads this too
                - Keep: what stays
                - Undo: what is taken back
                - Do instead: what is done instead
                """,
                runner.PlanTolds["planning.watch"]);
        }
    }

    /// <summary>
    /// The work of telling as many waiting steps as an update has told pieces, one for each, follows their number: what a
    /// step is told is found by the ids of its work, never by asking every told piece whether it names it. Each step
    /// counted (<see cref="LinearWork.HoldsMadeAsync"/>), each operation of an ordered set once, never a clock, from the
    /// moment every step waits on a question of its own.
    /// </summary>
    [Fact]
    public async Task AsManyToldPiecesAsStepsThatWait_AreEachToldTheStepTheyName_InWorkLinearInBoth()
    {
        var made = new List<(TempDirectory Temp, HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records, int Steps)>();

        static string Waiter(int at) => $"w{at.ToString("00", System.Globalization.CultureInfo.InvariantCulture)}";

        try
        {
            _ = await LinearWork.HoldsMadeAsync(
                async steps =>
                {
                    var waiters = Enumerable.Range(10, steps).Select(Waiter).ToList();
                    var temp = new TempDirectory();
                    var definition = Parse(Flow.Replace(
                        "\n  - name: rounds\n",
                        string.Concat(waiters.Select(waiter => $"\n      - name: {waiter}\n        type: reason\n        agent: watcher\n        ask: true\n        prompt: watch.md\n        outputs: out.json\n        dependsOn: [plan]")) + "\n  - name: rounds\n",
                        StringComparison.Ordinal));
                    var (harness, layout, records) = Records("r1", temp.Path, definition);
                    made.Add((temp, harness, layout, records, steps));
                    var runner = new FakeRunner()
                        .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
                        .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                            new JsonArray([.. waiters.Select(waiter => (JsonNode?)Told($"planning.{waiter}", $"{waiter} reads this"))]),
                            Item("one"))))
                        .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                        {
                            ["ok"] = true,
                            ["problems"] = new JsonArray(),
                            ["items"] = UnionOf(run),
                        }));

                    foreach (var waiter in waiters)
                    {
                        _ = runner.On(waiter, run => run.Answers.Count == 0
                            ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", $"planning.{waiter}", "it asked", ["go", "stop"]))
                            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
                    }

                    var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
                    _ = await coordinator.EndsAsync(Token);
                    Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                    _ = await DriveAsync(coordinator, held: "ask");
                    Assert.Equal(steps, coordinator.OpenQuestions.Count(asked => asked.Kind == "ask"));
                    Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("tell each that waits", "amend-orchestrator-request", out var problem), problem ?? "taken");

                    return async () => _ = await DriveAsync(coordinator, held: "ask");
                },
                size: 12,
                operations: true);

            foreach (var (_, harness, layout, _, steps) in made)
            {
                var update = UpdatesOf(harness, layout).Updates.Single();
                Assert.Equal(
                    Enumerable.Range(10, steps).Select(Waiter).Select(waiter => ($"planning.{waiter}", $"the change of 'planning.{waiter}'", "with the answer")),
                    update.Told!.Select(one => (one.Who, one.What, one.How)).Order());
                Assert.Empty(update.NotDelivered ?? []);
            }
        }
        finally
        {
            foreach (var (temp, _, _, records, _) in made)
            {
                records.Dispose();
                temp.Dispose();
            }
        }
    }

    /// <summary>
    /// A step that starts later in a scope a told piece names reads the same text in a part of its own prompt; a step
    /// of an instance a piece placed is told by its own prompt's <c>{piece.*}</c> and has no such part.
    /// </summary>
    [Fact]
    public async Task AStepThatStartsLaterInAScopeAToldPieceNames_ReadsItInItsOwnPromptPart()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning", "whoever works in the planning block reads this"), Piece("added", Item("two"), "the parser is a second work item")),
                Item("one"),
                Item("two"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment is handed to the session that holds the plan, and its release wakes the run: the watcher
            // starts beside the raised planning step, in the scope the update's piece names.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the planning scope")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");

            var update = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", "the change of 'planning'", "by a message into its conversation")],
                update.Told!.Select(one => (one.Who, one.What, one.How)));

            // The watcher ends and the one that starts after it, in the named scope, reads the telling in the part of
            // its own prompt; the run goes on over both items to done, and the carrier of the added piece - whose work
            // is in no scope the telling names - reads no such part.
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.Ends(session);

            Assert.True(FlowRunStatus.Done == (await DriveAsync(coordinator)).Status);
            Assert.Equal(
                """
                The plan this work follows was updated before this work began.
                What changed it: the request was amended on 2026-09-30 16:32:14: "tell the planning scope"
                For your work (planning):
                - What changed: whoever works in the planning block reads this
                - Keep: what stays
                - Undo: what is taken back
                - Do instead: what is done instead
                """,
                runner.PlanTolds["planning.beside"]);
            Assert.Null(runner.PlanTolds["rounds.items[1].build"]);
        }
    }

    /// <summary>
    /// Every told piece of one update that names a step's work - its own instance or a block around it, two of them naming the
    /// same block - reaches it in one message, in the order the planner placed them, and is recorded so, none said not
    /// delivered; and a step that starts later reads, in that order, each piece that names its own work alone. Red where one
    /// piece alone is kept for each work named, or where the pieces are told by the work they name, never as placed
    /// (FlowUpdatePieces.ToldTo, ToldNames.ReadBy).
    /// </summary>
    [Fact]
    public async Task SeveralToldPiecesOfOneUpdate_ReachAStepInTheOrderPlaced_EachOfThem()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning", "the first of the block"), Told("planning.watch", "the watcher's own"), Told("planning", "the second of the block")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell them all")));
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");

            var update = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal(
                [("planning.watch", "the change of 'planning'; the change of 'planning.watch'; the change of 'planning'", FlowUpdateTold.ByMessage)],
                update.Told!.Select(one => (one.Who, one.What, one.How)));
            Assert.Empty(update.NotDelivered ?? []);
            Assert.True(runner.Tellings["planning.watch"]!.Messages.TryTake(out var message));
            Assert.Equal(["For your work (planning):", "- What changed: the first of the block", "For your work (planning.watch):", "- What changed: the watcher's own", "For your work (planning):", "- What changed: the second of the block"], Changes(message.Text));

            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.Ends(session);
            Assert.Equal(["For your work (planning):", "- What changed: the first of the block", "For your work (planning):", "- What changed: the second of the block"], Changes(runner.PlanTolds["planning.beside"]!));
        }

        static IEnumerable<string> Changes(string text) => text.Split('\n').Where(line => line.StartsWith("For your work", StringComparison.Ordinal) || line.StartsWith("- What changed:", StringComparison.Ordinal));
    }

    /// <summary>
    /// An attempt whose prompt reads what two plan updates told its scope records each update once and writes its record
    /// once for both, as it starts: one change of the step's own (a step event whose state stays Running) however many
    /// updates its prompt reads, never one for each. Red where the record is written for each update read
    /// (the attempt's start in <c>FlowCoordinator</c>).
    /// </summary>
    [Fact]
    public async Task AnAttemptWhosePromptReadsTwoUpdates_WritesItsRecordOnceForBoth()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning", "whoever works in the planning block reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // Two updates tell the planning scope while the watcher works; the step after it has not started.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the planning scope")));
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the planning scope again")));
            await UntilAsync(() => UpdatesOf(harness, layout).Updates.Count(update => update.State == FlowUpdateStates.Done) == 2);

            // The watcher ends, and the step after it starts with both in its prompt.
            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await runner.StartedAsync("planning.beside");
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.Ends(session);
        }

        Assert.Equal([("u1", FlowStepTold.InAPrompt), ("u2", FlowStepTold.InAPrompt)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside")!.Select(one => (one.Update, one.How)));
        Assert.Single(SpeltRun.ReadEvents(layout).Events, written => written.Kind == FlowEvent.KindOf(FlowChangeKind.Step)
            && string.Equals(written.Instance, "planning.beside", StringComparison.Ordinal)
            && written.From == nameof(FlowInstanceState.Running)
            && written.To == nameof(FlowInstanceState.Running));
    }

    /// <summary>
    /// An attempt whose prompt would hold what a plan update told its scope, and whose runner refuses before any launch of
    /// its agent began - the configuration's providers no longer resolve - records no telling in a prompt: no prompt was
    /// ever sent, so the step's record says nothing was told it in one. Red where the attempt records what its prompt reads
    /// before its runner says a launch began on that prompt (FlowCoordinator's AskRunner, IFlowRunEvents.PlanToldTaken).
    /// </summary>
    [Fact]
    public async Task AnAttemptWhoseRunnerRefusesBeforeAnyLaunchOfItsAgent_RecordsNoTellingInAPrompt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = BesideAfterAnUpdate(
            FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "the configuration's agent providers do not resolve, and the step has no model to run on"),
            out var plan,
            out var watch)
            .BeforeItsLaunch("beside");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var session = await BesideStartedAsync(coordinator, runner, harness, layout, plan, watch);
            _ = await session.WaitAsync(Bound, Token);
        }

        Assert.NotNull(runner.PlanTolds["planning.beside"]);
        Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside"));
    }

    /// <summary>
    /// The record that a launch began on the prompt holding what plan updates told a step is written on the engine's loop:
    /// a write of it that fails ends the session with the file's failure, and is never the step's failure, read as what its
    /// runner raised. Red where the record is written on the runner's side of the attempt, inside the catch that reads what
    /// its runner raised (FlowCoordinator's AskRunner, ToldInItsPrompt).
    /// </summary>
    [Fact]
    public async Task ARecordOfAPromptsTellingsThatFailsToBeWritten_EndsTheSession_NeverTheStep()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var failure = new HarnessException(HarnessExit.FileFailed, "the step's record could not be written: the disk is full");
        var runner = BesideAfterAnUpdate(FlowStepResult.Ended(passed: true, HarnessExit.Success), out var plan, out var watch);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: new TellingsWriteFails(records, "planning.beside", failure), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var session = await BesideStartedAsync(coordinator, runner, harness, layout, plan, watch);
            var ended = await Assert.ThrowsAsync<HarnessException>(() => session.WaitAsync(Bound, Token));

            Assert.Equal((HarnessExit.FileFailed, failure.Message), (ended.ExitCode, ended.Message));
        }
    }

    /// <summary>
    /// What a step's prompt told it is recorded though a safe pause ended its attempt in order before its runner said so:
    /// the runner says it as its run ends, once the handoff turn is answered, when the step stands stopped, and the loop
    /// reads it once the pause is complete. Red where the loop takes it only of a step still running
    /// (FlowCoordinator.TakeMessage).
    /// </summary>
    [Fact]
    public async Task WhatAPromptTold_IsRecorded_ThoughASafePauseHandedTheStepOffBeforeItsRunnerSaidSo()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = BesideAfterAnUpdate(FlowStepResult.Ended(passed: true, HarnessExit.Success), out var plan, out var watch);
        _ = runner
            .OnAsync("beside", async (run, cancellationToken) =>
            {
                // The client ends the attempt itself, once its agent was asked for the handoff.
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off");
            });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var session = await BesideStartedAsync(coordinator, runner, harness, layout, plan, watch);

            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside"));
            coordinator.RequestPause("command");
            _ = await session.WaitAsync(Bound, Token);
        }

        Assert.Equal(nameof(FlowInstanceState.Stopped), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.beside").State);
        Assert.Equal([("u1", FlowStepTold.InAPrompt)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside")!.Select(one => (one.Update, one.How)));
    }

    /// <summary>
    /// What a step's prompt told it is recorded though the session's token ended it while a safe pause's handoff turn ran:
    /// the pause never completes, the loop reads nothing more, and what the runner said as its run ended is taken among what
    /// is left as the session ends. Red where what is left is taken only for what a step spent or the answer of an attempt
    /// handed off (FlowCoordinator.HandBackWhatIsLeft).
    /// </summary>
    [Fact]
    public async Task WhatAPromptTold_IsRecorded_ThoughTheSessionsTokenEndedItWhileItsHandoffTurnRan()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var runner = BesideAfterAnUpdate(FlowStepResult.Ended(passed: true, HarnessExit.Success), out var plan, out var watch);
        _ = runner
            .OnAsync("beside", async (run, cancellationToken) =>
            {
                // The client ends the attempt itself, once its agent was asked for the handoff.
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off");
            });
        runner.Handing = _ => ending.Cancel();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var session = await BesideStartedAsync(coordinator, runner, harness, layout, plan, watch, ending.Token);

            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside"));
            coordinator.RequestPause("command");
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        Assert.Equal(nameof(FlowInstanceState.Stopped), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.beside").State);
        Assert.Equal([("u1", FlowStepTold.InAPrompt)], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside")!.Select(one => (one.Update, one.How)));
    }

    /// <summary>
    /// Two steps told by a message are handed off by a safe pause the session's token ends, and the first's log of tellings
    /// is gone as the messages left are taken: its record is refused, raised beside the session's end, and the second's
    /// answer, the telling its run gave back and the turn it spent after are recorded all the same. Red where the first
    /// message that could not be recorded leaves every one after it unread (FlowCoordinator.HandBackWhatIsLeft).
    /// </summary>
    [Fact]
    public async Task AStepWhoseRecordIsRefusedAsTheSessionEnds_LosesNothingOfWhatAnotherStepAnsweredAndSpent()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var assumed = new DssHarness.Core.Agents.AgentAssumption("the order", "the watcher answers first", "nothing says otherwise");
        var taken = new Dictionary<string, DssHarness.Core.Agents.AgentMessage>(StringComparer.Ordinal);
        string? gone = null;

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watchHanded = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this"), Told("planning.beside", "the one beside it reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", async (run, cancellationToken) =>
            {
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off");
            })
            .OnAsync("beside", async (run, cancellationToken) =>
            {
                // Its answer is the later of the two: the first's is in the channel once its handoff is read.
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
                await watchHanded.Hand(cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off") with { Assumptions = [assumed] };
            });

        // Each launch gives back what it took only as its handoff is read: after the pause closed its messages, and before
        // its answer is. The log of the first's tellings goes, and the token ends the session with both answers unread.
        runner.Handing = run =>
        {
            run.Telling!.Messages.GiveBack([taken[run.Spelling]]);

            if (run.Spelling == "planning.watch")
            {
                var log = Directory.EnumerateFiles(temp.Path, OrchestratorLayout.StepToldFileName, SearchOption.AllDirectories)
                    .Single(file => Path.GetFileName(Path.GetDirectoryName(file))!.EndsWith(OrchestratorLayout.StepDirectoryName(run.Instance), StringComparison.Ordinal));
                var bytes = new FileInfo(log).Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
                gone = $"'{log}' does not read as the tellings of step '{run.Spelling}': it is not there, and the step's record names {bytes} byte(s) of it; nothing was changed, and a telling is never guessed at";
                File.Delete(log);
                watchHanded.TrySetResult();
                return;
            }

            run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
            ending.Cancel();
        };

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(ending.Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell them both")));
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");
            var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal([("planning.watch", FlowUpdateTold.ByMessage), ("planning.beside", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));

            foreach (var step in new[] { "planning.watch", "planning.beside" })
            {
                Assert.True(runner.Tellings[step]!.Messages.TryTake(out var took));
                taken[step] = took;
            }

            coordinator.RequestPause("command");
            var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));

            // The session's end and the one refusal, none after it: the first step's log, whose record names bytes of it.
            var each = KnownCauses.EachKept(raised).ToList();
            Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
            var refused = Assert.Single(each.OfType<HarnessException>());
            Assert.Equal((HarnessExit.Refused, gone), (refused.ExitCode, refused.Message));
        }

        // The second step's answer is kept, what its run gave back is taken out of its tellings, and its turn is charged.
        var beside = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.beside");
        Assert.Equal(nameof(FlowInstanceState.Stopped), beside.State);
        Assert.Equal([assumed], beside.Assumptions);
        Assert.Equal((100L, 0.125), (beside.Measure!.Spent.Tokens, beside.Measure.Spent.Dollars.Counted));
        Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside"));
        Assert.Equal(
            [("planning.watch", FlowUpdateTold.ByMessage), ("planning.beside", FlowUpdateTold.InItsPrompt)],
            UpdatesOf(harness, layout).Updates.Single().Told!.Select(one => (one.Who, one.How)));
    }

    /// <summary>
    /// The record of the telling an answer gives back meets a full disk as the session ends, and the answer it came with -
    /// what the attempt assumed and the tests it named - is kept and written all the same, the disk's failure raised beside
    /// the session's end, and the update's entry says the step is told in its prompt, as the step's own record and its log do;
    /// and where the answer's own record then meets a place it cannot see past, the one message's two failures are kept each by
    /// itself, the place among the places the way out met and the disk's failure after them - the entry put once the record is
    /// written again before the session's last, and left saying the message, as that record does, where the place stays. Red
    /// where the telling and the answer are one part, so a telling that could not be written loses the answer unsaid
    /// (FlowCoordinator.TakeMessage), where what one message met is kept as one, the full disk filed with the place
    /// (FlowCoordinator.KeepEachOnTheWayOut), and where the entry is dropped with the step's record, so it says a message
    /// for ever (FlowCoordinator.PutTheEntriesOwed) - where it is a place the telling's record could not see past as much as a
    /// full disk.
    /// </summary>
    /// <param name="first">What the telling's record meets: a full disk, or a place.</param>
    /// <param name="thenPlaces">How many writes of the record after it meet a place.</param>
    [Theory]
    [InlineData("full", 0)]
    [InlineData("full", 1)]
    [InlineData("full", int.MaxValue)]
    [InlineData("place", 0)]
    public async Task AnAnswerWhoseTellingMeetsAFullDiskAsTheSessionEnds_IsKeptAllTheSame(string first, int thenPlaces)
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var place = new UntoldPathException(temp.Combine("held", "x"), temp.Combine("held"), "is a directory this process may not look in");
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Exception met = first == "place" ? place : new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(
            new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.StepRecordFileName, OnceTakenOut, place, thenPlaces),
            OrchestratorLayout.StepRecordFileName,
            OnceTakenOut,
            met);

        using (var records = WriteFailsOnce.Records(files, harness, layout, definition))
        {
            Assert.Equal<Exception>(thenPlaces > 0 ? [place, met] : [met], await AnsweredAsTheSessionEndsAsync(harness, layout, definition, records));
        }

        var beside = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.beside");
        Assert.Equal(nameof(FlowInstanceState.Stopped), beside.State);
        Assert.Equal([Assumed], beside.Assumptions);
        Assert.Equal(
            thenPlaces == int.MaxValue ? (1, FlowStepTold.ByMessage, FlowUpdateTold.ByMessage) : (2, string.Empty, FlowUpdateTold.InItsPrompt),
            SaidOf("planning.beside", harness, layout, definition));
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal([Named], harness.OrchestrationStore.ReadAffectedTests(layout, FlowItems.Of(flow))!.Entries.Single().Named!);
    }

    /// <summary>
    /// An answer left unread as the session's token ends it, whose named tests meet a full disk, keeps what its attempt made
    /// all the same: its own record - the one a run taken up reads - says what it assumed and its measure closed, the disk's
    /// failure raised, and the tests it named are written again, with room, before the session's last record. Red where what
    /// the attempt made is kept only after the tests it named (FlowCoordinator.KeepTheAnswer), and where its own record is
    /// left unwritten with them (FlowCoordinator.Complete).
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseNamedTestsMeetAFullDiskAsTheSessionEnds_IsKeptOnItsOwnRecord()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.AffectedTestsFileName, Named.Unit, full))
        {
            Assert.Equal<Exception>([full], await AnsweredAsTheSessionEndsAsync(harness, layout, definition, records));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var beside = Assert.Single(taken.File.Steps, step => step.Is("planning.beside"));
        Assert.Equal([Assumed], beside.Assumptions);
        Assert.NotNull(beside.Measure!.Attempts!.Single().FinishedAt);
        Assert.Equal([Named], harness.OrchestrationStore.ReadAffectedTests(layout, FlowItems.Of(harness.OrchestrationStore.ReadFlow(layout)!))!.Entries.Single().Named!);
    }

    /// <summary>
    /// The tests an answer named that no write of the run's record of affected tests could hold - the one made again as the
    /// session ended met the full disk too - are said by the step's own record, and the resume keeps them in that record
    /// before anything reads it, once: the step's record says them no more, and a second resume changes nothing. Red where
    /// the step stands done and nothing says its tests, which a gate would run without (FlowRunRecords.KeepingOf,
    /// FlowResume.TakeUpTheKeeping).
    /// </summary>
    [Fact]
    public async Task TheTestsAnAnswerNamed_ThatNoWriteHeld_AreKeptAgainByTheResume_Once()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.AffectedTestsFileName, Named.Unit, full, times: int.MaxValue))
        {
            var met = await AnsweredAsTheSessionEndsAsync(harness, layout, definition, records);
            Assert.NotEmpty(met);
            Assert.All(met, each => Assert.Same(full, each));
        }

        Assert.Empty(Kept());
        Assert.Equal([Named], Assert.Single(Own().Keeping!).Named);

        for (var resume = 1; resume <= 2; resume++)
        {
            var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            Assert.Equal([Named], Assert.Single(taken.AffectedTests!).Named);
            Assert.Equal([Named], Assert.Single(Kept()).Named);
            Assert.Null(Own().Keeping);
        }

        IReadOnlyList<FlowAffectedTests> Kept()
            => harness.OrchestrationStore.ReadAffectedTests(layout, FlowItems.Of(harness.OrchestrationStore.ReadFlow(layout)!))!.Entries;

        FlowStepRecord Own()
            => Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
                .Select(file => harness.OrchestrationStore.ReadStepRecord(file)!)
                .Single(record => record is { Step: "beside", Assumptions: [_, ..] });
    }

    /// <summary>
    /// The newest write of a step's own record is the one that stands, however often it met a full disk: where the telling
    /// an answer gives back could not be written and the answer's own write after it was, that one is never written over by
    /// the older made again before the session's last record; and where both met it, the newer is the one made again. The
    /// run taken up reads what the attempt assumed and its telling taken out either way. Red where a whole write leaves what
    /// is owed standing, or a later failed write leaves the older owed in its place (FlowRunRecords.Keep).
    /// </summary>
    /// <param name="times">How many of the two writes meet the full disk.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AStepsRecordOwed_IsWrittenAgainAsItsNewestWriteHadIt_NeverOverOneMadeSince(int times)
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, OnceTakenOut, full, times))
        {
            Assert.Equal<Exception>([full], await AnsweredAsTheSessionEndsAsync(harness, layout, definition, records));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var beside = Assert.Single(taken.File.Steps, step => step.Is("planning.beside"));
        Assert.Equal([Assumed], beside.Assumptions);
        Assert.Equal(2, beside.ToldKept!.Lines);
        Assert.Equal([("planning.beside", FlowUpdateTold.InItsPrompt)], UpdatesOf(harness, layout).Updates.Single().Told!.Select(one => (one.Who, one.How)));
    }

    /// <summary>What the answer of <see cref="AnsweredAsTheSessionEndsAsync"/> assumed.</summary>
    private static readonly DssHarness.Core.Agents.AgentAssumption Assumed = new("the order", "the watcher answers first", "nothing says otherwise");

    /// <summary>The test the answer of <see cref="AnsweredAsTheSessionEndsAsync"/> named.</summary>
    private static readonly DssHarness.Core.Testing.Affected.AffectedNamed Named = new("The.Unit", DssHarness.Core.Testing.Affected.AffectedNamers.Check);

    /// <summary>
    /// Runs the flow to a session its token ends with one answer left unread, that of <c>planning.beside</c>, handed off by a
    /// safe pause: it assumed <see cref="Assumed"/>, named <see cref="Named"/>, and gave back the message a plan update told it.
    /// </summary>
    /// <returns>What the session raised beside its token's end, each by itself, in the order met.</returns>
    private static async Task<List<Exception>> AnsweredAsTheSessionEndsAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition, IFlowRecords records)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        DssHarness.Core.Agents.AgentMessage? taken = null;

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watchHanded = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.beside", "the one beside it reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", async (run, cancellationToken) =>
            {
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off");
            })
            .OnAsync("beside", async (run, cancellationToken) =>
            {
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
                await watchHanded.Hand(cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off") with { Assumptions = [Assumed], Named = [Named] };
            });

        // The launch gives back what it took only as its handoff is read: after the pause closed its messages, and before
        // its answer is - which the token leaves unread as the session ends.
        runner.Handing = run =>
        {
            if (run.Spelling == "planning.watch")
            {
                watchHanded.TrySetResult();
                return;
            }

            run.Telling!.Messages.GiveBack([taken!]);
            ending.Cancel();
        };

        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

        var session = coordinator.RunAsync(ending.Token);
        await runner.StartedAsync("planning.plan");
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the one beside")));
        plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
        await runner.StartedAsync("planning.watch");
        await runner.StartedAsync("planning.beside");
        var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
        Assert.Equal([("planning.beside", FlowUpdateTold.ByMessage)], told.Told!.Select(one => (one.Who, one.How)));
        Assert.True(runner.Tellings["planning.beside"]!.Messages.TryTake(out var took));
        taken = took;

        coordinator.RequestPause("command");
        var each = KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token))).ToList();

        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        return each[1..];
    }

    /// <summary>
    /// Each failure of the messages left as a session ends in order is kept by itself, in the order met: the record of one
    /// step's late turn meets a full disk and the record of another's a place it cannot see past, and the session raises both -
    /// the disk's failure, then the place beside it, the two together refused (13) with both said, where the disk's failure met
    /// with no place beside it is raised as it is, in its own code (16). Red where what the messages met is kept as one, which a
    /// place among it files with the places the way out met, so the session answers as ended in order and the full disk is
    /// only said after it (FlowCoordinator.HandBackWhatIsLeft, OnTheWayOut).
    /// </summary>
    /// <param name="beside">Whether the other step's record meets a place.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFullDiskBesideAPlaceMet_AsASessionEndsInOrder_IsRaisedWithIt_NeverFiledWithThePlace(bool beside)
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: one
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: two
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: ask
                type: pause
                question: 'go on?'
                options: [go]
                dependsOn: [one, two]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runs = new System.Collections.Concurrent.ConcurrentDictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var runner = new FakeRunner().Looking(run => runs[run.Spelling] = run);
        var full = new IOException("There is not enough space on the disk.");
        var place = new UntoldPathException(temp.Combine("held", "x"), temp.Combine("held"), "is a directory this process may not look in");
        Action? late = null;

        using (records)
        {
            var failures = new Dictionary<string, Exception>(StringComparer.Ordinal) { ["one"] = full };

            if (beside)
            {
                failures.Add("two", place);
            }

            var failing = new LateTurnsFail(records, failures);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: new PassEnds(failing, () => Interlocked.Exchange(ref late, null)?.Invoke()));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            // The next session finds nothing to run beside the open question: its one pass ends, and as it does - past the
            // loop's last look at what waits for it - a turn of each ended step is said.
            late = () =>
            {
                foreach (var step in new[] { "one", "two" })
                {
                    runs[step].Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
                }
            };
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Null(late);
            Assert.Equal<Exception>(beside ? [full, place] : [full], KnownCauses.EachKept(raised));
            var meaning = KnownCauses.MeaningAmong(raised);
            Assert.Equal(
                beside ? (HarnessExit.Refused, $"{full.Message} Then, met beside it: {KnownCauses.Refusal(place).Message}", place) : (HarnessExit.FileFailed, full.Message, (UntoldPathException?)null),
                (meaning.ExitCode, meaning.Message, meaning.Untold));
        }

        // The session's last record is written all the same, both turns in it.
        Assert.Equal((200L, 0.25), (harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Tokens, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Usd));
    }

    /// <summary>
    /// A turn charged as the session ends whose step's own record meets a full disk is in the run's log alone, which a resume
    /// passes by for the step's own record: with room again, that record is written before the session's last, so the run
    /// taken up counts the turn. Red where the record is not written again, and the turn's tokens and dollars are gone from
    /// the run taken up (FlowCoordinator.RecordTheSessionsEnd, FlowRunRecords.Keep).
    /// </summary>
    [Fact]
    public async Task ATurnWhoseStepsRecordMetAFullDiskAsTheSessionEnded_IsCountedByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: one
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: ask
                type: pause
                question: 'go on?'
                options: [go]
                dependsOn: [one]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        FlowStepRun? one = null;
        var runner = new FakeRunner().Looking(run => one = run);
        var full = new IOException("There is not enough space on the disk.");
        Action? late = null;

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "0.125", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: new PassEnds(records, () => Interlocked.Exchange(ref late, null)?.Invoke()));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            late = () => one!.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));
            Assert.Equal<Exception>([full], KnownCauses.EachKept(raised));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            // A run taken up beside a question goes on only once that is answered.
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: again, resume: taken);
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out var problem), problem);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        var spent = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent;
        Assert.Equal((100L, 0.125), (spent.Tokens, spent.Usd));
    }

    /// <summary>
    /// Where what a write could not write still cannot be as it is made again before the session's last record, every other
    /// is written all the same, before that record, and the record after it: of two ended steps whose late turns each met a
    /// full disk, the one whose disk stays full loses nothing of the other's, whose turn the run taken up counts, and the
    /// disk's failure is raised once, in its own code (16). Red where a failure there stops the others
    /// (FlowRunRecords.WriteOwed) or the session's last record, and where they are written after it
    /// (FlowCoordinator.RecordTheSessionsEnd).
    /// </summary>
    [Fact]
    public async Task ARecordThatStillCannotBeWritten_LeavesEveryOtherOwedWritten_AndTheSessionsLastRecordAfterThem()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: one
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: two
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: ask
                type: pause
                question: 'go on?'
                options: [go]
                dependsOn: [one, two]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var runs = new System.Collections.Concurrent.ConcurrentDictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var runner = new FakeRunner().Looking(run => runs[run.Spelling] = run);
        var full = new IOException("There is not enough space on the disk.");
        Action? late = null;
        var twoAtTheLast = false;

        var failing = new WriteFailsOnce(
            new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.StepRecordFileName, "0.125", full, times: int.MaxValue),
            OrchestratorLayout.StepRecordFileName,
            "0.25",
            full);

        using (var records = WriteFailsOnce.Records(failing, harness, layout, definition))
        {
            var last = new BeforeTheLast(records, () => twoAtTheLast = Directory.EnumerateFiles(temp.Path, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
                .Any(file => File.ReadAllText(file).Contains("0.25", StringComparison.Ordinal)));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: new PassEnds(last, () => Interlocked.Exchange(ref late, null)?.Invoke()));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            late = () =>
            {
                runs["one"].Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
                runs["two"].Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(200, 0, 0, 0, 0, 0), 0.25));
            };
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));
            Assert.Equal<Exception>([full], KnownCauses.EachKept(raised));
            Assert.Equal((HarnessExit.FileFailed, full.Message), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Message));
        }

        Assert.True(twoAtTheLast, "the second step's record was not written again before the session's last");
        Assert.Equal(FlowEvent.KindOf(FlowChangeKind.SessionEnded), SpeltRun.ReadEvents(layout).Events[^1].Kind);
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        Assert.Equal(
            [("one", 0L), ("two", 200L)],
            taken.File.Steps.Where(step => !step.Is("ask")).Select(step => (step.Is("one") ? "one" : "two", step.Measure?.Spent.Tokens ?? 0)));
    }

    /// <summary>The run's records, and what is done before each session's last is written.</summary>
    /// <param name="inner">The run's records.</param>
    /// <param name="before">What is done.</param>
    private sealed class BeforeTheLast(IFlowRecords inner, Action before) : RecordsOver(inner)
    {
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (kind == FlowChangeKind.SessionEnded)
            {
                before();
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>
    /// An answer left unread as the session's token ends it, whose step's own record meets a full disk, keeps what its
    /// attempt assumed: with room again that record is written before the session's last, so the run taken up reads it. Red
    /// where the record is not written again, and what was assumed stays in the run's log, which a resume passes by
    /// (FlowCoordinator.RecordTheSessionsEnd, FlowRunRecords.Keep).
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseStepsRecordMetAFullDiskAsTheSessionEnded_IsReadByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: one
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var assumed = new DssHarness.Core.Agents.AgentAssumption("the order", "the watcher answers first", "nothing says otherwise");
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner();
        _ = runner.OnAsync("one", async (run, cancellationToken) =>
        {
            _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
            return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off") with { Assumptions = [assumed] };
        });
        runner.Handing = _ => ending.Cancel();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, assumed.Why, full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            var session = coordinator.RunAsync(ending.Token);
            await runner.StartedAsync("one");
            coordinator.RequestPause("command");
            var each = KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token))).ToList();
            Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
            Assert.Equal<Exception>([full], each.Skip(1));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var one = Assert.Single(taken.File.Steps);
        Assert.Equal(nameof(FlowInstanceState.Stopped), one.State);
        Assert.Equal([assumed], one.Assumptions);
    }

    /// <summary>
    /// A turn the session's loop charges to a step whose attempt is over, whose step's own record meets a full disk, is
    /// counted by the run taken up: the session ends on the disk's failure and that record is written again, with room,
    /// before its last. Red where a file's failure the loop meets leaves what a crash leaves, the turn in no record
    /// (FlowCoordinator.SessionAsync).
    /// </summary>
    [Fact]
    public async Task ALateTurnTheLoopCharged_WhoseStepsRecordMetAFullDisk_IsCountedByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = OneThenTwo();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        FlowStepRun? one = null;

        // The turn of the first step comes while the second is at work, its runner going on as the session ends.
        var runner = new FakeRunner();
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("one", run =>
            {
                one = run;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("two", (run, _) =>
            {
                one!.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
                return held.Hand();
            });

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "0.125", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        held.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.SessionEnded), "ended by a failure (There is not enough space on the disk); 1 step still running: two"), (last.Kind, last.Detail));
        Assert.Equal(["two"], await TakenUpAsync(harness, layout, definition));
        var spent = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent;
        Assert.Equal((100L, 0.125), (spent.Tokens, spent.Usd));
    }

    /// <summary>
    /// A step that ended whose own record met a full disk as the loop recorded its ending is never run again by the run taken
    /// up, its agent never paid for twice: the session ends on the disk's failure, and the record that says the step ended is
    /// written again, with room, before the session's last. Red where a file's failure the loop meets leaves what a crash
    /// leaves, the step's record still saying it runs (FlowCoordinator.SessionAsync).
    /// </summary>
    [Fact]
    public async Task AStepsEnding_WhoseRecordMetAFullDiskInTheLoop_IsNeverRunAgainByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = OneThenTwo();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "\"state\": \"Done\"", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        Assert.Equal(["one"], runner.Started);
        Assert.Equal(["two"], await TakenUpAsync(harness, layout, definition));
    }

    /// <summary>
    /// Memory that runs out as a step's own record is written leaves the run as a crash there leaves it, ending the session
    /// 16: nothing is written after it, the session's last record among it, so the run's state says what that record says -
    /// the step running - and the run taken up reads one run, the step again and what follows it. Red where the session ends
    /// as a full disk ends it, its last state saying done what the step's record says running
    /// (FlowCoordinator.SessionAsync), or where a write after it is made (FlowCoordinator.Put).
    /// </summary>
    [Fact]
    public async Task AStepsEnding_WhoseRecordMetMemoryThatRanOut_LeavesTheRunAsACrashDoes_StateAndRecordSayingOne()
    {
        using var temp = new TempDirectory();
        var definition = OneThenTwo();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var ranOut = new OutOfMemoryException();
        var runner = new FakeRunner();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "\"state\": \"Done\"", ranOut))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            var raised = await Assert.ThrowsAsync<OutOfMemoryException>(async () => await coordinator.EndsAsync(Token));

            Assert.Same(ranOut, raised);
            Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
        }

        Assert.Equal(["one"], runner.Started);
        Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, said => said.Kind == FlowEvent.KindOf(FlowChangeKind.SessionEnded));
        Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "one").State);
        Assert.Equal(["one", "two"], await TakenUpAsync(harness, layout, definition));
    }

    /// <summary>
    /// Memory that runs out as the run's questions are written leaves the run as a crash there leaves it: nothing is written
    /// after it, and the step's own record, written before the questions, holds the question itself - so the run taken up waits
    /// on it, what its attempt made counted once and its agent never paid again. Red as the row before.
    /// </summary>
    [Fact]
    public async Task AnAskingStep_WhoseQuestionMetMemoryThatRanOut_LeavesTheRunAsACrashDoes()
    {
        using var temp = new TempDirectory();
        var definition = Asking();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var ranOut = new OutOfMemoryException();
        var written = new List<string>();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"ask\"", ranOut))
        {
            var coordinator = TestAdvice.Coordinator(definition, AsksOnce(), new RunnerFacts(), new ManualClock(), records: new StepChanges(records, written));
            Assert.Same(ranOut, await Assert.ThrowsAsync<OutOfMemoryException>(async () => await coordinator.EndsAsync(Token)));
        }

        Assert.Equal(["think Running"], written);
        Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, said => said.Kind == FlowEvent.KindOf(FlowChangeKind.SessionEnded));
        Assert.NotEqual(nameof(FlowInstanceState.Paused), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "think").State);

        await WaitsOnItsQuestionAsync(harness, layout, definition, account: null);
    }

    /// <summary>
    /// A step that asks whose question meets a full disk loses nothing its attempt made: the session ends on the disk's
    /// failure, the question is written again before its last record, and the step's own record stands paused with what the
    /// attempt spent and assumed, each once - the run taken up waits on that question, and its agent is never paid again. Red
    /// where a write that fails keeps the writes after it in its change from being made (FlowCoordinator.Write).
    /// </summary>
    [Fact]
    public async Task AnAskingStep_WhoseQuestionMetAFullDisk_StandsPausedWithWhatItsAttemptMade()
    {
        using var temp = new TempDirectory();
        var definition = Asking();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var written = new List<string>();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"ask\"", full))
        {
            var seen = new StepChanges(records, written);
            var coordinator = TestAdvice.Coordinator(definition, AsksOnce(), new RunnerFacts(), new ManualClock(), records: seen);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        // The change that says the step paused is made though its question was not.
        Assert.Equal(["think Running", "think Paused"], written);
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.SessionEnded), "ended by a failure (There is not enough space on the disk); waiting on q1"), (last.Kind, last.Detail));
        await WaitsOnItsQuestionAsync(harness, layout, definition, account: null);
    }

    /// <summary>
    /// A question an agent asked is never lost whichever of its writes and its step's records fail, and the disk never holds
    /// a record of the step naming a question it holds nowhere: where the run's log of questions refuses every write of the
    /// session - another program holds it - the step's record that says it paused says the question itself; so too where
    /// the step's own records were refused first and the one made again before the session's last record is the first
    /// that lands; and where the questions are made again whole, the step's record is made again before them, saying the
    /// question itself, so no question lands before the record that holds what its attempt made. Each way the run taken up
    /// holds the question open, its step waits on it with what its one attempt made counted once, and its agent is never
    /// asked again. Red where a record after the one that answered drops the question its log does not hold
    /// (FlowRunRecords.WriteStepFiles), and where what is owed is made again with the questions ahead of a step's record
    /// (FlowRunRecords.WriteOwed).
    /// </summary>
    /// <param name="questionsRefused">How many writes of the run's questions the disk refuses: all of the session's, or the one at the ask.</param>
    /// <param name="recordsRefused">How many writes of the step's own record that name the question the disk refuses.</param>
    [Theory]
    [InlineData(int.MaxValue, 0)]
    [InlineData(int.MaxValue, 2)]
    [InlineData(1, 2)]
    public async Task AQuestionAnAgentAsked_WhoseWriteAndItsStepsRecordsMeetTheDisk_IsNeverLost_NorNamedWhereTheDiskHoldsItNowhere(int questionsRefused, int recordsRefused)
    {
        using var temp = new TempDirectory();
        var definition = Asking();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "\"ask\"", full, questionsRefused), OrchestratorLayout.StepRecordFileName, "\"q1\"", full, recordsRefused);

        using (var records = WriteFailsOnce.Records(files, harness, layout, definition))
        {
            var coordinator = TestAdvice.Coordinator(definition, AsksOnce(), new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        // What the session left on the disk: the question in the step's record, and in the run's log of them where its write
        // was made again after the record. The step's record is the one inside its agent: the one
        // under the run was made before it had an agent, and is written no more.
        var written = questionsRefused == 1;
        var think = Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
            .Select(file => harness.OrchestrationStore.ReadStepRecord(file)!)
            .Single(record => record.Step == "think" && record.Agent is not null);
        Assert.Equal(written ? ["q1"] : [], harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Select(question => question.Id));
        Assert.Equal<(string, string?, string?)>((nameof(FlowInstanceState.Paused), "q1", "q1"), (think.State, think.Question, think.Asking?.Id));

        await WaitsOnItsQuestionAsync(harness, layout, definition, account: null);
    }

    /// <summary>
    /// A write of the run's questions the disk refuses costs what changed since the write before it, never every question of
    /// the run: over a log of 10 questions or of 1,000 written whole, 100 writes that each add one question and are refused
    /// take the same steps - the question each added, and the disk's own write of what is not on it yet. Red where a refused
    /// write looks at every question it was handed (FlowRunRecords.WriteQuestions).
    /// </summary>
    [Fact]
    public void AQuestionsWriteTheDiskRefuses_CostsWhatChangedSinceTheOneBefore_NeverEveryQuestion()
    {
        var definition = Asking();
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        FlowQuestionEntry Open(int n, string go) => new($"q{n}", "open", "pause", at, [], [new FlowQuestionOption("stay", "stay here"), new FlowQuestionOption("go", go)], []);

        // The steps of 100 refused writes, each adding one question to the log of held written whole: handed to the run's
        // records, or to the store alone - the disk's own write of what is not on it yet, which the records' write makes too.
        long Steps(int held, bool throughTheRecords)
        {
            using var temp = new TempDirectory();
            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var full = new IOException("There is not enough space on the disk.");
            var files = new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "go on, though refused", full, int.MaxValue);
            var store = new OrchestrationStore(files, harness.Output);
            using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition));
            IFlowRecords told = records;
            var questions = RecordEntries<FlowQuestionEntry>.None().With([], [.. Enumerable.Range(1, held).Select(n => Open(n, "go on"))]);
            Action write = throughTheRecords
                ? () => told.Question(questions, null)
                : () => store.WriteFlowQuestions(layout, new FlowQuestionsFile(1, "r1", at, questions));
            write();

            return DssHarness.Core.Work.Counted(() =>
            {
                for (var n = 1; n <= 100; n++)
                {
                    questions = questions.Put(Open(held + n, "go on, though refused"));
                    Assert.Same(full, Assert.Throws<IOException>(write));
                }
            });
        }

        var disks = Steps(1000, throughTheRecords: false);

        // Past what the disk's own writes take, each refused write looks at the one question it added alone - the change
        // since the write before it, and where that question stands (RecordEntries.Since): three steps, at either size.
        Assert.Equal((disks + (3 * 100), disks + (3 * 100), disks), (Steps(10, throughTheRecords: true), Steps(1000, throughTheRecords: true), Steps(10, throughTheRecords: false)));
    }

    /// <summary>
    /// A question the engine raises on a step that is not running - its failure's, which <c>onFailure: pause</c> asks - is never
    /// lost where the run's log of questions refuses every write of the session, another program holding it: the record that
    /// says the step paused on it - a failure's question asks of no ending, so the step waits on it paused - says the question
    /// itself, and the run taken up holds it open, the step paused on it, and asks its runner nothing until it is answered -
    /// the answer's retry the one run of the step. Red where only a question a step's attempt asked is carried by its records
    /// (FlowRunRecords.WriteQuestions, FlowRunRecords.WriteStepFiles).
    /// </summary>
    [Fact]
    public async Task AFailuresQuestion_WhoseWritesTheDiskRefuses_IsNeverLost_NorItsStepRunAgain()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: gate
                type: orient
                onFailure: pause
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"failure\"", full, int.MaxValue))
        {
            var failing = new FakeRunner().On("gate", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
            var coordinator = TestAdvice.Coordinator(definition, failing, new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        // What the session left on the disk: the question in the step's record alone.
        var gate = Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
            .Select(file => harness.OrchestrationStore.ReadStepRecord(file)!)
            .Single(record => record.Step == "gate");
        Assert.Empty(harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []);
        Assert.Equal<(string, string?, string?, string?)>((nameof(FlowInstanceState.Paused), "q1", "q1", "failure"), (gate.State, gate.Question, gate.Asking?.Id, gate.Asking?.Kind));

        var runner = new FakeRunner();
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: again, resume: taken);

        Assert.Equal(["q1"], resumed.OpenQuestions.Select(question => question.Id));
        Assert.Equal<(FlowInstanceState, string?)>((FlowInstanceState.Paused, "q1"), (resumed.Instances["gate"].State, resumed.Instances["gate"].WaitingQuestion));

        // The session that asked ended before it sought the question's recommendation: this one seeks it, runs nothing, and the question is answered then.
        Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
        Assert.Empty(runner.Started);
        Assert.True(resumed.TryAnswer("q1", "retry", out var refused), refused);
        Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        Assert.Equal(["gate", "after"], runner.Started);
    }

    /// <summary>
    /// A question of an ending - a handler at its bound, which asks of the failure its source ended by - is never lost where
    /// the run's log of questions refuses every write of the session: the source's step stays failed, and its record, which
    /// says it waits on that question, says the question itself; the run taken up holds it open, the step failed on it as
    /// it ended, and the answer's accept takes the ending as it stands, so what depends on the source runs once. Red where a
    /// record of a step that neither runs nor is paused may not carry the question it waits on (FlowStepRecord.Problem).
    /// </summary>
    [Fact]
    public async Task AQuestionOfAnEnding_WhoseWritesTheDiskRefuses_IsHeldByTheFailedStepsRecord_AndNeverLost()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        FakeRunner Runner() => new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"visitBound\"", full, int.MaxValue))
        {
            var coordinator = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        // What the session left on the disk: the question in the failed step's record alone.
        var source = Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
            .Select(file => harness.OrchestrationStore.ReadStepRecord(file)!)
            .Single(record => record.Step == "build" && record.Question is not null);
        Assert.Empty(harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []);
        Assert.Equal<(string, string?, string?)>((nameof(FlowInstanceState.Failed), source.Question, "visitBound"), (source.State, source.Asking?.Id, source.Asking?.Kind));

        var runner = Runner();
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: again, resume: taken);
        var asked = Assert.Single(resumed.OpenQuestions);

        Assert.Equal((source.Question, "visitBound"), (asked.Id, asked.Kind));
        Assert.Equal(FlowInstanceState.Failed, resumed.Instances["build+2"].State);

        // The session that asked ended before it sought the question's recommendation: this one seeks it, runs nothing, and the question is answered then.
        Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
        Assert.Empty(runner.Started);
        Assert.True(resumed.TryAnswer(asked.Id, "accept", out var refused), refused);
        Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        Assert.Equal(["after"], runner.Started);
    }

    /// <summary>
    /// A question raised and answered at once by a configured answer, whose every write the disk refused, is held open by the
    /// record of the step it is of, without the answer, which the disk holds nowhere: the run taken up answers it again, asking
    /// none in its place. And where the attempt's entry alone names it - as 0.7.2 left one, its answer carried out all the same -
    /// the run taken up never gives its id to another question: the next one raised takes the id after it, so no entry names
    /// another's question. Red where the record names a question the disk holds nowhere and says none
    /// (FlowRunRecords.UnwrittenWaitedOn), and where the resume counts question ids from the run's file of questions alone
    /// (FlowCoordinator's resume).
    /// </summary>
    /// <param name="alone">Whether the attempt's entry alone names the question.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQuestionTheDiskRefusedWithItsAnswer_IsHeldByItsStepsRecord_AndNeverHasItsIdGivenAgain(bool alone)
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
                answers:
                  visitBound: {answer: more, times: 1, then: fail}
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        FakeRunner Runner() => new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"visitBound\"", full, int.MaxValue))
        {
            var coordinator = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        // What the session left on the disk: no question in the run's file, and the question open in the record of the step it
        // is of, whose attempt's entry names it - and the run's status waiting on it.
        Assert.Equal(["1 open question"], harness.OrchestrationStore.ReadWorkflowStatus(layout)!.WaitingOn is { } on ? [.. on] : []);
        Assert.Empty(harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []);
        var (file, source) = Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories)
            .Select(file => (File: file, Record: harness.OrchestrationStore.ReadStepRecord(file)!))
            .Single(each => each.Record.Measure?.Attempts?.Any(entry => entry.Question is not null) == true);
        Assert.Equal<(string?, string?, string?, int?)>(("q1", "q1", "open", 0), (source.Question, source.Asking?.Id, source.Asking?.State, source.Asking?.Answers.Count));

        if (alone)
        {
            harness.OrchestrationStore.WriteStepRecord(file, source with { Question = null, Asking = null, Failure = FlowStepRecord.NameOf(FlowFailure.Owed) });
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var resumed = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new JumpingClock(), records: again, resume: taken);
        _ = await resumed.EndsAsync(Token);

        Assert.Equal(alone ? "q2" : "q1", resumed.Questions[0].Id);
        Assert.Equal(("visitBound", "more"), (resumed.Questions[0].Kind, resumed.Questions[0].Given.Single().Answer));
    }

    /// <summary>
    /// The process that ends between a step's question and the step's own record loses nothing its attempt made, for that
    /// record held it before the question was on the disk: the resume pauses the step by its question, with what it spent,
    /// assumed and was given counted once, and asks its agent nothing again. Red where what an attempt that asks made is
    /// written only with the record that says it paused (FlowCoordinator.Ask).
    /// </summary>
    [Fact]
    public async Task AnAskingStep_WhoseProcessEndedAfterItsQuestion_KeepsWhatItsAttemptMade()
    {
        using var temp = new TempDirectory();
        var definition = Asking();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cut = new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Count > 0);
            _ = await TestAdvice.Coordinator(definition, AsksOnce(), new RunnerFacts(), new ManualClock(), records: cut).EndsAsync(Token);
            Assert.True(cut.Ended);
        }

        await WaitsOnItsQuestionAsync(harness, layout, definition, account: null);
    }

    /// <summary>
    /// The same end of the process where the step's record says nothing of what its attempt made, as an earlier build left it:
    /// the attempt its question ended is completed from its stored stream, what it spent past its record charged once, its
    /// entry paused on that question, and the step asks its agent nothing again - though the question is answered before the
    /// session's start, which takes the step off it. Red where what an attempt that asked spent past its record is not said
    /// owed as the run is taken up (FlowStepMeasure.AskedUnsaid).
    /// </summary>
    [Fact]
    public async Task AnAttemptItsOpenQuestionPaused_WhoseRecordSaysItRuns_IsCompletedFromItsStream()
    {
        using var temp = new TempDirectory();
        var definition = Asking();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var cut = new CrashingRecords(new NothingAnswered(records), _ => false, picksQuestions: questions => questions.Count > 0);
            _ = await TestAdvice.Coordinator(definition, AsksOnce(), new RunnerFacts(), new ManualClock(), records: cut).EndsAsync(Token);
            Assert.True(cut.Ended);
        }

        await WaitsOnItsQuestionAsync(
            harness,
            layout,
            definition,
            Spent());
    }

    /// <summary>
    /// An answer a person gave is never lost, nor asked for again, wherever the process ends between its write and the end of
    /// the step it lets go on: at every write from the one that puts it on the disk - of the step's own record, of the run's
    /// log of steps, its state and its events - the run taken up gives the step that answer, asks nothing more, and counts
    /// what the attempt that asked spent once. So for the engine that asked, and for one that took the run up where the
    /// process ended as the question was asked: the step's record saying what its attempt made, as this build leaves it, or
    /// nothing of it, as an earlier build did. Red where only a record that names its question has the answer carried out
    /// (FlowCoordinator.Replay), the step run again with no answer.
    /// </summary>
    /// <param name="engine">The engine that is given the answer: the one that <c>asked</c>, or one that took the run up, the step's record from before its question <c>said</c> or <c>unsaid</c> what its attempt made.</param>
    [Theory]
    [InlineData("asked")]
    [InlineData("said")]
    [InlineData("unsaid")]
    public async Task AnAnswer_IsCarriedOutOnce_WhereverTheProcessEndsFromItsWriteToTheEndOfItsStep(string engine)
    {
        var definition = Asking();
        var account = engine == "unsaid" ? Spent() : null;
        IReadOnlyList<(string File, string Text)> made;

        using (var whole = new TempDirectory())
        {
            made = await AnsweredAsync(whole, int.MaxValue);
        }

        var answered = IndexOf(OrchestratorLayout.QuestionsFileName, "\"answered\"");
        var ended = IndexOf(OrchestratorLayout.StepRecordFileName, "\"state\": \"Done\"");
        Assert.True(0 <= answered && answered + 2 < ended, $"the answer is written at {answered} and its step's end at {ended} of {made.Count} writes");

        for (var writes = answered + 1; writes <= ended + 1; writes++)
        {
            using var temp = new TempDirectory();
            _ = await AnsweredAsync(temp, writes);

            var harness = new HarnessFactory();
            var layout = LayoutIn(temp);

            using (var again = RecordsOf(harness, layout))
            {
                var resumed = TestAdvice.Coordinator(definition, AsksUntilAnswered(), new RunnerFacts(), new JumpingClock(), records: again, resume: TakeUp(harness, layout), streamAccount: account);
                var status = (await resumed.EndsAsync(Token)).Status;
                Assert.True(status == FlowRunStatus.Done, $"cut after {writes} of {made.Count} writes ({made[writes - 1].File}), the run taken up ended {status}");
            }

            var question = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions);
            Assert.Equal(["decide"], question.Answers.Select(given => given.Answer));
            var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
            Assert.Equal((writes, 100L, 0.5), (writes, flow.Spent.Tokens, flow.Spent.Usd));
            Assert.DoesNotContain(flow.Steps.Single(step => step.Instance == "think").Measure!.Attempts!, attempt => attempt.SpendOwed is not null);
        }

        // The run asks, is answered by the engine the row names, and goes on, its process ended after that many of the engine's writes.
        async Task<IReadOnlyList<(string File, string Text)>> AnsweredAsync(TempDirectory temp, int writes)
        {
            var harness = new HarnessFactory();
            var layout = LayoutIn(temp);

            if (engine != "asked")
            {
                using var asking = RecordsOf(harness, layout);
                var cut = new CrashingRecords(engine == "unsaid" ? new NothingAnswered(asking) : asking, _ => false, picksQuestions: questions => questions.Count > 0);
                _ = await TestAdvice.Coordinator(definition, AsksUntilAnswered(), new RunnerFacts(), new ManualClock(), records: cut).EndsAsync(Token);
                Assert.True(cut.Ended);
            }

            var files = new EndsAtAWrite(harness.FileSystem, writes);

            try
            {
                using var records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
                var answering = TestAdvice.Coordinator(definition, AsksUntilAnswered(), new RunnerFacts(), new JumpingClock(), records: records, resume: engine == "asked" ? null : TakeUp(harness, layout), streamAccount: account);

                if (engine == "asked")
                {
                    _ = await answering.EndsAsync(Token);
                }

                Assert.True(answering.TryAnswer("q1", "decide", out var refused), refused);
                _ = await answering.EndsAsync(Token);
            }
            catch (Exception) when (files.Ended)
            {
                // Whatever the engine made of it: no process is left to say it.
            }

            return files.Made;
        }

        int IndexOf(string file, string words)
            => made.Select((write, at) => (write, at)).Where(each => each.write.File == file && each.write.Text.Contains(words, StringComparison.Ordinal)).Select(each => each.at).DefaultIfEmpty(-1).First();

        OrchestratorLayout LayoutIn(TempDirectory temp) => OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        FlowRunRecords RecordsOf(HarnessFactory harness, OrchestratorLayout layout) => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));

        FlowResumeState TakeUp(HarnessFactory harness, OrchestratorLayout layout) => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
    }

    /// <summary>
    /// A question an agent asked is never lost, nor asked of the agent again, wherever the process ends from the write of the
    /// asking step's own record - which holds what the attempt made, and the question - up to and with the question's own
    /// write: the run taken up holds that one question open, no step's record in its state says it, its step waits on it with
    /// what its one attempt made counted once, and the answer alone has the agent run again. Red where the step's record
    /// holds no question before it is on the disk (FlowCoordinator.Ask), or the resume does not put it there
    /// (FlowResume.Load): the step's attempt is taken as ended, and its agent asked, and paid, a second time.
    /// </summary>
    [Fact]
    public async Task AQuestionAnAgentAsked_IsNeitherLostNorAskedAgain_WhereverTheProcessEndsFromItsStepsRecordToItsWrite()
    {
        var definition = Asking();
        IReadOnlyList<(string File, string Text)> made;

        using (var whole = new TempDirectory())
        {
            made = await AskedAsync(whole, int.MaxValue);
        }

        var recorded = IndexOf(OrchestratorLayout.StepRecordFileName);
        var asked = IndexOf(OrchestratorLayout.QuestionsFileName);
        Assert.True(0 <= recorded && recorded < asked, $"the step's record names q1 first at {recorded} and the question is written at {asked} of {made.Count} writes");

        for (var writes = recorded + 1; writes <= asked + 1; writes++)
        {
            using var temp = new TempDirectory();
            _ = await AskedAsync(temp, writes);

            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            var held = string.Join(", ", (taken.Questions ?? []).Select(question => $"{question.Id} {question.State}"));
            Assert.True(taken.Questions is [{ Id: "q1", State: "open" }], $"cut after {writes} of {made.Count} writes ({made[writes - 1].File}), the run taken up holds the questions [{held}]");
            Assert.DoesNotContain(taken.File.Steps, step => step.Asking is not null);

            // On the disk too, written by the take-up before any session goes on; the next take-up finds it held and puts none again.
            Assert.Equal([("q1", "open")], harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Select(question => (question.Id, question.State)));

            await WaitsOnItsQuestionAsync(harness, layout, definition, account: null);
            var question = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions);
            Assert.Equal(("q1", (string?)"think"), (question.Id, question.RaisedBy?.Step));
            Assert.Equal(["decide"], question.Answers.Select(given => given.Answer));
        }

        // The run asks, its process ended after that many of the engine's writes.
        async Task<IReadOnlyList<(string File, string Text)>> AskedAsync(TempDirectory temp, int writes)
        {
            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var files = new EndsAtAWrite(harness.FileSystem, writes);

            try
            {
                using var records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
                _ = await TestAdvice.Coordinator(definition, AsksOnce(), new RunnerFacts(), new ManualClock(), records: records).EndsAsync(Token);
            }
            catch (Exception) when (files.Ended)
            {
                // Whatever the engine made of it: no process is left to say it.
            }

            return files.Made;
        }

        // The first write of the file that names the question.
        int IndexOf(string file)
            => made.Select((write, at) => (write, at)).Where(each => each.write.File == file && each.write.Text.Contains("\"q1\"", StringComparison.Ordinal)).Select(each => each.at).DefaultIfEmpty(-1).First();
    }

    /// <summary>
    /// A test step that ended whose work item's tests met a full disk is never run again by the run taken up: the session
    /// ends on the disk's failure, the step's own record says it done and its record of affected tests, written again before
    /// the session's last, what it chose. Red where a write that fails keeps the writes after it in its change from being
    /// made (FlowCoordinator.Write).
    /// </summary>
    [Fact]
    public async Task ATestStepsEnding_WhoseAffectedTestsMetAFullDisk_IsNeverRunAgainByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                    retries: 0
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var chose = new DssHarness.Core.Testing.Affected.AffectedLeg(
            "native",
            3,
            [new DssHarness.Core.Testing.Affected.AffectedUnit("A.1", DssHarness.Core.Testing.Affected.AffectedSources.Changes, [], [], [])],
            [],
            Whole: false);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["list"] = new JsonArray("a") }))
            .On("verify", run =>
            {
                // What it chose is kept under its work item, named as the run names its instances.
                var item = run.Ids.ItemOrNone(run.Instance)!;

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["legs"] = 1 }) with
                {
                    Affected = new FlowAffectedTests(item, [], run.Instance, default) { Item = item, Name = "a", Legs = [chose] },
                };
            });

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.AffectedTestsFileName, "A.1", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        Assert.Equal(["plan", "items[0].verify"], runner.Started);
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.SessionEnded), "ended by a failure (There is not enough space on the disk)"), (last.Kind, last.Detail));
        Assert.Contains("A.1", File.ReadAllText(layout.AffectedTestsFile), StringComparison.Ordinal);
        Assert.Empty(await TakenUpAsync(harness, layout, definition));
    }

    /// <summary>
    /// What a step answered while the record of another met a full disk is recorded as the session ends, as the loop records
    /// it while a pause is under way: its ending, what it spent and what it assumed kept, nothing it goes on to started, no
    /// step said still running and the run given an end time. The run taken up runs neither again, only what waits on them.
    /// Red where an answer the ending session has not read is kept for a session of the same engine, which none is
    /// (FlowCoordinator.HandBackWhatIsLeft).
    /// </summary>
    [Fact]
    public async Task AnAnswerComeAsAFullDiskEndsTheSession_IsRecorded_AndItsAgentNeverPaidAgain()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxReasoningAgents: 2
            steps:
              - name: one
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: two
                type: reason
                agent: beside
                prompt: watch.md
                outputs: out.json
              - name: after
                type: orient
                dependsOn: [one, two]
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner();
        var twoAsked = new StepStarts.Gate(runner.Starts);
        var two = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("one", async (_, _) =>
            {
                await twoAsked.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("two", async (run, _) =>
            {
                twoAsked.SetResult();
                var answer = await two.Hand();
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.5));
                return answer;
            });
        FlowCoordinator? coordinator = null;

        // The second step answers as the first one's ending comes to be written: its answer stands in the loop's channel, the
        // loop not having read it, as the disk refuses that record.
        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "\"state\": \"Done\"", full))
        {
            coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: new BeforeItIsDone(records, "one", () =>
            {
                two.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Assumptions = [Assumed] });
                coordinator!.Instances["two"].Runner!.Wait(Token);
            }));
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.SessionEnded), "ended by a failure (There is not enough space on the disk)"), (last.Kind, last.Detail));
        Assert.NotNull(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);
        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((100L, 0.5), (left.Spent.Tokens, left.Spent.Usd));
        Assert.Equal([Assumed], left.Steps.Single(step => step.Instance == "two").Assumptions!);
        Assert.Equal(["after"], await TakenUpAsync(harness, layout, definition));
        var spent = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent;
        Assert.Equal((100L, 0.5), (spent.Tokens, spent.Usd));
    }

    /// <summary>
    /// A test step whose units could not be written as it started is asked of no runner, and stands as before its start: the
    /// session's last record says no step running and an end time, and the run taken up runs the step with no handoff, for
    /// nothing of it was cut off. Red where a start that could not be written leaves its step running
    /// (FlowCoordinator.Start).
    /// </summary>
    [Fact]
    public async Task AStartWhoseUnitsMetAFullDisk_AsksNoRunner_AndStandsAsBeforeIt()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: gate
                type: test
                filter: [C.1]
                affected: 'whole'
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.AffectedTestsFileName, "C.1", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        Assert.Empty(runner.Started);
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal(("ended by a failure (There is not enough space on the disk)", nameof(FlowRunStatus.Paused)), (last.Detail, last.To));
        Assert.NotNull(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);
        var gate = Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps);
        Assert.Equal((nameof(FlowInstanceState.NotStarted), 1, null, 0), (gate.State, gate.Attempt, gate.Handoff?.Why, gate.Measure?.Attempts?.Count ?? 0));
        Assert.Equal(["gate"], await TakenUpAsync(harness, layout, definition));
    }

    /// <summary>
    /// A step whose attempt ended incomplete with retries left, whose check's units met a full disk as they were kept, is
    /// begun again by no session that disk ends: it stands stopped as it ended, no retry waiting on it, the session's last
    /// record saying no step running and an end time - and the run taken up runs it once. Red where a retry is begun past a
    /// write that failed earlier in the change (FlowCoordinator.Complete's StartsNothing before AttemptRetryingIn).
    /// </summary>
    [Fact]
    public async Task ARetryWhoseUnitsMetAFullDisk_IsBegunByNoSessionThatDiskEnds_AndRunOnceByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: route
                type: build
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner().On("route", run => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "it was cut short")
            with { Named = [new DssHarness.Core.Testing.Affected.AffectedNamed("Check.9", DssHarness.Core.Testing.Affected.AffectedNamers.Check)] });

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.AffectedTestsFileName, "Check.9", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        Assert.Equal(["route"], runner.Started);
        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal(("ended by a failure (There is not enough space on the disk)", nameof(FlowRunStatus.Paused)), (last.Detail, last.To));
        Assert.NotNull(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.FinishedAt);
        var route = Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps);
        var attempt = Assert.Single(route.Measure!.Attempts!);
        Assert.Equal((nameof(FlowInstanceState.Stopped), (int?)HarnessExit.Incomplete, (double?)null), (route.State, attempt.Exit, attempt.RetryAfter));
        Assert.Equal(["route"], await TakenUpAsync(harness, layout, definition));
    }

    /// <summary>
    /// A message a step's run never took, taken out of its tellings as the loop hands the step off for a pause, whose step's
    /// own record meets a full disk: the session ends on that failure, and the update's entry, the step's record and its log
    /// of tellings all say the step is told in its prompt - as the session ends, and once the run taken up has told it there.
    /// Red where a file's failure the loop meets leaves what a crash leaves, the step's record saying a message for ever
    /// (FlowCoordinator.SessionAsync).
    /// </summary>
    [Fact]
    public async Task ATellingTakenOutInTheLoop_WhoseStepsRecordMetAFullDisk_IsSaidAlikeByTheEntryTheRecordAndItsLog()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, OnceTakenOut, full))
        {
            Assert.Same(full, await PausedOverAnUntakenMessageAsync(harness, layout, definition, records));
        }

        Assert.Equal((2, string.Empty, FlowUpdateTold.InItsPrompt), SaidOfTheWatcher(harness, layout, definition));
        await TakenUpToldAsync(harness, layout, definition);
        Assert.Equal((3, FlowStepTold.InAPrompt, FlowUpdateTold.InItsPrompt), SaidOfTheWatcher(harness, layout, definition));
    }

    /// <summary>
    /// Two steps one update told by a message neither took, handed off by one pause: the update's entry says both told in
    /// their prompts, as both records and logs do, put by one write for the two - where each record is written as the pause goes
    /// over the steps, and where a full disk met both. Red where an entry is made for each step of an update, the last alone
    /// standing (FlowCoordinator.EntriesOfTheUntaken), and where each step of the pause puts the entry
    /// (FlowCoordinator.UntakenBy).
    /// </summary>
    /// <param name="failing">How many of the two steps' records meet the full disk.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task TheTellingsTakenOutOfTwoStepsOfOnePause_ArePutRightTogether_InTheirUpdatesOneEntry(int failing)
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var put = new List<string>();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, OnceTakenOut, full, times: failing))
        {
            var raised = await PausedOverAnUntakenMessageAsync(harness, layout, definition, new EntriesPutRight(records, put), both: true);
            Assert.Same(failing == 0 ? null : full, raised);
        }

        Assert.Equal(["planning.watch InItsPrompt, planning.beside InItsPrompt"], put);

        foreach (var step in new[] { "planning.watch", "planning.beside" })
        {
            Assert.Equal((2, string.Empty, FlowUpdateTold.InItsPrompt), SaidOf(step, harness, layout, definition));
        }
    }

    /// <summary>The run's records, and who each write of its one update says told, and how, from the first that says a step told in its prompt.</summary>
    private sealed class EntriesPutRight(IFlowRecords inner, List<string> put) : RecordsOver(inner)
    {
        private FlowInstanceTree? _ids;

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            _ids = snapshot.Ids ?? _ids;
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }

        public override void Updates(FlowUpdatesFile updates)
        {
            if (SpeltRun.Spelt(updates, _ids!).Updates.Single().Told is { } told && told.Any(one => one.How == FlowUpdateTold.InItsPrompt))
            {
                put.Add(string.Join(", ", told.Select(one => $"{one.Who} {(one.How == FlowUpdateTold.InItsPrompt ? "InItsPrompt" : one.How)}")));
            }

            base.Updates(updates);
        }
    }

    /// <summary>
    /// A message a step's run never took, whose step's own record no write of the session can make: the update's entry goes
    /// on saying the message, as that record on the disk does - as the session ends, and once the run is taken up, whose
    /// reading holds the step told by that message - the one never ahead of the other. Red where the entry is put though its
    /// step's record is owed still (FlowCoordinator.PutTheEntriesOwed).
    /// </summary>
    [Fact]
    public async Task ATellingTakenOut_WhoseStepsRecordNoWriteOfTheSessionMakes_IsSaidAMessageByTheEntryToo()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, OnceTakenOut, full, times: int.MaxValue))
        {
            Assert.Equal<Exception>([full], KnownCauses.EachKept((await PausedOverAnUntakenMessageAsync(harness, layout, definition, records))!));
        }

        Assert.Equal((1, FlowStepTold.ByMessage, FlowUpdateTold.ByMessage), SaidOfTheWatcher(harness, layout, definition));
        await TakenUpToldAsync(harness, layout, definition);
        Assert.Equal((1, FlowStepTold.ByMessage, FlowUpdateTold.ByMessage), SaidOfTheWatcher(harness, layout, definition));
    }

    /// <summary>
    /// The process ended between the step's record that says a message was never taken and the update's entry that follows
    /// it: the run taken up puts the entry right from the step's own log, so it says the step is told in its prompt as the
    /// step's record does. Red where the resume leaves the entry saying a message for ever
    /// (FlowCoordinator.ReadTheTellingsTakenOut).
    /// </summary>
    [Fact]
    public async Task ATellingTakenOut_WhoseEntryTheProcessNeverWrote_IsPutRightByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.Told?.Any(one => one.How == FlowUpdateTold.InItsPrompt) == true), lands: false);
            Assert.Null(await PausedOverAnUntakenMessageAsync(harness, layout, definition, crashing));
            Assert.True(crashing.Ended);
        }

        Assert.Equal((2, string.Empty, FlowUpdateTold.ByMessage), SaidOfTheWatcher(harness, layout, definition));
        await TakenUpToldAsync(harness, layout, definition);
        Assert.Equal((3, FlowStepTold.InAPrompt, FlowUpdateTold.InItsPrompt), SaidOfTheWatcher(harness, layout, definition));
    }

    /// <summary>What the watcher's record writes once its log of tellings holds two lines: its message added, then taken out.</summary>
    private const string OnceTakenOut = "\"lines\": 2";

    /// <summary>
    /// What the run's records say the watcher was told by its one update, as a run taken up reads them: how many lines of its
    /// log its own record names, the ways its log says, and the ways the update's entry does.
    /// </summary>
    private static (int Lines, string Log, string Entry) SaidOfTheWatcher(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => SaidOf("planning.watch", harness, layout, definition);

    /// <summary>What the run taken up reads of <paramref name="step"/>'s tellings, as <see cref="SaidOfTheWatcher"/> says it.</summary>
    private static (int Lines, string Log, string Entry) SaidOf(string step, HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
    {
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var held = Assert.Single(taken.File.Steps, each => each.Is(step));
        var told = Assert.Single(UpdatesOf(harness, layout).Updates).Told!.Where(one => one.Who == step);

        return (held.ToldKept!.Lines, string.Join("; ", harness.OrchestrationStore.ReadStepTold(layout, held, KeysOf(harness, layout)).Told.Select(one => one.How)), string.Join("; ", told.Select(one => one.How)));
    }

    /// <summary>A reason step that may ask, and what waits on it.</summary>
    private static WorkflowDefinition Asking()
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                ask: true
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: after
                type: orient
                dependsOn: [think]
            """);

    /// <summary>The instances of the run <paramref name="layout"/>, as its records name them.</summary>
    private static FlowInstanceTree KeysOf(HarnessFactory harness, OrchestratorLayout layout) => FlowInstanceTree.Of(harness.OrchestrationStore.ReadFlow(layout)!);

    /// <summary>A runner whose <c>think</c> spends one turn of 0.5, says what it assumed, and asks.</summary>
    private static FakeRunner AsksOnce()
        => new FakeRunner().On("think", Asks);

    /// <summary>A runner whose <c>think</c> asks as <see cref="AsksOnce"/>'s does for as long as it is given no answer, and passes once it is.</summary>
    private static FakeRunner AsksUntilAnswered()
        => new FakeRunner().On("think", run => run.Answers.Count > 0 ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : Asks(run));

    /// <summary>An attempt that spends one turn of 0.5, says what it assumed, and asks.</summary>
    private static FlowStepResult Asks(FlowStepRun run)
    {
        run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.5));
        return FlowStepResult.Asking(new FlowQuestion("q0", "ask", "think", "the agent asked", ["decide", "abort"])
        {
            AgentQuestions = [new DssHarness.Core.Agents.AgentQuestion("which way?", "the way is open", "nothing yet", "everything after", ["left", "right"], "left", "it is nearer")],
        }) with { Assumptions = [Assumed] };
    }

    /// <summary>The account of the stored stream of <see cref="Asks"/>'s attempt.</summary>
    private static CutAccount Spent()
        => new(new FlowCutAttempt(new FlowStepAttempt(1), [new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.5)], EndedAt: null));

    /// <summary>
    /// Takes run <c>r1</c> up where <c>think</c> asked, and answers its question: the step stands paused on it with what its
    /// one attempt made, counted once, and the answer alone has its agent asked again. <paramref name="account"/> is what the
    /// stored stream of the attempt holds; null where the attempt's record holds it all, the assumptions among it.
    /// </summary>
    private static async Task WaitsOnItsQuestionAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition, CutAccount? account)
    {
        var runner = new FakeRunner();
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: again, resume: taken, streamAccount: account);
        var think = resumed.Instances["think"];

        Assert.Equal<(FlowInstanceState, string?, int)>((FlowInstanceState.Paused, "q1", 1), (think.State, think.WaitingQuestion, think.Attempt));
        Assert.True(resumed.TryAnswer("q1", "decide", out var refused), refused);
        Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);

        // One attempt ended by asking, and what it made is in the records once; the answer's own run made nothing more.
        Assert.Equal(["think", "after"], runner.Started);
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((100L, 0.5), (flow.Spent.Tokens, flow.Spent.Usd));
        Assert.Equal(account is null ? [Assumed] : [], flow.Steps.Single(step => step.Instance == "think").Assumptions ?? []);
    }

    /// <summary>The account of a cut-off step's stored stream, as a test writes it.</summary>
    private sealed class CutAccount(FlowCutAttempt cut) : IFlowStreamAccount
    {
        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<FlowCutAttempt?>(cut);
    }

    /// <summary>Records that say each change of a step's state as it comes to be written, a step's making, which is from none, among none of them.</summary>
    private sealed class StepChanges(IFlowRecords inner, List<string> seen) : RecordsOver(inner)
    {
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (kind == FlowChangeKind.Step && from is not null && from != to)
            {
                seen.Add($"{snapshot.Said(instance)} {to}");
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>Records as an earlier build kept them: what an attempt that asks made is in no record before its question.</summary>
    private sealed class NothingAnswered(IFlowRecords inner) : RecordsOver(inner)
    {
        public override void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
        {
        }
    }

    /// <summary>Records that have <paramref name="before"/> done once, as the ending of <paramref name="step"/> comes to be written.</summary>
    private sealed class BeforeItIsDone(IFlowRecords inner, string step, Action before) : RecordsOver(inner)
    {
        private bool _done;

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (!_done && kind == FlowChangeKind.Step && snapshot.Said(instance) == step && to == nameof(FlowInstanceState.Done))
            {
                _done = true;
                before();
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>Two reason steps, the second after the first.</summary>
    private static WorkflowDefinition OneThenTwo()
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: one
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
              - name: two
                type: reason
                agent: watcher
                prompt: watch.md
                outputs: out.json
                dependsOn: [one]
            """);

    /// <summary>Takes run <c>r1</c> up with every step passing, to its end.</summary>
    /// <returns>Each step the run taken up started, in order.</returns>
    private static async Task<IReadOnlyList<string>> TakenUpAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
    {
        var runner = new FakeRunner();
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: again, resume: taken);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        return runner.Started;
    }

    /// <summary>A runner of the flow, whose plan and whose watcher are scripted as a test asks, and whose update tells the watcher.</summary>
    private static FakeRunner TellingTheWatcher()
        => new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.watch", "the watcher reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

    /// <summary>
    /// Runs the flow until a plan update has told <c>planning.watch</c> by a message its run never takes, then pauses it, so
    /// the step is handed off and the message taken out of its tellings; and <c>planning.beside</c> alike, told by the same
    /// update, where <paramref name="both"/> says so.
    /// </summary>
    /// <returns>What the session raised; null where it paused in order.</returns>
    private static async Task<Exception?> PausedOverAnUntakenMessageAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition, IFlowRecords records, bool both = false)
    {
        string[] telling = both ? ["planning.watch", "planning.beside"] : ["planning.watch"];
        var runner = TellingTheWatcher();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .OnAsync("watch", HandedOff);

        if (both)
        {
            _ = runner
                .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                    new JsonArray([.. telling.Select(step => (JsonNode)Told(step, $"{step} reads this"))]),
                    Item("one"))))
                .OnAsync("beside", HandedOff);
        }

        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

        var session = coordinator.RunAsync(Token);
        await runner.StartedAsync("planning.plan");
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the watcher")));
        plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));

        foreach (var step in telling)
        {
            await runner.StartedAsync(step);
        }

        var told = await UntilAsync(harness, layout, FlowUpdateStates.Done);
        Assert.Equal(telling.Select(step => (step, FlowUpdateTold.ByMessage)), told.Told!.Select(one => (one.Who, one.How)));

        coordinator.RequestPause("command");
        return await Record.ExceptionAsync(async () => await coordinator.Ends(session));

        async Task<FlowStepResult> HandedOff(FlowStepRun run, CancellationToken cancellationToken)
        {
            _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancellationToken).ConfigureAwait(false);
            return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "handed off");
        }
    }

    /// <summary>Takes run <c>r1</c> of the flow up, its watcher and every step after it passing, to the question it stops on.</summary>
    private static async Task TakenUpToldAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
    {
        using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var resumed = TestAdvice.Coordinator(definition, TellingTheWatcher(), new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
        Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
    }

    /// <summary>The run's records, but for the write that charges a turn each step said after its attempt ended, which throws that step's failure in its place, once.</summary>
    /// <param name="inner">The run's records.</param>
    /// <param name="failures">What each step's write throws, by the step's spelling.</param>
    private sealed class LateTurnsFail(IFlowRecords inner, Dictionary<string, Exception> failures) : RecordsOver(inner)
    {
        private readonly StepsOwed _owed = new();

        public override bool Owes(string instance) => _owed.Owes(instance) || base.Owes(instance);

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (detail?.EndsWith("spent after it ended is charged", StringComparison.Ordinal) == true && failures.Remove(snapshot.Said(instance)!, out var failure))
            {
                throw _owed.Refused(instance, failure);
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            _owed.Written(instance);
        }
    }

    /// <summary>
    /// What a step's prompt told it is recorded though its runner outlived the attempt and said so only once a later attempt
    /// stood - failed past its time limit and the drain's bound, retried by a person, and, in the second case, left never
    /// run by a failure's <c>stop</c> and drawn again by the next session: the first runner's word is recorded of the visit
    /// that holds the step's attempts now as it is said - on the disk while the later attempt still waits to start - and
    /// stands as it was recorded then once the later attempt's own runner says the same. Red where a message of an attempt
    /// that is over is passed by before what its prompt told is read, or is recorded of the visit it was given, which a later
    /// one took the place of - no record of the visit that stands is written then, so the telling reaches the disk only with
    /// that visit's next change, its attempt's start (FlowCoordinator.TakeMessage).
    /// </summary>
    /// <param name="drawnAgain">Whether the step was drawn again as a new visit before the first runner ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAPromptTold_IsRecorded_ThoughItsRunnerOutlivedTheAttemptAndALaterOneStands(bool drawnAgain)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Later().Replace(
            "        dependsOn: [watch]\n  - name: rounds\n",
            "        dependsOn: [watch]\n        timeoutMinutes: 1\n        onFailure: pause\n"
                + "      - name: gate\n        type: pause\n        question: 'break?'\n        options: [go]\n        dependsOn: [plan]\n"
                + "      - name: breaker\n        type: orient\n        dependsOn: [gate]\n        onFailure: stop\n"
                + "  - name: rounds\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var second = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new TimerClock([TimeSpan.FromMinutes(1), DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain]);
        var breaks = 0;

        var runner = BesideAfterAnUpdate(FlowStepResult.Ended(passed: true, HarnessExit.Success), out var plan, out var watch);
        var first = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("beside", async (run, cancellationToken) =>
            {
                // The first attempt's runner hears no stop and goes on; a later one runs until the run is stopped.
                if (run.Attempt == 1)
                {
                    return await first.Hand().ConfigureAwait(false);
                }

                second.TrySetResult(run.Attempt);
                await new StepStarts.Gate(runner.Starts).Hand(cancellationToken).ConfigureAwait(false);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("breaker", _ => Interlocked.Increment(ref breaks) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "the breaker breaks once")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var told = new FirstTelling(records, () => harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside") is null ? null
                : harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.beside").State);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: told, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var session = await BesideStartedAsync(coordinator, runner, harness, layout, plan, watch);

            // The first attempt passes its time limit and the drain's bound, its runner going on: it fails and asks.
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            await clock.AdvanceAsync(TimeSpan.FromMinutes(1));
            await clock.WaitingAsync().WaitAsync(Bound, Token);
            await clock.AdvanceAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);

            // A person's retry makes the second attempt, which waits on the claim the first's runner keeps.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "retry", null, out _));
            session = coordinator.RunAsync(Token);
            await UntilAsync(() => WaitsOnTheClaim(), "the second attempt never waited on the first runner's claim");

            if (drawnAgain)
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync(coordinator.OpenQuestions.Single(question => question.Kind == "pause").Id, "go")));
                Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
                session = coordinator.RunAsync(Token);
                await UntilAsync(() => WaitsOnTheClaim(), "the step drawn again never waited on the first runner's claim");
            }

            Assert.Null(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside"));

            // The first runner ends: what its prompt told is recorded before the second attempt starts, which says nothing yet.
            told.Looks = true;
            first.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(2, await second.Task.WaitAsync(Bound, Token));
            await UntilAsync(() => harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside") is not null, "what the first attempt's prompt told was never recorded");
            var recorded = Assert.Single(harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside")!);
            Assert.Equal(("u1", FlowStepTold.InAPrompt), (recorded.Update, recorded.How));

            // The second attempt's prompt read the update too, and its runner says so a second later: told once, when the
            // first attempt's runner said it, however many attempts read it.
            await clock.AdvanceAsync(TimeSpan.FromSeconds(1));
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
            Assert.Equal([recorded], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.beside")!);

            // The write that put it on the disk was the telling's own, the second attempt still to start.
            Assert.Equal(nameof(FlowInstanceState.NotStarted), told.Stood);
        }

        bool WaitsOnTheClaim() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.beside") is { State: nameof(FlowInstanceState.NotStarted), WaitsOn: ["a claim"] };
    }

    /// <summary>The run's records, and how the step told stood, as the records on the disk say it, once the first write that put its telling there was made.</summary>
    /// <param name="inner">The run's records.</param>
    /// <param name="stands">How the step stands on the disk; null while no telling of it is there.</param>
    private sealed class FirstTelling(IFlowRecords inner, Func<string?> stands) : RecordsOver(inner)
    {
        private volatile bool _looks;

        /// <summary>Whether the disk is looked at after each write: set where a telling may come from then on.</summary>
        public bool Looks
        {
            get => _looks;
            set => _looks = value;
        }

        /// <summary>How the step stood at that write; null where none was made.</summary>
        public string? Stood { get; private set; }

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (Looks)
            {
                Stood ??= stands();
            }
        }
    }

    /// <summary>
    /// The runner of the flow two planning steps follow, a plan update telling their scope while the first works: the step
    /// after it, 'beside', starts with the update in its prompt and answers <paramref name="beside"/>.
    /// </summary>
    /// <param name="beside">What 'beside' answers.</param>
    /// <param name="plan">Completes the plan.</param>
    /// <param name="watch">Completes the first planning step.</param>
    private static FakeRunner BesideAfterAnUpdate(FlowStepResult beside, out StepStarts.Gate<FlowStepResult> plan, out StepStarts.Gate<FlowStepResult> watch)
    {
        var runner = new FakeRunner();
        var planned = plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watched = watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);

        return runner
            .OnAsync("plan", (run, cancellationToken) => planned.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning", "whoever works in the planning block reads this")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watched.Hand(cancellationToken))
            .On("beside", beside);
    }

    /// <summary>
    /// Drives the run of <see cref="BesideAfterAnUpdate"/> until 'beside' has started: the plan asked and answered, the
    /// update offered and done while the first planning step works, then that step ended. The session it starts in runs under
    /// <c>ending</c>, or the test's own token where none is given.
    /// </summary>
    /// <returns>The session 'beside' runs in.</returns>
    private static async Task<Task<FlowSessionEnd>> BesideStartedAsync(FlowCoordinator coordinator, FakeRunner runner, HarnessFactory harness, OrchestratorLayout layout, StepStarts.Gate<FlowStepResult> plan, StepStarts.Gate<FlowStepResult> watch, CancellationToken? ending = null)
    {
        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

        var session = coordinator.RunAsync(ending ?? Token);
        await runner.StartedAsync("planning.plan");
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the planning scope")));
        plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
        await runner.StartedAsync("planning.watch");
        _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
        watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await runner.StartedAsync("planning.beside");
        return session;
    }

    /// <summary>
    /// The run's records, but for the first write of <paramref name="step"/>'s record that leaves it running and says no more
    /// - the write that records what told it - which throws <paramref name="failure"/> in its place, as a full disk would,
    /// and is said to be owed until one of that step is written.
    /// </summary>
    /// <param name="inner">The run's records.</param>
    /// <param name="step">The step, by its spelling.</param>
    /// <param name="failure">What the failed write throws.</param>
    private sealed class TellingsWriteFails(IFlowRecords inner, string step, Exception failure) : RecordsOver(inner)
    {
        private readonly StepsOwed _owed = new();
        private bool _failed;

        public override bool Owes(string instance) => _owed.Owes(instance) || base.Owes(instance);

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (!_failed
                && kind == FlowChangeKind.Step
                && snapshot.Said(instance) == step
                && from == nameof(FlowInstanceState.Running)
                && to == nameof(FlowInstanceState.Running)
                && detail is null)
            {
                _failed = true;
                throw _owed.Refused(instance, failure);
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            _owed.Written(instance);
        }
    }

    /// <summary>
    /// A told piece that reaches no step when the pieces are placed is not delivered, and recorded with why: the work it
    /// named had ended meanwhile, no reason step is at work in it though it has not ended - here a machine step that runs -
    /// or it is no id of the run. Red where work still running is said to have ended.
    /// </summary>
    [Fact]
    public async Task AToldPieceNamingNothingUnderWay_IsNotDelivered_AndRecordedWithWhy()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow + "\n  - name: slow\n    type: ci-read\n    dependsOn: [ask]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner();
        var plan = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var watch = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var beside = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("plan", (run, cancellationToken) => plan.Hand(cancellationToken))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("planning.plan", "too late for the plan"), Told("slow", "no reason step works here"), Told("rounds.items[2].build", "no such work")),
                Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("watch", (run, cancellationToken) => watch.Hand(cancellationToken))
            .OnAsync("beside", (run, cancellationToken) => beside.Hand(cancellationToken));
        var slow = runner.Hold("slow");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment is handed to the session that holds the plan, and its release wakes the run: the watchers
            // are in flight when the pieces are placed, and neither is named by one; so is the machine step one names.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("slow");
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell what is not there")));

            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            await runner.StartedAsync("planning.watch");
            await runner.StartedAsync("planning.beside");

            var update = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            // One piece named the plan's own ended work, one a machine step that runs still and one an id no step of the
            // run carries: none was delivered, each said with why, and the watchers in flight were sent nothing.
            Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "slow").State);
            Assert.Equal(
                [
                    ("planning.plan", "'planning.plan' had ended meanwhile: a step that goes on there later, if one does, reads it in its prompt"),
                    ("slow", "no reason step is at work in 'slow' now: one that starts or goes on there later reads it in its prompt"),
                    ("rounds.items[2].build", "'rounds.items[2].build' is no id of the run: a told piece names work under way, as the planning step's prompt listed it"),
                ],
                update.NotDelivered!.Select(one => (one.For, one.Why)));
            Assert.Empty(update.Told ?? []);
            Assert.Equal(["planning.beside", "planning.watch"], update.NotConcerned!.Order(StringComparer.Ordinal));

            watch.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.Ends(session);

            Assert.True(FlowRunStatus.Done == (await DriveAsync(coordinator)).Status);
        }
    }

    /// <summary>
    /// Work a plan update owes to a loop at its bound is carried to its next iteration whatever its until says: one
    /// iteration is added for the update, published and kept in the update's entry, the work joins that iteration at
    /// the check that opens the round - over the round's own items and the owed one as one list - and the report and
    /// list-orchestrator say every piece, where it was carried out and how that ended, and the iteration added.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopAtItsBound_IsCarriedToTheNextIteration_AnIterationAdded()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Looped());
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The first round runs and ends, the loop's until reads false at its bound of one, and the run pauses on
            // the question its bound asks: the round has ended, and the amendment is taken there.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            await DriveAsync(coordinator, held: "loopBound");
            Assert.NotNull(coordinator.OpenQuestions.SingleOrDefault(asked => asked.Kind == "loopBound"));

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");

            // The next session plans the update whole, still paused on the question the loop's bound asked, and once
            // it is done the loop runs the iteration the work is owed to.
            _ = await DriveAsync(coordinator, held: "loopBound");

            // The update is planned whole, and its piece - a third item no round of the run carries - is owed to the
            // loop's next iteration.
            var owed = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal("the next iteration of 'rounds'", owed.ThePieces.Single().OwedTo);

            // The loop runs again whatever its until says: one iteration is added for the update - of the one
            // amend.maxAddedIterations allows - the owed item joins the second round at the check that opens it, and
            // the run goes on to done.
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal("rounds#2", update.AddedIteration);

            var events = SpeltRun.ReadEvents(layout).Events;
            Assert.Equal(
                ["iteration 2 of 'rounds' was added for update u1: the run has been given 1 of the 1 amend.maxAddedIterations allows"],
                events.Where(written => written.Kind == "iterationAdded").Select(written => written.Detail));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            var built = steps.Values.Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done)).ToList();
            var names = built.Select(built => (built.Item as JsonObject)?["name"]?.GetValue<string>()).OrderBy(name => name, StringComparer.Ordinal).ToList();
            Assert.Equal(["one", "one", "three"], names);

            // The report says every piece, where it was carried out and how that ended, and the iteration added; and
            // so does the listing.
            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            var report = File.ReadAllText(layout.ReportFile);

            Assert.Equal(LoopReport, UpdatesSectionOf(report));

            var listed = OrchestrationReports.List(
                [new OrchestratorInventory(
                    layout,
                    new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = DateTimeOffset.UtcNow, Parallel = 4 },
                    [],
                    [],
                    [],
                    new FlowRunInventory(harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), new FlowEngineState(FlowEngineState.None, null, []), harness.OrchestrationStore.ReadFlowUpdates(layout)))],
                questions: false,
                json: false);

            // The listing says the iteration added, and the piece - ended - is not among what it holds open.
            Assert.Equal(["  plan update u1 (amendment): done", "    round 2 of 'rounds' was added for update u1"], UpdateLinesOf(listed));
        }
    }

    /// <summary>
    /// A session that takes as many plan updates as it is long - each done, each owing the loop at its bound a work item of
    /// its own, carried by an iteration added for it, which then runs - costs what its length does: what an update's end
    /// may take back is found among the added iterations that stand and are not made (none here: each ran before the next
    /// update came), never by looking through every iteration the run's updates added. Each step counted
    /// (<see cref="LinearWork.HoldsAsync"/>), each operation of an ordered set once, never a clock; the iterations, updates and questions of the sizes counted all
    /// spell their numbers in two digits, so no text grows unevenly between them. Whether an iteration added waits to open is
    /// asked of those not made alone (<c>FlowCoordinator.AddedRounds</c>), whether the run is past its work items of the
    /// newest iteration's rounds alone (<c>FlowUpdateGates.Refused</c>), and the request each planning reads is the one text
    /// kept as it is amended (<c>FlowAmendedInput</c>) - red where any of them goes through every iteration added, every
    /// round run or every amendment taken. The scopes the run opens grow with its
    /// length too: the newest scope of the planning step's group is read among that place's alone
    /// (<c>FlowCoordinator.NewestPlanScope</c>), and a pass settles the scopes an update brings to rest among those alone
    /// (<c>FlowCoordinator.ScopesEnding</c>) - red where either looks through every scope the run opened, at each update or
    /// each pass. Every update owes the one loop, so what the loop is owed is read from the first update not past owing it
    /// (<c>FlowInstance.OwingFrom</c>) - red where every update that ever owed the loop is looked at, at each update's end
    /// and at each iteration's.
    /// </summary>
    [Fact]
    public async Task ASessionOfAsManyPlanUpdatesAsItIsLong_EachAddingAnIteration_CostsWhatItsLengthDoes()
    {
        var made = new List<(TempDirectory Temp, HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records, int Updates)>();

        try
        {
            _ = await LinearWork.HoldsAsync(
                updates =>
                {
                    var temp = new TempDirectory();
                    var parsed = Parse(Looped());
                    var definition = parsed with { Amend = parsed.Amend! with { MaxAddedIterations = 100 } };
                    var (harness, layout, records) = Records("r1", temp.Path, definition);
                    made.Add((temp, harness, layout, records, updates));
                    var planned = 0;

                    // Each update adds a work item of its own to a plan of two, so no plan grows with the session; the round
                    // of each iteration added holds only the work owed it.
                    var runner = new FakeRunner()
                        .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
                        .On("planupdate", _ =>
                        {
                            var added = Item($"x{Interlocked.Increment(ref planned).ToString("00", System.Globalization.CultureInfo.InvariantCulture)}");
                            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", added, "a work item more")), Item("one"), added.DeepClone()));
                        })
                        .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                        {
                            ["ok"] = true,
                            ["problems"] = new JsonArray(),
                            ["items"] = UnionOf(run),
                        }))
                        .On("item-check", run =>
                        {
                            var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();
                            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                            {
                                ["ok"] = true,
                                ["problems"] = new JsonArray(),
                                ["items"] = run.Spelling.StartsWith("rounds#1.", StringComparison.Ordinal) ? UnionOf(run) : owed.DeepClone(),
                            });
                        });
                    var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

                    return async () =>
                    {
                        _ = await coordinator.EndsAsync(Token);
                        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                        _ = await DriveAsync(coordinator, held: "loopBound");

                        // Each update is handed over while the loop's bound asks, planned, done, and carried by an iteration
                        // added for it, which runs to the loop's bound again: all in the one engine.
                        for (var at = 0; at < updates; at++)
                        {
                            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("one more work item", "amend-orchestrator-request", out var problem), problem ?? "taken");
                            _ = await DriveAsync(coordinator, held: "loopBound");
                        }

                        var end = await DriveAsync(coordinator);
                        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                    };
                },
                size: 12,
                operations: true);

            // Every update was done and carried by the iteration it added, and none was taken back.
            foreach (var (_, harness, layout, _, updates) in made)
            {
                Assert.Equal(
                    [.. Enumerable.Range(1, updates).Select(at => (FlowUpdateIds.Of(at), FlowUpdateStates.Done, (string?)$"rounds#{(at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}", (string?)null))],
                    UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.AddedIteration, update.AddedWithdrawnBy)));
            }
        }
        finally
        {
            foreach (var (temp, _, _, records, _) in made)
            {
                records.Dispose();
                temp.Dispose();
            }
        }
    }

    /// <summary>
    /// A session whose outer loop runs as many iterations as the session is long, each with a loop of its own around the round
    /// of work items that ends done, and a plan update handed in each once that loop has ended - its changed work item owed
    /// to that loop's next iteration, which runs again for it before the next is handed - costs what its length does: what
    /// each update's end carries is found from the updates that owe work still, each by the loops it came to owe
    /// (<c>FlowRunKept.OwedBy</c>), never by looking through every loop an update ever owed work, one more with each update.
    /// Each step counted (<see cref="LinearWork.HoldsAsync"/>), never a clock; the iterations, updates and questions of the
    /// sizes counted all spell their numbers in two digits, and the plan keeps its one work item, so no text grows unevenly
    /// between them. Red where every loop ever owed work is looked through at each update's end.
    /// </summary>
    [Fact]
    public async Task ASessionOfAsManyLoopsOwedWorkAsItIsLong_EachByAnUpdateOfItsOwn_CostsWhatItsLengthDoes()
    {
        var made = new List<(TempDirectory Temp, HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records, int Updates)>();

        try
        {
            _ = await LinearWork.HoldsAsync(
                updates =>
                {
                    var temp = new TempDirectory();
                    var definition = Parse(LoopsInALoop(updates), add: "outer.rounds.items.build", change: "outer.rounds.items.rebuild", remove: "outer.rounds.items.withdraw");
                    var (harness, layout, records) = Records("r1", temp.Path, definition);
                    made.Add((temp, harness, layout, records, updates));
                    var planned = 0;

                    // Each update changes the plan's one work item, so no plan grows with the session.
                    var runner = new FakeRunner()
                        .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
                        .On("planupdate", _ =>
                        {
                            var differently = Item("one");
                            differently["title"] = $"The one item, version {Interlocked.Increment(ref planned).ToString("00", System.Globalization.CultureInfo.InvariantCulture)}";
                            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("changed", differently.DeepClone(), "the one item is done differently")), differently));
                        })
                        .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                        {
                            ["ok"] = true,
                            ["problems"] = new JsonArray(),
                            ["items"] = UnionOf(run),
                        }))
                        .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                        {
                            ["ok"] = true,
                            ["problems"] = new JsonArray(),
                            ["items"] = UnionOf(run),
                        }));
                    var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

                    return async () =>
                    {
                        // Each iteration of the outer loop runs its own loop, which ends done, and its audit asks: the update
                        // is handed there, planned, done and carried by that loop running again, all before the audit is
                        // answered and the outer loop goes on.
                        for (var at = 0; at < updates; at++)
                        {
                            _ = await ToTheAuditAsync(coordinator);
                            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item differently", "amend-orchestrator-request", out var problem), problem ?? "taken");
                            var audit = await ToTheAuditAsync(coordinator);
                            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out var refused), refused);
                        }

                        var end = await DriveAsync(coordinator);
                        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                    };
                },
                size: 12);

            // Every update was done and carried by the second iteration of the loop of the outer iteration it was handed in.
            foreach (var (_, harness, layout, _, updates) in made)
            {
                Assert.Equal(
                    [.. Enumerable.Range(1, updates).Select(at => (FlowUpdateIds.Of(at), FlowUpdateStates.Done, (string?)$"outer#{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}.rounds#2.items[0]"))],
                    UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.ThePieces.Single().Placed)));
            }
        }
        finally
        {
            foreach (var (temp, _, _, records, _) in made)
            {
                records.Dispose();
                temp.Dispose();
            }
        }
    }

    /// <summary>
    /// The flow of <see cref="ASessionOfAsManyLoopsOwedWorkAsItIsLong_EachByAnUpdateOfItsOwn_CostsWhatItsLengthDoes"/>: a
    /// plan, and an outer loop of <paramref name="iterations"/> iterations, each holding a loop around the round of work
    /// items that ends done at its first iteration - its until reads true - and an audit after it. No step but the audit
    /// asks, so the questions of a session are as many as its iterations.
    /// </summary>
    /// <param name="iterations">How many iterations the outer loop runs.</param>
    private static string LoopsInALoop(int iterations)
    {
        var count = iterations.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $$"""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    resume: plan
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'planning.plan.latest.items'
                    scope: 'planning.plan.latest.scope'
                    dependsOn: [plan]
              - name: outer
                dependsOn: [planning]
                repeat:
                  until: 'iteration == {{count}}'
                  maxIterations: {{count}}
                steps:
                  - name: rounds
                    repeat:
                      until: 'true'
                      maxIterations: 3
                    steps:
                      - name: item-check
                        type: validate-plan
                        items: 'planning.plan.latest.items'
                      - name: items
                        dependsOn: [item-check]
                        forEach: 'item-check.items'
                        steps:
                          - name: build
                            type: reason
                            agent: builder
                            prompt: build.md
                            outputs: out.json
                          - name: rebuild
                            type: reason
                            agent: builder
                            prompt: rebuild.md
                            outputs: out.json
                          - name: withdraw
                            type: reason
                            agent: builder
                            prompt: withdraw.md
                            outputs: out.json
                  - name: audit
                    type: pause
                    question: anything else?
                    options: [stay, go]
                    dependsOn: [rounds]
            """;
    }

    /// <summary>
    /// A session that adds a round to a work-item group at the flow's top level for each plan update handed to it, each with a
    /// work item of its own, costs what its length does: one scope holds every round, and the check each update's end may draw
    /// again is the newest the run made, one look however many it made (<c>FlowCoordinator.CheckToOpenFrom</c>) - and each check
    /// is handed a look at the names the rounds carry, never those names, one more with each round (<see cref="FlowNames"/>). Each step counted
    /// (<see cref="LinearWork.HoldsAsync"/>), each operation of an ordered set once, never a clock; the rounds and updates of the sizes counted all spell their
    /// numbers alike, and the plan keeps two work items, so no text grows unevenly between them. Red where the checks of every
    /// round are looked through at each update's end, or where the names every round carries are gone over at each check, or
    /// where each session's end - one an update - sorts and spells again every failure the run passed over or something took,
    /// rather than taking the order it keeps of them (<see cref="FlowRunKept.FailedByEnd"/>, <see cref="FlowRunKept.HandledByEnd"/>), or
    /// where each update's hold, rising and lifting, asks again every step room alone holds - the making of each failed round's
    /// item agents, one more an update - rather than holding the steps it does not cover whole, or where each session's start
    /// looks again at every group the run holds open - the item of each update's work, waiting for room to make its agent -
    /// rather than at what turned (<c>FlowSchedule.SessionBegan</c>), or where each turn of the loop, failing again over each
    /// iteration an update adds, goes through every iteration it holds rather than its newest (<c>FlowCoordinator.ChildrenLeftOf</c>), or
    /// where a loop put in progress again for an update goes through every question it was ever asked rather than those open
    /// (<c>FlowCoordinator.OpenQuestionsOf</c>), or
    /// where an asking of the advisor is taken as its thread ends it rather than as the loop reads its end - a pass of the loop
    /// more or fewer as the pool has it (<c>Advising.Ended</c>). So it is of rounds that each end failed in an iteration of
    /// their own, the loop's failure passed over, until the room for open agents is spent - each failed item's agent never
    /// dropped, two of them by the third round - and from then on of work each update adds to the round that waits for room,
    /// never opening another; and of iterations every other one of which fails at the check itself, no round ever opened from
    /// it, the work it was owed carried by the next.
    /// </summary>
    /// <param name="failing">Whether each round is an iteration of its own that fails, rather than one of a scope that holds every round.</param>
    /// <param name="atTheCheck">Whether every other iteration fails at the check that opens its round, and the others end done, rather than each at its work items.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ASessionThatAddsARoundInOneScopeForEachUpdate_EachWithAWorkItemOfItsOwn_CostsWhatItsLengthDoes(bool failing, bool atTheCheck)
    {
        var made = new List<(TempDirectory Temp, HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records, int Updates)>();

        try
        {
            _ = await LinearWork.HoldsAsync(
                updates =>
                {
                    var temp = new TempDirectory();
                    var parsed = failing ? Parse(FailingLoop()) : Parse(RoundsAtTheTop, add: "items.build", change: "items.rebuild", remove: "items.withdraw");
                    var definition = parsed with { Amend = parsed.Amend! with { MaxAddedIterations = 100 } };
                    var (harness, layout, records) = Records("r1", temp.Path, definition);
                    made.Add((temp, harness, layout, records, updates));
                    var planned = 0;
                    var opened = 0;

                    FlowStepResult Checked(FlowStepRun run)
                        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) });

                    var runner = new FakeRunner()
                        .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
                        .On("planupdate", _ =>
                        {
                            var added = Item($"x{Interlocked.Increment(ref planned).ToString("00", System.Globalization.CultureInfo.InvariantCulture)}");
                            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", added, "a work item more")), Item("one"), added.DeepClone()));
                        })
                        .On("build", _ => failing && !atTheCheck ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed) : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                        .On("check", Checked)
                        .On("item-check", run => atTheCheck && Interlocked.Increment(ref opened) % 2 == 0 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed) : Checked(run));

                    // Each asking of the advisor ends where the session asks it, as every step's runner answers where it is
                    // asked: what the loop reads arrives in the order the run makes it, never in one the pool's timing chose,
                    // so each size counts the same work every time it is run.
                    var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), startAsking: asking => asking());

                    return async () =>
                    {
                        // Each update is handed over once the last round has ended, at the audit after it, and carried by a round
                        // added for it, which ends before the next is handed.
                        for (var at = 0; at < updates; at++)
                        {
                            _ = await ToTheAuditAsync(coordinator);
                            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("one more work item", "amend-orchestrator-request", out var problem), problem ?? "taken");
                        }

                        var audit = await ToTheAuditAsync(coordinator);
                        Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out var refused), refused);
                        var end = await DriveAsync(coordinator);
                        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                    };
                },
                size: 10,
                operations: true);

            // Every update was done, and its work item placed in the round added for it - or, the room for open agents spent,
            // in the round that waits for it, which no update after it adds one beside.
            foreach (var (_, harness, layout, _, updates) in made)
            {
                Assert.Equal(
                    [.. Enumerable.Range(1, updates).Select(at => (FlowUpdateIds.Of(at), FlowUpdateStates.Done, failing && !atTheCheck && at > 2 ? null : (string?)$"{(failing ? "rounds#" : "items+")}{(at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}", true))],
                    UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.AddedIteration, update.ThePieces.Single().Placed is not null)));
            }
        }
        finally
        {
            foreach (var (temp, _, _, records, _) in made)
            {
                records.Dispose();
                temp.Dispose();
            }
        }
    }

    /// <summary>The flow of <see cref="Looped"/> whose loop passes its failure over, and an audit after it, where a plan update finds the loop ended.</summary>
    private static string FailingLoop()
        => Looped().Replace(
            "  - name: rounds\n    dependsOn: [planning]\n",
            "  - name: rounds\n    dependsOn: [planning]\n    onFailure: continue\n",
            StringComparison.Ordinal)
            + "\n  - name: audit\n    type: pause\n    question: anything else?\n    options: [stay, go]\n    dependsOn: [rounds]";

    /// <summary>
    /// The flow of <see cref="ASessionThatAddsARoundInOneScopeForEachUpdate_EachWithAWorkItemOfItsOwn_CostsWhatItsLengthDoes"/>: a
    /// plan, then at the flow's top level the check that opens the rounds, the work-item group and an audit after it.
    /// </summary>
    private const string RoundsAtTheTop = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: planning
            steps:
              - name: plan
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'planning.plan.latest.items'
                scope: 'planning.plan.latest.scope'
                dependsOn: [plan]
          - name: item-check
            type: validate-plan
            items: 'planning.plan.latest.items'
            dependsOn: [planning]
          - name: items
            dependsOn: [item-check]
            forEach: 'item-check.items'
            steps:
              - name: build
                type: reason
                agent: builder
                prompt: build.md
                outputs: out.json
              - name: rebuild
                type: reason
                agent: builder
                prompt: rebuild.md
                outputs: out.json
              - name: withdraw
                type: reason
                agent: builder
                prompt: withdraw.md
                outputs: out.json
          - name: audit
            type: pause
            question: anything else?
            options: [stay, go]
            dependsOn: [items]
        """;

    /// <summary>
    /// Drives the run of <see cref="LoopsInALoop"/> on, answering every question it reaches but its audit's, until the
    /// audit's question is the only one open: that one, left unanswered.
    /// </summary>
    private static async Task<FlowQuestion> ToTheAuditAsync(FlowCoordinator coordinator)
    {
        for (var sessions = 0; ; sessions++)
        {
            // A run that asks without end fails the test, saying what it kept asking, rather than holding it for ever.
            Assert.True(sessions < 50, $"the run kept asking: {string.Join("; ", coordinator.OpenQuestions.Select(asked => $"{asked.Id} ({asked.Kind}) {asked.Problem}"))}");

            _ = await coordinator.EndsAsync(Token);
            var open = coordinator.OpenQuestions.ToList();

            if (open is [var only] && IsTheAudit(only))
            {
                return only;
            }

            foreach (var asked in open.Where(asked => !IsTheAudit(asked)))
            {
                Assert.True(coordinator.TryAnswer(asked.Id, asked.Kind == "loopBound" ? "accept" : "go", null, out _), asked.Problem);
            }
        }

        static bool IsTheAudit(FlowQuestion asked) => asked.Problem.StartsWith("anything else?", StringComparison.Ordinal);
    }

    /// <summary>
    /// Work a plan update owes to a loop that decides after a step of its own is carried the same way where that step
    /// ends at the loop's bound: the decision read there has the iteration the work is owed added first, as an
    /// iteration's end would, and the loop goes on to it - never asking its bound over work the update owes it.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopThatDecidesAtItsReview_AtItsBound_IsCarriedByAnIterationAdded()
    {
        using var temp = new TempDirectory();
        var flow = Flow.ReplaceLineEndings("\n");
        const string Rounds = "  - name: rounds\n    dependsOn: [planning]\n    steps:";
        Assert.Contains(Rounds, flow, StringComparison.Ordinal);
        var definition = Parse(
            flow.Replace(Rounds, "  - name: rounds\n    dependsOn: [planning]\n    repeat:\n      until: 'false'\n      maxIterations: 1\n      decideAfter: review\n    steps:", StringComparison.Ordinal)
                + "\n      - name: review\n        type: pause\n        question: reviewed?\n        options: [stay, go]\n        dependsOn: [items]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The first round runs and ends, and the iteration's review - its deciding step - asks: the amendment is
            // taken there, and planned whole while the review waits, its piece owed to the loop's next iteration.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var review = await UntilAskedAsync(coordinator, "reviewed?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await DriveAsync(coordinator, held: "pause");

            var owed = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal("the next iteration of 'rounds'", owed.ThePieces.Single().OwedTo);

            // The review ends at the loop's bound: the iteration the work is owed is added, and the loop goes on to it.
            Assert.True(coordinator.TryAnswer(review.Id, "go", null, out _));
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            Assert.Equal("rounds#2", UpdatesOf(harness, layout).Updates.Single().AddedIteration);
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Contains(steps, step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done) && (step.Item as JsonObject)?["name"]?.GetValue<string>() == "three");
        }
    }

    /// <summary>
    /// The flow of <see cref="Flow"/> whose round of work items sits in a repeat that decides at a review after its work
    /// items: <paramref name="until"/> is its until, read there, and <paramref name="bound"/> its maxIterations; with
    /// <paramref name="audited"/> an audit follows the loop, where a plan update finds it ended.
    /// </summary>
    private static string DecidedAtItsReview(string until, int bound, bool audited, string? leftover = null)
        => Flow.Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            $"  - name: rounds\n    dependsOn: [planning]\n    repeat:\n      until: '{until}'\n      maxIterations: {bound.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n      decideAfter: review{(leftover is null ? string.Empty : $"\n      leftover: '{leftover}'")}\n    steps:",
            StringComparison.Ordinal)
            + "\n      - name: review\n        type: pause\n        question: reviewed?\n        options: [stay, go]\n        dependsOn: [items]"
            + (audited ? "\n  - name: audit\n    type: pause\n    question: anything else?\n    options: [stay, go]\n    dependsOn: [rounds]" : string.Empty);

    /// <summary>The runner of the deciding-review tests: one item planned, and an update that adds a third, each check passing what it reads.</summary>
    private static FakeRunner AddingAThirdItem()
        => new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

    /// <summary>
    /// Work a plan update owes a loop that ended at its decision - its until read true at its review - is carried all the
    /// same, as it is for a loop that ended at an iteration's end: the decision gives way to the work, which runs the loop
    /// again to its next iteration, and the iteration's own record says the loop went on there. Never a loop that runs
    /// again only to end at the decision it had already read, the piece owed for ever.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopThatEndedAtItsDecision_IsCarriedToItsNextIteration()
    {
        using var temp = new TempDirectory();
        var definition = Parse(DecidedAtItsReview("true", bound: 3, audited: true));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingAThirdItem(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs, its review ends the loop where it decides, and the audit after the loop asks: the
            // amendment is taken there.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");
            var ended = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Done), FlowLoopDecision.Ends), (ended["rounds"].State, ended["rounds#1"].Decided?.To));

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            // The piece joined the loop's next iteration, below its bound, with no iteration added; the first
            // iteration's decision gave way to it, and the second iteration ended the loop at its own review.
            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal(("the next iteration of 'rounds'", "rounds#2.items[1]"), (piece.OwedTo, piece.Placed));
            Assert.Null(update.AddedIteration);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Done), "three"), (steps["rounds#2.items[1].build"].State, (steps["rounds#2.items[1].build"].Item as JsonObject)?["name"]?.GetValue<string>()));
            Assert.Equal([FlowLoopDecision.GoesOn, FlowLoopDecision.Ends], new[] { "rounds#1", "rounds#2" }.Select(iteration => steps[iteration].Decided?.To));
            Assert.Equal(nameof(FlowInstanceState.Done), steps["rounds"].State);
            Assert.DoesNotContain("rounds#3", steps.Keys, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// A loop that ended leaving something - its bound accepted with its until still false - and runs again for work a
    /// plan update owes it holds nothing it left while it runs, and where it then ends with its until true it left nothing:
    /// its record, what <c>run.leftover</c> reads and the report say no leftover, never what the first end left for work
    /// the last review found done.
    /// </summary>
    [Fact]
    public async Task ALoopThatEndedLeavingAndRunsAgain_EndingCleanLeavesNothing()
    {
        using var temp = new TempDirectory();
        var definition = Parse(DecidedAtItsReview("review.answer == ''stay''", bound: 1, audited: true, leftover: "review.answer"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingAThirdItem(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The first round's review goes on with its until false, the bound's question is accepted, and the loop ends
            // leaving what that review said; the audit after it asks, and the amendment is taken there.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");
            var ended = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds");
            Assert.Equal((nameof(FlowInstanceState.Done), "\"go\""), (ended.State, ended.Leftover?.ToJsonString()));

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            // The loop runs again for the owed work, and its second review finds nothing more: its until reads true.
            var review = await UntilAskedAsync(coordinator, "reviewed?");
            Assert.Null(coordinator.Instances["rounds"].Leftover);
            Assert.True(coordinator.TryAnswer(review.Id, "stay", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            // It ended with its until true and left nothing: the instance run.leftover reads, its record, and the report.
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Done), FlowLoopDecision.Ends), (steps["rounds"].State, steps["rounds#2"].Decided?.To));
            Assert.Null(coordinator.Instances["rounds"].Leftover);
            Assert.Null(steps["rounds"].Leftover);

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            var report = File.ReadAllText(layout.ReportFile);
            Assert.DoesNotContain("## What the run's loops left", report, StringComparison.Ordinal);
            Assert.DoesNotContain("loop rounds left:", report, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Work a plan update owes a loop that asked at its bound where its review decided is carried by the iteration added
    /// for it: the question is withdrawn, the decision it was asked for goes on in the iteration's own record, and the loop
    /// makes the added iteration - never one left running with its question gone and nothing to carry it on.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopThatAskedAtItsDecision_WithdrawsTheQuestion_AndIsCarriedByAnIterationAdded()
    {
        using var temp = new TempDirectory();
        var definition = Parse(DecidedAtItsReview("false", bound: 1, audited: false));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingAThirdItem(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The first round runs, its review ends at the loop's bound of one, and the loop asks there: the amendment
            // is taken with that question open.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await DriveAsync(coordinator, held: "loopBound");
            var bound = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal("loopBound", bound.Kind);
            Assert.Equal(FlowLoopDecision.Asks, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds#1").Decided?.To);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await DriveAsync(coordinator, held: "loopBound");
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            // The question was withdrawn for the iteration added and never asked again of the first iteration: the
            // only other bound question is the added iteration's own, at its review. The first iteration's decision
            // went on, and the owed item was built in the added iteration.
            var bounds = harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "loopBound").ToList();
            Assert.Equal(
                [("withdrawn", string.Empty), ("answered", "accept")],
                bounds.Select(question => (question.State, string.Join("/", question.Answers.Select(answer => answer.Answer)))));
            Assert.Equal(bound.Id, bounds[0].Id);
            Assert.Equal("rounds#2", UpdatesOf(harness, layout).Updates.Single().AddedIteration);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal([FlowLoopDecision.GoesOn, FlowLoopDecision.EndsLeaving], new[] { "rounds#1", "rounds#2" }.Select(iteration => steps[iteration].Decided?.To));
            Assert.Contains(steps.Values, step => step.Instance.StartsWith("rounds#2.", StringComparison.Ordinal) && step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done) && (step.Item as JsonObject)?["name"]?.GetValue<string>() == "three");
        }
    }

    /// <summary>
    /// A reason step that a piece of an update ends in order is told its piece first, as the lead of the handoff
    /// question it is asked: what changed the plan, the piece's lines, and the sentence that its step ends here and
    /// another goes on from where it leaves the work.
    /// </summary>
    [Fact]
    public async Task AReasonStepEndedInOrder_IsToldItsPieceFirst_AsTheLeadOfItsHandoffQuestion()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Inside, add: "planning.items.build", change: "planning.items.rebuild", remove: "planning.items.withdraw", then: null);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var runs = 0;

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently"), Told("planning.plan", "too late for the plan")),
                again)))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        // The carrier of a piece runs under the add step's own declaration, whatever kind its instance is of, so the
        // async script is keyed by the member name: its first run stands in flight until the update ends it in order,
        // and the visit made again runs to its end.
        runner.OnAsync("build", async (run, cancellationToken) =>
        {
            // The first visit's carrier stands in flight until the update ends it in order; the visit that is made
            // again runs to its end.
            if (Interlocked.Increment(ref runs) == 1)
            {
                runner.AsyncRuns.Add((run.Spelling, "held"));
                await new StepStarts.Gate(runner.Starts).Hand(cancellationToken).ConfigureAwait(false);
                runner.AsyncRuns.Add((run.Spelling, "released"));
            }
            else
            {
                runner.AsyncRuns.Add((run.Spelling, "again"));
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the item's probe, which asks before the three alternatives: answering it lets the carrier of the
            // added kind start, and the amendment is taken while the run pauses on the probe.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            await DriveAsync(coordinator, held: "pause");
            var probe = coordinator.OpenQuestions.Single(asked => asked.Kind == "pause");
            Assert.Equal("added|", probe.Problem);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(probe.Id, "go", null, out _));

            // The session draws the raised planning step and the carrier together: the carrier is in flight when the
            // changed piece is placed, and it is told its piece first - as the lead of the handoff question - then
            // ended in order and visited again.
            _ = await coordinator.EndsAsync(Token);

            var asked = runner.Tellings.GetValueOrDefault("planning.items[0].build")?.Asked;
            Assert.True(asked is not null, $"the carrier was never asked for its handoff; started: {string.Join(", ", runner.Started)}; async: {string.Join(", ", runner.AsyncRuns.Select(one => $"{one.Instance}:{one.Path}"))}; states: {string.Join(", ", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => $"{step.Instance}={step.State}"))}; events: {string.Join(" | ", SpeltRun.ReadEvents(layout).Events.Select(written => $"{written.Kind}:{written.Instance} {written.From}->{written.To}{(written.Detail is { } detail ? $" ({detail})" : string.Empty)}"))}");
            Assert.Equal("ended for update u1: its work item 'one' is done again, and another goes on from where it leaves the work", asked.Why);
            Assert.Equal(
                """
                The plan this work follows was updated while you worked, and the update changes your work item.
                What changed it: the request was amended on 2026-09-30 16:32:14: "the one item is different"
                For your work item (one):
                - What changed: the one item is done differently
                - Keep: what stays
                - Undo: what is taken back
                - Do instead: what is done instead
                Your step ends here. Do none of this yourself: a step of its own does it, from where you leave the work.
                """,
                asked.Lead);

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.First();
            Assert.Equal(("changed", "planning.items[0]", "planning.items[1].build"), (piece.Kind, piece.Placed, piece.CarriedBy));

            // The carrier this update ended in order was told by its own handoff question, and is no step the update
            // did not concern; the told piece for the plan, which had ended, was not delivered.
            Assert.Empty(update.NotConcerned ?? []);
            Assert.Equal(["planning.plan"], (update.NotDelivered ?? []).Select(one => one.For));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal([("u1", "a message")], harness.OrchestrationStore.ReadSpeltTold(layout, "planning.items[0].build")!.Select(one => (one.Update, one.How)));
        }
    }

    /// <summary>
    /// Work a plan update owes a loop that has ended done - its until read true - is carried all the same: the loop
    /// runs its next iteration, below its bound, with no iteration added, and a changed piece whose item had ended in
    /// the iteration before - owed though the instance that ended bears its name - joins the round there, carried by the
    /// step its kind names, with an added piece beside it where the update has one; the run ends done once they are.
    /// </summary>
    /// <param name="alsoAdded">Whether the update adds a work item beside the one it changes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkOwedToALoopThatEndedDone_IsCarriedToItsNextIteration(bool alsoAdded)
    {
        using var temp = new TempDirectory();
        var definition = Parse(EndedLoop());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var differently = Item("one");
        differently["title"] = "The one item, done differently";
        var scope = new JsonArray(Piece("changed", differently.DeepClone(), "the one item is done differently"));

        if (alsoAdded)
        {
            scope.Add(Piece("added", Item("three"), "the registry is a third work item"));
        }

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: alsoAdded
                ? Concluded((JsonArray)scope.DeepClone(), differently.DeepClone(), Item("three"))
                : Concluded((JsonArray)scope.DeepClone(), differently.DeepClone())))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs and the loop ends done at its first iteration; the audit after it asks, and the amendment is
            // taken there.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds").State);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item differently, and the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            List<(string, string, string?, string?, string?)> placed = [("changed", "one", "the next iteration of 'rounds'", "rounds#2.items[0]", "rounds#2.items[0].build")];

            if (alsoAdded)
            {
                placed.Add(("added", "three", "the next iteration of 'rounds'", "rounds#2.items[1]", "rounds#2.items[1].build"));
            }

            Assert.Equal(placed, update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Placed, piece.CarriedBy)));
            Assert.Null(update.AddedIteration);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(("rounds.items.rebuild", nameof(FlowInstanceState.Done)), (steps["rounds#2.items[0].build"].Step, steps["rounds#2.items[0].build"].State));
            Assert.Equal(
                alsoAdded ? ("rounds.items.build", nameof(FlowInstanceState.Done)) : default((string, string)?),
                steps.TryGetValue("rounds#2.items[1].build", out var added) ? (added.Step, added.State) : default((string, string)?));
            Assert.DoesNotContain("rounds#3", steps.Keys, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Work owed to a loop below its bound is carried by the iteration the loop runs anyway: no iteration is added for
    /// the update, none is said to be, and nothing of what <c>amend.maxAddedIterations</c> allows is used up.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopBelowItsBound_AddsNoIteration()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed());
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The first iteration's round ends, and its review asks: the amendment is taken there, with the loop at the
            // first of its three iterations.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var review = await UntilAskedAsync(coordinator, "reviewed?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(review.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal(("the next iteration of 'rounds'", "rounds#2.items[1]"), (piece.OwedTo, piece.Placed));
            Assert.Null(update.AddedIteration);
            Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, written => written.Kind == "iterationAdded");

            var iterations = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "rounds.item-check").Select(step => step.Instance);
            Assert.Equal(["rounds#1.item-check", "rounds#2.item-check", "rounds#3.item-check"], iterations);
        }
    }

    /// <summary>
    /// Work a plan update owes a work-item group whose round has ended, with no loop around it, is carried by the group
    /// run once more, as an added iteration: one round is added for the update, of the one
    /// <c>amend.maxAddedIterations</c> allows, published and kept in the update's entry; the check that opens the round
    /// runs again, handed the owed work with the round's own items as one list; the round carries the owed work alone,
    /// never the items the round before built; and the report and list-orchestrator say the round added.
    /// </summary>
    [Fact]
    public async Task WorkOwedToAGroupThatHasEnded_WithNoLoopAroundIt_IsCarriedByARoundAdded()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var runner = AddingThree(checks);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs and ends, and the audit after it asks: the amendment is taken there, the round ended and no
            // loop around it.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items").State);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            // One round is added for the update and kept in its entry, and the piece is placed in it, carried and done.
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal("rounds.items+2", update.AddedIteration);
            Assert.Equal(
                [("added", "three", "a round added to 'items'", "rounds.items+2[0]", "rounds.items+2[0].build", "done")],
                update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Placed, piece.CarriedBy, piece.Ended)));

            var events = SpeltRun.ReadEvents(layout).Events;
            Assert.Equal(
                ["round 2 of 'rounds.items' was added for update u1: the run has been given 1 of the 1 amend.maxAddedIterations allows"],
                events.Where(written => written.Kind == "iterationAdded").Select(written => written.Detail));

            // The check that opens the round ran again, handed the owed work - the union check - and the round built
            // the owed item alone; the items the round before built were not built again.
            Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three")], checks);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                [("rounds.items+2[0].build", "three"), ("rounds.items[0].build", "one"), ("rounds.items[1].build", "two")],
                steps.Values
                    .Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done))
                    .Select(step => (step.Instance, (step.Item as JsonObject)?["name"]?.GetValue<string>()))
                    .OrderBy(built => built.Instance, StringComparer.Ordinal));
            Assert.Equal(
                (nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done)),
                (steps["rounds.items"].State, steps["rounds.items+2"].State, steps["rounds"].State));

            // The round added took no other's place: what it builds is work of its own.
            Assert.Equal(("rounds.items+2", "rounds.items+2[0]"), (steps["rounds.items+2"].InPlaceOf, steps["rounds.items+2[0]"].CarriesOn));

            // The report and the listing say the round added.
            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            var report = File.ReadAllText(layout.ReportFile);

            Assert.Equal(GroupReport, UpdatesSectionOf(report));

            var listed = OrchestrationReports.List(
                [new OrchestratorInventory(
                    layout,
                    new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = DateTimeOffset.UtcNow, Parallel = 4 },
                    [],
                    [],
                    [],
                    new FlowRunInventory(harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), new FlowEngineState(FlowEngineState.None, null, []), harness.OrchestrationStore.ReadFlowUpdates(layout)))],
                questions: false,
                json: false);

            Assert.Equal(["  plan update u1 (amendment): done", "    round 2 of 'rounds.items' was added for update u1"], UpdateLinesOf(listed));
        }
    }

    /// <summary>
    /// Work a plan update owes the work-item group with no loop around it, whose round has ended, is never carried into a
    /// visit of a group around it whose failure is still to be decided: here that group took the failure of a member run
    /// after the round while another member is still at work, and what comes of that failure may put a visit in its place
    /// (<c>FlowCoordinator.Stands</c>), so no round is added there - none written into the update's entry, counted against
    /// <c>amend.maxAddedIterations</c> or drawn - the round held until that visit stands again
    /// (<c>FlowCoordinator.CarriedIn</c>). That group ends failed once its other member has, and the run with it, so no
    /// round is ever added. Red where a round is added whatever its scope: the update's entry names the round added inside
    /// the failing visit, and its event is written.
    /// </summary>
    [Fact]
    public async Task WorkOwedToARound_InAGroupWhoseFailureIsStillToBeDecided_AddsNoRoundThere()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FailingAroundTheRound());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = AddingThree([]).On("side", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        var slow = runner.Hold("slow");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);

            // The round has ended, and the group around it has taken the failure of 'side' while 'slow' is at work.
            await UntilStepAsync(harness, layout, "rounds.side", nameof(FlowInstanceState.Failed));
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items").State);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            var done = await UntilAsync(harness, layout, FlowUpdateStates.Done);

            // The update is done, its work owed to a round of the group; none is added in the visit whose failure waits.
            Assert.Equal(["a round added to 'items'"], done.ThePieces.Select(piece => piece.OwedTo));
            Assert.Null(done.AddedIteration);
            Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, written => written.Kind == "iterationAdded");

            _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await coordinator.Ends(session);

            // The group ends failed with the member's failure, and the run with it: the round was never added.
            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Null(UpdatesOf(harness, layout).Updates.Single().AddedIteration);
            Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, written => written.Kind == "iterationAdded");
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance.StartsWith("rounds.items+", StringComparison.Ordinal));
        }

        Assert.Contains(
            "no round added or drawn for it - the loop or the round is held, and carried once that visit stands again",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Work a plan update owes the work-item group with no loop around it, held while the group around its ended round
    /// decided a failure it took (<c>FlowCoordinator.CarriedIn</c>), is carried once that failure is settled with the visit
    /// kept - a handler of the group took it, the group passes it over (<c>onFailure: continue</c>), or a person asked over
    /// it skipped the group (<c>onFailure: pause</c>, <c>skippable</c>): the visit stands again, so the round is added
    /// there though the group has ended failed or skipped, and the group is put in progress again around it, as a loop's
    /// owed work runs the loop again with the group around it. Nothing is added while the handler decides, nor while the
    /// question waits: the round is drawn after. Red where the held round is read past at the group's failed ending: no
    /// round is ever added, and the update stays done owing work nothing carries; where the round is never held, so its
    /// visit standing again wakes nothing; and where a skip a person's answer to its failure made draws nothing more, as
    /// any other skip, so the round is let go.
    /// </summary>
    /// <param name="settled">How the group's failure is settled.</param>
    [Theory]
    [InlineData("a handler")]
    [InlineData("onFailure: continue")]
    [InlineData("a person's skip")]
    public async Task WorkOwedToARound_HeldWhileItsGroupDecidedAFailure_IsAddedThereOnceThatVisitStandsAgain(string settled)
    {
        using var temp = new TempDirectory();
        var handled = settled == "a handler";
        var skipped = settled == "a person's skip";
        var flow = handled
            ? FailingAroundTheRound() + "\n  - name: mend\n    type: orient\n    on:\n      step: rounds\n      outcome: failure"
            : skipped
                ? SkippedAroundTheRound()
                : FailingAroundTheRound().Replace(
                    "  - name: rounds\n    dependsOn: [planning]\n    steps:",
                    "  - name: rounds\n    dependsOn: [planning]\n    onFailure: continue\n    steps:",
                    StringComparison.Ordinal);
        Assert.NotEqual(FailingAroundTheRound(), flow);
        var definition = Parse(flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var runner = AddingThree(checks).On("side", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        var slow = runner.Hold("slow");
        var mending = runner.Hold("mend");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);

            // The round has ended, and the group around it has taken the failure of 'side' while 'slow' is at work.
            await UntilStepAsync(harness, layout, "rounds.side", nameof(FlowInstanceState.Failed));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            var done = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            Assert.Equal(["a round added to 'items'"], done.ThePieces.Select(piece => piece.OwedTo));
            Assert.Null(done.AddedIteration);

            _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            if (handled)
            {
                // The group ended failed and its handler decides: no round yet in the visit whose failure waits.
                await runner.StartedAsync("mend");
                Assert.Null(UpdatesOf(harness, layout).Updates.Single().AddedIteration);
                Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, written => written.Kind == "iterationAdded");
                _ = mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            }

            var end = await coordinator.Ends(session);

            if (skipped)
            {
                // The group ended failed and asks a person over its failure: no round yet in the visit whose failure
                // waits. The person skips it.
                Assert.Equal("failure", coordinator.OpenQuestions.Single().Kind);
                Assert.Null(UpdatesOf(harness, layout).Updates.Single().AddedIteration);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "skip", null, out var refused), refused);
                end = await coordinator.EndsAsync(Token);
            }

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // The round was added once the visit stood again, and built the owed work alone; the group around it ended again.
        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal("rounds.items+2", update.AddedIteration);
        Assert.Equal(
            [("added", "three", "rounds.items+2[0]", "done")],
            update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.Placed, piece.Ended)));
        Assert.Equal(
            ["round 2 of 'rounds.items' was added for update u1: the run has been given 1 of the 1 amend.maxAddedIterations allows"],
            SpeltRun.ReadEvents(layout).Events.Where(written => written.Kind == "iterationAdded").Select(written => written.Detail));
        Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three")], checks);

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
        Assert.Equal(
            (nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done)),
            (steps["rounds.items+2"].State, steps["rounds"].State));

        if (handled)
        {
            // Drawn once the handler had ended, never in the visit whose failure was still to be decided: the check that
            // opens the added round is its first step drawn - a group instance is opened, never drawn.
            Assert.True(steps["rounds.item-check+2"].DrawnIn > steps["mend"].EndedIn, $"the added round's check was drawn at {steps["rounds.item-check+2"].DrawnIn}, and the handler ended at {steps["mend"].EndedIn}");
        }
    }

    /// <summary>
    /// What the failure of a group left unstarted runs once a plan update puts that group in progress again, each step once: one that waited for a step still at work as the
    /// group failed, what waits for that one, one behind the step that failed, whose failure was gone past, and a handler an ending had raised, held for room. Whether a step
    /// runs does not depend on the moment another failed, and what had finished stands as it did. The same where the process ends at any write from the failure on. Red where
    /// only what a failed dependency wrote off is drawn again: each stays never run, and the group ends done over it.
    /// </summary>
    /// <param name="settled">What settled the group's failure.</param>
    /// <param name="everyWrite">Whether the process is ended at each write from the failure on, one run each, and another engine takes the run up.</param>
    [Theory]
    [InlineData("onFailure: continue", false)]
    [InlineData("onFailure: continue", true)]
    [InlineData("a handler", false)]
    [InlineData("a person's skip", false)]
    public async Task WhatAGroupsFailureLeftUnstarted_RunsOnce_OnceAnUpdatePutsThatGroupInProgressAgain(string settled, bool everyWrite)
    {
        var skipped = settled == "a person's skip";
        var flow = FailingAroundTheRound()
            .Replace("steps:\n  - name: ask\n", "maxReasoningAgents: 1\nsteps:\n  - name: ask\n", StringComparison.Ordinal)
            .Replace(
                "      - name: slow\n        type: ci-read\n",
                "      - name: slow\n        type: ci-read\n      - name: after\n        type: orient\n        dependsOn: [slow]\n      - name: last\n        type: orient\n        dependsOn: [after, heard]\n      - name: behind\n        type: orient\n        dependsOn: [side]\n"
                    + "      - name: keeps\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        dependsOn: [items]\n      - name: quick\n        type: orient\n        dependsOn: [items]\n"
                    + "      - name: heard\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        on: {step: quick, outcome: success}\n",
                StringComparison.Ordinal);
        flow = settled == "a handler"
            ? flow + "\n  - name: mend\n    type: orient\n    on:\n      step: rounds\n      outcome: failure"
            : flow.Replace(
                "  - name: rounds\n    dependsOn: [planning]\n",
                "  - name: rounds\n    dependsOn: [planning]\n    onFailure: " + (skipped ? "pause\n    skippable: true\n" : "continue\n"),
                StringComparison.Ordinal);
        var definition = Parse(flow);
        string[] left = ["after", "last", "behind", "heard"];
        var cuts = 0;

        for (var cut = everyWrite ? 0 : -1; ; cut++)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            var runner = AddingThree([]);
            var failing = new StepStarts.Gate(runner.Starts);
            _ = runner.OnAsync("side", async (_, over) =>
            {
                await failing.Hand(over);
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
            });
            var slow = runner.Hold("slow");
            var keeps = runner.Hold("keeps");
            var from = false;
            var written = 0;
            var crashing = new CrashingRecords(records, _ => false, picksRun: run => (from |= run.Steps.Any(step => step is { Instance: "rounds", State: FlowInstanceState.Failed })) && cut >= 0 && !runner.Started.Contains("rounds.last") && written++ == cut);
            FlowCoordinator Over(IFlowRecords over, FlowResumeState? resume = null)
                => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: over, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), resume: resume);

            FlowCoordinator coordinator;
            FlowSessionEnd end;

            using (records)
            {
                coordinator = Over(crashing);
                _ = await coordinator.EndsAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                var session = Task.Run(() => coordinator.RunAsync(Token), Token);

                await UntilStepAsync(harness, layout, "rounds.heard", nameof(FlowInstanceState.NotStarted));
                await runner.StartedAsync("rounds.keeps");
                failing.TrySetResult();
                await UntilStepAsync(harness, layout, "rounds.heard", nameof(FlowInstanceState.NotRun));

                foreach (var name in left)
                {
                    await UntilStepAsync(harness, layout, $"rounds.{name}", nameof(FlowInstanceState.NotRun));
                }

                // It kept the handler from the one reasoning seat, which the update's planning needs next.
                _ = keeps.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
                _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
                _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                end = await coordinator.Ends(session);

                if (skipped)
                {
                    Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "skip", null, out var refused), refused);
                    end = await coordinator.EndsAsync(Token);
                }
            }

            if (crashing.Ended)
            {
                cuts++;
                var (_, _, taken) = Records("r1", temp.Path, definition);

                using (taken)
                {
                    coordinator = Over(taken, new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
                    end = await coordinator.EndsAsync(Token);
                }
            }

            var how = $"cut at write {cut}: {end.Summary}";
            Assert.True(FlowRunStatus.Done == end.Status, how);
            var steps = coordinator.Instances.Values.ToDictionary(step => step.Spelling, StringComparer.Ordinal);
            Assert.True(FlowInstanceState.Done == steps["rounds"].State, how);
            Assert.Equal([.. left.Select(name => (how, name, FlowInstanceState.Done))], left.Select(name => (how, name, steps[$"rounds.{name}"].State)));
            Assert.True(steps["rounds.last"].EndedIn < steps["rounds"].EndedIn, how);

            if (!crashing.Ended)
            {
                // Each of them once, and nothing that had finished again.
                Assert.Equal(
                    left.Concat(["keeps", "quick", "side", "slow"]).Order(StringComparer.Ordinal).Select(name => $"rounds.{name}"),
                    runner.Started.Where(step => step.StartsWith("rounds.", StringComparison.Ordinal) && !step.StartsWith("rounds.item", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
                break;
            }
        }

        Assert.Equal(everyWrite, cuts > 0);
    }

    /// <summary>
    /// A round of work items its group's failure left never opened opens once a plan update is owed to it, with the plan's own items and the one the update adds:
    /// no round is added beside it, which would carry the added work alone and leave the plan's own never built. Red where the round is taken for one that ended.
    /// </summary>
    [Fact]
    public async Task ARoundItsGroupsFailureLeftNeverOpened_OpensWithItsOwnItemsAndTheUpdates()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FailingAroundTheRound()
            .Replace("  - name: rounds\n    dependsOn: [planning]\n", "  - name: rounds\n    dependsOn: [planning]\n    onFailure: continue\n", StringComparison.Ordinal)
            .Replace("        type: orient\n        dependsOn: [items]\n", "        type: orient\n", StringComparison.Ordinal)
            .Replace("      - name: items\n        dependsOn: [item-check]\n", "      - name: items\n        dependsOn: [item-check, slow]\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = AddingThree([]).On("side", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        var slow = runner.Hold("slow");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);
            await UntilStepAsync(harness, layout, "rounds.items", nameof(FlowInstanceState.NotRun));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                [("rounds.items[0]", "one"), ("rounds.items[1]", "two"), ("rounds.items[2]", "three")],
                coordinator.Instances["rounds.items"].Children.Select(item => (item.GroupInstance!.Spelling, FlowWorkItems.NameOf(item.Item!.ToNode())!)));
        }

        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal((null, "rounds.items[2]", "done"), (update.AddedIteration, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended));
    }

    /// <summary>
    /// A step written off for a failure that its group has since gone past runs once a plan update puts that group in progress again: the failure
    /// ended the run, the group failed over another step in flight, and that was settled with its visit kept - by its policy, a handler, or a
    /// person's answer that skipped it. What the step waited for has passed by the
    /// time the group ends again, so it is drawn before that end, once. Red where the group's end reads nothing written off: the group ends
    /// done again, and the step stays never run.
    /// </summary>
    /// <param name="settled">What settled the group's failure.</param>
    /// <param name="resumed">Whether another engine takes the run up from its records.</param>
    [Theory]
    [InlineData("onFailure: continue", false)]
    [InlineData("onFailure: continue", true)]
    [InlineData("a handler", false)]
    [InlineData("a handler", true)]
    [InlineData("a person's skip", false)]
    [InlineData("a person's skip", true)]
    public async Task AStepWrittenOffInAGroupThatFailed_RunsOnce_BeforeThatGroupPutInProgressAgainForAnUpdateEnds(string settled, bool resumed)
    {
        using var temp = new TempDirectory();
        var skipped = settled == "a person's skip";
        var flow = FailingAroundTheRound().Replace(
            "      - name: side\n        type: orient\n        dependsOn: [items]\n",
            "      - name: side\n        type: orient\n        dependsOn: [items]\n        onFailure: stop\n      - name: after\n        type: orient\n        dependsOn: [side]\n",
            StringComparison.Ordinal);
        flow = settled == "a handler"
            ? flow + "\n  - name: mend\n    type: orient\n    on:\n      step: rounds\n      outcome: failure"
            : flow.Replace(
                "  - name: rounds\n    dependsOn: [planning]\n",
                "  - name: rounds\n    dependsOn: [planning]\n    onFailure: " + (skipped ? "pause\n    skippable: true\n" : "continue\n"),
                StringComparison.Ordinal);
        var definition = Parse(flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var broken = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
        var runner = AddingThree([]);
        var mended = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("side", async (run, over) =>
        {
            if (run.Attempt == 1)
            {
                return broken;
            }

            await mended.Hand(over);
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var slow = runner.Hold("slow");
        FlowCoordinator CoordinatorOver(IFlowRecords over, FlowResumeState? resume = null)
            => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: over, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), resume: resume);

        FlowCoordinator coordinator;

        using (records)
        {
            coordinator = CoordinatorOver(records);
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);

            // The step is written off as the run stops, and only then does another step fail, which its group takes.
            await UntilStepAsync(harness, layout, "rounds.after", nameof(FlowInstanceState.NotRun));
            _ = slow.TrySetResult(broken);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
            Assert.Equal(
                (FlowInstanceState.Failed, FlowNotRunCause.DependencyFailed),
                (coordinator.Instances["rounds.slow"].State, coordinator.Instances["rounds.after"].NotRunCause));

            if (!resumed)
            {
                await UpdatedAsync(coordinator);
            }
        }

        if (resumed)
        {
            var (_, _, taken) = Records("r1", temp.Path, definition);

            using (taken)
            {
                coordinator = CoordinatorOver(taken, new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
                await UpdatedAsync(coordinator);
            }
        }

        var steps = coordinator.Instances.Values.ToDictionary(step => step.Spelling, StringComparer.Ordinal);
        Assert.Equal(
            (FlowInstanceState.Done, FlowInstanceState.Done, FlowInstanceState.Done),
            (steps["rounds.items+2"].State, steps["rounds.after"].State, steps["rounds"].State));
        Assert.Equal(1, runner.Started.Count(step => step == "rounds.after"));
        Assert.True(steps["rounds.after"].EndedIn < steps["rounds"].EndedIn, "the step ran before its group ended");

        async Task UpdatedAsync(FlowCoordinator over)
        {
            var session = Task.Run(() => over.RunAsync(Token), Token);
            await UntilStepAsync(harness, layout, "rounds.side", nameof(FlowInstanceState.Running));

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await over.Weighed(over.OfferAmendmentAsync("add the registry too")));
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            mended.TrySetResult();
            var end = await over.Ends(session);

            if (skipped)
            {
                // Nothing of it runs while a person is asked over the group.
                Assert.Equal((FlowInstanceState.Paused, FlowNotRunCause.DependencyFailed), (over.Instances["rounds"].State, over.Instances["rounds.after"].NotRunCause));
                Assert.True(over.TryAnswer(over.OpenQuestions.Single(question => question.Kind == "failure").Id, "skip", null, out var refused), refused);
                end = await over.EndsAsync(Token);
            }

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A round added inside a handler's group whose <c>then</c> asked, taken up from records a release up to 0.7.2 left, which
    /// wrote the update's entry naming the round before it put the group in progress again: the group ended, the redirect it
    /// decided owed and its question open. The session that takes the run up puts the group in progress again and lets go of
    /// what its end decided, as a session does - the redirect owed no more, the question withdrawn - so the round is built,
    /// and the group's next end asks anew. Red where the group is reopened before the run's questions and redirects are read
    /// back: its redirect stays, asking the question asked before (FlowCoordinator.Replay). And a session that ends as the
    /// first write of its start lands leaves the next the same run: that write is of what the replay put in progress again,
    /// though the work items that release left are settled at the same start. Red where an item's own record is written first,
    /// with a state that holds the redirect no more (FlowCoordinator.WriteTheItemsSettled).
    /// </summary>
    /// <param name="crashes">Whether the session that takes the run up first ends as its first write lands.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoundAddedInAHandlersGroupWhoseThenAsked_LetsGoOfIt_AsARunAnEarlierReleaseLeftIsTakenUp(bool crashes)
    {
        using var temp = new TempDirectory();
        var flow = FailingAroundTheRound().Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: keep\n    steps:\n      - name: worker\n        type: create-agent\n        agent: maker\n  - name: scan\n    type: orient\n    dependsOn: [planning, keep]\n  - name: rounds\n    on: {step: scan, outcome: failure}\n    then: keep\n    steps:",
            StringComparison.Ordinal);
        Assert.NotEqual(FailingAroundTheRound(), flow);
        var definition = Parse(flow, then: null);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var store = harness.OrchestrationStore;
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.AddedIteration is not null));
        var runner = AddingThree([]).On("scan", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        FlowFile asking;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => store.ReadFlowUpdates(layout));
            _ = await DriveAsync(coordinator, held: "openAgents");
            asking = store.ReadSpeltFlow(layout)!;
            Assert.Equal(("openAgents", "rounds"), (coordinator.OpenQuestions.Single().Kind, Assert.Single(asking.Redirects!).Handler));

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var untaken), untaken);
            var over = await DriveAsync(coordinator, held: "openAgents");
            Assert.True(crashing.Ended, $"{over.Summary} | {string.Join("; ", UpdatesOf(harness, layout).Updates.Select(update => $"{update.Id} {update.State} {update.Why}"))}");
        }

        // As a release up to 0.7.2 left it: the entry naming the round, and the group, its source and its redirect as its end
        // left them, the question open.
        _ = EarlierRelease.NamesOf072(layout);
        var left = store.ReadFlow(layout)!;
        var ended = asking.Steps.Where(step => step.Instance is "rounds" or "scan").ToDictionary(step => step.Instance, StringComparer.Ordinal);
        store.WriteFlow(layout, left with { Redirects = [asking.Redirects![0] with { Links = null }], Steps = [.. left.Steps.Select(AsItEnded)] });

        foreach (var file in Directory.EnumerateFiles(layout.StepsDirectory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).ToList())
        {
            var own = store.ReadStepRecord(file)!;

            if (AsItEnded(own) is var was && !ReferenceEquals(was, own))
            {
                store.WriteStepRecord(file, was);
            }
        }

        var questions = store.ReadFlowQuestions(layout)!;
        store.WriteFlowQuestions(layout, questions with { Questions = [.. questions.Questions.Select(question => question.Kind == "openAgents" ? question with { State = "open" } : question)] });
        Assert.Equal("rounds.items+2", UpdatesOf(harness, layout).Updates.Single().AddedIteration);

        if (crashes)
        {
            Assert.True(EarlierRelease.StepsOf072(layout) > 0, "the record held nothing an earlier release did not write");
            var (_, _, cut) = Records("r1", temp.Path, definition);
            string? first = null;

            using (cut)
            {
                var cutting = new CrashingRecords(cut, _ => false, picksStep: (instance, _) => (first ??= instance) is not null);
                var taking = TestAdvice.Coordinator(definition, AddingThree([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: cutting, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), updates: () => store.ReadFlowUpdates(layout));
                _ = await taking.EndsAsync(Token);
                Assert.True(cutting.Ended);
            }

            Assert.Equal("scan", first);
        }

        var checks = new List<(string Instance, string Owed)>();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(store, layout, harness.FileSystem).Load(definition, store.ReadDefinition(layout)!), updates: () => store.ReadFlowUpdates(layout));
            _ = await DriveAsync(resumed, held: "openAgents");

            // The round built, and the group, ended again, asks anew.
            Assert.Equal(["withdrawn", "open"], store.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => question.State));
            Assert.Equal([("rounds.item-check+2", "three")], checks);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["rounds.items+2[0].build"].State);
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "no", null, out var problem), problem);
            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // One record as the group's end left it, before the round was added in it.
        FlowStepRecord AsItEnded(FlowStepRecord step)
            => ended.GetValueOrDefault(step.Instance) is { } was
                ? step with { State = was.State, Attempt = was.Attempt, StartedAt = was.StartedAt, FinishedAt = was.FinishedAt, EndedIn = was.EndedIn, Handlers = was.Handlers, HandledBy = was.HandledBy, Failure = was.Failure, Question = was.Question, Output = was.Output }
                : step;
    }

    /// <summary>
    /// A session that ends as the round a plan update owes is added over a group around it that ended failed - its failure
    /// passed over by its policy, the visit kept - loses none of it: every group around is put in progress again before
    /// the update's entry names the round, so a session that ends as the entry is written leaves the group in progress and
    /// no entry, and the next session's start adds the round again; one that ends just after it leaves the entry beside
    /// that group in progress, and the next session draws the round where it was added. Either way the round is drawn once
    /// and builds the owed work. Red where the entry is written before the groups around are put in progress.
    /// </summary>
    /// <param name="entryLands">Whether the update's entry naming the round reaches the disk before the session ends.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionEndingAsARoundIsAddedOverAGroupThatEndedFailed_LosesNoneOfIt(bool entryLands)
    {
        using var temp = new TempDirectory();
        var flow = FailingAroundTheRound().Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:",
            "  - name: rounds\n    dependsOn: [planning]\n    onFailure: continue\n    steps:",
            StringComparison.Ordinal);
        Assert.NotEqual(FailingAroundTheRound(), flow);
        var definition = Parse(flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.AddedIteration is not null), lands: entryLands);
        var runner = AddingThree([]).On("side", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        var slow = runner.Hold("slow");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);

            // The round has ended and the group around it took the failure of 'side' while 'slow' is at work: the update
            // is done owing a round, held until the group's failure is passed over.
            await UntilStepAsync(harness, layout, "rounds.side", nameof(FlowInstanceState.Failed));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);
            Assert.True(crashing.Ended);
        }

        // On disk: the group around in progress again, the entry naming the round only where it landed, and no round drawn.
        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
        Assert.Equal(nameof(FlowInstanceState.Running), left.Single(step => step.Instance == "rounds").State);
        Assert.Equal(entryLands ? "rounds.items+2" : null, UpdatesOf(harness, layout).Updates.Single().AddedIteration);
        Assert.DoesNotContain("rounds.items+2", left.Select(step => step.Instance));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // The round drawn once, its check handed the owed work, and the work built there.
        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal(("rounds.items+2", "rounds.items+2[0]", "done"), (update.AddedIteration, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended));
        Assert.Equal([("rounds.item-check+2", "three")], checks);

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
        Assert.Equal(nameof(FlowInstanceState.Done), steps.Single(step => step.Instance == "rounds.items+2[0].build").State);
        Assert.DoesNotContain(steps, step => step.Instance == "rounds.items+3");
    }

    /// <summary>
    /// A person's <c>skip</c> of the group around the work-item group with no loop around it, answered to the failure that
    /// group took while a round a plan update owes was held for it, is written in the group's own record as a skip over its
    /// failure (<c>FlowStepRecord.SkippedOverItsFailure</c>): a session that ends as that record is written leaves the
    /// round to the next, whose start adds it there - the group put in progress again around it - and builds the owed work.
    /// A record an earlier release wrote of such a skip says nothing of the answer, and reads as a skip no answer made,
    /// which draws nothing more: the next session's start gives up what the update owes, its piece ending never carried
    /// out with why and the run saying it - never left owed with nothing to carry it. Red where the answer is not written
    /// in the record; and where a round the gates' rule refuses is let go in silence, the piece left owed.
    /// </summary>
    /// <param name="earlier">Whether the group's record is as an earlier release wrote it, saying nothing of the answer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASkipAnsweredToTheFailureOfTheGroupAroundARoundOwed_IsReadFromTheGroupsRecord_ByTheNextSession(bool earlier)
    {
        using var temp = new TempDirectory();
        var definition = Parse(SkippedAroundTheRound());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "rounds" && to == nameof(FlowInstanceState.Skipped));
        var runner = AddingThree([]).On("side", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        var slow = runner.Hold("slow");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);

            // The round has ended and the group around it took the failure of 'side' while 'slow' is at work: the update
            // is done owing a round, held until the group's failure is decided - by the person it asks once 'slow' ends.
            await UntilStepAsync(harness, layout, "rounds.side", nameof(FlowInstanceState.Failed));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            _ = await UntilAsync(harness, layout, FlowUpdateStates.Done);
            _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "skip", null, out var refused), refused);
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the group skipped over its failure, and no round added.
        var rounds = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds");
        Assert.Equal((nameof(FlowInstanceState.Skipped), (bool?)true), (rounds.State, rounds.SkippedOverItsFailure));
        Assert.Null(UpdatesOf(harness, layout).Updates.Single().AddedIteration);

        if (earlier)
        {
            // Its own record and the index's, as a release that never wrote the answer left them.
            Assert.Equal(2, EarlierRelease.Unwritten(layout, "rounds", "skippedOverItsFailure"));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();
        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

        if (earlier)
        {
            // Nothing would carry the work out: the piece ends never carried out with why, the run says it, and no
            // round is added.
            const string Why = "its round has ended with no loop around it, and 'rounds', the group around it, ended skipped and draws nothing more";
            Assert.Equal((FlowUpdateStates.Done, (string?)null), (update.State, update.AddedIteration));
            Assert.Equal(
                [("added", "three", "a round added to 'items'", (string?)null, $"never carried out: {Why}")],
                update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Placed, piece.Ended)));
            Assert.Equal(
                [$"update u1's work owed to 'rounds.items' is never carried out: {Why}"],
                SpeltRun.ReadEvents(layout).Events.Where(written => written.Detail?.StartsWith("update u1's work owed", StringComparison.Ordinal) == true).Select(written => written.Detail));
            Assert.Empty(checks);
            Assert.Equal(nameof(FlowInstanceState.Skipped), steps["rounds"].State);
            Assert.DoesNotContain("rounds.items+2", steps.Keys);
        }
        else
        {
            // The round drawn once, its check handed the owed work, the work built there, and the group ended again.
            Assert.Equal(("rounds.items+2", "rounds.items+2[0]", "done"), (update.AddedIteration, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended));
            Assert.Equal([("rounds.item-check+2", "three")], checks);
            Assert.Equal(
                (nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done), (bool?)null),
                (steps["rounds.items+2[0].build"].State, steps["rounds"].State, steps["rounds"].SkippedOverItsFailure));
        }
    }

    /// <summary>
    /// The check that opens a round of a work-item group with no loop around it is the check that opens a round whichever
    /// opens it - the group's own first round, and the round a plan update adds - and is handed what that check alone is
    /// handed: the issues the run owes its next round beside the work updates owe the group. One owner decides which
    /// check opens a round, so an issue owed the next round reaches the round an update adds, where an item that settles
    /// it is held to it, never refused as owed to no round.
    /// </summary>
    [Fact]
    public async Task TheCheckOfARoundAnUpdateAdds_WithNoLoopAroundIt_IsHandedTheIssuesOwedTheNextRound()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var handed = new List<(string Instance, string? Next, string Owed)>();
        var runner = AddingThree([]).On("item-check", run =>
        {
            var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();

            lock (handed)
            {
                handed.Add((run.Spelling, run.Read.TryGetValue("next", out var next) ? next.ToNode()?.ToJsonString() : null, string.Join(",", owed.Select(FlowWorkItems.NameOf))));
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            });
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal("rounds.items+2", UpdatesOf(harness, layout).Updates.Single().AddedIteration);
        }

        // Each round's check is handed the issues owed the next round - none are owed here, and the list is still the
        // check's to hold its items to - and the added round's the owed work besides.
        Assert.Equal([("rounds.item-check", "[]", string.Empty), ("rounds.item-check+2", "[]", "three")], handed);
    }

    /// <summary>
    /// A round of a work-item group with no loop around it that failed under an update - its failure passed over, so the
    /// run goes on - has ended as a round that ended done has: the work the update owes it is carried by a round added
    /// where <c>amend.maxAddedIterations</c> allows one - and so it is where the round's failure failed the group around
    /// it too, whose own policy passed it over: that failure is settled with the group's visit kept, so the plan stands
    /// as the gates read it and the group is put in progress again around the round. Where the run has none left to add,
    /// the update is given up with why, every piece it decided saying it was never carried out, and nothing of it placed
    /// or added.
    /// </summary>
    /// <param name="aroundFails">Whether the round's failure is passed over by the group around it, which it fails, rather than by the work-item group itself.</param>
    /// <param name="allowed">The rounds <c>amend.maxAddedIterations</c> lets updates add.</param>
    /// <param name="why">Why the update is given up; null where a round is added for it.</param>
    [Theory]
    [InlineData(false, 0, "its work is owed to 'rounds.items', whose round has ended with no loop around it, and updates have added the 0 round(s) amend.maxAddedIterations allows: nothing would carry it out, the request is recorded and no plan holds it")]
    [InlineData(false, 1, null)]
    [InlineData(true, 1, null)]
    public async Task WorkOwedToAGroupWhoseRoundFailedUnderTheUpdate_IsCarriedByARoundAdded_OrGivenUpWhereNoneIsLeft(bool aroundFails, int allowed, string? why)
    {
        using var temp = new TempDirectory();
        var parsed = Parse(aroundFails ? AroundPassesOver() : PassedOver());
        var definition = parsed with { Amend = parsed.Amend! with { MaxAddedIterations = allowed } };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        // The round's own item fails at every attempt, the first held until the update is under way; the item the
        // update adds is built.
        var runner = AddingThree(checks, plan: Concluded(Item("one")));
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("planupdate", (run, cancellationToken) => planned.Hand(cancellationToken))
            .OnAsync("build", async (run, cancellationToken) => run.Spelling.StartsWith("rounds.items[", StringComparison.Ordinal)
                ? await built.Hand(cancellationToken).ConfigureAwait(false)
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The amendment is taken while the round's item is under way; the item's failure wakes the run, which
            // raises the planning step, and the step stands in flight while the round ends failed, its failure passed
            // over.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            built.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed));

            await runner.StartedAsync("planning.planupdate");
            await EndedAsync(harness, layout, aroundFails ? "rounds" : "rounds.items", nameof(FlowInstanceState.Failed));

            // The plan stands once the round has ended.
            planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))));
            _ = await coordinator.Ends(session);

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            var events = SpeltRun.ReadEvents(layout).Events.Where(written => written.Kind == "iterationAdded").Select(written => written.Detail);

            if (why is not null)
            {
                // Nothing would carry the work out: the update is given up with why, its piece never carried out, and
                // no round added.
                Assert.Equal((FlowUpdateStates.Failed, why, (string?)null), (update.State, update.Why, update.AddedIteration));
                Assert.Equal(
                    [("added", "three", (string?)null, (string?)null, "never carried out: its update was given up")],
                    update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Placed, piece.Ended)));
                Assert.Empty(events);
                Assert.Equal([("rounds.item-check", string.Empty)], checks);
                Assert.DoesNotContain("rounds.items+2", steps.Keys, StringComparer.Ordinal);
            }
            else
            {
                // The failed round has ended as a round done has: the group runs once more for the work.
                Assert.Equal((FlowUpdateStates.Done, "rounds.items+2"), (update.State, update.AddedIteration));
                Assert.Equal(
                    [("added", "three", "a round added to 'items'", "rounds.items+2[0]", "done")],
                    update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Placed, piece.Ended)));
                Assert.Equal(["round 2 of 'rounds.items' was added for update u1: the run has been given 1 of the 1 amend.maxAddedIterations allows"], events);
                Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three")], checks);
                Assert.Equal((nameof(FlowInstanceState.Failed), nameof(FlowInstanceState.Done)), (steps["rounds.items"].State, steps["rounds.items+2"].State));
                Assert.Equal(nameof(FlowInstanceState.Done), steps["rounds.items+2[0].build"].State);
            }
        }
    }

    /// <summary>
    /// A crash once the round added for an update is written into its entry, before the group is drawn again, is gone on
    /// from by the resume: the session that takes the run up draws the group once more as the entry says, and the owed
    /// work is carried by it - no round is added twice, and nothing of the round before is built again.
    /// </summary>
    [Fact]
    public async Task ACrashOnceARoundIsAdded_IsGoneOnFromByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.AddedIteration is not null));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThree([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the round added in the update's entry, and the group not drawn again.
        Assert.Equal("rounds.items+2", UpdatesOf(harness, layout).Updates.Single().AddedIteration);
        Assert.DoesNotContain("rounds.items+2", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(("rounds.items+2", "rounds.items+2[0]", "done"), (update.AddedIteration, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended));
            Assert.Equal([("rounds.item-check+2", "three")], checks);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(
                ["rounds.items+2[0].build", "rounds.items[0].build", "rounds.items[1].build"],
                steps.Where(step => step.Step == "rounds.items.build").Select(step => step.Instance).Order(StringComparer.Ordinal));
            Assert.DoesNotContain(steps, step => step.Instance == "rounds.items+3");
        }
    }

    /// <summary>
    /// A check that waits on the plan update it raised, left paused by a crash once the update was done, is left as the
    /// records hold it by a session that begins over a stop asked between sessions - the stop draws nothing, so nothing
    /// would stand in its place - and the session after runs it again on the list as it now is: the added round opens
    /// and is built.
    /// </summary>
    [Fact]
    public async Task ACheckWaitingOnTheUpdateItRaised_IsLeftAsTheRecordsHoldItByAStopBetweenSessions_AndRunsAgainAfter()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var runner = FindingAProblemOnce(checks);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.Cause == FlowUpdateCauses.PlanCheck && update.State == FlowUpdateStates.Done));

        using (records)
        {
            await UntilTheUpdateItRaisedAsync(TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout)), crashing);
        }

        // On disk: the update done, and the check that raised it still paused on it.
        Assert.Equal(nameof(FlowInstanceState.Paused), StepOf(harness, layout, "rounds.item-check+2").State);

        var (_, _, stopped) = Records("r1", temp.Path, definition);

        using (stopped)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: stopped, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            resumed.RequestStop();
            _ = await resumed.EndsAsync(Token);
        }

        // The stop ended nothing that waited and drew nothing: the check stays paused on its update, as the records held it.
        Assert.Equal(nameof(FlowInstanceState.Paused), StepOf(harness, layout, "rounds.item-check+2").State);
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds.item-check+3");

        await TheRoundOpensAgainAsync(temp.Path, definition, harness, layout, runner, checks);
    }

    /// <summary>
    /// A crash once the check that waited on the plan update it raised is ended for that update, before its next visit is
    /// drawn, is gone on from by the resume: the records alone say the check is owed a new visit, and the session that
    /// takes the run up draws it - the added round opens and is built.
    /// </summary>
    [Fact]
    public async Task ACrashOnceTheWaitingCheckIsEndedForItsUpdate_BeforeItsNextVisit_IsGoneOnFromByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var runner = FindingAProblemOnce(checks);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "rounds.item-check+2" && to == nameof(FlowInstanceState.Stopped));

        using (records)
        {
            await UntilTheUpdateItRaisedAsync(TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout)), crashing);
        }

        // On disk: the check ended for the update it raised, and nothing drawn in its place.
        var ended = StepOf(harness, layout, "rounds.item-check+2");

        Assert.Equal((nameof(FlowInstanceState.Stopped), "u2"), (ended.State, ended.EndedFor));
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds.item-check+3");

        await TheRoundOpensAgainAsync(temp.Path, definition, harness, layout, runner, checks);
    }

    /// <summary>
    /// The runner of <see cref="Ended"/> whose first update adds "three", whose round added for it opens with a check
    /// that finds a problem on that visit alone - raising a plan update that plans nothing more - and whose every other
    /// check answers the one list it is handed, noting in <paramref name="checks"/> the owed work each was handed.
    /// </summary>
    private static FakeRunner FindingAProblemOnce(List<(string Instance, string Owed)> checks)
    {
        var planned = 0;

        return AddingThree(checks)
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) == 1
                ? Concluded(new JsonArray(Piece("added", Item("three"), "the registry is a third work item")), Item("one"), Item("two"), Item("three"))
                : Concluded(Item("one"), Item("two"), Item("three"))))
            .On("item-check", run =>
            {
                var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();

                lock (checks)
                {
                    checks.Add((run.Spelling, string.Join(",", owed.Select(FlowWorkItems.NameOf))));
                }

                var ok = run.Spelling != "rounds.item-check+2";
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = ok,
                    ["problems"] = ok ? new JsonArray() : new JsonArray("the registry owns a file the parser owns"),
                    ["items"] = UnionOf(run),
                });
            });
    }

    /// <summary>
    /// Drives a run of <see cref="Ended"/> until its crash: through its first round and the audit, an amendment adding a
    /// round, and the check that opens that round raising a plan update - every question answered to go on.
    /// </summary>
    private static async Task UntilTheUpdateItRaisedAsync(FlowCoordinator coordinator, CrashingRecords crashing)
    {
        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
        var audit = await UntilAskedAsync(coordinator, "anything else?");

        Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
        Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

        await UntilTheCrashAsync(coordinator, crashing);
    }

    /// <summary>Drives the run on, answering every question it reaches, until its records have ended where <paramref name="crashing"/> ends them.</summary>
    private static async Task UntilTheCrashAsync(FlowCoordinator coordinator, CrashingRecords crashing)
    {
        for (var sessions = 0; !crashing.Ended; sessions++)
        {
            Assert.True(sessions < 20, "the run never reached its crash");
            _ = await coordinator.EndsAsync(Token);

            foreach (var asked in coordinator.OpenQuestions.ToList())
            {
                Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _), asked.Problem);
            }
        }
    }

    /// <summary>
    /// Takes the run up from its records and drives it to its end: the check that opens the added round runs again on
    /// the list as it now is - handed the owed work - and the round is built, the run done.
    /// </summary>
    private static async Task TheRoundOpensAgainAsync(string directory, WorkflowDefinition definition, HarnessFactory harness, OrchestratorLayout layout, FakeRunner runner, List<(string Instance, string Owed)> checks)
    {
        var (_, _, again) = Records("r1", directory, definition);

        using (again)
        {
            lock (checks)
            {
                checks.Clear();
            }

            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var end = await DriveAsync(resumed);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal([("rounds.item-check+3", "three")], checks);
            Assert.Equal(nameof(FlowInstanceState.Done), StepOf(harness, layout, "rounds.items+2[0].build").State);
        }
    }

    /// <summary>The record of the instance <paramref name="instance"/> in the run's state.</summary>
    private static FlowStepRecord StepOf(HarnessFactory harness, OrchestratorLayout layout, string instance)
        => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == instance);

    /// <summary>
    /// A round added to a work-item group with no loop around it opens through the real plan check: the check is handed
    /// the owed work beside the round's own items and answers them as one list, and the round built from that list
    /// carries the owed work alone - the items the round before built are not built again.
    /// </summary>
    [Fact]
    public async Task ARoundAdded_OpensThroughTheRealPlanCheck_OnTheOwedWorkAlone()
    {
        var harness = new HarnessFactory();
        using var repository = new TempDirectory();
        repository.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(repository.Path, Token);
        await harness.CommitAllAsync(repository.Path, "initial", Token);

        var definition = Parse(Ended());
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var check = new PlanCheckRunner(harness.ContextLoader, harness.Platform, new PlanValidator(harness.FileSystem, harness.PathBudget, harness.Platform));
        var checks = new List<(string Instance, string Owed)>();

        // The check that opens the round is the real one, run where the run's repository is.
        var runner = AddingThree([])
            .OnAsync("item-check", async (run, cancellationToken) =>
            {
                var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();

                lock (checks)
                {
                    checks.Add((run.Spelling, string.Join(",", owed.Select(FlowWorkItems.NameOf))));
                }

                return await check.RunAsync(run with { Place = new FlowRunPlace(repository.Path, "r1", null, definition) }, cancellationToken).ConfigureAwait(false);
            });

        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
        var audit = await UntilAskedAsync(coordinator, "anything else?");

        Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
        Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

        var end = await DriveAsync(coordinator);
        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

        Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three")], checks);
        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
        Assert.Equal(["one", "two", "three"], ((steps["rounds.item-check+2"].Output?["items"] as JsonArray) ?? []).Select(FlowWorkItems.NameOf));
        Assert.Equal(
            [("rounds.items+2[0].build", "three"), ("rounds.items[0].build", "one"), ("rounds.items[1].build", "two")],
            steps.Values
                .Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done))
                .Select(step => (step.Instance, FlowWorkItems.NameOf(step.Item)))
                .OrderBy(built => built.Instance, StringComparer.Ordinal));
        Assert.Equal(("rounds.items+2[0]", "done"), (UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().Placed, UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().Ended));
    }

    /// <summary>
    /// Every check of the run is handed, apart from the names the work-item group carries, the names of the items an
    /// opened round holds that nothing owed is to build again - the items its rules that read the main tree as it now is
    /// pass over: none before any round opens; a round's own items once it has; never an item an update owes the next
    /// round that does one again, though an opened round carries its name, for that round builds it as the piece has it;
    /// and never an item of the list the check that opens a round was opening it with, where that check raised the update
    /// under way - the round it joins has not opened, and no instance carries it.
    /// </summary>
    [Fact]
    public async Task EveryCheck_IsHandedTheItemsAnOpenedRoundHolds_NeverOnesOwedToBeBuiltAgain_NorARoundNotOpened()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var handed = new List<string>();
        var again = Item("one");
        again["title"] = "The one item, done again";
        var planned = 0;

        // A round is handed as its items, the names as texts: each said by its name.
        static string NamesOf(FlowStepRun run, string key)
            => run.Read!.TryGetValue(key, out var given) && !given.IsMissing
                ? $"[{string.Join(", ", given.ToNode()!.AsArray().Select(entry => FlowWorkItems.NameOf(entry) ?? entry!.GetValue<string>()))}]"
                : "none";

        void Note(FlowStepRun run)
        {
            lock (handed)
            {
                handed.Add($"{run.Spelling}: round {NamesOf(run, "round")}, carried {NamesOf(run, "carried")}, opened {NamesOf(run, "opened")}");
            }
        }

        // The update the amendment raises does the round's 'one' again and adds 'three', both owed to a round added; the
        // check that opens that round finds a problem once, raising an update the planner answers with no piece.
        var runner = AddingThree([])
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) == 1
                ? Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done again"), Piece("added", Item("three"), "the registry is a third work item")), again.DeepClone(), Item("two"), Item("three"))
                : Concluded(again.DeepClone(), Item("two"), Item("three"))))
            .On("check", run =>
            {
                Note(run);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) });
            })
            .On("item-check", run =>
            {
                Note(run);
                var ok = run.Spelling != "rounds.item-check+2";
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = ok,
                    ["problems"] = ok ? new JsonArray() : new JsonArray("the registry owns a file the parser owns"),
                    ["items"] = UnionOf(run),
                });
            });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the one item again, and add the registry", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal([(FlowUpdateCauses.Amendment, FlowUpdateStates.Done), (FlowUpdateCauses.PlanCheck, FlowUpdateStates.Done)], UpdatesOf(harness, layout).Updates.Select(update => (update.Cause, update.State)));
        }

        Assert.Equal(
            [
                "planning.check: round none, carried [], opened []",
                "rounds.item-check: round none, carried [], opened []",
                "planning.check+2: round [one, two], carried [one, two], opened [one, two]",
                "rounds.item-check+2: round [one, two], carried [one, two], opened [two]",
                "planning.check+3: round [one, two, three], carried [one, two], opened [two]",
                "rounds.item-check+3: round [one, two], carried [one, two], opened [two]",
            ],
            handed);
    }

    /// <summary>
    /// A round added to a work-item group that opens through a step between its check and the group - the pause the
    /// shipped implementation workflow asks only where the check found problems - opens on the check's new visit: the
    /// check and every step between are drawn again, so the group waits for the new check, never expanding from the
    /// visit before or from one that has not run.
    /// </summary>
    [Fact]
    public async Task ARoundAddedThroughAStepBetweenTheCheckAndTheGroup_OpensOnTheChecksNewVisit()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ThroughAPause());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items+2[0]", "rounds.items+2[0].build", "done"), (piece.Placed, piece.CarriedBy, piece.Ended));
            Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three")], checks);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                [("rounds.item-problems", nameof(FlowInstanceState.Skipped)), ("rounds.item-problems+2", nameof(FlowInstanceState.Skipped)), ("rounds.items+2", nameof(FlowInstanceState.Done))],
                new[] { "rounds.item-problems", "rounds.item-problems+2", "rounds.items+2" }.Select(id => (id, steps[id].State)));
        }
    }

    /// <summary>
    /// A crash once an update is done and before what it owes is carried loses nothing: the session that takes the run
    /// up carries it from the update's entry - a loop around the round that ended runs again for it, and a work-item
    /// group with no loop around it is given its round - and the owed work is built.
    /// </summary>
    /// <param name="looped">Whether the round sits in a loop that ended done, rather than in no loop at all.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACrashOnceTheUpdateIsDone_BeforeWhatItOwesIsCarried_IsCarriedByTheResume(bool looped)
    {
        using var temp = new TempDirectory();
        var definition = Parse(looped ? EndedLoop() : Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.State == FlowUpdateStates.Done));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThree([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the update done, its piece owed, and nothing carried.
        var done = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal((FlowUpdateStates.Done, (string?)null, true), (done.State, done.AddedIteration, done.ThePieces.Single().IsOwed));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal((looped ? "rounds#2.items[2]" : "rounds.items+2[0]", "done"), (piece.Placed, piece.Ended));
        }
    }

    /// <summary>
    /// A change given while the round an update added to a work-item group with no loop around it waits to open joins
    /// that round: an update queued behind the one that added it is taken at its turn - not refused as past the group's
    /// work items, at the allowance of one round - and the one round, opened once, carries the work of both.
    /// </summary>
    [Fact]
    public async Task AnUpdateQueuedBehindTheOneThatAddedARound_JoinsThatRound()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var planned = 0;
        var runner = AddingThree(checks).On("planupdate", _ => Interlocked.Increment(ref planned) == 1
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("two"),
                Item("three")))
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("four"), "the cache is a fourth work item")),
                Item("one"),
                Item("two"),
                Item("three"),
                Item("four"))));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs and ends, and the audit after it asks: two amendments are given there, the second queued
            // behind the first.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the cache as well", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.Equal([FlowUpdateStates.UnderWay, FlowUpdateStates.Queued], UpdatesOf(harness, layout).Updates.Select(update => update.State));
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            // The first added the round; the second, taken while that round waited to open, joined it.
            var updates = UpdatesOf(harness, layout).Updates;
            Assert.Equal(
                [("u1", FlowUpdateStates.Done, "rounds.items+2", (string?)null), ("u2", FlowUpdateStates.Done, null, null)],
                updates.Select(update => (update.Id, update.State, update.AddedIteration, update.Why)));
            Assert.Equal(
                [("three", "rounds.items+2[0]", "done"), ("four", "rounds.items+2[1]", "done")],
                updates.SelectMany(update => update.ThePieces).Select(piece => (piece.ItemName()!, piece.Placed, piece.Ended)));
            Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three,four")], checks);
        }
    }

    /// <summary>
    /// Work owed to a round says whose work item it carries on from the instance it joins it in, as work placed at once
    /// does: work done again, or taken back, is that of the instance of its name that has ended; work the plan did not have
    /// is its own though that one is named alike, a later update that changes it before the round opens included - and it
    /// reads no account of that one. Taken back before it was built, nothing is left of it: what is taken back is the work
    /// that has ended.
    /// </summary>
    /// <param name="first">What the first update does to "one", whose work has ended.</param>
    /// <param name="second">What an update after it does to "one" before the round opens; null for none.</param>
    /// <param name="carries">Whose work item the instance that joins the round carries on.</param>
    [Theory]
    [InlineData("added", null, "rounds.items+2[0]")]
    [InlineData("added", "changed", "rounds.items+2[0]")]
    [InlineData("changed", null, "rounds.items[0]")]
    [InlineData("changed", "changed", "rounds.items[0]")]
    [InlineData("added", "removed", "rounds.items[0]")]
    public async Task WorkOwedToARound_SaysWhoseWorkItemItCarriesOn_AndANameSaysNoneOfIt(string first, string? second, string carries)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended().Replace("'{piece.kind}|{piece.changed}'", "'{piece.kind}|{piece.before}'", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = 0;
        string asked;

        static JsonNode? Doing(string kind)
        {
            var one = Item("one");
            one["title"] = $"The one item, {kind}";
            var scope = new JsonArray(Piece(kind, one.DeepClone(), $"the one item is {kind}"));
            return kind == "removed" ? Concluded(scope, Item("two")) : Concluded(scope, one, Item("two"));
        }

        var runner = AddingThree([]).On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Doing(Interlocked.Increment(ref planned) == 1 ? first : second!)));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs and ends, and the audit after it asks: each amendment is given there. The first pause asks the runner for nothing.
            _ = await counting.EndedAsync(coordinator, 0);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            foreach (var amended in new[] { first, second }.OfType<string>())
            {
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver($"the one item is {amended}", "amend-orchestrator-request", out var problem), problem ?? "taken");
            }

            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            asked = coordinator.Questions.Single(question => question.AskedBy(coordinator) == "rounds.items+2[0].probe").Problem;
        }

        var joined = StepOf(harness, layout, "rounds.items+2[0]");
        Assert.Equal((second is null ? "u1" : "u2", carries, null), (joined.PieceOf, joined.CarriesOn, joined.AgainOf));
        Assert.Equal(carries, harness.OrchestrationStore.ReadSpeltItems(layout).ItemOf("rounds.items+2[0].build"));
        Assert.Equal(
            [second ?? first, carries == joined.Instance ? string.Empty : $"the work item was carried by '{carries}'"],
            asked.Split(';')[0].Split('|'));
    }

    /// <summary>
    /// A redo's account of what it starts from, read in an item an earlier release recorded - saying no instance whose
    /// work item it carries on - names the newest item named alike: whether it is that one's cannot be told, but the
    /// account says whose it may be. Never nothing, as the account of an item of its own reads.
    /// </summary>
    [Fact]
    public async Task APieceAnEarlierReleaseRecorded_OnAnItemItSaidNoCarriesOn_BeforeNamesTheNewestNamedAlike()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended().Replace("'{piece.kind}|{piece.changed}'", "'{piece.kind}|{piece.before}'", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The process ends once the update's entry says where it placed the piece: the item made for it is recorded, and
        // none of its work is.
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.ThePieces.Any(piece => piece.Placed == "rounds.items+2[0]")));

        static JsonNode? Doing()
        {
            var one = Item("one");
            one["title"] = "The one item, changed";
            return Concluded(new JsonArray(Piece("changed", one.DeepClone(), "the one item is changed")), one, Item("two"));
        }

        var runner = AddingThree([]).On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Doing()));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs and ends, and the audit after it asks: the amendment is given there. The first pause asks the runner for nothing.
            _ = await counting.EndedAsync(coordinator, 0);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is changed", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            // Past the end the disk came to, the run goes on in memory: the update, the check, the round's check, and the item made for the piece.
            _ = await counting.EndedAsync(coordinator, 5);
            Assert.True(crashing.Ended);
        }

        // On disk: the item made for the piece, saying which it carries on; read back as an earlier release wrote it, it
        // says none of that.
        Assert.Equal(("u1", "rounds.items[0]"), (StepOf(harness, layout, "rounds.items+2[0]").PieceOf, StepOf(harness, layout, "rounds.items+2[0]").CarriesOn));
        Assert.True(EarlierRelease.Steps(layout) > 0, "the record held nothing an earlier release did not write");

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var end = await DriveAsync(resumed);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal("changed|the work item was carried by 'rounds.items[0]'", resumed.Questions.Single(question => question.AskedBy(resumed) == "rounds.items+2[0].probe").Problem.Split(';')[0]);
        }
    }

    /// <summary>
    /// A removed piece whose work item no instance carries withdraws the work an earlier update owes a round under that
    /// name: an update queued behind the one that added a round for "three" takes it back before that round opens, so
    /// no round builds it - never the item the plan took back - and, nothing owed the round any more, the round is taken
    /// back with it: its check, drawn again for it, ends skipped saying why and never runs, the group is not drawn again,
    /// and the group around it ends as it had. The earlier piece's entry, the round's and the report say each.
    /// </summary>
    [Fact]
    public async Task ARemovedPieceNamingOwedWork_WithdrawsIt_AndNoRoundBuildsIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var planned = 0;
        var runner = AddingThree(checks).On("planupdate", _ => Interlocked.Increment(ref planned) == 1
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("two"),
                Item("three")))
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("removed", Item("three"), "the registry is not built after all")),
                Item("one"),
                Item("two"))));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var updates = UpdatesOf(harness, layout).Updates;
            Assert.Equal(
                [
                    ("u1", "added", "three", "a round added to 'items'", (string?)null, "withdrawn by update u2 before it was built"),
                    ("u2", "removed", "three", null, null, "nothing was built and nothing is undone"),
                ],
                updates.SelectMany(update => update.ThePieces.Select(piece => (update.Id, piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Placed, piece.Ended))));
            Assert.Equal([("rounds.items+2", "u2"), (null, null)], updates.Select(update => (update.AddedIteration, update.AddedWithdrawnBy)));

            // The round added for the first update is taken back: its check never runs, and the round before's items
            // alone were built.
            Assert.Equal([("rounds.item-check", string.Empty)], checks);
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(
                ["rounds.items[0].build", "rounds.items[1].build"],
                steps.Where(step => step.Step == "rounds.items.build").Select(step => step.Instance).Order(StringComparer.Ordinal));
            Assert.Equal(
                (nameof(FlowInstanceState.Skipped), "round 2 of 'rounds.items', which update u1 added, was taken back by update u2 before it opened: nothing is owed it"),
                (StepOf(harness, layout, "rounds.item-check+2").State, StepOf(harness, layout, "rounds.item-check+2").SkippedBecause));
            Assert.DoesNotContain(steps, step => step.Instance == "rounds.items+2");
            Assert.Equal(nameof(FlowInstanceState.Done), StepOf(harness, layout, "rounds").State);

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            Assert.Equal(
                [
                    "  - added 'three': owed to a round added to 'items', withdrawn by update u2 before it was built",
                    "  - round 2 of 'rounds.items' was added for update u1, and taken back by update u2 before it opened: nothing was owed it any more",
                    "  - removed 'three': carried by no instance, nothing was built and nothing is undone",
                ],
                File.ReadAllLines(layout.ReportFile).Where(line => line.StartsWith("  - added", StringComparison.Ordinal) || line.StartsWith("  - removed", StringComparison.Ordinal) || line.StartsWith("  - round", StringComparison.Ordinal)));
        }

        // The help and the architecture say it where they say how the pieces are placed.
        Assert.Contains(
            "a removed piece naming work no instance carries withdraws what an earlier update owes a round under that name, so no "
                + "round builds it, and that piece says it was withdrawn before it was built;",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "such piece ends in its own update's entry as withdrawn by this one before it was built (`FlowCoordinator.WithdrawWhatIsOwed`), so no round builds what the plan took back.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The runner of <see cref="Ended"/> or <see cref="Looped"/> whose first update adds "three", whose second withdraws
    /// it and whose third adds "four"; every check that opens a round notes in <paramref name="checks"/> the owed work it
    /// was handed.
    /// </summary>
    private static FakeRunner AddingThenWithdrawing(List<(string Instance, string Owed)> checks, JsonNode? plan = null)
    {
        var planned = 0;

        return AddingThree(checks, plan).On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) switch
        {
            1 => Concluded(new JsonArray(Piece("added", Item("three"), "the registry is a third work item")), Item("one"), Item("two"), Item("three")),
            2 => Concluded(new JsonArray(Piece("removed", Item("three"), "the registry is not built after all")), Item("one"), Item("two")),
            _ => Concluded(new JsonArray(Piece("added", Item("four"), "the cache is a fourth work item")), Item("one"), Item("two"), Item("four")),
        }));
    }

    /// <summary>
    /// A round an update added to a work-item group with no loop around it, whose only work a later update withdraws
    /// before it opens, is taken back and counted against no bound: with the one round amend.maxAddedIterations allows, a
    /// change given after it is taken - never refused as past the group's rounds - and is given the round, which opens
    /// through a new visit of the check and carries that change's work alone.
    /// </summary>
    [Fact]
    public async Task ARoundTakenBack_CountsAgainstNoBound_AndALaterChangeIsGivenItsRound()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThenWithdrawing(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), runName: "r1");

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out problem), problem ?? "taken");

            // Both are planned and done while the audit asks: the round the first added is taken back by the second.
            for (var sessions = 0; UpdatesOf(harness, layout).Updates.Any(update => update.State != FlowUpdateStates.Done); sessions++)
            {
                Assert.True(sessions < 20, "the updates were never done");
                _ = await coordinator.EndsAsync(Token);
            }

            Assert.Equal("u2", UpdatesOf(harness, layout).Updates[0].AddedWithdrawnBy);

            // The run has been given no round: a change given now is taken, and is given the round.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the cache as well", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var updates = UpdatesOf(harness, layout).Updates;
            Assert.Equal(
                [("u1", "rounds.items+2", "u2", (string?)null), ("u2", null, null, null), ("u3", "rounds.items+2", null, "rounds.items+2")],
                updates.Select(update => (update.Id, update.AddedIteration, update.AddedWithdrawnBy, update.StandingIteration)));
            Assert.Equal([("four", "rounds.items+2[0]", "done")], updates[2].ThePieces.Select(piece => (piece.ItemName()!, piece.Placed, piece.Ended)));
            Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+3", "four")], checks);
            Assert.Equal(
                [
                    "round 2 of 'rounds.items' was added for update u1: the run has been given 1 of the 1 amend.maxAddedIterations allows",
                    "round 2 of 'rounds.items' was added for update u3: the run has been given 1 of the 1 amend.maxAddedIterations allows",
                ],
                SpeltRun.ReadEvents(layout).Events.Where(written => written.Kind == "iterationAdded").Select(written => written.Detail));
            Assert.Equal(
                [("rounds.items+2[0].build", "four"), ("rounds.items[0].build", "one"), ("rounds.items[1].build", "two")],
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
                    .Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done))
                    .Select(step => (step.Instance, FlowWorkItems.NameOf(step.Item)!))
                    .OrderBy(built => built.Instance, StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// An iteration an update added to a loop at its bound, whose only work a later update withdraws before the iteration
    /// is made, is taken back: the loop's bound reads as it did before it was added, so the loop asks its bound's question
    /// again - the one the added iteration had withdrawn - and, accepted, ends with no iteration run for nothing. The
    /// update's entry, the report and the listing say the iteration was taken back.
    /// </summary>
    [Fact]
    public async Task AnIterationAddedWhoseWorkIsWithdrawnBeforeItIsMade_IsTakenBack_AndTheBoundAsksAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Looped());
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThenWithdrawing([], plan: Concluded(Item("one"))), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            await DriveAsync(coordinator, held: "loopBound");
            var first = coordinator.OpenQuestions.Single(asked => asked.Kind == "loopBound");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out problem), problem ?? "taken");

            // The first update's iteration withdraws the bound's question; the second takes the iteration back, and the
            // bound asks again.
            _ = await DriveAsync(coordinator, held: "loopBound");
            var again = coordinator.OpenQuestions.Single(asked => asked.Kind == "loopBound");
            Assert.NotEqual(first.Id, again.Id);
            Assert.Equal(
                [("rounds#2", "u2", (string?)null), (null, null, null)],
                UpdatesOf(harness, layout).Updates.Select(update => (update.AddedIteration, update.AddedWithdrawnBy, update.StandingIteration)));

            Assert.True(coordinator.TryAnswer(again.Id, "accept", null, out _));
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance.StartsWith("rounds#2", StringComparison.Ordinal));
            Assert.Equal(
                [(first.Id, "withdrawn"), (again.Id, "answered")],
                harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Where(asked => asked.Kind == "loopBound").Select(asked => (asked.Id, asked.State)));

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            Assert.Contains("  - round 2 of 'rounds' was added for update u1, and taken back by update u2 before it opened: nothing was owed it any more", File.ReadAllLines(layout.ReportFile));

            var listed = OrchestrationReports.List(
                [new OrchestratorInventory(
                    layout,
                    new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = DateTimeOffset.UtcNow, Parallel = 4 },
                    [],
                    [],
                    [],
                    new FlowRunInventory(harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), new FlowEngineState(FlowEngineState.None, null, []), harness.OrchestrationStore.ReadFlowUpdates(layout)))],
                questions: false,
                json: false);

            Assert.Equal(
                [
                    "  plan update u1 (amendment): done",
                    "    round 2 of 'rounds' was added for update u1, and taken back by update u2 before it opened: nothing was owed it any more",
                    "  plan update u2 (amendment): done",
                ],
                UpdateLinesOf(listed));
        }
    }

    /// <summary>
    /// A crash once the entry of the update whose round was taken back says so, before the check drawn again for that round
    /// is ended, is gone on from by the resume: the round is closed again from the entry - the check ends skipped and never
    /// runs, the round is never made - and a record written before rounds were taken back reads as it did.
    /// </summary>
    [Fact]
    public async Task ACrashOnceARoundIsTakenBack_BeforeItIsClosed_IsClosedByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.AddedWithdrawnBy is not null));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThenWithdrawing([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the round taken back in the first update's entry, and the check drawn for it not ended.
        Assert.Equal("u2", UpdatesOf(harness, layout).Updates[0].AddedWithdrawnBy);
        Assert.Equal(nameof(FlowInstanceState.NotStarted), StepOf(harness, layout, "rounds.item-check+2").State);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThenWithdrawing(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Empty(checks);
            Assert.Equal(nameof(FlowInstanceState.Skipped), StepOf(harness, layout, "rounds.item-check+2").State);
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds.items+2");
        }

        // An entry written before rounds were taken back reads as one whose round stands.
        var older = System.Text.Json.JsonSerializer.Deserialize<FlowUpdateEntry>("""{"id":"u1","cause":"amendment","state":"done","takenAt":"2026-09-30 16:32:14","amendment":"add it","addedIteration":"rounds.items+2"}""", DssHarness.Core.FileSystem.JsonStateFile.Options)!;
        Assert.Equal(((string?)null, "rounds.items+2"), (older.AddedWithdrawnBy, older.StandingIteration));
    }

    /// <summary>
    /// A crash once the update that withdrew the work of a round another added is done, before that round is taken back,
    /// is gone on from by the resume: the round is taken back from the entries as the session takes the run up - the
    /// update that added it says so, the check drawn for it ends skipped and never runs, the round is never made - for the
    /// updates whose added round stands and is not made are read as the session begins.
    /// </summary>
    [Fact]
    public async Task ACrashOnceTheWithdrawingUpdateIsDone_BeforeTheRoundIsTakenBack_IsTakenBackByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update is { Id: "u2", State: FlowUpdateStates.Done }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThenWithdrawing([]), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the second update done, and the round the first added standing still.
        Assert.Equal(
            [("u1", FlowUpdateStates.Done, (string?)null, (string?)"rounds.items+2"), ("u2", FlowUpdateStates.Done, null, null)],
            UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.AddedWithdrawnBy, update.StandingIteration)));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThenWithdrawing(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Empty(checks);
            Assert.Equal("u2", UpdatesOf(harness, layout).Updates[0].AddedWithdrawnBy);
            Assert.Equal(nameof(FlowInstanceState.Skipped), StepOf(harness, layout, "rounds.item-check+2").State);
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds.items+2");
        }
    }

    /// <summary>
    /// A round an update added that a failure's stop left never run - the check that opens it failed, and its policy ended the
    /// run - is drawn again by the session that goes on, under its own id, and built: between the two, as that session takes
    /// it back, the update that added it is among those whose round stands and is not made, which the turn that takes it back
    /// is held to (<see cref="KeptLooks.Turned"/>), at the cost of the updates that added what it took back: a set that said
    /// otherwise there is seen at that very turn, as a look at every update sees it (<see cref="KeptLooks.HoldTheTakeBack"/>).
    /// Red where the take-back of a step the stop left does not read again the updates that added it: the update would stay out
    /// of that set while its round is not made; and red where the turn that takes it back is not looked at so.
    /// </summary>
    [Fact]
    public async Task ARoundAddedThatAStopLeftNeverRun_IsTakenBackAndDrawnAgain_AsWhatMayBeTakenBackUntilItIsMade()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Ended().Replace(
            "      - name: item-check\n        type: validate-plan\n",
            "      - name: item-check\n        type: validate-plan\n        onFailure: stop\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var adding = AddingThree(checks);
        var opened = 0;
        var runner = AddingThree(checks).OnAsync("item-check", async (run, cancellationToken) => run.Spelling == "rounds.item-check+2" && Interlocked.Increment(ref opened) == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the check could not read the plan")
            : await adding.RunAsync(run, cancellationToken).ConfigureAwait(false));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var stopped = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Failed == stopped.Status, stopped.Summary);
        }

        // On disk: the round the update added drawn never run, for the check that opens it failed and ended the run.
        Assert.Equal(
            (nameof(FlowInstanceState.Failed), nameof(FlowInstanceState.NotRun)),
            (StepOf(harness, layout, "rounds.item-check+2").State, StepOf(harness, layout, "rounds.items+2").State));
        Assert.Equal(("u1", FlowUpdateStates.Done, (string?)"rounds.items+2"), UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.StandingIteration)).Single());

        var (_, _, again) = Records("r1", temp.Path, definition);
        var look = new KeptLooks();
        var (seen, alone) = ((Exception?)null, (Exception?)null);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), scheduled: (turn, run) =>
            {
                // The turn that takes the round back, shown a set that left out the update that added it, and put back after.
                if (alone is null && turn is { Kind: FlowTurnKind.TookBack, Instance.Spelling: "rounds.items+2" })
                {
                    var mayBeTakenBack = (HashSet<string>)run.AddedNotMade;
                    Assert.True(mayBeTakenBack.Remove("u1"));
                    alone = Record.Exception(() => KeptLooks.HoldTheTakeBack(run)) ?? new InvalidOperationException("a look at every update saw nothing");
                    seen = Record.Exception(() => look.Turned(turn, run)) ?? new InvalidOperationException("the turn that took the round back was looked at and nothing was seen");
                    _ = mayBeTakenBack.Add("u1");
                    return;
                }

                look.Turned(turn, run);
            });

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal("the engine keeps  as the updates whose added iteration or round is not made, and a look over every update finds u1", alone?.Message);
        Assert.Equal(alone!.Message, seen?.Message);

        Assert.Equal(
            (nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done), nameof(FlowInstanceState.Done)),
            (StepOf(harness, layout, "rounds.item-check+2").State, StepOf(harness, layout, "rounds.items+2").State, StepOf(harness, layout, "rounds.items+2[0].build").State));
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds.items+3");
    }

    /// <summary>
    /// The runner of <see cref="AuditedLater"/>: the plan holds "one" and "two"; the first update adds "three", owed to
    /// the loop's second iteration, and the second withdraws it - or, <paramref name="changed"/>, does it differently; the
    /// second iteration's round holds only the work owed it; and every check that opens a round notes in
    /// <paramref name="checks"/> the owed work it was handed.
    /// </summary>
    private static FakeRunner OwingThenChanging(List<(string Instance, string Owed)> checks, bool changed)
    {
        var planned = 0;
        var again = Item("three");
        again["title"] = "The registry, done differently";

        return AddingThree(checks)
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) == 1
                ? Concluded(new JsonArray(Piece("added", Item("three"), "the registry is a third work item")), Item("one"), Item("two"), Item("three"))
                : changed
                    ? Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the registry is done differently")), Item("one"), Item("two"), again.DeepClone())
                    : Concluded(new JsonArray(Piece("removed", Item("three"), "the registry is not built after all")), Item("one"), Item("two"))))
            .On("item-check", run =>
            {
                var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();

                lock (checks)
                {
                    checks.Add((run.Spelling, string.Join(",", owed.Select(FlowWorkItems.NameOf))));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = true,
                    ["problems"] = new JsonArray(),
                    ["items"] = run.Spelling.StartsWith("rounds#1.", StringComparison.Ordinal) ? UnionOf(run) : owed.DeepClone(),
                });
            });
    }

    /// <summary>
    /// Drives a run of <see cref="AuditedLater"/> to the audit of its second round: through the first round and its review,
    /// where an amendment adds work owed to the second iteration, and that iteration's check, which joins it - the round's
    /// group not expanded while the audit asks. Answers every other question to go on.
    /// </summary>
    private static async Task<FlowQuestion> UntilTheSecondRoundsAuditAsync(FlowCoordinator coordinator)
    {
        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
        var review = await UntilAskedAsync(coordinator, "reviewed?");

        Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
        Assert.True(coordinator.TryAnswer(review.Id, "go", null, out _));
        return await UntilAskedAsync(coordinator, "audited?");
    }

    /// <summary>
    /// An update done that withdraws or changes work the check that opens a round has joined to it, before the round's
    /// work-item group expands, draws that check again - with every step of its scope after it, the audit that waits
    /// between it and the group among them, its question withdrawn - so the round opens with what the updates owe it now:
    /// a withdrawn item is never built, and a changed one is built as its newest piece says, never as the piece it
    /// replaced. The update's entry and the report name the check drawn again.
    /// </summary>
    /// <param name="changed">Whether the second update does the owed work differently, rather than withdraw it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateChangingWorkACheckJoinedToARoundNotExpanded_DrawsTheCheckAgain(bool changed)
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedLater());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, OwingThenChanging(checks, changed), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver(changed ? "do the registry differently" : "drop the registry after all", "amend-orchestrator-request", out var problem), problem ?? "taken");

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var updates = UpdatesOf(harness, layout).Updates;
            Assert.Equal(((string?)null, "rounds#2.item-check"), (updates[0].CheckedAgain, updates[1].CheckedAgain));

            // The work joined the round of the iteration under way, whose check had yet to open it: no iteration was added.
            Assert.Equal([(string?)null, null], updates.Select(update => update.AddedIteration));
            Assert.Equal(
                changed
                    ? [("u1", "added", "the next iteration of 'rounds'", (string?)null, "carried on by update u2, whose piece names the same work item"), ("u2", "changed", "the next iteration of 'rounds'", "rounds#2.items[0]", "done")]
                    : [("u1", "added", "the next iteration of 'rounds'", null, "withdrawn by update u2 before it was built"), ("u2", "removed", "the next iteration of 'rounds'", null, "'rounds#2.items' opened without it: nothing was built and nothing is undone")],
                updates.SelectMany(update => update.ThePieces.Select(piece => (update.Id, piece.Kind, piece.OwedTo, piece.Placed, piece.Ended))));

            // The check ran again on what the updates owe the round now, and the audit between it and the group with it;
            // the changed item is built by the step that carries changed work.
            Assert.Equal([("rounds#1.item-check", string.Empty), ("rounds#2.item-check", "three"), ("rounds#2.item-check+2", changed ? "three" : string.Empty)], checks);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Skipped), nameof(FlowInstanceState.Done)), (steps["rounds#2.item-audit"].State, steps["rounds#2.item-audit+2"].State));
            Assert.Equal(
                changed
                    ? [("rounds#1.items[0].build", "The one item"), ("rounds#1.items[1].build", "The two item"), ("rounds#2.items[0].build", "The registry, done differently")]
                    : [("rounds#1.items[0].build", "The one item"), ("rounds#1.items[1].build", "The two item")],
                steps.Values
                    .Where(step => step.Step is "rounds.items.build" or "rounds.items.rebuild" && step.State == nameof(FlowInstanceState.Done))
                    .Select(step => (step.Instance, (step.Item as JsonObject)?["title"]?.GetValue<string>()))
                    .OrderBy(built => built.Instance, StringComparer.Ordinal));

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            Assert.Contains(
                "  - 'rounds#2.item-check' is drawn again for update u2: the work updates owe its round, which it had joined, changed before the round opened",
                File.ReadAllLines(layout.ReportFile));
        }
    }

    /// <summary>
    /// A work item of a round's own list - one no update owed it and no instance carries - that an update withdraws before the
    /// round opens is never built: the withdrawal is owed the round, its check is drawn again and handed it, and the round opens
    /// with the rest of its list and the work owed it. Red where the withdrawal of such an item is said to need nothing
    /// (<c>FlowCoordinator.OpeningUnderWay</c>), for the round then builds it.
    /// </summary>
    [Fact]
    public async Task AnItemOfARoundsOwnListWithdrawn_BeforeTheRoundOpens_IsNeverBuilt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedLater());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, ListingItsOwn(checks, Piece("removed", Item("five"), "the fifth is not built after all")), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the fifth", "amend-orchestrator-request", out var problem), problem ?? "taken");
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(["rounds#1.item-check: owed , withdrawn ", "rounds#2.item-check: owed three, withdrawn ", "rounds#2.item-check+2: owed three, withdrawn five"], checks);
        Assert.Equal(["rounds#2.items[0].build: The six item", "rounds#2.items[1].build: The three item"], BuiltInTheSecondRound(harness, layout));

        var withdrawn = UpdatesOf(harness, layout).Updates[1];
        Assert.Equal(
            ("rounds#2.item-check", (bool?)true, "'rounds#2.items' opened without it: nothing was built and nothing is undone"),
            (withdrawn.CheckedAgain, withdrawn.ThePieces.Single().Withdrawal, withdrawn.ThePieces.Single().Ended));
    }

    /// <summary>
    /// A work item of a round's list read of a red entry is held to the logs of the entry it was read of, though an update withdrew
    /// an item before it: the round's list joins its own list, its check's and a leg's last lines, the update withdraws the
    /// first item of the round's own list before the round opens, and the leg's line alone keeps where it came from. Red where
    /// an item is found what it was read of by its place in the list the round opens with, not in the list as it was read
    /// (<c>FlowCoordinator.OpenTheItems</c>).
    /// </summary>
    [Fact]
    public async Task AnItemReadOfARedEntry_AfterOneWithdrawnBeforeTheRoundOpens_IsHeldToItsOwnEntry()
    {
        using var temp = new TempDirectory();
        var flow = WithItsOwnList(AuditedLater());

        foreach (var (was, now) in new[]
        {
            ("        forEach: 'item-check.items'\n", "        forEach: 'union(list.items, item-check.items, lint.red[0].tail)'\n"),
            ("  - name: rounds\n    dependsOn: [planning]\n", "  - name: lint\n    type: build\n  - name: rounds\n    dependsOn: [planning, lint]\n"),
        })
        {
            Assert.Contains(was, flow, StringComparison.Ordinal);
            flow = flow.Replace(was, now, StringComparison.Ordinal);
        }

        var definition = Parse(flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var runner = ListingItsOwn([], Piece("removed", Item("five"), "the fifth is not built after all"))
                .On("lint", run => FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: JsonNode.Parse($$"""
                        {"passed": false, "red": [
                          {"leg": "a", "tail": ["a1"], "digest": null, "log": "a.log", "read": "{{DssHarness.Core.Agents.Runtime.KeptResults.EntryId(run.Instance, "a")}}"}
                        ]}
                        """)) with
                {
                    RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], [])],
                });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the fifth", "amend-orchestrator-request", out var problem), problem ?? "taken");
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // Each item of the second round, by its place, and whether it keeps the logs it was read of.
        var items = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
            .Where(step => step is { Group: true, Step: "rounds.items.items" } && step.Instance.StartsWith("rounds#2.", StringComparison.Ordinal))
            .OrderBy(step => step.Instance, StringComparer.Ordinal)
            .Select(step => (FlowWorkItems.NameOf(step.Item) ?? step.Item!.GetValue<string>(), step.Origins?.Any(origin => origin.Name == "item") == true))
            .ToList();

        Assert.Equal([("six", false), ("three", false), ("a1", true)], items);
    }

    /// <summary>
    /// A work item an owed piece put in the place of a red entry the round's list read - the entry a work item that names its
    /// log, the piece the item done differently - keeps no log of that entry: what it holds is the piece's, read of nothing in
    /// the list. Red where an item an owed piece replaced is held to the logs of the place it stands in
    /// (<c>FlowCoordinator.OpenTheItems</c>), so a step its policy keeps from that log is told the plan's item as nothing.
    /// </summary>
    [Fact]
    public async Task AnItemAnOwedPieceReplaced_KeepsNoLogOfTheEntryItStandsInThePlaceOf()
    {
        using var temp = new TempDirectory();
        var flow = WithItsOwnList(AuditedLater());

        foreach (var (was, now) in new[]
        {
            ("        forEach: 'item-check.items'\n", "        forEach: 'union(item-check.items, lint.red)'\n"),
            ("  - name: rounds\n    dependsOn: [planning]\n", "  - name: lint\n    type: build\n  - name: rounds\n    dependsOn: [planning, lint]\n"),
        })
        {
            Assert.Contains(was, flow, StringComparison.Ordinal);
            flow = flow.Replace(was, now, StringComparison.Ordinal);
        }

        var definition = Parse(flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var differently = Item("five");
        differently["title"] = "The five item, done differently";

        using (records)
        {
            var runner = ListingItsOwn([], Piece("changed", differently, "the fifth is done differently"))
                .On("lint", run =>
                {
                    // A red entry that is a work item, named as the plan names one, holding its log.
                    var entry = Item("five");
                    entry["leg"] = "a";
                    entry["tail"] = new JsonArray("a1");
                    entry["digest"] = null;
                    entry["log"] = "a.log";
                    entry["read"] = DssHarness.Core.Agents.Runtime.KeptResults.EntryId(run.Instance, "a");

                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["passed"] = false, ["red"] = new JsonArray(entry) }) with
                    {
                        RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], [])],
                    };
                });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the fifth differently", "amend-orchestrator-request", out var problem), problem ?? "taken");
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // The fifth items of the second round, by their place - the check's own and the one in the red entry's place: each
        // built as the piece says, and neither keeping the entry's logs.
        var fifths = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
            .Where(step => step is { Group: true, Step: "rounds.items.items" } && step.Instance.StartsWith("rounds#2.", StringComparison.Ordinal) && FlowWorkItems.NameOf(step.Item) == "five")
            .OrderBy(step => step.Instance, StringComparer.Ordinal)
            .Select(step => (step.Item!["title"]!.GetValue<string>(), step.Item!["log"] is null, step.Origins?.Any(origin => origin.Name == "item") == true))
            .ToList();

        Assert.Equal([("The five item, done differently", true, false), ("The five item, done differently", true, false)], fifths);
    }

    /// <summary>
    /// A round that failed and that its handler sends back opens on what the updates owe it as it opens, though its check was
    /// handed less: what the round before took is owed it again, one update given while the handler asked - a piece added,
    /// one changed, one taken back - has the check drawn again and handed it, and no iteration is added for work the round that
    /// opens again takes; nor is that check told its own items are another round's. With no update since, the round opens from the check it had, with what that check was handed. Red
    /// where the round opens again on the list of the check before (<c>FlowCoordinator.DrawsItsCheckAgain</c>), where what it
    /// took is not owed it again (<c>FlowCoordinator.OweAgainWhatItTook</c>), or where an iteration is added for the work while
    /// the round's failure is still to be decided (<c>FlowCoordinator.RoundToOpenIn</c>).
    /// </summary>
    /// <param name="given">What the update given while the handler asks does: nothing given, a piece added, one changed, or one taken back.</param>
    /// <param name="again">What the check's visit drawn again was handed; null where none is drawn.</param>
    /// <param name="last">What the round that opened again carried its last item out by.</param>
    [Theory]
    [InlineData("nothing", null, "rounds#2.items+2[2].build: The three item")]
    [InlineData("added", "three,four", "rounds#2.items+2[3].build: The four item")]
    [InlineData("changed", "three", "rounds#2.items+2[2].build: The registry, done differently")]
    [InlineData("removed", "three", "rounds#2.items+2[2].build: The three item, taken back")]
    public async Task ARoundSentBackAfterItFailed_OpensOnWhatTheUpdatesOweItNow(string given, string? again, string last)
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithItsOwnList(WithNoAgent(AuditedLater())) + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        then: items\n        question: mend?\n        options: [go, stop]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();
        var different = Item("three");
        different["title"] = "The registry, done differently";
        var back = Item("three");
        back["title"] = "The three item, taken back";
        var piece = given switch
        {
            "added" => Piece("added", Item("four"), "a fourth work item"),
            "changed" => Piece("changed", different, "the registry is done differently"),
            _ => Piece("removed", back, "the registry is not built after all"),
        };

        using (records)
        {
            var runner = ListingItsOwn(checks, piece)
                .On("build", run => run.Spelling == "rounds#2.items[2].build"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var audit = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await UntilAskedAsync(coordinator, "mend?");

            if (given != "nothing")
            {
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("change the round", "amend-orchestrator-request", out var problem), problem ?? "taken");
            }

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            (string[])[
                "rounds#1.item-check: owed , withdrawn ",
                "rounds#2.item-check: owed three, withdrawn ",
                .. again is null ? [] : new[] { $"rounds#2.item-check+2: owed {again}, withdrawn " },
            ],
            checks);
        Assert.Equal(
            (string[])[
                "rounds#2.items+2[0].build: The five item",
                "rounds#2.items+2[1].build: The six item",
                .. given == "added" ? ["rounds#2.items+2[2].build: The three item"] : Array.Empty<string>(),
                last,
            ],
            BuiltInTheSecondRound(harness, layout).Where(built => built.StartsWith("rounds#2.items+2[", StringComparison.Ordinal)));

        // Each update's piece says the round that opened again carried it out, and no iteration was added for any.
        Assert.Equal(
            given switch
            {
                "nothing" => [("u1", (string?)null, "rounds#2.items+2[2]", "done")],
                "added" => [("u1", null, "rounds#2.items+2[2]", "done"), ("u2", null, "rounds#2.items+2[3]", "done")],
                _ => [("u1", null, null, "carried on by update u2, whose piece names the same work item"), ("u2", null, "rounds#2.items+2[2]", "done")],
            },
            UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.AddedIteration, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended)));

        // The piece of the update given while the handler asked says it is owed to the round that opens in the failed one's
        // place, as it was: never to an iteration no update added.
        Assert.All(UpdatesOf(harness, layout).Updates.Skip(1), update => Assert.Equal("'items', which opens again", update.ThePieces.Single().OwedTo));
    }

    /// <summary>
    /// A round that failed and whose handler takes the failure without sending it back may open again while the handler
    /// asks, so a piece given then is owed to the round that would open in its place; once the handler has ended and no
    /// visit opened there, the loop's next iteration takes the work, and the piece's entry says it is owed to that
    /// iteration, where it is carried out. Red where the entry goes on naming a round that never opened
    /// (<c>FlowCoordinator.OwedElsewhere</c>).
    /// </summary>
    [Fact]
    public async Task APieceOwedToARoundThatMayOpenAgain_IsOwedTheNextIteration_WhereTheRoundDoesNot()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithItsOwnList(WithNoAgent(AuditedLater())) + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        question: mend?\n        options: [go, stop]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();

        using (records)
        {
            var runner = ListingItsOwn(checks, Piece("added", Item("four"), "a fourth work item"))
                .On("build", run => run.Spelling == "rounds#2.items[2].build"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var audit = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await UntilAskedAsync(coordinator, "mend?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add a fourth", "amend-orchestrator-request", out var problem), problem ?? "taken");

            _ = await DriveAsync(coordinator);
        }

        var piece = UpdatesOf(harness, layout).Updates.Last().ThePieces.Single();
        Assert.Equal(("the next iteration of 'rounds'", true), (piece.OwedTo, piece.Placed?.StartsWith("rounds#3.items[", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A round of the work-item group with no loop around it that failed, and whose handler takes the failure without sending
    /// it back, may open again while the handler asks, so a piece given then is owed to the round that would open in its
    /// place; once the handler has ended and no visit opened there, a round is added to the group for the work, and the
    /// piece's entry says it is owed to that round, where it is carried out. Red where the entry goes on naming a round that
    /// never opened once the round is added (<c>FlowCoordinator.AddARoundOwed</c>, <c>FlowCoordinator.OwedElsewhere</c>).
    /// </summary>
    [Fact]
    public async Task APieceOwedToARoundWithNoLoopAroundIt_ThatMayOpenAgain_IsOwedTheRoundAdded_WhereItDoesNot()
    {
        const string Audit = "\n  - name: audit\n";
        Assert.Contains(Audit, Ended(), StringComparison.Ordinal);

        using var temp = new TempDirectory();
        var definition = Parse(WithNoAgent(Ended().Replace(
            Audit,
            "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        question: mend?\n        options: [go, stop]" + Audit,
            StringComparison.Ordinal)));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var runner = AddingThree([])
                .On("build", run => run.Spelling == "rounds.items[1].build"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilAskedAsync(coordinator, "mend?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            // The update is done while the handler asks: its piece is owed to the round that may open in the failed one's
            // place, and no round is added beside it.
            var owing = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal((FlowUpdateStates.Done, (string?)null, "'items', which opens again"), (owing.State, owing.AddedIteration, owing.ThePieces.Single().OwedTo));

            _ = await DriveAsync(coordinator);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal(
            ("rounds.items+2", "a round added to 'items'", "rounds.items+2[0]", "done"),
            (update.AddedIteration, update.ThePieces.Single().OwedTo, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended));
    }

    /// <summary>
    /// A round that failed before it opened any item - a cap on the run's instances refused its list - and that its handler
    /// sends back is a round still to open from its check: an update given while the handler asks, which takes items of that
    /// check's list out - one the check was handed, one of its own - is owed to the round as withdrawals and is the update that
    /// draws the check again, though one done after it changes nothing the round is owed; the round that opens again never
    /// builds those items, and fits the cap without them. Red where a round may open from its check only while its group has drawn no visit since
    /// (<c>FlowCoordinator.RoundMayOpenFrom</c>): the withdrawal reads as work nothing built.
    /// </summary>
    [Fact]
    public async Task ARoundThatFailedBeforeItOpenedAnyItem_IsOwedAWithdrawalOfAnItemOfItsChecksList()
    {
        using var temp = new TempDirectory();
        var definition = Parse(CappedAndMended(53));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();
        var planned = 0;

        using (records)
        {
            // The second update takes the registry and the fifth item out; the third, done after it, changes nothing owed.
            var runner = ListingItsOwn(checks)
                .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) switch
                {
                    1 => Concluded(new JsonArray(Piece("added", Item("three"), "a third work item")), Item("one"), Item("two"), Item("three")),
                    2 => Concluded(new JsonArray(Piece("removed", Item("three"), "the registry is not built after all"), Piece("removed", Item("five"), "nor the fifth")), Item("one"), Item("two")),
                    _ => Concluded(new JsonArray(), Item("one"), Item("two")),
                }));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var audit = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await UntilAskedAsync(coordinator, "mend?");
            Assert.Equal((FlowInstanceState.Failed, (int?)HarnessExit.Refused, 0), (coordinator.Instances["rounds#2.items"].State, coordinator.Instances["rounds#2.items"].Exit, coordinator.Instances.Keys.Count(id => id.StartsWith("rounds#2.items[", StringComparison.Ordinal))));

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("nothing more", "amend-orchestrator-request", out problem), problem ?? "taken");

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            ["rounds#1.item-check: owed , withdrawn ", "rounds#2.item-check: owed three, withdrawn ", "rounds#2.item-check+2: owed , withdrawn three,five"],
            checks);
        Assert.Equal(
            ["rounds#2.items+2[0].build: The six item"],
            BuiltInTheSecondRound(harness, layout));

        var updates = UpdatesOf(harness, layout).Updates;
        Assert.Equal(
            [("u1", null), ("u2", "rounds#2.item-check"), ("u3", null)],
            updates.Select(update => (update.Id, update.CheckedAgain)));
        Assert.Equal(
            [("three", (bool?)true, (string?)null, (string?)"'rounds#2.items+2' opened without it: nothing was built and nothing is undone"), ("five", true, null, "'rounds#2.items+2' opened without it: nothing was built and nothing is undone")],
            updates[1].ThePieces.Select(piece => (piece.ItemName(), piece.Withdrawal, piece.Placed, piece.Ended)));
    }

    /// <summary>
    /// The flow of <see cref="WithItsOwnList"/> over <see cref="AuditedLater"/>, its items making no agent, under a cap of
    /// <paramref name="most"/> step instances, with a handler that asks of a failure of the round and sends it back.
    /// </summary>
    /// <param name="most">The run's maxInstances.</param>
    private static string CappedAndMended(int most)
    {
        var flow = WithItsOwnList(WithNoAgent(AuditedLater()));
        Assert.StartsWith("name: flow\n", flow, StringComparison.Ordinal);
        return flow.Replace("name: flow\n", $"name: flow\nmaxInstances: {most.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n", StringComparison.Ordinal)
            + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        then: items\n        question: mend?\n        options: [go, stop]";
    }

    /// <summary>
    /// A round the end of the run left never run, which the session that takes the run up opens, opens on what the updates owe
    /// it then: an update done while the run stopped withdrew work its check had joined, so the check is drawn again as the
    /// session begins, and the withdrawn item is never built. Red where the round so taken back opens from the check it had
    /// (<c>FlowCoordinator.CheckToOpenFrom</c>, <c>FlowCoordinator.DrawsItsCheckAgain</c>).
    /// </summary>
    [Fact]
    public async Task ARoundTheEndOfTheRunLeftNeverRun_OpensAtTheResume_OnWhatTheUpdatesOweItThen()
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedLater() + "\n      - name: side\n        type: orient\n        when: 'iteration != 1'\n        dependsOn: [item-check]", then: null);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = 0;

        using (records)
        {
            var runner = ListingItsOwn([]);
            var side = runner.Hold("side");
            _ = runner.OnAsync("planupdate", async (_, _) =>
            {
                if (Interlocked.Increment(ref planned) == 1)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", Item("three"), "a third work item")), Item("one"), Item("two"), Item("three")));
                }

                // The failure that ends the run comes while the update is planned, and is on the records before the plan stands.
                side.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed));
                await EndedAsync(harness, layout, "rounds#2.side", nameof(FlowInstanceState.Failed));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("removed", Item("three"), "not built after all")), Item("one"), Item("two")));
            });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var review = await UntilAskedAsync(coordinator, "reviewed?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(review.Id, "go", null, out _));

            var session = Task.Run(() => coordinator.RunAsync(Token), Token);
            await EndedAsync(harness, layout, "rounds#2.item-audit", nameof(FlowInstanceState.Paused));

            // The step whose failure ends the run is at work before the update holds the round: one not started would wait for it.
            await EndedAsync(harness, layout, "rounds#2.side", nameof(FlowInstanceState.Running));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("drop the registry after all")));
            _ = await coordinator.Ends(session);
        }

        // The run ended with the round never run and the update done: nothing drew the check again.
        var stood = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, step => step.State, StringComparer.Ordinal);
        Assert.Equal((nameof(FlowInstanceState.NotRun), FlowUpdateStates.Done), (stood["rounds#2.items"], UpdatesOf(harness, layout).Updates[1].State));
        Assert.DoesNotContain("rounds#2.item-check+2", stood.Keys);

        var checks = new List<string>();
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var going = ListingItsOwn(checks);
            var resumed = TestAdvice.Coordinator(definition, going, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The audit over the list the check had made asks still, and holds the loop's end: answered, the loop ends failed over
            // the step that failed, and the run with it.
            Assert.True(resumed.TryAnswer(Assert.Single(resumed.OpenQuestions).Id, "go", null, out var refused), refused);
            Assert.Equal(FlowRunStatus.Failed, (await resumed.EndsAsync(Token)).Status);

            // The session after runs that step again, and the round is about to open from the list the check had made.
            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary}; started {string.Join(", ", going.Started)}");
        }

        // The withdrawal, placed before the second iteration drew its round, was owed to the iteration after the first round's,
        // which carried it, as its entry says.
        Assert.Equal("the next iteration of 'rounds'", UpdatesOf(harness, layout).Updates[1].ThePieces.Single().OwedTo);

        Assert.Equal(["rounds#2.item-check+2: owed , withdrawn three"], checks);
        Assert.Equal(["rounds#2.items[0].build: The five item", "rounds#2.items[1].build: The six item"], BuiltInTheSecondRound(harness, layout));
    }

    /// <summary>
    /// A check handed the work updates owe its round, taken up by another engine from the run's records with nothing changed
    /// since, is not drawn again: its record says what it was handed, so what is owed is what it was handed - no visit of the
    /// check is drawn more, and no update's entry names it drawn again. Red where the check's record does not say what it was
    /// handed (<c>FlowStepRecord.Joined</c>), for the engine that takes the run up then reads it handed nothing and draws it
    /// again for work it holds.
    /// </summary>
    [Fact]
    public async Task ACheckHandedOwedWork_TakenUpWithNothingChanged_IsNotDrawnAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedLater());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The second round's check was handed the registry, and its audit asks as the session ends.
            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowSessionEnd end;

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, AddingThree(checks), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // Nothing of the run can run beside its audit's question: a session is begun once it is answered.
            Assert.True(resumed.TryAnswer(Assert.Single(resumed.OpenQuestions).Id, "go", null, out var refused), refused);
            end = await DriveAsync(resumed);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal([("rounds#1.item-check", string.Empty), ("rounds#2.item-check", "three")], checks);
        Assert.Null(Assert.Single(UpdatesOf(harness, layout).Updates).CheckedAgain);
        Assert.DoesNotContain("rounds#2.item-check+2", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance));
    }

    /// <summary>
    /// A round that failed, that its handler sent back and whose check was drawn again, taken up by another engine before it
    /// opens again, opens on what the updates owe it as the session that sent it back would have: the round it left took
    /// nothing that stands, so the work it carried is placed in the round that opens again, never said to be in the round
    /// left. Red where a session's start says what a round its scope holds no more took (<c>FlowCoordinator.SayWhatTheRoundsTook</c>),
    /// for the work owed again then reads as carried by the round that was left.
    /// </summary>
    [Fact]
    public async Task ARoundSentBackAfterItFailed_TakenUpBeforeItOpensAgain_OpensOnWhatTheUpdatesOweIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithItsOwnList(WithNoAgent(AuditedLater())) + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        then: items\n        question: mend?\n        options: [go, stop]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();

        FakeRunner Runner()
            => ListingItsOwn(checks, Piece("added", Item("four"), "a fourth work item"))
                .On("build", run => run.Spelling == "rounds#2.items[2].build"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var audit = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            _ = await UntilAskedAsync(coordinator, "mend?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add a fourth", "amend-orchestrator-request", out var problem), problem ?? "taken");

            // The handler answered, the round is sent back and its check drawn again: the session ends at that check's audit.
            _ = await UntilAskedAsync(coordinator, "audited?");
            Assert.DoesNotContain("rounds#2.items+2", coordinator.Instances.Keys);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        FlowSessionEnd end;

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // Nothing of the run can run beside its audit's question: a session is begun once it is answered.
            Assert.True(resumed.TryAnswer(Assert.Single(resumed.OpenQuestions).Id, "go", null, out var refused), refused);
            end = await DriveAsync(resumed);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["rounds#1.item-check: owed , withdrawn ", "rounds#2.item-check: owed three, withdrawn ", "rounds#2.item-check+2: owed three,four, withdrawn "], checks);
        Assert.Equal(
            ["rounds#2.items+2[0].build: The five item", "rounds#2.items+2[1].build: The six item", "rounds#2.items+2[2].build: The three item", "rounds#2.items+2[3].build: The four item"],
            BuiltInTheSecondRound(harness, layout).Where(built => built.StartsWith("rounds#2.items+2[", StringComparison.Ordinal)));
        Assert.Equal(
            [("u1", (string?)null, (string?)"rounds#2.items+2[2]", (string?)"done"), ("u2", null, "rounds#2.items+2[3]", "done")],
            UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.AddedIteration, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended)));
    }

    /// <summary>
    /// An item of a round's own list withdrawn before the round opens is never built, though the round fails and its handler
    /// sends it back: the withdrawal the check was handed is owed the round that opens again, so that round opens from the same
    /// check, with the rest of its list and the work owed it, and no visit of the check is drawn more. Red where a round sent
    /// back owes again only what its items carried (<c>FlowCoordinator.OweAgainWhatItTook</c>), for the withdrawal then reads as
    /// owed no more, the check is drawn again handed none, and its own list builds the item.
    /// </summary>
    [Fact]
    public async Task AnItemOfARoundsOwnListWithdrawn_IsNeverBuilt_ThoughTheRoundIsSentBackAfterItFailed()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithItsOwnList(WithNoAgent(AuditedLater())) + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        then: items\n        question: mend?\n        options: [go, stop]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();
        FlowSessionEnd end;

        using (records)
        {
            var runner = ListingItsOwn(checks, Piece("removed", Item("five"), "the fifth is not built after all"))
                .On("build", run => run.Spelling == "rounds#2.items[1].build"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the fifth", "amend-orchestrator-request", out var problem), problem ?? "taken");
            end = await DriveAsync(coordinator);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["rounds#1.item-check: owed , withdrawn ", "rounds#2.item-check: owed three, withdrawn ", "rounds#2.item-check+2: owed three, withdrawn five"], checks);
        Assert.Equal(
            ["rounds#2.items+2[0].build: The six item", "rounds#2.items+2[1].build: The three item"],
            BuiltInTheSecondRound(harness, layout).Where(built => built.StartsWith("rounds#2.items+2[", StringComparison.Ordinal)));

        var withdrawn = UpdatesOf(harness, layout).Updates[1].ThePieces.Single();
        Assert.Equal(((bool?)true, (string?)"'rounds#2.items+2' opened without it: nothing was built and nothing is undone"), (withdrawn.Withdrawal, withdrawn.Ended));
    }

    /// <summary>
    /// An item withdrawn by an update done while the check that opens its round is at work is never built: that check has no
    /// list yet, so the withdrawal is owed the round whatever the name, the check's list is found to hold the item as the round
    /// is about to open, and the check is drawn again and handed the withdrawal. Red where a withdrawal of an item no instance
    /// carries is owed a round only when the list it is to open with holds it already (<c>FlowCoordinator.PlaceThePieces</c>),
    /// for the update then withdraws nothing and the round builds the item.
    /// </summary>
    [Fact]
    public async Task AnItemWithdrawnWhileTheRoundsCheckIsAtWork_IsNeverBuilt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithItsOwnList(AuditedLater()));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();
        FlowSessionEnd end;

        using (records)
        {
            var runner = ListingItsOwn(checks, Piece("removed", Item("five"), "the fifth is not built after all"));
            var listing = runner.HoldInstance("rounds#2.item-check");
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var review = await UntilAskedAsync(coordinator, "reviewed?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(review.Id, "go", null, out _));

            // The second round's check is at work, its list not made, while the update that withdraws the fifth item is done.
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);
            await runner.StartedAsync("rounds#2.item-check", session);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("drop the fifth")));
            await UntilAsync(() => UpdatesOf(harness, layout).Updates is [_, { State: FlowUpdateStates.Done }], "the update that withdraws the fifth item was never done");
            listing.SetResult();
            _ = await coordinator.Ends(session);

            end = await DriveAsync(coordinator);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["rounds#1.item-check: owed , withdrawn ", "rounds#2.item-check: owed three, withdrawn ", "rounds#2.item-check+2: owed three, withdrawn five"], checks);
        Assert.Equal(["rounds#2.items[0].build: The six item", "rounds#2.items[1].build: The three item"], BuiltInTheSecondRound(harness, layout));

        var withdrawn = UpdatesOf(harness, layout).Updates[1];
        Assert.Equal(
            ("rounds#2.item-check", (bool?)true, "'rounds#2.items' opened without it: nothing was built and nothing is undone"),
            (withdrawn.CheckedAgain, withdrawn.ThePieces.Single().Withdrawal, withdrawn.ThePieces.Single().Ended));
    }

    /// <summary>
    /// An item of a round that a plan update takes back while the round is open - its work built, so it is brought to rest and
    /// one more item of the round takes its work back - is owed again, where the round is sent back, as what that taking back
    /// left: where the round ended done, the work taken back, and a later step's handler sends it back, a withdrawal from the
    /// list of the round that opens again, which neither builds the item nor takes it back again; where the taking back
    /// failed, and the round with it, work to take back still, which that round carries out; and where the item was withdrawn
    /// before it began - it waited for the run's one open agent - and another item of the round failed, so its handler sends
    /// the round back, a withdrawal again, for nothing of it was built. Red where a <c>removed</c> piece owed again is a
    /// withdrawal whatever became of the item that carried it, or never one, or one only where its work was taken back
    /// (<c>FlowCoordinator.OweAgainWhatItTook</c>).
    /// </summary>
    /// <param name="how">How the update's taking back went: <c>done</c>, the round ended done; <c>failed</c>, and the round with it; or <c>before it began</c>, the item withdrawn while it waited, and another item failed.</param>
    [Theory]
    [InlineData("done")]
    [InlineData("failed")]
    [InlineData("before it began")]
    public async Task AnItemTakenBackInARoundThatIsSentBack_IsOwedAgainAsWhatItsTakingBackLeft(string how)
    {
        var takenBack = how == "done";
        var waited = how == "before it began";

        using var temp = new TempDirectory();

        // An item that is to wait makes an agent of its own, and the run holds one open agent at a time.
        var parsed = Parse(
            WithItsOwnList(waited ? AuditedLater() : WithNoAgent(AuditedLater()))
            + "\n      - name: gate\n        type: orient\n        dependsOn: [items]"
            + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        then: items\n        question: mend?\n        options: [go, stop]"
            + "\n      - name: regate\n        type: pause\n        on: {step: gate, outcome: failure}\n        then: items\n        question: regate?\n        options: [go, stop]");
        var definition = waited ? parsed with { MaxOpenAgents = 1 } : parsed;
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();
        FlowSessionEnd end;

        static FlowStepResult Ending(bool fails)
            => fails ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed) : FlowStepResult.Ended(passed: true, HarnessExit.Success);

        using (records)
        {
            // The step after the round fails once where the taking back is done, so its handler sends the round back; the
            // taking back fails, and the round with it; or the making of the last item's agent fails, which leaves no agent
            // open, and the round with it.
            var runner = ListingItsOwn(checks, Piece("removed", Item("six"), "the sixth is taken back"))
                .On("gate", run => Ending(takenBack && run.Spelling == "rounds#2.gate"))
                .On("withdraw", run => Ending(how == "failed" && run.Spelling.StartsWith("rounds#2.items[", StringComparison.Ordinal)))
                .On("make", run => Ending(waited && run.Spelling == "rounds#2.items[2].make"));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var audit = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            // The round's three items are built, each asking at its probe, when the update takes the sixth back; or the first
            // asks at its probe with the one open agent, the sixth waiting for it, and the update withdraws it before it began.
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal(waited ? 1 : 3, coordinator.OpenQuestions.Count);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("take the sixth back", "amend-orchestrator-request", out var problem), problem ?? "taken");

            if (waited)
            {
                _ = await coordinator.EndsAsync(Token);
                var withdrawn = UpdatesOf(harness, layout).Updates[1].ThePieces.Single();
                Assert.Equal(((string?)"rounds#2.items[1]", (string?)"withdrawn before it began", 1), (withdrawn.Placed, withdrawn.Ended, coordinator.OpenQuestions.Count));
            }

            end = await DriveAsync(coordinator);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(
            [
                "rounds#1.item-check: owed , withdrawn ",
                "rounds#2.item-check: owed three, withdrawn ",
                how == "failed" ? "rounds#2.item-check+2: owed three,six, withdrawn " : "rounds#2.item-check+2: owed three, withdrawn six",
            ],
            checks);
        Assert.Equal(
            (string[])[
                "rounds#2.items+2[0].build: The five item",
                "rounds#2.items+2[1].build: The three item",
                .. how == "failed" ? ["rounds#2.items+2[2].build: The six item"] : Array.Empty<string>(),
            ],
            BuiltInTheSecondRound(harness, layout).Where(built => built.StartsWith("rounds#2.items+2[", StringComparison.Ordinal)));

        var taken = UpdatesOf(harness, layout).Updates[1].ThePieces.Single();
        Assert.Equal(
            how == "failed"
                ? (null, "rounds#2.items+2[2]", "done")
                : ((bool?)true, (string?)null, (string?)"'rounds#2.items+2' opened without it: nothing was built and nothing is undone"),
            (taken.Withdrawal, taken.Placed, taken.Ended));
    }

    /// <summary>
    /// A round sent back after it failed that never opens again - sent back over its check, the audit after it, drawn again
    /// with it, answers that it is not to run - leaves what it took to the loop's next iteration, which runs for it though the
    /// loop is at its bound, and carries the work out there: work an update placed in the round while it was open, so the
    /// update owed the loop nothing before. Red where a round sent back owes the loop around it no iteration
    /// (<c>FlowCoordinator.OweAgainWhatItTook</c>), for the work it took then waits for a round that never comes.
    /// </summary>
    [Fact]
    public async Task ARoundSentBackThatNeverOpensAgain_LeavesWhatItTookToTheLoopsNextIteration()
    {
        const string Audited = "      - name: items\n        dependsOn: [item-check, item-audit]\n";
        var flow = WithItsOwnList(WithNoAgent(AuditedLater()));
        Assert.Contains(Audited, flow, StringComparison.Ordinal);

        using var temp = new TempDirectory();
        var definition = Parse(
            flow.Replace(Audited, $"{Audited}        when: '(item-audit.answer ?? \"go\") != \"stop\"'\n", StringComparison.Ordinal)
            + "\n      - name: mend\n        type: pause\n        on: {step: items, outcome: failure}\n        then: item-check\n        question: mend?\n        options: [go, stop]");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<string>();
        FlowSessionEnd end;

        using (records)
        {
            var runner = ListingItsOwn(checks)
                .On("build", run => run.Spelling == "rounds#2.items[2].build"
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed)
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject()));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The second round opens with its own two items, each asking at its probe, when an update adds a third to it.
            Assert.True(coordinator.TryAnswer((await UntilAskedAsync(coordinator, "audited?")).Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal(2, coordinator.OpenQuestions.Count);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await UntilAskedAsync(coordinator, "mend?");

            // The handler sends the round back over its check, and the audit after it, asked again, answers that the round is not to run.
            var again = await UntilAskedAsync(coordinator, "audited?");
            Assert.True(coordinator.TryAnswer(again.Id, "stop", null, out _));
            end = await DriveAsync(coordinator);
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(
            [
                "rounds#1.item-check: owed , withdrawn ",
                "rounds#2.item-check: owed , withdrawn ",
                "rounds#2.item-check+2: owed three, withdrawn ",
                "rounds#3.item-check: owed three, withdrawn , taken by another round five,six",
            ],
            checks);
        Assert.Equal(nameof(FlowInstanceState.Skipped), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds#2.items+2").State);

        // The loop at its bound took one iteration more for the update, whose piece says that iteration carried it out.
        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal(
            ((string?)"rounds#3", (string?)"the next iteration of 'rounds'", (string?)"rounds#3.items[2]", (string?)"done"),
            (update.AddedIteration, update.ThePieces.Single().OwedTo, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended));
    }

    /// <summary>
    /// The runner of <see cref="AuditedLater"/> whose second iteration's round opens with a list of its own - "five" and
    /// "six" - which the check that opens it answers as the real one does: less what it is handed as withdrawn, an owed item in
    /// the place of one of its name, the rest of the owed after; an item of its own it is told another round carries is noted. Its planner adds "three" first, and then says
    /// <paramref name="second"/>. Each check that opens a round notes in <paramref name="checks"/> what it was handed.
    /// </summary>
    private static FakeRunner ListingItsOwn(List<string> checks, JsonObject? second = null)
    {
        var planned = 0;

        return AddingThree([])
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) == 1
                ? Concluded(new JsonArray(Piece("added", Item("three"), "a third work item")), Item("one"), Item("two"), Item("three"))
                : Concluded(new JsonArray(second!.DeepClone()), Item("one"), Item("two"), Item("three"))))
            .On("list", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["items"] = run.Spelling.StartsWith("rounds#1.", StringComparison.Ordinal) ? new JsonArray(Item("one"), Item("two")) : new JsonArray(Item("five"), Item("six")),
            }))
            .On("item-check", run =>
            {
                var owed = Handed("owed");
                var withdrawn = Handed("withdrawn").Select(name => name!.GetValue<string>()).ToList();
                var own = run.Spelling.StartsWith("rounds#1.", StringComparison.Ordinal) ? (run.Read!["items"]!.ToNode() as JsonArray)! : new JsonArray(Item("five"), Item("six"));
                var names = owed.Select(FlowWorkItems.NameOf).Concat(withdrawn).ToHashSet(StringComparer.Ordinal);

                lock (checks)
                {
                    var taken = own.Select(FlowWorkItems.NameOf).OfType<string>().Where(name => run.Read!["carried"].AsNames()!.Holds(name)).ToList();
                    checks.Add($"{run.Spelling}: owed {string.Join(",", owed.Select(FlowWorkItems.NameOf))}, withdrawn {string.Join(",", withdrawn)}{(taken.Count == 0 ? "" : $", taken by another round {string.Join(",", taken)}")}");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = true,
                    ["problems"] = new JsonArray(),
                    ["items"] = new JsonArray([.. own.Where(item => !names.Contains(FlowWorkItems.NameOf(item))).Concat(owed).Select(item => item?.DeepClone())]),
                });

                JsonArray Handed(string key) => run.Read!.TryGetValue(key, out var read) && !read!.IsMissing ? (read.ToNode() as JsonArray)! : [];
            });
    }

    /// <summary>Each step done that carried a work item of the second iteration's rounds out, with the item's title, by the step's instance: in the place of the step that builds, whatever the item's kind.</summary>
    private static IEnumerable<string> BuiltInTheSecondRound(HarnessFactory harness, OrchestratorLayout layout)
        => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
            .Where(step => step.Step is "rounds.items.build" or "rounds.items.rebuild" or "rounds.items.withdraw" && step.State == nameof(FlowInstanceState.Done) && step.Instance.StartsWith("rounds#2.", StringComparison.Ordinal))
            .Select(step => $"{step.Instance}: {(step.Item as JsonObject)?["title"]?.GetValue<string>()}")
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// A <c>stay</c> answered on the redirect that would draw again the check whose round is still to open - its question
    /// asked of the agent a group between the two made and left open - is final for the work the updates owe that round now:
    /// the round opens once, on the list the check made, with that work as the round applies it - the item the second update
    /// withdraws left out, never built, or the item it changes built as its piece says, never as the list the check made
    /// says it; the question is asked once, the update's entry names the check once, and the check is never
    /// drawn again - answered by the workflow beforehand, or by a person with a resume after it.
    /// </summary>
    /// <param name="configured">Whether the workflow answers the question beforehand, rather than a person, the run then taken up again.</param>
    /// <param name="changed">Whether the second update does the owed work differently, rather than withdraw it.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AStayOnTheRedirectThatDrawsTheCheckAgain_IsFinal_TheRoundOpeningOnceOnItsList(bool configured, bool changed)
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedWithAnOpenAgent(configured));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        FlowSessionEnd end;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, OwingThenChanging(checks, changed), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver(changed ? "do the registry differently" : "drop the registry after all", "amend-orchestrator-request", out var problem), problem ?? "taken");

            if (configured)
            {
                end = await DriveAsync(coordinator);
            }
            else
            {
                var asked = await UntilAskedAsync(coordinator, "'planupdate' would go back to 'item-check'");
                Assert.Equal("openAgents", asked.Kind);
                Assert.True(coordinator.TryAnswer(asked.Id, "no", null, out var refused), refused);
                end = await coordinator.EndsAsync(Token);
            }
        }

        if (!configured)
        {
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                var resumed = TestAdvice.Coordinator(definition, OwingThenChanging(checks, changed), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

                // The audit the stay left asking is answered as the run is taken up.
                var audit = Assert.Single(resumed.OpenQuestions);
                Assert.True(resumed.TryAnswer(audit.Id, "go", null, out var refused), refused);
                end = await DriveAsync(resumed);
            }
        }

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
        Assert.Equal([null, "rounds#2.item-check"], UpdatesOf(harness, layout).Updates.Select(update => update.CheckedAgain));
        Assert.Equal([("rounds#1.item-check", string.Empty), ("rounds#2.item-check", "three")], checks);

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
        Assert.Equal(nameof(FlowInstanceState.Done), steps["rounds#2.items"].State);
        Assert.DoesNotContain(steps.Keys, instance => instance.StartsWith("rounds#2.items+", StringComparison.Ordinal) || instance.StartsWith("rounds#2.item-check+", StringComparison.Ordinal));
        Assert.Equal(
            changed
                ? [("rounds#1.items[0].build", "The one item"), ("rounds#1.items[1].build", "The two item"), ("rounds#2.items[0].build", "The registry, done differently")]
                : [("rounds#1.items[0].build", "The one item"), ("rounds#1.items[1].build", "The two item")],
            steps.Values
                .Where(step => step.Step is "rounds.items.build" or "rounds.items.rebuild" && step.State == nameof(FlowInstanceState.Done))
                .Select(step => (step.Instance, (step.Item as JsonObject)?["title"]?.GetValue<string>()))
                .OrderBy(built => built.Instance, StringComparer.Ordinal));
        Assert.Equal(
            changed
                ? [("u1", "carried on by update u2, whose piece names the same work item"), ("u2", "done")]
                : [("u1", "withdrawn by update u2 before it was built"), ("u2", "'rounds#2.items' opened without it: nothing was built and nothing is undone")],
            UpdatesOf(harness, layout).Updates.SelectMany(update => update.ThePieces.Select(piece => (update.Id, piece.Ended))));
    }

    /// <summary>
    /// A crash once the update's entry names the check it draws again, before the redirect that draws it is written, is
    /// gone on from by the resume: the session that takes the run up draws the check again from the entry, and the
    /// withdrawn item is never built.
    /// </summary>
    [Fact]
    public async Task ACrashOnceAnUpdateNamesTheCheckItDrawsAgain_IsGoneOnFromByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedLater());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.CheckedAgain is not null));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, OwingThenChanging([], changed: false), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the entry names the check, and the check stands as it ran, its audit still asking.
        Assert.Equal("rounds#2.item-check", UpdatesOf(harness, layout).Updates[1].CheckedAgain);
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds#2.item-check+2");

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, OwingThenChanging(checks, changed: false), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal([("rounds#2.item-check+2", string.Empty)], checks);
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance.StartsWith("rounds#2.items[", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// What the status says may still be made of a run is never less than what the engine then makes, where a plan update has
    /// the engine draw work again: read where a crash leaves the update's entry naming what it draws again with nothing of it
    /// drawn yet, and again as each step of the session that takes the run up starts. A round added to the work-item group
    /// with no loop around it puts the group around that round in progress again, whose new ending raises its handler anew;
    /// a check drawn again for what an update changed raises the handler on its ending anew. Red where what an update has the
    /// engine draw again is counted as a redirect's resets alone, none of its endings, or not at all
    /// (FlowComing.SentBackByUpdates, FlowComing.RoundDrawnAgain).
    /// </summary>
    /// <param name="checkedAgain">Whether the update draws a check again, rather than add a round.</param>
    /// <param name="raisedAnew">The visit of the handler the new ending raises.</param>
    [Theory]
    [InlineData(false, "told+2")]
    [InlineData(true, "rounds#2.seen+2")]
    public async Task TheMostSaidToBeLeft_WhereAPlanUpdateDrawsWorkAgain_IsNeverLessThanTheEngineMakes(bool checkedAgain, string raisedAnew)
    {
        using var temp = new TempDirectory();
        var definition = Parse(checkedAgain ? SeenAfterTheCheck() : ToldOfTheRounds());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => (checkedAgain ? update.CheckedAgain : update.AddedIteration) is not null));
        FakeRunner Runner() => checkedAgain ? OwingThenChanging([], changed: false) : AddingThree([]);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            if (checkedAgain)
            {
                _ = await UntilTheSecondRoundsAuditAsync(coordinator);
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the registry after all", "amend-orchestrator-request", out var problem), problem ?? "taken");
            }
            else
            {
                _ = await coordinator.EndsAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                var audit = await UntilAskedAsync(coordinator, "anything else?");

                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
                Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            }

            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the update's entry names what it draws again, and nothing of that is drawn yet - the status alone counts it.
        var update = UpdatesOf(harness, layout).Updates[^1];
        Assert.Equal(checkedAgain ? "rounds#2.item-check" : "rounds.items+2", checkedAgain ? update.CheckedAgain : update.AddedIteration);
        Assert.DoesNotContain(checkedAgain ? "rounds#2.item-check+2" : "rounds.items+2", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance));

        var said = new List<(int Recorded, string Left)> { LeftOf(definition, harness, layout) };
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var runner = Runner().Looking(_ =>
            {
                var left = LeftOf(definition, harness, layout);

                lock (said)
                {
                    said.Add(left);
                }
            });
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var made = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;

        // The new ending raised its handler anew: what the status counts only where it counts that ending.
        Assert.Contains(made, step => step.Instance == raisedAnew);
        Assert.All(said, one => Assert.True(MostMade(one) >= made.Count, $"{one.Left}: {one.Recorded} recorded, and {made.Count} made"));
    }

    /// <summary>
    /// The flow of <see cref="Ended"/> with a handler on each ending of the group around the round, which a round added to
    /// the work-item group raises anew as that group ends again.
    /// </summary>
    private static string ToldOfTheRounds()
        => Ended() + "\n  - name: told\n    type: orient\n    on: {step: rounds, outcome: end}\n    maxVisits: 2";

    /// <summary>
    /// The flow of <see cref="AuditedLater"/> with a handler on each ending of the check that opens a round, which the check
    /// drawn again for what an update changed raises anew.
    /// </summary>
    private static string SeenAfterTheCheck()
        => AuditedLater() + "\n      - name: seen\n        type: orient\n        on: {step: item-check, outcome: end}\n        maxVisits: 3";

    /// <summary>How many instances the run's records hold, and what its status says is left of it, read from the records as the status reads them.</summary>
    private static (int Recorded, string Left) LeftOf(WorkflowDefinition definition, HarnessFactory harness, OrchestratorLayout layout)
    {
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var facts = FlowStatus.Facts(
            flow.PlacedIn(definition),
            harness.OrchestrationStore.ReadFlowQuestions(layout),
            harness.OrchestrationStore.ReadFlowUpdates(layout),
            new FlowEngineState(FlowEngineState.Running, "process 7", []),
            DateTimeOffset.UtcNow);

        return (flow.Steps.Count, facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
    }

    /// <summary>The most the run may make in all by what its status said: what is recorded, and what may come past the instances left, each of which is recorded; any number where it said that none holds it.</summary>
    private static int MostMade((int Recorded, string Left) said)
    {
        if (said.Left.Contains("; no number holds what may still come: ", StringComparison.Ordinal))
        {
            return int.MaxValue;
        }

        var counts = System.Text.RegularExpressions.Regex.Match(said.Left, "^left      at least ([0-9]+) step instances?, at most ([0-9]+) step instances? ");
        Assert.True(counts.Success, said.Left);

        return said.Recorded
            + int.Parse(counts.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)
            - int.Parse(counts.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A round that opens for a work item two updates owe it says so in their entries once its own records are written: the
    /// newest's piece placed in the item that carries it, the older's carried on by it. Where the process ends in between -
    /// as the visit's record, or its item's, reaches the disk - the session that takes the run up says it, from the round's
    /// own records: the item is built once, as the newest piece has it, both entries read as they would have, and the loop
    /// runs no round for work a round carries already.
    /// </summary>
    /// <param name="crash">The instance whose first record ends the process once it reaches the disk.</param>
    [Theory]
    [InlineData("rounds#2.items")]
    [InlineData("rounds#2.items[0]")]
    public async Task ACrashOnceARoundOpensForWorkTwoUpdatesOweIt_LeavesNothingOwed_AtTheResume(string crash)
    {
        using var temp = new TempDirectory();
        var definition = Parse(AuditedLater());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == crash && to == nameof(FlowInstanceState.Running));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, OwingThenChanging([], changed: true), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await UntilTheSecondRoundsAuditAsync(coordinator);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the registry differently", "amend-orchestrator-request", out var problem), problem ?? "taken");
            await UntilTheCrashAsync(coordinator, crashing);
        }

        // On disk: the round's item, which carries the second update's piece, and both pieces owed still.
        Assert.Equal((nameof(FlowInstanceState.Running), "u2"), (StepOf(harness, layout, "rounds#2.items[0]").State, StepOf(harness, layout, "rounds#2.items[0]").PieceOf));
        Assert.Equal([("u1", true), ("u2", true)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.ThePieces.Single().IsOwed)));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, OwingThenChanging(checks, changed: true), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            [
                ("u1", "added", "the next iteration of 'rounds'", (string?)null, "carried on by update u2, whose piece names the same work item", (string?)null),
                ("u2", "changed", "the next iteration of 'rounds'", "rounds#2.items[0]", "done", null),
            ],
            UpdatesOf(harness, layout).Updates.SelectMany(update => update.ThePieces.Select(piece => (update.Id, piece.Kind, piece.OwedTo, piece.Placed, piece.Ended, update.AddedIteration))));
        Assert.Empty(checks);

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
        Assert.Equal(
            [("rounds#1.items[0].build", "The one item"), ("rounds#1.items[1].build", "The two item"), ("rounds#2.items[0].build", "The registry, done differently")],
            steps
                .Where(step => step.Step is "rounds.items.build" or "rounds.items.rebuild" && step.State == nameof(FlowInstanceState.Done))
                .Select(step => (step.Instance, (step.Item as JsonObject)?["title"]?.GetValue<string>()))
                .OrderBy(built => built.Instance, StringComparer.Ordinal));
        Assert.DoesNotContain(steps, step => step.Instance.StartsWith("rounds#3.", StringComparison.Ordinal));
    }

    /// <summary>
    /// A piece an update owes the round after one that carries an older piece of the same work item stays owed at a resume:
    /// the round read back took what its item carries and what came before it, never what came after, so the next round
    /// builds the item as the newer piece has it.
    /// </summary>
    [Fact]
    public async Task AResumeWhoseLastRoundCarriesAnOlderPieceOfAnItem_LeavesTheNewerOwedTheNextRound()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates is [_, { State: FlowUpdateStates.Done }]);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, OwingThenChanging([], changed: true), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var first = await UntilAskedAsync(coordinator, "reviewed?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(first.Id, "go", null, out _));

            var second = await UntilAskedAsync(coordinator, "reviewed?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the registry differently", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(second.Id, "go", null, out _));
            await UntilTheCrashAsync(coordinator, crashing);
        }

        // On disk: the second round's item carries the first update's piece, and the second update's is owed the third round.
        Assert.Equal("u1", StepOf(harness, layout, "rounds#2.items[0]").PieceOf);
        Assert.Equal([("u1", "rounds#2.items[0]", false), ("u2", (string?)null, true)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.ThePieces.Single().Placed, update.ThePieces.Single().IsOwed)));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, OwingThenChanging(checks, changed: true), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal([("rounds#3.item-check", "three")], checks);
        Assert.Equal(
            [("u1", "rounds#2.items[0]", "done"), ("u2", "rounds#3.items[0]", "done")],
            UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended)));
        Assert.Equal("The registry, done differently", StepOf(harness, layout, "rounds#3.items[0]").Item?["title"]?.GetValue<string>());
    }

    /// <summary>
    /// The runner of <see cref="Reviewed"/> bounded at two iterations whose second round's own list - what the round before
    /// wrote for it - holds "q" and "r", and whose check that opens it finds "q" wanting on its first visit, raising a plan
    /// update; the planner answers it with <paramref name="scope"/>. Every check that opens a round notes in
    /// <paramref name="checks"/> the names it was handed as withdrawn, and every check what it was handed as the names of a
    /// round not opened (<c>opening</c>), in <paramref name="opening"/>.
    /// </summary>
    private static FakeRunner FindingQWanting(List<(string Instance, string Withdrawn)> checks, List<(string Instance, string Opening)> opening, JsonArray scope)
    {
        static string NamesOf(FlowStepRun run, string key)
            => run.Read!.TryGetValue(key, out var given) && !given.IsMissing
                ? $"[{string.Join(", ", given.ToNode()!.AsArray().Select(name => name!.GetValue<string>()))}]"
                : "none";

        return AddingThree([])
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded((JsonArray)scope.DeepClone(), Item("one"), Item("two"))))
            .On("check", run =>
            {
                lock (opening)
                {
                    opening.Add((run.Spelling, NamesOf(run, "opening")));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) });
            })
            .On("item-check", run =>
            {
                lock (checks)
                {
                    checks.Add((run.Spelling, NamesOf(run, "withdrawn")));
                }

                lock (opening)
                {
                    opening.Add((run.Spelling, NamesOf(run, "opening")));
                }

                var first = run.Spelling.StartsWith("rounds#1.", StringComparison.Ordinal);
                var wanting = run.Spelling == "rounds#2.item-check";
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = !wanting,
                    ["problems"] = wanting ? new JsonArray("work item 'q' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there") : new JsonArray(),
                    ["items"] = first ? UnionOf(run) : new JsonArray(Item("q"), Item("r")),
                });
            });
    }

    /// <summary>
    /// A removed piece naming an item of the list a round is opening with - which no instance carries, for the round has
    /// not opened - takes it out of that list: raised by the check that opens the second round, which found the item the
    /// round before wrote for it wanting, the update's piece is owed to that round as a withdrawal; the check that runs
    /// again on its own items, which still hold the item, is handed it as withdrawn, the round never expands it and nothing
    /// undoes it, and the piece ends as the round opens without it - in its entry, the report and the listing.
    /// </summary>
    [Fact]
    public async Task ARemovedPieceNamingAnItemOfTheListARoundOpensWith_TakesItOutOfThatList()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed().Replace("maxIterations: 3", "maxIterations: 2", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Withdrawn)>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, FindingQWanting(checks, [], new JsonArray(Piece("removed", Item("q"), "the item is not built: the file it reuses is gone"))), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(FlowUpdateCauses.PlanCheck, update.Cause);
            Assert.Equal(
                [("removed", "q", "the next iteration of 'rounds'", (bool?)true, (string?)null, "'rounds#2.items' opened without it: nothing was built and nothing is undone")],
                update.ThePieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.OwedTo, piece.Withdrawal, piece.Placed, piece.Ended)));
            Assert.Equal([("rounds#1.item-check", "[]"), ("rounds#2.item-check", "[]"), ("rounds#2.item-check+2", "[q]")], checks);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(
                [("rounds#1.items[0].build", "one"), ("rounds#1.items[1].build", "two"), ("rounds#2.items[0].build", "r")],
                steps.Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done))
                    .Select(step => (step.Instance, FlowWorkItems.NameOf(step.Item)!))
                    .OrderBy(built => built.Instance, StringComparer.Ordinal));
            Assert.DoesNotContain(steps, step => step.Step == "rounds.items.withdraw" && step.State == nameof(FlowInstanceState.Done));

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            Assert.Contains(
                "  - removed 'q': taken out of the work items of the next iteration of 'rounds', 'rounds#2.items' opened without it: nothing was built and nothing is undone",
                File.ReadAllLines(layout.ReportFile));

            // What raised it is said one way wherever the update is named - the report's updates, the listing and what is
            // left a person: the check that opens the round, by its spelling, never an amendment no person made.
            Assert.Contains(File.ReadAllLines(layout.ReportFile), line => line.StartsWith("- u1 (plan check of rounds#2.item-check), taken at ", StringComparison.Ordinal));

            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var kept = harness.OrchestrationStore.ReadFlowUpdates(layout)!;
            var underWay = kept with { Updates = [.. kept.Updates.Select(one => one with { State = FlowUpdateStates.UnderWay })] };
            var listed = OrchestrationReports.List(
                [new OrchestratorInventory(
                    layout,
                    new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = DateTimeOffset.UtcNow, Parallel = 4 },
                    [],
                    [],
                    [],
                    new FlowRunInventory(flow, harness.OrchestrationStore.ReadFlowQuestions(layout), new FlowEngineState(FlowEngineState.None, null, []), underWay))],
                questions: false,
                json: false);

            Assert.Equal([$"  plan update u1 (plan check of rounds#2.item-check): {FlowUpdateStates.UnderWay} - the run is held while '{update.Step}' plans it"], UpdateLinesOf(listed));
            Assert.Contains(
                $"plan update u1 (plan check of rounds#2.item-check) is under way: the run is held while '{update.Step}' plans it",
                FlowReports.LeftForAPerson(layout, flow, null, new FlowEngineState(FlowEngineState.None, null, []), underWay));
        }

        // The help and the architecture say it where they say how a removed piece no instance carries is placed.
        Assert.Contains(
            "one naming an item of the list the check that opens a round was opening it with takes it out of that list, and the round opens without it.",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "takes it out of that list, and one planned while that check is at work, its list not made, is taken out of whatever it lists: the piece is owed to that round as a withdrawal (`FlowUpdatePiece.Withdrawal`",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A crash once the update that takes an item out of the list a round opens with is done, before the check that raised
    /// it runs again, is gone on from by the resume: the withdrawal is read back from the update's entry, the check is
    /// handed it, and the round never expands the item. An entry written before withdrawals were kept reads as it did.
    /// </summary>
    [Fact]
    public async Task ACrashOnceAWithdrawalIsOwedARound_IsCarriedByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed().Replace("maxIterations: 3", "maxIterations: 2", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.State == FlowUpdateStates.Done));
        var scope = new JsonArray(Piece("removed", Item("q"), "the item is not built: the file it reuses is gone"));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, FindingQWanting([], [], scope), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            await UntilTheCrashAsync(coordinator, crashing);
        }

        // On disk: the withdrawal owed, and the check that raised the update still waiting on it.
        Assert.True(UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().IsWithdrawing);
        Assert.Equal(nameof(FlowInstanceState.Paused), StepOf(harness, layout, "rounds#2.item-check").State);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Withdrawn)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, FindingQWanting(checks, [], scope), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal([("rounds#2.item-check+2", "[q]")], checks);
            Assert.Equal(
                ["r"],
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
                    .Where(step => step.Step == "rounds.items.build" && step.Instance.StartsWith("rounds#2.", StringComparison.Ordinal))
                    .Select(step => FlowWorkItems.NameOf(step.Item)!));
        }

        // A piece written before withdrawals were kept reads as work owed, as it always did.
        var older = System.Text.Json.JsonSerializer.Deserialize<FlowUpdatePiece>("""{"kind":"removed","item":{"name":"q"},"changed":"it goes","owedTo":"the next iteration of 'rounds'"}""", DssHarness.Core.FileSystem.JsonStateFile.Options)!;
        Assert.Equal(((bool?)null, true, false), (older.Withdrawal, older.IsOwed, older.IsWithdrawing));
    }

    /// <summary>
    /// A withdrawal ends as the round it was owed to opens without it, and where the process ends once that round is
    /// recorded and before the update's entry says so, the session that takes the run up says it: the round after it, whose
    /// own list holds an item of that name, expands it.
    /// </summary>
    [Fact]
    public async Task ACrashOnceARoundOpensWithoutAWithdrawnItem_EndsTheWithdrawal_AtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "rounds#2.items" && to == nameof(FlowInstanceState.Running));
        var scope = new JsonArray(Piece("removed", Item("q"), "the item is not built: the file it reuses is gone"));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, FindingQWanting([], [], scope), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            await UntilTheCrashAsync(coordinator, crashing);
        }

        // On disk: the second round open without the item, and its withdrawal owed still.
        Assert.Equal("r", FlowWorkItems.NameOf(StepOf(harness, layout, "rounds#2.items[0]").Item));
        Assert.True(UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().IsWithdrawing);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Withdrawn)>();

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, FindingQWanting(checks, [], scope), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal("'rounds#2.items' opened without it: nothing was built and nothing is undone", UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().Ended);
        Assert.Equal([("rounds#3.item-check", "[]")], checks);
        Assert.Equal(
            ["rounds#3.items[0] q", "rounds#3.items[1] r"],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
                .Where(step => step.Group && step.Instance.StartsWith("rounds#3.items[", StringComparison.Ordinal))
                .Select(step => $"{step.Instance} {FlowWorkItems.NameOf(step.Item)}"));
    }

    /// <summary>
    /// The update the check that opens a round raises joins a round that has not opened, and every check made while it is
    /// under way - its own planning's check above all, at the step's start and at the planner's answer alike - is handed
    /// the names an earlier round carries that the round's list may not take (<c>opening</c>), so it holds that list
    /// whether or not the update answers a piece. No other check is handed them.
    /// </summary>
    [Fact]
    public async Task TheChecksOfAnUpdateTheCheckThatOpensARoundRaised_AreHandedThatRoundNotOpened()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed().Replace("maxIterations: 3", "maxIterations: 2", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var opening = new List<(string Instance, string Opening)>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, FindingQWanting([], opening, []), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            [
                ("planning.check", "none"),
                ("rounds#1.item-check", "none"),
                ("rounds#2.item-check", "none"),
                ("planning.check+2", "[one, two]"),
                ("rounds#2.item-check+2", "none"),
            ],
            opening);
    }

    /// <summary>
    /// The flow of <see cref="Looped"/> - a loop of one iteration whose until reads false - whose work-item group passes a
    /// failure over, so a round whose work item failed ends failed and the loop goes on, with an audit after the loop, so
    /// the run goes on asking once the loop has ended.
    /// </summary>
    private static string BoundThenAudit()
        => Looped().Replace(
            "      - name: items\n        dependsOn: [item-check]\n",
            "      - name: items\n        dependsOn: [item-check]\n        onFailure: continue\n",
            StringComparison.Ordinal)
            + "\n  - name: audit\n    type: pause\n    question: anything else?\n    options: [stay, go]\n    dependsOn: [rounds]";

    /// <summary>
    /// Work an update owes a loop at its bound, where the run has been given every iteration <c>amend.maxAddedIterations</c>
    /// allows, is left to the question the bound asks, and the update's entry says so once: the person accepting the bound
    /// ends the loop for good - no later session runs it again for that work, nor asks its bound again - and the report
    /// and the listing say the bound was asked for it.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopAtItsBound_WithNoIterationLeftToAdd_IsLeftToTheBoundsAnswer_ForEverySessionAfter()
    {
        using var temp = new TempDirectory();
        var parsed = Parse(BoundThenAudit());
        var definition = parsed with { Amend = parsed.Amend! with { MaxAddedIterations = 0 } };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The round's one item fails, held until the update is under way: the round ends failed under the update, its
        // failure passed over, and the loop is at its bound.
        var runner = AddingThree([], plan: Concluded(Item("one")));
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("planupdate", (_, token) => planned.Hand(token))
            .OnAsync("build", (_, token) => built.Hand(token));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The amendment is taken while the round's item is under way, and its plan stands once the round has ended:
            // its work is owed to the loop's next iteration, at the loop's bound, with no iteration left to add.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds#1.items[0].build");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            built.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed));
            await runner.StartedAsync("planning.planupdate");
            await EndedAsync(harness, layout, "rounds#1.items", nameof(FlowInstanceState.Failed));
            planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))));
            _ = await coordinator.Ends(session);

            Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);

            // The bound is accepted, the audit answered, and the run ends: the loop is not run again for the work.
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal((FlowUpdateStates.Done, (string?)null, "rounds"), (update.State, update.AddedIteration, update.AskedAtBound));
            Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, asked => asked.Kind == "loopBound");

            var events = SpeltRun.ReadEvents(layout).Events;
            Assert.Equal(
                ["update u1 is owed work of 'rounds' and the run has been given the 0 iteration(s) amend.maxAddedIterations allows: its loop asks at its bound"],
                events.Where(written => written.Detail?.Contains("asks at its bound", StringComparison.Ordinal) == true).Select(written => written.Detail));

            // The report and the listing say the bound was asked for the work, which no iteration carried.
            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            Assert.Equal(AskedAtBoundReport, UpdatesSectionOf(File.ReadAllText(layout.ReportFile)));

            var listed = OrchestrationReports.List(
                [new OrchestratorInventory(
                    layout,
                    new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "some-model", CreatedAt = DateTimeOffset.UtcNow, Parallel = 4 },
                    [],
                    [],
                    [],
                    new FlowRunInventory(harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), new FlowEngineState(FlowEngineState.None, null, []), harness.OrchestrationStore.ReadFlowUpdates(layout)))],
                questions: false,
                json: false);

            Assert.Equal(AskedAtBoundListing, UpdateLinesOf(listed));
        }
    }

    /// <summary>What the report says of the update whose work was left to its loop's bound.</summary>
    private static readonly List<string> AskedAtBoundReport =
    [
        "- u1 (amendment), taken at 2026-09-30 16:32:14: done",
        "  > add the registry too",
        "  - added 'three': owed to the next iteration of 'rounds', still under way",
        "  - 'rounds' asked at its bound for the work update u1 owes it: the run had been given every iteration amend.maxAddedIterations allows",
    ];

    /// <summary>What list-orchestrator says of that update.</summary>
    private static readonly List<string> AskedAtBoundListing =
    [
        "  plan update u1 (amendment): done",
        "    piece added 'three' is owed to the next iteration of 'rounds'",
        "    'rounds' asked at its bound for the work update u1 owes it: the run had been given every iteration amend.maxAddedIterations allows",
    ];

    /// <summary>
    /// Work an update owes a loop at its own bound, where the run has no iteration left to add, is left to the question
    /// its bound asks, and the loop reaches that question whatever its until says: a true until ends no loop that owes
    /// work, the update's entry says the bound was asked only once the question is written, the question is recommended
    /// on before a person is left with it, and the iteration an answer of more gives carries the work.
    /// </summary>
    [Fact]
    public async Task WorkOwedToALoopAtItsBound_WhoseUntilReadsTrue_IsAskedFor_AndCarriedByTheIterationAnAnswerGives()
    {
        using var temp = new TempDirectory();
        var parsed = Parse(BoundThenAudit().Replace("until: 'false'", "until: 'true'", StringComparison.Ordinal));
        var definition = parsed with { Amend = parsed.Amend! with { MaxAddedIterations = 0 } };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The first round's one item fails, held until the update is under way: the round ends failed under the update,
        // its failure passed over, and the loop is at its bound with its until true. Every later build is done.
        var runner = AddingThree([], plan: Concluded(Item("one")));
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("planupdate", (_, token) => planned.Hand(token))
            .OnAsync("build", (run, token) => run.Spelling.StartsWith("rounds#1.", StringComparison.Ordinal)
                ? built.Hand(token)
                : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds#1.items[0].build");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));
            built.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed));
            await runner.StartedAsync("planning.planupdate");
            await EndedAsync(harness, layout, "rounds#1.items", nameof(FlowInstanceState.Failed));
            planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("three"))));
            _ = await coordinator.Ends(session);

            // The loop asks at its bound, its true until notwithstanding, and only now does the entry say so; the
            // question was put to the advisor before the session left it with a person, as every question is.
            var bound = coordinator.OpenQuestions.Single();
            Assert.Equal(("loopBound", "rounds"), (bound.Kind, UpdatesOf(harness, layout).Updates.Single().AskedAtBound));
            Assert.Equal(new FlowRecommendation("notObtained", Why: $"no recommendation: one was sought and not obtained ({TestAdvice.NotObtained})"), bound.Recommendation);

            // More is answered, and the iteration it gives carries the work.
            Assert.True(coordinator.TryAnswer(bound.Id, "more", null, out _));
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(("rounds", (string?)null), (update.AskedAtBound, update.AddedIteration));
            Assert.Equal([("three", "rounds#2.items[1]", "done")], update.ThePieces.Select(piece => (piece.ItemName()!, piece.Placed, piece.Ended)));
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds#2.items[1].build").State);
            Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, asked => asked.Kind == "loopBound");
            Assert.Equal(
                ["update u1 is owed work of 'rounds' and the run has been given the 0 iteration(s) amend.maxAddedIterations allows: its loop asks at its bound"],
                SpeltRun.ReadEvents(layout).Events.Where(written => written.Detail?.Contains("asks at its bound", StringComparison.Ordinal) == true).Select(written => written.Detail));
        }
    }

    /// <summary>
    /// A round an update added to a work-item group with no loop around it opens with the work its check was handed:
    /// where that check finds a problem it raises a plan update and waits, and the check that runs again on the list as
    /// it now is fails once more, the flow's own reaction takes it, the pause asking a person. While either stands -
    /// the update under way, the round's check run and waiting for it, or the pause asking - a change is refused,
    /// saying why and that it joins the round once the round has opened - never taken to be owed to a round that opens
    /// without it - and given then, it joins the open round and is carried out.
    /// </summary>
    [Fact]
    public async Task AChangeGivenOnceTheAddedRoundsCheckHasRun_IsRefusedUntilTheRoundOpens_AndJoinsItThen()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ThroughAPause());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = new List<(string Instance, string Owed)>();
        var built = new List<string>();
        var planned = 0;

        // The check of the added round finds a problem, and the one that runs again on the list as it then is fails
        // once more, so the pause between the check and the group asks. The settle of the raised update is held, that
        // a change given while it is under way has a window to be queued in.
        var runner = AddingThree(checks);
        var settling = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("planupdate", async (run, cancellationToken) =>
            {
                var which = Interlocked.Increment(ref planned);

                if (which == 2)
                {
                    _ = await settling.Hand(cancellationToken);
                }

                return which switch
                {
                    1 => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                        new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                        Item("one"),
                        Item("two"),
                        Item("three"))),
                    2 => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                        new JsonArray(Piece("added", Item("four"), "the cache is a fourth work item")),
                        Item("one"),
                        Item("two"),
                        Item("three"),
                        Item("four"))),
                    _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                        new JsonArray(Piece("added", Item("five"), "the listing is a fifth work item")),
                        Item("one"),
                        Item("two"),
                        Item("three"),
                        Item("four"),
                        Item("five"))),
                };
            })
            .On("item-check", run =>
            {
                var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();

                lock (checks)
                {
                    checks.Add((run.Spelling, string.Join(",", owed.Select(FlowWorkItems.NameOf))));
                }

                var ok = run.Spelling is not ("rounds.item-check+2" or "rounds.item-check+3");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = ok,
                    ["problems"] = ok ? new JsonArray() : new JsonArray("one problem"),
                    ["items"] = UnionOf(run),
                });
            })
            .On("build", run =>
            {
                lock (built)
                {
                    built.Add($"{run.Spelling}={FlowWorkItems.NameOf(run.Item.ToNode())}");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject());
            });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), runName: "r1");

            // The first amendment adds a round, whose check runs on its work and finds a problem: it raises a plan
            // update, and the planner settles it - held here, that a change has its window.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));

            var driving = coordinator.RunAsync(Token);

            for (var at = 0; Volatile.Read(ref planned) < 2; at++)
            {
                if (at > 3000)
                {
                    throw new TimeoutException("the settle of the raised update never began");
                }

                await Task.Delay(10, Token);
            }

            // While the raised update is under way - the round's check has run, and waits for it - a second amendment
            // is refused, by the engine and by the command's gates alike, saying it joins the round once it has opened.
            Assert.Equal(new FlowWeighed(FlowHandedOver.Refused, CheckedRoundRefusal), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the cache as well")));
            Assert.Equal(CheckedRoundRefusal, FlowUpdateGates.Refused(harness.OrchestrationStore.ReadFlow(layout)!.PlacedIn(definition), harness.OrchestrationStore.ReadFlowUpdates(layout), FlowUpdateCauses.Amendment));
            settling.SetResult(true);
            _ = await coordinator.Ends(driving);

            // The check runs again on the list as it now is, fails once more, and the flow's own reaction takes it:
            // the pause asks a person.
            var problems = await UntilAskedAsync(coordinator, "problems?");

            // Once the round has opened, the same amendment is taken and joins it.
            Assert.True(coordinator.TryAnswer(problems.Id, "continue", null, out _));
            _ = await UntilAskedAsync(coordinator, "added|the registry");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the cache as well", "amend-orchestrator-request", out problem), problem ?? "taken");

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var updates = UpdatesOf(harness, layout).Updates;
            Assert.Equal(
                [("u1", FlowUpdateStates.Done, "rounds.items+2"), ("u2", FlowUpdateStates.Done, null), ("u3", FlowUpdateStates.Done, null)],
                updates.Select(update => (update.Id, update.State, update.AddedIteration)));
            Assert.Equal(
                [("three", "rounds.items+2[0]", "done"), ("four", "rounds.items+2[1]", "done"), ("five", "rounds.items+2[2]", "done")],
                updates.SelectMany(update => update.ThePieces).Select(piece => (piece.ItemName()!, piece.Placed, piece.Ended)));
            Assert.Equal(
                ["rounds.items+2[0].build=three", "rounds.items+2[1].build=four", "rounds.items+2[2].build=five"],
                built.Where(one => one.StartsWith("rounds.items+2", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            Assert.Equal([("rounds.item-check", string.Empty), ("rounds.item-check+2", "three"), ("rounds.item-check+3", "three,four")], checks);
        }
    }

    /// <summary>What a change given once the check of the round an update added has run is refused with.</summary>
    private const string CheckedRoundRefusal =
        "run 'r1' has checked the work of round 2 of 'rounds.items', which update u1 added, and that round opens with that work alone: nothing would carry the change out before it has opened. Give the request again once it has opened, and it joins it";

    /// <summary>The report's plan-update section, line by line: every line under its heading, to the blank line that ends it.</summary>
    private static List<string> UpdatesSectionOf(string report)
        => [.. report.ReplaceLineEndings("\n").Split('\n').SkipWhile(line => line != "## Plan updates").Skip(1).TakeWhile(line => line.Length > 0)];

    /// <summary>The listing's lines of the run's plan updates: from the first update's line to the last line the run's entry holds.</summary>
    private static List<string> UpdateLinesOf(CommandOutcome listed)
        => [.. (listed.Details ?? []).SkipWhile(line => !line.StartsWith("  plan update ", StringComparison.Ordinal))];

    /// <summary>What the report says of the update that added an iteration to the loop at its bound.</summary>
    private static readonly List<string> LoopReport =
    [
        "- u1 (amendment), taken at 2026-09-30 16:32:14: done",
        "  > add the registry too",
        "  - added 'three': carried out by 'rounds#2.items[1].build', done",
        "  - round 2 of 'rounds' was added for update u1",
    ];

    /// <summary>What the report says of the update that added a round to the group with no loop around it.</summary>
    private static readonly List<string> GroupReport =
    [
        "- u1 (amendment), taken at 2026-09-30 16:32:14: done",
        "  > add the registry too",
        "  - added 'three': carried out by 'rounds.items+2[0].build', done",
        "  - round 2 of 'rounds.items' was added for update u1",
    ];

    /// <summary>
    /// The runner of <see cref="Ended"/> whose planner concludes <paramref name="plan"/> - "one" and "two" where it says
    /// none - and whose update adds "three"; every check answers the one list it is handed, and the check that opens the
    /// round notes in <paramref name="checks"/> the names of the owed work it was handed.
    /// </summary>
    private static FakeRunner AddingThree(List<(string Instance, string Owed)> checks, JsonNode? plan = null)
        => new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: plan?.DeepClone() ?? Concluded(Item("one"), Item("two"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("two"),
                Item("three"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run =>
            {
                var owed = run.Read!.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : new JsonArray();

                lock (checks)
                {
                    checks.Add((run.Spelling, string.Join(",", owed.Select(FlowWorkItems.NameOf))));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = true,
                    ["problems"] = new JsonArray(),
                    ["items"] = UnionOf(run),
                });
            });

    /// <summary>Waits, bounded as a session is, until the instance <paramref name="instance"/> stands ended in <paramref name="state"/> in the run's records.</summary>
    private static async Task EndedAsync(HarnessFactory harness, OrchestratorLayout layout, string instance, string state)
    {
        for (var at = 0; ; at++)
        {
            if (harness.OrchestrationStore.ReadSpeltFlow(layout)?.Steps.FirstOrDefault(step => step.Instance == instance) is { State: var held } && held == state)
            {
                return;
            }

            if (at > 3000)
            {
                throw new TimeoutException($"'{instance}' never ended {state}");
            }

            await Task.Delay(10, Token);
        }
    }

    /// <summary>
    /// A planner declared in the same repeat iteration as the work-item group it plans: the group the update holds open
    /// is no work the iteration waits on to come to rest, so the plan stands, the added piece joins the round the group
    /// holds open, and the run ends done - no circular wait between the hold and the plan.
    /// </summary>
    [Fact]
    public async Task APlannerInTheIterationOfItsWorkItems_LetsThePlanStand()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", Planned) with
        {
            Amend = new FlowAmend("request", 5, null, "rounds.planupdate", null, "rounds.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.withdraw", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("two"), "the parser is a second work item")),
                Item("one"),
                Item("two"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var probe = await UntilAskedAsync(coordinator, "added|");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(probe.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal((FlowUpdateStates.Done, "rounds#1.items[1]", "rounds#1.items[1].build"), (update.State, update.ThePieces.Single().Placed, update.ThePieces.Single().CarriedBy));
            var built = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done)).Select(step => step.Instance);
            Assert.Equal(["rounds#1.items[0].build", "rounds#1.items[1].build"], built.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// A loop that ended leaving something is put in progress again by the step that plans an update in its last
    /// iteration, and holds nothing of the end that undid while it runs: no leftover, no time it finished - so the next
    /// end says what it leaves and when, never what the first said.
    /// </summary>
    [Fact]
    public async Task ALoopInProgressAgainForThePlanningOfAnUpdate_HoldsNothingOfTheEndItUndid()
    {
        using var temp = new TempDirectory();
        var flow = Planned.ReplaceLineEndings("\n");
        const string Repeat = "      until: 'true'\n      maxIterations: 2\n";
        Assert.Contains(Repeat, flow, StringComparison.Ordinal);
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            flow.Replace(Repeat, "      until: 'false'\n      maxIterations: 1\n      leftover: 'true'\n", StringComparison.Ordinal)
                + "\n  - name: audit\n    type: pause\n    question: anything else?\n    options: [stay, go]\n    dependsOn: [rounds]") with
        {
            Amend = new FlowAmend("request", 5, null, "rounds.planupdate", null, "rounds.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.withdraw", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The round runs, the loop's bound is accepted with its until false, and it ends leaving what its leftover
            // reads; the audit after it asks, and the amendment is taken there.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var audit = await UntilAskedAsync(coordinator, "anything else?");
            var ended = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds");
            Assert.Equal((nameof(FlowInstanceState.Done), "true", true), (ended.State, ended.Leftover?.ToJsonString(), ended.FinishedAt is not null));

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            var session = Task.Run(() => coordinator.RunAsync(Token), Token);
            await runner.StartedAsync("rounds#1.planupdate", session);

            // The planner runs in the loop's last iteration, and the loop is in progress again with nothing of its end.
            var again = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds");
            Assert.Equal((nameof(FlowInstanceState.Running), null, null), (again.State, again.Leftover?.ToJsonString(), again.FinishedAt));
            Assert.Null(coordinator.Instances["rounds"].Leftover);

            _ = planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))));
            _ = await coordinator.Ends(session);
            Assert.True(coordinator.TryAnswer(audit.Id, "go", null, out _));
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A loop whose own bound counts from the iteration a plan update is planned in leaves out the iterations granted
    /// before that count began - and no more of them than stand: where the second update, planned with the first's
    /// added iteration granted, withdraws its work and takes it back, the count names that iteration
    /// (<see cref="FlowLoopCount.AddedBy"/>) and leaves it out no more, so the bound reads as the loop's own and a
    /// person's more at it is one more iteration, run - never a bound below the loop's own that asks again at once.
    /// </summary>
    [Fact]
    public async Task AnIterationTakenBackThatALoopsCountLeftOut_IsLeftOutNoMore_AndAPersonsMoreRunsOne()
    {
        using var temp = new TempDirectory();
        var flow = Planned.ReplaceLineEndings("\n");
        const string Repeat = "      until: 'true'\n      maxIterations: 2\n";
        Assert.Contains(Repeat, flow, StringComparison.Ordinal);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.Replace(Repeat, "      until: 'false'\n      maxIterations: 1\n", StringComparison.Ordinal)) with
        {
            Amend = new FlowAmend("request", 5, null, "rounds.planupdate", null, "rounds.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.withdraw", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = 0;

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref planned) == 1
                ? Concluded(new JsonArray(Piece("added", Item("two"), "the parser is a second work item")), Item("one"), Item("two"))
                : Concluded(new JsonArray(Piece("removed", Item("two"), "the parser is not built after all")), Item("one"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The loop's one iteration ends at its bound; both updates are handed while it asks, the second queued.
            _ = await UntilAskedAsync(coordinator, "'rounds' has run");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("drop the parser after all", "amend-orchestrator-request", out problem), problem ?? "taken");
            _ = await DriveAsync(coordinator, held: "loopBound");

            // The first update's iteration was granted when the second's count began, and taken back by the second.
            Assert.Equal(
                [("u1", "rounds#2", "u2"), ("u2", null, null)],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.AddedIteration, update.AddedWithdrawnBy)));
            var counted = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds").Counted!;
            Assert.Equal(("u2", 0, 1, "u1"), (counted.Update, counted.Before, counted.Granted, string.Join(",", counted.AddedBy ?? [])));

            // The bound is the loop's own again: it asks, and a person's more runs one more iteration.
            var bound = coordinator.OpenQuestions.Single(asked => asked.Kind == "loopBound");
            Assert.Equal("'rounds' has run 1 iterations since plan update u2 was planned in it and its until still reads false; at most 1 are allowed (maxIterations)", bound.Problem);
            Assert.True(coordinator.TryAnswer(bound.Id, "more", null, out _));
            _ = await DriveAsync(coordinator, held: "loopBound");

            var again = coordinator.OpenQuestions.Single(asked => asked.Kind == "loopBound");
            Assert.Equal("'rounds' has run 2 iterations since plan update u2 was planned in it and its until still reads false; at most 1 are allowed (maxIterations), and 1 more were given by its answers", again.Problem);
            Assert.Contains(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "rounds#2.items" && step.State == nameof(FlowInstanceState.Done));

            Assert.True(coordinator.TryAnswer(again.Id, "accept", null, out _));
            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // A count written before iterations were taken back names none, and reads as it did.
        var older = System.Text.Json.JsonSerializer.Deserialize<FlowLoopCount>("""{"update":"u1","before":1,"granted":2}""", DssHarness.Core.FileSystem.JsonStateFile.Options)!;
        Assert.Equal((null, 2), (older.AddedBy, FlowLoopCount.Given(4, older, [])));
    }

    /// <summary>
    /// A told piece naming a scope reaches every reason step that starts later in it - in the part of its own prompt -
    /// a step of an instance a piece of the update placed among them, whose own prompt's <c>{piece.*}</c> gives it the piece
    /// it carries out and nothing told: the item that waited reads the part, and so does the one the update added. Red where
    /// a step that carries a piece out is left out of what is told of its work (FlowCoordinator.PlanToldBy).
    /// </summary>
    [Fact]
    public async Task AToldPieceNamingARound_IsReadByItsLaterSteps_ThoseOfAPiecePlacedAmongThem()
    {
        using var temp = new TempDirectory();
        var definition = Parse() with { MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Told("rounds", "whoever builds in the round reads this"), Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("two"),
                Item("three"))))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the first item's probe: the second waits for the run's one open agent.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var probe = await UntilAskedAsync(coordinator, "added|");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("tell the round, and add the registry", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(probe.Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            Assert.Equal(PlanToldOfTheRound, runner.PlanTolds["rounds.items[1].build"]);
            Assert.Equal(PlanToldOfTheRound, runner.PlanTolds["rounds.items[2].build"]);
        }
    }

    /// <summary>
    /// What a later update tells the work of an instance an update visited again reaches its step, though the step carries
    /// that update's own piece out: one that waits on a question of its own is told with the answer, and one at work whose run
    /// never took the message in its prompt - and the attempt its answer begins reads the telling in the part of its own, as
    /// its records say it was told. Red where a step that carries a piece out is left out of what is told of its work
    /// (FlowCoordinator.PlanToldBy): its records say it was told, and its agent never is.
    /// </summary>
    /// <param name="atWork">Whether the step is at work as the update is taken, and asks its question after, rather than waiting on it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AToldPieceNamingWorkVisitedAgainForAnother_IsReadByItsStep_AsItsRecordsSay(bool atWork)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow.Replace("prompt: rebuild.md", "ask: true\n            prompt: rebuild.md", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var planned = 0;

        var runner = new FakeRunner();
        var asking = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: ++planned == 1
                ? Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone())
                : Concluded(new JsonArray(Told("rounds.items[1].build", "whoever rebuilds reads this")), again.DeepClone())))
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .OnAsync("rebuild", async (run, cancellationToken) => run.Answers.Count > 0
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
                : await asking.Hand(cancellationToken));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the item's probe, its build done; the first update changes the item, which is visited again and rebuilt: the
            // step that rebuilds runs in the place of the one that builds, under its name.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");

            if (!atWork)
            {
                asking.SetResult(FlowStepResult.Asking(new FlowQuestion("q0", "ask", "rounds.items[1].build", "which way to rebuild", ["go", "stop"])));
            }

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[1].build");
            Assert.Null(runner.PlanTolds["rounds.items[1].build"]);

            if (atWork)
            {
                // The second update is taken and placed while the step works; its agent never takes the message.
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("tell the rebuild")));
                await UntilAsync(() => UpdatesOf(harness, layout).Updates.Any(entry => entry is { Id: "u2", State: FlowUpdateStates.Done }), "the second update was never done");
                asking.SetResult(FlowStepResult.Asking(new FlowQuestion("q0", "ask", "rounds.items[1].build", "which way to rebuild", ["go", "stop"])));
                _ = await coordinator.Ends(session);
            }
            else
            {
                _ = await coordinator.Ends(session);
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("tell the rebuild", "amend-orchestrator-request", out problem), problem ?? "taken");
                _ = await coordinator.EndsAsync(Token);
            }

            var update = UpdatesOf(harness, layout).Updates.Single(entry => entry.Id == "u2");
            Assert.Equal(
                [("rounds.items[1].build", atWork ? FlowUpdateTold.InItsPrompt : "with the answer")],
                update.Told!.Select(one => (one.Who, one.How)));
            Assert.Empty(update.NotDelivered ?? []);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Kind == "ask").Id, "go", null, out _));
            var driven = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == driven.Status, $"{driven.Status}: {driven.Summary}");

            Assert.Contains("- What changed: whoever rebuilds reads this", runner.PlanTolds["rounds.items[1].build"], StringComparison.Ordinal);
            Assert.Equal(
                [("u2", atWork ? FlowStepTold.InAPrompt : FlowStepTold.WithTheAnswer)],
                harness.OrchestrationStore.ReadSpeltTold(layout, "rounds.items[1].build")!.Select(one => (one.Update, one.How)));
        }
    }

    /// <summary>
    /// A raise a crash cut off once its planning step's visit is recorded, before the group that visit is in is in progress
    /// again and the update's entry names it, is made whole by the session that goes on: the update here is one a check that
    /// opens a round raised, its entry written before the raise. Red where the visit alone is taken up: the planning, ended,
    /// draws nothing more, so the check never runs on the plan the update brings and that plan stands unchecked.
    /// </summary>
    [Fact]
    public async Task ARaiseACrashCutOffAtItsVisit_IsMadeWholeByTheResume_SoItsCheckRunsOnThePlan()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed().Replace("maxIterations: 3", "maxIterations: 2", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, _) => instance == "planning.planupdate");

        using (records)
        {
            await UntilTheCrashAsync(
                TestAdvice.Coordinator(definition, FindingQWanting([], [], new JsonArray()), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout)),
                crashing);
        }

        // On disk: the visit, not started, in a group that had ended, and an entry that names no visit.
        Assert.Equal(nameof(FlowInstanceState.NotStarted), StepOf(harness, layout, "planning.planupdate").State);
        Assert.Equal(nameof(FlowInstanceState.Done), StepOf(harness, layout, "planning").State);
        Assert.Equal((FlowUpdateStates.UnderWay, (string?)null), (UpdatesOf(harness, layout).Updates.Single().State, UpdatesOf(harness, layout).Updates.Single().Step));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var runner = AddingThree([])
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))));

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var end = await DriveAsync(resumed);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(["planning.planupdate", "planning.check+2"], runner.Started.Where(started => started.StartsWith("planning.", StringComparison.Ordinal)));
        Assert.Equal((FlowUpdateStates.Done, "planning.planupdate"), (UpdatesOf(harness, layout).Updates.Single().State, UpdatesOf(harness, layout).Updates.Single().Step));
    }

    /// <summary>
    /// What a plan check's update told a step says which check found what does not pass by its whole spelling, as every
    /// message of the run names a step, with each problem it found: here the check that opened the second round, read by the
    /// step that builds the round's item.
    /// </summary>
    [Fact]
    public async Task WhatAPlanChecksUpdateTold_NamesTheCheckByItsSpelling()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed().Replace("maxIterations: 3", "maxIterations: 2", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FindingQWanting([], [], new JsonArray(Told("rounds", "whoever builds in the round reads this"), Piece("removed", Item("q"), "the item is not built: the file it reuses is gone")));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var end = await DriveAsync(coordinator);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                """
                The plan this work follows was updated before this work began.
                What changed it: the plan check 'rounds#2.item-check' found what does not pass:
                - work item 'q' reuses 'src/old.cs', which is not in the main tree: a plan builds on what is there
                For your work (rounds):
                - What changed: whoever builds in the round reads this
                - Keep: what stays
                - Undo: what is taken back
                - Do instead: what is done instead
                """,
                runner.PlanTolds["rounds#2.items[0].build"]);
        }
    }

    /// <summary>What a step that starts later in the round reads of the told piece naming it, in the part of its own prompt.</summary>
    private const string PlanToldOfTheRound = """
        The plan this work follows was updated before this work began.
        What changed it: the request was amended on 2026-09-30 16:32:14: "tell the round, and add the registry"
        For your work (rounds):
        - What changed: whoever builds in the round reads this
        - Keep: what stays
        - Undo: what is taken back
        - Do instead: what is done instead
        """;

    /// <summary>Drives the run on, answering every question it reaches, until one whose problem begins with <paramref name="asks"/> is open: that one, left unanswered.</summary>
    private static async Task<FlowQuestion> UntilAskedAsync(FlowCoordinator coordinator, string asks)
    {
        for (var sessions = 0; sessions < 20; sessions++)
        {
            _ = await coordinator.EndsAsync(Token);

            if (coordinator.OpenQuestions.FirstOrDefault(asked => asked.Problem.StartsWith(asks, StringComparison.Ordinal)) is { } found)
            {
                return found;
            }

            foreach (var asked in coordinator.OpenQuestions.ToList())
            {
                Assert.True(coordinator.TryAnswer(asked.Id, asked.Kind == "loopBound" ? "accept" : "go", null, out _), asked.Problem);
            }
        }

        throw new TimeoutException($"no question asking '{asks}' was raised");
    }
}
