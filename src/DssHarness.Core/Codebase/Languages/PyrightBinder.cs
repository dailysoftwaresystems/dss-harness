using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Makes of the places pyright says a file's names are declared at what each of its references is bound to: the declaration that
/// stands at that very place, or the one outside the repository; and nothing, with a doubt said at its line, where pyright gives a
/// member no place, for it knows no type of what the member is reached through. No reference is bound by its name alone. What pyright
/// tells nobody, which member stands in whose place, is told by the language's own order of the bases it bound (<see cref="PythonOrders"/>).
/// </summary>
/// <param name="root">The tree's root.</param>
/// <param name="linked">The files the graph links.</param>
/// <param name="extractOf">The extract of a file as this bind reads it: bound, where it was bound already.</param>
internal sealed class PyrightBinder(CodeGraphTreeRoot root, IReadOnlySet<string> linked, Func<string, FileExtract?> extractOf)
{
    private readonly CodeGraphPlaces _places = new(root, linked, extractOf);

    private readonly Dictionary<string, ILookup<QualifiedName, ExtractNode>> _named = new(StringComparer.Ordinal);

    /// <summary>The places of <paramref name="extract"/> pyright is asked of, each once: every reference's that says where its name begins.</summary>
    public static IReadOnlyList<int> Asked(FileExtract extract)
    {
        ArgumentNullException.ThrowIfNull(extract);
        return [.. Work.Each(extract.References).Select(reference => reference.At).OfType<int>().Distinct().Order()];
    }

    /// <summary>Whether <paramref name="reference"/> names a base of the class it is made from.</summary>
    public static bool IsBase(ExtractReference reference) => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.MixesIn;

    /// <summary>The file <paramref name="extract"/> bound, each reference to what stands at the places pyright said of it.</summary>
    /// <param name="extract">What its reader read of it.</param>
    /// <param name="declared">The places of each name asked of, by where it begins.</param>
    public FileExtract Bind(FileExtract extract, IReadOnlyDictionary<int, IReadOnlyList<CodePlace>> declared)
    {
        ArgumentNullException.ThrowIfNull(extract);
        ArgumentNullException.ThrowIfNull(declared);

        var marks = new SortedDictionary<(int Line, string Why), ExtractDynamic>();
        var bound = new List<ExtractReference>(extract.References.Count);

        foreach (var reference in extract.References)
        {
            Work.Step();
            var plain = reference with { Targets = [], Perhaps = null, Constructor = null, MakesNone = false, Implied = false };

            if (plain.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } id } && plain.Kind == CodeEdgeKinds.Instantiates)
            {
                bound.Add(plain with { Targets = [id.Whole()] });
                continue;
            }

            // A method's name asked of the bases is told once they are bound (<see cref="Ordered"/>), and a fixture's by pytest.
            if (plain.Kind == CodeEdgeKinds.Overrides || PythonFixtures.Asks(plain))
            {
                bound.Add(plain);
                continue;
            }

            if (plain.At is not { } at || !declared.TryGetValue(at, out var places) || places.Count == 0)
            {
                // A name alone nothing declares is a value of the code's own; a member is one of what pyright knows no type of.
                if (!plain.Probe && (plain.At is not null || plain.Qualifier?.Kind is CodeQualifierKinds.Value or CodeQualifierKinds.Prefix))
                {
                    var mark = new ExtractDynamic(plain.Line, $"{plain.Name}, bound to nothing: pyright says no place it is declared at", MypyBinder.Untyped);
                    marks.TryAdd((mark.Line, mark.Why), mark);
                }

                bound.Add(plain);
                continue;
            }

            var reached = Each(_places.Bound(plain, places, place => OutsideOf(place.File, plain.Name)).Reference, places);

