using System.Globalization;
using System.Text;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A workflow drawn from a seed, the same one each time, of everything the schedule of a run goes by: steps of every type,
/// waiting for one another by what each declares; work items, loops that end by a number of iterations or of rounds and
/// loops that decide at a step of their own; workflows used as steps, with limits of their own or the run's; limits low
/// enough to be met; steps that run alone, always, again, or only where an expression holds; handlers that send the run
/// back; a recovery and the triage of issues that were there before, one reported early and one by a step that always runs;
/// for one of every five seeds, a plan whose updates the run takes, one of whose items owns the file the issues are in; and
/// one of four more, each for one seed of every four: two agents' trees each with a step that reasons in it, beside a commit
/// that holds the main tree for writing while steps that claim nothing end before it (<see cref="Crowd"/>); steps sent back
/// while one of them runs and one waits (<see cref="SentBack"/>); a loop that asks at the step it decides at
/// (<see cref="LoopThatAsks"/>); or a workflow with more steps that run legs than it lets run at once (<see cref="OneProcess"/>).
/// One run in five holds a review told what to read, round after round (<see cref="ToldReview"/>).
/// </summary>
/// <remarks>
/// Every workflow begins with a step whose answer holds what any other step reads (<see cref="Facts"/>), so no expression
/// of the flow reads what its run never made.
/// </remarks>
internal sealed class RandomFlow
{
    /// <summary>What the name of each workflow's first step begins with: the one whose answer the others read.</summary>
    public const string Facts = "facts-";

    /// <summary>The step of the run's own workflow that triages each issue reported as there before the run.</summary>
    public const string Triage = "triage";

    /// <summary>What the name of a step begins with that reports an issue each time it passes.</summary>
    public const string Reports = "reports-";

    /// <summary>What the name of a step begins with that passes and ends before any other that runs (<see cref="SentBack"/>).</summary>
    public const string EndsFirst = "first-";

    /// <summary>The steps that plan work items and build them, as a plan update takes back, changes and adds to them.</summary>
    private const string Planned = """
        - name: planning
          dependsOn: [{facts}]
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
                  access: write
                  dependsOn: [make]
                  prompt: build.md
                  outputs: out.json
                - name: try
                  type: test
                  in: make
                  dependsOn: [make]
                - name: rebuild
                  type: reason
                  agent: builder
                  in: make
                  access: write
                  prompt: rebuild.md
                  outputs: out.json
                - name: withdraw
                  type: reason
                  agent: builder
                  in: make
                  access: write
                  prompt: withdraw.md
                  outputs: out.json
                - name: drop
                  type: delete-agent
                  of: make
                  dependsOn: [build, try]
        """;

    /// <summary>The limit of the reasoning agents a workflow lets run at once.</summary>
    private const string Reasoning = "maxReasoningAgents";

    /// <summary>The limit of the agents a workflow lets be open at once.</summary>
    private const string OpenAgents = "maxOpenAgents";

    private readonly Random _chance;

    /// <summary>The workflows used as steps, each by its path among the workflows.</summary>
    private readonly List<(string Path, string Text)> _used = [];

    /// <summary>How many steps and workflows were named, so no two share a name.</summary>
    private int _named;

    /// <summary>Whether the run's own workflow holds the steps of <see cref="Crowd"/>.</summary>
    private readonly bool _crowded;

    /// <summary>Whether the run's own workflow holds the loop of <see cref="LoopThatAsks"/>.</summary>
    private readonly bool _asks;

    /// <summary>Whether the run's own workflow holds the steps of <see cref="SentBack"/>.</summary>
    private readonly bool _sendsBack;

    /// <summary>Whether the run's own workflow holds the use of <see cref="OneProcess"/>.</summary>
    private readonly bool _oneProcess;

    /// <summary>Whether the run's own workflow holds the loop of <see cref="ToldReview"/>.</summary>
    private readonly bool _reviews;

