using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// One walk over the places of a view (<see cref="CodebaseAffectedPlaces"/>) from several sources at once: each place they
/// reach, once, best first, by the graph's one walk (<see cref="CodebaseContextPack.Walk"/>) - and, where it is asked,
/// which sources reach a place, and everything one of them reaches. A walk past its gates (<see cref="Gated"/>) goes past
/// each gate it meets only to what reaches both of its halves.
/// </summary>
internal sealed class CodebaseAffectedWalk
{
    /// <summary>What a source's own place is, by its order.</summary>
    private const string Source = "source";

    private readonly CodebaseAffectedPlaces _places;
    private readonly IReadOnlyList<IReadOnlyList<GraphStep>> _sources;
    private readonly Dictionary<string, GraphWalked> _walked;

    /// <summary>Where it is past its gates (<see cref="Gated"/>): the steps past each gate that leads past, by the gate's place; null where it is not.</summary>
    private readonly IReadOnlyDictionary<string, IReadOnlyList<GraphStep>>? _past;

    /// <summary>The steps of each gate where it is past its gates: those of its place as any other, and the one past it where one is.</summary>
    private readonly Dictionary<string, IReadOnlyList<GraphStep>> _gates = new(StringComparer.Ordinal);

    /// <summary>The strongly connected sets of the places reached, each after every one it leads to, and the order of each place's.</summary>
    private readonly Lazy<(IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlyDictionary<string, int> SetOf)> _sets;

    /// <summary>Walks from each of <paramref name="sources"/>.</summary>
    /// <param name="places">The places.</param>
    /// <param name="sources">The steps each source begins with, by its order.</param>
    public CodebaseAffectedWalk(CodebaseAffectedPlaces places, IReadOnlyList<IReadOnlyList<GraphStep>> sources)
        : this(places, sources, past: null)
    {
    }

    private CodebaseAffectedWalk(CodebaseAffectedPlaces places, IReadOnlyList<IReadOnlyList<GraphStep>> sources, IReadOnlyDictionary<string, IReadOnlyList<GraphStep>>? past)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(sources);

        _places = places;
        _sources = sources;
        _past = past;

        var walked = CodebaseContextPack
            .Walk(sources.Select((_, order) => new GraphWalked(Begins(order), CodebaseContextPack.EditedWeight, order, 0)), Steps, impact: true, _ => true, _ => false)
            .ToList();

