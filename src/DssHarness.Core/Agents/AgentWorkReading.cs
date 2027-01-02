using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Core.Agents;

/// <summary>One call whose tool ran, as <see cref="AgentWorkReading"/> read it.</summary>
/// <param name="Call">The call.</param>
/// <param name="Answer">Its answer, as the stream holds it.</param>
/// <param name="Writes">How often its stream had written by then, itself among them: it stands where that is all its stream wrote.</param>
/// <param name="At">
/// When its tool began to run, as near as the stream says, for what another stream writes after that may change what it answered:
/// when it was asked, or when the last write before it ended - a turn's calls are asked at once and run after its writes. For
/// one that may write itself, when it ended.
/// </param>
internal sealed record AgentWorkRead(AgentStreamCall Call, ToolCallFinished Answer, int Writes, DateTimeOffset At);

/// <summary>
/// The one rule of what a stream's own writes take back of what it asked, read on as the stream grows: within one stream the
/// order of its events decides. What may write (<see cref="AgentTools.MayWrite"/>) runs alone, so a call answered after it ran
/// after it, whenever it was asked. One no answer came for may have written until its launch ended: it takes back whatever was
/// answered by then - but those of a turn thrown away, none of which ran. Where the tree is brought to a commit for each attempt, so does the beginning of one.
/// </summary>
/// <param name="moves">Whether the tree is brought to a commit for each attempt, as a reader's is.</param>
internal sealed class AgentWorkReading(bool moves = false)
{
    private readonly Dictionary<string, string> _tools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _asked = new(StringComparer.Ordinal);

    /// <summary>What may write and no answer came for, by its id: in which order it began, and its tool.</summary>
    private readonly Dictionary<string, (int Order, string Tool)> _begun = new(StringComparer.Ordinal);

    /// <summary>Those of them the launch that goes on made.</summary>
    private readonly HashSet<string> _running = new(StringComparer.Ordinal);

    private int _order;
    private int _writes;
    private int? _attempt;
    private DateTimeOffset _after;
    private DateTimeOffset? _wrote;

    /// <summary>How often it wrote, or its tree was moved; what may be writing yet counts as one more.</summary>
    public int Writes => _writes + (_running.Count > 0 ? 1 : 0);

    /// <summary>When it last wrote, or may have; null where it did not.</summary>
    public DateTimeOffset? Wrote => _running.Count > 0 ? Last : _wrote;

    /// <summary>When its tree was last moved, and the attempt it was for; null where it was not.</summary>
    public (DateTimeOffset At, int Attempt)? Moved { get; private set; }

    /// <summary>Whether its tree was moved after its first attempt.</summary>
    public bool MovedAgain { get; private set; }

    /// <summary>When its last event was.</summary>
    public DateTimeOffset Last { get; private set; }

    /// <summary>What may have written and was cut off before it was answered, by its id and its tool, in the order it began.</summary>
    public IEnumerable<(string Id, string Tool)> Begun => _begun.OrderBy(begun => begun.Value.Order).Select(begun => (begun.Key, begun.Value.Tool));

    /// <summary>Reads the stream's next events: each call they answer whose tool ran, in order. An event is a step.</summary>
    /// <param name="events">The events after those read so far, in order.</param>
    public IEnumerable<AgentWorkRead> Read(IReadOnlyList<AgentEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        foreach (var @event in Work.Each(events))
        {
            if (_running.Count > 0 && @event is TurnRestarted)
            {
                // The turn was thrown away as its answer came, before any call of it ran: it wrote nothing, and began nothing.
                foreach (var id in _running)
                {
                    _ = _begun.Remove(id);
                    _ = _asked.Remove(id);
                    _ = _tools.Remove(id);
                }

                _running.Clear();
            }

            if (_running.Count > 0 && @event is (RunStarted or RunFinished or SessionStarted or LaunchLeft))
            {
                // The launch that began them is over: whatever they wrote is written.
                TakeWrite(Last);
                _running.Clear();
            }

            Last = @event.At > Last ? @event.At : Last;

            if (moves && @event is RunStarted run && run.Attempt != _attempt)
            {
                MovedAgain = _attempt is not null;
                _attempt = run.Attempt;
                Moved = (run.At, run.Attempt);
                _after = run.At;
                _writes++;
            }

            foreach (var (id, tool, answered, at) in AgentStreamCalls.Each([@event], _tools))
            {
                if (answered is not { } call)
                {
                    _asked[id] = at;

                    if (AgentTools.MayWrite(tool, input: null))
                    {
                        _begun[id] = (_order++, tool);
                        _ = _running.Add(id);
                    }

                    continue;
                }

                _ = _begun.Remove(id);
                _ = _running.Remove(id);

                if (!call.Ran)
                {
                    continue;
                }

                var answer = ((ToolCallFinished)@event).OfItsCall();
                var began = _asked.Remove(id, out var asked) ? asked : at;

                if (AgentTools.MayWrite(tool, answer.Input))
                {
                    TakeWrite(at);
                    began = at;
                }

                yield return new AgentWorkRead(call, answer, _writes, began > _after ? began : _after);
            }
        }
    }

    /// <summary>The step ended: no answer comes any more for what it asked, so what they are matched by is let go of.</summary>
    public void Ends()
    {
        _tools.Clear();
        _asked.Clear();
    }

    private void TakeWrite(DateTimeOffset at)
    {
        _writes++;
        _wrote = _wrote > at ? _wrote : at;
        _after = _after > at ? _after : at;
    }
}
