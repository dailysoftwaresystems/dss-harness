using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>One use of a declaration asked of: the line it stands on, the declaration it is in, and what it does with which of those asked of.</summary>
/// <param name="Path">The file it stands in, relative to the tree.</param>
/// <param name="Line">The line; 0 where no line of code makes it.</param>
/// <param name="Holder">The declaration it is in, as code names one: a function of its own inside a member, a lambda among them, is that member.</param>
/// <param name="How">What it does (<see cref="GraphUseHows"/>).</param>
/// <param name="Of">What it does it with: the declaration asked of, a member of it, or one that stands for that member where the code runs.</param>
/// <param name="Confidence">How sure the surest way to it is (<see cref="CodeConfidences"/>).</param>
public sealed record GraphUse(string Path, int Line, GraphCard Holder, string How, GraphCard Of, string Confidence);

/// <summary>What code does with a declaration it names, as an answer says it: the one list of the words, the one that says most first.</summary>
public static class GraphUseHows
{
    /// <summary>It makes a value of it.</summary>
    public const string Makes = "makes";

    /// <summary>It is built on it.</summary>
    public const string Inherits = "inherits";

    /// <summary>It implements it, or answers it for a type.</summary>
    public const string Implements = "implements";

    /// <summary>It overrides it.</summary>
    public const string Overrides = "overrides";

    /// <summary>It calls it.</summary>
    public const string Calls = "calls";

    /// <summary>It reads or writes it.</summary>
    public const string Uses = "reads";

    /// <summary>It takes the file in, or names the project.</summary>
    public const string Includes = "includes";

    /// <summary>It names it: a type's place, an attribute, a <c>nameof</c>.</summary>
    public const string Names = "names";

    /// <summary>It exercises it, as a test, where none of the others says more.</summary>
    public const string Tests = "tests";

    /// <summary>Each with the edge it is told by, the one that says most first.</summary>
    internal static IReadOnlyList<(string How, GraphSide Side, string Kind)> Edges { get; } =
    [
        (Inherits, GraphSide.In, CodeEdgeKinds.Inherits),
        (Inherits, GraphSide.In, CodeEdgeKinds.MixesIn),
        (Makes, GraphSide.In, CodeEdgeKinds.Instantiates),
        (Implements, GraphSide.In, CodeEdgeKinds.Implements),
        (Implements, GraphSide.Out, CodeEdgeKinds.Dispatches),
        (Overrides, GraphSide.In, CodeEdgeKinds.Overrides),
        (Calls, GraphSide.In, CodeEdgeKinds.Calls),
        (Uses, GraphSide.In, CodeEdgeKinds.Uses),
        (Uses, GraphSide.In, CodeEdgeKinds.Reads),
        (Includes, GraphSide.In, CodeEdgeKinds.Imports),
        (Includes, GraphSide.In, CodeEdgeKinds.ProjectReference),
        (Includes, GraphSide.In, CodeEdgeKinds.Includes),
        (Names, GraphSide.In, CodeEdgeKinds.References),
        (Names, GraphSide.In, CodeEdgeKinds.Spells),
        (Tests, GraphSide.In, CodeEdgeKinds.Tests),
    ];
}

public sealed partial class CodebaseGraphQueries
{
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> Using = [.. GraphUseHows.Edges.Select(one => (one.Side, one.Kind))];

    /// <summary>What a member stands for where the code runs, followed from it: what answers it for a type, and what overrides it.</summary>
    private static readonly IReadOnlyList<(GraphSide Side, string Kind)> StandingFor = [.. GraphRelations.Answers.Select(edge => (edge.Side == GraphSide.In ? GraphSide.Out : GraphSide.In, edge.Kind))];

    /// <summary>The declarations <paramref name="symbol"/> names, as <see cref="Resolve"/> reads it: every one where several carry the name.</summary>
    /// <param name="symbol">What an agent wrote.</param>
    public IReadOnlyList<GraphCard> Declared(string symbol) => Resolve(symbol) switch
    {
        GraphResolve.Found found => [found.Card],
        GraphResolve.Candidates candidates => candidates.Cards,
        _ => [],
    };

