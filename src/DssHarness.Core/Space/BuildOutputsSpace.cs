using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>
/// The folders a tree's own build tools write, told by the project file beside each, which git holds, and by git ignoring the
/// folder: <c>bin</c> beside a C# project, <c>target</c> beside a Cargo one. No other ignored folder is ever among them, for a
/// person keeps files of their own in folders git ignores.
/// </summary>
/// <param name="git">Lists the project files, and says what is ignored.</param>
/// <param name="fileSystem">Measures and removes.</param>
/// <param name="loss">Says what would be lost with a repository in one.</param>
/// <param name="runLock">Says whether a run works in the tree.</param>
public sealed class BuildOutputsSpace(IGitClient git, IFileSystem fileSystem, RunLock runLock, RepositoryLoss loss)
{
    /// <summary>What each tool writes beside its project file: the file's name or extension, the folders, and the files that say which packages to fetch again, one of which must stand beside it where there are any.</summary>
    private static readonly IReadOnlyList<(string Project, string[] Folders, string[] Locks)> Tools =
    [
        (".csproj", ["bin", "obj"], []),
        (".fsproj", ["bin", "obj"], []),
        (".vbproj", ["bin", "obj"], []),
        ("Cargo.toml", ["target"], []),
        ("pom.xml", ["target"], []),
        ("build.gradle", ["build", ".gradle"], []),
        ("build.gradle.kts", ["build", ".gradle"], []),
        ("pubspec.yaml", ["build", ".dart_tool"], []),
        ("package.json", ["node_modules"], ["package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb"]),
        ("composer.json", ["vendor"], ["composer.lock"]),
    ];

    /// <summary>Each such folder of <paramref name="tree"/>.</summary>
    /// <param name="layout">The repository whose lock holds the tree.</param>
    /// <param name="repository">The repository, as items name it.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">git could not list the tree.</exception>
    public async Task<IReadOnlyList<SpaceItem>> FindAsync(HarnessLayout layout, string repository, RepositoryTree tree, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(rules);

        var tracked = (await git.ListIndexAsync(tree.Root, cancellationToken).ConfigureAwait(false)).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        var found = new SortedDictionary<string, string?>(StringComparer.Ordinal);

        foreach (var path in tracked)
        {
            var slash = path.LastIndexOf('/');
            var (folder, name) = (path[..(slash + 1)], path[(slash + 1)..]);

            foreach (var (_, folders, locks) in Tools.Where(tool => tool.Project[0] == '.' ? name.EndsWith(tool.Project, StringComparison.OrdinalIgnoreCase) : name == tool.Project))
            {
                var remade = locks.Length == 0 || locks.Any(file => tracked.Contains(folder + file));

                foreach (var output in folders.Select(output => folder + output))
                {
                    if (fileSystem.IsDirectoryOrUnlooked(Placed(tree.Root, output)) && UnfollowedFiles.LinkOnTheWay(fileSystem, tree.Root, Placed(tree.Root, output), itself: true) is null)
                    {
                        found[output] = remade ? null : $"no file git holds beside '{path}' says which packages to fetch again";
                    }
                }
            }
        }

        foreach (var (output, against) in ArtifactsOf(tree.Root, tracked))
        {
            found[output] = against;
        }

        if (found.Count == 0)
        {
            return [];
        }

        // Asked of git with a separator at the end, so that a rule for a folder alone meets it.
        var ignored = await git.FindIgnoredAsync(tree.Root, [.. found.Keys.Select(output => output + "/")], cancellationToken).ConfigureAwait(false);
        var working = Holding(layout, tree.Root);
        var items = new List<SpaceItem>();

        foreach (var (output, against) in found.Where(output => ignored.Contains(output.Key + "/")))
        {
            var directory = Placed(tree.Root, output);
            var measure = rules.Measures.Of(fileSystem, directory, cancellationToken);
            var held = working ?? await loss.HeldInAsync(directory, tree.Root, rules.Measures, cancellationToken).ConfigureAwait(false);
            var item = new SpaceItem(
                repository,
                SpaceKind.BuildOutput,
                directory,
                $"{output} of {tree.Name}, which git ignores",
                measure.Bytes,
                measure.LastWrittenUtc,
                held is null ? SpaceStanding.Listed : SpaceStanding.InUse,
                held ?? against ?? "its build makes it again")
            {
                Unread = measure.Unread,
                Tree = tree.Root,
            };

            items.Add(held is null && against is null ? rules.Weighed(item) : item);
        }

        return items;
    }

