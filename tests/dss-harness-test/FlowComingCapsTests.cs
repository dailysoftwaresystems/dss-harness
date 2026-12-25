using DssHarness.Core;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>What may still come of a run, held to each cap on its instances (<see cref="FlowComing.Within"/>): how many more there may be at most, and which caps say so.</summary>
public sealed class FlowComingCapsTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 10, 30, 10, 10, 0, TimeSpan.Zero);

    /// <summary>A workflow of at most four instances, whose one loop goes round twenty times at most, far past them.</summary>
    private const string Looping = """
        name: pipeline
        maxInstances: 4
        steps:
          - name: rounds
            repeat:
              until: 'rounds.done'
              maxIterations: 20
            steps:
              - name: work
                type: orient
        """;

    /// <summary>A flow with room for ten instances that uses the pipeline under its own limits, and goes round a loop of its own.</summary>
    private const string Using = """
        name: flow
        maxInstances: 10
        steps:
          - name: first
            type: orient
          - name: items
            use: ./pipeline/pipeline.yml
            useParentLimits: false
          - name: sweep
            repeat:
              until: 'sweep.done'
              maxIterations: 20
            steps:
              - name: clean
                type: orient
        """;

    /// <summary>The definition <paramref name="flow"/> reads as, the workflow it uses read from <paramref name="pipeline"/>.</summary>
    private static WorkflowDefinition Resolved(string flow, string pipeline)
        => WorkflowResolver.Resolve(WorkflowFileParser.Parse("workflows/flow/flow.yml", flow), "flow", path => path == "flow/pipeline/pipeline.yml" ? pipeline : null).Definition;

    /// <summary>One instance's record, named by its spelling.</summary>
    private static FlowStepRecord Step(string instance, FlowInstanceState state, bool group = false, int? iteration = null)
        => new(
            instance,
            OrchestrationKit.Spelt.PathOf(instance),
            group,
            state.ToString(),
            1,
            1,
            [],
            [],
            group ? null : "orient",
            state == FlowInstanceState.NotStarted ? null : AsOf.AddMinutes(-5),
            state is FlowInstanceState.Done or FlowInstanceState.Failed ? AsOf.AddMinutes(-4) : null,
            Iteration: iteration);

    /// <summary>The state of a run whose records are <paramref name="steps"/>.</summary>
    private static FlowFile File(params IReadOnlyList<FlowStepRecord> steps)
        => new(1, "r1", "flow", "digest", new Dictionary<string, string>(StringComparer.Ordinal), nameof(FlowRunStatus.Running), new FlowBudgetRecord(0, 0, 0), 0, steps, [], AsOf);

    /// <summary>What the run's status says is left.</summary>
    private static string LeftOf(WorkflowDefinition definition, FlowUpdatesFile? updates, params IReadOnlyList<FlowStepRecord> steps)
        => FlowStatus.Facts(File(steps).PlacedIn(definition), questions: null, updates, new FlowEngineState(FlowEngineState.Running, "process 7", []), AsOf)
            .First(fact => fact.StartsWith("left", StringComparison.Ordinal));

    /// <summary>What may come of a run just begun at most, where the run holds nothing yet, with what its bounds alone say, and the uses whose caps say less - the run's own named 'run'.</summary>
    private static (long Most, long Count, string Met) Whole(WorkflowDefinition definition)
    {
        var coming = new FlowComing(File().PlacedIn(definition), FlowInstanceTree.Of(File(), null), [], raises: [], questions: null, updates: null);
        var caps = new FlowInstanceCaps(definition);
        var (most, met) = coming.Within(caps, new FlowInstanceCaps.Count(caps));

        return (most, coming.Count, string.Join(", ", met.Select(cap => cap.Use?.Place.Path ?? "run")));
    }

    /// <summary>
    /// What a use's own cap governs is held to the room that cap leaves, never to the run's: with three of its four
    /// instances made, a loop in it with rounds left makes one more, however much room the run has - and where the run's own
    /// loop has rounds left too, the room of each cap is added, and the sentence names both. Red where the run's cap alone
    /// is asked, or where every record is counted against it.
    /// </summary>
    [Fact]
    public void WhatMayStillCome_IsHeldToTheRoomEachCapLeavesWhatItGoverns()
    {
        FlowStepRecord[] steps =
        [
            Step("first", FlowInstanceState.Done),
            Step("items", FlowInstanceState.Running, group: true),
            Step("items.rounds", FlowInstanceState.Running, group: true),
            Step("items.rounds#1", FlowInstanceState.Running, group: true, iteration: 1),
            Step("items.rounds#1.work", FlowInstanceState.Running),
        ];

        Assert.Equal(
            "left      at least 4 step instances, at most 5 step instances (the engine's bounds and the bound of at most 4 instances of the workflow 'flow/pipeline' used at 'items')",
            LeftOf(Resolved(Using[..Using.IndexOf("  - name: sweep", StringComparison.Ordinal)], Looping), updates: null, steps));
        Assert.Equal(
            "left      at least 5 step instances, at most 13 step instances (the engine's bounds, the run's own bound of at most 10 instances and the bound of at most 4 instances of the workflow 'flow/pipeline' used at 'items')",
            LeftOf(Resolved(Using, Looping), updates: null, [.. steps, Step("sweep", FlowInstanceState.NotStarted, group: true)]));
    }

    /// <summary>
    /// A handler an ending owes a raise takes its room as an instance the run holds does: it is counted among what is left
    /// already, so of a run at three of its five instances that owes one, one more may come and never two. Red where the
    /// room is that of the records alone.
    /// </summary>
    [Fact]
    public void AHandlerOwedItsRaise_TakesItsRoomAtTheCap()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            maxInstances: 5
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on:
                  step: build
                  outcome: failure
                then: build
                maxVisits: 3
            """);

        Assert.Equal(
            "left      at least 1 step instance, at most 2 step instances (the engine's bounds and the run's own bound of at most 5 instances); 1 handler an ending owes a raise: fix+2",
            LeftOf(
                definition,
                updates: null,
                Step("build", FlowInstanceState.Failed) with { HandledBy = "fix" },
                Step("fix", FlowInstanceState.Done).RaisedFor("build"),
                Step("build+2", FlowInstanceState.Failed) with { Visit = 2, Handlers = [new FlowHandlerState("fix", "owed")] }));
    }

    /// <summary>
    /// Where no cap says less, what may come against the caps together is what the bounds count: of a step with a recovery, a
    /// handler that sends the run back over the group after it, and a use in that group with a handler of its own, every
    /// instance is counted once, against one cap. Each cap takes its own share of it: with room for one instance of the use,
    /// the use's share is all that is missing. Red where a step a redirect resets is not given each redirect's share, or a
    /// part is given another's times.
    /// </summary>
    [Fact]
    public void WhatMayCome_IsSharedOutAmongTheCaps_EveryInstanceOnce()
    {
        const string Flow = """
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: make
                type: orient
                onFailure: recover
              - name: again
                type: orient
                on: {step: make, outcome: failure}
                then: make
                maxVisits: 2
              - name: stage
                dependsOn: [make]
                steps:
                  - name: items
                    use: ./pipeline/pipeline.yml
                    useParentLimits: false
            """;
        const string Pipeline = """
            name: pipeline
            maxInstances: 1000
            steps:
              - name: build
                type: orient
              - name: check
                type: orient
                dependsOn: [build]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: build
                maxVisits: 3
            """;
        var (most, count, met) = Whole(Resolved(Flow, Pipeline));

        Assert.Equal((count, string.Empty), (most, met));

        // The use is made once and again at each of the handler's two visits: its two steps, its handler's three visits, and
        // the two steps again at each of those, every time.
        var (held, whole, by) = Whole(Resolved(Flow, Pipeline.Replace("maxInstances: 1000", "maxInstances: 1", StringComparison.Ordinal)));

        Assert.Equal((count - (3 * (2 + 3 + (3 * 2))) + 1, count, "stage.items"), (held, whole, by));
    }

    /// <summary>
    /// A group opened whole brings each cap what it governs of it: against the run's the group and the use in it, and against
    /// the use's own the steps the use holds - each refused by itself, where it alone leaves too little room, and neither
    /// where both leave just enough. Red where the steps of the use are counted against the run's cap too, or are asked of
    /// none.
    /// </summary>
    /// <param name="run">The run's cap.</param>
    /// <param name="own">The use's own cap.</param>
    /// <param name="passed">Which cap it would pass and to how many, or none.</param>
    [Theory]
    [InlineData(2, 2, null)]
    [InlineData(1, 2, "run 2")]
    [InlineData(2, 1, "stage.items 2")]
    public void AGroupOpenedWhole_BringsEachCap_WhatItGovernsOfIt(int run, int own, string? passed)
    {
        var definition = Resolved(
            $"name: flow\nmaxInstances: {run}\nsteps:\n  - name: stage\n    steps:\n      - name: items\n        use: ./pipeline/pipeline.yml\n        useParentLimits: false\n",
            $"name: pipeline\nmaxInstances: {own}\nsteps:\n  - name: one\n    type: orient\n  - name: two\n    type: orient\n");
        var refused = new FlowInstanceCaps.Count(new FlowInstanceCaps(definition)).Passes(new FlowInstanceCaps.Asked(FlowScope.Of(definition).All[0], Whole: true));

        Assert.Equal(passed, refused is null ? null : $"{refused.Cap.Use?.Place.Path ?? "run"} {refused.WouldBring}");
    }

    /// <summary>
    /// What brings a cap no instance - a group asked for none times over, as a forEach whose list is empty is - is never
    /// refused, even where the run holds more than the cap allows already, as steps passed by past it leave it; one of it is.
    /// Red where a cap the run is past refuses whatever is asked of it (FlowInstanceCaps.Count.Passes), failing an empty forEach
    /// for what it never makes.
    /// </summary>
    [Fact]
    public void WhatBringsACapNothing_IsNeverRefused_WhereTheRunHoldsMoreThanItAllowsAlready()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nmaxInstances: 1\nsteps:\n  - name: stage\n    steps:\n      - name: build\n        type: orient\n");
        var count = new FlowInstanceCaps.Count(new FlowInstanceCaps(definition));
        var stage = FlowScope.Of(definition).All[0];

        count.Add(stage, 2);

        Assert.Null(count.Passes(new FlowInstanceCaps.Asked(stage, Whole: true, Times: 0)));

        // One of it brings the group and its step: four against a cap of one.
        var refused = count.Passes(new FlowInstanceCaps.Asked(stage, Whole: true));
        Assert.Equal("run 4", refused is null ? null : $"{refused.Cap.Use?.Place.Path ?? "run"} {refused.WouldBring}");
    }

    /// <summary>
    /// The most agents a run may name itself counts the step that plans a plan update, which is given an agent of its own
    /// where the one it goes on with is gone, though its type names none: a workflow whose only such step is its planner may
    /// name as many as its cap allows, and the same workflow with no amend block names none. Red where only the steps whose
    /// type names an agent are counted (FlowInstanceCaps.MostAgents), so the check of the names passes one too long for the
    /// planner's agent.
    /// </summary>
    [Fact]
    public void ThePlannerOfAPlanUpdate_IsCountedAmongTheStepsThatNameAnAgent()
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            "name: flow\nmaxInstances: 7\nsteps:\n  - name: plan\n    type: orient\n  - name: planupdate\n    type: reason\n    agent: planner\n    resume: plan\n    prompt: plan-update.md\n    outputs: plan.json\n");

        Assert.Equal(0L, new FlowInstanceCaps(definition).MostAgents());
        Assert.Equal(7L, new FlowInstanceCaps(definition with { Amend = new FlowAmend("request", 5, null, "planupdate", null, "plan.latest.scope", "items.build", "items.rebuild", "items.withdraw", null) }).MostAgents());
    }

    /// <summary>
    /// What may come against each cap is found in work linear in the flow, however what is in it leads to the rest: 10, 1,000
    /// and 100,000 steps of one scope, each waiting for the one before it and each with a handler that sends the run back to
    /// it twice, over it and every step after it. Red where what a redirect resets is gone through for each redirect
    /// (ReachedShares).
    /// </summary>
    [Fact]
    public void WhatMayComeOfAChainOfRedirects_IsHeldToItsCaps_InWorkLinearInTheChain()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(
                    new YamlDotNet.RepresentationModel.YamlSequenceNode(Enumerable.Range(1, size).SelectMany(at => (YamlDotNet.RepresentationModel.YamlNode[])
                    [
                        at == 1
                            ? DeepFlow.Step(DeepFlow.Name("s", at), "orient")
                            : DeepFlow.Step(DeepFlow.Name("s", at), "orient", ("dependsOn", DeepFlow.List(DeepFlow.Text(DeepFlow.Name("s", at - 1))))),
                        DeepFlow.Step(
                            DeepFlow.Name("h", at),
                            "orient",
                            ("on", DeepFlow.Map(("step", DeepFlow.Text(DeepFlow.Name("s", at))), ("outcome", DeepFlow.Text("failure")))),
                            ("then", DeepFlow.Text(DeepFlow.Name("s", at))),
                            ("maxVisits", DeepFlow.Text("2"))),
                    ])),
                    ("maxInstances", DeepFlow.Text("2000000000")));

                return () =>
                {
                    var (most, count, met) = Whole(definition);

                    Assert.Equal(((long)size * size) + (5L * size) - 1, count);
                    Assert.Equal((Math.Min(count, 2_000_000_000), count > 2_000_000_000 ? "run" : string.Empty), (most, met));
                };
            },
            "what may come of a chain of redirects, held to its caps");

    /// <summary>
    /// What may come against each cap is found at any depth of the workflow with no stack spent on it, in work linear in the
    /// depth: groups 10, 1,000 and 100,000 deep, each holding a step, a handler that sends the run back to it and the group
    /// that waits for it. Red where a level is gone through again for each way that leads to it.
    /// </summary>
    [Fact]
    public void WhatMayComeAtAnyDepth_IsHeldToItsCaps_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(
                    DeepFlow.Nest(
                        size,
                        (level, inner) =>
                        [
                            DeepFlow.Step(DeepFlow.Name("x", level), "orient"),
                            DeepFlow.Step(
                                DeepFlow.Name("h", level),
                                "orient",
                                ("on", DeepFlow.Map(("step", DeepFlow.Text(DeepFlow.Name("x", level))), ("outcome", DeepFlow.Text("failure")))),
                                ("then", DeepFlow.Text(DeepFlow.Name("x", level))),
                                ("maxVisits", DeepFlow.Text("2"))),
                            DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("dependsOn", DeepFlow.List(DeepFlow.Text(DeepFlow.Name("x", level)))), ("steps", inner)),
                        ],
                        DeepFlow.Step("leaf", "orient")),
                    ("maxInstances", DeepFlow.Text("2000000000")));

                return () =>
                {
                    var (most, count, met) = Whole(definition);

                    Assert.Equal((Math.Min(count, 2_000_000_000), count > 2_000_000_000 ? "run" : string.Empty), (most, met));
                };
            },
            "what may come at any depth, held to its caps");

    /// <summary>
    /// Every graph of four nodes gives each node the shares of those that lead to it, as following the edges from each does:
    /// each node gives what its edges lead to a share of its own. Red where a part several hold is given the share of one of
    /// them, or a run's share reaches past it.
    /// </summary>
    [Fact]
    public void EveryGraphOfFourNodes_GivesEachNode_TheSharesOfThoseThatLeadToIt()
    {
        object[] nodes = [new(), new(), new(), new()];
        (int From, int To)[] pairs = [.. from one in Enumerable.Range(0, 4) from other in Enumerable.Range(0, 4) where one != other select (one, other)];
        var wrong = new List<string>();

        for (var graph = 0; graph < 1 << pairs.Length; graph++)
        {
            var edges = pairs.Where((_, at) => (graph & (1 << at)) != 0).ToLookup(edge => edge.From, edge => edge.To);
            var reach = new Reach<object>(nodes, node => edges[Array.IndexOf(nodes, node)].Select(to => nodes[to]), _ => true);
            var shares = new ReachedShares(reach.Asked);

            foreach (var node in nodes)
            {
                shares.Expect(reach.From(node));
            }

            for (var from = 0; from < 4; from++)
            {
                shares.Give(reach.From(nodes[from]), 1 << from);
            }

            for (var to = 0; to < 4; to++)
            {
                var number = reach.NumberOf(nodes[to]);
                var led = Enumerable.Range(0, 4).Where(from => reach.From(nodes[from]).Holds(number)).Sum(from => 1 << from);

                if (shares.Of(number) != led)
                {
                    wrong.Add($"graph {graph}: {to} was given {shares.Of(number)}, not {led}");
                }
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>
    /// What each node of a graph whose ways part and meet again at every level is given is found in work linear in the graph:
    /// each of two nodes leading to both of the level below, 10, 1,000 and 100,000 levels deep, each giving one share to every
    /// node below it. Red where each node gives its share to each of those it leads to.
    /// </summary>
    [Fact]
    public void TheSharesOfWaysThatPartAndMeetAtEveryLevel_AreGiven_InWorkLinearInTheGraph()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                object[] nodes = [.. Enumerable.Range(0, 2 * size).Select(_ => new object())];
                var places = nodes.Select((node, at) => (node, at)).ToDictionary(one => one.node, one => one.at, ReferenceEqualityComparer.Instance);
                var reach = new Reach<object>(nodes, node => places[node] < 2 ? [] : nodes[((places[node] & ~1) - 2)..(places[node] & ~1)], _ => true);

                return () =>
                {
                    var shares = new ReachedShares(reach.Asked);

                    foreach (var node in nodes)
                    {
                        shares.Expect(reach.From(node));
                    }

                    foreach (var node in nodes)
                    {
                        shares.Give(reach.From(node), 1);
                    }

                    Assert.Equal((2 * size) - 2, (int)shares.Of(reach.NumberOf(nodes[0])));
                    Assert.Equal(0, (int)shares.Of(reach.NumberOf(nodes[^1])));
                };
            },
            "the shares of ways that part and meet at every level");
}
