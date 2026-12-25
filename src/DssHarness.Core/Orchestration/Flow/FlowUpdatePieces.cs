using System.Collections;
using System.Globalization;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One piece of a plan update in its place among the update's: what a change of one piece says, and nothing of the others.</summary>
/// <param name="At">Its place, from 1, in the order the planning step concluded them.</param>
/// <param name="Piece">The piece, as it is now.</param>
public sealed record FlowPlacedPiece(int At, FlowUpdatePiece Piece) : IRecordEntry
{
    /// <summary>An update holds one piece at a place.</summary>
    string IRecordEntry.Id => IdOf(At);

    /// <summary>The id of the piece at <paramref name="at"/> among its update's.</summary>
    /// <param name="at">The place, from 1.</param>
    internal static string IdOf(int at) => at.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// What one change of the run's plan updates does to the pieces of one of them: how many it holds from here on, and each
/// that is new or another, in its place - so a piece that is placed, carried or ended is written alone, however many its
/// update holds. The others stay as they were.
/// </summary>
/// <param name="Update">The update's id.</param>
/// <param name="Count">How many pieces the update holds after the change, none where its planning concluded none; null where it has none decided, as one planned again has not.</param>
/// <param name="Put">Each piece that is new or changed, in the order of their places; null where none is.</param>
public sealed record FlowPiecesChange(
    string Update,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Count,
    IReadOnlyList<FlowPlacedPiece>? Put = null)
{
    /// <summary>
    /// Why this may not follow the pieces <paramref name="before"/>, said of their update as its subject; null where it may:
    /// each piece right by itself and in a place of its own, every place up to <see cref="Count"/> held, and no work item
    /// named by two. Costs what the change puts, however many pieces the update holds.
    /// </summary>
    /// <param name="before">The update's pieces as they stand; null where none are decided.</param>
    internal string? Problem(IReadOnlyList<FlowUpdatePiece>? before)
    {
        IReadOnlyList<FlowPlacedPiece> put = Put ?? [];

        if (Count is not { } count)
        {
            return put.Count == 0 ? null : "it has none of its pieces decided, and puts some";
        }

        var held = FlowUpdatePieces.Over(before ?? []);
        var last = 0;

        foreach (var placed in Work.Each(put))
        {
            if (placed.At <= last || placed.At > count)
            {
                return OutOfPlace(count);
            }

            last = placed.At;
        }

        return count < 0 || put.Count(placed => placed.At > held.Count) != Math.Max(0, count - held.Count) ? OutOfPlace(count)
            : put.FirstOrDefault(placed => placed.Piece.Problem() is not null) is { } wrong ? $"its piece {FlowPlacedPiece.IdOf(wrong.At)} {wrong.Piece.Problem()}"
            : held.With(count, put).NamedTwice(put) is { } twice ? $"its pieces {twice}"
            : null;
    }

    private static string OutOfPlace(int count) => $"its pieces do not stand each in a place of its own, in order, from 1 to {FlowPlacedPiece.IdOf(count)}";
}

/// <summary>
/// The pieces of one plan update as the run holds them, by value: each in its place, found by the work item it names, and
/// put again at a cost the others never add to - so what one change of them is, is told without a look at the others
/// (<see cref="Since"/>), what they come to for a question asked of the update whole - whether one is owed or withdrawing
/// still, which work its told pieces and which work items the others name - is carried on with them (<see cref="Tally"/>), and an update of many pieces that
/// end one by one costs each piece once.
/// </summary>
internal sealed class FlowUpdatePieces : IReadOnlyList<FlowUpdatePiece>
{
    private readonly RecordEntries<FlowPlacedPiece> _pieces;

    /// <summary>The pieces by the name of the work item each is.</summary>
    private readonly EntryIndex<FlowPlacedPiece, string> _named;

    /// <summary>What the pieces come to, carried on by each change of them.</summary>
    private readonly Tally _tally;

    private FlowUpdatePieces(RecordEntries<FlowPlacedPiece> pieces, EntryIndex<FlowPlacedPiece, string>? named = null, Tally? tally = null)
    {
        _pieces = pieces;
        _tally = tally ?? Tally.Over(pieces.Select(placed => placed.Piece));
        _named = named ?? EntryIndex<FlowPlacedPiece, string>.Over(pieces, placed => placed.Piece.ItemName() is { } name ? [name] : []);
    }

