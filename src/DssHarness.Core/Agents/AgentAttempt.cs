using System.Collections.Immutable;

namespace DssHarness.Core.Agents;

/// <summary>
/// One attempt of a step, read out of the step's stored stream: the one owner of where an attempt's events begin and
/// end, of the order its turns are numbered in, and of which of its messages are what it was asked and which are what
/// the engine said while it worked - read alike by the continuation record, the compaction, the engine's own handoff
/// and the step that answers what its agent asked.
/// </summary>
/// <remarks>
/// Every attempt appends to the step's one stream, each run of it beginning with a <see cref="RunStarted"/> that names
/// the attempt. An attempt is more than one run where it went on with an answer - a person's answer to what its agent
/// asked, a limit's <c>more</c> or <c>compact</c> - each such run beginning again at turn one; so an attempt's events
/// are those of every run that names it, not those after the newest run alone, and its turns are numbered across them.
/// </remarks>
public static class AgentAttempt
{
    /// <summary>
    /// The events of the newest attempt: every run that names the attempt the stream's last run names, from the first of
    /// them on - the whole stream where no run's beginning was recorded.
    /// </summary>
    /// <param name="stream">The step's stored stream, every attempt's events in order.</param>
    public static IReadOnlyList<AgentEvent> Newest(IReadOnlyList<AgentEvent> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return stream.LastOrDefault(@event => @event is RunStarted) is RunStarted newest ? Of(stream, newest.Attempt) : stream;
    }

    /// <summary>
    /// The events of <paramref name="attempt"/>: every run, after the last run of another attempt, that names it - from
    /// the first of them on; none where the stream's newest runs are another attempt's, and the whole stream where no
    /// run's beginning was recorded.
    /// </summary>
    /// <param name="stream">The step's stored stream, every attempt's events in order.</param>
    /// <param name="attempt">The attempt, from one.</param>
    public static IReadOnlyList<AgentEvent> Of(IReadOnlyList<AgentEvent> stream, int attempt) => OfConversation(stream, attempt, attempt);

    /// <summary>
    /// As <see cref="Of"/>, of a conversation that more than one attempt went on in: every run,
    /// after the last run of an attempt outside them, that names one from <paramref name="from"/> to <paramref name="attempt"/>.
    /// </summary>
    /// <param name="stream">The step's stored stream, every attempt's events in order.</param>
    /// <param name="from">The attempt the conversation began in.</param>
    /// <param name="attempt">The attempt that goes on in it.</param>
    public static IReadOnlyList<AgentEvent> OfConversation(IReadOnlyList<AgentEvent> stream, int from, int attempt)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var began = -1;
        var runs = false;

        for (var at = 0; at < stream.Count; at++)
        {
            if (stream[at] is RunStarted run)
            {
                runs = true;
                began = run.Attempt < from || run.Attempt > attempt ? -1 : began < 0 ? at : began;
            }
        }

