using System.Globalization;

namespace DssHarness.Core.Agents;

/// <summary>
/// How full the agent's conversation is, answer by answer: the one owner of it for every client, fed by the events they
/// tell what an answer used with (<see cref="UsageReported.OfAnswer"/>) and by the provider's own count alone, never by a
/// count of characters. A conversation begins with its session (<see cref="SessionStarted"/>), but one handed the stored
/// conversation, which goes on with it, and is measured anew where another model goes on with it
/// (<see cref="FallbackStarted"/>), for one model's tokens are not another's; the same model on another key, or at another
/// effort, holds what it held.
/// </summary>
/// <remarks>
/// It says too when the agent is asked for a handoff before the context is full (<see cref="NearlyFull"/>), which a client
/// that was given one (<see cref="AgentRun.Fill"/>) asks between two of its answers.
/// </remarks>
public sealed class AgentContextFill
{
    /// <summary>How many tokens of the context the client of the launch under way never sends (<see cref="AgentClientCapabilities.ContextKeptBack"/>): set for each launch, the measure one for the run.</summary>
    public long KeptBack { get; set; }

    /// <summary>What the conversation held after its last answer; null before its first.</summary>
    private long? _tokens;

    /// <summary>The most one answer added to it - its own words with the results its request brought; null while one answer alone was measured.</summary>
    private long? _growth;

    /// <summary>What the context of the model serving holds, as the last answer was measured against it; null before one was.</summary>
    private long? _context;

    /// <summary>What the conversation may still take: the context, less what its client keeps back and what the conversation holds; null before an answer was measured.</summary>
    private long? Room => _context - KeptBack - _tokens;

    /// <summary>
    /// Whether the conversation has less room left than two answers of the largest it was seen to grow by would take - one to
    /// finish the action in hand, one to say where the work stands: a measure of this conversation's own, never a share of the
    /// context. False while no growth was measured, for a conversation of one answer alone.
    /// </summary>
    public bool NearlyFull => _growth is > 0 and var growth && Room < 2 * growth;

    /// <summary>Why the agent is asked for a handoff, as the records and the question of the step's limit say it.</summary>
    public string Said()
        => string.Create(
            CultureInfo.InvariantCulture,
            $"the conversation held {_tokens:N0} of the {_context:N0} tokens its model's context holds{(KeptBack > 0 ? $", {KeptBack:N0} of which its client keeps back" : string.Empty)}, and one answer had added up to {_growth:N0}");

    /// <summary>
    /// Reads the run's next event; answers how full the conversation is where the event tells what an answer of it used,
    /// null for every other event and where the context is not known.
    /// </summary>
    /// <param name="event">The event.</param>
    /// <param name="context">What the context of the model serving holds; null where the configuration does not say.</param>
    public ContextFill? Read(AgentEvent @event, long? context)
    {
        switch (@event)
        {
            case SessionStarted { HandedConversation: false }:
            case FallbackStarted moved when !string.Equals(moved.FromModel, moved.ToModel, StringComparison.Ordinal):
                (_tokens, _growth, _context) = (null, null, null);
                return null;

            case UsageReported { OfAnswer: true } used:
                var tokens = used.Turn.AllTokens;

                // An answer thrown away and asked again leaves less than it said: nothing was added then, and no growth is less than none.
                _growth = _tokens is { } before ? Math.Max(_growth ?? 0, tokens - before) : null;
                _tokens = tokens;
                _context = context is > 0 ? context : null;

                return _context is { } holds ? new ContextFill(tokens, holds, _growth) : null;

            default:
                return null;
        }
    }
}
