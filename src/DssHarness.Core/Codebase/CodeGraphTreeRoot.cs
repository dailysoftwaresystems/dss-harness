using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// Where the tree a link reads stands on the machine: what the machine's absolute path is read from, whatever names a file
/// by one - an import (<see cref="CodeImportForms.Machine"/>), a project reference, a project's path mappings - the one
/// owner of what such a path is, of what a path begun at a root of the machine rather than at a directory of the tree is,
/// and of which file or folder of the tree an absolute path names - on a tree on a disk, a path one separator begins from
/// that disk's root (<see cref="PathOf"/>). Every link and every read of a view is of a tree that stands somewhere, so each
/// is given one - a root that names no absolute directory is refused as it is made. The file system there is asked how it
/// compares paths only where such a path is read, once.
/// </summary>
public sealed class CodeGraphTreeRoot
{
    private readonly Lazy<StringComparer> _paths;
    private readonly (string Start, List<string> Names) _tree;

    /// <summary>The root by each other path that leads to it (<see cref="Of"/>): asked once, where a path the given one does not begin is read.</summary>
    private readonly Lazy<IReadOnlyList<(string Start, List<string> Names)>> _others;

    /// <summary>Where a path of the machine leads, its links undone; null of a root on no disk (<see cref="LeadsTo"/>).</summary>
    private readonly Func<string, string>? _leads;

    /// <summary>The same paths, as each is written (<see cref="AsGiven"/>).</summary>
    private readonly Lazy<IReadOnlyList<string>> _written;

    /// <summary>A tree's root.</summary>
    /// <param name="directory">The tree's root, absolute (<see cref="IsAbsolute"/>), with either separator.</param>
    /// <param name="paths">How paths compare where the tree stands (<see cref="FileSystem.PathCase.Nearest"/>): asked once, where a path is read.</param>
    /// <exception cref="ArgumentException"><paramref name="directory"/> is no absolute path: it stands nowhere.</exception>
    public CodeGraphTreeRoot(string directory, Func<StringComparer> paths)
        : this(directory, paths, () => [])
    {
    }

    private CodeGraphTreeRoot(string directory, Func<StringComparer> paths, Func<IEnumerable<string>> others, Func<string, string>? leads = null)
    {
        _leads = leads;
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(paths);

        Directory = directory;
        _paths = new Lazy<StringComparer>(paths);
        _tree = Whole(directory) ?? throw new ArgumentException($"a tree's root is an absolute path, and '{directory}' is none", nameof(directory));
        _written = new(() => [.. others()]);
        _others = new(() => [.. _written.Value.Select(Whole).OfType<(string Start, List<string> Names)>().Where(other => other.Start != _tree.Start || !other.Names.SequenceEqual(_tree.Names, StringComparer.Ordinal))]);
    }

