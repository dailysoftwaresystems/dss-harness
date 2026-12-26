namespace DssHarness.Core.Codebase;

/// <summary>
/// Which of the repository's code a name a file writes may bind to, where its language binds a name only to what its project's
/// compilation holds (<see cref="ICodeGraphExtractor.BindsInProject"/>): the code of each project that may build the file - every
/// project of a kind that builds its language (<see cref="ICodeGraphExtractor.BuiltBy"/>) at or above its folder, whose own
/// items may take it in - and of every project those reference, at any remove, as the compiler sees them: each a project file
/// names in a <c>ProjectReference</c>, found by its file name. A project's code is every file below its folder, and below each
/// folder an item of its takes files in from outside it (<see cref="ExtractItem.Files"/>), up to the first wildcard - more than it
/// compiles, never less. Nothing is kept from a file where what a project compiles against is not told: a project of those whose
/// file is not read, that names a project no file of the tree is, or says it compiles against what is not seen
/// (<see cref="FileExtract.ProjectsUnseen"/>) - and where a file projects import says so, from no file at all. A file of no such
/// project is kept from nothing either. Found once for each folder a name is written in. What each file gives is read once
/// for the file (<see cref="Of"/>) and kept with the link's tables, so the projects are read from those tables as a change
/// left them, never from every file again. Which of those projects run a source generator no table names
/// (<see cref="CodeGraphFile.Generators"/>) is told alike (<see cref="Generated"/>).
/// </summary>
internal sealed class CodeProjectsSeen
{
    /// <summary>The languages of this build's implementations whose code binds names in its project alone (<see cref="ICodeGraphExtractor.BindsInProject"/>).</summary>
    private static readonly HashSet<string> Binding = CodeGraphExtractors.OfThisBuild.All.Where(extractor => extractor.BindsInProject).Select(extractor => extractor.Language).ToHashSet(StringComparer.Ordinal);

    /// <summary>The kinds of project that build one of those languages (<see cref="ICodeGraphExtractor.BuiltBy"/>).</summary>
    private static readonly HashSet<string> Kinds = CodeGraphExtractors.OfThisBuild.All.Where(extractor => extractor.BindsInProject).SelectMany(extractor => extractor.BuiltBy ?? []).ToHashSet(StringComparer.Ordinal);

    private readonly bool _untold;
    private readonly bool _anyGenerated;
    private readonly KeptLists<string, CodeProject> _byFolder;
    private readonly KeptLists<string, CodeProject> _byName;
    private readonly Dictionary<string, Seen?> _seen = new(StringComparer.Ordinal);

    /// <summary>The projects of a tree, as its link's tables hold them.</summary>
    /// <param name="byFolder">Every project by the folder its file stands in, in their paths' order.</param>
    /// <param name="byName">Every project by its file's name, in their paths' order.</param>
    /// <param name="untold">Whether a file says what projects compile against is not seen (<see cref="Of"/>).</param>
    /// <param name="anyGenerated">Whether a project runs a generator no table names.</param>
    public CodeProjectsSeen(KeptLists<string, CodeProject> byFolder, KeptLists<string, CodeProject> byName, bool untold, bool anyGenerated)
    {
        ArgumentNullException.ThrowIfNull(byFolder);
        ArgumentNullException.ThrowIfNull(byName);

        _byFolder = byFolder;
        _byName = byName;
        _untold = untold;
        _anyGenerated = anyGenerated;
    }

    /// <summary>
    /// What <paramref name="file"/> gives the projects: the project it is, where it is the file of a project of a kind that
    /// builds a language that binds names in its project alone; and whether it says what such projects compile against is not
    /// seen - a solution of such a kind, or a file of no such kind, that says so (<see cref="FileExtract.ProjectsUnseen"/>).
    /// </summary>
    /// <param name="file">A file of the tree, with its extract.</param>
    public static (CodeProject? Project, bool Untold) Of(CodeGraphFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Language is not { } language || !Kinds.Contains(language))
        {
            // A project of a kind whose code binds names otherwise says it of itself alone.
            return (null, file.Extract is { ProjectsUnseen: true } other && !other.Nodes.Any(node => node.Kind == CodeNodeKinds.Project));
        }

