using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;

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
    /// variant among the legs this machine builds that goes the deepest, and below that the longest path a build of it is counted to make
    /// there (<see cref="PathReserves"/>); nothing where this machine builds no leg, and for one that builds nothing, for then no build is
    /// coming below the tree.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    /// <remarks>
    /// The build directory is counted here rather than folded into the reserve, because the harness knows every
    /// variant's name and the reserve could only guess at one: when build directories came to be keyed by variant, a
    /// reserve measured below the build directory stopped covering the directory itself, and the check believed it had
    /// twenty characters to spare where it had four. A leg builds here when it names no host of its own and its
    /// operating system is this machine's (<see cref="LegTrees.BuildsHere"/>); one that names a host builds there,
    /// whatever its os says. Every such leg is counted, whichever step names it, for a worktree is made before anything
    /// says which legs its work will build.
    /// </remarks>
    public static DeepestBuild ForBuilds(HarnessConfig config, string platformKey, PathReserves reserves)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformKey);
        ArgumentNullException.ThrowIfNull(reserves);

        // A separator between 'build' and the variant, and one after the variant. The one before 'build' joins the tree
        // to what lies below it, which the budget counts itself.
        return config.Legs.Values
            .Where(leg => LegTrees.BuildsHere(leg, platformKey))
            .Select(leg => VariantKey.For(config, leg, platformKey))
            .Where(variant => variant.Buildable)
            .Select(variant => (variant.DirectoryName, Counted: reserves.For(variant)))
            .Select(build => new DeepestBuild(VariantKey.BuildRootName.Length + build.DirectoryName.Length + 2 + (build.Counted?.Length ?? 0), build.Counted))
            .Aggregate(DeepestBuild.None, (deepest, build) => build.Length > deepest.Length ? build : deepest);
    }

    /// <summary>Why a worktree at <paramref name="path"/> would pass this machine's path limit, with what would let it fit where something would; null where it stays within it.</summary>
    /// <param name="budget">Reckons a path against this machine's limit.</param>
    /// <param name="config">The whole configuration.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="path">Where the worktree would be.</param>
    /// <param name="files">The longest path, relative to it, of a file it holds (<see cref="ForFilesAsync"/>).</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    public static string? TooLong(Platform.IPathBudget budget, HarnessConfig config, string platformKey, string path, int files, PathReserves reserves)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(reserves);

        var build = ForBuilds(config, platformKey, reserves);
        var over = Budget(reserves);

        return over.IsWithinBudget ? null : over.Describe(path) + PathReserves.Mend(over, build.Length > files ? build.Counted : null, reserve => Budget(reserves.With(reserve)));

        Platform.PathBudgetResult Budget(PathReserves counted)
            => budget.Check(path, Math.Max(files, ForBuilds(config, platformKey, counted).Length), config.Worktrees.PathBudgetMargin, config.Worktrees.PathLimit);
    }

    /// <summary>The longest path of a store of borrowed objects git on Windows follows: one named in an alternates file as long as the system's limit is refused.</summary>
    private const int LongestStore = HostPlatform.WindowsMaxPath - 1;

    /// <summary>The longest path of a git directory git on Windows takes, by <c>GIT_DIR</c> or <c>--git-dir</c>: it keeps 40 characters of the system's limit for what it opens there.</summary>
    private const int LongestGitDirectory = HostPlatform.WindowsMaxPath - 40;

    /// <summary>
    /// Why git could not work in one of <paramref name="trees"/>, on Windows, for the length of a path the tool gives it: a store of objects the tree borrows is followed only up to
    /// 259 characters, and a git directory git is given is taken only up to 220, whatever <c>core.longpaths</c> and <c>worktrees.pathLimit</c> say, and git ends saying
    /// that a commit is bad, or that the directory is too big, in the middle of a run's work. The stores are the main checkout's own, a submodule's among them, and the mirrors
    /// of them kept in the main checkout, in each tree and in a submodule of either (<see cref="GitMirrors.LongestStoreIn"/>), each beside the git directory a mirror's git is given
    /// (<see cref="GitMirrors.LongestGitDirectoryIn"/>); a copy a leg works in there borrows nothing, for a sync gives it its objects. Null where each is taken.
    /// </summary>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="checkout">The main checkout.</param>
    /// <param name="trees">Each tree that borrows the main checkout's objects: an agent's, or a copy a run makes (<see cref="Orchestration.OrchestratorLayout.RerunCopy"/>, <see cref="Orchestration.OrchestratorLayout.LongestAdvisorCopies"/>, <see cref="Orchestration.OrchestratorLayout.SweepCopy"/>).</param>
    /// <param name="submodule">The longest git directory of a submodule a tree holds, from the repository's; null where it holds none.</param>
    public static string? TooLongForGit(string platformKey, string checkout, IReadOnlyList<string> trees, string? submodule)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        ArgumentNullException.ThrowIfNull(trees);

        if (!PlatformNames.Same(platformKey, PlatformNames.Windows))
        {
            return null;
        }

        // The trees stand below the main checkout, whose mirror keeps theirs.
        var git = Path.Join(checkout, GitFile.Name);
        var places = new List<(string Git, bool Nested)> { (git, true) };
        places.AddRange(trees.Select(tree => (Path.Join(tree, GitFile.Name), submodule is not null)));
        var (stores, given) = (new List<string> { Path.Join(git, "objects") }, new List<string>());

        if (submodule is not null)
        {
            stores.Add(Path.Join(git, submodule, "objects"));
            given.AddRange(trees.Prepend(checkout).Select(tree => Path.Join(tree, GitFile.Name, submodule)));
            places.AddRange(given.Select(its => (its, false)));
        }

        stores.AddRange(places.Select(place => GitMirrors.LongestStoreIn(place.Git, place.Nested)));
        given.AddRange(places.Select(place => GitMirrors.LongestGitDirectoryIn(place.Git, place.Nested)));

        var (longest, most, what) = stores.Select(store => (Path: store, Most: LongestStore, What: "follows a store of objects a repository borrows"))
            .Concat(given.Select(one => (Path: one, Most: LongestGitDirectory, What: "takes a git directory it is given")))
            .MaxBy(one => one.Path.Length - one.Most);

        return longest.Length <= most
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"git on Windows {what} only where its path is at most {most} characters long, whatever its settings and worktrees.pathLimit say, and '{longest}' would be {longest.Length}: move the repository to a path at least {longest.Length - most} character(s) shorter.");
    }

    /// <summary>
    /// The longest path, relative to the tree, of a file the repository tracks at <paramref name="commit"/>: what a tree
    /// made there holds before anything is built in it, and what every copy of it holds too - with the longest git directory of a submodule it holds
    /// (<see cref="TooLongForGit"/>).
    /// </summary>
    /// <param name="gitClient">Lists the commit's files.</param>
    /// <param name="fileSystem">Finds the main checkout's submodules, which an agent's tree holds too.</param>
    /// <param name="checkout">A checkout of the repository that holds the commit.</param>
    /// <param name="commit">The commit the tree is made at, as <see cref="IGitClient.ResolveCommitAsync"/> returns one.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <param name="agents">Whether the tree is an agent's, which holds the submodules the commit names; a person's worktree holds none until they bring them.</param>
    /// <exception cref="Results.HarnessException">git could not list the commit's files.</exception>
    public static async Task<TreePathLengths> ForFilesAsync(IGitClient gitClient, IFileSystem fileSystem, string checkout, string commit, CancellationToken cancellationToken, bool agents = true)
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
        var deepest = new TreePathLengths(files.Select(file => file.Text.Length).DefaultIfEmpty(0).Max());

        // An agent's tree holds the submodules the commit names too (AgentSubmodules).
        if (agents && files.Any(file => file.Text == AgentSubmodules.FileName))
        {
            var (_, longest, submodule) = await new AgentSubmodules(gitClient, fileSystem).MeasureAsync(checkout, commit, cancellationToken).ConfigureAwait(false);
            deepest = new TreePathLengths(Math.Max(deepest.Longest, longest), submodule);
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
    private sealed class Measured() : ConcurrentDictionary<(string Commit, bool Agents), TreePathLengths>;
}

/// <summary>How long the paths of a tree are before anything is built in it (<see cref="WorktreeRoom.ForFilesAsync"/>).</summary>
/// <param name="Longest">The longest path of a file it holds, from its root.</param>
/// <param name="Submodule">The longest git directory of a submodule it holds, from the repository's; null where it holds none.</param>
public sealed record TreePathLengths(int Longest, string? Submodule = null)
{
    /// <summary>A tree nothing is known of, or whose paths no limit holds.</summary>
    public static TreePathLengths None { get; } = new(0);
}

/// <summary>The build that goes the deepest below a tree: how many characters it adds, and what the longest path it makes was counted by.</summary>
/// <param name="Length">How many characters it adds below the tree; 0 where none builds there.</param>
/// <param name="Counted">What the longest path below its build directory was counted by; null where nothing says one.</param>
public readonly record struct DeepestBuild(int Length, CountedReserve? Counted)
{
    /// <summary>No build.</summary>
    public static DeepestBuild None => default;
}
