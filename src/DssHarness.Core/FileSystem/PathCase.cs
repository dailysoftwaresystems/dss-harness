namespace DssHarness.Core.FileSystem;

/// <summary>
/// How names compare wherever the tool asks whether two paths are one place, or one inside another: the one owner of
/// the rule. Where a check that lets something through asks it of a place (<see cref="Permitting"/>, <see cref="In"/>),
/// the file system there answers for itself, per volume - macOS's default volume finds a name in any case where a
/// case-sensitive one does not, and a directory on Windows, or on Linux folded, can be made case-sensitive, or not, apart
/// from those above it - and where it cannot answer, the check compares exactly, so no spelling of another place passes;
/// a check that refuses compares without case wherever it is, so no spelling of the place escapes. Where no file system
/// is asked - a name or a key the tool makes of a place, its pins, its mirrors and their locks - the system's rule
/// (<see cref="Compared"/>).
/// </summary>
public static class PathCase
{
    /// <summary>
    /// How names compare where no file system is asked of a place - a path told below an anchor, the pins, the mirrors and
    /// their locks, the agents' repositories inside the main checkout, the places a launch's isolation names: in any letter
    /// case where the system takes one for another, as Windows and macOS do, and on any system whose rule the tool does not
    /// know, where taking two spellings for one place errs safe; letter by letter on Linux alone. The machine's comparison of
    /// paths (<see cref="Platform.IHostPlatform.PathComparison"/>) answers it; a check that permits asks the file system
    /// instead (<see cref="Permitting"/>), for on a case-sensitive volume of macOS two spellings are two places.
    /// </summary>
    internal static readonly StringComparison Compared = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// The same rule as a comparer (<see cref="Compared"/>): what a set or a dictionary of places is keyed by, so one place
    /// spelt in two cases is one key where the system takes one for the other.
    /// </summary>
    internal static readonly StringComparer Comparer = StringComparer.FromComparison(Compared);

    /// <summary>
    /// How a check that lets something through - a write inside a writable root - compares names where
    /// <paramref name="place"/> is, or will be: as the file system of the nearest directory of it that exists answers for
    /// itself (<see cref="In"/>), asked once however deep the place is; exactly where it cannot answer - that directory
    /// holds no name and has no path whose case can change, or cannot be listed - so the check errs to refusal.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="place">A path, whole, that need not exist yet.</param>
    public static StringComparison Permitting(IFileSystem fileSystem, string place)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(place);

        return Answered(fileSystem, NearestDirectory(fileSystem, place)) is true ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>
    /// How paths compare where <paramref name="directory"/> is: ignoring case where the file system
    /// finds that directory by its name in another case - Windows', and macOS's by default - and
    /// exactly where it does not, or cannot say.
    /// </summary>
    /// <remarks>
    /// Asked of the file system rather than decided by the operating system: macOS's default volume
    /// finds a file by its name in any case where one of its case-sensitive volumes does not, and a
    /// directory on Windows - or on Linux, folded - can be made case-sensitive, or not, apart from the
    /// folders above it. So the directory itself is asked, by a name it holds, in another case, that
    /// it does not hold so spelled as well; only where it holds no such name is its own path asked of
    /// the folder above it. A path with no letter whose case can change compares exactly.
    /// </remarks>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="directory">A directory that exists, whose file system is asked.</param>
    public static StringComparer In(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(directory);

        return Answered(fileSystem, directory) is true ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    }

    /// <summary>
    /// How paths compare where <paramref name="path"/> is, or will be: as <see cref="In"/> asks the nearest directory of it
    /// that exists - itself where it does - for a directory that is to be made is made on the file system of the one it is
    /// made in. Asked once, of one directory, however deep the path is.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="path">A path, whole, that need not exist yet.</param>
    public static StringComparer Nearest(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(path);

        return In(fileSystem, NearestDirectory(fileSystem, path));
    }

