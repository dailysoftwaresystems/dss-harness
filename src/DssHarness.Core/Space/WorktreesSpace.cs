using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// A repository's worktrees below its worktrees root, each weighed by the very checks its deletion makes
/// (<see cref="IWorktreeService.MeasureDeletionAsync"/>) and removed by that deletion, never forced: uncommitted work, commits no
/// branch keeps and evidence keep one here as they keep it from <c>delete-worktree</c>.
/// </summary>
/// <param name="worktrees">Lists, weighs and deletes them.</param>
/// <param name="fileSystem">Measures them.</param>
public sealed class WorktreesSpace(IWorktreeService worktrees, IFileSystem fileSystem)
{
    /// <summary>Each worktree of the repository at <paramref name="repository"/>.</summary>
    /// <param name="repository">The repository's main checkout.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">The worktrees could not be listed.</exception>
    public async Task<IReadOnlyList<SpaceItem>> FindAsync(string repository, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var items = new List<SpaceItem>();

        foreach (var worktree in await worktrees.ListAsync(repository, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var measure = rules.Measures.Of(fileSystem, worktree.Path, cancellationToken);
            var held = await HoldingAsync(repository, worktree.Name, cancellationToken).ConfigureAwait(false);
            var item = new SpaceItem(
                repository,
                SpaceKind.Worktree,
                worktree.Path,
                $"worktree {worktree.Name}, with all that is kept in it",
                measure.Bytes,
                measure.LastWrittenUtc,
                SpaceStanding.InUse,
                held ?? "its work is committed and kept by a branch")
            {
                Unread = measure.Unread,
                Name = worktree.Name,
                Tree = repository,
            };

            items.Add(held is null ? rules.Weighed(item) : item);
        }

        return items;
    }

    /// <summary>Deletes the worktree <paramref name="item"/> is, where every check of its deletion passes still.</summary>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="cancellationToken">Stops the deletion.</param>
    public async Task<SpaceRemoval> RemoveAsync(SpaceItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (await HoldingAsync(item.Repository, item.Name!, cancellationToken).ConfigureAwait(false) is { } held)
        {
            return new SpaceRemoval(item, Gone: false, held);
        }

        var deleted = await worktrees.DeleteAsync(item.Repository, item.Name!, force: false, deleteEvidence: false, cancellationToken: cancellationToken).ConfigureAwait(false);

        return deleted.Succeeded ? new SpaceRemoval(item, Gone: true, Why: null) : new SpaceRemoval(item, Gone: false, deleted.Outcome.Message.TrimEnd('.'));
    }

    /// <summary>What keeps the worktree, in the words of the check that would refuse its deletion; <see langword="null"/> where none would.</summary>
    private async Task<string?> HoldingAsync(string repository, string name, CancellationToken cancellationToken)
    {
        // An agent's work is folded before its tree goes, by the command that deletes the agent.
        if (WorktreeAddress.AgentAddress(name) is { } agent)
        {
            return $"it is an agent's: '{Hosts.ToolPackage.Command} {Orchestration.AgentService.DeleteCommand} {agent.Orchestrator} {agent.Agent}' folds its work first";
        }

        try
        {
            return (await worktrees.MeasureDeletionAsync(repository, name, deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken).ConfigureAwait(false))?.Message.TrimEnd('.');
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return $"whether it may go is not told: {ex.Message.TrimEnd('.')}";
        }
    }
}
