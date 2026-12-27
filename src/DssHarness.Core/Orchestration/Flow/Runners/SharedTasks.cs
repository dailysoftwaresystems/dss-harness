using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The agents that are given one task beside each other, each with a definition of its own, as an item's reviewers are. Each
/// is sent the task first and its own part last (<see cref="AgentPromptParts.SystemOf"/>), and of those on one model the first
/// has its answer begun before the others start: what a provider was sent is read from its cache once the answer to it begins,
/// so those that started beside it would each be charged for writing the same text. A step whose prompt says where it becomes
/// each one's own (<see cref="AgentPromptParts.OwnPart"/>) shares it with its own other visits alike, as the triages of the
/// issues one step met do.
/// </summary>
/// <param name="clock">Times the wait.</param>
internal sealed class SharedTasks(TimeProvider clock)
{
    /// <summary>
    /// The longest an agent waits for the first's answer to begin. An answer begins 2.5 to 6 seconds after its request, as the
    /// steps of a measured run were answered, and a front end starts in a few more: past this the first hangs, and what is lost
    /// by going on is the saving alone.
    /// </summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (string Who, TaskCompletionSource<bool> Goes)> _first = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the reason step declared at <paramref name="place"/> shares its task: another reason step of its group is given the same prompt and answers to
    /// the same schema, and works as another agent, neither going on with work of its own.
    /// </summary>
    /// <param name="place">Where the step is declared; null for one no definition declares.</param>
    public static bool Shares(FlowScope.Placed? place)
        => place is { Parent: { } group, Step: { Prompt: { } prompt, Agent: { } agent, Resume: null } own }
            && group.Step.Steps.Any(step => step.Prompt == prompt && step.Outputs == own.Outputs && step.Resume is null && step.Agent is { } other && other != agent);

    /// <summary>
    /// Waits, where <paramref name="request"/> shares its task, until the first agent given it on the same model has its answer
    /// begun; the first itself waits for nothing. Where that one's request failed or waits to be sent again, where it ended, and
    /// once <see cref="Longest"/> has passed, all go on, none waiting for another in its place.
    /// </summary>
    /// <param name="run">The run's name.</param>
    /// <param name="who">The step, as it is spelt.</param>
    /// <param name="request">The step's request.</param>
    /// <param name="events">Where the step's events go.</param>
    /// <param name="tell">Told that it waits, for whom and how long at most, as its wait begins.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    public async Task<Start> StartAsync(string run, string who, AgentStepRequest request, IAgentEventSink events, Action<WaitTold> tell, CancellationToken cancellationToken)
    {
        if (request.OwnFrom is not { } own)
        {
            return new Start(this, key: null, events);
        }

        var key = FileContentHash.OfText(CompositeKey.Of(
            run, request.Client ?? string.Empty, request.Model ?? string.Empty, request.Effort ?? string.Empty, request.Map ?? string.Empty, request.RunContext ?? string.Empty, request.Prompt[..own]));

        (string Who, TaskCompletionSource<bool> Goes) first;

        lock (_gate)
        {
            if (!_first.TryGetValue(key, out first))
            {
                _first.Add(key, (who, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)));
                return new Start(this, key, events);
            }
        }

        if (!first.Goes.Task.IsCompleted)
        {
            var subject = $"the answer to '{first.Who}', which is given the same task, to begin";

            tell(new WaitTold(subject, TimeSpan.Zero, Holder: null, $"{LedgerReport.FormatDuration(Longest)} at most, so that the task is read from the provider's cache"));

            var ended = await Waits.ForAsync(stop => first.Goes.Task.WaitAsync(stop), new WaitWatch(subject, tell, Longest, clock), cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            if (ended.Kind == WaitEndKind.Bound)
            {
                first.Goes.TrySetResult(true);
            }
        }

        return new Start(this, key: null, events);
    }

    private void Goes(string key)
    {
        lock (_gate)
        {
            if (_first.TryGetValue(key, out var first))
            {
                first.Goes.TrySetResult(true);
            }
        }
    }

    private void Ended(string key)
    {
        lock (_gate)
        {
            if (_first.Remove(key, out var first))
            {
                first.Goes.TrySetResult(true);
            }
        }
    }

    /// <summary>One agent's start: the sink its run tells its events to, by which the first's answer is seen to begin, or its request to fail.</summary>
    /// <param name="tasks">The tasks.</param>
    /// <param name="key">The task it is the first of; null for any other.</param>
    /// <param name="events">Where the step's events go.</param>
    internal sealed class Start(SharedTasks tasks, string? key, IAgentEventSink events) : IAgentEventSink, IAsyncDisposable
    {
        /// <summary>The sink the run is given.</summary>
        public IAgentEventSink Events => key is null ? events : this;

        /// <inheritdoc/>
        public async ValueTask EmitAsync(AgentEvent @event)
        {
            await events.EmitAsync(@event).ConfigureAwait(false);

            // The answer itself, for a turn is said to have started as its request is sent; or that it is not answered now.
            if (@event is ThinkingDelta or TextDelta or ToolCallStarted or AssistantMessage or WaitingToRetry or TurnRestarted or FallbackPassedOver or FallbackStarted)
            {
                tasks.Goes(key!);
            }
        }

        /// <inheritdoc/>
        public ValueTask ConversationBegunAsync()
        {
            tasks.Goes(key!);
            return events.ConversationBegunAsync();
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            if (key is not null)
            {
                tasks.Ended(key);
            }

            return ValueTask.CompletedTask;
        }
    }
}