    private RandomFlow(int seed)
    {
        _chance = new Random(seed);
        Updates = seed % 5 == 0;
        ItemWaits = Updates && seed % 10 == 5;
        WithdrawnAtItsCheck = Updates && seed % 20 == 10;
        _oneProcess = seed % 4 == 0;
        _reviews = seed % 5 == 1;
        _crowded = seed % 4 == 1;
        _sendsBack = seed % 4 == 2;
        _asks = seed % 4 == 3;
        var text = Workflow("flow", "flow", depth: 0);
        Text = string.Join("\n", [text, .. _used.Select(used => $"# {used.Path}\n{used.Text}")]);
        var definition = WorkflowValidatorTests.Resolved(text, [.. _used]);
        Definition = !Updates ? definition : definition with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "planning.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.withdraw", null),
        };
    }

    /// <summary>Whether the run takes plan updates.</summary>
    public bool Updates { get; }

    /// <summary>
    /// Whether the steps that build a work item wait for no agent of the item's, in a run that takes plan updates and has room
    /// for one reasoning agent and one open agent: the second item's place is then drawn while the item waits, nothing of it
    /// started. In every other such run they wait for the item's agent, and there is room for two reasoning agents at least, so
    /// an update is planned while an item is built.
    /// </summary>
    public bool ItemWaits { get; }

    /// <summary>
    /// Whether, in a run that takes plan updates and whose items wait for their agent (half of those that are not
    /// <see cref="ItemWaits"/>), the update the run is offered beside what chance offers it is offered as the check that opens
    /// the first round is at work, withdraws an item of the list that check is making, and is done before the check ends: the
    /// round about to open then has its check drawn again (<see cref="FlowTurnKind.CheckSentAgain"/>), which a run driven by
    /// chance alone meets too seldom for every hundred seeds to. The workflow is the one of every run that takes updates; how
    /// the run is driven makes the difference.
    /// </summary>
    public bool WithdrawnAtItsCheck { get; }

    /// <summary>The workflow as its file would hold it, and after it each workflow it uses.</summary>
    public string Text { get; }

    /// <summary>The workflow, read and resolved.</summary>
    public WorkflowDefinition Definition { get; }

    /// <summary>The workflow of one seed.</summary>
    public static RandomFlow Of(int seed) => new(seed);

    /// <summary>One step drawn, as a step beside it names it.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Type">Its type; null for a group.</param>
    /// <param name="Waited">Whether another step may wait for it: no handler, no step that always runs.</param>
    private sealed record Beside(string Name, string? Type, bool Waited);

    /// <summary>What a list of steps is drawn in.</summary>
    /// <param name="Directory">The directory of the workflow the list is part of.</param>
    /// <param name="Facts">The workflow's first step, whose answer the others read.</param>
    /// <param name="Recovers">Whether the workflow declares a recovery.</param>
    /// <param name="Triages">Whether the workflow triages the issues its steps report.</param>
    /// <param name="Depth">How many groups and uses are around the list.</param>
    /// <param name="Seen">The steps the groups around the list wait for, which its own may name.</param>
    private sealed record Around(string Directory, string Facts, bool Recovers, bool Triages, int Depth, IReadOnlyList<Beside> Seen);

    /// <summary>True once in <paramref name="of"/>.</summary>
    private bool Once(int of) => _chance.Next(of) == 0;

    private string Named(string what) => what + (++_named).ToString(CultureInfo.InvariantCulture);

    private T One<T>(IReadOnlyList<T> of) => of[_chance.Next(of.Count)];

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>One workflow's file: its limits, its recovery, and its steps.</summary>
    private string Workflow(string name, string directory, int depth)
    {
        var text = new StringBuilder();
        var facts = Named(Facts);

        // A run whose plan is updated triages issues too: an item not begun waits for the fix of one in a file it owns.
        var recovers = Once(2) || (Updates && depth == 0);
        var triages = recovers && depth == 0;
        var around = new Around(directory, facts, recovers, triages, depth, []);
        Line(text, 0, $"name: {name}");

        foreach (var (limit, most) in new[] { (Reasoning, 2), (OpenAgents, 3), ("maxParallelProcesses", 6) })
        {
            // Drawn whether it is taken or not, so what is drawn after it is the same.
            int? drawn = Once(3) ? null : _chance.Next(1, most + 1);

            if (Updates && depth == 0)
            {
                drawn = limit switch
                {
                    Reasoning or OpenAgents when ItemWaits => 1,
                    Reasoning => 2,
                    _ => drawn,
                };
            }

            if (drawn is { } said)
            {
                Line(text, 0, $"{limit}: {Number(said)}");
            }
        }

        if (Once(2))
        {
            Line(text, 0, $"maxRetries: {Number(_chance.Next(3))}");
        }

        if (Updates && depth == 0)
        {
            Line(text, 0, "inputs:");
            Line(text, 2, "- name: request");
        }

        if (recovers)
        {
            Recovery(text);
        }

        Line(text, 0, "steps:");
        Line(text, 2, $"- name: {facts}");
        Line(text, 2, "  type: orient");
        var beside = new List<Beside> { new(facts, "orient", Waited: true) };

        if (Updates && depth == 0)
        {
            foreach (var line in PlanOf(facts).Split('\n'))
            {
                Line(text, 2, line);
            }

            beside.Add(new("planning", null, Waited: true));
            beside.Add(new("rounds", null, Waited: true));
        }

        if (_crowded && depth == 0)
        {
            Crowd(text, facts);
        }

        if (_asks && depth == 0)
        {
            LoopThatAsks(text, facts);
        }

        if (_sendsBack && depth == 0)
        {
            SentBack(text, facts);
        }

        if (_oneProcess && depth == 0)
        {
            OneProcess(text, directory, facts);
        }

        if (_reviews && depth == 0)
        {
            ToldReview(text, facts);
        }

        Steps(text, 2, depth == 0 ? _chance.Next(3, 8) : _chance.Next(1, 4), beside, around);

        if (recovers)
        {
            // One step at least gives the recovery its failures, and, where issues are triaged, one at least reports them.
            Header(text, 2, Named("step-"), "build", [facts]);
            Line(text, 2, "  onFailure: recover");
        }

        if (triages)
        {
            Header(text, 2, Named(Reports), "reason", [facts]);
            Asked(text, 2);
            Line(text, 2, $"  onPreExisting: {Triage}");

            // Of two steps that always run, the second waits for the issue the first reports to be settled.
            var last = Named(Reports);
            Header(text, 2, last, "reason", []);
            Asked(text, 2);
            Line(text, 2, $"  onPreExisting: {Triage}");
            Line(text, 2, "  always: true");
            Header(text, 2, Named("step-"), "orient", [last]);
            Line(text, 2, "  always: true");
            Header(text, 2, Triage, "reason", []);
            Asked(text, 2);
            Line(text, 2, $"  raised: {WorkflowStep.RaisedByPreExisting}");
            Line(text, 2, $"  onAddress: {WorkflowStep.Recover}");
        }

        return text.ToString();
    }

    /// <summary>The steps that plan work items and build them (<see cref="Planned"/>), in a workflow whose first step is <paramref name="facts"/>.</summary>
    private string PlanOf(string facts)
    {
        const string InItsAgent = "          agent: builder\n          in: make\n          access: write\n";
        const string AfterItsAgent = "          dependsOn: [make]\n          prompt: build.md\n";
        var text = Planned.ReplaceLineEndings("\n").Replace("{facts}", facts, StringComparison.Ordinal);

        if (!ItemWaits)
        {
            return text;
        }

        Assert.Contains(InItsAgent, text, StringComparison.Ordinal);
        Assert.Contains(AfterItsAgent, text, StringComparison.Ordinal);
        return text.Replace(InItsAgent, string.Empty, StringComparison.Ordinal).Replace(AfterItsAgent, "          prompt: build.md\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// Two agents, and once both are made: a commit, which holds the main tree for writing; two steps that claim nothing, so
    /// that most passes end one of them while the commit still runs and the next walk begins with the main tree written; a
    /// step that reasons in each agent's tree, which then waits on the main tree and keeps its own; and a rebase of the second
    /// agent, which the step reasoning there bars. Drawn of no chance, so the rest of the workflow is drawn as it would be;
    /// none of it is a step another waits for.
    /// </summary>
    private void Crowd(StringBuilder text, string facts)
    {
        var (first, second) = (Named("step-"), Named("step-"));
        Header(text, 2, first, "create-agent", [facts]);
        Line(text, 2, "  agent: builder");
        Header(text, 2, second, "create-agent", [facts]);
        Line(text, 2, "  agent: builder");
        Header(text, 2, Named("step-"), "commit", [first, second], "message: what was done");

        foreach (var (type, agent) in new (string Type, string? Agent)[] { ("ci-read", null), ("ci-read", null), ("reason", first), ("reason", second), ("rebase", second) })
        {
            Header(text, 2, Named("step-"), type, [first, second]);

            if (type == "reason")
            {
                Asked(text, 2);
                Line(text, 2, "  agent: builder");
                Line(text, 2, $"  in: {agent}");
                Line(text, 2, "  access: write");
            }
            else if (agent is not null)
            {
                Line(text, 2, $"  of: {agent}");
            }
        }
    }

    /// <summary>
    /// A loop that decides at a step of its own and whose <c>until</c> never holds, so it asks at its bound there, the step
    /// after that one not started, and a handler of that one's ending waiting for the answer
    /// (<see cref="FlowWaits.Answer"/>): answered that it goes on, the schedule makes what follows from that decision in a turn of
    /// its own (<see cref="FlowTurnKind.Decided"/>). A loop drawn by chance alone is asked into too seldom for every
    /// hundred seeds to meet either. Drawn of no chance, so the rest of the workflow is drawn as it would be; it is no step another
    /// waits for.
    /// </summary>
    private void LoopThatAsks(StringBuilder text, string facts)
    {
        var (loop, decider) = (Named("step-"), Named("step-"));
        Line(text, 2, $"- name: {loop}");
        WaitsFor(text, 2, [facts]);
        Line(text, 2, "  repeat:");
        Line(text, 2, $"    until: '{facts}.fails'");
        Line(text, 2, "    maxIterations: 1");
        Line(text, 2, $"    decideAfter: {decider}");
        Line(text, 2, "  steps:");
        Header(text, 6, decider, "orient", []);
        Header(text, 6, Named("step-"), "orient", [decider]);
        Header(text, 6, Named("step-"), "orient", []);
        Line(text, 6, $"  on: {{step: {decider}, outcome: success}}");
        Line(text, 6, "  maxVisits: 2");
    }

    /// <summary>
    /// Steps sent back while one of them runs and one waits: a step, and after it one that claims nothing, two commits - which
    /// hold the main tree one at a time, so one at least waits - and one whose ending a handler answers by sending the run back
    /// to the first, once. The first, the one answered and the handler end before anything else that runs
    /// (<see cref="EndsFirst"/>), so the run owes that redirect while another of them still runs, and the commit that waits
    /// waits on it (<see cref="FlowWaits.Redirect"/>), which a handler drawn by chance alone leaves too seldom for every hundred
    /// seeds to meet. Drawn of no chance; none of it is a step another waits for.
    /// </summary>
    private void SentBack(StringBuilder text, string facts)
    {
        var (first, answered) = (Named(EndsFirst), Named(EndsFirst));
        Header(text, 2, first, "orient", [facts]);
        Header(text, 2, Named("step-"), "orient", [first]);
        Header(text, 2, Named("step-"), "commit", [first], "message: what was done");
        Header(text, 2, Named("step-"), "commit", [first], "message: what was done");
        Header(text, 2, answered, "orient", [first]);
        Header(text, 2, Named(EndsFirst), "orient", []);
        Line(text, 2, $"  on: {{step: {answered}, outcome: success}}");
        Line(text, 2, "  when: visit == 1");
        Line(text, 2, $"  then: {first}");
        Line(text, 2, "  maxVisits: 2");
    }

    /// <summary>
    /// A workflow used as a step that lets one process of its own run and holds two sweeps of a commit, which claim nothing: the
    /// second waits for the first's process (<see cref="FlowWaits.ParallelProcesses"/>), where two steps of one tree that run
    /// legs wait on their claims before. Drawn of no chance; it is no step another waits for.
    /// </summary>
    private void OneProcess(StringBuilder text, string directory, string facts)
    {
        var called = Named("part-");
        Line(text, 2, $"- name: {Named("step-")}");
        WaitsFor(text, 2, [facts]);
        Line(text, 2, $"  use: ./{called}/{called}.yml");
        Line(text, 2, "  useParentLimits: false");
        var part = new StringBuilder();
        Line(part, 0, $"name: {called}");
        Line(part, 0, "maxParallelProcesses: 1");
        Line(part, 0, "steps:");

        for (var sweep = 0; sweep < 2; sweep++)
        {
            Header(part, 2, Named("step-"), "check-mutations", []);
            Line(part, 2, "  base: abc123");
        }

        _used.Add(($"{directory}/{called}/{called}.yml", part.ToString()));
    }

    /// <summary>
    /// A loop of review rounds: a step the loop reads, the step that tells the round's review what to read, and the review, a
    /// group of two steps that reason, which waits for it. The step that tells names the group beside it, so it is drawn with
    /// that group and never of the types a step is drawn of alone (<see cref="Drawn"/>). None of it is a step another waits for.
    /// </summary>
    private void ToldReview(StringBuilder text, string facts)
    {
        var (read, told, review) = (Named("step-"), Named("step-"), Named("group-"));
        Line(text, 2, $"- name: {Named("group-")}");
        WaitsFor(text, 2, [facts]);
        Repeats(text, 2, read);
        Line(text, 2, "  steps:");
        Header(text, 6, read, "orient", []);
        Header(text, 6, told, ReviewDeltaStepRunner.StepType, [read]);
        Line(text, 6, $"  review: {review}");
        Line(text, 6, "  within: [src/**]");
        Line(text, 6, $"  findings: '{facts}.findings'");
        Line(text, 6, $"  classes: '{facts}.classes'");
        Line(text, 6, $"  record: '{facts}.record'");
        Line(text, 6, $"- name: {review}");
        WaitsFor(text, 6, [told]);
        Line(text, 6, "  steps:");

        for (var aspect = 0; aspect < 2; aspect++)
        {
            Header(text, 10, Named("step-"), "reason", []);
            Asked(text, 10);
        }
    }

    /// <summary>A workflow's recovery: what puts a failure right, the trees of the steps it sends back refreshed for some.</summary>
    private void Recovery(StringBuilder text)
    {
        Line(text, 0, "recover:");
        Line(text, 0, "  onSuccess: failed-step");
        Line(text, 0, $"  onFailure: {One<string>(["pause", "stop"])}");
        Line(text, 0, $"  maxVisits: {Number(_chance.Next(1, 3))}");
        Line(text, 0, "  steps:");
        var diagnosed = Named("step-");
        Header(text, 4, diagnosed, "reason", []);
        Asked(text, 4);
        Header(text, 4, Named("step-"), One<string>(["orient", "build", "commit"]), [diagnosed], "message: what was put right");

        if (Once(3))
        {
            Header(text, 4, Named("step-"), "refresh", []);
            Line(text, 4, $"  of: {WorkflowStep.OfSource}");
        }
    }

    /// <summary>The types a step is drawn of: every one but what tells a review what to read, which is drawn with its review (<see cref="ToldReview"/>).</summary>
    private static readonly IReadOnlyList<WorkflowStepTypes.StepType> Drawn = [.. WorkflowStepTypes.All.Where(type => type.Type != ReviewDeltaStepRunner.StepType)];

    /// <summary>The steps of one list, each after those it may wait for.</summary>
    private void Steps(StringBuilder text, int indent, int count, List<Beside> beside, Around around)
    {
        for (var at = 0; at < count; at++)
        {
            if (around.Depth < 2 && Once(4))
            {
                Group(text, indent, beside, around);
            }
            else
            {
                Step(text, indent, One(Drawn).Type, beside, around);
            }

            if (beside[^1] is { Waited: true } source && Once(7))
            {
                Handler(text, indent, source, beside, around);
            }
        }
    }

    /// <summary>One step of <paramref name="type"/>, and before it the one that makes its agent, where it works in one and none is there.</summary>
    private void Step(StringBuilder text, int indent, string type, List<Beside> beside, Around around)
    {
        var agents = AgentsOf();
        string? agent = null;

        if (type is "fold" or "delete-agent" or "refresh" or "rebase" or "class-closure" or "route-findings" or WorkflowStepTypes.ShardForm)
        {
            if (agents.Count == 0)
            {
                Step(text, indent, "create-agent", beside, around);
                agents = AgentsOf();
            }

            agent = One(agents);
        }
        else if (type is "build" or "test" or "run" or "check-mutations" or "reason" && agents.Count > 0 && Once(2))
        {
            agent = One(agents);
        }

        var reasoned = around.Seen.Concat(beside).Where(step => step is { Type: "reason", Waited: true }).Select(step => step.Name).ToList();
        var resumed = type == "reason" && agent is null && reasoned.Count > 0 && Once(2) ? One(reasoned) : null;
        var always = type != "create-agent" && Once(16);
        var name = Named("step-");
        Header(text, indent, name, type, Waits(beside, agent, resumed));

        if (always)
        {
            Line(text, indent, "  always: true");
        }

        switch (type)
        {
            case "reason":
                Asked(text, indent);

                if (resumed is not null)
                {
                    Line(text, indent, $"  resume: {resumed}");
                }
                else if (agent is not null)
                {
                    Line(text, indent, "  agent: builder");
                    Line(text, indent, $"  in: {agent}");
                    Line(text, indent, "  access: write");
                }

                if (around.Triages && Once(2))
                {
                    Line(text, indent, $"  onPreExisting: {Triage}");
                }

                break;
            case "build" or "test" or "run" or "check-mutations" or "class-closure" or "route-findings" or WorkflowStepTypes.ShardForm when agent is not null:
                Line(text, indent, $"  in: {agent}");
                break;
            case "fold" or "delete-agent":
                Line(text, indent, $"  of: {agent}");
                break;
            case "refresh" or "rebase":
                Line(text, indent, $"  {(Once(3) ? "others" : "of")}: {agent}");
                break;
            default:
                break;
        }

        foreach (var key in KeysOf(type, around.Facts))
        {
            Line(text, indent, $"  {key}");
        }

        Extras(text, indent, type, around, always);
        beside.Add(new(name, type, Waited: !always));

        List<string> AgentsOf()
            => [.. around.Seen.Concat(beside).Where(step => step is { Type: "create-agent", Waited: true }).Select(step => step.Name)];
    }

    /// <summary>What a step of <paramref name="type"/> says beside what every step may, read of the workflow's first step.</summary>
    private IReadOnlyList<string> KeysOf(string type, string facts)
        => type switch
        {
            "test" when Once(2) => [$"shards: {Number(_chance.Next(2, 6))}"],
            "run" => [$"runner: {One<string>(["reads", "writes"])}"],
            "check-mutations" when Once(3) => ["base: abc123"],
            WorkflowStepTypes.ShardForm => [$"leg: '{facts}.leg'", $"shards: '{facts}.shards'", $"form: '{facts}.form'"],
            "create-agent" => ["agent: builder"],
            "validate-plan" => [$"items: '{facts}.items'"],
            "class-closure" => [$"classes: '{facts}.classes'", $"record: '{facts}.record'"],
            "route-findings" => [$"findings: '{facts}.findings'", $"classes: '{facts}.classes'", $"record: '{facts}.record'"],
            "ci-wait" => ["commit: abc123"],
            "commit" => ["message: what was done"],
            "pull-request" => ["title: what was done", "body: body.md"],
            "pause" => ["question: what now?", "options: [go, stay]"],
            _ => [],
        };

    /// <summary>What any step may say of how it runs and of what becomes of its failure.</summary>
    private void Extras(StringBuilder text, int indent, string type, Around around, bool always)
    {
        Failing(text, indent, around);

        if (!always && Once(9))
        {
            Line(text, indent, "  alone: true");
        }

        if (Once(8))
        {
            Line(text, indent, "  skippable: true");
        }

        if (Once(8))
        {
            Line(text, indent, $"  when: {around.Facts}.{One<string>(["holds", "fails"])}");
        }

        if (type != "pause")
        {
            if (Once(5))
            {
                Line(text, indent, $"  retries: {Number(_chance.Next(3))}");
            }

            if (Once(14))
            {
                Line(text, indent, "  timeoutMinutes: 1");
            }
        }
    }

    /// <summary>What becomes of a failure nothing handles, where the step or the group says it.</summary>
    private void Failing(StringBuilder text, int indent, Around around)
    {
        var said = _chance.Next(8) switch
        {
            0 => "stop",
            1 => "pause",
            2 or 3 => "continue",
            4 or 5 when around.Recovers => WorkflowStep.Recover,
            _ => null,
        };

        if (said is not null)
        {
            Line(text, indent, $"  onFailure: {said}");
        }
    }

    /// <summary>A handler of <paramref name="source"/>'s ending, sending the run back, for most, to it or to a step before it.</summary>
    private void Handler(StringBuilder text, int indent, Beside source, List<Beside> beside, Around around)
    {
        var name = Named("step-");
        Header(text, indent, name, One<string>(["orient", "build", "test"]), []);
        Line(text, indent, $"  on: {{step: {source.Name}, outcome: {(Once(3) ? "success" : "failure")}}}");

        if (!Once(4))
        {
            Line(text, indent, $"  then: {(Once(2) ? source.Name : One<Beside>([.. beside.Where(step => step.Waited)]).Name)}");
        }

        Line(text, indent, $"  maxVisits: {Number(_chance.Next(1, 3))}");
        Failing(text, indent, around);
        beside.Add(new(name, null, Waited: false));
    }

    /// <summary>A group: its steps once, for each of a list, over and over until a step of it says so, or a workflow used as one.</summary>
    private void Group(StringBuilder text, int indent, List<Beside> beside, Around around)
    {
        var kind = _chance.Next(8);
        var name = Named("group-");
        var waits = Waits(beside);
        var always = kind == 0 && Once(6);
        Line(text, indent, $"- name: {name}");
        WaitsFor(text, indent, waits);
        Failing(text, indent, around);

        if (Once(8))
        {
            Line(text, indent, $"  when: {around.Facts}.{One<string>(["holds", "fails"])}");
        }

        if (always)
        {
            Line(text, indent, "  always: true");
        }

        var within = around with { Depth = around.Depth + 1, Seen = [.. around.Seen, .. beside.Where(step => waits.Contains(step.Name, StringComparer.Ordinal))] };

        switch (kind)
        {
            case 0 or 1:
                Line(text, indent, "  steps:");
                Steps(text, indent + 4, _chance.Next(1, 5), [], within);
                break;
            case 2 or 3:
                Line(text, indent, $"  forEach: {around.Facts}.list");
                Line(text, indent, "  steps:");
                Steps(text, indent + 4, _chance.Next(1, 4), [], within);
                break;
            case 4:
                Loop(text, indent, within);
                break;
            case 5 or 6:
                LoopThatDecides(text, indent, within);
                break;
            default:
                var called = Named("part-");
                Line(text, indent, $"  use: ./{called}/{called}.yml");

                if (Once(2))
                {
                    Line(text, indent, "  useParentLimits: false");
                }

                if (Once(3))
                {
                    Line(text, indent, $"  forEach: {around.Facts}.list");
                }

                _used.Add(($"{around.Directory}/{called}/{called}.yml", Workflow(called, $"{around.Directory}/{called}", around.Depth + 1)));
                break;
        }

        beside.Add(new(name, null, Waited: !always));
    }

    /// <summary>A loop's own steps, the first of them the one it reads, and the others beside it or after it.</summary>
    private void Loop(StringBuilder text, int indent, Around around)
    {
        var read = Named("step-");
        Repeats(text, indent, read);
        Line(text, indent, "  steps:");
        Header(text, indent + 4, read, "orient", []);
        Steps(text, indent + 4, _chance.Next(1, 4), [new(read, "orient", Waited: true)], around);
    }

    /// <summary>
    /// A loop that decides at a step of its own, each other step of it one that step waits for or one that waits for it. The
    /// step it decides at is a group for one loop in three - over a list, which ends as its items do, or over a list of
    /// nothing, which ends as it is drawn - and the loop then reads the step before it, where one is. For most, a handler of
    /// its end stands beside it, which waits for the answer where the loop asks at its bound there.
    /// </summary>
    private void LoopThatDecides(StringBuilder text, int indent, Around around)
    {
        var decider = Named("step-");
        var before = Enumerable.Range(0, _chance.Next(3)).Select(_ => Named("step-")).ToList();
        var grouped = Once(3);
        Repeats(text, indent, grouped && before.Count > 0 ? before[^1] : decider, decideAfter: decider);
        Line(text, indent, "  steps:");

        foreach (var step in before)
        {
            Plain(step, []);
        }

        if (grouped)
        {
            Line(text, indent + 4, $"- name: {decider}");
            WaitsFor(text, indent + 4, before);
            Line(text, indent + 4, $"  forEach: {around.Facts}.{One<string>(["list", "none", "none"])}");
            Line(text, indent + 4, "  steps:");
            Header(text, indent + 8, Named("step-"), One<string>(["orient", "build"]), []);
        }
        else
        {
            Plain(decider, before);
        }

        if (!Once(4))
        {
            Header(text, indent + 4, Named("step-"), "orient", []);
            Line(text, indent + 4, $"  on: {{step: {decider}, outcome: success}}");
            Line(text, indent + 4, "  maxVisits: 2");
        }

        for (var after = _chance.Next(4); after > 0; after--)
        {
            Plain(Named("step-"), [decider]);
        }

        void Plain(string name, IReadOnlyList<string> waits)
        {
            var type = One<string>(["orient", "build", "test", "anchor-balance"]);
            Header(text, indent + 4, name, type, waits);
            Extras(text, indent + 4, type, around, always: true);
        }
    }

    /// <summary>How a loop repeats: until <paramref name="read"/> says so, within a number of iterations or of rounds, deciding at <paramref name="decideAfter"/> where it names one.</summary>
    private void Repeats(StringBuilder text, int indent, string read, string? decideAfter = null)
    {
        if (Once(2))
        {
            Line(text, indent, "  answers:");
            Line(text, indent, $"    loopBound: {One<string>(["accept", "accept", "abort"])}");
        }

        Line(text, indent, "  repeat:");
        Line(text, indent, $"    until: '{read}.ok ?? false'");

        if (Once(3))
        {
            Line(text, indent, $"    rounds: {Number(_chance.Next(1, 3))}");
            Line(text, indent, $"    blocking: '{read}.blocking ?? false'");
        }
        else
        {
            Line(text, indent, $"    maxIterations: {Number(_chance.Next(1, 4))}");
        }

        if (decideAfter is not null)
        {
            Line(text, indent, $"    decideAfter: {decideAfter}");
        }
    }

    /// <summary>The steps beside it a step waits for: its workflow's first where that is beside it, each it names, and some of the others.</summary>
    private List<string> Waits(List<Beside> beside, params IReadOnlyList<string?> named)
        => [.. beside.Where(step => step.Waited && (step.Name.StartsWith(Facts, StringComparison.Ordinal) || named.Contains(step.Name, StringComparer.Ordinal) || Once(4))).Select(step => step.Name)];

    /// <summary>A step's name, its type and what it waits for, with <paramref name="message"/> where it commits.</summary>
    private static void Header(StringBuilder text, int indent, string name, string type, IReadOnlyList<string> waits, string? message = null)
    {
        Line(text, indent, $"- name: {name}");
        Line(text, indent, $"  type: {type}");
        WaitsFor(text, indent, waits);

        if (message is not null && type == "commit")
        {
            Line(text, indent, $"  {message}");
        }
    }

    private static void WaitsFor(StringBuilder text, int indent, IReadOnlyList<string> waits)
    {
        if (waits.Count > 0)
        {
            Line(text, indent, $"  dependsOn: [{string.Join(", ", waits)}]");
        }
    }

    /// <summary>The files a reason step is asked with, which no runner of a drawn run reads.</summary>
    private static void Asked(StringBuilder text, int indent)
    {
        Line(text, indent, "  prompt: work.md");
        Line(text, indent, "  outputs: work.json");
    }

    private static void Line(StringBuilder text, int indent, string line)
        => _ = text.Append(' ', indent).Append(line).Append('\n');
}