    /// <summary>
    /// Every use of the declarations <paramref name="definers"/> name, a line once for each declaration it stands in and each thing it does there, by path, then line:
    /// of a type with each member it declares, of a type inside it too, and each method that extends it; of a member with each it answers and each that answers it - what it overrides or
    /// implements, what overrides or implements it -, for one is called where another is named. Of one line, the name of a type whose member the line uses says nothing more, and is left out; and of what is done with
    /// one declaration there the first of <see cref="GraphUseHows.Edges"/> is said. Linear in the edges looked at.
    /// </summary>
    /// <param name="definers">The declarations' ids, the view's.</param>
    public IReadOnlyList<GraphUse> UsesOf(IEnumerable<string> definers)
    {
        ArgumentNullException.ThrowIfNull(definers);

        var asked = definers.SelectMany(OneDeclaration).Distinct(StringComparer.Ordinal).ToList();
        var whole = Walk.Visit(asked, id => id, HeldBy, comparer: StringComparer.Ordinal).ToList();
        whole = [.. whole.Concat(whole.SelectMany(Extending)).Distinct(StringComparer.Ordinal)];
        var answered = new HashSet<string>(whole, StringComparer.Ordinal);

        // What a member answers is called in its place; what else answers that is another's.
        var stoodFor = whole.SelectMany(id => Answered(id, answered)).Select(one => one.Member).ToHashSet(StringComparer.Ordinal);
        var all = whole.Concat(stoodFor)
            .Concat(Walk.Visit(whole, id => id, id => Steps(id, StandingFor).Select(step => step.To), comparer: StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal).ToList();
        var found = new Dictionary<(string Path, int Line, string Holder), Dictionary<string, (int Order, string Confidence)>>();
        var holders = new Dictionary<string, GraphCard>(StringComparer.Ordinal);

        foreach (var of in all)
        {
            foreach (var step in ThroughMade(Followed(of, Using, into: null, bySet: false, lines: true), new HashSet<string>(StringComparer.Ordinal), lines: true)
                .Where(step => IsWritten(step.To) && !(stoodFor.Contains(of) && GraphUseHows.Edges[step.Order].How is GraphUseHows.Implements or GraphUseHows.Overrides)))
            {
                // What answers it stands where it is declared itself; every other names it on a line.
                var lines = step.Side == GraphSide.Out ? [] : Work.Each(step.Lines).Where(line => line > 0).Distinct().ToList();

                foreach (var (line, maker) in (lines.Count == 0 ? [0] : lines).SelectMany(line => FilesMaking(step.To, line).Select(maker => (line, maker))))
                {
                    var holder = Outermost(maker);
                    holders.TryAdd(holder.Id + "\0" + holder.Path, holder);
                    var key = (maker.Path, line == 0 && step.Kind != CodeEdgeKinds.Tests ? maker.Start : line, holder.Id);
                    var does = found.TryGetValue(key, out var held) ? held : found[key] = new(StringComparer.Ordinal);
                    var said = does.TryGetValue(of, out var was);

                    // Of one declaration on one line, the edge that says most.
                    if (!said || step.Order < was.Order)
                    {
                        does[of] = (step.Order, step.Confidence);
                    }
                }
            }
        }

        // Of one line only the innermost of two declarations that hold it - a record's head and the property it declares -; and nothing a type's own head has the compiler write of the type.
        foreach (var key in found.Keys.Where(key => key.Line > 0).GroupBy(key => (key.Path, key.Line)).SelectMany(Outer).Concat(found.Keys.Where(IsOfItsHead)).ToList())
        {
            found.Remove(key);
        }

        return [.. found.SelectMany(place => Told(place.Value).Select(use => new GraphUse(place.Key.Path, place.Key.Line, holders[place.Key.Holder + "\0" + place.Key.Path], GraphUseHows.Edges[use.Order].How, Card(use.Of), use.Confidence)))
            .OrderBy(use => use.Path, StringComparer.Ordinal).ThenBy(use => use.Line).ThenBy(use => use.Holder.Id, StringComparer.Ordinal).ThenBy(use => use.Of.Id, StringComparer.Ordinal)];

        // What a line does with the declarations: not the name of a type it makes, or whose member it uses, nor the constructor of one it makes; a test's word only where it says nothing else.
        IEnumerable<(string Of, int Order, string Confidence)> Told(Dictionary<string, (int Order, string Confidence)> does)
        {
            var makes = does.Where(one => How(one.Value.Order) == GraphUseHows.Makes).Select(one => one.Key).ToHashSet(StringComparer.Ordinal);
            var kept = does.Where(one => !(PartsOf(one.Key) is [var at, ..] && at.Node.SubKind == CodeSubKinds.Constructor && at.Node.Parent?.Whole() is { } type && makes.Contains(type)))
                .Where(one => How(one.Value.Order) != GraphUseHows.Tests || does.Values.All(other => How(other.Order) == GraphUseHows.Tests)).ToList();
            var holding = kept.Select(one => PartsOf(one.Key) is [var at, ..] ? at.Node.Parent?.Whole() : null).OfType<string>().ToHashSet(StringComparer.Ordinal);

            return kept.Where(one => How(one.Value.Order) != GraphUseHows.Names || !holding.Contains(one.Key)).Select(one => (one.Key, one.Value.Order, one.Value.Confidence));
        }

        IEnumerable<(string Path, int Line, string Holder)> Outer(IEnumerable<(string Path, int Line, string Holder)> line)
        {
            var parents = line.Select(key => ParentIn(key.Holder, key.Path)).OfType<string>().ToHashSet(StringComparer.Ordinal);
            return line.Where(key => parents.Contains(key.Holder) && line.Any(inner => ParentIn(inner.Holder, inner.Path) == key.Holder && found[key].Keys.All(found[inner].ContainsKey)));
        }

        bool IsOfItsHead((string Path, int Line, string Holder) key)
            => ParentIn(key.Holder, key.Path) is { } type && DeclaredIn(type, key.Path)?.Node.Start == key.Line && DeclaredIn(key.Holder, key.Path)?.Node.Start == key.Line && found[key].Keys.All(of => PartsOf(of) is [var at, ..] && at.Node.Parent?.Whole() == type);

        static string How(int order) => GraphUseHows.Edges[order].How;
    }

    /// <summary>The methods written elsewhere to be called on a value of the type <paramref name="id"/> (<see cref="ExtractNode.Extends"/>), which name it as what they extend.</summary>
    private IEnumerable<string> Extending(string id)
        => KindOfNode(id) != CodeNodeKinds.Type || PartsOf(id) is not [var type, ..] ? []
            : Steps(id, Referrers).Where(step => IsWritten(step.To)).Select(step => step.To)
                .Where(to => PartsOf(to).Any(part => part.Node.Extends is { } extends && (extends == type.Node.Name || extends.EndsWith("." + type.Node.Name, StringComparison.Ordinal))));

    /// <summary>The member <paramref name="card"/> stands inside, as its file nests them, or itself: what has a name another file could write.</summary>
    internal GraphCard Outermost(GraphCard card)
    {
        var at = card;

        while (at.Kind == CodeNodeKinds.Member && ParentIn(at.Id, at.Path) is { } parent && KindOfNode(parent) == CodeNodeKinds.Member && Part(parent, at.Path) is { } around)
        {
            Work.Step();
            at = around;
        }

        return at;
    }

    /// <summary>Whether what the file at <paramref name="path"/> names is told by the compiler or the type checker of its language: then a name written there that is bound to none asked of is another's.</summary>
    internal bool IsBound(string path) => BoundOf(path) == true;

    /// <summary>
    /// Of the lines <paramref name="hits"/> that hold the name of a declaration asked of and no use of it was given on, those code writes the name on: a declaration so named, or a reference by that name.
    /// </summary>
    /// <param name="names">The names.</param>
    /// <param name="hits">The lines.</param>
    internal IReadOnlySet<(string Path, int Line)> WrittenAmong(IEnumerable<string> names, IEnumerable<(string Path, int Line)> hits)
    {
        var written = names.Distinct(StringComparer.Ordinal)
            .SelectMany(name => Writing(name).Concat(_held.Simple(name).SelectMany(PartsOf).SelectMany(part => Enumerable.Range(part.Node.Start, Math.Max(1, (part.Node.BodyStart ?? part.Node.Start) - part.Node.Start + 1)).Select(line => (part.Path, line)))))
            .ToHashSet();

        return hits.Where(written.Contains).ToHashSet();
    }
}
