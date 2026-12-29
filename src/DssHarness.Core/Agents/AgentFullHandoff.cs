namespace DssHarness.Core.Agents;

/// <summary>
/// The handoff of an agent whose conversation is nearly full, as it stands in one launch: when it is due, which calls it
/// still runs once asked, and when the run ends without one - the one owner of it for every client, which asks the question
/// (<see cref="AgentHandoffSignal.FullQuestion"/>) and tells this what came.
/// </summary>
/// <remarks>
/// The first answer after the question may run calls, to finish the action in hand. Each after it is for the handoff alone:
/// its calls are refused, and the run ends at the last answer a handoff is waited for without one, whether those answers
/// called or said nothing - as many as a pause's handoff turn waits for (<see cref="AgentHandoffSignal"/>), so a handoff given late is taken.
/// </remarks>
internal sealed class AgentFullHandoff
{
    private readonly AgentContextFill? _fill;
    private readonly int _maxAnswers;

    /// <param name="fill">How full the conversation is; null where the agent is never asked.</param>
    /// <param name="maxAnswers">The most answers the handoff is waited for in.</param>
    /// <param name="output">What the run is to produce, whose schema holds its answers; null where none does.</param>
    public AgentFullHandoff(AgentContextFill? fill, int maxAnswers, AgentOutput? output)
    {
        (_fill, _maxAnswers, Question) = (fill, maxAnswers, AgentHandoffSignal.FullQuestion(output));
        fill?.AsksBy(Question);
    }

    /// <summary>The question the agent is asked by.</summary>
    public string Question { get; }

    private bool _taken;
    private int _answers;
    private int _without;

    /// <summary>Why the agent was asked; null while it was not.</summary>
    public string? Why { get; private set; }

    /// <summary>
    /// Whether the agent is asked now, where its last answer made calls: the question goes with their answers. After one that
    /// made none it is never asked, for that one is the step's own or is sent back to be mended, and the run ends on it.
    /// </summary>
    public bool Due => Why is null && _fill is { NearlyFull: true };

    /// <summary>The agent is asked: once in a launch. Answers why.</summary>
    public string Asked()
    {
        Why = _fill!.Said();
        _fill.Asked();
        return Why;
    }

    /// <summary>The question reached the agent: each answer begun from now on follows it.</summary>
    public void Taken() => _taken = true;

    /// <summary>An answer of the agent's began.</summary>
    public void Began() => _answers += _taken ? 1 : 0;

    /// <summary>Whether an answer begun since the question is under way, or was given.</summary>
    public bool Answering => _answers > 0;

    /// <summary>Whether the calls of the answer under way are refused: each answer after the first since the question.</summary>
    public bool RefusesCalls => _answers > 1;

    /// <summary>
    /// The answer under way gave no handoff. Answers why the run ends without one, where that was the last it is waited for in;
    /// null where the agent goes on.
    /// </summary>
    /// <param name="calls">Whether the answer made calls; false for one that said nothing.</param>
    public string? NoneIn(bool calls)
        => _answers == 0 || (calls && !RefusesCalls) || ++_without < _maxAnswers ? null : AgentHandoffSignal.NoneIn(_without);
}
