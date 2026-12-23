using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// Who gives a workflow's run step's input, read from what its template reads, by the definition's one reading of its
/// references (<see cref="WorkflowValidator.AgentMadeInputs"/>): an input that reads anything an agent may have produced is
/// an agent's, held as an agent's call's value is; one that reads the person's own configuration alone is not.
/// </summary>
public sealed class WorkflowAgentMadeInputsTests
{
    /// <summary>
    /// Read where the step sits: text as written, the run's input, a param, the run's name, standing and counts, its later
    /// filterFrom and a run fact are the person's own; a step's output, the run's record of affected tests, the run read
    /// whole, its texts and the bar are an agent's - and a placeholder is read as the engine fills it, an expression whole,
    /// so a read after '??' counts as surely as one before it. A work item is what its forEach yields, read where the group
    /// sits, through every forEach around it: a list of the run's input is the person's, a step's output an agent's.
    /// </summary>
    [Fact]
    public void ARunStepsInput_IsAnAgentsWhereItsTemplateReadsWhatAnAgentMayHaveProduced()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: area
              - name: areas
            params:
              - name: depth
                default: '2'
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: probe
                type: run
                runner: probe
                inputs:
                  written: as written
                  area: '{input.area}'
                  depth: '{param.depth} of {run.name}, {run.status} after {run.passedOver}, visit {visit}'
                  later: '{run.laterFilterFrom}'
                  tree: '{worktree}'
                  size: '{plan.size}'
                  either: '{input.area ?? plan.size}'
                  affected: '{run.affectedTests}'
                  whole: '{run}'
                  ran: '{run.ran}'
                  bar: '{recommendations}'
              - name: areas
                forEach: input.areas
                steps:
                  - name: parts
                    forEach: item.parts
                    steps:
                      - name: shape
                        type: run
                        runner: probe
                        inputs:
                          part: '{item}'
                          index: '{index} of {iteration}'
              - name: work
                forEach: plan.items
                steps:
                  - name: shape
                    type: run
                    runner: probe
                    inputs:
                      item: '{item.name}'
            """);

        Assert.Equal(["size", "either", "affected", "whole", "ran", "bar"], WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("probe")));
        Assert.Empty(WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("areas.parts.shape"))!);
        Assert.Equal(["item"], WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("work.shape")));
        Assert.Null(WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("plan")));
        Assert.Null(WorkflowValidator.AgentMadeInputs(definition, null));
    }

    /// <summary>
    /// Who gives each run step's inputs is read once for the definition, the first time any step's is asked, and kept with
    /// it: asking it of every run step of a flow takes the one check of the definition, work linear in its steps - never a
    /// check of the definition for each step a run runs.
    /// </summary>
    [Fact]
    public void EveryRunStepsAgentMadeInputs_AreReadOnceForTheDefinition_InWorkLinearInItsSteps()
    {
        LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(index => $"s{index:D4}").ToList();
                string[] lines =
                [
                    "name: flow",
                    "steps:",
                    "  - name: plan",
                    "    type: reason",
                    "    agent: planner",
                    "    prompt: prompts/plan.md",
                    "    outputs: schemas/plan.json",
                    .. names.SelectMany(name => new[] { $"  - name: {name}", "    type: run", "    runner: probe", "    inputs:", "      size: '{plan.size}'", "      area: as written" }),
                ];
                var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", string.Join('\n', lines));

                return () =>
                {
                    foreach (var name in names)
                    {
                        Assert.Equal(["size"], WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf(name)));
                    }
                };
            },
            10,
            "every run step's agent-made inputs asked");
    }

    /// <summary>
    /// What a run step's inputs read is found once for the definition however deep the step sits: steps under a chain of
    /// forEach groups, each group's item read from the one around it, inside a used workflow whose inputs each step reads -
    /// one filled with a template of many reads - take work linear in the definition, steps and depth grown together. Each
    /// group's item, each value the use fills an input with, the nearest group and use of each place a read sits, and the
    /// used workflow's inputs by name are found once, never again for each step that reads them.
    /// </summary>
    [Fact]
    public void AgentMadeInputsUnderNestedGroupsInAUse_AreFoundOnce_InWorkLinearInTheDefinition()
    {
        LinearWork.Holds(
            size =>
            {
                var groups = Enumerable.Range(0, size).Select(index => $"g{index:D4}").ToList();
                var part = new List<string> { "name: part", "inputs:", "  - name: items", "    kind: value", "  - name: told" };

                part.AddRange(Enumerable.Range(0, size).SelectMany(index => new[] { $"  - name: c{index:D4}", "    kind: value", "    default: \"'x'\"" }));
                part.Add("steps:");

                var indent = string.Empty;

                foreach (var group in groups)
                {
                    part.AddRange([$"{indent}  - name: {group}", $"{indent}    forEach: {(indent.Length == 0 ? "input.items" : "item.parts")}", $"{indent}    steps:"]);
                    indent += "    ";
                }

                part.AddRange(Enumerable.Range(0, size).SelectMany(index => new[]
                {
                    $"{indent}  - name: s{index:D4}",
                    $"{indent}    type: run",
                    $"{indent}    runner: probe",
                    $"{indent}    inputs:",
                    $"{indent}      size: '{{item.size}}'",
                    $"{indent}      told: '{{input.told}}'",
                    $"{indent}      kept: '{{input.c{index:D4}}}'",
                }));

                string[] flow =
                [
                    "name: flow",
                    "params:",
                    "  - name: depth",
                    "    default: '2'",
                    "steps:",
                    "  - name: plan",
                    "    type: reason",
                    "    agent: planner",
                    "    prompt: prompts/plan.md",
                    "    outputs: schemas/plan.json",
                    "  - name: part",
                    "    use: ./part/part.yml",
                    "    with:",
                    "      items: plan.items",
                    $"      told: '{string.Concat(Enumerable.Repeat("{param.depth}", size))}{{plan.size}}'",
                ];
                var files = new Dictionary<string, string>(StringComparer.Ordinal) { ["flow/part/part.yml"] = string.Join('\n', part) };
                var (definition, problems) = WorkflowResolver.Resolve(
                    WorkflowFileParser.Parse("workflows/flow/flow.yml", string.Join('\n', flow)),
                    "flow",
                    path => files.GetValueOrDefault(path));

                Assert.Empty(problems);

                var first = FlowScope.Of(definition).Declared.First(placed => placed.Step.Type == "run");

                return () => Assert.Equal(["size", "told"], WorkflowValidator.AgentMadeInputs(definition, first));
            },
            10,
            "the agent-made inputs of run steps under nested groups in a use");
    }

    /// <summary>
    /// The work-item group's item may be handed it by a plan update - the planner's own item in the place of one its
    /// forEach yields - so a read of it is an agent's whatever the forEach reads; without the amend that makes the group
    /// one, the same read is what the forEach reads, here the run's input.
    /// </summary>
    [Fact]
    public void TheWorkItemGroupsItem_IsAnAgentsWhateverItsForEachReads()
    {
        const string Flow = """
            name: flow
            inputs:
              - name: ask
              - name: areas
            steps:
              - name: replan
                type: reason
                agent: planner
                prompt: prompts/update.md
                outputs: schemas/update.json
              - name: work
                forEach: input.areas
                steps:
                  - name: build
                    type: orient
                  - name: shape
                    type: run
                    runner: probe
                    inputs:
                      item: '{item}'
            """;

        var amended = WorkflowFileParser.Parse("workflows/flow/flow.yml", Flow + """

