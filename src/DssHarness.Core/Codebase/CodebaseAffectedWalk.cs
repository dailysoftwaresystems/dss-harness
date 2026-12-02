using System.Globalization;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// One walk over the places of a view (<see cref="CodebaseAffectedPlaces"/>) from several sources at once: each place they
/// reach, once, best first, by the graph's one walk (<see cref="CodebaseContextPack.Walk"/>) - and, where it is asked,
/// which sources reach a place, and everything one of them reaches.
/// </summary>
internal sealed class CodebaseAffectedWalk
{
    /// <summary>What a source's own place is, by its order.</summary>
    private const string Source = "source";

    private readonly CodebaseAffectedPlaces _places;
    private readonly IReadOnlyList<IReadOnlyList<GraphStep>> _sources;
    private readonly Dictionary<string, GraphWalked> _walked;

    /// <summary>The strongly connected sets of the places reached, each after every one it leads to, and the order of each place's.</summary>
    private readonly Lazy<(IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlyDictionary<string, int> SetOf)> _sets;

    /// <summary>Walks from each of <paramref name="sources"/>.</summary>
    /// <param name="places">The places.</param>
    /// <param name="sources">The steps each source begins with, by its order.</param>
    public CodebaseAffectedWalk(CodebaseAffectedPlaces places, IReadOnlyList<IReadOnlyList<GraphStep>> sources)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(sources);

        _places = places;
        _sources = sources;

        var walked = CodebaseContextPack
            .Walk(sources.Select((_, order) => new GraphWalked(Begins(order), CodebaseContextPack.EditedWeight, order, 0)), Steps, impact: true, _ => true)
            .ToList();

