using System.Globalization;
using System.Text;

namespace DssHarness.Core.Agents;

/// <summary>
/// How full the agent's conversation is: the one owner of it for every client. What it held after its last answer is the
/// provider's own count, told with what the answer used (<see cref="UsageReported.OfAnswer"/>); what was put in since - each
/// answer of a call, each message of the engine's - is weighed by the tokens a byte took in this conversation so far, as the
/// provider counted them. A conversation begins with its session (<see cref="SessionStarted"/>), but one handed the stored
/// conversation, which goes on with it, and is measured anew where another model goes on with it
/// (<see cref="FallbackStarted"/>), for one model's tokens are not another's; the same model on another key, or at another
/// effort, holds what it held.
/// </summary>
/// <remarks>
/// The harness makes every answer of a call itself, so what the next request holds is known before it is sent. By it the
/// agent is asked for a handoff before the context is full (<see cref="NearlyFull"/>), which a client that was given one
/// (<see cref="AgentRun.Fill"/>) asks with its calls' answers, and an answer the conversation has no room for is held back
/// (<see cref="Takes"/>), however many calls one answer made. It is a weighing and no count: a request passes the context still
/// where its bytes take more tokens than those before them did, by more than the rooms kept, and ends as a full context does.
/// Its calls run together and its events come beside them, so each member takes its lock.
/// </remarks>
public sealed class AgentContextFill
{
    /// <summary>
    /// The tokens a byte of what is put in is taken for until the provider's count says what one took in this conversation:
    /// half a token, more than the text and the code of any language take, for what is not measured yet is not to be passed.
    /// </summary>
    public const double UnmeasuredTokensPerByte = 0.5;

    private readonly Lock _gate = new();

    /// <summary>What the conversation held after its last answer; null before its first.</summary>
    private long? _tokens;

    /// <summary>What the context of the model serving holds, as the last answer was measured against it; null before one was.</summary>
    private long? _context;

    /// <summary>The most one answer of it wrote, and what the last one did.</summary>
    private long _answered;
    private long _wrote;

    /// <summary>The bytes put in since the last answer measured, and how many of them the request being answered carries, where its answer has begun.</summary>
    private long _put;
    private long? _carried;

    /// <summary>Whether a message is among the bytes put in, and among those the request being answered carries.</summary>
    private bool _spoken;
    private bool _spokenTo;

    /// <summary>What was measured so far: the bytes put in, and the tokens the provider counted for them.</summary>
    private long _measuredBytes;
    private long _measuredTokens;

    /// <summary>The bytes of the question a handoff is asked by, until it is asked: then it is among what was put in.</summary>
    private long _question;
    private bool _asked;

    /// <summary>Whether an answer of a call was held back.</summary>
    private bool _held;

    /// <summary>How many tokens of the context the client of the launch under way never sends (<see cref="AgentClientCapabilities.ContextKeptBack"/>): set for each launch, the measure one for the run.</summary>
    public long KeptBack { get; set; }

    /// <summary>What the client asks an answer may take of the context beside what it sends, where that is not among <see cref="KeptBack"/>: a request leaves room for it.</summary>
    public long AnswerRoom { get; set; }

    /// <summary>
    /// Whether the agent is to be asked for its handoff with what is put in now: an answer of a call was held back, or one more
    /// answer as large as the largest it gave would leave no room for the question and its answer - what the conversation holds,
    /// what was put in since, what the client keeps back and what an answer may take counted. False before an answer was measured, and
    /// where the context is not known.
    /// </summary>
    public bool NearlyFull
    {
        get
        {
            lock (_gate)
            {
                return _held || Room() < _answered;
            }
        }
    }

    /// <summary>The question a handoff is asked by, whose room is kept until it is asked.</summary>
    /// <param name="question">The question.</param>
    public void AsksBy(string question)
    {
        lock (_gate)
        {
            _question = Encoding.UTF8.GetByteCount(question);
        }
    }

    /// <summary>The handoff is asked: its question is put in as every message is.</summary>
    public void Asked()
    {
        lock (_gate)
        {
            _asked = true;
        }
    }

    /// <summary>The answer to a request began while calls may still be answered: what is put in from now on is the next request's.</summary>
    public void AnswerBegan()
    {
        lock (_gate)
        {
            _carried = _put;

            // An answer that broke off and begins again answers the same request: what it carried it carries still.
            _spokenTo |= _spoken;
            _spoken = false;
        }
    }

