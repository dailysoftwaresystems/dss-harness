using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;
using static DssHarness.Tests.DeepFlow;

namespace DssHarness.Tests;

/// <summary>
/// The graph of a workflow's declaration: every step a node, the recovery's among them, and an edge from each step to
/// what it waits for - its dependencies, a group to each child, a child to what its groups wait for, a handler to its
/// source - walked in declaration order, the first cycle that closes reported as its path.
/// </summary>
public sealed class FlowGraphTests
{
    /// <summary>Whether the step declared at <paramref name="waiter"/> waits for the one at <paramref name="target"/> (<see cref="FlowGraph.WaitsOn"/>).</summary>
    private static bool Waits(WorkflowDefinition definition, string waiter, string target)
    {
        var tree = FlowScope.Of(definition);

        return FlowGraph.WaitsOn(tree, tree.FirstAt(waiter)!, tree.FirstAt(target)!);
    }

    /// <summary>Parses a definition, refusing a file that does not read: these tests are of the walk over one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The answers of <paramref name="definition"/> a route holds (<see cref="FlowCoordinator.RoutesIn"/>), each as the step's path and the route's, in the order of their text.</summary>
    private static List<string> HeldIn(WorkflowDefinition definition)
        => [.. FlowCoordinator.RoutesIn(definition).Select(held => $"{held.Key.Path} > {held.Value.Route.Path}").Order(StringComparer.Ordinal)];

