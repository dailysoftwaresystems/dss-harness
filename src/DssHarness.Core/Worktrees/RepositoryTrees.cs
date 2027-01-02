using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Worktrees;

/// <summary>A tree of the repository on one machine, and what a line calls it.</summary>
/// <param name="Root">Where it is on that machine, as that machine's paths are spelt where it is asked.</param>
/// <param name="Name">What a line calls it: <see cref="MainCheckout"/>, or <c>worktree o1/xa</c>.</param>
public sealed record RepositoryTree(string Root, string Name)
{
    /// <summary>
    /// Whether it is a copy of another tree its legs work in, kept in that tree's <c>.legs</c>, rather than the main
    /// checkout, a worktree, or a host's copy of either.
    /// </summary>
    public bool LegCopy { get; init; }

    /// <summary>What a line calls the main checkout, or a host's copy of it.</summary>
    public const string MainCheckout = "the main checkout";

    /// <summary>What a line calls the worktree whose copies are kept under <paramref name="copyName"/>: <c>worktree o1/xa</c>.</summary>
    /// <param name="copyName">The name its copies are kept under (<see cref="HostCopies.NameOf"/>).</param>
    public static string Worktree(string copyName) => $"worktree {WorktreeAddress.OfCopyName(copyName)}";

    /// <summary>What a line calls the worktree at <paramref name="treeRoot"/>, by the name its copies are kept under.</summary>
    /// <param name="layout">The repository the worktree belongs to.</param>
    /// <param name="worktreesDirectory">The worktrees root, as configured.</param>
    /// <param name="treeRoot">The worktree, as written or with its links resolved, as git names one.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string WorktreeAt(HarnessLayout layout, string worktreesDirectory, string treeRoot, StringComparison comparison)
        => Worktree(HostCopies.NameOf(layout, worktreesDirectory, treeRoot, comparison));

    /// <summary>
    /// What a line calls <paramref name="treeRoot"/>, a tree of <paramref name="context"/>'s repository on this machine:
    /// <see cref="MainCheckout"/>, or the worktree it is.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="treeRoot">The tree.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string Of(HarnessContext context, string treeRoot, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        return string.Equals(Whole(treeRoot), Whole(context.Layout.MainCheckoutRoot), comparison)
            ? MainCheckout
            : WorktreeAt(context.Layout, context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), treeRoot, comparison);
    }

    /// <summary>
    /// Where the main checkout of <paramref name="context"/>'s repository is on this machine: the main checkout itself,
    /// or, on a host running legs another machine sent it, the copy of it kept beside the copy the legs were sent to run
    /// in - that copy itself where it is the main checkout's (<see cref="HostCopies.MainCopyOfTree"/>).
    /// </summary>
    /// <remarks>
    /// Read from where the machine that sent the legs put them, never from config.json's repositoryPath: that machine
    /// may keep its copies where its own item's .env says, which a host's copy holds no item to read, and a host looking
    /// where config.json says would measure, and list, copies that are not the ones it runs in.
    /// </remarks>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="here">The host this machine is to the machine that sent the legs here, or <see langword="null"/>.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string MainCheckoutOf(HarnessContext context, HostId? here, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(context);

        return HostCopies.KeptAs(here) is not null
            ? HostCopies.MainCopyOfTree(context.Layout.MainCheckoutRoot, comparison)
            : context.Layout.MainCheckoutRoot;
    }

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}

/// <summary>
/// The trees of a repository a machine holds, as far as they could be listed - all of them, as
/// <see cref="IRepositoryTrees"/> finds them, or those beside one leg's own, its own left out.
/// </summary>
/// <param name="Trees">
/// Each tree: the main checkout's - or a host's copy of it - first, which is known without listing anything, then the rest;
/// none where the machine keeps no copy, said as <paramref name="Unlisted"/>.
/// </param>
/// <param name="Unlisted">
/// Why not every tree beside the main checkout's could be listed, where not every one could: none of them, or a worktree git
/// lists that no reader can tell, said by name and remedy (<see cref="GitWorktreeList.Said"/>) while every other is listed.
/// </param>
public sealed record RepositoryTreesFound(IReadOnlyList<RepositoryTree> Trees, string? Unlisted = null);

