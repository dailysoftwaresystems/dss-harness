namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How a tree's TypeScript and JavaScript files import each other, as the compiler resolved it: what a change is followed by.
/// What a name is bound to may turn on every file its own reaches - a type inferred through several - so each file that
/// reaches a changed one, at any remove, is asked again, and no other.
/// </summary>
internal sealed class TypeScriptImports
{
    /// <summary>The mark of a module the compiler finds nothing of (<see cref="ExtractDynamic.Kind"/>).</summary>
    public const string Unfound = "unfound-module";

    private readonly Dictionary<string, File> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _importers = new(StringComparer.Ordinal);

    /// <summary>The projects of that tree; null where the bind that left them told none.</summary>
    public TypeScriptProjects? Projects { get; set; }

    /// <summary>The digest of the tree they are of; null where that is not told.</summary>
    public string? Tree { get; private set; }

    /// <summary>Each file that imports a module nothing was found of.</summary>
    private readonly HashSet<string> _unfound = new(StringComparer.Ordinal);

    /// <summary>Each file a name of which was bound to nothing - a module, a name written alone, a member -: what one that declares to every file may give it.</summary>
    private readonly HashSet<string> _unbound = new(StringComparer.Ordinal);

    /// <summary>
    /// Holds what <paramref name="bound"/> holds as the tree of <paramref name="tree"/>'s, whose files are <paramref name="linked"/>: every
    /// other file as it was, and one of <paramref name="changed"/> no longer there let go - a step each of the two, whatever the tree holds.
    /// </summary>
    public void Put(string? tree, IReadOnlySet<string> linked, IReadOnlySet<string> changed, IReadOnlyDictionary<string, CodeGraphBoundFile> bound)
    {
        foreach (var gone in Work.Each(changed).Where(path => !linked.Contains(path)))
        {
            Take(gone);
        }

        foreach (var (path, file) in bound)
        {
            Work.Step();
            Take(path);

            var targets = file.Extract.Imports.Where(import => import.Form == CodeImportForms.Relative).Select(import => CodeGraphIds.Clean(CodeGraphIds.In(TypeScriptProjects.FolderOf(path), import.Target))).ToHashSet(StringComparer.Ordinal);
            _files[path] = new(targets, IsModule(path, file.Extract));

            // One found in a file nothing leads to a source from may be led there by a file that comes.
            if (file.Extract.Dynamic.Any(mark => mark.Kind is Unfound or CodeGraphResolverMarks.Unplaced))
            {
                _unfound.Add(path);
            }

            if (file.Extract.Dynamic.Any(mark => mark.Kind is TypeScriptBinder.Undeclared or JsReading.AnyValue or Unfound or CodeGraphResolverMarks.Unplaced))
            {
                _unbound.Add(path);
            }

            foreach (var target in targets)
            {
                (_importers.TryGetValue(target, out var importers) ? importers : _importers[target] = new(StringComparer.Ordinal)).Add(path);
            }
        }

        Tree = tree;
    }