    /// <summary>
    /// Each workflow init writes holds every reviewer of each use of the item pipeline to what its route takes, and no other
    /// step: the route comes straight after the review, and reads the item's classes and the newest closing record of the
    /// builder's work, which a repair of an arm may give anew beside the review. The README and the architecture say what a
    /// reviewer is held to there.
    /// </summary>
    [Fact]
    public void EachShippedReviewer_IsHeldToWhatItsRouteTakes_AndNoOtherStepIs()
    {
        string[] reviewers = ["closure", "comments", "correctness", "errors", "simplicity", "tests", "types"];

        IEnumerable<string> Each(params string[] pipelines)
            => pipelines.SelectMany(pipeline => reviewers.Select(reviewer => $"{pipeline}.fix.review.{reviewer} > {pipeline}.fix.route"));

        Assert.Equal(["implementation", "shard-tests"], WorkflowTemplates.ShippedWorkflows);
        Assert.Equal(Each("recover.remedies", "recover.small-mends", "rounds.items", "shard-ways.ways.items", "small.make"), HeldIn(WorkflowTemplates.ShippedDefinition("implementation")));
        Assert.Equal(Each("split.ways.items"), HeldIn(WorkflowTemplates.ShippedDefinition("shard-tests")));

        const string Shown = "held to what it was shown as it started, the same record its prompt is filled with";

        Assert.Contains(Shown, Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains(Shown, Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// An answer is held to a route only where the route comes straight after it and reads nothing that may be given anew
    /// between the two: nothing else waits for the reviewer or is raised by its ending, and the route waits for nothing the
    /// reviewer does not. So what a handler, a <c>then</c>, another step or the reviewer itself gives in between, and what no
    /// order says when - another item's step, a triage, a recovery, an update of the plan, the run's own values, what raised a
    /// step - leaves the answer to the route. Red where any one of these is held.
    /// </summary>
    [Theory]
    [InlineData("a reviewer alone, and a plan it was given", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'previous.route.record', dependsOn: [review, made]}
        """, "review > route")]
    [InlineData("a reviewer read through latest", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.latest.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a reviewer in a block read by its path", """
          - name: panel
            dependsOn: [plan]
            steps:
              - {name: review, type: reason, prompt: p.md, outputs: o.json}
          - {name: route, type: route-findings, in: made, findings: 'panel.review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [panel]}
        """, "")]
    [InlineData("a route that waits for another step", """
          - {name: closing, type: orient, dependsOn: [plan]}
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review, closing]}
        """, "")]
    [InlineData("a record a step after the reviewer gives, which the route does not wait for", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: late, type: reason, prompt: p.md, outputs: o.json, dependsOn: [review]}
          - {name: closing, type: orient, dependsOn: [review]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.classes', record: 'late.closure', dependsOn: [closing]}
        """, "")]
    [InlineData("a plan made anew after the reviewer, which the route does not wait for", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: replan, type: reason, resume: plan, prompt: p.md, outputs: o.json, dependsOn: [review]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a plan made anew by a handler of the reviewer", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: replan, type: reason, resume: plan, prompt: p.md, outputs: o.json, on: {step: review, outcome: success}}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a plan made anew beside the two, and after the route", """
          - {name: sweep, type: orient, dependsOn: [plan]}
          - {name: replan, type: reason, resume: plan, prompt: p.md, outputs: o.json, on: {step: sweep, outcome: failure}, then: sweep}
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
          - {name: after, type: reason, resume: plan, prompt: p.md, outputs: o.json, dependsOn: [route]}
        """, "review > route")]
    [InlineData("a record of the reviewer's own", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.classes', record: 'review.closure', dependsOn: [review]}
        """, "")]
    [InlineData("a reviewer that goes on with the plan", """
          - {name: review, type: reason, resume: plan, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a plan each work item makes anew", """
          - name: items
            dependsOn: [plan]
            forEach: 'plan.items'
            steps:
              - {name: replan, type: reason, resume: plan, prompt: p.md, outputs: o.json}
              - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [replan]}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a plan made anew in a block that is no work item's", """
          - name: items
            dependsOn: [plan]
            steps:
              - {name: replan, type: reason, resume: plan, prompt: p.md, outputs: o.json}
              - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [replan]}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
        """, "items.review > items.route")]
    [InlineData("the classes of a triage", """
          - {name: triage, type: reason, raised: preExisting, prompt: p.md, outputs: o.json}
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'triage.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a when that reads what raised the group", """
          - name: mend
            on: {step: plan, outcome: failure}
            steps:
              - {name: probe, type: orient}
              - {name: review, type: reason, prompt: p.md, outputs: o.json, on: {step: probe, outcome: failure}}
              - {name: route, type: route-findings, in: made, when: 'source.code == 20', findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("classes of what raised the group", """
          - name: mend
            on: {step: plan, outcome: failure}
            steps:
              - {name: review, type: reason, prompt: p.md, outputs: o.json}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'source.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a when that reads the group's visit", """
          - name: mend
            on: {step: plan, outcome: failure}
            steps:
              - {name: review, type: reason, prompt: p.md, outputs: o.json}
              - {name: route, type: route-findings, in: made, when: 'visit == 1', findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a loop that decides as the reviewer ends", """
          - name: rounds
            dependsOn: [plan]
            repeat: {until: review.clean, decideAfter: review, maxIterations: 2}
            steps:
              - {name: review, type: reason, prompt: p.md, outputs: o.json}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a loop that decides as the route ends", """
          - name: rounds
            dependsOn: [plan]
            repeat: {until: review.clean, decideAfter: route, maxIterations: 2}
            steps:
              - {name: review, type: reason, prompt: p.md, outputs: o.json}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "rounds.review > rounds.route")]
    [InlineData("a route its reviewer's own ending raises", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', on: {step: review, outcome: success}}
        """, "")]
    [InlineData("a route that runs as the session ends", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', always: true, classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a member of a review with a route of its own inside it", """
          - name: review
            dependsOn: [plan]
            gather: [findings]
            steps:
              - {name: security, type: reason, prompt: p.md, outputs: o.json}
              - {name: inner, type: route-findings, in: made, findings: 'security.findings', classes: 'plan.classes', record: 'item.record', dependsOn: [security]}
              - {name: style, type: reason, prompt: p.md, outputs: o.json}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'made.classes', record: 'item.record', dependsOn: [review]}
        """, "review.security > review.inner, review.style > route")]
    [InlineData("a member of a review a step inside it goes back to", """
          - name: review
            dependsOn: [plan]
            gather: [findings]
            steps:
              - {name: security, type: reason, prompt: p.md, outputs: o.json}
              - {name: again, type: orient, on: {step: security, outcome: success}, then: security}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "")]
    [InlineData("a member of a review a handler of another goes back to", """
          - name: review
            dependsOn: [plan]
            gather: [findings]
            steps:
              - {name: security, type: reason, prompt: p.md, outputs: o.json}
              - {name: style, type: reason, prompt: p.md, outputs: o.json}
              - {name: probe, type: orient}
              - {name: put-right, type: orient, on: {step: probe, outcome: failure}, then: security}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
        """, "review.style > route")]
    [InlineData("a review a handler beside it goes back to, the group around it", """
          - name: work
            dependsOn: [plan]
            steps:
              - {name: review, type: reason, prompt: p.md, outputs: o.json}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
          - {name: sweep, type: orient, dependsOn: [plan]}
          - {name: put-right, type: orient, on: {step: sweep, outcome: failure}, then: work}
        """, "")]
    [InlineData("a plan the recovery makes anew", """
          - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
          - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review]}
        recover:
          onSuccess: failed-step
          onFailure: pause
          maxVisits: 5
          steps:
            - {name: rethink, type: reason, resume: plan, prompt: p.md, outputs: o.json}
        """, "")]
    public void AnAnswerIsHeldToTheRouteStraightAfterIt_WhereNothingBetweenThemIsGivenAnew_AndIsTheRoutesElsewhere(string shape, string steps, string held)
    {
        var definition = Parse($"""
            name: flow
            steps:
              - name: made
                type: create-agent
                agent: worker.md
              - name: plan
                type: reason
                prompt: p.md
                outputs: o.json
                dependsOn: [made]
            {steps}
            """);

        Assert.True(string.Equals(held, string.Join(", ", HeldIn(definition)), StringComparison.Ordinal), $"{shape}: {string.Join(", ", HeldIn(definition))}");
    }

    /// <summary>
    /// A plan an update of the plan makes anew, whenever it comes, leaves an answer to the route that reads its classes: the
    /// step that plans the update, and all of its group. Red where the update's step is taken for one that runs beside.
    /// </summary>
    [Fact]
    public void APlanAnUpdateMakesAnew_LeavesTheAnswerToTheRoute()
    {
        var definition = Parse("""
            name: flow
            steps:
              - {name: made, type: create-agent, agent: worker.md}
              - name: planning
                dependsOn: [made]
                steps:
                  - {name: plan, type: reason, prompt: p.md, outputs: o.json}
                  - {name: replan, type: reason, resume: plan, prompt: p.md, outputs: o.json, dependsOn: [plan]}
              - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [planning]}
              - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'planning.plan.latest.classes', record: 'item.record', dependsOn: [review]}
            """);

        Assert.Equal(["review > route"], HeldIn(definition));
        Assert.Empty(HeldIn(definition with { Amend = new FlowAmend("request", null, null, "planning.replan", null, "plan.scope", "review", "review", "review", null) }));
    }

    /// <summary>
    /// A reviewer an update of the plan sends the run back to, once it is planned, is left to the route, for nothing may read
    /// its first answer; one the update goes past is held. Red where <c>amend</c>'s <c>then</c> is taken for no way back.
    /// </summary>
    [Theory]
    [InlineData("review", false)]
    [InlineData("route", true)]
    public void AReviewerAnUpdateGoesBackTo_IsLeftToTheRoute(string then, bool held)
    {
        var definition = Parse("""
            name: flow
            steps:
              - {name: made, type: create-agent, agent: worker.md}
              - name: planning
                dependsOn: [made]
                steps:
                  - {name: plan, type: reason, prompt: p.md, outputs: o.json}
                  - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}
                  - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
            """) with { Amend = new FlowAmend("request", null, null, "planning.plan", then, "plan.scope", "made", "made", "made", null) };

        Assert.Equal(held ? ["planning.review > planning.route"] : [], HeldIn(definition));
    }

    /// <summary>
    /// What a person may give anew while a run works leaves an answer to the route that reads it: the answer of a pause, where
    /// <c>amend</c> lets one be changed, and the run's own input that holds the request; another input, and one of a used
    /// workflow, which its use filled as it opened, stand. Red where a pause or that input is taken for what stands.
    /// </summary>
    [Theory]
    [InlineData("go.answer == 'continue'", null, true)]
    [InlineData("go.answer == 'continue'", 5, false)]
    [InlineData("input.request == ''", null, false)]
    [InlineData("input.mode == ''", 5, true)]
    public void WhatAPersonMayGiveAnew_LeavesTheAnswerToTheRoute(string when, int? changedAnswerMinutes, bool held)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - {name: made, type: create-agent, agent: worker.md}
              - {name: replan, type: reason, prompt: p.md, outputs: o.json, dependsOn: [made]}
              - name: work
                dependsOn: [made]
                steps:
                  - {name: go, type: pause, question: 'Review it?', options: [continue, skip]}
                  - {name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [go]}
                  - {name: route, type: route-findings, in: made, when: "{{when}}", findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
            """);

        Assert.Equal(["work.review > work.route"], HeldIn(definition));

        // The step that plans the update stands in a group of its own, so nothing but what a person gives is asked of here.
        var planned = definition with
        {
            Steps = [.. definition.Steps.Select(step => step.Name == "replan" ? new WorkflowStep { Name = "planning", Steps = [step with { DependsOn = [] }] } : step)],
            Amend = new FlowAmend("request", changedAnswerMinutes, null, "planning.replan", null, "replan.scope", "work.review", "work.review", "work.review", null),
        };

        Assert.Equal(held ? ["work.review > work.route"] : [], HeldIn(planned));
    }

    /// <summary>
    /// A group that uses a workflow which declares an output of the name it gathers yields that output, so its reviewers are
    /// left to the route; one that declares another is gathered from. Red where what is gathered is taken for what is read.
    /// </summary>
    [Theory]
    [InlineData("findings", false)]
    [InlineData("summary", true)]
    public void AnOutputAUsedWorkflowDeclares_StandsInPlaceOfWhatItsGroupGathers(string output, bool held)
    {
        var definition = WorkflowResolver.Resolve(
            Parse("""
                name: flow
                steps:
                  - {name: made, type: create-agent, agent: worker.md}
                  - {name: review, use: ./reviews/reviews.yml, gather: [findings], dependsOn: [made]}
                  - {name: route, type: route-findings, in: made, findings: 'review.findings', classes: 'item.classes', record: 'item.record', dependsOn: [review]}
                """),
            "flow",
            path => path == "flow/reviews/reviews.yml"
                ? $$"""
                    name: reviews
                    description: The reviews.
                    outputs:
                      - {name: {{output}}, description: What they found., from: 'security.findings'}
                    steps:
                      - {name: security, type: reason, prompt: p.md, outputs: o.json}
                    """
                : null).Definition;

        Assert.Equal(held ? ["review.security > route"] : [], HeldIn(definition));
    }

    /// <summary>
    /// What each route holds is found in work linear in the definition: where the routes and the steps that go on with the one
    /// work they all read grow together, and where the lists one route's findings may take and the works its classes may come
    /// from do, and however deep the groups they gather nest. Red where a route goes over the steps of a work it reads, or of
    /// the group it gathers, or a path of its findings over what its other keys read.
    /// </summary>
    [Theory]
    [InlineData("routes that read one work, and the steps that go on with it")]
    [InlineData("lists of one route's findings, and works its classes come from")]
    [InlineData("groups in one another, each with its route")]
    public void WhatEachRouteHolds_IsFoundInWorkLinearInTheDefinition(string shape)
    {
        var many = !shape.StartsWith("lists", StringComparison.Ordinal);

        WorkflowDefinition Of(int count)
        {
            string Each(Func<int, string> each, string between = "\n") => string.Join(between, Enumerable.Range(1, count).Select(each));
            string Before(int at) => at == 1 ? "plan" : $"work-{at - 1:D3}";

            var works = Each(at => $"  - {{name: work-{at:D3}, type: reason, resume: {Before(at)}, prompt: p.md, outputs: o.json, dependsOn: [{Before(at)}]}}");
            string Nested(int at) => $"{{name: group-{at:D3}, gather: [findings], steps: [{{name: review-{at:D3}, type: reason, prompt: p.md, outputs: o.json}}{(at == count ? string.Empty : $", {Nested(at + 1)}")}]}}, {{name: route-{at:D3}, type: route-findings, in: made, findings: 'group-{at:D3}.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [group-{at:D3}]}}";

            var reviews = shape.StartsWith("groups", StringComparison.Ordinal) ? $"  - {{name: outer, steps: [{Nested(1)}]}}"
                : many
                ? Each(at => $"  - {{name: review-{at:D3}, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}}\n  - {{name: route-{at:D3}, type: route-findings, in: made, findings: 'review-{at:D3}.findings', classes: 'plan.latest.classes', record: 'item.record', dependsOn: [review-{at:D3}]}}")
                : $"  - {{name: review, type: reason, prompt: p.md, outputs: o.json, dependsOn: [plan]}}\n  - {{name: route, type: route-findings, in: made, findings: '{Each(at => $"review.list-{at:D3}", " ?? ")}', classes: '{Each(at => $"work-{at:D3}.latest.classes", " ?? ")}', record: 'item.record', dependsOn: [review]}}";

            return Parse("""
                name: flow
                steps:
                  - {name: made, type: create-agent, agent: worker.md}
                  - {name: plan, type: reason, prompt: p.md, outputs: o.json, dependsOn: [made]}

                """ + works + "\n" + reviews);
        }

        // Each is held, so every step is gone over; and what is made once, whichever call needs it first, is no work of the
        // first size counted.
        Assert.Equal(many ? 3 : 1, HeldIn(Of(3)).Count);

        LinearWork.Holds(
            count =>
            {
                var definition = Of(count);

                _ = FlowScope.Of(definition);

                return () => _ = FlowCoordinator.RoutesIn(definition);
            },
            10,
            shape);
    }

    /// <summary>
    /// The steps that go on with a work, at any remove, are found in work linear in them, however long a chain of them is. Red
    /// where each step's own chain is walked for it.
    /// </summary>
    [Fact]
    public void TheStepsThatGoOnWithAWork_AreFoundInWorkLinearInThem()
    {
        static FlowScope.Tree Chain(int count) => FlowScope.Of(Parse("""
            name: flow
            steps:
              - {name: work-000, type: reason, prompt: p.md, outputs: o.json}

            """ + string.Join("\n", Enumerable.Range(1, count).Select(at => $"  - {{name: work-{at:D3}, type: reason, resume: work-{at - 1:D3}, prompt: p.md, outputs: o.json}}"))));

        static IReadOnlyList<FlowScope.Placed> GoingOn(FlowScope.Tree tree) => ResumeChain.GoingOnWith(tree, tree.FirstAt("work-000")!);

        Assert.Equal(["work-001", "work-002", "work-003"], GoingOn(Chain(3)).Select(step => step.Name));

        LinearWork.Holds(
            count =>
            {
                var tree = Chain(count);

                return () => _ = GoingOn(tree);
            },
            10);
    }

    /// <summary>
    /// A step waits for another where an edge leads there: its own dependencies, followed as far as they go; those of a
    /// group around it, not counting that group's own members; a handler's source; and the members of a group it waits
    /// for. A step declared beside it, before it, with nothing between, it does not wait for.
    /// </summary>
    [Fact]
    public void AStepWaits_WhereAnEdgeLeadsToTheOther()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: orient
              - name: beside
                type: orient
              - name: next
                type: orient
                dependsOn: [make]
              - name: after
                type: orient
                dependsOn: [next]
              - name: around
                dependsOn: [make]
                steps:
                  - name: first
                    type: orient
                  - name: inner
                    type: orient
              - name: group
                steps:
                  - name: child
                    type: orient
              - name: past
                type: orient
                dependsOn: [group]
              - name: mend
                on:
                  step: beside
                  outcome: failure
                steps:
                  - name: fix
                    type: orient
                  - name: inner
                    steps:
                      - name: deep
                        type: orient
            """);

        Assert.True(Waits(definition, "next", "make"));
        Assert.True(Waits(definition, "after", "make"), "through the step it depends on");
        Assert.True(Waits(definition, "around.inner", "make"), "through the group around it");
        Assert.False(Waits(definition, "around.inner", "around.first"), "a group's own member is no wait of its siblings");
        Assert.True(Waits(definition, "past", "group.child"), "through the group it waits for");
        Assert.True(Waits(definition, "mend.fix", "beside"), "through the handler's source");
        Assert.True(Waits(definition, "mend.inner.deep", "beside"), "through every group around it");
        Assert.False(Waits(definition, "beside", "make"));
        Assert.False(Waits(definition, "make", "next"));
    }

    /// <summary>A flow whose edges run one way has no cycle, however deep its groups.</summary>
    [Fact]
    public void AFlowThatRunsOneWay_HasNoCycle()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: build
                type: orient
                dependsOn: [plan]
              - name: review
                steps:
                  - name: audit
                    type: orient
                  - name: verify
                    type: orient
                    dependsOn: [audit]
              - name: fold
                type: orient
                dependsOn: [review]
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>A cycle through dependencies is reported as the path that closes it, in walk order, first-found first.</summary>
    [Fact]
    public void ADependencyCycle_IsReportedAsItsPath()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: a
                type: orient
                dependsOn: [c]
              - name: b
                type: orient
                dependsOn: [a]
              - name: c
                type: orient
                dependsOn: [b]
            """);

        Assert.Equal(["a", "c", "b", "a"], FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// A handler waits for its source's ending, as a dependent waits for what it depends on, so its edge runs from the
    /// handler to the source: a source that depends on its own handler - which a step may, to wait for it - waits for
    /// an ending that waits for it, and the deadlock is found.
    /// </summary>
    [Fact]
    public void AHandlerWaitsForItsSource_ASourceThatDependsOnItsHandlerIsACycle()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: fix
                type: orient
                on:
                  step: build
                  outcome: failure
              - name: build
                type: orient
                dependsOn: [fix]
            """);

