using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The red entries a reason step's prompt hands its conversation, as the engine tells the step's runner of them: each entry
/// with a digest carries from its making on the id <c>read_result</c> reads the digest's items by, and is told by that id
/// whatever step made it and whatever brought it to the prompt, for the runner to keep the digest by
/// (<see cref="FlowStepRun.RedReads"/>) - and nothing is told of an entry a model wrote; the prompt filled, and the runner
/// asked, in the one turn of the engine's loop that starts the step.
/// </summary>
public sealed class FlowRedHandingTests
{
    /// <summary>A runner that answers each step as its test scripted it, and keeps what each was asked with.</summary>
    private sealed class HandingRunner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Each prompt a step was asked with, by its spelling.</summary>
        public Dictionary<string, string> Prompts { get; } = new(StringComparer.Ordinal);

        /// <summary>Each entry a step was handed: the step asked, then what it was told of the entry.</summary>
        public List<(string Asked, RedRead Red)> Handed { get; } = [];

        /// <summary>Answers <paramref name="step"/> by its script.</summary>
        public HandingRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            if (run.Prompts?.GetValueOrDefault("prompt") is { } prompt)
            {
                lock (Prompts)
                {
                    Prompts[run.Spelling] = FlowTemplate.Joined(prompt);
                    Handed.AddRange(run.RedReads.Select(red => (run.Spelling, red)));
                }
            }

            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            return Task.FromResult(script(run));
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>What a leg step asked by <paramref name="run"/> ends with, done: an output holding one red entry with a digest, which carries its id, and one without.</summary>
    private static FlowStepResult Red(FlowStepRun run, bool passed = false)
        => FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: JsonNode.Parse($$$"""
                {"passed": {{{(passed ? "true" : "false")}}}, "red": [
                  {"leg": "win", "verdict": "failed", "phase": "build", "detail": "the build failed", "tail": [], "digest": {"errors": 1, "first": {"item": "d1", "kind": "diagnostic"}}, "log": "win.build.log", "read": "{{{KeptResults.EntryId(run.Instance, "win")}}}"},
                  {"leg": "lin", "verdict": "failed", "phase": "build", "detail": "the build failed", "tail": ["boom"], "log": null}
                ], "runDirectory": null}
                """)) with
        {
            RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], []), null],
        };

    /// <summary>
    /// A reason step whose prompt reads a leg step's red entries - by the step's name, and as the recovery's
    /// <c>{source.red}</c> - is handed each entry as the step made it, with the id its digest's items are read by, its
    /// runner told of each with a digest as it is asked (the id, the leg step's instance, the agent it works in, the leg and
    /// the log the entry names) once however often the prompt reads it. An entry a model's output holds is told of only where
    /// it carries an id the run gave one, and then as the run keeps that one, never with the log the model's copy names; an id
    /// no step was given is told of nowhere. Red where what a model answered is taken as a step's (FlowCoordinator's
    /// TakeReds), or what a copy says is told in the place of what the run keeps (RedReads.In).
    /// </summary>
    [Fact]
    public async Task APromptReadingALegStepsRedEntries_IsToldEachDigestsRead_AndNoneAModelWrote()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  prompt: diagnose.md
                  outputs: out.json
            steps:
              - name: build
                type: build
                onFailure: recover
              - name: planted
                type: reason
                prompt: planted.md
                outputs: out.json
              - name: think
                type: reason
                prompt: think.md
                outputs: out.json
                dependsOn: [build, planted]
            """);
        var runner = new HandingRunner()
            .On("build", run => run.Visit == 1
                ? Red(run) with { Passed = false, Exit = HarnessExit.CommandFailed, Error = "leg 'win' ended Red (20)" }
                : Red(run, passed: true))
            .On("planted", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse($$"""{"red": [{"leg": "x", "digest": {"errors": 1}, "log": "x.log", "read": "{{Forged}}"}]}""")));
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, named) => named switch
            {
                "diagnose.md" => "{source.red}",
                "think.md" => "{planted.red} | {build.red} | {build.red}",
                _ => "Do it.",
            });
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

        // Each asked for the visit of the leg step it reads: the failed one by the recovery, the one after it by the step after.
        Assert.Equal(
            [
                ("recover.diagnose", (string?)null, (string?)"win", (string?)"win.build.log"),
                ("think", null, "win", "win.build.log"),
            ],
            runner.Handed.Select(handed => (handed.Asked, handed.Red.WorksIn, handed.Red.Leg, handed.Red.Log)));
        Assert.All(runner.Handed, handed => Assert.Equal(KeptResults.EntryId(handed.Red.Instance, "win"), handed.Red.Id));
        Assert.NotEqual(runner.Handed[0].Red.Instance, runner.Handed[1].Red.Instance);
        Assert.Contains(runner.Handed[1].Red.Instance, coordinator.Instances.Values.Where(instance => instance.Step.Name == "build").Select(instance => instance.Id));

        static string Entries(string read)
            => """[{"leg":"win","verdict":"failed","phase":"build","detail":"the build failed","tail":[],"digest":{"errors":1,"first":{"item":"d1","kind":"diagnostic"}},"log":"win.build.log","read":"@READ@"},{"leg":"lin","verdict":"failed","phase":"build","detail":"the build failed","tail":["boom"],"log":null}]"""
                .Replace("@READ@", read, StringComparison.Ordinal);

        Assert.Equal(Entries(runner.Handed[0].Red.Id), runner.Prompts["recover.diagnose"]);
        Assert.Equal(
            $$"""[{"leg":"x","digest":{"errors":1},"log":"x.log","read":"{{Forged}}"}] | {{Entries(runner.Handed[1].Red.Id)}} | {{Entries(runner.Handed[1].Red.Id)}}""",
            runner.Prompts["think"]);
    }

    /// <summary>An id spelt as a handed thing's that no step's entry was given.</summary>
    private static string Forged { get; } = KeptResults.HandedPrefix + new string('0', 64);

    /// <summary>
    /// A red entry that hands a root is told a conversation's runner by its id whatever brought it to the prompt, and
    /// whatever step made it: read of the iteration before (<c>previous</c>), of a step read whole, of a wait for CI's
    /// checks, as a use's input - the shipped pipeline's <c>baselineRed</c> - as an output a use declares, as a list a group
    /// gathers, and as the run's own words of what is red, whose line says the id. Red where any route loses it: where the
    /// entries are told by the type of the step that is read, or by the step and not by the entry (FlowCoordinator's
    /// TakeReds, RedReads.In), or <c>{run.red}</c> says no id to a prompt (FlowChecks.RedLines).
    /// </summary>
    [Fact]
    public async Task ARedEntry_IsToldByItsId_WhateverRouteBroughtItToThePrompt()
    {
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: build
                    type: build
                  - name: ci
                    type: ci-wait
                    commit: c1
                  - name: rounds
                    repeat:
                      until: again.done
                      maxIterations: 2
                    steps:
                      - name: form
                        type: build
                      - name: again
                        type: reason
                        prompt: again.md
                        outputs: out.json
                        dependsOn: [form]
                  - name: piped
                    use: ./pipe/pipe.yml
                    dependsOn: [build]
                    with:
                      baselineRed: build.red ?? null
                  - name: lenses
                    gather: [red]
                    steps:
                      - name: lens
                        type: build
                  - name: whole
                    type: reason
                    prompt: whole.md
                    outputs: out.json
                    dependsOn: [build]
                  - name: checks
                    type: reason
                    prompt: checks.md
                    outputs: out.json
                    dependsOn: [ci]
                  - name: declared
                    type: reason
                    prompt: declared.md
                    outputs: out.json
                    dependsOn: [piped]
                  - name: gathered
                    type: reason
                    prompt: gathered.md
                    outputs: out.json
                    dependsOn: [lenses]
                  - name: said
                    type: reason
                    prompt: said.md
                    outputs: out.json
                    dependsOn: [build, ci, rounds, piped, lenses]
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: baselineRed
                    kind: value
                outputs:
                  - name: red
                    from: inner.red
                steps:
                  - name: inner
                    type: build
                  - name: mend
                    type: reason
                    prompt: mend.md
                    outputs: out.json
                    dependsOn: [inner]
                """);
        Assert.Empty(problems);
        var entries = new List<(string Spelling, string Id)>();
        var runner = new HandingRunner();

        foreach (var step in new[] { "build", "ci", "form", "lens", "inner" })
        {
            runner.On(step, run =>
            {
                lock (entries)
                {
                    entries.Add((run.Spelling, KeptResults.EntryId(run.Instance, "win")));
                }

                return Red(run);
            });
        }

        runner.On("again", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["done"] = run.Prompts!["prompt"].Any(piece => piece.Text.Contains(KeptResults.HandedPrefix, StringComparison.Ordinal)) }));
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, named) => named switch
            {
                "again.md" => "{previous.form.red}",
                "whole.md" => "{build}",
                "checks.md" => "{ci.red}",
                "mend.md" => "{input.baselineRed}",
                "declared.md" => "{piped.red}",
                "gathered.md" => "{lenses.red}",
                "said.md" => "{run.red}",
                _ => throw new ArgumentException(named),
            });
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

        var ids = entries.ToDictionary(entry => entry.Spelling, entry => entry.Id, StringComparer.Ordinal);

        Assert.Equal(6, ids.Count);

        // The second iteration reads the first one's, and no other step is told of more than its prompt hands; the run's own
        // words of what is red hand every one.
        Assert.Equal(
            [
                ("checks", "ci"),
                ("declared", "piped.inner"),
                ("gathered", "lenses.lens"),
                ("piped.mend", "build"),
                ("rounds#2.again", "rounds#1.form"),
                ("whole", "build"),
            ],
            runner.Handed.Where(handed => handed.Asked != "said").Select(handed => (handed.Asked, ids.Single(id => id.Value == handed.Red.Id).Key)).Order());
        Assert.Equal(
            ids.Values.Order(StringComparer.Ordinal),
            runner.Handed.Where(handed => handed.Asked == "said").Select(handed => handed.Red.Id).Order(StringComparer.Ordinal));
        Assert.Contains(
            $"build (build) in the main tree: win failed at build - gcc a.c(3): no x - its items, whole: {AgentTools.ReadResult} with id '{ids["build"]}'\n",
            runner.Prompts["said"],
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A prompt that reads the lines of one red entry of a list is filled again for that entry's log alone: what it read is kept
    /// no wider than its path needs, the entry its index names rather than the list; and it hands no entry by its id, for it says
    /// none. Red where the path's read stops at the index (FlowReads.Narrowed), for the prompt is then held to every log of the
    /// list.
    /// </summary>
    [Fact]
    public async Task APromptReadingOneEntryOfTheList_IsHandedThatEntryAlone()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: build
              - name: think
                type: reason
                prompt: think.md
                outputs: out.json
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        IReadOnlyList<RedRead>? reds = null;
        var runner = new HandingRunner().On("build", TwoLogs).On("think", run =>
        {
            reds = run.PromptFills["prompt"].Reds;

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, _) => "{build.red[1].tail}");

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal(["b.log"], reds!.Select(red => red.Log));
        Assert.Empty(runner.Handed);
    }

    /// <summary>
    /// A run a resume takes up knows the red entries its records hold by their ids, as the session that took them did, so a
    /// prompt filled after the resume hands them with their reads. Red where the resume takes none of them (FlowCoordinator's
    /// TakeReds, asked as a record is applied).
    /// </summary>
    [Fact]
    public async Task ARedEntryTakenBeforeAPause_IsToldByItsId_AfterTheResume()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: build
              - name: think
                type: reason
                prompt: think.md
                outputs: out.json
                dependsOn: [build]
            """);
        var harness = new HarnessFactory();
        var layout = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var cancel = TestContext.Current.CancellationToken;
        FlowCoordinator? session = null;
        string? id = null;

        using (var records = Records())
        {
            session = TestAdvice.Coordinator(
                definition,
                new HandingRunner().On("build", run =>
                {
                    id = KeptResults.EntryId(run.Instance, "win");
                    session!.RequestPause("command");

                    return Red(run);
                }),
                new RunnerFacts(),
                new JumpingClock(),
                records: records,
                workflowFile: (_, _) => "{build.red}");

            Assert.Equal(FlowRunStatus.Paused, (await session.EndsAsync(cancel)).Status);
        }

        using var again = Records();
        var runner = new HandingRunner();
        var resumed = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            records: again,
            resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!),
            workflowFile: (_, _) => "{build.red}");

        Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
        Assert.Equal([("think", id, (string?)"win", (string?)"win.build.log")], runner.Handed.Select(handed => (handed.Asked, (string?)handed.Red.Id, handed.Red.Leg, handed.Red.Log)));
    }

    /// <summary>
    /// A part of a red entry the run carries on - the lines of one as a use's input, as the output the use declares, as the
    /// list a group gathers of such outputs, and as each work item of a list made of them - is told again from the entry, in
    /// the session that carried it and, read back from the run's records, in the one that takes the run up - before the use's step
    /// that reads its inputs, before the items' own steps, or after both. A step its policy keeps nothing from is told each as it
    /// was carried, and the id an entry's <c>read</c> gave where the entry is told to it by that id. Red where a value
    /// carried on says nothing of where it came from (FlowCoordinator's OriginOf, Gather, OpenTheItems), a resume reads none
    /// of it back (TakeTheOrigins), or an item or an id is withheld from a step that may be told it (FlowOriginsTold).
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("first")]
    [InlineData("before")]
    [InlineData("hold")]
    public async Task APartOfARedEntry_CarriedOnByAnyRoute_IsToldFromTheEntry_AfterAResumeToo(string pausesIn)
    {
        using var temp = new TempDirectory();
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: build
                    type: build
                  - name: group
                    gather: [lines]
                    dependsOn: [build]
                    steps:
                      - name: piped
                        use: ./pipe/pipe.yml
                        with:
                          lines: "{build.red[0].detail}"
                          list: build.red[0].tail
                          read: build.red[0].read
                  - name: each
                    forEach: group.lines
                    dependsOn: [group]
                    steps:
                      - name: before
                        type: orient
                      - name: item
                        type: reason
                        prompt: item.md
                        outputs: out.json
                        dependsOn: [before]
                  - name: hold
                    type: build
                    dependsOn: [group]
                  - name: last
                    type: reason
                    prompt: last.md
                    outputs: out.json
                    dependsOn: [each, hold]
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: lines
                    kind: text
                  - name: list
                    kind: value
                  - name: read
                    kind: value
                outputs:
                  - name: lines
                    from: input.list
                steps:
                  - name: first
                    type: orient
                  - name: inner
                    type: reason
                    prompt: inner.md
                    outputs: out.json
                    dependsOn: [first]
                """);
        Assert.Empty(problems);

        var harness = new HarnessFactory();
        var layout = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var cancel = TestContext.Current.CancellationToken;
        var told = new System.Collections.Concurrent.ConcurrentDictionary<string, (string Denied, string Allowed)>(StringComparer.Ordinal);
        string? id = null;
        FlowCoordinator? session = null;

        FlowStepResult Asked(FlowStepRun run)
        {
            if (run.PromptFills.TryGetValue("prompt", out var fill))
            {
                var logs = new RedLogs(fill.Reds);
                string Told(Func<string, RedRead, string?> named)
                    => FlowTemplate.Joined(fill.Over(value => logs.Said(value, named, _ => new RedKept(DigestFound.Unread("gone"), new HandedToAModel(null, ["ends"])))).Pieces);
                told[run.Spelling] = (Told((_, _) => null), Told((_, red) => red.Id));
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        FlowStepResult Holds(FlowStepRun run)
        {
            if (run.Step.Name == pausesIn)
            {
                session!.RequestPause("command");
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        HandingRunner Runner() => new HandingRunner()
            .On("build", run =>
            {
                id = KeptResults.EntryId(run.Instance, "win");

                return FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: JsonNode.Parse($$"""{"passed": false, "red": [{"leg": "win", "verdict": "failed", "phase": "build", "detail": "the build failed", "tail": ["begins", "ends"], "digest": null, "log": "win.build.log", "read": "{{id}}"}]}""")) with
                {
                    RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], [])],
                };
            })
            .On("first", Holds)
            .On("before", Holds)
            .On("hold", Holds)
            .On("inner", Asked)
            .On("item", Asked)
            .On("last", Asked);

        static string Prompt(string named) => named switch
        {
            "inner.md" => "{input.list} {input.lines} {input.read}",
            "item.md" => "{item}",
            "last.md" => "{group.lines} {group.piped.lines}",
            _ => throw new ArgumentException(named),
        };

        using (var records = Records())
        {
            session = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new JumpingClock(), records: records, workflowFile: (_, named) => Prompt(named));

            Assert.Equal(pausesIn.Length > 0 ? FlowRunStatus.Paused : FlowRunStatus.Done, (await session.EndsAsync(cancel)).Status);
        }

        if (pausesIn.Length > 0)
        {
            using var again = Records();
            var resumed = TestAdvice.Coordinator(
                definition,
                Runner(),
                new RunnerFacts(),
                new JumpingClock(),
                records: again,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!),
                workflowFile: (_, named) => Prompt(named));

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
        }

        // A work item is one line of the log, and nothing tells whether it is of the last ones: it is told as nothing.
        Assert.Equal(
            [
                ("each[0].item", "null", "begins"),
                ("each[1].item", "null", "ends"),
                ("group.piped.inner", $"[\"ends\"] the build failed {id}", $"[\"begins\",\"ends\"] the build failed {id}"),
                ("last", "[\"ends\"] [\"ends\"]", "[\"begins\",\"ends\"] [\"begins\",\"ends\"]"),
            ],
            told.OrderBy(step => step.Key, StringComparer.Ordinal).Select(step => (step.Key, step.Value.Denied, step.Value.Allowed)));
    }

    /// <summary>An advisor that keeps what it is asked, and answers as a test says.</summary>
    private sealed class AskedAdvisor(Func<FlowAdvisorCall, CancellationToken, Task<FlowAdvice>> answer) : IFlowAdvisorRunner
    {
        /// <summary>Each asking, in order.</summary>
        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(call);
            }

            return answer(call, cancellationToken);
        }
    }

    /// <summary>
    /// A pause step's question that says a red entry's lines, an input its advisor's workflow was used with and what a loop
    /// left are each handed the advisor with where they came from and the entries they name, so its runner tells it each as its
    /// own policy lets it be told: asked at once, by the session that takes the run up after a stop ended the asking, and after
    /// the process ended as the question was to be written, for the step's record, written before it, holds the question and
    /// where it came from. Red where the question, the inputs or what the loops left say nothing of where they came from
    /// (FlowCoordinator's SeekAdvice, FlowRunValuesKept.Read), the step's record does not say it (Snapshot), says it only after
    /// the question is written (Ask), or a resume takes none of it back (TakeTheOrigins).
    /// </summary>
    /// <param name="ends">What ends the first session, where its asking is not answered.</param>
    [Theory]
    [InlineData("")]
    [InlineData("stopped")]
    [InlineData("ended")]
    public async Task AQuestionOfARedEntry_IsHandedItsAdvisor_WithWhereItCameFrom_AfterAResumeToo(string ends)
    {
        using var temp = new TempDirectory();
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                answers:
                  loopBound: accept
                steps:
                  - name: build
                    type: build
                  - name: lines
                    dependsOn: [build]
                    repeat:
                      until: build.passed
                      maxIterations: 1
                      leftover: build.red[0].tail
                    steps:
                      - name: once
                        type: orient
                  - name: piped
                    use: ./pipe/pipe.yml
                    useParentLimits: false
                    dependsOn: [lines]
                    with:
                      list: union(build.red[0].tail, build.red[1].tail)
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                advisor:
                  agent: advisor
                  prompt: advise.md
                  tier: best
                inputs:
                  - name: list
                    kind: value
                steps:
                  - name: approval
                    type: pause
                    question: 'It printed {input.list}. Go on?'
                    options: [go, stay]
                """);
        Assert.Empty(problems);

        var harness = new HarnessFactory();
        var layout = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var cancel = TestContext.Current.CancellationToken;
        FlowCoordinator? session = null;
        var answers = new HandingRunner().On("build", TwoLogs);
        var first = new AskedAdvisor(async (_, token) =>
        {
            if (ends == "stopped")
            {
                session!.RequestStop();
                await new StepStarts.Gate(answers.Starts).Hand(token);
            }

            return new FlowAdvice("go", "it may", null);
        });
        var second = new AskedAdvisor((_, _) => Task.FromResult(new FlowAdvice("go", "it may", null)));

        FlowCoordinator Coordinator(IFlowRecords records, AskedAdvisor advisor, FlowResumeState? resume = null)
            => TestAdvice.Coordinator(
                definition,
                answers,
                new RunnerFacts(),
                new JumpingClock(),
                records: records,
                resume: resume,
                advisor: advisor,
                workflowFile: (_, named) => named == "advise.md" ? "{question.problem} | {input.list} | {run.leftover}" : "Go on.");

        using (var records = Records())
        {
            session = Coordinator(ends == "ended" ? new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Count > 0) : records, first);

            Assert.Equal(ends == "stopped" ? FlowRunStatus.Stopped : FlowRunStatus.Paused, (await session.EndsAsync(cancel)).Status);
        }

        // The question is said to a person in plain words; the prompt's own names are filled for a model, as JSON.
        const string Asked = "It printed a ends; b1. Go on?";
        const string Whole = """["a ends","b1"]""";
        const string Left = "'lines' left [\"a ends\"]";

        Assert.Equal((2, $"{Asked} | {Whole} | {Left}", string.Empty), Told(Assert.Single(first.Asked)));

        if (ends.Length == 0)
        {
            return;
        }

        using (var again = Records())
        {
            session = Coordinator(again, second, new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

            Assert.Equal(FlowRunStatus.Paused, (await session.EndsAsync(cancel)).Status);
        }

        Assert.Equal((2, $"{Asked} | {Whole} | {Left}", string.Empty), Told(Assert.Single(second.Asked)));

        // What the call carries, as a runner whose policy keeps it from a.log alone tells it.
        static (int Reds, string Prompt, string Why) Told(FlowAdvisorCall call)
        {
            var fill = new FlowPromptFill(
                call.Prompt.Text!,
                path => path.Root switch
                {
                    "question" => new(FlowValue.Of(new JsonObject { ["problem"] = call.Problem }), 0) { From = call.ProblemFrom is { } from ? new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["problem"] = from } : null },
                    "input" => new(FlowValue.Of(call.Inputs), 0) { From = call.InputsFrom },
                    _ => call.Prompt.Values.Read(path),
                },
                _ => null);
            Assert.NotNull(fill.Fill([], out _));
            var logs = new RedLogs(call.Reds);
            var (pieces, _, untold) = fill.Close(call.Reds).Over(value => logs.Said(value, (log, red) => log == "a.log" ? null : red.Id, red => new RedKept(DigestFound.Unread("gone"), new HandedToAModel(null, [$"{red.Leg} ends"]))));

            return (call.Reds.Count, FlowTemplate.Joined(pieces), string.Join(' ', untold));
        }
    }

    /// <summary>The red entries of two legs, each the last lines of a log of its own, and a list that came of neither: what <c>build</c> ends with below.</summary>
    private static FlowStepResult TwoLogs(FlowStepRun run)
        => FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: JsonNode.Parse($$"""
                {"passed": false, "notes": ["n1"], "red": [
                  {"leg": "a", "tail": ["a1"], "digest": null, "log": "a.log", "read": "{{KeptResults.EntryId(run.Instance, "a")}}"},
                  {"leg": "b", "tail": ["b1"], "digest": null, "log": "b.log", "read": "{{KeptResults.EntryId(run.Instance, "b")}}"}
                ]}
                """)) with
        {
            RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], []), ResultDigest.Of([new Diagnostic("gcc", "error", null, "no y", "b.c", 3)], [], [])],
        };

    /// <summary>What the prompt of <paramref name="run"/> says to a step that may read every log but <c>a.log</c>, and why each value told as null was.</summary>
    private static (string Prompt, string Why) ToldButOfA(FlowStepRun run)
    {
        var fill = run.PromptFills["prompt"];
        var logs = new RedLogs(fill.Reds);
        var (pieces, _, untold) = fill.Over(value => logs.Said(value, (log, red) => log == "a.log" ? null : red.Id, red => new RedKept(DigestFound.Unread("gone"), new HandedToAModel(null, [$"{red.Leg} ends"]))));

        return (FlowTemplate.Joined(pieces), string.Join(' ', untold));
    }

    /// <summary>
    /// A work item is held to the logs of the entry it was read of, and to no other: of a list joined of two legs' lines and of
    /// one that came of no log, of a list whose first side was passed over, of the same list read of a use's input, and of one a
    /// group gathers of a member's lines and another's list that came of none - the first leg's alone is told as nothing, and why
    /// once. Red where an item is held to every log its list was read beside (FlowItemLogs), to that of another member of the
    /// join (FlowExpression's Union), or to that of a side passed over (its Coalesce).
    /// </summary>
    [Fact]
    public async Task AWorkItem_IsHeldToTheLogsOfTheEntryItWasReadOf_AndToNoOther()
    {
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: build
                    type: build
                  - name: joined
                    forEach: union(build.red[0].tail, build.red[1].tail, build.notes)
                    dependsOn: [build]
                    steps:
                      - name: item
                        type: reason
                        prompt: item.md
                        outputs: out.json
                  - name: either
                    forEach: build.red[0].digest ?? build.red[1].tail
                    dependsOn: [build]
                    steps:
                      - name: item
                        type: reason
                        prompt: item.md
                        outputs: out.json
                  - name: lines
                    gather: [lines]
                    dependsOn: [build]
                    steps:
                      - name: whole
                        use: ./pipe/pipe.yml
                        with:
                          list: union(build.red[0].tail, build.red[1].tail)
                      - name: notes
                        use: ./pipe/pipe.yml
                        with:
                          list: build.notes
                  - name: gathered
                    forEach: lines.lines
                    dependsOn: [lines]
                    steps:
                      - name: item
                        type: reason
                        prompt: item.md
                        outputs: out.json
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: list
                    kind: value
                outputs:
                  - name: lines
                    from: input.list
                steps:
                  - name: each
                    forEach: input.list
                    steps:
                      - name: item
                        type: reason
                        prompt: item.md
                        outputs: out.json
                """);
        Assert.Empty(problems);

        var cancel = TestContext.Current.CancellationToken;
        var told = new System.Collections.Concurrent.ConcurrentDictionary<string, (string Prompt, string Why)>(StringComparer.Ordinal);
        var coordinator = TestAdvice.Coordinator(
            definition,
            new HandingRunner()
                .On("build", TwoLogs)
                .On("item", run =>
                {
                    // An item read of no log is told as it stands, and its prompt says nothing of where it came from.
                    told[run.Spelling] = run.PromptFills.ContainsKey("prompt") ? ToldButOfA(run) : (FlowTemplate.Joined(run.Prompts!["prompt"]), string.Empty);

                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }),
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, _) => "{item}");

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);

        const string Why = "The work item is told as null, for this step's policy keeps it from a log the item was read of.";

        Assert.Equal(
            [
                ("either[0].item", "b1", ""),
                ("gathered[0].item", "null", Why),
                ("gathered[1].item", "b1", ""),
                ("gathered[2].item", "n1", ""),
                ("joined[0].item", "null", Why),
                ("joined[1].item", "b1", ""),
                ("joined[2].item", "n1", ""),
                ("lines.notes.each[0].item", "n1", ""),
                ("lines.whole.each[0].item", "null", Why),
                ("lines.whole.each[1].item", "b1", ""),
            ],
            told.OrderBy(step => step.Key, StringComparer.Ordinal).Select(step => (step.Key, step.Value.Prompt, step.Value.Why)));
    }

    /// <summary>
    /// What a group gathered of a red entry's lines is told to the recovery of the group's failure as it is to every other step:
    /// made again from the entry. Red where a step's output read as <c>source</c> says nothing of where it came from
    /// (FlowCoordinator's reader of <c>source</c>).
    /// </summary>
    [Fact]
    public async Task WhatAGroupGatheredOfARedEntry_IsToldFromTheEntry_ToTheRecoveryOfItsFailure()
    {
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: reason
                      prompt: diagnose.md
                      outputs: out.json
                steps:
                  - name: build
                    type: build
                  - name: group
                    gather: [lines]
                    dependsOn: [build]
                    onFailure: recover
                    steps:
                      - name: piped
                        use: ./pipe/pipe.yml
                        with:
                          list: build.red[0].tail
                      - name: fails
                        type: orient
                        dependsOn: [piped]
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: list
                    kind: value
                outputs:
                  - name: lines
                    from: input.list
                steps:
                  - name: first
                    type: orient
                  - name: inner
                    type: reason
                    prompt: inner.md
                    outputs: out.json
                    dependsOn: [first]
                """);
        Assert.Empty(problems);

        var cancel = TestContext.Current.CancellationToken;
        var failed = 0;
        string? told = null;
        var coordinator = TestAdvice.Coordinator(
            definition,
            new HandingRunner()
                .On("build", TwoLogs)
                .On("fails", _ => Interlocked.Increment(ref failed) == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it failed") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                .On("diagnose", run =>
                {
                    told = ToldButOfA(run).Prompt;

                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }),
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, named) => named == "diagnose.md" ? "{source.step}: {source.lines}" : "Go on.");

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal("group: [\"a ends\"]", told);
    }

    /// <summary>
    /// A session that ended between a step's own record, which names where a value of it came from, and the line that says so
    /// leaves a number no line says: the resume goes on and says the step differs, as after any such end; the value is told to no
    /// step, and why; the number is given to no other value, nor is the highest a line says that no record names any more, let
    /// go; and the state reads again. A record that names one for a step that opens no scope to hold it is refused. Red where the
    /// resume refuses a number its own records name (FlowResume.Load), or numbers a value as one before it, or numbers from the
    /// origins the records reach alone (FlowCoordinator.TakeTheOrigins).
    /// </summary>
    [Fact]
    public async Task AValueWhoseOriginNoLineSays_IsToldToNoStep_AndItsNumberIsNoneOthers()
    {
        using var temp = new TempDirectory();
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: build
                    type: build
                  - name: loop
                    dependsOn: [build]
                    repeat:
                      until: build.passed == false
                      maxIterations: 1
                    steps:
                      - name: once
                        type: orient
                  - name: piped
                    use: ./pipe/pipe.yml
                    dependsOn: [loop]
                    with:
                      list: build.red[0].tail
                  - name: after
                    use: ./pipe/pipe.yml
                    dependsOn: [piped]
                    with:
                      list: build.red[1].tail
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: list
                    kind: value
                outputs:
                  - name: lines
                    from: input.list
                steps:
                  - name: first
                    type: orient
                  - name: inner
                    type: reason
                    prompt: inner.md
                    outputs: out.json
                    dependsOn: [first]
                """);
        Assert.Empty(problems);

        var harness = new HarnessFactory();
        var layout = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        FlowResumeState Resumed() => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var cancel = TestContext.Current.CancellationToken;
        var told = new Dictionary<string, (string Prompt, string Why)>(StringComparer.Ordinal);
        FlowCoordinator? session = null;

        HandingRunner Runner() => new HandingRunner()
            .On("build", TwoLogs)
            .On("first", _ =>
            {
                session!.RequestPause("command");

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("inner", run =>
            {
                told[run.Spelling] = ToldButOfA(run);

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        FlowCoordinator Coordinator(FlowRunRecords records, FlowResumeState? resume)
            => TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new JumpingClock(), records: records, resume: resume, workflowFile: (_, _) => "{input.list}");

        using (var records = Records())
        {
            session = Coordinator(records, null);
            Assert.Equal(FlowRunStatus.Paused, (await session.EndsAsync(cancel)).Status);
        }

        // The highest number a line says is one no record names any more, let go as a value made anew lets its old one go.
        var lines = File.ReadAllLines(layout.StepsFile);
        var last = Array.FindLastIndex(lines, line => JsonNode.Parse(line)!["origins"] is JsonArray);
        Assert.True(last >= 0, "no line says an origin");
        var saying = JsonNode.Parse(lines[last])!.AsObject();
        saying["origins"]!.AsArray().Add(new JsonObject { ["number"] = 150, ["kind"] = "Lost", ["written"] = string.Empty, ["reads"] = new JsonArray() });
        lines[last] = saying.ToJsonString(DssHarness.Core.FileSystem.JsonStateFile.LineOptions);
        File.WriteAllText(layout.StepsFile, string.Concat(lines.Select(line => line + "\n")));
        harness.OrchestrationStore.WriteFlowState(layout, harness.OrchestrationStore.ReadFlowState(layout)! with { Log = new FlowStepsAt(DssHarness.Core.Orchestration.OrchestratorLayout.StepsFileName, new FileInfo(layout.StepsFile).Length) });

        string FileOf(string step) => Path.Combine(layout.InstanceDirectory(harness.FileSystem, session.Instances[step].Id, null), DssHarness.Core.Orchestration.OrchestratorLayout.StepRecordFileName);
        JsonObject RecordOf(string step) => JsonNode.Parse(File.ReadAllText(FileOf(step)))!.AsObject();
        static void Says(JsonObject record, string name, long number) => record["origins"] = new JsonArray(new JsonObject { ["name"] = name, ["number"] = number });

        // The line that says the number its record names was never written.
        var piped = RecordOf("piped");
        Says(piped, "input.list", 99);
        File.WriteAllText(FileOf("piped"), piped.ToJsonString());

        // And one whose step opens no scope that holds an input: a loop's own record, which its iterations' stand under.
        var loop = File.ReadAllText(FileOf("loop"));
        var scopeless = RecordOf("loop");
        scopeless["inputs"] = new JsonObject { ["list"] = "x" };
        Says(scopeless, "input.list", 99);
        File.WriteAllText(FileOf("loop"), scopeless.ToJsonString());

        using (var records = Records())
        {
            var both = Resumed();
            Assert.Equal([session.Instances["loop"].Id, session.Instances["piped"].Id], both.Differing);

            var refused = Assert.Throws<HarnessException>(() => Coordinator(records, both));
            Assert.Equal((HarnessExit.Refused, "'loop' says where 'input.list' came from, and its step opens no scope that holds one; the run's state and the definition do not agree, and a record is never guessed at"), (refused.ExitCode, refused.Message));
        }

        File.WriteAllText(FileOf("loop"), loop);

        // The take-up before wrote the index by the steps' own records, so the loop's alone, put back as it was, differs from it now.
        var resume = Resumed();
        Assert.Equal([session.Instances["loop"].Id], resume.Differing);

        for (var sessions = 0; sessions < 3; sessions++)
        {
            using var records = Records();
            session = Coordinator(records, resume);

            if ((await session.EndsAsync(cancel)).Status == FlowRunStatus.Done)
            {
                break;
            }

            records.Dispose();
            resume = Resumed();
        }

        Assert.Equal(FlowRunStatus.Done.ToString(), harness.OrchestrationStore.ReadFlow(layout)!.Status);
        Assert.Equal(
            [
                ("after.inner", "[\"b1\"]", ""),
                ("piped.inner", "null", "A value the run carried on is told as null, for the session that made it ended before the run's records said what it was read of."),
            ],
            told.OrderBy(step => step.Key, StringComparer.Ordinal).Select(step => (step.Key, step.Value.Prompt, step.Value.Why)));

        var origins = File.ReadLines(layout.StepsFile).SelectMany(line => JsonNode.Parse(line)!["origins"]?.AsArray() ?? []).Select(origin => (Number: origin!["number"]!.GetValue<long>(), Kind: origin["kind"]!.GetValue<string>())).ToList();

        Assert.Contains((99, "Lost"), origins);
        Assert.Equal(origins.Count, origins.Select(origin => origin.Number).Distinct().Count());
        Assert.All(origins.SkipWhile(origin => origin.Number != 99).Skip(1), origin => Assert.True(origin.Number > 150));
        Assert.True(origins.Count(origin => origin.Number > 150) > 0, "the second use's list was given no number");
    }

    /// <summary>
    /// What the run's loops left - one a whole red entry, one the lines of it alone - is told again from the entry where
    /// <c>{run.leftover}</c> says it, in a prompt and in a use's input made of it, in the session the loops ended in and in the
    /// one that takes the run up: no prompt names the log or holds its first line. Red where a loop keeps nothing of where its
    /// leftover came from (FlowCoordinator's EndLoop), the text says nothing of it (FlowRunValues.Read), or a resume reads none
    /// of it back (OriginsOf, TakeTheOrigins).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatALoopLeftOfARedEntry_IsToldFromTheEntry_WhereTheRunsLeftoverSaysIt_AfterAResumeToo(bool resumes)
    {
        using var temp = new TempDirectory();
        var (definition, problems) = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                answers:
                  loopBound: accept
                steps:
                  - name: whole
                    repeat:
                      until: build.passed
                      maxIterations: 1
                      leftover: build.red
                    steps:
                      - name: build
                        type: build
                  - name: lines
                    dependsOn: [whole]
                    repeat:
                      until: build.passed
                      maxIterations: 1
                      leftover: build.red[0].tail
                    steps:
                      - name: build
                        type: build
                  - name: piped
                    use: ./pipe/pipe.yml
                    dependsOn: [lines]
                    with:
                      left: "so {run.leftover}"
                  - name: hold
                    type: orient
                    dependsOn: [piped]
                  - name: last
                    type: reason
                    prompt: last.md
                    outputs: out.json
                    dependsOn: [hold]
                  - name: after
                    use: ./pipe/pipe.yml
                    dependsOn: [last]
                    with:
                      left: "{piped.left}"
                """),
            "flow",
            path => path != "flow/pipe/pipe.yml" ? null : """
                name: pipe
                inputs:
                  - name: left
                    kind: text
                outputs:
                  - name: left
                    from: input.left
                steps:
                  - name: inner
                    type: reason
                    prompt: inner.md
                    outputs: out.json
                """);
        Assert.Empty(problems);

        var harness = new HarnessFactory();
        var layout = DssHarness.Core.Orchestration.OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var cancel = TestContext.Current.CancellationToken;
        var held = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var told = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        FlowCoordinator? session = null;

        FlowStepResult Asked(FlowStepRun run)
        {
            var logs = new RedLogs(run.PromptFills["prompt"].Reds);
            held[run.Spelling] = FlowTemplate.Joined(run.Prompts!["prompt"]);
            told[run.Spelling] = FlowTemplate.Joined(run.PromptFills["prompt"].Over(value => logs.Said(value, (_, _) => null, _ => new RedKept(DigestFound.Unread("gone"), new HandedToAModel(null, ["ends"])))).Pieces);

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        HandingRunner Runner() => new HandingRunner()
            .On("build", _ => FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: JsonNode.Parse("""{"passed": false, "red": [{"leg": "win", "tail": ["begins", "ends"], "digest": null, "log": "win.build.log"}]}""")) with
            {
                RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], [])],
            })
            .On("hold", _ =>
            {
                if (resumes)
                {
                    session!.RequestPause("command");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("inner", Asked)
            .On("last", Asked);

        static string Prompt(string named) => named == "inner.md" ? "{input.left}" : "{run.leftover}";

        using (var records = Records())
        {
            session = TestAdvice.Coordinator(definition, Runner(), new RunnerFacts(), new JumpingClock(), records: records, workflowFile: (_, named) => Prompt(named));

            Assert.Equal(resumes ? FlowRunStatus.Paused : FlowRunStatus.Done, (await session.EndsAsync(cancel)).Status);
        }

        if (resumes)
        {
            using var again = Records();
            var resumed = TestAdvice.Coordinator(
                definition,
                Runner(),
                new RunnerFacts(),
                new JumpingClock(),
                records: again,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!),
                workflowFile: (_, named) => Prompt(named));

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
        }

        const string Held = """'whole' left [{"leg":"win","tail":["begins","ends"],"digest":null,"log":"win.build.log"}]; 'lines' left ["begins","ends"]""";
        const string Told = """'whole' left [{"leg":"win","tail":["ends"],"digest":null,"log":null}]; 'lines' left ["ends"]""";

        Assert.Equal([("after.inner", "so " + Held), ("last", Held), ("piped.inner", "so " + Held)], held.OrderBy(step => step.Key, StringComparer.Ordinal).Select(step => (step.Key, step.Value)));
        Assert.Equal([("after.inner", "so " + Told), ("last", Told), ("piped.inner", "so " + Told)], told.OrderBy(step => step.Key, StringComparer.Ordinal).Select(step => (step.Key, step.Value)));
    }

    /// <summary>
    /// A reason step's runner is asked in the turn of the loop that starts the step - its prompt, which reads the run's red
    /// entries and what is red of the run, filled whole before - so a step the loop starts after it, which ends at once and
    /// red, is started only once the runner holds its prompt, and the prompt says nothing of it. Red where anything is waited
    /// for between the start and the runner's call (FlowCoordinator's AskRunner, Built): the next step is started first, and
    /// the prompt is filled beside the loop that changes what it reads.
    /// </summary>
    [Fact]
    public async Task AReasonStepsPrompt_IsFilled_AndItsRunnerAsked_InTheTurnThatStartsIt_BeforeAnotherStepIsStarted()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: build
              - name: think
                type: reason
                prompt: think.md
                outputs: out.json
                dependsOn: [build]
              - name: check
                type: build
                dependsOn: [build]
            """);
        var turns = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var runner = new HandingRunner()
            .On("build", run => Red(run))
            .On("think", _ =>
            {
                turns.Enqueue("think is asked");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("check", run =>
            {
                turns.Enqueue("check is asked");
                return Red(run);
            });
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, _) => "{run.red} | {build.red}",
            scheduled: (turn, _) =>
            {
                if (turn is { Kind: FlowTurnKind.Started, Instance.Step.Name: "think" or "check" })
                {
                    turns.Enqueue($"{turn.Instance.Step.Name} is started");
                }
            });
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal(["think is asked", "think is started", "check is asked", "check is started"], turns);
        Assert.StartsWith("build (build) in the main tree: win failed at build", runner.Prompts["think"], StringComparison.Ordinal);
        Assert.DoesNotContain("check", runner.Prompts["think"], StringComparison.Ordinal);
        Assert.Equal([KeptResults.EntryId(coordinator.Instances["build"].Id, "win")], runner.Handed.Select(handed => handed.Red.Id));
    }

    /// <summary>
    /// The share of the run's dollars an attempt is asked with is the one of the grant it is marked with: the first
    /// attempt's of the first amount, and - more granted as its share ended it - the next one's of both. Red where the share
    /// and its grant are read apart (FlowCoordinator's DollarShareOf), or either is left as it was.
    /// </summary>
    [Fact]
    public async Task AnAttemptsShareOfTheBudget_IsMarkedWithTheGrantItWasReckonedUnder()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            budget:
              usd: 100
              reservePercent: 10
            answers:
              runBudget:
                answer: yes
                times: 1
            steps:
              - name: think
                type: reason
                prompt: think.md
                outputs: out.json
            """);
        var shares = new List<(double?, int)>();
        FlowCoordinator? coordinator = null;
        var runner = new HandingRunner().On("think", run =>
        {
            shares.Add((run.BudgetLeftUsd, coordinator!.Instances["think"].ShareGrant));
            return run.Attempt == 1
                ? FlowStepResult.AtTheRunsReserve("'think' spent what was left of the run's budget before its reserve")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, _) => "Do it.");
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal([(90.0, 0), (180.0, 1)], shares);
    }

    /// <summary>
    /// What is red, as a prompt reads it of the run, says a red leg's first error read from its typed digest though its
    /// entry hands the whole log alone. Red where the engine does not keep what the digests of the output say first
    /// (FlowCoordinator's Red, CheckOf).
    /// </summary>
    [Fact]
    public async Task WhatIsRed_SaysTheFirstErrorOfALegHandedItsWholeLogAlone()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: build
                type: build
              - name: think
                type: reason
                prompt: think.md
                outputs: out.json
                dependsOn: [build]
            """);
        var runner = new HandingRunner()
            .On("build", _ => FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: JsonNode.Parse("""{"passed": false, "red": [{"leg": "win", "verdict": "failed", "phase": "build", "detail": "the build failed", "tail": ["a.c:3: error: no x"], "digest": null, "log": "win.build.log"}]}""")) with
            {
                RedDigests = [ResultDigest.Of([new Diagnostic("gcc", "error", null, "no x", "a.c", 3)], [], [])],
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), workflowFile: (_, _) => "{run.red}");
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal("build (build) in the main tree: win failed at build - gcc a.c(3): no x", runner.Prompts["think"]);
    }
}