    /// <summary>
    /// The files to ask again of <paramref name="linked"/> for <paramref name="changed"/>; null where every one is: a configuration or a
    /// manifest moved, or a file whose declarations every other sees with no import. A file come or gone may be what a module's
    /// name finds, so each file that imports one of its name, and each with a module nothing was found of, is asked too.
    /// </summary>
    /// <param name="linked">The files the graph links.</param>
    /// <param name="changed">Each path the change names.</param>
    /// <param name="moved">Each file no change names whose own names may be of others now: what they find is none the graph reads.</param>
    /// <param name="beside">Each file of code the graph does not hold that came or went beside its own, or that declares to every file and holds other than it did: a module's name may find it, or find another without it, and it may declare what was bound to nothing.</param>
    /// <param name="held">What the graph holds of a file once the change is made, by its path.</param>
    /// <param name="isConfiguration">Whether a JSON of the tree may say how files are compiled, by its path; null where each file is compiled as the last bind left it, whatever a JSON says.</param>
    /// <param name="boundWhole">Told why every one is asked, where every one is.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task<IReadOnlyCollection<string>?> ReachedAsync(
        IReadOnlySet<string> linked,
        IReadOnlySet<string> changed,
        IReadOnlySet<string> moved,
        IReadOnlySet<string> beside,
        Func<string, FileExtract?> held,
        Func<string, CancellationToken, Task<bool>>? isConfiguration,
        Action<string> boundWhole,
        CancellationToken cancellationToken)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var open = new Queue<string>();
        ILookup<string, string>? stems = null;

        foreach (var path in changed.Order(StringComparer.Ordinal))
        {
            Work.Step();
            var name = CodeGraphIds.FileName(path);

            if (isConfiguration is not null && (name == "package.json" || (name.EndsWith(".json", StringComparison.Ordinal) && await isConfiguration(path, cancellationToken).ConfigureAwait(false))))
            {
                return Whole($"'{path}' changed, which says how the files of its project are compiled");
            }

            var (was, stands) = (_files.GetValueOrDefault(path), linked.Contains(path));

            if (was is { Module: false } || (stands && held(path) is { } extract && !IsModule(path, extract)))
            {
                return Whole($"'{path}' changed, which declares to every file, as no module does: each file sees what it declares");
            }

            if (TypeScriptProjects.IsCode(path) && was is null == stands)
            {
                stems ??= Work.Each(_importers.Keys).ToLookup(StemOf, StringComparer.Ordinal);

                foreach (var importer in _unfound.Concat(stems[StemOf(path)].SelectMany(target => _importers[target])))
                {
                    Reach(importer);
                }
            }

            Reach(path);
        }

        foreach (var path in moved)
        {
            Reach(path);
        }

        // One of the tree's own of its name is compiled no more where the one that came is found first, and again where that one went.
        var own = beside.Count == 0 ? null : Work.Each(linked).ToLookup(StemOf, StringComparer.Ordinal);

        foreach (var path in beside)
        {
            Work.Step();
            stems ??= Work.Each(_importers.Keys).ToLookup(StemOf, StringComparer.Ordinal);

            foreach (var importer in _unbound.Concat(own![StemOf(path)]).Concat(stems[StemOf(path)].SelectMany(target => _importers[target])))
            {
                Reach(importer);
            }
        }

        while (open.TryDequeue(out var path))
        {
            foreach (var importer in _importers.GetValueOrDefault(path) ?? [])
            {
                Work.Step();
                Reach(importer);
            }
        }

        return [.. reached.Where(linked.Contains)];

        void Reach(string path)
        {
            if (reached.Add(path))
            {
                open.Enqueue(path);
            }
        }

        IReadOnlyCollection<string>? Whole(string why)
        {
            boundWhole(why);
            return null;
        }
    }

    /// <summary>
    /// Whether what the file at <paramref name="path"/> declares is seen through its imports alone: not of one that is no module, nor of a module that declares
    /// in another's name (<c>declare module './cart'</c>) or to the program (<c>declare global</c>), which every file sees that sees that one.
    /// </summary>
    private static bool IsModule(string path, FileExtract extract)
        => extract.Scopes.Any(scope => scope.Open && scope.Name.Whole() == path)
            && !Work.Each(extract.Nodes).Any(node => node.Parent is null && (node.Scope is null || node.SubKind == "module"));

    /// <summary>What a module's name may find <paramref name="path"/> by, whatever it ends with: its path with no extension, a folder's for its index.</summary>
    private static string StemOf(string path)
    {
        var (folder, name) = (TypeScriptProjects.FolderOf(path), CodeGraphIds.FileName(path));
        var stem = name[..(name.IndexOf('.', 1) is var dot and > 0 ? dot : name.Length)];
        return stem == "index" ? folder : CodeGraphIds.In(folder, stem);
    }

    /// <summary>What names <paramref name="path"/> as a module, but for its extension: its path without it, a folder's for its index.</summary>
    /// <param name="path">A file's path from the root.</param>
    public static string ModuleOf(string path)
    {
        var bare = Endings.FirstOrDefault(ending => path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) is { } ending ? path[..^ending.Length] : path;
        return CodeGraphIds.FileName(bare) == "index" ? TypeScriptProjects.FolderOf(bare) : bare;
    }

    /// <summary>The extensions a module's name leaves out, a declaration's before the one it ends with.</summary>
    private static readonly string[] Endings = [".d.ts", ".d.mts", ".d.cts", ".ts", ".tsx", ".mts", ".cts", ".js", ".jsx", ".mjs", ".cjs"];

    private void Take(string path)
    {
        _unfound.Remove(path);
        _unbound.Remove(path);

        if (_files.Remove(path, out var file))
        {
            foreach (var target in file.Targets)
            {
                _importers[target].Remove(path);
            }
        }
    }

    /// <summary>One file: what it imports, and whether it is a module itself.</summary>
    private sealed record File(IReadOnlySet<string> Targets, bool Module);
}
