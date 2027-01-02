using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <content>
/// Older issues by the size of their mend: small ones are mended by the agent that found them, those of one visit together, and nobody is asked; a person is asked about every other, and how, never whether,
/// where it stops a step.
/// </content>
public sealed partial class FlowPreExistingTests
{
    private const string MendsSmallOnes = """
        name: flow
        maxReasoningAgents: 9
        recover:
          onSuccess: failed-step
          onFailure: pause
          steps:
            - name: small-mends
              when: '!empty(source.smallMends)'
              forEach: 'source.smallMends'
              steps:
                - name: mender
                  type: create-agent
                  agent: worker.md
                - name: mend
                  type: reason
                  access: write
                  in: mender
                  writes: 'item.ownedPaths'
                  dependsOn: [mender]
                  fromTriage: true
                  prompt: work.md
                  outputs: work.json
                  onPreExisting: triage
            - name: diagnose
              type: orient
              when: 'empty(source.smallMends)'
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
            onPreExisting: triage
          - name: triage
            type: reason
            prompt: triage.md
            outputs: pre-existing.json
            raised: preExisting
            onAddress: recover
            onFailure: continue
        """;

    /// <summary><see cref="MendsSmallOnes"/>, whose mend is tested in its agent's tree.</summary>
    private static string WithItsTests
        => MendsSmallOnes.Replace("    - name: diagnose\n", "        - name: shown\n          type: test\n          in: mender\n          dependsOn: [mend]\n    - name: diagnose\n", StringComparison.Ordinal);

    /// <summary>The verdict of a triage that judges its mend <paramref name="size"/>, whichever course it names.</summary>
    private static JsonNode Sized(string title, string size, string course = "fix", bool blocks = false, bool critical = false, string other = "")
    {
        var verdict = AsksAbout(title).Output!;
        verdict["course"] = course;
        verdict["where"] = new JsonArray($"src/{title}.cs");
        verdict["days"] = size == OlderIssueSize.Small ? 0.25 : 2;
        verdict["size"] = new JsonObject { ["judged"] = size, ["why"] = $"{title} is {size}", ["files"] = new JsonArray($"src/{title}.cs"), ["build"] = "", ["measureFirst"] = new JsonArray() };
        verdict["blocks"] = blocks;
        verdict["critical"] = critical;
        verdict["other"] = other;
        return verdict;
    }

