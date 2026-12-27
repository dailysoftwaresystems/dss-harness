using System.Collections.Concurrent;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// What a worktree needs: how much of the disk it takes (<see cref="OnDiskAsync"/>), which a run asks before it makes one for an agent
/// (<see cref="AgentTreeRooms"/>), and what it must leave room for below it within this machine's path limit: the one owner the check that makes a
/// worktree and a run's start check both ask, so a run that passes its start never fails on a worktree it needs.
/// </summary>
/// <remarks>
/// Two things lie below a tree: the files the repository tracks, which the tree holds from the moment it is made, and,
/// where a leg builds on this machine, the build in it. Each is reckoned as what hangs off the tree after the one
/// separator the budget counts itself (<see cref="Platform.IPathBudget.Check"/>), and the deeper of the two is what the
/// tree needs.
/// </remarks>
public static class WorktreeRoom
{
    /// <summary>
    /// How many characters a build on this machine adds below a tree it builds in: <c>build/&lt;variant&gt;/</c> for the
    /// longest variant among the legs this machine builds, and below that <c>worktrees.pathBudgetReserve</c>, the longest
    /// path a build of the project makes there; nothing where this machine builds no leg, for then no build is coming
    /// below the tree and the reserve guesses at nothing.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="reserve">The reserve to count in place of the configured one, which asks what another would come to.</param>
    /// <remarks>
    /// The build directory is counted here rather than folded into the reserve, because the harness knows every
    /// variant's name and the reserve could only guess at one: when build directories came to be keyed by variant, a
    /// reserve measured below the build directory stopped covering the directory itself, and the check believed it had
    /// twenty characters to spare where it had four. A leg builds here when it names no host of its own and its
    /// operating system is this machine's (<see cref="LegTrees.BuildsHere"/>); one that names a host builds there,
    /// whatever its os says. Every such leg is counted, whichever step names it, for a worktree is made before anything
    /// says which legs its work will build.
    /// </remarks>
    public static int ForBuilds(HarnessConfig config, string platformKey, int? reserve = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformKey);

        var longest = config.Legs.Values
            .Where(leg => LegTrees.BuildsHere(leg, platformKey))
            .Select(leg => VariantKey.For(config, leg, platformKey).DirectoryName.Length)
            .DefaultIfEmpty(-1)
            .Max();

        // A separator between 'build' and the variant, and one after the variant. The one before 'build' joins the tree
        // to what lies below it, which the budget counts itself.
        return longest < 0 ? 0 : VariantKey.BuildRootName.Length + longest + 2 + (reserve ?? config.Worktrees.PathBudgetReserve);
    }

    /// <summary>
    /// The longest path, relative to the tree, of a file the repository tracks at <paramref name="commit"/>: what a tree
    /// made there holds before anything is built in it, and what every copy of it holds too.
    /// </summary>
    /// <param name="gitClient">Lists the commit's files.</param>
    /// <param name="fileSystem">Finds the main checkout's submodules, which an agent's tree holds too.</param>
    /// <param name="checkout">A checkout of the repository that holds the commit.</param>
    /// <param name="commit">The commit the tree is made at, as <see cref="IGitClient.ResolveCommitAsync"/> returns one.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <param name="agents">Whether the tree is an agent's, which holds the submodules the commit names; a person's worktree holds none until they bring them.</param>
    /// <exception cref="Results.HarnessException">git could not list the commit's files.</exception>
    public static async Task<int> ForFilesAsync(IGitClient gitClient, IFileSystem fileSystem, string checkout, string commit, CancellationToken cancellationToken, bool agents = true)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        // A commit's files are what its id names, whichever tree asks: an engine's session lists each commit once, for
        // every tree it makes at it (EngineSession).
        var measured = Execution.EngineSession.Of(() => new Measured());

        if (measured is not null && measured.TryGetValue((commit, agents), out var known))
        {
            return known;
        }

        var files = await gitClient.ListFilesAtCommitAsync(checkout, commit, cancellationToken).ConfigureAwait(false);
        var deepest = files.Select(file => file.Text.Length).DefaultIfEmpty(0).Max();

        // An agent's tree holds the submodules the commit names too (AgentSubmodules).
        if (agents && files.Any(file => file.Text == AgentSubmodules.FileName))
        {
            deepest = Math.Max(deepest, (await new AgentSubmodules(gitClient, fileSystem).MeasureAsync(checkout, commit, cancellationToken).ConfigureAwait(false)).Longest);
        }

        if (measured is not null)
        {
            measured[(commit, agents)] = deepest;
        }

        return deepest;
    }

    /// <summary>
    /// What a tree made at <paramref name="commit"/> takes of the disk: what git writes into it, and of how many files nothing here says
    /// the size (<see cref="IGitClient.SizeOfCheckOutAsync"/>). An agent's tree
    /// borrows the main checkout's objects, so none of the repository's history is copied with it; what is built in it is its legs' to
    /// ask room for, as each is admitted (<see cref="LegRoom"/>).
    /// </summary>
    /// <param name="gitClient">Says how large the commit's files are.</param>
    /// <param name="fileSystem">Finds the main checkout's submodules, which an agent's tree holds too.</param>
    /// <param name="checkout">The main checkout, whose sparse patterns the tree has.</param>
    /// <param name="commit">The commit the tree is made at, as <see cref="IGitClient.ResolveCommitAsync"/> returns one.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <exception cref="Results.HarnessException">git could not list the commit's files.</exception>
    public static async Task<GitCheckOutSize> OnDiskAsync(IGitClient gitClient, IFileSystem fileSystem, string checkout, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var size = await gitClient.SizeOfCheckOutAsync(checkout, commit, cancellationToken).ConfigureAwait(false);

        return size.NamesSubmodules
            ? size with { Bytes = size.Bytes + (await new AgentSubmodules(gitClient, fileSystem).MeasureAsync(checkout, commit, cancellationToken).ConfigureAwait(false)).Bytes }
            : size;
    }

    /// <summary>The deepest path of each commit an engine's session listed, by the commit's id and whether an agent's tree is made at it.</summary>
    private sealed class Measured() : ConcurrentDictionary<(string Commit, bool Agents), int>;
}