            amend:
              input: ask
              before: work
              step: replan
              scope: 'replan.scope'
              whenAddScope: work.build
              whenChangeScope: work.build
              whenRemoveScope: work.build
            """);

        var unamended = WorkflowFileParser.Parse("workflows/flow/flow.yml", Flow);

        Assert.Equal(["item"], WorkflowValidator.AgentMadeInputs(amended, amended.PlaceOf("work.shape")));
        Assert.Empty(WorkflowValidator.AgentMadeInputs(unamended, unamended.PlaceOf("work.shape"))!);
    }

    /// <summary>
    /// A used workflow's input is what its use filled it with, read where the use sits, as the run reads it when the use
    /// opens: a template or an expression reading a step's output is an agent's, one reading the run's input or a param is
    /// not, nor a file or a step of the used workflow's own directory, nor a default the used workflow writes - and a use
    /// inside a use reads the outer use's inputs as that use filled them, an agent's two uses down as surely as one.
    /// </summary>
    [Fact]
    public void AUsedWorkflowsInput_IsWhatItsUseFilledItWith_ReadWhereTheUseSits()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                inputs:
                  - name: told
                  - name: area
                  - name: size
                    kind: value
                  - name: depth
                    kind: value
                  - name: notes
                    kind: file
                    default: notes.md
                  - name: fallback
                    kind: value
                    default: "'quick'"
                steps:
                  - name: shape
                    type: run
                    runner: probe
                    inputs:
                      told: '{input.told}'
                      area: '{input.area}'
                      size: '{input.size}'
                      depth: '{input.depth}'
                      notes: '{input.notes}'
                      fallback: '{input.fallback}'
                  - name: inner
                    use: ../inner/inner.yml
                    with:
                      carried: input.size
                      kept: input.area
                """,
            ["flow/inner/inner.yml"] = """
                name: inner
                inputs:
                  - name: carried
                    kind: value
                  - name: kept
                    kind: value
                steps:
                  - name: last
                    type: run
                    runner: probe
                    inputs:
                      carried: '{input.carried}'
                      kept: '{input.kept}'
                """,
        };
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                inputs:
                  - name: area
                params:
                  - name: depth
                    default: '2'
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: part
                    use: ./part/part.yml
                    with:
                      told: 'the plan says {plan.size}'
                      area: '{input.area}'
                      size: plan.size
                      depth: param.depth
                """),
            "flow",
            path => files.GetValueOrDefault(path));

        Assert.Empty(problems);
        Assert.Equal(["told", "size"], WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("part.shape")));
        Assert.Equal(["carried"], WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("part.inner.last")));
    }

    /// <summary>
    /// A use's own forEach reads the item of the group around the use, by the check's one reading of which group's item a
    /// key reads (<c>WorkflowValidator.ItemGroup</c>): the item the use hands its workflow through its with is an agent's
    /// where the group around the use runs over a step's output, and the person's own where it runs over the run's input.
    /// </summary>
    [Fact]
    public void TheItemAUsesForEachReads_IsThatOfTheGroupAroundIt_ForWhoGaveIt()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                inputs:
                  - name: piece
                    kind: value
                steps:
                  - name: shape
                    type: run
                    runner: probe
                    inputs:
                      piece: '{input.piece}'
                """,
        };
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                inputs:
                  - name: areas
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: areas
                    forEach: input.areas
                    steps:
                      - name: part
                        use: ./part/part.yml
                        forEach: item.parts
                        with:
                          piece: item
                  - name: work
                    forEach: plan.items
                    steps:
                      - name: part
                        use: ./part/part.yml
                        forEach: item.parts
                        with:
                          piece: item
                """),
            "flow",
            path => files.GetValueOrDefault(path));

        Assert.Empty(problems);
        Assert.Empty(WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("areas.part.shape"))!);
        Assert.Equal(["piece"], WorkflowValidator.AgentMadeInputs(definition, definition.PlaceOf("work.part.shape")));
    }
}
