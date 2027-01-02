using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What each issue being fixed holds, kept: each issue's part of the holds (<see cref="FixPartOf"/>) made again alone as
/// what it read turns (<see cref="FlowReadsKept{TAnswer}"/>), each holder's holds made again as one of its parts turns
/// (<see cref="FixHoldsOf"/>), and the work items each hold meets kept both ways (<see cref="FlowItemHolds{TItem}"/>) - so a
/// change of one issue costs that issue and the items its hold met or meets, never every issue or every step that waits,
/// nor the other joins its triage holds: a join's id is added to the ids its holder's hold is also met by, or taken from
/// them, alone.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>Where the holds a join's part opens stand among the holds: after every issue's own, in the order the issues were taken.</summary>
    private const long JoinedHoldsAfter = 1L << 32;

    /// <summary>Each issue's part of the holds, kept; made as it is first asked for.</summary>
    private FlowReadsKept<FixPart>? _fixPartsKept;

    /// <summary>The work items each hold meets, kept both ways; made as it is first asked for.</summary>
    private FlowItemHolds<Scope>? _itemHoldsKept;

    /// <summary>What an issue's part of the holds reads of each visit of the recovery, kept as it changes (<see cref="VisitMarks"/>).</summary>
    private readonly Dictionary<FlowInstance, VisitMarks> _visitMarks = [];

    /// <summary>For each triage that holds an issue's hold: the places of the tally whose parts are under it, its own and the joins', and the hold its first join opens.</summary>
    private readonly Dictionary<FlowInstance, FixHolder> _fixHolders = [];

    /// <summary>
    /// Told the place in the tally of each issue whose part of the holds is made (<see cref="FixPartOf"/>), where a test
    /// holds a run to make each part again only as what it read turned. Null for nothing; given as the coordinator is made,
    /// never changed after.
    /// </summary>
    internal Action<int>? FixPartMade { get; init; }

    /// <summary>
    /// How many work items the holds of a fix are kept against now (<see cref="ItemTurned"/>): those that may still wait,
    /// never one that began or ended. Read by a test that holds an item ended without beginning out of them.
    /// </summary>
    internal int ItemsKeptForFixes => _itemHoldsKept?.Count ?? 0;

    /// <summary>Each issue's part of the holds, kept (<see cref="FixPartOf"/>).</summary>
    private FlowReadsKept<FixPart> FixParts => _fixPartsKept ??= new(FixPartOf);

    /// <summary>The work items each hold meets, kept both ways, read against the run's start tree.</summary>
    private FlowItemHolds<Scope> ItemHolds => _itemHoldsKept ??= new(_startTreeDirectories);

    /// <summary>
    /// What one issue of the tally gives the holds: under <paramref name="Holder"/>, the triage that holds it, either a hold
    /// of its own (<paramref name="Own"/>) - an issue sent to fix, or joined to another's fix - or, for a join whose issue
    /// ended without a fix and is triaged again on its own, its id, which the holder's hold is also met by.
    /// </summary>
    /// <param name="Holder">The triage the hold is under.</param>
    /// <param name="Own">The issue's own hold; null for a join followed to the triage that holds it now.</param>
    /// <param name="Issue">The issue's id, as <c>{run.preExisting}</c> words it.</param>
    /// <param name="Title">The issue's title.</param>
    /// <param name="Opens">For a join followed to its holder: whether the holder, being triaged or owed a triage of its own, opens a hold of its own where it has none.</param>
    private sealed record FixPart(FlowInstance Holder, FlowIssueHold? Own, string Issue, string Title, bool Opens);

    /// <summary>
    /// What an issue's part of the holds reads of one visit of the recovery, kept as it changes, so each is one look however
    /// many steps the visit holds: where its diagnosis began - the first attempt any step of it, at any depth, ever began, in
    /// the run's own order (<see cref="FlowInstance.FirstAttemptBegan"/>, which each step's record keeps, so a resume reads
    /// the same as the session before) - and its <c>validate-plan</c> checks, at any depth, that ended done and stand in it,
    /// no redirect inside it having left them, in the order the run made them.
    /// </summary>
    private sealed class VisitMarks
    {
        /// <summary>Where its diagnosis began, in the run's own order; 0 while no step of it has begun.</summary>
        public long Began { get; set; }

        /// <summary>Its checks that ended done, in the order the run made them, whatever order they end in.</summary>
        public FlowMadeOrder.Stored Checks { get; } = new();
    }

    /// <summary>
    /// Whether the marks of a visit are read afresh from its steps (<see cref="MarksAfresh"/>) in the place of those kept: only
    /// while the whole reader of the holds makes them from nothing (<see cref="IssueHolds"/>), so the holds the engine keeps,
    /// compared with those, are held to the marks too.
    /// </summary>
    private bool _marksAfresh;

    /// <summary>The marks of <paramref name="visit"/> an issue's part of the holds reads: those kept, or, while the whole reader reads, those its steps give now; null where none are kept.</summary>
    private VisitMarks? MarksRead(FlowInstance visit) => _marksAfresh ? MarksAfresh(visit) : _visitMarks.GetValueOrDefault(visit);

    /// <summary>
    /// The marks of <paramref name="visit"/> as its steps give them now, by the rules the kept ones are told by: where the
    /// first attempt any step of it ever began, at any depth, in any session (<see cref="VisitStepBegan"/>) - a step the run
    /// drew again in its place among them - and each check that stands done in it (<see cref="StandsDoneIn"/>). A walk of
    /// every instance the run made: the whole reader's alone.
    /// </summary>
    private VisitMarks MarksAfresh(FlowInstance visit)
    {
        var marks = new VisitMarks();

        foreach (var step in _created)
        {
            var inside = false;

            for (var around = RecoveryAround(step); around is not null && !inside; around = RecoveryAround(around))
            {
                inside = ReferenceEquals(around, visit);
            }

            if (!inside)
            {
                continue;
            }

            if (step.FirstAttemptBegan > 0 && (marks.Began == 0 || step.FirstAttemptBegan < marks.Began))
            {
                marks.Began = step.FirstAttemptBegan;
            }

            var scope = step.DeclaredScope;

            if (step.Step.Type == "validate-plan" && step.State == FlowInstanceState.Done && step.LeftBy is null && StandsDoneIn(ref scope, visit))
            {
                _ = marks.Checks.Hold(step, held: true);
            }
        }

        return marks;
    }

    /// <summary>
    /// Whether no group from <paramref name="around"/> up to <paramref name="visit"/>'s own scope - a block, or an iteration
    /// or item of a loop - was left by a redirect that sent the run back past it (<see cref="FlowInstance.LeftBy"/>): the
    /// one rule of whether a check done inside a visit still stands in it. Moves <paramref name="around"/> up as it looks,
    /// to the visit's own scope where none was, so a visit around this one goes on from there.
    /// </summary>
    /// <param name="around">The scope to look from: the check's own, or where the visit inside this one left it.</param>
    /// <param name="visit">A visit of the recovery the scope is inside.</param>
    private static bool StandsDoneIn(ref Scope? around, FlowInstance visit)
    {
        for (; around is not null && !ReferenceEquals(around, visit.OwnScope); around = around.Parent)
        {
            if ((around.OwnGroupInstance ?? around.GroupInstance)?.LeftBy is not null || around.LoopOf?.LeftBy is not null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The marks kept of <paramref name="visit"/>, made as they are first asked for.</summary>
    private VisitMarks MarksOf(FlowInstance visit)
    {
        if (!_visitMarks.TryGetValue(visit, out var marks))
        {
            _visitMarks[visit] = marks = new();
        }

        return marks;
    }

    /// <summary>
    /// Told as <paramref name="step"/> began an attempt, at its start or as a resume reads it: each visit of the recovery it
    /// is a step of, at any depth, whose diagnosis had not begun before the step's first attempt
    /// (<see cref="FlowInstance.FirstAttemptBegan"/>), began there - and the triage that visit fixes for is told its part's
    /// read turned. Never the latest attempt: a step tried again after a join ended leaves the diagnosis where it began.
    /// </summary>
    /// <param name="step">A step of the run.</param>
    private void VisitStepBegan(FlowInstance step)
    {
        if (step.FirstAttemptBegan <= 0)
        {
            return;
        }

        for (var visit = RecoveryAround(step); visit is not null; visit = RecoveryAround(visit))
        {
            var marks = MarksOf(visit);

            if (marks.Began == 0 || step.FirstAttemptBegan < marks.Began)
            {
                marks.Began = step.FirstAttemptBegan;
                SourceTurned(visit);
            }
        }
    }

    /// <summary>
    /// Told by the schedule's turn of <paramref name="instance"/> (<see cref="FixesTurned"/>), its one owner - a resume's
    /// reading included, for the run takes each instance it reads back in the state its record gives, and each member the
    /// record sets after tells again - and for a check in a group a redirect leaves (<see cref="VisitChecksLeft"/>): where
    /// it is a <c>validate-plan</c> check, each visit of the
    /// recovery it is a step of, at any depth, keeps it among its checks while it stands done in that visit
    /// (<see cref="VisitMarks.Checks"/>) - ended done, and neither it nor a group around it inside the visit left by a
    /// redirect that sent the run back past it (<see cref="FlowInstance.LeftBy"/>): the checks of the visit as it stands,
    /// never one a remedy sent back over still holds paths for - and the triage a visit fixes for is told where that
    /// changed. Nothing for any other step.
    /// </summary>
    /// <param name="instance">An instance of the run.</param>
    /// <param name="gone">Whether the run took it back.</param>
    private void VisitCheckTurned(FlowInstance instance, bool gone = false)
    {
        if (instance.Step.Type != "validate-plan")
        {
            return;
        }

        var done = !gone && instance.State == FlowInstanceState.Done && instance.LeftBy is null;
        var around = instance.DeclaredScope;

        for (var visit = RecoveryAround(instance); visit is not null; visit = RecoveryAround(visit))
        {
            // What stands between it and this visit, each group around it inside the visit, one look each: what an inner
            // visit passed is not looked at again for the one around it.
            done = done && StandsDoneIn(ref around, visit);

            if (done ? MarksOf(visit).Checks.Hold(instance, held: true) : _visitMarks.GetValueOrDefault(visit)?.Checks.Hold(instance, held: false) == true)
            {
                SourceTurned(visit);
            }
        }
    }

    /// <summary>
    /// Told as a redirect left <paramref name="left"/>, a visit it sent the run back past: where that is a group inside a
    /// visit of the recovery, each step standing in it, at any depth, is told (<see cref="VisitCheckTurned"/>), for a check
    /// among them stands in that visit no more - one look at each step of the group left, which the redirect draws again. A
    /// check left itself is told by its own turn, as its <see cref="FlowInstance.LeftBy"/> is set.
    /// </summary>
    /// <param name="left">The visit the redirect left.</param>
    private void VisitChecksLeft(FlowInstance left)
    {
        if (!left.Step.IsGroup || RecoveryAround(left) is null)
        {
            return;
        }

        foreach (var check in Work.Each(ScopesUnder(left).SelectMany(scope => scope.Members.Values)))
        {
            VisitCheckTurned(check);
        }
    }

    /// <summary>
    /// Tells the part of the issue <paramref name="visit"/> fixes for that what it read of the visit turned, and lets what the
    /// names triages give lead to go (<see cref="ChainsTurned"/>), which reads the visit too.
    /// </summary>
    private void SourceTurned(FlowInstance visit)
    {
        ChainsTurned(visit.RaisedBy);

        if (visit.RaisedBy is { } source)
        {
            _fixPartsKept?.Turned(source);
        }
    }

    /// <summary>The parts one triage holds, by their places in the tally, and the hold its first join opened.</summary>
    private sealed class FixHolder
    {
        /// <summary>The places of the issues whose own hold is under it.</summary>
        public SortedSet<int> Own { get; } = [];

        /// <summary>The places of the joins followed to it.</summary>
        public SortedSet<int> Joined { get; } = [];

        /// <summary>The key of the hold its first join opened, as it was last put (<see cref="OpenedBy"/>); null for none.</summary>
        public int? Opened { get; set; }

        /// <summary>Whether it holds nothing.</summary>
        public bool Empty => Own.Count == 0 && Joined.Count == 0 && Opened is null;
    }

    /// <summary>
    /// The part of the holds the issue at <paramref name="at"/> in the tally gives (<see cref="IssueHolds"/>), by the one rule
    /// of it: an issue the recovery takes (<see cref="TakenByTheRecovery"/>) with a fix of its own - its visit made, one
    /// waiting, or its bound asked - holds its triage's <c>where</c> and the items each check of a visit at work read, under
    /// the last such visit or, before one, its triage; one joined to another's fix that is at work holds its own <c>where</c>
    /// under the visit it goes with or waits for (<see cref="JoiningOf"/>); one joined to an issue still being triaged holds
    /// no file, under that triage; and a join whose issue ended without a fix is followed to the triage that holds it now
    /// (<see cref="HolderNow"/>), whose hold it is also met by. Null for every other. What it reads of the run it says as it
    /// reads it - its triage, each triage it is led to, the report one triaged again is of, each visit's source - so the engine makes it again as one turns.
    /// </summary>
    /// <param name="at">The issue's place in the tally.</param>
    private FixPart? FixPartOf(int at)
    {
        FixPartMade?.Invoke(at);
        var entry = _tally[at];

        if (entry.Triage is not { } triage)
        {
            return null;
        }

        _fixPartsKept?.Read(triage);

        if (TakenByTheRecovery(entry))
        {
            _fixPartsKept?.Read(triage);
            var visits = _kept.FixingFor(triage).ToList();

            if (visits.Count > 0 || _pendingFixes.Holds(triage) || WaitsOnAnAnswer(triage))
            {
                // A fix of its own - a join's among them: its visit made, waiting, or its bound asked.
                return Own(visits.Count > 0 ? visits[^1].Id : triage.Id, triage.Output?["where"], visits.SelectMany(CheckedItemsOf));
            }

            if (CourseOf(triage) == JoinCourse && JoiningOf(triage) is { Root: { } root } joining)
            {
                switch (joining.Fate)
                {
                    case Joining.With or Joining.After or Joining.Due:
                        // Its fix is the visit of the issue it joined that it goes with, or the one it waits for to end.
                        var with = joining.Fate == Joining.With;
                        _fixPartsKept?.Read(root);
                        var fixer = _kept.FixingFor(root).LastOrDefault(visit => IsWith(triage, visit) == with);
                        return Own(fixer?.Id ?? root.Id, triage.Output?["where"], []);
                    case Joining.Waits:
                        return Own(root.Id, null, []);
                }
            }

            return null;
        }

        // An issue a join named that is triaged again on its own - the issue it joined ended without a fix - is followed to
        // the triage that holds it now, by the id an item that needs it names: while that triage decides, or is owed and
        // not raised yet, the issue is held under it, holding no file; once it sends the issue to fix or joins it to
        // another's, that triage's own hold is the fix's, and it holds for the named id too.
        return CourseOf(triage) == JoinCourse && OwesATriageOfItsOwn(triage, out _) && HolderNow(triage) is { } holder
            ? new FixPart(holder, null, entry.Id, TitleOf(triage), FateOf(holder) == IssueFate.BeingTriaged || OwesATriageOfItsOwn(holder, out _))
            : null;

        FixPart Own(string fixer, JsonNode? where, IEnumerable<JsonNode?> remedies)
            => new(triage, FlowIssueHold.Of(entry.Id, TitleOf(triage), fixer, where, remedies, _startTreeDirectories), entry.Id, TitleOf(triage), Opens: false);
    }

    /// <summary>
    /// The holds one triage's parts make, each with its key and its place among the holds: each issue's own hold under it
    /// (<paramref name="own"/>), in the order the issues were taken; or, where it holds none of its own and its first join
    /// opens one (<see cref="OpenedBy"/>), that one - so one fix keeps one hold - and the hold the joins' ids name
    /// (<see cref="JoinsNameOf"/>) also met by every join followed to it. None where neither is.
    /// </summary>
    /// <param name="own">The parts with a hold of their own under the triage, by their places in the tally, in that order.</param>
    /// <param name="joined">The joins followed to it, by their places in the tally, in that order.</param>
    private IEnumerable<(int Key, long Order, FlowIssueHold Hold)> FixHoldsOf(IReadOnlyList<(int At, FixPart Part)> own, IReadOnlyList<(int At, FixPart Part)> joined)
    {
        var also = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, joined.Select(part => part.Part.Issue));
        var opened = own.Count == 0 && joined is [var first, ..] ? OpenedBy(first.At, first.Part) : null;
        var named = JoinsNameOf(own.Count > 0 ? own[^1].At : null, opened?.Key);

        foreach (var (at, part) in own)
        {
            yield return (at, at, at == named ? part.Own!.NeededAlsoBy(also) : part.Own!);
        }

        if (opened is { } hold)
        {
            yield return (hold.Key, hold.Order, hold.Hold.NeededAlsoBy(also));
        }
    }

    /// <summary>
    /// The hold the first join followed to a triage that holds none of its own opens, under the join's place, after every
    /// issue's own: of the join's issue, fixed by the triage, holding no file - where the triage, being triaged or owed a
    /// triage of its own, opens one (<see cref="FixPart.Opens"/>); null where it does not.
    /// </summary>
    /// <param name="at">The first join's place in the tally.</param>
    /// <param name="first">Its part.</param>
    private (int Key, long Order, FlowIssueHold Hold)? OpenedBy(int at, FixPart first)
        => first.Opens ? (at, JoinedHoldsAfter + at, FlowIssueHold.Of(first.Issue, first.Title, first.Holder.Id, null, [], _startTreeDirectories)) : null;

    /// <summary>
    /// The key of the hold the ids of the joins followed to a triage name too: its last own hold's, or, where it holds none
    /// of its own, the one its first join opened; null where it holds neither.
    /// </summary>
    /// <param name="lastOwn">The place of the last issue whose own hold is under it; null for none.</param>
    /// <param name="opened">The key of the hold its first join opened; null for none.</param>
    private static int? JoinsNameOf(int? lastOwn, int? opened) => lastOwn ?? opened;

    /// <summary>
    /// Makes again what the issues being fixed hold, as the engine keeps it, before a walk asks its steps: each issue's part
    /// whose reads turned since (<see cref="FixParts"/>) - its own hold put in the place of what it held, or its id added to
    /// those its holder's hold is also met by, or taken from them (<see cref="FlowItemHolds{TItem}.Name"/>) - and, for each
    /// holder one of whose parts turned, the hold its first join opens and the hold the joins' ids name chosen again
    /// (<see cref="FixHoldsOf"/>'s rule, <see cref="FlowItemHolds{TItem}.NameOn"/>); every step held within an item a hold met
    /// or meets now is asked again (<see cref="AskAgainWithin"/>). So a turn of one issue costs that issue and the items its
    /// hold meets, never every step, nor the other joins of its holder.
    /// </summary>
    private void RefreshFixHolds()
    {
        var items = new HashSet<Scope>();
        var turned = new HashSet<FlowInstance>();

        // The chains of names that turned are let go first, and tell the parts that read them.
        _ = Chains;
        var made = FixParts.Refresh();

        // Every part that went away is taken before any is put, and each opened hold no longer its holder's first join's: a
        // place that moved holder keeps its key, and is put there.
        foreach (var (at, was, now) in Work.Each(made))
        {
            if (was is null || !_fixHolders.TryGetValue(was.Holder, out var holder))
            {
                continue;
            }

            _ = turned.Add(was.Holder);

            if (was.Own is not null)
            {
                _ = holder.Own.Remove(at);

                if (now?.Own is null)
                {
                    items.UnionWith(ItemHolds.Put(at, null, 0));
                }
            }
            else
            {
                _ = holder.Joined.Remove(at);
                items.UnionWith(ItemHolds.Name(was.Holder, was.Issue, named: false));
            }
        }

        foreach (var triage in Work.Each(turned))
        {
            var holder = _fixHolders[triage];

            if (holder.Opened is { } opened && (holder.Own.Count > 0 || holder.Joined.Count == 0 || holder.Joined.Min != opened))
            {
                items.UnionWith(ItemHolds.Put(opened, null, 0));
                holder.Opened = null;
            }
        }

        foreach (var (at, _, now) in Work.Each(made))
        {
            if (now is null)
            {
                continue;
            }

            if (!_fixHolders.TryGetValue(now.Holder, out var holder))
            {
                _fixHolders[now.Holder] = holder = new();
            }

            _ = turned.Add(now.Holder);

            if (now.Own is not null)
            {
                _ = holder.Own.Add(at);
                items.UnionWith(ItemHolds.Put(at, now.Own, at));
            }
            else
            {
                _ = holder.Joined.Add(at);
                items.UnionWith(ItemHolds.Name(now.Holder, now.Issue, named: true));
            }
        }

        foreach (var triage in Work.Each(turned))
        {
            var holder = _fixHolders[triage];
            var opened = holder.Own.Count == 0 && holder.Joined.Count > 0 ? OpenedBy(holder.Joined.Min, FixParts[holder.Joined.Min]!) : null;

            if (opened is { } hold)
            {
                items.UnionWith(ItemHolds.Put(hold.Key, hold.Hold, hold.Order));
            }
            else if (holder.Opened is { } was)
            {
                items.UnionWith(ItemHolds.Put(was, null, 0));
            }

            holder.Opened = opened?.Key;
            items.UnionWith(ItemHolds.NameOn(triage, JoinsNameOf(holder.Own.Count > 0 ? holder.Own.Max : null, holder.Opened)));

            if (holder.Empty)
            {
                _ = _fixHolders.Remove(triage);
            }
        }

        foreach (var item in Work.Each(items))
        {
            AskAgainWithin(item);
        }
    }

    /// <summary>
    /// Told as anything of <paramref name="instance"/> the schedule reads turned (<see cref="HeldStepTurned"/>), or as the run
    /// took it back: what an issue's part reads of it turned - a triage, the report it is of (a triage raised for that again),
    /// or a visit of the recovery, whose source is the triage it fixes for; a <c>validate-plan</c> check at any depth in a
    /// visit changes the visit's marks (<see cref="VisitMarks"/>) where it ended done or no longer stands so, which tells that
    /// source too, and no other step in a visit tells anything - and, where it is the group instance of an item of the work-item group, whether the item is still among those the holds
    /// are kept against (<see cref="ItemTurned"/>). A triage or a visit turned lets what the names triages give lead to go
    /// (<see cref="ChainsTurned"/>).
    /// </summary>
    /// <param name="instance">An instance of the run.</param>
    /// <param name="gone">Whether the run took it back.</param>
    private void FixesTurned(FlowInstance instance, bool gone = false)
    {
        if (instance.ScopeOf is { } item && ReferenceEquals(item.GroupInstance, instance))
        {
            ItemTurned(item, gone: gone);
        }

        VisitCheckTurned(instance, gone);

        if (instance.PlansFor is not null && !gone)
        {
            _ = _plansTurned.Add(instance);
        }

        if (gone && IsRecovery(instance))
        {
            _ = _visitMarks.Remove(instance);
        }

        if (IsTriage(instance) || IsRecovery(instance))
        {
            // A visit of the recovery turned is its source's: the triage whose fix it is.
            ChainsTurned(IsTriage(instance) ? instance : instance.RaisedBy);
        }

        if (instance.ChecksToo.Count > 0 || instance.CheckedIn is not null)
        {
            _holds.Release(new CheckedBy(instance.Id));
        }

        if (_fixPartsKept is not { } parts)
        {
            return;
        }

        if (IsTriage(instance))
        {
            parts.Turned(instance);

            if (FlowRunKept.ReportOf(instance) is { } report)
            {
                parts.Turned(report);
            }
        }

        if (IsRecovery(instance))
        {
            SourceTurned(instance);
        }
    }

    /// <summary>For each issue owed the next round that an item of a <c>forEach</c> names in its <c>settles</c>: the items that do.</summary>
    private readonly Dictionary<string, HashSet<Scope>> _settling = new(StringComparer.Ordinal);

    /// <summary>The issue each item in <see cref="_settling"/> names.</summary>
    private readonly Dictionary<Scope, string> _settledIn = [];

    /// <summary>Keeps which issue <paramref name="item"/> settles as it is made, as its work item changes, and as the run takes it back (<paramref name="gone"/>): read of the item once each time, never by a walk of the items.</summary>
    /// <param name="item">A scope of the run.</param>
    /// <param name="gone">Whether the run took its group instance back.</param>
    private void SettlesTurned(Scope item, bool gone = false)
    {
        if (_settledIn.Remove(item, out var before) && _settling[before] is var had && had.Remove(item) && had.Count == 0)
        {
            _ = _settling.Remove(before);
        }

        if (!gone && item.Index is not null && !item.Item.IsMissing && TextOf((item.Item.ToNode() as JsonObject)?["settles"]) is { Length: > 0 } settles)
        {
            if (!_settling.TryGetValue(settles, out var items))
            {
                _settling[settles] = items = [];
            }

            _ = items.Add(item);
            _settledIn[item] = settles;
        }
    }

    /// <summary>
    /// The item whose work says where the fix of <paramref name="issue"/>, owed the next round, is: of those that name it in their
    /// <c>settles</c> - a round's check has each owed issue settled by one item at least, and may let several name one -, one whose work
    /// was committed (<see cref="FlowRunKept.LandedIn"/>), the last the run made where several were. Null where none was. Each item names
    /// one issue, so to say every issue of the run costs no more than the items.
    /// </summary>
    /// <param name="issue">The issue's id.</param>
    private Scope? SettlingNow(string issue)
        => _settling.TryGetValue(issue, out var items)
            ? Work.Each(items).Where(item => _kept.LandedIn(item, committed: true) is not null).MaxBy(item => item.GroupInstance?.MadeAt)
            : null;

    /// <summary>
    /// The one owner of which items the holds of a fix are kept against (<see cref="ItemHolds"/>): <paramref name="item"/>, an
    /// item scope of the work-item group (<see cref="Scope.ItemAround"/>), is put among them as it is made, and again as its
    /// work item changes (<paramref name="changed"/>: the scope's own setter says it, <see cref="Scope.Item"/>), and is taken
    /// out of them, once, as it begins (<see cref="Scope.Began"/>), as its group instance ends (<see cref="Scope.GroupEnded"/>:
    /// an update's withdrawal skips it, a stop leaves it not run; never a pause or a stop that left it to run again at the
    /// resume) or as the run takes that instance back (<paramref name="gone"/>): nothing of a
    /// fix holds an item that began or ended, so a hold changed never asks its steps again, and the index holds the items
    /// that may still wait, never every item the run made. One drawn again is put again. Where a hold met it or meets it
    /// now, every step held within it is asked again. Nothing for any other scope.
    /// </summary>
    /// <param name="item">A scope of the run.</param>
    /// <param name="changed">Whether its work item is another than the one it was put with.</param>
    /// <param name="gone">Whether the run took its group instance back.</param>
    private void ItemTurned(Scope item, bool changed = false, bool gone = false)
    {
        if (changed || gone)
        {
            SettlesTurned(item, gone);
        }

        if (!ReferenceEquals(item.ItemAround, item))
        {
            return;
        }

        var waits = !gone && !item.Began && !item.GroupEnded;
        var met = waits
            ? (changed || !ItemHolds.Holds(item)) && ItemHolds.PutItem(item, item.Item.IsMissing ? null : item.Item.ToNode())
            : ItemHolds.TakeItem(item);

        if (met)
        {
            AskAgainWithin(item);
        }
    }
}
