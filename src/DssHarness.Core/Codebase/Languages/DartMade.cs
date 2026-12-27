namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The files of a tree the graph does not link that its files import or take as parts - what a generator writes and git ignores, or a file kept out -, as
/// a bind reads them: the analyzer reads them, so what they name is bound as any file's is, and no file of the graph holds a node of theirs. Each
/// declaration of one is named by an id of its own (<see cref="CodeGraphGeneratedMember"/>), and what it names is said from that id by the one file that owns
/// it: the first by name of those that lead to it.
/// </summary>
/// <param name="paths">Their paths.</param>
/// <param name="extractOf">The extract of one of them.</param>
internal sealed class DartMade(IReadOnlySet<string> paths, Func<string, FileExtract?> extractOf)
{
    private readonly Dictionary<string, IReadOnlyDictionary<QualifiedName, string>> _ids = new(StringComparer.Ordinal);

    /// <summary>Their paths.</summary>
    public IReadOnlySet<string> Paths { get; } = paths;

    /// <summary>The id the graph knows <paramref name="node"/>, of the file at <paramref name="path"/>, by: its own in a file the graph links.</summary>
    /// <param name="path">The file.</param>
    /// <param name="node">A node of it.</param>
    public string IdOf(string path, ExtractNode node) => IdOf(path, node.Id);

    /// <summary>The id the graph knows the node <paramref name="node"/>, of the file at <paramref name="path"/>, by.</summary>
    /// <param name="path">The file.</param>
    /// <param name="node">A node's id, as the file was read.</param>
    public string IdOf(string path, QualifiedName node)
    {
        if (!Paths.Contains(path))
        {
            return node.Whole();
        }

        if (!_ids.TryGetValue(path, out var ids))
        {
            var nodes = Work.Each(extractOf(path)?.Nodes ?? []).ToDictionary(each => each.Id);
            var named = new Dictionary<QualifiedName, string>();

            // A type is read before what it holds.
            foreach (var each in nodes.Values)
            {
                named[each.Id] = each.Parent is { } parent && named.TryGetValue(parent, out var holder) ? $"{holder}.{each.Name}" : CodeGraphGeneratedMember.Of(path, each.Name);
            }

            _ids[path] = ids = named;
        }

        return ids.TryGetValue(node, out var id) ? id : CodeGraphGeneratedMember.Of(path, node.Whole());
    }

    /// <summary>
    /// What says that a call of <paramref name="called"/> comes to <paramref name="runs"/>, which answers it: a call of it, where only code the graph does not link declares that, for the
    /// graph holds no type of it whose values a call would come to it by.
    /// </summary>
    /// <param name="called">The member called, by its id.</param>
    /// <param name="runs">The one that answers it, by its id.</param>
    /// <param name="line">The line it is said on.</param>
    public static ExtractEdge Answers(string called, string runs, int line)
        => new(called, runs, CodeGraphGeneratedMember.Is(runs) ? CodeEdgeKinds.Calls : CodeEdgeKinds.Dispatches, line);

    /// <summary>
    /// What <paramref name="bound"/>, the file at <paramref name="path"/>, says of what its declarations name, as edges between ids of the graph, on the line
    /// <paramref name="line"/> of its owner: those alone that lead on to a declaration of the repository. A member that runs with whatever makes its type, and one the
    /// type gives a value, is said of the type; a member it overrides leads to it; and a type named only as what a declaration is of makes none, and is not said.
    /// </summary>
    /// <param name="path">One of the files.</param>
    /// <param name="bound">Its extract, bound.</param>
    /// <param name="line">The line.</param>
    public IReadOnlyList<ExtractEdge> EdgesOf(string path, FileExtract bound, int line)
    {
        var edges = new List<ExtractEdge>();

        foreach (var node in Work.Each(bound.Nodes).Where(node => node is { Parent: not null, Kind: CodeNodeKinds.Member } && (node.WithHolder || node.Initialized)))
        {
            edges.Add(new ExtractEdge(IdOf(path, node.Parent!), IdOf(path, node), CodeEdgeKinds.Uses, line));
        }

        foreach (var reference in Work.Each(bound.References).Where(reference => !reference.MakesNone))
        {
            var from = IdOf(path, reference.From);

            foreach (var target in reference.SureTargets().Where(target => !CodeGraphOutside.Is(target) && target != from))
            {
                edges.Add(reference.Kind == CodeEdgeKinds.Overrides ? Answers(target, from, line) : new ExtractEdge(from, target, reference.Kind, line));
            }
        }

        edges.AddRange((bound.Edges ?? []).Select(edge => edge with { Line = line }));

        // Walked back from what leads to the repository, or to another such file, which may.
        var own = CodeGraphGeneratedMember.Of(path, string.Empty.PadLeft(1))[..^1];
        var into = edges.Where(edge => edge.To.StartsWith(own, StringComparison.Ordinal)).ToLookup(edge => edge.To, edge => edge.From, StringComparer.Ordinal);
        var leads = edges.Where(edge => !edge.To.StartsWith(own, StringComparison.Ordinal)).Select(edge => edge.From).ToHashSet(StringComparer.Ordinal);
        var open = new Stack<string>(leads);

        while (open.TryPop(out var next))
        {
            foreach (var from in into[next].Where(leads.Add))
            {
                Work.Step();
                open.Push(from);
            }
        }

        return [.. edges.Where(edge => !edge.To.StartsWith(own, StringComparison.Ordinal) || leads.Contains(edge.To)).Distinct()];
    }
}
