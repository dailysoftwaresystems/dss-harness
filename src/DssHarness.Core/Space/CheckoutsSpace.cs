using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// Whole checkouts: a repository itself, and each worktree git records of it that this tool did not make. Either may go only
/// where nothing is lost with it: nothing uncommitted, no commit it alone holds, no stash, and for a repository no worktree of it,
/// no other that borrows its objects, and nothing git ignores that no build makes again. A repository is never recommended: only its
/// person knows whether they are done with it.
/// </summary>
/// <param name="git">Asks what each holds.</param>
/// <param name="fileSystem">Measures and removes them.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Where an inspection's warnings are said.</param>
/// <param name="loss">Says what would be lost with a repository.</param>
public sealed class CheckoutsSpace(IGitClient git, IFileSystem fileSystem, IHostPlatform platform, IHarnessOutput output, RepositoryLoss loss)
{
    private readonly WorktreeInspector _inspector = new(git, fileSystem, platform, output);

    /// <summary>Each worktree git records of the repository at <paramref name="repository"/> that this tool did not make.</summary>
    /// <param name="repository">The main checkout.</param>
    /// <param name="items">What is listed of it: the worktrees this tool made, which are none of these, and what a build or a run makes again.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">git could not list them.</exception>
    public async Task<IReadOnlyList<SpaceItem>> WorktreesAsync(string repository, IReadOnlyList<SpaceItem> items, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var known = items.Where(item => item.Kind == SpaceKind.Worktree).Select(item => item.Path).ToHashSet(StringComparer.FromComparison(platform.PathComparison));
        var found = new List<SpaceItem>();

        foreach (var worktree in await RecordedAsync(repository, cancellationToken).ConfigureAwait(false))
        {
            // One whose folder is gone takes no room; an agent's of this tool is its own command's to delete.
            if (worktree.IsMain || known.Contains(worktree.Path) || !fileSystem.IsDirectoryOrUnlooked(worktree.Path))
            {
                continue;
            }

            var measure = rules.Measures.Of(fileSystem, worktree.Path, cancellationToken);
            var held = await HeldAsync(() => WorktreeHoldsAsync(repository, worktree.Path, items, cancellationToken)).ConfigureAwait(false);

            // They stay with the branch, in the repository; said, for the person may want them on a remote first.
            var local = worktree.Commit is { } commit
                ? await git.CountRepositoryCommitsAsync(Path.Combine(repository, ".git"), [commit, "--not", "--remotes"], cancellationToken).ConfigureAwait(false)
                : 0;
            var item = new SpaceItem(
                repository,
                SpaceKind.GitWorktree,
                worktree.Path,
                $"git worktree {(worktree.Branch is { } branch ? $"on branch {branch}" : "on no branch")}{(local > 0 ? $" with {Count(local, "commit")} on no remote" : string.Empty)}, which this tool did not make",
                measure.Bytes,
                measure.LastWrittenUtc,
                SpaceStanding.InUse,
                held ?? "its work is committed and kept by a branch")
            {
                Unread = measure.Unread,
                Tree = repository,
            };

            found.Add(held is null ? rules.Weighed(item) : item);
        }

        return found;
    }

    /// <summary>Where the worktrees git records of <paramref name="repository"/> lie, those whose folder is there.</summary>
    /// <param name="repository">The main checkout.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">git could not list them.</exception>
    public async Task<IReadOnlyList<string>> TreesAsync(string repository, CancellationToken cancellationToken)
        => [.. (await RecordedAsync(repository, cancellationToken).ConfigureAwait(false)).Where(worktree => !worktree.IsMain && fileSystem.IsDirectoryOrUnlooked(worktree.Path)).Select(worktree => worktree.Path)];

    /// <summary>The worktrees git records of <paramref name="repository"/>, asked of git only where it keeps a record of any: most repositories have none.</summary>
    private async Task<IReadOnlyList<GitWorktree>> RecordedAsync(string repository, CancellationToken cancellationToken)
        => fileSystem.IsDirectoryOrUnlooked(Path.Combine(repository, ".git", "worktrees"))
            ? (await git.ListWorktreesAsync(repository, cancellationToken).ConfigureAwait(false)).EachPlaced()
            : [];

