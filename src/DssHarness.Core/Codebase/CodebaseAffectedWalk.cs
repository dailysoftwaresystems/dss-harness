using System.Globalization;
using System.Numerics;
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
    /// known before what those lead to is asked, so it takes one pass: each set keeps the arrays that reached it as they
    /// are, and takes its own once, when it is asked - one array alone as it is, so a hub's thousand tests hold the one
    /// array, and what the same sources reach shares one array and one list; more, their union, each walked by the words
    /// it sets alone. No array is changed once made (<see cref="United"/>), so a list's key never changes, and a set that
    /// thousands of sources each reach by one bit costs their number, never their number times their width.
    /// </summary>
    /// <typeparam name="TSource">What a source is.</typeparam>
    /// <param name="places">Places; one that is not reached is left out.</param>
    /// <param name="sources">What each source is, by its order.</param>
    public IReadOnlyDictionary<string, IReadOnlyList<TSource>> SourcesOf<TSource>(IReadOnlySet<string> places, IReadOnlyList<TSource> sources)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(sources);

        var (sets, setOf) = _sets.Value;
        var reached = new Dictionary<int, List<ulong[]>>();
        var bits = new Dictionary<ulong[], int>(ReferenceEqualityComparer.Instance);
        var found = new Dictionary<string, IReadOnlyList<TSource>>(StringComparer.Ordinal);
        var lists = new Dictionary<ulong[], IReadOnlyList<TSource>>(ReferenceEqualityComparer.Instance);

        for (var at = sets.Count - 1; at >= 0; at--)
        {
            Work.Step();

            // Nothing leads to a source, so it is alone in its set; every other set was led to, by all that leads to it.
            var own = SourceOf(sets[at][0]) is { } order ? Alone(order, bits) : United(reached[at], bits);
            reached.Remove(at);

            foreach (var to in sets[at].SelectMany(Steps).Select(step => setOf[step.To]).Where(to => to != at).Distinct())
            {
                Work.Step();

                if (!reached.TryGetValue(to, out var by))
                {
                    reached[to] = by = [];
                }

                by.Add(own);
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

    /// <summary>
    /// What reaches a set, of the arrays that reached it (<paramref name="reached"/>), none of them changed: one alone as
    /// it is; else their union, made once - which is one of them again where it equals it, by the bits each sets
    /// (<paramref name="bits"/>), so what the same sources reach holds one array, and one list. Each array is walked once,
    /// by the words it sets alone (<see cref="Or"/>); one that reached the set twice is walked once.
    /// </summary>
    private static ulong[] United(List<ulong[]> reached, Dictionary<ulong[], int> bits)
    {
        if (reached.Count == 1)
        {
            return reached[0];
        }

        var walked = new HashSet<ulong[]>(ReferenceEqualityComparer.Instance);

        foreach (var one in reached)
        {
            walked.Add(one);
        }

        if (walked.Count == 1)
        {
            return reached[0];
        }

        var union = (ulong[])reached[0].Clone();
        var total = bits[reached[0]];

        foreach (var one in walked.Where(one => !ReferenceEquals(one, reached[0])))
        {
            total += Or(union, one);
        }

        foreach (var one in walked)
        {
            if (bits[one] == total)
            {
                return one;
            }
        }

        bits[union] = total;
        return union;
    }

    /// <summary>
    /// <paramref name="one"/> with each word <paramref name="other"/> sets OR'ed in: the words <paramref name="other"/>
    /// sets alone are walked, each a step. Answers the bits it set, which were not set before.
    /// </summary>
    private static int Or(ulong[] one, ulong[] other)
    {
        var set = 0;

        for (var at = 0; at < other.Length; at++)
        {
            if (other[at] != 0)
            {
                Work.Step();
                set += BitOperations.PopCount(other[at] & ~one[at]);
                one[at] |= other[at];
            }
        }

        return set;
    }

    private IEnumerable<(string From, GraphStep Step)> Onward(string place) => Steps(place).Select(step => (place, step));

    /// <summary>The array of the source <paramref name="source"/>'s bit alone, its count kept in <paramref name="bits"/>.</summary>
    private ulong[] Alone(int source, Dictionary<ulong[], int> bits)
    {
        var alone = new ulong[(_sources.Count + 63) / 64];
        alone[source / 64] = 1UL << (source % 64);
        bits.Add(alone, 1);
        return alone;
    }

    private (IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlyDictionary<string, int> SetOf) Connected()
    {
        var sets = Components.Of(Enumerable.Range(0, _sources.Count).Select(Begins), place => Steps(place).Select(step => step.To), StringComparer.Ordinal).ToList();
        return (sets, sets.SelectMany((set, order) => set.Select(place => (Place: place, Order: order))).ToDictionary(of => of.Place, of => of.Order, StringComparer.Ordinal));
    }
}
