using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>A run of one step whose runner is the real one: what the coordinator makes of an end the runner alone was asked for elsewhere.</summary>
internal static class RunOfOneStep
{
    /// <summary>Runs the one step of <paramref name="yaml"/> with <paramref name="runner"/>, its waits passed at once, and answers it as the run left it, with the waits in seconds.</summary>
    /// <param name="yaml">The workflow, of one step.</param>
    /// <param name="runner">Runs it.</param>
    /// <param name="repository">The main checkout.</param>
    /// <param name="run">The run's orchestrator.</param>
    /// <param name="branch">The branch it works on; null where none is held to.</param>
    /// <param name="begins">Told each attempt before it is run.</param>
    public static async Task<(FlowInstance Step, IReadOnlyList<int> Waits)> EndsAsync(string yaml, IFlowStepTypeRunner runner, string repository, string run, string? branch = null, Action<int>? begins = null)
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", yaml);
        var clock = new JumpingClock();
        var coordinator = TestAdvice.Coordinator(definition, new Told(runner, begins), new Facts(), clock, runName: run, place: new FlowRunPlace(repository, run, null, definition, branch));

        _ = await coordinator.RunAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromMinutes(2), TestContext.Current.CancellationToken);

        return (coordinator.Instances[definition.Steps[0].Name], [.. clock.Waits.Select(wait => (int)wait.TotalSeconds)]);
    }

    /// <summary>The one runner, whatever the step's type, told of each attempt first.</summary>
    private sealed class Told(IFlowStepTypeRunner runner, Action<int>? begins) : IFlowStepRunner
    {
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            begins?.Invoke(run.Attempt);
            return runner.RunAsync(run, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class Facts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }
}
