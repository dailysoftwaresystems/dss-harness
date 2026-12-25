using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A reason step's own earlier visits as the engine hands them (<see cref="FlowEarlierVisits"/>): what they left read once
/// for the whole thread of them, however many rounds the step goes on over - each round reads the visit before it alone -
/// and what is handed the same as what reading every visit gives.
/// </summary>
public sealed class FlowEarlierVisitsTests
{
    private static readonly IFileSystem Disk = new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());

    /// <summary>
    /// A step that goes on over 10, 100 and 1,000 rounds reads each earlier visit's working set once, and the one step it
    /// depends on once a round - two reads a round, however many rounds came before - and every round's seeds are those
    /// reading every visit's set gives: in the same order, each node's uses summed and its edit kept. Red where a round
    /// reads every earlier visit's set again, or the seeds are joined in another order.
    /// </summary>
    [Fact]
    public void AStepGoingOnOverManyRounds_ReadsEachEarlierVisitsWorkingSetOnce_AndIsSeededAsByThemAll()
    {
        foreach (var rounds in new[] { 10, 100, 1_000 })
        {
            using var temp = new TempDirectory();
            var counted = new ReadsCounted(Disk);
            var output = new HarnessFactory().Output;
            var (store, plain) = (new OrchestrationStore(counted, output), new OrchestrationStore(Disk, output));
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var read = new FlowVisitsRead();
            var visits = Enumerable.Range(1, rounds).Select(at => new FlowWorkedFrom($"rework#{at}", "a1")).ToList();
            var plan = new FlowWorkedFrom("plan", null);
            plain.WriteWorkingSet(layout.InstanceDirectory(Disk, plan.Instance, plan.Agent), Set(("shared", 1, false), ("planned", 2, false)));

            for (var at = 0; at < rounds; at++)
            {
                var earlier = new FlowEarlierVisits(read, [.. visits.Take(at)]);
                var sources = earlier.After([plan], newestLast: false);
                var seeds = FlowWorkingSets.SeedsOf(store, layout, sources, earlier);

                if (rounds == 10 || at == rounds - 1)
                {
                    Assert.Equal(Said(FlowWorkingSets.SeedsOf(plain, layout, sources)), Said(seeds));
                }

                plain.WriteWorkingSet(layout.InstanceDirectory(Disk, visits[at].Instance, visits[at].Agent), Set(("shared", 1, at % 3 == 0), ($"node{at}", at % 4 + 1, false)));
            }

            Assert.Equal(rounds + rounds - 1, counted.Reads);
        }
    }

    /// <summary>
    /// A run whose step goes on with its own work over 10, 100 and 1,000 rounds hands each round its earlier visits so that
    /// each is read once for the thread of them: the engine hands one keeping of what was read for every visit of the thread
    /// (<see cref="FlowStepRun.Earlier"/>), and the visits at the end of what each round works from, newest first, and of
    /// what it goes on with, newest last - so a round reads the visit before it and the step it depends on, two reads a
    /// round however many came before, and the first round the step it depends on alone. Red where the engine hands no
    /// earlier visits, a keeping of its own to each round, or the visits in an order the reader cannot find them in: each
    /// reads every earlier visit again, a round.
    /// </summary>
    [Fact]
    public async Task ARunsStepGoingOnOverManyRounds_IsHandedItsEarlierVisits_SoEachRoundReadsTheVisitBeforeItAlone()
    {
        foreach (var rounds in new[] { 10, 100, 1_000 })
        {
            using var temp = new TempDirectory();
            var counted = new ReadsCounted(Disk);
            var output = new HarnessFactory().Output;
            var (store, plain) = (new OrchestrationStore(counted, output), new OrchestrationStore(Disk, output));
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var reads = new List<int>();
            var found = new List<(int? WorkedFrom, int? GoesOnWith, int Visits)>();
            var round = 0;
            var definition = GoingOnOver(rounds);
            var runner = new Seeding(run =>
            {
                if (run.Step.Name == "think")
                {
                    var before = counted.Reads;
                    _ = FlowWorkingSets.SeedsOf(store, layout, run.WorkedFrom!, run.Earlier);
                    reads.Add(counted.Reads - before);
                    found.Add((run.Earlier.EndOf(run.WorkedFrom!, newestLast: false), run.Earlier.EndOf(run.GoesOnWith, newestLast: true), run.Earlier.Visits.Count));
                }

                plain.WriteWorkingSet(layout.InstanceDirectory(Disk, run.Instance, run.WorksIn), Set(("shared", 1, false), ($"{run.Step.Name}{round}", 1, false)));
                return run.Step.Name == "think"
                    ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["done"] = ++round == rounds })
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

            var end = await TestAdvice.Coordinator(definition, runner, new ConfiguredRunnerFacts(new HarnessConfig()), new JumpingClock(), runName: "r1").RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal([1, .. Enumerable.Repeat(2, rounds - 1)], reads);

            // Every round's earlier visits stand at the end of both lists, in the order each is read in: a list the reader
            // cannot find them at the end of reads every visit again.
            Assert.Equal(Enumerable.Range(0, rounds).Select(earlier => ((int?)earlier, (int?)earlier, earlier)), found);
        }
    }

    /// <summary>
    /// A run whose step goes on with its own work over 10, 20 and 30 rounds - then 100, 200 and 300 - hands each round its
    /// earlier visits at the end of what it works from and of what it goes on with in work that grows with the rounds alone,
    /// each step of the engine's counted (<see cref="LinearWork.HoldsAsync"/>), never a clock: each round is handed a view of
    /// the thread the run keeps of the step's visits (<see cref="FlowVisitThreads"/>), never a list of every visit made
    /// before it, and the reader finds the visits there in one look. Every round is handed the step it depends on and each
    /// visit before it, both lists ending with them. Red where a round's visits are found by going over every visit the run
    /// made before it, the visits a list ends with are compared one by one, or what the thread keeps read goes over the
    /// visits read before to reach those after them.
    /// </summary>
    [Fact]
    public async Task WhatARunHandsAStepGoingOnOverManyRounds_GrowsWithTheRoundsAlone()
    {
        foreach (var first in new[] { 10, 100 })
        {
            _ = await LinearWork.HoldsAsync(
                rounds =>
                {
                    var round = 0;
                    var handed = new List<(int WorkedFrom, int GoesOnWith, int? Ends, int? GoesOnEnds)>();
                    var runner = new Seeding(run =>
                    {
                        if (run.Step.Name != "think")
                        {
                            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                        }

                        handed.Add((run.WorkedFrom!.Count, run.GoesOnWith.Count, run.Earlier.EndOf(run.WorkedFrom!, newestLast: false), run.Earlier.EndOf(run.GoesOnWith, newestLast: true)));

                        // What the thread keeps read takes the visit the round before added alone.
                        Assert.Equal(new string('.', handed.Count - 1), run.Earlier.Read("rounds", string.Empty, (before, added) => before + new string('.', added.Count)));
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["done"] = ++round == rounds });
                    });
                    var coordinator = TestAdvice.Coordinator(GoingOnOver(rounds), runner, new ConfiguredRunnerFacts(new HarnessConfig()), new JumpingClock(), runName: "r1");

                    return async () =>
                    {
                        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(Enumerable.Range(0, rounds).Select(earlier => (1 + earlier, earlier, (int?)earlier, (int?)earlier)), handed);
                    };
                },
                first);
        }
    }

    /// <summary>
    /// A run whose loop's step fails once in each of 10, 20 and 30 rounds - then 100, 200 and 300 - each failure a thread of
    /// the recovery's own, whose diagnostician goes on with its own work in an agent of its own, finds as each
    /// diagnostician starts the agent its thread's visits made before it in one look (<see cref="FlowVisitThreads"/>), each
    /// step of the engine's counted (<see cref="LinearWork.HoldsAsync"/>), never a clock: work that grows with the rounds
    /// alone, and every diagnostician given an agent of its own. Red where a start goes over every visit the run made of
    /// the step, the other threads' among them, to find the agent of its own thread.
    /// </summary>
    [Fact]
    public async Task ARunWhoseRecoveryDiagnosesAFailureEachRound_FindsEachThreadsAgentInOneLook()
    {
        foreach (var first in new[] { 10, 100 })
        {
            _ = await LinearWork.HoldsAsync(
                rounds =>
                {
                    var round = 0;
                    var agents = new List<string?>();
                    var runner = new Seeding(run =>
                    {
                        switch (run.Step.Name)
                        {
                            case "think" when run.Visit == 1:
                                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");
                            case "think":
                                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["done"] = ++round == rounds });
                            case "diagnose":
                                agents.Add(run.WorksIn);
                                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                            default:
                                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                        }
                    });
                    var coordinator = TestAdvice.Coordinator(DiagnosedOver(rounds), runner, new ConfiguredRunnerFacts(new HarnessConfig()), new JumpingClock(), runName: "r1");

                    return async () =>
                    {
                        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(rounds, agents.Count);
                        Assert.DoesNotContain(null, agents);
                        Assert.Equal(rounds, agents.Distinct(StringComparer.Ordinal).Count());
                    };
                },
                first);
        }
    }

    /// <summary>
    /// What a part holds is read of the visits it was not read of alone, all at once, in their order; the same visits asked
    /// again read nothing; and visits that are no more those it was read of - one the run took back - are read again from
    /// the first. Red where a part reads again what it read, or keeps what was read of a visit the run took back.
    /// </summary>
    [Fact]
    public void APart_ReadsTheVisitsAfterThoseItWasReadOf_AndBeginsAgainWhereTheyAreNoMore()
    {
        var read = new FlowVisitsRead();
        var asked = new List<string>();
        FlowWorkedFrom Visit(string instance) => new(instance, "a1");
        string Read(params FlowWorkedFrom[] visits) => new FlowEarlierVisits(read, visits).Read("names", string.Empty, (before, added) =>
        {
            asked.Add(string.Join(' ', added.Select(visit => visit.Instance)));
            return before + string.Concat(added.Select(visit => $"[{visit.Instance}]"));
        });

        Assert.Equal("[v1][v2]", Read(Visit("v1"), Visit("v2")));
        Assert.Equal("[v1][v2][v3]", Read(Visit("v1"), Visit("v2"), Visit("v3")));
        Assert.Equal("[v1][v2][v3]", Read(Visit("v1"), Visit("v2"), Visit("v3")));
        Assert.Equal("[v1][v4]", Read(Visit("v1"), Visit("v4")));
        Assert.Equal(["v1 v2", "v3", "v1 v4"], asked);
    }

    /// <summary>
    /// A reason step's first visit, which no visit came before, is handed what the session keeps of its thread all the same,
    /// so a part each ask of its own work changes - the log of the paths its agent changed, which the record of the step's
    /// own work an answer goes on with names - is kept from its start to each answer after it, each ask finding what the one
    /// before left; and the engine's view of no thread keeps nothing. Red where a first visit is handed no keeping of its
    /// thread, each ask beginning from nothing, or the view of no thread keeps what one ask left for another.
    /// </summary>
    [Fact]
    public async Task AFirstVisitAnsweredOverAndOver_IsHandedItsThreadsKeeping_SoEachAskFindsWhatTheOneBeforeLeft()
    {
        var kept = new List<(string Held, int Visits)>();
        var runner = new Seeding(run =>
        {
            kept.Add((run.Earlier.Kept("asks", string.Empty, held => held + "."), run.Earlier.Visits.Count));
            return run.Answers.Count < 3
                ? FlowStepResult.Asking(new FlowQuestion($"q{run.Answers.Count}", "ask", "think", "the agent asked", ["decide", "abort"])
                {
                    AgentQuestions = [new DssHarness.Core.Agents.AgentQuestion("which way?", "two ways stand", "the map", "the route", ["left", "right"], "left", "it is shorter")],
                })
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["plan"] = "left" });
        });
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                ask: true
                prompt: think.md
                outputs: think.json
            """);
        var coordinator = TestAdvice.Coordinator(definition, runner, new ConfiguredRunnerFacts(new HarnessConfig()), new JumpingClock(), runName: "r1");

        for (var asked = 0; asked < 3; asked++)
        {
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "idea", "go on", out var problem), problem);
        }

        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal([(".", 0), ("..", 0), ("...", 0), ("....", 0)], kept);

        string[] noThread = [FlowEarlierVisits.None.Kept("asks", string.Empty, held => held + "!"), FlowEarlierVisits.None.Kept("asks", string.Empty, held => held + "!")];
        Assert.Equal(["!", "!"], noThread);
    }

    /// <summary>
    /// A flow whose step <c>think</c> goes on with its own work over <paramref name="rounds"/> iterations of a loop at most,
    /// each an earlier visit of the next, after a step <c>plan</c> the loop depends on.
    /// </summary>
    /// <param name="rounds">The loop's bound.</param>
    private static WorkflowDefinition GoingOnOver(int rounds) => WorkflowFileParser.Parse("workflows/flow/flow.yml", $$"""
        name: flow
        steps:
          - name: plan
            type: reason
            prompt: plan.md
            outputs: plan.json
          - name: loop
            dependsOn: [plan]
            repeat:
              until: think.done
              maxIterations: {{rounds}}
            steps:
              - name: think
                type: reason
                agent: agents/thinker.md
                prompt: think.md
                resumePrompt: again.md
                outputs: think.json
                resume: think
        """);

    /// <summary>
    /// A flow whose loop's step <c>think</c> runs over <paramref name="rounds"/> iterations at most, each failure of it taken
    /// by the recovery - a thread of its own for each, its step <c>diagnose</c> going on with its own work - and run again.
    /// </summary>
    /// <param name="rounds">The loop's bound, and the recovery's.</param>
    private static WorkflowDefinition DiagnosedOver(int rounds) => WorkflowFileParser.Parse("workflows/flow/flow.yml", $$"""
        name: flow
        recover:
          onSuccess: failed-step
          onFailure: pause
          maxVisits: {{rounds}}
          steps:
            - name: diagnose
              type: reason
              agent: agents/thinker.md
              prompt: diagnose.md
              resumePrompt: rediagnose.md
              outputs: diagnosis.json
              resume: diagnose
            - name: mend
              type: orient
              dependsOn: [diagnose]
        steps:
          - name: loop
            repeat:
              until: think.done
              maxIterations: {{rounds}}
            steps:
              - name: think
                type: reason
                agent: agents/thinker.md
                prompt: think.md
                outputs: think.json
                onFailure: recover
        """);

    /// <summary>A working set of <paramref name="nodes"/>, each read, edited where it says so, touched as often as it says.</summary>
    private static CodebaseWorkingSet Set(params (string Id, int Times, bool Edited)[] nodes)
        => new([.. nodes.Select(node => new WorkingSetNode(node.Id, node.Edited ? [WorkingSetUses.Edited, WorkingSetUses.Read] : [WorkingSetUses.Read], Math.Max(node.Times, node.Edited ? 2 : 1), $"{node.Id}()", "src/A.cs", 1, 2))]);

    private static string Said(IReadOnlyList<ContextPackWorked> seeds) => string.Join(' ', seeds.Select(seed => $"{seed.Id}:{seed.Uses}{(seed.Edited ? "e" : string.Empty)}"));

    /// <summary>A runner that answers each step by <paramref name="answer"/>, one step at a time.</summary>
    private sealed class Seeding(Func<FlowStepRun, FlowStepResult> answer) : IFlowStepRunner
    {
        private readonly Lock _lock = new();

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                return Task.FromResult(answer(run));
            }
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>A file system that counts the files it opens to read.</summary>
    private sealed class ReadsCounted(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Reads { get; private set; }

        public override Stream OpenRead(string path)
        {
            Reads++;
            return base.OpenRead(path);
        }
    }
}
