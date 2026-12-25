using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Results;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase;

/// <summary>Where a file of the repository stands, as a language's tool names it (<see cref="CodeGraphCheckouts.Of"/>).</summary>
/// <param name="Path">Its path from the root of the checkout it stands in, with forward separators: the path the tree's own file of it has, whether or not the tree holds one there.</param>
/// <param name="Checkout">The root of the checkout it stands in.</param>
/// <param name="Here">Whether that is the tree itself. The text of another checkout's may be another than the tree's own, so no place in it is one of the tree's.</param>
public readonly record struct CodeGraphStand(string Path, string Checkout, bool Here);

/// <summary>
/// The checkouts of the repository a tree is of, as a language's tool may name their files: the tree itself, and each other one it stands
/// in or was made from - the main one of a worktree, where a package manager may have installed what the worktree uses, or a configuration
/// names a package by its whole path. A file of one of those is the tree's own at that path: what an agent changes stands in its worktree, and a
/// name bound to the main checkout's copy would lead to nothing it changed. An agent's tree is a repository of its own that borrows the main checkout's
/// objects and bears its mark (<see cref="AgentRepositoryMark"/>): a checkout of that repository too, as git's own worktree is. The one owner of that rule, whichever tool names the file. A repository that holds the tree
/// as a submodule is another one, and none of its files is the tree's.
/// </summary>
public sealed class CodeGraphCheckouts
{
    /// <summary>The name of the folder a repository keeps what is each worktree's own in.</summary>
    private const string Worktrees = "worktrees";

    private readonly IFileSystem _fileSystem;
    private readonly List<(CodeGraphTreeRoot Root, string Checkout, bool Here)> _roots;

    private CodeGraphCheckouts(IFileSystem fileSystem, string root, IReadOnlyList<string> others)
    {
        _fileSystem = fileSystem;
        Others = others;

        // The tree first, as a worktree stands inside the main checkout; each as it is written, then as its links lead, as a tool may write either.
        _roots =
        [
            .. others.Select(other => (Folder: other, Here: false)).Prepend((Folder: root, Here: true))
                .SelectMany(checkout => new[] { checkout.Folder, fileSystem.ResolveLinks(checkout.Folder) }.Distinct(StringComparer.Ordinal)
                    .Select(folder => (new CodeGraphTreeRoot(folder, () => PathCase.Nearest(fileSystem, checkout.Folder)), checkout.Folder, checkout.Here))),
        ];
    }

    /// <summary>The root of each other checkout, the nearest that holds the tree first.</summary>
    public IReadOnlyList<string> Others { get; }

    /// <summary>The checkouts of the repository the tree at <paramref name="root"/> is of.</summary>
    /// <param name="fileSystem">Looks for them.</param>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <exception cref="IOException">The tree's own <c>.git</c> file, or what it borrows, could not be read, or names no path.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static async Task<CodeGraphCheckouts> OfAsync(IFileSystem fileSystem, string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrEmpty(root);

        var others = new List<string>();

        if (await RepositoryAsync(fileSystem, root, cancellationToken).ConfigureAwait(false) is { Shared: true } own)
        {
            for (var folder = Path.GetDirectoryName(root); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                Work.Step();

                if (await AboveAsync(fileSystem, folder, cancellationToken).ConfigureAwait(false) is { } held && held.Directory == own.Directory)
                {
                    others.Add(folder);
                }
            }

            // The main one stands beside what its worktrees share, wherever they are.
            if (Path.GetFileName(own.Directory) == GitFile.Name && Path.GetDirectoryName(own.Directory) is { } main && !others.Any(other => fileSystem.ResolveLinks(other) == main))
            {
                others.Add(main);
            }
        }

        return new CodeGraphCheckouts(fileSystem, root, others);
    }

    /// <summary>
    /// Where <paramref name="file"/> stands in the repository, by its path alone; null where it stands in no checkout of it. Of a file of a package folder kept in one
    /// (<c>node_modules</c>) this is that path too: what is no source of the tree there is its asker's to say.
    /// </summary>
    /// <param name="file">A full path, as a tool writes it.</param>
    public CodeGraphStand? Of(string file)
    {
        ArgumentNullException.ThrowIfNull(file);

        foreach (var (root, checkout, here) in _roots)
        {
            if (root.PathOf(file) is { } path)
            {
                return new CodeGraphStand(path, checkout, here);
            }
        }

        return null;
    }

    /// <summary>Where what <paramref name="file"/> is by every link of its path stands (<see cref="Of"/>): a package manager links a package of the repository into the folder it installs in, and a tool may name it there.</summary>
    /// <param name="file">A full path of a file or folder that is there.</param>
    public CodeGraphStand? Linked(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Of(_fileSystem.ResolveLinks(file));
    }

    /// <summary>What <see cref="RepositoryAsync"/> answers of a folder above the tree, which may be anyone's: null of one whose repository cannot be read, as none this tree shares is.</summary>
    private static async Task<(string Directory, bool Shared)?> AboveAsync(IFileSystem fileSystem, string folder, CancellationToken cancellationToken)
    {
        try
        {
            return await RepositoryAsync(fileSystem, folder, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The git directory each checkout of the repository in <paramref name="folder"/> shares, with no link in its path, and whether that checkout is one of its worktrees, or an agent's tree of it; null where none stands there.</summary>
    private static async Task<(string Directory, bool Shared)?> RepositoryAsync(IFileSystem fileSystem, string folder, CancellationToken cancellationToken)
        => await StandingAsync(fileSystem, folder, cancellationToken).ConfigureAwait(false) is not { } standing ? null
            : !standing.Shared && AgentRepositoryMark.OfMet(fileSystem, folder) is { } mark && Path.IsPathFullyQualified(mark.MainCheckout)
                && await StandingAsync(fileSystem, mark.MainCheckout, cancellationToken).ConfigureAwait(false) is { Shared: false } main && Borrows(fileSystem, folder, main.Directory)
                ? (main.Directory, true) : standing;

    /// <summary>Whether the repository in <paramref name="folder"/> reads the objects of the one whose git directory is <paramref name="lender"/>, as an agent's tree does of the main checkout its mark names: a mark alone proves nothing.</summary>
    private static bool Borrows(IFileSystem fileSystem, string folder, string lender)
    {
        var objects = Path.Combine(folder, GitFile.Name, "objects");

        return GitDirectoryFiles.Read(fileSystem, folder, Path.Combine(objects, GitAlternates.Information, GitAlternates.FileName), workWrites: _ => true) is { } named
            && Work.Each(GitAlternates.Named(named, objects)).Any(store => PathContainment.AreSame(fileSystem.ResolveLinks(store), Path.Combine(lender, "objects"), PathCase.Compared));
    }

    private static async Task<(string Directory, bool Shared)?> StandingAsync(IFileSystem fileSystem, string folder, CancellationToken cancellationToken)
    {
        var git = Path.Combine(folder, GitFile.Name);

        if (fileSystem.IsDirectoryOrRaise(git))
        {
            return (fileSystem.ResolveLinks(git), false);
        }

        if (await GitFile.NamedAsync(fileSystem, folder, cancellationToken).ConfigureAwait(false) is not { } named)
        {
            return null;
        }

        return Path.GetDirectoryName(named) is { } held && Path.GetFileName(held) == Worktrees ? (fileSystem.ResolveLinks(Path.GetDirectoryName(held)!), true) : (fileSystem.ResolveLinks(named), false);
    }
}
