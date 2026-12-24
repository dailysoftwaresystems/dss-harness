namespace DssHarness.Core.Codebase;

/// <summary>
/// What the code of one file leaves unsaid of what it names, each pair the node that names one and the type or the member: what an edge of the
/// graph, one of a pair of nodes however many places it is of, does not tell. The graph's lookups keep it of each file, so a walk that asks it
/// of a node reads no extract.
/// </summary>
/// <param name="Makes">Those that make a value of a type at a place that says no constructor.</param>
/// <param name="Names">Those that name a type otherwise than as the one a declaration is of.</param>
/// <param name="Runs">Those that run a member's initializer, and that nothing in the file says calls it otherwise.</param>
/// <param name="Foreign">
/// The nodes it says one of these of, or a call that is no initializer's run (<see cref="Called"/>), and declares none of: what a type's initialization runs, said
/// of a node no file declares, what a project's own code reaches. What is asked of a node is said by the files that declare it and by those that name it so, and
/// by no other.
/// </param>
internal sealed record GraphFileUnsaid(IReadOnlySet<(string From, string Type)> Makes, IReadOnlySet<(string From, string Type)> Names, IReadOnlySet<(string From, string To)> Runs, IReadOnlySet<string> Foreign)
{
    /// <summary>What a file that leaves nothing unsaid does.</summary>
    public static readonly GraphFileUnsaid None = new(new HashSet<(string, string)>(), new HashSet<(string, string)>(), new HashSet<(string, string)>(), new HashSet<string>(StringComparer.Ordinal));

    /// <summary>Whether it leaves nothing unsaid, and says nothing asked of a node it does not declare.</summary>
    public bool IsNone => Makes.Count + Names.Count + Runs.Count + Foreign.Count == 0;

    /// <summary>What <paramref name="extract"/>, of the file at <paramref name="path"/>, leaves unsaid: read of its edges and of its references, those where its compiler bound it.</summary>
    public static GraphFileUnsaid Of(string path, FileExtract? extract)
    {
        if (extract is null)
        {
            return None;
        }

        var (makes, names, runs) = (new HashSet<(string, string)>(), new HashSet<(string, string)>(), new HashSet<(string, string)>());

        foreach (var edge in Work.Each(extract.SaidEdges(path)).Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.Initializes))
        {
            runs.Add((edge.From, edge.To));
        }

        foreach (var reference in extract.Bound ? Work.Each(extract.References) : [])
        {
            var pairs = reference.Kind == CodeEdgeKinds.Instantiates && reference.Constructor is not { Count: > 0 } ? makes
                : reference is { Kind: CodeEdgeKinds.References, MakesNone: false } or { Kind: CodeEdgeKinds.Uses, Qualifier.Kind: CodeQualifierKinds.Fixture } ? names
                : null;

            foreach (var target in pairs is null ? [] : reference.SureTargets())
            {
                Work.Step();
                pairs!.Add((reference.From.Whole(), target));
            }
        }

        var called = Called(path, extract).ToHashSet();
        runs.ExceptWith(called);

        var foreign = new[] { makes, names, runs, called }.SelectMany(pairs => pairs).Select(pair => pair.Item1).ToHashSet(StringComparer.Ordinal);
        foreign.Remove(CodeGraphIds.FileId(path));
        foreign.ExceptWith(Work.Each(extract.Nodes).Select(node => node.Id.Whole()));
        return new(makes, names, runs, foreign);
    }

    /// <summary>The calls <paramref name="extract"/>, of the file at <paramref name="path"/>, says otherwise than as the run of an initializer, each once or more.</summary>
    public static IEnumerable<(string From, string To)> Called(string path, FileExtract extract)
        => Work.Each(extract.SaidEdges(path)).Where(edge => edge.Kind == CodeEdgeKinds.Calls && !edge.Initializes).Select(edge => (edge.From, edge.To))
            .Concat((extract.Bound ? Work.Each(extract.References) : []).Where(reference => reference.Kind == CodeEdgeKinds.Calls)
                .SelectMany(reference => reference.SureTargets().Select(target => (reference.From.Whole(), target))));

    /// <summary>Its bytes: each text of it once, in order, against the one before it, and each pair by their places; none where it is <see cref="IsNone"/>.</summary>
    public byte[] Written()
    {
        if (IsNone)
        {
            return [];
        }

        var pairs = new[] { Makes, Names, Runs };
        var texts = pairs.SelectMany(kind => kind).SelectMany(pair => new[] { pair.Item1, pair.Item2 }).Concat(Foreign).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var places = texts.Index().ToDictionary(text => text.Item, text => text.Index, StringComparer.Ordinal);

        return GraphBytes.Written(value =>
        {
            string? before = null;
            GraphBytes.List(value, texts, (writer, text) =>
            {
                GraphBytes.Against(writer, text, before);
                before = text;
            });

            foreach (var kind in pairs)
            {
                GraphBytes.List(value, kind.Select(pair => (From: places[pair.Item1], To: places[pair.Item2])).Order(), static (writer, pair) =>
                {
                    writer.Write7BitEncodedInt(pair.From);
                    writer.Write7BitEncodedInt(pair.To);
                });
            }

            GraphBytes.List(value, Foreign.Select(node => places[node]).Order(), static (writer, node) => writer.Write7BitEncodedInt(node));
        });
    }

    /// <summary>What <see cref="Written"/> wrote.</summary>
    public static GraphFileUnsaid Read(ReadOnlyMemory<byte> written)
    {
        using var value = GraphBytes.Reading(written);
        string? before = null;
        var texts = GraphBytes.Listed(value, reader => before = GraphBytes.Against(reader, before));
        return new(Pairs(), Pairs(), Pairs(), GraphBytes.Listed(value, reader => texts[reader.Read7BitEncodedInt()]).ToHashSet(StringComparer.Ordinal));

        HashSet<(string, string)> Pairs() => [.. GraphBytes.Listed(value, reader => (texts[reader.Read7BitEncodedInt()], texts[reader.Read7BitEncodedInt()]))];
    }
}
