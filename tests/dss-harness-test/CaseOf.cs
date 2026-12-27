using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, save that it finds <paramref name="root"/>, and a name <paramref name="root"/> or a directory above
/// it holds, by its name in another case only where <paramref name="folds"/> says so: a file system that folds case, or one
/// that does not, whatever this machine's does - from the root of its volume down to what the root holds. A directory above
/// the root holds the root's own next part alone: what else stands there is every other test's and program's, comes and goes
/// meanwhile, and would be listed anew for each name asked.
/// </summary>
/// <param name="inner">The file system every other member passes through to.</param>
/// <param name="root">The directory whose file system is asked how it compares names (<see cref="PathCase.In"/>, <see cref="PathCase.Permitting"/>).</param>
/// <param name="folds">Whether it finds the directory, and a name it or a directory above it holds, by its name in another case.</param>
internal sealed class CaseOf(IFileSystem inner, string root, bool folds) : PassThroughFileSystem(inner)
{
    public override bool DirectoryExists(string path)
        => path != root && string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ? folds : base.DirectoryExists(path);

    public override IEnumerable<string> EnumerateDirectories(string path)
        => NextOf(path) is { } next ? [Path.Combine(path, next)] : base.EnumerateDirectories(path);

    public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        => !recursive && NextOf(path) is not null ? [] : base.EnumerateFiles(path, recursive);

    /// <summary>
    /// A name directly in the root, or in a directory above it, spelled otherwise than that directory holds it: the entry
    /// held in another case where the file system folds, and nothing where it does not; any other path as the real file
    /// system answers.
    /// </summary>
    public override PathKind KindOf(string path)
    {
        if (Path.GetDirectoryName(path) is not { } parent || !PathContainment.IsInsideOrSame(parent, root, StringComparison.OrdinalIgnoreCase))
        {
            return base.KindOf(path);
        }

        // The directory as the root spells it, which the real file system holds so spelled.
        var holder = root[..parent.Length];
        var name = Path.GetFileName(path);
        var held = EnumerateDirectories(holder).Concat(EnumerateFiles(holder, recursive: false)).Select(Path.GetFileName).ToList();

        if (held.Contains(name, StringComparer.Ordinal))
        {
            return base.KindOf(Path.Combine(holder, name));
        }

        return folds && held.Find(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase)) is { } spelled
            ? base.KindOf(Path.Combine(holder, spelled))
            : PathKind.None;
    }

    /// <summary>The part of the root's path that stands directly in <paramref name="path"/>, a directory above it; null for any other.</summary>
    private string? NextOf(string path)
        => PathContainment.IsBelow(path, root, StringComparison.Ordinal)
            ? root[path.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)[0]
            : null;
}