    /// <summary>The repository at <paramref name="repository"/> as one item, whole.</summary>
    /// <param name="repository">Its main checkout.</param>
    /// <param name="items">What is listed of it, which may hold it, and which a build or a run makes again.</param>
    /// <param name="rules">What the listing measured already.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    public async Task<SpaceItem> RepositoryAsync(string repository, IReadOnlyList<SpaceItem> items, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(rules);

        var held = items.FirstOrDefault(item => item.Standing == SpaceStanding.InUse) is { } inUse
            ? $"'{inUse.Path}' in it cannot go: {inUse.Why}"
            : await HeldAsync(() => RepositoryHoldsAsync(repository, items, rules.Measures, cancellationToken)).ConfigureAwait(false);

        // What cannot be chosen is not weighed: a checkout people work in may hold millions of files, and nobody frees them by it.
        var measure = held is null ? rules.Measures.Of(fileSystem, repository, cancellationToken) : new FolderMeasure(null, null, null);

        string? behind = null;

        if (held is null)
        {
            held = await HeldAsync(async () =>
            {
                behind = await loss.LeftBehindAsync(repository, cancellationToken).ConfigureAwait(false);
                return null;
            }).ConfigureAwait(false);
        }

        return new SpaceItem(
            repository,
            SpaceKind.Repository,
            repository,
            "the whole repository",
            measure.Bytes,
            measure.LastWrittenUtc,
            held is null ? SpaceStanding.Listed : SpaceStanding.InUse,
            held ?? "nothing in it is uncommitted and a remote has its every commit, as its last fetch or push told; "
                + (behind is null ? string.Empty : $"{behind}, would go with it; ")
                + "a repository outside this list that borrows its objects cannot be seen, and would lose them; only you know whether you are done with it")
        {
            Unread = measure.Unread,
            Tree = repository,
        };
    }

    /// <summary>Removes the worktree <paramref name="item"/> is, where nothing would be lost with it still, and git's record of it.</summary>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="itemsNow">What it holds now, looked for again.</param>
    /// <param name="cancellationToken">Stops the removal before it begins.</param>
    public async Task<SpaceRemoval> RemoveWorktreeAsync(SpaceItem item, IReadOnlyList<SpaceItem> itemsNow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (await HeldAsync(() => WorktreeHoldsAsync(item.Repository, item.Path, itemsNow, cancellationToken)).ConfigureAwait(false) is { } held)
        {
            return new SpaceRemoval(item, Gone: false, held);
        }

        if (Removed(item) is { Gone: false } left)
        {
            return left;
        }

        // Its files gone, git's own removal clears the record alone, of this one.
        var cleared = await git.RunAsync(item.Repository, ["worktree", "remove", item.Path], cancellationToken: CancellationToken.None).ConfigureAwait(false);

        return new SpaceRemoval(item, Gone: true, cleared.Succeeded ? null : $"git keeps its record until 'git worktree prune': {cleared.StandardError.Trim().TrimEnd('.')}");
    }

    /// <summary>Removes the repository <paramref name="item"/> is, where nothing would be lost with it still.</summary>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="itemsNow">What it holds now, looked for again.</param>
    /// <param name="rules">What was measured as it was looked for.</param>
    /// <param name="borrowers">The other repositories known, of which none may borrow its objects.</param>
    /// <param name="cancellationToken">Stops the removal before it begins.</param>
    public async Task<SpaceRemoval> RemoveRepositoryAsync(SpaceItem item, IReadOnlyList<SpaceItem> itemsNow, SpaceRules rules, IEnumerable<string> borrowers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(borrowers);

        if (!fileSystem.IsDirectoryOrUnlooked(item.Path))
        {
            return new SpaceRemoval(item, Gone: false, "it was not there any more");
        }

        var comparer = StringComparer.FromComparison(platform.PathComparison);
        string? borrower = null;
        var unread = await HeldAsync(() =>
        {
            string[] places = [item.Path, fileSystem.ResolveLinks(item.Path)];

            borrower = borrowers.FirstOrDefault(other => !comparer.Equals(other, item.Path)
                && loss.BorrowedBy(other).Any(objects => places.Any(place => PathContainment.IsStrictlyInside(place, objects, platform.PathComparison))));
            return Task.FromResult<string?>(null);
        }).ConfigureAwait(false);
        var held = itemsNow.FirstOrDefault(now => now.Standing == SpaceStanding.InUse) is { } inUse ? $"'{inUse.Path}' in it cannot go: {inUse.Why}"
            : unread ?? (borrower is not null ? Lent(borrower) : null)
            ?? await HeldAsync(() => RepositoryHoldsAsync(item.Path, itemsNow, rules.Measures, cancellationToken)).ConfigureAwait(false);

        return held is null ? Removed(item) : new SpaceRemoval(item, Gone: false, held);
    }

    /// <summary>Why a repository whose objects <paramref name="borrower"/> borrows cannot go.</summary>
    /// <param name="borrower">The other repository.</param>
    public static string Lent(string borrower) => $"'{borrower}' borrows its objects, and would lose them";

    private SpaceRemoval Removed(SpaceItem item)
    {
        var parent = Path.GetDirectoryName(item.Path);

        if (parent is null || fileSystem.IsLink(item.Path))
        {
            return new SpaceRemoval(item, Gone: false, "a link stands in its place now");
        }

        try
        {
            var aside = RemovalAside.Of(item.Path);

            // Moved whole or not at all: where a program holds a file of it on Windows, nothing of it goes.
            UnfollowedFiles.Move(fileSystem, parent, item.Path, aside, replace: false);
            _ = BuildDirectoryRemoval.DeleteCounting(fileSystem, parent, aside);
            return new SpaceRemoval(item, Gone: true, Why: null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new SpaceRemoval(item, Gone: false, ex.Message.TrimEnd('.'));
        }
    }

    private async Task<string?> WorktreeHoldsAsync(string repository, string path, IReadOnlyList<SpaceItem> items, CancellationToken cancellationToken)
    {
        if (await git.GetLocationAsync(path, cancellationToken).ConfigureAwait(false) is not { Prefix.Length: 0 } location)
        {
            return "git reads no worktree there";
        }

        var found = await _inspector
            .FindAsync(repository, path, new WorktreeIdentity(WorktreeMembership.OfThisRepository, location.GitDirectory), hostCopies: [], cancellationToken)
            .ConfigureAwait(false);

        return Said(
        [
            found.Changes.Count > 0 ? $"{Count(found.Changes.Count, "changed file")} not committed" : null,
            found.Commits > 0 ? $"{Count(found.Commits, "commit")} on no branch or tag" : null,
            found.Submodules.Count > 0 ? $"work kept nowhere else in {Count(found.Submodules.Count, "submodule")}" : null,
            found.LockReason is { } reason ? $"a lock of git's{(reason.Length > 0 ? $" ('{reason}')" : string.Empty)}" : null,
            found.MovedFrom is { } from ? $"git's record of it names '{from}'" : null,
            await loss.IgnoredAsync(path, items, cancellationToken).ConfigureAwait(false),
            .. await loss.OfSubmodulesAsync(path, location.GitDirectory, items, histories: false, cancellationToken).ConfigureAwait(false)
        ]);
    }

    private async Task<string?> RepositoryHoldsAsync(string repository, IReadOnlyList<SpaceItem> items, FolderMeasures measures, CancellationToken cancellationToken)
    {
        // git's own, and an agent's that lies elsewhere and borrows its objects from here.
        var worktrees = (await RecordedAsync(repository, cancellationToken).ConfigureAwait(false)).Where(worktree => !worktree.IsMain && fileSystem.IsDirectoryOrUnlooked(worktree.Path)).Select(worktree => worktree.Path)
            .Concat(items.Where(item => item.Kind == SpaceKind.Worktree && !PathContainment.IsStrictlyInside(repository, item.Path, platform.PathComparison)).Select(item => item.Path))
            .Distinct(StringComparer.FromComparison(platform.PathComparison))
            .Count();

        return Said([.. await loss.OfAsync(repository, items, measures, cancellationToken).ConfigureAwait(false), worktrees > 0 ? $"{Count(worktrees, "worktree")} of it" : null]);
    }

    private static string? Said(params string?[] held) => held.OfType<string>().ToList() is { Count: > 0 } all ? $"it holds {ReportText.Listed(all, "and")}" : null;

    private static string Count(int count, string what) => $"{count.ToString(CultureInfo.InvariantCulture)} {what}{(count == 1 ? string.Empty : "s")}";

    /// <summary>What <paramref name="look"/> found it holds, or that it could not be told, which holds it too.</summary>
    private static async Task<string?> HeldAsync(Func<Task<string?>> look)
    {
        try
        {
            return await look().ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return $"whether it holds work is not told: {ex.Message.TrimEnd('.')}";
        }
    }
}
