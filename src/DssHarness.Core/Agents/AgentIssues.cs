namespace DssHarness.Core.Agents;

/// <summary>
/// What an agent says of an issue the repository keeps for later, each field named for what it means and for nothing of
/// how or where the repository keeps it. Filing one gives its title, its problem, what remains and its priority;
/// changing one gives only what changes.
/// </summary>
public sealed record AgentIssueFields
{
    /// <summary>The issue in one short sentence, which its id is made of.</summary>
    public string? Title { get; init; }

    /// <summary>What is wrong, or what is put off.</summary>
    public string? Problem { get; init; }

    /// <summary>What is left to do to be done with it.</summary>
    public string? Remaining { get; init; }

    /// <summary>How much it matters: one of <see cref="Anchors.AnchorPriority.Bands"/>.</summary>
    public string? Priority { get; init; }

    /// <summary>The named thing in the way of doing it now; given with <see cref="LiftedBy"/> or not at all.</summary>
    public string? InTheWay { get; init; }

    /// <summary>What would lift what is in the way; given with <see cref="InTheWay"/> or not at all.</summary>
    public string? LiftedBy { get; init; }

    /// <summary>Whether it was there before this run's work, which only writes it down.</summary>
    public bool? WasThereBefore { get; init; }

    /// <summary>Where it is: a file, a declaration in one.</summary>
    public IReadOnlyList<string> Places { get; init; } = [];

    /// <summary>The issues it has to do with, by id.</summary>
    public IReadOnlyList<string> RelatesTo { get; init; } = [];

    /// <summary>Of a change alone: why an issue that is closed is open again.</summary>
    public string? OpenAgain { get; init; }

    /// <summary>Whether it says nothing at all.</summary>
    internal bool IsEmpty
        => Title is null && Problem is null && Remaining is null && Priority is null && InTheWay is null && LiftedBy is null && WasThereBefore is null && OpenAgain is null
            && Places.Count == 0 && RelatesTo.Count == 0;

    /// <summary>Whether <paramref name="other"/> says the same, member by member.</summary>
    /// <param name="other">The other.</param>
    internal bool Same(AgentIssueFields other)
        => Title == other.Title
            && Problem == other.Problem
            && Remaining == other.Remaining
            && Priority == other.Priority
            && InTheWay == other.InTheWay
            && LiftedBy == other.LiftedBy
            && (WasThereBefore ?? false) == (other.WasThereBefore ?? false)
            && Places.SequenceEqual(other.Places, StringComparer.Ordinal)
            && RelatesTo.SequenceEqual(other.RelatesTo, StringComparer.Ordinal);
}

/// <summary>
/// What one call said of an issue: exactly one of what it filed, what it changed and how it closed it. An agent's record of
/// its issues keeps these and nothing made of them, so an issue can be kept wherever issues are: where it is a row of a
/// registry, the row is made of them onto the registry's own as it stands (<see cref="Anchors.ComposedIssue"/>).
/// </summary>
public sealed record AgentIssueSaid
{
    /// <summary>The issue as it was filed, whole.</summary>
    public AgentIssueFields? Filed { get; init; }

    /// <summary>The agent that filed the same issue first, whose fold had not taken it, where this one is kept for it; null for every other.</summary>
    public string? KeptFor { get; init; }

    /// <summary>What a change of it gave.</summary>
    public AgentIssueFields? Changed { get; init; }

    /// <summary>How it was closed.</summary>
    public AgentIssueClosed? Closed { get; init; }
}

/// <summary>How an issue was closed.</summary>
/// <param name="Done">What was done.</param>
/// <param name="ShownBy">What shows it.</param>
public sealed record AgentIssueClosed(string Done, string ShownBy);

/// <summary>What a call that files, changes or closes an issue came to.</summary>
/// <param name="Ok">Whether it was done.</param>
/// <param name="Text">What was done, or every reason it was not.</param>
public sealed record AgentIssueAnswer(bool Ok, string Text)
{
    /// <summary>
    /// The issue the call is about: filed by it, or there already - in the registries, or filed by an agent of the run - and
    /// so not filed again; null where it was refused for what it says.
    /// </summary>
    public string? Id { get; init; }
}

/// <summary>
/// The issues the repository keeps for later, as one agent files, changes, closes and looks them up: what the runtime's
/// <c>file_issue</c>, <c>amend_issue</c> and <c>close_issue</c> hand their calls to. What a call writes is the agent's
/// own until its work is folded, and goes nowhere where its work is dropped.
/// </summary>
public interface IAgentIssues
{
    /// <summary>Files a new issue, or says every reason it is not filed.</summary>
    /// <param name="fields">What the agent says of it.</param>
    /// <param name="cancellationToken">Stops it before anything is written.</param>
    Task<AgentIssueAnswer> FileAsync(AgentIssueFields fields, CancellationToken cancellationToken);

    /// <summary>
    /// Every reason an issue would not be filed as <paramref name="fields"/> say it, in the fields' words - or not added to the
    /// one of its title that is there, opened again where that one is closed; none where it would be. Nothing is kept.
    /// </summary>
    /// <param name="fields">What would be said of it.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    Task<IReadOnlyList<string>> RefusalsAsync(AgentIssueFields fields, CancellationToken cancellationToken);

    /// <summary>
    /// Changes an issue: one the agent filed and no fold took is said anew, any other only added to; and opens one that is
    /// closed again, where the change says why (<see cref="AgentIssueFields.OpenAgain"/>).
    /// </summary>
    /// <param name="id">The issue.</param>
    /// <param name="change">What changes; its title never does.</param>
    /// <param name="cancellationToken">Stops it before anything is written.</param>
    Task<AgentIssueAnswer> AmendAsync(string id, AgentIssueFields change, CancellationToken cancellationToken);

    /// <summary>Closes an issue the agent's work finishes, which counts once that work is folded.</summary>
    /// <param name="id">The issue.</param>
    /// <param name="done">What was done.</param>
    /// <param name="shownBy">What shows it.</param>
    /// <param name="cancellationToken">Stops it before anything is written.</param>
    Task<AgentIssueAnswer> CloseAsync(string id, string done, string shownBy, CancellationToken cancellationToken);

    /// <summary>Every issue the repository keeps, then each this run's agents filed that no fold took yet, a line each.</summary>
    /// <param name="text">What an issue holds, case folded; null for every one.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    Task<IReadOnlyList<string>> LinesAsync(string? text, CancellationToken cancellationToken);
}
