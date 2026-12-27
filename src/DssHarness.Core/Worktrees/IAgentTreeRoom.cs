namespace DssHarness.Core.Worktrees;

/// <summary>The room on the disk for the worktrees of a run's agents, as its engine asks for it before it makes one (<see cref="AgentTreeRooms"/>).</summary>
public interface IAgentTreeRoom
{
    /// <summary>Whether the worktree of <paramref name="agent"/> is there already, so nothing more is needed for it.</summary>
    /// <param name="agent">An agent of the run, by its name.</param>
    bool Holds(string agent);

    /// <summary>Why one more worktree does not fit, and who else may free the room; null where one does, or where nothing can say.</summary>
    TreeRoomShort? Short();

    /// <summary>As <see cref="Short"/>, claiming the room for <paramref name="step"/> where it fits, till it is given back.</summary>
    /// <param name="step">The instance of the step whose agent the worktree is for.</param>
    TreeRoomShort? Take(string step);

    /// <summary>Gives back what <paramref name="step"/> claimed, its worktree made or never to be; nothing where it claimed none.</summary>
    /// <param name="step">The instance of the step.</param>
    void GiveBack(string step);

    /// <summary>
    /// Told whether the run is at work, so may free the worktrees it holds: another run short of room waits for it then, as this one does for that one. One that itself can only
    /// wait for the room frees nothing, or two would wait for each other for ever.
    /// </summary>
    /// <param name="atWork">Whether it is.</param>
    void Works(bool atWork);
}

/// <summary>A room on the disk short of one more worktree.</summary>
/// <param name="Said">What the worktree needs, what is free, and who holds the rest of it.</param>
/// <param name="Holders">Each other run or build of the machine that has a claim on the room, or holds worktrees there while it works: what may free it though nothing of this run does. Empty where none is.</param>
public sealed record TreeRoomShort(string Said, IReadOnlyList<string> Holders)
{
    /// <summary>
    /// <see cref="Said"/> with those that hold the rest counted and none named, for a model to be told: the tree and the run of another repository
    /// are no words of this one's.
    /// </summary>
    public string Unnamed { get; init; } = Said;
}
