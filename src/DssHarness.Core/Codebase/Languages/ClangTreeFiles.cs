using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>Where a name of a file leads.</summary>
/// <param name="Whole">The file, whole: as the system names what it opens by the name, or the name's own text made whole where it opens none.</param>
/// <param name="Path">Its path from the tree's root, as the tree lists it where it does; null of one outside the tree.</param>
/// <param name="IsListed">Whether the tree lists it.</param>
/// <param name="Stands">Whether the system opens a file by the name.</param>
internal sealed record ClangFile(string Whole, string? Path, bool IsListed, bool Stands);

/// <summary>
/// Which file of the tree a name is that a build writes or clang gives back: the one owner of it, for the child that reads and for who asks it, on either side of a change. A name is never compared as text, for one file
/// has many: in another letter case, by <c>..</c>, by a link in the tree or to it, by a short name. The system is asked what it opens by the name, once a distinct name, and that is the file. Clang's own answer is not
/// taken: with files laid over the tree (<see cref="ClangTexts"/>) it gives back, for each that stands, the name it was asked by. A file that is gone the system opens by no name: one laid is told as clang finds it,
/// by the path it is laid at, and any other by where the name would lead.
/// </summary>
/// <param name="files">Asks the system.</param>
/// <param name="root">The tree's root, whole.</param>
/// <param name="listed">The tree's files by their paths from the root, of two that differ in letter case alone the one that counts first; null where every file below the root is one.</param>
internal sealed class ClangTreeFiles(IFileSystem files, string root, IEnumerable<string>? listed)
{
    private readonly CodeGraphTreeRoot _root = CodeGraphTreeRoot.Of(files, root);
    private readonly Lazy<HashSet<string>?> _listed = new(() => listed is null ? null : new(listed, PathCase.Nearest(files, root)));
    private readonly Dictionary<string, ClangFile> _asked = new(StringComparer.Ordinal);

    /// <summary>The file <paramref name="name"/> is.</summary>
    /// <param name="name">A whole path, as it is written: a <c>..</c> in it is the system's to take.</param>
    /// <param name="laid">The tree's file laid at each path (<see cref="ClangTexts.ByPath"/>); null where none is.</param>
    /// <exception cref="IOException">A place on the way could not be looked at: it is raised, never taken for one with no file.</exception>
    /// <exception cref="UnauthorizedAccessException">So where this process may not.</exception>
    /// <exception cref="UntoldPathException">So where what it leads to cannot be told.</exception>
    internal ClangFile Of(string name, IReadOnlyDictionary<string, string>? laid = null)
    {
        // As clang does: what is laid at a path is found before what stands there, by the path's text made whole.
        if (laid is { Count: > 0 } && laid.TryGetValue(Path.GetFullPath(name), out var own))
        {
            return new(Path.Combine(root, own), own, IsListed: true, Stands: false);
        }

        if (!_asked.TryGetValue(name, out var known))
        {
            var opened = files.OpensAt(name);
            var path = (opened ?? Led(name)) is { } place ? _root.PathOf(place) : null;
            var isListed = path is not null && _listed.Value is null;

            if (path is not null && _listed.Value?.TryGetValue(path, out var spelt) == true)
            {
                (path, isListed) = (spelt, true);
            }

            _asked[name] = known = new(opened ?? Path.GetFullPath(name), path, isListed, opened is not null);
        }

        return known;
    }

    /// <summary>
    /// <paramref name="name"/> made whole, where that still names the file the system opens by it: with a <c>..</c> after a link it may name another. What is to be asked again is kept by this, never by the file it led to,
    /// for a link on the way may lead elsewhere by then, and what it led to stand as it did.
    /// </summary>
    internal string Named(string name)
        => Path.GetFullPath(name) is var whole && (whole == name || (Of(name) is { Stands: true } file && Of(whole) is { Stands: true } same && same.Whole == file.Whole)) ? whole : name;

    /// <summary><paramref name="name"/>, which opens the tree's file <paramref name="path"/>, as it is kept (<see cref="Named"/>), where its text is another place's than the file's own, so a link on the way may come to lead elsewhere; null where it is the file's.</summary>
    internal string? Through(string name, string path)
        => Named(name) is var kept && Path.GetFullPath(kept) == kept && _root.PathOf(kept) is { } text && (text == path || _listed.Value?.Comparer.Equals(text, path) == true) ? null : kept;

    /// <summary>Where the system would open <paramref name="name"/>, though nothing is there; null of one that leads back to itself, or that the system takes for no name.</summary>
    private string? Led(string name)
    {
        try
        {
            return files.Opened(name, root).Path;
        }
        catch (Exception ex) when (ex is LinkCycleException or NoPathException)
        {
            return null;
        }
    }
}