    /// <summary>
    /// Whether the conversation has room for <paramref name="text"/>, an answer of a call, before the handoff's question and its
    /// answer: true puts it in, and false leaves it out, for the client to give <paramref name="instead"/>, which is put in.
    /// One no longer than what would stand for it is always given.
    /// </summary>
    /// <param name="text">The answer.</param>
    /// <param name="instead">What is given where it has no room.</param>
    public bool Takes(string text, string instead)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(instead);

        var bytes = Encoding.UTF8.GetByteCount(text);
        var least = Encoding.UTF8.GetByteCount(instead);

        lock (_gate)
        {
            if (bytes <= least || !(Tokens(bytes) > Room()))
            {
                _put += bytes;
                return true;
            }

            _put += least;
            _held = true;
            return false;
        }
    }

    /// <summary>Why the agent is asked for a handoff, as the records and the question of the step's limit say it.</summary>
    public string Said()
    {
        lock (_gate)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"the conversation held {_tokens:N0} of the {_context:N0} tokens its model's context holds{(KeptBack > 0 ? $", {KeptBack:N0} of which its client keeps back" : string.Empty)}, and about {Tokens(_put):N0} were put in since{(_held ? ", with an answer held back that had no room" : string.Empty)}");
        }
    }

    /// <summary>
    /// Reads the run's next event; answers how full the conversation is where the event tells what an answer of it used,
    /// null for every other event and where the context is not known.
    /// </summary>
    /// <param name="event">The event.</param>
    /// <param name="context">What the context of the model serving holds; null where the configuration does not say.</param>
    public ContextFill? Read(AgentEvent @event, long? context)
    {
        lock (_gate)
        {
            switch (@event)
            {
                case SessionStarted { HandedConversation: false }:
                case FallbackStarted moved when !string.Equals(moved.FromModel, moved.ToModel, StringComparison.Ordinal):
                    (_spoken, _spokenTo) = (false, false);
                    (_tokens, _context, _answered, _wrote, _put, _carried, _measuredBytes, _measuredTokens, _asked, _held) = (null, null, 0, 0, 0, null, 0, 0, false, false);
                    return null;

                case MessageSent sent:
                    _put += Encoding.UTF8.GetByteCount(sent.Text);
                    _spoken = true;
                    return null;

                case UsageReported { OfAnswer: true } used:
                    Measured(used.Turn);
                    _context = context is > 0 ? context : null;

                    return _context is { } holds ? new ContextFill(_tokens!.Value, holds) : null;

                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// An answer's use: what its request read past what the conversation held is what its bytes took - but for what the answer
    /// before wrote and the provider let go since, its thoughts, which no count tells. So a request measures only where all
    /// that answer wrote is no more than a tenth of what its bytes took, and the measure is not off by more; and never where it
    /// carries a message, which begins a turn: a provider may let the thoughts of all the turn before go at once (Z.AI does, where it is not
    /// asked to keep them). An answer thrown away and asked again measures nothing.
    /// </summary>
    private void Measured(AgentUsage used)
    {
        var carried = _carried ?? _put;
        var turnBegan = _spokenTo || (_carried is null && _spoken);

        if (_tokens is { } held && used.AllTokens - used.OutputTokens - held is > 0 and var took && carried > 0 && !turnBegan && _wrote * 10 <= took)
        {
            _measuredBytes += carried;
            _measuredTokens += took;
        }

        _spoken &= _carried is not null;
        _spokenTo = false;
        _put -= carried;
        _carried = null;
        _tokens = used.AllTokens;
        _wrote = used.OutputTokens;
        _answered = Math.Max(_answered, _wrote);
    }

    /// <summary>The tokens <paramref name="bytes"/> of what is put in take, by what was measured so far.</summary>
    private double Tokens(long bytes) => bytes * (_measuredBytes > 0 ? (double)_measuredTokens / _measuredBytes : UnmeasuredTokensPerByte);

    /// <summary>What the conversation may still take before the handoff's question and its answer; null where it is not known.</summary>
    private double? Room() => _context - KeptBack - AnswerRoom - _tokens - Tokens(_put + (_asked ? 0 : _question));
}