    /// <summary><paramref name="pieces"/> as the run holds them, or, where they are another list, those pieces in their order.</summary>
    /// <param name="pieces">The pieces of one update.</param>
    public static FlowUpdatePieces Over(IReadOnlyList<FlowUpdatePiece> pieces)
        => pieces as FlowUpdatePieces ?? new(RecordEntries<FlowPlacedPiece>.Over(pieces.Select((piece, at) => new FlowPlacedPiece(at + 1, piece))));

    /// <inheritdoc/>
    public int Count => _pieces.Count;

    /// <inheritdoc/>
    public FlowUpdatePiece this[int index] => _pieces[index].Piece;

    /// <summary>The piece that names the work item <paramref name="name"/>; null where none does.</summary>
    /// <param name="name">The work item's name.</param>
    public FlowUpdatePiece? Of(string name) => Placed(name)?.Piece;

    /// <summary>These with the piece that names the work item <paramref name="name"/> as <paramref name="rewrite"/> makes it; these themselves where none does, or it stays as it was.</summary>
    /// <param name="name">The work item's name.</param>
    /// <param name="rewrite">How the piece is rewritten.</param>
    public FlowUpdatePieces With(string name, Func<FlowUpdatePiece, FlowUpdatePiece> rewrite)
        => Placed(name) is { } placed && rewrite(placed.Piece) is var now && now != placed.Piece ? With(Count, [placed with { Piece = now }]) : this;

    /// <summary>The first <paramref name="count"/> of these, with each of <paramref name="put"/> in its place.</summary>
    /// <param name="count">How many there are after.</param>
    /// <param name="put">The pieces, in the order of their places, none past <paramref name="count"/>.</param>
    public FlowUpdatePieces With(int count, IReadOnlyList<FlowPlacedPiece> put)
    {
        var pieces = _pieces.With(Enumerable.Range(count + 1, Math.Max(0, Count - count)).Select(FlowPlacedPiece.IdOf), put);

        // Where places go, what is found there is read again; they go only where an update is planned again.
        return ReferenceEquals(pieces, _pieces) ? this
            : count < Count ? new(pieces)
            : new(
                pieces,
                _named.With(pieces, put.Select(placed => placed.At - 1)),
                _tally.With([.. put.Select(placed => (placed.At <= Count ? this[placed.At - 1] : null, placed.Piece))], pieces.Select(placed => placed.Piece)));
    }

    /// <summary>Whether a piece of <paramref name="pieces"/> is owed still (<see cref="FlowUpdatePiece.IsOwed"/>): one look where they are held so, else each.</summary>
    /// <param name="pieces">The pieces of one update.</param>
    public static bool AnyOwed(IReadOnlyList<FlowUpdatePiece> pieces) => Tally.Of(pieces).Owed > 0;

    /// <summary>Whether a piece of <paramref name="pieces"/> is a withdrawal owed still (<see cref="FlowUpdatePiece.IsWithdrawing"/>): one look where they are held so, else each.</summary>
    /// <param name="pieces">The pieces of one update.</param>
    public static bool AnyWithdrawing(IReadOnlyList<FlowUpdatePiece> pieces) => Tally.Of(pieces).Withdrawing > 0;

    /// <summary>
    /// The ids of the work the told pieces of <paramref name="pieces"/> name, each once, as <paramref name="ids"/> reads
    /// them (<see cref="FlowUpdateEntry.ToldIdOf"/>): the very same list for as long as they name the same, whatever else of them changed, so who finds an update by it reads nothing of it
    /// again (<see cref="EntryIndex{T, TKey}.With"/>).
    /// </summary>
    /// <param name="pieces">The pieces of one update.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlyCollection<string> ToldWork(IReadOnlyList<FlowUpdatePiece> pieces, FlowInstanceTree ids) => Tally.Of(pieces).Told.ReadBy(ids).Keys;

