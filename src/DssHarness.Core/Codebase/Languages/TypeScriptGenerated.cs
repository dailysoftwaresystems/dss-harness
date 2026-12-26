using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the configurations of a tree take of what git ignores, as a framework writes it: each configuration one of them extends that is no file of the graph's, and where one says files stand that hold none
/// of the graph's. No entry of the tree shows any of it, so each sync looks at them.
/// </summary>
/// <param name="Configurations">Each file tried for a configuration extended that the graph does not hold, by its path from the root, with the digest of what it holds; null where none stands there.</param>
/// <param name="Folders">Each folder an <c>include</c> names that holds no file the graph links, by its path from the root: files of code at any depth in it are compiled.</param>
/// <param name="Files">Each file of code named by itself that the graph does not hold.</param>
internal sealed record TypeScriptGenerated(IReadOnlyDictionary<string, string?> Configurations, IReadOnlySet<string> Folders, IReadOnlySet<string> Files)
{
    /// <summary>What the configurations of <paramref name="tree"/> take of what git ignores. A read of each configuration, and of each it extends by a path.</summary>
    /// <param name="fileSystem">What reads them.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="linked">The files of it the graph links.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public static async Task<TypeScriptGenerated> OfAsync(IFileSystem fileSystem, CodeGraphTree tree, IReadOnlySet<string> linked, CancellationToken cancellationToken)
    {
        var (configurations, folders, files) = (new SortedDictionary<string, string?>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        var holding = new HashSet<string>(StringComparer.Ordinal) { string.Empty };

        foreach (var folder in Work.Each(linked).Select(TypeScriptProjects.FolderOf).Distinct(StringComparer.Ordinal))
        {
            for (var above = folder; holding.Add(above); above = TypeScriptProjects.FolderOf(above))
            {
                Work.Step();
            }
        }

        var open = new Stack<string>(Work.Each(tree.Entries.Keys).Where(TypeScriptConfigurations.Is));
        var met = new HashSet<string>(open, StringComparer.Ordinal);

        while (open.TryPop(out var path))
        {
            Work.Step();

            if (await TextOfAsync(path).ConfigureAwait(false) is not { } text)
            {
                continue;
            }

            var root = JsonOutline.Load(CodeText.Of(text), lenient: true, out _);

            foreach (var (run, _) in ConfigExtends.Named(ExtendsReader.TypeScript, root).Where(named => named.Run.Form == CodeImportForms.Relative))
            {
                // Each is tried in turn, and the first that stands is the one: one that comes before it is another configuration.
                foreach (var (written, _) in run.Tried)
                {
                    if (CodeGraphIds.Beside(path, written) is not { Length: > 0 } tried || IsPackaged(tried))
                    {
                        continue;
                    }

                    var held = tree.Entries.ContainsKey(tried);
                    var holds = held ? null : await TextOfAsync(tried).ConfigureAwait(false);

                    if (!held)
                    {
                        configurations[tried] = holds is null ? null : FileContentHash.OfText(holds);
                    }

                    if (held || holds is not null)
                    {
                        if (met.Add(tried))
                        {
                            open.Push(tried);
                        }

                        break;
                    }
                }
            }

            foreach (var written in PackageManifest.Strings(root?["include"]).Concat(PackageManifest.Strings(root?["files"])).Select(said => CodeGraphIds.Slashed(said.Text!)))
            {
                Work.Step();
                var glob = PathMappings.FromOwnDirectory(written) ?? written;
                var parts = glob.Split('/');
                var plain = parts.TakeWhile(part => !GlobPattern.IsPattern(part)).ToList();

                if (CodeGraphTreeRoot.IsRooted(glob) || CodeGraphIds.Beside(path, string.Join('/', plain)) is not { Length: > 0 } stands || IsPackaged(stands))
                {
                    continue;
                }

                if (plain.Count == parts.Length && TypeScriptProjects.IsScript(stands))
                {
                    if (!tree.Entries.ContainsKey(stands))
                    {
                        files.Add(stands);
                    }
                }
                else if (!holding.Contains(stands))
                {
                    folders.Add(stands);
                }
            }
        }

        return new(configurations, folders, files);

        async Task<string?> TextOfAsync(string path)
        {
            var full = Path.Combine(tree.Root, path.Replace('/', Path.DirectorySeparatorChar));

            try
            {
                if (!fileSystem.IsFileOrRaise(full))
                {
                    return null;
                }

                using var read = new StreamReader(fileSystem.OpenRead(full));
                return await read.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // One written just now is none for this look: the next finds it another.
                return null;
            }
        }
    }

    /// <summary>Whether <paramref name="path"/> stands among installed packages, which what is installed tells of (<see cref="TypeScriptResolver"/>).</summary>
    /// <param name="path">A path, with forward separators.</param>
    public static bool IsPackaged(string path) => $"/{path}/".Contains("/node_modules/", StringComparison.Ordinal);
}
