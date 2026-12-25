namespace DssHarness.Core.Orchestration;

/// <summary>
/// A path an agent changed itself, with the sides a fold weighs its change by: every path the fold weighs but one the
/// agent shares with the main tree and still holds as both held it, which is work it was handed and left as it was -
/// whatever the fold does with the path, or why it refuses it. What the agent changed is what its side - the file
/// <paramref name="After"/> names, or the link <see cref="Link"/> does - holds otherwise than <paramref name="Before"/>,
/// and nothing the main tree did.
/// </summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="Before">
/// What both trees held there: what the agent was last handed or folded, or its base's entry where it shares nothing for
/// the path; null where neither held a file, and where the path is <see cref="Unread"/>.
/// </param>
/// <param name="After">The file the agent's worktree holds there; null where it holds none or a link, and where the path is <see cref="Unread"/>.</param>
internal sealed record AgentOwnPath(string Path, TwoChangeAncestor? Before, FileIdentity? After)
{
    /// <summary>What the symbolic link the agent's worktree holds there names, as git stores it; null where it holds none.</summary>
    public string? Link { get; init; }

    /// <summary>
    /// Whether the main tree moved there too: it holds otherwise than <see cref="Before"/>, or something that cannot be
    /// read. What of the agent's change is not proved to stand apart from what the main tree made there may be either's,
    /// so neither is known to have made it.
    /// </summary>
    public bool MainMoved { get; init; }

    /// <summary>
    /// What the main tree holds there, where it moved (<see cref="MainMoved"/>) and the change is told by its sides; null
    /// where it holds no file, and where it did not move.
    /// </summary>
    public FileIdentity? Main { get; init; }

    /// <summary>
    /// Why the change cannot be told by comparing its sides, to follow the path: a link is at it or on the way to it in
    /// either tree, or in the agent's base, or the path is <see cref="Unread"/>. Null where both sides are files, or none.
    /// </summary>
    public string? Untold { get; init; }

    /// <summary>
    /// Whether the agent's worktree or its base cannot be read there as what git names - it is reached through a link above
    /// it, is a repository of its own, is spelt otherwise in one of them, or could not be read - so neither side is given.
    /// </summary>
    public bool Unread { get; init; }

    /// <summary>The path <paramref name="path"/>, which cannot be read as what git names there: <paramref name="why"/>.</summary>
    /// <param name="path">The path, as git names it.</param>
    /// <param name="why">Why not, to follow the path.</param>
    public static AgentOwnPath NotRead(string path, string why) => new(path, null, null) { MainMoved = true, Untold = why, Unread = true };
}

/// <summary>
/// What a step of a run told of an agent's own change before its refresh of the agent, or its move of the agent's base,
/// takes it in (<see cref="Flow.ItemChanges.TakingInAsync"/>). The verb's <c>--apply</c> is held to it, weighed again under
/// its holds, and records it there right before it writes anything: what is told is what is taken in, and what is never
/// taken in is never recorded.
/// </summary>
/// <param name="Instance">The step's instance.</param>
/// <param name="TakenIn">The paths its dry run takes in (<see cref="AgentPlanned.TakenIn"/>).</param>
/// <param name="Ids">The run's instances, as the engine holds them: what was told is kept as one of the work item it names among them.</param>
internal sealed record AgentOwnTold(string Instance, IReadOnlyList<string> TakenIn, Flow.FlowInstanceTree Ids)
{
    /// <summary>The agent's own change of those paths, as a fold weighs it, with the sides it was told from; null where it could not be weighed.</summary>
    public IReadOnlyList<AgentOwnPath>? Own { get; init; } = [];

    /// <summary>What was told of it; null where there was none, and where it could not be weighed.</summary>
    public Flow.FlowOwnChanges? Changes { get; init; }
}

/// <summary>
/// An anchor registry the rows an agent filed change, as its fold applies them: never a file the agent wrote, so its sides
/// are the main tree's file as the rows were weighed, and that file with them applied.
/// </summary>
/// <param name="Path">The registry, as git names it.</param>
/// <param name="Before">The file as the rows were weighed.</param>
/// <param name="After">The text the rows leave it holding.</param>
internal sealed record AgentOwnRegistry(string Path, FileIdentity Before, string After);
