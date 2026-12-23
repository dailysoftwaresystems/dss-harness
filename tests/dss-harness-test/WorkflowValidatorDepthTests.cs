using DssHarness.Core.Orchestration.Flow;
using static DssHarness.Tests.DeepFlow;

namespace DssHarness.Tests;

/// <summary>
/// The definition's check walks out to the top for no step: what is around a step - the policy that decides its failure,
/// the recovery it is in, the answers given beforehand that reach it - is found once, so a definition is checked in work
/// linear in its steps however deep they nest and however many there are, counted by the steps the check takes
/// (<see cref="LinearWork"/>), never by a clock.
/// </summary>
public sealed class WorkflowValidatorDepthTests
{
    /// <summary>
    /// Answers given beforehand at every depth are weighed in work linear in the depth: a flow of groups each answering
    /// <c>recoveryBound</c> with skip, the deepest holding a skippable step whose failure goes to the recovery, holds - each
    /// answer reaching a step that raises the kind, the deepest's the one that answers it - checked at 10, 1,000 and 100,000
    /// deep. Red where an answer looks through every step of the definition for one that raises its kind, or for the steps
    /// it answers (WorkflowValidator.Raises, WorkflowValidator.Unskippable), or a step's policy is found by a walk out to the top
    /// (FlowScope.Tree.OnFailureOf).
    /// </summary>
    [Fact]
    public void AnswersAtEveryDepth_AreWeighed_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(
                    Nest(
                        size,
                        (level, inner) => [Map(("name", Text(Name("g", level))), ("answers", Map(("recoveryBound", Text("skip")))), ("steps", inner))],
                        Step("leaf", "orient", ("onFailure", Text("recover")), ("skippable", Text("true")))),
                    Recovery());

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "answers at every depth weighed");

    /// <summary>
    /// The answers of uses that govern themselves, each in the one before it, are weighed in work linear in the uses: 10,
    /// 1,000 and 100,000 of them, each used workflow answering <c>recoveryBound</c> with skip and holding a skippable step
    /// whose failure goes to the recovery, hold - no step's own answers end what an answer of one around it reaches, and
    /// none it reaches is one a skip may not answer. Red where each answer goes through every step it reaches that a skip
    /// does answer (WorkflowValidator.AskedOf, WorkflowValidator.Unskippable).
    /// </summary>
    [Fact]
    public void AnswersOfUsesThatGovernThemselvesAtEveryDepth_AreWeighed_InWorkLinearInTheUses()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Used(
                    size,
                    level => $"answers:\n  recoveryBound: skip\nsteps:\n  - name: {Name("work", level)}\n    type: orient\n    skippable: true\n    onFailure: recover\n"
                        + (level == size ? string.Empty : $"{Next(level)}    useParentLimits: false\n"),
                    Advised(List(First("first", ("useParentLimits", Text("false")))), Recovery()));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "answers of uses that govern themselves at every depth weighed");

    /// <summary>The agent file of the definition <c>planner</c> the rows' reason steps name, as the check reads it where it is given files.</summary>
    private const string Planner = "---\nname: planner\ndescription: plans the work\nwrites: false\n---\nYou plan the work.\n";

    /// <summary>
    /// What a use passes on of an item of an item is typed once for the use: a group running its steps for each part of
    /// the item of the group around it, in it 10, 1,000 and 100,000 uses, each in the one before it and each passing on
    /// the part it was given, the deepest reading it, holds in work linear in the uses. Red where what a use's with yields is
    /// typed again for each read that comes to it, so each level's goes up through every one above it (WorkflowValidator.Yield).
    /// </summary>
    [Fact]
    public void AnItemOfAnItemPassedThroughUsesAtEveryDepth_IsTypedOnce_InWorkLinearInTheUses()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Used(
                    size,
                    level => "inputs:\n  - name: part\n    kind: value\nsteps:\n"
                        + (level == size ? "  - name: leaf\n    type: orient\n    when: \"!empty(input.part)\"\n" : $"{Next(level)}    with:\n      part: input.part\n"),
                    Advised(List(
                        Step("plan", "reason", ("agent", Text("planner")), ("prompt", Text("prompts/plan.md")), ("outputs", Text("schemas/plan.json"))),
                        Map(
                            ("name", Text("items")),
                            ("dependsOn", List(Text("plan"))),
                            ("forEach", Text("plan.latest.items")),
                            ("steps", List(Map(
                                ("name", Text("parts")),
                                ("forEach", Text("item.parts")),
                                ("steps", List(First("first", ("with", Map(("part", Text("item"))))))))))))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "an item of an item passed through uses at every depth");

    /// <summary>
    /// Each step of many used workflows' recoveries is found in its own recovery in work linear in the uses: a flow using
    /// one workflow at many steps, the workflow's recovery holding a step that reads the failure it puts right, holds. Red
    /// where whether a step is in a recovery, or in one of its own world, is asked of every recovery a use brings
    /// (WorkflowValidator.InRecovery, WorkflowValidator.InOwnRecovery).
    /// </summary>
    [Fact]
    public void TheStepsOfManyUsedRecoveries_AreEachFoundInItsOwn_InWorkLinearInTheUses()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = WorkflowValidatorTests.Resolved(
                    $"name: flow\nsteps:\n{string.Concat(Enumerable.Range(1, size).Select(at => $"  - name: {Name("p", at)}\n    use: ./part/part.yml\n"))}",
                    ("flow/part/part.yml", "name: part\nsteps:\n  - name: does\n    type: orient\n    onFailure: recover\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: look\n      type: orient\n      when: \"!empty(source.step)\"\n"));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the steps of used recoveries found in their recovery");

    /// <summary>
    /// Each input and param of the run a step reads is looked up by its name: a flow of 10 and 1,000 inputs and as
    /// many params, a step reading each pair, holds in work linear in what it declares. Red where the run's inputs, or its
    /// params, are gone through for each read that names one (WorkflowValidator.RunInputs, WorkflowValidator.RunParams).
    /// </summary>
    [Fact]
    public void EveryInputAndParamOfTheRunRead_IsFoundByName_InWorkLinearInThem()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Looked(Advised(
                    List([.. Enumerable.Range(1, size).Select(at => Step(Name("r", at), "orient", ("when", Text($"input.{Name("i", at)} == param.{Name("p", at)}"))))]),
                    ("inputs", List([.. Enumerable.Range(1, size).Select(at => Map(("name", Text(Name("i", at)))))])),
                    ("params", List([.. Enumerable.Range(1, size).Select(at => Map(("name", Text(Name("p", at))), ("default", Text("plain"))))]))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the run's inputs and params read");

    /// <summary>
    /// Each input and param of a used workflow its steps read is looked up by its name: a workflow of 10 and 1,000
    /// inputs and as many params, a step reading each pair, used as a step holds in work linear in what it declares. Red
    /// where the workflow's inputs, or its params, are gone through for each read that names one
    /// (FlowScope.Placed.Input, WorkflowValidator.ReadsFound.ParamsOf).
    /// </summary>
    [Fact]
    public void EveryInputAndParamOfAUsedWorkflowRead_IsFoundByName_InWorkLinearInThem()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Looked(WorkflowValidatorTests.Resolved(
                    "name: flow\nsteps:\n  - name: part\n    use: ./part/part.yml\n",
                    ("flow/part/part.yml", string.Concat([
                        "name: part\ninputs:\n",
                        .. Enumerable.Range(1, size).Select(at => $"  - name: {Name("i", at)}\n"),
                        "params:\n",
                        .. Enumerable.Range(1, size).Select(at => $"  - name: {Name("p", at)}\n    default: plain\n"),
                        "steps:\n",
                        .. Enumerable.Range(1, size).Select(at => $"  - name: {Name("r", at)}\n    type: orient\n    when: input.{Name("i", at)} == param.{Name("p", at)}\n"),
                    ]))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "a used workflow's inputs and params read");

    /// <summary>
    /// Each output a used workflow declares and each list a group gathers is looked up by its name: a flow of a workflow
    /// declaring 10 and 1,000 outputs, a group gathering as many lists, and a step reading each pair, holds in work
    /// linear in what it declares. Red where the outputs, or the lists, are gone through for each read that names one
    /// (WorkflowValidator.Held, WorkflowValidator.ReadsFound.OutputsOf, WorkflowValidator.ReadsFound.GatheredBy).
    /// </summary>
    [Fact]
    public void EveryOutputAndGatheredListRead_IsFoundByName_InWorkLinearInThem()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                // What the block gathers from is a group, which names no list: a step's own facts are found by the fewer of
                // them and of the lists, so a step that has more facts than the smallest size has lists would weigh unevenly.
                var definition = Looked(WorkflowValidatorTests.Resolved(
                    string.Concat([
                        "name: flow\nsteps:\n  - name: part\n    use: ./part/part.yml\n  - name: block\n    gather:\n",
                        .. Enumerable.Range(1, size).Select(at => $"      - {Name("l", at)}\n"),
                        "    steps:\n      - name: look\n        steps:\n          - name: at\n            type: orient\n",
                        .. Enumerable.Range(1, size).Select(at => $"  - name: {Name("r", at)}\n    type: orient\n    dependsOn: [part, block]\n    when: part.{Name("o", at)} == \"done\" && empty(block.{Name("l", at)})\n"),
                    ]),
                    ("flow/part/part.yml", string.Concat([
                        "name: part\noutputs:\n",
                        .. Enumerable.Range(1, size).Select(at => $"  - name: {Name("o", at)}\n    from: does.outcome\n"),
                        "steps:\n  - name: does\n    type: orient\n",
                    ]))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "declared outputs and gathered lists read");

    /// <summary>
    /// Each list a group gathers is held to the group's members by its name: a group of 10 and 1,000 members
    /// gathering as many lists, none of a member's name, holds in work linear in the two. Red where the members are gone
    /// through for each list (WorkflowValidator.GatherNames).
    /// </summary>
    [Fact]
    public void EachListAWideGroupGathers_IsHeldToItsMembers_InWorkLinearInThem()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Looked(Advised(List(Map(
                    ("name", Text("block")),
                    ("gather", List([.. Enumerable.Range(1, size).Select(at => Text(Name("l", at)))])),
                    ("steps", List([.. Enumerable.Range(1, size).Select(at => Step(Name("m", at), "orient"))]))))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the lists a wide group gathers");

    /// <summary>
    /// Each list a wide group gathers is read from the members that hold it and from no other: a group of 10 and 1,000
    ///  blocks each gathering a list of its own name, as many steps each of a schema naming one, as many more of one
    /// schema that names them all, and as many uses of a workflow declaring one output, gathering every one of those names,
    /// with a step reading each, holds in work linear in the names and the members. Red where every member is asked for every
    /// name - as what a block gathers is typed, or followed for run.affectedTests - or one schema is gone through for each
    /// step of it (WorkflowValidator.HoldersOf, WorkflowValidator.OwnHeld).
    /// </summary>
    [Fact]
    public void EachListAWideGroupGathers_IsReadFromTheMembersThatHoldIt_InWorkLinearInTheTwo()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = WorkflowValidatorTests.Resolved(
                    string.Concat([
                        "name: flow\nsteps:\n  - name: block\n    gather:\n      - told\n",
                        .. Enumerable.Range(1, size).Select(at => $"      - {Name("l", at)}\n      - {Name("p", at)}\n"),
                        "    steps:\n",
                        .. Enumerable.Range(1, size).Select(at =>
                            $"      - name: {Name("m", at)}\n        gather: [{Name("l", at)}]\n        steps:\n          - name: look\n            type: orient\n"
                            + $"      - name: {Name("s", at)}\n        type: reason\n        agent: planner\n        prompt: prompts/plan.md\n        outputs: schemas/{Name("p", at)}.json\n"
                            + $"      - name: {Name("t", at)}\n        type: reason\n        agent: planner\n        prompt: prompts/plan.md\n        outputs: schemas/all.json\n"
                            + $"      - name: {Name("u", at)}\n        use: ./part/part.yml\n"),
                        .. Enumerable.Range(1, size).Select(at => $"  - name: {Name("r", at)}\n    type: orient\n    dependsOn: [block]\n    when: empty(block.{Name("l", at)}) && empty(block.{Name("p", at)}) && empty(block.told)\n"),
                    ]),
                    ("flow/part/part.yml", "name: part\noutputs:\n  - name: told\n    from: look.dirtyPaths\nsteps:\n  - name: look\n    type: orient\n"));

                static string Schema(IEnumerable<string> lists)
                    => $$$"""{"type":"object","additionalProperties":false,"properties":{ {{{string.Join(',', lists.Select(list => $"\"{list}\":{{\"type\":\"array\"}}"))}}} }}""";

                var all = Schema(Enumerable.Range(1, size).Select(at => Name("p", at)));

                return () => Assert.Empty(WorkflowValidator.Validate(
                    definition,
                    hasCommitTemplate: false,
                    (path, _) => path switch
                    {
                        "prompts/plan.md" => "Plan the work.\n",
                        "agents/planner.md" => Planner,
                        _ when TestAdvice.Files.TryGetValue(path, out var advisors) => advisors,
                        "schemas/all.json" => all,
                        _ => Schema([System.IO.Path.GetFileNameWithoutExtension(path)]),
                    }));
            },
            "the lists a wide group gathers read");

    /// <summary>
    /// Where each list a wide group gathers holds what a value made from run.affectedTests yields is read from the members
    /// that hold it and from no other: what a group of 10 and 1,000 blocks, each gathering a list of its own name,
    /// and as many uses of a workflow whose output is that record keeps, gathering every one of those names, is found in work
    /// linear in the names and the members - the one list the uses give. Red where every member is asked for every name
    /// (WorkflowValidator.AffectedGatheredPlace).
    /// </summary>
    [Fact]
    public void WhereEachListAWideGroupGathersKeepsTheAffectedTests_IsFound_InWorkLinearInTheTwo()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = WorkflowValidatorTests.Resolved(
                    string.Concat([
                        "name: flow\nsteps:\n  - name: block\n    gather:\n      - told\n",
                        .. Enumerable.Range(1, size).Select(at => $"      - {Name("l", at)}\n"),
                        "    steps:\n",
                        .. Enumerable.Range(1, size).Select(at =>
                            $"      - name: {Name("m", at)}\n        gather: [{Name("l", at)}]\n        steps:\n          - name: look\n            type: orient\n"
                            + $"      - name: {Name("u", at)}\n        use: ./part/part.yml\n"),
                    ]),
                    ("flow/part/part.yml", "name: part\noutputs:\n  - name: told\n    from: run.affectedTests\nsteps:\n  - name: look\n    type: orient\n"));

                return () =>
                {
                    var kept = WorkflowValidator.AffectedKept(definition, definition.PlaceOf("block"));

                    Assert.Null(kept.Inputs);
                    Assert.Null(kept.Outputs!.Member(Name("l", 1)));
                    Assert.True(kept.Outputs.Member("told")!.Items!.Unit);
                };
            },
            "where the lists a wide group gathers keep the affected tests");

    /// <summary>
    /// A group's members of one name, which the check refuses, are the first of them once: what a group of 10 and 1,000
    ///  members of one name, the first a block gathering as many lists, keeps of run.affectedTests is found in work
    /// linear in the two. Red where the first is gone through for each member of its name (WorkflowValidator.MembersOnce).
    /// </summary>
    [Fact]
    public void TheMembersOfOneNameOfAWideGroup_AreReadOnce_InWorkLinearInThem()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var lists = List([.. Enumerable.Range(1, size).Select(at => Text(Name("l", at)))]);
                var definition = Advised(List(Map(
                    ("name", Text("block")),
                    ("gather", lists),
                    ("steps", List(
                    [
                        Map(("name", Text("one")), ("gather", lists), ("steps", List(Step("look", "orient")))),
                        .. Enumerable.Range(1, size).Select(_ => Step("one", "orient")),
                    ])))));

                return () => Assert.Null(WorkflowValidator.AffectedKept(definition, definition.PlaceOf("block")).Outputs);
            },
            "the members of one name of a wide group");

    /// <summary>
    /// A member of an item of what a block gathers at every depth is typed in work linear in the depth: a flow whose every
    /// level, 10, 1,000 and 100,000 deep, holds a block gathering the list a step in it and the block below it hold, and a
    /// step reading a member of the list's first item, holds. Red where what a value may be any of is asked again at each
    /// level for what it answered below (Walks.Joined.OfEach).
    /// </summary>
    [Fact]
    public void AMemberOfAnItemGatheredAtEveryDepth_IsTyped_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(Nest(
                    size,
                    (level, inner) =>
                    [
                        Map(
                            ("name", Text(Name("g", level))),
                            ("gather", List(Text("found"))),
                            ("steps", List(
                            [
                                Step(Name("s", level), "reason", ("agent", Text("planner")), ("prompt", Text("prompts/plan.md")), ("outputs", Text("schemas/found.json"))),
                                .. inner,
                            ]))),
                        Step(Name("r", level), "orient", ("dependsOn", List(Text(Name("g", level)))), ("when", Text($"{Name("g", level)}.found[0].ok"))),
                    ],
                    Step("leaf", "orient")));

                return () => Assert.Empty(WorkflowValidator.Validate(
                    definition,
                    hasCommitTemplate: false,
                    (path, _) => path switch
                    {
                        "prompts/plan.md" => "Plan the work.\n",
                        "agents/planner.md" => Planner,
                        _ when TestAdvice.Files.TryGetValue(path, out var advisors) => advisors,
                        _ => """{"type":"object","additionalProperties":false,"properties":{"found":{"type":"array","items":{"type":"object","additionalProperties":false,"properties":{"ok":{"type":"boolean"}}}}}}""",
                    }));
            },
            "a member of an item gathered at every depth");

    /// <summary>
    /// A bare name read at every depth is found in work linear in the depth: a flow whose every level holds a step that
    /// reads the top-level step <c>top</c> by name, each level's reader asking the tree's lookup (FlowScope.Tree.Resolve)
    /// once, at 10, 1,000 and 100,000 deep. Red where a name is looked for again among every path out to the top for each
    /// reader, rather than found for every path in one walk (FlowScope.Tree.Names).
    /// </summary>
    [Fact]
    public void ATopLevelStepReadAtEveryDepth_IsFound_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var tree = FlowScope.Of(Read(Nest(
                    size,
                    (level, inner) => level == 1
                        ? [Step("top", "orient"), Step(Name("r", level), "orient"), Map(("name", Text(Name("g", level))), ("steps", inner))]
                        : [Step(Name("r", level), "orient"), Map(("name", Text(Name("g", level))), ("steps", inner))],
                    Step("leaf", "orient"))));
                var readers = tree.Declared.Where(placed => placed.Step.IsGroup is false && placed.Name != "top").ToList();

                return () =>
                {
                    foreach (var reader in readers)
                    {
                        Assert.Same(tree.Top[0], tree.Resolve("top", reader.Parent));
                    }
                };
            },
            "a top-level step read at every depth");

    /// <summary>
    /// Every step of a chain of resumes finds the step at its root in work linear in the chain: a flow of reason steps
    /// each going on with the one before it, the root of each asked (ResumeChain.RootOf), at 10, 1,000 and 100,000 long -
    /// the first beginning the work, and, in a definition refused for it, the first going on with the last's, so that each
    /// step's chain goes round the ring to the step before it, which is its root. Red where each step's chain is walked to
    /// its root again rather than found once for every step of the chain, or of the ring (ResumeChain.RootsOf).
    /// </summary>
    /// <param name="ringed">Whether the first step goes on with the last's work.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryStepOfAChainOfResumes_FindsItsRoot_InWorkLinearInTheChain(bool ringed)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var tree = FlowScope.Of(Read(List([.. Enumerable.Range(1, size).Select(at => Step(
                    Name("s", at),
                    "reason",
                    at == 1 && !ringed ? ("agent", Text("planner")) : ("resume", Text(Name("s", at == 1 ? size : at - 1))),
                    ("prompt", Text("prompts/plan.md")),
                    ("outputs", Text("schemas/plan.json"))))])));

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        Assert.Same(tree.Top[ringed ? (at + 1) % size : 0].Step, ResumeChain.RootOf(tree, tree.Top[at]));
                    }
                };
            },
            "the roots of a chain of resumes");

    /// <summary>
    /// Whether each step waits for the run's graph and for the agent it works in is answered in work linear in the depth: a
    /// flow whose top level holds a graphify-codebase step, a create-agent step and a group that depends on both, nesting
    /// 10, 1,000 and 100,000 deep with a reason step at every level that asks the graph by its map and writes in the agent's
    /// worktree, holds. Red where what waits for a graphify step, or for the agent, is found again for each step that asks
    /// (FlowStepGraph.Graphified, FlowGraph.WaitedFor), rather than once for every step.
    /// </summary>
    [Fact]
    public void AGraphAndAnAgentWaitedForAtEveryDepth_AreFound_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                    Step("codebase", "graphify-codebase"),
                    Step("make", "create-agent", ("agent", Text("implementer"))),
                    Map(
                        ("name", Text("deep")),
                        ("dependsOn", List(Text("codebase"), Text("make"))),
                        ("steps", Nest(
                            size,
                            (level, inner) =>
                            [
                                Step(
                                    Name("r", level),
                                    "reason",
                                    ("agent", Text("implementer")),
                                    ("prompt", Text("prompts/implement.md")),
                                    ("outputs", Text("schemas/implement.json")),
                                    ("access", Text("write")),
                                    ("in", Text("make")),
                                    ("graph", Text("map"))),
                                Map(("name", Text(Name("g", level))), ("steps", inner)),
                            ],
                            Step("leaf", "orient"))))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "a graph and an agent waited for at every depth");

    /// <summary>
    /// Whether each step waits for the agent it works in is one look for each, however many agents there are: 10, 1,000 and
    /// 100,000 create-agent steps, each made once the step that works in the one before it has ended and followed by one
    /// that works in it, beside one another or each pair a group deeper than the last, hold in work linear in them. Red
    /// where what waits for each agent is found by a walk of its own (FlowGraph.WaitedFor).
    /// </summary>
    /// <param name="nested">Whether each agent is made a group deeper than the last.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachOfManyAgents_IsWaitedForByTheStepThatWorksInIt_InWorkLinearInTheAgents(bool nested)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                static YamlDotNet.RepresentationModel.YamlNode Works(int at) => Step(
                    Name("r", at),
                    "reason",
                    ("agent", Text("implementer")),
                    ("prompt", Text("prompts/implement.md")),
                    ("outputs", Text("schemas/implement.json")),
                    ("access", Text("write")),
                    ("in", Text(Name("make", at))),
                    ("dependsOn", List(Text(Name("make", at)))));

                var definition = Advised(nested
                    ? Nest(
                        size,
                        (level, inner) =>
                        [
                            Step(Name("make", level), "create-agent", ("agent", Text("implementer"))),
                            Works(level),
                            Map(("name", Text(Name("g", level))), ("dependsOn", List(Text(Name("r", level)))), ("steps", inner)),
                        ],
                        Step("leaf", "orient"))
                    : List(
                    [
                        .. Enumerable.Range(1, size).SelectMany(at => new[]
                        {
                            at == 1
                                ? Step(Name("make", at), "create-agent", ("agent", Text("implementer")))
                                : Step(Name("make", at), "create-agent", ("agent", Text("implementer")), ("dependsOn", List(Text(Name("r", at - 1))))),
                            Works(at),
                        }),
                    ]));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "agents each waited for by the step that works in it");

    /// <summary>
    /// What the step that builds a work item waits for is found once, its path walked once, for every agent a step that
    /// runs in its place works in: a work-item group as many groups deep as it makes agents, 10, 1,000 and 100,000, whose
    /// builder waits for them all and whose alternative holds a step in each, holds in work linear in them. Red where the
    /// path the amend block writes is walked again for each agent (WorkflowValidator.WaitsForTheAgent).
    /// </summary>
    [Fact]
    public void TheAgentsAnAlternativeToTheBuilderWorksIn_AreWaitedForAsTheBuilderWaits_InWorkLinearInThem()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                static YamlDotNet.RepresentationModel.YamlMappingNode Works(string name, string prompt, int at)
                    => Step(Name(name, at), "reason", ("agent", Text("implementer")), ("prompt", Text(prompt)), ("outputs", Text("schemas/implement.json")), ("access", Text("write")), ("in", Text(Name("make", at))));

                var around = string.Join('.', Enumerable.Range(1, size).Select(level => Name("g", level)));
                var definition = Advised(
                    Nest(
                        size,
                        (level, inner) => [Map(("name", Text(Name("g", level))), ("steps", inner))],
                        Step("plan", "reason", ("agent", Text("planner")), ("prompt", Text("prompts/plan.md")), ("outputs", Text("schemas/plan.json"))),
                        Step("check", "validate-plan", ("dependsOn", List(Text("plan"))), ("items", Text("plan.latest.items"))),
                        Step("plan-update", "reason", ("resume", Text("plan")), ("prompt", Text("prompts/plan-update.md")), ("outputs", Text("schemas/plan.json"))),
                        Map(
                            ("name", Text("items")),
                            ("dependsOn", List(Text("check"))),
                            ("forEach", Text("check.items")),
                            ("steps", List(
                            [
                                .. Enumerable.Range(1, size).Select(at => Step(Name("make", at), "create-agent", ("agent", Text("implementer")))),
                                Map(
                                    ("name", Text("build")),
                                    ("dependsOn", List([.. Enumerable.Range(1, size).Select(at => Text(Name("make", at)))])),
                                    ("steps", List([.. Enumerable.Range(1, size).Select(at => Works("implement", "prompts/implement.md", at))]))),
                                Map(
                                    ("name", Text("rework")),
                                    ("steps", List([.. Enumerable.Range(1, size).Select(at => Works("redo", "prompts/redo.md", at))]))),
                            ])))),
                    ("inputs", List(Map(("name", Text("request"))))),
                    ("amend", Map(
                        ("input", Text("request")),
                        ("step", Text($"{around}.plan-update")),
                        ("then", Text("check")),
                        ("scope", Text("plan.latest.scope")),
                        ("whenAddScope", Text($"{around}.items.build")),
                        ("whenChangeScope", Text($"{around}.items.rework")),
                        ("whenRemoveScope", Text($"{around}.items.build")))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the agents an alternative to the builder works in");

    /// <summary>
    /// What a block gathers at every depth is read with no group's path made where nothing says it: a flow whose top-level
    /// step reads what the group g0000001 gathers, each gathering group holding a group that gathers nothing and the next
    /// gathering group, 10, 1,000 and 100,000 deep, holds - each group that gathers nothing read, silently, as giving the
    /// list nothing - in work and text linear in the depth. Red where why a read reaches nothing is made where nothing says
    /// it (WorkflowValidator.StepReach.Refusal).
    /// </summary>
    [Fact]
    public void WhatABlockGathersAtEveryDepth_IsRead_WithNoPathMadeUnsaid()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var gathering = Nest(
                    size,
                    (level, inner) =>
                    [
                        Map(
                            ("name", Text(Name("g", level))),
                            ("gather", List(Text("stops"))),
                            ("steps", List([Map(("name", Text(Name("n", level))), ("steps", List(Step(Name("l", level), "orient")))), .. inner.Children]))),
                    ],
                    Step("leaf", "orient"));
                var definition = Advised(List([
                    .. gathering.Children,
                    Step("reader", "orient", ("dependsOn", List(Text(Name("g", 1)))), ("when", Text($"!empty({Name("g", 1)}.stops)"))),
                ]));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "what a block gathers read at every depth");

    /// <summary>
    /// What a block gathers at every depth is read past a step that has no output with no words made: a flow whose top-level
    /// step reads what the group g0000001 gathers, each gathering group holding a create-agent step, which answers nothing,
    /// and the next gathering group, 10, 1,000 and 100,000 deep, holds - each step's lack of an output refused to no one - in
    /// work and text linear in the depth. Red where why a read is refused is worded before there is one to say it to
    /// (WorkflowValidator.Subject.Say).
    /// </summary>
    [Fact]
    public void AStepOfNoOutputInABlockAtEveryDepth_IsReadPast_WithNoWordsMadeUnsaid()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var gathering = Nest(
                    size,
                    (level, inner) =>
                    [
                        Map(
                            ("name", Text(Name("g", level))),
                            ("gather", List(Text("stops"))),
                            ("steps", List([Step(Name("a", level), "create-agent", ("agent", Text("implementer"))), .. inner.Children]))),
                    ],
                    Step("leaf", "orient"));
                var definition = Advised(List([
                    .. gathering.Children,
                    Step("reader", "orient", ("dependsOn", List(Text(Name("g", 1)))), ("when", Text($"!empty({Name("g", 1)}.stops)"))),
                ]));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "a step of no output in a block at every depth");

    /// <summary>
    /// What the engine looks up of a step - the inputs of a run step an agent may have made - is kept by the step's place,
    /// and a step's path made only where it is asked for: a flow whose every level, 10, 1,000 and 100,000 deep, holds a run
    /// step with an input written whole answers the deepest's as none an agent made, in work and text linear in the depth.
    /// Red where each step's inputs are kept by its path, made for every step (WorkflowValidator.AgentMadeInputs).
    /// </summary>
    [Fact]
    public void TheAgentMadeInputsOfRunStepsAtEveryDepth_AreKeptByPlace_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(Nest(
                    size,
                    (level, inner) =>
                    [
                        Step(Name("x", level), "run", ("runner", Text("probe")), ("inputs", Map(("written", Text("as written"))))),
                        Map(("name", Text(Name("g", level))), ("steps", inner)),
                    ],
                    Step("leaf", "orient")));
                var deepest = FlowScope.Of(definition).Declared.Last(placed => placed.Step.Type == "run");

                return () => Assert.Empty(WorkflowValidator.AgentMadeInputs(definition, deepest)!);
            },
            "the agent-made inputs of run steps at every depth");

    /// <summary>
    /// The model each reason step's own agent is made for is kept by the step's place, and the keys its model reads looked
    /// for with no step's words made where none is missing: a flow whose every level, 10, 1,000 and 100,000 deep, holds a
    /// reason step of tier balanced answers the deepest's model, one for each step, and no key missing from a slot that
    /// holds the tier's, in work and text linear in the depth. Red where the models are kept by each step's path, or each
    /// step's words are made before a key is found missing (WorkflowValidator.AgentModels, WorkflowValidator.MissingKeys).
    /// </summary>
    [Fact]
    public void TheModelsAndKeysOfReasonStepsAtEveryDepth_AreKeptByPlace_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(Nest(
                    size,
                    (level, inner) =>
                    [
                        Step(
                            Name("r", level),
                            "reason",
                            ("agent", Text("worker")),
                            ("tier", Text("balanced")),
                            ("prompt", Text("prompts/think.md")),
                            ("outputs", Text("schemas/think.json"))),
                        Map(("name", Text(Name("g", level))), ("steps", inner)),
                    ],
                    Step("leaf", "orient")));
                var deepest = FlowScope.Of(definition).Declared.Last(placed => placed.Step.Type == "reason");
                var providers = WorkflowValidatorTests.TwoModels()!;
                var slot = new DssHarness.Core.Secrets.AgentSlotPresent([], ["ZAI_API_KEY"], new Dictionary<string, string>(), []);

                return () =>
                {
                    var models = WorkflowValidator.AgentModels(definition, providers);

                    Assert.Equal(size, models.Count);
                    Assert.Equal("glm-5.3", models[deepest]);
                    Assert.Empty(WorkflowValidator.MissingKeys(definition, providers, slot));
                };
            },
            "the models and keys of reason steps at every depth");

    /// <summary>
    /// Each step that would read a key the slot lacks is said once for its provider, in work linear in the steps: of 10
    /// and 1,000 reason steps of tier balanced and a slot that holds no key, one need names them all, in the order
    /// declared. Red where a step's words are looked for again through every step said before (WorkflowValidator.MissingKeys).
    /// </summary>
    [Fact]
    public void TheStepsThatWouldReadAMissingKey_AreEachSaidOnce_InWorkLinearInThem()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Read(List([.. Enumerable.Range(1, size).Select(at => Step(
                    Name("r", at),
                    "reason",
                    ("agent", Text("worker")),
                    ("tier", Text("balanced")),
                    ("prompt", Text("prompts/think.md")),
                    ("outputs", Text("schemas/think.json"))))]));
                string[] steps = [.. Enumerable.Range(1, size).Select(at => $"step '{Name("r", at)}'")];
                var providers = WorkflowValidatorTests.TwoModels()!;
                var slot = new DssHarness.Core.Secrets.AgentSlotPresent([], [], new Dictionary<string, string>(), []);

                return () =>
                {
                    var need = Assert.Single(WorkflowValidator.MissingKeys(definition, providers, slot));

                    Assert.Equal("zai", need.Provider.Name);
                    Assert.Equal(["ZAI_API_KEY"], need.Missing);
                    Assert.Equal(steps, need.ReadBy);
                };
            },
            "the steps that would read a missing key");

    /// <summary>
    /// The model each agent is made for is the one the step that works in it runs on, found for every agent in one walk over
    /// the steps: 10 and 1,000 create-agent steps, each followed by a reason step of tier best that works in it,
    /// hold under providers whose default tier is another, and each answers that step's model, in work linear in them. Red
    /// where the step that works in an agent is looked for through every step for each agent (WorkflowValidator.MadeFor).
    /// </summary>
    [Fact]
    public void TheModelOfEachOfManyAgents_IsThatOfTheStepThatWorksInIt_InWorkLinearInTheAgents()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Advised(List(
                [
                    .. Enumerable.Range(1, size).SelectMany(at => new[]
                    {
                        Step(Name("make", at), "create-agent", ("agent", Text("implementer"))),
                        Step(
                            Name("r", at),
                            "reason",
                            ("agent", Text("implementer")),
                            ("tier", Text("best")),
                            ("prompt", Text("prompts/implement.md")),
                            ("outputs", Text("schemas/implement.json")),
                            ("access", Text("write")),
                            ("in", Text(Name("make", at))),
                            ("dependsOn", List(Text(Name("make", at))))),
                    }),
                ]));
                var providers = WorkflowValidatorTests.TwoModels()!;

                return () =>
                {
                    Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false, files: null, providers));

                    var models = WorkflowValidator.AgentModels(definition, providers);

                    Assert.Equal(size, models.Count);
                    Assert.All(models.Values, model => Assert.Equal("claude-fable-5-1", model));
                    Assert.Equal("claude-fable-5-1", models[definition.PlaceOf(Name("make", size))]);
                };
            },
            "the model of each of many agents");

    /// <summary>
    /// The model an agent nothing works in is made for, where no default tier gives one, is that of the first step that names
    /// its definition, found for every agent in one walk over the steps: 10 and 1,000 create-agent steps, each of a
    /// definition of its own that one reason step of tier best names, in work linear in them. Red where the step that names a
    /// definition is looked for through every step for each agent (WorkflowValidator.MadeFor).
    /// </summary>
    [Fact]
    public void TheModelOfEachOfManyAgentsNothingWorksIn_IsThatOfTheStepThatNamesItsDefinition_InWorkLinearInTheAgents()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Advised(List(
                [
                    .. Enumerable.Range(1, size).SelectMany(at => new[]
                    {
                        Step(Name("make", at), "create-agent", ("agent", Text(Name("a", at)))),
                        Step(
                            Name("r", at),
                            "reason",
                            ("agent", Text(Name("a", at))),
                            ("tier", Text("best")),
                            ("prompt", Text("prompts/implement.md")),
                            ("outputs", Text("schemas/implement.json"))),
                    }),
                ]));
                var providers = WorkflowValidatorTests.TwoModels(agentTier: null)!;

                return () =>
                {
                    var models = WorkflowValidator.AgentModels(definition, providers);

                    // Each create-agent step's, and each reason step's own agent, which only reads.
                    Assert.Equal(2 * size, models.Count);
                    Assert.All(models.Values, model => Assert.Equal("claude-fable-5-1", model));
                    Assert.Equal("claude-fable-5-1", models[definition.PlaceOf(Name("make", size))]);
                };
            },
            "the model of each of many agents nothing works in");

    /// <summary>
    /// The rules whose words a refusal begins with - what a step's search names, the effort its model takes - are asked
    /// once, their words made only where a problem says them: a flow whose every level, 10, 1,000 and 100,000 deep, holds
    /// a reason step that searches and names an effort its model takes is held to them with no step's path made, in work
    /// and text linear in the depth. Red where a step's words are made before a problem is found
    /// (WebSearchSources.TwiceProblems, AgentEffortRules.Problems).
    /// </summary>
    [Fact]
    public void TheSearchAndEffortOfReasonStepsAtEveryDepth_AreChecked_WithNoPathMade()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(Nest(
                    size,
                    (level, inner) =>
                    [
                        Step(
                            Name("r", level),
                            "reason",
                            ("agent", Text("worker")),
                            ("tier", Text("balanced")),
                            ("effort", Text("high")),
                            ("search", List(Text("web"))),
                            ("prompt", Text("prompts/think.md")),
                            ("outputs", Text("schemas/think.json"))),
                        Map(("name", Text(Name("g", level))), ("steps", inner)),
                    ],
                    Step("leaf", "orient")));
                var providers = WorkflowValidatorTests.TwoModels()!;

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false, files: null, providers));
            },
            "the search and effort of reason steps at every depth");

    /// <summary>
    /// What a handler asks of the groups around it - an always group it is inside, the group its redirect leaves - is found
    /// by one walk kept for every step: a flow whose every level, 10, 1,000 and 100,000 deep, holds a handler sending the
    /// run back to a step of the top level is held to the rules in work linear in the depth. Red where a handler walks out
    /// to the top level for either (WorkflowValidator.AlwaysAround, FlowScope.Tree.Holder).
    /// </summary>
    [Fact]
    public void HandlersAtEveryDepthSendingTheRunToTheTop_AreChecked_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                [
                    Step("top", "orient"),
                    .. Nest(
                        size,
                        (level, inner) =>
                        [
                            Step(Name("x", level), "orient"),
                            Step(Name("h", level), "orient", ("on", Map(("step", Text(Name("x", level))), ("outcome", Text("failure")))), ("then", Text("top"))),
                            Map(("name", Text(Name("g", level))), ("steps", inner)),
                        ],
                        Step("leaf", "orient")),
                ]));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "handlers at every depth sending the run to the top");

    /// <summary>
    /// A reason step that goes on with its own work is found to run again by what is around it, once for every step: a flow
    /// whose every level, 10, 1,000 and 100,000 deep, holds such a step, beside it a handler that sends the run back to
    /// another, no repeat around it and the whole sent back over by a handler at the top, holds in work linear in the depth.
    /// Red where each step walks out to the top for a repeat or a group sent back to, or the steps sent back to are looked
    /// for again for each step, through every handler
    /// (WorkflowValidator.RepeatAround, WorkflowValidator.RunsAgain, WorkflowValidator.SentBackTo).
    /// </summary>
    [Fact]
    public void StepsGoingOnWithTheirOwnWorkAtEveryDepth_AreFoundToRunAgain_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                [
                    .. Nest(
                        size,
                        (level, inner) =>
                        [
                            Map(("name", Text(Name("g", level))), ("steps", List(
                            [
                                Step(
                                    Name("r", level),
                                    "reason",
                                    ("agent", Text("thinker")),
                                    ("resume", Text(Name("r", level))),
                                    ("prompt", Text("prompts/think.md")),
                                    ("outputs", Text("schemas/think.json"))),
                                Step(Name("x", level), "orient"),
                                Step(Name("h", level), "orient", ("on", Map(("step", Text(Name("x", level))), ("outcome", Text("failure")))), ("then", Text(Name("x", level)))),
                                .. inner,
                            ]))),
                        ],
                        Step("leaf", "orient")),
                    Step("gate", "orient", ("dependsOn", List(Text(Name("g", 1))))),
                    Step("mend", "orient", ("on", Map(("step", Text("gate")), ("outcome", Text("failure")))), ("then", Text(Name("g", 1)))),
                ]));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "steps going on with their own work at every depth");

    /// <summary>
    /// The handler a read of <c>source</c> is inside is found once for every step: a handler at the top holding groups 10,
    /// 1,000 and 100,000 deep, a step at every level reading the ending that raised it, holds in work linear in the depth.
    /// Red where each read walks out to the handler (WorkflowValidator.ReadsFound.NearestHandler).
    /// </summary>
    [Fact]
    public void TheSourceReadAtEveryDepthOfAHandler_IsFound_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                    Step("gate", "orient"),
                    Map(
                        ("name", Text("mend")),
                        ("on", Map(("step", Text("gate")), ("outcome", Text("failure")))),
                        ("steps", Nest(
                            size,
                            (level, inner) =>
                            [
                                Step(Name("x", level), "orient", ("when", Text("source.code == 20"))),
                                Map(("name", Text(Name("g", level))), ("steps", inner)),
                            ],
                            Step("leaf", "orient"))))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the source read at every depth of a handler");

    /// <summary>
    /// The recovery a step's failure reaches is found once for every step: a flow whose every level, 10, 1,000 and 100,000
    /// deep, holds a step that gives its failure to the run's own recovery, past no use that declares one, holds in work
    /// linear in the depth. Red where each step walks out to the top for a use that declares a recovery
    /// (FlowScope.Tree.RecoveryReaching).
    /// </summary>
    [Fact]
    public void FailuresGivenToTheRecoveryAtEveryDepth_ReachIt_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(
                    Nest(
                        size,
                        (level, inner) =>
                        [
                            Step(Name("x", level), "orient", ("onFailure", Text("recover"))),
                            Map(("name", Text(Name("g", level))), ("steps", inner)),
                        ],
                        Step("leaf", "orient")),
                    Recovery());

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "failures given to the recovery at every depth");

    /// <summary>
    /// A loop that decides after one of its steps is held to its own steps alone: repeats each holding a step it decides
    /// after and the next repeat, which waits for that step, 10, 1,000 and 100,000 deep, hold in work linear in the depth.
    /// Red where each loop looks through every step of the definition for its own (WorkflowValidator.MembersOf).
    /// </summary>
    [Fact]
    public void LoopsThatDecideAfterAStepAtEveryDepth_AreHeldToTheirOwnSteps_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(Nest(
                    size,
                    (level, inner) =>
                    [
                        Step(Name("x", level), "orient"),
                        Map(
                            ("name", Text(Name("g", level))),
                            ("dependsOn", List(Text(Name("x", level)))),
                            ("repeat", Map(
                                ("until", Text($"{Name("x", level + 1)}.outcome == 'done'")),
                                ("maxIterations", Text("3")),
                                ("decideAfter", Text(Name("x", level + 1))))),
                            ("steps", inner)),
                    ],
                    Step(Name("x", size + 1), "orient")));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "loops that decide after a step at every depth");

    /// <summary>
    /// Each step of a wide loop is found to run before the one the loop decides after, or after it, by one look: a repeat
    /// of 10, 1,000 and 100,000 steps that each wait for the one before and come before the step it decides after, and as
    /// many that each wait for the one before and come after it, the loop reading what each of the earlier found, holds in
    /// work linear in them. Red where whether two steps wait for one another is walked to again for each
    /// (WorkflowValidator.WaitsFor).
    /// </summary>
    [Fact]
    public void EachStepOfAWideLoopThatDecidesAfterOne_IsFoundBeforeOrAfterIt_InWorkLinearInTheSteps()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                static YamlDotNet.RepresentationModel.YamlNode After(string name, string before) => Step(name, "orient", ("dependsOn", List(Text(before))));

                var definition = Advised(List(Map(
                    ("name", Text("loop")),
                    ("repeat", Map(
                        ("until", Text(string.Join(" && ", Enumerable.Range(1, size).Select(at => $"{Name("b", at)}.outcome == 'done'")))),
                        ("maxIterations", Text("3")),
                        ("decideAfter", Text("decide")))),
                    ("steps", List(
                    [
                        .. Enumerable.Range(1, size).Select(at => at == 1 ? Step(Name("b", at), "orient") : After(Name("b", at), Name("b", at - 1))),
                        After("decide", Name("b", size)),
                        .. Enumerable.Range(1, size).Select(at => After(Name("c", at), at == 1 ? "decide" : Name("c", at - 1))),
                    ])))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the steps of a wide loop that decides after one");

    /// <summary>
    /// Whether a step writes the tree a test step chooses its units by, and whether the workflow graphs a codebase, are
    /// each found once for every test step: a flow whose every level, 10, 1,000 and 100,000 deep, holds a test step that
    /// runs what its item's changes affect, the tree written and the graph made by the last two steps declared, holds in work
    /// linear in the depth. Red where either is looked for through every step for each test step
    /// (WorkflowValidator.WritesTheTreeOf, WorkflowValidator.Graphifies).
    /// </summary>
    [Fact]
    public void TestsOfAnItemsChangesAtEveryDepth_FindTheirTreeAndTheGraph_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                    Step("maker", "create-agent", ("agent", Text("implementer"))),
                    Map(
                        ("name", Text("deep")),
                        ("dependsOn", List(Text("maker"))),
                        ("steps", Nest(
                            size,
                            (level, inner) =>
                            [
                                Step(Name("t", level), "test", ("in", Text("maker")), ("filterFrom", Text("changes"))),
                                Map(("name", Text(Name("g", level))), ("steps", inner)),
                            ],
                            Step("leaf", "orient")))),
                    Step(
                        "implement",
                        "reason",
                        ("agent", Text("implementer")),
                        ("prompt", Text("prompts/implement.md")),
                        ("outputs", Text("schemas/implement.json")),
                        ("access", Text("write")),
                        ("in", Text("maker")),
                        ("dependsOn", List(Text("deep")))),
                    Step("graph", "graphify-codebase")));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "tests of an item's changes at every depth");

    /// <summary>
    /// What waits for a step an issue raises is found once for every such step: a flow of 10 and 1,000 steps each
    /// raised by a pre-existing issue, none waited for, holds in work linear in the steps. Red where each looks through every
    /// step for one that waits for it (WorkflowValidator.Referrers).
    /// </summary>
    [Fact]
    public void WhatWaitsForEachOfManyRaisedSteps_IsFound_InWorkLinearInTheSteps()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                var definition = Advised(
                    List(
                    [
                        .. Enumerable.Range(1, size).Select(at => Step(
                            Name("t", at),
                            "reason",
                            ("agent", Text("triage")),
                            ("prompt", Text("prompts/triage.md")),
                            ("outputs", Text("schemas/triage.json")),
                            ("raised", Text("preExisting")),
                            ("onAddress", Text("recover")))),
                    ]),
                    Recovery());

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "what waits for each of many raised steps");

    /// <summary>
    /// The step that plans an update and the group a work item is built in are walked to once, however many prompts read an
    /// update or a piece: 10, 1,000 and 100,000 prompts of a work-item group as many groups deep, each reading both, hold in
    /// work linear in them. Red where the path the amend block writes is walked again for each read
    /// (WorkflowValidator.Planner, WorkflowValidator.PieceRead).
    /// </summary>
    [Fact]
    public void ManyPromptsThatReadAnUpdateAndAPiece_FindBoth_InWorkLinearInThePrompts()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                static YamlDotNet.RepresentationModel.YamlMappingNode Reason(string name, string agent, string prompt, string outputs, params (string Key, YamlDotNet.RepresentationModel.YamlNode Value)[] keys)
                    => Step(name, "reason", [("agent", Text(agent)), ("prompt", Text(prompt)), ("outputs", Text(outputs)), .. keys]);

                var around = string.Join('.', Enumerable.Range(1, size).Select(level => Name("g", level)));
                var definition = Advised(
                    Nest(
                        size,
                        (level, inner) => [Map(("name", Text(Name("g", level))), ("steps", inner))],
                        Reason("plan", "planner", "prompts/plan.md", "schemas/plan.json"),
                        Step("check", "validate-plan", ("dependsOn", List(Text("plan"))), ("items", Text("plan.latest.items"))),
                        Step("plan-update", "reason", ("resume", Text("plan")), ("prompt", Text("prompts/plan-update.md")), ("outputs", Text("schemas/plan.json"))),
                        Map(
                            ("name", Text("items")),
                            ("dependsOn", List(Text("check"))),
                            ("forEach", Text("check.items")),
                            ("steps", List(
                            [
                                Step("item-agent", "create-agent", ("agent", Text("implementer"))),
                                Reason("implement", "implementer", "prompts/implement.md", "schemas/implement.json", ("access", Text("write")), ("in", Text("item-agent")), ("dependsOn", List(Text("item-agent")))),
                                Reason("redo", "implementer", "prompts/redo.md", "schemas/implement.json", ("access", Text("write")), ("in", Text("item-agent"))),
                                .. Enumerable.Range(1, size).Select(at => Reason(Name("r", at), "reader", "prompts/read.md", "schemas/read.json", ("dependsOn", List(Text("implement"))))),
                            ])))),
                    ("inputs", List(Map(("name", Text("request"))))),
                    ("amend", Map(
                        ("input", Text("request")),
                        ("step", Text($"{around}.plan-update")),
                        ("then", Text("check")),
                        ("scope", Text("plan.latest.scope")),
                        ("whenAddScope", Text($"{around}.items.implement")),
                        ("whenChangeScope", Text($"{around}.items.redo")),
                        ("whenRemoveScope", Text($"{around}.items.implement")))));

                return () => Assert.Empty(WorkflowValidator.Validate(
                    definition,
                    hasCommitTemplate: false,
                    (path, _) => path == "prompts/read.md" ? "For {update.cause}, the part {piece.kind}.\n" : null));
            },
            "many prompts that read an update and a piece");

    /// <summary>
    /// The texts a step reads are found through the uses around it once for each use: a workflow that declares a text using
    /// another, and that another, 10, 1,000 and 100,000 deep, a step of each reading the first's text, holds in work linear
    /// in the uses. Red where each read walks out through every use to the one that declares the text
    /// (WorkflowValidator.TextsAround).
    /// </summary>
    [Fact]
    public void ATextReadThroughUsesAtEveryDepth_IsFound_InWorkLinearInTheUses()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Used(
                    size,
                    level => (level == 1 ? "texts:\n  closure: texts/closure.md\n" : string.Empty)
                        + $"steps:\n  - name: {Name("think", level)}\n    type: reason\n    agent: thinker\n    prompt: prompts/think.md\n    outputs: schemas/think.json\n"
                        + (level == size ? string.Empty : Next(level)),
                    Advised(List(First("first"))));

                return () => Assert.Empty(WorkflowValidator.Validate(
                    definition,
                    hasCommitTemplate: false,
                    (path, _) => path == "prompts/think.md" ? "Close it at its home:\n{text.closure}\n" : null));
            },
            "a text read through uses at every depth");

    /// <summary>
    /// What fills an input of a used workflow is followed out through every use at any depth, whatever stack the check is
    /// asked on, in work linear in the uses: an input each of 10, 1,000 and 100,000 uses, each in the one before it, fills
    /// the next's with, read first by a step of the deepest, holds - typed, and followed for run.affectedTests, through each
    /// to the first's. Run in a child on a small stack, so red, an overflow's end among it, where either recurses on its
    /// caller's stack (WorkflowValidator.Yield, WorkflowValidator.AffectedRead).
    /// </summary>
    [Fact]
    public async Task AnInputFilledThroughUsesAtEveryDepth_IsFollowedOut_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(WorkflowValidatorDepthTests), nameof(AnInputFilledThroughUses), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AnInputFilledThroughUsesAtEveryDepth_IsFollowedOut_OnASmallStack"/>.</summary>
    internal static string AnInputFilledThroughUses() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Used(
                    size,
                    level => "inputs:\n  - name: go\n    kind: value\nsteps:\n"
                        + (level == size ? "  - name: leaf\n    type: orient\n    when: input.go\n" : $"{Next(level)}    with:\n      go: input.go\n"),
                    Advised(List(Step("look", "orient"), First("first", ("dependsOn", List(Text("look"))), ("with", Map(("go", Text("look.outcome == \"done\""))))))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "an input filled through uses at every depth");
        return "held";
    });

    /// <summary>
    /// What an output of a used workflow is declared from is followed in through every use at any depth, whatever stack the
    /// check is asked on, in work linear in the uses: an output each of 10, 1,000 and 100,000 uses, each in the one before
    /// it, declares from the next's, read first by a step beside the first use, holds - typed, and followed for
    /// run.affectedTests, through each to the deepest's. Run in a child on a small stack, so red, an overflow's end among it,
    /// where either recurses on its caller's stack (WorkflowValidator.Yield, WorkflowValidator.AffectedRead).
    /// </summary>
    [Fact]
    public async Task AnOutputDeclaredThroughUsesAtEveryDepth_IsFollowedIn_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(WorkflowValidatorDepthTests), nameof(AnOutputDeclaredThroughUses), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AnOutputDeclaredThroughUsesAtEveryDepth_IsFollowedIn_OnASmallStack"/>.</summary>
    internal static string AnOutputDeclaredThroughUses() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Used(
                    size,
                    level => $"outputs:\n  - name: went\n    from: {(level == size ? "does.outcome == \"done\"" : $"{Name("next", level)}.went")}\nsteps:\n"
                        + (level == size ? "  - name: does\n    type: orient\n" : Next(level)),
                    Advised(List(First("first"), Step("gate", "orient", ("dependsOn", List(Text("first"))), ("when", Text("first.went"))))));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "an output declared through uses at every depth");
        return "held";
    });

    /// <summary>
    /// What a step's items yield is followed through every step they name at any depth, whatever stack the check is asked
    /// on, in work linear in the steps: of 10, 1,000 and 100,000 plan checks each checking the items of the one declared
    /// after it - each refused for that, and for nothing else - the first's are typed for a step that reads them through
    /// every check to the last's. Run in a child on a small stack, so red, an overflow's end among it, where the typing
    /// recurses on its caller's stack (WorkflowValidator.Yield).
    /// </summary>
    [Fact]
    public async Task TheItemsOfPlanChecksDeclaredLastFirst_AreTypedThroughEach_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(WorkflowValidatorDepthTests), nameof(TheItemsOfPlanChecks), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="TheItemsOfPlanChecksDeclaredLastFirst_AreTypedThroughEach_OnASmallStack"/>.</summary>
    internal static string TheItemsOfPlanChecks() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                [
                    Step("plan", "reason", ("agent", Text("planner")), ("prompt", Text("prompts/plan.md")), ("outputs", Text("schemas/plan.json"))),
                    .. Enumerable.Range(1, size).Select(at => Step(
                        Name("v", at),
                        "validate-plan",
                        ("dependsOn", List(Text("plan"))),
                        ("items", Text(at == size ? "plan.latest.items" : $"{Name("v", at + 1)}.items")))),
                    Step("gate", "orient", ("dependsOn", List(Text(Name("v", 1)))), ("when", Text($"!empty({Name("v", 1)}.items)"))),
                ]));
                var refused = Enumerable.Range(1, size - 1)
                    .Select(at => $"'{Name("v", at)}.items' reads '{Name("v", at + 1)}.items', which no step before '{Name("v", at)}', no input and no param provides")
                    .ToList();

                return () => Assert.Equal(refused, WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            "the items of plan checks declared last first");
        return "held";
    });

    /// <summary>
    /// What a forEach's item is taken from is followed out through every forEach around it at any depth, whatever stack it
    /// is asked on, in work linear in the groups: a run step in 10, 1,000 and 100,000 groups, each running its steps for
    /// each part of the item of the one around it and the first for what an agent planned, gives its runner an input of the
    /// deepest item, said made by an agent. Run in a child on a small stack, so red, an overflow's end among it, where who
    /// made an item is followed on its caller's stack (WorkflowValidator.AgentMadeExpression).
    /// </summary>
    [Fact]
    public async Task AnItemOfAnItemAtEveryDepth_IsFollowedOutToTheAgentThatMadeIt_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(WorkflowValidatorDepthTests), nameof(AnItemOfAnItem), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AnItemOfAnItemAtEveryDepth_IsFollowedOutToTheAgentThatMadeIt_OnASmallStack"/>.</summary>
    internal static string AnItemOfAnItem() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(List(
                [
                    Step("plan", "reason", ("agent", Text("planner")), ("prompt", Text("prompts/plan.md")), ("outputs", Text("schemas/plan.json"))),
                    .. Nest(
                        size,
                        (level, inner) =>
                        [
                            Map(
                                ("name", Text(Name("g", level))),
                                ("forEach", Text(level == 1 ? "plan.latest.parts" : "item.parts")),
                                ("steps", inner)),
                        ],
                        Step("probe", "run", ("runner", Text("probe")), ("inputs", Map(("size", Text("{item.size}")))))),
                ]));
                var deepest = FlowScope.Of(definition).All.Single(place => place.Name == "probe");

                return () => Assert.Equal(["size"], WorkflowValidator.AgentMadeInputs(definition, deepest)!);
            },
            "an item of an item at every depth");
        return "held";
    });

    /// <summary>
    /// Where a value that may be either of two holds the affected tests is found at any depth, whatever stack it is asked
    /// on, in work linear in the depth: two uses of one workflow that declares two outputs, each the next use's output read
    /// whole, 10, 1,000 and 100,000 deep - so each place in it is reached two ways at each level - and an input filled with
    /// either of the two. Held first at 4, 8 and 12, where work that doubles with each level shows. Run in a child on a small
    /// stack, so red, an overflow's end among it, where the places are followed on their caller's stack
    /// (AskedOnce), or where either place is gone through once for each way to it
    /// (WorkflowValidator.AffectedPlace.Together).
    /// </summary>
    [Fact]
    public async Task WhereEitherOfTwoDeepValuesHoldsTheAffectedTests_IsFound_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(WorkflowValidatorDepthTests), nameof(WhereEitherOfTwoDeepValuesHoldsThem), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="WhereEitherOfTwoDeepValuesHoldsTheAffectedTests_IsFound_OnASmallStack"/>.</summary>
    internal static string WhereEitherOfTwoDeepValuesHoldsThem() => SmallStack.Run(() =>
    {
        static Action Found(int size)
        {
            var definition = Used(
                size,
                level => level == size
                    ? "outputs:\n  - name: x\n    from: run.affectedTests\n  - name: y\n    from: run.affectedTests\nsteps:\n  - name: look\n    type: orient\n"
                    : $"outputs:\n  - name: x\n    from: {Name("next", level)}\n  - name: y\n    from: {Name("next", level)}\nsteps:\n{Next(level)}",
                Advised(List(
                    First("a"),
                    First("b"),
                    Map(("name", Text("tail")), ("use", Text("./tail/tail.yml")), ("dependsOn", List(Text("a"), Text("b"))), ("with", Map(("either", Text("a ?? b"))))))),
                ("flow/tail/tail.yml", "name: tail\ninputs:\n  - name: either\n    kind: value\nsteps:\n  - name: look\n    type: orient\n"));

            return () =>
            {
                var place = WorkflowValidator.AffectedKept(definition, definition.PlaceOf("tail")).Inputs!.Member("either");

                for (var level = 1; level <= size; level++)
                {
                    place = place!.Member(level % 2 == 0 ? "x" : "y");
                }

                Assert.Same(WorkflowValidator.AffectedPlace.AffectedTests, place);
            };
        }

        LinearWork.Holds(Found, 4, "where either of two values a few uses deep holds the affected tests");
        LinearWork.HoldsAtAnySize(Found, "where either of two deep values holds the affected tests");
        return "held";
    });

    /// <summary>
    /// What a value that may be any of several holds under a name is asked of each of them once, at any depth and whatever
    /// stack it is asked on: 10, 1,000 and 100,000 uses, each in the one before it and each declaring an output that may be
    /// what a step of it holds or the next's, and another that reads a member of the next's, each find the affected tests
    /// under it, in work linear in the uses. Run in a child on a small stack, so red, an overflow's end among it, where the
    /// values are asked again for each read, or on their caller's stack (Walks.Joined.OfEach).
    /// </summary>
    [Fact]
    public async Task AMemberOfWhatMayBeAnyOfManyValues_IsFoundOnceInEach_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(WorkflowValidatorDepthTests), nameof(AMemberOfWhatMayBeAnyOfMany), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AMemberOfWhatMayBeAnyOfManyValues_IsFoundOnceInEach_OnASmallStack"/>.</summary>
    internal static string AMemberOfWhatMayBeAnyOfMany() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                static string One(int level) => $"  - name: {Name("one", level)}\n    use: ../leaf/leaf.yml\n";

                var definition = Used(
                    size,
                    level => level == size
                        ? $"outputs:\n  - name: any\n    from: {Name("one", level)}\nsteps:\n{One(level)}"
                        : $"outputs:\n  - name: any\n    from: {Name("one", level)} ?? {Name("next", level)}.any\n  - name: told\n    from: {Name("next", level)}.any.told\nsteps:\n{One(level)}{Next(level)}",
                    Advised(List(First("first"))),
                    ("flow/leaf/leaf.yml", "name: leaf\noutputs:\n  - name: told\n    from: run.affectedTests\nsteps:\n  - name: look\n    type: orient\n"));

                return () => Assert.Same(WorkflowValidator.AffectedPlace.AffectedTests, WorkflowValidator.AffectedKept(definition, definition.PlaceOf("first")).Outputs!.Member("told"));
            },
            "a member of what may be any of many values");
        return "held";
    });

    /// <summary>
    /// <paramref name="flow"/>, resolved over <paramref name="depth"/> workflows, p0000001 on, each the text
    /// <paramref name="file"/> writes of its level after its name, and <paramref name="others"/> beside them: one that uses
    /// the workflow of the level below it (<see cref="Next"/>) nests the uses as deep as the levels go.
    /// </summary>
    /// <param name="depth">How many workflows.</param>
    /// <param name="file">A workflow's text after its name, given its level, from 1.</param>
    /// <param name="flow">The flow, whose steps use the first of them (<see cref="First"/>).</param>
    /// <param name="others">Other workflows' files, each by its path and whole.</param>
    private static WorkflowDefinition Used(int depth, Func<int, string> file, WorkflowDefinition flow, params (string Path, string Text)[] others)
    {
        var files = Enumerable.Range(1, depth)
            .Select(level => (Path: $"flow/{Name("p", level)}/{Name("p", level)}.yml", Text: $"name: {Name("p", level)}\n{file(level)}"))
            .Concat(others)
            .ToDictionary(each => each.Path, each => each.Text, StringComparer.Ordinal);
        var (definition, problems) = WorkflowResolver.Resolve(flow, "flow", path => files.GetValueOrDefault(path));

        Assert.Empty(problems);
        return definition;
    }

    /// <summary>The step, as a workflow file writes it, of the workflow at <paramref name="level"/> that uses the one at the level below it.</summary>
    private static string Next(int level) => $"  - name: {Name("next", level)}\n    use: ../{Name("p", level + 1)}/{Name("p", level + 1)}.yml\n";

    /// <summary>The step <paramref name="name"/> of the flow that uses the first workflow (<see cref="Used"/>), with <paramref name="keys"/> after the two.</summary>
    private static YamlDotNet.RepresentationModel.YamlMappingNode First(string name, params (string Key, YamlDotNet.RepresentationModel.YamlNode Value)[] keys)
        => Map([("name", Text(name)), ("use", Text($"./{Name("p", 1)}/{Name("p", 1)}.yml")), .. keys]);
}
