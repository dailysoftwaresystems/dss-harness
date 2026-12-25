using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Tests;

/// <summary>
/// How a workflow's definition file is read: strict as an action file is, every key checked against the table that
/// owns it, every problem found reported together with the line it was read at, and nothing set that nothing reads.
/// </summary>
public sealed class WorkflowFileParserTests
{
    /// <summary>Where every file of these tests is said to have been read from.</summary>
    private const string FilePath = "workflows/implementation/implementation.yml";

    /// <summary>Parses <paramref name="text"/>, answering its refusal rather than throwing it.</summary>
    private static WorkflowDefinition? Parse(string text)
    {
        try
        {
            return WorkflowFileParser.Parse(FilePath, text);
        }
        catch (HarnessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every problem the refusal of <paramref name="text"/> lists, one to a line under its header, as the refusal's own
    /// layout lays them out: the header and the layout are held once, by the test that pins them.
    /// </summary>
    private static IReadOnlyList<string> Problems(string text)
    {
        var refusal = Assert.Throws<HarnessException>(() => WorkflowFileParser.Parse(FilePath, text));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);

        return refusal.Message.Split(Environment.NewLine).Skip(1).Select(line => line.TrimStart(' ', '-', ' ')).ToList();
    }

    /// <summary>
    /// YAML refuses a key written twice only where both are written alike; one tagged apart (!!str) comes through, and is
    /// refused here by name - a step's key, a kind an answers map names, and a name a map of values gives - never read in
    /// place of nothing, and never the tool's own failure.
    /// </summary>
    [Fact]
    public void AKeyWrittenTwice_TaggedApart_IsRefusedByName()
    {
        Assert.Equal(
            [
                "line 3, column 3: answers names the kind 'loopBound' more than once",
                "line 9, column 5: 'name' is written twice in a step; a key is one value",
                "line 15, column 7: run.answers names the kind 'loopBound' more than once",
                "line 21, column 7: 'run.inputs' names 'count' more than once",
            ],
            Problems(
                """
                name: x
                answers:
                  loopBound:
                    answer: fail
                  !!str loopBound:
                    answer: accept
                steps:
                  - name: build
                    !!str name: other
                    type: build
                  - name: run
                    type: run
                    runner: r
                    answers:
                      loopBound:
                        answer: fail
                      !!str loopBound:
                        answer: accept
                    inputs:
                      count: '1'
                      !!str count: '2'
                """));
    }

    /// <summary>
    /// An effort is one level, for every model the owner may run on, or a map whose keys are <c>all</c> and models'
    /// codes: the map is read as written, a code twice in it is refused, and a map with no entry is refused as a key
    /// given nothing - on a step, the advisor and the reporter alike.
    /// </summary>
    [Fact]
    public void AnEffort_IsOneLevelOrAMapOfAllAndModelsCodes()
    {
        var step = Parse("""
            name: x
            steps:
              - name: plan
                type: reason
                agent: thinker
                tier: best
                effort:
                  all: xhigh
                  glm-5.3: max
                prompt: prompts/think.md
                outputs: schemas/think.json
            """);

        Assert.NotNull(step);
        Assert.Null(step!.Steps[0].Effort);
        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["all"] = "xhigh", ["glm-5.3"] = "max" }, step.Steps[0].EffortByModel);

        // One level reads as one level: the map is null, and effort holds it.
        var one = Parse("""
            name: x
            steps:
              - name: plan
                type: reason
                agent: thinker
                tier: best
                effort: high
                prompt: prompts/think.md
                outputs: schemas/think.json
            """);

        Assert.NotNull(one);
        Assert.Equal("high", one!.Steps[0].Effort);
        Assert.Null(one.Steps[0].EffortByModel);

