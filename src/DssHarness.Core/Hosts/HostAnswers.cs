namespace DssHarness.Core.Hosts;

/// <summary>
/// What the machine that asked for a command answers it as it runs, on the input it holds open
/// (<see cref="HostAgentProtocol.AnswerLine"/>): each answer goes to what waits for it in the command, by its question.
/// </summary>
public sealed class HostAnswers
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TaskCompletionSource<string>> _asked = new(StringComparer.Ordinal);

    /// <summary>The answer to <paramref name="question"/>, once it comes.</summary>
    /// <param name="question">What tells the question from any other.</param>
    public Task<string> To(string question)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        lock (_gate)
        {
            if (!_asked.TryGetValue(question, out var asked))
            {
                _asked[question] = asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return asked.Task;
        }
    }

    /// <summary>Gives <paramref name="question"/> its answer: the first it is given, and nothing where nobody asked it.</summary>
    /// <param name="question">The question.</param>
    /// <param name="text">The answer.</param>
    public void Take(string question, string text)
    {
        ArgumentNullException.ThrowIfNull(question);

        lock (_gate)
        {
            if (_asked.TryGetValue(question, out var asked))
            {
                asked.TrySetResult(text);
            }
        }
    }
}
