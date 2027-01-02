using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Channels;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents;

/// <summary>
/// Works an agent's step, from its request to its result: it chooses the client, opens the step's stored stream - the
/// one sink always attached, and the one the run cannot do without - and drives the client through the contract, so
/// what happened is a stream of events and how it ended is a result, whatever the client is.
/// </summary>
/// <remarks>
/// <para>
/// The skeleton of it: the client is found by its name among those registered, the prompt is filled from its template
/// by name, and the models are as the step's order names them - each entry's client, model, effort and keys, walked by
/// the engine's fallback. The policy's ground, the program, the names withheld, the continuation record and the
/// compaction record are the request's and handed to the client as they are. Nothing here names a provider, and
/// nothing here runs anything live.
/// </para>
/// <para>
/// Whatever the end, the record says it: every run's stream begins with the runner's <see cref="RunStarted"/> and ends
/// with its <see cref="RunFinished"/> - a client that returned, one that threw, one that was stopped, and a run no client
/// could be taken for alike - and <c>result.json</c> is written once that last line is, so the two never disagree. A
/// client that threw has its failure raised after both are written. A record that could not be written stops the run,
/// and its result says so.
/// </para>
/// <para>
/// A run that never began is recorded as one, in the step's own directory: its stream's two ends and a
/// <c>result.json</c> saying <see cref="AgentRunStatus.NotStarted"/> and why. A step that was not started is a step of
/// the run all the same - its record says it was not, and for which reason <see cref="AgentNotStartedBecause"/> names -
/// and the result and every exit name where the step's records are, which a step left without any would not have.
/// </para>
/// <para>
/// Every launch of every client passes here, so this is where no agent starts while this tool itself runs elevated: such
/// a step is recorded <see cref="AgentNotStartedBecause.Elevated"/> before any client is taken, in the words of the
/// policy's own refusal (<see cref="AgentPolicy.RefusedWhileElevated"/>), for every rule of that policy assumes a user's
/// powers. So is where a step whose policy resolves the agent's paths from another directory than the one it starts in -
/// or from one that cannot be compared with it, blank or holding a character no path does - is recorded
/// <see cref="AgentNotStartedBecause.ConfigurationWrong"/>: that policy would decide for places it is not asked about. And
/// so is one whose ground holds a place the user keeps credentials in, or a Claude Code directory, that no reader can tell -
/// a variable naming one that is no whole path, or one on a device that is no drive and no share
/// (<see cref="Isolation.HiddenGround.Refusing"/>) - in those words, naming what names it: no action could be kept from it.
/// </para>
/// <para>
/// A result is what <c>result.json</c> says and what the engine reads: one a client answers that does not hold together
/// (<see cref="AgentRunResult.Problem"/>) ends the run failed, naming why, keeping what a failed run keeps
/// (<see cref="AgentRunResult.FailedFor"/>) - bare where what it would keep is itself what is wrong - and none is
/// written that does not.
/// </para>
/// </remarks>
/// <param name="clients">The clients registered, one of which works each step.</param>
/// <param name="fileSystem">The file system the step's records are kept on.</param>
/// <param name="platform">Whether this tool itself runs elevated, which no agent starts under, and how it compares names.</param>
/// <param name="clock">When each event happened.</param>
/// <param name="gates">The lanes a run's requests go through, one per provider and key; null where none are held.</param>
public sealed class AgentRunner(IEnumerable<IAgentClient> clients, IFileSystem fileSystem, IHostPlatform platform, TimeProvider clock, ClientGates? gates = null) : IAgentRunner
{
    /// <summary>The run's own record, in the step's directory: the result as it ended.</summary>
    public const string ResultFileName = "result.json";

    /// <summary>
    /// What a run stopped by its hard stop says it ended with - and what the stop left after it, where it says it left
    /// something (<see cref="StoppedLeavingException.Told(string, Exception)"/>).
    /// </summary>
    public const string StoppedError = "The run was stopped before it ended.";

    /// <summary>Why a run paused while it waited its turn at the gate has no handoff: its client never began.</summary>
    public const string PausedAtTheGate = "the run was paused while it waited its turn at the gate, before its client began";

    /// <summary>Why a chat's run ended with no launch begun: the person left - its messages ended - before a client was given it.</summary>
    public const string LeftBeforeItBegan = "the person left the chat before its launch began";

    /// <summary>
    /// Why a run that is no chat's - a side-task's one shot - ended with no launch begun: the person interrupted its turn
    /// before a client was given it.
    /// </summary>
    public const string CutBeforeItBegan = "the turn was interrupted before its launch began";

    /// <summary>Why a step paused while its failed agent waited to be tried again has no handoff: no launch was running to give one.</summary>
    public const string PausedWhileItWaited = "the run was paused while it waited to be tried again, before its next launch began";

    /// <summary>Why a step paused between two launches of its walk has no handoff: no launch was running to give one.</summary>
    public const string PausedBeforeItsNextLaunch = "the run was paused between two launches, before its next began";

    /// <summary>
    /// Why a step paused between two tries of its walk before any launch of it began - an entry that could not start, one a
    /// cool-down held - has no handoff: no launch had begun to give one (<see cref="AgentRunTotals.Launched"/>).
    /// </summary>
    public const string PausedBeforeItsFirstLaunch = "the run was paused before its first launch began";

    /// <summary>Why a step moves on from a failed agent whose retry could not be started, to the entry after it.</summary>
    public const string RetryNotStarted = "failed, and its retry could not be started";

    /// <summary>The most a failed agent's retry waits, doubling from its backoff: the cap a step's own backoff answers to.</summary>
    public const int MostBackoffSeconds = Orchestration.Flow.WorkflowStep.MostBackoffSeconds;

