using DssHarness.Core.Walks;

namespace DssHarness.Core.Testing.Shards;

/// <summary>A set of a build's programs, by their orders: those of another, which it shares, and some beside them.</summary>
/// <param name="id">Its id among its walk's sets.</param>
/// <param name="shared">The set it holds all of, which shares none itself; null where it shares none.</param>
/// <param name="own">The programs it holds beside those, each once.</param>
internal sealed class ProgramSet(int id, ProgramSet? shared, int[] own)
{
    private HashSet<int>? _held;

    /// <summary>Its id.</summary>
    public int Id { get; } = id;

    /// <summary>The set it holds all of; null where it shares none.</summary>
    public ProgramSet? Shared { get; } = shared;

    /// <summary>The programs it holds beside those of <see cref="Shared"/>.</summary>
    public int[] Own { get; } = own;

    /// <summary>How many programs it holds.</summary>
    public int Count { get; } = (shared?.Own.Length ?? 0) + own.Length;

    /// <summary>Each program it holds, once.</summary>
    public IEnumerable<int> Orders => Shared is null ? Own : Shared.Own.Concat(Own);

    /// <summary>Whether it holds none.</summary>
    public bool IsNone => Id == ProgramSets.NoneId;

    /// <summary>Whether it holds the program <paramref name="order"/>; its lookup is made once, a step a program of its own.</summary>
    /// <param name="order">A program's order.</param>
    public bool Holds(int order) => Shared?.Holds(order) == true || (_held ??= [.. Work.Each(Own)]).Contains(order);
}

/// <summary>
/// The sets of a build's programs one walk tells them by (<see cref="ProgramWays"/>): what two hold together or between them is
/// told once for the two, by the smaller's programs. So the files of one library share one set, however many they are, and those
/// each compiled into one program more hold that one, with the program beside it.
/// </summary>
internal sealed class ProgramSets
{
    /// <summary>The id of <see cref="None"/>.</summary>
    internal const int NoneId = 1;

    private readonly Dictionary<string, ProgramSet> _known = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ProgramSet> _alone = [];
    private readonly Dictionary<(int One, int Other), ProgramSet> _joined = [];
    private readonly Dictionary<(int One, int Other), ProgramSet> _common = [];
    private readonly Dictionary<(int Set, int Other), ProgramSet> _without = [];
    private int _count = NoneId + 1;

    /// <summary>Every program, whichever the build has.</summary>
    public ProgramSet All { get; } = new(0, null, []);

    /// <summary>No program.</summary>
    public ProgramSet None { get; } = new(NoneId, null, []);

    /// <summary>The program <paramref name="order"/> alone.</summary>
    /// <param name="order">A program's order.</param>
    public ProgramSet Alone(int order) => _alone.TryGetValue(order, out var known) ? known : _alone[order] = new ProgramSet(_count++, null, [order]);

    /// <summary>The programs <paramref name="orders"/>: a step for each.</summary>
    /// <param name="orders">Their orders, each once or more.</param>
    public ProgramSet Of(IEnumerable<int> orders) => With(null, orders);