    /// <summary>
    /// The name of each work item a piece of <paramref name="pieces"/> names (<see cref="FlowUpdatePiece.ItemName"/>): the very
    /// same list for as long as they name the same, whatever else of them changed, as <see cref="ToldWork"/> is.
    /// </summary>
    /// <param name="pieces">The pieces of one update.</param>
    public static IReadOnlyList<string> NamedItems(IReadOnlyList<FlowUpdatePiece> pieces) => Tally.Of(pieces).Items;

    /// <summary>
    /// The told pieces of <paramref name="pieces"/> that name any of <paramref name="work"/>, in their order, as they are
    /// now: one look for each id, where they are held so, whatever else the update holds.
    /// </summary>
    /// <param name="pieces">The pieces of one update.</param>
    /// <param name="work">The ids of the work asked of.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlyList<FlowUpdatePiece> ToldTo(IReadOnlyList<FlowUpdatePiece> pieces, IReadOnlyList<string> work, FlowInstanceTree ids)
    {
        var told = Tally.Of(pieces).Told.ReadBy(ids);
        return [.. Work.Each(new SortedSet<int>(Work.Each(work).SelectMany(id => told.GetValueOrDefault(id) ?? []))).Select(place => pieces[place])];
    }

    /// <summary>The pieces <paramref name="before"/> with <paramref name="change"/> made, which may follow them (<see cref="FlowPiecesChange.Problem"/>).</summary>
    /// <param name="before">An update's pieces; null where none are decided.</param>
    /// <param name="change">The change.</param>
    public static FlowUpdatePieces? With(IReadOnlyList<FlowUpdatePiece>? before, FlowPiecesChange change)
        => change.Count is { } count ? Over(before ?? []).With(count, change.Put ?? []) : null;

    /// <summary>The change that makes the pieces <paramref name="before"/> those of <paramref name="now"/>: each new or another alone; null where they are the same.</summary>
    /// <param name="now">The update, as it stands.</param>
    /// <param name="before">Its pieces before; null where none were decided.</param>
    public static FlowPiecesChange? Since(FlowUpdateEntry now, IReadOnlyList<FlowUpdatePiece>? before)
    {
        if (ReferenceEquals(now.Pieces, before))
        {
            return null;
        }

        if (now.Pieces is not { } pieces)
        {
            return new(now.Id, Count: null);
        }

        var (_, put) = Over(pieces)._pieces.Since(Over(before ?? [])._pieces);
        return before is not null && before.Count == pieces.Count && put.Count == 0 ? null : new(now.Id, pieces.Count, put.Count == 0 ? null : put);
    }

    /// <summary>What <see cref="FlowUpdatePiece.NamedTwice"/> says of these, asked of the work items <paramref name="put"/> name alone.</summary>
    /// <param name="put">Pieces of these.</param>
    public string? NamedTwice(IReadOnlyList<FlowPlacedPiece> put)
        => FlowUpdatePiece.NamedTwice(put.Select(placed => placed.Piece.ItemName()).OfType<string>().Distinct(StringComparer.Ordinal).SelectMany(name => _named.Of([name])).Select(placed => placed.Piece));

    private FlowPlacedPiece? Placed(string name) => _named.Of([name]).FirstOrDefault();

    /// <inheritdoc/>
    /// <remarks>Each look at a piece is a step of the work (<see cref="Work.Step"/>), so a question that goes through them all at every change of one is counted as what it costs.</remarks>
    public IEnumerator<FlowUpdatePiece> GetEnumerator() => Work.Each(_pieces).Select(placed => placed.Piece).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// What the pieces of an update come to for the questions asked of the update whole: how many are owed and how many
    /// withdrawing still, the work items its pieces name and the work its told pieces name. Read of every piece once, and
    /// from then on changed by each piece put alone; what they name is read of every piece again only where a piece put names
    /// another work item, or tells other work, than the one in its place did, which is where the update is planned again.
    /// </summary>
    /// <param name="Owed">How many are owed still (<see cref="FlowUpdatePiece.IsOwed"/>).</param>
    /// <param name="Withdrawing">How many are withdrawals owed still (<see cref="FlowUpdatePiece.IsWithdrawing"/>).</param>
    /// <param name="Items">The name of each work item a piece names, in their order.</param>
    /// <param name="Told">The work the told pieces name.</param>
    private sealed record Tally(int Owed, int Withdrawing, IReadOnlyList<string> Items, ToldNames Told)
    {
        /// <summary>The tally of <paramref name="pieces"/>: the one carried where they are held so, else one read of them.</summary>
        public static Tally Of(IReadOnlyList<FlowUpdatePiece> pieces) => (pieces as FlowUpdatePieces)?._tally ?? Over(pieces);

