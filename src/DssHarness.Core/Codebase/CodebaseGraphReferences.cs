namespace DssHarness.Core.Codebase;

/// <summary>One reference to a declaration: the line it stands on, and the node whose code makes it.</summary>
/// <param name="Path">The file it stands in, relative to the tree.</param>
/// <param name="Line">The line; 0 where no line of code makes it.</param>
/// <param name="Holder">The node that makes it, as the part of it that file holds.</param>
/// <param name="Confidence">How sure the surest way to it is (<see cref="CodeConfidences"/>).</param>
/// <param name="Through">The member it names, where that is one the declaration answers; null where it names the declaration itself.</param>
public sealed record GraphReference(string Path, int Line, GraphCard Holder, string Confidence, GraphCard? Through);

public sealed partial class CodebaseGraphQueries
{
    /// <summary>The lines each node of a file makes a reference on, by the file, read once a view where a node of several files asks which of them a line is of.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<(string From, int Line)>> _making = new(StringComparer.Ordinal);

    /// <summary>
    /// Every reference to the declaration <paramref name="id"/> is a part of that an edge of <paramref name="edges"/> makes, a line once
    /// for each node that makes it, by path, then line: as <see cref="Edges"/> and <see cref="Related"/> reach the nodes one hop off,
    /// through sets of candidates and of files and through each member it answers, each where it is written, through code only a generator or the compiler makes too (<see cref="ThroughMade"/>). Linear in
    /// the edges looked at.
    /// </summary>
    /// <param name="id">A node's id, the view's.</param>
    /// <param name="edges">The kinds to follow, each into the node.</param>
    /// <param name="into">The kind within a kind each edge's target must be (<see cref="GraphRelations.Into"/>); null for any.</param>
    /// <param name="throughHeld">Whether a type is reached through each member it declares too (<see cref="GraphRelations.ReachesThroughHeld"/>), each reference saying that member.</param>
    public IReadOnlyList<GraphReference> ReferencesTo(string id, IReadOnlyList<(GraphSide Side, string Kind)> edges, string? into = null, bool throughHeld = false)
    {
        var of = OneDeclaration(id);
        var answering = new HashSet<string>(of, StringComparer.Ordinal);
        var found = new List<GraphReference>();

        foreach (var alike in ThroughMade(
                of.SelectMany(one => Followed(one, edges, into, bySet: false, lines: true))
                    .Concat(of.SelectMany(one => ThroughAnswered(one, edges, into, bySet: false, byCandidates: false, answering, lines: true)))
                    .Concat(throughHeld ? ThroughHeld(of, edges, walked: false, lines: true) : []),
                new HashSet<string>(StringComparer.Ordinal),
                lines: true)
            .Where(step => IsWritten(step.To))
            .GroupBy(step => step.To, StringComparer.Ordinal))
        {
            var (confidence, _, by) = Merged(alike);
            var through = by is null ? null : Card(by);
            var lines = alike.SelectMany(step => Work.Each(step.Lines)).Where(line => line > 0).ToHashSet();

            // An edge no line of code makes - a file an ending takes in - is said by its node alone.
            foreach (var line in lines.Count == 0 ? [0] : lines)
            {
                found.AddRange(FilesMaking(alike.Key, line).Select(holder => new GraphReference(holder.Path, line, holder, confidence, through)));
            }
        }

        return InOrder(found);
    }

    /// <summary>
    /// The names of the declarations outside the repository <paramref name="symbol"/> names, in order: each whose name is it or ends with it at a
    /// place - <c>System.IO.Directory.EnumerateFiles</c>, <c>Directory.EnumerateFiles</c>, <c>msvcrt.getwch</c> -, every overload of a member and
    /// every constructor of a type one name; where none is, each method whose name is so on the type of its first parameter, as one that extends it is
    /// called - <c>IServiceCollection.AddSingleton</c>; none where no reference of the repository's names one.
    /// </summary>
    /// <param name="symbol">What an agent wrote.</param>
    public IReadOnlyList<string> OutsideNamed(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        var asked = Dotted(symbol.Trim());
        asked = asked.EndsWith("()", StringComparison.Ordinal) ? asked[..^2] : asked;

        if (asked.Length == 0)
        {
            return [];
        }

        var alike = Work.Each(_held.OutsideAsked(GraphOutside.Last(asked))).ToList();
        List<string> named = [.. alike.Where(one => one.Asked == one.Name && Ends(one.Asked)).Select(one => one.Name)];

        return [.. (named.Count > 0 ? named : alike.Where(one => Ends(one.Asked)).Select(one => one.Name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        bool Ends(string name) => name.Length == asked.Length ? name == asked : name.EndsWith(asked, StringComparison.Ordinal) && name[^(asked.Length + 1)] == '.';
    }

    /// <summary>Every reference to what is declared outside the repository as <paramref name="name"/> (<see cref="OutsideNamed"/>), a line once for each node that makes it, by path, then line.</summary>
    /// <param name="name">Its name, as <see cref="OutsideNamed"/> gives it.</param>
    /// <param name="edges">The kinds to keep, each into the declaration.</param>
    public IReadOnlyList<GraphReference> ReferencesToOutside(string name, IReadOnlyList<(GraphSide Side, string Kind)> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        var kinds = edges.Where(edge => edge.Side == GraphSide.In).Select(edge => edge.Kind).ToHashSet(StringComparer.Ordinal);

        return InOrder(Work.Each(_held.OutsideMade(name))
            .Where(made => kinds.Contains(made.Kind))
            .DistinctBy(made => (made.Path, made.From, made.Line))
            .Select(made => new GraphReference(made.Path, made.Line, Part(made.From, made.Path) ?? Card(made.From), CodeConfidences.Exact, null)));
    }

    private static List<GraphReference> InOrder(IEnumerable<GraphReference> references)
        => [.. references
            .OrderBy(reference => reference.Path, StringComparer.Ordinal)
            .ThenBy(reference => reference.Holder.Start)
            .ThenBy(reference => reference.Holder.Id, StringComparer.Ordinal)
            .ThenBy(reference => reference.Line)];

    /// <summary>The parts of <paramref name="id"/> whose file makes a reference of it on <paramref name="line"/>: its one part, or - an edge says no file - of several each that does, else the one that speaks for it.</summary>
    private IEnumerable<GraphCard> FilesMaking(string id, int line)
    {
        var parts = PartsOf(id);

        if (parts.Count < 2)
        {
            return [Card(id)];
        }

        var making = parts.Select(part => part.Path).Distinct(StringComparer.Ordinal)
            .Where(path => _making.GetOrAdd(path, LinesMade).Contains((id, line)))
            .Select(path => Part(id, path)!)
            .ToList();

        return making.Count > 0 ? making : [Card(id)];
    }

    private HashSet<(string From, int Line)> LinesMade(string path)
        => [.. _held.Making(path)];
}