    /// <summary>
    /// The one folder .NET writes every project's outputs to where a repository asks for it (<c>UseArtifactsOutput</c>), whatever its
    /// name: beside the file that asks, <c>Directory.Build.props</c>, and told by what NuGet restored in its <c>obj</c> for a project git
    /// holds. With what keeps it from being recommended, where it holds anything a build does not put there.
    /// </summary>
    private IEnumerable<(string Folder, string? Against)> ArtifactsOf(string root, HashSet<string> tracked)
    {
        var projects = tracked.Where(path => path.EndsWith("proj", StringComparison.OrdinalIgnoreCase)).Select(path => path[(path.LastIndexOf('/') + 1)..path.LastIndexOf('.')]).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var asks in tracked.Where(path => path[(path.LastIndexOf('/') + 1)..] == "Directory.Build.props"))
        {
            var folder = asks[..(asks.LastIndexOf('/') + 1)];

            foreach (var directory in fileSystem.EnumerateDirectories(Placed(root, folder)))
            {
                var restored = Path.Combine(directory, "obj");

                if (fileSystem.IsLink(directory) || !fileSystem.IsDirectoryOrUnlooked(restored) || fileSystem.IsLink(restored)
                    || !fileSystem.EnumerateDirectories(restored).Any(project => projects.Contains(Path.GetFileName(project)) && fileSystem.IsFileOrUnlooked(Path.Combine(project, "project.assets.json"))))
                {
                    continue;
                }

                var other = fileSystem.EnumerateDirectories(directory).Concat(fileSystem.EnumerateFiles(directory, recursive: false)).FirstOrDefault(entry => !ArtifactFolders.Contains(Path.GetFileName(entry)));

                yield return (folder + Path.GetFileName(directory), other is null ? null : $"it holds '{Path.GetFileName(other)}' too, which no build of .NET's put there");
            }
        }
    }

    /// <summary>What a build puts in the folder of <see cref="ArtifactsOf"/>.</summary>
    private static readonly HashSet<string> ArtifactFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "publish", "package" };

    /// <summary>Removes the folder <paramref name="item"/> is, where git ignores it still and no run works in its tree.</summary>
    /// <param name="layout">The repository whose lock holds the tree.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="cancellationToken">Stops the removal before it begins.</param>
    public async Task<SpaceRemoval> RemoveAsync(HarnessLayout layout, string tree, SpaceItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (UnfollowedFiles.LinkOnTheWay(fileSystem, tree, item.Path, itself: true) is { } link)
        {
            return new SpaceRemoval(item, Gone: false, $"a link stands on the way to it now, '{link}'");
        }

        var relative = PathContainment.Forward(Path.GetRelativePath(tree, item.Path)) + "/";

        // A file of it that git holds by now is work, and no build makes it again.
        if (!(await git.FindIgnoredAsync(tree, [relative], cancellationToken).ConfigureAwait(false)).Contains(relative)
            || (await git.ListIndexAsync(tree, [relative.TrimEnd('/')], cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return new SpaceRemoval(item, Gone: false, "git holds it, or files in it, now");
        }

        if ((Holding(layout, tree) ?? await loss.HeldInAsync(item.Path, tree, new FolderMeasures(), cancellationToken).ConfigureAwait(false)) is { } held)
        {
            return new SpaceRemoval(item, Gone: false, held);
        }

        try
        {
            var aside = RemovalAside.Of(item.Path);

            UnfollowedFiles.Move(fileSystem, tree, item.Path, aside, replace: false);
            _ = BuildDirectoryRemoval.DeleteCounting(fileSystem, tree, aside);
            return new SpaceRemoval(item, Gone: true, Why: null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new SpaceRemoval(item, Gone: false, ex.Message.TrimEnd('.'));
        }
    }

    private static string Placed(string tree, string relative) => Path.Combine(tree, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The run that works in the tree, or why that is not told; <see langword="null"/> where none does.</summary>
    private string? Holding(HarnessLayout layout, string tree)
    {
        try
        {
            return runLock.HeldBy(layout, runLock.LocalTreesWhole(FreeDiskService.CommandName, RunId.New(), tree)[0]) is { } holder ? $"a run works in its tree: {holder}" : null;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return $"whether a run works in its tree is not told: {ex.Message.TrimEnd('.')}";
        }
    }
}
