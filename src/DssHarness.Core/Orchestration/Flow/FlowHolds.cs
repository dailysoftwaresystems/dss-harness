namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How a step is held under a cause of its own: what a session's last walk asks for apart (<see cref="FlowHolds{TStep}.HeldBy"/>),
/// so a step it cannot fail now is not gone over as each other fails.
/// </summary>
/// <param name="Kind">The step's class, whose word may hold it besides (<see cref="FlowClassHolds.WordOf"/>).</param>
/// <param name="BehindAStep">Whether its cause is another step, which is to end first.</param>
internal readonly record struct FlowHeldAs(FlowWaitClass Kind, bool BehindAStep);

/// <summary>
/// What holds each step of a run that has not started, kept with who is told: every step is filed under the first cause
/// that holds it - a dependency, a loop's question, a redirect owed, an item being ended, what holds a whole class of steps
/// - and asked again only once that cause turns (<see cref="Release"/>), or the step itself does (<see cref="Track"/>). A
/// step nothing holds is ready (<see cref="Ready"/>): it is filed under what could hold it again of its own - its own
/// dependencies, and the member it goes on with - and what its claims are read of, and the place it is declared in, so it
/// too is asked again only as one of those turns. A step whose cause is asked of each walk itself (an advice still ending, its loop's plan being decided anew)
/// is asked at each walk; a held or ready one costs nothing until a cause turns, so a walk's asking costs what turned and
/// what is asked at each, never every step that waits. It decides nothing: what holds a step is asked of the run's one rule of it, at each asking
/// (<see cref="File"/> is told the answer), so a cause that is never told can only leave a step asked too late, which the
/// tests' holder of the schedule says, and never start one out of its turn.
/// </summary>
/// <typeparam name="TStep">A step of the run.</typeparam>
internal sealed class FlowHolds<TStep>
    where TStep : class
{
    /// <summary>What the last asking of each step that has not started said: its words, and the cause it is filed under.</summary>
    private readonly Dictionary<TStep, Asked> _asked = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps to ask again before the next walk: each new one, and each whose cause or own standing turned.</summary>
    private readonly HashSet<TStep> _due = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps asked at each walk: what holds them is asked of each walk itself, or they are declared in no scope.</summary>
    private readonly HashSet<TStep> _eachWalk = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps nothing held as they were last asked - no cause of their own, nor their class's word; the hold of a plan update may hold them whole - filed under what could hold them again.</summary>
    private readonly HashSet<TStep> _ready = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps held under a cause, by how each is (<see cref="FlowHeldAs"/>): <see cref="HeldBy"/>.</summary>
    private readonly Dictionary<FlowHeldAs, HashSet<TStep>> _heldAs = [];

    /// <summary>The steps filed under each cause that holds them.</summary>
    private readonly Dictionary<object, HashSet<TStep>> _waiting = [];

    /// <summary>
    /// The steps that came to be free of every cause of their own and of their class's word while the hold of a plan update
    /// held them - outside what it covers (<see cref="File"/>) - and were not drawn: freed as the hold lifts
    /// (<see cref="Hold"/>), never asked again for it.
    /// </summary>
    private readonly HashSet<TStep> _heldBack = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many steps marked (<see cref="Mark"/>) are free and inside what the hold covers, or outside it: <see cref="MarkedReady"/> reads both.</summary>
    private int _markedInside;

    /// <summary>How many steps marked are free and outside what the hold covers.</summary>
    private int _markedOutside;

    /// <summary>The steps filed under a cause, by the place - a scope's id - each was declared in.</summary>
    private readonly Dictionary<string, HashSet<TStep>> _in = new(StringComparer.Ordinal);

    /// <summary>The steps of <see cref="_in"/> by their place and the name it holds them under (<see cref="File"/>), where they were filed with one.</summary>
    private readonly Dictionary<(string Place, string Name), HashSet<TStep>> _named = [];

    /// <summary>The steps nothing held any more as they were last asked, since the last draw of them.</summary>
    private readonly HashSet<TStep> _freed = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps whose words an asking changed since what was last said of them was taken.</summary>
    private readonly HashSet<TStep> _turned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps marked to be counted where nothing holds them (<see cref="Mark"/>).</summary>
    private readonly HashSet<TStep> _marked = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps the last walk's asking, and every asking since, filed under a cause.</summary>
    private readonly List<TStep> _filed = [];

    /// <summary>How many steps that have not started are kept.</summary>
    public int Count => _asked.Count;

    /// <summary>
    /// How many steps marked (<see cref="Mark"/>) nothing held as they were last asked - no cause of their own, nor their
    /// class's word (<see cref="File"/>) - and that the hold of a plan update does not hold (<see cref="Holding"/>): what may
    /// start of them - kept as each is marked, asked and let go, and as the hold turns, so it is one look.
    /// </summary>
    public int MarkedReady => _markedInside + (Holding ? 0 : _markedOutside);

    /// <summary>
    /// Whether the hold of a plan update stands: it holds every step filed as outside what it covers (<see cref="File"/>),
    /// whole - none of them is asked again as it rises or lifts (<see cref="Hold"/>).
    /// </summary>
    public bool Holding { get; private set; }

    /// <summary>The steps asked at each walk.</summary>
    public IReadOnlyCollection<TStep> EachWalk => _eachWalk;

    /// <summary>The steps nothing held as they were last asked, and that are not asked at each walk: what room alone holds, and - outside what it covers - the hold of a plan update while it stands.</summary>
    public IReadOnlyCollection<TStep> Ready => _ready;

    /// <summary>The steps the last walk's asking, and every asking since, filed under a cause that holds them: each with words that may differ from before.</summary>
    public IReadOnlyList<TStep> Filed => _filed;

    /// <summary>Every step held under a cause, with its words: for what goes through every step that waits - a test's look, a session's last walk.</summary>
    public IEnumerable<(TStep Step, IReadOnlyList<string> Words)> Held => _heldAs.Keys.SelectMany(HeldBy);

    /// <summary>
    /// The steps held under a cause as <paramref name="held"/> says, with their words: asking for them costs those alone, so
    /// what fails the steps nothing frees never goes over those that wait for them.
    /// </summary>
    /// <param name="held">How they are held.</param>
    public IEnumerable<(TStep Step, IReadOnlyList<string> Words)> HeldBy(FlowHeldAs held)
        => Work.Each(_heldAs.GetValueOrDefault(held) ?? []).Where(step => !_due.Contains(step)).Select(step => (step, _asked[step].Words!));

    /// <summary>
    /// Keeps <paramref name="step"/>, which has not started, to be asked again before the next walk - a new one, or one whose
    /// own standing changed - or, where <paramref name="kept"/> is false, lets it go: it started, ended, or the run took it back.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="kept">Whether it is a step that has not started.</param>
    public void Track(TStep step, bool kept)
    {
        Work.Step();

        if (!kept)
        {
            if (_asked.Remove(step, out var was))
            {
                if (_marked.Remove(step))
                {
                    Counted(was, -1);
                }

                Unfile(step, was);
                _ = _due.Remove(step);
                _ = _freed.Remove(step);
                _ = _heldBack.Remove(step);
                _ = _turned.Remove(step);
            }

            return;
        }

        if (!_asked.ContainsKey(step))
        {
            _asked[step] = new Asked(null, null, null);
        }

        _ = _due.Add(step);
    }

    /// <summary>
    /// Marks <paramref name="step"/>, one kept, to be counted where nothing holds it (<see cref="MarkedReady"/>), or no more:
    /// told as what marks it may have turned.
    /// </summary>
    /// <param name="step">A step kept.</param>
    /// <param name="marked">Whether it is to be counted.</param>
    public void Mark(TStep step, bool marked)
    {
        Work.Step();

        if (!_asked.TryGetValue(step, out var asked))
        {
            return;
        }

        if (marked ? _marked.Add(step) : _marked.Remove(step))
        {
            Counted(asked, marked ? 1 : -1);
        }
    }

    /// <summary>Counts a marked step as its asking <paramref name="asked"/> found it, <paramref name="by"/> one more or less: where it was free, inside or outside what the hold covers.</summary>
    private void Counted(Asked asked, int by)
    {
        if (!asked.Free)
        {
            return;
        }

        if (asked.Outside)
        {
            _markedOutside += by;
        }
        else
        {
            _markedInside += by;
        }
    }

    /// <summary>
    /// Has the hold of a plan update stand, where <paramref name="holding"/>, or lift: the steps filed as outside what it
    /// covers are held or let go whole, none asked again. As it lifts, the steps it held back from being drawn are freed
    /// (<see cref="TakeFreed"/>) and handed back, each once; nothing where the hold stands already as asked.
    /// </summary>
    /// <param name="holding">Whether the hold stands.</param>
    public List<TStep> Hold(bool holding)
    {
        Work.Step();

        if (holding == Holding)
        {
            return [];
        }

        Holding = holding;

        if (holding)
        {
            return [];
        }

        var lifted = Taken(_heldBack);
        _freed.UnionWith(lifted);
        return lifted;
    }

    /// <summary>
    /// Keeps <paramref name="step"/>, which a write drew or was to draw and which the hold stands over now, to be freed as
    /// the hold lifts (<see cref="Hold"/>); nothing for any other step.
    /// </summary>
    /// <param name="step">A step kept.</param>
    public void HoldBack(TStep step)
    {
        Work.Step();

        if (_asked.TryGetValue(step, out var asked) && asked.Free && asked.Outside && Holding)
        {
            _ = _heldBack.Add(step);
        }
    }

    /// <summary>Whether any step is filed under <paramref name="cause"/>, asked again since or not.</summary>
    /// <param name="cause">What holds them.</param>
    public bool IsWaitedFor(object cause) => _waiting.TryGetValue(cause, out var waiting) && waiting.Count > 0;

    /// <summary>Has every step filed under <paramref name="cause"/> asked again before the next walk: the cause turned.</summary>
    /// <param name="cause">What held them.</param>
    public void Release(object cause)
    {
        Work.Step();

        if (_waiting.TryGetValue(cause, out var waiting))
        {
            foreach (var step in Work.Each(waiting))
            {
                _ = _due.Add(step);
            }
        }
    }

    /// <summary>Has every step filed under a cause and declared in <paramref name="place"/> asked again: something every step of it asks turned.</summary>
    /// <param name="place">A scope's id.</param>
    public void Again(string place)
    {
        Work.Step();

        if (_in.TryGetValue(place, out var held))
        {
            foreach (var step in Work.Each(held))
            {
                _ = _due.Add(step);
            }
        }
    }

    /// <summary>
    /// Has the steps filed under a cause, declared in <paramref name="place"/> and held there under one of
    /// <paramref name="names"/> (<see cref="File"/>), asked again: something those steps alone ask turned - a redirect owed
    /// that keeps those names of the place from starting. A step for each name, and one for each step it asks, never for
    /// every step of the place: one asking for each redirect owed costs what that redirect touches, however many other
    /// steps the place holds.
    /// </summary>
    /// <param name="place">A scope's id.</param>
    /// <param name="names">The names, in that scope, of the steps to ask again.</param>
    public void Again(string place, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        foreach (var name in names)
        {
            Work.Step();

            if (_named.TryGetValue((place, name), out var held))
            {
                foreach (var step in Work.Each(held))
                {
                    _ = _due.Add(step);
                }
            }
        }
    }

    /// <summary>
    /// The steps to ask now: each due, then - for a walk's asking, where <paramref name="walk"/> - each asked at each walk;
    /// none is due after. A walk's asking begins the steps <see cref="Filed"/> names anew; an asking between two walks - a
    /// record's, of what turned since the last walk alone - adds to them.
    /// </summary>
    /// <param name="walk">Whether a walk asks, so the steps asked at each walk are asked too.</param>
    public List<TStep> ToAsk(bool walk = true)
    {
        if (walk)
        {
            _filed.Clear();
        }

        var asking = new List<TStep>(_due.Count + (walk ? _eachWalk.Count : 0));

        foreach (var step in Work.Each(_due))
        {
            asking.Add(step);
        }

        foreach (var step in walk ? Work.Each(_eachWalk) : [])
        {
            if (!_due.Contains(step))
            {
                asking.Add(step);
            }
        }

        _due.Clear();
        return asking;
    }

    /// <summary>
    /// Files <paramref name="step"/> as its asking found it: asked at each walk where <paramref name="cause"/> is null -
    /// what holds it is asked of each walk - else under that cause, and each of <paramref name="also"/>, declared in
    /// <paramref name="place"/>: held where <paramref name="words"/> say something, else filed under what could hold it again
    /// or turn what it claims - free where its class's word does not hold it (<paramref name="gated"/>), and ready where the
    /// hold of a plan update does not hold it either (<paramref name="outside"/>, <see cref="Holding"/>). A step so held says
    /// no word of its own: what holds it is said once for every step it holds, so its words do not turn as that does, and it
    /// is no step freed nor counted (<see cref="MarkedReady"/>) until that lets it start - one the hold alone holds is freed
    /// as the hold lifts (<see cref="Hold"/>), never asked again for it.
    /// </summary>
    /// <param name="step">A step kept, just asked.</param>
    /// <param name="words">What holds it, in the words its record says them; empty where nothing does.</param>
    /// <param name="cause">What it is asked again at the turn of; null where it is asked at each walk.</param>
    /// <param name="place">The id of the scope it is declared in.</param>
    /// <param name="also">The other causes it is asked again at the turn of; null for none.</param>
    /// <param name="gated">Whether its own causes hold it on nothing and its class's word holds it.</param>
    /// <param name="name">The name <paramref name="place"/> holds it under, by which what turns for that name alone asks it again (<see cref="Again(string, IEnumerable{string})"/>); null for none.</param>
    /// <param name="outside">Whether it stands outside what the hold of a plan update covers, as the run last placed that hold: held by it while it stands.</param>
    /// <param name="heldAs">How it is held, where <paramref name="words"/> say something (<see cref="HeldBy"/>).</param>
    public void File(TStep step, IReadOnlyList<string> words, object? cause, string place, IReadOnlyList<object>? also = null, bool gated = false, string? name = null, bool outside = false, FlowHeldAs heldAs = default)
    {
        ArgumentNullException.ThrowIfNull(words);
        Work.Step();
        var was = _asked[step];
        var now = new Asked(words, cause, cause is null ? null : place, also, gated, cause is null ? null : name, outside, cause is not null && words.Count > 0 ? heldAs : null);
        Unfile(step, was);

        if (cause is null)
        {
            _ = _eachWalk.Add(step);
            also = null;
        }
        else
        {
            Put(_waiting, cause, step);
            Put(_in, place, step);

            if (name is not null)
            {
                Put(_named, (place, name), step);
            }

            foreach (var other in also ?? [])
            {
                Put(_waiting, other, step);
            }

            if (now.Free)
            {
                _ = _ready.Add(step);
            }
            else if (words.Count > 0)
            {
                _filed.Add(step);
                Put(_heldAs, heldAs, step);
            }
        }

        // A step freed while the hold holds it is freed as the hold lifts; one the hold no longer holds is freed now.
        var held = now.Outside && Holding;

        if (!now.Free)
        {
            _ = _heldBack.Remove(step);
        }
        else if (!was.Free)
        {
            _ = (held ? _heldBack : _freed).Add(step);
        }
        else if (!held && _heldBack.Remove(step))
        {
            _ = _freed.Add(step);
        }

        if (was.Words is null || !was.Words.SequenceEqual(words, StringComparer.Ordinal))
        {
            _ = _turned.Add(step);
        }

        if (_marked.Contains(step))
        {
            Counted(was, -1);
            Counted(now, 1);
        }

        _asked[step] = now;
    }

    /// <summary>What held <paramref name="step"/> as it was last asked, in its record's words; null where it is not kept or never asked.</summary>
    /// <param name="step">A step.</param>
    public IReadOnlyList<string>? WordsOf(TStep step)
        => _asked.TryGetValue(step, out var asked) ? asked.Words : null;

    /// <summary>Whether nothing held <paramref name="step"/> as it was last asked - no cause of its own, nor its class's word (<see cref="File"/>) - and the hold of a plan update does not hold it now.</summary>
    /// <param name="step">A step.</param>
    public bool IsReady(TStep step) => _asked.TryGetValue(step, out var asked) && asked.Free && !(asked.Outside && Holding);

    /// <summary>Whether <paramref name="step"/> is asked at the next walk: due, or asked at each.</summary>
    /// <param name="step">A step.</param>
    public bool Asks(TStep step)
        => _due.Contains(step) || _eachWalk.Contains(step);

    /// <summary>
    /// The steps nothing held any more as they were last asked, since this was last taken; none after. One the hold of a plan
    /// update came to hold since it was freed is kept to be freed as the hold lifts (<see cref="Hold"/>).
    /// </summary>
    public List<TStep> TakeFreed()
    {
        var freed = new List<TStep>(_freed.Count);

        foreach (var step in Work.Each(_freed))
        {
            if (IsReady(step))
            {
                freed.Add(step);
            }
            else
            {
                HoldBack(step);
            }
        }

        _freed.Clear();
        return freed;
    }

    /// <summary>The steps whose words an asking changed since this was last taken; none after.</summary>
    public List<TStep> TakeTurned() => Taken(_turned);

    /// <summary>The steps of <paramref name="set"/>, which is emptied.</summary>
    private static List<TStep> Taken(HashSet<TStep> set)
    {
        var taken = new List<TStep>(set.Count);

        foreach (var step in Work.Each(set))
        {
            taken.Add(step);
        }

        set.Clear();
        return taken;
    }

    /// <summary>Takes <paramref name="step"/> out of where its last asking filed it.</summary>
    private void Unfile(TStep step, Asked was)
    {
        _ = _eachWalk.Remove(step);
        _ = _ready.Remove(step);

        if (was.As is { } heldAs)
        {
            Take(_heldAs, heldAs, step);
        }

        if (was.Cause is { } cause)
        {
            Take(_waiting, cause, step);
            Take(_in, was.Place!, step);

            if (was.Name is { } name)
            {
                Take(_named, (was.Place!, name), step);
            }
        }

        foreach (var also in was.Also ?? [])
        {
            Take(_waiting, also, step);
        }
    }

    /// <summary>Puts <paramref name="step"/> among those kept under <paramref name="key"/>.</summary>
    private static void Put<TKey>(Dictionary<TKey, HashSet<TStep>> sets, TKey key, TStep step)
        where TKey : notnull
    {
        if (!sets.TryGetValue(key, out var set))
        {
            sets[key] = set = new(ReferenceEqualityComparer.Instance);
        }

        _ = set.Add(step);
    }

    /// <summary>Takes <paramref name="step"/> out of those kept under <paramref name="key"/>.</summary>
    private static void Take<TKey>(Dictionary<TKey, HashSet<TStep>> sets, TKey key, TStep step)
        where TKey : notnull
    {
        if (sets.TryGetValue(key, out var set) && set.Remove(step) && set.Count == 0)
        {
            _ = sets.Remove(key);
        }
    }

    /// <summary>What one asking of a step said.</summary>
    /// <param name="Words">What holds it, in its record's words; empty where nothing does; null where it was never asked.</param>
    /// <param name="Cause">What it is filed under; null where it is asked at each walk, or was never asked.</param>
    /// <param name="Place">The id of the scope it is declared in, where it is filed under a cause.</param>
    /// <param name="Also">The other causes it is filed under; null for none.</param>
    /// <param name="Gated">Whether its class's word held it, its own causes holding it on nothing.</param>
    /// <param name="Name">The name its place holds it under, where it is filed under a cause with one.</param>
    /// <param name="Outside">Whether it stands outside what the hold of a plan update covers: held by it while it stands (<see cref="Holding"/>).</param>
    /// <param name="As">How it is held, where it is held under a cause (<see cref="HeldBy"/>); null where it is not.</param>
    private readonly record struct Asked(IReadOnlyList<string>? Words, object? Cause, string? Place, IReadOnlyList<object>? Also = null, bool Gated = false, string? Name = null, bool Outside = false, FlowHeldAs? As = null)
    {
        /// <summary>Whether nothing held it but, where it stands outside what it covers, the hold of a plan update: no word of its own, nor its class's.</summary>
        public bool Free => Words is [] && !Gated;
    }
}
