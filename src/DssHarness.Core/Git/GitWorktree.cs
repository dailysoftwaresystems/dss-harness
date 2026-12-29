using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>One entry of <c>git worktree list</c> whose place every reader can tell.</summary>
/// <param name="Path">
/// Absolute path of the worktree's root, as git resolves it - symbolic links followed - made whole by the one reading of a
/// directory (<see cref="PlatformPaths.MadeWhole"/>), in the platform's own separator form with no separator after it.
/// An entry that reading makes none of is no <see cref="GitWorktree"/> at all, but an <see cref="UnplacedWorktree"/>.
/// </param>
/// <param name="Commit">Commit the worktree is checked out at, or <see langword="null"/> when git reports none.</param>
/// <param name="Branch">Branch name, or <see langword="null"/> when detached.</param>
/// <param name="IsMain">Whether this is the main worktree rather than a linked one.</param>
/// <param name="IsBare">Whether this entry is a bare repository, which has no checkout at all.</param>
public sealed record GitWorktree(string Path, string? Commit, string? Branch, bool IsMain, bool IsBare)
{
    /// <summary>
    /// Why the worktree is locked: empty when it was locked without a reason, and
    /// <see langword="null"/> when it is not locked.
    /// </summary>
    public string? LockReason { get; init; }

    /// <summary>
    /// The worktree's root as git printed it - never trimmed, for a name may end in a space - which every word said of it
    /// names.
    /// </summary>
    public string Spelled { get; init; } = Path;
}

/// <summary>
/// One entry of <c>git worktree list</c> no reader can tell the place of: as git printed it, never trimmed into another
/// place, and why - it is no whole path, read from wherever each program reading it starts, or a form Windows reads as
/// another place, as <c>C:/w/feat </c>, whose <c>.git</c> a program joining the name reads in the directory <c>feat </c>
/// while Windows reads the directory itself as <c>C:\w\feat</c>. It holds no path, so no reader can act on one.
/// </summary>
/// <param name="Spelled">The worktree's root as git printed it.</param>
/// <param name="Why">Why no reader can tell it, in <see cref="PlatformPaths.WhyNotWhole"/>'s words.</param>
public sealed record UnplacedWorktree(string Spelled, string Why)
{
    /// <summary>
    /// How a person puts it right, fitting why (<see cref="GitPlaceRemedy.Moving"/>): moved by <c>git worktree move</c> to a
    /// directory every reader can tell, where it is a whole path no reader can tell.
    /// </summary>
    public string Remedy => GitPlaceRemedy.Moving("that worktree, by git worktree move,").For(Spelled);

    /// <summary>
    /// What is said of it as listed among the worktrees of <paramref name="tree"/>, in the one shape of such a refusal
    /// (<see cref="PlatformPaths.Untold"/>): the worktree as git printed it, why, and what no one can do therefore.
    /// </summary>
    /// <param name="tree">The tree whose worktrees git listed.</param>
    /// <param name="so">What no one can do therefore.</param>
    public string Untold(string tree, string so = PlatformPaths.NoPlaceTold)
        => PlatformPaths.Untold($"git lists the worktree '{Spelled}' of '{tree}'", Why, so);

    /// <summary>
    /// What every reader of the list that says it, or refuses it, says: <see cref="Untold"/>, then the remedy after a
    /// semicolon (<see cref="Remedy"/>) - one sentence, ending in a full stop, which a caller may follow with its own.
    /// </summary>
    /// <param name="tree">The tree whose worktrees git listed.</param>
    public string Said(string tree) => $"{Untold(tree)}; {Remedy}.";
}

/// <summary>
/// git's list of the worktrees of <paramref name="Tree"/> (<see cref="IGitClient.ListWorktreesAsync"/>), each in git's
/// order, the main worktree first: those whose place every reader can tell apart from those it cannot. The one owner of
/// the rule that a linked worktree no reader can tell is refused, or said, by name and remedy - never acted on, never
/// trimmed into another place, and never hiding the rest from a reader that says it.
/// </summary>
/// <param name="Tree">The tree whose worktrees git listed, which every word said of one names.</param>
/// <param name="Placed">Each worktree whose place every reader can tell, the main one first where it is one.</param>
/// <param name="Unplaced">Each linked worktree git lists that no reader can tell.</param>
public sealed record GitWorktreeList(string Tree, IReadOnlyList<GitWorktree> Placed, IReadOnlyList<UnplacedWorktree> Unplaced)
{
    /// <summary>
    /// The main worktree where no reader can tell it, or <see langword="null"/>: <see cref="IGitClient.GetMainWorktreeAsync(string, CancellationToken)"/>'s
    /// to refuse, and no reader of the list acts on it.
    /// </summary>
    public UnplacedWorktree? UnplacedMain { get; init; }

    /// <summary>
    /// Whether the places were read from the repository's records by the tool, no git asked, as where an isolated agent's work
    /// writes its git directory (<see cref="LinkedWorktrees"/>): places alone, on which nothing is deleted.
    /// </summary>
    public bool FromRecords { get; init; }

    /// <summary>
    /// What is said of every linked worktree no reader can tell, one sentence each (<see cref="UnplacedWorktree.Said"/>);
    /// <see langword="null"/> where every one is a place. A reader that says it keeps every placed one (<see cref="Placed"/>).
    /// </summary>
    public string? Said => Unplaced.Count == 0 ? null : string.Join(' ', Unplaced.Select(worktree => worktree.Said(Tree)));

    /// <summary>
    /// Every worktree git lists, each a place, for a reader that acts on the list as a whole - listing them, looking below a
    /// directory - where one no reader can tell may be among those it looks for: refused where any linked one is none,
    /// naming the first, why and how to move it (<see cref="UnplacedWorktree.Said"/>). A reader that looks for one worktree by
    /// its path is kept from it by none but that one (<see cref="Worktrees.WorktreeInspector.ListedAsync"/>).
    /// </summary>
    /// <exception cref="HarnessException">A linked worktree in it is no place (<see cref="GitFailure.Exit"/>).</exception>
    public IReadOnlyList<GitWorktree> EachPlaced()
        => Unplaced is [var untold, ..] ? throw GitFailure.Of(untold.Said(Tree)) : Placed;
}
