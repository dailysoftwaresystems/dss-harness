using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>What a step's <c>latest</c> reads, and what reading it costs.</summary>
public sealed class FlowLatestTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A loop whose until reads a step's latest at the end of each of its iterations, each of which runs a step that goes on
    /// with that step's work, costs what its iterations do: each read finds the visit that went on with the work last among
    /// those kept as they ended done, newest first (<c>FlowRunKept.DoneWithin</c>), never by looking through every visit of
    /// the step that goes on with it. Each step counted (<see cref="LinearWork.HoldsAsync"/>), never a clock; the sizes
    /// counted all spell their numbers in two digits. Red where every read looks through every visit the loop made.
    /// </summary>
    [Fact]
    public async Task ALoopReadingAStepsLatestAtEachIteration_CostsWhatItsIterationsDo()
        => _ = await LinearWork.HoldsAsync(
            iterations =>
            {
                var count = iterations.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", $$"""
                    name: flow
                    steps:
                      - name: think
                        type: reason
                        prompt: work.md
                        outputs: work.json
                      - name: fix
                        dependsOn: [think]
                        repeat:
                          until: 'think.latest.n == {{count}}'
                          maxIterations: {{count}}
                        steps:
                          - name: again
                            type: reason
                            resume: think
                            prompt: work.md
                            outputs: work.json
                    """);
                var said = 0;
                var runner = new FlowPlanUpdateTests.FakeRunner()
                    .On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = 0 }))
                    .On("again", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = ++said }));
                var coordinator = TestAdvice.Coordinator(definition, runner, new FlowPlanUpdateTests.RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(Token);

                    // The loop ran every iteration, and ended on the last one's answer, which only the step that went on
                    // with the work gave.
                    _ = DssHarness.Core.Work.Uncounted(() =>
                    {
                        Assert.Equal(FlowRunStatus.Done, end.Status);
                        Assert.Equal(iterations, runner.Started.Count(started => started.StartsWith("fix#", StringComparison.Ordinal)));
                        return true;
                    });
                };
            },
            size: 12);
}
