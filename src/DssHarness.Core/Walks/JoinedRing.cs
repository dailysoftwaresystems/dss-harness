namespace DssHarness.Core.Walks;

/// <summary>
/// What keys that all ask for one another may be (<see cref="AskedOnce{TKey, TAnswer}"/>), each one of a <see cref="Joined{TSelf, TAsked}"/>:
/// each key begins as an open one, which the readings of the others hold as it is, and once every key is read the whole is closed as
/// the graph it is, so what one of them may be reaches each that asks for it, whichever was asked first.
/// </summary>
/// <remarks>
/// <para>
/// What is asked of an open one - a member of it, an item of it - is a link: one for each thing asked of each, however often. As the
/// ring closes, a link takes in what each of those its one may be any of answers, as that becomes known. What no reading asked of
/// one comes about as the ring closes too - where a key that holds an item is asked a member - and is asked only of one that holds
/// something to ask: so the questions asked one after another go no deeper than what the values hold, and what nothing is known of
/// (<paramref name="otherwise"/>) answers alone where a value is nothing more. The first that asks goes through what lies below, each
/// once; the second has a link made that asks for it and for each after it, and that is asked in its turn as any other is. A link
/// asked again what it answers already, where such an answer answers it with itself (<see cref="Joined{TSelf, TAsked}.AnswersItself"/>), is
/// the answer as it stands; and one asked what its answers answer as what they are the answers of does
/// (<see cref="Joined{TSelf, TAsked}.AnswersAsBefore"/>) is passed over for that.
/// </para>
/// <para>
/// What a value that may hold itself answers (<see cref="Joined{TSelf, TAsked}.MayHoldItself"/>) - a list whose items are the list - may
/// be asked the same without end. So a link that no reading asked for, of another link, has no more links made of it once it, or the one
/// it was asked of, took such an answer (<see cref="Open.ComesRound"/>): there each that asks goes through what lies below by itself.
/// Every other such link answers from what a value from outside the ring holds one step further down, so the closing ends.
/// </para>
/// <para>
/// The work is linear in the keys, for as many questions one after another as what they may be answers, however many reads those are asked
/// in. It grows with how deep that goes, and, for each that asks a link that comes round, with the links and the values below it. Two
/// shapes of one ring are exceptions to the linear rule the owner named (2026-12-22): whole outputs of uses nested three deep, whose
/// work grows as the square of the uses, and a schema nested as deep as the ring has uses, whose work grows faster than their
/// square, toward their cube.
/// </para>
/// <para>
/// What each may be is the least that holds: what nothing from outside the ring reaches may be nothing, and a key, or what a read of
/// one found (<see cref="Otherwise"/>), that may be nothing is <paramref name="otherwise"/> where one is given - each told at once, so
/// none of it depends on the order. Those that may be all of one another close as one, so none is among what it may be any of.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">What each key may be.</typeparam>
/// <typeparam name="TAsked">What may be asked of one.</typeparam>
/// <param name="make">Makes one the ring it is given is to say, open in it from the moment it is made (<see cref="Opening"/>).</param>
/// <param name="otherwise">What a key that may be nothing is, or null where it holds nothing then.</param>
internal sealed class JoinedRing<TSelf, TAsked>(Func<JoinedRing<TSelf, TAsked>, TSelf> make, TSelf? otherwise) : IAskedRing<TSelf?>
    where TSelf : Joined<TSelf, TAsked>
    where TAsked : struct, IEquatable<TAsked>
{
    /// <summary>Every one made while the ring is open, in the order they were made.</summary>
    private readonly List<Open> _open = [];

    /// <summary>The keys, in the order they began.</summary>
    private readonly List<Open> _keys = [];

    /// <summary>What each that was closed before answered, by what was asked of it: of one that may be any of several, a link.</summary>
    private readonly Dictionary<(TSelf Node, TAsked Asked), TSelf?> _answered = [];

    /// <summary>What is left to tell, in the order it was found.</summary>
    private readonly Queue<Action> _left = new();

    /// <summary>Whether every key was read, so that what each may be is told on as it is found.</summary>
    private bool _closing;

    /// <summary>Takes <paramref name="node"/>, made of <paramref name="parts"/>, into the ring any of them is open in, and answers whether one is.</summary>
    /// <param name="node">The one made.</param>
    /// <param name="parts">What it is made of.</param>
    /// <param name="own">Whether it is said as it is, its parts its answers; else it may be any of them.</param>
    /// <exception cref="InvalidOperationException">Its parts are open in two rings: a key was asked for that its reading did not ask for the first time.</exception>
    public static bool Enter(TSelf node, IReadOnlyList<TSelf> parts, bool own)
    {
        JoinedRing<TSelf, TAsked>? ring = null;

        foreach (var part in parts)
        {
            if (part.Opened is { } open)
            {
                ring = ring is null || ReferenceEquals(ring, open.Ring) ? open.Ring : throw TwoRings();
            }
        }

        if (ring is null)
        {
            return false;
        }

        var made = ring.Add(node, own);

        foreach (var part in Work.Each(parts))
        {
            if (made.Met.Add(part))
            {
                made.Sources.Add(part);
            }
        }

        if (ring._closing)
        {
            ring.Tie(made);
        }

        return true;
    }

    /// <summary>What a read of a key found, <paramref name="node"/>; once the ring closes, what stands for nothing where it may be nothing.</summary>
    /// <param name="node">One that is open.</param>
    public TSelf Otherwise(TSelf node)
    {
        if (node.Opened!.Otherwise)
        {
            return node;
        }

        var found = Made();
        found.Otherwise = true;
        Take(found, node);

        return found.Node;
    }

    /// <summary>What <paramref name="node"/>, open, answers to <paramref name="asked"/>: one link, however often it is asked.</summary>
    /// <param name="node">The one asked.</param>
    /// <param name="asked">What is asked.</param>
    public TSelf Link(TSelf node, TAsked asked)
    {
        var open = node.Opened!;

        if (open.Asked.TryGetValue(asked, out var known))
        {
            return known;
        }

        var link = MadeLink(node, asked);
        open.Asked[asked] = link.Node;

        if (_closing)
        {
            Follow(open, link);
        }

        return link.Node;
    }

    /// <inheritdoc/>
    public TSelf? Begin()
    {
        var key = Made();
        key.Otherwise = true;
        _keys.Add(key);

        return key.Node;
    }

    /// <inheritdoc/>
    public IReadOnlyList<TSelf?> Close(IReadOnlyList<TSelf?> read)
    {
        for (var at = 0; at < _keys.Count; at++)
        {
            if (read[at] is { } found)
            {
                Take(_keys[at], found);
            }
        }

        _closing = true;
        var begun = _open.ToList();

        foreach (var open in begun)
        {
            Tie(open);
        }

        foreach (var open in begun)
        {
            foreach (var link in open.Asked.Values.ToList())
            {
                Follow(open, link.Opened!);
            }
        }

        Tell();

        if (otherwise is not null)
        {
            // Each that holds nothing yet, found before any is told.
            foreach (var open in _open.Where(open => open.Otherwise && !open.Holds).ToList())
            {
                Take(open, otherwise);
            }

            Tell();
        }

        Settle();

        return [.. _keys.Select(key => key.Node.HoldsNothing ? null : key.Closed)];
    }

    /// <summary>The refusal of one made of what two rings hold open.</summary>
    private static InvalidOperationException TwoRings() => new("a reading asked for a key its first reading did not, and another set of keys that ask for one another holds it open");

    /// <summary>Has <paramref name="node"/>, one this ring is to say, open here as it is made (<see cref="Joined{TSelf, TAsked}"/>).</summary>
    /// <param name="node">The one being made.</param>
    internal Open Opening(TSelf node) => Add(node, own: false);

    /// <summary>One this ring is to say, made open here.</summary>
    private Open Made() => make(this).Opened!;

    /// <summary>The link that answers <paramref name="asked"/> of <paramref name="of"/>, made open here.</summary>
    private Open MadeLink(TSelf of, TAsked asked)
    {
        var link = Made();
        link.AnswersTo = asked;
        link.Of = of;
        link.IsFirst = !_closing || of.Opened is not { IsLink: true };

        // What goes no step down into a value may be asked without end.
        link.ComesRound = !link.IsFirst && link.Node.AnswersItself(asked);

        return link;
    }

    /// <summary>Has <paramref name="node"/> open here.</summary>
    private Open Add(TSelf node, bool own)
    {
        var open = new Open(this, node, own);
        node.Opened = open;
        _open.Add(open);

        return open;
    }

    /// <summary>Tells what is left to tell, and what that finds, until nothing is.</summary>
    private void Tell()
    {
        while (_left.TryDequeue(out var next))
        {
            // One step for each thing told.
            Work.Step();
            next();
        }
    }

    /// <summary>Takes in that <paramref name="into"/> may be <paramref name="found"/>, once, telling what is asked of it and what goes through it.</summary>
    private void Take(Open into, TSelf found)
    {
        Work.Step();

        if (found.Opened is { } other && !ReferenceEquals(other.Ring, this))
        {
            throw TwoRings();
        }

        if (!into.Met.Add(found))
        {
            return;
        }

        into.Sources.Add(found);

        if (!_closing)
        {
            return;
        }

        Tie(into, found);

        foreach (var (asked, link) in into.Asked)
        {
            if (Short(into, asked) is null)
            {
                _left.Enqueue(() => Through(found, link.Opened!));
            }
        }

        foreach (var asker in into.Askers)
        {
            _left.Enqueue(() => Through(found, asker));
        }
    }

    /// <summary>Has <paramref name="open"/> told what each it is made of holds, now and once it does.</summary>
    private void Tie(Open open)
    {
        if (open.Own && open.Node.Stands)
        {
            Gain(open, more: true);
        }

        foreach (var source in Work.Each(open.Sources))
        {
            Tie(open, source);
        }
    }

    /// <summary>
    /// Has <paramref name="into"/> told what <paramref name="source"/>, one it is made of, holds, now and once it does; and that it
    /// comes round, where a link that answers the same does.
    /// </summary>
    private void Tie(Open into, TSelf source)
    {
        if (source.Opened is not { } of)
        {
            Gain(into, more: !ReferenceEquals(source, otherwise));
            return;
        }

        of.Takers.Add(into);

        if (of.ComesRound && AnswerAlike(of, into))
        {
            Round(into);
        }

        if (of.Holds)
        {
            _left.Enqueue(() => Gain(into, of.HoldsMore));
        }
    }

    /// <summary>
    /// Has it known that <paramref name="open"/> holds something, and <paramref name="more"/> than what stands for nothing, telling
    /// each made of it and each that waits to ask it. One said as it is holds more wherever it holds something.
    /// </summary>
    private void Gain(Open open, bool more)
    {
        more |= open.Own;

        if (more ? open.HoldsMore : open.Holds)
        {
            return;
        }

        open.Holds = true;
        open.HoldsMore = more;

        foreach (var taker in open.Takers)
        {
            _left.Enqueue(() => Gain(taker, more));
        }

        foreach (var asker in open.Waiting)
        {
            _left.Enqueue(more ? () => Ask(open, asker) : () => Through(otherwise!, asker));
        }

        if (more)
        {
            open.Waiting.Clear();
        }
    }

    /// <summary>Whether both are links that answer the same.</summary>
    private static bool AnswerAlike(Open one, Open other) => one.AnswersTo is { } asked && other.AnswersTo is { } same && asked.Equals(same);

    /// <summary>
    /// Has it known at once, before anything more is told, that <paramref name="link"/> comes round (<see cref="Open.ComesRound"/>), and
    /// so each link that answers the same and is made of it, and each asked of one no reading asked for.
    /// </summary>
    private static void Round(Open link)
    {
        var left = new Stack<Open>([link]);

        while (left.TryPop(out var next))
        {
            if (next.ComesRound)
            {
                continue;
            }

            Work.Step();
            next.ComesRound = true;

            foreach (var taker in next.Takers.Where(taker => AnswerAlike(next, taker)))
            {
                left.Push(taker);
            }

            if (!next.IsFirst)
            {
                foreach (var asked in next.Asked.Values)
                {
                    left.Push(asked.Opened!);
                }
            }
        }
    }

    /// <summary>
    /// What answers <paramref name="asked"/> for <paramref name="open"/> without those it is made of being asked: of a link, itself
    /// where its answers answer it with themselves, and what it was asked of where they answer it as that does; null of any other.
    /// </summary>
    private static (TSelf Node, bool Asked)? Short(Open open, TAsked asked)
        => open.AnswersTo is not { } before ? null
            : before.Equals(asked) && open.Node.AnswersItself(asked) ? (open.Node, false)
            : open.Node.AnswersAsBefore(before, asked) ? (open.Of!, true)
            : null;

    /// <summary>Has <paramref name="link"/> take in what <paramref name="found"/>, the short way to it (<see cref="Short"/>), gives.</summary>
    private void TakeShort((TSelf Node, bool Asked) found, Open link)
    {
        if (found.Asked)
        {
            _left.Enqueue(() => Through(found.Node, link));
        }
        else
        {
            Take(link, found.Node);
        }
    }

    /// <summary>Has <paramref name="link"/> take in what <paramref name="open"/> answers to what it asks, of each it may be.</summary>
    private void Follow(Open open, Open link)
    {
        if (Short(open, link.AnswersTo!.Value) is { } found)
        {
            TakeShort(found, link);
            return;
        }

        foreach (var source in open.Sources)
        {
            _left.Enqueue(() => Through(source, link));
        }
    }

    /// <summary>Has <paramref name="link"/> take in what <paramref name="found"/> answers to what it asks: of one still open, what those it is made of do (<see cref="Pass"/>).</summary>
    private void Through(TSelf found, Open link)
    {
        if (found.IsOpen)
        {
            Pass(found.Opened!, link);
        }
        else if (Answered(found, link.AnswersTo!.Value) is { } answer)
        {
            if (found.MayHoldItself)
            {
                Round(link);
            }

            Take(link, answer);
        }
    }

    /// <summary>
    /// What <paramref name="value"/>, not open, answers to <paramref name="asked"/>, found once; null where nothing. One closed
    /// before that may be any of several is answered by a link here, of each of them: so nothing is made that may be any of
    /// several but what was asked, and what holds itself below is gone through once.
    /// </summary>
    private TSelf? Answered(TSelf value, TAsked asked)
    {
        if (_answered.TryGetValue((value, asked), out var answer) || value.TryAnswered(asked, out answer))
        {
            return answer;
        }

        if (value.Among.Count == 0)
        {
            return _answered[(value, asked)] = value.Ask(asked);
        }

        var link = MadeLink(value, asked);
        _answered[(value, asked)] = link.Node;

        foreach (var each in value.Among)
        {
            _left.Enqueue(() => Through(each, link));
        }

        return link.Node;
    }

    /// <summary>
    /// Has <paramref name="link"/> take in what <paramref name="through"/>, one still open, answers to what it asks, once: the short way
    /// where there is one (<see cref="Short"/>), else by asking it (<see cref="Ask"/>) once it holds something to ask; what stands for
    /// nothing, where it is nothing more, answers alone.
    /// </summary>
    private void Pass(Open through, Open link)
    {
        if (!link.Passed.Add(through))
        {
            return;
        }

        if (Short(through, link.AnswersTo!.Value) is { } found)
        {
            TakeShort(found, link);
        }
        else if (through.HoldsMore)
        {
            _left.Enqueue(() => Ask(through, link));
        }
        else
        {
            through.Waiting.Add(link);

            if (through.Holds)
            {
                _left.Enqueue(() => Through(otherwise!, link));
            }
        }
    }

    /// <summary>
    /// Has <paramref name="link"/> ask <paramref name="through"/>: by the one link every asker shares, where a reading or another asked it
    /// before; where it is the first that asks, or that one comes round (<see cref="Open.ComesRound"/>), of each that one is made of, now and as
    /// it takes more in.
    /// </summary>
    private void Ask(Open through, Open link)
    {
        var asked = link.AnswersTo!.Value;

        if (through.Asked.TryGetValue(asked, out var known))
        {
            Take(link, known);
        }
        else if ((through.ComesRound && !through.IsFirst) || through.First.Add(asked))
        {
            through.Askers.Add(link);

            foreach (var source in through.Sources)
            {
                _left.Enqueue(() => Through(source, link));
            }
        }
        else
        {
            Take(link, Link(through.Node, asked));
        }
    }

    /// <summary>Closes every one: those that may be all of one another as one, after all they may be besides; each that holds nothing as such.</summary>
    private void Settle()
    {
        var joined = _open.Where(open => !open.Own && open.Holds).Select(open => open.Node).ToList();
        var sets = Components.Of<TSelf>(joined, node => node.Opened!.Sources.Where(source => source.IsOpen && source.Opened!.Holds), ReferenceEqualityComparer.Instance).ToList();

        foreach (var set in sets)
        {
            var met = new HashSet<TSelf>(set, ReferenceEqualityComparer.Instance);
            var among = new List<TSelf>();

            // Each from outside the set, once: what is of it is met already.
            foreach (var source in set.SelectMany(node => Work.Each(node.Opened!.Sources)))
            {
                if (source.Opened is not { Holds: false } && met.Add(source)
                    && (source.Opened?.Closed ?? source) is var closed
                    && (ReferenceEquals(closed, source) || met.Add(closed)))
                {
                    among.Add(closed);
                }
            }

            set[0].Close(among);

            // One that may be one alone stands as that, as one met alone does.
            foreach (var node in set)
            {
                node.Opened!.Closed = among is [var alone] ? alone : set[0];
            }

            foreach (var other in set.Skip(1))
            {
                other.Close([set[0]]);
            }
        }

        foreach (var open in _open.Where(open => !open.Holds))
        {
            open.Node.CloseEmpty();
        }

        foreach (var open in _open)
        {
            foreach (var (asked, link) in open.Asked)
            {
                open.Node.Keep(asked, link.HoldsNothing ? null : link.Opened!.Closed);
            }
        }

        foreach (var ((node, asked), answer) in _answered)
        {
            if (node.Among.Count > 0)
            {
                node.Keep(asked, answer is { HoldsNothing: false } ? answer.Opened?.Closed ?? answer : null);
            }
        }

        foreach (var open in _open)
        {
            open.Node.Opened = null;
        }
    }

    /// <summary>What a ring knows of one while it is open.</summary>
    /// <param name="ring">The ring.</param>
    /// <param name="node">The one.</param>
    /// <param name="own">Whether it is said as it is.</param>
    internal sealed class Open(JoinedRing<TSelf, TAsked> ring, TSelf node, bool own)
    {
        /// <summary>The ring.</summary>
        public JoinedRing<TSelf, TAsked> Ring { get; } = ring;

        /// <summary>The one.</summary>
        public TSelf Node { get; } = node;

        /// <summary>What it closed as: the one it may be alone, or that of those that may be all of one another with it; itself, until then.</summary>
        public TSelf Closed { get; set; } = node;

        /// <summary>Whether it is said as it is, its sources its answers.</summary>
        public bool Own { get; } = own;

        /// <summary>What was asked of another, which it is the answer to; null where it is no such answer.</summary>
        public TAsked? AnswersTo { get; set; }

        /// <summary>Whose answer it is; null where it is none.</summary>
        public TSelf? Of { get; set; }

        /// <summary>Whether it is what another answers to something asked of it.</summary>
        public bool IsLink => AnswersTo is not null;

        /// <summary>Whether it stands for what is given where it may be nothing (<see cref="JoinedRing{TSelf, TAsked}.Otherwise"/>).</summary>
        public bool Otherwise { get; set; }

        /// <summary>What it may be any of, as far as is known; of one said as it is, its answers.</summary>
        public List<TSelf> Sources { get; } = [];

        /// <summary>Each taken in, so each is once.</summary>
        public HashSet<TSelf> Met { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>What was asked of it, each with its link.</summary>
        public Dictionary<TAsked, TSelf> Asked { get; } = [];

        /// <summary>Each made of it, told as it comes to hold something.</summary>
        public List<Open> Takers { get; } = [];

        /// <summary>Whether something it may be is known; of one said as it is that does not stand by itself, whether one of its answers holds something.</summary>
        public bool Holds { get; set; }

        /// <summary>Whether what it holds is more than what stands for nothing: what may be asked it has an answer of its own to find.</summary>
        public bool HoldsMore { get; set; }

        /// <summary>The links that ask it and wait until it holds something to ask.</summary>
        public List<Open> Waiting { get; } = [];

        /// <summary>The links that ask what it is made of by themselves: each is told what it takes in.</summary>
        public List<Open> Askers { get; } = [];

        /// <summary>What a first asked it, that no reading asks of it; made where one does.</summary>
        public HashSet<TAsked> First => field ??= [];

        /// <summary>Whether it is a link of one that is none, or one a reading asked for: there are only so many, however long the closing goes on.</summary>
        public bool IsFirst { get; set; }

        /// <summary>
        /// Whether it is a link that took an answer of one that may hold itself (<see cref="Joined{TSelf, TAsked}.MayHoldItself"/>), or that goes no
        /// step down into a value: so what is asked of it may be asked without end.
        /// </summary>
        public bool ComesRound { get; set; }

        /// <summary>Those still open it asked (<see cref="Pass"/>), each once; made where it asks one.</summary>
        public HashSet<Open> Passed => field ??= new(ReferenceEqualityComparer.Instance);
    }
}
