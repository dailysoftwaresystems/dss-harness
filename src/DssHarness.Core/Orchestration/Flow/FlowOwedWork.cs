namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One work item plan updates owed a round as the check that opens it was handed what they owe (<see cref="FlowStepRecord.Joined"/>).</summary>
/// <param name="Item">The work item's name.</param>
/// <param name="Update">The update whose piece of that name the check was handed: the newest that owed it one, work or a withdrawal.</param>
public sealed record FlowJoined(string Item, string Update)
{
    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Item) ? "a work item of it has no name"
            : !FlowUpdateIds.IsId(Update) ? $"'{Update}' is not an update's id"
            : null;
}

/// <summary>
/// What plan updates owe the round of the work-item group that opens next, as their entries say it: every piece of an
/// update done that is owed still - work, or a withdrawal from the round's list - by the work item it names, each name's in
/// the order the updates were taken, its newest superseding every older one; whether that is what the check that opens the
/// round was handed (<see cref="DiffersFrom"/>); and which withdrawals a round that opens now is owed: those whose update's
/// check the run has drawn, for that check waited for the update - or, where no check raised the update, the step that
/// planned it. Read once over the updates
/// that owe a piece still or withdraw one, as the record keeps them (<see cref="FlowUpdatesFile.Owing"/>,
/// <see cref="FlowUpdatesFile.Withdrawing"/>) - never over every update the run took, so each reading costs what is owed,
/// however many updates the run carried already - and a round takes its items' pieces each by one look for its name, and
/// its withdrawals without a look at any other: however many rounds a session reads back, what they took is read in work
/// linear in the pieces owed and the run's instances.
/// </summary>
internal sealed class FlowOwedWork
{
    /// <summary>The pieces owed each name, oldest first; a name owed nothing has no entry.</summary>
    private readonly Dictionary<string, List<(string Update, FlowUpdatePiece Piece)>> _byName = new(StringComparer.Ordinal);

    /// <summary>
    /// The names whose newest piece withdraws them, by the check that raised that piece's update or the step that planned it,
    /// where the run has not drawn it yet: a name's newest piece is the same until the name is taken out whole, so each is looked at once.
    /// </summary>
    private readonly Dictionary<string, List<string>> _awaiting = new(StringComparer.Ordinal);

    /// <summary>The names whose newest piece withdraws them that the next round that opens is owed, in the order they came to be.</summary>
    private readonly List<string> _due = [];

    /// <summary>The run's plan updates, which name the update that settled a work item a check was handed (<see cref="DiffersFrom"/>).</summary>
    private readonly FlowUpdatesFile _updates;

    /// <summary>Reads what the updates <paramref name="updates"/> holds owe.</summary>
    /// <param name="updates">The run's plan updates.</param>
    public FlowOwedWork(FlowUpdatesFile updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        _updates = updates;

        foreach (var update in updates.OwingOrWithdrawing())
        {
            foreach (var piece in Work.Each(update.ThePieces).Where(piece => piece.IsOwed || piece.IsWithdrawing))
            {
                var name = piece.ItemName()!;

                if (!_byName.TryGetValue(name, out var owing))
                {
                    _byName.Add(name, owing = []);
                }

                owing.Add((update.Id, piece));
            }
        }

        foreach (var (name, update) in Withdrawn)
        {
            // The check that raised the update, or the step that planned it: each was drawn before the round the update's
            // withdrawal is owed to, and after every round that opened before.
            if (updates.Of(update) is { } entry && (entry.Check ?? entry.Step) is { } before)
            {
                if (!_awaiting.TryGetValue(before, out var names))
                {
                    _awaiting.Add(before, names = []);
                }

                names.Add(name);
            }
        }
    }

    /// <summary>Whether nothing is owed.</summary>
    public bool IsEmpty => _byName.Count == 0;

    /// <summary>The newest piece of each name, in the order the names were first owed.</summary>
    public IEnumerable<FlowUpdatePiece> Newest => NewestOf.Select(owing => owing.Piece);

    /// <summary>The newest piece of each name with its update, in the order the names were first owed.</summary>
    public IEnumerable<(string Update, FlowUpdatePiece Piece)> NewestOf => _byName.Values.Select(owing => owing[^1]);

    /// <summary>What a check that opens the round is handed of it, by name: each name's newest piece, by its update; null where nothing is owed.</summary>
    public IReadOnlyList<FlowJoined>? Joined => IsEmpty ? null : [.. Work.Each(_byName).Select(named => new FlowJoined(named.Key, named.Value[^1].Update))];

