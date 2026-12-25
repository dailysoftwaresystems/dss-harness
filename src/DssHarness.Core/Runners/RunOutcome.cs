using System.Text.Json.Serialization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;

namespace DssHarness.Core.Runners;

/// <summary>
/// What a run reported: the four things an expected exception can declare, and the four a run check
/// compares against.
/// </summary>
/// <remarks>
/// The same shape on both sides on purpose. <c>sameException: true</c> means "the runner this check
/// names produced what the entry says", and that comparison is only trustworthy while the two are
/// the same four fields; a check comparing a subset would pass on a runner that failed differently.
/// </remarks>
/// <param name="Success">Whether the run is reported as a success.</param>
/// <param name="Warning">Whether the outcome carries a warning, so an excused failure stays visible.</param>
/// <param name="ResultCode">The code reported. Never negative: no process returns one.</param>
/// <param name="Message">What is reported, already phrased for a reader.</param>
public sealed record RunOutcome(bool Success, bool Warning, int ResultCode, string Message)
{
    /// <summary>
    /// What the run's steps printed, when it was captured: read from their logs a line at a time, never
    /// held. Carried beside <see cref="Message"/> for the reason <see cref="RunFailure"/> carries
    /// both: a run's own summary sentence and what its steps said are different evidence, and a check
    /// looking for a line a step prints — a count, a marker, a measured figure — would otherwise be
    /// matching against a sentence that never contains it. Not part of <see cref="SameExceptionAs"/>: an
    /// excusal is defined by the four fields an entry declares, and output is not one of them. Nor is it
    /// part of a record kept of a step: what a step printed is in its log.
    /// </summary>
    /// <remarks>Never a parameter of the constructor: a reader of the record would find none of its members to give it.</remarks>
    [JsonIgnore]
    public PhaseOutput? Output { get; init; }

    /// <summary>Everything a check's expected message is matched against: the message, then each line the steps printed.</summary>
    /// <remarks>
    /// Mirrors <see cref="RunFailure.Texts"/> of a failure whose log printed no stack, so a check reads the same way
    /// whether it is confirming a failure or witnessing a run that passed.
    /// </remarks>
    [JsonIgnore]
    public IEnumerable<string> Texts
    {
        get
        {
            yield return Message;

            foreach (var line in Output?.Lines() ?? [])
            {
                yield return line;
            }
        }
    }

    /// <summary>A plain success.</summary>
    /// <param name="message">What to report.</param>
    /// <param name="output">What the run's steps printed, when it was captured.</param>
    public static RunOutcome Ok(string message, PhaseOutput? output = null) => new(true, false, 0, message) { Output = output };

    /// <summary>A plain failure.</summary>
    /// <param name="resultCode">The code the run reported.</param>
    /// <param name="message">What to report.</param>
    public static RunOutcome Failed(int resultCode, string message)
        => new(false, false, resultCode, message);

    /// <summary>The outcome <paramref name="entry"/> declares in place of an unexplained failure.</summary>
    /// <param name="entry">The expected exception that matched.</param>
    public static RunOutcome From(ExpectedException entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return new RunOutcome(entry.Success, entry.Warning, entry.ResultCode, entry.Message);
    }

    /// <summary>
    /// Whether <paramref name="other"/> is the same exception: the same success, warning, result
    /// code and message.
    /// </summary>
    /// <param name="other">The outcome to compare with.</param>
    public bool SameExceptionAs(RunOutcome other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Success == other.Success
            && Warning == other.Warning
            && ResultCode == other.ResultCode
            && string.Equals(Message, other.Message, StringComparison.Ordinal);
    }
}

/// <summary>
/// What a failed run reported, as much of it as was captured.
/// </summary>
/// <remarks>
/// Both a message and the output are carried because the two sources are not interchangeable: a
/// leg that surfaces a typed exception has a message, and a leg whose child process merely printed
/// and exited has only output. An entry matches when either carries what it recognises, so an
/// excusal earned against a printed failure is not lost the day the same failure arrives typed.
/// </remarks>
/// <param name="ExceptionType">The exception's type name, as the run reported it.</param>
/// <param name="Message">The exception's message, when one was reported.</param>
/// <param name="Output">The failing unit's output, when it was captured: read from its log a line at a time, never held.</param>
/// <param name="Exception">
/// The thrown error as the failing step's log printed it, where it printed a stack: its type, its message, its whole
/// stack, every frame of it, and its causes - the record <see cref="ExpectedExceptionMatcher"/> matches an entry
/// against, so what was expected is matched against what was thrown and not only against a first type name. Null
/// where the log printed no stack.
/// </param>
public sealed record RunFailure(string ExceptionType, string? Message = null, PhaseOutput? Output = null, DssHarness.Core.Results.ExceptionRecord? Exception = null)
{
    /// <summary>
    /// Everything an entry's messages are matched against for the exception that reached the log: the message, then the
    /// thrown error's own message where a record was read - and only where none was, each line the unit printed, as every
    /// pattern read from a phase's output is matched against each line as its log keeps it. A cause's message is never
    /// among them, nor a line that may be one: it is matched with that cause's type alone
    /// (<see cref="ExpectedExceptionMatcher.Matches"/>).
    /// </summary>
    public IEnumerable<string> Texts
    {
        get
        {
            if (Message is not null)
            {
                yield return Message;
            }

            // A stack read is the chain, each exception's message its own: a line the log printed under it may be a
            // cause's, whose type is another's.
            if (Exception is { } thrown)
            {
                yield return thrown.Message;
                yield break;
            }

            foreach (var line in Output?.Lines() ?? [])
            {
                yield return line;
            }
        }
    }
}