        Assert.Equal(["fix", "build", "fix"], FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// A handler that also depends on its source waits for it twice over - the validator refuses the dependency, not
    /// a cycle - so both edges run the one way and close none.
    /// </summary>
    [Fact]
    public void AHandlerThatAlsoDependsOnItsSource_IsNoCycle()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: check
                type: orient
              - name: hold
                type: orient
                dependsOn: [check]
                on:
                  step: check
                  outcome: failure
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// A child inherits its group's dependencies as they were found where the group declared them: a member that shares
    /// the dependency's name - a shadowing the validator refuses - is not what the child waits for, so no cycle is drawn
    /// through it.
    /// </summary>
    [Fact]
    public void AnInheritedDependency_IsFoundWhereItsGroupDeclaredIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: x
                type: orient
              - name: gate
                dependsOn: [x]
                steps:
                  - name: c
                    type: orient
                  - name: x
                    type: orient
                    dependsOn: [c]
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// A dependency and a handler's source name a sibling and nothing else: a name of another scope draws no edge,
    /// as <see cref="FlowScope.Tree.SiblingOf"/> finds none - the validator owns that refusal.
    /// </summary>
    [Fact]
    public void ANameOfAnotherScope_IsNoEdge_AndNoCycle()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: orient
                dependsOn: [gate.inner]
              - name: s
                type: orient
                dependsOn: [gate]
              - name: gate
                steps:
                  - name: inner
                    type: orient
                  - name: h
                    type: orient
                    on:
                      step: s
                      outcome: failure
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// The recovery's steps are walked as the flow's are, in a scope of their own: a cycle among them is found, each
    /// node named under <c>recover</c>.
    /// </summary>
    [Fact]
    public void TheRecoverysSteps_AreWalked()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
                onFailure: recover
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: fix
                  type: orient
                  on:
                    step: build
                    outcome: failure
                - name: build
                  type: orient
                  dependsOn: [fix]
            """);

        Assert.Equal(["recover.fix", "recover.build", "recover.fix"], FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// A step that names itself - in its dependsOn or its on - draws no edge: the validator says that defect once, in
    /// its own words, and the walk does not say it again as a cycle; a group's self-dependency is no edge of its
    /// children either.
    /// </summary>
    [Fact]
    public void AStepThatNamesItself_IsNoEdge()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: release
                type: orient
                dependsOn: [release]
              - name: self
                type: orient
                on:
                  step: self
                  outcome: failure
              - name: gate
                dependsOn: [gate]
                steps:
                  - name: inner
                    type: orient
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// A <c>then</c> is the one back edge the engine allows and is no edge of this walk: a handler that returns to
    /// an earlier step through <c>then</c> alone is no cycle, whatever its <c>maxVisits</c> bounds.
    /// </summary>
    [Fact]
    public void AThenIsNoEdge_AHandlerThatReturnsThroughItAlone_IsNoCycle()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: mend
                type: orient
                on:
                  step: plan
                  outcome: failure
                then: plan
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>A dependency that names nothing the flow declares is no edge here: the validator owns that refusal.</summary>
    [Fact]
    public void ADependencyThatNamesNothing_IsNoEdge_AndNoCycle()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: alone
                type: orient
                dependsOn: [nobody]
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// Where siblings share a name - a duplicate the validator refuses, not the reader - the walk still answers:
    /// the steps share one node, and no exception is raised into the validator's path.
    /// </summary>
    [Fact]
    public void WhereSiblingsShareAName_TheWalkStillAnswers()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: twin
                type: orient
                dependsOn: [other]
              - name: other
                type: orient
              - name: twin
                type: orient
                dependsOn: [other]
            """);