        _walked = walked.ToDictionary(reach => reach.Id, StringComparer.Ordinal);
        Reached = [.. walked.Where(reach => reach.From is not null).Select(reach => reach.Id)];
        _sets = new(Connected);
    }

    /// <summary>Each place reached, best first, the sources left out.</summary>
    public IReadOnlyList<string> Reached { get; }

    /// <summary>
    /// The steps of <paramref name="place"/>, or those its source begins with: where it is past its gates, a gate's halves none of them, but the one step past it where one leads past (<see cref="Gated"/>).
    /// </summary>
    /// <param name="place">A place reached, or a source's.</param>
    public IReadOnlyList<GraphStep> Steps(string place)
    {
        if (SourceOf(place) is { } order)
        {
            return _sources[order];
        }

        if (_past is not { } past)
        {
            return _places.Steps(place);
        }

        if (CodebaseAffectedPlaces.Parsed(place) is (CodebaseAffectedPlaces.Admits, var gate))
        {
            return past[gate];
        }

        if (_gates.TryGetValue(place, out var known))
        {
            return known;
        }

        var steps = _places.Steps(place);

        return !steps.Any(IsValue) ? steps
            : _gates[place] = [.. steps.Where(IsAny), .. past.ContainsKey(place) ? [CodebaseAffectedPlaces.Past(CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Admits, place))] : Array.Empty<GraphStep>()];
    }

    /// <summary>
    /// This walk past its gates (<see cref="CodebaseAffectedPlaces.HalfOf"/>): the same sources and places, but a gate's
    /// halves no step, and one step instead from each gate the sources come to by no gate's half to its place past it
    /// (<see cref="CodebaseAffectedPlaces.Admits"/>), and from there one to each place <paramref name="isTarget"/> asks of
    /// that reaches both halves - a gate within a gate reaching what both of its own halves reach, as it comes. A place
    /// asked of is one a test or a program may be at: what the walk past its gates reaches is what reaches them. What is past each gate is found in one
    /// pass over the strongly connected sets below the gates' halves, each after every one it leads to (<see cref="PastGates"/>).
    /// This walk itself where it meets no gate, or is past its gates.
    /// </summary>
    /// <param name="isTarget">Whether a place this walk reaches is one asked of.</param>
    public CodebaseAffectedWalk Gated(Func<string, bool> isTarget)
    {
        ArgumentNullException.ThrowIfNull(isTarget);

        return _past is null && PastGates(isTarget) is { } past ? new CodebaseAffectedWalk(_places, _sources, past) : this;
    }

    private static bool IsValue(GraphStep step) => CodebaseAffectedPlaces.HalfOf(step) == GateHalf.Value;

    private static bool IsAny(GraphStep step) => CodebaseAffectedPlaces.HalfOf(step) == GateHalf.None;

    /// <summary>
    /// The steps past each gate this walk meets that leads past one, by the gate's place; null where it meets none. Each
    /// place below a gate's half holds the places asked of that it reaches (<see cref="SortedOrders"/>, by their order among
    /// those reached): its own, where it is one; those each step that is no gate's half leads to hold; and, where it is a
    /// gate, those both of its halves hold. A strongly connected set's places hold the same where no gate's half leads
    /// back into it, so it is gone over once. Where one does, the places that reach each other by steps that are no gate's
    /// half hold the same - a part of the set - and the parts are gone over once, each after every part it leads to by such
    /// steps; what the set's gates pass then is gained an order at a time (<see cref="Gained"/>), each order once a part,
    /// handed once to each part that leads to it and to the half of each gate that is in it (<see cref="GateSide"/>), which
    /// looks once an order at what the gate's other half held before - never the set gone over again
    /// while a gate's halves come to hold more, which a ring of gates, each reading a part the one before it fills, would
    /// go over once for each gate. A set is let go once each set that leads to it was gone over, so what is held is what is
    /// still to be asked.
    /// </summary>
    private Dictionary<string, IReadOnlyList<GraphStep>>? PastGates(Func<string, bool> isTarget)
    {
        // Each gate met, with its halves.
        var gates = new Dictionary<string, (string[] Calls, string[] Values)>(StringComparer.Ordinal);

        foreach (var place in Reached)
        {
            Work.Step();
            var steps = Steps(place);

            if (steps.Any(IsValue))
            {
                gates[place] = ([.. steps.Where(step => CodebaseAffectedPlaces.HalfOf(step) == GateHalf.Call).Select(step => step.To)], [.. steps.Where(IsValue).Select(step => step.To)]);
            }
        }

        if (gates.Count == 0)
        {
            return null;
        }

        // The gates the sources come to by no gate's half: those the walk past its gates steps past.
        var first = Walk.Visit(Enumerable.Range(0, _sources.Count).Select(Begins), place => place, place => Plain(place).Select(step => step.To), comparer: StringComparer.Ordinal)
            .Where(gates.ContainsKey)
            .ToHashSet(StringComparer.Ordinal);

        var targets = Reached.Where(isTarget).ToList();
        var orderOf = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var at = 0; at < targets.Count; at++)
        {
            Work.Step();
            orderOf[targets[at]] = at;
        }

        var (sets, setOf) = _sets.Value;
        var onto = new List<int>?[sets.Count];

        // The sets a gate's half leads to, and each set below one: what each of their places holds is asked.
        var below = new bool[sets.Count];

        foreach (var half in gates.Values.SelectMany(gate => gate.Calls.Concat(gate.Values)))
        {
            Work.Step();
            below[setOf[half]] = true;
        }

        for (var at = sets.Count - 1; at >= 0; at--)
        {
            if (below[at])
            {
                foreach (var to in Onto(at))
                {
                    below[to] = true;
                }
            }
        }

        // How many sets gone over lead to each set below a half: it is held till the last of them is gone over.
        var askers = new int[sets.Count];
        var asked = new bool[sets.Count];

        for (var at = 0; at < sets.Count; at++)
        {
            Work.Step();
            asked[at] = below[at] || sets[at].Any(first.Contains);

            if (asked[at])
            {
                foreach (var to in Onto(at).Where(to => below[to]))
                {
                    askers[to]++;
                }
            }
        }

        var held = new int[]?[sets.Count];
        var heldBy = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var past = new Dictionary<string, IReadOnlyList<GraphStep>>(StringComparer.Ordinal);

        for (var at = 0; at < sets.Count; at++)
        {
            Work.Step();

            if (!asked[at])
            {
                continue;
            }

            var set = sets[at];

            if (!below[at])
            {
                // A set of gates no half leads to: what is past each is all that is asked of it.
                foreach (var gate in set.Where(first.Contains))
                {
                    Passed(gate, Through(gates[gate], Of));
                }
            }
            else if (!set.Any(place => gates.TryGetValue(place, out var gate) && gate.Calls.Concat(gate.Values).Any(half => setOf[half] == at)))
            {
                // Each of its places reaches each other by steps that are no gate's half: they hold the same.
                var parts = new List<int[]>();

                foreach (var place in set)
                {
                    parts.AddRange(Parts(place, Of, at));

                    if (gates.TryGetValue(place, out var gate))
                    {
                        var through = Through(gate, Of);
                        parts.Add(through);

                        if (first.Contains(place))
                        {
                            Passed(place, through);
                        }
                    }
                }

                held[at] = SortedOrders.Union(parts, targets.Count);
            }
            else
            {
                // A gate's half leads back into it: the places that reach each other by steps that are no gate's half hold
                // the same, each such part after every part it leads to by those steps; what steps out of the set lead to
                // is held once a part. What the gates add comes after, an order at a time (Gained): each order a part
                // gains is handed once to each part that leads to it and to each gate a half of which is in it - never the
                // set gone over again whole while a gate's halves come to hold more, which a ring of gates, each reading
                // a part the one before it fills, made a going over for each gate.
                var parts = Components.Of(set, place => Plain(place).Select(step => step.To).Where(to => setOf[to] == at), StringComparer.Ordinal).ToList();
                var partOf = new Dictionary<string, int>(StringComparer.Ordinal);

                for (var part = 0; part < parts.Count; part++)
                {
                    foreach (var place in parts[part])
                    {
                        Work.Step();
                        partOf[place] = part;
                    }
                }

                var outside = new int[parts.Count][];
                var inside = new List<int>[parts.Count];
                var gated = new List<string>[parts.Count];

                for (var part = 0; part < parts.Count; part++)
                {
                    var pieces = new List<int[]>();
                    var into = new HashSet<int>();
                    gated[part] = [];

                    foreach (var place in parts[part])
                    {
                        pieces.AddRange(Parts(place, Of, at));

                        foreach (var step in Plain(place))
                        {
                            Work.Step();

                            if (setOf[step.To] == at && partOf[step.To] != part)
                            {
                                into.Add(partOf[step.To]);
                            }
                        }

                        if (gates.ContainsKey(place))
                        {
                            gated[part].Add(place);
                        }
                    }

                    outside[part] = SortedOrders.Union(pieces, targets.Count);
                    inside[part] = [.. into];
                }

                var gained = new Gained(outside, inside, targets.Count);

                // Each gate of the set with what its halves in the set are, a part each, its halves out of it held as their
                // sets hold them: what each gate's halves hold before the gates add anything passes past it now, and what
                // they gain later as they gain it.
                foreach (var gate in gated.SelectMany(each => each))
                {
                    var (calls, values) = gates[gate];
                    var through = new Gate(partOf[gate], [.. calls.Select(Before)], [.. values.Select(Before)]);

                    foreach (var (part, call) in calls.Select(half => (Half: half, Call: true)).Concat(values.Select(half => (Half: half, Call: false))).Where(half => setOf[half.Half] == at).Select(half => (partOf[half.Half], half.Call)).Distinct())
                    {
                        Work.Step();
                        gained.HalfIn(part, through, call);
                    }

                    foreach (var order in Work.Each(Through(gates[gate], Before)))
                    {
                        gained.Add(through.Part, order);
                    }
                }

                gained.Close();

                var now = gained.Held();

                foreach (var place in set)
                {
                    Work.Step();
                    heldBy[place] = now[partOf[place]];
                }

                foreach (var gate in set.Where(first.Contains))
                {
                    Passed(gate, Through(gates[gate], place => setOf[place] == at ? heldBy[place] : Of(place)));
                }

                // What a half holds before the gates add anything: one in the set, what its part holds then; one out of it, what
                // its set holds - read once, never asked again while the set is gone over.
                int[] Before(string place) => setOf[place] == at ? gained.Before(partOf[place]) : Of(place);
            }

            // A set no set still to be gone over leads to is let go.
            foreach (var to in Onto(at).Where(to => below[to]))
            {
                if (--askers[to] == 0)
                {
                    held[to] = null;

                    foreach (var place in sets[to])
                    {
                        heldBy.Remove(place);
                    }
                }
            }
        }

        return past;

        // The steps of a place that are no gate's half, where it is a gate.
        IEnumerable<GraphStep> Plain(string place) => gates.ContainsKey(place) ? Steps(place).Where(IsAny) : Steps(place);

        // The distinct sets a set leads to, but itself, each read once.
        List<int> Onto(int at)
            => onto[at] ??= [.. sets[at].SelectMany(Steps).Select(step => setOf[step.To]).Where(to => to != at).Distinct()];

        // What a place below a half holds as the pass has it.
        int[] Of(string place) => heldBy.TryGetValue(place, out var own) ? own : held[setOf[place]] ?? [];

        // What a place holds but by its gate: itself, where it is asked of, and what each step that is no gate's half leads
        // to holds - but a step into its own set, where that set holds one for all (inside).
        IEnumerable<int[]> Parts(string place, Func<string, int[]> of, int? inside)
        {
            if (orderOf.TryGetValue(place, out var own))
            {
                yield return [own];
            }

            foreach (var step in Plain(place))
            {
                Work.Step();

                if (inside is not { } set || setOf[step.To] != set)
                {
                    yield return of(step.To);
                }
            }
        }

        // What both halves of a gate hold.
        int[] Through((string[] Calls, string[] Values) gate, Func<string, int[]> of)
            => SortedOrders.Common(SortedOrders.Union(gate.Calls.Select(of), targets.Count), SortedOrders.Union(gate.Values.Select(of), targets.Count));

        // The steps past a gate the sources come to, where any is.
        void Passed(string gate, int[] through)
        {
            if (through.Length > 0)
            {
                past[gate] = [.. Work.Each(through).Select(order => CodebaseAffectedPlaces.Past(targets[order]))];
            }
        }
    }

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

            var orders = parts.Length == 2 ? SortedOrders.Merged(parts[0].Orders, parts[1].Orders) : SortedOrders.Gathered([.. parts.Select(part => part.Orders)], count);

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
    }

    private IEnumerable<(string From, GraphStep Step)> Onward(string place) => Steps(place).Select(step => (place, step));

    private (IReadOnlyList<IReadOnlyList<string>> Sets, IReadOnlyDictionary<string, int> SetOf) Connected()
    {
        var sets = Components.Of(Enumerable.Range(0, _sources.Count).Select(Begins), place => Steps(place).Select(step => step.To), StringComparer.Ordinal).ToList();
        return (sets, sets.SelectMany((set, order) => set.Select(place => (Place: place, Order: order))).ToDictionary(of => of.Place, of => of.Order, StringComparer.Ordinal));
    }

    /// <summary>
    /// What each part of a strongly connected set a gate's half leads back into holds (<see cref="PastGates"/>), by the orders
    /// of the places asked of: before the gates add anything, what its own places and the steps out of the set give and what
    /// each part it leads to holds - made once, each part after every part it leads to; then what the gates pass, an order at
    /// a time in order, each closed before the next is begun (<see cref="Close"/>): from the parts a gate passed it to before
    /// (<see cref="Add"/>), handed once to each part that leads to one that gained it and to the half of each gate that is in
    /// it, and on to the gate's part where the gate passes it. Whether a gate passes an order asks of that order alone, so
    /// what was reached for it is marked by the order, a mark a part, and no order's marks are held beside another's. A part
    /// keeps only what a gate passed into it itself: what it gained through a part it leads to, that part holds, and the
    /// part's set is joined of them once closed (<see cref="Held"/>) - never each order kept again by every part that leads
    /// to where it was gained. So an order goes over each step and each half once, however the gates of the set read each
    /// other's parts, and what is held beside the parts' sets is a mark a part and a half: the work is what the parts come
    /// to hold, and the steps and halves it goes over.
    /// </summary>
    private sealed class Gained
    {
        private readonly int[][] _before;
        private readonly List<int>[] _inside;
        private readonly List<int>[] _ledFrom;
        private readonly List<int>?[] _more;
        private readonly List<(Gate Gate, bool Call)>?[] _gates;
        private readonly Dictionary<int, List<int>> _given = [];
        private readonly int[] _reached;
        private readonly int _count;

        /// <summary>Holds each part's orders before the gates add anything.</summary>
        /// <param name="outside">What each part's own places and the steps out of the set give.</param>
        /// <param name="inside">The parts each part leads to by steps that are no gate's half, each before it.</param>
        /// <param name="count">How many places are asked of.</param>
        public Gained(int[][] outside, List<int>[] inside, int count)
        {
            _inside = inside;
            _count = count;
            _before = new int[inside.Length][];
            _ledFrom = new List<int>[inside.Length];
            _more = new List<int>?[inside.Length];
            _gates = new List<(Gate Gate, bool Call)>?[inside.Length];
            _reached = new int[inside.Length];

            for (var part = 0; part < inside.Length; part++)
            {
                _ledFrom[part] = [];
            }

            for (var part = 0; part < inside.Length; part++)
            {
                Work.Step();
                _before[part] = SortedOrders.Union([outside[part], .. inside[part].Select(into => _before[into])], count);

                foreach (var into in inside[part])
                {
                    Work.Step();
                    _ledFrom[into].Add(part);
                }
            }
        }

        /// <summary>What <paramref name="part"/> holds before the gates add anything.</summary>
        public int[] Before(int part) => _before[part];

        /// <summary>
        /// Says that a half of <paramref name="gate"/> - what calls it, where <paramref name="call"/> says so, or what makes a value
        /// for it - is in <paramref name="part"/>: what the part gains is handed to that half of the gate, once a part and half.
        /// </summary>
        public void HalfIn(int part, Gate gate, bool call) => (_gates[part] ??= []).Add((gate, call));

        /// <summary><paramref name="order"/> passed by a gate into <paramref name="part"/> before the gates add anything else: gained as its order is closed (<see cref="Close"/>).</summary>
        public void Add(int part, int order)
        {
            if (!_given.TryGetValue(order, out var parts))
            {
                _given[order] = parts = [];
            }

            parts.Add(part);
        }

        /// <summary>
        /// What the gates pass, an order at a time, each closed before the next: each part given it gains it, where it does not
        /// hold it, and hands it once to each part that leads to it and to the half of each gate that is in it - and on to the
        /// gate's part, where the gate passes it: its other half holds it too. A part is marked reached for the order it gained last, so it gains each order once.
        /// </summary>
        public void Close()
        {
            var open = new Stack<int>();

            foreach (var order in Work.Each(_given.Keys.Order()))
            {
                var given = _given[order];

                foreach (var part in given)
                {
                    Work.Step();
                    Reach(part, order, gate: true, open);
                }

                while (open.TryPop(out var part))
                {
                    Work.Step();

                    foreach (var from in _ledFrom[part])
                    {
                        Work.Step();
                        Reach(from, order, gate: false, open);
                    }

                    foreach (var (gate, call) in _gates[part] ?? [])
                    {
                        Work.Step();

                        if (gate.Passes(call, order))
                        {
                            Reach(gate.Part, order, gate: true, open);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// <paramref name="order"/> gained by <paramref name="part"/>, where it holds it neither from before the gates added anything
        /// nor already: kept by the part where a gate passed it there (<paramref name="gate"/>) - one gained through a part it
        /// leads to is that part's - and handed on (<paramref name="open"/>).
        /// </summary>
        private void Reach(int part, int order, bool gate, Stack<int> open)
        {
            if (_reached[part] == order + 1 || SortedOrders.Holds(_before[part], order))
            {
                return;
            }

            _reached[part] = order + 1;

            if (gate)
            {
                (_more[part] ??= []).Add(order);
            }

            open.Push(part);
        }

        /// <summary>
        /// What each part holds once closed (<see cref="Close"/>), each after every part it leads to: what it held before, what a
        /// gate passed into it - in order, each once, as its orders were closed - and what each part it leads to holds; one set
        /// where it holds no more than a part it leads to, never a copy of it.
        /// </summary>
        public int[][] Held()
        {
            var held = new int[_before.Length][];

            for (var part = 0; part < _before.Length; part++)
            {
                Work.Step();
                int[] more = _more[part] is { } gained ? [.. gained] : [];
                held[part] = SortedOrders.Union([_before[part], more, .. _inside[part].Select(into => held[into])], _count);
            }

            return held;
        }
    }

    /// <summary>
    /// A gate of a strongly connected set (<see cref="Gained"/>): the part it is in, and each of its two halves - what calls it
    /// and what makes a value for it - as what its places held before the gates added anything, and what they gained since.
    /// </summary>
    /// <param name="part">The part the gate is in.</param>
    /// <param name="calls">What each place of the half that calls it held before the gates added anything.</param>
    /// <param name="values">What each place of the half that makes a value for it held then.</param>
    private sealed class Gate(int part, IReadOnlyList<int[]> calls, IReadOnlyList<int[]> values)
    {
        private readonly GateSide _calls = new(calls);
        private readonly GateSide _values = new(values);

        /// <summary>The part the gate is in.</summary>
        public int Part { get; } = part;

        /// <summary>
        /// <paramref name="order"/> gained by the half that calls the gate, where <paramref name="call"/> says so, else by the
        /// one that makes a value for it; and whether the gate passes it now: the other half holds it too.
        /// </summary>
        public bool Passes(bool call, int order)
        {
            var (gaining, other) = call ? (_calls, _values) : (_values, _calls);
            gaining.Gain(order);
            return other.Holds(order);
        }
    }

    /// <summary>
    /// A half of a gate (<see cref="Gate"/>), as the order closed now asks it (<see cref="Gained.Close"/>): whether it holds the
    /// order, as what its places held before the gates added anything tells it - each place looked at once an order, the
    /// answer kept until the next order - or as it gained it since. Only the order closed now is held, the orders being closed
    /// one at a time.
    /// </summary>
    /// <param name="before">What each place of the half held before the gates added anything.</param>
    private sealed class GateSide(IReadOnlyList<int[]> before)
    {
        private int _gained = -1;
        private int _asked = -1;
        private bool _held;

        /// <summary><paramref name="order"/> gained by a place of the half.</summary>
        public void Gain(int order) => _gained = order;

        /// <summary>Whether a place of the half holds <paramref name="order"/>.</summary>
        public bool Holds(int order)
        {
            if (_gained == order)
            {
                return true;
            }

            if (_asked == order)
            {
                return _held;
            }

            _asked = order;
            _held = false;

            foreach (var sorted in before)
            {
                Work.Step();

                if (SortedOrders.Holds(sorted, order))
                {
                    _held = true;
                    break;
                }
            }

            return _held;
        }
    }
}

/// <summary>
/// Sets of orders - of a walk's sources, or of the places it is asked of - each held in order, each order once: joined and
/// met in work linear in what is read, each order read a step.
/// </summary>
internal static class SortedOrders
{
    /// <summary>
    /// The union of <paramref name="of"/>, each set of orders below <paramref name="count"/>: the one where it holds the
    /// others, as a set that holds a few small ones is found to by looking each up (a step each, and one a halving), never
    /// by reading it whole - so a set a hub holds is shared by all it reaches, never copied for each.
    /// </summary>
    /// <param name="of">The sets.</param>
    /// <param name="count">How many orders there are.</param>
    public static int[] Union(IEnumerable<int[]> of, int count)
    {
        var parts = new List<int[]>();
        var seen = new HashSet<int[]>(ReferenceEqualityComparer.Instance);

        foreach (var part in of)
        {
            Work.Step();

            if (part.Length > 0 && seen.Add(part))
            {
                parts.Add(part);
            }
        }

        if (parts.Count < 2)
        {
            return parts.Count == 0 ? [] : parts[0];
        }

        var largest = parts.MaxBy(part => part.Length)!;
        var others = parts.Sum(part => (long)part.Length) - largest.Length;

        if (others * (BitOperations.Log2((uint)largest.Length) + 1) < largest.Length && parts.TrueForAll(part => ReferenceEquals(part, largest) || Holds(largest, part)))
        {
            return largest;
        }

        var made = parts.Count == 2 ? Merged(parts[0], parts[1]) : Gathered(parts, count);
        return parts.Find(part => part.Length == made.Length) ?? made;
    }

    /// <summary>
    /// The orders <paramref name="one"/> and <paramref name="other"/> both hold: the smaller's each looked up in the larger
    /// where that reads less, else the two read together - a step an order read, or a halving.
    /// </summary>
    /// <param name="one">A set of orders.</param>
    /// <param name="other">Another.</param>
    public static int[] Common(int[] one, int[] other)
    {
        if (one.Length == 0 || other.Length == 0)
        {
            return [];
        }

        var (small, large) = one.Length <= other.Length ? (one, other) : (other, one);
        var kept = new List<int>();

        if ((long)small.Length * (BitOperations.Log2((uint)large.Length) + 1) < large.Length)
        {
            foreach (var order in small)
            {
                if (Found(large, order))
                {
                    kept.Add(order);
                }
            }
        }
        else
        {
            var (a, b) = (0, 0);

            while (a < small.Length && b < large.Length)
            {
                Work.Step();

                if (small[a] < large[b])
                {
                    a++;
                }
                else if (large[b] < small[a])
                {
                    b++;
                }
                else
                {
                    kept.Add(small[a]);
                    a++;
                    b++;
                }
            }
        }

        return kept.Count == small.Length ? small : [.. kept];
    }

    /// <summary>Whether <paramref name="sorted"/> holds <paramref name="order"/>: an operation of an ordered set (<see cref="Found"/>).</summary>
    /// <param name="sorted">A set of orders.</param>
    /// <param name="order">An order.</param>
    public static bool Holds(int[] sorted, int order) => Found(sorted, order);

    /// <summary>Whether <paramref name="large"/> holds every order of <paramref name="small"/>, each looked up.</summary>
    private static bool Holds(int[] large, int[] small)
    {
        foreach (var order in small)
        {
            if (!Found(large, order))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="sorted"/> holds <paramref name="order"/>: an operation of an ordered set, a step down each halving
    /// (<see cref="Work.Down"/>) - or, in a count that takes each operation of such a set as one step, one step for the whole
    /// search (<see cref="Work.Operation"/>), as a <c>Ranked</c> set's is: the halves deepen with the orders the set holds.
    /// </summary>
    private static bool Found(int[] sorted, int order)
    {
        Work.Operation();
        var (low, high) = (0, sorted.Length - 1);

        while (low <= high)
        {
            Work.Down();
            var middle = low + ((high - low) >> 1);

            if (sorted[middle] == order)
            {
                return true;
            }

            if (sorted[middle] < order)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return false;
    }

    /// <summary>Two sets of orders in order, each order once: a step an order read.</summary>
    public static int[] Merged(int[] one, int[] other)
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
    /// Several sets of orders in order, each order once: gathered, a step an order. Where the orders are most of those
    /// there are (<paramref name="sources"/> at most four an order), they are counted (<see cref="Counted"/>); where few
    /// among many, sorted by a radix sort and read once more, a step an order, to be kept once.
    /// </summary>
    public static int[] Gathered(IReadOnlyList<int[]> parts, int sources)
    {
        var size = 0;

        foreach (var part in parts)
        {
            size += part.Length;
        }

        var joined = new int[size];
        var at = 0;

        foreach (var part in parts)
        {
            foreach (var order in part)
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