    /// <summary><paramref name="path"/>, made whole, or the nearest directory above it that exists - its root where none does.</summary>
    private static string NearestDirectory(IFileSystem fileSystem, string path)
    {
        var at = Path.GetFullPath(path);

        while (!fileSystem.DirectoryExists(at) && Path.GetDirectoryName(at) is { } above)
        {
            at = above;
        }

        return at;
    }

    /// <summary>
    /// Whether the file system finds names in another case where <paramref name="directory"/> is: asked of the directory by
    /// a name it holds (<see cref="Asked"/>), else of the folder above it by its own path in another case; null where
    /// neither can answer - it holds no name to ask by, and its path has no letter whose case can change.
    /// </summary>
    private static bool? Answered(IFileSystem fileSystem, string directory)
        => Asked(fileSystem, directory) ?? (OtherCase(directory) is { } otherCase ? fileSystem.DirectoryExists(otherCase) : null);

    /// <summary>How the start of one path compares with another's where two whole ones compare as <paramref name="paths"/> does.</summary>
    /// <param name="paths">How paths compare (<see cref="In"/>).</param>
    public static StringComparison ComparisonOf(StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return paths.Equals("a", "A") ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>
    /// Whether <paramref name="directory"/> finds a name it holds in another case, asked by one it holds whose other case
    /// it does not hold as well - a directory holding both spellings tells them apart; null where it holds no name to ask
    /// by, or cannot be listed.
    /// </summary>
    private static bool? Asked(IFileSystem fileSystem, string directory)
    {
        List<string> names;

        try
        {
            if (!fileSystem.DirectoryExists(directory))
            {
                return null;
            }

            names = [.. fileSystem.EnumerateDirectories(directory).Concat(fileSystem.EnumerateFiles(directory, recursive: false)).Select(Path.GetFileName).OfType<string>()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var held = names.ToHashSet(StringComparer.Ordinal);

        foreach (var name in names)
        {
            if (OtherCase(name) is not { } other)
            {
                continue;
            }

            if (held.Contains(other))
            {
                return false;
            }

            return fileSystem.KindOf(Path.Combine(directory, other)) != PathKind.None;
        }

        return null;
    }

    /// <summary><paramref name="name"/> in upper case, or in lower case where it is all upper already; null where it has no letter whose case can change.</summary>
    internal static string? OtherCase(string name)
    {
        var other = name.ToUpperInvariant();

        if (other == name)
        {
            other = name.ToLowerInvariant();
        }

        return other == name ? null : other;
    }

    /// <summary>
    /// <paramref name="path"/> as the tree at <paramref name="root"/> spells it, part by part as each directory lists its
    /// names - the very spelling where the tree holds one so spelled, and otherwise, where its file system finds a name in
    /// any case, the one it holds in another case - or null where it holds nothing there.
    /// </summary>
    /// <param name="fileSystem">The file system to ask.</param>
    /// <param name="root">The tree's root, a directory that exists.</param>
    /// <param name="path">A path relative to it, with forward separators.</param>
    public static string? Spelled(IFileSystem fileSystem, string root, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(path);

        var names = In(fileSystem, root);
        var parts = path.Split('/');
        var directory = root;

        for (var index = 0; index < parts.Length; index++)
        {
            if (!fileSystem.DirectoryExists(directory))
            {
                return null;
            }

            // What a directory along the path holds is a directory; the path itself may be anything.
            var held = fileSystem.EnumerateDirectories(directory);
            var listed = (index == parts.Length - 1 ? held.Concat(fileSystem.EnumerateFiles(directory, recursive: false)) : held).Select(Path.GetFileName).ToList();
            var name = listed.Find(name => string.Equals(name, parts[index], StringComparison.Ordinal)) ?? listed.Find(name => names.Equals(name, parts[index]));

            if (name is null)
            {
                return null;
            }

            parts[index] = name;
            directory = Path.Combine(directory, name);
        }

        return string.Join('/', parts);
    }
}
