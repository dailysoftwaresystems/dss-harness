using System.Collections.Immutable;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a link gives as it makes it, and what its passes read of it: the one difference between a link kept in memory for others to be made from
/// (<see cref="KeptOutput.Builder"/>) and one written alone (<see cref="WrittenOutput"/>), which the passes of both are made over alike.
/// </summary>
internal interface ILinkOutput
{
    /// <summary>The edges of a kind the passes over edges read (<see cref="KeptOutput.Indexed"/>) that leave <paramref name="id"/>, as the output stands now, in the one order of edges.</summary>
    IEnumerable<CodeEdge> From(string id);

    /// <summary>Those that reach <paramref name="id"/>, so too.</summary>
    IEnumerable<CodeEdge> To(string id);

    /// <summary>Each node that leaves such an edge, as the output stands now, in ordinal order.</summary>
    IEnumerable<string> Leaving { get; }

    /// <summary>The set of candidates of id <paramref name="id"/> some owner holds as the output stands now; none where none does.</summary>
    CodeCandidateSet? Set(string id);

    /// <summary>The set of files of id <paramref name="id"/>, so too.</summary>
    CodeFileSet? FileSet(string id);

    /// <summary>Puts <paramref name="now"/> as the part of <paramref name="owner"/>, in place of the one it gave before where it gave one.</summary>
    void Replace(OutputOwner owner, OwnedOutput? now);
}

/// <summary>The nodes a link's output holds while something names them, whatever keeps it.</summary>
internal interface ILinkSets
{
    /// <summary>Each set of files, by its id, in ordinal order.</summary>
    IReadOnlyDictionary<string, CodeFileSet> Files { get; }

    /// <summary>Each set of candidates, by its id, in ordinal order.</summary>
    IReadOnlyDictionary<string, CodeCandidateSet> Sets { get; }

    /// <summary>The id of each node of a declaration only generated code declares, in ordinal order.</summary>
    IReadOnlySet<string> Generated { get; }
}

/// <summary>What the parts of a link's output come to together, each part taken once (<see cref="Take"/>): all but its edges, which are given on as they are met.</summary>
/// <param name="give">Given each edge of a part, and each of a set of candidates to its members as the first part that holds it is taken.</param>
internal sealed class OutputGathered(Action<CodeEdge> give)
{
    /// <summary>How many of the references of each node named nothing the repository declares.</summary>
    public Dictionary<string, int> External { get; } = new(StringComparer.Ordinal);

    /// <summary>How many parts gave each sign of each node.</summary>
    public Dictionary<(string Id, string Sign), int> SignsGiven { get; } = [];

    /// <summary>How many parts hold each set of candidates.</summary>
    public Dictionary<string, int> SetsHeld { get; } = new(StringComparer.Ordinal);

    /// <summary>Each set of candidates held.</summary>
    public Dictionary<string, CodeCandidateSet> Sets { get; } = new(StringComparer.Ordinal);

    /// <summary>How many parts hold each set of files.</summary>
    public Dictionary<string, int> FilesHeld { get; } = new(StringComparer.Ordinal);

    /// <summary>Each set of files held.</summary>
    public Dictionary<string, CodeFileSet> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>How many parts hold each node of a declaration only generated code declares.</summary>
    public Dictionary<string, int> GeneratedHeld { get; } = new(StringComparer.Ordinal);

    /// <summary>Takes what <paramref name="part"/> gives: a step each.</summary>
    public void Take(OwnedOutput part)
    {
        foreach (var edge in part.Edges)
        {
            give(edge);
        }

        foreach (var id in Work.Each(part.External))
        {
            External[id] = External.GetValueOrDefault(id) + 1;
        }

        foreach (var sign in Work.Each(part.Signs))
        {
            SignsGiven[sign] = SignsGiven.GetValueOrDefault(sign) + 1;
        }

        foreach (var set in Work.Each(part.Sets))
        {
            if ((SetsHeld[set.Id] = SetsHeld.GetValueOrDefault(set.Id) + 1) == 1)
            {
                Sets[set.Id] = set;

                foreach (var edge in KeptOutput.MembersOf(set))
                {
                    give(edge);
                }
            }
        }

        foreach (var set in Work.Each(part.Files))
        {
            if ((FilesHeld[set.Id] = FilesHeld.GetValueOrDefault(set.Id) + 1) == 1)
            {
                Files[set.Id] = set;
            }
        }

        foreach (var id in Work.Each(part.Generated))
        {
            GeneratedHeld[id] = GeneratedHeld.GetValueOrDefault(id) + 1;
        }
    }

