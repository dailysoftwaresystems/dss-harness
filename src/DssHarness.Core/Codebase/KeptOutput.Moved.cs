namespace DssHarness.Core.Codebase;

/// <content>What the owners of one output gave that those of another did not, and what a record of an output holds beside its answer.</content>
internal sealed partial class KeptOutput
{
    /// <summary>Each edge of <paramref name="set"/> to a member, given once while some owner holds the set.</summary>
    internal static IEnumerable<CodeEdge> MembersOf(CodeCandidateSet set) => MemberEdges(set);

    /// <summary>How sure the edge of a place is that was given as often, by how sure, as <paramref name="given"/> says; none where it was not.</summary>
    internal static string? SurestOf(IReadOnlyList<int> given) => Surest(given);

    /// <summary>
    /// How often what the output answers was given, where that is not once: of an edge, how often it was given at each place of
    /// <see cref="CodeConfidences.All"/>; of a sign and of a node held while an edge names it, how often. What is given once -
    /// an edge as sure as it is answered - is not said, for the answer says it. By what it is of (<see cref="OutputGiven"/>).
    /// </summary>
    internal IEnumerable<(string Of, IReadOnlyList<int> Times)> GivenOften()
        => OutputGiven.Often(_given.Pairs.Where(place => !OutputGiven.Once(place.Value)).Select(place => (place.Key, (IReadOnlyList<int>)place.Value)), _signsGiven.Pairs, _setsHeld.Pairs.Concat(_filesHeld.Pairs).Concat(GeneratedHeld.Pairs));
}

/// <summary>What one thing an output answers is named by where it is said how often it was given (<see cref="KeptOutput.GivenOften"/>).</summary>
internal static class OutputGiven
{
    /// <summary>What is said of <paramref name="edges"/>, each given more often than once, and of each of <paramref name="signs"/> and of <paramref name="held"/>, the nodes held, that was.</summary>
    public static IEnumerable<(string Of, IReadOnlyList<int> Times)> Often(IEnumerable<((string From, string To, string Kind, int Line) Place, IReadOnlyList<int> Times)> edges, IEnumerable<KeyValuePair<(string Id, string Sign), int>> signs, IEnumerable<KeyValuePair<string, int>> held)
    {
        foreach (var (place, times) in edges)
        {
            yield return (Edge(place), times);
        }

        foreach (var (sign, count) in signs.Where(sign => sign.Value > 1))
        {
            yield return (Sign(sign.Id, sign.Sign), [count]);
        }

        foreach (var (id, count) in held.Where(held => held.Value > 1))
        {
            yield return (Held(id), [count]);
        }
    }

    /// <summary>The edge at <paramref name="place"/>.</summary>
    public static string Edge((string From, string To, string Kind, int Line) place)
        => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"edge\0{place.From}\0{place.To}\0{place.Kind}\0{place.Line}");

    /// <summary>The sign <paramref name="sign"/> of the node <paramref name="id"/>.</summary>
    public static string Sign(string id, string sign) => $"sign\0{id}\0{sign}";

    /// <summary>The node <paramref name="id"/>, held while an edge names it: a set of candidates or of files, or what only generated code declares.</summary>
    public static string Held(string id) => $"held\0{id}";

    /// <summary>Whether <paramref name="counts"/> is one giving alone.</summary>
    public static bool Once(IReadOnlyList<int> counts) => counts.Sum() == 1;
}

/// <summary>What the owners of one output gave otherwise than those of another, summed as each output is made (<see cref="Give"/>): each thing with how many times more, less than none where less.</summary>
internal sealed class OutputMoved
{
    /// <summary>Each edge's place, by how sure it was given (<see cref="CodeConfidences.All"/>).</summary>
    public Dictionary<(string From, string To, string Kind, int Line), int[]> Edges { get; } = [];

    /// <summary>Each node's references that named nothing.</summary>
    public Dictionary<string, int> External { get; } = new(StringComparer.Ordinal);

    /// <summary>Each sign of a node.</summary>
    public Dictionary<(string Id, string Sign), int> Signs { get; } = [];

    /// <summary>Each set of candidates held.</summary>
    public Dictionary<string, (CodeCandidateSet Set, int By)> Sets { get; } = new(StringComparer.Ordinal);

    /// <summary>Each set of files held.</summary>
    public Dictionary<string, (CodeFileSet Set, int By)> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Each node of a declaration only generated code declares that is held.</summary>
    public Dictionary<string, int> Generated { get; } = new(StringComparer.Ordinal);

    /// <summary>The places of the edges the passes over edges read (<see cref="KeptOutput.Indexed"/>) whose givings moved since they were last taken, and the sets of candidates so moved.</summary>
    private (HashSet<(string From, string To, string Kind, int Line)> Edges, HashSet<string> Sets) _since = ([], new(StringComparer.Ordinal));

    /// <summary>Takes the places of the edges the passes over edges read whose givings moved since this was last asked, and the ids of the sets of candidates.</summary>
    public (HashSet<(string From, string To, string Kind, int Line)> Edges, HashSet<string> Sets) TakeSince()
    {
        var since = _since;
        _since = ([], new(StringComparer.Ordinal));
        return since;
    }

    /// <summary>
    /// Has everything <paramref name="part"/> gives given <paramref name="by"/> times more: a step each. What a set of candidates
    /// leads to is not here, for it is given while the set is held (<see cref="KeptOutput.MembersOf"/>), whoever else holds it.
    /// What comes to be given as often as it was is held no more, so what is held is what moved.
    /// </summary>
    public void Give(OwnedOutput? part, int by)
    {
        if (part is null)
        {
            return;
        }

        foreach (var edge in Work.Each(part.Edges))
        {
            var place = (edge.From, edge.To, edge.Kind, edge.Line);
            var counts = Edges.TryGetValue(place, out var held) ? held : Edges[place] = new int[CodeConfidences.All.Count];
            counts[CodeConfidences.Rank(edge.Confidence)] += by;

            if (Array.TrueForAll(counts, count => count == 0))
            {
                Edges.Remove(place);
            }

            if (KeptOutput.Indexed(edge.Kind))
            {
                _since.Edges.Add(place);
            }
        }

        foreach (var id in Work.Each(part.External))
        {
            Moved(External, id);
        }

        foreach (var sign in Work.Each(part.Signs))
        {
            Moved(Signs, sign);
        }

        foreach (var set in Work.Each(part.Sets))
        {
            _since.Sets.Add(set.Id);
            Held(Sets, set.Id, set);
        }

        foreach (var set in Work.Each(part.Files))
        {
            Held(Files, set.Id, set);
        }

        foreach (var id in Work.Each(part.Generated))
        {
            Moved(Generated, id);
        }

        void Moved<TKey>(Dictionary<TKey, int> counts, TKey key)
            where TKey : notnull
        {
            if (counts.GetValueOrDefault(key) + by is not 0 and var now)
            {
                counts[key] = now;
            }
            else
            {
                counts.Remove(key);
            }
        }

        void Held<TSet>(Dictionary<string, (TSet Set, int By)> sets, string id, TSet set)
        {
            if (sets.GetValueOrDefault(id).By + by is not 0 and var now)
            {
                sets[id] = (set, now);
            }
            else
            {
                sets.Remove(id);
            }
        }
    }
}
