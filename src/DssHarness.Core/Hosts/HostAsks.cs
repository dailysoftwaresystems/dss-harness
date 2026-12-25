using DssHarness.Core.Execution;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Hosts;

/// <summary>
/// How a command a host serves for another machine asks that machine something as it runs, in a note
/// (<see cref="HostNotes"/>), and waits for what it answers (<see cref="HostAnswers"/>).
/// </summary>
/// <remarks>
/// The wait has no bound: it ends with its answer, or with the command, which is cancelled once the machine that asked for
/// it has gone. A question is told again until it is answered, so a note or an answer the transport lost makes the answer
/// late, and never one waited for for ever; the machine it is told takes one it was told before for the same question.
/// </remarks>
/// <param name="origin">Who the command runs for, and what that machine answers it.</param>
/// <param name="notes">Tells that machine.</param>
/// <param name="identity">This process.</param>
/// <param name="clock">Says when a question is told again.</param>
public sealed class HostAsks(CommandOrigin origin, HostNotes notes, IProcessIdentity identity, TimeProvider clock)
{
    /// <summary>How often a question is told again until it is answered.</summary>
    public static readonly TimeSpan ToldAgainEvery = TimeSpan.FromMinutes(1);

    private readonly CommandOrigin _origin = origin;
    private readonly HostNotes _notes = notes;
    private readonly IProcessIdentity _identity = identity;
    private readonly TimeProvider _clock = clock;

    /// <summary>The process that serves the command, which outlives all the command starts.</summary>
    public HostProcess Agent => new(_identity.CurrentId, _identity.Current);

    /// <summary>Tells the machine that asked for the command what it does not answer.</summary>
    /// <param name="kind">The note's kind.</param>
    /// <param name="text">The note's text.</param>
    public void Tell(string kind, string text) => _notes.Write(kind, text);

    /// <summary>Asks the machine that asked for the command, and waits for its answer.</summary>
    /// <param name="kind">The note's kind.</param>
    /// <param name="question">What tells the question from any other, which the note says: one word.</param>
    /// <param name="text">The note's text.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <exception cref="InvalidOperationException">No machine asked for the command.</exception>
    public async Task<string> AskAsync(string kind, string question, string text, CancellationToken cancellationToken)
    {
        var dispatched = _origin.Dispatched ?? throw new InvalidOperationException("No other machine asked for this command, so there is none to ask.");
        var answer = dispatched.Answers.To(question);

        while (true)
        {
            _notes.Write(kind, text);

            try
            {
                return await answer.WaitAsync(ToldAgainEvery, _clock, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Told again.
            }
        }
    }
}