    /// <summary>The signs of each node, each once, the nodes and each one's signs in ordinal order.</summary>
    public ImmutableSortedDictionary<string, IReadOnlyList<string>> Signs()
        => SignsGiven.Keys.GroupBy(sign => sign.Id, sign => sign.Sign, StringComparer.Ordinal)
            .ToImmutableSortedDictionary(signs => signs.Key, IReadOnlyList<string> (signs) => ImmutableSortedSet.CreateRange(StringComparer.Ordinal, signs), StringComparer.Ordinal);

    /// <summary>How many of the nodes held are of each scheme (<see cref="KeptOutput.Schemes"/>).</summary>
    public ImmutableSortedDictionary<string, int> Schemes() => KeptCounts.Of(Sets.Keys.Concat(Files.Keys).Concat(GeneratedHeld.Keys).Select(CodeGraphIds.Scheme));
}

/// <summary>
/// The output of a whole link that is written and never linked from: each edge a record of 16 bytes (<see cref="EdgeRecord"/>) and no part held on, so
/// what it holds is its edges once and what they sum to. The edges its passes read (<see cref="KeptOutput.Indexed"/>) are put in order as the first pass
/// asks one, by when every one of them is given: a pass over edges gives none of a kind it reads.
/// </summary>
internal sealed class WrittenOutput : ILinkOutput
{
    private readonly EdgesGiven _edges = new();
    private readonly OutputGathered _gathered;
    private EdgesOrdered? _indexed;

    /// <summary>The output of no owner.</summary>
    public WrittenOutput()
        => _gathered = new(edge =>
        {
            if (_indexed is not null && KeptOutput.Indexed(edge.Kind))
            {
                throw new InvalidOperationException($"an edge of '{edge.Kind}' is given after a pass over those edges read them");
            }

            _edges.Give(edge);
        });

    private EdgesOrdered Index => _indexed ??= _edges.Ordered(edge => KeptOutput.Indexed(edge.Kind));

    /// <inheritdoc/>
    public IEnumerable<string> Leaving => Index.Nodes;

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> From(string id) => Index.From(id);

    /// <inheritdoc/>
    public IEnumerable<CodeEdge> To(string id) => Index.To(id);

    /// <inheritdoc/>
    public CodeCandidateSet? Set(string id) => _gathered.Sets.GetValueOrDefault(id);

    /// <inheritdoc/>
    public CodeFileSet? FileSet(string id) => _gathered.Files.GetValueOrDefault(id);

    /// <summary>Takes what <paramref name="owner"/> gives, which a whole link asks of each owner once.</summary>
    public void Replace(OutputOwner owner, OwnedOutput? now)
    {
        if (now is not null)
        {
            _gathered.Take(now);
        }
    }

    /// <summary>What was given, its edges in their order. Nothing is given after.</summary>
    public Answer ToAnswer()
    {
        _indexed = null;
        var edges = _edges.Whole();

        return new(edges, _gathered.External, _gathered.Signs(), KeptCounts.Of(edges.Kinds), _gathered.Schemes())
        {
            Files = _gathered.Files.ToImmutableSortedDictionary(StringComparer.Ordinal),
            Sets = _gathered.Sets.ToImmutableSortedDictionary(StringComparer.Ordinal),
            Generated = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, _gathered.GeneratedHeld.Keys),
            GivenOften = OutputGiven.Often(edges.GivenOften, _gathered.SignsGiven, _gathered.SetsHeld.Concat(_gathered.FilesHeld).Concat(_gathered.GeneratedHeld)),
        };
    }

    /// <summary>All a link that is written gave.</summary>
    /// <param name="Edges">Every edge.</param>
    /// <param name="External">How many of the references of each node named nothing the repository declares; none of a node of none.</param>
    /// <param name="Signs">The signs of each node; none of a node given none.</param>
    /// <param name="Kinds">How many edges are of each kind.</param>
    /// <param name="Schemes">How many of the nodes held are of each scheme.</param>
    internal sealed record Answer(EdgesOrdered Edges, IReadOnlyDictionary<string, int> External, IReadOnlyDictionary<string, IReadOnlyList<string>> Signs, ImmutableSortedDictionary<string, int> Kinds, ImmutableSortedDictionary<string, int> Schemes) : ILinkSets
    {
        /// <inheritdoc/>
        public required IReadOnlyDictionary<string, CodeFileSet> Files { get; init; }

        /// <inheritdoc/>
        public required IReadOnlyDictionary<string, CodeCandidateSet> Sets { get; init; }

        /// <inheritdoc/>
        public required IReadOnlySet<string> Generated { get; init; }

        /// <summary>How often what was given more often than once was (<see cref="KeptOutput.GivenOften"/>).</summary>
        public required IEnumerable<(string Of, IReadOnlyList<int> Times)> GivenOften { get; init; }
    }
}