            // What is called says whether that makes a value, and no letter its name begins with.
            bound.Add(reached.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates && reached.Targets is { Count: > 0 }
                ? reached with { Kind = places.All(place => _places.NodesAt(place) is [{ Kind: CodeNodeKinds.Type }, ..]) ? CodeEdgeKinds.Instantiates : CodeEdgeKinds.Calls }
                : reached);
        }

        return extract with
        {
            Bound = true,
            References = bound,
            Edges = null,
            Dynamic = [.. extract.Dynamic.Where(mark => mark.Kind is not (MypyBinder.Untyped or PythonFixtures.Unbound) && !CodeGraphResolverMarks.IsOne(mark.Kind)), .. marks.Values],
        };
    }

    /// <summary>
    /// <paramref name="reference"/>, bound to what stands at <paramref name="places"/>, with every other declaration of the same whole name in the same file: of a name declared more than once - a function of each branch of
    /// a condition, overloads and the function they are of, a property and what sets it - pyright gives the last alone, and which one is there is known as the code runs.
    /// </summary>
    private ExtractReference Each(ExtractReference reference, IReadOnlyList<CodePlace> places)
    {
        var alike = places.SelectMany(place => _places.NodesAt(place).SelectMany(node => NamedIn(_places.PathOf(place.File)!)[node.Qualified])).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
        return reference.Targets is { } targets && !alike.IsSubsetOf(targets) ? reference with { Targets = [.. targets.Union(alike, StringComparer.Ordinal).Order(StringComparer.Ordinal)] } : reference;
    }

    /// <summary>The nodes of the file at <paramref name="path"/> by their whole names, put so once.</summary>
    private ILookup<QualifiedName, ExtractNode> NamedIn(string path)
        => _named.TryGetValue(path, out var named) ? named : _named[path] = Work.Each(extractOf(path)?.Nodes ?? []).ToLookup(node => node.Qualified);

    /// <summary>Each member the binding of <paramref name="extract"/>, bound, is told of by its classes' orders (<see cref="Ordered"/>), to be found together (<see cref="PythonOrders.Tell"/>).</summary>
    public static IEnumerable<(string Type, string Name, bool Past)> Members(FileExtract extract)
    {
        ArgumentNullException.ThrowIfNull(extract);

        var holders = extract.Nodes.ToLookup(node => node.Id, node => node.Parent);
        return Work.Each(extract.References)
            .Select(reference => reference.Kind == CodeEdgeKinds.Overrides && holders[reference.From].FirstOrDefault() is { } holder ? (holder.Whole(), reference.Name, true)
                : reference.Kind == CodeEdgeKinds.Instantiates && reference.Targets is [{ } made] && !CodeGraphOutside.Is(made) ? (made, "__init__", false)
                : ((string, string, bool)?)null)
            .OfType<(string, string, bool)>()
            .Concat(extract.Nodes.Where(node => node is { Kind: CodeNodeKinds.Member, SubKind: "method", Parent: not null } && !PythonOrders.Makers.Contains(node.Name)).Select(node => (node.Parent!.Whole(), node.Name, true)));
    }

    /// <summary>
    /// <paramref name="extract"/>, bound, with what the order of its classes' bases tells: the member each method stands in place of,
    /// the constructor each making runs, and which member answers a call of another's.
    /// </summary>
    /// <param name="extract">The file's extract, bound.</param>
    /// <param name="orders">The orders of the classes, of the files as bound now.</param>
    public static FileExtract Ordered(FileExtract extract, PythonOrders orders)
    {
        ArgumentNullException.ThrowIfNull(extract);
        ArgumentNullException.ThrowIfNull(orders);

        var nodes = extract.Nodes.ToLookup(node => node.Id);
        var edges = new List<ExtractEdge>();

        foreach (var type in extract.Nodes.Where(node => node is { Kind: CodeNodeKinds.Type, SubKind: "class" }).DistinctBy(node => node.Id))
        {
            foreach (var (called, answers) in orders.Answering(type.Id.Whole()).Where(edge => edge.Called != edge.Answers))
            {
                edges.Add(new(called, answers, CodeEdgeKinds.Dispatches, nodes[QualifiedName.Of(answers)].FirstOrDefault()?.Start ?? type.Start));
            }
        }

        return extract with
        {
            References = [.. extract.References.Select(reference =>
                reference.Kind == CodeEdgeKinds.Overrides && nodes[reference.From].FirstOrDefault()?.Parent is { } holder && orders.FirstOf(holder.Whole(), reference.Name, past: true) is { } overridden
                    ? reference with { Targets = [overridden] }
                    : reference.Kind == CodeEdgeKinds.Instantiates && reference.Targets is [{ } made] && !CodeGraphOutside.Is(made)
                        ? reference with { Constructor = orders.FirstOf(made, "__init__", past: false) is { } constructor ? [constructor] : [] }
                        : reference)],
            Edges = edges.Count > 0 ? edges : null,
        };
    }

    /// <summary>The outside id of the name <paramref name="name"/> declared in <paramref name="file"/>, a file of no linked one: the package it is installed as, else the library it is of, and its module.</summary>
    internal static string? OutsideOf(string file, string name)
    {
        ArgumentNullException.ThrowIfNull(file);

        var path = PathContainment.Forward(file);
        var module = new[] { "/site-packages/", "/dist-packages/", "/typeshed/stdlib/", "/typeshed/stubs/" }
            .Select(folder => path.LastIndexOf(folder, StringComparison.Ordinal) is var at and >= 0 ? path[(at + folder.Length)..] : null)
            .FirstOrDefault(found => found is not null);

        if (module is null || module.LastIndexOf('.') is not (> 0 and var dot))
        {
            return null;
        }

        // A stub's own package is in a folder named after what it is of.
        var names = module[..dot].Split('/').Skip(path.Contains("/typeshed/stubs/", StringComparison.Ordinal) ? 1 : 0).ToList();

        if (names.Count > 1 && names[^1] == "__init__")
        {
            names.RemoveAt(names.Count - 1);
        }

        return names.Count == 0 ? null : CodeGraphOutside.Of(names[0], $"{string.Join('.', names)}.{name}");
    }
}