        return !runs ? stream : began < 0 ? [] : [.. stream.Skip(began)];
    }

    /// <summary>
    /// The attempts of <paramref name="stream"/> as the next one is told of them: every one, with the last handoff its agent
    /// answered (<see cref="HandoffAnswered.Answer"/>), the newest's own among them, which tells of those it covers what it names. None is
    /// passed over: what a handoff does not name - what an earlier one was told beside it among it - is told beside it, and an
    /// attempt that completed and has another after it in its step kept none of its answer.
    /// </summary>
    /// <param name="stream">The step's stored stream, every attempt's events in order.</param>
    internal static AgentAttemptsSince SinceTold(IReadOnlyList<AgentEvent> stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var attempts = new List<(int Attempt, List<AgentEvent> Events)>();

        foreach (var @event in Work.Each(stream))
        {
            if (attempts.Count == 0 || @event is RunStarted run && run.Attempt != attempts[^1].Attempt)
            {
                attempts.Add(((@event as RunStarted)?.Attempt ?? 1, []));
            }

            attempts[^1].Events.Add(@event);
        }

        for (var at = attempts.Count - 1; at >= 0; at--)
        {
            var events = attempts[at].Events;

            if (events.FindLastIndex(@event => @event is HandoffAnswered) is >= 0 and var ended && events[ended] is HandoffAnswered { Answered: true, Answer: { } handoff })
            {
                return Since(handoff.TrimEnd(), at + 1, events.Skip(ended + 1));
            }
        }

        return Since(null, 0, []);

        AgentAttemptsSince Since(string? handoff, int covered, IEnumerable<AgentEvent> after)
            => new(handoff, covered, [.. attempts.Select(attempt => (attempt.Attempt, (IReadOnlyList<AgentEvent>)attempt.Events))])
            {
                After = [.. after, .. attempts.Skip(covered).SelectMany(attempt => attempt.Events)],
            };
    }

    /// <summary>
    /// The items of an attempt's events in the stream's order (<see cref="Of"/>): each message of the agent's, each handoff
    /// it left, and each message the engine sent while it worked, with the turn of the attempt it falls in - turns numbered on across the
    /// whole attempt, never back: a count that begins again, as each run of the attempt's does and each launch a retry or
    /// a move to another client begins inside one run, goes on from the last turn before it. The first prompt of the
    /// attempt is what it was asked, not an item. A later first message is an item by its task alone
    /// (<see cref="AgentPromptParts.TaskOf(MessageSent)"/>) - the answer it went on with - never the run context or the continuation
    /// record it carried, which are the engine's record of what the attempt's events hold themselves; and none where it
    /// is a compaction record, which stands for the items before it, or the attempt's own task sent again to a new
    /// conversation, which the attempt's first prompt already is. The envelope said in words is an item the first time
    /// it is said alone: each conversation a provider that holds no schema begins is told it again, the same words.
    /// </summary>
    /// <param name="attempt">The attempt's events.</param>
    public static AgentAttemptItems Items(IReadOnlyList<AgentEvent> attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        return Read(AgentAttemptReading.None, attempt, anew: false).Items;
    }

    /// <summary>
    /// The items of the newest attempt the events after <paramref name="reading"/> hold, read as a reading of the step's
    /// stream that goes on as the stream grows reads them: from where <paramref name="reading"/> left the attempt - its
    /// turns, what it was first asked, the envelopes said - never the attempt again from its start; or, where a run of
    /// another attempt begins among them, that attempt's from its first run on, as <see cref="Newest"/> reads it. What
    /// <see cref="Items"/> gives of the newest attempt whole is what the readings of its parts give in turn.
    /// </summary>
    /// <param name="reading">Where the reading stands, as the reading of the events before gave it; <see cref="AgentAttemptReading.None"/> for the stream's start.</param>
    /// <param name="events">The stream's events after those <paramref name="reading"/> read, in order.</param>
    public static AgentAttemptGoneOn GoOn(AgentAttemptReading reading, IReadOnlyList<AgentEvent> events)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(events);

        return Read(reading, events, anew: true);
    }

    /// <summary>
    /// The one reading of an attempt's events as items, from <paramref name="reading"/> on: where <paramref name="anew"/>,
    /// a run of an attempt other than the one read so far - or the first run recorded - begins the attempt again.
    /// </summary>
    private static AgentAttemptGoneOn Read(AgentAttemptReading reading, IReadOnlyList<AgentEvent> events, bool anew)
    {
        var reader = new AgentAttemptReader(reading, anew);
        var items = new List<AgentAttemptItem>();
        var answers = new Dictionary<string, ToolCallFinished>(StringComparer.Ordinal);
        var began = false;

        foreach (var @event in events)
        {
            var read = reader.Read(@event);

            if (read.Anew)
            {
                began = true;
                items.Clear();
                answers.Clear();
            }

            if (read.Item is { } item)
            {
                items.Add(item);
            }

            if (read.Answer is { } answer)
            {
                answers[answer.Id] = answer;
            }
        }

        return new AgentAttemptGoneOn(new AgentAttemptItems(reader.First ?? string.Empty, items, answers), reader.Reading, began);
    }
}

/// <summary>The attempts of a step whose work the next one is told of (<see cref="AgentAttempt.SinceTold"/>).</summary>
/// <param name="Handoff">The last handoff its agent wrote; null where it wrote none.</param>
/// <param name="Covered">How many of the attempts, from the first, that handoff covers.</param>
/// <param name="Attempts">Each attempt, by its number, with its events, oldest first; none of a stream that holds none.</param>
internal sealed record AgentAttemptsSince(string? Handoff, int Covered, IReadOnlyList<(int Attempt, IReadOnlyList<AgentEvent> Events)> Attempts)
{
    /// <summary>The events after that handoff, in order; every one where there is none.</summary>
    public required IReadOnlyList<AgentEvent> After { get; init; }