        /// <summary>The tally of <paramref name="pieces"/>, each read once.</summary>
        public static Tally Over(IEnumerable<FlowUpdatePiece> pieces)
        {
            var (owed, withdrawing) = (0, 0);
            var items = new List<string>();
            var told = new List<(FlowUpdatePiece Piece, int Place)>();
            var place = 0;

            foreach (var piece in Work.Each(pieces))
            {
                owed += piece.IsOwed ? 1 : 0;
                withdrawing += piece.IsWithdrawing ? 1 : 0;

                if (piece.ItemName() is { } item)
                {
                    items.Add(item);
                }

                if (WorkToldBy(piece) is not null)
                {
                    told.Add((piece, place));
                }

                place++;
            }

            return new(owed, withdrawing, items, new ToldNames(told));
        }

        /// <summary>This with each piece of <paramref name="put"/> in the place of the one before it, where one was.</summary>
        /// <param name="put">Each piece put, beside the one its place held; null where it held none.</param>
        /// <param name="now">Every piece as it is after.</param>
        public Tally With(IReadOnlyList<(FlowUpdatePiece? Was, FlowUpdatePiece Now)> put, IEnumerable<FlowUpdatePiece> now)
        {
            if (Work.Each(put).Any(piece => !string.Equals(WorkToldBy(piece.Was), WorkToldBy(piece.Now), StringComparison.Ordinal)
                || !string.Equals(piece.Was?.ItemName(), piece.Now.ItemName(), StringComparison.Ordinal)))
            {
                return Over(now);
            }

            return this with
            {
                Owed = Owed + put.Sum(piece => (piece.Now.IsOwed ? 1 : 0) - (piece.Was?.IsOwed == true ? 1 : 0)),
                Withdrawing = Withdrawing + put.Sum(piece => (piece.Now.IsWithdrawing ? 1 : 0) - (piece.Was?.IsWithdrawing == true ? 1 : 0)),
            };
        }

        /// <summary>The work a told piece names; null where the piece is none.</summary>
        private static string? WorkToldBy(FlowUpdatePiece? piece) => piece?.Kind == FlowUpdatePieceKinds.Told ? piece.For : null;
    }

    /// <summary>
    /// The work an update's told pieces name: where the pieces that name each stand, by its id as the tree that was asked
    /// last reads it, kept so one tree reads each once. Its places, never its pieces, are what is asked of it: a piece may
    /// have changed since, all but the work it names.
    /// </summary>
    /// <param name="told">The told pieces, each with its place from 0, in their order.</param>
    private sealed class ToldNames(IReadOnlyList<(FlowUpdatePiece Piece, int Place)> told)
    {
        /// <summary>What was read last and what read it, in one reference: two that ask at once each read their own whole.</summary>
        private Read? _read;

        /// <summary>The places of the pieces that name each work, by the id <paramref name="ids"/> reads it to, those it reads none of left out.</summary>
        public Dictionary<string, List<int>> ReadBy(FlowInstanceTree ids)
        {
            if (Volatile.Read(ref _read) is { } read && ReferenceEquals(read.By, ids))
            {
                return read.Places;
            }

            var places = new Dictionary<string, List<int>>(StringComparer.Ordinal);

            foreach (var (piece, place) in Work.Each(told))
            {
                if (FlowUpdateEntry.ToldIdOf(piece, ids) is not { } id)
                {
                    continue;
                }

                if (!places.TryGetValue(id, out var named))
                {
                    places.Add(id, named = []);
                }

                named.Add(place);
            }

            Volatile.Write(ref _read, new(ids, places));
            return places;
        }

        private sealed record Read(FlowInstanceTree By, Dictionary<string, List<int>> Places);
    }
}
