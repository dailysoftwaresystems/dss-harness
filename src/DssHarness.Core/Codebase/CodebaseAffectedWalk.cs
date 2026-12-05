using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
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
            .Walk(sources.Select((_, order) => new GraphWalked(Begins(order), CodebaseContextPack.EditedWeight, order, 0)), Steps, impact: true, _ => true, CodebaseAffectedPlaces.IsThrough)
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
    /// known before what those lead to is asked, so it takes one pass: each set keeps the reaches that reached it and takes
    /// its own once, when it is asked (<see cref="Reaches{TSource}"/>) - one alone as it is, so a hub's thousand tests hold
    /// the one object, and one list - else their union, made once for the parts that reached it and once for its content,
    /// which is one of them again where it equals it. A reach is the orders of its sources, not a bit a change: a hub of
    /// a thousand changes costs their thousand in memory and in work, every source read a step, never their thousand times
    /// their width; and a reach is let go once no set still to be asked holds it and no place lists it.
    /// </summary>
    /// <typeparam name="TSource">What a source is.</typeparam>
    /// <param name="places">Places; one that is not reached is left out.</param>
    /// <param name="sources">What each source is, by its order.</param>
    public IReadOnlyDictionary<string, IReadOnlyList<TSource>> SourcesOf<TSource>(IReadOnlySet<string> places, IReadOnlyList<TSource> sources)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(sources);

        var (sets, setOf) = _sets.Value;
        var reaches = new Reaches<TSource>(_sources.Count);
        var reached = new Dictionary<int, List<Reach>>();
        var found = new Dictionary<string, IReadOnlyList<TSource>>(StringComparer.Ordinal);

        for (var at = sets.Count - 1; at >= 0; at--)
        {
            Work.Step();

            // Nothing leads to a source, so it is alone in its set; every other set was led to, by all that leads to it.
            var own = SourceOf(sets[at][0]) is { } order ? reaches.Alone(order) : reaches.Union(reached[at]);
            reached.Remove(at);

            foreach (var to in sets[at].SelectMany(Steps).Select(step => setOf[step.To]).Where(to => to != at).Distinct())
            {
                Work.Step();

                if (!reached.TryGetValue(to, out var by))
                {
                    reached[to] = by = [];
                }

                by.Add(own);
                reaches.Led(own);
            }

            foreach (var place in sets[at].Where(places.Contains))
            {
                Work.Step();
                found[place] = reaches.List(own, sources);
            }

            // A reach no set still to be asked holds, and no place lists, is let go now.
            reaches.Asked(own);
        }

        return found;
    }

    private static string Begins(int order) => CodebaseAffectedPlaces.Key(Source, order.ToString(CultureInfo.InvariantCulture));

    /// <summary>The order of the source <paramref name="place"/> is the place of; null where it is none's.</summary>
    private static int? SourceOf(string place)
        => CodebaseAffectedPlaces.Parsed(place) is (Source, var order) ? int.Parse(order, NumberStyles.None, CultureInfo.InvariantCulture) : null;

    /// <summary>
    /// The sources that reach a set: their orders, each once, in order (<see cref="Orders"/>), with the hash of them made
    /// once (<see cref="Hash"/>). One object stands for one content, so what the same sources reach holds one object, and
    /// one list. A union remembers the parts it was made of (<see cref="Keys"/>), that it may be let go with them.
    /// </summary>
    private sealed class Reach(int[] orders, int hash)
    {
        /// <summary>The orders of the sources, each once, in order.</summary>
        public int[] Orders { get; } = orders;

        /// <summary>The hash of the orders, made once; the orders are read again only where two objects share it.</summary>
        public int Hash { get; } = hash;

        /// <summary>Each set of parts a union was made for, as the key of <see cref="Reaches{TSource}"/>'s table of unions; null for a source alone.</summary>
        public List<Reach[]>? Keys { get; set; }

        /// <summary>The reach of <paramref name="sorted"/>, the orders as they are, each once, in order; a step an order hashed.</summary>
        public static Reach Of(int[] sorted) => new(sorted, HashOf(sorted));

        private static int HashOf(int[] sorted)
        {
            var hash = unchecked((int)2166136261);

            foreach (var order in sorted)
            {
                Work.Step();
                hash = unchecked((hash ^ order) * 16777619);
            }

            return hash;
        }
    }

    /// <summary>Reaches by content: the hash made once, the orders read only where two objects share it - each a step.</summary>
    private sealed class ReachComparer : IEqualityComparer<Reach>
    {
        public static readonly ReachComparer Instance = new();

        public bool Equals(Reach? one, Reach? other)
        {
            if (ReferenceEquals(one, other))
            {
                return true;
            }

            if (one is null || other is null || one.Orders.Length != other.Orders.Length)
            {
                return false;
            }

            for (var at = 0; at < one.Orders.Length; at++)
            {
                Work.Step();

                if (one.Orders[at] != other.Orders[at])
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(Reach reach) => reach.Hash;
    }

    /// <summary>The parts of a union by identity, whatever their order: the parts that reached one set serve every set they reached.</summary>
    private sealed class PartsComparer : IEqualityComparer<Reach[]>
    {
        public static readonly PartsComparer Instance = new();

        public bool Equals(Reach[]? one, Reach[]? other)
        {
            if (ReferenceEquals(one, other))
            {
                return true;
            }

            if (one is null || other is null || one.Length != other.Length)
            {
                return false;
            }

            foreach (var part in one)
            {
                if (!other.Contains(part, ReferenceEqualityComparer.Instance))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(Reach[] parts)
        {
            var hash = 17;

            foreach (var part in parts)
            {
                hash ^= RuntimeHelpers.GetHashCode(part);
            }

            return hash;
        }
    }

    /// <summary>
    /// The reaches of one pass of <see cref="SourcesOf{TSource}"/>, made once each. A source alone is one object for its
    /// order (<see cref="Alone"/>). A set led to by several reaches takes their union (<see cref="Union"/>): made once for
    /// the parts that reached it, whatever set they reached, and once for its content, so what the same sources reach
    /// holds one object wherever it is asked; the union equal to one of its parts is that part. Each source read in a
    /// union is a step: two parts are merged, more are gathered and put in order - counted where they are most of the
    /// sources, sorted by digits where few among many. A reach is kept
    /// while a set still to be asked holds it (<see cref="Led"/>, spent in <see cref="Union"/>) and, where a place lists it
    /// (<see cref="List"/>), to the end; the others are let go (<see cref="LetGo"/>) when the last set that held them is
    /// asked (<see cref="Asked"/>), so a chain of unions holds one at a time. The list of a place is made once a reach.
    /// </summary>
    /// <typeparam name="TSource">What a source is.</typeparam>
    private sealed class Reaches<TSource>(int count)
    {
        private readonly Reach?[] _alone = new Reach?[count];
        private readonly Dictionary<Reach[], Reach> _unions = new(PartsComparer.Instance);
        private readonly Dictionary<Reach, Reach> _interned = new(ReachComparer.Instance);
        private readonly Dictionary<Reach, int> _led = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Reach, IReadOnlyList<TSource>> _lists = new(ReferenceEqualityComparer.Instance);

        /// <summary>The source <paramref name="order"/> alone: one object, however many sets it reaches.</summary>
        public Reach Alone(int order) => _alone[order] ??= Reach.Of([order]);

        /// <summary>That <paramref name="reach"/> reached a set still to be asked.</summary>
        public void Led(Reach reach) => _led[reach] = _led.GetValueOrDefault(reach) + 1;

        /// <summary>That the set of <paramref name="reach"/> was asked through: a reach no set still to be asked holds, and no place lists, is let go.</summary>
        public void Asked(Reach reach)
        {
            if (!_led.ContainsKey(reach))
            {
                LetGo(reach);
            }
        }

        /// <summary>
        /// What reaches a set led to by <paramref name="reached"/>, one entry an arrival; each arrival is spent, and a
        /// reach nothing holds now, and no place lists, is let go. One arrival is its reach as it is; several are their
        /// union, made once for the parts and once for the content.
        /// </summary>
        public Reach Union(List<Reach> reached)
        {
            foreach (var part in reached)
            {
                if (_led[part] == 1)
                {
                    _led.Remove(part);
                    LetGo(part);
                }
                else
                {
                    _led[part]--;
                }
            }

            if (reached.Count == 1)
            {
                return reached[0];
            }

            Reach[] parts;

            if (reached.Count == 2)
            {
                parts = ReferenceEquals(reached[0], reached[1]) ? new[] { reached[0] } : new[] { reached[0], reached[1] };
            }
            else
            {
                var distinct = new HashSet<Reach>(ReferenceEqualityComparer.Instance);

                foreach (var part in reached)
                {
                    distinct.Add(part);
                }

                parts = [.. distinct];
            }

            if (parts.Length == 1)
            {
                return parts[0];
            }

            if (_unions.TryGetValue(parts, out var known))
            {
                return known;
            }

            var orders = parts.Length == 2 ? Merged(parts[0].Orders, parts[1].Orders) : Gathered(parts, count);

            foreach (var part in parts)
            {
                if (part.Orders.Length == orders.Length)
                {
                    // The union is the part itself - let go with the arrivals a moment ago, kept again from here.
                    _interned.TryAdd(part, part);
                    Remember(part, parts);
                    return part;
                }
            }

            var made = Reach.Of(orders);

            if (!_interned.TryGetValue(made, out var kept))
            {
                kept = made;
                _interned.Add(made, made);
            }

            Remember(kept, parts);
            return kept;
        }

        /// <summary>
        /// The one list of <paramref name="reach"/>: its sources, in order, made the first time a place asks it
        /// (<see cref="_lists"/> keeps it); a step a source.
        /// </summary>
        public IReadOnlyList<TSource> List(Reach reach, IReadOnlyList<TSource> sources)
        {
            if (!_lists.TryGetValue(reach, out var list))
            {
                var made = new TSource[reach.Orders.Length];

                for (var at = 0; at < made.Length; at++)
                {
                    Work.Step();
                    made[at] = sources[reach.Orders[at]];
                }

                list = made;
                _lists.Add(reach, list);
            }

            return list;
        }

        private void Remember(Reach reach, Reach[] parts)
        {
            _unions.Add(parts, reach);
            (reach.Keys ??= []).Add(parts);
        }

        /// <summary>A reach no set still to be asked holds: let go, with the parts it was made of, unless a place lists it.</summary>
        private void LetGo(Reach reach)
        {
            if (_lists.ContainsKey(reach))
            {
                return;
            }

            _interned.Remove(reach);

            if (reach.Keys is { } keys)
            {
                foreach (var parts in keys)
                {
                    _unions.Remove(parts);
                }

                reach.Keys = null;
            }
        }

        /// <summary>Two reaches in order, each order once: a step an order read.</summary>
        private static int[] Merged(int[] one, int[] other)
        {
            var joined = new int[one.Length + other.Length];
            var (a, b, kept) = (0, 0, 0);

            while (a < one.Length && b < other.Length)
            {
                Work.Step();

                if (one[a] < other[b])
                {
                    joined[kept++] = one[a++];
                }
                else if (other[b] < one[a])
                {
                    joined[kept++] = other[b++];
                }
                else
                {
                    joined[kept++] = one[a++];
                    b++;
                }
            }

            for (; a < one.Length; a++)
            {
                Work.Step();
                joined[kept++] = one[a];
            }

            for (; b < other.Length; b++)
            {
                Work.Step();
                joined[kept++] = other[b];
            }

            return kept == joined.Length ? joined : joined[..kept];
        }

        /// <summary>
        /// Several reaches in order, each order once: gathered, a step an order. Where the orders are most of the sources
        /// (<paramref name="sources"/> at most four an order), they are counted (<see cref="Counted"/>); where few among
        /// many, sorted by a radix sort and read once more, a step an order, to be kept once.
        /// </summary>
        private static int[] Gathered(Reach[] parts, int sources)
        {
            var size = 0;

            foreach (var part in parts)
            {
                size += part.Orders.Length;
            }

            var joined = new int[size];
            var at = 0;

            foreach (var part in parts)
            {
                foreach (var order in part.Orders)
                {
                    Work.Step();
                    joined[at++] = order;
                }
            }

            if (size * 4 >= sources)
            {
                return Counted(joined, sources);
            }

            Sorted(joined, sources);
            var kept = 0;

            for (var read = 0; read < joined.Length; read++)
            {
                Work.Step();

                if (kept == 0 || joined[kept - 1] != joined[read])
                {
                    joined[kept++] = joined[read];
                }
            }

            return kept == joined.Length ? joined : joined[..kept];
        }

        /// <summary>
        /// <paramref name="orders"/> in order, each once, by counting: each order read once, a step, and each source of the
        /// batch (<paramref name="sources"/>) once, a step - linear in both, whatever the count, where a sort by digits
        /// takes a pass more at every 256 sources.
        /// </summary>
        private static int[] Counted(int[] orders, int sources)
        {
            var seen = new bool[sources];

            foreach (var order in orders)
            {
                Work.Step();
                seen[order] = true;
            }

            var kept = 0;

            for (var order = 0; order < sources; order++)
            {
                Work.Step();

                if (seen[order])
                {
                    orders[kept++] = order;
                }
            }

            return kept == orders.Length ? orders : orders[..kept];
        }

        /// <summary>
        /// <paramref name="orders"/> sorted by a radix sort, a pass a byte of the greatest source order (<paramref name="sources"/>):
        /// an order read twice a pass, each a step; the counts of a pass on the stack.
        /// </summary>
        private static void Sorted(int[] orders, int sources)
        {
            var passes = (BitOperations.Log2((uint)(Math.Max(sources, 2) - 1)) >> 3) + 1;
            var spare = new int[orders.Length];
            Span<int> counts = stackalloc int[257];
            var from = orders;
            var to = spare;

            for (var pass = 0; pass < passes; pass++)
            {
                counts.Clear();
                var shift = pass << 3;

                foreach (var order in from)
                {
                    Work.Step();
                    counts[(order >> shift & 255) + 1]++;
                }

                for (var at = 1; at <= 256; at++)
                {
                    counts[at] += counts[at - 1];
                }

                for (var at = 0; at < from.Length; at++)
                {
                    Work.Step();
                    var order = from[at];
                    to[counts[order >> shift & 255]++] = order;
                }

                (from, to) = (to, from);
            }

            if (ReferenceEquals(from, spare))
            {
                spare.CopyTo(orders, 0);
            }
        }
    }

    private IEnumerable<(string From, GraphStep Step)> Onward(string place) => Steps(place).Select(step => (place, step));

    private (IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlyDictionary<string, int> SetOf) Connected()
    {
        var sets = Components.Of(Enumerable.Range(0, _sources.Count).Select(Begins), place => Steps(place).Select(step => step.To), StringComparer.Ordinal).ToList();
        return (sets, sets.SelectMany((set, order) => set.Select(place => (Place: place, Order: order))).ToDictionary(of => of.Place, of => of.Order, StringComparer.Ordinal));
    }
}
