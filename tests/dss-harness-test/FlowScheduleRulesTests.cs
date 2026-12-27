using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The rules of a run's schedule written plainly (<see cref="PlainSchedule"/>) and what holds the engine to them
/// (<see cref="NothingOutOfTurn"/>): flows written so that each meets one rule, and what the holder says of a schedule that
/// breaks one.
/// </summary>
public sealed class FlowScheduleRulesTests
{
    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each rule of a schedule, met by a flow written for it and held by the kit alone: a group that begins in a round draws
    /// its steps in the next, and one that ends in a round ends the group around it in the next; a step that waits for a tree
    /// keeps it from those behind it, and one that waits for a limit keeps nothing - and a main tree held for writing as a
    /// walk begins keeps each reason step waiting on it, with the agent's tree it would write, so a step on that tree waits
    /// too, one of its queue or one whose target that tree is; a step started is one more of those its limit counts, and takes no more processes than the limit leaves; one
    /// that runs alone keeps every step behind it waiting until it has run; a redirect is made once nothing it runs again is running; a loop that decides at a step
    /// of its own draws what is after that step only where it goes on; and one whose decision there cannot be read fails over
    /// it, and has no more of that turn; a failure that ends the run draws each step not drawn as never run, whatever it
    /// waited on, ends each group whose work that leaves over, and once the always phase begins frees an always step that
    /// depends on a group still open for an always member of its own. Red where the engine does otherwise.
    /// </summary>
    /// <param name="rule">The rule the flow meets.</param>
    [Theory]
    [InlineData("groups")]
    [InlineData("claims")]
    [InlineData("limits")]
    [InlineData("a full limit keeps no claim")]
    [InlineData("a main tree written as the walk begins")]
    [InlineData("a main tree written as the walk begins, before a step of targets")]
    [InlineData("alone")]
    [InlineData("a redirect")]
    [InlineData("a loop that decides")]
    [InlineData("a loop whose decision cannot be read")]
    [InlineData("a failure that ends the run")]
    public async Task AFlowWrittenForARule_DoesWhatTheRuleSays(string rule)
    {
        var ended = await RunAsync(FlowOf(rule), scheduled: null);

        Assert.Equal(rule is "a loop whose decision cannot be read" or "a failure that ends the run" ? FlowRunStatus.Failed : FlowRunStatus.Done, ended);
    }

