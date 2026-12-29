using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The main checkout's own assemblies, taken for those a worktree of it has not built yet: a source generator the repository holds is a file only once its project was built. One is taken where its symbols say
/// it was compiled of the very sources the worktree holds, by the digest they hold of each, and every other file of their projects, and each file of properties or targets, is the same in both and none in the
/// main checkout was written since. Told anew at each sync, nothing is written there, and a build of the worktree's own counts as soon as it is there.
/// </summary>
/// <param name="files">Reads both trees.</param>
/// <param name="tree">The worktree's root, full.</param>
/// <param name="main">The main checkout's.</param>
/// <param name="listed">Each file the worktree lists, by its path from the root.</param>
/// <param name="projects">The folder of each of its projects, by its path from the root.</param>
/// <param name="paths">How two of its paths compare.</param>
internal sealed class CSharpLent(IFileSystem files, string tree, string main, IReadOnlyCollection<string> listed, IReadOnlySet<string> projects, StringComparer paths)
{
    /// <summary>The algorithms a source's digest is of, as portable symbols name them (Portable PDB, the Document table).</summary>
    private static readonly Guid Sha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");
    private static readonly Guid Sha1 = new("ff1816ec-aa5e-4d10-87f7-6f4963833460");

    private readonly CodeGraphTreeRoot _root = CodeGraphTreeRoot.Of(files, main);
    private readonly Lazy<HashSet<string>> _listed = new(() => listed.ToHashSet(paths));
    private readonly Dictionary<string, (string? File, string? Why)> _known = new(paths);
    private readonly Dictionary<string, DateTime?> _alike = new(paths);

