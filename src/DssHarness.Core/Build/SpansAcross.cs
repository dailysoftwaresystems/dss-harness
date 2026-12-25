namespace DssHarness.Core.Build;

/// <summary>
/// The spans of calls the places CMake set are read across (<see cref="MadeValues.Standing"/>) - from where the call that gave
/// each stands to before its read -, let go of a call at a time, as each call is found to run a text of the tree's own while the
/// values settle (<see cref="MadeValues.Settled"/>): each span across that call answered, and taken away, once. It answers what
/// a priority search tree over (from, to) does, in its bounds: the spans in the order of where each begins, and a tree over them
/// whose every node holds the farthest a span below it still reaches - so the spans that begin at the call or before it are the
/// tree's first leaves, and a node none of whose spans reaches past the call is passed whole. A call is asked of in steps that
/// grow as the logarithm of the spans, none past the first where no span left reaches past it, and each span answered takes as
/// many more: work n log n in the spans and the calls, the one step of the settling that is not linear. That is the owner's
/// choice (2026-12-21): which calls run is found as the values settle, in no order of theirs, so this is interval stabbing with
/// deletion, online, for which no linear method is known. Each call asked of and each span taken away is one operation of an
/// ordered set (<see cref="Work.Operation"/>), each node passed a step down (<see cref="Work.Down"/>), so a row that counts
/// operations holds the rest of the settling linear beside it.
/// </summary>
internal sealed class SpansAcross
{
    /// <summary>What no span reaches: before every call.</summary>
    private const int None = -1;

    /// <summary>
    /// The tree, of twice as many nodes as there are spans: the spans' leaves from the middle on, in the order of where each
    /// begins, each holding where its span ends - <see cref="None"/> once it is taken away -, and each node before them the
    /// farthest its two below it hold.
    /// </summary>
    private readonly int[] _farthest;

    /// <summary>The name each span's place is read as, by its leaf's place among the leaves.</summary>
    private readonly string[] _keys;

    /// <summary>
    /// Of each call, by its place plus one, how many spans begin at it or before it: the leaves a call is asked of. Counted by
    /// where each span begins, this is where whether a span is begun by a call is decided here, as <see cref="CallSpan.Begun"/>
    /// says it.
    /// </summary>
    private readonly int[] _upTo;

    /// <summary>How many spans there are.</summary>
    private readonly int _count;

    /// <summary>The spans of <paramref name="spans"/>, in order of where each begins, sorted by counting, as no span begins past the calls.</summary>
    /// <param name="spans">Each place's read, as its name, and the calls it stands across: one that ends where it begins holds none.</param>
    /// <param name="calls">How many calls there are: none begins past them.</param>
    public SpansAcross(IReadOnlyList<(string Key, CallSpan Calls)> spans, int calls)
    {
        ArgumentNullException.ThrowIfNull(spans);

        _count = spans.Count;
        _keys = new string[_count];
        _farthest = new int[2 * _count];
        _upTo = new int[calls + 2];

        foreach (var (_, span) in Work.Each(spans))
        {
            _upTo[span.From + 1]++;
        }

        for (var call = 1; call < _upTo.Length; call++)
        {
            Work.Step();
            _upTo[call] += _upTo[call - 1];
        }

        // Each span's leaf, after those that begin before it: where its beginning's run starts, then each in turn.
        var next = (int[])_upTo.Clone();

        foreach (var (key, span) in Work.Each(spans))
        {
            var leaf = next[span.From]++;

            _keys[leaf] = key;
            _farthest[_count + leaf] = span.At;
        }

        for (var node = _count - 1; node > 0; node--)
        {
            Work.Step();
            _farthest[node] = Math.Max(_farthest[2 * node], _farthest[2 * node + 1]);
        }
    }

    /// <summary>
    /// Takes away each span left that holds <paramref name="call"/> (<see cref="CallSpan.Holds"/>: one that begins at it or before
    /// it, and ends past it) and hands its name to <paramref name="found"/>: each span once, whichever call finds it. The spans that
    /// begin at it or before it are the first leaves, counted by where each begins (<see cref="_upTo"/>: where whether a span is
    /// begun is decided), and a node is passed where no span below it reaches past the call (<see cref="CallSpan.ReachesPast"/>),
    /// so each leaf come to is of one that holds it.
    /// </summary>
    /// <param name="call">The call, by its place among those met.</param>
    /// <param name="found">Told each span's name as it is taken away.</param>
    public void Across(int call, Action<string> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        Work.Operation();

        var upTo = _upTo[call + 1];

        Work.Down();

        if (upTo == 0 || !CallSpan.ReachesPast(_farthest[1], call))
        {
            return;
        }

        // The nodes that hold the first leaves, up to the last span that begins at the call, each whole: those of each level met
        // as the two ends of that run climb.
        var open = new Stack<int>();

        for (var (low, high) = (_count, _count + upTo); low < high; (low, high) = (low >> 1, high >> 1))
        {
            Work.Down();

            if ((low & 1) == 1)
            {
                open.Push(low++);
            }

            if ((high & 1) == 1)
            {
                open.Push(--high);
            }
        }

        while (open.TryPop(out var node))
        {
            Work.Down();

            if (!CallSpan.ReachesPast(_farthest[node], call))
            {
                continue;
            }

            if (node < _count)
            {
                open.Push(2 * node);
                open.Push(2 * node + 1);
                continue;
            }

            TakeAway(node);
            found(_keys[node - _count]);
        }
    }

    /// <summary>Takes the span of the leaf at <paramref name="leaf"/> away: none reaches from it, and each node above holds what is left below it.</summary>
    private void TakeAway(int leaf)
    {
        Work.Operation();

        _farthest[leaf] = None;

        for (var node = leaf >> 1; node > 0; node >>= 1)
        {
            Work.Down();
            _farthest[node] = Math.Max(_farthest[2 * node], _farthest[2 * node + 1]);
        }
    }
}

/// <summary>
/// The calls a read of a place stands across: from where the call that gave its value stands to before the read - the one
/// statement of whether a text a call runs runs between the two (<see cref="Holds"/>), for the calls of the commands the tree
/// defines, let go of before the values settle; for those that include a file, as each is found, the same rule is asked of
/// the spans counted by where each begins and passed where none reaches past the call (<see cref="SpansAcross"/>).
/// </summary>
/// <param name="From">Where the call that gave the value stands among the calls met.</param>
/// <param name="At">How many of those were met where it is read: the read stands before the call there.</param>
internal readonly record struct CallSpan(int From, int At)
{
    /// <summary>The last call met before the read; none where none was.</summary>
    public int? Last => At > 0 ? At - 1 : null;

    /// <summary>Whether a text <paramref name="call"/> runs runs between the value given and its read: it begins by the call, and reaches past it.</summary>
    /// <param name="call">The call, by its place among those met.</param>
    public bool Holds(int call) => Begun(call) && ReachesPast(At, call);

    /// <summary>Whether the span begins at <paramref name="call"/> or before it: the value given at that call can be taken away by what it runs.</summary>
    /// <param name="call">The call, by its place among those met.</param>
    public bool Begun(int call) => From <= call;

    /// <summary>Whether a span that ends at <paramref name="at"/> reaches past <paramref name="call"/>: its read stands after that call.</summary>
    /// <param name="at">Where the span ends.</param>
    /// <param name="call">The call, by its place among those met.</param>
    public static bool ReachesPast(int at, int call) => at > call;
}