    /// <summary>
    /// The holder sees each way a schedule may go wrong: told of a run that goes by its rules, with one thing said otherwise,
    /// it names what was said and what the rules say; told of the same run as it was, it says nothing. Red where it passes over
    /// one of them, so that every row it looks on in would hold the engine to less than it says.
    /// </summary>
    /// <param name="otherwise">What is said otherwise.</param>
    /// <param name="sees">What the holder says of it; null where it says nothing.</param>
    [Theory]
    [InlineData("nothing", null)]
    [InlineData("a step's draw left out", "the schedule did 'Drawn write of the run' where 'Drawn read of the run' was due")]
    [InlineData("another step drawn", "the schedule did 'Drawn write of the run' where 'Drawn read of the run' was due")]
    [InlineData("a group's end left out", "the round ended, and 'GroupTurned group' was due")]
    [InlineData("a step that waits let start", "  write waits on a claim")]
    [InlineData("a step that waits on something else", "  write waits on a claim")]
    [InlineData("a process more", "  read starts, 1 processes")]
    [InlineData("a step admission says nothing of", "  group.inner starts, 1 processes")]
    [InlineData("a start out of its order", "'beside' was started, and admission let read start next")]
    [InlineData("a step let start and never started", "admission let read, beside, group.inner start, and ended before")]
    [InlineData("a pass that ends a round early", "the pass ended, and 'Drawn inner of group' was due")]
    [InlineData("the steps a pass frees left out", "the pass gave its place to none, and the rules say it frees read, write, beside, group.inner")]
    [InlineData("a step freed in a pass of its own", "the pass gave read, write, beside, group.inner more than one place")]
    [InlineData("a step that never runs, for another cause", "and was drawn as never run, GroupFailed")]
    [InlineData("a step the stop left", "the stop was carried, and left waits")]
    [InlineData("the stop carried out of its order", "the stop was carried to waits-more, waits, and the rules carry it to waits, waits-more")]
    [InlineData("another redirect", "the schedule did 'Redirected source' where 'Redirected fix' was due")]
    public async Task AScheduleThatGoesAgainstItsRules_IsSeen(string otherwise, string? sees)
    {
        var misled = new Misled(otherwise);

        _ = await RunAsync(FlowToMislead(otherwise), misled.Look);

        Assert.True(misled.Said || otherwise == "nothing");

        if (sees is null)
        {
            Assert.Null(misled.Saw);
        }
        else
        {
            Assert.Contains(sees, misled.Saw?.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A stop asked on another thread while the holder reads the rules of admission is no fault of the schedule: the engine
    /// let a step start before it, the rules read after it say the step waits for the resume, and the look decides nothing.
    /// Red where the stop is read only as the look begins.
    /// </summary>
    [Fact]
    public async Task AStopAskedWhileTheRulesOfAdmissionAreRead_DecidesNothing()
    {
        var holder = new NothingOutOfTurn();
        FlowCoordinator? coordinator = null;
        var (reading, asked) = (false, false);
        Exception? saw = null;

        // What the tool step claims is asked of its runner's facts, before the rules come to the step after it.
        var facts = new AskedOf(() =>
        {
            if (reading && !asked)
            {
                asked = true;
                coordinator!.RequestStop();
            }
        });
        var runner = new LastStartedEndsFirst();
        coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                steps:
                  - name: tool
                    type: run
                    runner: tool
                  - name: beside
                    type: orient
                """),
            runner,
            facts,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds),
            scheduled: (turn, run) =>
            {
                reading = turn.Kind is FlowTurnKind.Walked;
                saw ??= Record.Exception(() => holder.Look(turn, run));
                reading = false;
            });

        var ended = await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token));

        Assert.True(asked);
        Assert.Null(saw);
        Assert.Equal(FlowRunStatus.Stopped, ended.Status);
    }

    /// <summary>
    /// A group a change turned that the engine's schedule was never told of - which no turn's look reaches, for each turn is
    /// held at the cost of what the schedule looks at - is seen once the engine is done with: a round over the whole run finds
    /// its turn due, and the round the schedule would make next never looks at it; and of the run as the engine left it,
    /// nothing. Red where the holder reads what the schedule looks at alone.
    /// </summary>
    [Fact]
    public async Task AGroupTheScheduleWasNeverToldOf_IsSeenOnceTheEngineIsDoneWith()
    {
        var holder = new NothingOutOfTurn();
        FlowCoordinator.ScheduleView? seen = null;

        Assert.Equal(FlowRunStatus.Done, await RunAsync(FlowToMislead("nothing"), (turn, run) =>
        {
            seen = run;
            holder.Look(turn, run);
        }));

        holder.End();
        var group = seen!.Created.First(step => step.Step.Name == "group");

        // The group's change is kept, and the schedule never told of it.
        var told = seen.Kept.Turned;
        seen.Kept.Turned = null;

        try
        {
            group.State = FlowInstanceState.Running;
            Assert.Equal(
                "the engine was done with, and 'GroupTurned group' was due, which its schedule never looks at",
                Assert.Throws<Xunit.Sdk.FailException>(holder.End).Message);
        }
        finally
        {
            // The kit holds the engine whole too as the test ends: the run stands as the engine left it.
            group.State = FlowInstanceState.Done;
            seen.Kept.Turned = told;
        }
    }

    /// <summary>The flow the holder is misled over: one whose schedule does what is said otherwise.</summary>
    private static string FlowToMislead(string otherwise)
        => otherwise switch
        {
            "another redirect" => FlowOf("a redirect"),
            "a step that never runs, for another cause" or "a step the stop left" or "the stop carried out of its order" => """
                name: flow
                maxReasoningAgents: 1
                steps:
                  - name: think
                    type: reason
                    prompt: think.md
                    outputs: think.json
                  - name: waits
                    type: reason
                    prompt: think.md
                    outputs: think.json
                  - name: waits-more
                    type: reason
                    prompt: think.md
                    outputs: think.json
                  - name: source
                    type: orient
                  - name: after
                    type: orient
                    dependsOn: [source]
                """,
            _ => """
                name: flow
                steps:
                  - name: read
                    type: anchor-balance
                  - name: write
                    type: commit
                    message: what was done
                  - name: beside
                    type: ci-read
                  - name: group
                    steps:
                      - name: inner
                        type: ci-read
                """,
        };

    /// <summary>
    /// A look at a whole run climbs to what stands around a scope once for each scope, however deep the run's groups nest:
    /// its climbs grow as the groups do. Every pass of every flow a test runs is looked at so. Red where each scope, or each
    /// group, climbs all the way again.
    /// </summary>
    [Fact]
    public async Task ALookAtTheWholeRun_ClimbsOnceForEachScope_HoweverDeepItsGroupsNest()
    {
        const int Size = 10;
        var climbed = new Dictionary<int, long>();

        foreach (var depth in new[] { Size, 2 * Size, 3 * Size })
        {
            var flow = new System.Text.StringBuilder("name: flow\nsteps:\n");

            for (var level = 0; level < depth; level++)
            {
                _ = flow.Append(' ', (4 * level) + 2).Append($"- name: group-{level}\n").Append(' ', (4 * level) + 4).Append("steps:\n");
            }

            _ = flow.Append(' ', (4 * depth) + 2).Append("- name: work\n").Append(' ', (4 * depth) + 4).Append("type: orient\n");
            var most = 0L;

            Assert.Equal(FlowRunStatus.Done, await RunAsync(flow.ToString(), (turn, run) =>
            {
                if (turn.Kind is FlowTurnKind.Walked)
                {
                    most = Math.Max(most, DssHarness.Core.Work.Counted(() => Assert.Empty(new PlainSchedule(run).Round())));
                }
            }));

            climbed[depth] = most;
        }

        _ = LinearWork.Grows(depth => climbed[depth], Size, "the climbs of a look at a run of nested groups");
    }

    /// <summary>
    /// Admission's walk looks at the first step of each queue and at what each tree lets start next, never at every step that
    /// waits: a run of many steps behind one full limit, and one of many steps on an agent's tree behind the step that writes
    /// it - with as many steps ending beside it, each after the one before, one a pass, and the steps on the tree held to one
    /// process once it is free, so that no walk starts more than one of either - take no walk that costs more for ten times the
    /// steps than thrice what it costs for them. Counted, never by a clock, in operations: each operation of an ordered set
    /// (<see cref="DssHarness.Core.Orchestration.Flow.Ranked{T}"/>) is one step, its ways down none
    /// (<see cref="DssHarness.Core.Work.Operation"/>), so the bound holds the walk's count of operations and looks, never the
    /// logarithm of a set's size. Red where a walk goes through every step ready to start.
    /// </summary>
    /// <param name="behind">
    /// What the many steps wait behind: <c>limit</c>, <c>tree</c> - builds in an agent's tree a rebase writes, on the run's
    /// one process -, or <c>own</c> - a queue of builds in agents' trees closed on the run's one process, most of them in an
    /// agent a reason step writes. Of the last two each step says its own claim once: the walks after the one that told them
    /// cost what turned, never those steps again.
    /// </param>
    [Theory]
    [InlineData("limit")]
    [InlineData("tree")]
    [InlineData("own")]
    public async Task AWalk_CostsTheQueuesAndWhatItStarts_NeverEveryStepThatWaits(string behind)
    {
        var few = await MostOfAWalk(behind, 20);
        var many = await MostOfAWalk(behind, 200);

        Assert.True(many <= 3 * few, $"a walk of steps behind a {behind} cost {few} for 20 of them and {many} for 200");
    }

    /// <summary>
    /// What the run's waits say of the steps of a queue told per step grows with the run's changes, never with each change
    /// times the steps that wait: a queue of builds in agents' trees closed on the run's one process, most of them in an agent
    /// that as many reason steps write one after another - so the place of the agent's tree, past which every build in it
    /// waits on a claim, turns as each starts and as each ends while every build waits, and is said once at each turn,
    /// however many builds stand past it. The entries the run's step log says of what holds its steps as one, over the whole
    /// run, are as many for each reason step and each build at every size. Red at the first size where each build past the
    /// place is said by its id as it turns.
    /// </summary>
    [Fact]
    public async Task TheWaitsOfAQueueToldPerStep_AreSaidOnceForEachTurnOfItsTreesPlace_InEntriesLinearInTheRun()
    {
        foreach (var size in new[] { 20, 200, 2_000 })
        {
            // Of each reason step: the places of its claim of y and of the builds' as it starts, and both as it ends. Of each
            // build in y: the builds' place, which moves to it as it starts. Once a run: the words of the two always classes,
            // the limit the queue is closed on and the claim it is closed on after, the builds' place lifted as the build that
            // held the process ends and as the last build does, and x's place, held and lifted around its one build.
            Assert.Equal((4 * size) + size + 8, await WaitsSaidOverARun(size));
        }
    }

    /// <summary>
    /// A step the walk does not look at says what it waits on as the walk over every step says it, by its place in its queue:
    /// of a queue the walk closed on its full limit and opened again behind a step whose claim raised the main tree to meet
    /// its claims, a step before that one waits on the limit, and the one after it on a claim. Red where a step of such a
    /// queue says the claim the queue was closed on last.
    /// </summary>
    [Fact]
    public async Task AStepTheWalkDoesNotLookAt_SaysTheWordOfItsPlace_InAQueueOpenedAgain()
    {
        IReadOnlyList<FlowWalked>? first = null;

        Assert.Equal(FlowRunStatus.Done, await RunAsync(
            """
            name: flow
            maxReasoningAgents: 1
            steps:
              - name: think-0
                type: reason
                prompt: think.md
                outputs: think.json
              - name: think-1
                type: reason
                prompt: think.md
                outputs: think.json
              - name: think-2
                type: reason
                prompt: think.md
                outputs: think.json
              - name: write
                type: commit
                message: what was done
              - name: think-3
                type: reason
                prompt: think.md
                outputs: think.json
            """,
            (turn, _) => first ??= turn is { Kind: FlowTurnKind.Walked, Walk: { } walk } ? walk : null));

        // think-1 closes the queue on the limit; write's claim raises the main tree and opens it again from think-3, which
        // meets that claim. think-2 the walk never looks at.
        Assert.Equal(
            [
                ("think-0", "", false),
                ("think-1", FlowWaits.ReasoningAgents, false),
                ("think-2", FlowWaits.ReasoningAgents, true),
                ("write", FlowWaits.Claim, false),
                ("think-3", FlowWaits.Claim, false),
            ],
            first!.Select(said => (said.Instance.Spelling, string.Join(", ", said.WaitsOn), said.Loose)));
    }

    /// <summary>
    /// The same of a queue whose steps work in agents' trees and read the main tree, each going on with a step's reading: closed on its full limit, it opens again
    /// behind the commit whose claim raises the main tree, so the next of its steps waits on a claim, and so does the one
    /// behind it in the same agent, which the walk never looks at - the word of each as the walk over every step says it.
    /// Red where such a queue, closed on its limit, is never opened again by the main tree.
    /// </summary>
    [Fact]
    public async Task AQueueOfStepsInAgentsTrees_ClosedOnItsLimit_IsOpenedAgainByTheMainTree()
    {
        IReadOnlyList<FlowWalked>? first = null;

        Assert.Equal(FlowRunStatus.Done, await RunAsync(
            """
            name: flow
            maxReasoningAgents: 1
            maxOpenAgents: 3
            steps:
              - name: a
                type: reason
                prompt: think.md
                outputs: think.json
              - name: b
                type: reason
                prompt: think.md
                outputs: think.json
              - name: c
                type: reason
                prompt: think.md
                outputs: think.json
              - name: think-a
                type: reason
                resume: a
                dependsOn: [a, b, c]
                prompt: think.md
                outputs: think.json
              - name: think-b
                type: reason
                resume: b
                dependsOn: [a, b, c]
                prompt: think.md
                outputs: think.json
              - name: write
                type: commit
                message: what was done
                dependsOn: [a, b, c]
              - name: think-c
                type: reason
                resume: c
                dependsOn: [a, b, c]
                prompt: think.md
                outputs: think.json
              - name: think-d
                type: reason
                resume: c
                dependsOn: [a, b, c]
                prompt: think.md
                outputs: think.json
            """,
            (turn, _) => first ??= turn is { Kind: FlowTurnKind.Walked, Walk: { } walk } && walk.Any(said => said.Instance.Spelling == "think-d") ? walk : null));

        Assert.Equal(
            [
                ("think-a", "", false),
                ("think-b", FlowWaits.ReasoningAgents, false),
                ("write", FlowWaits.Claim, false),
                ("think-c", FlowWaits.Claim, false),
                ("think-d", FlowWaits.Claim, false),
            ],
            first!.Select(said => (said.Instance.Spelling, string.Join(", ", said.WaitsOn), said.Loose)));
    }

    /// <summary>
    /// A plan update's hold over steps outside what it covers that their own causes hold on nothing writes no record of
    /// theirs: each stays in its queue, its record naming that queue and no word, and the hold is said once in the run's
    /// waits as it holds, as it turns from one update's planning step to the next and as it is lifted - so what two more
    /// updates, one after the other, add to the records of those steps the run writes is as much over six steps as over
    /// three: the steps the walk decides between two updates, never every step the hold holds. What the updates cost the
    /// records grows with the updates and the steps apart, never with both. Red where a step the hold holds says the hold's
    /// word in its own record.
    /// </summary>
    [Fact]
    public async Task StepsAnUpdatesHoldHolds_StayInTheirQueue_AndTheHoldWritesNoRecordOfTheirs()
        => Assert.Equal(await PutsOfTheHeld(3, 3) - await PutsOfTheHeld(3, 1), await PutsOfTheHeld(6, 3) - await PutsOfTheHeld(6, 1));

    /// <summary>
    /// How many records of the builds <c>b-0</c> to <c>b-<paramref name="size"/></c> - outside the planning, after <c>gate</c>,
    /// behind <c>hog</c> on a limit of one process - the run's step log puts where <paramref name="updates"/> amendments, handed over
    /// while <c>hog</c> runs, are planned one after the other: each update's planning step holds the builds, <c>hog</c> ended while
    /// the first runs, and the builds start only once the last is planned, no record of one saying the hold's word. An update
    /// planned to its end while <c>hog</c> still ran would lift the hold over builds that wait on what <c>hog</c> claims again, which the
    /// record of the first of them then says.
    /// </summary>
    private static async Task<int> PutsOfTheHeld(int size, int updates)
    {
        var flow = new System.Text.StringBuilder(FlowPlanUpdateTests.Lean.Replace("name: flow\n", "name: flow\nmaxParallelProcesses: 1\n", StringComparison.Ordinal))
            .Append("\n  - name: hog\n    type: build\n    dependsOn: [gate]\n");

        for (var at = 0; at < size; at++)
        {
            _ = flow.Append($"  - name: b-{at}\n    type: build\n    dependsOn: [gate]\n");
        }

        using var temp = new TempDirectory();
        var definition = FlowPlanUpdateTests.Parse(flow.ToString());
        var (harness, layout, records) = FlowPlanUpdateTests.Records("r1", temp.Path, definition);
        var runner = new FlowPlanUpdateTests.FakeRunner();
        var hog = runner.Hold("hog");
        var planned = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new FlowPlanUpdateTests.RunnerFacts(), new JumpingClock(), inputs: FlowPlanUpdateTests.Request, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The plan stands, the gate is passed and hog runs, the builds behind it on the limit: the amendments are handed over, the first under
            // way, the rest behind it, and hog ends: the hold keeps the builds from starting until the last is planned.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("hog");

            for (var update = 0; update < updates; update++)
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync($"change {update}")));
            }

            await runner.StartedAsync("planning.planupdate");
            _ = hog.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await FlowPlanUpdateTests.UntilItIsAsync(harness, layout, "hog", FlowInstanceState.Done);
            _ = planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(updates, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Count(update => update.State == FlowUpdateStates.Done));

        // Every build waited for the last update's plan: none started while one was planned.
        var last = runner.Started.FindLastIndex(started => started.StartsWith("planning.planupdate", StringComparison.Ordinal));
        Assert.All(Enumerable.Range(0, size), at => Assert.True(runner.Started.IndexOf($"b-{at}") > last, $"b-{at} started before the last update was planned"));

        var ids = SpeltRun.IdsOf(layout);
        var puts = File.ReadAllText(layout.StepsFile).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(line => JsonNode.Parse(line)!["put"]?.AsArray() ?? [])
            .Select(put => put!.AsObject())
            .Where(put => ids.Said(put["instance"]!.GetValue<string>()).StartsWith("b-", StringComparison.Ordinal))
            .ToList();

        // A step the hold holds says no word of its own: the hold is said once for all of them, in the line's waits.
        Assert.NotEmpty(puts);
        Assert.DoesNotContain(puts, put => put["waitsOn"]?.AsArray().Any(word => word!.GetValue<string>().StartsWith("hold ", StringComparison.Ordinal)) == true);
        return puts.Count;
    }

    /// <summary>
    /// A failure that ends a run, and the always phase after it, look again at what they turn alone - the steps not drawn,
    /// the looks that waited, the open groups and what always steps depend on - never at every step the run declared: in a
    /// run of a chain of steps that a failure at its end stops, before an always step, neither turn costs more for ten times
    /// the chain than thrice what it costs for it. And the steps kept are asked again by what turned of them alone: where an
    /// always step fails in the always phase and ends the run while the always steps after it wait on the limit, their
    /// class's word the same before the stop and after it, the asking of what holds the steps as the stop begins asks as
    /// many for ten times those steps as for them. Counted, never by a clock (<see cref="FlowCoordinator.WalkCounted"/>,
    /// <see cref="FlowCoordinator.HeldAsked"/>). Red where either turn takes the whole run for turned, or the stop has every
    /// step kept asked again.
    /// </summary>
    [Fact]
    public async Task AFailureEndingTheRun_AndTheAlwaysPhase_CostWhatTheyTurn_NeverEveryStepTheRunDeclared()
    {
        var few = await MostOfAStop(20);
        var many = await MostOfAStop(200);

        Assert.True(many <= 3 * few, $"a turn cost {few} for a chain of 20 steps and {many} for 200");
        Assert.Equal(await AskedAtTheStop(20), await AskedAtTheStop(200));
    }

    /// <summary>
    /// A session's start looks again at what the stop, the pause and the phase it takes back kept, and reads what the run left
    /// for it - steps the stop left, admissions and triages owed - of what the run keeps of those alone, never every scope the
    /// run opened, every step it declared nor every instance it made: a session that takes a run up once its question is
    /// answered, after a chain of steps done, costs as much after ten times the chain as after it. Counted, never by a clock
    /// (<see cref="Core.Work"/>). Red where a session's start takes the whole run for turned, or looks through every instance
    /// the run made for what a stop left, or a session that ends done goes over every instance to find none left unended.
    /// </summary>
    [Fact]
    public async Task ASessionsStart_TurnsWhatItsStopPauseAndPhaseKept_NeverTheWholeRun()
        => Assert.Equal(await TheSessionAfterAQuestion(20), await TheSessionAfterAQuestion(200));

    /// <summary>
    /// What the session that takes a run up costs (<see cref="Core.Work"/>, each operation of an ordered set one step) once the
    /// question its pause step asked after a chain of <paramref name="size"/> steps done is answered: the session runs the one
    /// step after it and ends done.
    /// </summary>
    private static async Task<long> TheSessionAfterAQuestion(int size)
    {
        var flow = new System.Text.StringBuilder("name: flow\nsteps:\n");

        for (var at = 0; at < size; at++)
        {
            _ = flow.Append($"  - name: tick-{at}\n    type: orient\n{(at == 0 ? string.Empty : $"    dependsOn: [tick-{at - 1}]\n")}");
        }

        _ = flow.Append($"  - name: ask\n    type: pause\n    question: go on?\n    options: [stay, go]\n    dependsOn: [tick-{size - 1}]\n");
        _ = flow.Append("  - name: after\n    type: orient\n    dependsOn: [ask]\n");

        var runner = new LastStartedEndsFirst();
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.ToString()),
            runner,
            runner,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds));

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token))).Status);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);

        FlowSessionEnd? end = null;
        var cost = await Core.Work.CountedAsync(async () => end = await coordinator.EndsAsync(Token), operations: true);

        Assert.Equal(FlowRunStatus.Done, end?.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        return cost;
    }

    /// <summary>
    /// A session's start draws again the always steps an earlier session ran of the scopes whose visit is live alone, and asks
    /// whether a work item's place stands drawn for another kind of the item scopes told a change since the start before
    /// alone - never every scope the run opened nor every step each declares: the session that takes a run up once its
    /// question is answered, after a loop of iterations each with an always step of its own, costs as much after ten times
    /// the iterations as after them. Counted, never by a clock (<see cref="Core.Work"/>). Red where a session's start walks
    /// every scope the run opened, or keeps a scope whose visit has ended among those it draws always steps again in.
    /// </summary>
    [Fact]
    public async Task ASessionsStart_AfterALoopOfManyIterations_ReadsTheScopesLiveNow_NeverEveryScopeTheRunOpened()
        => Assert.Equal(await TheSessionAfterALoop(20), await TheSessionAfterALoop(200));

    /// <summary>
    /// What the session that takes a run up costs (<see cref="Core.Work"/>, each operation of an ordered set one step) once the
    /// question its pause step asked after a loop of <paramref name="iterations"/> iterations - each a step and an always
    /// step after it - is answered: the session runs the one step after it and ends done.
    /// </summary>
    private static async Task<long> TheSessionAfterALoop(int iterations)
    {
        var count = iterations.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var flow = $$"""
            name: flow
            steps:
              - name: loop
                repeat:
                  until: 'iteration == {{count}}'
                  maxIterations: {{count}}
                steps:
                  - name: tick
                    type: orient
                  - name: tidy
                    type: orient
                    always: true
                    dependsOn: [tick]
              - name: ask
                type: pause
                question: go on?
                options: [stay, go]
                dependsOn: [loop]
              - name: after
                type: orient
                dependsOn: [ask]
            """;

        var runner = new LastStartedEndsFirst();
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", flow),
            runner,
            runner,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds));

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token))).Status);
        Assert.Equal(
            (FlowInstanceState.Done, FlowInstanceState.Done),
            (coordinator.Instances["loop"].State, coordinator.Instances[$"loop#{count}.tidy"].State));
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);

        FlowSessionEnd? end = null;
        var cost = await Core.Work.CountedAsync(async () => end = await coordinator.EndsAsync(Token), operations: true);

        Assert.Equal(FlowRunStatus.Done, end?.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        return cost;
    }

    /// <summary>
    /// The most one counted look or turn cost (<see cref="FlowCoordinator.WalkCounted"/>) in a run of a chain of
    /// <paramref name="size"/> steps that the failure of the step after it ends, its always step run in the phase.
    /// </summary>
    private static async Task<long> MostOfAStop(int size)
    {
        // Each step of the chain starts alone in its walk, so a walk costs the same however long the chain is; source's first
        // visit fails and ends the run, and report runs in the always phase after it.
        var flow = new System.Text.StringBuilder("name: flow\nsteps:\n");

        for (var at = 0; at < size; at++)
        {
            _ = flow.Append($"  - name: tick-{at}\n    type: orient\n{(at == 0 ? string.Empty : $"    dependsOn: [tick-{at - 1}]\n")}");
        }

        _ = flow.Append($"  - name: source\n    type: orient\n    dependsOn: [tick-{size - 1}]\n");
        _ = flow.Append("  - name: report\n    type: orient\n    always: true\n    dependsOn: [source]\n");

        var most = 0L;
        var runner = new LastStartedEndsFirst();
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.ToString()),
            runner,
            runner,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds),
            walkCounted: work => most = Math.Max(most, work));

        Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token))).Status);
        Assert.Equal(
            (FlowInstanceState.Failed, FlowInstanceState.Done),
            (coordinator.Instances["source"].State, coordinator.Instances["report"].State));
        return most;
    }

    /// <summary>
    /// How many steps the asking of what holds them asked as a failure began to end the run (<see cref="FlowCoordinator.HeldAsked"/>),
    /// in the always phase of a run of <paramref name="size"/> always reason steps one agent at a time runs: the first of them
    /// runs, the rest wait on the limit, and the always step <c>source</c>, admitted after the first, fails and ends the run.
    /// </summary>
    private static async Task<int> AskedAtTheStop(int size)
    {
        // `work` brings the always phase. A step held on the limit stands among those its own causes hold on nothing, so
        // its class's word holds it - and that word, the always steps', is the same before the stop and after it.
        var flow = new System.Text.StringBuilder("name: flow\nmaxReasoningAgents: 1\nsteps:\n  - name: work\n    type: orient\n");

        for (var at = 0; at < size; at++)
        {
            _ = flow.Append($"  - name: think-{at}\n    type: reason\n    always: true\n    prompt: think.md\n    outputs: think.json\n");
        }

        _ = flow.Append("  - name: source\n    type: orient\n    always: true\n");

        FlowInstance? source = null;
        int? asked = null;
        var runner = new LastStartedEndsFirst();
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.ToString()),
            runner,
            runner,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds),
            heldAsked: count => asked ??= source is { Failure: FlowFailure.EndedRun } ? count : null,
            scheduled: (turn, _) => source ??= turn is { Kind: FlowTurnKind.Started, Instance: { Step.Name: "source" } started } ? started : null);

        Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token))).Status);
        Assert.Equal(
            (FlowInstanceState.Failed, FlowInstanceState.Done),
            (coordinator.Instances["source"].State, coordinator.Instances[$"think-{size - 1}"].State));

        // The first asking once source's failure began to end the run: the stop's own.
        Assert.NotNull(asked);
        return asked.GetValueOrDefault();
    }

    /// <summary>
    /// The most one admission walk cost in a run of <paramref name="size"/> steps waiting behind <paramref name="behind"/>, each
    /// step said to wait on it; of <c>tree</c> and <c>own</c>, whose steps are each told their own word, the walks after the
    /// one that first told most of them it, which says each once - the steps a pass makes are told by the walk after it,
    /// never by the records that say them made.
    /// </summary>
    private static async Task<long> MostOfAWalk(string behind, int size)
    {
        var word = behind == "limit" ? FlowWaits.ReasoningAgents : FlowWaits.Claim;
        var (most, waited) = (0L, false);
        var runner = new LastStartedEndsFirst();
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", WalkFlow(behind, size)),
            runner,
            runner,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds),
            walkCounted: work => most = behind is "tree" or "own" && !waited ? most : Math.Max(most, work),
            scheduled: (turn, _) => waited |= turn is { Kind: FlowTurnKind.Walked, Walk: { } walk } && walk.Count(said => said.WaitsOn is [var on] && on == word) > size / 2);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token))).Status);
        Assert.True(waited, $"no walk left most of the steps behind a {behind} waiting on {word}");
        return most;
    }

    /// <summary>
    /// How many entries the run's step log says of what holds its steps as one (<see cref="FlowWaitsStanding.Since"/>), each
    /// change's since the one before, over a whole run of <see cref="WalkFlow"/>'s <c>turned</c> flow of <paramref name="size"/>
    /// builds in the agent as many reason steps write.
    /// </summary>
    private static async Task<long> WaitsSaidOverARun(int size)
    {
        var runner = new LastStartedEndsFirst();
        var records = new WaitsSaid(runner.APassEnds);
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", WalkFlow("turned", size)),
            runner,
            runner,
            new JumpingClock(),
            records: records);

        // The run ends as every run does here, by its own steps: how long it takes is no part of what is asked.
        var end = await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token));
        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        return records.Entries;
    }

    /// <summary>The flow of <paramref name="size"/> steps waiting behind <paramref name="behind"/> (<see cref="MostOfAWalk"/>).</summary>
    private static string WalkFlow(string behind, int size)
    {
        var flow = new System.Text.StringBuilder("name: flow\n");

        if (behind == "turned")
        {
            // As "own", with as many reason steps in y, one after another, each with an orient step that ends before it: y is
            // held as a walk begins while each thinks, and free at the builds' turns in the walk that starts the next.
            // A run of the largest size makes more steps than a definition that names no maxInstances allows.
            _ = flow.Append($"maxInstances: {(3 * size) + 10}\nmaxParallelProcesses: 1\nmaxOpenAgents: 2\nsteps:\n  - name: make-x\n    type: create-agent\n    agent: x\n  - name: make-y\n    type: create-agent\n    agent: y\n    dependsOn: [make-x]\n");
            _ = flow.Append("  - name: hog\n    type: build\n    dependsOn: [make-y]\n  - name: b-x\n    type: build\n    in: make-x\n    dependsOn: [make-y]\n");

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: b-y-{at}\n    type: build\n    in: make-y\n    dependsOn: [make-y]\n");
            }

            for (var at = 0; at < size; at++)
            {
                var after = at == 0 ? "make-y" : $"think-{at - 1}";
                _ = flow.Append($"  - name: think-{at}\n    type: reason\n    in: make-y\n    dependsOn: [{after}]\n    prompt: think.md\n    outputs: think.json\n");
                _ = flow.Append($"  - name: tick-{at}\n    type: orient\n    dependsOn: [{after}]\n");
            }
        }
        else if (behind == "own")
        {
            // The build in the main tree holds the run's one process and the reason step writes y while the orient steps end
            // one a pass: b-x closes the queue on the limit, and every build in y says its own claim.
            _ = flow.Append("maxParallelProcesses: 1\nmaxOpenAgents: 2\nsteps:\n  - name: make-x\n    type: create-agent\n    agent: x\n  - name: make-y\n    type: create-agent\n    agent: y\n    dependsOn: [make-x]\n");
            _ = flow.Append("  - name: hog\n    type: build\n    dependsOn: [make-y]\n  - name: think\n    type: reason\n    in: make-y\n    dependsOn: [make-y]\n    prompt: think.md\n    outputs: think.json\n");
            _ = flow.Append("  - name: b-x\n    type: build\n    in: make-x\n    dependsOn: [make-y]\n");

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: b-y-{at}\n    type: build\n    in: make-y\n    dependsOn: [make-y]\n");
            }

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: tick-{at}\n    type: orient\n    dependsOn: [{(at == 0 ? "make-y" : $"tick-{at - 1}")}]\n");
            }
        }
        else if (behind == "limit")
        {
            _ = flow.Append("maxReasoningAgents: 1\nsteps:\n");

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: think-{at}\n    type: reason\n    prompt: think.md\n    outputs: think.json\n");
            }
        }
        else
        {
            // The steps on the tree count against the run's one process, and those beside it wait each for the one before:
            // so no walk starts more than one of either, and what a walk costs is the queues alone.
            _ = flow.Append("maxParallelProcesses: 1\nsteps:\n  - name: make\n    type: create-agent\n    agent: builder\n  - name: rebase\n    type: rebase\n    of: make\n    dependsOn: [make]\n");

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: look-{at}\n    type: build\n    in: make\n    dependsOn: [make]\n");
            }

            for (var at = 0; at < size; at++)
            {
                _ = flow.Append($"  - name: tick-{at}\n    type: orient\n    dependsOn: [{(at == 0 ? "make" : $"tick-{at - 1}")}]\n");
            }
        }

        return flow.ToString();
    }

    /// <summary>
    /// Records that keep nothing and count the entries the run's step log says of what holds its steps as one at each change,
    /// what turned since the change before (<see cref="FlowWaitsStanding.Since"/>), as the run's own records say them; a pass's
    /// end told as <see cref="PassEnds"/> tells it.
    /// </summary>
    /// <param name="ended">Told as a pass ends.</param>
    private sealed class WaitsSaid(Action ended) : RecordsOver(null)
    {
        private FlowWaitsStanding? _said;

        /// <summary>How many entries were said.</summary>
        public long Entries { get; private set; }

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            Entries += snapshot.Waits.Since(_said, snapshot.At).Count;
            _said = snapshot.Waits;
        }

        /// <inheritdoc/>
        public override void Flush()
        {
            base.Flush();
            ended();
        }
    }

    /// <summary>The flow written for <paramref name="rule"/>.</summary>
    private static string FlowOf(string rule)
        => rule switch
        {
            "groups" => """
                name: flow
                steps:
                  - name: outer
                    steps:
                      - name: inner
                        steps:
                          - name: work
                            type: orient
                  - name: beside
                    steps:
                      - name: other
                        type: orient
                  - name: after
                    type: orient
                    dependsOn: [outer, beside]
                """,
            "claims" => """
                name: flow
                steps:
                  - name: read
                    type: anchor-balance
                  - name: write
                    type: commit
                    message: what was done
                  - name: read-after
                    type: anchor-citations
                """,
            "limits" => """
                name: flow
                maxReasoningAgents: 1
                maxParallelProcesses: 2
                steps:
                  - name: think
                    type: reason
                    prompt: think.md
                    outputs: think.json
                  - name: think-more
                    type: reason
                    prompt: think.md
                    outputs: think.json
                  - name: test
                    type: test
                    shards: 4
                """,
            "a full limit keeps no claim" => """
                name: flow
                maxParallelProcesses: 1
                steps:
                  - name: make
                    type: create-agent
                    agent: builder
                  - name: build
                    type: build
                    dependsOn: [make]
                  - name: form
                    type: shard-form
                    in: make
                    dependsOn: [make]
                    leg: 'make.leg'
                    shards: 'make.shards'
                    form: 'make.form'
                  - name: rebase
                    type: rebase
                    of: make
                    dependsOn: [make]
                """,
            "a main tree written as the walk begins" or "a main tree written as the walk begins, before a step of targets" => $"""
                name: flow
                steps:
                  - name: make-a
                    type: create-agent
                    agent: a
                  - name: make-b
                    type: create-agent
                    agent: b
                  - name: write
                    type: commit
                    message: what was done
                    dependsOn: [make-a, make-b]
                  - name: beside
                    type: ci-read
                    dependsOn: [make-a, make-b]
                  - name: think-a
                    type: reason
                    prompt: think.md
                    outputs: think.json
                    in: make-a
                    dependsOn: [make-a, make-b]
                  - name: think-b
                    type: reason
                    prompt: think.md
                    outputs: think.json
                    in: make-b
                    dependsOn: [make-a, make-b]
                  - name: rebase
                    type: rebase
                    {(rule == "a main tree written as the walk begins" ? "of: make-b" : "others: make-a")}
                    dependsOn: [make-a, make-b]
                """,
            "alone" => """
                name: flow
                steps:
                  - name: before
                    type: orient
                  - name: alone
                    type: orient
                    alone: true
                  - name: behind
                    type: orient
                """,
            "a redirect" => """
                name: flow
                steps:
                  - name: first
                    type: orient
                  - name: slow
                    type: orient
                    dependsOn: [first]
                  - name: source
                    type: orient
                    dependsOn: [first]
                  - name: fix
                    type: orient
                    on: {step: source, outcome: failure}
                    then: first
                    maxVisits: 1
                """,
            "a failure that ends the run" => """
                name: flow
                steps:
                  - name: first
                    type: orient
                  - name: source
                    type: orient
                    dependsOn: [first]
                  - name: later
                    type: orient
                    dependsOn: [source]
                  - name: round
                    dependsOn: [first]
                    steps:
                      - name: inside
                        type: orient
                      - name: tidy
                        type: orient
                        always: true
                  - name: report
                    type: orient
                    always: true
                    dependsOn: [round]
                """,
            "a loop whose decision cannot be read" => """
                name: flow
                steps:
                  - name: loop
                    repeat:
                      until: 'check.absent'
                      maxIterations: 3
                      decideAfter: check
                    steps:
                      - name: check
                        type: orient
                """,
            _ => """
                name: flow
                steps:
                  - name: loop
                    repeat:
                      until: 'check.ok'
                      maxIterations: 3
                      decideAfter: check
                    steps:
                      - name: check
                        type: orient
                      - name: mend
                        type: orient
                        dependsOn: [check]
                """,
        };

    /// <summary>Runs <paramref name="flow"/> to its end, one step ending as each pass ends: the one that started last.</summary>
    private static async Task<FlowRunStatus> RunAsync(string flow, Action<FlowTurn, FlowCoordinator.ScheduleView>? scheduled)
    {
        var runner = new LastStartedEndsFirst();
        var coordinator = TestAdvice.Coordinator(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", flow),
            runner,
            runner,
            new JumpingClock(),
            records: new PassEnds(kept: null, runner.APassEnds),
            scheduled: scheduled);

        return (await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token))).Status;
    }

    /// <summary>A runner whose steps end one at each pass's end, the one that started last first - so one started before it runs on beside what its ending brings.</summary>
    private sealed class LastStartedEndsFirst : IFlowStepRunner, IFlowRunnerFacts, IHoldsStepStarts
    {
        private readonly Stack<(FlowStepRun Run, StepStarts.Gate<FlowStepResult> Ending)> _running = [];

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            var ending = new StepStarts.Gate<FlowStepResult>(Starts, inline: true);
            _running.Push((run, ending));
            return ending.Hand();
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        /// <summary>Ends the step that started last, where one runs: the first visit of <c>source</c> failed, every other passed, and a loop's <c>check</c> satisfied at its second.</summary>
        public void APassEnds()
        {
            if (!_running.TryPop(out var last))
            {
                return;
            }

            last.Ending.SetResult(last.Run is { Step.Name: "source", Visit: 1 }
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "leg 'native' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = last.Run.Iteration is 2,
                    ["leg"] = "native",
                    ["shards"] = 2,
                    ["form"] = new JsonObject { ["list"] = new JsonArray("--list") },
                }));
        }
    }

    /// <summary>The runners a workflow names, whose every asking a row is told of.</summary>
    /// <param name="asked">What is done as one is asked of.</param>
    private sealed class AskedOf(Action asked) : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner)
        {
            asked();
            return false;
        }
    }

    /// <summary>
    /// A holder of a run's schedule told one thing otherwise than it was, once, or shown one step otherwise than it stands,
    /// and what it said of that or of what came after.
    /// </summary>
    /// <param name="otherwise">What it is told otherwise.</param>
    private sealed class Misled(string otherwise)
    {
        private readonly NothingOutOfTurn _holder = new();

        /// <summary>Whether it was told it.</summary>
        public bool Said { get; private set; }

        /// <summary>What it raised; null where it raised nothing.</summary>
        public Exception? Saw { get; private set; }

        /// <summary>Tells the holder what the schedule did, or what it is told in its place; nothing more once it raised.</summary>
        public void Look(FlowTurn turn, FlowCoordinator.ScheduleView run)
        {
            var asItStands = Shown(turn, run);

            foreach (var told in Told(turn, run))
            {
                Saw ??= Record.Exception(() => _holder.Look(told, run));
            }

            asItStands?.Invoke();
        }

        /// <summary>Shows the holder a step otherwise than <paramref name="turn"/> left it, and answers what puts it back; null where none is.</summary>
        private Action? Shown(FlowTurn turn, FlowCoordinator.ScheduleView run)
        {
            if (Said)
            {
                return null;
            }

            switch (otherwise)
            {
                case "a step that never runs, for another cause" when turn is { Kind: FlowTurnKind.Drawn, Step.Name: "after" }:
                    return Cause(Named("after"));
                case "a step the stop left" when turn.Kind is FlowTurnKind.StopCarried:
                    return Cause(Named("waits"));
                case "the stop carried out of its order" when turn.Kind is FlowTurnKind.StopCarried:
                    var (first, second) = (Named("waits"), Named("waits-more"));
                    Said = true;
                    (first.EndedIn, second.EndedIn) = (second.EndedIn, first.EndedIn);
                    return () => (first.EndedIn, second.EndedIn) = (second.EndedIn, first.EndedIn);
                case "the steps a pass frees left out" when turn.Kind is FlowTurnKind.Settled && run.Drawing is { } place:
                    // The writes of the pass drew what it frees in its place as they were made: shown none, the pass's end
                    // left them all out.
                    var drawn = run.Created.Where(step => step.DrawnIn == place).ToList();
                    drawn.ForEach(step => step.DrawnIn = 0);
                    return () => drawn.ForEach(step => step.DrawnIn = place);
                case "a step freed in a pass of its own" when turn.Kind is FlowTurnKind.Freed:
                    var read = Named("read");
                    Said = true;
                    read.DrawnIn += 1_000;
                    return () => read.DrawnIn -= 1_000;
                default:
                    return null;
            }

            FlowInstance Named(string name) => run.Created.First(step => step.Step.Name == name);

            Action Cause(FlowInstance step)
            {
                var why = step.NotRunCause;
                Said = true;
                step.NotRunCause = FlowNotRunCause.GroupFailed;
                return () => step.NotRunCause = why;
            }
        }

        /// <summary>What the holder is told of <paramref name="turn"/>: what the schedule did, and what it did not; none for nothing.</summary>
        private IReadOnlyList<FlowTurn> Told(FlowTurn turn, FlowCoordinator.ScheduleView run)
        {
            if (Said)
            {
                return [turn];
            }

            FlowTurn? early = (otherwise, turn.Kind) switch
            {
                ("a step let start and never started", FlowTurnKind.Walked) => new(FlowTurnKind.Admitted),
                ("the steps a pass frees left out", FlowTurnKind.Settled) => new(FlowTurnKind.Freed),
                _ => null,
            };

            if (early is { } next)
            {
                Said = true;
                return [turn, next];
            }

            FlowTurn? told = turn.Kind switch
            {
                FlowTurnKind.Round when otherwise == "a pass that ends a round early" && run.Created.Count > 0 => new(FlowTurnKind.Settled),
                FlowTurnKind.Redirected when otherwise == "another redirect" => turn with { Instance = run.Created.First(step => step.Step.Name == "source") },
                FlowTurnKind.Drawn when otherwise == "a step's draw left out" => null,
                FlowTurnKind.Drawn when otherwise == "another step drawn" => turn with { Step = run.Definition.Steps[1] },
                FlowTurnKind.GroupTurned when otherwise == "a group's end left out" => null,
                FlowTurnKind.Walked when otherwise == "a step that waits let start" => turn with { Walk = [.. turn.Walk!.Select(said => said with { WaitsOn = [], Processes = 1 })] },
                FlowTurnKind.Walked when otherwise == "a step that waits on something else" => turn with { Walk = [.. turn.Walk!.Select(said => said.WaitsOn.Count == 0 ? said : said with { WaitsOn = [FlowWaits.Quiet] })] },
                FlowTurnKind.Walked when otherwise == "a process more" => turn with { Walk = [.. turn.Walk!.Select(said => said with { Processes = said.Processes + 1 })] },
                FlowTurnKind.Walked when otherwise == "a step admission says nothing of" => turn with { Walk = [.. turn.Walk!.SkipLast(1)] },
                FlowTurnKind.Started when otherwise == "a start out of its order" => turn with { Instance = run.Created.First(step => step.Step.Name == "beside") },
                _ => turn,
            };

            Said = told != turn;
            return told is { } said ? [said] : [];
        }
    }
}
