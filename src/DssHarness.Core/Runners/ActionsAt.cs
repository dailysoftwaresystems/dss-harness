using DssHarness.Core.Repository;

namespace DssHarness.Core.Runners;

/// <summary>
/// Where a runner's actions are read from: a tree's actions directory, as it stands, or the actions directory of a commit
/// written out (<see cref="CommittedHarness.ActionsDirectory"/>) with that commit - each link of it on the way followed as
/// the tree's reader follows one on the disk (<see cref="CommittedHarness.ActionAt"/>), and each refusal naming the
/// commit's file (<see cref="CommittedHarness.Named"/>). The one value every reader of an action takes
/// (<see cref="ActionPath.Resolve"/>, <see cref="IActionFileParser.LoadAsync"/>), made by its makers alone, so a directory
/// is never paired by hand with a commit it is not of.
/// </summary>
public sealed class ActionsAt
{
    private ActionsAt(string directory, CommittedHarness? committed)
    {
        Directory = directory;
        Committed = committed;
    }

    /// <summary>The directory action directories live in.</summary>
    public string Directory { get; }

    /// <summary>The commit written out the actions are read from; null in the tree.</summary>
    public CommittedHarness? Committed { get; }

    /// <summary>A tree's actions directory, read as it stands.</summary>
    /// <param name="directory">The directory action directories live in.</param>
    public static ActionsAt Tree(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return new ActionsAt(directory, committed: null);
    }

    /// <summary>The actions directory of a commit written out, read as the commit holds it.</summary>
    /// <param name="committed">The commit, written out.</param>
    public static ActionsAt Commit(CommittedHarness committed)
    {
        ArgumentNullException.ThrowIfNull(committed);

        return new ActionsAt(committed.ActionsDirectory, committed);
    }

    /// <summary>
    /// The actions of <paramref name="committed"/> where a commit is given - a leg tool's run reads them so - and the tree's
    /// <paramref name="tree"/> otherwise.
    /// </summary>
    /// <param name="tree">The tree's actions directory.</param>
    /// <param name="committed">The commit written out, or none.</param>
    public static ActionsAt Of(string tree, CommittedHarness? committed) => committed is null ? Tree(tree) : Commit(committed);
}