    /// <summary>The attempts whose conversations are told: those after that handoff, and the newest, whatever it covers.</summary>
    public IEnumerable<(int Attempt, IReadOnlyList<AgentEvent> Events)> Conversed => Attempts.Skip(Math.Min(Covered, Attempts.Count - 1));

    /// <summary>The events of all of them, in order.</summary>
    public IReadOnlyList<AgentEvent> Events { get; } = [.. Attempts.SelectMany(attempt => attempt.Events)];
}

/// <summary>
/// The one reading of an attempt's events as items (<see cref="AgentAttempt"/>), an event at a time: what each event gives
/// the attempt - an item, a call's answer, or the attempt begun again - and where the reading stands after it. Whoever
/// reads an attempt reads it through this: <see cref="AgentAttempt.Items"/> and <see cref="AgentAttempt.GoOn"/> over a
/// list, and a reading that goes on as its events come - a side-task's conversation, folded as its stream grows - an event
/// at a time, each read once.
/// </summary>
/// <param name="reading">Where the reading begins: <see cref="AgentAttemptReading.None"/> for the stream's start.</param>
/// <param name="anew">Whether a run of an attempt other than the one read so far - or the first run recorded - begins the attempt again.</param>
internal sealed class AgentAttemptReader(AgentAttemptReading reading, bool anew)
{
    private readonly ImmutableHashSet<string>.Builder _envelopes = reading.Envelopes.ToBuilder();
    private int _attempt = reading.Attempt;
    private bool _runs = reading.Runs;
    private string? _task = reading.Task;
    private int _turn = reading.Turn;
    private int _before = reading.Before;
    private int _counted = reading.Counted;
    private int _messages = reading.Messages;
    private int _lastTurn = reading.LastTurn;

    /// <summary>The attempt's first prompt as it was sent; whole where its agent shares its task (<see cref="AgentPromptParts.WholeOf"/>); null where none was read yet.</summary>
    public string? First { get; private set; } = reading.First;

    /// <summary>Where the reading stands after the events read so far.</summary>
    public AgentAttemptReading Reading
        => new(_attempt, _runs, First, _task, _envelopes.ToImmutable(), _turn, _before, _counted, _messages, _lastTurn);

    /// <summary>
    /// Reads the attempt's next event: a step (<see cref="Work.Step"/>). Answers the item it gives, the call's answer it
    /// gives, and whether it began the attempt again - every item and answer read before it then none of the attempt's.
    /// </summary>
    /// <param name="event">The event.</param>
    public (AgentAttemptItem? Item, ToolCallFinished? Answer, bool Anew) Read(AgentEvent @event)
    {
        Work.Step();

        switch (@event)
        {
            case RunStarted run:
                var began = false;

                // A run of another attempt - or the first run the stream records - begins the newest attempt again.
                if (anew && (!_runs || run.Attempt != _attempt))
                {
                    (_attempt, _runs, First, _task, _turn, _messages, _lastTurn, began) = (run.Attempt, true, null, null, 0, 0, 0, true);
                    _envelopes.Clear();
                }

                _before = _turn;
                _counted = 0;
                return (null, null, began);

            case TurnStarted started:
                // A count at or below the last turn it gave began again: a new launch inside the run.
                if (started.Turn <= _counted)
                {
                    _before = _turn;
                }

                _counted = started.Turn;
                _turn = _before + started.Turn;
                return (null, null, false);

            case MessageSent { Which: AgentMessageKind.FirstPrompt } asked when First is null:
                First = AgentPromptParts.WholeOf(asked);
                _task = AgentPromptParts.TaskOf(asked);
                return (null, null, false);

            case MessageSent { Which: AgentMessageKind.FirstPrompt } compacted when compacted.Text.StartsWith(AgentCompaction.SaysWhatItIs, StringComparison.Ordinal):
                return (null, null, false);

            case MessageSent { Which: AgentMessageKind.FirstPrompt } later:
                var answer = AgentPromptParts.TaskOf(later);

                return (string.Equals(answer, _task, StringComparison.Ordinal) ? null : new AgentAttemptItem(_turn, Engine: later with { Text = answer }), null, false);

            case MessageSent { Which: AgentMessageKind.EnvelopeInWords } envelope when !_envelopes.Add(envelope.Text):
                return (null, null, false);

            case MessageSent sent:
                return (new AgentAttemptItem(_turn, Engine: sent), null, false);

            case ToolCallFinished finished:
                return (null, finished, false);

            case HandoffAnswered { Answer: { } handed }:
                return (new AgentAttemptItem(_turn, Handoff: handed), null, false);

            case AssistantMessage message:
                _messages++;
                _lastTurn = _turn;
                return (new AgentAttemptItem(_turn, Agent: message), null, false);

            default:
                return (null, null, false);
        }
    }
}