/// <summary>
/// Finds the trees of a repository a machine holds - every worktree beside the main checkout, an agent's or a plain one -
/// so that what one of them recorded or runs can be told for what it is on that machine: the room a build of a variant
/// came to there, and whose build directory a process works in.
/// </summary>
public interface IRepositoryTrees
{
    /// <summary>
    /// The trees of <paramref name="context"/>'s repository on this machine: where this machine holds the repository, the
    /// main checkout, every worktree git records and every agent's repository below the worktrees root; on a host running legs another machine sent it, the main checkout's
    /// copy, beside which the copy the legs were sent to run in is kept (<see cref="RepositoryTree.MainCheckoutOf"/>), and
    /// each worktree's copy beside it (<see cref="HostCopies.KeptAs"/>).
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="here">The host this machine is to the machine that sent the legs here, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    Task<RepositoryTreesFound> HereAsync(HarnessContext context, HostId? here, CancellationToken cancellationToken = default);

    /// <summary>
    /// The copies of <paramref name="context"/>'s repository this machine knows <paramref name="host"/> to keep: the main
    /// checkout's, where it keeps it for this machine (<see cref="HostCopies.RepositoryOf"/>), and each worktree's this
    /// machine's record of host copies holds there.
    /// </summary>
    /// <param name="context">The repository, its configuration and what the hosts' items declare.</param>
    /// <param name="host">A WSL distribution or an ssh host.</param>
    /// <remarks>
    /// A host where it keeps its copies is not known for - none declared, or an item that cannot be read - holds none this
    /// machine could have sent it, since a sync keeps its copy there. Its trees are said as a listing that could not be
    /// made, with why, and never thrown, so no leg's work stops for them.
    /// </remarks>
    RepositoryTreesFound On(HarnessContext context, HostId host);
}

/// <inheritdoc cref="IRepositoryTrees"/>
/// <remarks>
/// A consumer's leg was placed on a host whose disk could not hold its build, filled the disk and died, with two other legs
/// building there: neither its own tree's copy nor the main checkout's had built its variant on that host, though three
/// worktrees' copies beside them had, each recording about 11.4 GiB. Nothing is walked deeper than an agent's repository
/// sits: each list is git's record, a look two directories down the worktrees root, a look at the directory a host keeps
/// its copies in, or this machine's record of the copies it made.
/// </remarks>
/// <param name="gitClient">Reads git's record of the worktrees.</param>
/// <param name="localTransport">Finds the worktrees' copies a host keeps beside its main copy.</param>
/// <param name="fileSystem">Reads this machine's record of host copies.</param>
/// <param name="platform">How this machine compares paths.</param>
public sealed class RepositoryTrees(IGitClient gitClient, LocalSyncTransport localTransport, IFileSystem fileSystem, IHostPlatform platform) : IRepositoryTrees
{
    private readonly IGitClient _gitClient = gitClient;
    private readonly LocalSyncTransport _localTransport = localTransport;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;

    /// <inheritdoc/>
    public async Task<RepositoryTreesFound> HereAsync(HarnessContext context, HostId? here, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (HostCopies.KeptAs(here) is not null)
        {
            var main = RepositoryTree.MainCheckoutOf(context, here, _platform.PathComparison);

            try
            {
                return new RepositoryTreesFound(
                [
                    new RepositoryTree(main, RepositoryTree.MainCheckout),
                    .. _localTransport
                        .CopiesBeside(main, HostCopies.WorktreeSuffix, HostCopies.IsCopyName)
                        .Select(copy => new RepositoryTree(copy.Path, RepositoryTree.Worktree(copy.Name))),
                ]);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return new RepositoryTreesFound([new RepositoryTree(main, RepositoryTree.MainCheckout)], ex.Message.TrimEnd('.'));
            }
        }

        return await OfThisMachineAsync(context, _gitClient, _fileSystem, _platform, cancellationToken).ConfigureAwait(false);
    }