    /// <summary>The programs of any of <paramref name="sets"/>, none of them <see cref="All"/>: the largest's, and beside them those of the others.</summary>
    /// <param name="sets">The sets.</param>
    public ProgramSet Joined(IEnumerable<ProgramSet> sets)
    {
        List<ProgramSet> distinct = [.. sets.Where(set => !set.IsNone).DistinctBy(set => set.Id).OrderByDescending(set => set.Count).ThenBy(set => set.Id)];

        if (distinct.Count < 2)
        {
            return distinct.Count == 0 ? None : distinct[0];
        }

        var joined = distinct[0];
        var left = distinct.Skip(1).Sum(set => (long)set.Count);
        var at = 1;

        // One larger than all that come after it is joined once for every time the two meet, so only small ones are read again.
        for (; at < distinct.Count - 1 && distinct[at].Count > (left -= distinct[at].Count); at++)
        {
            joined = Both(joined, distinct[at], more => Of([.. joined.Orders, .. more]));
        }

        return at == distinct.Count - 1 ? Both(joined, distinct[at], With) : With([.. distinct.Skip(at).SelectMany(set => Beside(joined, set))]);

        ProgramSet With(IReadOnlyList<int> beside)
            => beside.Count == 0 ? joined : this.With(joined.Shared ?? joined, joined.Shared is null ? beside : joined.Own.Concat(beside));

        ProgramSet Both(ProgramSet one, ProgramSet other, Func<IReadOnlyList<int>, ProgramSet> make)
        {
            if (!_joined.TryGetValue((one.Id, other.Id), out var both))
            {
                IReadOnlyList<int> more = [.. Beside(one, other)];

                _joined[(one.Id, other.Id)] = both = more.Count == 0 ? one : make(more);
            }

            return both;
        }

        static IEnumerable<int> Beside(ProgramSet of, ProgramSet other)
            => Work.Each(other.Shared is { } shared && ReferenceEquals(shared, of.Shared ?? of) ? other.Own : other.Orders).Where(order => !of.Holds(order));
    }

    /// <summary>The programs both <paramref name="one"/> and <paramref name="other"/> hold, told once for the two: the one itself where the other holds all of it.</summary>
    /// <param name="one">A set.</param>
    /// <param name="other">Another.</param>
    public ProgramSet Common(ProgramSet one, ProgramSet other)
    {
        if (ReferenceEquals(one, other) || ReferenceEquals(other, All))
        {
            return one;
        }

        if (ReferenceEquals(one, All))
        {
            return other;
        }

        if (one.IsNone || other.IsNone)
        {
            return None;
        }

        var key = one.Id < other.Id ? (one.Id, other.Id) : (other.Id, one.Id);

        if (_common.TryGetValue(key, out var known))
        {
            return known;
        }

        ProgramSet common;

        if (one.Shared is null && other.Shared is null)
        {
            var (small, large) = one.Count <= other.Count ? (one, other) : (other, one);
            IReadOnlyList<int> held = [.. Work.Each(small.Own).Where(large.Holds)];

            common = held.Count == small.Count ? small : Of(held);
        }
        else
        {
            // What the sets they share hold together is told once for those; what each holds beside is looked up in the other.
            var shared = Common(one.Shared ?? one, other.Shared ?? other);

            common = With(shared.IsNone ? null : shared, [.. Held(one, other), .. Held(other, one)]);
        }

        return _common[key] = common.Count == one.Count ? one : common.Count == other.Count ? other : common;

        static IEnumerable<int> Held(ProgramSet of, ProgramSet other) => of.Shared is null ? [] : Work.Each(of.Own).Where(other.Holds);
    }

    /// <summary>The programs of <paramref name="set"/>, which is not <see cref="All"/>, but for those of <paramref name="other"/>: a step for each of the set.</summary>
    /// <param name="set">A set.</param>
    /// <param name="other">Another.</param>
    public ProgramSet Without(ProgramSet set, ProgramSet other)
    {
        if (!_without.TryGetValue((set.Id, other.Id), out var left))
        {
            _without[(set.Id, other.Id)] = left = Of([.. Work.Each(set.Orders).Where(order => !other.Holds(order))]);
        }

        return left.Count == set.Count ? set : left;
    }

    /// <summary>The programs of <paramref name="shared"/>, which shares none itself, and <paramref name="orders"/> beside them; one object for the same two.</summary>
    private ProgramSet With(ProgramSet? shared, IEnumerable<int> orders)
    {
        int[] own = [.. Work.Each(orders).Distinct().Order()];

        if (own.Length == 0)
        {
            return shared ?? None;
        }

        if (shared is null && own.Length == 1)
        {
            return Alone(own[0]);
        }

        var key = $"{shared?.Id}:{string.Join(',', own)}";

        return _known.TryGetValue(key, out var known) ? known : _known[key] = new ProgramSet(_count++, shared, own);
    }
}
