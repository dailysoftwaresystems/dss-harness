using DssHarness.Core.Orchestration.Flow;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Tests;

/// <summary>
/// Where the names of a workflow's steps live: a name is looked up among siblings and then the scopes around it,
/// <c>dependsOn</c> and <c>on.step</c> name a sibling and nothing else, a read is made from the reader's own scope and
/// goes down into a group's members unless a <c>forEach</c> holds them, a group's loop reads its own members, the
/// recovery's steps see each other and then the flow's top level, no inner step shadows a name it can see, a step's
/// name is spelt one way, and the reserved names are one list a step may take none of.
/// </summary>
public sealed class FlowScopeTests
{
    /// <summary>Every shadowing the definition's tree finds, as the paths of the step and of the one it hides.</summary>
    private static IReadOnlyList<(string, string)> Shadowings(WorkflowDefinition definition)
        => [.. FlowScope.Of(definition).Shadowings().Select(found => (found.Step.Path, found.Shadowed.Path))];

    /// <summary>
    /// A flow <paramref name="depth"/> groups deep, made in a loop so at any depth: at each level a step w and its level,
    /// then the group g and its level, which depends on it and holds the next level - the deepest holding one step, leaf -
    /// so each group's members inherit the waits of every group around them. Each name is as long as every other
    /// (<see cref="DeepFlow.Name"/>), so a path grows by as much at every level.
    /// </summary>
    /// <param name="depth">How many groups deep the leaf stands.</param>
    internal static WorkflowDefinition Chain(int depth)
    {
        var steps = new YamlSequenceNode(Step("leaf"));

        for (var level = depth; level > 0; level--)
        {
            var group = new YamlMappingNode(
                new YamlScalarNode("name"),
                new YamlScalarNode(DeepFlow.Name("g", level)),
                new YamlScalarNode("dependsOn"),
                new YamlSequenceNode(new YamlScalarNode(DeepFlow.Name("w", level))),
                new YamlScalarNode("steps"),
                steps);

            steps = new YamlSequenceNode(Step(DeepFlow.Name("w", level)), group);
        }

        return WorkflowFileParser.Read("workflows/flow/flow.yml", new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode("flow"), new YamlScalarNode("steps"), steps));

