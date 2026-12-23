using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The one rule of what the directory at an agent's worktree path is to git: the agent commands work on it only where it
/// stands registered, and <c>list-orchestrator</c> says a live agent stands at its worktree only there.
/// </summary>
internal static class AgentWorktrees
{
    /// <summary>What the directory at an agent's worktree path is.</summary>
    public enum Standing
    {
        Registered,
        Gone,
        Husk,
        Foreign,
        Unreadable,

        /// <summary>A worktree git records at another place holding none now, as after the checkout was moved by hand.</summary>
        Moved,
    }

    /// <summary>What the directory at an agent's worktree path is, its git directory where it is a worktree, and why where it is not usable.</summary>
    public sealed record WorktreeStanding(Standing Kind, string? AdministrativeDirectory, string? Why)
    {
        /// <summary>The code a verb that needs the worktree ends in: a refusal, or that of what kept git or the disk from telling.</summary>
        public int Code { get; init; } = HarnessExit.Refused;
    }

    /// <summary>
    /// Why the worktree of <paramref name="record"/>'s agent at <paramref name="path"/> is reached through a link - one at the
    /// directory named for its orchestrator above it, or one at its own name, as the one rule of what stands on a worktree's
    /// way tells it (<see cref="WorktreeInspector.LinkOnTheWayTo"/>) - said as a refusal says it, where the link leads among
    /// it; null where none is. What a link there leads to is another name's, another orchestrator's agent's tree among it: no
    /// verb on the agent and no step of a run works in it or reads it (<see cref="StandingAsync"/>, <see cref="WorkedIn"/>).
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <param name="record">The agent's record, whose address the tree is at.</param>
    /// <param name="path">Where the worktree is.</param>
    /// <exception cref="IOException">What stands at a name could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    /// <exception cref="UntoldPathException">Where a link leads cannot be told past a place.</exception>
    public static string? ThroughALink(IFileSystem fileSystem, AgentRecord record, string path)
    {
        ArgumentNullException.ThrowIfNull(record);

        return WorktreeInspector.LinkOnTheWayTo(fileSystem, WorktreeAddress.Nested(record.Orchestrator, record.Name), path) switch
        {
            { Above: true, Path: var above } => $"'{above}', the directory it would be in, is {WorktreeInspector.SaidLink(fileSystem, above)}, and a worktree is never reached through a link",
            { Path: var link } => $"it is {WorktreeInspector.SaidLink(fileSystem, link)}, and a worktree is never reached through one",
            null => null,
        };
    }

    /// <summary>
    /// The worktree of <paramref name="record"/> that a step of a run works in or reads - at the path its record resolves
    /// under the worktrees root (<see cref="AgentRecord.WorktreePath"/>) - or null where its record places none; refused
    /// where it is reached through a link (<see cref="ThroughALink"/>), which a link put in a place during a run makes so,
    /// so no step is run in, nor reads, what the link leads to. The one way a step of the engine finds an agent's tree.
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <param name="record">The agent's record.</param>
    /// <param name="layout">The repository's layout, the main checkout's.</param>
    /// <exception cref="HarnessException">
    /// It is reached through a link (<see cref="HarnessExit.Refused"/>), its <see cref="HarnessException.Cause"/> naming the link
    /// alone, for a reader that goes on past it; or what stands at a name could not be told, in that failure's code
    /// (<see cref="KnownCauses.UnplacedInOtherWords"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">Where a link leads cannot be told past a place.</exception>
    public static string? WorkedIn(IFileSystem fileSystem, AgentRecord record, Repository.HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.WorktreePath(layout) is not { } path)
        {
            return null;
        }

        string? link;

        try
        {
            link = ThroughALink(fileSystem, record, path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Whether the worktree of agent '{record.Name}' of '{record.Orchestrator}', '{path}', is reached through a link could not be told: {why}");
        }

        // What failed, for a reader that goes on past it - a sync of the agent's view, what an item changed - says the link
        // alone; a step whose own work is in the tree ends on the whole refusal.
        var refused = $"No step works in or reads the worktree of agent '{record.Name}' of '{record.Orchestrator}', '{path}': {link}.";

        return link is null
            ? path
            : throw new HarnessException(HarnessExit.Refused, $"{refused} Nothing was run in it.") { Cause = refused };
    }

