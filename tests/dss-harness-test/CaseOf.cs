using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, save that it finds <paramref name="root"/>, and a name <paramref name="root"/> or a directory above
/// it holds, by its name in another case only where <paramref name="folds"/> says so: a file system that folds case, or one
/// that does not, whatever this machine's does - from the root of its volume down to what the root holds.
/// </summary>
/// <param name="inner">The file system every other member passes through to.</param>
/// <param name="root">The directory whose file system is asked how it compares names (<see cref="PathCase.In"/>, <see cref="PathCase.Permitting"/>).</param>
/// <param name="folds">Whether it finds the directory, and a name it or a directory above it holds, by its name in another case.</param>
internal sealed class CaseOf(IFileSystem inner, string root, bool folds) : PassThroughFileSystem(inner)
{
    public override bool DirectoryExists(string path)
        => path != root && string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ? folds : base.DirectoryExists(path);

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
        var held = base.EnumerateDirectories(holder).Concat(base.EnumerateFiles(holder, recursive: false)).Select(Path.GetFileName).ToList();

        if (held.Contains(name, StringComparer.Ordinal))
        {
            return base.KindOf(Path.Combine(holder, name));
        }

        return folds && held.Find(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase)) is { } spelled
            ? base.KindOf(Path.Combine(holder, spelled))
            : PathKind.None;
    }
}