    /// <summary>
    /// The main checkout's assembly in place of the worktree's at <paramref name="path"/>, from the root, which is not there; or why it is not taken, as a clause. Neither where the main checkout has none.
    /// </summary>
    internal (string? File, string? Why) Of(string path)
    {
        if (_known.TryGetValue(path, out var known))
        {
            return known;
        }

        var file = Path.Combine(main, path);

        try
        {
            known = !files.IsFileOrUnlooked(file) ? (null, null) : Otherwise(file, new HashSet<string>(paths)) is { } why ? (null, why) : (file, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is BadImageFormatException)
        {
            known = (null, $"it could not be read: {ex.Message.TrimEnd('.')}");
        }

        return _known[path] = known;
    }

    /// <summary>Why the assembly <paramref name="file"/> of the main checkout is not the one a build of the worktree would make, as a clause; null where it is.</summary>
    private string? Otherwise(string file, HashSet<string> seen)
    {
        if (!seen.Add(file))
        {
            return null;
        }

        using var image = new MemoryStream(files.ReadAllBytes(file), writable: false);
        using var assembly = new PEReader(image);
        MetadataReaderProvider? symbols = null;

        if (!assembly.HasMetadata || !assembly.TryOpenAssociatedPortablePdb(file, beside => files.IsFileOrUnlooked(beside) ? new MemoryStream(files.ReadAllBytes(beside), writable: false) : null, out symbols, out _))
        {
            return "nothing beside it says of which sources it was made";
        }

        var folders = new HashSet<string>(paths);

        using (symbols)
        {
            var reader = symbols!.GetMetadataReader();

            foreach (var document in reader.Documents.Select(reader.GetDocument))
            {
                Work.Step();
                var name = reader.GetString(document.Name);

                // One outside the repository is a package's, as it is named, which a restore of either brings alike.
                if (!CodeGraphTreeRoot.IsAbsolute(name) || name.StartsWith("/_", StringComparison.Ordinal))
                {
                    return $"its symbols name its source '{name}' by no place it stands at";
                }

                if (_root.PathOf(name) is not { } source)
                {
                    continue;
                }

                if (!_listed.Value.Contains(source))
                {
                    // What its build itself writes, of the project and of the commit, is in the folder it works in.
                    if (source.Split('/').SkipLast(1).Contains("obj", StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    return $"it was made of '{source}', which is not here";
                }

                var algorithm = reader.GetGuid(document.HashAlgorithm);
                var here = files.ReadAllBytes(Path.Combine(tree, source));
                var digest = algorithm == Sha256 ? FileContentHash.BytesOf(here) : algorithm == Sha1 ? SHA1.HashData(here) : null;

                if (digest is null || !digest.AsSpan().SequenceEqual(reader.GetBlobBytes(document.Hash)))
                {
                    return $"it was made of another '{source}'";
                }

                if (FolderOf(source) is { } folder)
                {
                    _ = folders.Add(folder);
                }
            }
        }

        if (folders.Count == 0)
        {
            return "its symbols name no source of the repository";
        }

        // Symbols name no source that holds no code but for the whole assembly, nor what says how it is compiled.
        var made = files.LastWriteTimeUtc(file);

        foreach (var path in _listed.Value.Where(path => Path.GetExtension(path) is ".props" or ".targets" || (FolderOf(path) is { } folder && folders.Contains(folder))))
        {
            Work.Step();

            if (Alike(path) is not { } written)
            {
                return $"'{path}' is otherwise here";
            }

            if (written > made)
            {
                return $"'{path}' was written there since it was made";
            }
        }

        // A pattern of theirs takes in what git does not list there either.
        foreach (var folder in folders)
        {
            if (Unlisted(folder) is { } more)
            {
                return $"'{more}' stands there, which is not here";
            }
        }

        // What stands beside it of the repository's own is loaded with it, and was compiled against.
        var metadata = assembly.GetMetadataReader();

        foreach (var beside in metadata.AssemblyReferences.Select(reference => Path.Combine(Path.GetDirectoryName(file)!, metadata.GetString(metadata.GetAssemblyReference(reference).Name) + ".dll")))
        {
            Work.Step();

            if (files.IsFileOrUnlooked(beside) && IsOfTheRepository(beside) && Otherwise(beside, seen) is { } why)
            {
                return $"'{Path.GetFileName(beside)}', which it was made with, is not as here: {why}";
            }
        }

        return null;
    }

    /// <summary>Whether the symbols of the assembly <paramref name="file"/> name a source of the main checkout: of a package's, none does.</summary>
    private bool IsOfTheRepository(string file)
    {
        using var image = new MemoryStream(files.ReadAllBytes(file), writable: false);
        using var assembly = new PEReader(image);

        if (!assembly.HasMetadata || !assembly.TryOpenAssociatedPortablePdb(file, beside => files.IsFileOrUnlooked(beside) ? new MemoryStream(files.ReadAllBytes(beside), writable: false) : null, out var symbols, out _))
        {
            return false;
        }

        using (symbols)
        {
            var reader = symbols!.GetMetadataReader();
            return reader.Documents.Any(document => _root.PathOf(reader.GetString(reader.GetDocument(document).Name)) is not null);
        }
    }

    /// <summary>The first file of the main checkout below the project's folder <paramref name="folder"/> that the worktree does not list; null where it lists each. What a build writes, a tool's own folder and another project's are none of the project's.</summary>
    private string? Unlisted(string folder)
        => Walks.Walk.Visit([folder], at => at, at => files.EnumerateDirectories(Path.Combine(main, at)).Select(Path.GetFileName).OfType<string>()
                .Where(name => name[0] != '.' && !name.Equals("bin", StringComparison.OrdinalIgnoreCase) && !name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                .Select(name => at.Length == 0 ? name : $"{at}/{name}").Where(below => !projects.Contains(below)), comparer: paths)
            .SelectMany(at => files.EnumerateFiles(Path.Combine(main, at), recursive: false).Select(Path.GetFileName).Select(name => at.Length == 0 ? name! : $"{at}/{name}"))
            .Order(StringComparer.Ordinal).FirstOrDefault(file => !_listed.Value.Contains(file));

    /// <summary>When the main checkout's file at <paramref name="path"/> was written, where it holds what the worktree's does; null where it does not.</summary>
    private DateTime? Alike(string path)
    {
        if (!_alike.TryGetValue(path, out var written))
        {
            var (there, here) = (Path.Combine(main, path), Path.Combine(tree, path));
            _alike[path] = written = files.IsFileOrUnlooked(there) && files.IsFileOrUnlooked(here) && files.ReadAllBytes(there).AsSpan().SequenceEqual(files.ReadAllBytes(here)) ? files.LastWriteTimeUtc(there) : null;
        }

        return written;
    }

    /// <summary>The nearest project's folder that holds the file at <paramref name="path"/>; null where none does.</summary>
    private string? FolderOf(string path)
    {
        for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
        {
            Work.Step();

            if (projects.Contains(folder))
            {
                return folder;
            }

            if (folder.Length == 0)
            {
                return null;
            }
        }
    }
}