    private readonly IReadOnlyList<IAgentClient> _clients = [.. (clients ?? throw new ArgumentNullException(nameof(clients)))];

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    private readonly IHostPlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));

    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    private readonly ClientGates? _gates = gates;

    /// <summary>Works the step, from its request to its result, emitting what happens beside the stored stream.</summary>
    /// <param name="step">The step, as the engine resolved it.</param>
    /// <param name="events">A listener beside the stored stream, handed each event after the stream has it; null where only the record is wanted.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <returns>How the run ended, also written as <c>result.json</c> beside its stream.</returns>
    /// <exception cref="Exception">
    /// What the client threw, raised once the stream and <c>result.json</c> say how the run ended; else what the listener
    /// threw, or a callback on the stop the runner raised for a lost record, raised once the run has ended. A
    /// <c>result.json</c> that cannot be written is raised once whoever keeps what the run did is told it
    /// (<see cref="AgentStepRequest.Raised"/>), beside what the client or the listener raised where one did; and what that
    /// telling raises is raised beside what the run raises, never in its place (<see cref="KnownCauses.BesideFailure"/>). A
    /// stored stream that could not be written or closed is no exception: the result says the run failed, naming it. One
    /// that could not be opened - its directory or its file not made: a full disk, the place its caller held made removed -
    /// is raised as it was met, before any event reaches the listener: the run was never begun (<see cref="RunStarted"/> is
    /// the first event of one that was), no client was asked and nothing was written of it but, where the stream was to be a
    /// new one, the id written beside it before it is made (<see cref="StoredStream.LogIdFileName"/>), which may be left -
    /// the stream next made there is given an id of its own; and so is what making the
    /// continuation the run's first launch sends raised - a record of the work it reads that does not read
    /// (<see cref="AgentPromptParts.ContinuationSent"/>).
    /// </exception>
    /// <remarks>
    /// The run's messages (<see cref="AgentStepRequest.Messages"/>) are ended where its client decides the run ends - its
    /// answer the step's - and only where none waits (<see cref="AgentMessages.EndUnlessWaiting"/>): one that waits is the
    /// agent's to go on with; each launch of either client gives back what it took and never gave the agent as it ends,
    /// however it ends (<see cref="AgentMessageTaking.GiveBack"/>). This is the backstop of every other end, the end of a run no client ended - never begun (a
    /// refusal of the run's own, a first model with no key, a client not registered or that may not launch), failed, or
    /// raising: the messages are closed where the run's end is decided, before its result is written, and what was posted
    /// and never taken is kept by the messages (<see cref="AgentMessages.Close"/>), each by its poster's id
    /// (<see cref="AgentMessages.Untaken"/>), so its poster records it as told in a later prompt, never by a message. No
    /// message posted to a run is taken by nobody and said held.
    /// </remarks>
    public async Task<AgentRunResult> RunAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Attempt, 1);

        RunEnd end;

        try
        {
            end = await EndAsync(step, events, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The run's end is decided - or what raised before it ends the run - and no client reads its messages again:
            // what none took is kept by the messages, its one holder, beside what a launch gave back
            // unsaid after an end of the messages.
            step.Messages?.Close();
        }

        return Written(step, end);
    }

    /// <summary>How a run of <see cref="RunAsync"/> ended, decided before its result is written.</summary>
    /// <param name="Directory">The step's directory, where its result is written.</param>
    /// <param name="Result">What the run came to.</param>
    /// <param name="Raising">What the run raises once its result is written: the client's own failure, and what a listener or a callback on the run's stop raised, beside each other where both came; null where none did.</param>
    private sealed record RunEnd(string Directory, AgentRunResult Result, Exception? Raising);

    /// <summary>The run of <see cref="RunAsync"/> up to its end, decided and not yet written.</summary>
    /// <param name="step">The step, as the engine resolved it.</param>
    /// <param name="events">A listener beside the stored stream; null where only the record is wanted.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<RunEnd> EndAsync(AgentStepRequest step, IAgentEventSink? events, CancellationToken cancellationToken)
    {
        var directory = StepDirectory(step);
        var mask = step.Mask ?? Masking.Nothing;

        // The continuation the run's first launch sends is made before the run begins: a record of the work it reads that
        // does not read refuses the step as it was met, the run never begun - no event, no stream and no result of it. One
        // the first launch does not send - it goes on in a stored conversation, or begins with a compaction - is made only
        // where a later launch sends it, as that one's first message is written (AgentPromptParts.FirstMessageAsync); and
        // none is made where no first launch begins (FirstLaunchOf).
        var first = FirstLaunchOf(step, directory, mask);

        if (first.Sent is { } sent)
        {
            _ = await sent.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        AgentRunResult result;
        Exception? thrown;
        Exception? kept;
        var recordLost = false;
        Exception? unclosed = null;

        // The step's directory is every attempt's, and notes beside a result are that result's: an attempt begins with none
        // an earlier one left, before it does anything - so a file that cannot go fails it there, never its own record.
        FileHolds.RemoveRecord(_fileSystem, Path.Combine(directory, OrchestratorLayout.StepNotesFileName));
        var stream = StoredStream.Open(_fileSystem, directory, mask);

        // The launch's isolation is said, and taken, by the attempt that starts a process of the agent's alone.
        var isolated = new IsolationToSay(step.Isolation);

        try
        {
            var pump = new AgentEventPump(stream, _clock, cancellationToken);

            await using (pump.ConfigureAwait(false))
            {
                if (events is not null)
                {
                    pump.Attach(events);
                }

                await pump.PostOwnAsync(new RunStarted(step.Attempt) { Tree = step.TreeMark }).ConfigureAwait(false);

                (var worked, thrown) = await WorkAsync(step, directory, mask, pump, isolated, first, cancellationToken).ConfigureAwait(false);

                // A writer of the run's own that met the place its caller held made once removed as the run worked
                // (IFileSystem.MadeOnce) - a launch's first message, its conversation - ended the run there: failed in the
                // removal's words, which its result says, and the run stands as it ended - what it answered and spent still
                // given back, never raised for the place it was to be kept in, as its result is not (below).
                if (thrown is PlaceRemovedException)
                {
                    thrown = null;
                }

                // What the launch left in the trees' git directories that no git may go on over fails the run - looked at
                // however the run ended, a stop among the ways, within the look's own bound.
                if (step.Isolation is { } isolation && await isolation.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } made)
                {
                    worked = worked.FailedFor(made);
                }

                result = worked;

                // The end is made once every event before it has been handed over, for only then is it known whether the
                // record holds them: the record is the run's evidence, and without it the run is not one to keep -
                // whatever the client made of its stop, it failed, and its result names why. So did a run a listener's
                // refusal stopped - its own count, refusing a turn it cannot count (AgentEventPump.ListenerRefused) - whose
                // refusal it raises once its result is written.
                await pump.FinishAsync(lost =>
                {
                    result = lost is not null
                        ? worked.FailedFor(mask.Redact($"The step's stored stream '{stream.FilePath}' could not be written, so the run was stopped: {ReportText.Sentence(lost.Message)}"))
                        : pump.ListenerRefused
                            ? worked.FailedFor(mask.Redact($"A turn of the run was refused as it was counted, so the run was stopped: {ReportText.Sentence(pump.ListenerFailure!.Message)}"))
                            : worked;

                    return new RunFinished(result.Status, result.Error) { MessagesAnswered = result.MessagesAnswered, Turns = result.Turns > 0 ? result.Turns : null };
                }).ConfigureAwait(false);

                // A stop the record's loss or a listener's refusal raised is the runner's own doing and not the client's
                // failure - what it left is said in the result's error after why (AgentRunResult.FailedFor); anything else
                // the client threw is still its own.
                recordLost = pump.RecordFailure is not null;

                if ((recordLost || pump.ListenerRefused) && thrown is OperationCanceledException && pump.Stopping.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    thrown = null;
                }

                // What a listener raised and what a callback on the pump's own stop raised, beside each other where both came.
                kept = KnownCauses.BesideFailure(pump.ListenerFailure, pump.StopFailure);
            }
        }
        finally
        {
            try
            {
                stream.Dispose();
            }
            catch (Exception ex)
            {
                // A record that cannot be closed whole is lost as one that could not be written is: it joins the result
                // below rather than escaping before the result is written.
                unclosed = ex;
            }
        }

        if (unclosed is not null && !recordLost)
        {
            result = result.FailedFor(mask.Redact($"The step's stored stream '{stream.FilePath}' could not be closed whole, so its last lines may not be on the disk: {ReportText.Sentence(unclosed.Message)}"));
        }

        // The record is whole, closed, and the run has ended: the result is written after the stream that says how it
        // went, so the two cannot disagree - with the isolation a process of the agent's ran under, where an attempt started
        // one, and else that none was needed. Then what the run raises is raised - the client's own failure and what a
        // listener or a callback on the run's stop raised, beside each other where both came.
        result = result with { Isolation = step.Isolation?.RecordFor(isolated.Started) };

        // What the run raises: the client's own failure, and what a listener or a callback on the run's stop raised - beside
        // it where both came (KnownCauses.BesideFailure), the one alone where one did - never one dropped for the other.
        return new RunEnd(directory, result, KnownCauses.BesideFailure(thrown, kept));
    }

    /// <summary>
    /// Writes the result of a run whose end <paramref name="end"/> is, then raises what the run raises: the result written
    /// after the stream that says how it went, so the two cannot disagree.
    /// </summary>
    /// <param name="step">The step, whose callback is told what a raising run came to.</param>
    /// <param name="end">How the run ended.</param>
    /// <returns>What the run came to.</returns>
    private AgentRunResult Written(AgentStepRequest step, RunEnd end)
    {
        var (directory, result, ending) = end;

        try
        {
            Ended(directory, result);
        }
        catch (PlaceRemovedException) when (ending is null)
        {
            // The place its caller made once and held made (IFileSystem.MadeOnce) - a run's ask or analysis - was removed as
            // the model worked: the run's record goes with it, which that caller says, and the run stands as it ended - what
            // it answered and what it cost still told, never ended by the place it was to be kept in.
        }
        catch (Exception unwritten)
        {
            // A result that cannot be written - a full disk, a file another program holds - is still told to whoever keeps
            // what the run did, as one that raised is; then what the write met is raised, beside what the run raises - the
            // client's and a listener's, beside each other where both came - where it raises, never in its place; and what telling it raised beside them both.
            var raising = KnownCauses.BesideFailure(ending, unwritten);
            TellRaised(step, result, raising);

            if (ReferenceEquals(raising, unwritten))
            {
                throw;
            }

            throw raising;
        }

        if (ending is not null)
        {
            TellRaised(step, result, ending);
            ExceptionDispatchInfo.Throw(ending);
        }

        return result;
    }

    /// <summary>
    /// Tells whoever keeps what a raising run did (<see cref="AgentStepRequest.Raised"/>) what it came to, before
    /// <paramref name="raising"/> is raised: where telling it raises - its own record that cannot be kept, a defect of its
    /// own - that is raised beside <paramref name="raising"/>, the two read together by the one reader of several things met
    /// together (<see cref="KnownCauses.BesideFailure"/>), never in its place, so neither the run's end nor the result's
    /// write that failed is lost to the telling, for every caller alike.
    /// </summary>
    /// <param name="step">The step, whose callback is told.</param>
    /// <param name="result">What the run came to.</param>
    /// <param name="raising">What the run raises once it is told.</param>
    private static void TellRaised(AgentStepRequest step, AgentRunResult result, Exception raising)
    {
        try
        {
            step.Raised?.Invoke(result);
        }
        catch (Exception told)
        {
            throw KnownCauses.BesideFailure(raising, told);
        }
    }

    /// <summary>Works the step, yielding what happens as it happens, the stored stream attached as always.</summary>
    /// <remarks>
    /// A reader that stops early or is cancelled leaves the run to finish on its own, writing its records for a step no
    /// one is watching: the enumerator is a view, never the run's own lifetime. What the run then raises is seen to, so
    /// that a failure no reader is left to take is never raised unobserved, and what it emits no reader holds.
    /// </remarks>
    /// <param name="step">The step, as the engine resolved it.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <returns>Each event, in order, until the run has ended.</returns>
    public async IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(step);

        var yielded = Channel.CreateUnbounded<AgentEvent>(new UnboundedChannelOptions { SingleReader = true });

        // Begun whatever the token says, so that a run stopped before it began is recorded as one.
        var run = Task.Run(
            async () =>
            {
                try
                {
                    return await RunAsync(step, new ChannelSink(yielded), cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    yielded.Writer.TryComplete();
                }
            },
            CancellationToken.None);

        var readToTheEnd = false;

        try
        {
            while (await yielded.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (yielded.Reader.TryRead(out var @event))
                {
                    yield return @event;
                }
            }

            readToTheEnd = true;
        }
        finally
        {
            if (!readToTheEnd)
            {
                yielded.Writer.TryComplete();
                _ = run.ContinueWith(
                    static alone => _ = alone.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        await run.ConfigureAwait(false);
    }

    /// <summary>
    /// The run's own refusals of any launch, whatever client or entry would serve it: a process past a user's powers, a
    /// policy that resolves the agent's paths from another directory, a place that cannot be hidden, an output held to a
    /// schema this engine does not read - the ending of a run never begun; null where none refuses it.
    /// </summary>
    /// <param name="step">The step.</param>
    private AgentRunResult? RunRefused(AgentStepRequest step)
    {
        if (_platform.IsPrivilegedProcess)
        {
            // Never begun, whatever the step names: no client is taken while this tool runs past a user's powers.
            var refused = (AgentPolicyAnswer.Denied)AgentPolicy.RefusedWhileElevated();

            return new AgentRunResult(
                AgentRunStatus.NotStarted,
                AgentNotStartedBecause.Elevated,
                Model: step.Model,
                Error: $"The step's agent was not started: {refused.Reason}.");
        }

        if (step.Ground is { } ground && Elsewhere(ground.WorkingDirectory, step.Workspace.WorkingDirectory) is { } elsewhere)
        {
            // Never begun: a policy that resolves the agent's paths from one directory while it starts in another - or
            // in one that cannot be told from it - decides for places it is not asked about.
            return new AgentRunResult(
                AgentRunStatus.NotStarted,
                AgentNotStartedBecause.ConfigurationWrong,
                Model: step.Model,
                Error: elsewhere);
        }

        if ((step.Ground?.Hidden.Refusing ?? step.Isolation?.Unplaced) is { } unplaced)
        {
            // Never begun: a place the user keeps credentials in, or a Claude Code directory, that no reader can tell, or a
            // place the launch's isolation hides whose spellings cannot all be told, could be hidden from no action.
            return new AgentRunResult(
                AgentRunStatus.NotStarted,
                AgentNotStartedBecause.ConfigurationWrong,
                Model: step.Model,
                Error: $"The step's agent was not started: {unplaced.Said()}.");
        }

        if (step.Output is { } output && output.SchemaProblems() is [_, ..] unreadable)
        {
            // Never begun: an answer held to a schema the harness cannot read could never be checked, so no model is
            // paid for one - the check every client's gate would make after the answer is made here, before any is asked.
            return new AgentRunResult(
                AgentRunStatus.NotStarted,
                AgentNotStartedBecause.ConfigurationWrong,
                Model: step.Model,
                Error: $"The step's output '{output.Name}' is held to a schema this engine does not read: {string.Join("; ", unreadable)}.");
        }

        return null;
    }

    /// <summary>
    /// Has the client work the step, where one can be taken: how it ended, and what it threw where it threw. A client that
    /// threw has ended too - stopped where the hard stop was what it threw, failed otherwise - for the record to say so.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="mask">What masks the secrets the run's text may carry.</param>
    /// <param name="pump">The run's pump, the sink the client is handed.</param>
    /// <param name="isolated">The launch's isolation, said and taken by the attempt that starts a process of the agent's.</param>
    /// <param name="first">The run's first launch, as it was decided before the run began (<see cref="FirstLaunchOf"/>).</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<(AgentRunResult Result, Exception? Thrown)> WorkAsync(
        AgentStepRequest step,
        string directory,
        ILineMask mask,
        AgentEventPump pump,
        IsolationToSay isolated,
        FirstLaunch first,
        CancellationToken cancellationToken)
    {
        // A run begun from the engine's compaction says so as the first launch given the compacted conversation begins it,
        // and counts it once, the event and the count one fact: a run that ends before any launch began it - one never
        // started, by the runner, its client or the provider, or held at the gate - compacted nothing.
        var compaction = new CompactionToSay(step.Compaction);
        var start = new LaunchStart(compaction, isolated);

        // The run as its first launch was decided: never begun; the one client the step names; or the step's whole order,
        // the engine's to walk - a decline, a limit and a refused key move it from entry to entry, across clients as within
        // one, until an ending stands - from the entry the first launch was decided on.
        var (worked, thrown) = await first.Match(
                ended => Task.FromResult<(AgentRunResult Result, Exception? Thrown)>((ended.Result, null)),
                named => NamedAsync(named.Client, step, directory, mask, pump, start, cancellationToken),
                walk => OrderedAsync(walk.Order, walk.Start, step, directory, mask, pump, start, cancellationToken))
            .ConfigureAwait(false);

        return (compaction.Said ? worked with { Compactions = worked.Compactions + 1 } : worked, thrown);
    }

    /// <summary>
    /// The engine's compaction a step's run begins from, said once - the conversation it leaves, the one it begins, and
    /// what the record kept and reduced - by the first launch given the compacted conversation that begins it: as its
    /// client tells its sink the conversation began (<see cref="IAgentEventSink.ConversationBegunAsync"/>), or as it ends
    /// any way but <see cref="AgentRunStatus.NotStarted"/> having told none; never by a launch that never began it, nor by
    /// one after the launch that said it, which is given the same conversation.
    /// </summary>
    /// <param name="compaction">The step's compaction; null where it has none, and nothing is said.</param>
    private sealed class CompactionToSay(AgentCompacted? compaction)
    {
        /// <summary>Whether a launch began the compacted conversation: the step's run counts the compaction.</summary>
        public bool Said { get; private set; }

        /// <summary>The sink a launch of <paramref name="run"/> is handed: <paramref name="events"/>, told the compaction as the launch begins it.</summary>
        /// <param name="run">The launch's run.</param>
        /// <param name="events">Where the launch's events go.</param>
        public LaunchSink Launching(AgentRun run, IAgentEventSink events) => new(this, run, events);

        /// <summary>Says the compaction, where it is still to say, as the launch's <paramref name="events"/> stand.</summary>
        private async ValueTask SayAsync(AgentRun run, string? began, IAgentEventSink events)
        {
            if (compaction is null || Said)
            {
                return;
            }

            Said = true;

            await events.EmitAsync(new Compacted(
                compaction.Why,
                compaction.Left ?? string.Empty,
                began ?? run.SessionId ?? string.Empty,
                compaction.KeptWordForWord,
                compaction.Reduced,
                compaction.SizeBefore,
                compaction.SizeAfter)).ConfigureAwait(false);
        }

        /// <summary>
        /// One launch's sink: its events passed on as they come - the session it begins kept for the compaction to name -
        /// and the compaction said as the client tells the conversation began, or as the launch ends begun.
        /// </summary>
        public sealed class LaunchSink(CompactionToSay said, AgentRun run, IAgentEventSink events) : IAgentEventSink
        {
            private string? _began;

            public ValueTask EmitAsync(AgentEvent @event)
            {
                if (@event is SessionStarted { SessionId: { Length: > 0 } session })
                {
                    _began ??= session;
                }

                return events.EmitAsync(@event);
            }

            public ValueTask ConversationBegunAsync() => said.SayAsync(run, _began, events);

            /// <summary>The launch ended with <paramref name="result"/>: one that ended any way but never started began the conversation.</summary>
            public ValueTask EndedAsync(AgentRunResult result)
                => result.Status == AgentRunStatus.NotStarted ? ValueTask.CompletedTask : said.SayAsync(run, _began, events);
        }
    }

    /// <summary>What a launch says as it begins (<see cref="InLaneAsync"/>): the step's compaction and the launch's isolation.</summary>
    /// <param name="Compaction">The step's compaction, said as the first launch given it begins.</param>
    /// <param name="Isolation">The launch's isolation, said and taken by the attempt that starts a process of the agent's.</param>
    private sealed record LaunchStart(CompactionToSay Compaction, IsolationToSay Isolation);

    /// <summary>
    /// The launch's isolation as its attempts take it (<see cref="Isolation.LaunchIsolation.StartsAProcess"/>): an attempt on the
    /// client that starts a process of the agent's - Claude Code's - says, as it is handed its run and the first time, the
    /// notice of a launch with no isolation of the operating system's or under a mechanism that leaves something reached,
    /// and each linked worktree's; an attempt served from the tool's own process - an API client's - says none, and runs
    /// under none. The run's record then names the mechanism only where a process ran under it
    /// (<see cref="Isolation.LaunchIsolation.RecordFor"/>): as the client that started it tells its start
    /// (<see cref="AgentRun.ProcessStarted"/>), however the attempt then ended, never inferred from how it ended.
    /// </summary>
    /// <param name="isolation">The launch's isolation; null where it has none, and nothing is said.</param>
    private sealed class IsolationToSay(Isolation.LaunchIsolation? isolation)
    {
        private bool _said;
        private int _started;

        /// <summary>Whether an attempt of the run started a process of the agent's, which ran under the launch's isolation.</summary>
        public bool Started => Volatile.Read(ref _started) != 0;

        /// <summary>
        /// An attempt on <paramref name="client"/> is about to be handed its run: whether it starts a process of the agent's,
        /// the launch's notices said to <paramref name="events"/> the first time one does.
        /// </summary>
        /// <param name="client">The attempt's client.</param>
        /// <param name="events">Where the attempt's events go.</param>
        public async ValueTask<bool> StartingAsync(IAgentClient client, IAgentEventSink events)
        {
            if (!Isolation.LaunchIsolation.StartsAProcess(client.Name))
            {
                return false;
            }

            if (!_said)
            {
                _said = true;

                if (isolation?.Notice is { } unisolated)
                {
                    await events.EmitAsync(new Notice(unisolated)).ConfigureAwait(false);
                }

                // Inside the isolation git add and git fetch fail in one of git's linked worktrees.
                foreach (var linked in isolation?.LinkedWorktrees ?? [])
                {
                    await events.EmitAsync(new Notice(linked)).ConfigureAwait(false);
                }

                foreach (var hidden in isolation?.HiddenOnADrive ?? [])
                {
                    await events.EmitAsync(new Notice(hidden)).ConfigureAwait(false);
                }

                foreach (var unlaid in isolation?.UnlaidPackages ?? [])
                {
                    await events.EmitAsync(new Notice(unlaid)).ConfigureAwait(false);
                }
            }

            return true;
        }

        /// <summary>
        /// A process of the agent's an attempt started is running, as the client that started it tells it - on whichever
        /// thread its process runner tells the start.
        /// </summary>
        public void Ran() => Volatile.Write(ref _started, 1);
    }

    /// <summary>
    /// Has the one client a step with no order names work it, its launch let begin where the run's first launch was decided
    /// (<see cref="FirstLaunchOf"/>). A client that threw has ended too, as <see cref="WorkAsync"/> says.
    /// </summary>
    /// <param name="client">The client the step names.</param>
    /// <param name="step">The step.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="mask">What masks the secrets the run's text may carry.</param>
    /// <param name="pump">The run's pump, the sink the client is handed.</param>
    /// <param name="start">What a launch says as it begins: the step's compaction and the launch's isolation.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<(AgentRunResult Result, Exception? Thrown)> NamedAsync(
        IAgentClient client,
        AgentStepRequest step,
        string directory,
        ILineMask mask,
        AgentEventPump pump,
        LaunchStart start,
        CancellationToken cancellationToken)
    {
        var messages = step.Messages ?? new AgentMessages();
        AgentRunResult? did = null;
        var watching = new Watching(pump);

        try
        {
            var resolved = Resolved(step, directory, mask, messages) with { Raised = ended => did = ended, Fill = watching.FillFor(step, client) };
            await WroteUserMdAsync(step, resolved, AgentPromptParts.NewConversation(client.Capabilities.GoesOnWith, resolved), cancellationToken).ConfigureAwait(false);
            var result = await InLaneAsync(client, resolved, watching, pump, start).ConfigureAwait(false);

            return (Holding(client, result, step, mask) with { LastModel = watching.BegunOn(step.Model, result) }, null);
        }
        catch (Exception ex)
        {
            // The one client's launch, where its client was handed the run, names the model it stood on as it raised, as
            // a walk's does (Watching.BegunOn).
            return (Thrown(ex, did, step, mask, cancellationToken) with { LastModel = watching.BegunOn(step.Model, ended: null) }, ex);
        }
    }

    /// <summary>
    /// The run <paramref name="ex"/>, what the client threw, ended: Cancelled where it began as a stop - read as what it began
    /// as (<see cref="KnownCauses.Stopped"/>), never by the type it was raised together with more as - that is no defect
    /// (<see cref="KnownCauses.StoppedWithoutDefect"/>) and the hard stop was asked, and failed otherwise - a stop raised
    /// together with a defect among them, for the defect is raised as it is; masked either way. What a stop it threw, or carried inside a refusal or a defect raised beside it,
    /// left (<see cref="StoppedLeavingException.SaidOf"/>) is kept apart (<see cref="AgentRunResult.StopLeft"/>) - so the
    /// error of a run its lost record stopped, which takes the place of this one, says it too - and said once, after the
    /// words the throw is said in apart from it (<see cref="StoppedLeavingException.Told(string, string?)"/>): where it began
    /// as a stop (<see cref="KnownCauses.FirstEnd"/>), <see cref="StoppedError"/> with what was met beside the stop after it
    /// (<see cref="KnownCauses.StopWords"/>); where it began as anything else, what it says apart from the stop. A
    /// throw that carries no such leftover and is no stop the hard stop asked is said in its own words, whole. So every
    /// result this makes holds together (<see cref="AgentRunResult.Problem"/>) and is written, and the throw is raised as
    /// it came: the one answer of a run its client's throw ended, for every way the step is worked - holding what the
    /// launch did and used before it raised, as its client told it (<see cref="AgentRun.Raised"/>).
    /// </summary>
    /// <param name="ex">What the client threw.</param>
    /// <param name="did">What the client said its launch did and used as it raised; null where it said nothing, no launch begun.</param>
    /// <param name="step">The step, whose model the result names.</param>
    /// <param name="mask">Hides the run's secrets in what is said.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private static AgentRunResult Thrown(Exception ex, AgentRunResult? did, AgentStepRequest step, ILineMask mask, CancellationToken cancellationToken)
    {
        var stopped = KnownCauses.Stopped(ex) && cancellationToken.IsCancellationRequested;

        // What a stop the client raised left - its own, or one the run's lost record brought, or one carried beside a
        // failure met on its way out - kept apart from the words, for an end that takes their place to say once
        // (AgentRunResult.FailedFor).
        var left = StoppedLeavingException.SaidOf(ex) is { } said ? mask.Redact(said) : null;
        var words = !stopped && left is null ? ex.Message
            : !KnownCauses.Stopped(ex) ? KnownCauses.ApartFromTheStop(ex)!
            : KnownCauses.StopWords(StoppedError, ex);

        return (did ?? new AgentRunResult(AgentRunStatus.Failed)) with
        {
            Status = stopped && KnownCauses.StoppedWithoutDefect(ex) ? AgentRunStatus.Cancelled : AgentRunStatus.Failed,
            Model = step.Model,
            Error = StoppedLeavingException.Told(mask.Redact(words), left),
            StopLeft = left,
        };
    }

    /// <summary>
    /// Works the step through its whole order, the engine's fallback: the entry that serves is taken first -
    /// each entry the machine cannot use said and passed over - and a declined request, an account at its limit and a
    /// key the provider refuses move the step to its next entry by the cause's rule, a move within the same provider and
    /// client already taken inside the client's own run. Where no entry is left the ending stands; a move to another
    /// client begins a new conversation with the step's prompt, and a limit the run met is remembered until its end. An
    /// entry the walk goes on to once it has launched - by a move, or to try a failed agent again - that could not be started
    /// is passed over, said so, as one the machine cannot use is: the
    /// step has done work by then, so the entry after it is asked, and the ending the walk went on from stands where no
    /// entry is left - what its stop left never
    /// said again, for the move or the retry's cause said it (<see cref="AgentRunResult.LeftSaid"/>). A chat's run is never
    /// moved: the move is said, and handed back with the order the chat goes on by (<see cref="AgentRunResult.GoesOnBy"/>).
    /// </summary>
    /// <param name="order">The step's whole order, the serving entry first.</param>
    /// <param name="begins">
    /// Where the walk begins: the entry the run's first launch was decided on (<see cref="FirstLaunchOf"/>), each entry
    /// before it one the machine cannot use, said passed over before the walk takes it.
    /// </param>
    /// <param name="step">The step.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="mask">What masks the secrets the run's text may carry.</param>
    /// <param name="pump">The run's pump, the sink the client is handed.</param>
    /// <param name="start">What a launch says as it begins: the step's compaction and the launch's isolation.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<(AgentRunResult Result, Exception? Thrown)> OrderedAsync(
        IReadOnlyList<AgentRunEntry> order,
        int begins,
        AgentStepRequest step,
        string directory,
        ILineMask mask,
        AgentEventPump pump,
        LaunchStart start,
        CancellationToken cancellationToken)
    {
        var totals = new AgentRunTotals();
        var refused = new HashSet<string>(StringComparer.Ordinal);
        var limits = new List<(AgentAccountLimit Limit, string Client)>();
        var retried = new Dictionary<(string Model, string Provider, string Client), int>();
        var tried = new Dictionary<(string Model, string Provider, string Client), AgentTries>();

        // One count for a model, held by every launch of it: what its answers sent back spent is spent for a launch begun anew. Where the run says
        // no retries, its answers are sent back as often as its output says, and no launch is begun anew.
        AgentTries TriesOf(AgentRunEntry of)
        {
            var model = (of.Model, of.Provider, of.Client);

            return tried.TryGetValue(model, out var tries) ? tries : tried[model] = new(step.Retries ?? step.Output?.MaxRepairs ?? 0);
        }

        var watching = new Watching(pump);
        var messages = step.Messages ?? new AgentMessages();
        var session = step.SessionId;

        // What of the run's messages reached the agents of the conversation under way (AgentRunResult.Reached), and the
        // session they were stored in (AgentRunResult.Session): given back wherever the walk's next launch does not go on in
        // that same session - a new conversation, or a stored one it is handed that never held them - whose agent never saw them.
        var reached = new List<AgentMessage>();
        string? reachedIn = null;

        // Each refused key the run could not record for its later steps, said as the launch that met it ends.
        var unrecorded = new List<string>();

        // What brought the walk to the entry it stands on - the move, or the failure it tries again: from which entry, and
        // why - said again to the entry after it where the one it stands on could not be started; a chat's handed back by
        // its earlier run where its order is one a move made; null until the walk goes on from a launch of its own.
        var moved = step.Moved;

        try
        {
            // The slot holds some key of the step's first model: a run whose first model has none never began its walk
            // (FirstLaunchOf). A later model's missing key is only said and passed over, and never refuses a run. The walk
            // begins where the first launch was decided, each entry before it said passed over.
            for (var before = 0; before < begins; before++)
            {
                await watching.EmitAsync(PassedOver(order[before])).ConfigureAwait(false);
            }

            var at = begins;

            // Whether the walk has tried an entry already - begun its launch or not - so the next is tried between two.
            var walked = false;

            while (true)
            {
                while (at < order.Count && !order[at].Usable)
                {
                    await watching.EmitAsync(PassedOver(order[at])).ConfigureAwait(false);
                    at++;
                }

                if (at >= order.Count)
                {
                    break;
                }

                var entry = order[at];
                AgentRunResult result;
                var broken = false;

                // What the entry before this one said, and whether its client was handed the run, is that entry's.
                watching.Began();

                // The run's pause asked between two tries of the walk - a move to another entry, or before a retry - begins
                // no launch, whether the try before began one or not (an entry that could not start, a cool-down at its
                // limit): the pause reads its own request alone, and the step ends handed off as its last launch left it - or,
                // where no launch of it had begun, saying the run was paused before its first.
                if (walked && step.Handoff is { Asked: true })
                {
                    return (Paused(totals, step, totals.Launched ? PausedBeforeItsNextLaunch : PausedBeforeItsFirstLaunch, mask), null);
                }

                walked = true;

                if (EntryRefuses(step, entry, mask, out var client, out var unstarted))
                {
                    result = unstarted;
                }
                else
                {
                    AgentRunResult? did = null;

                    // The session the engine made for the step - the one its prompt names - is the first launch's alone:
                    // a retry or a move to another model begins a session of its own.
                    var launchSession = session;
                    session = null;

                    try
                    {
                        var now = _clock.GetUtcNow();
                        var resolved = Resolved(
                            step.Output is { } output ? step with { Output = output with { Tries = TriesOf(entry) } } : step,
                            directory,
                            mask,
                            messages,
                            entry,
                            CredentialFor(order, at, refused, limits, now),
                            LaterFor(step, order, at, refused, limits, now),
                            step.Conversation,
                            client.Capabilities.GoesOnWith == AgentConversationHandling.Handed,
                            launchSession) with { Raised = ended => did = ended, Fill = watching.FillFor(step, client), KeyRefused = key => TellRefused(step, key, unrecorded) };

                        // A launch after another of the run begins with where that one's agent kept that the work stands: as a
                        // part of its first message, or after the compaction's record, which is one whole.
                        if (watching.StandingSoFar is { } kept)
                        {
                            var stood = mask.Redact(kept);
                            resolved = resolved.Compaction is { Length: > 0 } record
                                ? resolved with { Compaction = $"{record}{Environment.NewLine}{Environment.NewLine}{stood}" }
                                : resolved with { StandingBefore = stood };
                        }

                        var newConversation = AgentPromptParts.NewConversation(client.Capabilities.GoesOnWith, resolved);

                        // A launch that begins a new conversation - a retry, a move, a key moved on - begins with the step's
                        // prompt, and one handed a stored conversation holds that conversation alone: what reached the agents
                        // of a session other than the one it goes on in is given back, ahead of what waits, for its agent to
                        // take first. One that goes on in the session they were stored in holds them already.
                        if (reached.Count > 0 && (newConversation || !string.Equals(resolved.Conversation?.Id, reachedIn, StringComparison.Ordinal)))
                        {
                            messages.GiveBack(reached);
                            reached.Clear();
                        }

                        await WroteUserMdAsync(step, resolved, newConversation, cancellationToken).ConfigureAwait(false);
                        var answered = await InLaneAsync(client, resolved, watching, pump, start).ConfigureAwait(false);

                        // An answer that does not hold together is no ending the engine could read, and no ending to
                        // move on from either.
                        broken = answered.Problem() is not null;
                        result = Holding(client, answered, step, mask);

                        if (result.Reached.Count > 0)
                        {
                            reached.AddRange(result.Reached);
                            reachedIn = result.Session;
                        }
                    }
                    catch (Exception ex)
                    {
                        totals.Add(Thrown(ex, did, step, mask, cancellationToken) with { LastModel = watching.BegunOn(entry, ended: null) });

                        await SaidUnrecordedAsync(unrecorded, pump).ConfigureAwait(false);

                        return (totals.Finished(step.Model), await SpentAsItRaisedAsync(ex, step, entry, did, pump).ConfigureAwait(false));
                    }

                    // What the run spent is recorded for the next step's choice of a key, outside what can end the step:
                    // a balancing record that cannot be written is said, and the step goes on as it ended.
                    await SpentAsync(step, entry, result, pump).ConfigureAwait(false);
                    await SaidUnrecordedAsync(unrecorded, pump).ConfigureAwait(false);
                }

                // An entry the walk went on to that could not be started - moved to, or tried again - is passed over as one
                // the machine cannot use: the step goes on from what brought it there, to the entry after it, and where none
                // is left the ending it went on from stands. The step's own first entry that cannot start ends it so.
                if (result.Status == AgentRunStatus.NotStarted && moved is { } brought)
                {
                    await watching.EmitAsync(FallbackPassedOver.Of(entry, result.Error ?? "it could not be started", tried: true)).ConfigureAwait(false);

                    var onward = AgentFallback.Next(order, at, answered: null, refused, limits, _clock.GetUtcNow());

                    if (onward.At is not { } onwardAt)
                    {
                        await SaidPassedAsync(watching, onward.PassedOver).ConfigureAwait(false);
                        break;
                    }

                    // A chat goes on there itself, as from every move: handed back from the move that brought it here. The entry
                    // began no launch, so the model the run last stood on stays the last launch's.
                    if (step.Chat)
                    {
                        totals.Add(result);
                        var going = await MovedAsync(watching, (onwardAt, onward.PassedOver), order, brought.From, brought.Why, totals.Turns, AgentFallback.ChatGoesOn).ConfigureAwait(false);

                        return (totals.Finished(step.Model) with { GoesOnBy = new AgentGoingOn([order[going], .. LaterFor(step, order, going, refused, limits, _clock.GetUtcNow())], brought) }, null);
                    }

                    at = await MovedAsync(watching, (onwardAt, onward.PassedOver), order, brought.From, brought.Why, totals.Turns, AgentFallback.NewConversation).ConfigureAwait(false);
                    continue;
                }

                // Where the step stands now: the entry its client said it moved to last inside its own run, but one
                // its provider does not serve, else the one the walk started it on - what the ending is of, and every move goes on from - and the
                // model the run ends on where no launch follows, where a launch began on it (Watching.BegunOn): an ending
                // no launch made stands on no model of the run's, and the last launch's stays.
                var from = watching.LastServed(entry);
                totals.Add(result with { LastModel = watching.BegunOn(entry, result) });

                if (client is null || broken || result.Status == AgentRunStatus.NotStarted)
                {
                    return (totals.Finished(step.Model), null);
                }

                foreach (var key in result.KeysRefused)
                {
                    refused.Add(key);
                }

                // The place to look on from is past every entry asked, one its provider does not serve among them, which is
                // never asked again.
                var where = watching.LookedPast(order, Math.Max(PlaceOf(order, watching.LastAsked(entry), at), at));

                // What moves the step, and nothing else: a decline - never one about what the prompt asks - an account
                // at its limit, a run that ended on a key the provider refused - to the next key at once where its
                // provider and client have one left unrefused, past them where none is - and a failed agent with retries
                // left on its model. Everything else is the step's own ending, however it ended.
                var decline = result.Status == AgentRunStatus.Refused && !string.Equals(result.DeclinedFor, AgentFallback.ReasoningExtraction, StringComparison.Ordinal);
                var atLimit = result.Status == AgentRunStatus.RateLimited;
                var keyRefused = result.Status == AgentRunStatus.Failed && from.Key is { Length: > 0 } ended && refused.Contains(ended);
                var keysGone = result.Status == AgentRunStatus.Failed && result.KeysRefused.Count > 0 && !order.Any(one =>
                    one.Usable
                    && string.Equals(one.Provider, entry.Provider, StringComparison.Ordinal)
                    && string.Equals(one.Client, entry.Client, StringComparison.Ordinal)
                    && (one.Key is not { Length: > 0 } key || !refused.Contains(key)));
                var agentFailed = result.Status is AgentRunStatus.Failed or AgentRunStatus.InvalidOutput or AgentRunStatus.WrongModel or AgentRunStatus.Stalled or AgentRunStatus.TimedOut
                    && !keyRefused
                    && !keysGone
                    && !result.ServiceFailed;

                if (!decline && !atLimit && !keyRefused && !keysGone && !agentFailed)
                {
                    break;
                }

                if (atLimit)
                {
                    limits.Add((result.Limit!, entry.Client));
                }

                // A failed agent is tried again on its model before the step moves past it: `retries` times - the
                // step's own, the workflow's where it says none - waiting `backoffSeconds` before the first, the
                // engine's default where neither names one, and twice as long before each later one, at most
                // fifteen minutes - on the first of the model's entries
                // from where it stands that the walk may still take, for a key refused or limited is never asked
                // again. The provider's service failing past the client's own tries is never retried, for every
                // model of the step is reached through the same service.
                if (agentFailed && RetryPlace(order, where, refused, limits, _clock.GetUtcNow()) is { } again)
                {
                    var model = (order[where].Model, order[where].Provider, order[where].Client);
                    var spent = retried.GetValueOrDefault(model);

                    var left = TriesOf(order[where]);

                    if (step.Retries is not null && left.Take())
                    {
                        retried[model] = spent + 1;

                        var wait = TimeSpan.FromSeconds(Math.Min(
                            (step.BackoffSeconds ?? Orchestration.Flow.WorkflowStep.DefaultBackoffSeconds) * Math.Pow(2, spent),
                            (double)MostBackoffSeconds));

                        // The retry is a launch of its own: the walk says it leaves the one under way first.
                        await watching.EmitAsync(new LaunchLeft()).ConfigureAwait(false);
                        await watching.EmitAsync(new WaitingToRetry(
                            $"the agent failed: {result.Error ?? "it ended failed"}",
                            left.Spent,
                            left.Allowed,
                            wait,
                            _clock.GetUtcNow() + wait)).ConfigureAwait(false);
                        totals.WentOnPast();

                        // The wait ends with the run's own stop - a record lost while it waits stops the run as it would
                        // stop the client's - with its pause: the step ends handed off as its last launch left it, and no
                        // launch is begun once the pause is asked; and with what ends a run before its launch begins.
                        switch (await WaitedAsync(wait, step.Handoff, Unbegun(step.Chat, step.Messages, step.Interrupt), pump).ConfigureAwait(false))
                        {
                            case Waited.Paused:
                                // The wait's line said the failure whole, what its stop left with it: the handoff says
                                // the failure alone, and the run's result carries the leftover.
                                return (Paused(totals, step, $"{PausedWhileItWaited}: {result.ErrorApart ?? "it ended failed"}", mask), null);
                            case Waited.Unbegun:
                                totals.Add(EndedUnbegun(step.Chat, step.Model));
                                return (totals.Finished(step.Model), null);
                        }

                        // Where the try cannot be started, the step moves on from the launch that failed.
                        moved = new AgentMove(from, RetryNotStarted);
                        at = again;
                        continue;
                    }
                }

                // A failure past its retries moves the step as a decline does: to the next model, past the model's
                // other keys, for another account of the same model is asked the same and answers the same.
                var next = AgentFallback.Next(order, where, decline ? (from.Model, AgentFallback.Decline) : agentFailed ? (from.Model, AgentFallback.Failure) : null, refused, limits, _clock.GetUtcNow());

                if (next.At is not { } nextAt)
                {
                    // None is left to move to: each entry looked at is said all the same, with why it could not take over.
                    await SaidPassedAsync(watching, next.PassedOver).ConfigureAwait(false);
                    break;
                }

                var why = decline ? $"declined ({result.DeclinedFor ?? "the request"})"
                    : atLimit ? "limit"
                    : agentFailed ? step.Retries is > 0 and var tries ? $"failed past its {tries.ToString(System.Globalization.CultureInfo.InvariantCulture)} retries" : "failed, with no retries"
                    : "key refused";

                if (step.Chat)
                {
                    // A chat's run is one launch: one begun here would answer the run's first message again, on the
                    // channel the ended one had taken lines from. The move is said, and handed back for the chat to make
                    // itself, from the conversation so far - the entry moved to, and each after it as this walk would
                    // take it.
                    var onward = await MovedAsync(watching, (nextAt, next.PassedOver), order, from, why, totals.Turns, AgentFallback.ChatGoesOn).ConfigureAwait(false);

                    return (totals.Finished(step.Model) with { GoesOnBy = new AgentGoingOn([order[onward], .. LaterFor(step, order, onward, refused, limits, _clock.GetUtcNow())], new AgentMove(from, why)) }, null);
                }

                // The launch moved to answers for itself alone: what the one moved past left is said by the move, once, and
                // carried by the walk's result whatever the next launch answers (AgentRunTotals.Add) - or where none after it can
                // start, and the ending moved past is the step's after all (AgentRunTotals.WentOnPast).
                moved = new AgentMove(from, why);
                at = await MovedAsync(watching, (nextAt, next.PassedOver), order, from, why, totals.Turns, AgentFallback.NewConversation, result.StopLeft).ConfigureAwait(false);
                totals.WentOnPast();
            }

            return (totals.Finished(step.Model), null);
        }
        catch (Exception ex)
        {
            // Only the retry's wait throws here, stopped: what the client threw was taken above.
            totals.Add(Thrown(ex, did: null, step, mask, cancellationToken));

            return (totals.Finished(step.Model), ex);
        }
    }

    /// <summary>Says each entry the fallback's rules passed over, with why: before the move past them, or where none was left to move to.</summary>
    /// <param name="watching">Where the walk's events go.</param>
    /// <param name="passedOver">The entries, in the order's.</param>
    private static async Task SaidPassedAsync(Watching watching, IReadOnlyList<(AgentRunEntry Entry, string Why)> passedOver)
    {
        foreach (var (over, passed) in passedOver)
        {
            await watching.EmitAsync(FallbackPassedOver.Of(over, passed)).ConfigureAwait(false);
        }
    }

    /// <summary>The saying of an entry the machine cannot use, passed over by the walk.</summary>
    /// <param name="entry">The entry.</param>
    private static FallbackPassedOver PassedOver(AgentRunEntry entry) => FallbackPassedOver.Of(entry, entry.WhyNot ?? "it cannot be used on this machine");

    /// <summary>
    /// Says the walk's move to <paramref name="next"/> - that it leaves the launch under way (<see cref="LaunchLeft"/>),
    /// the entries passed over to reach it, then the move itself, made as <paramref name="how"/> says - and answers where
    /// the walk stands now.
    /// </summary>
    /// <param name="watching">Where the walk's events go.</param>
    /// <param name="next">The move the fallback's rules made.</param>
    /// <param name="order">The step's whole order.</param>
    /// <param name="from">The entry the step moves from: the one that served it last.</param>
    /// <param name="why">Why it moves, as the record says it.</param>
    /// <param name="turn">The turns the step has taken.</param>
    /// <param name="how">How the move goes on: a new conversation with the step's prompt, or a chat's own going on (<see cref="AgentFallback.ChatGoesOn"/>).</param>
    /// <param name="left">
    /// What a stop of the launch the walk moves past left (<see cref="AgentRunResult.StopLeft"/>), said by the move
    /// (<see cref="FallbackStarted.Left"/>), for the launch moved to answers for itself alone; null where it left nothing,
    /// where it was said already - by an earlier move from the same launch, or by the cause of the retry that could not be
    /// started - or where the move is a chat's, handed back, whose run ends with that launch's own ending, which says it.
    /// </param>
    private static async Task<int> MovedAsync(Watching watching, (int At, IReadOnlyList<(AgentRunEntry Entry, string Why)> PassedOver) next, IReadOnlyList<AgentRunEntry> order, AgentRunEntry from, string why, int turn, string how, string? left = null)
    {
        // The move is a launch of its own: the walk says it leaves the one under way before anything of the move.
        await watching.EmitAsync(new LaunchLeft()).ConfigureAwait(false);

        await SaidPassedAsync(watching, next.PassedOver).ConfigureAwait(false);

        var to = order[next.At];

        await watching.EmitAsync(new FallbackStarted(
            from.Model,
            from.Provider,
            from.Client,
            to.Model,
            to.Provider,
            to.Client,
            why,
            how,
            turn,
            ThrewAway: false,
            CreditAsked: false,
            from.Key,
            to.Key,
            from.Effort,
            to.Effort,
            left)).ConfigureAwait(false);

        return next.At;
    }

    /// <summary>
    /// Waits <paramref name="wait"/> out on the run's own clock, ended by the run's stop - which throws, as it stops a
    /// client - by its pause, and by what ends a run before its launch begins (<see cref="Unbegun"/>): which of them
    /// ended it.
    /// </summary>
    /// <param name="wait">How long to wait.</param>
    /// <param name="handoff">The run's pause; null where none can be asked.</param>
    /// <param name="unbegun">What ends the run before its launch begins.</param>
    /// <param name="pump">The run's pump, whose stop ends the wait.</param>
    private async Task<Waited> WaitedAsync(TimeSpan wait, AgentHandoffSignal? handoff, Task unbegun, AgentEventPump pump)
    {
        using var paused = CancellationTokenSource.CreateLinkedTokenSource(pump.Stopping);
        var waited = Task.Delay(wait, _clock, paused.Token);
        var asked = handoff?.WhenAsked ?? Never;
        var first = await Task.WhenAny(waited, asked, unbegun).ConfigureAwait(false);

        if (first == waited)
        {
            await waited.ConfigureAwait(false);
            return Waited.Passed;
        }

        await paused.CancelAsync().ConfigureAwait(false);

        try
        {
            await waited.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (paused.IsCancellationRequested && !pump.Stopping.IsCancellationRequested)
        {
            // The wait the pause ended, as it was asked to.
        }

        pump.Stopping.ThrowIfCancellationRequested();
        return first == asked ? Waited.Paused : Waited.Unbegun;
    }

    /// <summary>What ended a wait before a launch.</summary>
    private enum Waited
    {
        /// <summary>The wait passed: the launch begins.</summary>
        Passed,

        /// <summary>The run's pause was asked.</summary>
        Paused,

        /// <summary>The run was ended before its launch began (<see cref="Unbegun"/>).</summary>
        Unbegun,
    }

    /// <summary>
    /// The step's ending where its pause was asked between two launches: handed off, as every paused run is, with no
    /// handoff to give and why, and everything its launches did and used.
    /// </summary>
    private static AgentRunResult Paused(AgentRunTotals totals, AgentStepRequest step, string why, ILineMask mask)
    {
        totals.Add(AgentEndings.HandedOff(null, why, mask));

        return totals.Finished(step.Model);
    }

    /// <summary>
    /// The place a failed agent is tried again at: the first entry from <paramref name="where"/> on of the same model,
    /// provider and client that the walk may still take (<see cref="AgentFallback.Taken"/>); null where none is left, and
    /// the step moves past the model.
    /// </summary>
    private static int? RetryPlace(IReadOnlyList<AgentRunEntry> order, int where, IReadOnlyCollection<string> refused, IReadOnlyList<(AgentAccountLimit Limit, string Client)> limits, DateTimeOffset now)
    {
        for (var at = where; at < order.Count && SameModel(order[at], order[where]); at++)
        {
            if (AgentFallback.Taken(order[at], refused, limits, now) is null)
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>Whether two entries are of one model on one provider and client: the entries a client's own walk moves between by key alone.</summary>
    private static bool SameModel(AgentRunEntry one, AgentRunEntry other)
        => string.Equals(one.Model, other.Model, StringComparison.Ordinal)
            && string.Equals(one.Provider, other.Provider, StringComparison.Ordinal)
            && string.Equals(one.Client, other.Client, StringComparison.Ordinal);

    /// <summary>
    /// The credential the run of <c>order[at]</c> signs in with: the entry's own key first, then the key of each entry
    /// after it of the same model, provider and client that the walk may still take - never one the run has seen refused
    /// or a remembered limit covers - each value read from its entry's own credential. Those are the keys a client moves
    /// through by itself, on a refused key and at a limit, before the model changes; the step's earlier entries are behind
    /// it. Null for an entry that signs in with the machine's login.
    /// </summary>
    private static AgentCredential? CredentialFor(IReadOnlyList<AgentRunEntry> order, int at, IReadOnlyCollection<string> refused, IReadOnlyList<(AgentAccountLimit Limit, string Client)> limits, DateTimeOffset now)
    {
        var entry = order[at];

        if (entry.Credential is not { } credential || KeyOf(entry) is not { } own)
        {
            return entry.Credential;
        }

        var keys = new List<AgentKey> { own };

        for (var next = at + 1; next < order.Count && SameModel(order[next], entry); next++)
        {
            if (AgentFallback.Taken(order[next], refused, limits, now) is null
                && KeyOf(order[next]) is { } key
                && !keys.Exists(held => string.Equals(held.Name, key.Name, StringComparison.Ordinal)))
            {
                keys.Add(key);
            }
        }

        return credential with { Keys = keys };
    }

    /// <summary>The key an entry signs in with, its value read from its own credential; null for a login, or where its credential does not hold it.</summary>
    internal static AgentKey? KeyOf(AgentRunEntry entry)
        => entry.Key is { Length: > 0 } name
            ? entry.Credential?.Keys.FirstOrDefault(key => string.Equals(key.Name, name, StringComparison.Ordinal))
            : null;

    /// <summary>
    /// The entries after <c>order[at]</c> as its client is handed them to go on with: each as the order holds it, and one
    /// the walk may no longer take - its key refused, a remembered limit covering it, a model without the prices the
    /// step's dollar budget needs - marked so, with the reason, so the client passes it over as the walk would.
    /// </summary>
    private IReadOnlyList<AgentRunEntry> LaterFor(AgentStepRequest step, IReadOnlyList<AgentRunEntry> order, int at, IReadOnlyCollection<string> refused, IReadOnlyList<(AgentAccountLimit Limit, string Client)> limits, DateTimeOffset now)
        => [.. order.Skip(at + 1).Select(entry => entry.Usable && (AgentFallback.Taken(entry, refused, limits, now) ?? Priceless(step, ByName(entry.Client), entry.Entries)) is { } why ? entry with { Usable = false, WhyNot = why } : entry)];

    /// <summary>
    /// Why a step budgeted in dollars may not start on <paramref name="entries"/> through <paramref name="client"/>: the
    /// one place the rule is applied for every client, before any client is taken - a budget is charged with the cost
    /// counted at the configuration's prices, so a model without a price of each kind its client is billed by
    /// (<see cref="IAgentClient.BilledBy"/>) could never be charged, and its cost is unknown, never zero, in the words of
    /// <see cref="AgentPrices.BudgetRefusal"/>. Null where neither the step nor its run budgets dollars, or the prices are there.
    /// </summary>
    /// <param name="step">The step, whose limits say its budget.</param>
    /// <param name="client">The client that would work the entry; null where none is registered.</param>
    /// <param name="entries">The entry's provider and model; null where it has none.</param>
    private static string? Priceless(AgentStepRequest step, IAgentClient? client, AgentEntries? entries)
        => (step.Limits.MaxBudgetUsd is not null || step.Limits.RunsDollars) && client is not null && entries is not null
            ? AgentPrices.BudgetRefusal(entries.Provider, entries.Model, client.BilledBy(entries))
            : null;

    /// <summary>
    /// Works <paramref name="run"/> on <paramref name="client"/> through the gate: a client that paces its own requests is
    /// handed the gate's lanes and enters one for each request; any other is held in the lane of its provider and first
    /// key for the whole run - a Claude Code launch, whose requests the runner cannot see one by one - its wait said as it
    /// waits and ended by the run's pause, which leaves a run that never began with no handoff to give, and by what ends
    /// a run before its launch begins (<see cref="Unbegun"/>), which begins none; the answer's
    /// tokens are charged once they are had, and an account limit the run met holds the lane until it lifts. The step's
    /// compaction is said as the launch begins the conversation (<see cref="CompactionToSay"/>), never before; the launch's
    /// isolation as the client that starts a process of the agent's is handed the run (<see cref="IsolationToSay"/>), past
    /// every wait, and by no other.
    /// </summary>
    /// <param name="client">The client.</param>
    /// <param name="run">The run, resolved.</param>
    /// <param name="events">Where the run's events go, told as the client is handed the run (<see cref="Watching.Handed"/>).</param>
    /// <param name="pump">The run's pump, whose stop the run is held to.</param>
    /// <param name="start">What a launch says as it begins: the step's compaction and the launch's isolation.</param>
    private async Task<AgentRunResult> InLaneAsync(IAgentClient client, AgentRun run, Watching events, AgentEventPump pump, LaunchStart start)
    {
        // A run the person ended before its client was given it - a chat left, a one shot's turn interrupted - begins no
        // launch, here or after the gate's wait.
        var unbegun = Unbegun(run.Chat, run.Messages, run.Interrupt);

        if (unbegun.IsCompleted)
        {
            return EndedUnbegun(run.Chat, run.Model);
        }

        if (_gates is null)
        {
            return await LaunchedAsync(run).ConfigureAwait(false);
        }

        if (client.Capabilities.PacesRequests)
        {
            return await LaunchedAsync(run with { Gates = _gates }).ConfigureAwait(false);
        }

        if (run.Provider is not { Length: > 0 } provider)
        {
            return await LaunchedAsync(run).ConfigureAwait(false);
        }

        var key = run.Credential?.Auth == AgentAuth.Login ? null : run.Credential?.Keys.FirstOrDefault();
        var lane = _gates.LaneOf(provider, client.Name, run.Entries?.Client, key);
        ClientGate.ClientSlot slot;

        // A cool-down past the client's longest wait that holds this model - its own rate limit, or the key's whole - is
        // that limit met, as the loop reads one: the launch is not begun, and the walk passes the entry over as one at its
        // limit, to an entry the cool-down does not hold. The lane keeps the cool-down for every later step of the run.
        var longest = Loop.ToolLoopTerms.LongestWaitOf(run.Entries?.Client);

        if (lane.CoolDownOf(run.Model) is { } cooling && cooling.Left > longest)
        {
            return AgentEndings.AtLimit(
                "the gate",
                new AgentAccountLimit(BalanceSpent: false, _clock.GetUtcNow() + cooling.Left, key?.Name, cooling.Model),
                $"its lane is held by a 429's cool-down for {cooling.Left}, past the longest wait of {longest}",
                run.Mask);
        }

        // Whether the launch was told to wait: whoever listens is told as it waits no more, however the wait ended.
        var held = false;

        try
        {
            using var paused = CancellationTokenSource.CreateLinkedTokenSource(pump.Stopping);
            var entering = lane.EnterAsync(
                0,
                run.Model,
                (wait, why) =>
                {
                    held = true;
                    run.WaitsFor?.Invoke(why);

                    return events.EmitAsync(wait is { } time ? new WaitingToRetry($"the run waits for {why}", 1, 1, time, _clock.GetUtcNow() + time) : new Notice($"the launch waits for {why}"));
                },
                paused.Token);

            // The run's pause ends the wait - a run that never began has nothing to hand off, and says why - and so does
            // what ends a run before its launch begins.
            if (await Task.WhenAny(entering, run.Handoff.WhenAsked, unbegun).ConfigureAwait(false) is var first && first != entering)
            {
                await paused.CancelAsync().ConfigureAwait(false);

                try
                {
                    (await entering.ConfigureAwait(false)).Dispose();
                }
                catch (OperationCanceledException) when (paused.IsCancellationRequested && !pump.Stopping.IsCancellationRequested)
                {
                    // The wait the pause ended, as it was asked to.
                }

                return first == unbegun ? EndedUnbegun(run.Chat, run.Model) : AgentEndings.HandedOff(null, PausedAtTheGate, run.Mask);
            }

            slot = await entering.ConfigureAwait(false);
        }
        finally
        {
            if (held)
            {
                run.WaitsFor?.Invoke(null);
            }
        }

        AgentRunResult result;

        using (slot)
        {
            result = await LaunchedAsync(run).ConfigureAwait(false);
        }

        slot.Answered(result.Usage?.Total.OutputTokens ?? 0);

        // An account at its limit holds the waiters it covers until the provider says the limit lifts - the lane's every
        // request for the key's whole, its requests of the model for a model's limit: the cool-down is set from what it
        // said, never shortened by a sooner one.
        if (result.Status == AgentRunStatus.RateLimited && result.Limit is { Lifts: { } lifts } limit && lifts > _clock.GetUtcNow())
        {
            lane.RateLimited(lifts - _clock.GetUtcNow(), limit.Model);
        }

        return result;

        // The client given the run, the step's compaction said as the launch begins the conversation, never before. A chat's
        // interrupt raised before then cut nothing - no turn of it was under way - and is spent: the launch is handed none,
        // so it never cuts the turn the launch begins.
        async Task<AgentRunResult> LaunchedAsync(AgentRun given)
        {
            given = given.Chat && given.Interrupt is { Asked.IsCompleted: true } ? given with { Interrupt = null } : given;
            var starts = await start.Isolation.StartingAsync(client, events).ConfigureAwait(false);

            // Only an attempt that starts a process of the agent's is handed the isolation it runs under, and tells when that
            // process runs: one it started ran under the launch's isolation however the attempt then ended - a launch Claude
            // Code was not the host of, a throw, among the ways - and one it never started ran under none.
            given = starts ? given with { ProcessStarted = start.Isolation.Ran } : given with { Isolation = null };
            var launch = start.Compaction.Launching(given, events);

            // The one place a launch begins: the client is handed the run.
            events.Handed(given);
            var ended = await client.RunAsync(given, launch, pump.Stopping).ConfigureAwait(false);

            await launch.EndedAsync(ended).ConfigureAwait(false);

            return ended;
        }
    }

    /// <summary>A wait's end that never comes.</summary>
    private static readonly Task Never = new TaskCompletionSource().Task;

    /// <summary>
    /// What ends a run before its launch begins - before its client is given it, and every wait before that, the gate's
    /// and a retry's - besides its pause: a chat's messages ending, the person left; and the person's interrupt of a run
    /// that is no chat's, a one shot's turn cut before it began. A chat's own interrupt there cuts nothing - no turn of it
    /// is under way - and ends no wait.
    /// </summary>
    /// <param name="chat">Whether the run is a chat's.</param>
    /// <param name="messages">The chat's messages.</param>
    /// <param name="interrupt">The run's interrupt, where it was given one.</param>
    private static Task Unbegun(bool chat, AgentMessages? messages, AgentTurnInterrupt? interrupt)
        => (chat ? messages?.Ended : interrupt?.Asked) ?? Never;

    /// <summary>A run <see cref="Unbegun"/> ended before a client was given it: no launch, nothing answered.</summary>
    /// <param name="chat">Whether the run is a chat's.</param>
    /// <param name="model">The model it would have run on.</param>
    private static AgentRunResult EndedUnbegun(bool chat, string? model)
        => new(AgentRunStatus.Cancelled, Model: model, Error: chat ? LeftBeforeItBegan : CutBeforeItBegan) { MessagesAnswered = chat ? 0 : null };

    /// <summary>
    /// The result a client answered, or - where it does not hold together, no ending the engine could read - the run
    /// failed, saying why, keeping what a failed run keeps of what the client reported: what it did and used, the
    /// children it could not end, the session files it removed, the keys refused. Where what it keeps is itself what is
    /// wrong, it fails bare.
    /// </summary>
    private static AgentRunResult Holding(IAgentClient client, AgentRunResult result, AgentStepRequest step, ILineMask mask)
    {
        if (result.Problem() is not { } wrong)
        {
            return result;
        }

        var error = mask.Redact($"Client '{client.Name}' answered a result that does not hold together: {wrong}.");
        var failed = result.FailedFor(error);

        return failed.Problem() is null ? failed : new AgentRunResult(AgentRunStatus.Failed, Model: step.Model) { StopLeft = result.StopLeft }.FailedFor(error);
    }

    /// <summary>What an entry of an order is, and no other of it: its model, provider, client and key.</summary>
    private static (string Model, string? Provider, string? Client, string Key) Identity(AgentRunEntry entry)
        => (entry.Model, entry.Provider, entry.Client, entry.Key ?? string.Empty);

    /// <summary>The place of <paramref name="entry"/> in <paramref name="order"/>, matched by what it is - model, provider, client, key - and <paramref name="or"/> where none matches.</summary>
    private static int PlaceOf(IReadOnlyList<AgentRunEntry> order, AgentRunEntry entry, int or)
    {
        for (var at = 0; at < order.Count; at++)
        {
            if (Identity(order[at]) == Identity(entry))
            {
                return at;
            }
        }

        return or;
    }

    /// <summary>
    /// Records what the entry's run spent, however it ended - one that raised or was stopped among them
    /// (<see cref="SpentAsItRaisedAsync"/>) - by each key's name and never its value, for the next step's choice of one: each
    /// part of the run - a model on the key its requests were signed with, the parts a client moves through by itself
    /// after a refused or limited key among them - booked to its own key, at what the client reported the part cost
    /// where it reports one (a Claude Code launch's own number), else what the engine counted at the configuration's
    /// prices; a part signed with no key, or whose cost is known by neither, books nothing, for a cost no price was there
    /// for is unknown and never zero. The record is for balancing alone: one that cannot be written - its section held
    /// past its wait, the disk full - is said as a notice, and never ends the step; and what its upkeep after a line
    /// written could not drop is said as a notice of its own, the line kept.
    /// </summary>
    /// <param name="step">The step, whose sink the run records through; null where nothing is counted.</param>
    /// <param name="entry">The entry the walk started the run on, whose provider every part of the run reaches.</param>
    /// <param name="result">How the run ended, with what each part used and what that cost.</param>
    /// <param name="pump">The run's pump, through which a record that could not be written is said, however the run stopped.</param>
    private static async Task SpentAsync(AgentStepRequest step, AgentRunEntry entry, AgentRunResult result, AgentEventPump pump)
    {
        if (step.Spend is not { } sink || result.Usage is not { } usage)
        {
            return;
        }

        foreach (var part in usage.PerModel)
        {
            if (part.Key is not { Length: > 0 } key || part.Cost?.Usd is not { } cost)
            {
                continue;
            }

            string? upkeep;

            try
            {
                upkeep = sink.Record(entry.Provider, key, part.Model, cost);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
            {
                await pump.PostOwnAsync(new Notice($"What {key} spent on '{part.Model}' could not be recorded for the balancing of keys: {ReportText.Sentence(ex.Message)}")).ConfigureAwait(false);
                continue;
            }

            if (upkeep is not null)
            {
                await pump.PostOwnAsync(new Notice($"What {key} spent on '{part.Model}' was recorded for the balancing of keys; what the record no longer reads could not be dropped, and the next entry tries again: {upkeep}")).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Tells the step's sink a key its provider refused, by name: where it could not be recorded the run goes on as it
    /// would have, the reason kept in <paramref name="unrecorded"/> to be said (<see cref="SaidUnrecordedAsync"/>).
    /// </summary>
    private static void TellRefused(AgentStepRequest step, string key, List<string> unrecorded)
    {
        try
        {
            step.RefusedKeys?.Refused(key);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            unrecorded.Add($"That the provider refused {key} could not be recorded, so the run's later steps ask it again: {ReportText.Sentence(ex.Message)}");
        }
    }

    /// <summary>Says each refused key that could not be recorded, once.</summary>
    private static async Task SaidUnrecordedAsync(List<string> unrecorded, AgentEventPump pump)
    {
        foreach (var said in unrecorded)
        {
            await pump.PostOwnAsync(new Notice(said)).ConfigureAwait(false);
        }

        unrecorded.Clear();
    }

    /// <summary>
    /// Records what a launch that raised had spent until then, as its client told it (<see cref="AgentRun.Raised"/>), by the
    /// rule of every other launch (<see cref="SpentAsync"/>) - a stop or a refusal gives a key none of it back - and answers
    /// what the run raises: <paramref name="raised"/> as it came; with what the recording met beside it
    /// (<see cref="KnownCauses.BesideFailure"/>) only where that is no failure of the record's own, a place no look can tell
    /// or a defect, which is never dropped and never takes the place of what ended the launch.
    /// </summary>
    /// <param name="raised">What the launch raised.</param>
    /// <param name="step">The step, whose sink the run records through.</param>
    /// <param name="entry">The entry the walk started the launch on.</param>
    /// <param name="did">What the client said the launch did and used; null where it said nothing, and nothing is recorded.</param>
    /// <param name="pump">The run's pump, through which a record that could not be written is said.</param>
    private static async Task<Exception> SpentAsItRaisedAsync(Exception raised, AgentStepRequest step, AgentRunEntry entry, AgentRunResult? did, AgentEventPump pump)
    {
        if (did is null)
        {
            return raised;
        }

        try
        {
            await SpentAsync(step, entry, did, pump).ConfigureAwait(false);
        }
        catch (Exception met)
        {
            return KnownCauses.BesideFailure(raised, met);
        }

        return raised;
    }

    /// <summary>
    /// Why a chat's run may not be worked by <paramref name="client"/>: a chat's run is one launch held open between the
    /// person's messages, settling them in order and counting what it answered (<see cref="AgentRunResult.MessagesAnswered"/>),
    /// which only a client that renders its conversations holds - one that stores them takes each message as a run of its
    /// own. Null for every other run, and where the client holds one open.
    /// </summary>
    /// <param name="step">The step, which says whether it is a chat's.</param>
    /// <param name="client">The client that would work it.</param>
    private static string? NotForAChat(AgentStepRequest step, IAgentClient client)
        => step.Chat && client.Capabilities.GoesOnWith != AgentConversationHandling.Rendered
            ? $"a chat's run is one launch held open between the person's messages, and the client '{client.Name}' holds none open: it takes each message as a run of its own"
            : null;

    /// <summary>The client named, or null where none is registered under the name.</summary>
    /// <param name="client">The client's key under <c>agentClients</c>.</param>
    private IAgentClient? ByName(string client)
        => _clients.FirstOrDefault(one => string.Equals(one.Name, client, StringComparison.Ordinal));

    /// <summary>
    /// The entry the step last stood on, watched from the events of the client that served it: a client moves inside its
    /// own provider and client by itself and says so (<see cref="FallbackStarted"/>), and says where the entry it moved to is
    /// not served (<see cref="FallbackPassedOver.Unserved"/>), which leaves the step on the one it moved from; the walk goes on
    /// past the last the client asked (<see cref="LastAsked"/>), never asking an entry again.
    /// </summary>
    private sealed class Watching(AgentEventPump pump) : IAgentEventSink
    {
        private readonly AgentEventPump _pump = pump ?? throw new ArgumentNullException(nameof(pump));

        private AgentRunEntry? _last;

        /// <summary>The entry the client's last own move left, null for the one the walk started it on.</summary>
        private AgentRunEntry? _left;

        /// <summary>The entry the client's last own move went to, served or not; null where it made none.</summary>
        private AgentRunEntry? _asked;

        /// <summary>Each entry the client passed over since its last own move (<see cref="Identity"/>), whatever order it walks: none after it was asked.</summary>
        private readonly HashSet<(string Model, string? Provider, string? Client, string Key)> _passed = [];

        /// <summary>Whether the client of the entry the walk stands on was handed the run (<see cref="Handed"/>).</summary>
        private bool _handed;

        /// <summary>
        /// The walk stands on another entry: what the last run said, and whether its client was handed the run, are the last
        /// entry's.
        /// </summary>
        public void Began()
        {
            _last = _left = _asked = null;
            _passed.Clear();
            _handed = false;
        }

        /// <summary>The run the client of the entry the walk stands on was handed; null before it was handed one.</summary>
        private AgentRun? _run;

        /// <summary>How full the conversation of the run is.</summary>
        private readonly AgentContextFill _fill = new();

        /// <summary>
        /// What a launch of the step's on <paramref name="client"/> is measured by, where its agent is asked for a handoff before
        /// its conversation is full; null where it never is. One for the whole run, so a conversation another launch goes on
        /// with keeps its measure.
        /// </summary>
        /// <param name="step">The step.</param>
        /// <param name="client">The launch's client.</param>
        public AgentContextFill? FillFor(AgentStepRequest step, IAgentClient client)
        {
            (_fill.KeptBack, _fill.AnswerRoom) = (client.Capabilities.ContextKeptBack, 0);
            return step.HandsOffFull ? _fill : null;
        }

        /// <summary>Numbers the iterations of the run's launches, on from one to the next.</summary>
        private readonly AgentAttemptReader _reader = new(AgentAttemptReading.None, anew: false);

        /// <summary>The messages of the run's launches that kept where the work stands, and the answers to those calls: all <see cref="StandingSoFar"/> is read of.</summary>
        private readonly List<AgentAttemptItem> _keeping = [];
        private readonly Dictionary<string, ToolCallFinished?> _kept = new(StringComparer.Ordinal);

        /// <summary>Where the work stands, as the agents of the run's launches so far kept it last; null where none did.</summary>
        public string? StandingSoFar
            => AgentStanding.BeforeALaunch(new AgentAttemptItems(
                string.Empty,
                _keeping,
                _kept.Values.OfType<ToolCallFinished>().ToDictionary(answer => answer.Id, StringComparer.Ordinal)));

        /// <summary>Keeps what the event says of where the work stands.</summary>
        /// <param name="event">The run's next event.</param>
        private void Stands(AgentEvent @event)
        {
            var read = _reader.Read(@event);

            if (read.Item is { Agent: { } said } item && said.Calls.Where(AgentStanding.Keeps).ToList() is [_, ..] calls)
            {
                _keeping.Add(item);
                calls.ForEach(call => _kept[call.Id] = null);
            }
            else if (read.Answer is { } answer && _kept.ContainsKey(answer.Id))
            {
                _kept[answer.Id] = answer;
            }
        }

        /// <summary>The client is handed the run: a launch begins.</summary>
        /// <param name="run">The run.</param>
        public void Handed(AgentRun run)
        {
            _handed = true;
            _run = run;
        }

        /// <summary>What the context of the model that serves now holds, as the configuration says: the entry the client said it moved to last, else the one it was handed; null where neither says.</summary>
        private long? ContextNow()
            => (_last is { } moved
                ? _run?.Fallback.FirstOrDefault(entry => (entry.Model, entry.Provider, entry.Client) == (moved.Model, moved.Provider, moved.Client))?.Entries
                : _run?.Entries)?.Model.ContextTokens;

        /// <summary>
        /// The entry the step last stood on: the last the client said it moved to, but one its provider does not serve, else
        /// <paramref name="started"/>.
        /// </summary>
        /// <param name="started">The entry the walk started this client on.</param>
        public AgentRunEntry LastServed(AgentRunEntry started) => _last ?? started;

        /// <summary>The last entry the client asked, served or not: the last it said it moved to, else <paramref name="started"/>.</summary>
        /// <param name="started">The entry the walk started this client on.</param>
        public AgentRunEntry LastAsked(AgentRunEntry started) => _asked ?? started;

        /// <summary>
        /// The place the walk looks on from: the furthest of <paramref name="asked"/>, the last entry the client asked, and
        /// those it passed over with none after them to ask - each held, refused, limited or not to be used as the client met it.
        /// The client's own order holds the keys its model may take before those it may not, so the entries are found where the
        /// step's order holds them, never by the order they were said in.
        /// </summary>
        /// <param name="order">The step's order.</param>
        /// <param name="asked">The place of the last entry asked.</param>
        public int LookedPast(IReadOnlyList<AgentRunEntry> order, int asked)
        {
            var furthest = order.Count - 1;

            while (furthest > asked && !_passed.Contains(Identity(order[furthest])))
            {
                furthest--;
            }

            return furthest;
        }

        /// <summary>
        /// The model the launch begun on <paramref name="started"/> stood on as it ended (<see cref="LastServed"/>), where one
        /// began - its client handed the run (<see cref="Handed"/>), and no answer that it could not start; null where none
        /// did: the run's pause at the gate, a run ended before it began, a cool-down past the client's longest wait, a stop
        /// while it waited in the lane, a failure before it. The one owner of whether a launch began, which the run's totals
        /// read (<see cref="AgentRunResult.LastModel"/>, <see cref="AgentRunTotals.Launched"/>).
        /// </summary>
        /// <param name="started">The entry the walk started this client on.</param>
        /// <param name="ended">How the run on it ended, where it answered.</param>
        public string? BegunOn(AgentRunEntry started, AgentRunResult? ended)
            => BegunOn(started.Model, ended);

        /// <summary>
        /// The model the launch begun on <paramref name="model"/> stood on as it ended: the last the client said it moved to
        /// that its provider serves, else <paramref name="model"/>, where one began (<see cref="BegunOn(AgentRunEntry, AgentRunResult?)"/>), null
        /// where none did - for a step worked by its one client, with no order to walk.
        /// </summary>
        /// <param name="model">The model the launch was begun on.</param>
        /// <param name="ended">How the run on it ended, where it answered.</param>
        public string? BegunOn(string? model, AgentRunResult? ended)
            => _handed && ended is not { Status: AgentRunStatus.NotStarted } ? _last?.Model ?? model : null;

        public async ValueTask EmitAsync(AgentEvent @event)
        {
            if (@event is FallbackStarted moved)
            {
                _passed.Clear();
                _left = _last;
                _last = _asked = new AgentRunEntry(moved.ToModel, moved.ToProvider, moved.ToClient, moved.ToKey, moved.ToEffort, Usable: true);
            }
            else if (@event is FallbackPassedOver { Unserved: true })
            {
                _last = _left;
            }
            else if (@event is FallbackPassedOver { Tried: false } passed)
            {
                _passed.Add((passed.Model, passed.Provider, passed.Client, passed.Key ?? string.Empty));
            }

            Stands(@event);
            await _pump.EmitAsync(@event).ConfigureAwait(false);

            if (_fill.Read(@event, ContextNow()) is { } fill)
            {
                await _pump.EmitAsync(fill).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Why a policy resolving the agent's paths from <paramref name="resolvedFrom"/> is not the agent's, which starts in
    /// <paramref name="startsIn"/>: the two are other directories - compared as each directory that looks up a name of the
    /// one the agent starts in, and that one itself, finds it, exactly where one cannot say (<see cref="PathCase.Permitting"/>) - or one is no directory the two could be
    /// compared by (blank, or holding a character no path does); null where they are the same.
    /// </summary>
    /// <param name="resolvedFrom">The directory the step's policy resolves the agent's paths from.</param>
    /// <param name="startsIn">The directory the agent starts in.</param>
    private string? Elsewhere(string resolvedFrom, string startsIn)
    {
        try
        {
            return PathContainment.AreSame(resolvedFrom, startsIn, PathCase.Permitting(_fileSystem, startsIn))
                ? null
                : $"The step's policy resolves the agent's paths from '{resolvedFrom}', but the agent starts in '{startsIn}'.";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return $"The step's policy resolves the agent's paths from '{resolvedFrom}', and the agent starts in '{startsIn}': the two cannot be compared ({ex.Message}).";
        }
    }

    /// <summary>The step's own directory, as the one owner of the paths spells it.</summary>
    /// <param name="run">The run, whose step's records are kept there.</param>
    private static string StepDirectoryOf(AgentRun run)
        => run.StepDirectory;

    /// <summary>The client the step names, or the one there is where it names none; null where there is none.</summary>
    /// <param name="step">The step.</param>
    private IAgentClient? Client(AgentStepRequest step)
        => step.Client is { } named
            ? _clients.FirstOrDefault(client => string.Equals(client.Name, named, StringComparison.Ordinal))
            : _clients.Count == 1 ? _clients[0] : null;

    /// <summary>Writes the run's own record beside its stream, in one step, so that one there is one written whole - and, where its answer left notes, the notes before it (<see cref="OrchestratorLayout.StepNotesFileName"/>), so a result that holds notes is never read without them beside it - and the first user message as sent, masked (<see cref="OrchestratorLayout.StepUserFileName"/>), holding the parts the attempt was given.</summary>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="result">How the run ended.</param>
    /// <exception cref="InvalidOperationException">The result does not hold together, which none the runner makes does.</exception>
    private void Ended(string directory, AgentRunResult result)
    {
        if (result.Problem() is { } problem)
        {
            throw new InvalidOperationException($"Refusing to write a result that does not read back: {problem}.");
        }

        if (result.Notes is { } notes)
        {
            _fileSystem.WriteAllTextAtomic(Path.Combine(directory, OrchestratorLayout.StepNotesFileName), notes, CancellationToken.None);
        }

        JsonStateFile.Write(_fileSystem, Path.Combine(directory, ResultFileName), result, CancellationToken.None);
    }

    /// <summary>
    /// Writes the first user message as it is sent, masked, before the client is taken - the parts the launch was given,
    /// held by the one owner of their order, or the compaction record whole where the run begins a compacted conversation
    /// - and tells the step what of the codebase graph it holds (<see cref="AgentStepRequest.CodebaseGiven"/>): whether
    /// the launch's conversation is handed is decided entry by entry, so what each launch was given is known here alone.
    /// </summary>
    /// <param name="step">The step, told what the launch was given.</param>
    /// <param name="run">The run the client is about to work.</param>
    /// <param name="newConversation">Whether the conversation the run begins is a new one.</param>
    /// <param name="cancellationToken">Stops the making of the continuation the message sends.</param>
    private async Task WroteUserMdAsync(AgentStepRequest step, AgentRun run, bool newConversation, CancellationToken cancellationToken)
    {
        var first = run.Compaction is { Length: > 0 } compacted
            ? compacted
            : await AgentPromptParts.FirstMessageAsync(run, newConversation, cancellationToken).ConfigureAwait(false);

        _fileSystem.WriteAllTextAtomic(
            Path.Combine(StepDirectoryOf(run), OrchestratorLayout.StepUserFileName),
            run.Mask.Redact(first),
            CancellationToken.None);

        step.CodebaseGiven?.Invoke(AgentPromptParts.CodebaseOf(run, newConversation));
    }

    /// <summary>
    /// The continuation a run of the step carries: the record of a compaction carried before a task of its own
    /// (<see cref="AgentCompacted.BeforeItsTask"/>) in place of the request's, else the request's own - handed unread
    /// (<see cref="AgentContinuationText"/>), for the one gate of a first message (<see cref="AgentPromptParts.ContinuationSent"/>)
    /// reads it only where the run begins a conversation (<see cref="AgentPromptParts.NewConversation"/>): so a continuation
    /// made as it is read is made only by a run that sends it - before the run begins where its first launch does.
    /// </summary>
    /// <param name="step">The step.</param>
    private static AgentContinuationText? ContinuationOf(AgentStepRequest step)
        => step.Compaction is { BeforeItsTask: true } carried ? AgentContinuationText.Of(carried.Record) : step.Continuation;

    /// <summary>The step's run, as the client takes it: the prompt filled, the places as they are, the directory its own.</summary>
    /// <param name="step">The step.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="mask">What masks the secrets its lines may carry.</param>
    /// <param name="messages">Where the engine tells the agent what it has to.</param>
    private AgentRun Resolved(AgentStepRequest step, string directory, ILineMask mask, AgentMessages messages)
        => new(
            step.SystemPrompt,
            step.Prompt,
            step.Workspace,
            step.Output,
            step.Conversation,
            step.Limits,
            step.Provider,
            step.Model,
            step.Effort,
            [],
            [],
            step.Skills,
            mask,
            directory,
            step.Handoff ?? new AgentHandoffSignal(Bound(step)),
            messages,
            step.RunContext,
            step.PlanUpdates,
            ContinuationOf(step),
            step.Compaction is { BeforeItsTask: false } whole ? whole.Record : null)
        {
            OwnFrom = step.OwnFrom,
            Ground = step.Ground,
            Graph = step.Graph,
            Legs = step.Legs,
            Issues = step.Issues,
            Slices = step.Slices,
            KeptIssues = step.KeptIssues,
            Notes = step.Notes,
            KeepsStanding = step.KeepsStanding,
            NotesBefore = step.NotesBefore,
            Calls = step.Calls,
            Codebase = step.Codebase,
            Map = step.Map,
            CodebaseChanges = step.CodebaseChanges,
            Isolation = step.Isolation?.ForClaudeCode,
            RanAHook = step.Isolation?.RanAHook,
            Credential = step.Credential,
            Program = step.Program,
            ProgramVersion = step.ProgramVersion,
            SessionId = step.SessionId,
            Withheld = step.Withheld,
            Child = step.Child,
            WebSearch = step.WebSearch,
            SessionsDirectory = step.SessionsDirectory ?? Layout(step).AgentPlaceAt(_fileSystem, step.Agent).SessionsDirectory,
            Entries = step.Entries,
            Chat = step.Chat,
            Interrupt = step.Interrupt,
            WaitsFor = step.WaitsFor,
        };

    /// <summary>
    /// The run of one entry of the step's order, as its client takes it: the entry's model, provider, effort and
    /// entries, the credential it signs in with - its own key first, then its model's next keys - the entries after it
    /// for the client's own walk, and the stored conversation the step goes on with, handed only where this entry is the
    /// conversation's own client and provider and the client stores conversations - a move to another entry is never a
    /// conversation gone on with.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="mask">What masks the secrets its lines may carry.</param>
    /// <param name="messages">Where the engine tells the agent what it has to.</param>
    /// <param name="entry">The entry that serves.</param>
    /// <param name="credential">The credential the run signs in with (<see cref="CredentialFor"/>); null for the machine's login.</param>
    /// <param name="later">The entries after it, of every client, as each may go on with.</param>
    /// <param name="conversation">The stored conversation the step's answer goes on with, where its attempt has one.</param>
    /// <param name="storesConversations">Whether the entry's client is one the engine hands a stored conversation to.</param>
    /// <param name="session">The id the session this launch begins is given, where it is the step's first; null where the client makes its own.</param>
    private AgentRun Resolved(AgentStepRequest step, string directory, ILineMask mask, AgentMessages messages, AgentRunEntry entry, AgentCredential? credential, IReadOnlyList<AgentRunEntry> later, AgentSessionRef? conversation, bool storesConversations, string? session)
        => new(
            step.SystemPrompt,
            step.Prompt,
            step.Workspace,
            step.Output,
            HandedTo(conversation, entry, storesConversations),
            step.Limits,
            entry.Provider,
            entry.Model,
            entry.Effort,
            later,
            [],
            step.Skills,
            mask,
            directory,
            step.Handoff ?? new AgentHandoffSignal(Bound(step)),
            messages,
            step.RunContext,
            step.PlanUpdates,
            ContinuationOf(step),
            step.Compaction is { BeforeItsTask: false } whole ? whole.Record : null)
        {
            OwnFrom = step.OwnFrom,
            Ground = step.Ground,
            Isolation = step.Isolation?.ForClaudeCode,
            RanAHook = step.Isolation?.RanAHook,
            Credential = credential,
            Program = step.Program,
            ProgramVersion = step.ProgramVersion,
            SessionId = session,
            Withheld = step.Withheld,
            Graph = step.Graph,
            Legs = step.Legs,
            Issues = step.Issues,
            Slices = step.Slices,
            KeptIssues = step.KeptIssues,
            Notes = step.Notes,
            KeepsStanding = step.KeepsStanding,
            NotesBefore = step.NotesBefore,
            Calls = step.Calls,
            Codebase = step.Codebase,
            Map = step.Map,
            CodebaseChanges = step.CodebaseChanges,
            Child = step.Child,
            WebSearch = step.WebSearch,
            SessionsDirectory = step.SessionsDirectory ?? Layout(step).AgentPlaceAt(_fileSystem, step.Agent).SessionsDirectory,
            Entries = entry.Entries,
            Chat = step.Chat,
            Interrupt = step.Interrupt,
            WaitsFor = step.WaitsFor,
        };

    /// <summary>
    /// The stored conversation <paramref name="entry"/>'s launch goes on with: the step's, only where the entry is the
    /// conversation's own client and provider and the client stores conversations - a move to another entry is never a
    /// conversation gone on with.
    /// </summary>
    /// <param name="conversation">The stored conversation the step's answer goes on with, where its attempt has one.</param>
    /// <param name="entry">The entry that serves.</param>
    /// <param name="storesConversations">Whether the entry's client is one the engine hands a stored conversation to.</param>
    private static AgentSessionRef? HandedTo(AgentSessionRef? conversation, AgentRunEntry entry, bool storesConversations)
        => conversation is { } handed
            && storesConversations
            && string.Equals(entry.Client, handed.Client, StringComparison.Ordinal)
            && string.Equals(entry.Provider ?? string.Empty, handed.Provider ?? string.Empty, StringComparison.Ordinal)
            ? handed
            : null;

    /// <summary>
    /// The run's first launch, decided once before the run begins (<see cref="FirstLaunchOf"/>), in one of three shapes and
    /// no other: the run ends never begun (<see cref="FirstLaunch.Ended"/>); the one client a step with no order names begins it
    /// (<see cref="FirstLaunch.Named"/>); or the step's order is walked from the entry the first launch was decided on
    /// (<see cref="FirstLaunch.Walk"/>) - each with the continuation that launch sends.
    /// </summary>
    /// <param name="Sent">
    /// The continuation the first launch sends, made before the run begins; null where it sends none, where the run ends
    /// before any launch, and where the walk's first entry cannot start - a later launch that sends it makes it, as its first
    /// message is written.
    /// </param>
    /// <remarks>Its shapes are its own nested records alone, and every reader takes it by <see cref="Match{T}"/>, which answers each.</remarks>
    private abstract record FirstLaunch(AgentContinuationText? Sent)
    {
        /// <summary>What the run's first launch comes to, by its shape.</summary>
        /// <typeparam name="T">What each shape comes to.</typeparam>
        /// <param name="ended">The run ends never begun.</param>
        /// <param name="named">The one client the step names begins it.</param>
        /// <param name="walk">The step's order is walked.</param>
        public abstract T Match<T>(Func<Ended, T> ended, Func<Named, T> named, Func<Walk, T> walk);

        /// <summary>A run no launch of which begins: never begun, ending as its result says.</summary>
        /// <param name="Result">How it ends.</param>
        public sealed record Ended(AgentRunResult Result) : FirstLaunch(Sent: null)
        {
            /// <inheritdoc/>
            public override T Match<T>(Func<Ended, T> ended, Func<Named, T> named, Func<Walk, T> walk) => ended(this);
        }

        /// <summary>The one client a step with no order names, its launch let begin.</summary>
        /// <param name="Client">The client.</param>
        /// <param name="Sent">The continuation its launch sends; null where it sends none.</param>
        public sealed record Named(IAgentClient Client, AgentContinuationText? Sent) : FirstLaunch(Sent)
        {
            /// <inheritdoc/>
            public override T Match<T>(Func<Ended, T> ended, Func<Named, T> named, Func<Walk, T> walk) => named(this);
        }

        /// <summary>The step's order, walked from the entry the first launch was decided on.</summary>
        /// <param name="Order">The step's whole order.</param>
        /// <param name="Start">The entry the walk begins at: the order's first usable one, each before it passed over.</param>
        /// <param name="Sent">The continuation that entry's launch sends; null where it sends none, or cannot start.</param>
        public sealed record Walk(IReadOnlyList<AgentRunEntry> Order, int Start, AgentContinuationText? Sent) : FirstLaunch(Sent)
        {
            /// <inheritdoc/>
            public override T Match<T>(Func<Ended, T> ended, Func<Named, T> named, Func<Walk, T> walk) => walk(this);
        }
    }

    /// <summary>
    /// The one owner of the run's first launch: whether it begins, on what, and what continuation it sends - asked once,
    /// before the run begins, by the run (<see cref="RunAsync"/>), which makes that continuation there, and taken by the walk
    /// and the one client's run from there. The run's own refusals of any launch first (<see cref="RunRefused"/>); then, of a
    /// step with an order, its first model - the slot holding none of its keys refuses the run, for no entry of the step's own
    /// model could serve it - and the first usable entry, held to the gate the walk holds every entry to
    /// (<see cref="EntryRefuses"/>): where the gate lets it launch, its run resolved as the walk resolves it, the conversation
    /// handed only to its own client and provider (<see cref="HandedTo"/>); else the one client the step names, held to the
    /// same gate. A continuation is made for no launch that never begins.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="mask">What masks the secrets its lines may carry.</param>
    private FirstLaunch FirstLaunchOf(AgentStepRequest step, string directory, ILineMask mask)
    {
        if (RunRefused(step) is { } refused)
        {
            return new FirstLaunch.Ended(refused);
        }

        if (step.Order is { Count: > 0 } order)
        {
            var first = order.Where(entry => string.Equals(entry.Model, order[0].Model, StringComparison.Ordinal)).ToList();

            // A model whose key was refused earlier in the run is passed by, as the step it was refused did, while a later
            // entry can serve; one the slot holds no key of refuses the run.
            if (first.All(entry => !entry.Usable) && !(first.Any(entry => entry.KeyRefused) && order.Any(entry => entry.Usable)))
            {
                var keys = first.All(entry => entry.Key is not null);

                return new FirstLaunch.Ended(
                    AgentEndings.NotStarted(
                        order[0].Client,
                        keys ? AgentNotStartedBecause.KeyMissing : AgentNotStartedBecause.ConfigurationWrong,
                        keys
                            ? $"none of the keys of the step's first model can be used ({string.Join(", ", first.Select(entry => entry.Key))}): {string.Join("; ", first.Select(entry => entry.WhyNot ?? "it cannot be used on this machine").Distinct(StringComparer.Ordinal))}"
                                + (first.Any(entry => entry.KeyRefused) ? $", and no later model of it can serve; put a key its provider takes in {Repository.HarnessLayout.WorkflowsEnvSlotRelative}/ and resume the run, which asks each key again" : string.Empty)
                            : first[0].WhyNot ?? "no entry of the step's first model can be used on this machine",
                        step.Model,
                        mask));
            }

            // The walk begins at the order's first usable entry, and the first launch is that entry's: one that cannot start
            // is passed over or ends the run as the walk says, sending nothing.
            var start = 0;

            while (!order[start].Usable)
            {
                start++;
            }

            var usable = order[start];

            return new FirstLaunch.Walk(
                order,
                start,
                EntryRefuses(step, usable, mask, out var launching, out _)
                    ? null
                    : Sent(launching, Resolved(step, directory, mask, new AgentMessages(), usable, credential: null, later: [], step.Conversation, launching.Capabilities.GoesOnWith == AgentConversationHandling.Handed, session: null)));
        }

        if (Client(step) is not { } client)
        {
            // Never begun, and the configuration is why: a record of the step exists all the same, saying so.
            return new FirstLaunch.Ended(
                new AgentRunResult(
                    AgentRunStatus.NotStarted,
                    AgentNotStartedBecause.ConfigurationWrong,
                    Model: step.Model,
                    Error: step.Client is { } missing ? $"No agent client named '{missing}' is registered."
                        : _clients.Count == 0 ? "The step names no agent client, and none is registered."
                        : $"The step names no agent client, and {_clients.Count} are registered ({string.Join(", ", _clients.Select(one => $"'{one.Name}'"))}): where there is more than one, a step names the one it is worked by."));
        }

        return Unfit(step, client, step.Entries) is { } wrong
            ? new FirstLaunch.Ended(AgentEndings.NotStarted(client.Name, AgentNotStartedBecause.ConfigurationWrong, wrong, step.Model, mask))
            : new FirstLaunch.Named(client, Sent(client, Resolved(step, directory, mask, new AgentMessages())));
    }

    /// <summary>
    /// Whether the walk's <paramref name="entry"/> cannot start - no client is registered under its name, or the gate a
    /// launch is held to refuses it (<see cref="Unfit"/>) - and so ends <paramref name="unstarted"/>; else the client it
    /// launches on: the one gate of an entry, the walk's at every entry and the first launch's.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="mask">What masks the secrets its lines may carry.</param>
    /// <param name="client">The entry's client; null where none is registered under its name.</param>
    /// <param name="unstarted">How the entry ended, where it cannot start.</param>
    private bool EntryRefuses(AgentStepRequest step, AgentRunEntry entry, ILineMask mask, [NotNullWhen(false)] out IAgentClient? client, [NotNullWhen(true)] out AgentRunResult? unstarted)
    {
        client = ByName(entry.Client);
        unstarted = client is null
            ? AgentEndings.NotStarted(entry.Client, AgentNotStartedBecause.ConfigurationWrong, $"No agent client named '{entry.Client}' is registered.", entry.Model, mask)
            : Unfit(step, client, entry.Entries) is { } wrong
                ? AgentEndings.NotStarted(entry.Client, AgentNotStartedBecause.ConfigurationWrong, wrong, entry.Model, mask)
                : null;

        return unstarted is not null;
    }

    /// <summary>
    /// Why <paramref name="client"/> may not be launched for the step, by <paramref name="entries"/>: a model with no price
    /// under a budget (<see cref="Priceless"/>), a chat on a client that holds no launch open (<see cref="NotForAChat"/>);
    /// null where it may.
    /// </summary>
    private static string? Unfit(AgentStepRequest step, IAgentClient client, AgentEntries? entries)
        => Priceless(step, client, entries) ?? NotForAChat(step, client);

    /// <summary>
    /// The continuation <paramref name="run"/>, the first launch's on <paramref name="client"/>, sends, by the one gate of a
    /// first message (<see cref="AgentPromptParts.ContinuationSent"/>); null where it sends none.
    /// </summary>
    private static AgentContinuationText? Sent(IAgentClient client, AgentRun run)
        => AgentPromptParts.ContinuationSent(run, AgentPromptParts.NewConversation(client.Capabilities.GoesOnWith, run));

    /// <summary>
    /// The step's own directory: the one its request names - every runner of the engine names it - or, where it names
    /// none, the one owner of where a step instance is kept (<see cref="OrchestratorLayout.InstanceDirectory(IFileSystem, string, string?)"/>), which
    /// names it as the run's store does.
    /// </summary>
    /// <param name="step">The step.</param>
    private string StepDirectory(AgentStepRequest step) => step.RecordDirectory ?? Layout(step).InstanceDirectory(_fileSystem, step.StepInstance, step.Agent);

    /// <summary>The paths of the step's run, as the one owner of them spells them.</summary>
    /// <param name="step">The step.</param>
    private static OrchestratorLayout Layout(AgentStepRequest step)
        => OrchestratorLayout.Of(new HarnessLayout(step.Workspace.MainCheckout, step.Workspace.MainCheckout), step.Run);

    /// <summary>How long the agent has to answer a handoff: the bound the step's limits name, three minutes unless they do.</summary>
    /// <param name="step">The step.</param>
    private static TimeSpan Bound(AgentStepRequest step)
        => step.Limits.HandoffSeconds is { } seconds and > 0 ? TimeSpan.FromSeconds(seconds) : AgentLimits.DefaultHandoffBound;

    /// <summary>One sink that takes each event into a channel, as the stream's reader reads it; nothing once no one reads.</summary>
    /// <param name="yielded">The channel the events are yielded through.</param>
    private sealed class ChannelSink(Channel<AgentEvent> yielded) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            yielded.Writer.TryWrite(@event);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A mask that masks nothing, where a step carries no secret.</summary>
file sealed class Masking : ILineMask
{
    /// <summary>The one that masks nothing.</summary>
    public static readonly Masking Nothing = new();

    public string Redact(string? text) => text ?? string.Empty;

    public int Cut(string text) => text.Length;
}
