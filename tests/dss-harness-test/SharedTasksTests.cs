using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The agents given one task beside each other (<see cref="SharedTasks"/>): which steps those are, and how each after the first
/// on a model waits until that one's answer began.
/// </summary>
public sealed class SharedTasksTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Steps of one group given one prompt and one schema, each as an agent of its own, share their task; one alone with its
    /// prompt, one of another schema, one that goes on with work, and one of the same agent do not.
    /// </summary>
    [Fact]
    public void StepsOfOneGroupGivenOnePrompt_EachAsAnotherAgent_ShareTheirTask()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: review
                steps:
                  - { name: errors, type: reason, agent: errors, prompt: review.md, outputs: review.json }
                  - { name: tests, type: reason, agent: tests, prompt: review.md, outputs: review.json }
                  - { name: other, type: reason, agent: other, prompt: review.md, outputs: other.json }
                  - { name: alone, type: reason, agent: alone, prompt: alone.md, outputs: review.json }
              - name: again
                dependsOn: [review]
                steps:
                  - { name: one, type: reason, agent: errors, prompt: review.md, outputs: review.json }
                  - { name: two, type: reason, agent: errors, prompt: review.md, outputs: review.json }
            """);

        Assert.Equal(["errors", "tests"], FlowScope.Of(definition).OfType("reason").Where(SharedTasks.Shares).Select(place => place.Name));
    }

    /// <summary>
    /// The first agent of a task on a model starts at once, and the others as soon as its answer begins, not as its turn is
    /// sent; one on another model, and one that shares no task, wait for nobody. That one waits is told as its wait begins,
    /// naming whom it waits for.
    /// </summary>
    [Fact]
    public async Task EachAfterTheFirstOnAModel_WaitsUntilItsAnswerBegins()
    {
        var tasks = new SharedTasks(new ManualClock());
        await using var first = await StartAsync(tasks, "first", Request("m"));
        var second = StartAsync(tasks, "second", Request("m", own: "tests"));

        await using var elsewhere = await StartAsync(tasks, "elsewhere", Request("n"));
        await using var alone = await StartAsync(tasks, "alone", Request("m") with { OwnFrom = null });

        await first.Events.EmitAsync(new TurnStarted(1));
        Assert.False(second.IsCompleted);
        Assert.Equal(
            ["second waits for the answer to 'first', which is given the same task, to begin: 20s at most, so that the task is read from the provider's cache"],
            _told);

        await first.Events.EmitAsync(new TextDelta("I"));
        await using var ended = await second;
    }

    /// <summary>
    /// A first whose request failed or is to be sent again, one that ended, and one that never answers let every other go on at
    /// once, none waiting for another in its place.
    /// </summary>
    [Theory]
    [InlineData("again")]
    [InlineData("ended")]
    [InlineData("hangs")]
    public async Task AFirstThatIsNotAnswered_LetsTheOthersGo(string how)
    {
        var tasks = new SharedTasks(how == "hangs" ? new JumpingClock() : new ManualClock());
        var first = await StartAsync(tasks, "first", Request("m"));
        Task<SharedTasks.Start>[] others = [StartAsync(tasks, "second", Request("m")), StartAsync(tasks, "third", Request("m"))];

        if (how == "again")
        {
            Assert.DoesNotContain(others, other => other.IsCompleted);
            await first.Events.EmitAsync(new WaitingToRetry("the connection was lost", 1, 3, TimeSpan.FromMinutes(1), DateTimeOffset.UnixEpoch));
        }
        else if (how == "ended")
        {
            await first.DisposeAsync();
        }

        foreach (var start in await Task.WhenAll(others).WaitAsync(TimeSpan.FromMinutes(1), Token))
        {
            await start.DisposeAsync();
        }

        await first.DisposeAsync();
    }

    private readonly List<string> _told = [];

    private Task<SharedTasks.Start> StartAsync(SharedTasks tasks, string who, AgentStepRequest request)
        => tasks.StartAsync("r", who, request, new RecordedEvents(), told => _told.Add($"{who} {told.Line()}"), Token);

    private static AgentStepRequest Request(string model, string own = "errors")
        => new(
            "r", "a", "s", 1, "reviewer", null, "claude-api", null, model, "high", null, own, $"Review this.\n\n{AgentPromptParts.OwnPart}\n\n{own}", null,
            new AgentWorkspace("w", "w", "w", [], "w", "w"), null, null, new AgentLimits(null, null, null, null), null)
        {
            OwnFrom = "Review this.\n\n".Length,
        };
}