        static YamlMappingNode Step(string name)
            => new(new YamlScalarNode("name"), new YamlScalarNode(name), new YamlScalarNode("type"), new YamlScalarNode("orient"));
    }

    /// <summary>
    /// A definition's tree is placed and looked up through in work linear in its depth, and a step's path - as long as it
    /// is deep - is made only where it is asked for: a flow whose every group depends on a step beside it (<see cref="Chain"/>)
    /// is placed, its shadowings found, its graph searched for a cycle - one step for each place and each edge - the first
    /// level's step looked up by bare name from the deepest group and at its path, and the deepest step's path made once.
    /// Red where a place makes its path as it is placed, a shadowing is looked for through every scope around a step, or a
    /// member waits by an edge of its own for each group around it (FlowScope.Tree, FlowGraph).
    /// </summary>
    [Fact]
    public void ATreeAnyDepth_IsPlacedAndLookedUp_InWorkAndTextLinearInItsDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Chain(size);
                var path = $"{string.Join('.', Enumerable.Range(1, size).Select(level => DeepFlow.Name("g", level)))}.leaf";

                return () =>
                {
                    var tree = FlowScope.Of(definition);
                    var deepest = tree.All[^1];

                    Assert.Empty(tree.Shadowings());
                    Assert.Null(FlowGraph.FindCycle(definition));
                    Assert.Same(tree.Top[0], tree.Resolve(DeepFlow.Name("w", 1), deepest.Parent));
                    Assert.Same(deepest, tree.At(path));
                    Assert.Equal(path, deepest.Path);
                };
            },
            "a definition's tree placed and looked up");

    /// <summary>
    /// As many names as there are levels, a different one read at each, are each found in one look: a flow nesting 10, 1,000
    /// and 100,000 deep beside as many reason steps, each level reading one of them by name - as any step, and as the step a
    /// resume names - and asking which group around it a redirect there leaves, answers in work linear in the depth. Red
    /// where each name is looked for out to the top from where it is read, or what it finds is kept for every path the
    /// look passed (FlowScope.Tree.Names).
    /// </summary>
    [Fact]
    public void ANameOfItsOwnReadAtEveryDepth_IsFound_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var tree = FlowScope.Of(DeepFlow.Read(DeepFlow.List(
                [
                    .. Enumerable.Range(1, size).Select(at => DeepFlow.Step(
                        DeepFlow.Name("x", at),
                        "reason",
                        ("agent", DeepFlow.Text("planner")),
                        ("prompt", DeepFlow.Text("prompts/plan.md")),
                        ("outputs", DeepFlow.Text("schemas/plan.json")))),
                    .. DeepFlow.Nest(
                        size,
                        (level, inner) => [DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner))],
                        DeepFlow.Step("leaf", "orient")),
                ])));
                var groups = tree.Declared.Where(placed => placed.Step.IsGroup).ToList();

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        var name = DeepFlow.Name("x", at + 1);

                        Assert.Same(tree.Top[at], tree.Resolve(name, groups[at]));
                        Assert.Same(tree.Top[at], tree.ReasonStepNamed(name, groups[at]));
                        Assert.Same(groups[0], tree.Holder(name, groups[at]));
                    }
                };
            },
            "a name of its own read at every depth");

    /// <summary>
    /// The steps of a name inside a group are found among those of the name: a group holding a group of 10, 1,000 and
    /// 100,000 steps, each asked for by its name, answers each in work linear in them. Red where every step inside the group
    /// is looked at for each name (FlowScope.Tree.Inside).
    /// </summary>
    [Fact]
    public void EachStepOfAWideGroupLookedForInsideIt_IsFound_InWorkLinearInTheSteps()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var tree = FlowScope.Of(DeepFlow.Read(DeepFlow.List(DeepFlow.Map(
                    ("name", DeepFlow.Text("outer")),
                    ("steps", DeepFlow.List(DeepFlow.Map(
                        ("name", DeepFlow.Text("inner")),
                        ("steps", DeepFlow.List([.. Enumerable.Range(1, size).Select(at => DeepFlow.Step(DeepFlow.Name("x", at), "orient"))])))))))));

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        Assert.Same(tree.Top[0].Members[0].Members[at], Assert.Single(tree.Inside(DeepFlow.Name("x", at + 1), tree.Top[0])));
                    }
                };
            },
            "each step of a wide group looked for inside it");

    /// <summary>
    /// The files a definition names are found in work and text linear in its depth: each step's path is made only where a
    /// problem about one of its files says it - for a flow whose steps name none, and for one whose steps name files
    /// (<see cref="TheFilesStepsNameAtEveryDepth_AreFound_WithNoPathMade"/>), never (WorkflowFiles.AllUnder,
    /// WorkflowFiles.OfStep). Red where a step's words are made for every step.
    /// </summary>
    [Fact]
    public void TheFilesOfADefinitionAnyDepth_AreFound_InWorkAndTextLinearInItsDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Chain(size);

                return () => Assert.Empty(DssHarness.Core.Orchestration.Flow.WorkflowFiles.AllUnder(definition, _ => null).Files);
            },
            "a definition's files found");

    /// <summary>
    /// The files steps name at every depth are found with no step's path made: a flow nesting 10, 1,000 and 100,000 deep
    /// whose every level holds a reason step naming its agent, its prompt and its schema lists each file once, in the order
    /// named, in work and text linear in the depth. Red where what names a file is made with the file rather than where a
    /// problem says it (WorkflowFiles.Named, WorkflowFiles.OfStep).
    /// </summary>
    [Fact]
    public void TheFilesStepsNameAtEveryDepth_AreFound_WithNoPathMade()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) =>
                    [
                        DeepFlow.Step(
                            DeepFlow.Name("r", level),
                            "reason",
                            ("agent", DeepFlow.Text("implementer")),
                            ("prompt", DeepFlow.Text("prompts/implement.md")),
                            ("outputs", DeepFlow.Text("schemas/implement.json"))),
                        DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner)),
                    ],
                    DeepFlow.Step("leaf", "orient")));

                return () => Assert.Equal(
                    [$"{DssHarness.Core.Repository.HarnessLayout.WorkflowAgentsDirectoryName}/implementer.md", "prompts/implement.md", "schemas/implement.json"],
                    DssHarness.Core.Orchestration.Flow.WorkflowFiles.AllUnder(definition, _ => null).Files);
            },
            "the files steps name at every depth");

    /// <summary>
    /// The files uses fill at every depth are found with no use's path made: a flow nesting 10, 1,000 and 100,000 deep, whose
    /// every level holds a use of one workflow filling its file input, lists the used workflow's file and the filled one
    /// once, after the advisor's, in work and text linear in the depth. Red where the words of a file a use fills are made
    /// with the file (WorkflowFiles.OfUse).
    /// </summary>
    [Fact]
    public void TheFilesUsesFillAtEveryDepth_AreFound_WithNoPathMade()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                const string Part = "name: part\ninputs:\n  - name: guide\n    kind: file\nsteps:\n  - name: work\n    type: orient\n";
                var (definition, problems) = WorkflowResolver.Resolve(
                    TestAdvice.Named(DeepFlow.Read(DeepFlow.Nest(
                        size,
                        (level, inner) =>
                        [
                            DeepFlow.Map(
                                ("name", DeepFlow.Text(DeepFlow.Name("u", level))),
                                ("use", DeepFlow.Text("./part/part.yml")),
                                ("with", DeepFlow.Map(("guide", DeepFlow.Text("docs/guide.md"))))),
                            DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner)),
                        ],
                        DeepFlow.Step("leaf", "orient")))),
                    "flow",
                    path => path == "flow/part/part.yml" ? Part : null);

                Assert.Empty(problems);

                return () => Assert.Equal(
                    [$"{DssHarness.Core.Repository.HarnessLayout.WorkflowAgentsDirectoryName}/advisor.md", "prompts/recommend.md", "part/part.yml", "part/docs/guide.md"],
                    DssHarness.Core.Orchestration.Flow.WorkflowFiles.AllUnder(definition, _ => null).Files);
            },
            "the files uses fill at every depth");

    /// <summary>
    /// The uses whose workflow sits beyond a definition's directory are found at every depth with no use's path made: a
    /// flow nesting 10, 1,000 and 100,000 deep, whose every level holds a use of a remote workflow no resolution fetched,
    /// lists each at its place, the deepest last, in work and text linear in the depth. Red where a use's path is made as it
    /// is found rather than where a refusal says it (WorkflowFiles.Beyond).
    /// </summary>
    [Fact]
    public void TheUsesBeyondTheDirectoryAtEveryDepth_AreFound_WithNoPathMade()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                const string Remote = "acme/flows/review/review.yml@v1";
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) =>
                    [
                        DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("u", level))), ("use", DeepFlow.Text(Remote))),
                        DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner)),
                    ],
                    DeepFlow.Step("leaf", "orient")));

                return () =>
                {
                    var beyond = DssHarness.Core.Orchestration.Flow.WorkflowFiles.AllUnder(definition, _ => null).Beyond;

                    Assert.Equal((size, DeepFlow.Name("u", size), Remote, true), (beyond.Count, beyond[^1].Step.Name, beyond[^1].Source, beyond[^1].Remote));
                };
            },
            "the uses beyond the directory at every depth");

    /// <summary>Parses a definition, refusing a file that does not read: these tests are of the rules over one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>
    /// A bare name is looked up among siblings, then the scopes around it, the nearest scope's holding; a group's member
    /// is invisible outside the group by bare name.
    /// </summary>
    [Fact]
    public void ABareNameIsLookedUpAmongSiblings_ThenTheScopesAroundIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: top
                type: orient
              - name: gate
                steps:
                  - name: inner
                    type: orient
                  - name: beside
                    type: orient
            """);
        var tree = FlowScope.Of(definition);

        Assert.Equal("top", tree.Resolve("top", tree.At("gate"))?.Path);
        Assert.Equal("gate.beside", tree.Resolve("beside", tree.At("gate"))?.Path);
        Assert.Null(tree.Resolve("beside", null));
    }

    /// <summary><c>dependsOn</c> and <c>on.step</c> name a sibling and are looked for nowhere else: a name of an outer scope is not found.</summary>
    [Fact]
    public void ASiblingOnlyNameIsNotLookedForAroundIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: top
                type: orient
              - name: gate
                steps:
                  - name: inner
                    type: orient
            """);
        var tree = FlowScope.Of(definition);

        Assert.Null(tree.SiblingOf("top", tree.At("gate")));
        Assert.Equal("top", tree.SiblingOf("top", null)?.Path);
        Assert.Equal("gate.inner", tree.SiblingOf("inner", tree.At("gate"))?.Path);
    }

    /// <summary>
    /// A read goes down into a group's members while its names name one - a block's member is the member, the names
    /// after it the member's output - but a <c>forEach</c>'s member read from outside it is nothing, at any depth of
    /// the path: it would be one of many, and nothing says which. From inside the <c>forEach</c>, it is the reader's
    /// own item's.
    /// </summary>
    [Fact]
    public void AReadGoesDownIntoAGroupsMembers_ButNotIntoAForEachFromOutsideIt()
    {
        var block = Parse("""
            name: flow
            steps:
              - name: gate
                steps:
                  - name: inner
                    type: orient
            """);

        var member = FlowScope.Of(block).Read(["gate", "inner", "ok"], null, out var blockWhy);

        Assert.NotNull(member);
        Assert.Equal("gate.inner", member.Value.Step.Path);
        Assert.Equal(["ok"], member.Value.After);
        Assert.Null(blockWhy);

        var looped = Parse("""
            name: flow
            steps:
              - name: loop
                forEach: input.things
                steps:
                  - name: block
                    steps:
                      - name: inner
                        type: orient
            """);

        Assert.Null(FlowScope.Of(looped).Read(["loop", "block", "inner"], null, out var crossingWhy));
        Assert.Equal("'loop' runs a forEach: read from outside it, a member is one of many, and nothing says which", crossingWhy);

        // The forEach's own outcome is no member of it, and is read from outside as any group's is.
        Assert.Equal("loop", FlowScope.Of(looped).Read(["loop", "outcome"], null, out _)?.Step.Path);

        var inside = FlowScope.Of(looped).Read(["loop", "block", "inner"], FlowScope.Of(looped).At("loop.block"), out var insideWhy);

        Assert.Equal("loop.block.inner", inside?.Step.Path);
        Assert.Null(insideWhy);
    }

    /// <summary>
    /// A read is made from the reader's own scope, not from the flow's top: inside a group, a sibling block's member is
    /// read by the block's bare name and the member's.
    /// </summary>
    [Fact]
    public void AReadIsMadeFromTheReadersScope()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: outer
                steps:
                  - name: review
                    steps:
                      - name: correctness
                        type: orient
                  - name: after
                    type: orient
            """);
        var tree = FlowScope.Of(definition);

        var read = tree.Read(["review", "correctness", "ok"], tree.At("outer"), out var why);

        Assert.Equal("outer.review.correctness", read?.Step.Path);
        Assert.Equal(["ok"], read?.After);
        Assert.Null(why);
        Assert.Null(tree.Read(["review", "correctness", "ok"], null, out _));
    }

    /// <summary>
    /// A group's loop reads what its iterations produced from within the group: its own members by bare name - as the
    /// shipped flow's <c>rounds</c> reads <c>self-audit</c> in its until - and nothing nested deeper inside them.
    /// </summary>
    [Fact]
    public void AGroupsLoopReadsItsOwnMembers_FromWithinIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: self-audit.clean
                  maxIterations: 3
                steps:
                  - name: review
                    steps:
                      - name: correctness
                        type: orient
                  - name: self-audit
                    type: orient
            """);
        var tree = FlowScope.Of(definition);

        Assert.Equal("rounds.self-audit", tree.Resolve("self-audit", tree.At("rounds"))?.Path);
        Assert.Null(tree.Resolve("self-audit", null));
        Assert.Null(tree.Resolve("correctness", tree.At("rounds")));
    }

    /// <summary>
    /// Where inside a group a step of a name is - one of its members, or one nested deeper, wherever a bare name reaches
    /// it or not - every one of them with its path, in declaration order; nothing outside the group, and nothing in a
    /// group whose path merely begins the same.
    /// </summary>
    [Fact]
    public void WhereInsideAGroupAStepOfANameIs_EveryOneWithItsPath()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: correctness
                type: orient
              - name: rounds
                repeat:
                  until: a.correctness.ok
                  maxIterations: 3
                steps:
                  - name: a
                    steps:
                      - name: correctness
                        type: orient
                  - name: b
                    steps:
                      - name: deep
                        steps:
                          - name: correctness
                            type: orient
              - name: rounds-two
                steps:
                  - name: correctness
                    type: orient
            """);
        var tree = FlowScope.Of(definition);

        Assert.Equal(
            ["rounds.a.correctness", "rounds.b.deep.correctness"],
            tree.Inside("correctness", tree.At("rounds")!).Select(found => found.Path));
        Assert.Equal(["rounds.b"], tree.Inside("b", tree.At("rounds")!).Select(found => found.Path));
        Assert.Empty(tree.Inside("ghost", tree.At("rounds")!));
    }

    /// <summary>
    /// The recovery's own steps are a scope of their own: they see each other, then the flow's top level by bare name
    /// and its members by their paths; nothing of the flow sees them by bare name.
    /// </summary>
    [Fact]
    public void TheRecoverysStepsSeeEachOther_ThenTheFlowsTopLevel()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
                onFailure: recover
              - name: gate
                steps:
                  - name: inner
                    type: orient
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: remedies
                  steps:
                    - name: fix
                      type: orient
            """);
        var tree = FlowScope.Of(definition);

        Assert.Equal("recover.diagnose", tree.SiblingOf("diagnose", tree.At(FlowScope.Recovery))?.Path);
        Assert.Equal("recover.diagnose", tree.Resolve("diagnose", tree.At("recover.remedies"))?.Path);
        Assert.Equal("plan", tree.Resolve("plan", tree.At("recover.remedies"))?.Path);
        Assert.Null(tree.SiblingOf("plan", tree.At(FlowScope.Recovery)));
        Assert.Equal("gate.inner", tree.Read(["gate", "inner"], tree.At(FlowScope.Recovery), out _)?.Step.Path);
        Assert.Null(tree.Resolve("diagnose", null));
    }

    /// <summary>Where siblings share a name - a duplicate the validator refuses - the first declared is the one a name finds.</summary>
    [Fact]
    public void WhereSiblingsShareAName_TheFirstDeclaredIsFound()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: twin
                type: orient
              - name: twin
                type: test
            """);
        var tree = FlowScope.Of(definition);

        Assert.Same(definition.Steps[0], tree.Resolve("twin", null)?.Step);
        Assert.Same(definition.Steps[0], tree.SiblingOf("twin", null)?.Step);
    }

    /// <summary>
    /// What every name finds from every scope is what looking for it there and then out, a scope at a time, finds: the
    /// nearest scope's member of the name - of a reason step alone, as a resume looks, past a nearer step of another type -
    /// and the group around the scope that stands beside it. Asked of every place of a definition whose groups hold one
    /// another's names side by side, one inside the other, in a later group of an earlier one's name and in recoveries. Red
    /// where a name is found past the last step under the group that holds it (FlowScope.Tree.Names), or beside the wrong
    /// group (FlowScope.Tree.Holder).
    /// </summary>
    [Fact]
    public void ANameIsFoundWhereItsOwnScopesHoldIt_AndNowherePastThem()
    {
        const string Reason = "{ name: plan, type: reason, agent: planner, prompt: prompts/plan.md, outputs: schemas/plan.json }";
        var tree = FlowScope.Of(Parse($$"""
            name: flow
            steps:
              - {{Reason}}
              - name: one
                steps:
                  - { name: look, type: orient }
                  - name: deep
                    steps:
                      - { name: plan, type: orient }
                      - { name: look, type: orient }
                      - name: deeper
                        steps:
                          - { name: leaf, type: orient }
              - name: two
                steps:
                  - name: deep
                    steps:
                      - { name: leaf, type: orient }
                      - {{Reason}}
                  - { name: last, type: orient }
              - name: two
                steps:
                  - { name: last, type: orient }
                  - { name: look, type: orient }
                  - name: later
                    steps:
                      - { name: leaf, type: orient }
                      - { name: deep, type: orient }
              - { name: look, type: orient }
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - { name: last, type: orient }
                - name: one
                  steps:
                    - { name: leaf, type: orient }
            """));
        var names = tree.All.Select(placed => placed.Name).Append("nothing").Distinct(StringComparer.Ordinal).ToList();

        foreach (var scope in tree.All.Prepend(null))
        {
            foreach (var name in names)
            {
                var asked = $"{name} from {scope?.Path ?? "the top"}";
                var (found, holder) = Walked(name, scope, _ => true);

                Assert.True(ReferenceEquals(found, tree.Resolve(name, scope)), asked);
                Assert.True(ReferenceEquals(holder, tree.Holder(name, scope)), asked);
                Assert.True(ReferenceEquals(Walked(name, scope, step => step.Type == "reason").Found, tree.ReasonStepNamed(name, scope)), asked);
            }
        }

        (FlowScope.Placed? Found, FlowScope.Placed? Holder) Walked(string name, FlowScope.Placed? scope, Func<WorkflowStep, bool> answers)
        {
            FlowScope.Placed? below = null;

            for (var at = scope; ; at = at.Parent)
            {
                if (tree.Member(name, at) is { } member && answers(member.Step))
                {
                    return (member, below);
                }

                if (at is null)
                {
                    return (null, null);
                }

                below = at.Same;
            }
        }
    }

    /// <summary>
    /// What a definition refused for two steps of one name is read as, by the path the two share: a step the later group
    /// alone holds is at its path for what asks whether a step is declared there, though no name finds it, and a step
    /// beside the one an issue raises, of its name, runs wherever that one does - as 0.7.2 read each. Red where a path is
    /// looked for among the earlier group's steps alone (FlowScope.Tree.FirstAt), or what raises a step is read of the
    /// step rather than its path (FlowStepGraph.RunsWherever).
    /// </summary>
    [Fact]
    public void WhereSiblingsShareAName_WhatALaterOneHolds_IsAtItsPath()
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
                    steps:
                      - name: inner
                        type: orient
              - name: triage
                type: reason
                agent: triage
                prompt: prompts/triage.md
                outputs: schemas/triage.json
                raised: preExisting
                onAddress: recover
              - name: triage
                type: reason
                agent: triage
                prompt: prompts/triage.md
                outputs: schemas/triage.json
            """);
        var tree = FlowScope.Of(definition);

        Assert.Null(tree.At("group.later.inner"));
        Assert.Same(definition.Steps[1].Steps[0].Steps[0], tree.FirstAt("group.later.inner")?.Step);
        Assert.Same(definition.Steps[1].Steps[0], tree.FirstAt("group.later.nothing", whole: false)?.Step);
        Assert.Null(tree.FirstAt("group.later.nothing"));
        Assert.Same(definition.Steps[0], tree.FirstAt("group")?.Step);
        Assert.Same(definition.Steps[0], tree.Nearest("group.later")?.Step);

        Assert.True(FlowStepGraph.RunsWherever(tree, tree.Top[2]));
        Assert.True(FlowStepGraph.RunsWherever(tree, tree.Top[3]));
        Assert.False(FlowStepGraph.RunsWherever(tree, tree.Top[1]));

        // A step under the recovery's path runs wherever, declared in a group of its name - refused for it - where the
        // workflow declares no recovery too.
        var named = FlowScope.Of(Parse("""
            name: flow
            steps:
              - name: recover
                steps:
                  - name: look
                    type: orient
            """));

        Assert.True(FlowStepGraph.RunsWherever(named, named.Top[0].Members[0]));
        Assert.False(FlowStepGraph.RunsWherever(named, named.Top[0]));
    }

    /// <summary>
    /// A workflow of every kind of place a run's records name: a step, a repeat around a forEach, a workflow used in it with
    /// a recovery of its own, and the flow's own recovery.
    /// </summary>
    private static WorkflowDefinition EveryKindOfPlace()
    {
        var (definition, problems) = WorkflowResolver.Resolve(
            Parse("""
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
                  - name: rounds
                    dependsOn: [plan]
                    repeat:
                      until: gate.ok
                      maxIterations: 2
                    steps:
                      - name: items
                        forEach: plan.list
                        steps:
                          - name: work
                            use: ./pipeline/pipeline.yml
                          - name: tidy
                            type: orient
                            dependsOn: [work]
                      - name: gate
                        type: orient
                        dependsOn: [items]
                  - name: ship
                    type: orient
                    dependsOn: [rounds]
                """),
            "flow",
            path => path == "flow/pipeline/pipeline.yml"
                ? """
                    name: pipeline
                    steps:
                      - name: build
                        type: orient
                        onFailure: recover
                      - name: verify
                        type: orient
                        dependsOn: [build]
                    recover:
                      onSuccess: failed-step
                      onFailure: pause
                      steps:
                        - name: diagnose
                          type: orient
                    """
                : null);

        Assert.Empty(problems);
        return definition;
    }

    /// <summary>
    /// The number a run's records name a declared step by is its place in one walk of the definition - a group before its
    /// members, a used workflow's recovery after the members of the step that uses it, the flow's own recovery last, each
    /// recovery before its steps - written down here entry by entry: the definition a run froze is numbered again by every
    /// session of it, so a walk in any other order would read each record of every run as another step's. This order changes
    /// only with a new schema of the records.
    /// </summary>
    [Fact]
    public void TheStepsOfADefinition_AreNumberedInOneWalk_WhichARunsRecordsAreReadBy()
        => Assert.Equal(
            [
                "0 plan",
                "1 rounds",
                "2 rounds.items",
                "3 rounds.items.work",
                "4 rounds.items.work.build",
                "5 rounds.items.work.verify",
                "6 rounds.items.work.recover",
                "7 rounds.items.work.recover.diagnose",
                "8 rounds.items.tidy",
                "9 rounds.gate",
                "10 ship",
                "11 recover",
                "12 recover.mend",
            ],
            FlowScope.Of(EveryKindOfPlace()).All.Select((placed, at) =>
            {
                Assert.Equal(at, placed.Index);
                return $"{placed.Index} {placed.Path}";
            }));

    /// <summary>
    /// Every declared step is read back as itself from each way a run's records name one: its own name beside its number,
    /// as this build writes it; its dotted path alone, as a release up to 0.7.2 wrote it; and what such a release wrote for
    /// the three it named by no path of theirs - one item or one iteration of a loop, one name under the loop, the loop's own
    /// again, and a visit of a recovery, in the scope of the failure it took and not where the recovery is declared. Held
    /// for a workflow of every kind of place, and for each one the tool ships.
    /// </summary>
    [Fact]
    public void EveryDeclaredStep_IsReadBackAsItself_FromEachWayARecordNamesIt()
    {
        foreach (var definition in WorkflowTemplates.ShippedWorkflows.Select(WorkflowTemplates.ShippedDefinition).Prepend(EveryKindOfPlace()))
        {
            var tree = FlowScope.Of(definition);

            foreach (var placed in tree.All)
            {
                Assert.Same(placed, tree.PlaceOf(placed.Name, placed.Index, out var why));
                Assert.Null(why);
                Assert.Same(placed, tree.PlaceOf(placed.Path, null, out why));
                Assert.Null(why);

                if (placed.Step is { ForEach: not null } or { Repeat: not null })
                {
                    Assert.Same(placed, tree.PlaceOf($"{placed.Path}.{placed.Name}", null, out why));
                    Assert.Null(why);
                }

                if (placed.Step.IsGroup)
                {
                    FlowScope.Placed? reached = null;

                    for (var around = placed; around is not null && reached is null; around = around.Parent)
                    {
                        reached = around.Recovery;
                    }

                    reached ??= tree.Recovery;

                    Assert.Same(reached, tree.PlaceOf($"{placed.Path}.{FlowScope.Recovery}", null, out why));
                    Assert.Equal(reached is null ? $"names step '{placed.Path}.{FlowScope.Recovery}', and the run's definition holds none there" : null, why);
                }
            }
        }
    }

    /// <summary>
    /// What names no declared step is told why, in the words a refusal says after whose record it is: a number past the
    /// definition's end, a number whose step has another name than the record's beside it, and a path the definition holds
    /// nothing at - one name under a step that is no loop among them, which is no item of one.
    /// </summary>
    [Theory]
    [InlineData("plan", 13, "names step 13 of the run's definition, and the definition holds 13")]
    [InlineData("plan", 8, "names step 8 of the run's definition, which is 'tidy' and not 'plan'")]
    [InlineData("rounds.items.tidy", 8, "names step 8 of the run's definition, which is 'tidy' and not 'rounds.items.tidy'")]
    [InlineData("tidy", null, "names step 'tidy', and the run's definition holds none there")]
    [InlineData("rounds.items.work.work", null, "names step 'rounds.items.work.work', and the run's definition holds none there")]
    [InlineData(".recover", null, "names step '.recover', and the run's definition holds none there")]
    [InlineData("rounds..items", null, "names step 'rounds..items', and the run's definition holds none there")]
    public void WhatNamesNoDeclaredStep_IsToldWhy(string step, int? place, string said)
    {
        Assert.Null(FlowScope.Of(EveryKindOfPlace()).PlaceOf(step, place, out var why));
        Assert.Equal(said, why);
    }

    /// <summary>
    /// A step resumes itself where its <c>resume</c> names itself, and only then: one that names another, one that names
    /// none, and one whose chain comes back to it through another - a ring, which the definition's check refuses - do not
    /// (ResumeChain.ResumesItself, the one owner of it that the engine's reading of a step's latest answer asks). Red where a
    /// step naming another is read as resuming itself, or the chain is walked for it.
    /// </summary>
    [Fact]
    public void AStepResumesItself_WhereItsResumeNamesItself_AndOnlyThen()
    {
        WorkflowStep Step(string name, string? resume) => new() { Name = name, Type = "reason", Resume = resume };

        Assert.Equal(
            [true, false, false],
            new[] { Step("review", "review"), Step("check", "plan"), Step("plan", null) }.Select(ResumeChain.ResumesItself));
    }

    /// <summary>
    /// A step's chain of resumed work is read from where the step is declared: of two groups whose steps have the same names,
    /// each check goes on with the plan beside it, never with the first of that name in the flow.
    /// </summary>
    [Fact]
    public void AStepsChainOfResumes_IsReadInItsOwnScope_NeverByTheFirstOfAName()
    {
        const string Steps = """
                steps:
                  - name: plan
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                    resume: plan
                    dependsOn: [plan]
            """;
        var definition = Parse($"name: flow\nsteps:\n  - name: left\n{Steps}\n  - name: right\n{Steps}\n");

        Assert.Equal(["right.check", "right.plan"], ResumeChain.Of(definition, definition.PlaceOf("right.check")).Select(placed => placed.Path));
        Assert.Equal(["left.check", "left.plan"], ResumeChain.Of(definition, definition.PlaceOf("left.check")).Select(placed => placed.Path));
    }

    /// <summary>
    /// The root of every step's chain of resumes, found once for the whole definition (ResumeChain.RootOf), is the step the
    /// chain walked from that step ends at (ResumeChain.Root): the one that begins the work; on a ring, the one before it;
    /// outside a ring, the one before where its chain enters it; and for a later step of an earlier's name, the one before
    /// the earlier where its chain comes to that one, as at a step met again. Red where a later step is given the root of the
    /// step a name finds, or a chain is taken past where its own walk ends (ResumeChain.RootsOf).
    /// </summary>
    [Fact]
    public void EveryStepsRoot_IsWhereItsOwnChainEnds_RingsAndLaterStepsOfANameAmongThem()
    {
        static YamlMappingNode Reason(string name, string key, string value)
            => DeepFlow.Step(name, "reason", (key, DeepFlow.Text(value)), ("prompt", DeepFlow.Text("prompts/plan.md")), ("outputs", DeepFlow.Text("schemas/plan.json")));

        var definition = DeepFlow.Read(DeepFlow.List(
            Reason("plan", "agent", "planner"),
            Reason("build", "resume", "plan"),
            Reason("plan", "resume", "build"),
            Reason("fix", "resume", "mend"),
            Reason("mend", "resume", "patch"),
            Reason("patch", "resume", "fix"),
            Reason("tail", "resume", "mend"),
            Reason("patch", "resume", "tail"),
            Reason("mend", "resume", "tail"),
            Reason("self", "resume", "self"),
            Reason("lost", "resume", "nobody")));
        var tree = FlowScope.Of(definition);

        Assert.Equal(
            ["plan", "plan", "build", "patch", "fix", "mend", "fix", "mend", "tail", "self", "lost"],
            tree.Top.Select(placed => ResumeChain.RootOf(tree, placed).Name));

        foreach (var placed in tree.Top)
        {
            Assert.Same(ResumeChain.Root(definition, placed, placed.Step), ResumeChain.RootOf(tree, placed));
        }
    }

    /// <summary>
    /// No shadowing: an inner step may not reuse, by bare name, a name it can see from where it is - a step beside a
    /// group around it, or that group, declared before or after - and each is said with the step it hides. Siblings of
    /// one scope are its own and shadow nothing.
    /// </summary>
    [Fact]
    public void NoInnerStepShadowsANameItCanSee()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: gate
                steps:
                  - name: plan
                    type: orient
                  - name: audit
                    type: orient
                  - name: gate
                    type: orient
              - name: audit
                type: orient
            """);

        Assert.Equal([("gate.plan", "plan"), ("gate.audit", "audit"), ("gate.gate", "gate")], Shadowings(definition));
    }

    /// <summary>The recovery's steps are of the flow's top level: a name it can see, they may not reuse, and each is named by its own path.</summary>
    [Fact]
    public void TheRecoverysStepsReuseNoNameOfTheTopLevel()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: plan
                  type: orient
                - name: remedies
                  steps:
                    - name: plan
                      type: orient
            """);

        Assert.Equal([("recover.plan", "plan"), ("recover.remedies.plan", "recover.plan")], Shadowings(definition));
    }

    /// <summary>The scope a step sits in is its group's path, the recovery's for one of its own steps, and none at the top level.</summary>
    [Theory]
    [InlineData("gate.inner", "gate")]
    [InlineData("recover.fix", "recover")]
    [InlineData("top", null)]
    public void TheScopeAStepSitsIn_IsItsGroupsPath(string path, string? scope)
        => Assert.Equal(scope, FlowScope.ScopeOf(path));

    /// <summary>
    /// A step's name is a lower-case letter, then lower-case letters, digits and dashes, and nothing after them - not
    /// even a line's end, which a pattern anchored with <c>$</c> lets through.
    /// </summary>
    [Theory]
    [InlineData("build", true)]
    [InlineData("build-2", true)]
    [InlineData("build\n", false)]
    [InlineData("Build", false)]
    [InlineData("2build", false)]
    [InlineData("a.b", false)]
    [InlineData("", false)]
    public void AStepsName_IsSpeltOneWay(string name, bool wellFormed)
        => Assert.Equal(wellFormed, FlowScope.IsWellFormedName(name));

    /// <summary>The reserved names are one list, read once: a step may be named none of them, and anything else it may.</summary>
    [Theory]
    [InlineData("run", true)]
    [InlineData("latest", true)]
    [InlineData("carried", true)]
    [InlineData("plan", false)]
    [InlineData("gate", false)]
    public void TheReservedNamesAreOneList_AStepMayBeNamedNoneOfThem(string name, bool reserved)
        => Assert.Equal(reserved, FlowScope.IsReserved(name));
}
