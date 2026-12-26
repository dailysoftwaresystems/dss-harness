namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How a tree's TypeScript and JavaScript files see each other, as the compiler resolved it - by an import, or by a name bound into another file that none imports: a component
/// registered for every template, a declaration to the program -: what a change is followed by. What a name is bound to may turn on every file its own reaches - a type inferred
/// through several - so each file that reaches a changed one, at any remove, is asked again, and no other.
/// </summary>
internal sealed class TypeScriptImports
{
    /// <summary>The mark of a module the compiler finds nothing of (<see cref="ExtractDynamic.Kind"/>).</summary>
    public const string Unfound = "unfound-module";

    private readonly Dictionary<string, File> _files = new(StringComparer.Ordinal);

    /// <summary>Each file that sees another, by that one's path; and by the id of a declaration whose id tells no file, one a file that is no module makes to the program.</summary>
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

            // A name none of the file's imports brings is bound into another file all the same.
            foreach (var target in file.Extract.References.SelectMany(reference => reference.Targets ?? []))
            {
                targets.Add(FileOf(target, linked.Contains) ?? target);
            }

            targets.Remove(path);
            var module = IsModule(path, file.Extract);
            _files[path] = new(targets, module, module ? [] : [.. Work.Each(file.Extract.Nodes).Select(node => node.Id.Whole()).Where(id => FileOf(id, linked.Contains) is null)],
                [.. (file.Extract.Shape?.Modules ?? new Dictionary<string, string>()).Where(named => named.Key[0] is not ('.' or '/' or '#'))]);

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

    /// <summary>By each file of the tree a file the graph does not link names, the files of the tree that come to that one: an import as much as one written.</summary>
    private ILookup<string, string> _behind = Array.Empty<string>().ToLookup(path => path);

    /// <summary>Holds what the files the graph does not link name, <paramref name="outside"/>, in place of what it held of them.</summary>
    /// <param name="outside">Each such file, by it, with who names it; one may name another of them.</param>
    public void Behind(IReadOnlyDictionary<string, TypeScriptOutside> outside)
    {
        var behind = new HashSet<(string Path, string By)>();

        foreach (var held in outside.Values.Where(held => held.Names is { Count: > 0 }))
        {
            var (met, open) = (new HashSet<string>(held.By.Keys, StringComparer.Ordinal), new Stack<string>(held.By.Keys));

            while (open.TryPop(out var one))
            {
                Work.Step();

                if (!outside.TryGetValue(one, out var next))
                {
                    behind.UnionWith(held.Names!.Select(path => (path, one)));
                    continue;
                }

                foreach (var by in next.By.Keys.Where(met.Add))
                {
                    open.Push(by);
                }
            }
        }

        _behind = behind.ToLookup(one => one.Path, one => one.By, StringComparer.Ordinal);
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
    /// <returns>The files it names or asks at once, and all that reach one of those, themselves among them.</returns>
    public async Task<(IReadOnlySet<string> Direct, IReadOnlyCollection<string> All)?> ReachedAsync(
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

        var direct = reached.Where(linked.Contains).ToHashSet(StringComparer.Ordinal);

        while (open.TryDequeue(out var path))
        {
            foreach (var importer in (_files.GetValueOrDefault(path)?.Declares ?? []).Prepend(path).SelectMany(seen => _importers.GetValueOrDefault(seen) ?? []).Concat(_behind[path]))
            {
                Work.Step();
                Reach(importer);
            }
        }

        return (direct, [.. reached.Where(linked.Contains)]);

        void Reach(string path)
        {
            if (reached.Add(path))
            {
                open.Enqueue(path);
            }
        }

        (IReadOnlySet<string>, IReadOnlyCollection<string>)? Whole(string why)
        {
            boundWhole(why);
            return null;
        }
    }

    /// <summary>Each name a file of the tree declares to every file, with that file's path.</summary>
    public IEnumerable<(string Name, string Path)> Everywhere()
        => Work.Each(_files).SelectMany(file => file.Value.Declares.Select(id => (id[(id.IndexOf(':', StringComparison.Ordinal) + 1)..].Split(IdParts)[0], file.Key))).Distinct();

    /// <summary>Each name <paramref name="extract"/>, of a file that is no module or declares in another's name, declares to every file.</summary>
    /// <param name="extract">What the file holds.</param>
    public static IEnumerable<string> DeclaredEverywhere(FileExtract extract)
        => Work.Each(extract.Nodes).Where(node => node.Parent is null && node.Scope is null).Select(node => node.Name).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="extract"/>, of a file that is no module or declares in another's name, adds to what others declare: in a module's name (<c>declare module './cart'</c>), or by an interface or
    /// a namespace every file sees, each of which another of its name is one with.
    /// </summary>
    /// <param name="extract">What the file holds.</param>
    public static bool AddsToOthers(FileExtract extract)
        => Work.Each(extract.Nodes).Any(node => node.Parent is null && (node.Kind == CodeNodeKinds.Namespace ? node.Scope is null || node.SubKind == "module" : node is { Scope: null, SubKind: "interface" }));

    /// <summary>Each module a file named by no path that is a file of the tree, with that file, once: a step each such name, and nothing read of any file again.</summary>
    /// <param name="but">The files whose names are left out.</param>
    public IEnumerable<KeyValuePair<string, string>> NamedModules(IReadOnlySet<string> but) => Work.Each(_files).Where(file => !but.Contains(file.Key)).SelectMany(file => file.Value.Named).Distinct();

    /// <summary>Each file a name of which was bound to nothing: what another gains may give it.</summary>
    public IReadOnlySet<string> Unbound => _unbound;

    private static readonly char[] IdParts = ['.', '#', '~', '('];

    /// <summary>
    /// Whether what the file at <paramref name="path"/> declares is seen through its imports alone: not of one that is no module, nor of a module that declares
    /// in another's name (<c>declare module './cart'</c>) or to the program (<c>declare global</c>), which every file sees that sees that one.
    /// The code at a module's top, a node of its own, declares nothing.
    /// </summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="extract">What it holds.</param>
    public static bool IsModule(string path, FileExtract extract)
        => VueExtractor.IsComponent(path) || extract.Scopes.Any(scope => scope.Open && scope.Name.Whole() == path)
            && !Work.Each(extract.Nodes).Any(node => node.Parent is null && (node.Scope is null || node is { Kind: CodeNodeKinds.Namespace, SubKind: "module" }));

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

    /// <summary>
    /// The file <paramref name="linked"/> tells to be of the tree the declaration of <paramref name="id"/> is of, as the id of one a module makes begins with its path; null of any other. The longest path of
    /// one that begins another's: a step each part of it.
    /// </summary>
    public static string? FileOf(string id, Func<string, bool> linked)
    {
        var start = id.IndexOf(':', StringComparison.Ordinal) + 1;
        var file = linked(id[start..]) ? id[start..] : null;

        for (var end = id.LastIndexOfAny(['.', '#', '~']); file is null && end > start; end = id.LastIndexOfAny(['.', '#', '~'], end - 1))
        {
            Work.Step();
            file = linked(id[start..end]) ? id[start..end] : null;
        }

        return file;
    }

    /// <summary>One file: what it sees - each file, and each declaration whose id tells no file -, whether it is a module itself, the ids it declares that tell no file, and each module it names by no path that is a file of the tree, with that file.</summary>
    private sealed record File(IReadOnlySet<string> Targets, bool Module, IReadOnlyList<string> Declares, IReadOnlyList<KeyValuePair<string, string>> Named);
}