    /// <summary>What the directory at an agent's worktree path is to git; a path that cannot be looked at is never taken for one that is gone.</summary>
    /// <param name="fileSystem">Looks at the path.</param>
    /// <param name="inspector">Asks git.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="record">The agent's record, which says the kind of tree it was made with.</param>
    /// <param name="path">Where its worktree is.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    public static async Task<WorktreeStanding> StandingAsync(
        IFileSystem fileSystem,
        WorktreeInspector inspector,
        string mainCheckoutRoot,
        AgentRecord record,
        string path,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(inspector);
        ArgumentNullException.ThrowIfNull(record);

        try
        {
            // Asked first: what stands at the path behind a link, at its orchestrator's directory or at its own name, is another name's.
            if (ThroughALink(fileSystem, record, path) is { } link)
            {
                return new WorktreeStanding(Standing.Foreign, null, link);
            }

            switch (fileSystem.KindOf(path))
            {
                case PathKind.None:
                    return new WorktreeStanding(Standing.Gone, null, null);
                case PathKind.File:
                    return new WorktreeStanding(Standing.Foreign, null, "it is a file, not a directory");
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new WorktreeStanding(Standing.Unreadable, null, $"whether anything is there cannot be told: {ex.Message.TrimEnd('.')}") { Code = KnownCauses.UnplacedCode(ex) };
        }

        WorktreeIdentity identity;
        string? moved = null;

        try
        {
            identity = await inspector.IdentifyAsync(mainCheckoutRoot, WorktreeAddress.Nested(record.Orchestrator, record.Name), path, cancellationToken).ConfigureAwait(false);

            // A linked worktree git cannot open from its .git file may be one whose checkout was moved by hand: git's record of
            // it names where it was, and its work is all still in it.
            if (identity.Membership == WorktreeMembership.NotAWorktree && !record.OwnRepository && WorktreeInspector.HoldsOwnGit(fileSystem, path))
            {
                moved = await inspector.MovedFromAsync(mainCheckoutRoot, path, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return new WorktreeStanding(Standing.Unreadable, null, ex.Message) { Code = ex.ExitCode };
        }

        if (moved is not null)
        {
            return new WorktreeStanding(Standing.Moved, null, WorktreeInspector.SaidMoved(mainCheckoutRoot, path, moved));
        }

        // A husk is never read: a directory with no .git of its own is answered for by the main checkout that contains it,
        // whose HEAD and uncommitted changes would be read as the agent's. A tree is the agent's only as the kind its record
        // names: a repository of its own where the record says so, one of git's linked worktrees where an earlier version's
        // record says nothing - one of the other kind there is not the tree the agent was made with.
        return (identity.Membership, record.OwnRepository) switch
        {
            (WorktreeMembership.AgentRepository, true) or (WorktreeMembership.OfThisRepository, false) => new WorktreeStanding(Standing.Registered, identity.AdministrativeDirectory, null),
            (WorktreeMembership.OfThisRepository, true) => new WorktreeStanding(Standing.Foreign, null, "it is one of git's linked worktrees, and its record says it was made a repository of its own"),
            (WorktreeMembership.AgentRepository, false) => new WorktreeStanding(Standing.Foreign, null, "it is a repository of its own, and its record says it was made one of git's linked worktrees"),
            (WorktreeMembership.OfAnotherRepository, true) => new WorktreeStanding(Standing.Foreign, null, "it is a repository whose own configuration names no agent of this main checkout at its address, or which does not borrow this main checkout's objects"),
            (WorktreeMembership.OfAnotherRepository, false) => new WorktreeStanding(Standing.Foreign, null, "it is a repository of its own"),
            _ when WorktreeInspector.HoldsOwnGitOrUnlooked(fileSystem, path) => new WorktreeStanding(Standing.Unreadable, null, "its .git is there, and git cannot read the worktree from it"),
            _ => new WorktreeStanding(Standing.Husk, null, "it holds no .git of its own, and git answers for it with the main checkout"),
        };
    }
}
