namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The files one file that is no code refers to - a document's links, a page's addresses, a data file's references - as
/// its reader finds them, each kept by what is known of where it begins. One file named from the referring file's own
/// folder, or from the tree's root, is an import of it, which says nothing where the tree holds no such file yet. A
/// folder is every file in it, and a pattern what it matches: paths (<see cref="ExtractPath"/>) that begin at the file's
/// own folder. What begins at a root only a server or a build knows is a path that begins anywhere, as code's does.
/// </summary>
/// <param name="file">The referring file's path, relative to the tree's root with forward separators.</param>
/// <param name="lineCount">How many lines it has: no reference stands past the last.</param>
/// <param name="treeRoot">Whether an address that begins at a root begins at the tree's.</param>
internal sealed class FileLinks(string file, int lineCount, bool treeRoot = false)
{
    private readonly List<ExtractImport> _imports = [];
    private readonly List<ExtractPath> _paths = [];
    private readonly HashSet<ExtractPath> _kept = [];

    /// <summary>Each run of imports added - one and the fallbacks after it (<see cref="ExtractImport.Fallback"/>) - but the last, each once.</summary>
    private readonly HashSet<ImportRun> _runs = [];

    /// <summary>Where the last run of imports begins.</summary>
    private int _last;

    /// <summary>
    /// The files named, in the order they were added: each run of them - an import and the fallbacks after it, the first of
    /// which the tree holds is the one - once, however many times it was added, as it stands where it was first.
    /// </summary>
    public IReadOnlyList<ExtractImport> Imports => _last < _imports.Count && _runs.Contains(new ImportRun(_imports, _last)) ? _imports.GetRange(0, _last) : _imports;

    /// <summary>The folders, the patterns and what begins at a root that is not known, in the order they were added, each once; <see langword="null"/> where there are none.</summary>
    public IReadOnlyList<ExtractPath>? Paths => _paths.Count > 0 ? _paths : null;

    /// <summary>
    /// Adds what <paramref name="address"/> names: a file, and - where <paramref name="folder"/> - the folder it may be
    /// instead, which a separator at its end says it is. One at a root that is not the tree's is a path, and only a
    /// file's, which its extension says: a route is no folder of the tree. The referring file's own name refers to
    /// nothing else. Whether it added an import.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="folder">Whether it may name a folder, which stands for every file in it.</param>
    /// <param name="apart">Whether the file's names are nothing to the referring one (<see cref="Apart"/>).</param>
    public bool Add(FileAddress address, int line, bool folder = false, bool apart = false)
    {
        if (address.Rooted && !treeRoot)
        {
            if (address.HasExtension)
            {
                Add(new ExtractPath(address.Names, FileExtract.LineWithin(line, lineCount)));
            }

            return false;
        }

        var names = address.Rooted ? FromRoot(address.Names) : address.Names;

        if (!address.Folder && CodeGraphIds.Beside(file, names) == file)
        {
            return false;
        }

        if (!address.Folder)
        {
            var import = new ExtractImport(CodeImportForms.Relative, names, line);
            Import(apart ? Apart(import) : import);
        }

        if (folder)
        {
            Folder(names, line);
        }

        return !address.Folder;
    }

    /// <summary>
    /// Adds one file: the first of <paramref name="names"/> that the tree holds, each relative to the referring file's folder,
    /// or a path of the machine, its separators forward ones (<see cref="CodeImportForms.OfPath"/>).
    /// </summary>
    /// <param name="line">The line the reference is written on.</param>
    /// <param name="names">What it may be named, in the order its reader looks.</param>
    public void File(int line, params IEnumerable<string> names)
    {
        var first = true;

        foreach (var name in names)
        {
            first &= !Import(new ExtractImport(CodeImportForms.OfPath(name), name, line) { Fallback = !first });
        }
    }

    /// <summary>
    /// Adds one file under a folder the referring file's reader names apart (<see cref="ExtractImport.Under"/>): <paramref name="file"/>
    /// relative to <paramref name="folder"/>, which is relative to the referring file's own. The folder's names are said once by
    /// the file that names the folder, whatever files stand under it.
    /// </summary>
    /// <param name="folder">The folder, relative to the referring file's folder, cleaned.</param>
    /// <param name="file">The file's name, relative to the folder, cleaned.</param>
    /// <param name="line">The line the file is named on.</param>
    public void Under(string folder, string file, int line)
        => Import(new ExtractImport(CodeImportForms.Relative, file, line) { Under = folder });