        _walked = walked.ToDictionary(reach => reach.Id, StringComparer.Ordinal);
        Reached = [.. walked.Where(reach => reach.From is not null).Select(reach => reach.Id)];
        _sets = new(Connected);
    }

    /// <summary>Each place reached, best first, the sources left out.</summary>
    public IReadOnlyList<string> Reached { get; }

    /// <summary>The steps of <paramref name="place"/>, or those its source begins with.</summary>
    /// <param name="place">A place reached, or a source's.</param>
    public IReadOnlyList<GraphStep> Steps(string place) => SourceOf(place) is { } order ? _sources[order] : _places.Steps(place);

    /// <summary>The best way to <paramref name="place"/>: the source it begins at, and each step of it in order, the last of them to the place.</summary>
    /// <param name="place">A place reached.</param>
    public (int Source, IReadOnlyList<GraphStep> Steps) WayTo(string place)
    {
        var steps = new List<GraphStep>();
        var at = _walked[place];

        while (at is { By: { } by, From: { } from })
        {
            steps.Add(by);
            at = _walked[from];
        }

        steps.Reverse();
        return (at.Order, steps);
    }

    /// <summary>The place the best way to <paramref name="place"/> goes by last; a source's, where it is one of the first.</summary>
    /// <param name="place">A place reached.</param>
    public string CameFrom(string place) => _walked[place].From!;

    /// <summary>Each step to a place <paramref name="source"/> reaches, the nearest first, each place once, with the place it is from.</summary>
    /// <param name="source">A source's order.</param>
    public IEnumerable<(string From, GraphStep Step)> From(int source)
        => Walk.Visit(Onward(Begins(source)), step => step.Step.To, step => Onward(step.Step.To), WalkOrder.Breadth, StringComparer.Ordinal);

    /// <summary>The sources, by order, that reach one of <paramref name="places"/>, in one pass over what is reached.</summary>
    /// <param name="places">Places.</param>
    public IReadOnlySet<int> Reaching(IReadOnlySet<string> places)
    {
        ArgumentNullException.ThrowIfNull(places);

        var (sets, setOf) = _sets.Value;
        var reaching = new bool[sets.Count];
        var sources = new HashSet<int>();

        for (var at = 0; at < sets.Count; at++)
        {
            Work.Step();
            reaching[at] = sets[at].Any(place => places.Contains(place) || Steps(place).Any(step => reaching[setOf[step.To]]));

            if (reaching[at])
            {
                sources.UnionWith(sets[at].Select(SourceOf).OfType<int>());
            }
        }

        return sources;
    }

    /// <summary>
    /// The sources that reach each of <paramref name="places"/>, in order, by the place. What reaches a set of places is
    /// known before what those lead to is asked, so it takes one pass, which holds the sources of what is still to come
    /// alone, a bit each, and one array of them, and one list, wherever they are the same.
    /// </summary>
    /// <typeparam name="TSource">What a source is.</typeparam>
    /// <param name="places">Places; one that is not reached is left out.</param>
    /// <param name="sources">What each source is, by its order.</param>
    public IReadOnlyDictionary<string, IReadOnlyList<TSource>> SourcesOf<TSource>(IReadOnlySet<string> places, IReadOnlyList<TSource> sources)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(sources);

        var (sets, setOf) = _sets.Value;
        var held = new Dictionary<int, ulong[]>();
        var found = new Dictionary<string, IReadOnlyList<TSource>>(StringComparer.Ordinal);
        var lists = new Dictionary<ulong[], IReadOnlyList<TSource>>(ReferenceEqualityComparer.Instance);

        for (var at = sets.Count - 1; at >= 0; at--)
        {
            Work.Step();

            // Nothing leads to a source, so it is alone in its set; every other set was led to.
            var own = SourceOf(sets[at][0]) is { } order ? Alone(order) : held[at];
            held.Remove(at);

            foreach (var to in sets[at].SelectMany(Steps).Select(step => setOf[step.To]).Where(to => to != at).Distinct())
            {
                Work.Step();
                held[to] = held.TryGetValue(to, out var had) ? Both(had, own) : own;
            }

            foreach (var place in sets[at].Where(places.Contains))
            {
                Work.Step();

                if (!lists.TryGetValue(own, out var reaching))
                {
                    reaching = [.. sources.Where((_, source) => (own[source / 64] >> (source % 64) & 1) != 0)];
                    lists.Add(own, reaching);
                }

                found[place] = reaching;
            }
        }

        return found;
    }

    private static string Begins(int order) => CodebaseAffectedPlaces.Key(Source, order.ToString(CultureInfo.InvariantCulture));

    /// <summary>The order of the source <paramref name="place"/> is the place of; null where it is none's.</summary>
    private static int? SourceOf(string place)
        => CodebaseAffectedPlaces.Parsed(place) is (Source, var order) ? int.Parse(order, NumberStyles.None, CultureInfo.InvariantCulture) : null;

    private static ulong[] Both(ulong[] one, ulong[] other)
    {
        if (ReferenceEquals(one, other))
        {
            return one;
        }

        var both = new ulong[one.Length];

        for (var at = 0; at < both.Length; at++)
        {
            Work.Step();
            both[at] = one[at] | other[at];
        }

        return both.AsSpan().SequenceEqual(one) ? one : both.AsSpan().SequenceEqual(other) ? other : both;
    }

    private IEnumerable<(string From, GraphStep Step)> Onward(string place) => Steps(place).Select(step => (place, step));

    private ulong[] Alone(int source)
    {
        var alone = new ulong[(_sources.Count + 63) / 64];
        alone[source / 64] = 1UL << (source % 64);
        return alone;
    }

    private (IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlyDictionary<string, int> SetOf) Connected()
    {
        var sets = Components.Of(Enumerable.Range(0, _sources.Count).Select(Begins), place => Steps(place).Select(step => step.To), StringComparer.Ordinal).ToList();
        return (sets, sets.SelectMany((set, order) => set.Select(place => (Place: place, Order: order))).ToDictionary(of => of.Place, of => of.Order, StringComparer.Ordinal));
    }
}