        Assert.Null(FlowGraph.FindCycle(definition));
    }

    /// <summary>
    /// In a definition refused for two groups of one name, a step the later alone holds waits, and is waited for, by its
    /// path, as 0.7.2 read it: the handler waits for the step that raises it, which the earlier group holds, and what
    /// waits for the group waits for the handler. Red where a path is looked for among the earlier group's steps alone
    /// (FlowScope.Tree.FirstAt).
    /// </summary>
    [Fact]
    public void AStepALaterGroupOfANameAloneHolds_Waits_AndIsWaitedFor_ByItsPath()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: group
                steps:
                  - name: first
                    type: orient
              - name: group
                steps:
                  - name: later
                    type: orient
                    on:
                      step: first
                      outcome: failure
              - name: after
                type: orient
                dependsOn: [group]
            """);

        Assert.True(Waits(definition, "group.later", "group.first"));
        Assert.True(Waits(definition, "after", "group.later"));
        Assert.False(Waits(definition, "group.first", "group.later"));
    }

    /// <summary>
    /// The direct dependents of a step are its siblings whose own <c>dependsOn</c> names it, each once though it names it
    /// twice, in the order they are declared: a handler that names it among them, and one that its ending alone raises not;
    /// a group that names it, and no member of that group; none of a step of its name in another scope; and itself never.
    /// A step of the recovery has those of the recovery.
    /// </summary>
    [Fact]
    public void AStepsDirectDependents_AreTheSiblingsWhoseOwnDependsOnNamesIt_InTheOrderDeclared()
    {
        var tree = FlowScope.Of(Parse("""
            name: flow
            steps:
              - name: group
                dependsOn: [make, make]
                steps:
                  - name: make
                    type: orient
                  - name: child
                    type: orient
                    dependsOn: [make]
              - name: make
                type: orient
                dependsOn: [make]
              - name: raised
                type: orient
                on:
                  step: make
                  outcome: failure
              - name: both
                type: orient
                dependsOn: [make]
                on:
                  step: make
                  outcome: failure
              - name: last
                type: orient
                dependsOn: [group, make]
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: make
                  type: orient
                - name: build
                  type: orient
                  dependsOn: [make]
            """));

        Assert.Equal(
            [
                ("group", "last"),
                ("group.make", "group.child"),
                ("group.child", ""),
                ("make", "group, both, last"),
                ("raised", ""),
                ("both", ""),
                ("last", ""),
                ("recover", ""),
                ("recover.make", "recover.build"),
                ("recover.build", ""),
            ],
            tree.All.Select(placed => (placed.Path, string.Join(", ", FlowGraph.DependentsOf(tree, placed).Select(dependent => dependent.Path)))));
    }

    /// <summary>
    /// The direct dependents of every step are found by reading what each depends on once: a step 10, 1,000 and 100,000
    /// others depend on, and one that depends on all of those, every step asked of, answers in work linear in the steps.
    /// Red where the steps are looked through for those that name each.
    /// </summary>
    /// <param name="steps">How many steps stand between the two, at the first of the sizes counted.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(1000)]
    [InlineData(100000)]
    public void TheDependentsOfEveryStep_AreFoundOnce_InWorkLinearInTheSteps(int steps)
        => LinearWork.Holds(
            size =>
            {
                string[] between = [.. Enumerable.Range(1, size).Select(at => Name("s", at))];
                var tree = FlowScope.Of(Read(List(
                [
                    Step("first", "orient"),
                    .. between.Select(name => Step(name, "orient", ("dependsOn", List(Text("first"))))),
                    Step("last", "orient", ("dependsOn", List([.. between.Select(Text)]))),
                ])));

                return () =>
                {
                    Assert.Equal(size, Work.Each(FlowGraph.DependentsOf(tree, tree.Top[0])).Count());
                    Assert.All(tree.Top.Skip(1).SkipLast(1), placed => Assert.Equal("last", Assert.Single(Work.Each(FlowGraph.DependentsOf(tree, placed))).Name));
                };
            },
            steps,
            "the dependents of every step");

    /// <summary>
    /// Whether one step waits for another is one look, whichever two are asked of: a chain of 10, 1,000 and 100,000 steps,
    /// each waiting for the one before it, the last asked whether it waits for each of them and each whether it waits for
    /// the first, answers in work linear in the chain. Red where the graph is walked again for each pair
    /// (FlowGraph.WaitedFor).
    /// </summary>
    [Fact]
    public void EveryTwoStepsOfAChain_AreAskedOf_InWorkLinearInTheChain()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Read(List(
                [
                    .. Enumerable.Range(1, size).Select(at => at == 1
                        ? Step(Name("s", at), "orient")
                        : Step(Name("s", at), "orient", ("dependsOn", List(Text(Name("s", at - 1)))))),
                ]));

                return () =>
                {
                    var tree = FlowScope.Of(definition);

                    for (var at = 1; at <= size; at++)
                    {
                        Assert.Equal(at < size, FlowGraph.WaitsOn(tree, tree.Top[^1], tree.Top[at - 1]));
                        Assert.Equal(at > 1, FlowGraph.WaitsOn(tree, tree.Top[at - 1], tree.Top[0]));
                    }
                };
            },
            "every two steps of a chain");

    /// <summary>
    /// What the groups around a step wait for is found once for every step inside them, however deep: a handler group
    /// raised by <c>beside</c>'s failure, nesting 10, 1,000 and 100,000 deep with a step at every level, each step asked
    /// whether it waits for <c>beside</c> - which it does through the handler around it alone (FlowGraph.WaitedFor). Red
    /// where each step's groups are walked out to the top again, rather than read where an earlier step's walk answered them.
    /// </summary>
    [Fact]
    public void WhatAHandlerAroundEveryDepthWaitsFor_IsFoundOnce_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var tree = FlowScope.Of(Read(List(
                    Step("beside", "orient"),
                    Map(
                        ("name", Text("mend")),
                        ("on", Map(("step", Text("beside")), ("outcome", Text("failure")))),
                        ("steps", Nest(
                            size,
                            (level, inner) => [Step(Name("s", level), "orient"), Map(("name", Text(Name("g", level))), ("steps", inner))],
                            Step("leaf", "orient")))))));
                var steps = tree.Declared.Where(placed => placed.Step.IsGroup is false && placed.Name != "beside").ToList();

                return () =>
                {
                    var waited = FlowGraph.WaitedFor(tree, [tree.Top[0]]);

                    foreach (var step in steps)
                    {
                        Assert.True(waited.By(step).Any, step.Name);
                    }
                };
            },
            "what a handler around every depth waits for");
}