        if (file.Extract is not { } extract || extract.Nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Project) is not { } node)
        {
            return (null, false);
        }

        return node.SubKind == CodeSubKinds.Solution ? (null, extract.ProjectsUnseen) : (new CodeProject(file.Path, extract) { Generated = file.Generators is not null }, false);
    }

    /// <summary>
    /// Whether code of <paramref name="from"/>, of the language <paramref name="fromLanguage"/>, may bind a name to a declaration
    /// of <paramref name="target"/>, of <paramref name="targetLanguage"/>: always, but where both bind names in their project
    /// alone - then where <paramref name="target"/> is below the folders of the projects <paramref name="from"/> sees, or nothing
    /// says which those are.
    /// </summary>
    /// <param name="from">The path of the file the name is written in, relative to the tree with forward separators.</param>
    /// <param name="fromLanguage">Its implementation's name.</param>
    /// <param name="target">The path of the file the declaration is in.</param>
    /// <param name="targetLanguage">Its implementation's name.</param>
    public bool Sees(string from, string? fromLanguage, string target, string? targetLanguage)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(target);

        if (_untold || !Binds(fromLanguage) || !Binds(targetLanguage))
        {
            return true;
        }

        var folder = CodeGraphIds.DirectoryOf(from);

        if (!_seen.TryGetValue(folder, out var seen))
        {
            _seen[folder] = seen = SeenFrom(folder);
        }

        return seen is null || seen.Folders.Any(root => root.Length == 0 || target.StartsWith(root, StringComparison.Ordinal));
    }

    /// <summary>Whether code of <paramref name="language"/> binds a name only to what its project's compilation holds (<see cref="ICodeGraphExtractor.BindsInProject"/>).</summary>
    /// <param name="language">An implementation's name; null for a file none reads.</param>
    public static bool Binds(string? language) => language is not null && Binding.Contains(language);

    /// <summary>
    /// Whether code of the file at <paramref name="from"/> sees what a generator no table names writes: a project it sees - one at or
    /// above its folder, or one those reference at any remove - runs one (<see cref="CodeGraphFile.Generators"/>); where which
    /// projects it sees is not told, or none is at or above it, any project of the tree's that runs one.
    /// </summary>
    /// <param name="from">The path of the file the name is written in, relative to the tree with forward separators.</param>
    public bool Generated(string from)
    {
        ArgumentNullException.ThrowIfNull(from);

        if (_untold || !_anyGenerated)
        {
            return _anyGenerated;
        }

        var folder = CodeGraphIds.DirectoryOf(from);

        if (!_seen.TryGetValue(folder, out var seen))
        {
            _seen[folder] = seen = SeenFrom(folder);
        }

        return seen?.Generated ?? true;
    }

    /// <summary>
    /// The folders of the projects code in <paramref name="folder"/> sees: those of each project at or above it, and of each it
    /// references at any remove - each project once, on a stack of its own - and whether one of them runs a generator no table
    /// names; null where none is at or above it, or one of those it sees says nothing of what it compiles against: says so,
    /// or names a project no file of the tree is.
    /// </summary>
    private Seen? SeenFrom(string folder)
    {
        var pending = new Stack<CodeProject>();

        for (var at = folder; ; at = CodeGraphIds.DirectoryOf(at))
        {
            foreach (var project in _byFolder[at])
            {
                pending.Push(project);
            }

            if (at.Length == 0)
            {
                break;
            }
        }

        if (pending.Count == 0)
        {
            return null;
        }

        var visited = new HashSet<CodeProject>(ReferenceEqualityComparer.Instance);
        var folders = new SortedSet<string>(StringComparer.Ordinal);
        var generated = false;

        while (pending.TryPop(out var project))
        {
            if (!visited.Add(project))
            {
                continue;
            }

            if (project.Untold)
            {
                return null;
            }

            folders.UnionWith(project.Roots);
            generated |= project.Generated;

            foreach (var name in project.References)
            {
                if (_byName[name] is not { Count: > 0 } named)
                {
                    return null;
                }

                foreach (var referenced in named)
                {
                    pending.Push(referenced);
                }
            }
        }

        return new Seen([.. folders], generated);
    }

    /// <summary>The folders, each ending with a separator - the tree's root as empty - whose files the projects code sees compile, and whether one of those projects runs a generator no table names.</summary>
    private sealed record Seen(IReadOnlyList<string> Folders, bool Generated);

}

/// <summary>A project of a kind whose code binds names in its project alone, as its file says it (<see cref="CodeProjectsSeen.Of"/>).</summary>
internal sealed class CodeProject
{
    /// <summary>The project the file at <paramref name="path"/> says, by <paramref name="extract"/>.</summary>
    /// <param name="path">The project file's path, from the tree's root.</param>
    /// <param name="extract">What the project file says.</param>
    public CodeProject(string path, FileExtract extract)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(extract);

        Path = path;
        Folder = CodeGraphIds.DirectoryOf(path);
        Untold = extract.ProjectsUnseen;
        References = [.. extract.References.Where(reference => reference.Kind == CodeEdgeKinds.ProjectReference).Select(reference => reference.Name).Distinct(StringComparer.Ordinal)];

        var own = Folder.Length == 0 ? string.Empty : Folder + "/";
        var roots = new SortedSet<string>(StringComparer.Ordinal) { own };

        foreach (var file in (extract.Items ?? []).SelectMany(item => item.Files).Where(file => file.StartsWith("../", StringComparison.Ordinal)))
        {
            if (Rooted(Folder, file) is { } root)
            {
                roots.Add(root);
            }
            else
            {
                Untold = true;
            }
        }

        Roots = [.. roots];
    }

    /// <summary>The project file's path, from the tree's root: what the tables keep each file's project by.</summary>
    public string Path { get; }

    /// <summary>Whether its build runs a generator no table names (<see cref="CodeGraphFile.Generators"/>).</summary>
    public bool Generated { get; init; }

    /// <summary>The folder its file stands in, relative to the tree - the root as empty.</summary>
    public string Folder { get; }

    /// <summary>The folders whose files it may compile, each ending with a separator - the tree's root as empty.</summary>
    public IReadOnlyList<string> Roots { get; }

    /// <summary>The file names of the projects it references, as its file names them, each once: each project of the tree a name is.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>Whether what it compiles against is not told by its own file: it says so, or an item of it takes in files from above the tree.</summary>
    public bool Untold { get; }

    /// <summary>
    /// The folder below which <paramref name="file"/>, an item's path or glob from <paramref name="folder"/> that climbs out
    /// of it, names files: its climbs taken, up to its first part with a wildcard - followed by a separator, the tree's root
    /// as empty; null where it climbs above the tree.
    /// </summary>
    private static string? Rooted(string folder, string file)
    {
        var parts = folder.Length == 0 ? new List<string>() : [.. folder.Split('/')];
        var written = file.Split('/');

        // The last part is the file's own name, or a pattern of names: what stands before it is the folder.
        for (var at = 0; at < written.Length - 1; at++)
        {
            var part = written[at];

            if (part.IndexOfAny(['*', '?']) >= 0)
            {
                break;
            }

            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return parts.Count == 0 ? string.Empty : string.Join('/', parts) + "/";
    }
}
