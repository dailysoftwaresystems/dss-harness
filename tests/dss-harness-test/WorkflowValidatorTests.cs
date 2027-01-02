using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

/// <summary>
/// The structural rules a parsed definition must hold: every name a step, an expression or a template reads is
/// declared, and every key means what its step can do with it - checked before anything runs.
/// </summary>
public sealed class WorkflowValidatorTests
{
    /// <summary>
    /// Parses a definition, refusing a file that does not read: these tests are of the rules over one that does - given
    /// the test's advisor where it names none, as a run's definition names one (V43), unless a test reads it bare.
    /// </summary>
    private static WorkflowDefinition Parse(string text)
        => TestAdvice.Named(Bare(text));

    /// <summary>Parses a definition as its file says it, an advisor left out where it names none.</summary>
    private static WorkflowDefinition Bare(string text)
        => WorkflowFileParser.Parse("workflows/implementation/implementation.yml", text);

    /// <summary>Every problem of a definition read under a configuration that declares no commit template, as most are.</summary>
    private static IReadOnlyList<string> Problems(string text)
        => [.. WorkflowValidator.Validate(Parse(text), hasCommitTemplate: false)];

    /// <summary>
    /// V51: a reasoning step's pre-existing issues go to a step of the flow's top level raised by them - never scheduled,
    /// as the recovery is not - which gives one it decides to fix to the recovery. A workflow wired so holds; and where it
    /// has such a step, a reasoning step that names none is refused, so no issue a step meets is lost. The recovery is
    /// reached by the triage's onAddress alone.
    /// </summary>
    [Fact]
    public void PreExistingIssues_GoToARaisedTriage_ThatSendsAFixToTheRecovery_AndEveryReasoningStepNamesIt()
    {
        Assert.Empty(Problems(PreExisting("")));

        Assert.Equal(
            ["step 'other' says no onPreExisting while 'triage-pre-existing-issue' triages pre-existing issues; every reasoning step names the step its issues go to, so none it meets is lost"],
            Problems(PreExisting(
                """
                  - name: other
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                """)));
    }

    /// <summary>A test step may name the step its older problems go to, and is asked for none; the one it names is held as a reasoning step's is.</summary>
    /// <param name="key">What the test step says.</param>
    /// <param name="problem">What is wrong with it; null for nothing.</param>
    [Theory]
    [InlineData("failOn: red", null)]
    [InlineData("onPreExisting: triage-pre-existing-issue", null)]
    [InlineData("onPreExisting: nowhere", "step 'checked' says onPreExisting: 'nowhere', which is no step of the flow's top level; the step that triages a reported issue is one the whole flow names")]
    public void ATestStep_MayNameWhereItsOlderProblemsGo(string key, string? problem)
        => Assert.Equal(problem is null ? [] : [problem], Problems(PreExisting($"""
              - name: checked
                type: test
                {key}
            """)));

    /// <summary>
    /// The issue a step reported is read by the step raised by it and by the recovery that fixes one - with the step
    /// that reported it, as source - and by nothing else.
    /// </summary>
    [Fact]
    public void AReportedIssue_IsReadByItsTriageAndTheRecovery_AndNothingElse()
    {
        Assert.Equal(
            ["'plan.when' reads 'issue.title', whose 'issue' is the pre-existing issue a step reported, and 'plan' is neither raised by one nor a step of the recovery that fixes one"],
            Problems(
                """
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    when: "!empty(issue.title)"
                    onPreExisting: triage-pre-existing-issue
                  - name: triage-pre-existing-issue
                    type: reason
                    agent: pre-existing-triage
                    prompt: prompts/pre-existing.md
                    outputs: schemas/pre-existing.json
                    raised: preExisting
                    onAddress: recover
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                      when: "!empty(issue.title) && !empty(source.title)"
                """));
    }

    /// <summary>
    /// V51: each way a pre-existing issue's wiring can be wrong is refused by name - an onPreExisting that names no step
    /// of the top level, or one not raised by an issue; a raised step that is scheduled after all (it waits, is waited
    /// for, says on, when or always), sits in a group, sends a fix nowhere, or sends its own issues to be triaged, which
    /// is it calling itself; and onAddress where nothing raised the step.
    /// </summary>
    [Fact]
    public void APreExistingIssuesWiring_ThatIsWrong_IsRefusedEachWay()
    {
        Assert.Equal(
            [
                "step 'orient' says onPreExisting: 'plan', which says no raised: preExisting; the step that triages a reported issue is raised by it, never scheduled",
                "step 'plan' says onPreExisting: 'ghost', which is no step of the flow's top level; the step that triages a reported issue is one the whole flow names",
                "step 'scheduled' says onPreExisting: 'orient', which says no raised: preExisting; the step that triages a reported issue is raised by it, never scheduled",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: orient
                    type: reason
                    agent: triage
                    prompt: prompts/triage.md
                    outputs: schemas/triage.json
                    onPreExisting: plan
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    onPreExisting: ghost
                  - name: scheduled
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    onPreExisting: orient
                """));

        Assert.Equal(
            [
                "step 'plan' says onAddress and is not raised by a pre-existing issue; onAddress says where a step raised by one sends an issue it decides to fix",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue and also depends on 'plan'; a raised step waits for what it is given and for nothing else",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue, and 'after' depends on it; a raised step is never scheduled, so nothing waits for it",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue and says when; every issue raised to it is triaged",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue and says no onAddress; an issue it decides to fix goes to the recovery: say onAddress: recover",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue and sends the issues it meets to be triaged (onPreExisting), and so calls itself; a step never does - one that is to run again after it failed says retries",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    onPreExisting: triage-pre-existing-issue
                    onAddress: recover
                  - name: triage-pre-existing-issue
                    type: reason
                    agent: pre-existing-triage
                    prompt: prompts/pre-existing.md
                    outputs: schemas/pre-existing.json
                    raised: preExisting
                    dependsOn: [plan]
                    when: "plan.go"
                    onPreExisting: triage-pre-existing-issue
                  - name: after
                    type: orient
                    dependsOn: [triage-pre-existing-issue]
                """));

        Assert.Equal(
            [
                "step 'items.inner' says raised: preExisting and is not a step of the flow's top level; the step that triages a reported issue is one every step of the flow can name",
                "step 'items.inner' says onAddress: recover, and the workflow declares no recover; an issue to fix at its root is the recovery's work",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: items
                    steps:
                      - name: inner
                        type: reason
                        agent: pre-existing-triage
                        prompt: prompts/pre-existing.md
                        outputs: schemas/pre-existing.json
                        raised: preExisting
                        onAddress: recover
                """));
    }

    /// <summary>
    /// The step that makes the plan a question is answered with is wired as a raised step is - at the top level, never
    /// scheduled - and is the flow's one; it reads the question's words and the solution, and no issue. Red where a workflow
    /// whose plan no answer could raise is read as whole.
    /// </summary>
    [Fact]
    public void ThePlansStep_ThatIsWiredWrong_IsRefusedEachWay()
    {
        const string Plans = """
            name: default
            steps:
              - name: orient
                type: orient
              - name: fix-plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
                raised: plan
            """;

        Assert.Equal([], Problems(Plans));
        Assert.Equal(
            [
                "step 'fix-plan' is raised by a question answered with a plan and also depends on 'orient'; a raised step waits for what it is given and for nothing else",
                "step 'fix-plan' is raised by a question answered with a plan and says when; every plan asked for is made",
                "step 'again' says raised: plan, as 'fix-plan' does; a question answered with a plan has one, made by one step",
                "step 'items.inner' says raised: plan and is not a step of the flow's top level; the step that makes a plan is one every question of the flow can raise",
                "step 'items.inner' says raised: plan, as 'fix-plan' does; a question answered with a plan has one, made by one step",
            ],
            Problems(Plans + """

                    dependsOn: [orient]
                    when: "source.problem == ''"
                  - name: again
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    raised: plan
                  - name: items
                    steps:
                      - name: inner
                        type: reason
                        agent: planner
                        prompt: prompts/plan.md
                        outputs: schemas/plan.json
                        raised: plan
                """));

        // It reads the question it answers, as its source (above), and no issue: a question of any kind may ask for a plan.
        Assert.Equal(
            [
                "'fix-plan.when' reads 'issue.title', whose 'issue' is the pre-existing issue a step reported, and 'fix-plan' is neither raised by one nor a step of the recovery that fixes one",
                "step 'fix-plan' is raised by a question answered with a plan and says when; every plan asked for is made",
            ],
            Problems(Plans + "\n    when: \"!empty(issue.title)\""));
    }

    /// <summary>
    /// A step that makes plans names a schema that requires what a plan is made of, each as text; one that leaves a member out,
    /// leaves it optional, or types it as something else is refused, naming what it does not require. Red where such a step
    /// is started, paid for, and then fails for an answer its own schema let it give.
    /// </summary>
    /// <param name="properties">What the schema says of its members.</param>
    /// <param name="required">The members it requires.</param>
    /// <param name="missing">What the refusal names; null where there is none.</param>
    [Theory]
    [InlineData("\"title\": {\"type\": \"string\"}, \"plan\": {\"type\": \"string\"}", "\"title\", \"plan\"", null)]
    [InlineData("\"title\": {\"type\": \"string\"}, \"plan\": {\"type\": \"string\"}", "\"title\"", "'plan'")]
    [InlineData("\"plan\": {\"type\": \"string\"}", "\"plan\"", "'title'")]
    [InlineData("\"title\": {\"type\": \"string\"}, \"plan\": {\"type\": \"number\"}", "\"title\", \"plan\"", "'plan'")]
    [InlineData("\"days\": {\"type\": \"number\"}", "\"days\"", "'title' and 'plan'")]
    public void APlansStep_WhoseSchemaDoesNotRequireAPlan_IsRefused(string properties, string required, string? missing)
        => Assert.Equal(
            missing is null
                ? []
                : [$"step 'fix-plan' says raised: plan, and its schema 'schemas/plan.json' does not require {missing} as text; the plan a person is given is made of them, and an answer without them fails the step"],
            Problems(
                """
                name: default
                steps:
                  - name: fix-plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    raised: plan
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["agents/planner.md"] = "---\nname: planner\ndescription: plans\n---\nYou plan.\n",
                    ["prompts/plan.md"] = "Plan it.\n",
                    ["schemas/plan.json"] = $$"""{"type": "object", "additionalProperties": false, "properties": { {{properties}} }, "required": [{{required}}]}""",
                }));

    /// <summary>
    /// A configured answer <c>plan</c> - on the triage or the workflow - needs the step that makes plans, since the question
    /// never offers it without one. Red where such a workflow is read as whole and a run nobody watches pauses.
    /// </summary>
    /// <param name="onTheTriage">Whether the triage gives the answer, or the workflow.</param>
    /// <param name="planned">Whether the workflow has the step.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AnAnswerThatAsksForAPlan_NeedsTheStepThatMakesOne(bool onTheTriage, bool planned)
        => Assert.Equal(
            planned
                ? []
                : [$"{(onTheTriage ? "step 'triage'" : "the workflow")} answers 'olderIssue' with plan, and no step of the flow's top level says raised: plan; that step makes the plan, and a question is never offered plan without it"],
            Problems(
                "name: default\n"
                + (onTheTriage ? string.Empty : "answers:\n  olderIssue: plan\n")
                + "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n"
                + "steps:\n  - name: triage\n    type: reason\n    agent: analyst\n    prompt: prompts/triage.md\n    outputs: schemas/triage.json\n    raised: preExisting\n    onAddress: recover\n"
                + (onTheTriage ? "    answers:\n      olderIssue: plan\n" : string.Empty)
                + (planned ? "  - name: fix-plan\n    type: reason\n    agent: planner\n    prompt: prompts/plan.md\n    outputs: schemas/plan.json\n    raised: plan\n    onPreExisting: triage\n" : string.Empty)));

    /// <summary>
    /// What waits for a raised step is found as every dependency is (<c>FlowScope</c>): <c>dependsOn</c> names the
    /// sibling of that name, the first declared where siblings share one. Beside a scheduled step of the same name, a
    /// raised one declared after it is waited for by nothing - only the shared name is refused - and a reasoning step
    /// sends its issues to the first of the two, which says no raised.
    /// </summary>
    [Fact]
    public void WhatWaitsForARaisedStep_IsFoundAsADependencyIs()
    {
        Assert.Equal(
            [
                "two steps of 'the flow's root' are named 'triage-issue'; what depends on it, or reads it, could only ever mean one of them",
                "step 'triage' says onPreExisting: 'triage-issue', which says no raised: preExisting; the step that triages a reported issue is raised by it, never scheduled",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: triage
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    onPreExisting: triage-issue
                  - name: triage-issue
                    type: orient
                  - name: triage-issue
                    type: reason
                    agent: pre-existing-triage
                    prompt: prompts/pre-existing.md
                    outputs: schemas/pre-existing.json
                    raised: preExisting
                    onAddress: recover
                  - name: after
                    type: orient
                    dependsOn: [triage-issue]
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """));
    }

    /// <summary>
    /// V51: a raised step is raised one way - never also by another step's ending, never always - and no handler sends the
    /// run to it; it reads the issue it is given and the step that reported it, as the recovery does.
    /// </summary>
    [Fact]
    public void ARaisedStep_IsRaisedOneWay_NoHandlerSendsTheRunToIt_AndItReadsItsIssue()
    {
        Assert.Equal(
            [
                "step 'triage-pre-existing-issue' is raised by 'plan' and is always; an always step is started by the end of the session, never by a step",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue and by another step's ending (on); a step is raised one way",
                "step 'triage-pre-existing-issue' is raised by a pre-existing issue and is always; a step runs at the session's end or for what raises it, never both",
                "step 'redo' sends the run to 'triage-pre-existing-issue', which is raised by a pre-existing issue and never scheduled; nothing sends the run to it",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    onPreExisting: triage-pre-existing-issue
                  - name: triage-pre-existing-issue
                    type: reason
                    agent: pre-existing-triage
                    prompt: prompts/pre-existing.md
                    outputs: schemas/pre-existing.json
                    raised: preExisting
                    onAddress: recover
                    on:
                      step: plan
                      outcome: failure
                    always: true
                  - name: redo
                    type: orient
                    on:
                      step: plan
                      outcome: failure
                    then: triage-pre-existing-issue
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """));

        // Its own reads of the issue and of the step that reported it are refused by nothing: the one refusal is of the
        // when it may not say.
        Assert.Equal(
            ["step 'triage-pre-existing-issue' is raised by a pre-existing issue and says when; every issue raised to it is triaged"],
            Problems(PreExisting("").Replace(
                "    raised: preExisting\n",
                "    raised: preExisting\n    when: \"!empty(issue.title) && !empty(source.step)\"\n",
                StringComparison.Ordinal)));
    }

    /// <summary>
    /// An issue is typed by the members the run gives of one: each is read, and any other, or a place in it as in a list,
    /// is refused where the definition is checked. Red where a read of an issue may be anything.
    /// </summary>
    [Theory]
    [InlineData("!empty(issue.title) && !empty(issue.description) && !empty(issue.where) && !empty(issue.evidence) && issue.blocks && issue.reaches == 'nothing' && empty(issue.beside) && empty(issue.partOf)", null)]
    [InlineData("!empty(issue.nope)", "reads 'issue.nope', and the pre-existing issue has no property 'nope'")]
    [InlineData("!empty(issue[0].title)", "reads 'issue[0].title', and the pre-existing issue says 'issue' is an object, which is no list to index")]
    public void AnIssue_IsReadByTheMembersTheRunGivesOfOne(string when, string? refusal)
        => Assert.Equal(refusal is null ? [] : [$"'recover.diagnose.when' {refusal}"], Problems($"{PreExisting("")}\n      when: \"{when}\""));

    /// <summary>
    /// A workflow whose reasoning steps send their pre-existing issues to a raised triage that gives a fix to the
    /// recovery, with <paramref name="more"/> steps after it.
    /// </summary>
    private static string PreExisting(string more)
        => $"""
            name: default
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
                onPreExisting: triage-pre-existing-issue
              - name: triage-pre-existing-issue
                type: reason
                agent: pre-existing-triage
                prompt: prompts/pre-existing.md
                outputs: schemas/pre-existing.json
                raised: preExisting
                onAddress: recover
            {more}
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
            """;

    /// <summary>
    /// An expression reads its own siblings, the siblings of the groups holding it, and steps by their path from the
    /// root - and nothing else. The shipped implementation flow's own expressions are the shape of this.
    /// </summary>
    [Fact]
    public void AnExpression_ReadsSiblingsAncestorSiblingsAndRootPaths_AndNothingElse()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: intake
                steps:
                  - name: triage
                    type: reason
                    agent: triage
                    prompt: prompts/triage.md
                    outputs: schemas/triage.json
                gather: [stops]
              - name: blocked
                type: pause
                dependsOn: [intake]
                when: '!empty(intake.stops) && orient.hasLegs'
                question: 'waits on {intake.stops} and {later.step}'
                options: [continue]
              - name: later
                type: orient
            """);

        Assert.Equal(
            ["'blocked.question' reads 'later.step', which no step before 'blocked', no input and no param provides"],
            problems);
    }

    /// <summary>
    /// The run's own names are read where they are declared: an input, a param, the work item of a forEach, the
    /// previous iteration of a repeat - its own group's as much as a member's - and what a commit step checked, each
    /// only where it can be.
    /// </summary>
    [Fact]
    public void TheRunsOwnNames_AreReadOnlyWhereTheyAreDeclared()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: request
            params:
              - name: rounds
                default: '3'
            steps:
              - name: check
                type: validate-plan
                items: 'param.rounds'
              - name: itemised
                forEach: 'check.items'
                steps:
                  - name: build
                    type: orient
                    when: 'item.owned && param.rounds'
              - name: looped
                repeat:
                  until: 'previous.self.ok'
                  maxIterations: 3
                steps:
                  - name: self
                    type: orient
              - name: wrong
                type: orient
                when: 'item.owned || previous.self.ok || input.missing || param.absent || run.ran'
              - name: commit
                type: commit
                dependsOn: [wrong]
                message: 'carried: {carried.red}'
              - name: said
                type: pull-request
                dependsOn: [commit]
                title: 'carried again: {carried.red}'
                body: prompts/pr-body.md
            """);

        // Each is read where it is declared, and typed as what it is: a param is a text, and so is no list and no boolean.
        Assert.Equal(
            [
                "'check.items' yields a text, where a list is read: the plan check checks the work items it holds",
                "'itemised.forEach' yields a text, where a list is read: the group runs its steps once for each of its items",
                "'itemised.build.when' joins 'param.rounds', which is a text, with &&; && joins booleans, and nothing is read as true or as false but true and false",
                "'looped.repeat.until' reads 'previous.self.ok', and the output of step 'looped.self', an orient step, has no property 'ok'",
                "'wrong.when' reads 'item.owned', whose 'item' names the work item of a forEach group, and no group holding 'wrong' runs one",
                "'wrong.when' reads 'previous.self.ok', whose 'previous' names the iteration of a repeat group before this one, and no group holding 'wrong' runs one",
                "'wrong.when' reads 'input.missing', and the workflow declares no input 'missing'",
                "'wrong.when' reads 'param.absent', and the workflow declares no param 'absent'",
                "'said.title' reads 'carried.red', whose 'carried' says what the checks upstream of a commit checked, and 'said' is no commit step",
            ],
            problems);
    }

    /// <summary>
    /// A dependency is a sibling declared before the step that is no always step; one declared after it, one of another
    /// group, the step itself and an always step - started by the end of the session, which nothing waits for - are each
    /// refused, each in their own words. Depending on a handler is not: a handler the ending it answers to never raised
    /// satisfies it, as the shipped flow's folds depend on their menders.
    /// </summary>
    [Fact]
    public void ADependency_IsAnEarlierSibling()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: report
                type: orient
                always: true
              - name: after-report
                type: orient
                dependsOn: [report]
              - name: gate
                type: test
                dependsOn: [release]
              - name: release
                type: orient
                dependsOn: [release]
              - name: mender
                type: reason
                agent: mender
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                on:
                  step: gate
                  outcome: failure
                then: gate
              - name: waiter
                type: orient
                dependsOn: [mender]
              - name: stranger
                type: orient
                dependsOn: [elsewhere.orient]
              - name: twice
                type: orient
                dependsOn: [orient, orient]
            """);

        Assert.Equal(
            [
                "step 'after-report' depends on 'report', an always step; an always step is started by the end of the session, and no step waits for it",
                "step 'gate' depends on 'release', which is declared after it; steps are declared in the order they run, and a dependency declared after the step that waits for it is met never or too late",
                "step 'release' depends on itself; a step waits for what runs before it, and this one would wait for itself",
                "step 'stranger' depends on 'elsewhere.orient', which is no step declared beside it; a step waits for its own siblings, and a step of another group is waited for by the group that holds it",
                "step 'twice' depends on 'orient' more than once",
            ],
            problems);
    }

    /// <summary>
    /// A reason step writes in a worktree a create-agent step made before it, goes on with the work of a reason step
    /// declared before it or with its own, and cannot be independent of the very work it resumes; a step that only reads
    /// names no worktree, and only a step that asks says how often.
    /// </summary>
    [Fact]
    public void AReasonStep_WritesWhereAnAgentWasMade_AndGoesOnWithItsOwnOrAnotherReasonStepsWork()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: make
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                agent: implementer
                prompt: prompts/implement.md
                outputs: schemas/implement.json
                access: write
                in: make
                dependsOn: [make]
              - name: reads-but-names-in
                type: reason
                agent: reader
                prompt: prompts/read.md
                outputs: schemas/read.json
                in: make
                dependsOn: [make]
              - name: resumes
                type: reason
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                resume: implement
                agent: mender
                independent: true
              - name: makes-no-agent
                type: reason
                prompt: prompts/x.md
                outputs: schemas/x.json
              - name: folding
                type: fold
                of: implement
              - name: folding-wrong
                type: fold
                of: reads-but-names-in
              - name: writes-nowhere
                type: reason
                agent: implementer
                prompt: prompts/implement.md
                outputs: schemas/implement.json
                access: write
              - name: writes-early
                type: reason
                agent: implementer
                prompt: prompts/implement.md
                outputs: schemas/implement.json
                access: write
                in: made-later
              - name: lost
                type: reason
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                resume: nowhere
              - name: off-an-agent
                type: reason
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                resume: make
              - name: early
                type: reason
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                resume: thought-later
              - name: quiet
                type: reason
                agent: reader
                prompt: prompts/read.md
                outputs: schemas/read.json
                askRounds: 2
              - name: made-later
                type: create-agent
                agent: implementer
              - name: thought-later
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
            """);

        Assert.Equal(
            [
                "step 'reads-but-names-in' reads and names 'in'; a reading step works as an agent of its own that only reads, never in a worktree a create-agent step made",
                "step 'resumes' resumes 'implement' and names agent; a step that goes on with another's work runs in that step's agent, on its model and in its worktree, and names none of agent, client, tier, model, access, in or writes",
                "step 'resumes' is independent and resumes 'implement'; independence is never being given the author's work, and resuming is going on with exactly that",
                "step 'makes-no-agent' names no agent and resumes no step; a reason step runs an agent of its own, or goes on with the agent of the step it resumes",
                "step 'folding' names 'implement' as its of, which is a reason step; an agent is made by a create-agent step",
                "step 'folding-wrong' names 'reads-but-names-in' as its of, which is a reason step; an agent is made by a create-agent step",
                "step 'writes-nowhere' writes and names no 'in'; a writing step works in an agent's worktree, and the create-agent step that made it is the one to name",
                "step 'writes-early' works in 'made-later', which is declared after it; a worktree cannot be worked in before it is made",
                "step 'lost' resumes 'nowhere', which is no step an enclosing group declares",
                "step 'off-an-agent' resumes 'make', which is a create-agent step; only a reason step leaves a conversation to go on with",
                "step 'early' resumes 'thought-later', which is declared after it; work cannot be gone on with before it is begun",
                "step 'quiet' says askRounds without ask; how often a step may ask is a step that asks's own bound",
            ],
            problems);
    }

    /// <summary>
    /// A reason step names the commit its tree starts at only where it only reads: one that writes, one that names a
    /// create-agent step's worktree with in, and one that goes on with the work of a step that writes each work where their
    /// work is folded from, which nothing brings to a commit, and naming one is refused. A reading step's commit - its own,
    /// or one going on with a reading step's work - holds, read as the template it is: one that reads a name no step
    /// declares is refused as any template's is.
    /// </summary>
    [Fact]
    public void TheCommitATreeStartsAt_IsAReadingStepsAlone()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: make
                type: create-agent
                agent: implementer
                dependsOn: [orient]
              - name: build
                type: reason
                agent: implementer
                access: write
                in: make
                dependsOn: [make]
                commit: '{orient.startCommit}'
                prompt: prompts/build.md
                outputs: schemas/build.json
              - name: peeks
                type: reason
                agent: reader
                in: make
                dependsOn: [make]
                commit: '{orient.startCommit}'
                prompt: prompts/read.md
                outputs: schemas/read.json
              - name: goes-on
                type: reason
                resume: build
                dependsOn: [build]
                commit: '{orient.startCommit}'
                prompt: prompts/build.md
                outputs: schemas/build.json
              - name: reads
                type: reason
                agent: reader
                dependsOn: [orient]
                commit: '{orient.startCommit}'
                prompt: prompts/read.md
                outputs: schemas/read.json
              - name: reads-on
                type: reason
                resume: reads
                dependsOn: [reads]
                commit: '{orient.startCommit}'
                prompt: prompts/read.md
                outputs: schemas/read.json
              - name: misreads
                type: reason
                agent: reader
                dependsOn: [orient]
                commit: '{nowhere.sha}'
                prompt: prompts/read.md
                outputs: schemas/read.json
            """);

        const string OnlyReads = "a tree starts at a commit only where its step only reads - the engine's own read-only agent's, brought there as the step starts - "
            + "and a worktree a create-agent step made holds work that is folded, which no step brings to a commit";

        Assert.Equal(
            [
                $"step 'build' writes and names commit; {OnlyReads}",
                "step 'peeks' reads and names 'in'; a reading step works as an agent of its own that only reads, never in a worktree a create-agent step made",
                $"step 'peeks' works in 'make' and names commit; {OnlyReads}",
                $"step 'goes-on' goes on with the work of 'build', which writes, and names commit; {OnlyReads}",
                "'misreads.commit' reads 'nowhere.sha', which no step before 'misreads', no input and no param provides",
            ],
            problems);
    }

    /// <summary>
    /// A step goes on with its own work only where it runs again - inside a repeat, where a handler's then sends the run
    /// back to it, or in the recovery - and only such a step has a resume prompt to be asked with when it does; it began
    /// that work, so it names the agent definition it works by. A step that goes on with another's work runs in that
    /// step's agent, on its model and in its worktree, and so names none of them, nor what it writes.
    /// </summary>
    [Fact]
    public void AStepGoesOnWithItsOwnWork_OnlyWhereItRunsAgain_AndWithAnothersNamingNothingOfItsOwn()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: make
                type: create-agent
                agent: implementer
              - name: once
                type: reason
                agent: thinker
                resume: once
                prompt: prompts/think.md
                resumePrompt: prompts/again.md
                outputs: schemas/think.json
              - name: looped
                repeat:
                  until: 'again.ok'
                  maxIterations: 2
                steps:
                  - name: again
                    type: reason
                    agent: thinker
                    resume: again
                    prompt: prompts/think.md
                    resumePrompt: prompts/again.md
                    outputs: schemas/think.json
                  - name: alone
                    type: reason
                    resume: alone
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: after-alone
                    type: reason
                    resume: alone
                    dependsOn: [alone]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
              - name: sent-back
                type: reason
                agent: thinker
                resume: sent-back
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: gate
                type: test
                dependsOn: [sent-back]
                onFailure: recover
              - name: mend
                type: orient
                on:
                  step: gate
                  outcome: failure
                then: sent-back
              - name: builder
                type: reason
                agent: implementer
                access: write
                in: make
                dependsOn: [make]
                prompt: prompts/implement.md
                outputs: schemas/implement.json
              - name: borrows
                type: reason
                resume: builder
                agent: other
                client: cli
                tier: best
                access: write
                in: make
                dependsOn: [make]
                writes: [src/**]
                prompt: prompts/mend.md
                resumePrompt: prompts/again.md
                outputs: schemas/implement.json
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  agent: diagnostician
                  resume: diagnose
                  prompt: prompts/diagnose.md
                  resumePrompt: prompts/rediagnose.md
                  outputs: schemas/diagnosis.json
            """);

        Assert.Equal(
            [
                "step 'once' resumes itself and runs once; a step goes on with its own work only where it runs again - inside a repeat, where a handler's then sends the run back to it, or as a step of the recovery",

                // A step that goes on with its own work begins it, so the definition it works by is its own to name: the
                // check refuses it once there, never again at each step that goes on with it.
                "step 'looped.alone' names no agent and resumes itself; a step that goes on with its own work works by the agent definition it began it with, which it names",
                "step 'borrows' resumes 'builder' and names agent, client, tier, access, in, writes; a step that goes on with another's work runs in that step's agent, on its model and in its worktree, and names none of agent, client, tier, model, access, in or writes",
                "step 'borrows' says resumePrompt and does not resume itself; resumePrompt is what a step that goes on with its own work is asked with when it runs again, and any other step is asked with its prompt",
            ],
            problems);

        // The model is one of the keys too, named alone where the step names no tier beside it.
        Assert.Equal(
            ["step 'borrows' resumes 'builder' and names model; a step that goes on with another's work runs in that step's agent, on its model and in its worktree, and names none of agent, client, tier, model, access, in or writes"],
            Problems(
                """
                name: default
                steps:
                  - name: builder
                    type: reason
                    agent: implementer
                    prompt: prompts/implement.md
                    outputs: schemas/implement.json
                  - name: borrows
                    type: reason
                    resume: builder
                    model: some-model
                    prompt: prompts/mend.md
                    outputs: schemas/implement.json
                """));
    }

    /// <summary>
    /// A group loops one way - once for each work item, or again and again until a bound - gathers as a block, and a
    /// repeat's rounds come with what keeps the loop going past them.
    /// </summary>
    [Fact]
    public void AGroup_LoopsOneWay_GathersAsABlock_AndRepeatsWithAWholeBound()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: check
                type: validate-plan
                items: 'plan.items'
              - name: both
                forEach: 'check.items'
                repeat:
                  until: 'inner.hasLegs'
                  maxIterations: 3
                gather: [findings]
                steps:
                  - name: inner
                    type: orient
              - name: unbouned
                repeat:
                  until: 'inner.hasLegs'
                steps:
                  - name: inner
                    type: orient
              - name: roundless
                repeat:
                  until: 'inner.hasLegs'
                  maxIterations: 3
                  blocking: 'any(check.problems, it != ''low'')'
                steps:
                  - name: inner
                    type: orient
              - name: blockless
                repeat:
                  until: 'inner.hasLegs'
                  rounds: 3
                steps:
                  - name: inner
                    type: orient
              - name: doubly
                repeat:
                  until: 'inner.hasLegs'
                  maxIterations: 3
                  rounds: 2
                  blocking: 'inner.hasLegs'
                steps:
                  - name: inner
                    type: orient
            """);

        Assert.Equal(
            [
                "group 'both' says both forEach and repeat; a group runs its steps once for each work item, or again and again until its bound is met, and a group that did both would never tell which it was doing",
                "group 'both' gathers and loops; gather is a block's, which runs its steps once and gathers what they wrote into one list",
                "group 'unbouned' repeats with no bound; give maxIterations, or rounds with blocking, so the loop always has an end",
                "group 'roundless' says blocking without rounds; past the rounds is the only place either is read",
                "group 'blockless' repeats in rounds and says no blocking; blocking is what says, past the rounds, whether what is left must still be dealt with, and a loop without it would end with the rounds whatever was left",
                "group 'doubly' repeats to maxIterations 3 and to rounds 2; one bound says the most iterations, the other says the rounds to follow and what keeps the loop going past them, and a loop with both would never tell which it was asked",
            ],
            problems);
    }

    /// <summary>
    /// A repeat's until is read once each iteration has ended, so it reads what the iterations produce: a member's
    /// output, by its name or its path from the root, or the previous iteration's. One that reads none of it - only steps
    /// before the loop, or the run's inputs - says the same after every iteration, and is refused.
    /// </summary>
    [Fact]
    public void ARepeatsUntil_ReadsWhatItsOwnStepsProduce()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: done
            steps:
              - name: check
                type: orient
              - name: blind
                repeat:
                  until: 'check.hasLegs || empty(input.done)'
                  maxIterations: 3
                steps:
                  - name: inner
                    type: orient
              - name: seeing
                repeat:
                  until: 'check.hasLegs && inner.hasLegs'
                  maxIterations: 3
                steps:
                  - name: inner
                    type: orient
              - name: by-path
                repeat:
                  until: 'by-path.deep.inner.hasLegs'
                  maxIterations: 3
                steps:
                  - name: deep
                    steps:
                      - name: inner
                        type: orient
              - name: remembering
                repeat:
                  until: 'previous.inner.hasLegs'
                  maxIterations: 3
                steps:
                  - name: inner
                    type: orient
            """);

        Assert.Equal(
            ["group 'blind' repeats until 'check.hasLegs || empty(input.done)', which reads nothing its own steps produce; no iteration could change what it says, so the loop would stop after its first or run to its bound"],
            problems);
    }

    /// <summary>
    /// A step is named as everything reads it - a lower-case word, no reserved word, one to a sibling list - and a
    /// declaration that a default always supplies is never also required.
    /// </summary>
    [Fact]
    public void StepsAndDeclarations_AreNamedAsEverythingReadsThem()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: Uppercase
                type: orient
              - name: latest
                type: orient
              - name: orient
                type: orient
            inputs:
              - name: request
                options: [yes, 'no']
                default: maybe
                required: true
            params:
              - name: fine
            outputs:
              - name: title
                from: 'orient.branch'
            """);

        Assert.Equal(
            [
                "input 'request' is required and declares a default: a default always supplies the value, so required would never refuse. Give the default, or require the value.",
                "input 'request' defaults to 'maybe', which is not one of its options ('yes', 'no'); a run that used the default would be refused for the value the file itself gave",
                "step 'Uppercase' is named 'Uppercase', which is not a lower-case word with dashes within; a read's segments are told apart by dots, so a name may not hold one",
                "step 'latest' is named 'latest', a word a definition reads for its own; a read could not tell the step from the word",
                "two steps of 'the flow's root' are named 'orient'; what depends on it, or reads it, could only ever mean one of them",
            ],
            problems);
    }

    /// <summary>
    /// An option that gives another round is one the step offers, of a step in a loop, and only a person's word: what answers it
    /// beforehand would give it in every round it makes.
    /// </summary>
    [Fact]
    public void AnotherRound_IsAPersonsWordAlone_AndOfAStepInALoop()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: go
            steps:
              - name: orient
                type: orient
              - name: outside
                type: pause
                question: what now?
                person: true
                options: [go, stop]
                anotherRound: [go]
                endsTheLoop: [stop]
              - name: rounds
                repeat:
                  until: "inside.answer == 'stop'"
                  maxIterations: 2
                steps:
                  - name: inside
                    type: pause
                    question: and now?
                    options: [go, stop]
                    anotherRound: [go, on]
                    preAnswer:
                      - when: "input.go == 'yes'"
                        answer: go
                  - name: right
                    type: pause
                    person: true
                    question: and then?
                    options: [go, stop]
                    anotherRound: [go]
                    endsTheLoop: [stop, go, halt]
            """);

        Assert.Equal(
            [
                "step 'outside' says endsTheLoop, and is no step of a group that repeats and reads its until at each iteration's end; only such a loop is ended by what one of its steps was answered",
                "step 'outside' says anotherRound, and no group around it repeats; there is no loop to go round once more",
                "step 'rounds.inside' says the option 'on' gives another round, and offers no such option",
                "step 'rounds.inside' says anotherRound without person: true; an answer a configuration gives beforehand would be given in every round it makes, and the loop would never end",
                "step 'rounds.inside' is answered beforehand with 'go', which gives another round (anotherRound); it would be given in every round it makes, and the loop would never end",
                "step 'rounds.right' says the option 'halt' ends the loop, and offers no such option",
                "step 'rounds.right' says the option 'go' both gives the loop another round and ends it",
            ],
            problems);
    }

    /// <summary>
    /// A person's pause offers what it takes and is never answered beforehand; another's may be, and the answer's kind
    /// is one the engine raises.
    /// </summary>
    [Fact]
    public void APersonsPause_IsNeverAnsweredByAConfiguration_AndAKindIsOneTheEngineRaises()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: asked
                type: pause
                question: what now?
                person: true
                answers:
                  pause: continue
              - name: offered
                type: pause
                dependsOn: [asked]
                question: and now?
                options: [go, stop]
                text: [halt]
                approves: [halt]
            answers:
              unboundLoop: accept
            """);

        Assert.Equal(
            [
                "the workflow answers the kind 'unboundLoop', which is no question kind. Known: 'loopBound', 'visitBound', 'recoveryBound', 'openAgents', 'foldNewRows', 'foldLostRows', 'foldOverCells', 'foldTwoChanges', 'foldConflicts', 'foldOutside', 'turnLimit', 'truncated', 'stepBudget', 'contextLimit', 'runBudget', 'noChecks', 'checksUnsettled', 'checksPending', 'failure', 'pause', 'ask', 'buildOutputs', 'compilerId', 'olderIssue', 'disagreement', 'submodule', 'submoduleKept', 'pathTooLong', 'launchElsewhere'.",
                "step 'asked' answers 'pause' and says person: the step is one only a person answers",
                "step 'asked' offers no options; a question with nothing to answer leaves a person typing into a run that reads nothing",
                "step 'offered' says the option 'halt' takes a text, and offers no such option",
                "step 'offered' says the option 'halt' approves its submodules, and offers no such option",
                "step 'offered' says approves, and names no submodules; the two go together",
            ],
            problems);
    }

    /// <summary>
    /// The amend block names steps of the flow and an input the workflow declares, and its planner is a reason step.
    /// </summary>
    [Fact]
    public void AnAmendBlockNamesStepsAndAnInput()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: request
            steps:
              - name: orient
                type: orient
              - name: replan
                type: reason
                agent: planner
                prompt: prompts/update.md
                outputs: schemas/update.json
            amend:
              input: ask
              before: orient
              step: orient
              scope: 'replan.scope'
              whenAddScope: missing-add
              whenChangeScope: missing-change
              whenRemoveScope: missing-remove
            """);

        Assert.Equal(
            [
                "amend.input names 'ask', which the workflow does not declare as an input",
                "amend.step names 'orient', a orient step; a plan is updated by a reasoning agent, and no other step holds the conversation it is updated in",
                "amend.whenAddScope names 'missing-add', which is no step of the flow",
                "amend.whenChangeScope names 'missing-change', which is no step of the flow",
                "amend.whenRemoveScope names 'missing-remove', which is no step of the flow",
            ],
            problems);

        // Nothing is planned again past a step of the flow's own stages, and the updated plan goes on beside its planner.
        Assert.Equal(
            [
                "amend.before names 'stage.inner', which is a step inside the group 'stage'; a change is planned again only while the flow's own stages still have a step to plan it",
                "amend.then names 'inner', which is no step declared beside 'replan'",
                "amend names neither input nor changedAnswerMinutes; at least one is named - the text input an amendment adds to, or the minutes the last answer can be changed for - and neither has a default",
                "amend.whenAddScope names 'replan', which is declared directly in no forEach group: a work item is built by a step of the group that runs once for each, the work-item group",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: replan
                    type: reason
                    agent: planner
                    prompt: prompts/update.md
                    outputs: schemas/update.json
                  - name: stage
                    steps:
                      - name: inner
                        type: orient
                amend:
                  before: stage.inner
                  step: replan
                  then: inner
                  scope: 'replan.scope'
                  whenAddScope: replan
                  whenChangeScope: replan
                  whenRemoveScope: replan
                """));

        Assert.Equal(
            [
                "amend.before names 'nowhere', which is no step of the flow",
                "amend.step names 'planning.replan', which is no step of the flow",
                "amend names neither input nor changedAnswerMinutes; at least one is named - the text input an amendment adds to, or the minutes the last answer can be changed for - and neither has a default",
                "amend.whenAddScope names 'replan', which is declared directly in no forEach group: a work item is built by a step of the group that runs once for each, the work-item group",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: replan
                    type: reason
                    agent: planner
                    prompt: prompts/update.md
                    outputs: schemas/update.json
                amend:
                  before: nowhere
                  step: planning.replan
                  scope: 'replan.scope'
                  whenAddScope: replan
                  whenChangeScope: replan
                  whenRemoveScope: replan
                """));
    }

    /// <summary>
    /// A plan update's scope is read once the update stands, when its planner and what its then set going have come to
    /// rest: every step is behind it, the group around its planner among them, which a step of the group could not
    /// read while it runs.
    /// </summary>
    [Fact]
    public void APlanUpdatesScope_ReadsTheGroupAroundItsPlanner()
    {
        Assert.Empty(Problems(
            """
            name: default
            inputs:
              - name: request
            steps:
              - name: planning
                gather: [scope]
                steps:
                  - name: replan
                    type: reason
                    agent: planner
                    prompt: prompts/update.md
                    outputs: schemas/update.json
                  - name: check
                    type: orient
                    dependsOn: [replan]
              - name: item-check
                type: validate-plan
                dependsOn: [planning]
                items: 'planning.replan.items'
              - name: items
                dependsOn: [item-check]
                forEach: 'item-check.items'
                steps:
                  - name: build
                    type: orient
            amend:
              input: request
              step: planning.replan
              then: check
              scope: 'planning.scope'
              whenAddScope: items.build
              whenChangeScope: items.build
              whenRemoveScope: items.build
            """));
    }

    /// <summary>
    /// A workflow that takes plan updates whole: a planner beside the plan it goes on with, a work-item group expanding
    /// from the items of the check it waits for through another step, and an alternative beside the step that builds an
    /// item. The tests of the amend block change one thing of it at a time.
    /// </summary>
    private const string Amended = """
        name: default
        inputs:
          - name: request
          - name: notes
            kind: file
        steps:
          - name: intake
            type: reason
            agent: triage
            prompt: prompts/intake.md
            outputs: schemas/intake.json
          - name: planning
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: check
                type: validate-plan
                dependsOn: [plan]
                items: 'plan.latest.items'
              - name: plan-update
                type: reason
                resume: plan
                prompt: prompts/plan-update.md
                outputs: schemas/plan.json
          - name: item-check
            type: validate-plan
            dependsOn: [planning]
            items: 'planning.plan.latest.items'
          - name: gate
            type: orient
            dependsOn: [item-check]
          - name: items
            dependsOn: [gate]
            forEach: 'item-check.items'
            steps:
              - name: item-agent
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                agent: implementer
                access: write
                in: item-agent
                dependsOn: [item-agent]
                when: "piece.kind != 'removed'"
                prompt: prompts/implement.md
                outputs: schemas/implement.json
              - name: redo
                type: reason
                agent: implementer
                access: write
                in: item-agent
                prompt: prompts/redo.md
                outputs: schemas/implement.json
              - name: verify
                type: orient
                dependsOn: [implement]
        amend:
          input: request
          changedAnswerMinutes: 1
          step: planning.plan-update
          then: check
          scope: 'plan.latest.scope'
          whenAddScope: items.implement
          whenChangeScope: items.redo
          whenRemoveScope: items.implement
        """;

    /// <summary>
    /// The member <c>amend.judged</c> names is one of the planning step's answer that holds a judgement whole, in a workflow
    /// that takes an amendment and whose end waits for a person's decision; and no configuration decides for them.
    /// </summary>
    [Fact]
    public void WhatJudgesADisagreement_IsAMemberOfThePlanningStepsAnswer()
    {
        const string Whole = """{"type":"object","additionalProperties":false,"properties":{"items":{"type":"array"},"scope":{"type":"array"},"disagreement":{"type":"object","additionalProperties":false,"properties":{"verdict":{"type":"string"},"why":{"type":"string"},"shown":{"type":"array","items":{"type":"string"}},"keepDays":{"type":"number"},"mineDays":{"type":"number"}}}}}""";
        var judging = Amended.Replace("  then: check\n", "  before: item-check\n  judged: disagreement\n  then: check\n", StringComparison.Ordinal);

        static IReadOnlyList<string> Judged(string flow, string schema)
            => [.. WorkflowValidator.Validate(Parse(flow), hasCommitTemplate: false, files: (named, _) => named == "schemas/plan.json" ? schema : null)
                .Where(problem => problem.Contains("disagreement", StringComparison.Ordinal))];

        Assert.Equal("disagreement", Parse(judging).Amend!.Judged);
        Assert.Empty(Judged(judging, Whole));
        Assert.Equal(
            ["amend.judged names 'disagreement', which the schema 'schemas/plan.json' of step 'planning.plan-update' does not hold: that step's answer says there whether a person's disagreement with a work item holds"],
            Judged(judging, """{"type":"object","additionalProperties":false,"properties":{"items":{"type":"array"},"scope":{"type":"array"}}}"""));
        Assert.Equal(
            ["amend.judged names 'disagreement', and the schema 'schemas/plan.json' of step 'planning.plan-update' holds no shown, mineDays there: a judgement is verdict, why, shown, keepDays, mineDays"],
            Judged(judging, Whole.Replace("\"shown\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},", string.Empty, StringComparison.Ordinal).Replace(",\"mineDays\":{\"type\":\"number\"}", string.Empty, StringComparison.Ordinal)));
        Assert.Equal(
            ["amend.judged names what judges a person's disagreement with a work item, and amend names no input: a disagreement is an amendment, which this workflow takes none of"],
            Judged(judging.Replace("  input: request\n", string.Empty, StringComparison.Ordinal), Whole));
        Assert.Equal(
            ["amend.judged names what judges a person's disagreement with a work item, and amend names no before: the run goes on while a person decides one turned down, and the step its end begins with, which waits for them, is before's"],
            Judged(judging.Replace("  before: item-check\n", string.Empty, StringComparison.Ordinal), Whole));
        Assert.Equal(
            ["the workflow answers 'disagreement': whether a work item stays as it is, against what a person said of it, is theirs to say, and no line of a workflow says it"],
            Judged($"{judging}\nanswers:\n  disagreement: keep\n", Whole));
    }

    /// <summary>
    /// V44: a plan update is taken for an amended request, for a changed answer, or both - so the amend block names at
    /// least one of input and changedAnswerMinutes, neither having a default - and an amendment adds words to a text input.
    /// </summary>
    [Fact]
    public void APlanUpdate_IsTakenForAnAmendmentOrAChangedAnswer_IntoATextInput()
    {
        Assert.Empty(Problems(Amended));
        Assert.Empty(Problems(Amended.Replace("  input: request\n", string.Empty, StringComparison.Ordinal)));
        Assert.Empty(Problems(Amended.Replace("  changedAnswerMinutes: 1\n", string.Empty, StringComparison.Ordinal)));

        Assert.Equal(
            ["amend names neither input nor changedAnswerMinutes; at least one is named - the text input an amendment adds to, or the minutes the last answer can be changed for - and neither has a default"],
            Problems(Amended.Replace("  input: request\n  changedAnswerMinutes: 1\n", string.Empty, StringComparison.Ordinal)));

        Assert.Equal(
            ["amend.input names 'notes', a file input; an amendment adds words to the request, which a text input holds"],
            Problems(Amended.Replace("input: request", "input: notes", StringComparison.Ordinal)));
    }

    /// <summary>
    /// V44: the step that plans an update is raised by an update alone, in the newest instance of its scope - so it is
    /// one step, in no forEach, no always group and no handler's; it says no on, when, dependsOn or maxVisits; it goes on with the work
    /// of a step beside it; and its then never sends the run back to itself, which would be it calling itself.
    /// </summary>
    [Fact]
    public void TheStepThatPlansAnUpdate_IsOneStep_RaisedByAnUpdateAlone()
    {
        Assert.Equal(
            [
                "amend.step names 'planning.plan-update', which says when, dependsOn: the step that plans an update is raised by an update alone - never by an ending, never passed by, waiting for nothing and counted against no bound",
                "amend.step sends the run back to itself (amend.then: plan-update), and so calls itself; a step never does - one that is to run again after it failed says retries",
            ],
            Problems(Amended
                .Replace("resume: plan\n        prompt", "resume: plan\n        dependsOn: [check]\n        when: 'check.ok'\n        prompt", StringComparison.Ordinal)
                .Replace("then: check", "then: plan-update", StringComparison.Ordinal)));

        // One of many, going on with a step outside its own scope.
        Assert.Equal(
            [
                "amend.step names 'items.replan', which is inside the forEach 'items': the step that plans an update is one step, not one of many",
                "amend.step names 'items.replan', which goes on with 'intake', and 'intake' is not declared beside it: the step that plans an update goes on with the work of a step of its own scope",
            ],
            Problems(Amended
                .Replace(
                    "        dependsOn: [implement]\n",
                    "        dependsOn: [implement]\n      - name: replan\n        type: reason\n        resume: intake\n        prompt: prompts/plan-update.md\n        outputs: schemas/intake.json\n",
                    StringComparison.Ordinal)
                .Replace("  step: planning.plan-update\n  then: check\n  scope: 'plan.latest.scope'", "  step: items.replan\n  scope: 'replan.latest.scope'", StringComparison.Ordinal)));

        Assert.Equal(
            ["amend.step names 'wrap.replan', which is inside the always group 'wrap': the step that plans an update is raised while the run works, and an always group runs once, at the session's end"],
            Problems(Amended
                .Replace(
                    "amend:\n",
                    "  - name: wrap\n    always: true\n    steps:\n      - name: replan\n        type: reason\n        agent: planner\n        prompt: prompts/plan.md\n        outputs: schemas/plan.json\namend:\n",
                    StringComparison.Ordinal)
                .Replace("  step: planning.plan-update\n  then: check\n  scope: 'plan.latest.scope'", "  step: wrap.replan\n  scope: 'replan.latest.scope'", StringComparison.Ordinal)));
    }

    /// <summary>
    /// V44: the step that plans an update is in no handler's group, at any depth under one and through a use: the group is there only once its ending came, and
    /// a run sent back over what it answers leaves it. The same step beside such a group is taken. Red where the check lets it stand.
    /// </summary>
    /// <param name="place">What stands for the step: in the handler's group <c>itself</c>, <c>deep</c> in a group of it, in a workflow a step of it <c>uses</c>, or <c>beside</c> it.</param>
    /// <param name="named">Its path, as the check names it; null where it is taken.</param>
    [Theory]
    [InlineData("itself", "wrap.replan")]
    [InlineData("deep", "wrap.inner.replan")]
    [InlineData("uses", "wrap.part.replan")]
    [InlineData("beside", null)]
    public void TheStepThatPlansAnUpdate_StandsInNoHandlersGroup(string place, string? named)
    {
        static string Replan(int indent) => string.Concat(new[] { "- name: replan", "  type: reason", "  agent: planner", "  prompt: prompts/plan.md", "  outputs: schemas/plan.json" }.Select(line => $"{new string(' ', indent)}{line}\n"));
        const string Wrap = "  - name: wrap\n    on: {step: gate, outcome: failure}\n    steps:\n";
        var steps = place switch
        {
            "itself" => Wrap + Replan(6),
            "deep" => Wrap + "      - name: inner\n        steps:\n" + Replan(10),
            "uses" => Wrap + "      - name: part\n        use: ./part/part.yml\n",
            _ => Wrap + "      - name: look\n        type: orient\n" + Replan(2),
        };
        var flow = Amended
            .Replace("amend:\n", steps + "amend:\n", StringComparison.Ordinal)
            .Replace("  step: planning.plan-update\n  then: check\n  scope: 'plan.latest.scope'", $"  step: {named ?? "replan"}\n  scope: 'replan.latest.scope'", StringComparison.Ordinal);

        var problems = WorkflowValidator.Validate(Resolved(flow, ("flow/part/part.yml", "name: part\nsteps:\n" + Replan(2))), hasCommitTemplate: false).Where(problem => problem.Contains("handler's group", StringComparison.Ordinal));

        Assert.Equal(
            named is null ? [] : [$"amend.step names '{named}', which is inside 'wrap', a handler's group (on): that group is there only once what it answers has ended so, and is left as the run is sent back over that, while an update may come at any time; name a step outside such a group"],
            problems);
    }

    /// <summary>
    /// V46: whenAddScope names the step that builds a work item - declared directly in a forEach group, outside every
    /// always group, and no handler, since it begins its instance's work.
    /// </summary>
    [Fact]
    public void TheStepThatBuildsAWorkItem_BeginsAnInstanceOfAForEachGroup_WhileTheRunWorks()
    {
        Assert.Equal(
            [
                "amend.whenAddScope names 'items.retry', which is inside the always group 'items': a work item is built while the run works, and an always group runs once, at the session's end",
                "amend.whenAddScope names 'items.retry', a handler raised by 'implement': the step that builds a work item begins its instance's work, and a handler is raised by another step's ending",
            ],
            Problems(Amended
                .Replace("    dependsOn: [gate]\n", "    dependsOn: [gate]\n    always: true\n", StringComparison.Ordinal)
                .Replace(
                    "        dependsOn: [implement]\n",
                    "        dependsOn: [implement]\n      - name: retry\n        type: reason\n        agent: implementer\n        access: write\n        in: item-agent\n        on:\n          step: implement\n          outcome: failure\n        prompt: prompts/implement.md\n        outputs: schemas/implement.json\n",
                    StringComparison.Ordinal)
                .Replace("whenAddScope: items.implement", "whenAddScope: items.retry", StringComparison.Ordinal)
                .Replace("whenRemoveScope: items.implement", "whenRemoveScope: items.retry", StringComparison.Ordinal)));
    }

    /// <summary>
    /// V46: whenChangeScope and whenRemoveScope each name the step that builds a work item or an alternative beside it, of
    /// its type, that runs in its place - with its dependencies and under its name - so the alternative says no
    /// dependsOn, when, on, resume or always of its own, and no other step names it: one that does is said once for each way
    /// it names it, however often.
    /// </summary>
    [Fact]
    public void TheStepsThatCarryAnUpdate_AreAlternativesAtOnePlace_NamedByTheBuildersName()
    {
        Assert.Equal(
            [
                "step 'items.redo' works in the agent 'items.item-agent' makes, and does not wait for it: name 'item-agent', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made",
                "step 'items.verify' depends on 'undo' more than once",
                "amend.whenChangeScope names 'planning.plan', which is not declared beside 'items.implement': the three are alternatives at one place of one forEach group",
                "amend.whenRemoveScope names 'items.undo', a orient step, and 'items.implement' is a reason step: an alternative runs in that step's place, and is of its type",
                "amend.whenRemoveScope names 'items.undo', which says dependsOn, when: it runs in the place of 'implement', with that step's dependencies, and begins the work of its instance - the one thing it may say of its own is a when that reads one input of the used workflow alone, which holds it off where a use fills that input",
                "step 'items.after-undo' is raised by 'undo': 'undo' runs in the place of 'implement', and is named by that step's name",
                "step 'items.after-undo' sends the run to 'undo': 'undo' runs in the place of 'implement', and is named by that step's name",
                "step 'items.verify' depends on 'undo': 'undo' runs in the place of 'implement', and is named by that step's name",
            ],
            Problems(Amended
                .Replace(
                    "      - name: verify\n        type: orient\n        dependsOn: [implement]\n",
                    "      - name: undo\n        type: orient\n        dependsOn: [item-agent]\n        when: 'item.ok'\n      - name: after-undo\n        type: orient\n        on:\n          step: undo\n          outcome: failure\n        then: undo\n      - name: verify\n        type: orient\n        dependsOn: [implement, undo, undo]\n",
                    StringComparison.Ordinal)
                .Replace("whenChangeScope: items.redo", "whenChangeScope: planning.plan", StringComparison.Ordinal)
                .Replace("whenRemoveScope: items.implement", "whenRemoveScope: items.undo", StringComparison.Ordinal)));

        // A step that goes on with an alternative's work names it too.
        Assert.Equal(
            ["step 'items.mend' resumes 'redo': 'redo' runs in the place of 'implement', and is named by that step's name"],
            Problems(Amended.Replace(
                "        dependsOn: [implement]\n",
                "        dependsOn: [implement]\n      - name: mend\n        type: reason\n        resume: redo\n        on:\n          step: verify\n          outcome: failure\n        prompt: prompts/mend.md\n        outputs: schemas/implement.json\n",
                StringComparison.Ordinal)));
    }

    /// <summary>
    /// V47: where a workflow takes plan updates, the work-item group expands from the items of a validate-plan step beside
    /// it that it waits for, directly or through others - the check the items an update places in a round are checked by
    /// with the round's own. A forEach refused for itself - yielding what is no list, reading a name nothing provides - is
    /// said once, for that. Without an amend block a forEach expands from whatever it reads.
    /// </summary>
    [Fact]
    public void TheWorkItemGroup_ExpandsFromTheItemsOfACheckItWaitsFor()
    {
        Assert.Equal(
            ["group 'items' expands from 'planning.plan.latest.items', which no validate-plan step checked: with an amend block the work items of a round are checked together with those an update places in it, by the check the group expands from"],
            Problems(Amended.Replace("forEach: 'item-check.items'", "forEach: 'planning.plan.latest.items'", StringComparison.Ordinal)));

        // One defect, said once: what is no list, and a name nothing provides, are refused for what they are.
        Assert.Equal(
            ["'items.forEach' yields a boolean, where a list is read: the group runs its steps once for each of its items"],
            Problems(Amended.Replace("forEach: 'item-check.items'", "forEach: 'true'", StringComparison.Ordinal)));

        Assert.Equal(
            ["'items.forEach' reads 'nothing.items', which no step before 'items', no input and no param provides"],
            Problems(Amended.Replace("forEach: 'item-check.items'", "forEach: 'nothing.items'", StringComparison.Ordinal)));

        Assert.Equal(
            ["group 'items' expands from 'item-check.items', and waits for 'item-check' neither directly nor through the steps it depends on: the work items it runs are the ones that check checked, once it has ended"],
            Problems(Amended.Replace("    dependsOn: [gate]\n    forEach", "    dependsOn: [planning]\n    forEach", StringComparison.Ordinal)));

        Assert.Empty(Problems(
            """
            name: default
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: items
                dependsOn: [plan]
                forEach: 'plan.latest.items'
                steps:
                  - name: build
                    type: orient
            """));
    }

    /// <summary>
    /// V46: a piece is the part of a plan update one instance of the work-item group carries, so only a step of that group
    /// reads it - not a step outside it, and nothing in a workflow that has no such group.
    /// </summary>
    [Fact]
    public void APiece_IsReadOnlyByAStepOfTheWorkItemGroup()
    {
        Assert.Equal(
            ["'outside.when' reads 'piece.kind', whose 'piece' is the part of a plan update a work item carries, and 'outside' is no step of the work-item group 'items'"],
            Problems(Amended.Replace("amend:\n", "  - name: outside\n    type: orient\n    when: \"piece.kind == 'added'\"\namend:\n", StringComparison.Ordinal)));

        Assert.Equal(
            ["'alone.when' reads 'piece.kind', whose 'piece' is the part of a plan update a work item carries, and the workflow has no work-item group: amend.whenAddScope names the step of a forEach group that builds one"],
            Problems(
                """
                name: default
                steps:
                  - name: alone
                    type: orient
                    when: "piece.kind == 'added'"
                """));
    }

    /// <summary>
    /// V43, V44 and V45: what only a prompt reads - the repository's bar for a recommendation, the advisor's question, the
    /// reporter's status and a plan update - no step's own key reads, in a template or in an expression.
    /// </summary>
    [Fact]
    public void WhatOnlyAPromptReads_IsReadByNoStepsKey()
    {
        Assert.Equal(
            [
                "'orient.when' reads 'recommendations': the repository's bar for a recommendation is text for an agent, and only a reason step's prompt and the advisor's read it",
                "'orient.when' reads 'question.kind': only the advisor's prompt reads a question",
                "'save.message' reads 'status.question': only the reporter's prompts read the status",
                "'save.message' reads 'update.cause': a plan update is told to an agent, and only the prompts of the step that plans it and of the steps of its scope read one",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: orient
                    type: orient
                    when: "!empty(recommendations) && question.kind == 'loopBound'"
                  - name: save
                    type: commit
                    dependsOn: [orient]
                    message: '{status.question} {update.cause}'
                """));
    }

    /// <summary>
    /// <see cref="Amended"/> with an advisor, a reporter and a pull request whose body is a file: every prompt the engine
    /// asks an agent with, and the one template it fills from a file.
    /// </summary>
    private static readonly string AmendedAndAsked = Amended
        .Replace(
            "steps:\n  - name: intake",
            "advisor:\n  agent: advisor\n  prompt: prompts/recommend.md\n  tier: best\nreporter:\n  agent: reporter\n  statusPrompt: prompts/status.md\n  askPrompt: prompts/ask.md\nsteps:\n  - name: intake",
            StringComparison.Ordinal)
        .Replace("amend:\n", "  - name: pr\n    type: pull-request\n    dependsOn: [items]\n    title: 'done'\n    body: prompts/body.md\namend:\n", StringComparison.Ordinal);

    /// <summary>
    /// V43, V44, V45 and V46 in a prompt, each said at the line it first stands on: a reason step's prompt reads the bar,
    /// a plan update where it is the step that plans one or a step of its scope, and a piece where it is a step of the
    /// work-item group; the advisor's prompt reads a question and the bar, the reporter's two the status - the person's
    /// question in the askPrompt alone - and none of the three a step by name or a skill; a pull request's body, which
    /// the engine fills and no agent reads, reads what a step's own keys read, and no skill.
    /// </summary>
    [Fact]
    public void APrompt_ReadsWhatOnlyAPromptReads_WhereItsAgentIsAskedIt()
    {
        var definition = AmendedAndAsked;

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/intake.md"] = "Bar: {recommendations}\nUse {skill.notes}.\n{update.cause}\n{question.kind}\n{status.facts}\n{piece.kind}\n",
            ["prompts/plan.md"] = "Bar: {recommendations}\nUpdate: {update.cause}, {update.work}\n",
            ["prompts/plan-update.md"] = "Since: {update.since}\n",
            ["prompts/implement.md"] = "Piece: {piece.kind}\n",
            ["prompts/redo.md"] = "Before: {piece.before}\nWork: {update.work}\n",
            ["prompts/body.md"] = "Ran: {run.ran}\nBar: {recommendations}\nUse {skill.notes}.\n{update.cause}\n",
            ["prompts/recommend.md"] = "On {question.kind} at {question.step}: {question.record}\nFor {input.request}, by {recommendations}\n{status.facts}\n{planning.plan.summary}\n{skill.notes}\n",
            ["prompts/status.md"] = "Facts: {status.facts}\nAsked: {status.question}\n{recommendations}\n{intake.summary}\n",
            ["prompts/ask.md"] = "Asked: {status.question}, by {status.records}\n{question.kind}\n",
        };

        const string Bar = "the repository's bar for a recommendation is text for an agent, and only a reason step's prompt and the advisor's read it";
        const string Update = "a plan update is told to an agent, and only the prompts of the step that plans it and of the steps of its scope read one";
        const string Skill = "a skill is text for an agent, and only a reason step's prompt takes one";

        Assert.Equal(
            [
                $"step 'intake' prompt 'prompts/intake.md' line 3 reads 'update.cause': {Update}",
                "step 'intake' prompt 'prompts/intake.md' line 4 reads 'question.kind': only the advisor's prompt reads a question",
                "step 'intake' prompt 'prompts/intake.md' line 5 reads 'status.facts': only the reporter's prompts read the status",
                "step 'intake' prompt 'prompts/intake.md' line 6 reads 'piece.kind', whose 'piece' is the part of a plan update a work item carries, and 'intake' is no step of the work-item group 'items'",
                $"step 'items.redo' prompt 'prompts/redo.md' line 2 reads 'update.work': {Update}",
                $"step 'pr' body 'prompts/body.md' line 2 reads 'recommendations': {Bar}",
                $"step 'pr' body 'prompts/body.md' line 3 names {{skill.notes}}: {Skill}",
                $"step 'pr' body 'prompts/body.md' line 4 reads 'update.cause': {Update}",
                "advisor prompt 'prompts/recommend.md' line 3 reads 'status.facts': only the reporter's prompts read the status",
                "advisor prompt 'prompts/recommend.md' line 4 reads 'planning.plan.summary': the advisor's prompt reads no step by name; what the run stored of the steps a question is about is {question.record}",
                $"advisor prompt 'prompts/recommend.md' line 5 names {{skill.notes}}: {Skill}",
                "reporter statusPrompt 'prompts/status.md' line 2 reads 'status.question': the status is the tool's own question, and no person wrote one",
                $"reporter statusPrompt 'prompts/status.md' line 3 reads 'recommendations': {Bar}",
                "reporter statusPrompt 'prompts/status.md' line 4 reads 'intake.summary': the reporter's prompts read no step by name; the run's directory, {status.records}, is all the reporter reads",
                "reporter askPrompt 'prompts/ask.md' line 2 reads 'question.kind': only the advisor's prompt reads a question",
            ],
            Problems(definition, files));

        Assert.Empty(Problems(definition));
    }

    /// <summary>
    /// The advisor's prompt and the reporter's two are held to the roots their fills give (<see cref="FlowPromptRoots"/>): a
    /// param, a run fact, a visit, an input or a value of the run's own that none of them is given is refused where the
    /// definition is checked, at its line, and what is given - a function and an any(...)'s own member beside it - is taken.
    /// Red where such a root passes the check, to read nothing where the agent is asked.
    /// </summary>
    [Fact]
    public void AnAgentsPrompt_ReadsOnlyTheRootsItsFillGives()
    {
        const string Advisor = "which the advisor's prompt may not read, given 'question', 'input', 'recommendations', 'text' and 'run' alone";
        const string Reporter = "which the reporter's prompts may not read, given 'status' alone";

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/recommend.md"] = "{os}\n{worktree}\n{visit}\n{run.name} {!empty(input.request)} {any(union(run.affectedTests), it != null)}\n",
            ["prompts/status.md"] = "{run.name}\n{empty(status.facts)}\n",
            ["prompts/ask.md"] = "{input.request}\n{step}\n",
        };

        Assert.Equal(
            [
                $"advisor prompt 'prompts/recommend.md' line 1 reads 'os', {Advisor}",
                $"advisor prompt 'prompts/recommend.md' line 2 reads 'worktree', {Advisor}",
                $"advisor prompt 'prompts/recommend.md' line 3 reads 'visit', {Advisor}",
                $"reporter statusPrompt 'prompts/status.md' line 1 reads 'run.name', {Reporter}",
                $"reporter askPrompt 'prompts/ask.md' line 1 reads 'input.request', {Reporter}",
                $"reporter askPrompt 'prompts/ask.md' line 2 reads 'step', {Reporter}",
            ],
            Problems(AmendedAndAsked, files));

        // The fills ask the same table: a root outside it is given nothing, whatever a reader would say of it.
        var fact = new FlowExpression.Path("os", []);
        var asked = new FlowExpression.Path("status", []);

        Assert.True(FlowPromptRoots.Advisor.Read(fact, _ => new(FlowValue.Of("linux"), 0)).Value.IsMissing);
        Assert.True(FlowPromptRoots.Reporter.Read(fact, _ => new(FlowValue.Of("linux"), 0)).Value.IsMissing);
        Assert.Equal("given", FlowPromptRoots.Reporter.Read(asked, _ => new(FlowValue.Of("given"), 0)).Value.AsTemplateText());
    }

    /// <summary>
    /// V44: the scope of a step that plans an update at the top level is the flow, every step of which reads the update
    /// in its prompts - but the recovery, whose steps are no step of it.
    /// </summary>
    [Fact]
    public void APlanUpdate_PlannedAtTheTopLevel_IsReadByEveryPromptOfTheFlow_ButTheRecoverys()
    {
        var definition = Amended
            .Replace("      - name: plan-update\n        type: reason\n        resume: plan\n        prompt: prompts/plan-update.md\n        outputs: schemas/plan.json\n", string.Empty, StringComparison.Ordinal)
            .Replace("  - name: item-check\n", "  - name: plan-update\n    type: reason\n    resume: intake\n    prompt: prompts/plan-update.md\n    outputs: schemas/intake.json\n  - name: item-check\n", StringComparison.Ordinal)
            .Replace("  step: planning.plan-update\n  then: check\n  scope: 'plan.latest.scope'", "  step: plan-update\n  then: item-check\n  scope: 'planning.plan.latest.scope'", StringComparison.Ordinal)
            .Replace("  - name: gate\n    type: orient\n", "  - name: gate\n    type: orient\n    onFailure: recover\n", StringComparison.Ordinal)
            + "\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: reason\n      agent: fixer\n      prompt: prompts/mend.md\n      outputs: schemas/mend.json\n";

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/intake.md"] = "Update: {update.cause}\n",
            ["prompts/redo.md"] = "Work: {update.work}\n",
            ["prompts/mend.md"] = "Update: {update.cause}\n",
        };

        Assert.Equal(
            ["step 'recover.mend' prompt 'prompts/mend.md' line 1 reads 'update.cause': a plan update is told to an agent, and only the prompts of the step that plans it and of the steps of its scope read one"],
            Problems(definition, files));
    }

    /// <summary>V44: a workflow with no amend block takes no plan update, so no prompt of it reads one.</summary>
    [Fact]
    public void APlanUpdate_IsReadByNoPrompt_OfAWorkflowThatTakesNone()
    {
        Assert.Equal(
            ["step 'replan' prompt 'prompts/replan.md' line 1 reads 'update.cause': a plan update is told to an agent, and the workflow takes none: it declares no amend block"],
            Problems(
                """
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: replan
                    type: reason
                    dependsOn: [plan]
                    resume: plan
                    prompt: prompts/replan.md
                    outputs: schemas/plan.json
                """,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["prompts/plan.md"] = "Plan.\n", ["prompts/replan.md"] = "Again, for {update.cause}.\n" }));
    }

    /// <summary>
    /// What only some prompts read is typed by what the engine gives under it: a question, the status, a plan update and
    /// a piece each give the texts of their own and nothing else, and the bar is one text, as each run fact is - a run
    /// fact being text a template reads and no value for an expression.
    /// </summary>
    [Fact]
    public void WhatOnlySomePromptsRead_IsTypedByTheTextsTheEngineGives()
    {
        var definition = AmendedAndAsked.Replace(
            "  - name: verify\n        type: orient\n        dependsOn: [implement]\n",
            "  - name: verify\n        type: orient\n        dependsOn: [implement]\n        when: \"os == 'linux' && piece.kind == 'added'\"\n",
            StringComparison.Ordinal);

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/intake.md"] = "Bar: {recommendations}\n{recommendations.extra}\nIn {worktree}, {worktree.path}\n",
            ["prompts/plan.md"] = "Update: {update.cause}, {update.since}, {update.work}\n{update.reason}\n{update}\n",
            ["prompts/implement.md"] = "Piece: {piece.kind} {piece.changed} {piece.keep} {piece.undo} {piece.instead} {piece.cause} {piece.before}\n{piece.kinds}\n{piece.before.x}\n",
            ["prompts/recommend.md"] = "On {question.step} {question.kind} {question.problem} {question.answers} {question.record}\n{question.answer}\n",
            ["prompts/status.md"] = "Facts: {status.facts}, {status.records}\n{status.fact}\n",
            ["prompts/ask.md"] = "Asked: {status.question}\n",
        };

        const string Update = "a plan update is update.cause, update.since, update.work, and nothing else";

        Assert.Equal(
            [
                "step 'intake' prompt 'prompts/intake.md' line 2 reads 'recommendations.extra', and the bar for a recommendation says 'recommendations' is a text, which has no property 'extra'",
                "step 'intake' prompt 'prompts/intake.md' line 3 reads 'worktree.path', and the run says 'worktree' is a text, which has no property 'path'",
                $"step 'planning.plan' prompt 'prompts/plan.md' line 2 reads 'update.reason', and {Update}",
                $"step 'planning.plan' prompt 'prompts/plan.md' line 3 reads 'update', and {Update}",
                "step 'items.implement' prompt 'prompts/implement.md' line 2 reads 'piece.kinds', and a piece is piece.kind, piece.changed, piece.keep, piece.undo, piece.instead, piece.cause, piece.before, and nothing else",
                "step 'items.implement' prompt 'prompts/implement.md' line 3 reads 'piece.before.x', and a piece says 'piece.before' is a text, which has no property 'x'",
                "'items.verify.when' reads 'os', which is a run fact, text a template reads, not a value for an expression: an expression reads the run by run.<name>",
                "advisor prompt 'prompts/recommend.md' line 2 reads 'question.answer', and a question is question.step, question.kind, question.problem, question.answers, question.record, and nothing else",
                "reporter statusPrompt 'prompts/status.md' line 2 reads 'status.fact', and the status is status.facts, status.question, status.records, and nothing else",
            ],
            Problems(definition, files));
    }

    /// <summary>
    /// V43: every question the engine raises is recommended by the advisor before a person is asked it, so a workflow a
    /// run is started of names one: one that names none is refused, the refusal naming the block init writes as its fix -
    /// and that block, written as the refusal gives it, is one the file reads and the definition holds with.
    /// </summary>
    [Fact]
    public void AWorkflowThatNamesNoAdvisor_IsRefused_NamingTheBlockInitWritesAsItsFix()
    {
        const string Steps = "steps:\n  - name: orient\n    type: orient\n";

        Assert.Equal(
            [
                "the workflow names no advisor; every question the engine raises is recommended by the advisor before a person is asked it, so a "
                + "workflow a run is started of names one. Write the block init writes at the file's top level - advisor: {agent: advisor, tier: high, "
                + "effort: high, prompt: prompts/recommend.md, retries: 3, backoffSeconds: 30} - with its agent's file and its prompt in the "
                + "workflow's directory, as 'dssharness export-workflow implementation --shipped --to <dir>' writes them",
            ],
            [.. WorkflowValidator.Validate(Bare($"name: default\n{Steps}"), hasCommitTemplate: false)]);
        Assert.Empty(WorkflowValidator.Validate(Bare($"name: default\n{WorkflowTemplates.ShippedAdvisor}\n{Steps}"), hasCommitTemplate: false));
    }

    /// <summary>
    /// V31: pushCheckpoints pushes the checkpoint commits as they are made, so a workflow that sets it with no push step
    /// that is a checkpoint says something nothing would do; one with such a step, or that leaves it false, holds.
    /// </summary>
    [Fact]
    public void PushCheckpoints_WithNoPushStepThatIsACheckpoint_IsRefused()
    {
        const string Flow = """
            name: default
            pushCheckpoints: true
            steps:
              - name: save
                type: commit
                message: 'work'
              - name: send
                type: push
                dependsOn: [save]
            """;

        Assert.Equal(["the workflow sets pushCheckpoints, and none of its push steps is a checkpoint: the key would change nothing"], Problems(Flow));
        Assert.Empty(Problems(Flow + "\n    checkpoint: true"));
        Assert.Empty(Problems(Flow.Replace("pushCheckpoints: true", "pushCheckpoints: false", StringComparison.Ordinal)));
    }

    /// <summary>
    /// V36 over two sources: each handler is held to those of its own source alone, and the pairs are listed as their
    /// handlers are declared - the first handler's before the second's, though its pair is found after it - each pair once
    /// whatever codes it shares, in the order the first names them. Red where a pair is listed as it is found
    /// (WorkflowValidator.SharedEndings).
    /// </summary>
    [Fact]
    public void TwoHandlersOneEndingRaises_AreHeldToTheirOwnSource_AndListedAsDeclared()
        => Assert.Equal(
            [
                "steps 'first' and 'fourth' are both raised when 'build' fails with 3 or 2, and both name a then: the run can go to one step",
                "steps 'second' and 'third' are both raised when 'check' succeeds, and both name a then: the run can go to one step",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: build
                    type: build
                  - name: check
                    type: build
                  - name: first
                    type: orient
                    on: { step: build, outcome: failure, codes: [3, 2, 1] }
                    then: build
                  - name: second
                    type: orient
                    on: { step: check, outcome: success }
                    then: check
                  - name: third
                    type: orient
                    on: { step: check, outcome: end }
                    then: check
                  - name: fourth
                    type: orient
                    on: { step: build, outcome: end, codes: [2, 3] }
                    then: build
                """));

    /// <summary>
    /// V36: two handlers of one source that one ending could raise never both name a then - the run can go to one step.
    /// Every ending is weighed: a success, a failure with any code, the codes two failures share, an end, which is either,
    /// and an end with codes, which is a failure with one of them alone. A handler that names no then sends nothing.
    /// </summary>
    [Fact]
    public void TwoHandlersOneEndingRaises_NeverBothNameAThen()
    {
        Assert.Equal(
            [
                "steps 'fix' and 'report' are both raised when 'build' fails with 20 or 21, and both name a then: the run can go to one step",
                "steps 'report' and 'note' are both raised when 'build' fails with 30, and both name a then: the run can go to one step",
                "steps 'report' and 'cheer' are both raised when 'build' succeeds, and both name a then: the run can go to one step",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: build
                    type: build
                  - name: fix
                    type: orient
                    on: { step: build, outcome: failure, codes: [20, 21] }
                    then: build
                  - name: report
                    type: orient
                    on: { step: build, outcome: end }
                    then: build
                  - name: note
                    type: orient
                    on: { step: build, outcome: failure, codes: [30] }
                    then: build
                  - name: cheer
                    type: orient
                    on: { step: build, outcome: success }
                    then: build
                  - name: quiet
                    type: orient
                    on: { step: build, outcome: failure }
                """));

        Assert.Equal(
            ["steps 'first' and 'second' are both raised when 'build' fails, and both name a then: the run can go to one step"],
            Problems(
                """
                name: default
                steps:
                  - name: build
                    type: build
                  - name: first
                    type: orient
                    on: { step: build, outcome: failure }
                    then: build
                  - name: second
                    type: orient
                    on: { step: build, outcome: failure }
                    then: build
                  - name: coded-end
                    type: orient
                    on: { step: build, outcome: end, codes: [5] }
                  - name: cheer
                    type: orient
                    on: { step: build, outcome: success }
                    then: build
                """));
    }

    /// <summary>
    /// V38's config half, for each agent the definition runs: what a step names is resolved against the
    /// configuration's providers and tiers, so a model no provider lists, a tier nothing defines, an effort a model
    /// does not take, a client that does not reach the provider, and a step that names neither where the config names
    /// neither either, are all refused with the step that names them. Every model of the tier is checked, the ones
    /// this machine cannot use included; and where the config declares no providers at all, the sentence says what to
    /// paste.
    /// </summary>
    [Fact]
    public void V38sConfigHalf_RefusesWhatTheConfigurationDoesNotResolve_NamingTheStep()
    {
        var providers = Providers();

        // A model no provider lists, said with the lists.
        Assert.Equal(
            ["workflow 'default' step 'plan' resolves to model 'claude-opus-6', which no provider lists. Listed: zai: glm-5.3. Add it to its provider's models under providers"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    model: claude-opus-6
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, providers));

        // A tier nothing defines.
        Assert.Equal(
            ["workflow 'default' step 'plan' names tier 'deep', which tierConfig does not define. Defined: balanced"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: deep
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, providers));

        // An effort a model of the tier does not take - every model of the tier checked, glm-5.3 among them - with
        // the level to give it instead: the nearest it takes at or above the one asked.
        Assert.Equal(
            ["workflow 'default' step 'plan' runs at effort 'medium', which 'glm-5.3' (tier 'balanced') does not take. It takes: low, high, max. Give it a level of its own under effort: glm-5.3: high"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: balanced
                    effort: medium
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, providers));

        // A step that names neither a tier nor a model, where the configuration names no default tier - the advisor
        // naming the tier it runs on, so the step alone is said.
        Assert.Equal(
            ["workflow 'default' step 'plan' names neither a tier nor a model, and the configuration names no defaults.agentTier; say one on the step, in its agent's definition, or under defaults.agentTier"],
            WorkflowValidator.Validate(Parse("""
                name: default
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  tier: balanced
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, Providers(agentTier: null)));

        // Where the config declares no providers at all, the sentence says what to paste - whatever the step names: a
        // tier, a model, or neither, the default tier then naming a tier no configuration defines - and the advisor, an
        // agent the run starts as its steps are, is said as they are.
        var none = AgentProviders.Resolve(new HarnessConfig { Defaults = new HarnessDefaults { AgentTier = "balanced" } }).Providers!;

        Assert.Equal(
            [
                "workflow 'default' step 'plan' names tier 'balanced' and the config declares no providers and no tierConfig: dssharness list-agent-providers --template prints them as init writes them into a new config, to paste",
                "workflow 'default' step 'draft' names model 'glm-5.3' and the config declares no providers and no tierConfig: dssharness list-agent-providers --template prints them as init writes them into a new config, to paste",
                "workflow 'default' step 'write' names neither a tier nor a model and the config declares no providers and no tierConfig: dssharness list-agent-providers --template prints them as init writes them into a new config, to paste",
                "advisor names neither a tier nor a model and the config declares no providers and no tierConfig: dssharness list-agent-providers --template prints them as init writes them into a new config, to paste",
            ],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: balanced
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: draft
                    type: reason
                    agent: thinker
                    model: glm-5.3
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: write
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, none));

        // With no providers given at all, the half is unchecked: a definition is never checked against a configuration
        // the caller did not choose.
        Assert.Empty(WorkflowValidator.Validate(Parse("""
            name: default
            steps:
              - name: plan
                type: reason
                agent: thinker
                tier: deep
                prompt: prompts/think.md
                outputs: schemas/think.json
            """), hasCommitTemplate: false, files: null, providers: null));
    }

    /// <summary>
    /// An effort given for each model is checked model by model: a level a model does not take is refused naming the
    /// level to give it instead where the level came from all, a model named by no entry and no all runs at its own
    /// default, and a step that goes on with another's work names either form against the tier it inherits.
    /// </summary>
    [Fact]
    public void AnEffortForEachModel_IsCheckedModelByModel()
    {
        var providers = TwoModels();

        // The map's all gives every model it does not name: glm-5.3 does not take xhigh, and the refusal names the
        // nearest level it takes at or above the one asked.
        Assert.Equal(
            ["workflow 'default' step 'plan' runs 'glm-5.3' (tier 'best') at effort 'xhigh', which it does not take. It takes: low, high, max. Give it a level of its own under effort: glm-5.3: max"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: best
                    effort:
                      all: xhigh
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, providers));
        // Where the model's own entry gave the level, the first sentence stands alone: it has a level of its own, and
        // the level is what is wrong.
        Assert.Equal(
            ["workflow 'default' step 'plan' runs 'glm-5.3' (tier 'best') at effort 'medium', which it does not take. It takes: low, high, max"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: best
                    effort:
                      all: high
                      glm-5.3: medium
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, providers));

        // A model named by no entry and no all runs at its own default, and nothing is refused of it.
        Assert.Empty(WorkflowValidator.Validate(Parse("""
            name: default
            steps:
              - name: plan
                type: reason
                agent: thinker
                tier: best
                effort:
                  glm-5.3: max
                prompt: prompts/think.md
                outputs: schemas/think.json
            """), hasCommitTemplate: false, files: null, providers));

        // A step that goes on with another's work names either form, checked against the tier it inherits.
        Assert.Equal(
            ["workflow 'default' step 'mend' runs 'glm-5.3' (tier 'best') at effort 'xhigh', which it does not take. It takes: low, high, max. Give it a level of its own under effort: glm-5.3: max"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: implement
                    type: reason
                    agent: thinker
                    tier: best
                    effort: high
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: mend
                    type: reason
                    resume: implement
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    effort:
                      all: xhigh
                """), hasCommitTemplate: false, files: null, providers));

        // A step that names neither a tier nor a model runs on the configuration's default tier, its models checked
        // like a named tier's own - here balanced, GLM's alone.
        Assert.Equal(
            ["workflow 'default' step 'plan' runs at effort 'medium', which 'glm-5.3' (tier 'balanced') does not take. It takes: low, high, max. Give it a level of its own under effort: glm-5.3: high"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    effort: medium
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, providers));
    }

    /// <summary>A code under a step's effort that is no model it runs on is refused rather than ignored: a repository that changes its tier then hears which steps still name the old model.</summary>
    [Fact]
    public void AnEffortForAModelTheStepDoesNotRunOn_IsRefused()
    {
        Assert.Equal(
            ["workflow 'default' step 'plan' gives an effort to 'glm-5.4', which it does not run on. It runs on: claude-fable-5-1, glm-5.3"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: best
                    effort:
                      all: high
                      glm-5.4: max
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, TwoModels()));
    }

    /// <summary>
    /// A step's agent definition is the level below it: what the definition names stands where the step names nothing,
    /// its file's problems are said with the file that holds them, and the step's own names win over the definition's -
    /// its effort read after the step's, its remedy pointing at the definition where the level came from there.
    /// </summary>
    [Fact]
    public void AStepsAgentDefinition_StandBelowItsOwnNames()
    {
        var providers = TwoModels();

        // The definition's tier serves a step that names neither, and its effort map is checked against every model
        // of it - the remedy pointing at the definition, where the level came from there.
        Assert.Equal(
            ["workflow 'default' step 'plan' runs 'glm-5.3' (tier 'best') at effort 'xhigh', which it does not take. It takes: low, high, max. Give it a level of its own under effort, in the agent's definition: glm-5.3: max"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: AgentFiles(("thinker", "---\nname: thinker\ndescription: thinks\ntier: best\neffort:\n  all: xhigh\n---\nYou think.\n")), providers: providers));

        // The step's own tier over the definition's model, and its own level over the definition's map.
        Assert.Empty(WorkflowValidator.Validate(Parse("""
            name: default
            steps:
              - name: plan
                type: reason
                agent: thinker
                tier: balanced
                effort: high
                prompt: prompts/think.md
                outputs: schemas/think.json
            """), hasCommitTemplate: false, files: AgentFiles(("thinker", "---\nname: thinker\ndescription: thinks\nmodel: claude-fable-5-1\neffort: xhigh\n---\nYou think.\n")), providers: providers));

        // A definition's own problems are said with the file that holds them, once wherever it is named.
        Assert.Equal(
            [$"agents/worker.md: line 4, column 1: 'fallback' is not a key of an agent. Known: '{string.Join("', '", AgentDefinitionParser.Known)}'."],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: worker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: AgentFiles(("worker", "---\nname: worker\ndescription: works\nfallback: []\n---\nYou work.\n")), providers: providers));
    }

    /// <summary>
    /// A step's model is checked as the run resolves it, by the one pick: the step's tier whole over the definition's
    /// model - never the definition's model beside the step's tier - so the level the definition gives is held to the
    /// tier's own models, which are what run.
    /// </summary>
    [Fact]
    public void AStepsTier_IsCheckedWhole_OverItsDefinitionsModel()
    {
        Assert.Equal(
            ["workflow 'default' step 'plan' runs at effort 'xhigh', which 'glm-5.3' (tier 'balanced') does not take. It takes: low, high, max. Give it a level of its own under effort, in the agent's definition: glm-5.3: max"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    tier: balanced
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: AgentFiles(("thinker", "---\nname: thinker\ndescription: thinks\nmodel: claude-fable-5-1\neffort: xhigh\n---\nYou think.\n")), providers: TwoModels()));
    }

    /// <summary>
    /// A step that goes on with another's work is checked as the same agent going on: the client, the tier and the
    /// definition of the step its chain of work began with - a client that signs in with the machine's login reading no
    /// key, for the step that names it and every step that goes on with its work alike.
    /// </summary>
    [Fact]
    public void AStepThatGoesOnWithAnothersWork_IsCheckedWithTheClientItsChainBeganWith()
    {
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { AgentTier = "best" },
            Providers =
            [
                new()
                {
                    Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", ApiKeyNames = ["ANTHROPIC_API_KEY"], Client = "claude-api",
                    Currency = "USD", ReadOn = "2026-10-12",
                    Models = [new() { Code = "claude-fable-5-1", Name = "Claude Fable 5.1", Tiers = ["best"], Efforts = ["low", "high"], ContextTokens = 1_000_000, MaxOutputTokens = 128_000 }],
                },
            ],
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["best"] = ["claude-fable-5-1"] },
        };
        // The advisor signs in as the chain does, so what the steps read is all the check can find.
        var definition = Parse("""
            name: default
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
              client: claude-code
            steps:
              - name: plan
                type: reason
                tier: best
                client: claude-code
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: check
                type: reason
                resume: plan
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: mend
                type: reason
                resume: check
                prompt: prompts/think.md
                outputs: schemas/think.json
            """);

        Assert.Empty(WorkflowValidator.MissingKeys(definition, AgentProviders.Resolve(config).Providers!, NoKeys));
    }

    /// <summary>A slot that declares no name.</summary>
    private static AgentSlotPresent NoKeys { get; } = new([], [], new Dictionary<string, string>(), []);

    /// <summary>The named files of a workflow's directory, reading each agent definition the steps name.</summary>
    private static Func<string, string?, string?>? AgentFiles(params (string Agent, string Text)[] agents)
        => agents.Length == 0 ? null : (named, owner) => owner is null && named.StartsWith("agents/", StringComparison.Ordinal) && named.EndsWith(".md", StringComparison.Ordinal)
            ? agents.FirstOrDefault(agent => agent.Agent == named["agents/".Length..^".md".Length]).Text
            : "text";

    /// <summary>A test step's filterWhen is an expression as when is, with the same reads, and must yield a boolean.</summary>
    [Fact]
    public void AFilterWhenThatIsNoBoolean_IsRefused()
    {
        Assert.Equal(
            ["'verify.filterWhen' yields a text, where a boolean is read: nothing is read as true or as false but true and false"],
            WorkflowValidator.Validate(Parse("""
                name: default
                inputs:
                  - name: request
                steps:
                  - name: verify
                    type: test
                    filter: [fast]
                    filterWhen: input.request
                """), hasCommitTemplate: false, files: null, providers: null));
    }

    /// <summary>
    /// A test step's filterWhen, affected and noTests each say what becomes of its filter's units, so a step that gives no
    /// filter is refused each of them; and a filter's expression must yield a list, union's parts lists or null.
    /// </summary>
    [Fact]
    public void ATestStepsUnitKeys_WithoutAFilter_AndAFilterThatIsNoList_AreRefused()
    {
        Assert.Equal(
            [
                "step 'verify' says filterWhen and gives no filter: filterWhen says what becomes of the filter's units, and a step with no filter runs every test of its legs",
                "step 'verify' says affected and gives no filter: affected says what becomes of the filter's units, and a step with no filter runs every test of its legs",
                "step 'verify' says noTests and gives no filter: noTests says what becomes of the filter's units, and a step with no filter runs every test of its legs",
                "'listed.filter' yields a text, where a list is read: the key takes a list, written out or as an expression that yields one",
                "'joined.filter' joins 'input.request', which is a text, with union; union joins lists",
            ],
            WorkflowValidator.Validate(Parse("""
                name: default
                inputs:
                  - name: request
                steps:
                  - name: verify
                    type: test
                    filterWhen: 'true'
                    affected: 'mine'
                    noTests: 'nothing to test'
                  - name: listed
                    type: test
                    filter: 'input.request'
                  - name: joined
                    type: test
                    filter: 'union(run.affectedTests, input.request)'
                  - name: fine
                    type: test
                    filter: 'union(run.affectedTests, run.affectedTests)'
                    affected: 'fine'
                    noTests: 'the run kept no unit'
                """), hasCommitTemplate: false, files: null, providers: null));
    }

    /// <summary>
    /// A test step's filterFrom is one of its words: changes and both run in the tree of an agent a step of the flow writes,
    /// and changes gives no filter; items gives no filter and no affected; a filter that reads run.affectedTests, names
    /// alone, is refused beside a step that may choose by its item's changes; and a step that chooses by changes says
    /// filterWhen, affected and noTests though it gives no filter.
    /// </summary>
    [Fact]
    public void ATestStepsFilterFrom_IsOneOfItsWords_AndHeldToWhatEachNeeds()
    {
        Assert.Equal(
            [
                "step 'odd': filterFrom must be named, changes, both or items, found 'some'",
                "step 'loose' says filterFrom: changes and gives no in: a step's own changes are a work item's, made in an agent's worktree",
                "step 'unwritten' says filterFrom: both and its in names 'reader', whose agent no step of the flow writes: a step's own changes are a work item's, made in an agent's worktree",
                "step 'filtered' says filterFrom: changes and gives a filter: changes runs what the item's changes affect and never its filter; say filterFrom: both to run the two together",
                "step 'gate' says filterFrom: items and gives filter: items runs what the run's work items kept in its record of affected tests, leg by leg, and keeps nothing of its own",
                "step 'gate' says filterFrom: items and gives affected: items runs what the run's work items kept in its record of affected tests, leg by leg, and keeps nothing of its own",
                "step 'names' reads run.affectedTests in its filter, which holds no leg an item ran whole, and step 'loose' may choose by its work item's changes, whose legs may run whole: such a leg would run fewer here; say filterFrom: items, which runs it whole",
            ],
            Problems("""
                name: default
                steps:
                  - name: graph
                    type: graphify-codebase
                  - name: maker
                    type: create-agent
                    agent: implementer
                  - name: reader
                    type: create-agent
                    agent: reviewer
                  - name: implement
                    type: reason
                    agent: implementer
                    prompt: prompts/implement.md
                    outputs: schemas/implement.json
                    access: write
                    in: maker
                    dependsOn: [maker, graph]
                  - name: odd
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: some
                  - name: loose
                    type: test
                    dependsOn: [implement]
                    filterFrom: changes
                  - name: unwritten
                    type: test
                    in: reader
                    dependsOn: [reader]
                    filterFrom: both
                    filter: [Plan.1]
                  - name: filtered
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: changes
                    filter: [Plan.1]
                  - name: gate
                    type: test
                    dependsOn: [implement]
                    filterFrom: items
                    filter: [Plan.1]
                    affected: 'kept'
                  - name: names
                    type: test
                    dependsOn: [implement]
                    filter: 'run.affectedTests'
                  - name: chosen
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: both
                    filter: [Plan.1]
                    filterWhen: 'true'
                    affected: 'mine'
                    noTests: 'none'
                  - name: fine
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: changes
                    filterWhen: 'true'
                    affected: 'mine'
                    noTests: 'its changes reach no test'
                """));
    }

    /// <summary>
    /// A test step that may choose by its work item's changes needs the run's codebase graph, which a workflow that graphs
    /// none never has; one whose filterFrom is a template may fill to changes, and a filter that reads run.affectedTests
    /// beside it is refused as beside a written one; and run.laterFilterFrom is one of the run's values, read where a later
    /// round's work is given its filterFrom.
    /// </summary>
    [Fact]
    public void ATestStepThatMayChooseByChanges_NeedsTheRunsGraph_AndATemplatedOneIsHeldAsAWrittenOne()
    {
        Assert.Equal(
            ["step 'verify' says filterFrom: changes and the workflow graphs no codebase: what a work item's changes affect is found from the run's codebase graph; add a graphify-codebase step, as the shipped workflow has it"],
            Problems("""
                name: default
                steps:
                  - name: maker
                    type: create-agent
                    agent: implementer
                  - name: implement
                    type: reason
                    agent: implementer
                    prompt: prompts/implement.md
                    outputs: schemas/implement.json
                    access: write
                    in: maker
                    dependsOn: [maker]
                  - name: verify
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: changes
                """));

        Assert.Equal(
            ["step 'names' reads run.affectedTests in its filter, which holds no leg an item ran whole, and step 'templated' may choose by its work item's changes, whose legs may run whole: such a leg would run fewer here; say filterFrom: items, which runs it whole"],
            Problems("""
                name: default
                inputs:
                  - name: from
                steps:
                  - name: graph
                    type: graphify-codebase
                  - name: maker
                    type: create-agent
                    agent: implementer
                  - name: implement
                    type: reason
                    agent: implementer
                    prompt: prompts/implement.md
                    outputs: schemas/implement.json
                    access: write
                    in: maker
                    dependsOn: [maker, graph]
                  - name: templated
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: '{input.from}'
                  - name: later
                    type: orient
                    dependsOn: [templated]
                    when: "run.laterFilterFrom ?? input.from == 'both'"
                  - name: names
                    type: test
                    dependsOn: [later]
                    filter: 'run.affectedTests'
                """));
    }

    /// <summary>
    /// A filter that reads run.affectedTests through what a use gives it reads it as surely as one that names it: an input
    /// its use fills with it, and an input a use inside that one fills with that input, are each followed to what fills
    /// them, so a gate of a used workflow given it is refused beside a step that may choose by changes, naming the input it
    /// reads it through - and a filter of the same use written out as a list, which reads no input, is not.
    /// </summary>
    [Fact]
    public void AFilterThatReadsTheAffectedTestsThroughWhatItsUseGivesIt_IsRefusedAsOneThatReadsThemItself()
    {
        var definition = Resolved(
                """
                name: default
                steps:
                  - name: graph
                    type: graphify-codebase
                  - name: maker
                    type: create-agent
                    agent: implementer
                  - name: implement
                    type: reason
                    agent: implementer
                    prompt: prompts/implement.md
                    outputs: schemas/implement.json
                    access: write
                    in: maker
                    dependsOn: [maker, graph]
                  - name: verify
                    type: test
                    in: maker
                    dependsOn: [implement]
                    filterFrom: changes
                  - name: gate
                    use: ./gate/gate.yml
                    dependsOn: [verify]
                    with:
                      tests: run.affectedTests
                """,
                ("flow/gate/gate.yml", """
                    name: gate
                    inputs:
                      - name: tests
                        kind: value
                    steps:
                      - name: outer
                        type: test
                        filter: 'input.tests'
                      - name: written
                        type: test
                        filter: [Plan.1]
                      - name: inner
                        use: ../inner/inner.yml
                        with:
                          kept: input.tests
                    """),
                ("flow/inner/inner.yml", """
                    name: inner
                    inputs:
                      - name: kept
                        kind: value
                    steps:
                      - name: last
                        type: test
                        filter: 'input.kept'
                    """));

        Assert.Equal(
            [
                "step 'gate.outer' reads run.affectedTests in its filter through the input 'tests' its use 'gate' fills with it, which holds no leg an item ran whole, and step 'verify' may choose by its work item's changes, whose legs may run whole: such a leg would run fewer here; say filterFrom: items, which runs it whole",
                "step 'gate.inner.last' reads run.affectedTests in its filter through the input 'kept' its use 'gate.inner' fills with it, which holds no leg an item ran whole, and step 'verify' may choose by its work item's changes, whose legs may run whole: such a leg would run fewer here; say filterFrom: items, which runs it whole",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false));
    }

    /// <summary>
    /// Whether each test step's filter reads run.affectedTests is read once for the check, and each value a use fills an
    /// input with followed once for every step that reads the input: many steps of a used workflow reading one input,
    /// filled with a template of many reads, beside a step that may choose by changes, are each refused, in work linear in
    /// the definition - never the template read again for each step.
    /// </summary>
    [Fact]
    public void EveryTestStepsReadingOfTheAffectedTestsThroughAUse_FollowsEachInputOnce_InWorkLinearInTheDefinition()
    {
        LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(index => $"s{index:D4}").ToList();
                var part = new List<string> { "name: part", "inputs:", "  - name: told", "steps:" };

                part.AddRange(names.SelectMany(name => new[] { $"  - name: {name}", "    type: test", "    filter: 'input.told'" }));

                string[] flow =
                [
                    "name: flow",
                    "params:",
                    "  - name: depth",
                    "    default: '2'",
                    "steps:",
                    "  - name: graph",
                    "    type: graphify-codebase",
                    "  - name: maker",
                    "    type: create-agent",
                    "    agent: implementer",
                    "  - name: implement",
                    "    type: reason",
                    "    agent: implementer",
                    "    prompt: prompts/implement.md",
                    "    outputs: schemas/implement.json",
                    "    access: write",
                    "    in: maker",
                    "    dependsOn: [maker, graph]",
                    "  - name: verify",
                    "    type: test",
                    "    in: maker",
                    "    dependsOn: [implement]",
                    "    filterFrom: changes",
                    "  - name: part",
                    "    use: ./part/part.yml",
                    "    dependsOn: [verify]",
                    "    with:",
                    $"      told: '{string.Concat(Enumerable.Repeat("{param.depth}", size))}{{run.affectedTests}}'",
                ];
                var definition = Resolved(string.Join('\n', flow), ("flow/part/part.yml", string.Join('\n', part)));

                return () => Assert.Equal(
                    names.Select(name => $"step 'part.{name}' reads run.affectedTests in its filter through the input 'told' its use 'part' fills with it"),
                    WorkflowValidator.Validate(definition, hasCommitTemplate: false)
                        .Where(problem => problem.Contains("its use 'part' fills with it", StringComparison.Ordinal))
                        .Select(problem => problem[..problem.IndexOf(", which holds no leg", StringComparison.Ordinal)]));
            },
            10,
            "every test step's reading of the affected tests through a use");
    }

    /// <summary>
    /// What a use fills a value input with is typed once for the definition, however many steps under the use read the
    /// input: many test steps of a used workflow whose filter is one value input, filled with an expression of many terms,
    /// take work linear in the definition - never the expression typed again for each step that reads it.
    /// </summary>
    [Fact]
    public void EveryStepReadingAValueInputOfAUse_TypesWhatFillsItOnce_InWorkLinearInTheDefinition()
    {
        LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(index => $"s{index:D4}").ToList();
                var part = new List<string> { "name: part", "inputs:", "  - name: told", "    kind: value", "steps:" };

                part.AddRange(names.SelectMany(name => new[] { $"  - name: {name}", "    type: test", "    filter: 'input.told'" }));

                string[] flow =
                [
                    "name: flow",
                    "steps:",
                    "  - name: part",
                    "    use: ./part/part.yml",
                    "    with:",
                    $"      told: '{string.Join(" ?? ", Enumerable.Repeat("run.affectedTests", size))}'",
                ];
                var definition = Resolved(string.Join('\n', flow), ("flow/part/part.yml", string.Join('\n', part)));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            10,
            "every step's typing of a value input its use fills");
    }

    /// <summary>
    /// run.affectedTests holds no leg an item ran whole, and says of an entry whose step ran every test of its
    /// legs that which tests it selects is not known: a test step's filter that reads it runs every
    /// leg whole then, but an expression that decides what else runs cannot - each of the six keys that decide it: a
    /// forEach whose items feed a filter, a when, a filterWhen, a repeat's until and its blocking, a preAnswer's when - so
    /// one that reads it, itself or through an input its use fills with it, is refused; a use's with that fills an input
    /// with it, and a template's text - a question's - are not.
    /// </summary>
    [Fact]
    public void AnExpressionThatDecidesWhatRunsAndReadsTheAffectedTests_IsRefused_ItselfOrThroughAUse()
    {
        var definition = Resolved(
            """
            name: default
            inputs:
              - name: request
            steps:
              - name: each
                forEach: run.affectedTests
                steps:
                  - name: one
                    type: test
                    filter: 'item'
              - name: gate
                use: ./gate/gate.yml
                with:
                  tests: run.affectedTests
              - name: picky
                type: test
                filter: [Plan.1]
                filterWhen: '!empty(run.affectedTests)'
              - name: again
                repeat:
                  until: 'inner.hasLegs || empty(run.affectedTests)'
                  rounds: 2
                  blocking: 'inner.hasLegs && !empty(run.affectedTests)'
                steps:
                  - name: inner
                    type: orient
              - name: ask
                type: pause
                question: 'run these? {run.affectedTests}'
                options: [approve]
                preAnswer:
                  - when: "input.request == 'go' && !empty(run.affectedTests)"
                    answer: approve
            """,
            ("flow/gate/gate.yml", """
                name: gate
                inputs:
                  - name: tests
                    kind: value
                steps:
                  - name: last
                    type: test
                    when: 'empty(input.tests)'
                    filter: 'input.tests'
                """));

        Assert.Equal(
            [
                "'each.forEach' reads run.affectedTests, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'gate.last.when' reads run.affectedTests through the input 'tests' its use 'gate' fills with it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'picky.filterWhen' reads run.affectedTests, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'again.repeat.until' reads run.affectedTests, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'again.repeat.blocking' reads run.affectedTests, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'ask.preAnswer.when' reads run.affectedTests, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false).Where(problem => problem.Contains("reads run.affectedTests", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A used workflow's declared output is what its from reads, once the use ends: an expression that decides what runs and
    /// reads an output declared from run.affectedTests - by its name, as a block gathers it from a use among its members, or
    /// the use's output whole - reads run.affectedTests, and is refused naming the output and the use that declares it, as
    /// is one reading an output whose from reaches it through a nested use - by its name or its latest output - or through
    /// an input its use fills with it; one that reads another output of the same use, or one of the engine's facts of it,
    /// is not.
    /// </summary>
    [Fact]
    public void AnExpressionThatDecidesWhatRunsAndReadsTheAffectedTestsThroughAUsesOutput_IsRefusedNamingTheOutput()
    {
        var definition = Resolved(
            """
            name: default
            steps:
              - name: part
                use: ./part/part.yml
              - name: after
                type: orient
                dependsOn: [part]
                when: '!empty(part.told)'
              - name: block
                gather: [told]
                steps:
                  - name: inner
                    use: ./part/part.yml
              - name: gathered
                type: orient
                dependsOn: [block]
                when: '!empty(block.told)'
              - name: other
                type: orient
                dependsOn: [part]
                when: "part.kept == 'done' && part.outcome == 'done'"
              - name: whole
                type: orient
                dependsOn: [part]
                when: '!empty(part)'
              - name: outer
                use: ./outer/outer.yml
              - name: nested
                type: orient
                dependsOn: [outer]
                when: '!empty(outer.got)'
              - name: newest
                type: orient
                dependsOn: [outer]
                when: '!empty(outer.last)'
              - name: fed
                use: ./fed/fed.yml
                with:
                  given: run.affectedTests
              - name: via
                type: orient
                dependsOn: [fed]
                when: '!empty(fed.got)'
            """,
            ("flow/part/part.yml", """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                  - name: kept
                    from: chore.outcome
                steps:
                  - name: chore
                    type: orient
                """),
            ("flow/outer/outer.yml", """
                name: outer
                outputs:
                  - name: got
                    from: inner.told
                  - name: last
                    from: inner.latest.told
                steps:
                  - name: inner
                    use: ../part/part.yml
                """),
            ("flow/fed/fed.yml", """
                name: fed
                inputs:
                  - name: given
                    kind: value
                outputs:
                  - name: got
                    from: input.given
                steps:
                  - name: chore
                    type: orient
                """));

        Assert.Equal(
            [
                "'after.when' reads run.affectedTests through the output 'told' the use 'part' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'gathered.when' reads run.affectedTests through the output 'told' the use 'block.inner' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'whole.when' reads run.affectedTests through the output 'told' the use 'part' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'nested.when' reads run.affectedTests through the output 'got' the use 'outer' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'newest.when' reads run.affectedTests through the output 'last' the use 'outer' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'via.when' reads run.affectedTests through the output 'got' the use 'fed' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false).Where(problem => problem.Contains("reads run.affectedTests", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A use a loop gives what it held the iteration before, or run.affectedTests where none was, holds the record in what it is
    /// given and in what it declares from that: an expression that decides what runs and reads either is refused. Red where what is met again while it is read is taken to hold nothing for
    /// good, so what was asked first decides which of the two is found (AskedOnce).
    /// </summary>
    [Fact]
    public void AUseGivenWhatItHeldTheIterationBefore_HoldsTheAffectedTests_InWhatItIsGivenAndInWhatItDeclares()
    {
        var definition = Resolved(
            """
            name: default
            steps:
              - name: rounds
                repeat:
                  until: "part.outcome == 'done'"
                steps:
                  - name: part
                    use: ./part/part.yml
                    with:
                      given: 'previous.part.told ?? run.affectedTests'
                  - name: after
                    type: orient
                    dependsOn: [part]
                    when: '!empty(part.told)'
            """,
            ("flow/part/part.yml", """
                name: part
                inputs:
                  - name: given
                    kind: value
                outputs:
                  - name: told
                    from: input.given
                steps:
                  - name: chore
                    type: orient
                    when: '!empty(input.given)'
                """));

        Assert.Equal(
            [
                "'rounds.part.chore.when' reads run.affectedTests through the input 'given' its use 'rounds.part' fills with it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
                "'rounds.after.when' reads run.affectedTests through the output 'told' the use 'rounds.part' declares from it, which holds no leg an item ran whole, and says of a step that ran every test of its legs that which tests it selects is not known: what it decides would run fewer then; read it in a test step's filter, which runs every leg whole where it is not known",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false).Where(problem => problem.Contains("reads run.affectedTests", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A test step's filter that reads an output a use declares from run.affectedTests reads it as surely as one that names
    /// it: beside a step that may choose by changes it is refused, naming the output and the use.
    /// </summary>
    [Fact]
    public void AFilterThatReadsTheAffectedTestsThroughAUsesOutput_IsRefusedBesideAStepThatMayChooseByChanges()
    {
        var definition = Resolved(
            """
            name: default
            steps:
              - name: graph
                type: graphify-codebase
              - name: maker
                type: create-agent
                agent: implementer
              - name: implement
                type: reason
                agent: implementer
                prompt: prompts/implement.md
                outputs: schemas/implement.json
                access: write
                in: maker
                dependsOn: [maker, graph]
              - name: verify
                type: test
                in: maker
                dependsOn: [implement]
                filterFrom: changes
              - name: part
                use: ./part/part.yml
                dependsOn: [verify]
              - name: last
                type: test
                dependsOn: [part]
                filter: 'part.told'
            """,
            ("flow/part/part.yml", """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: orient
                """));

        Assert.Equal(
            ["step 'last' reads run.affectedTests in its filter through the output 'told' the use 'part' declares from it, which holds no leg an item ran whole, and step 'verify' may choose by its work item's changes, whose legs may run whole: such a leg would run fewer here; say filterFrom: items, which runs it whole"],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false).Where(problem => problem.Contains("reads run.affectedTests", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What a used workflow's declared output yields is typed once for the definition, however many steps after the use read
    /// it: many steps whose when is one output of a use, declared from an expression of many terms, take work linear in the
    /// definition - never the output's from typed, or followed for what it reads, again for each step that reads it.
    /// </summary>
    [Fact]
    public void EveryStepReadingAUsesDeclaredOutput_TypesItsFromOnce_InWorkLinearInTheDefinition()
    {
        LinearWork.Holds(
            size =>
            {
                var chores = Enumerable.Range(0, size).Select(index => $"c{index:D4}").ToList();
                var part = new List<string> { "name: part", "outputs:", "  - name: told", $"    from: '{string.Join(" ?? ", chores.Select(chore => $"{chore}.hasLegs"))}'", "steps:" };

                part.AddRange(chores.SelectMany(chore => new[] { $"  - name: {chore}", "    type: orient" }));

                var flow = new List<string> { "name: flow", "steps:", "  - name: part", "    use: ./part/part.yml" };

                flow.AddRange(Enumerable.Range(0, size).SelectMany(index => new[] { $"  - name: s{index:D4}", "    type: orient", "    dependsOn: [part]", "    when: 'part.told'" }));

                var definition = Resolved(string.Join('\n', flow), ("flow/part/part.yml", string.Join('\n', part)));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            10,
            "every step's typing of a use's declared output");
    }

    /// <summary>
    /// What a block gathers is read once for the definition, however many steps read it: many steps whose when reads the list
    /// a block of many members gathers take work linear in the definition - never its members read again for each step.
    /// </summary>
    [Fact]
    public void EveryStepReadingWhatABlockGathers_ReadsItsMembersOnce_InWorkLinearInTheDefinition()
    {
        LinearWork.Holds(
            size =>
            {
                var flow = new List<string> { "name: flow", "steps:", "  - name: block", "    gather: [stops]", "    steps:" };

                flow.AddRange(Enumerable.Range(0, size).SelectMany(index => new[] { $"      - name: m{index:D4}", "        type: orient" }));
                flow.AddRange(Enumerable.Range(0, size).SelectMany(index => new[] { $"  - name: s{index:D4}", "    type: orient", "    dependsOn: [block]", "    when: '!empty(block.stops)'" }));

                var definition = Parse(string.Join('\n', flow));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            10,
            "every step's reading of what a block gathers");
    }

    /// <summary>
    /// A block gathers each member's output as the run gathers it, and the check reads it as one reading of a step's read
    /// says: a use among its members gives the output it declares of the name, typed by what its from yields - so a read of
    /// an item the list cannot hold is refused, as a read of the use's own output would be, and one it holds is not.
    /// </summary>
    [Fact]
    public void ABlockGatheringAUsesDeclaredOutput_IsTypedByItsFrom_AReadOfWhatItCannotHoldRefused()
    {
        var definition = Resolved(
            """
            name: default
            steps:
              - name: block
                gather: [found]
                steps:
                  - name: inner
                    use: ./part/part.yml
              - name: bad
                type: orient
                dependsOn: [block]
                when: "block.found[0].x == 'y'"
              - name: good
                type: orient
                dependsOn: [block]
                when: "block.found[0] == 'y'"
            """,
            ("flow/part/part.yml", """
                name: part
                outputs:
                  - name: found
                    from: chore.dirtyPaths
                steps:
                  - name: chore
                    type: orient
                """));

        Assert.Equal(
            ["'bad.when' reads 'block.found[0].x', and what group 'block' gathers says 'block.found[0]' is a text, which has no property 'x'"],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false).Where(problem => problem.Contains(".when' reads 'block.found", StringComparison.Ordinal)));
    }

    /// <summary>
    /// What a block gathers of a name is what each member that holds a list of it holds, as any one of them - a step by the
    /// property its schema names, a block inside it by what that one gathers - and a member whose schema names no such
    /// property gives nothing; a step whose output nothing says leaves every list the block gathers anything, so no read of
    /// one is refused.
    /// </summary>
    [Fact]
    public void WhatABlockGathers_IsWhatEachMemberHoldsOfTheName_AStepNothingSaysLeavingItAnything()
    {
        static string Reason(string indent, string name) => $"{indent}- name: {name}\n{indent}  type: reason\n{indent}  agent: planner\n{indent}  prompt: prompts/plan.md\n{indent}  outputs: schemas/{name}.json\n";
        static string Read(string name, string list) => $"  - name: {name}\n    type: orient\n    dependsOn: [closed, open]\n    when: \"{list}[0].x == 'y'\"\n";
        static string Schema(string property, string kind) => $$$$$"""{"type":"object","additionalProperties":false,"properties":{"{{{{{property}}}}}":{"type":"array","items":{"type":"{{{{{kind}}}}}"}}}}""";

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/plan.md"] = "Plan the work.\n",
            ["schemas/texts.json"] = Schema("found", "string"),
            ["schemas/numbers.json"] = Schema("found", "integer"),
            ["schemas/others.json"] = Schema("other", "boolean"),
            ["schemas/more.json"] = Schema("found", "string"),
            ["schemas/unsaid.json"] = "{",
        };
        var flow = string.Concat(
            "name: flow\nsteps:\n  - name: closed\n    gather: [found, other, none]\n    steps:\n",
            Reason("      ", "texts"),
            Reason("      ", "others"),
            "      - name: nested\n        gather: [found]\n        steps:\n",
            Reason("          ", "numbers"),
            "  - name: open\n    gather: [found]\n    steps:\n",
            Reason("      ", "more"),
            Reason("      ", "unsaid"),
            Read("a", "closed.found"),
            Read("b", "closed.other"),
            Read("c", "closed.none"),
            Read("d", "open.found"));

        Assert.Equal(
            [
                "'a.when' reads 'closed.found[0].x', and what group 'closed' gathers says 'closed.found[0]' is a text or a whole number, which has no property 'x'",
                "'b.when' reads 'closed.other[0].x', and what group 'closed' gathers says 'closed.other[0]' is a boolean, which has no property 'x'",
            ],
            Problems(flow, files).Where(problem => problem.Contains(".when' reads '", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A use's output read whole is followed for run.affectedTests once for the definition, however many steps read it:
    /// many steps whose when reads a use of many declared outputs whole take work linear in the definition - never each
    /// output it declares followed again for each step.
    /// </summary>
    [Fact]
    public void EveryStepReadingAUsesOutputWhole_FollowsItsOutputsOnce_InWorkLinearInTheDefinition()
    {
        LinearWork.Holds(
            size =>
            {
                var part = new List<string> { "name: part", "outputs:" };

                part.AddRange(Enumerable.Range(0, size).SelectMany(index => new[] { $"  - name: o{index:D4}", "    from: chore.hasLegs" }));
                part.AddRange(["steps:", "  - name: chore", "    type: orient"]);

                var flow = new List<string> { "name: flow", "steps:", "  - name: part", "    use: ./part/part.yml" };

                flow.AddRange(Enumerable.Range(0, size).SelectMany(index => new[] { $"  - name: s{index:D4}", "    type: orient", "    dependsOn: [part]", "    when: '!empty(part)'" }));

                var definition = Resolved(string.Join('\n', flow), ("flow/part/part.yml", string.Join('\n', part)));

                return () => Assert.Empty(WorkflowValidator.Validate(definition, hasCommitTemplate: false));
            },
            10,
            "every step's following of a use's output read whole");
    }

    /// <summary>
    /// A test step's shards are held to the counts its command takes; and isolatedShards is refused whatever it says, for
    /// nothing reads it yet - beside no shards, saying it goes only with them.
    /// </summary>
    [Fact]
    public void ATestStepsShards_AreHeldToTheirCounts_AndIsolatedShardsIsRefusedWhateverItSays()
    {
        Assert.Equal(
            [
                "step 'none': shards must be an integer from 1 to 64, found 0",
                "step 'many': shards must be an integer from 1 to 64, found 65",
                "step 'apart': isolatedShards is not supported yet: every shard of a leg runs over the one instance of each of its set-ups, so leave it out",
                "step 'together': isolatedShards is not supported yet: every shard of a leg runs over the one instance of each of its set-ups, so leave it out",
                "step 'alone' says isolatedShards and gives no shards: it says how a step's shards share their leg's set-ups",
            ],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: none
                    type: test
                    shards: 0
                  - name: many
                    type: test
                    shards: 65
                  - name: apart
                    type: test
                    shards: 2
                    isolatedShards: true
                  - name: together
                    type: test
                    shards: 2
                    isolatedShards: false
                  - name: alone
                    type: test
                    isolatedShards: false
                  - name: one
                    type: test
                    shards: 1
                  - name: most
                    type: test
                    shards: 64
                """), hasCommitTemplate: false, files: null, providers: null));
    }

    /// <summary>
    /// A step that works in or on an agent waits for the create-agent step that makes it - through its own dependencies,
    /// a group's around it, a handler's source, or the step it is an alternative to - and one that does not is refused.
    /// </summary>
    [Fact]
    public void AStepThatWorksInOrOnAnAgent_WaitsForItsMaking()
    {
        Assert.Equal(
            [
                "step 'think' works in the agent 'make' makes, and does not wait for it: name 'make', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made",
                "step 'close' works on the agent 'make' makes, and does not wait for it: name 'make', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made",
            ],
            Problems("""
                name: flow
                steps:
                  - name: make
                    type: create-agent
                    agent: agents/worker.md
                  - name: think
                    type: reason
                    agent: agents/worker.md
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    access: write
                    in: make
                  - name: close
                    type: fold
                    of: make
                """));

        // Through another step, a group around it, and a handler's source, it waits.
        Assert.Empty(Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: think
                type: reason
                agent: agents/worker.md
                prompt: prompts/think.md
                outputs: schemas/think.json
                access: write
                in: make
                dependsOn: [make]
              - name: wrap
                dependsOn: [think]
                steps:
                  - name: close
                    type: fold
                    of: make
              - name: mend
                on:
                  step: wrap
                  outcome: failure
                steps:
                  - name: catch-up
                    type: refresh
                    of: make
                    all: true
            """));
    }

    /// <summary>
    /// An alternative to the step that builds a work item runs in its place, with its dependencies: where the two are
    /// groups, a step inside the alternative waits for the agent the builder waits for, as one inside the builder does.
    /// </summary>
    [Fact]
    public void AStepInsideAnAlternativeGroup_WaitsForTheAgentTheBuilderWaitsFor()
    {
        const string grouped = """
            name: default
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: check
                    type: validate-plan
                    dependsOn: [plan]
                    items: 'plan.latest.items'
                  - name: plan-update
                    type: reason
                    resume: plan
                    prompt: prompts/plan-update.md
                    outputs: schemas/plan.json
              - name: item-check
                type: validate-plan
                dependsOn: [planning]
                items: 'planning.plan.latest.items'
              - name: items
                dependsOn: [item-check]
                forEach: 'item-check.items'
                steps:
                  - name: item-agent
                    type: create-agent
                    agent: implementer
                  - name: build
                    dependsOn: [item-agent]
                    steps:
                      - name: implement
                        type: reason
                        agent: implementer
                        access: write
                        in: item-agent
                        prompt: prompts/implement.md
                        outputs: schemas/implement.json
                  - name: rework
                    steps:
                      - name: redo
                        type: reason
                        agent: implementer
                        access: write
                        in: item-agent
                        prompt: prompts/redo.md
                        outputs: schemas/implement.json
            amend:
              input: request
              step: planning.plan-update
              then: check
              scope: 'plan.latest.scope'
              whenAddScope: items.build
              whenChangeScope: items.rework
              whenRemoveScope: items.build
            """;

        Assert.Empty(Problems(grouped));

        // The builder that waits for nothing leaves its alternative's steps waiting for nothing either.
        Assert.Equal(
            [
                "step 'items.build.implement' works in the agent 'items.item-agent' makes, and does not wait for it: name 'item-agent', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made",
                "step 'items.rework.redo' works in the agent 'items.item-agent' makes, and does not wait for it: name 'item-agent', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made",
            ],
            Problems(grouped.Replace("      - name: build\n        dependsOn: [item-agent]\n", "      - name: build\n", StringComparison.Ordinal)));

        // A builder's path that names no step is refused by name, and once only: the alternative's steps wait for what the
        // groups around where it would be wait for - the builder group's agent - as 0.7.2 read it.
        Assert.Equal(
            ["amend.whenAddScope names 'items.build.nothing', which is no step of the flow"],
            Problems(grouped.Replace("whenAddScope: items.build\n", "whenAddScope: items.build.nothing\n", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A definition refused for a step named as the recovery beside it, or for two groups of one name, lists every problem
    /// 0.7.2 listed for it, each once, and no other: a path through the recovery reads the recovery, so its steps read one
    /// another; a step inside the later group sees by path what one inside the earlier would, so the names it hides there
    /// are said, and a path that names no step holds no names - a read inside a group there finds none of the group's own
    /// steps; a step at the path of the earlier's step is under the
    /// earlier group's answers and decided for by that step's policy, and one at a path that names nothing by none. Red
    /// where the step of the recovery's name takes the recovery's path (FlowScope.Tree.Paths), a name is seen by the place
    /// a step is declared in rather than its path, or at a path that names nothing (FlowScope.Tree.Names), a read
    /// inside a group whose path names nothing finds the group's own steps (FlowScope.Tree.Member), a step
    /// under the earlier group's path but not its subtree goes unanswered (WorkflowValidator.Answered), or a step at a
    /// path that names nothing is decided for by its own policy (FlowScope.Placed.Named).
    /// </summary>
    [Fact]
    public void ARefusedDefinitionsCorners_ListWhat072Listed_EachOnce()
    {
        Assert.Equal(
            ["step 'recover' is named 'recover', a word a definition reads for its own; a read could not tell the step from the word"],
            Problems("""
                name: flow
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
                  - name: recover
                    type: orient
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                    - name: confirm
                      type: orient
                      when: "diagnose.outcome == 'done'"
                """));

        const string Hides = "which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place";

        Assert.Equal(
            [
                "two steps of 'the flow's root' are named 'g'; what depends on it, or reads it, could only ever mean one of them",
                $"step 'g.h.a' has the name of step 'g.a', {Hides}",
                $"step 'g.h.look' has the name of step 'look', {Hides}",
            ],
            Problems("""
                name: flow
                steps:
                  - name: look
                    type: orient
                  - name: g
                    steps:
                      - name: a
                        type: orient
                  - name: g
                    steps:
                      - name: h
                        steps:
                          - name: a
                            type: orient
                          - name: look
                            type: orient
                          - name: z
                            type: orient
                          - name: x
                            steps:
                              - name: z
                                type: orient
                """));

        // A group under the later one that the earlier holds none of is at a path that names no step, which holds no names:
        // a read inside it finds none of its own steps, and looks out from there.
        Assert.Equal(
            [
                "two steps of 'the flow's root' are named 'g'; what depends on it, or reads it, could only ever mean one of them",
                "'g.h.y.when' reads 'z.outcome', which no step before 'g.h.y', no input and no param provides",
            ],
            Problems("""
                name: flow
                steps:
                  - name: g
                    steps:
                      - name: a
                        type: orient
                  - name: g
                    steps:
                      - name: h
                        steps:
                          - name: z
                            type: orient
                          - name: y
                            type: orient
                            when: "z.outcome == 'done'"
                """));

        // A step under the later group is at the path of the earlier's step of its name, whose policy decides for it, and
        // is under the earlier group's path: the earlier's skip answers it, and it is no skippable step.
        Assert.Equal(
            [
                "two steps of 'the flow's root' are named 'g'; what depends on it, or reads it, could only ever mean one of them",
                "group 'g' answers 'recoveryBound' with skip, and 'g.a' is no skippable step; skip ends a step skipped only where it says skippable",
            ],
            Problems("""
                name: flow
                steps:
                  - name: g
                    answers:
                      recoveryBound: skip
                    steps:
                      - name: a
                        type: orient
                        onFailure: recover
                        skippable: true
                  - name: g
                    steps:
                      - name: a
                        type: orient
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """));

        // A step under the later group that the earlier holds none of is at a path that names nothing: no policy of its
        // own decides for it, so it raises nothing the earlier group's answer could be read by.
        Assert.Equal(
            [
                "two steps of 'the flow's root' are named 'g'; what depends on it, or reads it, could only ever mean one of them",
                "group 'g' answers 'recoveryBound', which no step in it raises; the answer would be read by nothing",
            ],
            Problems("""
                name: flow
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
                  - name: g
                    answers:
                      recoveryBound: skip
                    steps:
                      - name: a
                        type: orient
                  - name: g
                    steps:
                      - name: b
                        type: orient
                        onFailure: recover
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """));
    }

    /// <summary>
    /// A definition refused for two steps of one name lists, of the later one and of what stands under it, every problem
    /// 0.7.2 listed, and no other. A redirect from inside the later group to the name the two share leaves the later and
    /// goes to the earlier, so where the earlier waits for that name it is refused as one to a step that waits for the
    /// group the handler is in; a step of the later group runs again where a handler sends the run back to the group's name,
    /// and once where none does; a later group that decides after a step the earlier holds none of is held to the order of
    /// its own steps; a later use gives its steps the inputs of its own workflow, and their failures to the recovery that
    /// workflow declares; a plan update's steps are found in the later group where the earlier holds none of them; a later
    /// reason step that names no agent is refused for it, whatever the earlier names; and a step inside a group named as the
    /// recovery beside it reads what the recovery puts right. Red where a redirect to a later group's own name is taken for
    /// one to the group around it (WorkflowValidator.NameBeside), a step's groups are asked by place alone whether the run is
    /// sent back to them (RunsAgain) or whether they are a recovery (ReadsFound.NearestRecovery), the use around a step is
    /// taken for the first declared at its path (UseAround), or what a later group alone holds is looked for among the
    /// earlier's members (FlowScope.Tree.FirstAt, FirstUnder).
    /// </summary>
    [Fact]
    public void ADefinitionRefusedForTwoStepsOfOneName_ListsWhat072Listed_OfWhatStandsUnderTheLater()
    {
        const string Twice = "what depends on it, or reads it, could only ever mean one of them";

        Assert.Equal(
            [
                $"two steps of 'the flow's root' are named 'g'; {Twice}",
                "group 'g' depends on itself; a step waits for what runs before it, and this one would wait for itself",
                "step 'g.back' sends the run to 'g', which depends on 'g', the group the handler is in: it waits for that group, and would start no sooner",
                "step 'g.over' sends the run to 'x', which depends on 'g', the group the handler is in: it waits for that group, and would start no sooner",
            ],
            Problems("""
                name: flow
                steps:
                  - name: g
                    dependsOn: [g]
                    steps:
                      - name: check
                        type: orient
                      - name: think
                        type: reason
                        agent: planner
                        prompt: prompts/plan.md
                        resumePrompt: prompts/again.md
                        outputs: schemas/plan.json
                        resume: think
                  - name: g
                    steps:
                      - name: check
                        type: orient
                      - name: think
                        type: reason
                        agent: planner
                        prompt: prompts/plan.md
                        resumePrompt: prompts/again.md
                        outputs: schemas/plan.json
                        resume: think
                      - name: back
                        type: orient
                        on:
                          step: check
                          outcome: failure
                        then: g
                      - name: over
                        type: orient
                        on:
                          step: check
                          outcome: success
                        then: x
                  - name: x
                    type: orient
                    dependsOn: [g]
                """));

        // Sent back to by nothing, the step of the one group and of the other each run once.
        const string Once = "step 'g.think' resumes itself and runs once; a step goes on with its own work only where it runs again - inside a repeat, where a handler's then sends the run back to it, or as a step of the recovery";

        Assert.Equal(
            [$"two steps of 'the flow's root' are named 'g'; {Twice}", Once, Once],
            Problems("""
                name: flow
                steps:
                  - name: g
                    steps:
                      - name: think
                        type: reason
                        agent: planner
                        prompt: prompts/plan.md
                        resumePrompt: prompts/again.md
                        outputs: schemas/plan.json
                        resume: think
                  - name: g
                    steps:
                      - name: think
                        type: reason
                        agent: planner
                        prompt: prompts/plan.md
                        resumePrompt: prompts/again.md
                        outputs: schemas/plan.json
                        resume: think
                """));

        Assert.Equal(
            [
                $"two steps of 'the flow's root' are named 'loop'; {Twice}",
                "group 'loop' decides after 'b', and its step 'c' neither waits for it nor is waited for by it: the loop may end where 'b' ends while 'c' still runs beside it - make 'b' wait for it, or make it wait for 'b'",
            ],
            Problems("""
                name: flow
                steps:
                  - name: loop
                    steps:
                      - name: a
                        type: orient
                  - name: loop
                    repeat:
                      until: "previous.a.outcome == 'done'"
                      maxIterations: 2
                      decideAfter: b
                    steps:
                      - name: b
                        type: orient
                      - name: c
                        type: orient
                """));

        Assert.Equal(
            [$"two steps of 'the flow's root' are named 'part'; {Twice}"],
            WorkflowValidator.Validate(
                Resolved(
                    """
                    name: flow
                    steps:
                      - name: part
                        steps:
                          - name: note
                            type: orient
                      - name: part
                        use: ./part/part.yml
                        with:
                          title: t
                    """,
                    ("flow/part/part.yml",
                        """
                        name: part
                        inputs:
                          - name: title
                            kind: text
                        steps:
                          - name: build
                            type: orient
                            when: "input.title == 't'"
                            onFailure: recover
                        recover:
                          onSuccess: failed-step
                          onFailure: pause
                          steps:
                            - name: heal
                              type: orient
                        """)),
                hasCommitTemplate: false));

        Assert.Equal(
            [$"two steps of 'the flow's root' are named 'items'; {Twice}"],
            Problems("""
                name: flow
                inputs:
                  - name: request
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: check
                    type: validate-plan
                    dependsOn: [plan]
                    items: 'plan.latest.items'
                  - name: plan-update
                    type: reason
                    resume: plan
                    prompt: prompts/plan-update.md
                    outputs: schemas/plan.json
                  - name: items
                    steps:
                      - name: note
                        type: orient
                  - name: items
                    dependsOn: [check]
                    forEach: 'check.items'
                    steps:
                      - name: build
                        type: orient
                        when: "piece.kind != 'removed'"
                amend:
                  input: request
                  step: plan-update
                  then: check
                  scope: 'plan.latest.scope'
                  whenAddScope: items.build
                  whenChangeScope: items.build
                  whenRemoveScope: items.build
                """));

        Assert.Equal(
            [
                $"two steps of 'the flow's root' are named 'think'; {Twice}",
                "step 'think' names no agent and resumes no step; a reason step runs an agent of its own, or goes on with the agent of the step it resumes",
            ],
            Problems("""
                name: flow
                steps:
                  - name: think
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: think
                    type: reason
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                """));

        Assert.Equal(
            ["step 'recover' is named 'recover', a word a definition reads for its own; a read could not tell the step from the word"],
            Problems("""
                name: flow
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
                  - name: recover
                    steps:
                      - name: look
                        type: orient
                        when: "source.outcome == 'failed'"
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """));
    }

    /// <summary>
    /// The model each create-agent step makes its agent for: the first reason step that works in it, as that step - or the
    /// step whose work it goes on with - resolves it; else the default tier's first. One no model resolves for is refused.
    /// </summary>
    [Fact]
    public void ACreateAgentStepsModel_IsItsFirstReasonSteps_ElseTheDefaultTiers()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: build
                type: reason
                agent: agents/worker.md
                tier: best
                prompt: prompts/think.md
                outputs: schemas/think.json
                access: write
                in: make
                dependsOn: [make]
              - name: again
                type: reason
                agent: agents/worker.md
                model: glm-5.3
                prompt: prompts/think.md
                outputs: schemas/think.json
                access: write
                in: make
                dependsOn: [build]
              - name: idle
                type: create-agent
                agent: agents/worker.md
            """);

        Assert.Equal(
            [("make", "claude-fable-5-1"), ("idle", "glm-5.3")],
            WorkflowValidator.AgentModels(definition, TwoModels()!).OrderBy(model => model.Key.Index).Select(model => (model.Key.Path, model.Value)));

        // A reason step that resumes itself begins work of its own again, and makes an agent like one that resumes
        // nothing; one that goes on with another's work makes none.
        Assert.Equal(
            [("plan", "claude-fable-5-1"), ("loop.think", "claude-fable-5-1")],
            WorkflowValidator.AgentModels(Parse("""
                name: flow
                steps:
                  - name: plan
                    type: reason
                    tier: best
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: loop
                    repeat:
                      until: think.done
                      maxIterations: 2
                    steps:
                      - name: think
                        type: reason
                        tier: best
                        prompt: prompts/think.md
                        resumePrompt: prompts/think.md
                        outputs: schemas/think.json
                        resume: think
                  - name: check
                    type: reason
                    resume: plan
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    dependsOn: [plan]
                """), TwoModels()!).OrderBy(model => model.Key.Index).Select(model => (model.Key.Path, model.Value)));

        Assert.Equal(
            ["workflow 'flow' step 'idle' makes an agent no reason step works in, or runs the definition of, which is made for the first model of the default tier, and the configuration names no defaults.agentTier; name the tier there"],
            WorkflowValidator.Validate(Parse("""
                name: flow
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  tier: balanced
                steps:
                  - name: idle
                    type: create-agent
                    agent: agents/worker.md
                """), hasCommitTemplate: false, files: null, providers: Providers(agentTier: null)));

        Assert.Empty(WorkflowValidator.AgentModels(Parse("""
            name: flow
            steps:
              - name: idle
                type: create-agent
                agent: agents/worker.md
            """), Providers(agentTier: null)!));

        // A default tier tierConfig does not define gives no model either, said the same at both places that need one.
        Assert.Equal(
            [
                "workflow 'flow' step 'think' names neither a tier nor a model, and defaults.agentTier names 'deep', which tierConfig does not define. Defined: balanced",
                "workflow 'flow' step 'idle' makes an agent no reason step works in, or runs the definition of, which is made for the first model of the default tier, and defaults.agentTier names 'deep', which tierConfig does not define. Defined: balanced",
            ],
            WorkflowValidator.Validate(Parse("""
                name: flow
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  tier: balanced
                steps:
                  - name: think
                    type: reason
                    agent: agents/thinker.md
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: idle
                    type: create-agent
                    agent: agents/worker.md
                """), hasCommitTemplate: false, files: null, providers: Providers(agentTier: "deep")));
    }

    /// <summary>
    /// An agent no reason step works in is made for the default tier's model, whoever runs its definition. Where that gives
    /// none, it is made for the model of the first reason step of its own workflow that names the definition, and nothing
    /// is wrong with the workflow; one that names another, or of another workflow, says none for it.
    /// </summary>
    [Fact]
    public void AnAgentNothingWorksIn_WithNoDefaultTier_IsMadeForTheModelItsDefinitionRunsOn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: other
                type: reason
                agent: agents/other.md
                tier: balanced
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: find
                type: reason
                agent: agents/worker.md
                tier: best
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: idle
                type: create-agent
                agent: agents/worker.md
            """);
        var called = definition with { Steps = [.. definition.Steps.Select(step => step.Name == "find" ? step with { WorkflowOf = "flow/called" } : step)] };

        string? Of(WorkflowDefinition read, AgentProviders providers) => WorkflowValidator.AgentModels(read, providers).GetValueOrDefault(read.PlaceOf("idle"));

        Assert.Equal("glm-5.3", Of(definition, TwoModels()!));
        Assert.Equal("claude-fable-5-1", Of(definition, TwoModels(agentTier: null)!));
        Assert.Null(Of(called, TwoModels(agentTier: null)!));
    }

    /// <summary>
    /// A reason step charged to a run budgeted in dollars on a model without the prices every request is billed by is
    /// refused before the run, in the words the run itself refuses it in; a budget of tokens alone, or none, needs no
    /// price.
    /// </summary>
    [Fact]
    public void AStepUnderABudgetInDollars_NeedsItsModelsPrices_BeforeTheRun()
    {
        const string Steps = """
            steps:
              - name: think
                type: reason
                agent: agents/worker.md
                prompt: prompts/think.md
                outputs: schemas/think.json
            """;

        // The advisor runs on the same model, and is charged to the budget as the step is: it is said as the step is.
        Assert.Equal(
            [
                "workflow 'flow' step 'think' runs under a budget in dollars through client 'glm', and no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceInputMiss, priceInputHit, priceOutput), and a budget is charged with the cost counted from them",
                "advisor runs under a budget in dollars through client 'glm', and no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceInputMiss, priceInputHit, priceOutput), and a budget is charged with the cost counted from them",
            ],
            WorkflowValidator.Validate(Parse($"name: flow\nbudget:\n  usd: 5\n{Steps}"), hasCommitTemplate: false, files: null, providers: Providers()));
        Assert.Empty(WorkflowValidator.Validate(Parse($"name: flow\nbudget:\n  tokens: 5000\n{Steps}"), hasCommitTemplate: false, files: null, providers: Providers()));
        Assert.Empty(WorkflowValidator.Validate(Parse($"name: flow\n{Steps}"), hasCommitTemplate: false, files: null, providers: Providers()));
    }

    /// <summary>
    /// A model priced for what every request is billed by - input, cached input and output - is checked before the run
    /// against what its own client is billed by too, as the run asks it before any client is taken: claude-api the cache
    /// write of the lifetime its entry says, claude-code both writes, glm nothing more. Each model of a tier is checked
    /// against the client it is reached through, and a step's own client is the one its models are checked against.
    /// </summary>
    [Fact]
    public void AStepUnderABudgetInDollars_NeedsThePricesItsOwnClientIsBilledBy()
    {
        // The advisor runs on GLM's model, priced for a budget, so the step's own prices are all the check can find.
        const string Budgeted = "name: flow\nadvisor:\n  agent: advisor\n  prompt: prompts/recommend.md\n  model: glm-5.3\nbudget:\n  usd: 5\nsteps:\n  - name: think\n    type: reason\n    agent: agents/worker.md\n    prompt: prompts/think.md\n    outputs: schemas/think.json\n";
        const string Tail = "and a budget is charged with the cost counted from them";

        IReadOnlyList<string> Checked(string client, string? cacheTtl = null, string flow = Budgeted)
            => WorkflowValidator.Validate(Parse(flow), hasCommitTemplate: false, files: null, providers: PricedForEveryRequest(client, cacheTtl));

        Assert.Equal(
            [$"workflow 'flow' step 'think' runs under a budget in dollars through client 'claude-api', and no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite), {Tail}"],
            Checked("claude-api"));
        Assert.Equal(
            [$"workflow 'flow' step 'think' runs under a budget in dollars through client 'claude-api', and no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite1h), {Tail}"],
            Checked("claude-api", cacheTtl: "1h"));
        Assert.Equal(
            [$"workflow 'flow' step 'think' runs under a budget in dollars through client 'claude-code', and no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite, priceCacheWrite1h), {Tail}"],
            Checked("claude-code"));

        // glm is billed by nothing more than every request is: its model priced so is priced for a budget.
        Assert.Empty(Checked("claude-api", flow: Budgeted.Replace("    agent: agents/worker.md\n", "    agent: agents/worker.md\n    model: glm-5.3\n", StringComparison.Ordinal)));

        // The step's own client is the one its model is checked against, whatever its provider's own is.
        Assert.Equal(
            [$"workflow 'flow' step 'think' runs under a budget in dollars through client 'claude-code', and no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite, priceCacheWrite1h), {Tail}"],
            Checked("claude-api", flow: Budgeted.Replace("    agent: agents/worker.md\n", "    agent: agents/worker.md\n    model: claude-opus-5-5\n    client: claude-code\n", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A configuration whose tier <c>best</c> holds Claude's model, reached through <paramref name="client"/>, and GLM's,
    /// reached through glm - each priced for what every request is billed by and nothing more.
    /// </summary>
    /// <param name="client">The client the anthropic provider reaches its model through.</param>
    /// <param name="cacheTtl">The cache lifetime claude-api's entry says; null where the configuration declares no entry.</param>
    private static AgentProviders? PricedForEveryRequest(string client, string? cacheTtl)
    {
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { AgentTier = "best" },
            AgentClients = cacheTtl is null
                ? new(StringComparer.OrdinalIgnoreCase)
                : new(StringComparer.OrdinalIgnoreCase) { ["claude-api"] = new AgentClientConfig { CacheTtl = cacheTtl } },
            Providers =
            [
                new()
                {
                    Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", ApiKeyNames = ["ANTHROPIC_API_KEY"], Client = client,
                    Currency = "USD", ReadOn = "2026-10-12",
                    Models =
                    [
                        new() { Code = "claude-opus-5-5", Name = "Opus", Tiers = ["best"], Efforts = ["low", "high"], ContextTokens = 200_000, MaxOutputTokens = 32_000, PriceInputMiss = 10, PriceInputHit = 1, PriceOutput = 50 },
                    ],
                },
                new()
                {
                    Name = "zai", Type = "zai", Api = "https://api.z.ai", ApiKeyNames = ["ZAI_API_KEY"], Client = "glm",
                    Currency = "USD", ReadOn = "2026-10-12",
                    Models =
                    [
                        new() { Code = "glm-5.3", Name = "GLM 5.3", Tiers = ["best"], Efforts = ["low", "high"], ContextTokens = 1_000_000, MaxOutputTokens = 131_072, PriceInputMiss = 1, PriceInputHit = 0.2, PriceOutput = 3 },
                    ],
                },
            ],
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["best"] = ["claude-opus-5-5", "glm-5.3"] },
        };

        return AgentProviders.Resolve(config).Providers;
    }

    /// <summary>One provider, one model, one tier, as the config-half tests spell the configuration.</summary>
    private static AgentProviders? Providers(string? agentTier = "balanced")
    {
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { AgentTier = agentTier },
            Providers =
            [
                new()
                {
                    Name = "zai", Type = "zai", Api = "https://api.z.ai", ApiKeyNames = ["ZAI_API_KEY"], Client = "glm",
                    Currency = "USD", ReadOn = "2026-10-12",
                    Models =
                    [
                        new() { Code = "glm-5.3", Name = "GLM 5.3", Tiers = ["balanced"], Efforts = ["low", "high", "max"], ContextTokens = 1_000_000, MaxOutputTokens = 131_072 },
                    ],
                },
            ],
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["balanced"] = ["glm-5.3"] },
        };

        return AgentProviders.Resolve(config).Providers;
    }

    /// <summary>
    /// Two companies' models on two tiers, as the effort-by-model tests spell the configuration: Claude's and GLM's on
    /// best, GLM's alone on balanced - the configuration's default, so a step that inherits a tier is told from one it
    /// would otherwise run on.
    /// </summary>
    internal static AgentProviders? TwoModels(string? agentTier = "balanced")
    {
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { AgentTier = agentTier },
            Providers =
            [
                new()
                {
                    Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", ApiKeyNames = ["ANTHROPIC_API_KEY"], Client = "claude-code",
                    Currency = "USD", ReadOn = "2026-10-12",
                    Models =
                    [
                        new() { Code = "claude-fable-5-1", Name = "Claude Fable 5.1", Tiers = ["best"], Efforts = ["low", "medium", "high", "xhigh", "max"], ContextTokens = 1_000_000, MaxOutputTokens = 128_000 },
                    ],
                },
                new()
                {
                    Name = "zai", Type = "zai", Api = "https://api.z.ai", ApiKeyNames = ["ZAI_API_KEY"], Client = "glm",
                    Currency = "USD", ReadOn = "2026-10-12",
                    Models =
                    [
                        new() { Code = "glm-5.3", Name = "GLM 5.3", Tiers = ["best", "balanced"], Efforts = ["low", "high", "max"], ContextTokens = 1_000_000, MaxOutputTokens = 131_072 },
                    ],
                },
            ],
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["best"] = ["claude-fable-5-1", "glm-5.3"],
                ["balanced"] = ["glm-5.3"],
            },
        };

        return AgentProviders.Resolve(config).Providers;
    }

    /// <summary>Reads a definition's parse refusals, whole with their place in the file.</summary>
    private static IReadOnlyList<string> Refusals(string text)
    {
        try
        {
            _ = WorkflowFileParser.Parse("workflows/implementation/implementation.yml", text);
        }
        catch (HarnessException ex)
        {
            return [.. ((string)ex.Message).Split(" - ").Select(line => line.Trim()).Skip(1)];
        }

        return [];
    }

    /// <summary>
    /// V39: what a block gathers is read after its name as its members are, so each name is gathered once, and none is
    /// one of the engine's facts of a step or the name of a member, which that path would read in its place.
    /// </summary>
    [Fact]
    public void ABlocksGatheredNames_AreEachOnce_AndNeitherAFactNorAMember()
    {
        Assert.Equal(
            [
                "group 'review' gathers 'findings' twice; a block gathers one list of each name",
                "group 'review' gathers 'code', which after a step's name is one of the engine's own facts of it (outcome, code, error, question, latest, assumptions): 'review.code' would read that fact and the gathered list at once. Gather it under another name",
                "group 'review' gathers 'correctness', the name of one of its members: 'review.correctness' would read that member and the gathered list at once. Gather it under another name",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: review
                    gather: [findings, code, findings, correctness]
                    steps:
                      - name: correctness
                        type: orient
                      - name: tests
                        type: orient
                """));
    }

    /// <summary>
    /// V40: a pause step's answer is one of its options, given once each time the step asks - never counted, so never
    /// given times or a then; an answer that is just the option holds.
    /// </summary>
    [Fact]
    public void APauseStepsAnswer_IsGivenOnce_NeverCountedNorFollowed()
    {
        const string Paused = """
            name: default
            steps:
              - name: ask
                type: pause
                question: go on?
                options: [continue, again]
                answers:
                  pause:
                    answer: again
                    times: 2
                    then: continue
            """;

        Assert.Equal(
            [
                "step 'ask' answers 'pause' with again 2 times; times count an answer after which the same question can come again - more, retry, compact or yes - and a pause step's answer ends the matter",
                "step 'ask' answers 'pause' then continue; then is what is answered once the counted answers are spent, and a pause step's answer is never counted",
            ],
            Problems(Paused));
        Assert.Empty(Problems(Paused.Replace("\n        times: 2\n        then: continue", string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>
    /// V30, where the configuration declares no commit template: the step's message is the commit's, and variables, which
    /// fill a template's placeholders, would be read by nothing. Under a template the validation service holds them to the
    /// variables it declares.
    /// </summary>
    [Fact]
    public void ACommitStepsVariables_WithNoTemplate_AreRefused()
    {
        const string Variables = """
            name: default
            steps:
              - name: save
                type: commit
                message: 'work'
                variables:
                  type: feat
            """;

        Assert.Equal(
            ["step 'save' gives variables and the configuration declares no commit.template; variables fill a template's placeholders, and with none its message is the commit's and they would be read by nothing"],
            Problems(Variables));
        Assert.Empty(WorkflowValidator.Validate(Parse(Variables), hasCommitTemplate: true));
    }

    /// <summary>
    /// Where the configuration declares no commit template, a commit step writes its message, which is required; where it
    /// declares one, the template writes it and a step's own message is not used - never refused, so that one definition,
    /// the shipped one among them, holds in a repository with a template and in one without.
    /// </summary>
    [Fact]
    public void ACommitStep_WritesTheMessageTheConfigurationLeavesIt()
    {
        var bare =
            """
            name: default
            steps:
              - name: commit
                type: commit
            """;

        Assert.Equal(["step 'commit' names no message and the configuration declares no commit.template; one of the two writes the commit's message"], Problems(bare));
        Assert.Empty(WorkflowValidator.Validate(Parse(bare), hasCommitTemplate: true));

        var written = bare + "\n    message: 'work done'";

        Assert.Empty(Problems(written));
        Assert.Empty(WorkflowValidator.Validate(Parse(written), hasCommitTemplate: true));
    }

    /// <summary>
    /// A handler is raised by a sibling's ending, says then where it sends the run back to, and its visits are whole;
    /// then without on is a step the schedule starts with nowhere to send anything.
    /// </summary>
    [Fact]
    public void AHandler_IsRaisedByASiblingEnding_AndSendsTheRunSomewhereItCan()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: gate
                type: test
              - name: mender
                type: reason
                agent: mender
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                on:
                  step: gate
                  outcome: failure
                  codes: [0, 20]
                then: elsewhere
                maxVisits: 0
              - name: sends
                type: reason
                agent: sender
                prompt: prompts/mend.md
                outputs: schemas/mend.json
                then: gate
            """);

        Assert.Equal(
            [
                "step 'mender' is raised by the codes 0, 20, and an exit code is from 1 to 255",
                "step 'mender': maxVisits must be from 1 to 20, found 0",
                "step 'mender' sends the run to 'elsewhere', which is no step it sees; a redirect goes to a step beside it or beside a group around it, never into a group from outside",
                "step 'sends' says then without on; then is where a handler sends the run when it is done, and a step the schedule starts has nothing to send back",
            ],
            problems);
    }

    /// <summary>
    /// An expression or a template that says nothing, or is not written whole - a quote, a placeholder or a parenthesis
    /// left open - is refused with where it went wrong: a read past such a place would never be checked, and an empty
    /// one is a definition that says nothing where it was meant to say something. Never a defect of the tool's own.
    /// </summary>
    [Fact]
    public void AnEmptyOrUnclosedExpression_IsRefusedWithWhereItWentWrong()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: blank
                type: orient
                when: ''
              - name: quoted
                type: orient
                when: "orient.answer == 'approve && plann.ok"
              - name: opened
                type: orient
                when: '(orient.ok && !orient.red'
              - name: closed
                type: orient
                when: 'orient.ok) && orient.red'
              - name: check
                type: validate-plan
                items: ' '
              - name: commit
                type: commit
                message: |-
                  {orient.title

                  {plann.title}
            """);

        Assert.Equal(
            [
                "'blank.when' is empty; an expression is read for what it says, and an empty one says nothing",
                "'quoted.when' is not written whole: the quote at column 18 is never closed, and nothing it reads past there would be checked",
                "'opened.when' is not written whole: 1 parenthesis is opened and never closed, and nothing it reads past there would be checked",
                "'closed.when' is not written whole: the parenthesis at column 10 closes nothing that was opened, and nothing it reads past there would be checked",
                "'check.items' is empty; an expression is read for what it says, and an empty one says nothing",
                "'commit.message' is not written whole: the placeholder at column 1 of line 1 is never closed, and nothing it reads past there would be checked",
            ],
            problems);
    }

    /// <summary>
    /// The recovery sees every step of the flow, wherever it is declared, and reads the step that failed as source;
    /// nothing of the flow reads the recovery's steps, and source is read only by a handler or by the recovery. A step
    /// reaches it by saying onFailure: recover, which needs a recovery declared and is never said inside it, and a
    /// recovery no step gives a failure to is said to be one. Its
    /// visits are bounded as a handler's are, and a plan update is never planned or placed by one of its steps.
    /// </summary>
    [Fact]
    public void TheRecovery_SeesEveryStepOfTheFlow_AndNothingOfTheFlowSeesIt()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: request
            steps:
              - name: orient
                type: orient
              - name: reads-recovery
                type: orient
                when: 'recover.diagnose.ok'
              - name: reads-source
                type: orient
                when: "source.code == 20"
              - name: last
                type: orient
            amend:
              input: request
              step: recover.diagnose
              scope: 'diagnose.scope'
              whenAddScope: recover.diagnose
              whenChangeScope: recover.diagnose
              whenRemoveScope: recover.diagnose
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 0
              steps:
                - name: diagnose
                  type: reason
                  agent: diagnostician
                  prompt: prompts/diagnose.md
                  outputs: schemas/diagnosis.json
                  when: "last.hasLegs && source.code != 13"
                - name: fixes
                  dependsOn: [diagnose]
                  forEach: 'diagnose.items'
                  steps:
                    - name: make
                      type: create-agent
                      agent: fixer
                    - name: verify
                      type: test
                      in: make
                      dependsOn: [make]
                      when: "orient.hasLegs && item.ok"
                      onFailure: recover
            """);

        Assert.Equal(
            [
                "recover.maxVisits must be from 1 to 99, found 0",
                "the workflow declares recover, and no step gives it a failure or an issue to fix; a step says onFailure: recover, itself or through a group around it, for its failures to reach it, or onAddress: recover for the pre-existing issues it decides to fix",
                "'reads-recovery.when' reads 'recover.diagnose.ok': the recovery's steps are read by their own names inside it, and nothing outside it reads them",
                "'reads-source.when' reads 'source.code', whose 'source' names the step whose ending raised a handler, and 'reads-source' is neither a handler, nor in one, nor a step of the recovery, nor one raised",
                "step 'recover.fixes.verify' is a step of the recovery and gives its failure to the recovery, and so calls itself; a step never does - one that is to run again after it failed says retries",
                "amend.step names 'recover.diagnose', a step of the recovery; a plan update is planned and placed by the flow's own steps",
                "amend.whenAddScope names 'recover.diagnose', a step of the recovery; a plan update is planned and placed by the flow's own steps",
                "amend.whenChangeScope names 'recover.diagnose', a step of the recovery; a plan update is planned and placed by the flow's own steps",
                "amend.whenRemoveScope names 'recover.diagnose', a step of the recovery; a plan update is planned and placed by the flow's own steps",
            ],
            problems);

        // A reasoning step is never recovered, by its own onFailure or by a group's around it.
        Assert.Equal(
            [
                "step 'think' is a reasoning step and gives its failure to the recovery; a reasoning step is never recovered - its agent is tried again and on its fallback, and what still fails is asked: say pause",
                "step 'stage.plan' is a reasoning step, and its failure would go to the recovery by the onFailure of 'stage'; a reasoning step is never recovered - say pause on it",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: build
                    type: build
                    onFailure: recover
                  - name: think
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    onFailure: recover
                  - name: stage
                    onFailure: recover
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        prompt: prompts/plan.md
                        outputs: schemas/plan.json
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """));

        // The recovery is held to the same rule as every step: it never sends a failure of its own back to itself, and
        // never passes one over.
        foreach (var (policy, refusal) in new[]
        {
            ("recover", "recover gives a failure of its own work to the recovery (onFailure: recover), and so calls itself; a step never does - one that is to run again after it failed says retries"),
            ("continue", "recover passes a failure of its own work over (onFailure: continue); the step that gave it its failure would be neither put right nor failed - say pause or stop"),
        })
        {
            Assert.Equal(
                [refusal],
                Problems(
                    $"""
                    name: default
                    steps:
                      - name: build
                        type: build
                        onFailure: recover
                    recover:
                      onSuccess: failed-step
                      onFailure: {policy}
                      steps:
                        - name: diagnose
                          type: orient
                    """));
        }

        // A step of the recovery that says no onFailure does what the recovery's own says, as a member does its group's: a
        // reasoning step there would be recovered where the recovery gives its failures to itself.
        Assert.Equal(
            [
                "recover gives a failure of its own work to the recovery (onFailure: recover), and so calls itself; a step never does - one that is to run again after it failed says retries",
                "step 'recover.diagnose' is a reasoning step, and its failure would go to the recovery by the onFailure of 'recover'; a reasoning step is never recovered - say pause on it",
            ],
            Problems(
                """
                name: default
                steps:
                  - name: build
                    type: build
                    onFailure: recover
                recover:
                  onSuccess: failed-step
                  onFailure: recover
                  steps:
                    - name: diagnose
                      type: reason
                      agent: diagnostician
                      prompt: prompts/diagnose.md
                      outputs: schemas/diagnosis.json
                """));

        // A step gives its failure to a recovery only where the workflow declares one.
        Assert.Equal(
            ["step 'test' gives its failure to the recovery (onFailure: recover), and neither the workflow nor any workflow it uses around it declares a recover; declare one, or say what the failure does"],
            Problems(
                """
                name: default
                steps:
                  - name: test
                    type: test
                    onFailure: recover
                """));
    }

    /// <summary>
    /// <c>while</c> is given to a context's limit answered compact alone, as its one word, in the place of times; and with it no
    /// times are missed, nor by a <c>then</c>.
    /// </summary>
    [Fact]
    public void AnAnswerGivenWhileTheWorkMoves_IsAContextsAlone_InThePlaceOfTimes()
    {
        static string Flow(string kind, string answer) => $"""
            name: default
            answers:
              {kind}:
                {answer.ReplaceLineEndings("\n    ")}
            steps:
              - name: think
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
            """;
        IEnumerable<string> Of(string kind, string answer) => Problems(Flow(kind, answer)).Where(problem => problem.StartsWith("the workflow", StringComparison.Ordinal));

        Assert.Empty(Of("contextLimit", "answer: compact\nwhile: progress"));
        Assert.Empty(Of("contextLimit", "answer: compact\nwhile: progress\nthen: fail"));
        Assert.Equal(["the workflow answers 'contextLimit' while 'always'; the one thing it is given while is 'progress'"], Of("contextLimit", "answer: compact\nwhile: always"));
        Assert.Equal(["the workflow answers 'contextLimit' with times and while: it is given a number of times, or as long as the work moves, never both"], Of("contextLimit", "answer: compact\nwhile: progress\ntimes: 2"));
        Assert.Equal(
            ["the workflow answers 'turnLimit' with more while progress; while is read of 'contextLimit' answered compact alone, whose conversations are measured by what each came to"],
            Of("turnLimit", "answer: more\nwhile: progress"));
    }

    /// <summary>
    /// An answer given beforehand is one its kind offers, counted only where the same question can come again and
    /// ended only by an answer that ends the matter; a person's kind, a failure's and an ask's are never answered by
    /// a configuration, a budget only by the workflow, a pause only on its own step, and skip only on a skippable one.
    /// </summary>
    [Fact]
    public void AnAnswer_IsOneItsKindOffers_AndAPersonsKindIsNeverAnswered()
    {
        var problems = Problems(
            """
            name: default
            answers:
              buildOutputs: choose
              foldLostRows: allow
              loopBound: bogus
              turnLimit:
                answer: retry
                times: 50
                then: retry
            steps:
              - name: loop
                repeat:
                  until: 'think.ok'
                  maxIterations: 2
                steps:
                  - name: think
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    answers:
                      failure: retry
                      ask: decide
                      runBudget: more
                      pause: go
                      contextLimit: skip
              - name: draft
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
                skippable: true
                answers:
                  truncated:
                    answer: retry
                    times: 2
                    then: skip
              - name: checks
                type: ci-wait
                dependsOn: [loop]
                answers:
                  checksPending:
                    answer: accept
                    times: 2
                  noChecks: ''
              - name: mender
                type: orient
                on:
                  step: checks
                  outcome: failure
                answers:
                  visitBound:
                    answer: more
                    then: accept
              - name: asked
                type: pause
                dependsOn: [checks]
                question: now?
                options: [go]
                answers:
                  pause: stop
            """);

        Assert.Equal(
            [
                "the workflow answers 'buildOutputs': what config.json is to declare is a person's to say, and no line of a workflow says it",
                "the workflow answers 'foldLostRows': a lost or an over cell at a fold is a person's to accept, and no line of a configuration accepts it",
                "the workflow answers 'loopBound' with 'bogus', which it does not offer. Its answers: 'more', 'accept', 'abort'.",
                "the workflow: the times of the answer to 'turnLimit' must be from 1 to 20, found 50",
                "the workflow answers 'turnLimit' then 'retry', which is not one of its answers that end the matter: 'skip', 'fail', 'abort'",
                "step 'loop.think' answers 'failure': what a step's failure does is its onFailure, which answers that question beforehand",
                "step 'loop.think' answers 'ask': whether a step may put its questions to a person is the step's own ask",
                "step 'loop.think' answers 'runBudget': the run's budget is the workflow's, and only the workflow's own answers answer for it",
                "step 'loop.think' answers 'pause': a pause step's question is answered on that step alone",
                "step 'loop.think' answers 'contextLimit' with skip, and 'loop.think' is no skippable step; skip ends a step skipped only where it says skippable",
                "step 'checks' answers 'checksPending' with accept 2 times; times count an answer after which the same question can come again - more, retry, compact or yes - and accept ends the matter",
                "step 'checks' answers the kind 'noChecks' with nothing; an answer is spelled as the question's options spell it",
                "step 'mender' answers 'visitBound' with more and no times: say how many times, from 1 to 20",
                "step 'mender' answers 'visitBound' then accept with no times; then is what is answered once the counted answers are spent",
                "step 'asked' answers 'pause' with 'stop', which is not one of the options the step offers",
            ],
            problems);
    }

    /// <summary>
    /// skip - as the answer, or as the then given once the counted answers are spent - is refused wherever it would answer
    /// a step that is not skippable: the step it is written on, or, written on a group or the workflow, each step in it
    /// that raises the kind and has no nearer answer of its own. Where every step it answers is skippable it stands.
    /// </summary>
    [Fact]
    public void ASkipAnswerOrThen_ThatWouldAnswerAStepNotSkippable_IsRefused()
    {
        var problems = Problems(
            """
            name: default
            answers:
              contextLimit: skip
            steps:
              - name: alone
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
                answers:
                  turnLimit:
                    answer: retry
                    times: 2
                    then: skip
              - name: group
                answers:
                  truncated: skip
                steps:
                  - name: free
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    skippable: true
                  - name: held
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: own
                    type: reason
                    agent: thinker
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    answers:
                      truncated: fail
                      contextLimit: fail
            """);

        Assert.Equal(
            [
                "the workflow answers 'contextLimit' with skip, and 'alone' is no skippable step; skip ends a step skipped only where it says skippable",
                "the workflow answers 'contextLimit' with skip, and 'group.held' is no skippable step; skip ends a step skipped only where it says skippable",
                "step 'alone' answers 'turnLimit' then skip, and 'alone' is no skippable step; skip ends a step skipped only where it says skippable",
                "group 'group' answers 'truncated' with skip, and 'group.held' is no skippable step; skip ends a step skipped only where it says skippable",
            ],
            problems);
    }

    /// <summary>
    /// An answer given beforehand is to a question its step can raise - on a group, one some step in it raises, and on
    /// the workflow one some step of it raises - since one to a question nothing raises would be read by nothing; and an
    /// answer after which the same question can come again says how many times it is given.
    /// </summary>
    [Fact]
    public void AnAnswer_IsToAKindItsStepRaises_AndOneThatGoesOnIsCounted()
    {
        var problems = Problems(
            """
            name: default
            answers:
              noChecks:
                answer: retry
                times: 2
              turnLimit: retry
            steps:
              - name: make
                type: create-agent
                agent: implementer
              - name: think
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
                answers:
                  loopBound: accept
                  contextLimit: compact
              - name: stage
                dependsOn: [make]
                onFailure: recover
                answers:
                  checksUnsettled: accept
                  visitBound:
                    answer: more
                    times: 2
                  recoveryBound: abort
                steps:
                  - name: build
                    type: build
                  - name: mend
                    type: orient
                    on:
                      step: build
                      outcome: failure
                  - name: drop
                    type: delete-agent
                    of: make
                    discardUncommitted: true
                    answers:
                      foldNewRows: allow
                  - name: release
                    type: delete-agent
                    of: make
                    answers:
                      foldNewRows: allow
                      foldConflicts:
                        answer: retry
                        times: 1
                  - name: catch-up
                    type: refresh
                    of: make
                    answers:
                      foldTwoChanges: merge
                      foldOutside: fail
                  - name: redirect
                    type: orient
                    on:
                      step: catch-up
                      outcome: failure
                    then: build
                    answers:
                      openAgents: 'no'
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                  answers:
                    recoveryBound: abort
            """);

        Assert.Equal(
            [
                "the workflow answers 'noChecks', which no step of it raises; the answer would be read by nothing",
                "the workflow answers 'turnLimit' with retry and no times: say how many times, from 1 to 20",
                "step 'think' answers 'loopBound', which it never raises; the answer would be read by nothing",
                "step 'think' answers 'contextLimit' with compact and no times: say how many times, from 1 to 20, or while: progress",
                "group 'stage' answers 'checksUnsettled', which no step in it raises; the answer would be read by nothing",
                "step 'stage.drop' answers 'foldNewRows', which it never raises; the answer would be read by nothing",
                "step 'stage.catch-up' answers 'foldOutside', which it never raises; the answer would be read by nothing",
                "step 'recover.diagnose' answers 'recoveryBound', which it never raises; the answer would be read by nothing",
            ],
            problems);
    }

    /// <summary>
    /// A leg step's in names the create-agent step whose worktree it works in, as a reason step's does; an anchor
    /// check's rows and paths, given as expressions, read what every expression may.
    /// </summary>
    [Fact]
    public void ALegStepsIn_AndAnAnchorChecksReads_AreResolvedAsEveryNameIs()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
              - name: built
                type: build
                in: nowhere
              - name: tested
                type: test
                in: built
              - name: balance
                type: anchor-balance
                rows: 'fold.rows'
              - name: citations
                type: anchor-citations
                paths: 'fold.written'
            """);

        Assert.Equal(
            [
                "step 'built' works in 'nowhere', which is no step an enclosing group declares",
                "step 'tested' works in 'built', which is a build step; a worktree is made by a create-agent step",
                "'balance.rows' reads 'fold.rows', which no step before 'balance', no input and no param provides",
                "'citations.paths' reads 'fold.written', which no step before 'citations', no input and no param provides",
            ],
            problems);
    }

    /// <summary>
    /// An anchor check's paths written out are compared as a citation names its file, so one with a '.' segment or a doubled
    /// separator - which the file system reads past and a comparison of paths never does - is refused naming the spelling to
    /// write: read as written, it held the check to a file no citation names, and the check passed. Red where the written
    /// paths were read with no spelling asked.
    /// </summary>
    [Fact]
    public void AnAnchorChecksPathWrittenWithADotOrADoubledSeparator_IsRefused_NamingTheSpellingToWrite()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: dotted
                type: anchor-citations
                paths: [src/b/a.cs, src/./b/c.cs]
              - name: doubled
                type: anchor-citations
                paths: [src//b/c.cs]
              - name: kept
                type: anchor-citations
                paths: [src/b/c.cs, ./src/b/d.cs]
            """);

        Assert.Equal(
            [
                "step 'dotted' names 'src/./b/c.cs' in paths, which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'",
                "step 'doubled' names 'src//b/c.cs' in paths, which holds a '.' segment or a doubled separator, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'",
            ],
            problems);
    }

    /// <summary>
    /// An anchor check's path written out that is no path from the tree's root - rooted on any system, holding a '..'
    /// segment, or naming nothing - is refused by the same rule, naming the spelling to write where there is one: read as
    /// written, a citation's path is never so spelt, so it held the check to a file no citation names, and the check passed.
    /// Red where the rule asked the '.' segments and doubled separators alone.
    /// </summary>
    /// <param name="path">The path, as the definition writes it.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("/repo/src/b.cs", "is rooted, where a citation names its file by its path from the tree's root; write that path")]
    [InlineData(@"C:\repo\src\b.cs", "is rooted, where a citation names its file by its path from the tree's root; write that path")]
    [InlineData("src/../src/b/c.cs", "holds a '..' segment, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'")]
    [InlineData("src/x/../b/c.cs", "holds a '..' segment, which the file system reads past and a comparison of paths never does; write 'src/b/c.cs'")]
    [InlineData("../b/c.cs", "climbs out of the tree, where no citation names a file; name a file inside it")]
    [InlineData("./", "names no file of the tree; name the file whose citations the check is held to")]
    [InlineData(".", "names no file of the tree; name the file whose citations the check is held to")]
    public void AnAnchorChecksPathWrittenRootedClimbingOrNamingNothing_IsRefused_NamingTheSpellingToWriteWhereThereIsOne(string path, string why)
    {
        var problems = Problems(
            $"""
            name: default
            steps:
              - name: written
                type: anchor-citations
                paths: [src/b/a.cs, '{path}']
            """);

        Assert.Equal([$"step 'written' names '{path}' in paths, which {why}"], problems);
    }

    /// <summary>
    /// A <c>class-closure</c> step reads its classes and its record where it starts, as expressions the engine resolves,
    /// and the thresholds of its homes' touches are whole numbers from one up - a home touched by no other hand needs no
    /// audit, and a hotspot of one touch is every home.
    /// </summary>
    [Fact]
    public void AClassClosureStep_TakesItsClassesAndRecordAsExpressions_AndItsThresholdsFromOne()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: item-agent
                type: create-agent
                agent: implementer
              - name: closing
                type: class-closure
                in: item-agent
                dependsOn: [item-agent]
                classes: 'plan.latest.classes'
                record: 'implement.latest.closure'
                touches: 0
                hotspot: -1
            """);

        string[] expected =
        [
            "'closing.classes' reads 'plan.latest.classes', which no step before 'closing', no input and no param provides",
            "'closing.record' reads 'implement.latest.closure', which no step before 'closing', no input and no param provides",
            "step 'closing': touches is 0, and so not one or more",
            "step 'closing': hotspot is -1, and so not one or more",
        ];

        Assert.Equal(
            [.. expected.Order(StringComparer.Ordinal)],
            [.. problems.Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// A shard-form step works in an agent it waits for, and takes its leg, its count and its form as expressions: each has
    /// to read what a step before it, an input or a param gives.
    /// </summary>
    [Fact]
    public void AShardFormStep_WaitsForItsAgent_AndTakesItsKeysAsExpressions()
    {
        string[] expected =
        [
            "step 'keep' works in the agent 'made' makes, and does not wait for it: name 'made', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made",
            "'keep.leg' reads 'absent.leg', which no step before 'keep', no input and no param provides",
            "'keep.shards' reads 'absent.shards', which no step before 'keep', no input and no param provides",
            "'keep.form' reads 'absent.form', which no step before 'keep', no input and no param provides",
        ];

        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            Problems(
                """
                name: default
                steps:
                  - name: made
                    type: create-agent
                    agent: implementer
                  - name: keep
                    type: shard-form
                    in: made
                    leg: 'absent.leg'
                    shards: 'absent.shards'
                    form: 'absent.form'
                  - name: known
                    type: shard-form
                    in: made
                    dependsOn: [made]
                    leg: "'linux'"
                    shards: '4'
                    form: 'null'
                """).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The keys of the closure's machine steps are refused where they cannot be read: a sweep's base written empty, as
    /// every empty template is, and 'item' where no forEach holds the step - an item's own commit is the commit of the
    /// item the step is one of, and inside a forEach it is taken; an arms expression of a sweep or of a class-closure
    /// check written broken; and a route's findings, classes and record written broken, reading a name nothing
    /// provides, or empty. One that leaves a key out is refused as the file is read (WorkflowFileParserTests).
    /// </summary>
    [Fact]
    public void TheClosuresMachineSteps_RefuseKeysThatCannotBeRead_AndAnItemBaseOutsideAForEach()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: check
                type: validate-plan
                items: 'plan.items'
              - name: item-agent
                type: create-agent
                agent: implementer
              - name: blank-base
                type: check-mutations
                base: ' '
              - name: stray-item
                type: check-mutations
                base: item
              - name: broken-arms
                type: check-mutations
                arms: 'check.items &&'
              - name: closing
                type: class-closure
                in: item-agent
                dependsOn: [item-agent, check]
                classes: 'check.items'
                record: 'check.items'
                arms: '(check.items'
              - name: route
                type: route-findings
                in: item-agent
                dependsOn: [item-agent, check]
                findings: 'check.items ||'
                classes: 'review.findings'
                record: ''
              - name: items
                forEach: 'check.items'
                steps:
                  - name: own
                    type: check-mutations
                    base: item
            """);

        string[] expected =
        [
            "'blank-base.base' is empty; a template is the text a step hands on, and an empty one hands on nothing",
            "step 'stray-item': base is 'item', the newest commit the run's ledger gives the work item the step is one of, and no group holding 'stray-item' runs a forEach; sweep a commit a template names, or move the step into the forEach whose items it sweeps",
            "'broken-arms.arms' is not written whole: the expression ends at column 15 where a value was to be read, and nothing past there would be checked",
            "'closing.arms' is not written whole: 1 parenthesis is opened and never closed, and nothing it reads past there would be checked",
            "'route.findings' is not written whole: the expression ends at column 15 where a value was to be read, and nothing past there would be checked",
            "'route.classes' reads 'review.findings', which no step before 'route', no input and no param provides",
            "'route.record' is empty; an expression is read for what it says, and an empty one says nothing",
        ];

        Assert.Equal(
            [.. expected.Order(StringComparer.Ordinal)],
            [.. problems.Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// A handler's keys are whole: it is raised by another step, by codes from 1 to 255 given once each and never beside
    /// a success, waits for nothing but its source, is never always, and is visited from 1 to 20 times; only a handler
    /// says then or maxVisits, and its then goes to a step it sees - outward too - never to itself. A group is held to
    /// the same bounds as a typed step.
    /// </summary>
    [Fact]
    public void AHandlersKeys_AreWhole_AndAGroupIsHeldToTheSameBounds()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: gate
                type: test
              - name: stage
                retries: -1
                maxVisits: 2
                steps:
                  - name: build
                    type: build
                  - name: self
                    type: orient
                    on:
                      step: self
                      outcome: failure
                  - name: codes
                    type: orient
                    on:
                      step: build
                      outcome: failure
                      codes: [300, 20, 20]
                    maxVisits: 21
                  - name: succeeded
                    type: orient
                    dependsOn: [build]
                    always: true
                    on:
                      step: build
                      outcome: success
                      codes: [1]
                    then: succeeded
                  - name: outward
                    type: orient
                    on:
                      step: build
                      outcome: failure
                    then: gate
            """);

        Assert.Equal(
            [
                "group 'stage': retries must be from 1 to 20, found -1",
                "group 'stage' says maxVisits without on; it bounds how often a handler is raised, and the schedule starts a step once",
                "step 'stage.self' is raised by its own ending, and so calls itself; a step never does - one that is to run again after it failed says retries",
                "step 'stage.codes' is raised by the codes 300, 20, 20, and an exit code is from 1 to 255",
                "step 'stage.codes' is raised by the code 20 more than once",
                "step 'stage.codes': maxVisits must be from 1 to 20, found 21",
                "step 'stage.succeeded' is raised by a success with codes; a step that ended done ended with 0, and codes are a failure's",
                "step 'stage.succeeded' is raised by 'build' and also depends on 'build': a handler waits for its source's ending and for nothing else",
                "step 'stage.succeeded' is raised by 'build' and is always; an always step is started by the end of the session, never by a step",
                "step 'stage.succeeded' sends the run back to itself, and so calls itself; a step never does - one that is to run again after it failed says retries",
            ],
            problems);
    }

    /// <summary>
    /// A run's priority is any whole number from 1: it multiplies the run's share of the machine's dispatch queue, and
    /// nothing sets a ceiling on it, so only one below 1 is refused.
    /// </summary>
    [Fact]
    public void ARunsPriority_IsAnyWholeNumberFromOne()
    {
        static IReadOnlyList<string> Given(string priority) => Problems(
            $"""
            name: default
            priority: {priority}
            steps:
              - name: orient
                type: orient
            """);

        Assert.Empty(Given("1000"));
        Assert.Empty(Given("1"));
        Assert.Equal(["priority must be from 1 to 2,147,483,647, found 0"], Given("0"));
    }

    /// <summary>
    /// The workflow's own bounds and its loops' are the ranges the help gives; a loop past its rounds with no bound but
    /// the budget needs a budget; a tier and a model are never named together; asking is bounded; a plan update may be
    /// given no iteration at all.
    /// </summary>
    [Fact]
    public void TheBoundsOfAWorkflow_AreTheRangesItsKeysTake()
    {
        var problems = Problems(
            """
            name: default
            maxReasoningAgents: 40
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              retries: 0
              backoffSeconds: 1000
            maxRetries: 21
            backoffSeconds: 901
            maxInstances: 7
            handoffSeconds: 5
            budget:
              usd: 1
              reservePercent: 60
            inputs:
              - name: request
            steps:
              - name: orient
                type: orient
              - name: loop
                repeat:
                  until: 'think.ok'
                  maxIterations: 30
                steps:
                  - name: think
                    type: reason
                    agent: thinker
                    tier: best
                    model: some-model
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                    ask: true
                    askRounds: 6
                    backoffSeconds: 0
            amend:
              input: request
              step: loop.think
              scope: 'think.scope'
              whenAddScope: loop.think
              whenChangeScope: loop.think
              whenRemoveScope: loop.think
              maxAddedIterations: 0
            """);

        Assert.Equal(
            [
                "maxReasoningAgents must be from 1 to 32, found 40",
                "maxRetries must be from 1 to 20, found 21",
                "backoffSeconds must be from 1 to 900, found 901",
                "maxInstances must be from 100 to 100,000, found 7",
                "handoffSeconds must be from 30 to 900, found 5",
                "budget.reservePercent must be from 1 to 50, found 60",
                "advisor.retries must be from 1 to 20, found 0",
                "advisor.backoffSeconds must be from 1 to 900, found 1000",
                "group 'loop': repeat.maxIterations must be from 1 to 20, found 30",
                "step 'loop.think': askRounds must be from 1 to 5, found 6",
                "step 'loop.think': backoffSeconds must be from 1 to 900, found 0",
                "step 'loop.think' names a model and a tier: the model would be used and the tier never read",
                "amend.whenAddScope names 'loop.think', which is declared directly in no forEach group: a work item is built by a step of the group that runs once for each, the work-item group",
            ],
            problems);

        // The counts of what runs at once, the reporter's tries, every wait of the checks and every step's time limit, a loop's
        // rounds, and how long an answer can be changed for.
        Assert.Equal(
            [
                "maxParallelProcesses is 0, and so not one or more",
                "maxOpenAgents is 0, and so not one or more",
                "reporter.retries must be from 1 to 20, found 21",
                "reporter.backoffSeconds must be from 1 to 900, found 0",
                "step 'replan': timeoutMinutes must be from 1 to 1,440, found 1441",
                "step 'ci': timeoutMinutes must be from 1 to 1,440, found 1441",
                "step 'ci': limit is 0, and so not one or more",
                "step 'checks': timeoutMinutes must be from 1 to 1,440, found 0",
                "step 'checks': appearSeconds must be from 30 to 3,600, found 29",
                "step 'checks': waitMinutes must be from 1 to 720, found 721",
                "step 'checks': pollSeconds must be from 10 to 600, found 601",
                "step 'commit': timeoutMinutes must be from 1 to 1,440, found 0",
                "step 'push': timeoutMinutes must be from 1 to 1,440, found 1441",
                "step 'pr': timeoutMinutes must be from 1 to 1,440, found 0",
                "group 'rounds': repeat.rounds must be from 1 to 20, found 21",
                "group 'rounds': repeat.blockersLimitRounds must be from 1 to 20, found 0",
                "amend.changedAnswerMinutes must be from 1 to 60, found 61",
                "amend.maxAddedIterations must be from 0 to 10, found 11",
                "amend.whenAddScope names 'replan', which is declared directly in no forEach group: a work item is built by a step of the group that runs once for each, the work-item group",
            ],
            Problems(
                """
                name: default
                maxParallelProcesses: 0
                maxOpenAgents: 0
                reporter:
                  agent: reporter
                  statusPrompt: prompts/status.md
                  askPrompt: prompts/ask.md
                  retries: 21
                  backoffSeconds: 0
                steps:
                  - name: replan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                    timeoutMinutes: 1441
                  - name: ci
                    type: ci-read
                    limit: 0
                    timeoutMinutes: 1441
                  - name: checks
                    type: ci-wait
                    appearSeconds: 29
                    waitMinutes: 721
                    pollSeconds: 601
                    timeoutMinutes: 0
                  - name: commit
                    type: commit
                    message: 'work'
                    timeoutMinutes: 0
                  - name: push
                    type: push
                    timeoutMinutes: 1441
                  - name: pr
                    type: pull-request
                    title: 'pr'
                    body: prompts/body.md
                    timeoutMinutes: 0
                  - name: rounds
                    repeat:
                      until: 'inner.hasLegs'
                      rounds: 21
                      blocking: 'inner.hasLegs'
                      blockersLimitRounds: 0
                    steps:
                      - name: inner
                        type: orient
                amend:
                  changedAnswerMinutes: 61
                  maxAddedIterations: 11
                  step: replan
                  scope: 'replan.scope'
                  whenAddScope: replan
                  whenChangeScope: replan
                  whenRemoveScope: replan
                """));

        var unbounded =
            """
            name: default
            steps:
              - name: loop
                repeat:
                  until: 'review.hasLegs'
                  rounds: 3
                  blocking: 'review.hasLegs'
                  blockersLimitRounds: false
                steps:
                  - name: review
                    type: orient
            """;

        Assert.Equal(["group 'loop': repeat.blockersLimitRounds is false and the workflow has no budget: nothing would bound the loop"], Problems(unbounded));
        Assert.Empty(Problems(unbounded.Replace("steps:\n  - name: loop", "budget:\n  usd: 5\nsteps:\n  - name: loop", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Only a reason step's work has a latest output, or assumptions: of any other step, by its name or its path from
    /// the root, either is refused.
    /// </summary>
    [Fact]
    public void OnlyAReasonStepsWork_HasALatestOutputOrAssumptions()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: group
                steps:
                  - name: a
                    type: orient
                  - name: b
                    type: orient
                    when: 'a.ok && !a.latest.blocked'
              - name: think
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: c
                type: orient
                when: '!empty(think.latest.blocked) && empty(think.assumptions) && empty(group.a.assumptions)'
            """);

        Assert.Equal(
            [
                "'group.b.when' reads 'a.latest.blocked', and 'group.a' is a orient step: only a reason step's work has a latest output",
                "'c.when' reads 'group.a.assumptions', and 'group.a' is a orient step: only a reason step's work has assumptions",
            ],
            problems);
    }

    /// <summary>
    /// What a reason step's agent assumed is a list of the envelope's assumptions, each its about, what it assumed and
    /// why: a member of one is read, and a member none holds is refused.
    /// </summary>
    [Fact]
    public void WhatAReasonStepAssumed_IsTypedAsTheEnvelopesAssumptions()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: think
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: c
                type: orient
                when: 'any(think.assumptions, it.about == ''cache'' || it.assumed == it.why) && any(think.assumptions, it.nope == ''x'')'
            """);

        Assert.Equal(["'c.when' reads 'it.nope', and each item of 'think.assumptions' has no property 'nope'"], problems);
    }

    /// <summary>
    /// A name is looked up from the inside out, so an inner step never takes a name it can see from outside by bare name
    /// - a step beside a group around it, declared before or after, or that group itself; and the recovery's steps,
    /// which see the flow's top level by bare name, take none of its names. Steps of the same name in two groups neither
    /// of which holds the other see nothing of each other, and are each read by their own group's path.
    /// </summary>
    [Fact]
    public void AnInnerStep_NeverTakesANameItCanSeeFromOutside()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: orient
                type: orient
                onFailure: recover
              - name: outer
                steps:
                  - name: orient
                    type: orient
                  - name: outer
                    type: orient
                  - name: later
                    type: orient
              - name: later
                type: orient
              - name: kept
                steps:
                  - name: balance
                    type: orient
              - name: other
                steps:
                  - name: balance
                    type: orient
                  - name: checks
                    steps:
                      - name: kept
                        type: orient
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: orient
                  type: orient
                - name: balance
                  type: orient
            """);

        Assert.Equal(
            [
                "step 'outer.orient' has the name of step 'orient', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place",
                "step 'outer.outer' has the name of step 'outer', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place",
                "step 'outer.later' has the name of step 'later', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place",
                "step 'other.checks.kept' has the name of step 'kept', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place",
                "step 'recover.orient' has the name of step 'orient', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place",
            ],
            problems);
    }

    /// <summary>
    /// No step is named for a word a definition reads for its own - a root a read starts with, a fact of the engine's
    /// read after a step's name, or a literal - and the list is the one the names and scopes of the plan give, with
    /// param, which the code reads as a root. A read starting with a run fact reads the run; one starting with a fact of
    /// the engine's names no step, and is refused.
    /// </summary>
    [Fact]
    public void AStep_IsNamedNoWordADefinitionReadsForItsOwn()
    {
        string[] reserved =
        [
            "run", "carried", "previous", "source", "item", "it", "index", "iteration", "visit", "input", "recover", "skill",
            "recommendations", "text", "update", "piece", "status", "true", "false", "null", "empty", "any", "union",
            "outcome", "code", "error", "question", "latest", "assumptions",
            "worktree", "work", "plans", "rows", "orchestrator", "agent", "step", "os",
            "param", "issue",
        ];

        Assert.Equal(reserved.Order(StringComparer.Ordinal), WorkflowExpressions.ReservedNames.Order(StringComparer.Ordinal));
        Assert.All(WorkflowExpressions.ReservedRoots, root => Assert.Contains(root, WorkflowExpressions.ReservedNames));

        var problems = Problems(
            """
            name: default
            steps:
              - name: work
                type: orient
              - name: 'true'
                type: orient
              - name: param
                type: orient
              - name: stage
                steps:
                  - name: code
                    type: orient
              - name: commit
                type: commit
                message: '{os} {worktree} {latest.items}'
            """);

        Assert.Equal(
            [
                "step 'work' is named 'work', a word a definition reads for its own; a read could not tell the step from the word",
                "step 'true' is named 'true', a word a definition reads for its own; a read could not tell the step from the word",
                "step 'param' is named 'param', a word a definition reads for its own; a read could not tell the step from the word",
                "step 'stage.code' is named 'code', a word a definition reads for its own; a read could not tell the step from the word",
                "'commit.message' reads 'latest.items', which no step before 'commit', no input and no param provides",
            ],
            problems);
    }

    /// <summary>
    /// A refresh or a rebase works on one agent (of) or on every live one but the agent others names, never both and
    /// never neither, and each names a create-agent step; a deletion that discards folds nothing, so it says nothing of
    /// what a fold may carry; a step that only reads writes nothing.
    /// </summary>
    [Fact]
    public void TheFoldFamily_NamesTheAgentsItWorksOn_AndADiscardFoldsNothing()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: make
                type: create-agent
                agent: implementer
              - name: both
                type: refresh
                of: make
                dependsOn: [make]
                others: make
              - name: neither
                type: rebase
              - name: wrong
                type: refresh
                others: neither
              - name: dropped
                type: delete-agent
                of: make
                dependsOn: [make]
                discardUncommitted: true
                within: [src/**]
              - name: reads
                type: reason
                agent: reader
                prompt: prompts/read.md
                outputs: schemas/read.json
                writes: [src/**]
              - name: lost
                type: fold
                of: nowhere
              - name: weighs-both
                type: refresh
                of: make
                dependsOn: [make]
                paths: [src/a.c]
                all: true
            """);

        Assert.Equal(
            [
                "step 'both' names 'of' and 'others'; it works on one agent, or on every other one, and never both",
                "step 'neither' names neither 'of' nor 'others'; it works on one agent, or on every live one but the agent 'others' names",
                "step 'wrong' names 'neither' as its others, which is a rebase step; an agent is made by a create-agent step",
                "step 'dropped' discards what is not committed and says what its fold may carry; a deletion that discards folds nothing, so allow and within would be read by nothing",
                "step 'reads' names writes and only reads; a step that writes says access: write and names the create-agent step it works in",
                "step 'lost' names 'nowhere' as its of, which is no step an enclosing group declares",
                "step 'weighs-both' takes refresh: all weighs every path the main tree moved, so it takes no path beside it: give the paths, or all",
            ],
            problems);
    }

    /// <summary>
    /// The recovery's source is the of of a refresh or a rebase of the recovery's own alone - the agent of each step the
    /// visit sends the run back to - which waits for no create-agent step: a fold names it nowhere, for it works on the
    /// one agent a create-agent step made, and a refresh outside the recovery has no visit to read it from.
    /// </summary>
    [Fact]
    public void TheRecoverysSource_IsTheOfOfARefreshOrARebaseOfTheRecoveryAlone()
    {
        var problems = Problems(
            """
            name: default
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: take-in
                  type: refresh
                  of: source
                  all: true
                - name: move
                  type: rebase
                  of: source
                - name: carry
                  type: fold
                  of: source
            steps:
              - name: early
                type: refresh
                of: source
                all: true
                onFailure: recover
            """);

        Assert.Equal(
            [
                "step 'early' names 'source' as its of, and is no step of the recovery: 'source' is the agent of each step a visit of the recovery sends the run back to",
                "step 'recover.carry' names 'source' as its of, which only a refresh or a rebase of the recovery may: it works on the agent of each step the visit sends the run back to, and a fold works on one agent a create-agent step made",
            ],
            problems);
    }

    /// <summary>
    /// A refresh or a rebase of the recovery's source is raised by each step a visit sends back, at that moment, never
    /// scheduled: it waits for nothing, nothing waits for it, and it takes no when - every step sent back takes in.
    /// </summary>
    [Fact]
    public void ATakeInOfTheRecoverysSource_IsRaised_SoItWaitsForNothing_AndNothingWaitsForIt()
    {
        var problems = Problems(
            """
            name: default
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
                  dependsOn: [mend]
                  when: "!empty(source.title)"
                - name: after
                  type: orient
                  dependsOn: [take-in]
            steps:
              - name: look
                type: orient
                onFailure: recover
            """);

        Assert.Equal(
            [
                "step 'recover.take-in' names 'source' as its of and also depends on 'mend'; it is raised by each step a visit of the recovery sends back, once that visit has ended, and waits for nothing else",
                "step 'recover.take-in' names 'source' as its of, and 'recover.after' depends on it; it is raised by each step a visit of the recovery sends back, never scheduled, so nothing waits for it",
                "step 'recover.take-in' names 'source' as its of and says when; every step a visit of the recovery sends back to an agent's tree takes in what the main tree holds",
            ],
            problems);
    }

    /// <summary>
    /// The group a redirect leaves is the one around the handler declared beside where it sends the run, however deep the
    /// handler stands and whichever handler asked first: the same name read from a group around it found already - among
    /// that group's own members, or further out - names the same group for every step under it.
    /// </summary>
    [Fact]
    public void AHandlerAnyDepth_SendingTheRunToAStepThatWaitsForItsGroup_IsRefused()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: stage
                steps:
                  - name: make
                    type: orient
                  - name: first
                    type: orient
                    on:
                      step: make
                      outcome: failure
                    then: build
                  - name: inner
                    steps:
                      - name: deep
                        type: orient
                      - name: other
                        type: orient
                      - name: second
                        type: orient
                        on:
                          step: deep
                          outcome: failure
                        then: build
                      - name: third
                        type: orient
                        on:
                          step: other
                          outcome: failure
                        then: waiter
                  - name: check
                    type: orient
                  - name: fourth
                    type: orient
                    on:
                      step: check
                      outcome: failure
                    then: waiter
                  - name: build
                    type: orient
                    dependsOn: [inner]
              - name: waiter
                type: orient
                dependsOn: [stage]
            """);

        Assert.Equal(
            [
                "step 'stage.inner.second' sends the run to 'build', which depends on 'inner', the group the handler is in: it waits for that group, and would start no sooner",
                "step 'stage.inner.third' sends the run to 'waiter', which depends on 'stage', the group the handler is in: it waits for that group, and would start no sooner",
                "step 'stage.fourth' sends the run to 'waiter', which depends on 'stage', the group the handler is in: it waits for that group, and would start no sooner",
            ],
            problems);
    }

    /// <summary>
    /// An always step runs at the session's end: no handler is raised by its ending, and no redirect goes to it. A
    /// handler is raised by its own sibling's ending, sends the run nowhere from inside an always group - which runs once
    /// and is never gone back over - and never to a step that waits for the group the handler is in, which would start no
    /// sooner.
    /// </summary>
    [Fact]
    public void AnAlwaysStep_RaisesNoHandler_AndIsNeverRedirectedTo()
    {
        var problems = Problems(
            """
            name: default
            steps:
              - name: gate
                type: test
              - name: report
                type: orient
                always: true
              - name: on-report
                type: orient
                on:
                  step: report
                  outcome: end
              - name: stage
                steps:
                  - name: build
                    type: build
                  - name: stranger
                    type: orient
                    on:
                      step: gate
                      outcome: failure
                  - name: to-report
                    type: orient
                    on:
                      step: build
                      outcome: failure
                    then: report
                  - name: to-waiter
                    type: orient
                    on:
                      step: build
                      outcome: failure
                      codes: [2]
                    then: waiter
              - name: waiter
                type: orient
                dependsOn: [stage]
              - name: closing
                always: true
                steps:
                  - name: check
                    type: test
                  - name: mend
                    type: orient
                    on:
                      step: check
                      outcome: failure
                    then: check
            """);

        Assert.Equal(
            [
                "step 'on-report' is raised by 'report', an always step; an always step runs at the session's end, when nothing is left to handle its ending",
                "step 'stage.stranger' is raised by 'gate', which is no step declared beside it; a handler is raised by its own siblings",
                "step 'stage.to-report' sends the run to 'report', an always step, which runs once at the session's end and is never gone back to",
                "step 'stage.to-waiter' sends the run to 'waiter', which depends on 'stage', the group the handler is in: it waits for that group, and would start no sooner",
                "step 'closing.mend' sends the run to 'check' from inside the always group 'closing'; an always group runs once, at the session's end, and is never gone back over",
                "steps 'stage.to-report' and 'stage.to-waiter' are both raised when 'build' fails with 2, and both name a then: the run can go to one step",
            ],
            problems);
    }

    /// <summary>
    /// A pause offers each answer once - and at least one, whether its options are left out or given empty; a pre-answer
    /// gives one of them, with a text exactly where that option needs one, reads an input or quotes words from one, and a
    /// quote is looked for in a declared text input, the words a person gave.
    /// </summary>
    [Fact]
    public void APreAnswer_IsWhatThePersonGaveWithTheRun_WithATextExactlyWhereItsOptionNeedsOne()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: request
              - name: plan
                kind: file
            steps:
              - name: approval
                type: pause
                question: approve?
                options: [approve, revise, approve]
                text: [revise]
                preAnswer:
                  - when: "input.request == 'go'"
                    answer: revise
                  - when: "input.request == 'go'"
                    answer: approve
                    text: 'as it is'
                  - when: 'true'
                    answer: approve
                  - when: "input.request != ''"
                    answer: maybe
                  - when: 'true'
                    answer: approve
                    quote:
                      text: "'approved'"
                      input: plan
                  - when: 'true'
                    answer: approve
                    quote:
                      text: "'approved'"
                      input: missing
                  - when: "input.request == 'change'"
                    answer: revise
                    text: 'smaller'
              - name: empty-offer
                type: pause
                question: now?
                options: []
            """);

        Assert.Equal(
            [
                "step 'approval' offers one option more than once",
                "step 'approval' is answered beforehand with 'revise' and no text; 'revise' needs a text with it, and the answer would carry none",
                "step 'approval' is answered beforehand with 'approve' and a text; 'approve' takes no text, and this one would be read by nothing",
                "step 'approval' is answered beforehand by an entry that reads no input and quotes none: a pre-answer is what the person gave with the run, and an answer the configuration gives whatever was typed is written under answers",
                "step 'approval' is answered beforehand with 'maybe', which is not one of the options it offers",
                "step 'approval' quotes the input 'plan', a file input; a quote is looked for in the words a person gave, which a text input holds",
                "step 'approval' quotes the input 'missing', which the workflow does not declare",
                "step 'empty-offer' offers no options; a question with nothing to answer leaves a person typing into a run that reads nothing",
            ],
            problems);
    }

    /// <summary>
    /// What the workflow declares is named as everything reads it, and each declaration holds: an input lists each of its
    /// options once, a param a default supplies is never also required, and an output is named as an input is.
    /// </summary>
    [Fact]
    public void TheWorkflowsDeclarations_AreNamedAsReadAndEachHolds()
    {
        var problems = Problems(
            """
            name: default
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
            inputs:
              - name: request
                options: [yes, 'no', yes]
              - name: step
              - name: Upper
            params:
              - name: rounds
                default: '3'
                required: true
              - name: os
            outputs:
              - name: Title
                from: 'orient.branch'
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(
            [
                "input 'request' lists 'yes' among its options more than once; an option is one value a run may be started with, and a second says nothing the first did not",
                "the input 'step' is named with a word a definition reads for its own; name it another way",
                "the input 'Upper' is not a word with a lower-case letter first: letters, digits and dashes within",
                "param 'rounds' is required and declares a default: a default always supplies the value, so required would never refuse. Give the default, or require the value.",
                "the param 'os' is named with a word a definition reads for its own; name it another way",
                "the output 'Title' is not a word with a lower-case letter first: letters, digits and dashes within",
            ],
            problems);
    }

    /// <summary>
    /// Two inputs whose names differ by case alone are refused, each group named whole, on every system alike - a run keeps
    /// a file input's copy in a directory named for the input, and a file system that folds case holds one for both - while
    /// names apart in more than case, and a param or an output named as an input is, are not.
    /// </summary>
    [Fact]
    public void InputsWhoseNamesDifferByCaseAlone_AreRefused_EachGroupNamedWhole()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: plan
                kind: file
              - name: pLan
                kind: file
              - name: spec
              - name: sPec
              - name: spEC
              - name: draft
            params:
              - name: spec
            outputs:
              - name: plan
                from: 'orient.branch'
            steps:
              - name: orient
                type: orient
            """);

        Assert.Equal(
            [
                "the inputs 'plan' and 'pLan' differ by case alone, and a run keeps a file input's copy in a directory named for the input, which a file system that folds case - Windows', macOS's - holds once for both; name them apart",
                "the inputs 'spec', 'sPec' and 'spEC' differ by case alone, and a run keeps a file input's copy in a directory named for the input, which a file system that folds case - Windows', macOS's - holds once for all; name them apart",
            ],
            problems);
    }

    /// <summary>
    /// A budget counts at least one amount, and every amount it gives is above zero - a zero beside another amount would
    /// pause the run before it began as surely as a zero alone.
    /// </summary>
    [Fact]
    public void ABudget_CountsSomething_AndEveryAmountItGivesIsAboveZero()
    {
        Assert.Equal(
            [
                "budget.usd must be above zero, found 0",
                "budget.minutes must be above zero, found -5",
            ],
            Problems(
                """
                name: default
                budget:
                  usd: 0
                  tokens: 1000
                  minutes: -5
                steps:
                  - name: orient
                    type: orient
                """));

        Assert.Equal(
            ["budget.tokens must be above zero, found -1"],
            Problems(
                """
                name: default
                budget:
                  tokens: -1
                steps:
                  - name: orient
                    type: orient
                """));

        Assert.Equal(
            ["budget holds no usd, tokens or minutes; a budget with nothing to count is no budget. Give at least one, or take the section out to have none."],
            Problems(
                """
                name: default
                budget:
                  reservePercent: 20
                steps:
                  - name: orient
                    type: orient
                """));
    }

    /// <summary>
    /// A budget in dollars past the largest number a cost is counted in is refused at its key, as the workflow is checked:
    /// it would hold an agent to a share no cost can be counted against, and its bound would be cast past a decimal's range
    /// as the agent starts. One within it is taken. Red where only an amount at or below zero is refused
    /// (WorkflowValidator's budget rules, AgentPrices.PastCountingProblem).
    /// </summary>
    [Fact]
    public void ABudgetInDollars_PastTheLargestNumberACostIsCountedIn_IsRefusedAtItsKey()
    {
        Assert.Equal(
            ["budget.usd is past the largest number a cost is counted in (about 7.9e28), found 1E+30; give a budget a cost can be counted against"],
            Problems(
                """
                name: default
                budget:
                  usd: 1e30
                steps:
                  - name: orient
                    type: orient
                """));

        Assert.Empty(Problems(
            """
            name: default
            budget:
              usd: 7.9e28
            steps:
              - name: orient
                type: orient
            """));
    }

    /// <summary>
    /// A budget in dollars below zero, however far, is refused once, as one at or below zero is - never also as past the
    /// largest number a cost is counted in, which is a bound above zero: -1e30 lies past a decimal's range below it, and is
    /// no amount too large. Red where the range is weighed of an amount at or below zero
    /// (AgentPrices.PastCountingProblem).
    /// </summary>
    [Fact]
    public void ABudgetInDollarsFarBelowZero_IsRefusedAsBelowZeroAlone()
    {
        Assert.Equal(
            ["budget.usd must be above zero, found -1E+30"],
            Problems(
                """
                name: default
                budget:
                  usd: -1e30
                steps:
                  - name: orient
                    type: orient
                """));
    }

    /// <summary>
    /// A read of the run's own names says which one it reads - an input, a param, a member of the previous iteration
    /// that its loop holds - 'it' is read only inside an any(...) test, a skill only in a prompt, and a template hands on
    /// something. What a placeholder says after '|' is how its value is written, and is never read as a name.
    /// </summary>
    [Fact]
    public void AReadOfTheRunsOwnNames_SaysWhichOneItReads()
    {
        var problems = Problems(
            """
            name: default
            inputs:
              - name: request
            params:
              - name: rounds
            steps:
              - name: loop
                repeat:
                  until: 'inner.hasLegs'
                  maxIterations: 2
                steps:
                  - name: inner
                    type: orient
                  - name: reads
                    type: orient
                    when: 'empty(input) || empty(param) || previous.ghost.ok || it.severity || skill.notes'
              - name: said
                type: pull-request
                dependsOn: [loop]
                title: ''
                body: prompts/body.md
              - name: commit
                type: commit
                dependsOn: [said]
                message: '{plann.title} {loop.inner.branch}'
            """);

        Assert.Equal(
            [
                "'loop.reads.when' reads 'input', which names no input; read 'input.<name>'",
                "'loop.reads.when' reads 'param', which names no param; read 'param.<name>'",
                "'loop.reads.when' reads 'previous.ghost.ok', and 'ghost' is no step of the group 'loop' repeats",
                "'loop.reads.when' reads 'it.severity', whose 'it' names the member an any(...) test reads, and this read is in none",
                "'loop.reads.when' names a skill, and a skill's text is a prompt's alone; the step's own keys read the run's names, never a skill",
                "'said.title' is empty; a template is the text a step hands on, and an empty one hands on nothing",
                "'commit.message' reads 'plann.title', which no step before 'commit', no input and no param provides",
            ],
            problems);

        // Parentheses left open are counted, as one is.
        Assert.Equal(
            ["'opened.when' is not written whole: 2 parentheses are opened and never closed, and nothing it reads past there would be checked"],
            Problems(
                """
                name: default
                steps:
                  - name: orient
                    type: orient
                  - name: opened
                    type: orient
                    when: '((orient.ok'
                """));
    }

    /// <summary>
    /// A loop in a cycle of the groups beside it, refused for that, is still held to the order of its own steps, as 0.7.2
    /// held it: that the loop waits for a step that waits for the loop orders none of them. Red where whether two of its
    /// steps wait for one another is read through the groups around them (WorkflowValidator.WaitsFor).
    /// </summary>
    [Fact]
    public void ALoopInACycleOfGroups_IsStillHeldToTheOrderOfItsOwnSteps()
        => Assert.Equal(
            [
                "the workflow has a dependency cycle: loop -> beside -> loop",
                "group 'loop' decides after 'decide', and its step 'other' neither waits for it nor is waited for by it: the loop may end where 'decide' ends while 'other' still runs beside it - make 'decide' wait for it, or make it wait for 'decide'",
            ],
            Problems("""
                name: flow
                steps:
                  - name: loop
                    on:
                      step: beside
                      outcome: failure
                    repeat:
                      until: "decide.outcome == 'done'"
                      maxIterations: 3
                      decideAfter: decide
                    steps:
                      - name: decide
                        type: orient
                      - name: other
                        type: orient
                  - name: beside
                    type: orient
                    dependsOn: [loop]
                """));

    /// <summary>
    /// V15: the first cycle the walk closes is said whole - each node a step's path - and a handler waits for its
    /// source: a source that depends on its own handler, as a step may, would wait for an ending that waits for it.
    /// The recovery's own steps are walked too.
    /// </summary>
    [Fact]
    public void ADependencyCycle_IsSaidWhole()
    {
        Assert.Equal(
            ["the workflow has a dependency cycle: fix -> build -> fix"],
            Problems("""
                name: flow
                steps:
                  - name: fix
                    type: orient
                    on:
                      step: build
                      outcome: failure
                  - name: build
                    type: build
                    dependsOn: [fix]
                """));

        Assert.Equal(
            ["the workflow has a dependency cycle: recover.fix -> recover.build -> recover.fix"],
            Problems("""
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
                      type: build
                      dependsOn: [fix]
                """));
    }

    /// <summary>
    /// A handler's source is a sibling and nothing else: one named from inside a group that waits for it is refused as
    /// no sibling, and draws no cycle - the group waits for the step, and the handler would wait for it too.
    /// </summary>
    [Fact]
    public void AHandlersSourceOutsideItsGroup_IsNoSibling_AndNoCycle()
    {
        Assert.Equal(
            ["step 'gate.h' is raised by 's', which is no step declared beside it; a handler is raised by its own siblings"],
            Problems("""
                name: flow
                steps:
                  - name: s
                    type: orient
                  - name: gate
                    dependsOn: [s]
                    steps:
                      - name: h
                        type: orient
                        on:
                          step: s
                          outcome: failure
                """));
    }

    /// <summary>
    /// Every name a read starts with is looked up from where the reader is (<c>FlowScope</c>): a sibling block's member
    /// by the block's bare name from inside a group, a recovery step's sibling from inside the recovery, a repeat's own
    /// members from within its loop, and a member nested deeper in it, in the iteration before, by its path from the
    /// repeat's members. Nothing else is: a member of a group from outside it by bare name, a member nested deeper than
    /// a loop's own - now, or in the iteration before by bare name, which the refusal says the path of - a group's
    /// member in the group's when, by bare name or by path, read before any member ran, the iteration before in a
    /// repeat group's own when, read before its first, the group around the reader, which has not ended while the
    /// reader runs, and a forEach's member from outside it, which would be one of many.
    /// </summary>
    [Fact]
    public void EveryRead_IsLookedUpFromWhereTheReaderIs()
    {
        Assert.Empty(Problems("""
            name: flow
            steps:
              - name: plan
                type: orient
                onFailure: recover
              - name: outer
                steps:
                  - name: review
                    steps:
                      - name: correctness
                        type: orient
                  - name: after
                    type: orient
                    dependsOn: [review]
                    when: review.correctness.hasLegs
              - name: rounds
                repeat:
                  until: 'audit.hasLegs && outer.review.correctness.hasLegs && previous.check.soundness.hasLegs'
                  maxIterations: 3
                steps:
                  - name: audit
                    type: orient
                  - name: check
                    steps:
                      - name: soundness
                        type: orient
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: remedy
                  type: orient
                  dependsOn: [diagnose]
                  when: 'diagnose.hasLegs && plan.hasLegs'
            """));

        Assert.Equal(
            [
                "'gate.when' reads 'inner.ok', which no step before 'gate', no input and no param provides",
                "'gate.when' reads 'gate.inner.ok', which no step before 'gate', no input and no param provides",
                "'gate.inner.when' reads 'gate.outcome', and 'gate' is not upstream of it: 'gate' holds 'gate.inner', and has not ended while it runs",
                "'rounds.when' reads 'previous.audit.ok', and the group 'rounds' reads it before it opens an iteration of its own, so it is the iteration before this one of a repeat group around it, and none runs one; read it in a step of the group",
                "'rounds.repeat.until' reads 'correctness.ok', which no step before 'rounds', no input and no param provides",
                "'rounds.repeat.until' reads 'previous.correctness.ok', and 'correctness' is a step of the group 'rounds' repeats, nested deeper than a bare name reaches from here: read 'previous.review.correctness'",
                "'after.when' reads 'items.verify.ok', and 'items' runs a forEach: read from outside it, a member is one of many, and nothing says which",
                "'after.when' reads 'inner.ok', which no step before 'after', no input and no param provides",
            ],
            Problems("""
                name: flow
                steps:
                  - name: plan
                    type: orient
                  - name: items
                    forEach: 'plan.dirtyPaths'
                    steps:
                      - name: verify
                        type: orient
                  - name: gate
                    when: 'inner.ok || gate.inner.ok'
                    steps:
                      - name: inner
                        type: orient
                        when: 'gate.outcome'
                  - name: rounds
                    when: 'previous.audit.ok'
                    repeat:
                      until: 'correctness.ok || audit.ok || previous.correctness.ok'
                      maxIterations: 3
                    steps:
                      - name: audit
                        type: orient
                      - name: review
                        steps:
                          - name: correctness
                            type: orient
                  - name: after
                    type: orient
                    when: 'items.verify.ok || inner.ok'
                """));
    }

    /// <summary>
    /// A step's name is a lower-case word with dashes within, and nothing after it: a name that ends in a line's end -
    /// which a pattern anchored with <c>$</c> would take - is refused, as an instance id refuses it.
    /// </summary>
    [Fact]
    public void AStepsNameEndingInANewLine_IsRefused()
    {
        Assert.Equal(
            ["step 'build\n' is named 'build\n', which is not a lower-case word with dashes within; a read's segments are told apart by dots, so a name may not hold one"],
            Problems("""
                name: flow
                steps:
                  - name: "build\n"
                    type: orient
                """));

        Assert.False(FlowInstanceId.IsWellFormed("build\n"));
    }

    /// <summary>
    /// An expression nests as deep as it is written, and the validator checks it whole: a condition of ten thousand terms
    /// nested ten thousand deep, a hundred thousand '!', a group and an empty(...) inside each other that deep are each a
    /// when the definition holds with no problem. They are checked in a child on a small stack, so a check that recursed
    /// once a level would end that child, never this run - and a bound on the nesting would refuse them.
    /// </summary>
    [Fact]
    public async Task AnExpressionNestedAHundredThousandDeep_IsCheckedWhole()
    {
        var answer = await ChildRun.MethodAsync(typeof(WorkflowValidatorTests), nameof(CheckDeep), TestContext.Current.CancellationToken);

        Assert.Equal(
            new ChildRunAnswer(0, "condition: no problem\nnot: no problem\ngroup: no problem\nempty: no problem\n", string.Empty),
            answer);
    }

    /// <summary>The child's side of <see cref="AnExpressionNestedAHundredThousandDeep_IsCheckedWhole"/>: each deep when checked on a small stack, its problems said a line each.</summary>
    private static string CheckDeep() => SmallStack.Run(() =>
    {
        var condition = "true && true";

        for (var term = 0; term < 9_998; term++)
        {
            condition = $"true && ({condition})";
        }

        var deep = new (string Name, string Expression)[]
        {
            ("condition", condition),
            ("not", new string('!', 100_000) + "true"),
            ("group", new string('(', 100_000) + "true" + new string(')', 100_000)),
            ("empty", string.Concat(Enumerable.Repeat("empty(", 100_000)) + "true" + new string(')', 100_000)),
        };

        var said = new StringBuilder();

        foreach (var (name, expression) in deep)
        {
            var problems = Problems($"""
                name: flow
                steps:
                  - name: plan
                    type: orient
                  - name: gate
                    type: orient
                    dependsOn: [plan]
                    when: '{expression}'
                """);

            said.Append(System.Globalization.CultureInfo.InvariantCulture, $"{name}: {(problems.Count == 0 ? "no problem" : string.Join("; ", problems))}\n");
        }

        return said.ToString();
    });

    /// <summary>
    /// The grammar itself beside wholeness: what the engine will one day read must parse today, with the column it
    /// stopped at.
    /// </summary>
    [Fact]
    public void AnExpressionThatDoesNotParse_IsRefusedWithItsColumn()
    {
        var problems = Problems("""
            name: flow
            steps:
              - name: gate
                type: orient
                when: 'plan +'
            """);

        Assert.Equal(
            ["'gate.when' is not written whole: column 6: '+' is not part of an expression, and nothing past there would be checked"],
            problems);
    }

    /// <summary>
    /// V29: a fold's allow is held as the request the verb takes - <c>FoldAllowances.Problem()</c> itself - with
    /// its spellings the one wordings, the first problem the request finds written out when the definition is loaded.
    /// </summary>
    [Fact]
    public void AFoldsAllow_IsHeldAsTheRequestTheVerbTakes()
    {
        static IReadOnlyList<string> OneAllow(string body)
            => Problems(
                "name: flow\nsteps:\n  - name: make\n    type: create-agent\n    agent: agents/worker.md\n"
                + "  - name: close\n    type: fold\n    of: make\n    dependsOn: [make]\n    allow:\n" + body);

        Assert.Equal(
            ["step 'close' takes allow: 'src/a.cs' is named with both merge and settled: a path is merged for you, or reconciled by hand, never both."],
            OneAllow("      settled: [src/a.cs]\n      merge: [src/a.cs]\n"));

        Assert.Equal(
            ["step 'close' takes allow: new 'an id' is not an anchor id: an id is not empty, and holds no space and no colon."],
            OneAllow("      new: ['an id']\n"));

        Assert.Equal(
            ["step 'close' takes allow: acceptLost '3:priority' is not <ID>:<cell>, where the id is an anchor's and the cell is trigger, closing, cross-refs."],
            OneAllow("      acceptLost: [3:priority]\n"));

        Assert.Equal(
            ["step 'close' takes allow: acceptOver '4:form' is not <ID>:<cell>, where the id is an anchor's and the cell is priority, status, trigger, closing, cross-refs."],
            OneAllow("      acceptOver: [4:form]\n"));

        // A deletion takes the same allow a fold does, through the same request.
        var dropped = Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: close
                type: delete-agent
                of: make
                dependsOn: [make]
                allow:
                  new: ['an id']
            """);

        Assert.Equal(
            ["step 'close' takes allow: new 'an id' is not an anchor id: an id is not empty, and holds no space and no colon."],
            dropped);
    }

    /// <summary>V29: a refresh's keys are held as the request the verb takes, and a rebase's merge and settled with them.</summary>
    [Fact]
    public void ARefreshsKeysAndARebases_AreHeldAsTheRequestTheVerbTakes()
    {
        var refresh = Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: weigh
                type: refresh
                of: make
                dependsOn: [make]
                paths: [.]
                except: [src/a.cs]
                stale: [src/b.cs]
                merge: [src/a.cs]
            """);

        Assert.Equal(
            [
                "step 'weigh' takes refresh: '.' names the whole tree, not a path in it: say all: true to weigh every path the main tree moved",
            ],
            refresh);

        var twice = Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: weigh
                type: refresh
                of: make
                dependsOn: [make]
                except: [src/a.cs]
                stale: [src/a.cs]
            """);

        Assert.Equal(
            [
                "step 'weigh' takes refresh: 'src/a.cs' is named with both except and stale: a path is left as the agent changed it, or handed the main tree's copy, never both.",
            ],
            twice);

        var rebase = Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: move
                type: rebase
                of: make
                dependsOn: [make]
                settled: [src/a.cs]
                merge: [src/a.cs]
            """);

        Assert.Equal(
            [
                "step 'move' takes a rebase: 'src/a.cs' is named with both merge and settled: a path is merged for you, or reconciled by hand, never both.",
            ],
            rebase);
    }

    /// <summary>
    /// V32's patterns: within and writes are patterns, and a pattern that could name nothing in the tree is a typo,
    /// refused where the definition is loaded.
    /// </summary>
    [Fact]
    public void WithinAndWrites_ArePatternsAPathCouldMatch()
    {
        var problems = Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: close
                type: delete-agent
                of: make
                dependsOn: [make]
                within: ['**x']
            """);

        Assert.Equal(
            ["step 'close' takes within: the pattern '**x' holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments"],
            problems);
    }

    /// <summary>V32's other half, where the key lives: a reason step's written-out writes are patterns, each one a path could match.</summary>
    [Fact]
    public void AReasonStepsWrittenOutWrites_ArePatternsAPathCouldMatch()
    {
        var problems = Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: think
                type: reason
                agent: agents/worker.md
                prompt: prompts/think.md
                outputs: schemas/think.json
                access: write
                in: make
                dependsOn: [make]
                writes: ['**oops']
            """);

        Assert.Equal(
            ["step 'think' names the pattern '**oops' in writes, and it holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments"],
            problems);
    }

    /// <summary>
    /// V41's key rule where the owner cannot see it: a refresh saying <c>all</c> beside a paths EXPRESSION, whose written
    /// paths a request never reads; a written paths beside all is the request's own refusal.
    /// </summary>
    [Fact]
    public void ARefreshSayingAll_BesideAPathsExpression_IsRefused()
    {
        var problems = Problems("""
            name: flow
            inputs:
              - name: paths
                kind: text
            steps:
              - name: make
                type: create-agent
                agent: agents/worker.md
              - name: weigh
                type: refresh
                of: make
                dependsOn: [make]
                all: true
                paths: input.paths
            """);

        // The input is a text, so the expression is no list either: each refusal is said.
        Assert.Equal(
            [
                "'weigh.paths' yields a text, where a list is read: the key takes a list, written out or as an expression that yields one",
                "step 'weigh' takes refresh: all weighs every path the main tree moved, so it takes no path beside it: give the paths, or all",
            ],
            problems);
    }

    /// <summary>A workflow's own outputs read by expression, and a read that names nothing the flow declares is refused there too.</summary>
    [Fact]
    public void AWorkflowOutputReadingNothing_IsRefused()
    {
        var problems = Problems("""
            name: flow
            steps:
              - name: gate
                type: orient
            outputs:
              - name: done
                from: nowhere.value
            """);

        // The output's key is named as the file names it, 'outputs.<name>.from', and read from the flow's top level.
        Assert.Equal(
            ["'outputs.done.from' reads 'nowhere.value', which no step before 'outputs.done', no input and no param provides"],
            problems);
    }

    /// <summary>
    /// A workflow declares what it declares: no count of its steps is refused. Five thousand steps, each waiting for the
    /// one before it, five thousand more in a group and a recovery of a thousand, validate with no problem - what bounds a
    /// run is its maxInstances, the work it may draw, never the size of the file that says it.
    /// </summary>
    [Fact]
    public void AFiveThousandStepWorkflow_Validates()
    {
        Assert.Empty(Problems(Flow(top: 5_000, recovered: 0)));
        Assert.Empty(Problems(Flow(top: 5_000, recovered: 1_000)));

        // A group of five thousand members beside one step.
        var nested = new StringBuilder("name: flow\nsteps:\n  - name: alone\n    type: orient\n  - name: group\n    steps:");

        for (var index = 0; index < 5_000; index++)
        {
            nested.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n      - name: s{index}\n        type: orient");

            if (index > 0)
            {
                nested.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n        dependsOn: [s{index - 1}]");
            }
        }

        Assert.Empty(Problems(nested.ToString()));

        // A flow of top-level steps, the first of which gives its failure to a recovery of so many steps.
        static string Flow(int top, int recovered)
        {
            var text = new StringBuilder("name: flow\nsteps:");

            for (var index = 0; index < top; index++)
            {
                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n  - name: s{index}\n    type: orient");

                if (index > 0)
                {
                    text.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n    dependsOn: [s{index - 1}]");
                }

                if (index == 0 && recovered > 0)
                {
                    text.Append("\n    onFailure: recover");
                }
            }

            if (recovered > 0)
            {
                text.Append("\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:");

                for (var index = 0; index < recovered; index++)
                {
                    text.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n    - name: r{index}\n      type: orient");
                }
            }

            return text.ToString();
        }
    }

    /// <summary>
    /// Every problem of a definition whose files are <paramref name="files"/>, by the paths it names them with: a reason
    /// step's output typed by its schema, and each prompt read for what it reads.
    /// </summary>
    private static IReadOnlyList<string> Problems(string text, IReadOnlyDictionary<string, string> files)
        => [.. WorkflowValidator.Validate(Parse(text), hasCommitTemplate: false, (path, owner) => owner is null ? files.GetValueOrDefault(path) : null)];

    /// <summary>
    /// V41: a ci-wait's time limit is always more than its wait - the hour it waits where it says none among them - for one
    /// attempt waits that long for its checks and reads them once more; a limit past the wait, or with no wait to meet -
    /// a ci-read's, however short - holds, from 1 to 1,440.
    /// </summary>
    [Fact]
    public void ACiWaitsTimeLimit_IsAlwaysMoreThanItsWait_TheDefaultHourAmongThem()
    {
        Assert.Equal(
            [
                "step 'short': timeoutMinutes (30) is not more than its waitMinutes (60, the default); one attempt waits that long for its checks, so its time limit is longer",
                "step 'shorter': timeoutMinutes (89) is not more than its waitMinutes (90); one attempt waits that long for its checks, so its time limit is longer",
                "step 'even': timeoutMinutes (90) is not more than its waitMinutes (90); one attempt waits that long for its checks, so its time limit is longer",
                "step 'hour': timeoutMinutes (60) is not more than its waitMinutes (60, the default); one attempt waits that long for its checks, so its time limit is longer",
            ],
            Problems("""
                name: flow
                steps:
                  - name: short
                    type: ci-wait
                    timeoutMinutes: 30
                  - name: shorter
                    type: ci-wait
                    waitMinutes: 90
                    timeoutMinutes: 89
                  - name: even
                    type: ci-wait
                    waitMinutes: 90
                    timeoutMinutes: 90
                  - name: hour
                    type: ci-wait
                    timeoutMinutes: 60
                  - name: past
                    type: ci-wait
                    waitMinutes: 90
                    timeoutMinutes: 91
                  - name: quick
                    type: ci-read
                    branch: main
                    timeoutMinutes: 5
                  - name: day
                    type: ci-read
                    branch: main
                    timeoutMinutes: 1440
                """));
    }

    /// <summary>
    /// The types of what a path reads of a built-in step: a path is typed by the output its type lists, and one no
    /// output holds is refused - a member it does not name, a member of a text, an index into one, and a read of a type
    /// that has no output at all. The engine's facts of a step, an input and the run's own names are typed as what they
    /// are: an input is a text, the run holds the values an expression reads and the texts a template does, and a work
    /// item is an item of what its group's forEach yields - a plan check's items being what its own items key yields.
    /// A block's gathered list is a list of what its members' lists hold; a group that gathers nothing has no output. The
    /// run's own are read by name alone: run with none after it is refused, in an expression and in a template alike, saying
    /// what they are - the fill reads no value of the run whole, so a check that let it pass would leave it to fail the run;
    /// so is a placeholder's run with an index after it, read as the fill reads it, its index kept, in the words of the one
    /// owner of the rule (FlowRefusedReads). Red where the check reads a placeholder's names without its indexes.
    /// </summary>
    [Fact]
    public void APathNoOutputHolds_IsRefused_AsIsANameTheRunHasNot()
    {
        Assert.Equal(
            [
                "'a.when' reads 'orient.hasLegz', and the output of step 'orient', an orient step, has no property 'hasLegz'",
                "'b.when' reads 'orient.branch.name', and the output of step 'orient', an orient step, says 'orient.branch' is a text, which has no property 'name'",
                "'c.when' reads 'orient.branch[0]', and the output of step 'orient', an orient step, says 'orient.branch' is a text, which is no list to index",
                "'d.when' reads 'make.ready', and step 'make', a create-agent step, has no output to read",
                "'e.when' reads 'check.code.x', and the engine's fact 'code' of step 'check' says 'check.code' is a whole number, which has no property 'x'",
                "'f.when' reads 'input.request.x', and input 'request' says 'input.request' is a text, which has no property 'x'",
                "'g.when' reads 'run.statuz', and the run has no 'statuz': an expression reads run.name, run.status, run.done, run.failed, run.paused, run.stopped, run.passedOver, run.affectedTests, run.laterFilterFrom, run.itemArms, run.nextRound, and a template run.ran, run.notRun, run.red, run.redLogs, run.tried, run.leftover, run.assumptions, run.preExisting, run.commits, run.closure, run.claims, run.hotspots, run.reopened, run.counts, run.earlierItems, run.affected, run.itemAffected, run.itemUntold, run.toReview, run.toAudit too",
                "'h.when' reads 'run.ran', which is text for a template, not a value for an expression: the engine writes it from its step records for a person to read",
                "'items.inner.when' reads 'item.path', and the work item of group 'items' says 'item' is a text, which has no property 'path'",
                "'i.when' reads 'checks.found', and group 'checks' holds no step 'found' and gathers none of that name",
                "'i.when' reads 'it.x', and each item of 'checks.findings' says 'it' is a text, which has no property 'x'",
                "'j.when' reads 'items.x', and group 'items' holds no step 'x' and gathers nothing",
                "'k.when' reads 'run', and the run's own are read by name alone, and this names none: an expression reads run.name, run.status, run.done, run.failed, run.paused, run.stopped, run.passedOver, run.affectedTests, run.laterFilterFrom, run.itemArms, run.nextRound, and a template run.ran, run.notRun, run.red, run.redLogs, run.tried, run.leftover, run.assumptions, run.preExisting, run.commits, run.closure, run.claims, run.hotspots, run.reopened, run.counts, run.earlierItems, run.affected, run.itemAffected, run.itemUntold, run.toReview, run.toAudit too",
                "'l.message' reads 'run', and the run's own are read by name alone, and this names none: an expression reads run.name, run.status, run.done, run.failed, run.paused, run.stopped, run.passedOver, run.affectedTests, run.laterFilterFrom, run.itemArms, run.nextRound, and a template run.ran, run.notRun, run.red, run.redLogs, run.tried, run.leftover, run.assumptions, run.preExisting, run.commits, run.closure, run.claims, run.hotspots, run.reopened, run.counts, run.earlierItems, run.affected, run.itemAffected, run.itemUntold, run.toReview, run.toAudit too",
                "'m.message' reads 'run[0].name', and the run's own are read by name alone, and this names none: an expression reads run.name, run.status, run.done, run.failed, run.paused, run.stopped, run.passedOver, run.affectedTests, run.laterFilterFrom, run.itemArms, run.nextRound, and a template run.ran, run.notRun, run.red, run.redLogs, run.tried, run.leftover, run.assumptions, run.preExisting, run.commits, run.closure, run.claims, run.hotspots, run.reopened, run.counts, run.earlierItems, run.affected, run.itemAffected, run.itemUntold, run.toReview, run.toAudit too",
            ],
            Problems(
                """
                name: flow
                inputs:
                  - name: request
                steps:
                  - name: orient
                    type: orient
                  - name: make
                    type: create-agent
                    agent: worker
                  - name: check
                    type: validate-plan
                    items: 'orient.dirtyPaths'
                  - name: a
                    type: orient
                    when: 'orient.hasLegz'
                  - name: b
                    type: orient
                    when: "orient.branch.name == 'x'"
                  - name: c
                    type: orient
                    when: "orient.branch[0] == 'x'"
                  - name: d
                    type: orient
                    when: 'make.ready'
                  - name: e
                    type: orient
                    when: 'check.code.x'
                  - name: f
                    type: orient
                    when: "input.request.x == 'y'"
                  - name: g
                    type: orient
                    when: 'run.statuz'
                  - name: h
                    type: orient
                    when: "run.ran == 'x'"
                  - name: items
                    forEach: 'check.items'
                    steps:
                      - name: inner
                        type: orient
                        when: "item.path == 'x' && check.ok"
                  - name: checks
                    gather: [findings]
                    steps:
                      - name: balance
                        type: anchor-balance
                      - name: citations
                        type: anchor-citations
                  - name: i
                    type: orient
                    when: "checks.found || any(checks.findings, it.x == 'y')"
                  - name: j
                    type: orient
                    when: 'items.x'
                  - name: k
                    type: orient
                    when: 'run'
                  - name: l
                    type: commit
                    dependsOn: [orient]
                    message: 'all of {run}'
                  - name: m
                    type: commit
                    dependsOn: [orient]
                    message: 'one of {run[0].name}'
                """));
    }

    /// <summary>
    /// The item a group's own forEach reads is the work item of the group around it, typed as any read of that item is: the
    /// run reads the list before the group opens an item of its own. So a property the item around has not, and a text
    /// where a list is read, are refused in an inner forEach; and the forEach of a used workflow's step, whose world holds no
    /// item of the calling group's, is refused for reading one (V61). Red where an item read in a forEach may be anything, is
    /// taken for the group's own, or is looked for past the use (WorkflowValidator.ItemGroup).
    /// </summary>
    [Fact]
    public void TheItemAGroupsOwnForEachReads_IsThatOfTheGroupAroundIt()
    {
        Assert.Equal(
            [
                "'items.owned.forEach' reads 'item.paths', and the work item of group 'items' says 'item' is a text, which has no property 'paths'",
                "'items.each.forEach' yields a text, where a list is read: the group runs its steps once for each of its items",
            ],
            Problems(
                """
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: check
                    type: validate-plan
                    items: 'orient.dirtyPaths'
                  - name: items
                    forEach: 'check.items'
                    steps:
                      - name: owned
                        forEach: 'item.paths'
                        steps:
                          - name: one
                            type: orient
                      - name: each
                        forEach: 'item'
                        steps:
                          - name: two
                            type: orient
                """));

        Assert.Equal(
            ["'items.part.owned.forEach' reads 'item.paths', and a workflow used as a step reads only its own steps and its own names: the work item of the forEach 'items' is of the workflow that called it. Give the fact to the called workflow as one of its inputs"],
            WorkflowValidator.Validate(
                Resolved(
                    """
                    name: flow
                    steps:
                      - name: orient
                        type: orient
                      - name: check
                        type: validate-plan
                        items: 'orient.dirtyPaths'
                      - name: items
                        forEach: 'check.items'
                        steps:
                          - name: part
                            use: ./part/part.yml
                    """,
                    ("flow/part/part.yml", "name: part\nsteps:\n  - name: owned\n    forEach: 'item.paths'\n    steps:\n      - name: one\n        type: orient\n")),
                hasCommitTemplate: false));
    }

    /// <summary>
    /// A group's when is read where the group is declared, before it opens an item of its own, as its forEach is: so the item it
    /// reads is the work item of the group around it. A property only the item around holds is read, and one only the group's
    /// own items hold is refused. Red where a group's when is typed against its own items, the forEach alone read of the group
    /// around (WorkflowValidator.ItemGroup).
    /// </summary>
    [Fact]
    public void TheItemAForEachGroupsWhenReads_IsThatOfTheGroupAroundIt()
    {
        Assert.Empty(Problems(
            """
            name: flow
            steps:
              - name: orient
                type: orient
              - name: suite
                forEach: 'orient.tests'
                steps:
                  - name: owned
                    forEach: 'item.exclude'
                    when: '!empty(item.exclude)'
                    steps:
                      - name: one
                        type: orient
            """));

        Assert.Equal(
            ["'items.owned.when' reads 'item.name', and the work item of group 'items' says 'item' is a text, which has no property 'name'"],
            Problems(
                """
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: check
                    type: validate-plan
                    items: 'orient.dirtyPaths'
                  - name: items
                    forEach: 'check.items'
                    steps:
                      - name: owned
                        forEach: 'orient.tests'
                        when: "item.name == 'x'"
                        steps:
                          - name: one
                            type: orient
                """));
    }

    /// <summary>
    /// A group at the top whose forEach or when reads the work item reads nothing there: the run reads both before the group opens
    /// an item of its own, and no group around it runs one, so the check refuses it, saying the read is before the group opens
    /// an item, so of a group around it, which none runs, and that a step of the group reads it. Red where a group's own keys
    /// are read as of its own item, so the read always passes, or where the refusal is any step's, naming no group's opening.
    /// </summary>
    /// <param name="key">The key that reads the item.</param>
    [Theory]
    [InlineData("forEach")]
    [InlineData("when")]
    public void AGroupsOwnKeyReadingTheItem_IsRefused_WhereNoGroupAroundItRunsOne(string key)
        => Assert.Equal(
            [$"'each.{key}' reads 'item', and the group 'each' reads it before it opens an item of its own, so it is the work item of a forEach group around it, and none runs one; read it in a step of the group"],
            Problems(
                $$"""
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: each
                    forEach: '{{(key == "forEach" ? "item" : "orient.dirtyPaths")}}'
                    when: '{{(key == "when" ? "!empty(item)" : "orient.hasLegs")}}'
                    steps:
                      - name: one
                        type: orient
                """));

    /// <summary>
    /// A group at the top whose own when reads the binding of its own loop - a repeat's iteration, or the iteration before
    /// it, a forEach's index - reads nothing there: the run reads the when before the group opens an iteration or an item of
    /// its own, and no group around it runs one, so the check refuses it, saying why and where to read it instead, as it
    /// does the item. Red where a group's own when binds its own loop, so the read passes, or where the refusal is any
    /// step's, naming no opening of the group.
    /// </summary>
    /// <param name="when">The group's when.</param>
    /// <param name="loop">The loop the group runs.</param>
    /// <param name="refusal">What the refusal says after the read.</param>
    [Theory]
    [InlineData("iteration == 1", "repeat", "and the group 'looped' reads it before it opens an iteration of its own, so it is the iteration of a repeat group around it, and none runs one; read it in a step of the group")]
    [InlineData("previous.one.outcome == 'done'", "repeat", "and the group 'looped' reads it before it opens an iteration of its own, so it is the iteration before this one of a repeat group around it, and none runs one; read it in a step of the group")]
    [InlineData("index == 0", "forEach", "and the group 'looped' reads it before it opens an item of its own, so it is the index of the work item of a forEach group around it, and none runs one; read it in a step of the group")]
    public void AGroupsOwnWhenReadingItsOwnLoop_IsRefused_WhereNoGroupAroundItRunsOne(string when, string loop, string refusal)
        => Assert.Equal(
            [$"'looped.when' reads '{when.Split(' ')[0]}', {refusal}"],
            Problems(
                $$"""
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: looped
                    when: "{{when}}"
                    {{(loop == "repeat" ? "repeat:\n      until: \"one.outcome == 'done'\"\n      maxIterations: 2" : "forEach: 'orient.dirtyPaths'")}}
                    steps:
                      - name: one
                        type: orient
                """));

    /// <summary>
    /// A reason step's output is typed by the schema file it names, where the files are given:
    /// a property no schema holds is refused, at the root and inside a list's items, and so is a member
    /// of a text, its newest output (latest) typed as the step is; a work item a forEach hands its steps is an item of the
    /// list the plan check checked. A schema the subset does not read types nothing, and without the files a reason
    /// step's output may be anything.
    /// </summary>
    [Fact]
    public void AReasonStepsOutput_IsTypedByTheSchemaItNames()
    {
        const string definition = """
            name: flow
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: check
                type: validate-plan
                items: 'plan.items'
              - name: items
                forEach: 'check.items'
                steps:
                  - name: build
                    type: orient
                    when: "item.ready && plan.itemz == null && plan.items[0].titel == 'x' && plan.latest.summary.x == 'y' && item.titel == 'x'"
              - name: loose
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/unread.json
              - name: after
                type: orient
                when: 'loose.anything'
            """;

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/plan.md"] = "Plan the work.\n",
            ["schemas/plan.json"] = """
                {"type":"object","additionalProperties":false,"properties":{
                  "summary":{"type":"string"},
                  "items":{"type":"array","items":{"type":"object","additionalProperties":false,"properties":{"title":{"type":"string"},"ready":{"type":"boolean"}}}}}}
                """,
            ["schemas/unread.json"] = """{"type":"object"}""",
        };

        Assert.Equal(
            [
                "'items.build.when' reads 'plan.itemz', and the schema 'schemas/plan.json' of step 'plan' has no property 'itemz'",
                "'items.build.when' reads 'plan.items[0].titel', and the schema 'schemas/plan.json' of step 'plan' has no property 'titel' in 'plan.items[0]'",
                "'items.build.when' reads 'plan.latest.summary.x', and the schema 'schemas/plan.json' of step 'plan' says 'plan.latest.summary' is a text, which has no property 'x'",
                "'items.build.when' reads 'item.titel', and the work item of group 'items' has no property 'titel'",
            ],
            Problems(definition, files));

        Assert.Empty(Problems(definition));
    }

    /// <summary>
    /// A refusal of a step nested in groups says the step's whole path, as 0.7.2 said it, wherever its words are made only
    /// when it is said: its search's name given twice, a placeholder of its prompt said at the prompt's line - one that reads
    /// what the schema of another nested step does not hold among them - and a key's read of what that schema does not
    /// hold. Red where a nested step's words are made from its own name, or a prompt's refusal is not said at its line
    /// because the key's words it begins with were made otherwise (WorkflowValidator.Prompts, Placeholders, OwnOutput).
    /// </summary>
    [Fact]
    public void ANestedStepsRefusals_OfItsPromptSchemaAndSearch_SayItsWholePath()
    {
        const string definition = """
            name: flow
            steps:
              - name: outer
                steps:
                  - name: inner
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        search: [x, x]
                        prompt: prompts/plan.md
                        outputs: schemas/plan.json
                      - name: later
                        type: reason
                        agent: planner
                        prompt: prompts/later.md
                        outputs: schemas/plan.json
                      - name: after
                        type: orient
                        when: 'plan.itemz == null'
            """;

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/plan.md"] = "Plan the work: {question.kind}\n",
            ["prompts/later.md"] = "Go on from {plan.itemz}\n",
            ["schemas/plan.json"] = """{"type":"object","additionalProperties":false,"properties":{"summary":{"type":"string"}}}""",
        };

        Assert.Equal(
            [
                "the search of step 'outer.inner.plan' names 'x' more than once",
                "step 'outer.inner.plan' prompt 'prompts/plan.md' line 1 reads 'question.kind': only the advisor's prompt reads a question",
                "step 'outer.inner.later' prompt 'prompts/later.md' line 1 reads 'plan.itemz', and the schema 'schemas/plan.json' of step 'outer.inner.plan' has no property 'itemz'",
                "'outer.inner.after.when' reads 'plan.itemz', and the schema 'schemas/plan.json' of step 'outer.inner.plan' has no property 'itemz'",
            ],
            Problems(definition, files));
    }

    /// <summary>
    /// What each key reads, its expression yields: a when, an until, a blocking and a pre-answer's when a
    /// boolean; a forEach, a pause's questions and every key that takes a list a list; a quote the words it looks for, a
    /// text. A leftover takes anything. A value that can be none of what is read is refused, named by its kind.
    /// </summary>
    [Fact]
    public void EachKeysExpression_YieldsWhatTheKeyReads()
    {
        Assert.Equal(
            [
                "'pick.when' yields a text, where a boolean is read: nothing is read as true or as false but true and false",
                "'pick.questions' yields a boolean, where a list is read: the step shows each question it holds under its own",
                "'pick.preAnswer.when' yields a text, where a boolean is read: nothing is read as true or as false but true and false",
                "'pick.preAnswer.quote.text' yields a list, where a text is read: a quote is the words looked for in what the person gave",
                "'each.forEach' yields a whole number, where a list is read: the group runs its steps once for each of its items",
                "'loop.repeat.until' yields a whole number, where a boolean is read: nothing is read as true or as false but true and false",
                "'fold.within' yields a text, where a list is read: the key takes a list, written out or as an expression that yields one",
            ],
            Problems(
                """
                name: flow
                inputs:
                  - name: request
                steps:
                  - name: orient
                    type: orient
                  - name: pick
                    type: pause
                    question: 'pick'
                    options: [go]
                    when: 'orient.branch'
                    questions: 'orient.hasLegs'
                    preAnswer:
                      - when: 'input.request'
                        answer: go
                        quote:
                          text: 'orient.tests'
                          input: request
                  - name: each
                    forEach: 'orient.legCount'
                    steps:
                      - name: inner
                        type: orient
                  - name: loop
                    repeat:
                      until: 'inner.legCount'
                      maxIterations: 2
                      leftover: 'inner.tests'
                    steps:
                      - name: inner
                        type: orient
                  - name: make
                    type: create-agent
                    agent: worker
                  - name: fold
                    type: fold
                    of: make
                    dependsOn: [make]
                    within: 'orient.branch'
                """));
    }

    /// <summary>
    /// Each operator of an expression is held to what it takes, said after the key it is read in: '!' and the joins a
    /// boolean, a comparison no list and no object, any a list. A path a refusal already named is not typed again.
    /// </summary>
    [Fact]
    public void AnExpressionsOperators_AreHeldToWhatTheyTake_NamingTheKey()
    {
        Assert.Equal(
            [
                "'gate.when' applies ! to 'orient.branch', which is a text; ! takes a boolean, and nothing is read as true or as false but true and false",
                "'gate.when' joins 'orient.legCount', which is a whole number, with &&; && joins booleans, and nothing is read as true or as false but true and false",
                "'gate.when' compares 'orient.tests', which is a list, with ==; == compares two scalars, or null, and a list or an object is never one",
                "'gate.when' looks into 'orient.branch' with any, and it is a text; any looks into a list",
                "'later.when' reads 'ghost.ok', which no step before 'later', no input and no param provides",
            ],
            Problems(
                """
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: gate
                    type: orient
                    when: "!orient.branch && orient.legCount && orient.tests == null && any(orient.branch, true)"
                  - name: later
                    type: orient
                    when: "ghost.ok && orient.branch"
                """));
    }

    /// <summary>
    /// How the run stands without its always steps - run.status, done, failed, paused and stopped - is read only by an
    /// always step or a member of an always group, so that none reads its own effect; its name and how many steps were
    /// passed over are read anywhere. A template reads it under the same rule, and so does a workflow's output, which is
    /// no step.
    /// </summary>
    [Fact]
    public void HowTheRunStands_IsReadOnlyByAnAlwaysStep()
    {
        const string Why = "how the run stands without its always steps, and '{0}' is neither an always step nor in an always group; only an always step reads how the rest of the flow came to, so that none reads its own effect";

        Assert.Equal(
            [
                $"'early.when' reads 'run.stopped', {string.Format(System.Globalization.CultureInfo.InvariantCulture, Why, "early")}",
                $"'note.message' reads 'run.status', {string.Format(System.Globalization.CultureInfo.InvariantCulture, Why, "note")}",
                $"'outputs.state.from' reads 'run.paused', {string.Format(System.Globalization.CultureInfo.InvariantCulture, Why, "outputs.state")}",
            ],
            Problems(
                """
                name: flow
                steps:
                  - name: start
                    type: orient
                  - name: report
                    type: orient
                    always: true
                    when: "run.failed || run.status == 'failed'"
                  - name: closing
                    always: true
                    steps:
                      - name: inner
                        type: orient
                        when: 'run.done && run.passedOver == 0'
                  - name: early
                    type: orient
                    dependsOn: [start]
                    when: "run.stopped && run.name == 'x' && run.passedOver == 0"
                  - name: note
                    type: commit
                    dependsOn: [early]
                    message: 'run {run.name}: {run.status}'
                outputs:
                  - name: state
                    from: 'run.paused'
                """));
    }

    /// <summary>
    /// A pull request's base is read path by path, as its fill parses each placeholder: a <c>??</c> whose every path is an
    /// input or run.name passes, and one that reads anything else on either side is refused for that path. Red where a
    /// placeholder of the base is read whole as one dotted name, under the root its text begins with.
    /// </summary>
    [Fact]
    public void APullRequestsBase_IsReadPathByPath_OnEitherSideOfAnOperator()
    {
        IReadOnlyList<string> Based(string based)
            => Problems(
                $$"""
                name: flow
                inputs:
                  - name: target
                steps:
                  - name: orient
                    type: orient
                  - name: first
                    type: pull-request
                    dependsOn: [orient]
                    title: 'one'
                    body: prompts/body.md
                    base: '{{based}}'
                """);

        Assert.Empty(Based("{input.target ?? run.name}"));
        Assert.Equal(
            ["step 'first' opens its pull request against {orient.branch}: a pull request's base reads nothing but the run's inputs and run.name, so that orient, the first step, fills orient.baseBranch with it before any other step has run"],
            Based("{input.target ?? orient.branch}"));
    }

    /// <summary>
    /// A pull request's base reads nothing but the run's inputs and run.name, since orient fills orient.baseBranch with
    /// it before any other step has run; and every pull request of the flow names the same base - one written, or none,
    /// the remote's default branch - since orient.baseBranch is one branch.
    /// </summary>
    [Fact]
    public void APullRequestsBase_ReadsTheRunsInputsAlone_AndIsOneForEveryPullRequest()
    {
        Assert.Equal(
            [
                "step 'third' opens its pull request against {orient.branch}: a pull request's base reads nothing but the run's inputs and run.name, so that orient, the first step, fills orient.baseBranch with it before any other step has run",
                "steps 'first' and 'second' open pull requests against different bases, '{input.target}' and 'release/{run.name}'; orient.baseBranch is one branch, which every step of the flow reads",
                "steps 'first' and 'third' open pull requests against different bases, '{input.target}' and '{orient.branch}'; orient.baseBranch is one branch, which every step of the flow reads",
                "steps 'first' and 'fourth' open pull requests against different bases, '{input.target}' and the remote's default branch; orient.baseBranch is one branch, which every step of the flow reads",
            ],
            Problems(
                """
                name: flow
                inputs:
                  - name: target
                steps:
                  - name: orient
                    type: orient
                  - name: first
                    type: pull-request
                    dependsOn: [orient]
                    title: 'one'
                    body: prompts/body.md
                    base: '{input.target}'
                  - name: second
                    type: pull-request
                    dependsOn: [first]
                    title: 'two'
                    body: prompts/body.md
                    base: 'release/{run.name}'
                  - name: third
                    type: pull-request
                    dependsOn: [second]
                    title: 'three'
                    body: prompts/body.md
                    base: '{orient.branch}'
                  - name: fourth
                    type: pull-request
                    dependsOn: [third]
                    title: 'four'
                    body: prompts/body.md
                """));

        Assert.Empty(Problems(
            """
            name: flow
            inputs:
              - name: target
            steps:
              - name: first
                type: pull-request
                title: 'one'
                body: prompts/body.md
                base: 'release/{input.target}'
              - name: second
                type: pull-request
                dependsOn: [first]
                title: 'two'
                body: prompts/body.md
                base: 'release/{input.target}'
            """));
    }

    /// <summary>
    /// Every push step that names a remote names the same one: the run's branch goes to one remote, which its pushes send
    /// it to and its pull request is opened on, so which repository that is never turns on which push step is declared
    /// first. A push step that names none goes to that one, and is refused nothing.
    /// </summary>
    [Fact]
    public void PushStepsThatNameDifferentRemotes_AreRefused()
    {
        Assert.Equal(
            [
                "steps 'first' and 'third' push to different remotes, 'origin' and 'upstream'; the run's branch goes to one remote, which every push sends it to and its pull request is opened on",
            ],
            Problems(
                """
                name: flow
                steps:
                  - name: first
                    type: push
                    remote: origin
                  - name: second
                    type: push
                    dependsOn: [first]
                  - name: third
                    type: push
                    dependsOn: [second]
                    remote: upstream
                  - name: fourth
                    type: push
                    dependsOn: [third]
                    remote: origin
                """));

        Assert.Empty(Problems(
            """
            name: flow
            steps:
              - name: first
                type: push
                remote: upstream
              - name: second
                type: push
                dependsOn: [first]
              - name: third
                type: push
                dependsOn: [second]
                remote: upstream
            """));
    }

    /// <summary>
    /// A prompt's own placeholders - a reason step's prompt and resumePrompt, a pull request's body - are checked against
    /// what the step can read from where it sits, each said at the line it first stands on: a name nothing provides, a
    /// path no schema holds, and in a prompt, which the first iteration is asked with too, the iteration before; a
    /// resumePrompt reads it. A prompt not written whole is refused, and a skill it names is looked for by whoever reads
    /// the skills. Without the files, no prompt is read.
    /// </summary>
    [Fact]
    public void APromptsPlaceholders_AreReadAsItsStepReads()
    {
        const string definition = """
            name: flow
            inputs:
              - name: request
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: prompts/plan.md
                outputs: schemas/plan.json
              - name: rounds
                dependsOn: [plan]
                repeat:
                  until: 'draft.ok'
                  maxIterations: 2
                steps:
                  - name: draft
                    type: reason
                    agent: planner
                    resume: draft
                    prompt: prompts/draft.md
                    resumePrompt: prompts/again.md
                    outputs: schemas/plan.json
              - name: pr
                type: pull-request
                dependsOn: [rounds]
                title: 'done'
                body: prompts/body.md
            """;

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["schemas/plan.json"] = """{"type":"object","additionalProperties":false,"properties":{"summary":{"type":"string"},"ok":{"type":"boolean"}}}""",
            ["prompts/plan.md"] = "Plan {input.request}.\n{skill.notes}\nBefore: {previous.draft.summary}\n",
            ["prompts/draft.md"] = "Draft from {plan.summary} and {plan.sumary}.\nIteration {iteration}, after {previous.draft.summary}.\nAgain {plan.sumary}.\n",
            ["prompts/again.md"] = "Again, after {previous.draft.summary}.\nAnd {later.x}.\n",
            ["prompts/body.md"] = "Body {rounds.draft.summary}\n{oops\n",
        };

        Assert.Equal(
            [
                "step 'plan' prompt 'prompts/plan.md' line 3 reads 'previous.draft.summary': a prompt is what the first iteration is asked with too, which has none before it; the iteration before is read in a resumePrompt",
                "step 'rounds.draft' prompt 'prompts/draft.md' line 1 reads 'plan.sumary', and the schema 'schemas/plan.json' of step 'plan' has no property 'sumary'",
                "step 'rounds.draft' prompt 'prompts/draft.md' line 2 reads 'previous.draft.summary': a prompt is what the first iteration is asked with too, which has none before it; the iteration before is read in a resumePrompt",
                "step 'rounds.draft' resumePrompt 'prompts/again.md' line 2 reads 'later.x', which no step before 'rounds.draft', no input and no param provides",
                "step 'pr' body 'prompts/body.md' is not written whole: the placeholder at column 1 of line 2 is never closed, and nothing it reads past there would be checked",
            ],
            Problems(definition, files));

        Assert.Empty(Problems(definition));
    }

    /// <summary>
    /// V52: a workflow's codebaseGraph is held to its bounds - each list named or left out, never given empty; patterns as
    /// a path pattern reads them; languages named once each and each one this tool extracts; mapTokens within its range;
    /// generated one of its values - and to a step that makes the graph.
    /// </summary>
    [Fact]
    public void V52_ACodebaseGraph_IsHeldToItsBounds_AndToAStepThatMakesIt()
    {
        Assert.Empty(Problems("""
            name: flow
            codebaseGraph:
              include: ["src/**", "docs/**"]
              exclude: ["src/gen/**"]
              languages: [markdown]
              generated: exclude
              mapTokens: 0
            steps:
              - name: map
                type: graphify-codebase
            """));

        Assert.Equal(
            ["codebaseGraph shapes the run's graph, and no step of the workflow is a graphify-codebase step: say where the graph is made, or leave the block out"],
            Problems("""
                name: flow
                codebaseGraph:
                  generated: low
                steps:
                  - name: look
                    type: orient
                """));

        Assert.Equal(
            [
                "codebaseGraph.include is given empty, which is never read as every path graphed: name its patterns, or leave the key out for every path graphed",
                "codebaseGraph.exclude names the pattern '../out/**', and it holds a '..' segment, which no path inside the tree holds, so it would name nothing; name the path from the tree's root",
                "codebaseGraph.languages names 'markdown' more than once",
                "codebaseGraph.mapTokens must be from 0 to 2,000, found 2001",
                "codebaseGraph.generated is 'drop', which is none of 'low', 'exclude': generated code's declarations are kept, its file's entry naming why it is generated, or left out with the file listed",
            ],
            Problems("""
                name: flow
                codebaseGraph:
                  include: []
                  exclude: ["../out/**"]
                  languages: [markdown, markdown]
                  mapTokens: 2001
                  generated: drop
                steps:
                  - name: map
                    type: graphify-codebase
                """));

        Assert.Equal(
            [
                "codebaseGraph.exclude is given empty, which is never read as no path left out: name its patterns, or leave the key out for no path left out",
                "codebaseGraph.languages is given empty, which is never read as every one used: name the implementations, or leave the key out for every one",
            ],
            Problems("""
                name: flow
                codebaseGraph:
                  exclude: []
                  languages: []
                steps:
                  - name: map
                    type: graphify-codebase
                """));
    }

    /// <summary>
    /// V52: a codebaseGraph's keyNaming names each policy once and each one of the four; its claims map endings, each
    /// well formed, to an implementation this build extracts, one ending to one implementation.
    /// </summary>
    [Fact]
    public void V52_KeyNamingAndClaims_AreHeldToTheirBounds()
    {
        Assert.Empty(Problems("""
            name: flow
            codebaseGraph:
              keyNaming: [snake_case]
              claims:
                json: [.lang.json, .target.json]
                xml: [.props]
            steps:
              - name: map
                type: graphify-codebase
            """));

        Assert.Equal(
            [
                "codebaseGraph.keyNaming names 'camelCase' more than once",
                "codebaseGraph.keyNaming names 'PascalCase', which is none of 'camelCase', 'snake_case', 'kebab-case', 'exact': how a configuration key's last segment is written in the code that reads it",
                "codebaseGraph.claims is given empty, which is never read as no ending claimed: name the endings, or leave the key out",
            ],
            Problems("""
                name: flow
                codebaseGraph:
                  keyNaming: [camelCase, camelCase, PascalCase]
                  claims: {}
                steps:
                  - name: map
                    type: graphify-codebase
                """));

        Assert.Equal(
            [
                "codebaseGraph.claims.cobol is given empty, which is never read as none claimed: name its endings, or leave the implementation out",
                "codebaseGraph.claims.json names the ending 'lang.json', which is not a file name's ending: a dot, what follows it, and no separator",
                "codebaseGraph.claims maps the ending '.lang.json' to 'json' and 'xml', and a file is never given to one by order",
            ],
            Problems("""
                name: flow
                codebaseGraph:
                  claims:
                    cobol: []
                    json: [.target.json, .lang.json, lang.json]
                    xml: [.lang.json]
                steps:
                  - name: map
                    type: graphify-codebase
                """));
    }

    /// <summary>
    /// V52: a keyNaming given empty is refused, as every list of the block is given empty; a claim maps endings to an
    /// implementation this build extracts, and to one the block's languages name where it names them - one they leave out
    /// would have the files it claims read by the fallback.
    /// </summary>
    [Fact]
    public void V52_AnEmptyKeyNaming_AndAClaimOfAnImplementationUnknownOrLeftOut_AreRefused()
    {
        var definition = Parse("""
            name: flow
            codebaseGraph:
              languages: [json, markdown]
              keyNaming: []
              claims:
                json: [.lang.json]
                xml: [.lang.xml]
                cobol: [.cbl]
            steps:
              - name: map
                type: graphify-codebase
            """);

        Assert.Equal(
            [
                "codebaseGraph.keyNaming is given empty, which is never read as no key joined: name its policies, or leave the key out for camelCase and exact",
                "codebaseGraph.claims maps endings to 'xml', which codebaseGraph.languages leaves out, so the fallback would read every file it claims: name 'xml' in languages, or leave its claims out",
                $"codebaseGraph.claims maps endings to 'cobol', which this tool has no extractor for; it extracts: {string.Join(", ", DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild.Languages)}",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false, files: null, languages: DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild.Languages));
    }

    /// <summary>
    /// V66: two uses that govern themselves shape the run's one graph alike as the shape reads their blocks - a keyNaming
    /// that spells the default out is the default, in any order, and claims alike in any order are alike - and differently
    /// where the policies or the claims differ.
    /// </summary>
    [Fact]
    public void TwoGoverningUses_ShapeTheRunsGraphAlike_AsTheShapeReadsTheirKeysAndClaims()
    {
        static string Used(string name, string graph) => $"name: {name}\ncodebaseGraph:\n{graph}steps:\n  - name: chore\n    type: orient\n";

        var files = new[]
        {
            ("flow/plain/plain.yml", Used("plain", "  mapTokens: 100\n")),
            ("flow/spelled/spelled.yml", Used("spelled", "  mapTokens: 100\n  keyNaming: [exact, camelCase]\n")),
            ("flow/snake/snake.yml", Used("snake", "  mapTokens: 100\n  keyNaming: [snake_case]\n")),
            ("flow/claims/claims.yml", Used("claims", "  mapTokens: 100\n  claims:\n    json: [.a.json, .b.json]\n")),
            ("flow/reordered/reordered.yml", Used("reordered", "  mapTokens: 100\n  claims:\n    json: [.b.json, .a.json]\n")),
        };

        static string Caller(string first, string second)
            => $"""
                name: flow
                steps:
                  - name: graph
                    type: graphify-codebase
                  - name: one
                    use: ./{first}/{first}.yml
                    useParentLimits: false
                  - name: two
                    use: ./{second}/{second}.yml
                    useParentLimits: false
                """;

        static string Differ(string first, string second)
            => $"steps 'one' and 'two' govern themselves (useParentLimits: false) by the workflows 'flow/{first}' and 'flow/{second}', which shape the run's graph differently, and the run's own workflow declares no codebaseGraph: a run has one graph, of one shape - declare it in the run's own workflow, or give the two one shape";

        Assert.Empty(UsedProblems(Caller("plain", "spelled"), files));
        Assert.Empty(UsedProblems(Caller("claims", "reordered"), files));
        Assert.Equal([Differ("plain", "snake")], UsedProblems(Caller("plain", "snake"), files));
        Assert.Equal([Differ("plain", "claims")], UsedProblems(Caller("plain", "claims"), files));
    }

    /// <summary>V52: a language the workflow names is one this build extracts, said with every one it does.</summary>
    [Fact]
    public void V52_ALanguageThisToolDoesNotExtract_IsRefused_NamingEveryOneItDoes()
    {
        var definition = Parse("""
            name: flow
            codebaseGraph:
              languages: [markdown, cobol, cobol]
            steps:
              - name: map
                type: graphify-codebase
            """);

        Assert.Equal(
            [
                "codebaseGraph.languages names 'cobol' more than once",
                $"codebaseGraph extracts 'cobol', which this tool has no extractor for; it extracts: {string.Join(", ", DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild.Languages)}",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false, files: null, languages: DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild.Languages));
    }

    /// <summary>
    /// A graph step's <c>in</c> names a create-agent step, whose agent's view it syncs, as a build's does; one that names
    /// another kind of step is refused when its workflow is checked.
    /// </summary>
    [Fact]
    public void AGraphStepsIn_NamesACreateAgentStep_AsABuildsDoes()
    {
        Assert.Empty(
            Problems("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker
              - name: map
                type: graphify-codebase
                in: make
                dependsOn: [make]
            """));

        Assert.Equal(
            ["step 'map' works in 'look', which is a orient step; a worktree is made by a create-agent step"],
            Problems("""
                name: flow
                steps:
                  - name: look
                    type: orient
                  - name: map
                    type: graphify-codebase
                    in: look
                    dependsOn: [look]
                """));
    }

    /// <summary>
    /// A step whose answer names tests, one that goes on with another's work too, gives a schema that requires them as a list: one that does not is refused. Red where an audit
    /// is let answer with none, unsaid.
    /// </summary>
    /// <param name="properties">What the schema says of its members.</param>
    /// <param name="required">The members it requires.</param>
    /// <param name="holds">Whether the step stands.</param>
    [Theory]
    [InlineData("\"tests\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}}", "\"tests\"", true)]
    [InlineData("\"tests\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}}", "", false)]
    [InlineData("\"tests\": {\"type\": \"string\"}", "\"tests\"", false)]
    public void AStepThatNamesTests_RequiresThemOfItsAnswer(string properties, string required, bool holds)
        => Assert.Equal(
            holds ? [] : ["step 'again' says namesTests: self-audit, and its schema 'schemas/audit.json' does not require 'tests' as a list; the tests it names are read there"],
            Problems(
                """
                name: default
                steps:
                  - name: audit
                    type: reason
                    agent: auditor
                    prompt: prompts/audit.md
                    outputs: schemas/audit.json
                  - name: again
                    type: reason
                    resume: audit
                    dependsOn: [audit]
                    namesTests: self-audit
                    prompt: prompts/audit.md
                    outputs: schemas/audit.json
                """,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["agents/auditor.md"] = "---\nname: auditor\ndescription: audits\n---\nYou audit.\n",
                    ["prompts/audit.md"] = "Audit it.\n",
                    ["schemas/audit.json"] = $$"""{"type": "object", "additionalProperties": false, "properties": { {{properties}} }, "required": [{{required}}]}""",
                }));

    /// <summary>
    /// A reason step files issues where it writes and begins the work: one that only reads, and one that goes on with
    /// another's work, are refused saying so. Red where the check lets either stand (WorkflowValidator).
    /// </summary>
    [Fact]
    public void AStepThatFilesIssues_Writes_AndBeginsTheWork()
    {
        static IReadOnlyList<string> Checked(string access, string again) => WorkflowValidator.Validate(Parse($$"""
            name: default
            steps:
              - name: agent
                type: create-agent
                agent: thinker
              - name: build-it
                type: reason
                agent: thinker
                in: agent
                access: {{access}}
                dependsOn: [agent]
                filesIssues: true
                prompt: prompts/think.md
                outputs: schemas/think.json
              - name: again
                type: reason
                resume: build-it
                dependsOn: [build-it]
                {{again}}
                prompt: prompts/think.md
                outputs: schemas/think.json
            """), hasCommitTemplate: false);

        Assert.DoesNotContain(Checked("write", "graph: off"), problem => problem.Contains("filesIssues", StringComparison.Ordinal));
        Assert.Contains(
            "step 'build-it' says filesIssues and only reads; an issue is filed with the work it is folded with: say access: write, and the agent it works in",
            Checked("read", "graph: off"));
        Assert.Contains(
            "step 'again' resumes 'build-it' and says filesIssues; a step that goes on with another's work files issues where that step does, and says nothing of its own",
            Checked("write", "filesIssues: true"));
    }

    /// <summary>
    /// A step that takes the run's issues stands at the flow's top level, in a workflow that has issues triaged: one in a group,
    /// or with nothing to take, is refused saying so. Red where a step an issue's fix goes through could wait for itself.
    /// </summary>
    [Fact]
    public void AStepThatTakesIssues_IsOfTheTopLevel_InAFlowThatTriagesThem()
    {
        const string Triage = """

              - name: triage
                type: reason
                agent: thinker
                raised: preExisting
                onAddress: recover
                prompt: prompts/think.md
                outputs: schemas/think.json
            """;

        static IReadOnlyList<string> Checked(string steps) => WorkflowValidator.Validate(Parse($"name: default\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n{steps}"), hasCommitTemplate: false);

        const string Taker = "  - name: notes\n    type: create-agent\n    agent: thinker\n    takesIssues: true";
        const string Inside = "  - name: stage\n    steps:\n      - name: notes\n        type: create-agent\n        agent: thinker\n        takesIssues: true";

        Assert.DoesNotContain(Checked(Taker + Triage), problem => problem.Contains("takesIssues", StringComparison.Ordinal));
        Assert.Contains(
            "step 'notes' says takesIssues, and no step is raised by pre-existing issues (raised: preExisting); there is no issue to wait for or to file",
            Checked(Taker));
        Assert.Contains(
            "step 'stage.notes' says takesIssues and is not a step of the flow's top level; it waits for every issue of the run, and a step inside one would wait for itself",
            Checked(Inside + Triage));
    }

    /// <summary>
    /// V55: a reason step's search names sources or tags of agentWebSearch, each once, none of them turned off; a step that
    /// goes on with another's work names none of its own; and where the caller gives no configuration, a name given twice
    /// alone is refused.
    /// </summary>
    [Fact]
    public void AStepsSearch_NamesSourcesOrTagsTheConfigurationHolds_EachOnce()
    {
        var search = WebSearchSourcesTests.Of("""{ "sources": { "mdn": { "enabled": false }, "learn": { "enabled": false } } }""");

        IReadOnlyList<string> Checked(string list, bool configured = true)
            => WorkflowValidator.Validate(Parse($$"""
                name: default
                steps:
                  - name: research
                    type: reason
                    agent: thinker
                    search: {{list}}
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, search: configured ? search : null);

        Assert.Empty(Checked("[qa, packages, nuget, reference]"));
        Assert.Equal(
            [
                "the search of step 'research' names 'qa' more than once",
                $"step 'research' searches 'nowhere', which is no source or tag of agentWebSearch; sources: {string.Join(", ", search.All.Select(source => source.Name))}; tags: {string.Join(", ", search.Tags)}",
                "step 'research' searches 'mdn', which is turned off (enabled: false); turn it on, or name another",
                "step 'research' searches 'docs-web', a tag none of whose sources is on: mdn",
            ],
            Checked("[qa, nowhere, mdn, docs-web, qa]"));

        // Under no configuration, the names are not checked, and a name given twice is refused.
        Assert.Empty(Checked("[nowhere, mdn]", configured: false));
        Assert.Equal(["the search of step 'research' names 'x' more than once"], Checked("[x, x]", configured: false));

        // A step that goes on with another's work asks that step's sources.
        Assert.Equal(
            ["step 'again' resumes 'research' and says search; a step that goes on with another's work asks the sources that step's search names, and names none of its own"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: research
                    type: reason
                    agent: thinker
                    search: [qa]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: again
                    type: reason
                    resume: research
                    search: [qa]
                    dependsOn: [research]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null, search: search));
    }

    /// <summary>
    /// V53 and V54: the graph a reason step asks is the run's own, made by a graphify-codebase step upstream of it - or,
    /// in the recovery and in a raised step, ended before it - and a step that goes on with another's work asks the graph that step's
    /// conversation holds, saying none of its own while it may say graphFrom and graphPromptTokens for its own pack;
    /// each key only where it does something, the tool only where its agent reads, the narrowing of reads only under it.
    /// </summary>
    [Fact]
    public void AReasonStepsGraphKeys_AreHeldToTheGraphTheRunMakes_AndToWhatEachKeyDoes()
    {
        IReadOnlyList<string> Checked(string body, Func<string, string?, string?>? files = null)
            => WorkflowValidator.Validate(Parse($$"""
                name: default
                steps:
                {{body}}
                """), hasCommitTemplate: false, files: files);

        var reason = """
                - name: look
                  type: reason
                  agent: thinker
                  prompt: prompts/think.md
                  outputs: schemas/think.json
                """;

        // With no graph made upstream, no step asks one.
        Assert.Equal(
            ["step 'look' says graph: tools, and no graphify-codebase step is upstream of it; the graph a step asks is the run's own, made upstream of it - or, in the recovery and in a raised step, ended before it"],
            Checked(reason.Replace("prompt:", "graph: tools\n  prompt:")));

        // A graphify step upstream - however far - serves every step that waits for it, directly or through another.
        Assert.Empty(Checked($$"""
                - name: codebase
                  type: graphify-codebase
                - name: between
                  type: reason
                  agent: thinker
                  dependsOn: [codebase]
                  graph: map
                  prompt: prompts/think.md
                  outputs: schemas/think.json
                {{reason.Replace("prompt:", "graph: tools\n  dependsOn: [between]\n  prompt:")}}
                """));

        // The recovery runs once the graph has ended: a graphify step declared anywhere serves it, and a step of the
        // recovery may say graphPromptTokens and graphFrom for its own pack.
        Assert.Empty(Checked($$"""
                - name: codebase
                  type: graphify-codebase
                  onFailure: recover
                {{reason}}
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: again
                      type: reason
                      agent: thinker
                      graphPromptTokens: 4000
                      graphFrom: changes
                      prompt: prompts/think.md
                      outputs: schemas/think.json
                """));

        // A step that goes on with another's work asks the graph that step's conversation holds.
        Assert.Equal(
            [
                "step 'again' resumes 'look' and says graph; a step that goes on with another's work asks the graph that step's conversation holds, and may say graphFrom and graphPromptTokens for its own pack",
                "step 'again' resumes 'look' and says graphReads; the narrowing of a step's reads is its conversation's own, begun where the step it goes on with began",
            ],
            Checked($$"""
                - name: codebase
                  type: graphify-codebase
                {{reason.Replace("prompt:", "dependsOn: [codebase]\n  prompt:")}}
                - name: again
                  type: reason
                  resume: look
                  graph: tools
                  graphReads: narrow
                  dependsOn: [look]
                  prompt: prompts/think.md
                  outputs: schemas/think.json
                """));

        // The narrowing of reads holds only under the tool, and the cap and the seed only where a pack is given.
        Assert.Equal(
            ["step 'look' says graphReads and its graph is map; the narrowing of reads holds a step's whole-file reads to the graph only where it is given the tool (graph: tools)"],
            Checked(reason.Replace("prompt:", "graph: map\n  graphReads: guide\n  dependsOn: [codebase]\n  prompt:")
                .Insert(0, "- name: codebase\n  type: graphify-codebase\n")));
        Assert.Equal(
            ["step 'look' says graphPromptTokens and no pack is given it; the cap does nothing where a step asks no graph"],
            Checked(reason.Replace("prompt:", "graph: off\n  graphPromptTokens: 2000\n  prompt:")));
        Assert.Equal(
            ["step 'look' says graphFrom and no pack is given it; where a pack starts from does nothing where a step asks no graph"],
            Checked(reason.Replace("prompt:", "graph: off\n  graphFrom: changes\n  prompt:")));

        // Where a pack is given, its seed names changes or a reason step.
        Assert.Equal(
            ["step 'look' says graphFrom: 'nowhere', which is no step an enclosing group declares"],
            Checked(reason.Replace("prompt:", "graph: map\n  graphFrom: nowhere\n  dependsOn: [codebase]\n  prompt:")
                .Insert(0, "- name: codebase\n  type: graphify-codebase\n")));
        Assert.Equal(
            ["step 'look' says graphFrom: 'built', which is a build step; a working set is what a reason step's own work leaves"],
            Checked($$"""
                - name: codebase
                  type: graphify-codebase
                - name: built
                  type: build
                {{reason.Replace("prompt:", "graph: map\n  graphFrom: built\n  dependsOn: [built, codebase]\n  prompt:")}}
                """));

        // The tool is an agent's read turned to the graph: an agent that cannot read is given the map alone.
        Assert.Equal(
            ["step 'look' says graph: tools and its agent does not read; the graph tool is an agent's read turned to the graph, and an agent that cannot read is given the map alone"],
            Checked($$"""
                - name: codebase
                  type: graphify-codebase
                {{reason.Replace("prompt:", "graph: tools\n  dependsOn: [codebase]\n  prompt:")}}
                """, files: (path, owner) => owner is null && path == "agents/thinker.md" ? "---\nname: thinker\ndescription: Writes.\ncapabilities: [write]\n---\nYou write." : null));
    }

    /// <summary>
    /// A ring of resumes - two steps each going on with the other's work - is refused, and the graph rules that walk a
    /// step's chain of work walk it through its one owner (<see cref="ResumeChain.Root"/>), which stops at the ring: the
    /// check answers, where a walk of its own would follow the ring for ever and take every byte the process has.
    /// </summary>
    [Fact]
    public async Task ARingOfResumes_IsRefused_AndTheGraphRulesWalkItNoFurtherThanItsOwner()
    {
        var problems = await Task.Run(
            () => WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: a
                    type: reason
                    resume: b
                    graphPromptTokens: 100
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: b
                    type: reason
                    resume: a
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null),
            TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "step 'a' resumes 'b', which is declared after it; work cannot be gone on with before it is begun",
                "step 'a' says graphPromptTokens and no pack is given it; the cap does nothing where a step asks no graph",
            ],
            problems);
    }

    /// <summary>
    /// A step that goes on with another's work is judged by the graph the run gives it - the mode of the step its chain
    /// began with - so a cap it says where that step says graph: off is a key that does nothing, refused as one.
    /// </summary>
    [Fact]
    public void AResumingStepsGraphKeys_AreJudgedByTheModeOfTheStepItsChainBeganWith()
    {
        Assert.Equal(
            ["step 'mend' says graphPromptTokens and no pack is given it; the cap does nothing where a step asks no graph"],
            WorkflowValidator.Validate(Parse("""
                name: default
                steps:
                  - name: codebase
                    type: graphify-codebase
                  - name: implement
                    type: reason
                    agent: thinker
                    graph: off
                    dependsOn: [codebase]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: mend
                    type: reason
                    resume: implement
                    graphPromptTokens: 500
                    dependsOn: [implement]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null));
    }

    /// <summary>
    /// graphFrom's own words - task, the default, and changes - are taken as the seeds they name, and are the same set the
    /// help lists and the serving reads (<see cref="WorkflowStep.GraphFromWords"/>); a step named like one cannot be named
    /// as a seed, for the word means the seed, and is refused saying so rather than seeding from the word in silence.
    /// </summary>
    [Fact]
    public void GraphFromsOwnWords_AreSeeds_AndAStepNamedLikeOneIsRefusedAsASeed()
    {
        IReadOnlyList<string> Checked(string from, string named)
            => WorkflowValidator.Validate(Parse($$"""
                name: default
                steps:
                  - name: codebase
                    type: graphify-codebase
                  - name: {{named}}
                    type: reason
                    agent: thinker
                    dependsOn: [codebase]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: look
                    type: reason
                    agent: thinker
                    graphFrom: {{from}}
                    dependsOn: [{{named}}]
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """), hasCommitTemplate: false, files: null);

        Assert.Equal(["task", "changes"], WorkflowStep.GraphFromWords);
        Assert.Empty(Checked("task", "implement"));
        Assert.Empty(Checked("changes", "implement"));
        Assert.Empty(Checked("implement", "implement"));
        Assert.Equal(
            ["step 'look' says graphFrom: 'task', which is the pack's own seed and names the reason step 'task' too; a step named task or changes cannot seed a pack - rename it to seed from it"],
            Checked("task", "task"));
        Assert.Equal(
            ["step 'look' says graphFrom: 'changes', which is the pack's own seed and names the reason step 'changes' too; a step named task or changes cannot seed a pack - rename it to seed from it"],
            Checked("changes", "changes"));
    }

    /// <summary>
    /// A workflow's texts (<c>texts:</c>) are read in a prompt by their name alone - <c>{text.&lt;name&gt;}</c> with
    /// nothing under it - where the workflow declares the name, and nowhere but a reason step's prompt and the
    /// advisor's: prose for an agent, as the bar for recommendations is.
    /// </summary>
    [Fact]
    public void ATextIsReadInAPromptByItsName_WhereTheWorkflowDeclaresIt()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/think.md"] = "Close the class at its one home:\n{text.closure}\n",
            ["prompts/barred.md"] = "The run's bar:\n{text.barred}\n",
            ["prompts/dotted.md"] = "Dotted:\n{text.a.b}\n",
            ["prompts/bare.md"] = "Bare:\n{text}\n",
            ["prompts/indexed.md"] = "Indexed:\n{text.closure[0]}\n",
        };

        string Definition(string prompt)
            => $$"""
                name: default
                texts:
                  closure: texts/closure.md
                steps:
                  - name: think
                    type: reason
                    agent: thinker
                    prompt: {{prompt}}
                    outputs: schemas/think.json
                """;

        Assert.Empty(WorkflowValidator.Validate(Parse(Definition("prompts/think.md")), hasCommitTemplate: false, (path, owner) => files.GetValueOrDefault(path)));

        Assert.Equal(
            ["step 'think' prompt 'prompts/barred.md' line 2 reads 'text.barred', and the workflow 'default' declares no text 'barred'"],
            WorkflowValidator.Validate(Parse(Definition("prompts/barred.md")), hasCommitTemplate: false, (path, owner) => files.GetValueOrDefault(path)));

        Assert.Equal(
            ["step 'think' prompt 'prompts/dotted.md' line 2 reads 'text.a.b', and a text is read by its name alone: {text.<name>} with nothing under it"],
            WorkflowValidator.Validate(Parse(Definition("prompts/dotted.md")), hasCommitTemplate: false, (path, owner) => files.GetValueOrDefault(path)));

        Assert.Equal(
            ["step 'think' prompt 'prompts/bare.md' line 2 reads 'text', and a text is read by its name alone: {text.<name>} with nothing under it"],
            WorkflowValidator.Validate(Parse(Definition("prompts/bare.md")), hasCommitTemplate: false, (path, owner) => files.GetValueOrDefault(path)));

        // An index after a declared text's name is refused as the fill refuses it, read with its index kept.
        Assert.Equal(
            ["step 'think' prompt 'prompts/indexed.md' line 2 reads 'text.closure[0]', and a text is read by its name alone: {text.<name>} with nothing under it"],
            WorkflowValidator.Validate(Parse(Definition("prompts/indexed.md")), hasCommitTemplate: false, (path, owner) => files.GetValueOrDefault(path)));

        // A step's own key reads no text: the run's names are its world, prose is a prompt's.
        Assert.Equal(
            ["'think.when' reads 'text.closure': a workflow's texts are prose for an agent, and only a reason step's prompt and the advisor's read them"],
            Problems("""
                name: default
                texts:
                  closure: texts/closure.md
                steps:
                  - name: think
                    type: reason
                    agent: thinker
                    when: '{text.closure}'
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """, files));
    }

    /// <summary>
    /// A placeholder is checked as the fill parses it, by the expression grammar: one the grammar refuses - an index that is
    /// no whole number, under any root, a text's and the run's among them - is refused where the definition is loaded, in the
    /// grammar's own words, in a reason step's prompt, the advisor's, a template key and an expression's own braces alike,
    /// never thrown out of the check nor let pass to fail the run where it is filled; and one that parses is checked path by
    /// path, on either side of a ??, so each path meets its own root's rules - an undeclared text on the right is refused as
    /// one - and a ?? placeholder whose every path holds is refused under no root. Red where the check reads a placeholder
    /// whole as one dotted name.
    /// </summary>
    [Fact]
    public void APlaceholder_IsCheckedAsTheFillParsesIt_RefusedInTheGrammarsWords_OrReadPathByPath()
    {
        const string Index = "is not written whole: the index at column 5 is not a whole number from 0, written in digits alone with no leading zero";

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/think.md"] = "Think.\n",
            ["prompts/lettered.md"] = "Lettered:\n{text[x]}\n",
            ["prompts/padded.md"] = "Padded:\n{text[01]}\n",
            ["prompts/either.md"] = "Either:\n{item ?? text.nope}\n",
            ["prompts/both.md"] = "Both:\n{item ?? text.closure}\n",
            ["prompts/advise.md"] = "Advise.\n",
            ["prompts/advise-lettered.md"] = "{question.problem}\n{text[x]}\n",
            ["prompts/advise-either.md"] = "{question.problem ?? text.closure}\n",
        };

        IReadOnlyList<string> Checked(string prompt, string advise = "prompts/advise.md", string message = "'done'", string? when = null)
            => WorkflowValidator.Validate(
                Parse($$"""
                    name: default
                    texts:
                      closure: texts/closure.md
                    advisor:
                      agent: advisor
                      prompt: {{advise}}
                      tier: best
                    steps:
                      - name: orient
                        type: orient
                      - name: check
                        type: validate-plan
                        items: 'orient.dirtyPaths'
                      - name: items
                        forEach: 'check.items'
                        steps:
                          - name: think
                            type: reason
                            agent: thinker
                            prompt: {{prompt}}
                            outputs: schemas/think.json
                      - name: keep
                        type: commit
                        dependsOn: [orient]
                        message: {{message}}
                    """ + (when is null ? string.Empty : $"\n    when: \"{when}\"")),
                hasCommitTemplate: false,
                (path, owner) => files.GetValueOrDefault(path));

        Assert.Empty(Checked("prompts/think.md"));

        // An index the grammar refuses under a text's root, in a reason step's prompt and in the advisor's: refused in its
        // words, where the check once indexed a name the read did not have.
        Assert.Equal([$"step 'items.think' prompt 'prompts/lettered.md' line 2 reads 'text[x]', which {Index}"], Checked("prompts/lettered.md"));
        Assert.Equal([$"step 'items.think' prompt 'prompts/padded.md' line 2 reads 'text[01]', which {Index}"], Checked("prompts/padded.md"));
        Assert.Equal([$"advisor prompt 'prompts/advise-lettered.md' line 2 reads 'text[x]', which {Index}"], Checked("prompts/think.md", advise: "prompts/advise-lettered.md"));

        // Under the run's root and any other, in a template key: refused at the check, never left for the fill to refuse.
        Assert.Equal(
            [
                "'keep.message' reads 'run[x]', which is not written whole: the index at column 4 is not a whole number from 0, written in digits alone with no leading zero",
                $"'keep.message' reads 'plan[x]', which {Index}",
            ],
            Checked("prompts/think.md", message: "'{run[x]} and {plan[x]}'"));

        // A placeholder inside an expression is read by the run as the one path it names: one the grammar refuses is refused in
        // its words, and one that parses as no single path is refused for that.
        Assert.Equal(
            ["'keep.when' reads 'run[x]', which names no path: the index at column 4 is not a whole number from 0, written in digits alone with no leading zero"],
            Checked("prompts/think.md", when: "{run[x]} == 'a'"));
        Assert.Equal(
            ["'keep.when' reads 'run.name ?? run.failed', which names no path"],
            Checked("prompts/think.md", when: "{run.name ?? run.failed} == 'a'"));

        // A literal in a template's braces names no path and reads nothing: the fill writes it, and the check passes it.
        Assert.Empty(Checked("prompts/think.md", message: "'{true}'"));

        // Each side of a ?? meets its own root's rules: the undeclared text on the right is refused as a text...
        Assert.Equal(
            ["step 'items.think' prompt 'prompts/either.md' line 2 reads 'text.nope', and the workflow 'default' declares no text 'nope'"],
            Checked("prompts/either.md"));

        // ...and a ?? whose every path holds is refused under no root, in a step's prompt and in the advisor's.
        Assert.Empty(Checked("prompts/both.md"));
        Assert.Empty(Checked("prompts/think.md", advise: "prompts/advise-either.md"));
    }

    /// <summary>
    /// The definition a placeholder row reads: a reason step whose schema holds a list of objects, a reason step after it
    /// asked with the prompt given, and a commit after both whose message is the template given.
    /// </summary>
    /// <param name="prompt">The prompt file the second reason step is asked with.</param>
    /// <param name="message">The commit's message.</param>
    /// <param name="when">The commit's <c>when</c>; none where null.</param>
    private static IReadOnlyList<string> PlaceholderChecked(string prompt, string message, string? when = null)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/plan.md"] = "Plan.\n",
            ["prompts/think.md"] = "Think.\n",
            ["prompts/apart.md"] = "Apart:\n{any(plan.findings, it.ok)}\n{it.ok}\n",
            ["prompts/joined.md"] = "Joined:\n{any(plan.findings, it.ok) ?? it.ok}\n",
            ["prompts/listed.md"] = "Listed:\n{any(it.findings, it.ok)}\n",
            ["prompts/joins.md"] = "Joins:\n{empty(input.target) || nowhere.x}\n{empty(input.target) || input.target}\n{input.target | text}\n",
            ["prompts/operators.md"] = "Operators:\n{!input.target}\n{orient.dirtyPaths == 'a'}\n",
            ["prompts/indexed.md"] = "Indexed:\n{plan.findings[0].file}\n{plan.findings[0].nope}\n",
            ["schemas/plan.json"] = """
                {"type":"object","additionalProperties":false,"properties":{
                  "findings":{"type":"array","items":{"type":"object","additionalProperties":false,"properties":{"file":{"type":"string"},"ok":{"type":"boolean"},"notes":{"type":"array","items":{"type":"string"}}}}}}}
                """,
        };

        return WorkflowValidator.Validate(
            Parse($$"""
                name: default
                inputs:
                  - name: target
                steps:
                  - name: orient
                    type: orient
                  - name: plan
                    type: reason
                    agent: thinker
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: think
                    type: reason
                    agent: thinker
                    dependsOn: [orient, plan]
                    prompt: {{prompt}}
                    outputs: schemas/think.json
                  - name: checks
                    steps:
                      - name: inner
                        type: orient
                  - name: keep
                    type: commit
                    dependsOn: [orient, plan, checks]
                    message: '{{message}}'{{(when is null ? string.Empty : $"\n    when: \"{when}\"")}}
                """),
            hasCommitTemplate: false,
            (path, owner) => files.GetValueOrDefault(path));
    }

    /// <summary>
    /// An index written before the name it was to follow is refused where the definition is checked, in a template and in an
    /// expression alike, as the run finds nothing there: an input and a param named by no name, a group's member past an index
    /// of the group, a step after <c>previous</c> past one. Red where a read's names are taken with its indexes left out,
    /// which finds the name past the index.
    /// </summary>
    [Fact]
    public void AnIndexBeforeTheNameItFollows_IsRefused_InATemplateAndInAnExpression()
    {
        const string Group = "group 'checks' gathers nothing: its steps are read by their own names";

        Assert.Equal(
            [
                "'keep.message' reads 'input[0].target', which names no input; read 'input.<name>'",
                "'keep.message' reads 'input[0].target.x', which names no input; read 'input.<name>'",
                "'keep.message' reads 'param[0].x', which names no param; read 'param.<name>'",
                $"'keep.message' reads 'checks[0].inner.branch', and {Group}",
            ],
            PlaceholderChecked("prompts/think.md", "{input[0].target} {input[0].target.x} {param[0].x} {checks[0].inner.branch}"));

        Assert.Equal(
            ["'keep.when' reads 'input[0].target', which names no input; read 'input.<name>'"],
            PlaceholderChecked("prompts/think.md", "done", when: "input[0].target == 'a'"));
        Assert.Equal(
            [$"'keep.when' reads 'checks[0].inner.branch', and {Group}"],
            PlaceholderChecked("prompts/think.md", "done", when: "checks[0].inner.branch == 'a'"));
        Assert.Empty(PlaceholderChecked("prompts/think.md", "{checks.inner.branch}", when: "checks.inner.branch == 'a'"));

        Assert.Equal(
            ["'loop.reads.when' reads 'previous[0].inner.branch', whose 'previous' names a step's work; say which one: read 'previous.<step>'"],
            Problems("""
                name: default
                steps:
                  - name: loop
                    repeat:
                      until: "inner.branch == 'a'"
                      maxIterations: 2
                    steps:
                      - name: inner
                        type: orient
                      - name: reads
                        type: orient
                        when: "previous[0].inner.branch == 'a'"
                """));
    }

    /// <summary>
    /// An <c>any(...)</c>'s list is read before any member of it is, so an <c>it</c> in it names nothing and is refused where the
    /// definition is checked - in a message, a prompt and a <c>when</c> alike - as the run refuses it; one in the list of an
    /// <c>any(...)</c> within another's test names that test's member. Red where every read of the call is taken for one of
    /// its test.
    /// </summary>
    [Fact]
    public void ItInTheListOfAnAny_IsRefused_UnlessTheCallSitsInAnothersTest()
    {
        const string Outside = "reads 'it.findings', whose 'it' names the member an any(...) test reads, and this read is in none";

        Assert.Equal([$"'keep.message' {Outside}"], PlaceholderChecked("prompts/think.md", "{any(it.findings, it.ok)}"));
        Assert.Equal([$"step 'think' prompt 'prompts/listed.md' line 2 {Outside}"], PlaceholderChecked("prompts/listed.md", "done"));
        Assert.Equal([$"'keep.when' {Outside}"], PlaceholderChecked("prompts/think.md", "done", when: "any(it.findings, it.ok)"));
        Assert.Empty(PlaceholderChecked("prompts/think.md", "{any(plan.findings, any(it.notes, it == \"a\"))}", when: "any(plan.findings, any(it.notes, it == 'a'))"));
    }

    /// <summary>
    /// A placeholder in an <c>any(...)</c>'s test is typed where it stands: its <c>it</c> is an item of the list, so a member the
    /// items do not hold is refused where the definition is checked, as the bare name is, and one they hold is taken. Red where
    /// a placeholder's path is typed apart from the call around it, which leaves the run to refuse it.
    /// </summary>
    [Fact]
    public void APlaceholderInAnAnysTest_IsTypedAsAnItemOfTheList()
    {
        const string Nope = "'keep.when' reads 'it.nope', and each item of 'plan.findings' has no property 'nope'";

        Assert.Equal([Nope], PlaceholderChecked("prompts/think.md", "done", when: "any(plan.findings, {it.nope} == 'a')"));
        Assert.Equal([Nope], PlaceholderChecked("prompts/think.md", "done", when: "any(plan.findings, it.nope == 'a')"));
        Assert.Empty(PlaceholderChecked("prompts/think.md", "done", when: "any(plan.findings, {it.file} == 'a')"));
    }

    /// <summary>
    /// A handler reads of its <c>source</c> what the run gives there, and nothing else: the output of the step whose ending
    /// raised it and the engine's facts of that ending, whatever the output's schema closes - never a step inside the
    /// source, nor its <c>latest</c> or its <c>assumptions</c>, which the run gives none of. A name the output holds as well
    /// as the engine is the output's, typed as its schema or its gather says, save the facts that always stand. Read whole
    /// it is an object, though the source yielded nothing. Red where a source is typed as a read of the step by its name, or
    /// the engine's fact is taken whatever the output holds.
    /// </summary>
    [Theory]
    [InlineData("plan", "source.step == 'plan' && !empty(source.title) && !empty(source.runDirectory) && source.outcome == 'failed'", null)]
    [InlineData("plan", "!empty(source.findings) && empty(source.joined) && source.joinedTo.id != 'x' && empty(source.direction)", null)]
    [InlineData("plan", "!empty(source.latest)", "reads 'source.latest', and the schema 'schemas/plan.json' of step 'plan' has no property 'latest'")]
    [InlineData("plan", "!empty(source.assumptions)", "reads 'source.assumptions', and the schema 'schemas/plan.json' of step 'plan' has no property 'assumptions'")]
    [InlineData("plan", "source.step.name == 'x'", "reads 'source.step.name', and the engine's fact 'step' of step 'plan' says 'source.step' is a text, which has no property 'name'")]
    [InlineData("plan", "source.text.summary == 'x'", null)]
    [InlineData("plan", "source.text.nope == 'x'", "reads 'source.text.nope', and the schema 'schemas/plan.json' of step 'plan' has no property 'nope' in 'source.text'")]
    [InlineData("plan", "source.findings[0].nope == 'x'", "reads 'source.findings[0].nope', and the schema 'schemas/plan.json' of step 'plan' says 'source.findings[0]' is a text, which has no property 'nope'")]
    [InlineData("review", "any(source.text, it.summary == 'x')", null)]
    [InlineData("checks", "!empty(source)", null)]
    [InlineData("checks", "source.text.summary == 'x'", "reads 'source.text.summary', and the engine's fact 'text' of step 'checks' says 'source.text' is a text, which has no property 'summary'")]
    [InlineData("checks", "source.step == 'checks' && empty(source.red)", null)]
    [InlineData("checks", "!empty(source.inner.branch)", "reads 'source.inner.branch', and 'source' holds what 'checks' itself yielded and how it ended, never a step inside it: have the group gather what 'inner' found")]
    public void AHandlersSource_IsReadByWhatTheRunGivesThere(string source, string when, string? refusal)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/plan.md"] = "Plan.\n",
            ["schemas/plan.json"] = """{"type":"object","additionalProperties":false,"properties":{"findings":{"type":"array","items":{"type":"string"}},"text":{"type":"object","additionalProperties":false,"properties":{"summary":{"type":"string"}}}}}""",
        };

        Assert.Equal(
            refusal is null ? [] : [$"'after.when' {refusal}"],
            Problems(
                $$"""
                name: default
                steps:
                  - name: plan
                    type: reason
                    agent: thinker
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: checks
                    steps:
                      - name: inner
                        type: orient
                  - name: review
                    gather: [text]
                    steps:
                      - name: look
                        type: reason
                        agent: thinker
                        prompt: prompts/plan.md
                        outputs: schemas/plan.json
                  - name: after
                    type: orient
                    on:
                      step: {{source}}
                      outcome: failure
                    when: "{{when}}"
                """,
                files));
    }

    /// <summary>
    /// The run makes what <c>source</c> reads by the table the check types it by: a fact that always stands is the engine's
    /// whatever the output holds, an issue's stands over the output's where there is an issue, and every other is the
    /// output's where it holds one.
    /// </summary>
    [Fact]
    public void ASourcesFacts_StandBesideItsOutput_AsTheTableSays()
    {
        static JsonNode? Fact(string name) => $"fact {name}";
        static string Text(JsonObject facts, string name) => facts[name]!.GetValue<string>();

        var output = new JsonObject { ["title"] = "own title", ["step"] = "own step", ["text"] = "own text", ["sha"] = "abc" };

        var failed = FlowSourceFacts.Of(output, issue: false, Fact);
        var issue = FlowSourceFacts.Of(output, issue: true, Fact);

        Assert.Equal(("own title", "fact step", "own text", "abc", "fact red"), (Text(failed, "title"), Text(failed, "step"), Text(failed, "text"), Text(failed, "sha"), Text(failed, "red")));
        Assert.Equal(("fact title", "fact step", "own text"), (Text(issue, "title"), Text(issue, "step"), Text(issue, "text")));
        Assert.Equal(FlowSourceFacts.All.Select(fact => fact.Name), FlowSourceFacts.Of(null, issue: false, Fact).Select(member => member.Key));
    }

    /// <summary>
    /// A placeholder in an expression is held to what holds the path it names, as a template's is: a member no schema holds is
    /// refused exactly as the bare path is, and a run fact, which a template reads and an expression does not, is taken in
    /// braces. Red where only a placeholder's <c>it</c> is typed, or its path is read as an expression's own.
    /// </summary>
    [Fact]
    public void APlaceholderInAnExpression_IsHeldToWhatHoldsItsPath_AsATemplatesIs()
    {
        const string Nope = "'keep.when' reads 'plan.nope', and the schema 'schemas/plan.json' of step 'plan' has no property 'nope'";

        Assert.Equal([Nope], PlaceholderChecked("prompts/think.md", "done", when: "{plan.nope} == 'a'"));
        Assert.Equal([Nope], PlaceholderChecked("prompts/think.md", "done", when: "plan.nope == 'a'"));
        Assert.Empty(PlaceholderChecked("prompts/think.md", "done", when: "{os} == 'linux'"));
    }

    /// <summary>
    /// A read of <c>it</c> outside every <c>any(...)</c> is refused, in the words of <c>it</c>'s rule, though the same path is
    /// read inside one - in two placeholders of one prompt and on the two sides of one placeholder alike: each read is given
    /// once by its name and whether it sits in an any(...) test (<see cref="WorkflowExpressions.Read.Given"/>), never passed
    /// over for the other. Red where reads are given once by their name alone.
    /// </summary>
    [Fact]
    public void AReadOfItOutsideEveryAny_IsRefused_ThoughTheSamePathIsReadInsideOne()
    {
        const string Outside = "reads 'it.ok', whose 'it' names the member an any(...) test reads, and this read is in none";

        Assert.Empty(PlaceholderChecked("prompts/think.md", "{any(plan.findings, it.ok)}"));
        Assert.Equal([$"step 'think' prompt 'prompts/apart.md' line 3 {Outside}"], PlaceholderChecked("prompts/apart.md", "done"));
        Assert.Equal([$"step 'think' prompt 'prompts/joined.md' line 2 {Outside}"], PlaceholderChecked("prompts/joined.md", "done"));
        Assert.Equal([$"'keep.message' {Outside}"], PlaceholderChecked("prompts/think.md", "{any(plan.findings, it.ok) ?? it.ok}"));
    }

    /// <summary>
    /// A placeholder that parses to an expression is typed whole, as the fill reads it, by the one typing of an expression
    /// (<see cref="FlowExpression.TypeOf"/>): an operator given what it does not take - ! over a text, == over a list - is
    /// refused where the definition is checked, in a commit's message and in a prompt alike, never left for the fill to refuse
    /// mid-run. Red where a placeholder is typed path by path alone.
    /// </summary>
    [Fact]
    public void APlaceholdersOperators_AreHeldToWhatTheyTake_WhereTheDefinitionIsChecked()
    {
        const string Not = "reads '!input.target', whose expression applies ! to 'input.target', which is a text; ! takes a boolean, and nothing is read as true or as false but true and false";
        const string Compared = "reads 'orient.dirtyPaths == \"a\"', whose expression compares 'orient.dirtyPaths', which is a list, with ==; == compares two scalars, or null, and a list or an object is never one";

        Assert.Equal(
            [$"'keep.message' {Not}", $"'keep.message' {Compared}"],
            PlaceholderChecked("prompts/think.md", "{!input.target} and {orient.dirtyPaths == \"a\"}"));

        Assert.Equal(
            [
                $"step 'think' prompt 'prompts/operators.md' line 2 {Not}",
                $"step 'think' prompt 'prompts/operators.md' line 3 {Compared.Replace("\"a\"", "'a'", StringComparison.Ordinal)}",
            ],
            PlaceholderChecked("prompts/operators.md", "done"));

        // What the operators take, they are given: nothing is refused.
        Assert.Empty(PlaceholderChecked("prompts/think.md", "{!empty(input.target)} and {orient.branch == \"a\"}"));
    }

    /// <summary>
    /// A placeholder's <c>||</c> joins as an expression's does, both its sides read and held to what the operator takes: a name
    /// no step holds and a text on its right are refused where the definition is checked, and a single <c>|</c>, which is no
    /// operator, in the grammar's words - in a commit's message and in a prompt alike. Red where what a placeholder's braces
    /// hold is cut at its first <c>|</c> and the rest dropped unsaid.
    /// </summary>
    [Fact]
    public void APlaceholdersJoin_IsReadOnBothSides_AndASinglePipeIsRefused()
    {
        static string Nowhere(string reader) => $"reads 'nowhere.x', which no step before '{reader}', no input and no param provides";
        const string Joined = "reads 'empty(input.target) || input.target', whose expression joins 'input.target', which is a text, with ||; || joins booleans, and nothing is read as true or as false but true and false";
        const string Piped = "reads 'input.target | text', which is not written whole: column 14: '|' is not part of an expression";

        Assert.Equal(
            [$"'keep.message' {Nowhere("keep")}", $"'keep.message' {Joined}", $"'keep.message' {Piped}"],
            PlaceholderChecked("prompts/think.md", "{empty(input.target) || nowhere.x} {empty(input.target) || input.target} {input.target | text}"));

        Assert.Equal(
            [
                $"step 'think' prompt 'prompts/joins.md' line 2 {Nowhere("think")}",
                $"step 'think' prompt 'prompts/joins.md' line 3 {Joined}",
                $"step 'think' prompt 'prompts/joins.md' line 4 {Piped}",
            ],
            PlaceholderChecked("prompts/joins.md", "done"));

        Assert.Empty(PlaceholderChecked("prompts/think.md", "{empty(input.target) || orient.branch == \"a\"}"));
    }

    /// <summary>
    /// A placeholder's path is walked by its indexes as items, as the fill walks it and an expression's path is typed: a
    /// member of an item of a list a schema holds is read, and one the items do not hold is refused, in a commit's message
    /// and in a prompt alike. Red where a placeholder's names are walked as keys with its indexes dropped, which refuses the
    /// member as one of the list.
    /// </summary>
    [Fact]
    public void APlaceholdersIndexes_AreWalkedAsItems_AsTheFillWalksThem()
    {
        const string Nope = "reads 'plan.findings[0].nope', and the schema 'schemas/plan.json' of step 'plan' has no property 'nope' in 'plan.findings[0]'";

        Assert.Empty(PlaceholderChecked("prompts/think.md", "{plan.findings[0].file}"));
        Assert.Equal([$"'keep.message' {Nope}"], PlaceholderChecked("prompts/think.md", "{plan.findings[0].file} {plan.findings[0].nope}"));
        Assert.Equal([$"step 'think' prompt 'prompts/indexed.md' line 3 {Nope}"], PlaceholderChecked("prompts/indexed.md", "done"));
    }

    /// <summary>
    /// A repeat that decides after a step (<c>decideAfter</c>) names one of the group's own that the schedule draws in
    /// the course of an iteration: a step that never runs there - no step at all, a handler - would leave the loop's
    /// decision unread.
    /// </summary>
    [Fact]
    public void ARepeatDecidesAfterAStepOfItsOwn_ThatTheScheduleDraws()
    {
        Assert.Equal(
            ["group 'fix' decides after 'nope', which is no step of the group it repeats"],
            Problems("""
                name: default
                steps:
                  - name: fix
                    repeat:
                      until: "review.outcome == 'done'"
                      maxIterations: 3
                      decideAfter: nope
                    steps:
                      - name: review
                        type: orient
                """));

        Assert.Equal(
            ["group 'fix' decides after 'mend', which never runs in the course of an iteration - a handler - so the loop would read its decision nowhere; name a step the schedule draws"],
            Problems("""
                name: default
                steps:
                  - name: fix
                    repeat:
                      until: "review.outcome == 'done'"
                      maxIterations: 3
                      decideAfter: mend
                    steps:
                      - name: review
                        type: orient
                      - name: mend
                        on:
                          step: review
                          outcome: failure
                        type: orient
                """));

        // A step of the group, drawn in its course: no problem.
        Assert.Empty(Problems("""
            name: default
            steps:
              - name: fix
                repeat:
                  until: "review.outcome == 'done'"
                  maxIterations: 3
                  decideAfter: review
                steps:
                  - name: review
                    type: orient
            """));
    }

    /// <summary>
    /// V64: a repeat that decides after one of its steps reads its until, its blocking and its leftover where that step
    /// ends, so they read of the iteration only the deciding step and the steps it waits for - a step after it, or beside
    /// it, may not have run by then, and would read nothing.
    /// </summary>
    [Fact]
    public void ADecisionReadAtAStep_ReadsOnlyThatStepAndWhatItWaitsFor()
    {
        Assert.Equal(
            [
                "'fix.repeat.until' reads 'lint.outcome', and 'fix.lint' is neither 'review' nor a step it waits for: the loop decides where 'review' ends (decideAfter), and 'lint' may not have run by then - read what 'review' found, or what a step it waits for found",
                "'fix.repeat.blocking' reads 'revise.outcome', and 'fix.revise' is neither 'review' nor a step it waits for: the loop decides where 'review' ends (decideAfter), and 'revise' may not have run by then - read what 'review' found, or what a step it waits for found",
                "'fix.repeat.leftover' reads 'revise.outcome', and 'fix.revise' is neither 'review' nor a step it waits for: the loop decides where 'review' ends (decideAfter), and 'revise' may not have run by then - read what 'review' found, or what a step it waits for found",
            ],
            Problems(Decided("lint.outcome == 'done' && scope.outcome == 'done'", "revise.outcome == 'failed'", "revise.outcome")));

        // The deciding step, and a step it waits for, have both ended where the loop decides.
        Assert.Empty(Problems(Decided("review.outcome == 'done' && scope.outcome == 'done'", "scope.outcome == 'failed'", "review.outcome")));

        static string Decided(string until, string blocking, string leftover)
            => $$"""
                name: default
                steps:
                  - name: fix
                    repeat:
                      until: "{{until}}"
                      rounds: 2
                      blocking: "{{blocking}}"
                      decideAfter: review
                      leftover: '{{leftover}}'
                    steps:
                      - name: scope
                        type: orient
                      - name: review
                        type: orient
                        dependsOn: [scope]
                      - name: lint
                        type: orient
                        dependsOn: [review]
                      - name: revise
                        type: orient
                        dependsOn: [review]
                """;
    }

    /// <summary>
    /// V65: where a loop decides after one of its steps, every other step of the iteration runs before it - is one it
    /// waits for - or after it, waiting for it, as a handler of its ending does: the iteration ends where the loop ends
    /// there, and a step ordered neither way could still be running beside it, in an iteration that has ended.
    /// </summary>
    [Fact]
    public void EveryOtherStepOfADecidedIteration_RunsBeforeTheDecidingStepOrAfterIt()
    {
        Assert.Equal(
            [
                "group 'fix' decides after 'review', and its step 'lint' neither waits for it nor is waited for by it: the loop may end where 'review' ends while 'lint' still runs beside it - make 'review' wait for it, or make it wait for 'review'",
                "group 'fix' decides after 'review', and its step 'patch' neither waits for it nor is waited for by it: the loop may end where 'review' ends while 'patch' still runs beside it - make 'review' wait for it, or make it wait for 'review'",
            ],
            Problems("""
                name: default
                steps:
                  - name: fix
                    repeat:
                      until: "review.outcome == 'done'"
                      maxIterations: 3
                      decideAfter: review
                    steps:
                      - name: review
                        type: orient
                      - name: lint
                        type: orient
                      - name: mend
                        type: orient
                        on:
                          step: review
                          outcome: failure
                      - name: patch
                        type: orient
                        on:
                          step: lint
                          outcome: failure
                      - name: later
                        type: orient
                        dependsOn: [review]
                """));
    }

    /// <summary>
    /// The policy a step of a used workflow reads from a step-kind input is the one its use fills it with, in every rule
    /// that weighs one: a reasoning step under a group whose onFailure the use fills with recover is never recovered, the
    /// run's recovery is given a failure by such a use, and recoveryBound is raised where the fill is recover.
    /// </summary>
    [Fact]
    public void APolicyAUseFillsWithRecover_IsWeighedAsRecover()
    {
        Assert.Equal(
            ["step 'part.build.think' is a reasoning step, and its failure would go to the recovery by the onFailure of 'part.build', '{input.failTo}' filled with 'recover' by 'part'; a reasoning step is never recovered - say pause on it"],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                    with:
                      failTo: recover
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                """,
                ("flow/part/part.yml", """
                    name: part
                    inputs:
                      - name: failTo
                        kind: step
                        required: true
                    steps:
                      - name: build
                        onFailure: '{input.failTo}'
                        answers:
                          recoveryBound: abort
                        steps:
                          - name: think
                            type: reason
                            agent: thinker
                            prompt: prompts/think.md
                            outputs: schemas/think.json
                          - name: check
                            type: orient
                    """)));
    }

    /// <summary>
    /// A step of a used workflow whose when reads one of its inputs alone is held off - free of waiting for the agent it
    /// works in - only where the use's fill closes that gate; where the fill opens it the step starts as any step does,
    /// beside the agent's making, and waits for the agent as any step must.
    /// </summary>
    [Fact]
    public void AStepGatedByAnInput_IsHeldOffOnlyWhereItsUseClosesTheGate()
    {
        const string Part = """
            name: part
            inputs:
              - name: tests
                kind: value
                required: true
            steps:
              - name: maker
                type: create-agent
                agent: implementer
              - name: chore
                type: test
                in: maker
                when: 'input.tests'
            """;

        Assert.Equal(
            ["step 'part.chore' works in the agent 'part.maker' makes, and does not wait for it: name 'maker', or a step that depends on it, under dependsOn - a step that works in or on an agent starts once the agent is made"],
            UsedProblems(Caller("'true'"), ("flow/part/part.yml", Part)));

        Assert.Empty(UsedProblems(Caller("'false'"), ("flow/part/part.yml", Part)));

        static string Caller(string tests)
            => $"""
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                    with:
                      tests: {tests}
                """;
    }

    /// <summary>
    /// V46 for a step of a used workflow gated by one of its inputs: one whose use closes the gate never runs, and what
    /// it would read of a piece is read by nothing; one whose use opens it runs outside the work-item group, where no
    /// piece is there to read, and is refused as any such step is.
    /// </summary>
    [Fact]
    public void APieceReadOfAStepGatedByAnInput_IsHeldOffOnlyWhereItsUseClosesTheGate()
    {
        const string Part = """
            name: part
            inputs:
              - name: open
                kind: value
                required: true
            steps:
              - name: peek
                type: pause
                when: 'input.open'
                question: 'the piece is {piece.kind}'
                options: [continue]
            """;

        Assert.Equal(
            ["'elsewhere.peek.question' reads 'piece.kind', whose 'piece' is the part of a plan update a work item carries, and 'elsewhere.peek' is no step of the work-item group 'items'"],
            UsedProblems(WithAUse("'true'"), ("flow/part/part.yml", Part)));

        Assert.Empty(UsedProblems(WithAUse("'false'"), ("flow/part/part.yml", Part)));

        static string WithAUse(string open)
            => Amended.Replace("amend:\n", $"  - name: elsewhere\n    use: ./part/part.yml\n    with:\n      open: {open}\namend:\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// A reason step of a used workflow whose use closes its gate never starts: validate-workflow says no level for it,
    /// names it among no steps that would read a key, and prices no model for it - the same step under a use that opens
    /// the gate is said, named and priced as any step is.
    /// </summary>
    [Fact]
    public void AReasonStepItsUseHoldsOff_RunsOnNoModel_AndReadsNoKey()
    {
        var definition = Resolved(
            """
            name: flow
            steps:
              - name: shut
                use: ./part/part.yml
                with:
                  open: 'false'
              - name: wide
                use: ./part/part.yml
                with:
                  open: 'true'
            """,
            ("flow/part/part.yml", """
                name: part
                inputs:
                  - name: open
                    kind: value
                    required: true
                steps:
                  - name: think
                    type: reason
                    agent: thinker
                    tier: balanced
                    when: 'input.open'
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                """));
        var providers = Providers()!;

        Assert.Equal(
            ["step 'wide.think' (balanced): glm-5.3 at its own default", "advisor (balanced): glm-5.3 at its own default"],
            WorkflowValidator.ModelLevels(definition, providers));
        Assert.Equal(["step 'wide.think'", "advisor"], Assert.Single(WorkflowValidator.MissingKeys(definition, providers, NoKeys)).ReadBy);
        Assert.Equal(["glm-5.3"], WorkflowValidator.ModelsRunOn(definition, providers).Select(entry => entry.Model.Code));
    }

    /// <summary>
    /// V46 in a workflow with no work-item group: a step of a used workflow whose use closes its gate never runs, so what
    /// it would read of a piece is read by nothing there either; one whose use opens it is refused, for no piece is there.
    /// </summary>
    [Fact]
    public void APieceReadOfAStepItsUseHoldsOff_IsReadByNothing_InAWorkflowWithNoWorkItemGroup()
    {
        const string Part = """
            name: part
            inputs:
              - name: open
                kind: value
                required: true
            steps:
              - name: peek
                type: pause
                when: 'input.open'
                question: 'the piece is {piece.kind}'
                options: [continue]
            """;

        Assert.Equal(
            ["'elsewhere.peek.question' reads 'piece.kind', whose 'piece' is the part of a plan update a work item carries, and the workflow has no work-item group: amend.whenAddScope names the step of a forEach group that builds one"],
            UsedProblems(Caller("'true'"), ("flow/part/part.yml", Part)));

        Assert.Empty(UsedProblems(Caller("'false'"), ("flow/part/part.yml", Part)));

        static string Caller(string open)
            => $"""
                name: flow
                steps:
                  - name: elsewhere
                    use: ./part/part.yml
                    with:
                      open: {open}
                """;
    }

    /// <summary>
    /// V66: the settings a use that governs itself applies to its steps are held to every rule the run's own key of that
    /// name is - its limits, its maxInstances, its advisor's tier, its answers and its graph's languages - each said
    /// naming the used workflow and the step; and its advisor is one of the run's agents, whose keys the run needs beside
    /// the run's own advisor's.
    /// </summary>
    [Fact]
    public void AGoverningUsesSettings_AreHeldToTheRunsOwnRules()
    {
        var definition = Resolved(
            """
            name: flow
            steps:
              - name: part
                use: ./part/part.yml
                useParentLimits: false
            """,
            ("flow/part/part.yml", """
                name: part
                maxReasoningAgents: 0
                maxInstances: 5
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  tier: missing
                answers:
                  bogus: accept
                codebaseGraph:
                  languages: [klingon]
                steps:
                  - name: graph
                    type: graphify-codebase
                  - name: chore
                    type: orient
                """));
        const string Lead = "the workflow 'flow/part' governing step 'part' (useParentLimits: false)";
        var known = string.Join(", ", WorkflowValidator.QuestionKinds.Select(kind => $"'{kind}'"));

        Assert.Equal(
            [
                $"{Lead}: maxReasoningAgents must be from 1 to 32, found 0",
                $"{Lead}: maxInstances must be from 100 to 100,000, found 5",
                $"{Lead} answers the kind 'bogus', which is no question kind. Known: {known}.",
                $"{Lead}: codebaseGraph extracts 'klingon', which this tool has no extractor for; it extracts: go, python",
                $"{Lead}: advisor names tier 'missing', which tierConfig does not define. Defined: balanced",
            ],
            WorkflowValidator.Validate(definition, hasCommitTemplate: false, files: null, Providers(), languages: ["go", "python"]));

        var governed = Resolved(
            """
            name: flow
            steps:
              - name: part
                use: ./part/part.yml
                useParentLimits: false
            """,
            ("flow/part/part.yml", """
                name: part
                advisor:
                  agent: advisor
                  prompt: prompts/recommend.md
                  tier: balanced
                steps:
                  - name: chore
                    type: orient
                """));

        Assert.Equal(["advisor", $"{Lead}: advisor"], Assert.Single(WorkflowValidator.MissingKeys(governed, Providers()!, NoKeys)).ReadBy);
    }

    /// <summary>
    /// V66: a run has one graph, of one shape. Where the run's own workflow declares none, two uses that govern
    /// themselves by workflows shaping it differently are refused; one workflow used twice declares one shape, and a run
    /// that declares its own shape settles it.
    /// </summary>
    [Fact]
    public void TwoGoverningUses_ShapeTheRunsOneGraphAlike()
    {
        var files = new[]
        {
            ("flow/narrow/narrow.yml", "name: narrow\ncodebaseGraph:\n  mapTokens: 100\nsteps:\n  - name: chore\n    type: orient\n"),
            ("flow/wide/wide.yml", "name: wide\ncodebaseGraph:\n  mapTokens: 200\nsteps:\n  - name: chore\n    type: orient\n"),
        };

        Assert.Equal(
            ["steps 'one' and 'two' govern themselves (useParentLimits: false) by the workflows 'flow/narrow' and 'flow/wide', which shape the run's graph differently, and the run's own workflow declares no codebaseGraph: a run has one graph, of one shape - declare it in the run's own workflow, or give the two one shape"],
            UsedProblems(Caller(string.Empty, "./wide/wide.yml"), files));

        Assert.Empty(UsedProblems(Caller(string.Empty, "./narrow/narrow.yml"), files));
        Assert.Empty(UsedProblems(Caller("codebaseGraph:\n  mapTokens: 300\n", "./wide/wide.yml"), files));

        static string Caller(string graph, string second)
            => $"""
                name: flow
                {graph}steps:
                  - name: graph
                    type: graphify-codebase
                  - name: one
                    use: ./narrow/narrow.yml
                    useParentLimits: false
                  - name: two
                    use: {second}
                    useParentLimits: false
                """;
    }

    /// <summary>
    /// The default of an input a use leaves to it is read where the use sits, as the with value it stands for would be:
    /// a value default reading what the caller does not hold is refused, and a step default of recover where no recovery
    /// is reached is refused as a with value of recover would be.
    /// </summary>
    [Fact]
    public void ADefaultAUseLeavesAnInputTo_IsCheckedAsAWithValue()
    {
        Assert.Equal(
            [
                "'part.inputs.hasLegs.default' reads 'orient.hasLegs', which no step before 'part', no input and no param provides",
                "step 'part'.inputs.failTo.default is 'recover', and neither the workflow 'flow/part' it uses nor the calling workflow declares a recover; one of them must, for the failures it hands there",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                """,
                ("flow/part/part.yml", """
                    name: part
                    inputs:
                      - name: hasLegs
                        kind: value
                        default: 'orient.hasLegs'
                      - name: failTo
                        kind: step
                        default: recover
                    steps:
                      - name: chore
                        type: orient
                        when: 'input.hasLegs'
                        onFailure: '{input.failTo}'
                    """)));
    }

    /// <summary>
    /// What a value input of a used workflow yields, and what a declared output does, is what the whole expression that
    /// fills it yields - a comparison a boolean - never what its first read is.
    /// </summary>
    [Fact]
    public void AUsesInputsAndOutputs_AreTypedByTheirWholeExpression()
    {
        Assert.Empty(UsedProblems(
            """
            name: flow
            inputs:
              - name: finalTests
                default: all
            steps:
              - name: part
                use: ./part/part.yml
                with:
                  focused: "input.finalTests == 'affected'"
              - name: after
                type: orient
                dependsOn: [part]
                when: 'part.done'
            """,
            ("flow/part/part.yml", """
                name: part
                inputs:
                  - name: focused
                    kind: value
                    required: true
                outputs:
                  - name: done
                    from: "chore.outcome == 'done'"
                steps:
                  - name: chore
                    type: orient
                    when: 'input.focused'
                """)));
    }

    /// <summary>A text a use fills an input with is a template, written whole, as the use's opening fills it.</summary>
    [Fact]
    public void ATextAUseFills_IsATemplateWrittenWhole()
    {
        Assert.Equal(
            [$"'part.with.title' is not written whole: {WorkflowExpressions.TemplateSyntaxProblem("run {orient")}, and nothing it reads past there would be checked"],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                    with:
                      title: 'run {orient'
                """,
                ("flow/part/part.yml", "name: part\ninputs:\n  - name: title\n    kind: text\nsteps:\n  - name: chore\n    type: orient\n")));
    }

    /// <summary>
    /// What a use's text value reads is refused naming the use and its key: an operator given what it does not take, an index
    /// the grammar does not read and a path nothing holds, each as <c>'part.with.title' reads ...</c>. Red where the refusals
    /// of the placeholder itself name the key alone.
    /// </summary>
    [Fact]
    public void WhatATextAUseFillsMisreads_IsSaidOfTheUse()
    {
        Assert.Equal(
            [
                "'part.with.title' reads '!input.target', whose expression applies ! to 'input.target', which is a text; ! takes a boolean, and nothing is read as true or as false but true and false",
                "'part.with.title' reads 'input[x]', which is not written whole: the index at column 6 is not a whole number from 0, written in digits alone with no leading zero",
                "'part.with.title' reads 'input.target.x', and input 'target' says 'input.target' is a text, which has no property 'x'",
            ],
            UsedProblems(
                """
                name: flow
                inputs:
                  - name: target
                steps:
                  - name: part
                    use: ./part/part.yml
                    with:
                      title: '{!input.target} {input[x]} {input.target.x}'
                """,
                ("flow/part/part.yml", "name: part\ninputs:\n  - name: title\n    kind: text\nsteps:\n  - name: chore\n    type: orient\n")));
    }

    /// <summary>
    /// V62: an onFailure, or a handler's then, read from a step-kind input the use neither fills nor gives a default is
    /// refused: the failure would go where a step that wrote nothing's goes, and the redirect would be made to nothing,
    /// both in silence.
    /// </summary>
    [Fact]
    public void AStepInputTheUseFillsWithNothing_IsRefusedWhereItIsRead()
    {
        Assert.Equal(
            [
                "step 'part.chore' reads its onFailure from '{input.failTo}', and 'part' fills the input with no name; a step's onFailure is one of 'stop', 'pause', 'continue', 'recover', and the use fills it with one",
                "step 'part.fixup' sends the run to '{input.next}', and 'part' fills the input with no name; a handler's then is a step's name, and the use fills it with one",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                """,
                ("flow/part/part.yml", """
                    name: part
                    inputs:
                      - name: failTo
                        kind: step
                      - name: next
                        kind: step
                    steps:
                      - name: chore
                        type: orient
                        onFailure: '{input.failTo}'
                      - name: fixup
                        type: orient
                        on:
                          step: chore
                          outcome: failure
                        then: '{input.next}'
                    """)));
    }

    /// <summary>
    /// The step a use fills a handler's then with is one the run is sent back to, as one written there is: a reason step
    /// beside the use that the fill names goes on with its own work, and runs once where the fill names another. Red where
    /// what the run is sent back to is read from the then as written (SentBackTo).
    /// </summary>
    [Fact]
    public void AStepAUseSendsTheRunBackTo_GoesOnWithItsOwnWork()
    {
        Assert.Empty(SentBackTo("think"));

        Assert.Equal(
            ["step 'think' resumes itself and runs once; a step goes on with its own work only where it runs again - inside a repeat, where a handler's then sends the run back to it, or as a step of the recovery"],
            SentBackTo("other"));

        static IReadOnlyList<string> SentBackTo(string filled)
            => UsedProblems(
                $"""
                name: flow
                steps:
                  - name: think
                    type: reason
                    agent: thinker
                    resume: think
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: other
                    type: orient
                  - name: part
                    dependsOn: [think, other]
                    use: ./part/part.yml
                    with:
                      back: {filled}
                """,
                ("flow/part/part.yml", SendsBack));
    }

    /// <summary>
    /// V46: a handler of a used workflow whose then the use fills with a step that runs in the place of the one that builds
    /// a work item is refused as one that writes it is: that step is named by the builder's name alone. Filled with the
    /// builder, it is taken. Red where what names a step is read from the then as written (Referrers).
    /// </summary>
    [Fact]
    public void AStepInTheBuildersPlace_AUseSendsTheRunTo_IsRefused_AsOneWrittenThereIs()
    {
        Assert.Empty(SentTo("implement"));
        Assert.Equal(["step 'items.checks.mend' sends the run to 'redo': 'redo' runs in the place of 'implement', and is named by that step's name"], SentTo("redo"));

        static IReadOnlyList<string> SentTo(string filled)
            => UsedProblems(
                Amended.Replace(
                    "      - name: verify\n        type: orient\n        dependsOn: [implement]\n",
                    $"      - name: verify\n        type: orient\n        dependsOn: [implement]\n      - name: checks\n        dependsOn: [verify]\n        use: ./checks/checks.yml\n        with:\n          back: {filled}\n",
                    StringComparison.Ordinal),
                ("flow/checks/checks.yml", SendsBack));
    }

    /// <summary>A workflow to use whose handler sends the run back, where its step fails, to the step its input back is filled with.</summary>
    private const string SendsBack = """
        name: sends-back
        inputs:
          - name: back
            kind: step
        steps:
          - name: look
            type: orient
          - name: mend
            type: orient
            on:
              step: look
              outcome: failure
            then: '{input.back}'
        """;

    /// <summary>
    /// A failure given to the recovery reaches the one the run finds for it: the recovery of the nearest workflow used
    /// around the step that declares one, however many uses out, and else the run's own. So a step of an inner used
    /// workflow reaches an outer one's recovery, and a step of the run's recovery whose own used workflow declares a
    /// recovery reaches that one, and does not call itself.
    /// </summary>
    [Fact]
    public void AFailureGivenToTheRecovery_ReachesTheNearestOneAroundIt()
    {
        Assert.Empty(UsedProblems(
            """
            name: flow
            steps:
              - name: outer
                use: ./outer/outer.yml
            """,
            ("flow/outer/outer.yml", "name: outer\nsteps:\n  - name: inner\n    use: ../inner/inner.yml\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: diagnose\n      type: orient\n"),
            ("flow/inner/inner.yml", "name: inner\nsteps:\n  - name: chore\n    type: orient\n    onFailure: recover\n")));

        Assert.Empty(UsedProblems(
            """
            name: flow
            steps:
              - name: head
                type: orient
                onFailure: recover
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: part
                  use: ./part/part.yml
                  with:
                    failTo: recover
            """,
            ("flow/part/part.yml", "name: part\ninputs:\n  - name: failTo\n    kind: step\n    required: true\nsteps:\n  - name: chore\n    type: orient\n    onFailure: '{input.failTo}'\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n")));
    }

    /// <summary>
    /// A used workflow's recovery is held to the run's own recovery's rules: its maxVisits in range, and a failure of its
    /// own work never passed over - the step that gave it its failure would be neither put right nor failed.
    /// </summary>
    [Fact]
    public void AUsedWorkflowsRecovery_IsHeldToTheRunsOwnRecoverysRules()
    {
        Assert.Equal(
            [
                "step 'part' uses the workflow 'flow/part', whose recover.maxVisits must be from 1 to 99, found 0",
                "step 'part' uses the workflow 'flow/part', whose recover passes a failure of its own work over (onFailure: continue); the step that gave it its failure would be neither put right nor failed - say pause or stop",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                """,
                ("flow/part/part.yml", "name: part\nsteps:\n  - name: chore\n    type: orient\n    onFailure: recover\nrecover:\n  maxVisits: 0\n  onSuccess: failed-step\n  onFailure: continue\n  steps:\n    - name: mend\n      type: orient\n")));
    }

    /// <summary>
    /// The recovery of a workflow used inside another used workflow's recovery is placed and checked as every other is:
    /// its steps run, and what they read is held to the rules.
    /// </summary>
    [Fact]
    public void ARecoveryOfAUseInsideAUsedRecovery_IsChecked()
    {
        Assert.Equal(
            ["'outer.recover.inner.recover.check.when' reads 'nothing.here', and a workflow used as a step reads only its own steps and its own names: it is of the workflow that called it. Give the fact to the called workflow as one of its inputs"],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: outer
                    use: ./outer/outer.yml
                """,
                ("flow/outer/outer.yml", "name: outer\nsteps:\n  - name: chore\n    type: orient\n    onFailure: recover\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: inner\n      use: ../inner/inner.yml\n"),
                ("flow/inner/inner.yml", "name: inner\nsteps:\n  - name: fix\n    type: orient\n    onFailure: recover\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: check\n      type: orient\n      when: 'nothing.here'\n")));
    }

    /// <summary>
    /// V61 holds for the work item, the iteration before and a handler's source as it does for steps: a step of a used
    /// workflow reads its own forEach's item, its own repeat's iterations and its own handlers' sources, never those of
    /// the workflow that called it, which would hold it valid only under callers shaped so.
    /// </summary>
    [Fact]
    public void AUsedWorkflowsStep_ReadsNoItemIterationOrSourceOfItsCaller()
    {
        Assert.Equal(
            [
                "'rounds.part.chore.when' reads 'item.name', and a workflow used as a step reads only its own steps and its own names: the work item of the forEach 'rounds.part' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                "'rounds.part.chore.when' reads 'previous.tally.outcome', and a workflow used as a step reads only its own steps and its own names: the iteration of the repeat 'rounds' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                "'mending.fix.look.when' reads 'source.outcome', and a workflow used as a step reads only its own steps and its own names: the step whose ending raised 'mending' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: rounds
                    dependsOn: [orient]
                    repeat:
                      until: "tally.outcome == 'done'"
                      maxIterations: 2
                    steps:
                      - name: tally
                        type: orient
                      - name: part
                        use: ./part/part.yml
                        dependsOn: [tally]
                        forEach: 'orient.tests'
                  - name: mending
                    on:
                      step: orient
                      outcome: failure
                    steps:
                      - name: fix
                        use: ./fix/fix.yml
                """,
                ("flow/part/part.yml", "name: part\nsteps:\n  - name: chore\n    type: orient\n    when: \"item.name == 'x' && previous.tally.outcome == 'done'\"\n"),
                ("flow/fix/fix.yml", "name: fix\nsteps:\n  - name: look\n    type: orient\n    when: \"source.outcome == 'failed'\"\n")));
    }

    /// <summary>
    /// V61 holds for a work item's index and a loop's iteration as it does for the item: a step of a used workflow reads its
    /// own loops', never those of the workflow that called it - read past the use, the run would read nothing - and a step
    /// of the run's recovery, declared at the flow's top, reads none at all, though its visit stands in the scope of the
    /// step whose failure it was given, nor does a step at the top level, which no loop holds; a step inside the loops
    /// reads both.
    /// </summary>
    [Fact]
    public void AUsedWorkflowsStepAndTheRecoverysStep_ReadNoIndexOrIterationPastTheirWorld()
    {
        const string Part = "name: part\nsteps:\n  - name: chore\n    type: orient\n    when: \"index == 0 && iteration == 1\"\n";
        const string Loops =
            """
            name: flow
            steps:
              - name: orient
                type: orient
              - name: rounds
                dependsOn: [orient]
                repeat:
                  until: "tally.outcome == 'done'"
                  maxIterations: 2
                steps:
                  - name: tally
                    type: orient
                    when: "iteration == 1"
                  - name: part
                    use: ./part/part.yml
                    dependsOn: [tally]
                    forEach: 'orient.tests'
            """;

        Assert.Equal(
            [
                "'rounds.part.chore.when' reads 'index', and a workflow used as a step reads only its own steps and its own names: the index of the work item of the forEach 'rounds.part' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                "'rounds.part.chore.when' reads 'iteration', and a workflow used as a step reads only its own steps and its own names: the iteration of the repeat 'rounds' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
            ],
            UsedProblems(Loops, ("flow/part/part.yml", Part)));
        Assert.Equal(
            [
                "'alone.when' reads 'index', whose 'index' names the index of the work item of a forEach group, and no group holding 'alone' runs one",
                "'alone.when' reads 'iteration', whose 'iteration' names the iteration of a repeat group, and no group holding 'alone' runs one",
                "'recover.heal.when' reads 'index', whose 'index' names the index of the work item of a forEach group, and no group holding 'recover.heal' runs one",
                "'recover.heal.when' reads 'iteration', whose 'iteration' names the iteration of a repeat group, and no group holding 'recover.heal' runs one",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: orient
                    type: orient
                  - name: rounds
                    dependsOn: [orient]
                    repeat:
                      until: "tally.outcome == 'done'"
                      maxIterations: 2
                    steps:
                      - name: tally
                        type: orient
                      - name: each
                        forEach: 'orient.tests'
                        dependsOn: [tally]
                        steps:
                          - name: look
                            type: orient
                            when: "index == 0 && iteration == 1"
                            onFailure: recover
                  - name: alone
                    type: orient
                    dependsOn: [rounds]
                    when: "index == 0 && iteration == 1"
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: heal
                      type: orient
                      when: "index == 0 && iteration == 1"
                """));
    }

    /// <summary>
    /// A repeat that uses a workflow reads its until in the calling workflow's world, as the run reads it: a group's own
    /// keys are the caller's, so the until reads the work item of the forEach around the use and the caller's inputs - an
    /// input only the used workflow declares is refused there, for the run reads the caller's input of the name.
    /// </summary>
    [Fact]
    public void ARepeatThatUsesAWorkflow_ReadsItsUntilInTheCallersWorld()
    {
        const string Part = "name: part\ninputs:\n  - name: title\n    kind: text\n  - name: scope\n    kind: text\nsteps:\n  - name: tally\n    type: orient\n";

        Assert.Empty(UsedProblems(Caller("tally.outcome == 'done' || item == 'x' || input.title == 'x'"), ("flow/part/part.yml", Part)));
        Assert.Equal(
            ["'each.loop.repeat.until' reads 'input.scope', and the workflow declares no input 'scope'"],
            UsedProblems(Caller("tally.outcome == 'done' || input.scope == 'x'"), ("flow/part/part.yml", Part)));

        static string Caller(string until)
            => $$"""
                name: flow
                inputs:
                  - name: title
                    kind: text
                steps:
                  - name: orient
                    type: orient
                  - name: each
                    forEach: 'orient.dirtyPaths'
                    dependsOn: [orient]
                    steps:
                      - name: loop
                        use: ./part/part.yml
                        repeat:
                          until: "{{until}}"
                          maxIterations: 2
                        with:
                          title: filled
                          scope: filled
                """;
    }

    /// <summary>
    /// A use's with is read in each item, iteration or block of the use as it opens, as the run reads it (FlowScope.OwnKey):
    /// a repeat that uses a workflow reads its own iteration, and the iteration before it, in its with and in the default of an
    /// input it leaves to one, the step 'previous' names found from the use's own place - a step of the used workflow, which
    /// the run reads in the iteration before - and a step the repeat holds none of is refused as such. A use that runs no
    /// repeat, at the top, reads no iteration in either, a text it fills said by the use's path and the key as every key's
    /// read is. Red where a use's with binds the loop around it, or finds the step 'previous' names from where the use is
    /// declared, so the read is refused telling the author to write what they wrote.
    /// </summary>
    [Fact]
    public void ARepeatThatUsesAWorkflow_ReadsItsOwnIterationsInItsWith()
    {
        const string Part = "name: part\ninputs:\n  - name: last\n    kind: value\n  - name: round\n    kind: value\n    default: 'iteration'\n  - name: note\n    kind: text\nsteps:\n  - name: tally\n    type: orient\n";

        Assert.Empty(UsedProblems(Repeating("previous.tally.outcome ?? 'none'"), ("flow/part/part.yml", Part)));
        Assert.Equal(
            ["'loop.with.last' reads 'previous.other.outcome', and 'other' is no step of the group 'loop' repeats"],
            UsedProblems(Repeating("previous.other.outcome ?? 'none'"), ("flow/part/part.yml", Part)));
        Assert.Equal(
            [
                "'plain.with.last' reads 'iteration', whose 'iteration' names the iteration of a repeat group, and no group holding 'plain' runs one",
                "'plain.inputs.round.default' reads 'iteration', whose 'iteration' names the iteration of a repeat group, and no group holding 'plain' runs one",
                "'plain.with.note' reads 'iteration', whose 'iteration' names the iteration of a repeat group, and no group holding 'plain' runs one",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: plain
                    use: ./part/part.yml
                    with:
                      last: 'iteration'
                      note: 'round {iteration}'
                """,
                ("flow/part/part.yml", Part)));

        static string Repeating(string last)
            => $$"""
                name: flow
                steps:
                  - name: other
                    type: orient
                  - name: loop
                    use: ./part/part.yml
                    dependsOn: [other]
                    repeat:
                      until: "tally.outcome == 'done'"
                      maxIterations: 2
                    with:
                      last: "{{last}}"
                """;
    }

    /// <summary>
    /// A text a use's with fills that holds a placeholder the grammar refuses is said by the use's path and the key, so of
    /// two uses each is told apart. Red where either is said by the key alone.
    /// </summary>
    [Fact]
    public void AUsesTextWithNotWrittenWhole_IsSaidByTheUsesPath()
    {
        Assert.Null(WorkflowExpressions.PlaceholderReads("a..b", out var grammar));
        Assert.Equal(
            [
                $"'first.with.note' reads 'a..b', which is not written whole: {grammar}",
                $"'second.with.note' reads 'a..b', which is not written whole: {grammar}",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: first
                    use: ./part/part.yml
                    with:
                      note: 'x {a..b}'
                  - name: second
                    use: ./part/part.yml
                    with:
                      note: 'x {a..b}'
                """,
                ("flow/part/part.yml", "name: part\ninputs:\n  - name: note\n    kind: text\nsteps:\n  - name: tally\n    type: orient\n")));
    }

    /// <summary>
    /// The from of an output a used workflow declares is read inside that workflow's world, as the run reads it
    /// (FlowScope.OwnKey.OnceTheUseEnds): an input or a param it declares is its own whether the caller declares one of the
    /// name or not, what the caller alone declares is none of its, and the caller's steps and the use's own repeat, the
    /// caller's loop, are past the use. Red where the from is read in the calling workflow's world, as the use's own keys are.
    /// </summary>
    [Fact]
    public void ADeclaredOutputsFrom_IsReadInTheUsedWorkflowsWorld()
        => Assert.Equal(
            [
                "'loop.outputs.outside.from' reads 'input.outer', and the workflow 'flow/part' declares no input 'outer'",
                "'loop.outputs.beyond.from' reads 'param.outer', and the workflow 'flow/part' declares no param 'outer'",
                "'loop.outputs.round.from' reads 'iteration', and a workflow used as a step reads only its own steps and its own names: the iteration of the repeat 'loop' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                "'loop.outputs.before.from' reads 'listing.outcome', and a workflow used as a step reads only its own steps and its own names: 'listing' is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
            ],
            UsedProblems(
                """
                name: flow
                inputs:
                  - name: title
                    kind: text
                  - name: outer
                    kind: text
                params:
                  - name: outer
                    default: theirs
                steps:
                  - name: listing
                    type: orient
                  - name: loop
                    use: ./part/part.yml
                    dependsOn: [listing]
                    repeat:
                      until: "tally.outcome == 'done'"
                      maxIterations: 2
                    with:
                      title: filled
                """,
                ("flow/part/part.yml", """
                    name: part
                    inputs:
                      - name: title
                        kind: text
                    params:
                      - name: mine
                        default: ours
                    outputs:
                      - name: titled
                        from: 'input.title'
                      - name: toned
                        from: 'param.mine'
                      - name: outside
                        from: 'input.outer'
                      - name: beyond
                        from: 'param.outer'
                      - name: round
                        from: 'iteration'
                      - name: before
                        from: 'listing.outcome'
                    steps:
                      - name: tally
                        type: orient
                    """)));

    /// <summary>
    /// The from of an output a workflow used in the recovery declares reads neither the failure the recovery puts right nor the
    /// issue it fixes: both are the calling workflow's, as they are to its steps. Red where the from is read as a key of the
    /// use itself, a step of that recovery.
    /// </summary>
    [Fact]
    public void ADeclaredOutputsFrom_InTheRecovery_ReadsNotWhatTheRecoveryPutsRight()
        => Assert.Equal(
            [
                "'recover.remedy.outputs.failed.from' reads 'source.step', and a workflow used as a step reads only its own steps and its own names: the failure the recovery around it puts right is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                "'recover.remedy.outputs.found.from' reads 'issue.title', and a workflow used as a step reads only its own steps and its own names: the pre-existing issue the recovery around it fixes is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: remedy
                      use: ./fix/fix.yml
                """,
                ("flow/fix/fix.yml", "name: fix\noutputs:\n  - name: failed\n    from: 'source.step'\n  - name: found\n    from: 'issue.title'\nsteps:\n  - name: mend\n    type: orient\n")));

    /// <summary>
    /// The from of an output a handler that is itself a use declares reads not the ending that raised it: that is the calling
    /// workflow's, as it is to the used workflow's steps. Red where the from is read as a key of the use itself, a handler.
    /// </summary>
    [Fact]
    public void ADeclaredOutputsFrom_OfAUsedHandler_ReadsNotWhatRaisedIt()
        => Assert.Equal(
            ["'mending.outputs.failed.from' reads 'source.step', and a workflow used as a step reads only its own steps and its own names: the step whose ending raised 'mending' is of the workflow that called it. Give the fact to the called workflow as one of its inputs"],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: build
                    type: orient
                  - name: mending
                    on: { step: build, outcome: failure }
                    maxVisits: 1
                    use: ./fix/fix.yml
                """,
                ("flow/fix/fix.yml", "name: fix\noutputs:\n  - name: failed\n    from: 'source.step'\nsteps:\n  - name: mend\n    type: orient\n")));

    /// <summary>
    /// A step name a use's with reads is found from the use's own place, as the run finds it in the scope the use opens:
    /// a name both the calling workflow and the used one declare is refused for the name (Shadowing), for the run would
    /// read the used workflow's step where the caller's was meant, and the with's read finds that step, which has not run
    /// when the with is read. Red where a used workflow's step may take a name its caller's steps hold, or where the with
    /// finds its names from where the use is declared, reading the caller's step the run never reads.
    /// </summary>
    [Fact]
    public void AStepNameBothTheCallerAndTheUsedWorkflowDeclare_IsRefused_WhereAUsesWithReadsIt()
        => Assert.Equal(
            [
                "step 'loop.verify' has the name of step 'verify', which it can see from where it is: names are looked up from the inside out, so the inner one would be read in its place",
                "'loop.with.last' reads 'verify.outcome', which no step before 'loop', no input and no param provides",
            ],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: verify
                    type: orient
                  - name: loop
                    use: ./part/part.yml
                    dependsOn: [verify]
                    with:
                      last: 'verify.outcome'
                """,
                ("flow/part/part.yml", "name: part\ninputs:\n  - name: last\n    kind: value\nsteps:\n  - name: verify\n    type: orient\n")));

    /// <summary>
    /// V61 holds for the failure a recovery puts right, and the issue it fixes: a used workflow the run's recovery holds
    /// reads neither as source or issue - they are the recovery's, handed in through an input - while the recovery's own
    /// steps, and a used workflow's own recovery's, read them.
    /// </summary>
    [Fact]
    public void AUseTheRecoveryHolds_ReadsNotTheFailureItPutsRight_ButThroughAnInput()
    {
        const string Caller =
            """
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: recover
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: look
                  type: orient
                  when: "!empty(source.step)"
                - name: remedy
                  use: ./fix/fix.yml
                  dependsOn: [look]
                  with:
                    failed: 'source.step'
            """;

        Assert.Equal(
            [
                "'recover.remedy.mend.when' reads 'source.step', and a workflow used as a step reads only its own steps and its own names: the failure the recovery around it puts right is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                "'recover.remedy.mend.when' reads 'issue.title', and a workflow used as a step reads only its own steps and its own names: the pre-existing issue the recovery around it fixes is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
            ],
            UsedProblems(Caller, ("flow/fix/fix.yml", Fix("!empty(source.step) || !empty(issue.title)"))));

        Assert.Empty(UsedProblems(Caller, ("flow/fix/fix.yml", Fix("!empty(input.failed)"))));

        static string Fix(string when)
            => $"name: fix\ninputs:\n  - name: failed\n    kind: value\nsteps:\n  - name: mend\n    type: orient\n    when: \"{when}\"\n";
    }

    /// <summary>
    /// V61 for the advisor a use that governs itself declares: inside the recovery, its prompt reads neither the failure the
    /// recovery puts right nor the issue it fixes - each is the calling workflow's - and is refused as a step of the use is,
    /// for the advisor stands where its use does. Red where the advisor, read by no step's name, is taken for one in no
    /// recovery (WorkflowValidator.InRecovery), which says it stands in no handler and no recovery at all.
    /// </summary>
    [Fact]
    public void AGoverningUsesAdvisorInsideTheRecovery_ReadsNotWhatTheRecoveryPutsRight()
    {
        var definition = Resolved(
            """
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: recover
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: remedy
                  use: ./fix/fix.yml
                  useParentLimits: false
            """,
            ("flow/fix/fix.yml", """
                name: fix
                advisor:
                  agent: advisor
                  prompt: prompts/advise.md
                steps:
                  - name: mend
                    type: orient
                """));
        const string Lead = "the workflow 'flow/fix' governing step 'recover.remedy' (useParentLimits: false): advisor prompt 'prompts/advise.md'";
        const string Beyond = "and a workflow used as a step reads only its own steps and its own names";

        Assert.Equal(
            [
                $"{Lead} line 1 reads 'source.step', {Beyond}: the failure the recovery around it puts right is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
                $"{Lead} line 2 reads 'issue.title', {Beyond}: the pre-existing issue the recovery around it fixes is of the workflow that called it. Give the fact to the called workflow as one of its inputs",
            ],
            WorkflowValidator.Validate(
                definition,
                hasCommitTemplate: false,
                (path, _) => path == "prompts/advise.md" ? "Advise on {source.step}\nand on {issue.title}\n" : TestAdvice.Files.GetValueOrDefault(path)));
    }

    /// <summary>
    /// A pull request's base inside a used workflow reads none of its inputs: the base is filled from the run's own
    /// inputs before any use is opened, and an input there is the use's.
    /// </summary>
    [Fact]
    public void APullRequestBaseInsideAUsedWorkflow_ReadsNoInput()
    {
        Assert.Equal(
            ["step 'part.pr' opens its pull request against {input.target}, and is a step of the workflow 'flow/part' used as a step: orient fills orient.baseBranch from the run's own inputs before any use is opened, and an input inside a used workflow is the one its use fills - name the branch, or read the run's input in a pull request of the run's own workflow"],
            UsedProblems(
                """
                name: flow
                steps:
                  - name: part
                    use: ./part/part.yml
                """,
                ("flow/part/part.yml", "name: part\ninputs:\n  - name: target\n    default: main\nsteps:\n  - name: pr\n    type: pull-request\n    title: 'the work'\n    body: prompts/pr-body.md\n    base: '{input.target}'\n")));
    }

    /// <summary>
    /// A caller's definition resolved over the workflows it uses, by their paths under the workflows directory - the caller
    /// given the test's advisor where it names none, as a run's definition names one; the resolution refuses nothing.
    /// </summary>
    internal static WorkflowDefinition Resolved(string caller, params (string Path, string Text)[] used)
    {
        var files = used.ToDictionary(file => file.Path, file => file.Text.ReplaceLineEndings("\n"), StringComparer.Ordinal);
        var (definition, problems) = WorkflowResolver.Resolve(TestAdvice.Named(WorkflowFileParser.Parse("workflows/flow/flow.yml", caller)), "flow", path => files.GetValueOrDefault(path));

        Assert.Empty(problems);
        return definition;
    }

    /// <summary>
    /// A used workflow's recovery is part of the run's step graph as the run's own recovery is: a cycle among its steps
    /// is refused, named by their paths under the use, never passed over for sitting in a recovery a use brings.
    /// </summary>
    [Fact]
    public void ACycleInAUsedWorkflowsRecovery_IsRefusedAsTheRunsOwnRecoverysIs()
    {
        Assert.Contains(
            "the workflow has a dependency cycle: fix.recover.heal -> fix.recover.mend -> fix.recover.heal",
            UsedProblems(
                """
                name: flow
                steps:
                  - name: fix
                    use: ./fix/fix.yml
                """,
                ("flow/fix/fix.yml", """
                    name: fix
                    steps:
                      - name: look
                        type: orient
                        onFailure: recover
                    recover:
                      onSuccess: failed-step
                      onFailure: pause
                      steps:
                        - name: heal
                          type: orient
                          dependsOn: [mend]
                        - name: mend
                          type: orient
                          dependsOn: [heal]
                    """)));
    }

    /// <summary>Every problem of a caller resolved over the workflows it uses, under a configuration that declares no commit template.</summary>
    private static IReadOnlyList<string> UsedProblems(string caller, params (string Path, string Text)[] used)
        => [.. WorkflowValidator.Validate(Resolved(caller, used), hasCommitTemplate: false)];
}
