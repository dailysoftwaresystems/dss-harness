namespace DssHarness.Core.Agents;

/// <summary>
/// The step's answer a client set aside for the engine's messages told after it: where the run may take no other turn
/// before the agent answers them - a bound met, the person's cut - the answer stands, as it would had they come after it,
/// and they are given back: every message marked as reaching the agent after the answer was set aside - Claude Code's
/// echo of a message whose turn began - is reached no longer, for the answer that stands never saw it
/// (<see cref="AgentMessageTaking.UnreachedSince"/>), so the launch gives it back as it ends - or at once, where it gave back
/// already as the run's stop was raised while the answer's standing was decided - and its result names it reached nowhere. The one owner of that rule for both clients: the tool loop sets one aside until the store of the
/// request that carried the messages, Claude Code until the first counted answer of the turn they began.
/// </summary>
public sealed class AgentAnswerAside
{
    // The answer as written, its gate's check deferred to where it stands; or as its gate read it.
    private Func<Task<AgentRunResult?>>? _unchecked;
    private AgentRunResult? _checked;

    // What the launch took, and what of it had reached the agent as the answer was set aside.
    private AgentMessageTaking? _taking;
    private AgentReachedMark _mark;

    /// <summary>Sets an answer aside as written: <paramref name="check"/> reads it by the step's gate if it comes to stand.</summary>
    /// <param name="check">The answer's check by the step's gate: its result, or null where the gate sent a repair.</param>
    /// <param name="taking">What the launch took of the engine's messages, whose reach as of now the answer stands on.</param>
    public void SetAside(Func<Task<AgentRunResult?>> check, AgentMessageTaking taking)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(taking);
        (_unchecked, _checked, _taking, _mark) = (check, null, taking, taking.ReachedMark);
    }

    /// <summary>Sets aside an answer its gate read already.</summary>
    /// <param name="checkedAnswer">The answer as its gate read it.</param>
    /// <param name="taking">What the launch took of the engine's messages, whose reach as of now the answer stands on.</param>
    public void SetAside(AgentRunResult checkedAnswer, AgentMessageTaking taking)
    {
        ArgumentNullException.ThrowIfNull(checkedAnswer);
        ArgumentNullException.ThrowIfNull(taking);
        (_unchecked, _checked, _taking, _mark) = (null, checkedAnswer, taking, taking.ReachedMark);
    }

    /// <summary>Drops the answer set aside: the agent answered the messages told after it, and it is not the step's.</summary>
    public void Drop() => (_unchecked, _checked, _taking) = (null, null, null);

    /// <summary>
    /// The answer set aside, where the run may take no turn before the messages told after it are answered: it stands -
    /// read by the step's gate where it was not yet - and is set aside no longer, and every message marked as reaching the
    /// agent since it was set aside is reached no longer (<see cref="AgentMessageTaking.UnreachedSince"/>). Null where none
    /// is set aside, or where its gate sent a repair, which the bound leaves unanswered.
    /// </summary>
    public async Task<AgentRunResult?> StandingAsync()
    {
        var (check, checkedAnswer, taking, mark) = (_unchecked, _checked, _taking, _mark);
        Drop();

        var standing = checkedAnswer ?? (check is null ? null : await check().ConfigureAwait(false));

        if (standing is not null)
        {
            taking?.UnreachedSince(mark);
        }

        return standing;
    }
}