    /// <summary>
    /// Whether what is owed differs from what the check that opens the round was handed (<paramref name="joined"/>): a name is
    /// owed a piece the check was not handed - work whatever the name, and a withdrawal where the check's own list holds it, for
    /// one of a name that list never held takes nothing out of it - or a name the check was handed is owed nothing any more. The
    /// one owner of that question, which the round about to open asks, and an update done asks early: linear in what is owed,
    /// what the check was handed and the updates that name a work item it was handed and is owed nothing of now.
    /// </summary>
    /// <param name="joined">What the check was handed; null for nothing.</param>
    /// <param name="listed">Whether the list the check made holds a work item, by its name.</param>
    /// <param name="by">
    /// The newest update that changed what the round is owed since the check was handed it: one whose owed piece the check was
    /// not handed, or the one that settled a name the check was handed and is owed nothing of now - the newest update done
    /// that names that work item (<see cref="FlowUpdatesFile.Naming"/>), the one it was handed by where none is newer. Null
    /// where what is owed is what the check was handed.
    /// </param>
    public bool DiffersFrom(IReadOnlyList<FlowJoined>? joined, Func<string, bool> listed, out string? by)
    {
        ArgumentNullException.ThrowIfNull(listed);

        var handed = Work.Each(joined ?? []).ToDictionary(one => one.Item, one => one.Update, StringComparer.Ordinal);
        by = null;

        foreach (var (name, owing) in Work.Each(_byName))
        {
            var (update, piece) = owing[^1];

            if (!string.Equals(handed.GetValueOrDefault(name), update, StringComparison.Ordinal)
                && (!piece.IsWithdrawing || handed.ContainsKey(name) || listed(name))
                && (by is null || TakenAt(update) > TakenAt(by)))
            {
                by = update;
            }
        }

        foreach (var (name, update) in Work.Each(handed))
        {
            if (!_byName.ContainsKey(name)
                && (_updates.Naming(name) is [.., var newest] ? newest.Id : update) is var settled
                && (by is null || TakenAt(settled) > TakenAt(by)))
            {
                by = settled;
            }
        }

        return by is not null;
    }

    /// <summary>Each name whose newest piece withdraws it, with that piece's update, in the order the names were first owed.</summary>
    private IEnumerable<(string Name, string Update)> Withdrawn
        => Work.Each(_byName).Where(named => named.Value[^1].Piece.IsWithdrawing).Select(named => (named.Key, named.Value[^1].Update));

    /// <summary>Whether the round is owed the work item <paramref name="name"/>: its newest piece is work, not a withdrawal.</summary>
    /// <param name="name">The work item's name.</param>
    public bool Owes(string name) => Of(name) is [.., var newest] && !newest.Piece.IsWithdrawing;

    /// <summary>Whether updates take the work item <paramref name="name"/> out of the round's list: its newest piece is a withdrawal.</summary>
    /// <param name="name">The work item's name.</param>
    public bool Withdraws(string name) => Of(name) is [.., var newest] && newest.Piece.IsWithdrawing;

    /// <summary>The pieces owed the work item <paramref name="name"/>, oldest first; none where none is.</summary>
    /// <param name="name">The work item's name.</param>
    public IReadOnlyList<(string Update, FlowUpdatePiece Piece)> Of(string name)
    {
        Work.Step();
        return _byName.TryGetValue(name, out var owing) ? owing : [];
    }

    /// <summary>
    /// Takes out the pieces owed <paramref name="name"/> that an item carrying <paramref name="update"/>'s settles: that
    /// update's own and every older one, oldest first. A newer one is owed the round after the item's still.
    /// </summary>
    /// <param name="name">The work item's name.</param>
    /// <param name="update">The update whose piece the item carries.</param>
    public IReadOnlyList<(string Update, FlowUpdatePiece Piece)> Take(string name, string update)
    {
        Work.Step();

        if (!_byName.TryGetValue(name, out var owing) || TakenAt(update) is not { } carried)
        {
            return [];
        }

        var settled = Work.Each(owing).TakeWhile(held => TakenAt(held.Update) <= carried).ToList();
        owing.RemoveRange(0, settled.Count);

        if (owing.Count == 0)
        {
            _ = _byName.Remove(name);
        }

        return settled;
    }

    /// <summary>
    /// Says that the run drew <paramref name="instance"/>: where it is the check that raised an update, the withdrawals that
    /// update owes are owed the first round that opens after it, which opened only once the update was done.
    /// </summary>
    /// <param name="instance">The instance's id.</param>
    public void Drawn(string instance)
    {
        Work.Step();

        if (_awaiting.Remove(instance, out var names))
        {
            _due.AddRange(names);
        }
    }

    /// <summary>Where the update <paramref name="update"/> stands in the order the updates were taken: the place its id says (<see cref="FlowUpdatesFile.NextId"/>); null for no update's id.</summary>
    /// <param name="update">The update's id.</param>
    private static int? TakenAt(string update) => OrchestrationRules.PlaceOf(update, FlowUpdateIds.IdPrefix);

    /// <summary>Says that every check that raised an update is drawn, as it is where a round opens now: each withdrawal owed still is owed that round.</summary>
    public void AllDrawn()
    {
        _awaiting.Clear();
        _due.Clear();
        _due.AddRange(Withdrawn.Select(withdrawn => withdrawn.Name));
    }

    /// <summary>
    /// Takes out every withdrawal the round that opens is owed (<see cref="Drawn"/>, <see cref="AllDrawn"/>), each of a name
    /// whose newest piece withdraws it: one of a name newer work bears waits for the item that carries it, and one an item
    /// settled already (<see cref="Take"/>) is taken out no more.
    /// </summary>
    public IReadOnlyList<(string Update, FlowUpdatePiece Piece)> TakeWithdrawals()
    {
        var taken = new List<(string Update, FlowUpdatePiece Piece)>();

        foreach (var name in Work.Each(_due))
        {
            if (_byName.Remove(name, out var owing))
            {
                taken.AddRange(Work.Each(owing).Where(held => held.Piece.IsWithdrawing));
            }
        }

        _due.Clear();
        return taken;
    }
}
