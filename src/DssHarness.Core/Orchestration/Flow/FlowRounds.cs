using System.Collections.Concurrent;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The rounds the run made of the work-item group its plan updates owe their work to, and the work items in them: the round
/// it reached, the newest instance of a work item's name over every round, and the instance a piece of an update was given
/// to. The one owner of each, told as the run makes a round, as an item joins one and as an item is given a piece: a piece
/// is placed, one a round was owed joins it, and what an item's work goes on from is found, each by one look for its name,
/// however many rounds and items the run made. An item is found by the name it joined under, which never changes: what an
/// update gives an item that waits is the item of that very name.
/// </summary>
internal sealed class FlowRounds
{
    private readonly List<FlowInstance> _rounds = [];

    /// <summary>Where the run made each round, among every round it made.</summary>
    private readonly Dictionary<FlowInstance, int> _at = new(ReferenceEqualityComparer.Instance);

    /// <summary>For each work item's name: its newest instance, and the newest before that one; null where there is none.</summary>
    private readonly Dictionary<string, (Joined Newest, Joined? Before)> _named = new(StringComparer.Ordinal);

    /// <summary>
    /// The name of each work item a round carries, over every round, with how many joined one before it: none is ever let go of,
    /// so what was carried at any moment is each name whose number is below the count then. A check asks it while the run goes on
    /// (<see cref="Carried"/>), so it is one another thread may read as a name is put.
    /// </summary>
    private readonly ConcurrentDictionary<string, int> _carried = new(StringComparer.Ordinal);

    /// <summary>The first instance each piece of an update was given to, by the update and the work item's name.</summary>
    private readonly Dictionary<(string Update, string Name), Scope> _given = [];

    private int _made;

    /// <summary>
    /// The name of each work item a round of the run carries now, over every round, in the order the first item of it joined
    /// one: what a plan check is handed of the names no round may take again, kept as each item joins. One look for each name
    /// asked of it, whatever joins a round after - never a copy of them, nor a walk of every round and every item of it.
    /// </summary>
    public FlowNames Carried
    {
        get
        {
            var now = _named.Count;
            return new FlowNames(
                name => _carried.TryGetValue(name, out var at) && at < now,
                () => _carried.Where(held => held.Value < now).OrderBy(held => held.Value).Select(held => held.Key));
        }
    }

    /// <summary>The newest round, the last the run reached; null before it made one.</summary>
    public FlowInstance? Newest => _rounds.Count > 0 ? _rounds[^1] : null;

    /// <summary>Takes <paramref name="round"/>, a visit of the work-item group, the newest the run made.</summary>
    /// <param name="round">The visit.</param>
    public void Open(FlowInstance round)
    {
        ArgumentNullException.ThrowIfNull(round);
        _at.Add(round, _made++);
        _rounds.Add(round);
    }

    /// <summary>Lets go of each round among <paramref name="gone"/>, instances the run took back: each a place-holder that never ran, which no item joined.</summary>
    /// <param name="gone">The instances.</param>
    public void Forget(IReadOnlySet<FlowInstance> gone)
    {
        ArgumentNullException.ThrowIfNull(gone);

        foreach (var round in _rounds.Where(gone.Contains))
        {
            _ = _at.Remove(round);
        }

        _ = _rounds.RemoveAll(gone.Contains);
    }

    /// <summary>Takes <paramref name="item"/>, the last item of its round, whose work item is named <paramref name="name"/>.</summary>
    /// <param name="name">The work item's name.</param>
    /// <param name="item">The item, in the round it joined (<see cref="Scope.LoopOf"/>).</param>
    public void Join(string name, Scope item)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(item);
        Work.Step();

        // An item that joins a round older than the newest of its name - visited again in its place there - is no newer than
        // that one is.
        var joined = new Joined(_at[item.LoopOf!], item);

        if (!_named.ContainsKey(name))
        {
            _ = _carried.TryAdd(name, _named.Count);
        }

        _named[name] = !_named.TryGetValue(name, out var held) ? (joined, null)
            : joined.Round >= held.Newest.Round ? (joined, held.Newest)
            : joined.Round >= (held.Before?.Round ?? 0) ? (held.Newest, joined)
            : held;
    }

    /// <summary>The names of the work items the rounds hold.</summary>
    public IEnumerable<string> Names => _named.Keys;

    /// <summary>The newest instance of the work item named <paramref name="name"/>: the last of its name in the newest round that holds one; null where none does.</summary>
    /// <param name="name">The work item's name.</param>
    public Scope? ItemNamed(string name)
    {
        Work.Step();
        return _named.TryGetValue(name, out var held) ? held.Newest.Item : null;
    }

    /// <summary>The newest instance of the work item named <paramref name="name"/> that is not <paramref name="item"/>; null where none is.</summary>
    /// <param name="name">The work item's name.</param>
    /// <param name="item">The instance it is asked for.</param>
    public Scope? NamedAlike(string name, Scope item)
    {
        Work.Step();
        return _named.TryGetValue(name, out var held) ? ReferenceEquals(held.Newest.Item, item) ? held.Before?.Item : held.Newest.Item : null;
    }

    /// <summary>
    /// Says that <paramref name="item"/>, whose work item is named <paramref name="name"/>, was given the piece of
    /// <paramref name="update"/>: the first it was given to is the one it was placed in, and stays so while it carries it -
    /// one visited again in its place for the same piece comes after.
    /// </summary>
    /// <param name="update">The update, by its id.</param>
    /// <param name="name">The work item's name.</param>
    /// <param name="item">The item.</param>
    public void Give(string update, string name, Scope item)
    {
        Work.Step();

        if (GivenTo(update, name) is null)
        {
            _given[(update, name)] = item;
        }
    }

    /// <summary>The instance the piece of <paramref name="update"/> for the work item named <paramref name="name"/> was placed in, where it carries that piece still; null where none does.</summary>
    /// <param name="update">The update, by its id.</param>
    /// <param name="name">The work item's name.</param>
    public Scope? GivenTo(string update, string name)
    {
        Work.Step();
        return _given.TryGetValue((update, name), out var item) && item.PieceOf == update ? item : null;
    }

    /// <summary>An item that joined a round.</summary>
    /// <param name="Round">Where the run made the round, among every round it made.</param>
    /// <param name="Item">The item.</param>
    private readonly record struct Joined(int Round, Scope Item);
}