    /// <summary><see cref="HereAsync"/> on the machine that holds the repository itself.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="gitClient">Reads git's record of the worktrees.</param>
    /// <param name="fileSystem">Looks for each tree's copies.</param>
    /// <param name="platform">How this machine compares paths.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    internal static async Task<RepositoryTreesFound> OfThisMachineAsync(HarnessContext context, IGitClient gitClient, IFileSystem fileSystem, IHostPlatform platform, CancellationToken cancellationToken)
    {
        var mainCheckout = new RepositoryTree(context.Layout.MainCheckoutRoot, RepositoryTree.MainCheckout);
        var worktreesDirectory = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);
        GitWorktreeList listed;
        IReadOnlyList<AgentRepositoryFound> agents;

        try
        {
            listed = await gitClient.ListWorktreesAsync(context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);
            agents = await new AgentRepositories(gitClient, fileSystem).ListUnderAsync(context.Layout.MainCheckoutRoot, worktreesDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return new RepositoryTreesFound([mainCheckout], ex.Message.TrimEnd('.'));
        }

        var comparison = platform.PathComparison;

        // A worktree under the root is spelt as its address puts it there, as a leg naming it spells its tree, not as git
        // spells it with its links resolved: one tree, said one way. Any other is its place as git records it, made whole.
        var trees = listed.Placed
            .Where(worktree => !worktree.IsMain && !worktree.IsBare)
            .Select(worktree => worktree.Path)
            .Select(path => new RepositoryTree(
                HostCopies.AddressOf(worktreesDirectory, path, comparison)?.PathUnder(worktreesDirectory) ?? path,
                RepositoryTree.WorktreeAt(context.Layout, worktreesDirectory, path, comparison)))
            .Concat(agents.Select(agent => new RepositoryTree(agent.Address.PathUnder(worktreesDirectory), RepositoryTree.Worktree(agent.Address.CopyName))))
            .Prepend(mainCheckout)
            .ToList();

        // Each tree's leg copies after it: a compiler working in one is named as that tree's leg copy's, never as
        // nobody's, and a first build in a copy is measured by what other trees' builds of the variant came to - and a
        // first build in a tree by what a copy's did. None where the tree keeps none. A worktree git lists that no reader
        // can tell is said, by name and remedy, never trimmed into another place - and never hides the rest.
        return new RepositoryTreesFound([.. trees.SelectMany(tree => LegCopiesOf(fileSystem, tree).Prepend(tree))], listed.Said?.TrimEnd('.'));
    }

    /// <summary>
    /// The copies of the tree at <paramref name="tree"/> its legs work in, as a listing says each: after the tree, in the
    /// order of their names. Nothing is walked: one look at the tree's slot for them.
    /// </summary>
    private static IReadOnlyList<RepositoryTree> LegCopiesOf(IFileSystem fileSystem, RepositoryTree tree)
    {
        try
        {
            return
            [
                .. LocalSyncTransport
                    .CopiesInSlot(fileSystem, tree.Root, HarnessLayout.LegsDirectoryName, LegCopies.IsKey)
                    .Select(copy => new RepositoryTree(copy.Path, $"{tree.Name}'s leg copy") { LegCopy = true }),
            ];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Said as the trees could not be listed, of the whole listing, rather than failing it for one tree's slot:
            // a process nobody could name is better than none at all.
            return [];
        }
    }

    /// <inheritdoc/>
    public RepositoryTreesFound On(HarnessContext context, HostId host)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(host);

        RepositoryTree main;

        try
        {
            main = new RepositoryTree(HostCopies.RepositoryPathOf(context, host), RepositoryTree.MainCheckout);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return Nowhere(ex);
        }

        var spelt = host.ToString();

        try
        {
            return new RepositoryTreesFound(
            [
                main,
                .. new HostCopyRecord(_fileSystem, _platform.PathComparison)
                    .All(context.Layout)
                    .Where(entry => string.Equals(entry.Host, spelt, StringComparison.OrdinalIgnoreCase))
                    .Select(entry => new RepositoryTree(entry.Path, RepositoryTree.Worktree(entry.Worktree))),
            ]);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return new RepositoryTreesFound([main], ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// The trees of a host declaring nowhere to keep its copy, as <paramref name="why"/> says it: none - nothing could have
    /// been sent to it, since a sync keeps its copy there - said as a listing that could not be made.
    /// </summary>
    private static RepositoryTreesFound Nowhere(HarnessException why) => new([], why.Message.TrimEnd('.'));
}