    /// <summary>
    /// The root <paramref name="directory"/> of a tree on a disk, by whichever path a tool names it: as it is given, with its short names written long, as its links lead, and as the system itself names what
    /// it opens there - a short name, a letter put over a folder or a share, a link all undone. A tool answers by any of those, and a file of the tree is the tree's by each. The one owner of that rule: whoever
    /// reads a path a tool wrote is given a root made here.
    /// </summary>
    /// <param name="fileSystem">Says where the root leads, and how it compares paths.</param>
    /// <param name="directory">The tree's root, absolute.</param>
    public static CodeGraphTreeRoot Of(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return new CodeGraphTreeRoot(directory, () => PathCase.Nearest(fileSystem, directory), Others, fileSystem.ResolveLinks);

        IEnumerable<string> Others()
        {
            if (Path.IsPathFullyQualified(directory))
            {
                yield return Path.GetFullPath(directory);
            }

            yield return fileSystem.ResolveLinks(directory);

            if (Named() is { } named)
            {
                yield return named;
            }
        }

        // A volume the system names nothing on, as one with no letter, has the others alone.
        string? Named()
        {
            try
            {
                return Path.IsPathFullyQualified(directory) ? fileSystem.FinalPathAt(directory) : null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }
    }

    /// <summary>The tree's root, absolute, as it was given.</summary>
    public string Directory { get; }

    /// <summary>Whether <paramref name="one"/> and <paramref name="other"/> stand for one root: the same directory, written alike once each is made whole (<see cref="IsAbsolute"/>).</summary>
    /// <param name="one">A root.</param>
    /// <param name="other">Another.</param>
    public static bool Same(CodeGraphTreeRoot one, CodeGraphTreeRoot other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        return string.Equals(one._tree.Start, other._tree.Start, StringComparison.Ordinal) && one._tree.Names.SequenceEqual(other._tree.Names, StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="written"/> is an absolute path of the machine: one a separator begins, or a disk's letter, a
    /// colon and a separator - either separator, either way.
    /// </summary>
    /// <param name="written">A path, as written.</param>
    public static bool IsAbsolute(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return Start(CodeGraphIds.Slashed(written)) is not null;
    }

    /// <summary>
    /// Whether <paramref name="written"/> begins at a root of the machine rather than at a directory of the tree: an absolute
    /// path (<see cref="IsAbsolute"/>), or one a disk begins (<see cref="IsOnDisk"/>) with no separator after its colon - a path
    /// from that disk's own current directory, which no tree says. A path that is neither is read from a directory of the tree.
    /// </summary>
    /// <param name="written">A path, as written.</param>
    public static bool IsRooted(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return IsAbsolute(written) || IsOnDisk(written);
    }

    /// <summary>Whether a disk's letter and a colon begin <paramref name="written"/>, whatever follows them.</summary>
    /// <param name="written">A path, as written.</param>
    public static bool IsOnDisk(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        return written.Length > 1 && char.IsAsciiLetter(written[0]) && written[1] == ':';
    }

    /// <summary>
    /// The path from the tree's root, with forward separators, of the file <paramref name="machine"/> names: an absolute path
    /// of the machine (<see cref="IsAbsolute"/>), each <c>.</c> of it passed over and each <c>..</c> taking off the name before
    /// it, none climbing above the machine's root, as a tool makes a path whole; its part the tree's root is compared as paths
    /// compare where the tree stands - on a tree on a disk, a path one separator begins from that disk's root, one two begin a
    /// network path outside it. None where it is no such path, the tree's root does not begin it, or it is the root itself.
    /// </summary>
    /// <param name="machine">The path, as an import holds it.</param>
    public string? PathOf(string machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        return Within(machine) is { Length: > 0 } path ? path : null;
    }

    /// <summary>
    /// The path from the tree's root of the file or the folder the link at <paramref name="path"/> leads to - empty where that is the root itself -, or null where it leads out of the tree, or to a place that cannot be told, which no
    /// build reads through it either.
    /// </summary>
    /// <param name="path">The link's path from the tree's root, or that of a file one lies along.</param>
    internal string? LeadsTo(string path)
    {
        try
        {
            return _leads?.Invoke(Path.Combine(Directory, path)) is { } place ? FolderOf(place) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The first link <paramref name="path"/> goes through, from the tree's root: the path itself, or the folder it stands below, that leads elsewhere (<see cref="LeadsTo"/>); null where it goes through none. One look for each folder
    /// of the path, up to that one.
    /// </summary>
    /// <param name="path">A path from the tree's root, with forward separators.</param>
    internal string? LinkOf(string path)
    {
        for (var end = path.IndexOf('/', StringComparison.Ordinal); ; end = path.IndexOf('/', end + 1))
        {
            Work.Step();
            var at = end < 0 ? path : path[..end];

            if (at.Length > 0 && !Paths.Equals(LeadsTo(at), at))
            {
                return at;
            }

            if (end < 0)
            {
                return null;
            }
        }
    }

    /// <summary>How the tree's paths compare where it stands.</summary>
    internal StringComparer Paths => _paths.Value;

    /// <summary>
    /// Every path the machine may name the tree's file <paramref name="path"/> by, whole, the one by the root as it was given first: what a file that stands no more is told to a tool by, which would find one that
    /// stands by any of them.
    /// </summary>
    /// <param name="path">The file's path from the tree's root.</param>
    internal IEnumerable<string> PathsOf(string path)
        => _written.Value.Prepend(Directory).Select(root => Path.GetFullPath(Path.Combine(root, path))).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// The path from the tree's root, with forward separators, of the folder <paramref name="machine"/> names, as
    /// <see cref="PathOf"/> reads it: empty for the tree's root itself; none where it is no absolute path or the tree's root
    /// does not begin it.
    /// </summary>
    /// <param name="machine">The path, as a file of the tree writes it.</param>
    public string? FolderOf(string machine)
    {
        ArgumentNullException.ThrowIfNull(machine);

        return Within(machine);
    }

    /// <summary>
    /// <paramref name="text"/>, what a tool wrote paths in - a path alone, a command line -, each at or below the root by another path that leads to it (<see cref="Of"/>) written by the path it was given
    /// by, made whole as the system makes one: for a reader that knows the tree's files by that path. A tool started in the root's folder tells where that is as the system does, its links undone off
    /// Windows. A text that names no such place is as it was.
    /// </summary>
    /// <param name="text">What a tool wrote.</param>
    public string AsGiven(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!Path.IsPathFullyQualified(Directory))
        {
            return text;
        }

        return PathsInText.AsGiven(text, Directory, _written.Value, _paths.Value);
    }

    /// <summary>
    /// What writes a text's paths as each of <paramref name="folders"/> is given (<see cref="AsGiven"/>); null where each is given by the one path the system knows it by, so no text is another. Each is asked
    /// of the file system here, once.
    /// </summary>
    /// <param name="fileSystem">Says where each folder leads, and how it compares paths.</param>
    /// <param name="folders">The folders, absolute.</param>
    internal static Func<string, string>? Spelling(IFileSystem fileSystem, params IEnumerable<string> folders)
    {
        List<CodeGraphTreeRoot> roots = [.. folders.Select(folder => Of(fileSystem, folder))
            .Where(root => root._others.Value.Any(other => !root._paths.Value.Equals(other.Start, root._tree.Start) || !other.Names.SequenceEqual(root._tree.Names, root._paths.Value)))];
        return roots.Count == 0 ? null : text => roots.Aggregate(text, (written, root) => root.AsGiven(written));
    }

    /// <summary>
    /// Whether <paramref name="written"/> is a network path - two separators, either, begin it (<c>//server/share</c>,
    /// <c>\\server\share</c>) - which stands on no disk: outside a tree on one (<see cref="PathOf"/>), and to a browser or a
    /// bundler an address on another host, never a file of the tree (the reading of a JavaScript specifier's form).
    /// </summary>
    /// <param name="written">The path, either separator.</param>
    public static bool IsNetwork(string written) => written.Length > 1 && written[0] is '/' or '\\' && written[1] is '/' or '\\';

    /// <summary>
    /// The part after the tree's root of <paramref name="machine"/>, made whole, its names joined by forward separators -
    /// empty where it is the root; none where it is no absolute path, or the root, compared as paths compare where the tree
    /// stands, does not begin it. On a tree on a disk (<c>D:/</c>), a path one separator begins is from that disk's root, as
    /// the programs that run there read it (Node's <c>path.win32.resolve</c>, Python's <c>ntpath.abspath</c>: <c>/x</c> from
    /// a directory of <c>D:</c> is <c>D:\x</c>); one two separators begin is a network path (<c>//server/share</c>), never on
    /// a disk, so outside such a tree as any other path outside it is. On a tree a separator begins, each is read as it is.
    /// </summary>
    private string? Within(string machine)
    {
        if (Whole(machine) is not { } named)
        {
            return null;
        }

        var paths = _paths.Value;
        return Below(_tree) ?? _others.Value.Select(Below).FirstOrDefault(path => path is not null);

        string? Below((string Start, List<string> Names) tree)
        {
            var start = named.Start == "/" && tree.Start.Length > 1 && !IsNetwork(machine) ? tree.Start : named.Start;

            if (named.Names.Count < tree.Names.Count || !paths.Equals(start, tree.Start))
            {
                return null;
            }

            for (var at = 0; at < tree.Names.Count; at++)
            {
                if (!paths.Equals(named.Names[at], tree.Names[at]))
                {
                    return null;
                }
            }

            return string.Join('/', named.Names.Skip(tree.Names.Count));
        }
    }

    /// <summary>What begins <paramref name="forward"/>, a path with forward separators - a separator, or a disk's letter, a colon and a separator; null where it is no absolute path.</summary>
    private static string? Start(string forward)
        => forward.StartsWith('/') ? "/"
            : forward.Length > 2 && char.IsAsciiLetter(forward[0]) && forward[1] == ':' && forward[2] == '/' ? forward[..3]
            : null;

    /// <summary>What begins <paramref name="path"/> (<see cref="Start"/>) and its names after it, made whole; null where it is no absolute path.</summary>
    private static (string Start, List<string> Names)? Whole(string path)
    {
        var forward = CodeGraphIds.Slashed(path);

        if (Start(forward) is not { } start)
        {
            return null;
        }

        var names = new List<string>();

        foreach (var name in forward[start.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (name == "..")
            {
                if (names.Count > 0)
                {
                    names.RemoveAt(names.Count - 1);
                }
            }
            else if (name != ".")
            {
                names.Add(name);
            }
        }

        return (start, names);
    }
}