/// <summary>
/// Where a reading of a step's stream that goes on as the stream grows stands in the newest attempt it read
/// (<see cref="AgentAttempt.GoOn"/>): kept beside the place the reading reached, so the events after it are read as items
/// of that attempt alone - however long the attempt - never the attempt again from its start.
/// </summary>
/// <param name="Attempt">The attempt the last run read names; 0 where no run was read.</param>
/// <param name="Runs">Whether a run's beginning was read: where none was, every event read is the attempt's.</param>
/// <param name="First">The attempt's first prompt as it was sent; null where none was read.</param>
/// <param name="Task">The task of that prompt; null where none was read.</param>
/// <param name="Envelopes">The envelopes said in words so far, each an item the first time alone.</param>
/// <param name="Turn">The turn of the attempt the last event read falls in, numbered across its runs.</param>
/// <param name="Before">The turn the run or launch read last began after.</param>
/// <param name="Counted">The last turn that run or launch counted itself.</param>
/// <param name="Messages">How many messages of the agent's the attempt holds so far: its iterations.</param>
/// <param name="LastTurn">The turn of the last of them; 0 where there is none.</param>
public sealed record AgentAttemptReading(int Attempt, bool Runs, string? First, string? Task, ImmutableHashSet<string> Envelopes, int Turn, int Before, int Counted, int Messages, int LastTurn)
{
    /// <summary>Nothing read yet: the stream's start.</summary>
    public static AgentAttemptReading None { get; } = new(0, false, null, null, ImmutableHashSet.Create<string>(StringComparer.Ordinal), 0, 0, 0, 0, 0);
}

/// <summary>What a reading that goes on with the stream read of its newest attempt (<see cref="AgentAttempt.GoOn"/>).</summary>
/// <param name="Items">The items of the events read, each call's answer among them by its id.</param>
/// <param name="Reading">Where the reading stands after them.</param>
/// <param name="Anew">Whether a run among them began the newest attempt again, so the items are that attempt's from its first run, nothing read before among them.</param>
public sealed record AgentAttemptGoneOn(AgentAttemptItems Items, AgentAttemptReading Reading, bool Anew);

/// <summary>
/// One item of an attempt, in the stream's order: a message of the agent's, one the engine sent while it worked, or a handoff
/// the agent left - one of the three.
/// </summary>
/// <param name="Turn">The turn of the attempt it falls in, numbered across the attempt's runs.</param>
/// <param name="Agent">The agent's message; null for every other item.</param>
/// <param name="Engine">The engine's message; null for every other item.</param>
/// <param name="Handoff">
/// What the agent left for whoever goes on with its work, as it answered a handoff (<see cref="HandoffAnswered.Answer"/>), where it
/// stands among the items: it was written with every item before it in view; null for every other item.
/// </param>
public sealed record AgentAttemptItem(int Turn, AssistantMessage? Agent = null, MessageSent? Engine = null, string? Handoff = null);

/// <summary>An attempt read as items: what it was first asked, its items in order, and each call's answer by the call's id.</summary>
/// <param name="First">The attempt's first prompt as it was sent: the run context and the task; empty where none was recorded.</param>
/// <param name="Items">Its items, in the stream's order.</param>
/// <param name="Answers">Each call's answer, by the call's id, as the stream holds it.</param>
public sealed record AgentAttemptItems(string First, IReadOnlyList<AgentAttemptItem> Items, IReadOnlyDictionary<string, ToolCallFinished> Answers);