    /// <summary>
    /// Adds <paramref name="import"/>, of one file, its target made whole (<see cref="ExtractText.Whole"/>), whatever the
    /// file holds; nothing where that is blank, which names no file. Whether it was added. One that is no fallback ends the
    /// run before it, which goes where it is the same as one before it (<see cref="Imports"/>): the work is a step an import,
    /// and what is kept each run once.
    /// </summary>
    /// <param name="import">The import.</param>
    public bool Import(ExtractImport import)
    {
        if (string.IsNullOrWhiteSpace(import.Target))
        {
            return false;
        }

        if (!import.Fallback && _last < _imports.Count)
        {
            if (!_runs.Add(new ImportRun(_imports, _last)))
            {
                _imports.RemoveRange(_last, _imports.Count - _last);
            }

            _last = _imports.Count;
        }

        _imports.Add(import with { Target = ExtractText.Whole(import.Target), Line = FileExtract.LineWithin(import.Line, lineCount) });
        return true;
    }

    /// <summary>
    /// <paramref name="import"/> of a file whose names are nothing to the referring one, nor to those that import that: an
    /// image a page shows, a page it goes to. It is an export that lets no name through: no export is looked in for a name
    /// its own file uses, so where the tree holds no such file yet, it says of none of them that it is another place's.
    /// </summary>
    /// <param name="import">The import.</param>
    public static ExtractImport Apart(ExtractImport import) => import with { Export = true, Show = [] };

    /// <summary>Adds every file of the folder of <paramref name="names"/>, relative to the referring file's; nothing where the tree holds no such folder.</summary>
    /// <param name="names">The folder's names, cleaned.</param>
    /// <param name="line">The line the reference is written on.</param>
    public void Folder(string names, int line)
        => Add(new ExtractPath(names, FileExtract.LineWithin(line, lineCount)) { Beside = true, Within = "**" });

    /// <summary>
    /// Adds what the glob <paramref name="pattern"/>, relative to the referring file's folder, matches; the file or the
    /// folder it names where it is none. One that begins with a value the reader does not see
    /// (<see cref="PathText.Unseen"/>) may begin in any folder: what follows that is looked for anywhere, and nothing is
    /// where no name does.
    /// </summary>
    /// <param name="pattern">The glob.</param>
    /// <param name="line">The line the reference is written on.</param>
    public void Pattern(string pattern, int line)
        => Add(PathText.Of(
            pattern.StartsWith(PathText.Unseen, StringComparison.Ordinal) ? pattern : $"{PathText.Here}/{pattern}",
            FileExtract.LineWithin(line, lineCount),
            node: null,
            pattern: true));

    /// <summary>Adds <paramref name="path"/>; nothing where it names nothing, or is one added before.</summary>
    /// <param name="path">The path, as <see cref="PathText.Of"/> makes one.</param>
    public void Add(ExtractPath? path)
    {
        if (path is not null && _kept.Add(path))
        {
            _paths.Add(path);
        }
    }

    /// <summary>
    /// A run of imports: one and the fallbacks after it, the last of a file's list from where it begins to its end, as they
    /// stand then; two alike where each of their imports is.
    /// </summary>
    private sealed class ImportRun : IEquatable<ImportRun>
    {
        private readonly ExtractImport[] _imports;
        private readonly int _hash;

        public ImportRun(List<ExtractImport> imports, int from)
        {
            _imports = [.. imports.Skip(from)];
            _hash = _imports.Aggregate(_imports.Length, (hash, one) => HashCode.Combine(hash, one));
        }

        public bool Equals(ImportRun? other) => other is not null && other._hash == _hash && _imports.AsSpan().SequenceEqual(other._imports);

        public override bool Equals(object? obj) => Equals(obj as ImportRun);

        public override int GetHashCode() => _hash;
    }

    /// <summary>
    /// The path <paramref name="names"/> names from the tree's root, relative to the referring file's folder: the climb to
    /// the root, which reading it there takes out, and the names. The one way a reader says a path of the tree's root.
    /// </summary>
    /// <param name="names">The names, relative to the tree's root.</param>
    public string FromRoot(string names)
        => string.Concat(Enumerable.Repeat("../", file.Count(character => character == '/'))) + names;
}