    /// <summary>What the agent that makes small mends answers: each problem it is asked of mended, save those <paramref name="left"/> names, by their ids, and those <paramref name="silent"/> does, of which it says nothing.</summary>
    private static FlowStepResult Mended(FlowStepRun run, IReadOnlyList<string>? left = null, IReadOnlyList<string>? silent = null)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            [FlowMendAnswers.Member] = new JsonArray(
            [
                .. run.SmallMends.Where(id => silent?.Contains(id) != true).Select(id => (JsonNode?)(left?.Contains(id) == true
                    ? new JsonObject { ["id"] = id, ["outcome"] = "left", ["why"] = "a second place decides it", ["solution"] = "one owner of both", ["days"] = 2 }
                    : new JsonObject { ["id"] = id, ["outcome"] = "mended" })),
            ]),
        });

    private static FlowStepResult Sizes(FlowStepRun run, IReadOnlyList<string> titles, Func<string, JsonNode> verdict)
    {
        if (run.Checks.Count == 0)
        {
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: verdict(run.Issue!.Title));
        }

        var answer = new JsonObject(run.Checks.Select(member => KeyValuePair.Create(member, (JsonNode?)verdict(titles[int.Parse(member["issue-".Length..], System.Globalization.CultureInfo.InvariantCulture) - 1]))))
        {
            [FlowIssueGroup.Larger] = new JsonArray(),
        };

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: answer);
    }

    /// <summary>
    /// What one visit judged small is one work item, whichever course it named, built by a step that goes on with that visit's conversation; nothing diagnoses it, and nobody is asked. One judged larger beside them is
    /// asked about by itself. A mend waits for each that joins it, however late it ends: red where one of the five has a fix of its own.
    /// </summary>
    [Fact]
    public async Task SmallMendsOfOneVisit_AreMadeTogether_ByTheAgentThatFoundThem_AndEveryOtherIsAsked()
    {
        string[] titles = ["a", "b", "c", "d", "e", "f"];
        List<FlowStepRun> mends = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. titles.Select(title => Small(title))]))
            .On("triage", (FlowStepRun run) => Sizes(run, titles, title => Sized(title, title == "c" ? OlderIssueSize.Medium : OlderIssueSize.Small, title == "b" ? "ask" : "fix")))
            .On("mend", (FlowStepRun run) =>
            {
                lock (mends)
                {
                    mends.Add(run);
                }

                return Mended(run);
            });
        using var flow = new OverSessions(Parse(MendsSmallOnes), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        var question = Assert.Single(flow.Engine.OpenQuestions);
        Assert.Contains("Why you are asked: c is medium.", question.Problem, StringComparison.Ordinal);
        Assert.Contains("ignore", question.Options);

        // a, b, d and e in one visit; f, the sixth, was checked by itself.
        Assert.Equal([1, 4], mends.Select(run => run.Item.ToNode()!["instructions"]!.GetValue<string>().Split("\n\n").Length).Order());
        Assert.Equal(["src/a.cs", "src/b.cs", "src/d.cs", "src/e.cs"], mends.Single(run => run.Item.ToNode()!["ownedPaths"]!.AsArray().Count > 1).Item.ToNode()!["ownedPaths"]!.AsArray().Select(path => path!.GetValue<string>()));
        Assert.Equal(["triage", "triage+6"], mends.Select(run => Assert.Single(SpeltRun.Spelt(run.GoesOnWith, run.Ids)).Instance).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(runner.Started, step => step.Instance.EndsWith("diagnose", StringComparison.Ordinal));
    }

    /// <summary>
    /// A small mend its agent left, or said nothing of, is asked about, by the id the engine gave the problem - two of one title in two files told apart -, the others of the item are mended, and that one is never told as
    /// mended: its issue is triaged again for the step that reported it, told why, and no more judged small. Red where the item stops for it, the other is marked, or silence counts as mended.
    /// </summary>
    /// <param name="silent">Whether the agent says nothing of it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASmallMendLeft_IsAskedAbout_ByItsId_AndTheOthersAreMade(bool silent)
    {
        IReadOnlyList<string> refused = [];
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a"), Small("a") with { Where = "src/b.cs" }, Small("c")]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Evidence.Contains("was to mend it", StringComparison.Ordinal))
                {
                    refused = await run.AnswerRefused!(Sized("a", OlderIssueSize.Small), over);
                    return Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Medium));
                }

                return Sizes(run, ["a", "b", "c"], title => Sized(title, OlderIssueSize.Small));
            })
            .On("mend", (FlowStepRun run) => silent ? Mended(run, silent: ["triage+2"]) : Mended(run, left: ["triage+2"]));
        using var flow = new OverSessions(Parse(MendsSmallOnes), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Single(flow.Engine.OpenQuestions);
        Assert.Single(runner.Started, step => step.Instance.EndsWith("mend", StringComparison.Ordinal));
        Assert.Equal([false, true, false], new[] { "triage", "triage+2", "triage+3" }.Select(id => flow.Engine.Instances[id].Output![FlowCoordinator.HandedBack] is not null));

        var again = flow.Engine.Instances["triage+4"];
        Assert.Equal(("src/b.cs", "think"), (again.Issue!.Where, again.RaisedBy!.Spelling));
        Assert.Contains(silent ? "did not say that it did" : "left it: a second place decides it. Its best solution, in 2 working days: one owner of both.", again.Issue.Evidence, StringComparison.Ordinal);
        Assert.Contains("the agent that was to make that small mend left it", Assert.Single(refused), StringComparison.Ordinal);
    }

    /// <summary>
    /// A problem that stops its step and whose small mend was left stops it still: the step does not run again, and a person is asked how it is mended, with no answer that leaves it. Red where the visit that left it
    /// counts as its fix, or the question offers to ignore it.
    /// </summary>
    [Fact]
    public async Task ASmallMendLeft_OfOneThatStopsAStep_StopsItStill()
    {
        var runner = new FakeRunner()
            .On("think", attempt => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: attempt > 1 ? [] : [Small("b", blocks: true)]))
            .On("triage", (FlowStepRun run) => Sizes(run, ["b"], title => Sized(title, run.Instance == "triage" ? OlderIssueSize.Small : OlderIssueSize.Medium, blocks: true)))
            .On("mend", (FlowStepRun run) => Mended(run, left: ["triage"]));
        using var flow = new OverSessions(Parse(MendsSmallOnes), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal(["fix", "abort"], Assert.Single(flow.Engine.OpenQuestions).Options);
        Assert.Single(runner.Started, step => step.Instance == "think");
    }

    /// <summary>
    /// A visit whose agent left the very problem it was taken for, mended the others and then failed, is tried again for those others alone, one visit for them all: the problem left is its new triage's, which a person tells to
    /// ignore, and nothing builds it. Where it left all there is, no visit is made. Red where the new visit is taken for the problem left.
    /// </summary>
    /// <param name="others">Whether it was given others.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedVisitTriedAgain_BuildsNothingItsAgentLeft(bool others)
    {
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: others ? [Small("a"), Small("b"), Small("c")] : [Small("a")]))
            .On("triage", (FlowStepRun run) => Sizes(run, ["a", "b", "c"], title => Sized(title, run.Issue!.Evidence.Contains("was to mend it", StringComparison.Ordinal) ? OlderIssueSize.Medium : OlderIssueSize.Small)))
            .On("mend", (FlowStepRun run) => Mended(run, left: ["triage"]))
            .On("shown", asked => FlowStepResult.Ended(passed: asked > 1, asked > 1 ? HarnessExit.Success : HarnessExit.CommandFailed, error: asked > 1 ? null : "it is red"));
        using var flow = new OverSessions(Parse(WithItsTests), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        var again = Assert.Single(flow.Engine.Instances.Values, step => step.Issue is { Title: "a" } && step.Spelling != "triage");
        flow.Answer(FlowQuestions.OlderIssue, again.Spelling, "ignore");
        flow.Answer("failure", Assert.Single(flow.Engine.OpenQuestions, question => question.Kind == "failure").AskedBy(flow.Engine), "retry");
        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        Assert.Equal(others ? ["triage", "triage+2"] : ["triage"], flow.Engine.Instances.Values.Where(step => step.IsRecoveryVisit).OrderBy(step => step.MadeAt).Select(step => step.RaisedBy!.Spelling));
        Assert.Equal(others ? 1 : 0, runner.Started.Count(step => step.Instance.EndsWith("diagnose", StringComparison.Ordinal)));
        // None of the others is triaged again while the failed visit's question is open, nor since.
        Assert.All(others ? new[] { "b", "c" } : [], title => Assert.Single(flow.Engine.Instances.Values, step => step.Issue?.Title == title));
        Assert.Equal(["triage", again.Spelling], flow.Engine.Instances.Values.Where(step => step.Issue is { Title: "a" }).OrderBy(step => step.MadeAt).Select(step => step.Spelling));
    }

    /// <summary>
    /// Of two remedies of one diagnosis, the one that is not to mend the red test of a joined issue is not held to it: its tests show that red, it is known to be the other's, and the remedy goes on. Red where what the visit was
    /// taken for alone is asked: the first remedy's tests then fail for the second's work.
    /// </summary>
    [Fact]
    public async Task TheRedTestOfAJoinedIssue_IsTheRemedysThatMendsIt_Alone()
    {
        const string Remedies = """
            name: flow
            maxReasoningAgents: 9
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: items
                  type: validate-plan
                  items: 'source.step'
                - name: remedies
                  dependsOn: [items]
                  forEach: 'items.items'
                  steps:
                    - name: tree
                      type: create-agent
                      agent: worker.md
                    - name: check
                      type: test
                      in: tree
                      dependsOn: [tree]
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
                onFailure: continue
            """;
        var red = new FlowRedTest("win", "Rates.B", "Rates");
        var failure = FlowOlderFailure.Of(red);
        var joined = new FlowPreExistingReport(failure.Title, "what it is", failure.Where, "proved", Blocks: true) { MetIn = 0, Shown = [red] };
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", attempt => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: attempt > 1 ? [] : [Issue("a"), joined]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "a")
                {
                    return await flow!.AfterAsync(over, "triage+2", FlowInstanceState.Done, Course("fix", "a"));
                }

                var joins = Course("join", run.Issue.Title).Output!;
                joins["joins"] = "triage";
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: joins);
            })
            .On("items", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = new JsonArray(new JsonObject { ["name"] = "first" }, new JsonObject { ["name"] = "second", ["mends"] = new JsonArray("Rates.B") }),
            }))
            .On("check", (FlowStepRun run) =>
            {
                if (run.Item.ToNode()!["name"]!.GetValue<string>() == "second")
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                    {
                        ["passed"] = true,
                        [FlowOlderFailure.Mended] = FlowRedToMend.Told(run.ToMend, _ => AgainOutcomes.Passed),
                    });
                }

                var proof = new FlowProof(FlowProof.CurrentSchema, run.Spelling, run.Attempt, "first",
                    [new("win", [new("Rates.B", "Rates", FlowProofVerdicts.Before, null, "it was red without them, twice", new FlowProofRuns("red", "red", "red", "red")) { Named = true }], null) { Told = true }]) { Ended = true, ItemSaid = "work item 'first'" };
                var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = "win" }) };
                RedProof.Tell(output, proof, "proof.json", new FlowInstanceTree(keyed: false));
                return new() { Asked = null, Passed = false, Exit = HarnessExit.CommandFailed, Legs = [new FlowLeg("win", LegVerdict.Failed)], Proof = proof, Output = output };
            });
        using var made = flow = new OverSessions(Parse(Remedies), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Empty(flow.Questions);
        Assert.Equal([FlowInstanceState.Done, FlowInstanceState.Done], flow.Engine.Instances.Values.Where(step => step.Step.Name == "check").Select(step => step.State));
    }

    /// <summary>Each step of the visit that mends an issue that stops a step goes before every other that waits, as its triage does; of any other issue, none does.</summary>
    /// <param name="blocks">Whether the issue stops a step.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheMendOfAnIssueThatStopsAStep_GoesFirst_AsItsTriageDoes(bool blocks)
    {
        var runner = new FakeRunner()
            .On("think", attempt => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: attempt > 1 ? [] : [Small("a", blocks: blocks)]))
            .On("triage", (FlowStepRun run) => Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Small, blocks: blocks)))
            .On("mend", (FlowStepRun run) => Mended(run));
        using var flow = new OverSessions(Parse(MendsSmallOnes), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());

        var mend = Assert.Single(flow.Engine.Instances.Values, step => step.Step.Name == "mend");
        Assert.Equal((blocks, blocks), (mend.MendsABlocker, FlowAdmissionOrder.Of(mend).Ahead));
    }

    /// <summary>
    /// The builder's answer names each problem by one of the ids it was given, once: an id that is none of them, a problem left with no reason and one answered twice are refused as it answers. One it says nothing of is not
    /// asked for again. Its own schema stands beside.
    /// </summary>
    [Fact]
    public void AMendsAnswer_NamesAProblemByItsId_Once()
    {
        const string Own = """{"type":"object","additionalProperties":false,"required":["summary"],"properties":{"summary":{"type":"string"}}}""";
        var output = new AgentOutput("mend", FlowMendAnswers.SchemaOf(Own, ["triage", "triage+2"])) { Holds = FlowMendAnswers.Problems };

        Assert.Empty(output.SchemaProblems());
        Assert.Equal([true, true, false, false, false, false], new[]
        {
            """{"summary":"s","mends":[{"id":"triage","outcome":"mended"},{"id":"triage+2","outcome":"left","why":"w","solution":"s","days":2}]}""",
            """{"summary":"s","mends":[]}""",
            """{"summary":"s"}""",
            """{"summary":"s","mends":[{"id":"triage+3","outcome":"mended"}]}""",
            """{"summary":"s","mends":[{"id":"triage","outcome":"left"}]}""",
            """{"summary":"s","mends":[{"id":"triage","outcome":"mended"},{"id":"triage","outcome":"left","why":"w","solution":"s","days":2}]}""",
        }.Select(answer => new StructuredOutputGate(output, new Masking()).Reads(Envelopes.Of(JsonNode.Parse(answer)!.AsObject()))));
    }

    /// <summary>
    /// One that stops its step is mended either way: a small one at once, asking nobody; of any other a person is asked how, with no answer that leaves it, and told of another long-term solution where there is one.
    /// </summary>
    /// <param name="size">How large its mend is judged.</param>
    /// <param name="asked">Whether a person is asked.</param>
    [Theory]
    [InlineData("small", false)]
    [InlineData("medium", true)]
    [InlineData("big", true)]
    public async Task OneThatStopsAStep_IsMendedEitherWay(string size, bool asked)
    {
        var runner = new FakeRunner()
            .On("think", attempt => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: attempt > 1 ? [] : [Small("a", blocks: true)]))
            .On("triage", (FlowStepRun run) => Sizes(run, ["a"], title => Sized(title, size, blocks: true, critical: true, other: "Read it whole, 3 days")))
            .On("mend", (FlowStepRun run) => Mended(run));
        using var flow = new OverSessions(Parse(MendsSmallOnes), runner, files: TogetherFiles);

        Assert.Equal(asked ? FlowRunStatus.Paused : FlowRunStatus.Done, await flow.SessionAsync());

        if (!asked)
        {
            Assert.Empty(flow.Questions);
            return;
        }

        var question = Assert.Single(flow.Engine.OpenQuestions);
        Assert.Equal(["fix", "abort"], question.Options);
        Assert.StartsWith("An older problem stops this work and has to be mended. How should it be?", question.Problem, StringComparison.Ordinal);
        Assert.Contains("Another long-term solution: Read it whole, 3 days.", question.Problem, StringComparison.Ordinal);
        Assert.Contains("It is critical", question.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// One that stops a step and repeats one a person ignored has to be mended all the same, and its mend is not small: its triage is told to say how large it is, and a person is asked how it is mended. Red where it is
    /// mended with nobody asked, or left.
    /// </summary>
    [Fact]
    public async Task ABigOneThatStopsAStep_AndRepeatsAnIgnoredOne_IsAskedHow()
    {
        IReadOnlyList<string> told = [];
        var text = MendsSmallOnes.Replace("  - name: triage\n", "  - name: later\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    dependsOn: [hold]\n    onPreExisting: triage\n  - name: hold\n    type: pause\n    question: go on\n    options: [yes, no]\n    dependsOn: [think]\n  - name: triage\n", StringComparison.Ordinal);
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]))
            .On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("b", blocks: true)]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "a")
                {
                    return Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Big));
                }

                var repeats = Sized("b", OlderIssueSize.Big, "duplicate", blocks: true);
                repeats["duplicates"] = "triage";
                told = await run.AnswerRefused!(repeats, over);
                repeats["course"] = "ask";
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: repeats);
            });
        using var flow = new OverSessions(Parse(text), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        flow.Answer(FlowQuestions.OlderIssue, "triage", "ignore");
        flow.Answer("pause", "hold", "yes");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Contains("which a person decided to leave", Assert.Single(told), StringComparison.Ordinal);
        Assert.Equal(["fix", "abort"], Assert.Single(flow.Engine.OpenQuestions).Options);
    }

    /// <summary>
    /// A repeat that stops its step waits for what a person is being asked; where they leave that problem, it has a triage of its own, and they are asked how it is mended. Red where it is mended with nobody asked, or
    /// its step goes on without it.
    /// </summary>
    /// <param name="said">What the repeat's own triage answers at first: that it is one, or that a person is to be asked, which the run has wait for the question asked before.</param>
    [Theory]
    [InlineData("duplicate")]
    [InlineData("ask")]
    public async Task ARepeatThatStopsAStep_OfOneAPersonThenIgnores_IsAskedHow(string said)
    {
        var asked = 0;
        var text = MendsSmallOnes.Replace("  - name: triage\n", "  - name: later\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    dependsOn: [think]\n    onPreExisting: triage\n  - name: triage\n", StringComparison.Ordinal);
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a")]))
            .OnAsync("later", async (_, over) => await flow!.AfterAsync(over, "triage", FlowInstanceState.Paused, FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("b", blocks: true)])))
            .On("triage", (FlowStepRun run) =>
            {
                if (run.Issue!.Title == "a")
                {
                    return Sizes(run, ["a"], title => Sized(title, OlderIssueSize.Medium));
                }

                var repeats = Sized("b", OlderIssueSize.Medium, ++asked == 1 ? said : "ask", blocks: true);
                repeats["duplicates"] = "triage";
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: repeats);
            });
        using var made = flow = new OverSessions(Parse(text), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());
        flow.Answer(FlowQuestions.OlderIssue, "triage", "ignore");
        Assert.Equal(FlowRunStatus.Paused, await flow.SessionAsync());

        Assert.Equal((2, "fix, abort"), (asked, string.Join(", ", Assert.Single(flow.Engine.OpenQuestions).Options)));
        Assert.Contains(flow.Said.Details, told => told.Detail.EndsWith("a person decided to leave what 'triage' holds, whose issue it repeats, and this one stops a step or is critical", StringComparison.Ordinal));
        Assert.DoesNotContain(runner.Started, step => step.Instance.EndsWith("diagnose", StringComparison.Ordinal));
    }

    /// <summary>The triage of an issue that stops a step goes before every other that waits, whichever was raised first.</summary>
    [Fact]
    public void TheTriageOfAnIssueThatStopsAStep_GoesFirst()
        => Assert.Equal(
            [new(true, 9, 1), new(false, 2, 0), new(false, 3, 0)],
            new FlowAdmissionOrder[] { new(false, 3, 0), new(true, 9, 1), new(false, 2, 0) }.Order());

    /// <summary>
    /// A cause two test steps meet, each with tests of its own, is one issue with one fix, whose tests are to show every test of both gone - also those met once the issue stood. Red where the fix is asked for the
    /// first step's alone.
    /// </summary>
    [Fact]
    public async Task ACauseMetAgainWithOtherTests_IsFixedOnce_ForAllOfThem()
    {
        static FlowStepResult Met(string test)
        {
            var issue = new FlowPreExistingReport("no key 'host'", "what it is", "src/a.cs", "proved", Blocks: false) { MetIn = 0, Shown = [new("win", test, "Rates")] };
            var output = new JsonObject { ["passed"] = true, ["red"] = new JsonArray(new JsonObject { ["leg"] = "win", ["tests"] = new JsonArray(new JsonObject { ["test"] = test, ["unit"] = "Rates" }) }) };
            OlderReds.Tell(output, [issue]);
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output, preExisting: [issue]);
        }

        IReadOnlyList<FlowRedToMend> asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("first", Met("Rates.A"))
            .On("second", Met("Rates.B"))
            .On("after", FlowStepResult.Ended(passed: true, HarnessExit.Success))

            // Its cause is met by both before it is judged: what comes after the second has run.
            .OnAsync("triage", async (run, over) => await flow!.AfterAsync(over, "after", FlowInstanceState.Done, Sizes(run, ["a"], title => Sized("a", OlderIssueSize.Small))))
            .On("mend", (FlowStepRun run) => Mended(run))
            .On("shown", (FlowStepRun run) =>
            {
                asked = run.ToMend;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["passed"] = true, [FlowOlderFailure.Mended] = FlowRedToMend.Told(run.ToMend, _ => AgainOutcomes.Passed) });
            });
        var text = WithItsTests
            .Replace("steps:\n  - name: think\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n", "steps:\n  - name: first\n    type: test\n    onPreExisting: triage\n  - name: second\n    type: test\n    dependsOn: [first]\n    onPreExisting: triage\n  - name: after\n    type: orient\n    dependsOn: [second]\n", StringComparison.Ordinal);
        using var made = flow = new OverSessions(Parse(text), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Single(runner.Started, step => step.Instance == "triage");
        Assert.Equal(["Rates.A", "Rates.B"], asked.Select(red => red.Test).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An issue another visit joined to a small one by its cause is in the item that mends it: the builder is told of it, though it has no mend of its own, and its red tests are to be seen passing. Red where it counts
    /// as mended by a fix that never heard of it.
    /// </summary>
    [Fact]
    public async Task AnIssueJoinedByItsCause_IsInTheItem_WithItsTests()
    {
        var item = string.Empty;
        IReadOnlyList<FlowRedToMend> asked = [];
        OverSessions? flow = null;
        var runner = new FakeRunner()
            .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [Small("a", "more"), Small("b", "more") with { Where = "src/b.cs", Shown = [new("win", "Rates.B", "Rates")] }]))
            .OnAsync("triage", async (run, over) =>
            {
                if (run.Issue!.Title == "a")
                {
                    // Its fix begins once the other has joined it.
                    return await flow!.AfterAsync(over, "triage+2", FlowInstanceState.Done, FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Sized("a", OlderIssueSize.Small)));
                }

                var joins = Course("join", "b").Output!;
                joins["joins"] = "triage";
                joins["size"] = new JsonObject { ["judged"] = OlderIssueSize.Medium, ["why"] = "it gives no solution", ["files"] = new JsonArray(), ["build"] = "", ["measureFirst"] = new JsonArray() };
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: joins);
            })
            .On("mend", (FlowStepRun run) =>
            {
                item = run.Item.ToNode()!["instructions"]!.GetValue<string>();
                return Mended(run);
            })
            .On("shown", (FlowStepRun run) =>
            {
                asked = run.ToMend;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["passed"] = true, [FlowOlderFailure.Mended] = FlowRedToMend.Told(run.ToMend, _ => AgainOutcomes.Passed) });
            });
        using var made = flow = new OverSessions(Parse(WithItsTests), runner, files: TogetherFiles);

        Assert.Equal(FlowRunStatus.Done, await flow.SessionAsync());
        Assert.Contains("1. a. Its id: `triage`. Where: src/Parser.cs, src/a.cs. Its mend: ", item, StringComparison.Ordinal);
        Assert.Contains("2. b. Its id: `triage+2`. Where: src/b.cs, src/Parser.cs. ", item, StringComparison.Ordinal);
        Assert.Contains("It has the cause of one above and goes with it: what it is", item, StringComparison.Ordinal);
        Assert.Equal(["Rates.B"], asked.Select(red => red.Test));
    }

    /// <summary>A size the run cannot go by is told the triage as it answers: none, one with no why, and one called small that is more than two hours, needs a measurement or names no file. Each course goes by the size.</summary>
    [Fact]
    public void ASizeTheRunCannotGoBy_IsRefused_AndEachCourseGoesByTheSize()
    {
        static bool NoDirectory(string path) => false;
        static JsonNode Answer(string? size, string why = "one line", string course = "fix") => new JsonObject { ["course"] = course, ["size"] = new JsonObject { ["judged"] = size, ["why"] = why } };

        Assert.Null(OlderIssueSize.Refusal(Answer("small"), 0.25m, ["a.cs"], NoDirectory, measures: false));
        Assert.Null(OlderIssueSize.Refusal(Answer("big"), 9m, [], NoDirectory, measures: true));
        Assert.All(
            new[]
            {
                OlderIssueSize.Refusal(new JsonObject(), 0.1m, ["a.cs"], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("huge"), 0.1m, ["a.cs"], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("medium", why: ""), 1m, ["a.cs"], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("small"), 0.26m, ["a.cs"], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("small"), 0.1m, ["a.cs"], NoDirectory, measures: true),
                OlderIssueSize.Refusal(Answer("small"), 0.1m, [], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("small"), 0.1m, ["a.cs", "src/B.cs (and its test)"], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("small"), 0.1m, ["src/**"], NoDirectory, measures: false),
                OlderIssueSize.Refusal(Answer("small"), 0.1m, ["src"], path => path == "src", measures: false),
            },
            Assert.NotNull);
        Assert.Equal(["fix", "fix", "ask", "ask", "join", "fix"], new[] { Answer("small"), Answer("small", course: "ask"), Answer("medium"), Answer("big", course: "ask"), Answer("small", course: "join"), Answer(null) }.Select(OlderIssueSize.CourseOf));
    }
}