        // A code twice in the map, and a map with no entry: each refused, and the advisor takes the same forms.
        Assert.Equal(
            [
                "line 9, column 7: 'plan.effort' names 'glm-5.3' more than once",
                "line 15, column 11: 'advisor.effort' holds no entry; a map of efforts names all or a model's code, each with the level it runs at",
            ],
            Problems(
                """
                name: x
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    effort:
                      all: high
                      glm-5.3: max
                      !!str glm-5.3: low
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  effort: {}
                """));
    }

    /// <summary>
    /// A test step's filterWhen is an expression key, read as written, never a template; its filter a list written out or
    /// an expression that yields one; and its affected and noTests templates, read as written.
    /// </summary>
    [Fact]
    public void ATestStepsFilterWhen_IsAnExpressionKey_AndItsFilterAListOrAnExpression()
    {
        var step = Parse("""
            name: x
            steps:
              - name: verify
                type: test
                filter: 'union(item.tests, run.affectedTests)'
                filterWhen: "input.finalTests == 'affected'"
                affected: '{item.name}'
                noTests: '{item.noTests}'
              - name: listed
                type: test
                filter: [Parser, Lexer]
            """);

        Assert.NotNull(step);
        Assert.Equal("input.finalTests == 'affected'", step!.Steps[0].FilterWhen);
        Assert.Empty(step.Steps[0].Filter!.Written);
        Assert.Equal("union(item.tests, run.affectedTests)", step.Steps[0].Filter!.Expression);
        Assert.Equal("{item.name}", step.Steps[0].Affected);
        Assert.Equal("{item.noTests}", step.Steps[0].NoTests);
        Assert.Equal(["Parser", "Lexer"], step.Steps[1].Filter!.Written);
        Assert.Null(step.Steps[1].Filter!.Expression);
    }

    /// <summary>
    /// A test step's filter given empty is refused, as an empty list of any key is: no unit would run no test, and no
    /// filter at all runs every test.
    /// </summary>
    [Fact]
    public void ATestStepsFilterGivenEmpty_IsRefused()
    {
        Assert.Equal(
            ["line 5, column 13: 'verify.filter' is given empty, which is never read as every test of its legs: name the units it runs, or leave the key out for every test of its legs."],
            Problems(
                """
                name: x
                steps:
                  - name: verify
                    type: test
                    filter: []
                """));
    }

    /// <summary>
    /// A step is raised by a pre-existing issue or by a question answered with a plan and by nothing else, and sends an issue
    /// to fix to the recovery and nowhere else: any other value of raised or onAddress is refused, naming those it takes.
    /// </summary>
    [Fact]
    public void RaisedAndOnAddress_TakeTheirOwnValuesAlone()
    {
        Assert.Equal(
            [
                "'triage.raised' is 'failure', which is none of 'preExisting', 'plan'.",
                "'triage.onAddress' is 'pause', which is none of 'recover'.",
            ],
            Problems(
                """
                name: x
                steps:
                  - name: triage
                    type: reason
                    agent: pre-existing-triage
                    prompt: prompts/pre-existing.md
                    outputs: schemas/pre-existing.json
                    raised: failure
                    onAddress: pause
                """));
    }

    /// <summary>The least a file can be: a name and one step, which the whole of the model reads back.</summary>
    [Fact]
    public void TheLeastAFileCanBe_IsANameAndOneStep()
    {
        var parsed = Parse(
            """
            name: default
            steps:
              - name: orient
                type: orient
            """);

        Assert.NotNull(parsed);
        Assert.Equal("default", parsed!.Name);
        Assert.Equal("orient", Assert.Single(parsed.Steps).Name);
        Assert.Equal("orient", parsed.Steps[0].Type);
    }

    /// <summary>
    /// A refusal names the file and counts its problems, then lists each on a line of its own, so that a person reads
    /// every problem of the file at once and knows how many there are before reading them.
    /// </summary>
    [Fact]
    public void ARefusal_NamesTheFile_CountsItsProblems_AndListsEachOnALineOfItsOwn()
    {
        var refusal = Assert.Throws<HarnessException>(() => WorkflowFileParser.Parse(FilePath, "description: nothing\n"));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Equal(
            $"'{FilePath}' has 2 problem(s):{Environment.NewLine}"
                + $"  - the file names no 'name'; a workflow's name is its directory's and its file's, said again in the file so a copied directory cannot pass as the workflow it was copied from{Environment.NewLine}"
                + "  - the file declares no 'steps'; a workflow that runs nothing is a file whose run reports success having done no work.",
            refusal.Message);

        var single = Assert.Throws<HarnessException>(() => WorkflowFileParser.Parse(FilePath, "name: default\n"));

        Assert.Equal(
            $"'{FilePath}' has 1 problem(s):{Environment.NewLine}  - the file declares no 'steps'; a workflow that runs nothing is a file whose run reports success having done no work.",
            single.Message);
    }

    [Fact]
    public void AnUnknownKey_IsRefusedWithTheLineItWasReadAt_AndEveryKnownKey()
    {
        var problems = Problems(
            """
            name: default
            maximReasoningAgents: 4
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(
            ["line 2, column 1: 'maximReasoningAgents' is not a key of the file's top level. Known: 'name', 'description', 'maxReasoningAgents', 'maxParallelProcesses', 'maxOpenAgents', 'maxRetries', 'backoffSeconds', 'maxInstances', 'pushCheckpoints', 'handoffSeconds', 'priority', 'budget', 'recommendations', 'texts', 'advisor', 'reporter', 'amend', 'answers', 'inputs', 'params', 'outputs', 'steps', 'recover', 'codebaseGraph'."],
            problems);
    }

    /// <summary>
    /// A key written twice is refused by YAML itself, as a file that does not read: the second would quietly take the
    /// first's place, and which value ran would depend on where each sat in the file. An answer's kind is such a key, so
    /// a kind answered twice is refused the same way.
    /// </summary>
    [Fact]
    public void AKeyWrittenTwice_IsRefusedRatherThanSilentlyTakingTheLast()
    {
        var problems = Problems(
            """
            name: default
            name: other
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(["line 2, column 1: the file is not valid YAML (Duplicate key name)."], problems);

        var answered = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
                answers:
                  pause: go
                  pause: stop
            """);

        Assert.Equal(["line 7, column 7: the file is not valid YAML (Duplicate key pause)."], answered);
    }

    /// <summary>
    /// The file is one YAML document whose top level is a mapping of keys: an empty file, several documents and a top
    /// level of any other shape are each refused, before any key is read.
    /// </summary>
    [Fact]
    public void TheFile_IsOneDocument_WhoseTopLevelIsAMapping()
    {
        Assert.Equal(["the file is empty."], Problems(string.Empty));
        Assert.Equal(
            ["the file holds 2 YAML documents; a workflow's definition holds one, so that nothing has to decide which of them a run ran."],
            Problems("name: default\n---\nname: other\n"));
        Assert.Equal(["line 1, column 1: the file's top level is not a mapping of keys."], Problems("- name: default\n"));
    }

    /// <summary>
    /// Each name a list of inputs, params or outputs declares is one value: a name declared twice is refused where the
    /// second sits, since what everything reads it as would otherwise depend on where it sat in the file.
    /// </summary>
    [Fact]
    public void ADeclaredName_IsDeclaredOnce()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: request
              - name: request
            params:
              - name: rounds
              - name: rounds
            outputs:
              - name: title
                from: 'orient.title'
              - name: title
                from: 'orient.title'
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(
            [
                "line 4, column 5: 'inputs' names 'request' more than once; a name is one value, and a second would leave what everything reads it as depending on where it sat in the file.",
                "line 7, column 5: 'params' names 'rounds' more than once; a name is one value, and a second would leave what everything reads it as depending on where it sat in the file.",
                "line 11, column 5: 'outputs' names 'title' more than once; a name is one value, and a second would leave what everything reads it as depending on where it sat in the file.",
            ],
            problems);
    }

    /// <summary>
    /// Each name a list of inputs, params or outputs declares is looked up among those before it by its key: a file of
    /// 1,000, 2,000 and 3,000 inputs, as many params and as many outputs, each named once, is read whole in work linear in
    /// them. Red where a name is looked up by going through the names read before it (WorkflowFileParser.ReadDeclarations).
    /// </summary>
    [Fact]
    public void ManyDeclaredNames_AreEachLookedUpByKey_InWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var root = new YamlMappingNode(
                    new YamlScalarNode("name"), new YamlScalarNode("default"),
                    new YamlScalarNode("inputs"), Declared(size, "i"),
                    new YamlScalarNode("params"), Declared(size, "p"),
                    new YamlScalarNode("outputs"), Declared(size, "o", ("from", "orient.title")),
                    new YamlScalarNode("steps"), new YamlSequenceNode(new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode("orient"), new YamlScalarNode("type"), new YamlScalarNode("orient"))));

                return () =>
                {
                    var definition = WorkflowFileParser.Read(FilePath, root);

                    Assert.Equal(new[] { size, size, size }, new[] { definition.Inputs.Count, definition.Params.Count, definition.Outputs.Count });
                };
            },
            1_000,
            "declared names looked up");

    /// <summary>A list of <paramref name="count"/> declarations, each a mapping naming itself <paramref name="prefix"/> and its place, from 1, with <paramref name="keys"/> beside its name.</summary>
    /// <param name="count">How many are declared.</param>
    /// <param name="prefix">What each name begins with.</param>
    /// <param name="keys">The other keys each declaration holds, with their values.</param>
    private static YamlSequenceNode Declared(int count, string prefix, params (string Key, string Value)[] keys)
    {
        var declared = new YamlSequenceNode();

        for (var at = 1; at <= count; at++)
        {
            var declaration = new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode($"{prefix}{at}"));

            foreach (var (key, value) in keys)
            {
                declaration.Add(key, value);
            }

            declared.Add(declaration);
        }

        return declared;
    }

    /// <summary>
    /// Every section that is a mapping of keys, a list or a map of kinds is refused where it is written as another
    /// shape, naming the section and the shape it takes, with the line it was read at.
    /// </summary>
    [Fact]
    public void ASectionOfTheWrongShape_IsRefusedNamingTheShapeItTakes()
    {
        var problems = Problems(
            """
            name: default
            budget: 5
            advisor: counsel
            reporter: [teller]
            amend: later
            answers: [loopBound]
            inputs: request
            params:
              - rounds
            outputs: {}
            steps:
              - name: orient
                type: orient
                answers:
                  loopBound: [more]
            recover: none
            """);

        Assert.Equal(
            [
                "line 2, column 9: 'budget' is not a mapping of keys.",
                "line 3, column 10: 'advisor' is not a mapping of keys.",
                "line 4, column 11: 'reporter' is not a mapping of keys.",
                "line 5, column 8: 'amend' is not a mapping of keys.",
                "line 6, column 10: 'answers' is not a mapping of question kind to answer.",
                "line 7, column 9: 'inputs' is not a sequence.",
                "line 9, column 5: an entry of 'params' is not a mapping of 'name', 'description', 'default', 'required'",
                "line 10, column 10: 'outputs' is not a sequence.",
                "line 15, column 18: orient.answers.loopBound is neither the answer alone nor a mapping of 'answer', 'times', 'then'",
                "line 16, column 10: 'recover' is not a mapping of keys.",
            ],
            problems);
    }

    /// <summary>
    /// A step is a mapping that names itself with a single value, and a group's steps are a list that holds one at the
    /// least: each other shape is refused naming what is wrong, and a name or a type written as a list is never read as
    /// one left out.
    /// </summary>
    [Fact]
    public void AStep_IsAMappingNamedWithOneValue_AndAGroupHoldsSteps()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - orient
              - type: orient
              - name: [listed]
                type: orient
              - name: typed
                type: [orient]
              - name: group
                steps: []
              - name: nested
                steps: orient
            """);

        Assert.Equal(
            [
                "line 3, column 5: a step is not a mapping of keys.",
                "line 4, column 5: a step names no 'name'; what dependsOn, on, resume and expressions read would have nothing to read.",
                "line 5, column 11: a step's 'name' is not a single value.",
                "line 8, column 11: 'typed.type' is not a single value.",
                "line 10, column 12: 'steps' is empty; a group that runs nothing would end at once, and its run with it.",
                "line 12, column 12: 'steps' is not a sequence.",
            ],
            problems);

        Assert.Equal(["line 2, column 8: 'steps' is empty; a group that runs nothing would end at once, and its run with it."], Problems("name: default\nsteps: []\n"));
    }

    [Fact]
    public void AStepOfNoTypeAndNoSteps_AndOneOfBoth_IsRefusedNamingEach()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: loose
              - name: both
                type: orient
                steps:
                  - name: orient
                    type: orient
            """);

        Assert.Equal(
            [
                "line 3, column 5: loose names no type and holds no steps; a step does one thing, and a group holds steps of their own.",
                "line 4, column 5: both names the type 'orient' and holds steps; a group holds steps and names no type, and a typed step runs one thing.",
                "line 7, column 7: 'steps' is not a key of a orient step; it is one of a group, which names no type.",
            ],
            problems);
    }

    /// <summary>
    /// A key that belongs to a step this one is not is refused naming the type that takes it, and a key no type takes
    /// is refused where the keys were collected: neither reaches a reader.
    /// </summary>
    [Fact]
    public void AKeyOfAnotherStepType_IsRefusedNamingTheTypeThatTakesIt()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: gate
                type: test
                runner: corpus
            """);

        Assert.Equal(["line 5, column 13: 'runner' is not a key of a test step; it is one of a run step."], problems);
    }

    /// <summary>
    /// shards and isolatedShards are read on a test step as its command reads their options, and refused on every other
    /// step that runs legs.
    /// </summary>
    [Fact]
    public void Shards_AreReadOnATestStep_AndRefusedOnAnother()
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/default/default.yml",
            """
            name: default
            steps:
              - name: split
                type: test
                shards: 4
                isolatedShards: false
              - name: whole
                type: test
            """);

        Assert.Equal([(4, false), ((int?)null, (bool?)null)], definition.Steps.Select(step => (step.Shards, step.IsolatedShards)));
        Assert.Equal(
            [
                "line 5, column 13: 'shards' is not a key of a build step; it is one of a test step.",
                "line 6, column 21: 'isolatedShards' is not a key of a build step; it is one of a test step.",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: compile
                    type: build
                    shards: 4
                    isolatedShards: true
                """));
    }

    /// <summary>
    /// keepGoing is read on each step that builds its legs - a build, a test, a run - as their commands read --keep-going,
    /// and refused on a sweep, whose arms are judged by where their builds fail, never kept going past it.
    /// </summary>
    [Fact]
    public void KeepGoing_IsReadOnEveryStepThatBuildsItsLegs_AndRefusedOnASweep()
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/default/default.yml",
            """
            name: default
            steps:
              - name: compile
                type: build
                keepGoing: true
              - name: suite
                type: test
                keepGoing: false
              - name: bench
                type: run
                runner: corpus
                keepGoing: true
              - name: plain
                type: build
            """);

        Assert.Equal([true, false, true, null], definition.Steps.Select(step => step.KeepGoing));

        var problems = Problems(
            """
            name: default
            steps:
              - name: sweep
                type: check-mutations
                keepGoing: true
            """);

        Assert.Equal(["line 5, column 16: 'keepGoing' is not a key of a check-mutations step; it is one of a build step."], problems);
    }

    /// <summary>
    /// A time limit is a key of every step that runs, read on each - a reason step, a leg step, a machine step and one that
    /// takes no key of its own alike - and refused on a group, which runs nothing of its own, and on a pause step, which
    /// only asks: each saying why, never that another type takes it.
    /// </summary>
    [Fact]
    public void ATimeLimit_IsReadOnEveryStepThatRuns_AndRefusedOnAGroupAndAPauseStep()
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/default/default.yml",
            """
            name: default
            steps:
              - name: look
                type: orient
                timeoutMinutes: 3
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                timeoutMinutes: 45
              - name: suite
                type: test
                timeoutMinutes: 90
              - name: push
                type: push
                timeoutMinutes: 7
            """);

        Assert.Equal([3, 45, 90, 7], definition.Steps.Select(step => step.TimeoutMinutes));

        var problems = Problems(
            """
            name: default
            steps:
              - name: block
                timeoutMinutes: 5
                steps:
                  - name: look
                    type: orient
              - name: ask
                type: pause
                question: may it go ahead?
                timeoutMinutes: 5
            """);

        Assert.Equal(
            [
                "line 4, column 21: 'timeoutMinutes' is not a key of a group; it is one of every step that runs, and a group runs nothing of its own.",
                "line 11, column 21: 'timeoutMinutes' is not a key of a pause step; it is one of every step that runs, and a pause step only asks.",
            ],
            problems);
    }

    /// <summary>An unknown key of a step is refused with every key a step takes, each named once - the time limit every type that runs shares among them.</summary>
    [Fact]
    public void AnUnknownStepKey_IsRefusedWithEveryKnownKey_EachOnce()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: look
                type: orient
                timeoutMinute: 3
            """);

        var known = Assert.Single(problems).Split("Known: ")[1].TrimEnd('.').Split(", ");

        Assert.StartsWith("line 5, column 5: 'timeoutMinute' is not a key of a step.", problems[0], StringComparison.Ordinal);
        Assert.Equal(known.Length, known.Distinct(StringComparer.Ordinal).Count());
        Assert.Single(known, key => key == "'timeoutMinutes'");
    }

    [Fact]
    public void AnUnknownStepType_IsRefusedWithEveryKnownOne()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: gate
                type: tests
            """);

        Assert.Equal(
            ["line 4, column 11: 'tests' is not a step type. Known: 'orient', 'graphify-codebase', 'reason', 'build', 'test', 'run', 'check-mutations', 'shard-form', 'create-agent', 'fold', 'delete-agent', 'refresh', 'rebase', 'validate-plan', 'anchor-balance', 'anchor-citations', 'class-closure', 'route-findings', 'review-delta', 'ci-read', 'ci-wait', 'commit', 'push', 'pull-request', 'pause'."],
            problems);
    }

    /// <summary>
    /// The keys a type requires are refused by name, one sentence for each the file leaves out, and the values a key
    /// takes from a closed list are refused naming the list.
    /// </summary>
    [Fact]
    public void AReasonStepWithoutItsRequiredKeys_AndAClosedListWronglySpelled_AreEachRefused()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: plan
                type: reason
              - name: gate
                type: test
                failOn: sometimes
            """);

        Assert.Equal(
            [
                "line 3, column 5: plan names no 'prompt'; a reason step is refused without it.",
                "line 3, column 5: plan names no 'outputs'; a reason step is refused without it.",
                "'gate.failOn' is 'sometimes', which is none of 'red', 'never'.",
            ],
            problems);
    }

    /// <summary>
    /// A class-closure step judges an agent's work - its worktree, its stored streams, the fold it weighs - so one that
    /// names no create-agent step in is refused as the file is read: with no agent's streams, every call its record cites
    /// would be read as given.
    /// </summary>
    [Fact]
    public void AClassClosureStepThatNamesNoAgent_IsRefused()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: closing
                type: class-closure
                classes: 'plan.latest.classes'
                record: 'implement.latest.closure'
            """);

        Assert.Equal(["line 3, column 5: closing names no 'in'; a class-closure step is refused without it."], problems);
    }

    /// <summary>
    /// A step's restrictions are held where the file is read, as agentPolicy's are where config.json is: a Run(...) rule -
    /// retired, for no agent runs a command line - and a rule that does not read are each refused at their line, and a rule
    /// that reads beside them is not.
    /// </summary>
    [Fact]
    public void AStepsRestrictionThatDoesNotRead_IsRefusedWhereTheFileIsRead()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                restrictions:
                  - Read(secrets/**)
                  - Run(git push *)
                  - Fly(away)
            """);

        Assert.Equal(
            [
                "line 9, column 9: one entry of 'plan.restrictions': 'Run(git push *)' is no longer read: no agent runs a command line, and no rule narrows which program its run capability runs; delete the rule",
                "line 10, column 9: one entry of 'plan.restrictions': 'Fly(away)' is no rule this tool reads: the verbs are Write, Read and Web",
            ],
            problems);
    }

    /// <summary>
    /// A file an earlier release kept - a remote workflow at the commit a run began with - reads what this build retired as
    /// the run's frozen definition does: a step's Run(...) rule, the advisor's kinds and the codebase graph's maxFileBytes
    /// each dropped and said, in the file's order and never refused, the step's other rules kept in theirs; a rule that
    /// never read is refused all the same. The same file a person edits is refused for each.
    /// </summary>
    [Fact]
    public void AFileAnEarlierReleaseKept_DropsWhatThisBuildRetired_SayingEach_AndRefusesARuleThatNeverRead()
    {
        const string Text = """
            name: default
            advisor:
              agent: advisor
              prompt: prompts/advise.md
              kinds: [failure]
            codebaseGraph:
              maxFileBytes: 8192
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
                restrictions:
                  - Read(secrets/**)
                  - Run(git push *)
                  - Write(gen/**)
            """;
        var kept = DefinitionReading.Kept();

        var definition = WorkflowFileParser.Parse(FilePath, Text, kept);

        Assert.True(kept.IsKept);
        Assert.Equal(["Read(secrets/**)", "Write(gen/**)"], definition.Steps.Single().Restrictions);
        Assert.Equal(
            [
                "'advisor' holds the key 'kinds', which this build no longer reads: every kind of question the engine raises is recommended by the advisor before a person is asked it, so an advisor names no kinds; it is dropped, and the run goes on without it",
                "'codebaseGraph' holds the key 'maxFileBytes', which this build no longer reads: every file the graph claims is read whole, streamed, whatever its size, so no size is set; it is dropped, and the run goes on without it",
                "step 'plan' holds the restriction 'Run(git push *)', which this build no longer reads: no agent runs a command line, and no rule narrows which program its run capability runs; it is dropped, and the run goes on without it",
            ],
            kept.Dropped);
        Assert.Equal(3, Problems(Text).Count);
        Assert.Empty(DefinitionReading.Edited.Dropped);

        var never = Assert.Throws<HarnessException>(() => WorkflowFileParser.Parse(FilePath, Text.Replace("Write(gen/**)", "Fly(away)", StringComparison.Ordinal), DefinitionReading.Kept()));

        Assert.Equal(HarnessExit.ConfigInvalid, never.ExitCode);
        Assert.Contains("one entry of 'plan.restrictions': 'Fly(away)' is no rule this tool reads", never.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Run(git push *)", never.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard-form step's leg, shards and form are each read as the expression it is - its shards too, which a test step
    /// gives as a number - and it is refused without any of them, or without the agent whose configuration holds the form.
    /// </summary>
    [Fact]
    public void AShardFormStep_IsReadWithItsExpressions_AndRefusedWithoutOne()
    {
        var step = Assert.Single(WorkflowFileParser.Parse(
            "workflows/default/default.yml",
            """
            name: default
            steps:
              - name: keep
                type: shard-form
                in: made
                leg: 'input.leg'
                shards: 'input.shards ?? 4'
                form: 'find.latest.form'
                failOn: never
            """).Steps);

        Assert.Equal(("made", "input.leg", "input.shards ?? 4", "find.latest.form", (int?)null), (step.In, step.Leg, step.ShardsYielded, step.Form, step.Shards));
        Assert.Equal(
            [
                "line 3, column 5: keep names no 'in'; a shard-form step is refused without it.",
                "line 3, column 5: keep names no 'leg'; a shard-form step is refused without it.",
                "line 3, column 5: keep names no 'shards'; a shard-form step is refused without it.",
                "line 3, column 5: keep names no 'form'; a shard-form step is refused without it.",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: keep
                    type: shard-form
                """));
    }

    /// <summary>
    /// A route-findings step routes a review's findings by the item's classes and the record its builder answered, into
    /// the ledger of the item's agent: one that leaves out any of the four is refused as the file is read, one sentence
    /// for each - a route that read no classes or no record would send every reopened finding back as unknown.
    /// </summary>
    [Fact]
    public void ARouteFindingsStepWithoutItsAgentFindingsClassesOrRecord_IsRefused()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: route
                type: route-findings
            """);

        Assert.Equal(
            [
                "line 3, column 5: route names no 'in'; a route-findings step is refused without it.",
                "line 3, column 5: route names no 'findings'; a route-findings step is refused without it.",
                "line 3, column 5: route names no 'classes'; a route-findings step is refused without it.",
                "line 3, column 5: route names no 'record'; a route-findings step is refused without it.",
            ],
            problems);
    }

    [Fact]
    public void AValueOfTheWrongShape_IsRefusedNamingTheKeyItWasReadFor()
    {
        var problems = Problems(
            """
            name: default
            maxReasoningAgents: four
            steps:
              - name: orient
                type: orient
                dependsOn: orient
            """);

        Assert.Equal(
            [
                "line 2, column 21: 'maxReasoningAgents' is 'four', which is not a whole number.",
                "line 6, column 16: 'orient.dependsOn' is not a list.",
            ],
            problems);
    }

    /// <summary>
    /// A key is a plain name, a single value is not a list, a flag is true or false, and a map of values is a mapping:
    /// each other shape is refused naming the key it was read for, with the line it was read at.
    /// </summary>
    [Fact]
    public void AKeyAFlagAValueAndAMap_AreEachOfTheirOwnShape()
    {
        var problems = Problems(
            """
            name: default
            description: [a, b]
            pushCheckpoints: sometimes
            ? [complex]
            : value
            steps:
              - name: corpus
                type: run
                runner: corpus
                inputs: [a]
            """);

        Assert.Equal(
            [
                "line 4, column 3: a key is not a plain name.",
                "line 2, column 14: 'description' is not a single value.",
                "line 3, column 18: 'pushCheckpoints' is 'sometimes', which is not true or false.",
                "line 10, column 13: 'corpus.inputs' is not a mapping of name to value.",
            ],
            problems);
    }

    /// <summary>
    /// A handler's on, a group's repeat, a fold's allow, a pause's pre-answers and a pre-answer's quote are each of the
    /// shape their keys say, and an on is raised by an ending there is, with its codes written as a list: every other
    /// shape is refused naming the keys it takes.
    /// </summary>
    [Fact]
    public void TheBlocksOfAStep_AreOfTheShapeTheirKeysSay()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: gate
                type: test
              - name: mend
                type: orient
                on: gate
              - name: fix
                type: orient
                on:
                  step: gate
                  outcome: broke
                  codes: 20
              - name: loop
                repeat: forever
                steps:
                  - name: inner
                    type: orient
              - name: make
                type: create-agent
                agent: implementer
              - name: fold
                type: fold
                of: make
                allow: [new]
              - name: ask
                type: pause
                question: now?
                options: [go]
                preAnswer: go
              - name: asked
                type: pause
                question: now?
                options: [go]
                preAnswer:
                  - go
                  - when: 'input.x'
                    answer: go
                    quote: words
            """);

        Assert.Equal(
            [
                "line 7, column 9: 'mend.on' is not a mapping of 'step', 'outcome', 'codes'",
                "line 13, column 14: 'fix.on.codes' is not a list.",
                "line 11, column 7: fix.on.outcome is 'broke', which is none of 'failure', 'success', 'end'.",
                "line 15, column 13: 'loop.repeat' is not a mapping of 'until', 'maxIterations', 'rounds', 'blocking', 'blockersLimitRounds', 'leftover', 'decideAfter'",
                "line 25, column 12: 'fold.allow' is not a mapping of 'settled', 'new', 'acceptLost', 'merge', 'acceptOver'",
                "line 30, column 16: 'ask.preAnswer' is not a sequence.",
                "line 36, column 9: an entry of 'asked.preAnswer' is not a mapping of 'when', 'answer', 'text', 'quote'",
                "line 39, column 16: 'asked.preAnswer.quote' is not a mapping of 'text', 'input'",
            ],
            problems);
    }

    /// <summary>
    /// An input's kind is one of the four it can take, an input of a kind other than text takes no options - a file
    /// input is a path, its file copied as the run starts, a value is read as an expression and a step as a name - and
    /// options given empty are refused rather than read as any value, which is what leaving the key out says.
    /// </summary>
    [Fact]
    public void AnInputsKindAndOptions_AreOnesItCanTake()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: plan
                kind: folder
              - name: spec
                kind: file
                options: [a]
              - name: tone
                options: []
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(
            [
                "line 3, column 5: inputs.plan.kind is 'folder', which is none of 'text', 'file', 'value', 'step'.",
                "line 5, column 5: inputs.spec declares options and the kind 'file': options list what a 'text' input takes, and an input of another kind is read as it is.",
                "line 9, column 14: 'inputs.tone.options' is given empty, which is never read as any value: list the values it takes, or leave the key out for any value.",
            ],
            problems);
    }

    /// <summary>
    /// A list given empty is never read as the key left out, which says something else: a pause's pre-answers given empty
    /// are not "no answer given beforehand", the checks a wait ignores given empty are not "every check counted", and the
    /// rows or files an anchor check is held to given empty are not "the whole tree judged".
    /// </summary>
    [Fact]
    public void AListGivenEmpty_IsRefusedRatherThanReadAsTheKeyLeftOut()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: approval
                type: pause
                question: approve?
                options: [approve]
                preAnswer: []
              - name: checks
                type: ci-wait
                ignore: []
              - name: balance
                type: anchor-balance
                rows: []
              - name: cites
                type: anchor-citations
                paths: []
              - name: research
                type: reason
                agent: thinker
                search: []
                prompt: prompts/think.md
                outputs: schemas/think.json
            """);

        Assert.Equal(
            [
                "line 7, column 16: 'approval.preAnswer' is given empty, which is never read as no answer given beforehand: list the answers a person may give with the run, or leave the key out for no answer given beforehand.",
                "line 10, column 13: 'checks.ignore' is given empty, which is never read as every check counted: name the checks it does not count, or leave the key out for every check counted.",
                "line 13, column 11: 'balance.rows' is given empty, which is never read as the whole tree judged: name the rows it is held to, or leave the key out for the whole tree judged.",
                "line 16, column 12: 'cites.paths' is given empty, which is never read as the whole tree judged: name the files it is held to, or leave the key out for the whole tree judged.",
                "line 20, column 13: 'research.search' is given empty, which is never read as agentWebSearch.defaults: name sources or tags, or leave the key out for agentWebSearch.defaults.",
            ],
            problems);
    }

    /// <summary>
    /// The advisor's retired <c>kinds</c> is refused, given empty or naming kinds, saying what replaced it: every kind of
    /// question the engine raises is recommended before a person is asked it, so no advisor is asked about some alone.
    /// </summary>
    [Fact]
    public void AnAdvisorsKinds_AreRefusedSayingEveryKindIsRecommendedNow()
    {
        const string Why = "'kinds' is not a key of advisor; every kind of question the engine raises is recommended by the advisor before a person is asked it, so an advisor names no kinds.";

        Assert.Equal(
            [$"line 5, column 3: {Why}"],
            Problems(
                """
                name: default
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  kinds: [loopBound, failure]
                steps:
                  - name: orient
                    type: orient
                """));
        Assert.Equal(
            [$"line 5, column 3: {Why}"],
            Problems(
                """
                name: default
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  kinds: []
                steps:
                  - name: orient
                    type: orient
                """));
    }

    /// <summary>
    /// V44: everything about a plan update is said by the workflow's amend block, and no step carries a key of one: such a
    /// key on a step is refused saying where it belongs, where any other key a step does not take lists those it does.
    /// </summary>
    [Fact]
    public void APlanUpdatesKeyOnAStep_IsRefusedSayingItIsAmends()
    {
        Assert.Equal(
            [
                "line 5, column 5: 'whenAddScope' is not a key of a step; it is a key of amend, at the top of the file, the one place a plan update is said.",
                "line 6, column 5: 'changedAnswerMinutes' is not a key of a step; it is a key of amend, at the top of the file, the one place a plan update is said.",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: replan
                    type: orient
                    whenAddScope: items.build
                    changedAnswerMinutes: 1
                """));
    }

    /// <summary>
    /// A key that takes a list written out or an expression reads a scalar as the expression and a sequence as the
    /// list, and nothing else is read of it here.
    /// </summary>
    [Fact]
    public void AListOrExpressionKey_ReadsAScalarAsAnExpressionAndASequenceAsTheList()
    {
        var parsed = Parse(
            """
            name: default
            steps:
              - name: make
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                access: write
                in: make
                prompt: prompts/implement.md
                outputs: schemas/implement.schema.json
                writes: item.ownedPaths
              - name: sweep
                type: fold
                of: make
                within:
                  - src/a.c
                  - src/b.c
            """);

        Assert.NotNull(parsed);
        Assert.Equal("item.ownedPaths", parsed!.Steps[1].Writes?.Expression);
        Assert.Empty(parsed.Steps[1].Writes!.Written);
        Assert.Equal(["src/a.c", "src/b.c"], parsed.Steps[2].Within?.Written);
        Assert.Null(parsed.Steps[2].Within?.Expression);
    }

    [Fact]
    public void AnAnswersMap_ReadsTheAnswerAloneAndTheLongSpelling()
    {
        var parsed = Parse(
            """
            name: default
            answers:
              loopBound: accept
              turnLimit:
                answer: retry
                times: 2
            steps:
              - name: orient
                type: orient
            """);

        Assert.NotNull(parsed);
        Assert.Equal(new FlowAnswer("accept", null, null), parsed!.Answers["loopBound"]);
        Assert.Equal(new FlowAnswer("retry", 2, null), parsed.Answers["turnLimit"]);
    }

    /// <summary>
    /// Steps nest as deep as they are written, with no bound: a flow of groups each holding the next is read and resolved
    /// whole in work linear in its depth - each step read once and resolved once, on stacks of the walks' own, none recursed
    /// through - and checked with no problem at every depth, in work linear in it too: each step placed once in the
    /// definition's tree (FlowScope.Tree) and looked up through it, its dotted path - as long as it is deep - made only where
    /// a refusal says it, so here never. Counted from its YAML as the YAML reader gives it: the text of a file that deep is
    /// no measure of the reading, for block nesting writes each level's indentation again on every line below it, and the
    /// YAML reader scans flow nesting in time that grows faster than its depth (its text is read the same in
    /// StepsNestedInTheirText_AreReadAsTheirNodesAre). Red where a depth is refused, recursed through or walked again for each
    /// level (WorkflowFileParser.ReadSteps, WorkflowResolver.ResolveStepsAsync), or where the check makes a step's path for
    /// each step, or keys or looks a step up by it (WorkflowValidator, FlowScope, FlowGraph).
    /// </summary>
    [Fact]
    public void StepsNestedAnyDepth_AreReadAndResolved_InWorkLinearInTheirDepth()
    {
        var leaf = new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode("leaf"), new YamlScalarNode("type"), new YamlScalarNode("orient"));

        LinearWork.HoldsAtAnySize(
            size =>
            {
                var root = NestedSteps("implementation", size, leaf);

                return () => Assert.Empty(WorkflowResolver.Resolve(WorkflowFileParser.Read(FilePath, root), "implementation", _ => null).Problems);
            },
            "a flow's steps read and resolved");

        LinearWork.HoldsAtAnySize(
            size =>
            {
                var (definition, problems) = WorkflowResolver.Resolve(WorkflowFileParser.Read(FilePath, NestedSteps("implementation", size, leaf)), "implementation", _ => null);
                Assert.Empty(problems);
                var named = TestAdvice.Named(definition);

                return () => Assert.Empty(WorkflowValidator.Validate(named, hasCommitTemplate: false));
            },
            "a flow's steps checked");
    }

    /// <summary>
    /// Steps nested in a file's text are read as the YAML nodes of the depth row give them
    /// (StepsNestedAnyDepth_AreReadAndResolved_InWorkLinearInTheirDepth): each group named by its level, the deepest holding
    /// the one step, and checked with no problem. Read at depths the YAML reader scans flow nesting at in a test's time: it
    /// scans it in time that grows faster than the depth, so the depth row builds its nodes in code.
    /// </summary>
    /// <param name="depth">How many groups deep the flow's one step stands.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(1000)]
    public void StepsNestedInTheirText_AreReadAsTheirNodesAre(int depth)
    {
        var text = $"name: implementation\nsteps: {string.Concat(Enumerable.Range(1, depth).Select(level => $"[{{name: g{level}, steps: "))}[{{name: leaf, type: orient}}]{string.Concat(Enumerable.Repeat("}]", depth))}\n";
        var (definition, problems) = WorkflowResolver.Resolve(WorkflowFileParser.Parse(FilePath, text), "implementation", _ => null);
        var step = definition.Steps[0];

        for (var level = 1; level < depth; level++)
        {
            Assert.Equal($"g{level}", step.Name);
            step = step.Steps[0];
        }

        Assert.Equal(($"g{depth}", "leaf"), (step.Name, Assert.Single(step.Steps).Name));
        Assert.Empty(problems);
        Assert.Empty(WorkflowValidator.Validate(TestAdvice.Named(definition), hasCommitTemplate: false));
    }

    /// <summary>
    /// The YAML, as the YAML reader gives it, of the workflow <paramref name="name"/> whose steps are <paramref name="groups"/>
    /// groups each holding the next - each named g and its level, from 1 - the last holding <paramref name="deepest"/>: made
    /// in a loop, so at any depth.
    /// </summary>
    /// <param name="name">The workflow's name.</param>
    /// <param name="groups">How many groups deep <paramref name="deepest"/> stands.</param>
    /// <param name="deepest">The one step of the deepest group, or of the flow where there are none.</param>
    internal static YamlMappingNode NestedSteps(string name, int groups, YamlMappingNode deepest)
    {
        var steps = new YamlSequenceNode(deepest);

        for (var level = groups; level > 0; level--)
        {
            steps = new YamlSequenceNode(new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode($"g{level}"), new YamlScalarNode("steps"), steps));
        }

        return new YamlMappingNode(new YamlScalarNode("name"), new YamlScalarNode(name), new YamlScalarNode("steps"), steps);
    }

    /// <summary>
    /// A typed step names no group key - forEach, repeat, gather - and a fold names no others, which only a refresh and
    /// a rebase take: each is refused with what takes it, where it would otherwise be read by nothing and obeyed by
    /// nothing.
    /// </summary>
    [Fact]
    public void AKeyOfAGroupOnATypedStep_IsRefusedWithWhatTakesIt()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
                forEach: 'input.items'
                repeat:
                  until: 'orient.ok'
                  maxIterations: 2
                gather: [findings]
              - name: fold
                type: fold
                of: orient
                others: orient
            """);

        Assert.Equal(
            [
                "line 5, column 14: 'forEach' is not a key of a orient step; it is one of a group, which names no type.",
                "line 7, column 7: 'repeat' is not a key of a orient step; it is one of a group, which names no type.",
                "line 9, column 13: 'gather' is not a key of a orient step; it is one of a group, which names no type.",
                "line 13, column 13: 'others' is not a key of a fold step; it is one of a refresh step.",
            ],
            problems);
    }

    /// <summary>
    /// An alias repeats a part of the file by reference, so a few hundred bytes could stand for millions of steps: it is
    /// refused before the file is read into nodes, with the line where it is met.
    /// </summary>
    [Fact]
    public void AnAlias_IsRefusedBeforeTheFileIsRead()
    {
        var aliased = Problems(
            """
            name: default
            steps:
              - &step
                name: orient
                type: orient
              - *step
            """);

        Assert.Equal(["line 6, column 5: the alias '*step' repeats a part of the file by reference; a definition writes each of its steps out, so that what it says is what it reads."], aliased);
    }

    /// <summary>
    /// A value nested twenty thousand levels deep is no longer refused for its depth: it is read, on a stack of a
    /// megabyte, and judged by the rule of the key it is given to, as a value one level deep would be - a description is
    /// a single value.
    /// </summary>
    [Fact]
    public async Task AValueTwentyThousandDeep_IsReadAndJudgedByItsKey()
    {
        Assert.Equal(
            new ChildRunAnswer(0, "line 2, column 14: 'description' is not a single value.", ""),
            await ChildRun.MethodAsync(typeof(WorkflowFileParserTests), nameof(ValueTwentyThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="AValueTwentyThousandDeep_IsReadAndJudgedByItsKey"/>: the file's problems.</summary>
    internal static string ValueTwentyThousandDeep()
        => SmallStack.Run(() => string.Join('\n', Problems($"name: default\ndescription: {new string('[', 20_000)}{new string(']', 20_000)}\nsteps:\n  - name: orient\n    type: orient\n")));

    /// <summary>
    /// A step's value nested a hundred thousand levels deep is walked for placeholders on a stack of the reader's own, on a
    /// stack of a megabyte: the placeholder at its bottom is found and named, and the value is judged by its key's rule.
    /// </summary>
    [Fact]
    public async Task AStepsValueAHundredThousandDeep_IsWalkedForPlaceholdersWithoutRecursion()
    {
        Assert.Equal(
            new ChildRunAnswer(
                0,
                "line 7, column 200007: 'corpus.description' holds {inputs.x}, and description is no template: it is read as it is written, never filled; a run step fills inputs.\n"
                + "line 7, column 7: 'corpus.description' is not a single value.",
                ""),
            await ChildRun.MethodAsync(typeof(WorkflowFileParserTests), nameof(StepsValueAHundredThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="AStepsValueAHundredThousandDeep_IsWalkedForPlaceholdersWithoutRecursion"/>: the file's problems.</summary>
    internal static string StepsValueAHundredThousandDeep()
        => SmallStack.Run(() => string.Join('\n', Problems($"name: default\nsteps:\n  - name: corpus\n    type: run\n    runner: corpus\n    description:\n      {string.Concat(Enumerable.Repeat("- ", 100_000))}'{{inputs.x}}'\n")));

    /// <summary>
    /// A budget is a number a run can count down - never NaN or infinity, and its tokens a whole number; a loop past its rounds may be bounded by
    /// nothing but the budget, read as false; the advisor and the reporter each name the agent they run, which is
    /// required; and the recovery holds steps and says where the run goes once they are done, back to the step that
    /// failed, and what a failure of its own work does - a value that is no policy at all is refused naming the two a
    /// recovery may say.
    /// </summary>
    [Fact]
    public void ABudgetIsANumber_AnUnboundedLoopIsFalse_AndTheAgentsAndTheRecoveryAreWhole()
    {
        var problems = Problems(
            """
            name: default
            budget:
              usd: NaN
              minutes: .inf
              tokens: lots
            advisor:
              prompt: prompts/recommend.md
            reporter:
              statusPrompt: prompts/status.md
              askPrompt: prompts/ask.md
            recover:
              maxVisits: 2
              onSuccess: elsewhere
              onFailure: retry
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(
            [
                "line 3, column 8: 'budget.usd' is 'NaN', which is not a number.",
                "line 4, column 12: 'budget.minutes' is '.inf', which is not a number.",
                "line 5, column 11: 'budget.tokens' is 'lots', which is not a whole number.",
                "'advisor.agent' is named nowhere; it is required.",
                "'reporter.agent' is named nowhere; it is required.",
                "line 13, column 14: 'recover.onSuccess' is 'elsewhere', which is none of 'failed-step'; a recovery sends the run back to the step that gave it its failure, to run again once it was put right.",
                "line 14, column 14: 'recover.onFailure' is 'retry', which is none of 'pause', 'stop'; a failure the recovery's own work meets asks a person, or ends the run.",
                "line 12, column 3: 'recover' holds no 'steps'; a recovery that runs nothing would put nothing right, and the step that failed would run again unchanged.",
            ],
            problems);

        var parsed = Parse(
            """
            name: default
            steps:
              - name: loop
                repeat:
                  until: 'review.clean'
                  rounds: 3
                  blocking: 'review.blocking'
                  blockersLimitRounds: false
                steps:
                  - name: review
                    type: orient
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
            """);

        Assert.NotNull(parsed);
        Assert.Equal(new FlowRepeat("review.clean", null, 3, "review.blocking", null, null, DecideAfter: null, BlockersUnbounded: true), parsed.Steps[0].Repeat);
        Assert.Equal("diagnose", Assert.Single(parsed.Recover!.Steps).Name);
        Assert.Null(parsed.Recover.MaxVisits);
        Assert.Null(parsed.BackoffSeconds);

        // A reasoning step's retries wait: the workflow's backoff, and a step's own beside it.
        var waiting = Parse(
            """
            name: default
            backoffSeconds: 45
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              retries: 2
              backoffSeconds: 15
            steps:
              - name: think
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
                retries: 4
                backoffSeconds: 10
            """);

        Assert.NotNull(waiting);
        Assert.Equal(45, waiting.BackoffSeconds);
        Assert.Equal(4, waiting.Steps[0].Retries);
        Assert.Equal(10, waiting.Steps[0].BackoffSeconds);
        Assert.Equal(2, waiting.Advisor!.Retries);
        Assert.Equal(15, waiting.Advisor.BackoffSeconds);
        Assert.Equal(FlowRecover.FailedStep, parsed.Recover.OnSuccess);
        Assert.Equal(FlowRecover.PauseOnFailure, parsed.Recover.OnFailure);

        // A step's other policies are read here, for the validator to refuse in words of their own.
        foreach (var policy in new[] { "continue", "recover" })
        {
            var read = Parse(
                $"""
                name: default
                steps:
                  - name: orient
                    type: orient
                recover:
                  onSuccess: failed-step
                  onFailure: {policy}
                  steps:
                    - name: diagnose
                      type: orient
                """);

            Assert.Equal(policy, read!.Recover!.OnFailure);
        }
    }

    /// <summary>
    /// V29: what only a person gives - the paths a fold or a rebase leaves out as settled by hand, and the lost and over
    /// cells a fold accepts - is written out, never read from an output: a single value under one of those keys is an
    /// expression, refused in the rule's own words, never told that a list is missing. Anything else that is not a
    /// list is refused as any list is.
    /// </summary>
    [Fact]
    public void WhatOnlyAPersonGives_IsWrittenOut_NeverReadFromAnOutput()
    {
        const string Rule = "from an output: paths settled by hand, and lost and over cells, are a person's to accept; only new rows and merges may be read from one.";

        Assert.Equal(
            [
                $"line 10, column 16: step 'close' takes allow.settled {Rule}",
                $"line 11, column 19: step 'close' takes allow.acceptLost {Rule}",
                $"line 12, column 19: step 'close' takes allow.acceptOver {Rule}",
                $"line 16, column 14: step 'move' takes settled {Rule}",
            ],
            Problems(
                """
                name: flow
                steps:
                  - name: make
                    type: create-agent
                    agent: worker
                  - name: close
                    type: fold
                    of: make
                    allow:
                      settled: plan.latest.paths
                      acceptLost: plan.latest.lost
                      acceptOver: plan.latest.over
                  - name: move
                    type: rebase
                    of: make
                    settled: plan.latest.paths
                """));

        Assert.Equal(
            ["line 10, column 16: 'close.allow.settled' is not a list."],
            Problems(
                """
                name: flow
                steps:
                  - name: make
                    type: create-agent
                    agent: worker
                  - name: close
                    type: fold
                    of: make
                    allow:
                      settled: { paths: src }
                """));
    }

    /// <summary>
    /// V16-V19: a placeholder stands only in a key that is a template - text a step hands on - and in every other key
    /// of a step it is refused where it is written, naming the key and what the step fills: an agent, a description, a
    /// leg in a list, a handler's source, a written-out list of paths, a consent. An expression is the grammar's to read,
    /// as a key that takes a list is where it is given one expression, and a template key is filled.
    /// </summary>
    [Fact]
    public void APlaceholderInAKeyThatIsNoTemplate_IsRefusedWhereItIsWritten()
    {
        Assert.Equal(
            [
                "line 5, column 12: 'draft.agent' holds {input.agent}, and agent is no template: it is read as it is written, never filled; a reason step fills commit.",
                "line 8, column 18: 'draft.description' holds {plan.title}, and description is no template: it is read as it is written, never filled; a reason step fills commit.",
                "line 13, column 19: 'build.legs' holds {input.leg}, and legs is no template: it is read as it is written, never filled; a test step fills exclude, labels, filterFrom, affected and noTests.",
                "line 16, column 13: 'build.on.step' holds {draft.next}, and on.step is no template: it is read as it is written, never filled; a test step fills exclude, labels, filterFrom, affected and noTests.",
                "line 24, column 14: 'fold.within' holds {input.dir}, and within is no template: it is read as it is written, never filled; a fold step fills none of its keys.",
                "line 27, column 17: 'fold.allow.settled' holds {input.settled}, and allow.settled is no template: it is read as it is written, never filled; a fold step fills none of its keys.",
            ],
            Problems(
                """
                name: flow
                steps:
                  - name: draft
                    type: reason
                    agent: '{input.agent}'
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    description: 'drafts {plan.title}'
                    when: "{orient.branch} == 'main'"
                    writes: 'item.paths'
                  - name: build
                    type: test
                    legs: [linux, '{input.leg}']
                    filter: '{item.filter}'
                    on:
                      step: '{draft.next}'
                      outcome: failure
                  - name: make
                    type: create-agent
                    agent: worker
                  - name: fold
                    type: fold
                    of: make
                    within: ['src/{input.dir}/**']
                    allow:
                      new: 'draft.rows'
                      settled: ['{input.settled}']
                """));
    }

    /// <summary>
    /// A key a step's runner reads as an expression where it starts is the grammar's to read, as when is: a class
    /// closure's classes, record and arms, and a finding router's findings, each given one expression, take a placeholder
    /// as every expression does; arms written out as a list are names, and refuse one.
    /// </summary>
    [Fact]
    public void APlaceholderInAKeyReadAsAnExpressionWhereTheStepStarts_IsTheGrammarsToRead()
    {
        Assert.Equal(
            ["line 20, column 12: 'sweep.arms' holds {input.arm}, and arms is no template: it is read as it is written, never filled; a check-mutations step fills base."],
            Problems(
                """
                name: flow
                steps:
                  - name: make
                    type: create-agent
                    agent: worker
                  - name: close
                    type: class-closure
                    in: make
                    classes: '{plan.latest.classes}'
                    record: '{item.record}'
                    arms: '{item.arms}'
                  - name: route
                    type: route-findings
                    in: make
                    findings: '{review.findings}'
                    classes: plan.latest.classes
                    record: item.record
                  - name: sweep
                    type: check-mutations
                    arms: ['{input.arm}']
                """));
    }

    /// <summary>
    /// A workflow's codebaseGraph is read as written - each list kept as given, an empty one too, for the check to say
    /// what it means - and refused where it is not a mapping, names a key it has not, or gives a value of the wrong shape.
    /// </summary>
    [Fact]
    public void ACodebaseGraph_IsReadAsWritten_AndRefusedInTheWrongShape()
    {
        var read = Parse("""
            name: flow
            codebaseGraph:
              include: ["src/**"]
              exclude: []
              languages: [markdown]
              generated: exclude
              mapTokens: 900
              keyNaming: [snake_case]
              claims:
                json: [.lang.json]
            steps:
              - name: map
                type: graphify-codebase
                rebuild: true
            """)!;

        Assert.Equal(["src/**"], read.CodebaseGraph!.Include!);
        Assert.Empty(read.CodebaseGraph.Exclude!);
        Assert.Equal(["markdown"], read.CodebaseGraph.Languages!);
        Assert.Equal(("exclude", 900), (read.CodebaseGraph.Generated, read.CodebaseGraph.MapTokens));
        Assert.Equal(["snake_case"], read.CodebaseGraph.KeyNaming!);
        Assert.Equal([".lang.json"], read.CodebaseGraph.Claims!["json"]);
        Assert.True(read.Steps[0].Rebuild);
        Assert.Equal((true, 900), (read.CodebaseGraph.Shape.ExcludeGenerated, read.CodebaseGraph.Shape.MapTokens));

        Assert.Single(Problems("""
            name: flow
            codebaseGraph: [src]
            steps:
              - name: map
                type: graphify-codebase
            """), problem => problem.EndsWith("'codebaseGraph' is not a mapping of keys.", StringComparison.Ordinal));

        Assert.Contains(Problems("""
            name: flow
            codebaseGraph:
              includes: ["src/**"]
            steps:
              - name: map
                type: graphify-codebase
            """), problem => problem.Contains("includes", StringComparison.Ordinal) && problem.Contains("include", StringComparison.Ordinal));

        Assert.Contains(Problems("""
            name: flow
            codebaseGraph:
              mapTokens: lots
            steps:
              - name: map
                type: graphify-codebase
                rebuild: often
            """), problem => problem.Contains("rebuild", StringComparison.Ordinal));

        Assert.Contains(Problems("""
            name: flow
            codebaseGraph:
              claims: [json]
            steps:
              - name: map
                type: graphify-codebase
            """), problem => problem.EndsWith("'codebaseGraph.claims' is not a mapping of an implementation's name to the endings it claims.", StringComparison.Ordinal));
    }

    /// <summary>
    /// codebaseGraph.maxFileBytes is retired: every file the graph claims is read whole, streamed, whatever its size, so a
    /// file that sets one is refused naming why - a key that loads is a key that is read - and the block's other keys read on.
    /// </summary>
    [Fact]
    public void MaxFileBytes_IsRefusedNamingWhy()
    {
        Assert.Equal(
            ["line 3, column 3: 'maxFileBytes' is not a key of codebaseGraph; every file the graph claims is read whole, streamed, whatever its size, so no size is set."],
            Problems("""
                name: flow
                codebaseGraph:
                  maxFileBytes: 8192
                  mapTokens: 900
                steps:
                  - name: map
                    type: graphify-codebase
                """));

        Assert.DoesNotContain(WorkflowKeys.CodebaseGraph, key => key.Name == "maxFileBytes");
    }

    /// <summary>A step's failOn takes its own type's values: incomplete is a graph step's, and a build's is refused it.</summary>
    [Fact]
    public void AStepsFailOn_TakesItsTypesValues()
    {
        Assert.Equal("incomplete", Parse("""
            name: flow
            steps:
              - name: map
                type: graphify-codebase
                failOn: incomplete
            """)!.Steps[0].FailOn);

        Assert.Contains("'compile.failOn' is 'incomplete', which is none of 'red', 'never'.", Problems("""
            name: flow
            steps:
              - name: compile
                type: build
                failOn: incomplete
            """));

        Assert.Contains("'map.failOn' is 'red', which is none of 'incomplete', 'never'.", Problems("""
            name: flow
            steps:
              - name: map
                type: graphify-codebase
                failOn: red
            """));
    }
}
