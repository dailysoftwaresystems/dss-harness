namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What holds each step that has not started, kept with who is told (<see cref="FlowHolds{TStep}"/>): an admission walk and a
/// pass's draw of what it freed ask each step only as what holds it turns, never every step that waits at each.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>What every step held by the fix of an issue that holds a work item's files is filed under: asked again as a hold meeting its item turns (<see cref="RefreshFixHolds"/>).</summary>
    private static readonly object FixesHold = new();

    /// <summary>What holds each step not started, and who is told: each asked again only as the cause it was filed under turns.</summary>
    private readonly FlowHolds<FlowInstance> _holds = new();

    /// <summary>The steps that run, no always one and no group, that work on an issue that was there before the run, as they were found as each began to.</summary>
    private readonly HashSet<FlowInstance> _settlingRuns = new(ReferenceEqualityComparer.Instance);

    /// <summary>The visits of the recovery last read as taken for an issue a triage sent to fix: the steps in one are marked again where that turns (<see cref="SettlingTurned"/>).</summary>
    private readonly HashSet<FlowInstance> _fixesAnIssue = new(ReferenceEqualityComparer.Instance);

    /// <summary>What each deciding loop's iteration was last read to have decided, and the question its deciding step asked before it, by the iteration's scope: its steps held are asked again where either turns.</summary>
    private readonly Dictionary<Scope, (FlowLoopDecision? Decided, string? Asked)> _decidedAt = new(ReferenceEqualityComparer.Instance);

    /// <summary>What every step of each scope asks of it, as last read: the plan update that brings it to rest, and its work item's kind.</summary>
    private readonly Dictionary<Scope, ((string Update, FlowUpdatePiece Piece)? EndingFor, string? Kind)> _scopeAsked = new(ReferenceEqualityComparer.Instance);

    /// <summary>The question each loop that decides at a step stood on, as last read: its iteration's steps held are asked again where that turns.</summary>
    private readonly Dictionary<FlowInstance, string?> _loopAsked = new(ReferenceEqualityComparer.Instance);

    /// <summary>What held whole classes of steps as the last walk asked them: a step held by its class's word or by the hold alone is asked again where that turned (<see cref="GatesTurned"/>).</summary>
    private HeldClasses _classes;

    /// <summary>
    /// What holds whole classes of steps, standing and as it turned, each turn timed to the millisecond as the run's records
    /// time it: made anew where the walk finds the classes or the hold turned (<see cref="AskTheHeld"/>), handed with every
    /// change (<see cref="FlowSnapshot.Waits"/>), and seeded from the run's records where a session takes a run up.
    /// </summary>
    private FlowWaitsStanding _waits = FlowWaitsStanding.None;

    /// <summary>
    /// The steps that have not started whose own causes hold them on nothing (<see cref="HoldOf(FlowInstance, PassHolds, out object?)"/>),
    /// by class (<see cref="FlowWaitClass"/>): what holds each is its class's word, the hold of a plan update, or room. Each is
    /// asked again as its class's word or the hold turns, and no other step is: a step held by a cause of its own says that
    /// cause in its record, and what holds its class is said once for the class (<see cref="FlowWaitsStanding"/>).
    /// </summary>
    private readonly HashSet<FlowInstance>[] _readyOf = [.. FlowWaitClasses.All.Select(_ => new HashSet<FlowInstance>(ReferenceEqualityComparer.Instance))];

    /// <summary>What holds whole classes of steps, as one walk reads it.</summary>
    /// <param name="Holds">What holds each class (<see cref="FlowClassHolds.WordOf"/>).</param>
    /// <param name="Planner">The visit of the planning step the run is held for; null for none.</param>
    /// <param name="Cover">What the hold for <paramref name="Planner"/> covers, and its word, as it was made once for it (<see cref="_heldCover"/>); null for none.</param>
    private readonly record struct HeldClasses(FlowClassHolds Holds, FlowInstance? Planner, FlowWaitHold? Cover)
    {
        /// <summary>The visit of the planning step whose hold holds the run's steps: the one it is held for, save while a failure ends the run, which plans nothing more; null for none. The one owner of whether the hold stands (<see cref="HoldStanding"/>, <see cref="GatesTurned"/>).</summary>
        public FlowInstance? Holding => Holds.Stopping ? null : Planner;
    }

    /// <summary>
    /// A step held on a member of its scope: on its own dependencies, under its own name - the add step's for an alternative of
    /// a work item's place - where <paramref name="Own"/>; else on the member it waits to end before it, under that one's, or
    /// on a member, of its scope or of one around it, its claims are read of - which a ready step is filed under, so its claims
    /// are read again as that member turns.
    /// </summary>
    /// <param name="Scope">The scope.</param>
    /// <param name="Name">The name.</param>
    /// <param name="Own">Whether the name is the step's own.</param>
    private readonly record struct HeldOn(Scope Scope, string Name, bool Own);

    /// <summary>
    /// Asks what holds each step that has not started whose cause turned, and each asked at every walk, of the run's one rule
    /// (<see cref="HoldOf(FlowInstance, PassHolds, out object?)"/>): what the issues being fixed hold is made again first, where
    /// it turned, and the steps of the work items a hold that turned met or meets are asked again (<see cref="RefreshFixHolds"/>);
    /// where what holds a whole class of steps turned since the last walk - read once here, the hard stop another thread
    /// asks among it - the steps of that class its own causes hold on nothing are asked again (<see cref="GatesTurned"/>). A
    /// step its own causes hold on nothing is held by its class's word or the hold where one holds it (<see cref="GateOf"/>),
    /// and else filed under its own dependencies, under the member it goes on with where it waits for that one to end
    /// (<see cref="MemberToEndOf"/>) - what could hold it again of its own - and under each member its claims are read of
    /// (<see cref="ClaimsOf(FlowInstance, List{object}?)"/>): where one of those turns, it is asked again and filed with the
    /// claims it makes then, so no step waits in its queue on claims it no longer makes.
    /// </summary>
    /// <param name="holds">What the walk or the pass that asks reads once for all its steps.</param>
    /// <param name="walk">
    /// Whether a walk or a pass asks, so each step asked at every walk is asked too; false for a record's asking of what turned
    /// since the last walk alone (<see cref="Snapshot"/>), which leaves those as the walk left them.
    /// </param>
    private void AskTheHeld(PassHolds holds, bool walk = true)
    {
        RefreshFixHolds();
        RefreshIssuesHeld();
        RefreshDisagreementsHeld();
        var classes = new HeldClasses(new FlowClassHolds(_hardStop, _pausing, _alwaysPhase, _stopping, _classes.Holds.IssueWork), _heldPlanner, _heldCover);
        GatesTurned(_classes, classes);
        _classes = classes;
        HoldTurned();
        ReadTheFoldsPartWay(holds);
        Stand();
        Ask();

        // Whether work on the run's issues goes on is what the steps as now filed say (IssueWorkOf): where it turned, the
        // always steps it holds or frees are asked again with it; the steps it counts are no always ones, so it stands after
        // that. A record made in a pass finds it gone on with, never over: a step of that work that ended may be followed by
        // the next, which the pass makes after that record, so the walk or the pass's own end alone says it is over - else
        // every always step it holds would be asked again at each step of it.
        if (IssueWorkOf() is var goesOn && goesOn != _classes.Holds.IssueWork && (goesOn || walk))
        {
            var turned = _classes with { Holds = _classes.Holds with { IssueWork = goesOn } };
            GatesTurned(_classes, turned);
            _classes = turned;
            HoldTurned();
            Stand();
            Ask();
        }

        // What holds the classes now is what the run's records say from now on: each turn at the moment it is read, cut to
        // the millisecond the records keep, so the engine splits a step's wait at the moment a reader of them does.
        void Stand()
        {
            if (_waits.At(FlowMomentConverter.Cut(_clock.GetUtcNow()), _classes.Holds, HoldStanding) is var standing && !ReferenceEquals(standing, _waits))
            {
                _waits = standing;
            }
        }

        void Ask()
        {
            var asked = _holds.ToAsk(walk);
            HeldAsked?.Invoke(asked.Count);

            foreach (var instance in asked)
            {
                var words = HoldOf(instance, holds, out var cause);
                var ready = words.Count == 0;

                if (ready)
                {
                    AnswerWhatNeedsNoAgent(instance);
                }

                Kept(_readyOf[(int)ClassOf(instance)], instance, ready);
                KeepForItsSeat(instance, ready, seat: cause is SeatOf);
                KeepAsAFixMaker(instance, waits: true);
                KeepAsSmall(instance, ready && _classes.Holds.WordOf(ClassOf(instance)) is null);

                // Held by its class's word alone: it stays in its queue, parked, its record saying no word of its own - what
                // holds it is said once for every step it holds - and it may not start; asked again as that word turns. One
                // the hold of a plan update may hold is filed by whether the scope the hold was last placed over covers it:
                // the hold holds every other ready step whole, asked again only where it comes to be placed over another.
                var gated = ready && _classes.Holds.WordOf(ClassOf(instance)) is not null;
                var inside = ready && !gated && _filedCover is { } cover && CoversOf(instance)(cover);
                var also = new List<object>();

                if (ready && MemberToEndOf(instance) is { } member)
                {
                    also.Add(member);
                }

                if (ready && WaitsForTheIssues(instance))
                {
                    also.Add(IssuesHold);
                }

                if (ready && WaitsForTheDisagreements(instance))
                {
                    also.Add(DisagreementsHold);
                }

                // Filed under where a redirect owed keeps it from starting (FrozenBy, which HoldOf asks Frozen by), so a
                // redirect decided asks again the steps of the names it keeps, never every step of their scope.
                Queue(instance, words, cause, also, gated, inside);
                var (frozenIn, name) = FrozenBy(instance);
                _holds.File(instance, words, cause, frozenIn?.Id ?? string.Empty, ready ? also : null, gated, name, outside: ready && !gated && !inside, heldAs: new(ClassOf(instance), !ready && cause is HeldOn));

                if (AgentTurned(instance))
                {
                    // Held still, its words what they were: the agent its record names, read of the step it goes on with,
                    // turned as that step began, and nothing else tells it.
                    instance.Tell();
                }
            }
        }

        static void Kept(HashSet<FlowInstance> set, FlowInstance instance, bool kept)
        {
            Work.Step();
            _ = kept ? set.Add(instance) : set.Remove(instance);
        }
    }

    /// <summary>
    /// What is done with how many steps each asking of what holds them asks (<see cref="AskTheHeld"/>), which the count of a
    /// walk leaves out (<see cref="WalkCounted"/>): nothing, save where a test holds a turn of the run - a failure beginning to
    /// end it, the always phase, the hold of a plan update - to ask again the steps that turn holds alone, never every step
    /// kept, and none at all as the hold rises or lifts over what it covered before (<see cref="HoldTurned"/>). Null for
    /// nothing; given as the coordinator is made, never changed after.
    /// </summary>
    internal Action<int>? HeldAsked { get; init; }

    /// <summary>
    /// What the hold of a plan update covered where it was last placed (<see cref="FlowWaitHold.Covers"/>): every ready step
    /// is filed by whether it covers it (<see cref="AskTheHeld"/>), so the hold holds the others whole as it rises and lifts,
    /// and the steps are filed again only where it comes to be placed over another scope or loop. Null before any hold.
    /// </summary>
    private FlowWaitHold? _filedCover;

    /// <summary>
    /// Has the steps asked again whose answer what turned between <paramref name="was"/> and <paramref name="now"/> may turn:
    /// the steps of each class whose word turned, or of every class where the hold of a plan update comes to be placed over
    /// another scope or loop than the steps were filed by (<see cref="_filedCover"/>), that their own causes hold on nothing
    /// (<see cref="_readyOf"/>); never a step held by a cause of its own, whose record says that cause however its class is
    /// held, nor every step kept - and none as the hold rises or lifts over what it covered before, whether the run is held
    /// for another planning step or a failure beginning to end it lifts it (<see cref="HeldClasses.Holding"/>,
    /// <see cref="HoldTurned"/>). Where the always phase began while a failure ends the run, or a failure began to end it in
    /// the always phase, what an always step depends on is read anew by the schedule for the always steps alone
    /// (<see cref="FlowSchedule.Stopped"/>, <see cref="FlowSchedule.PhaseBegan"/>), which asks again each step whose
    /// dependency it turned: linear in what turned.
    /// </summary>
    /// <param name="was">What held the classes as the walk before read it.</param>
    /// <param name="now">What holds them now.</param>
    private void GatesTurned(HeldClasses was, HeldClasses now)
    {
        var placed = now.Holding is not null && now.Cover is { } cover
            && (_filedCover is not { } filed || !string.Equals(filed.Scope, cover.Scope, StringComparison.Ordinal) || !string.Equals(filed.Loop, cover.Loop, StringComparison.Ordinal));

        if (placed)
        {
            _filedCover = now.Cover;
        }

        foreach (var kind in FlowWaitClasses.All)
        {
            if (placed || !string.Equals(was.Holds.WordOf(kind), now.Holds.WordOf(kind), StringComparison.Ordinal))
            {
                foreach (var step in Work.Each(_readyOf[(int)kind]))
                {
                    _holds.Track(step, kept: true);
                }
            }
        }
    }

    /// <summary>
    /// Has the hold of a plan update stand or lift over every ready step it does not cover whole, as the classes now read
    /// say (<see cref="HoldStanding"/>), none of them asked again (<see cref="FlowHolds{TStep}.Hold"/>): the walk takes the
    /// steps it covers alone while it stands (<see cref="WalkedQueues"/>). As it rises, each step it holds that no walk weighed
    /// where it was put says so no more - it is held, as a parked one is - and each that was to be drawn is held back to be
    /// drawn as it lifts; as it lifts, each so held back is drawn by the pass that lifts it, and the run's records say the
    /// steps it let out were not weighed until the next walk, as they say of any step let out (<see cref="_letOut"/>). Costs
    /// what was put or freed since, never the steps it holds.
    /// </summary>
    private void HoldTurned()
    {
        var holding = HoldStanding is not null;

        if (holding == _holds.Holding)
        {
            return;
        }

        var lifted = _holds.Hold(holding);

        if (holding)
        {
            foreach (var step in Work.Each(_unweighed.Where(HeldOutside).ToList()))
            {
                _ = _unweighed.Remove(step);
                _ = _wordsTurned.Add(step);
            }

            foreach (var step in Work.Each(_undrawn.Where(HeldOutside).ToList()))
            {
                _ = _undrawn.Remove(step);
                _holds.HoldBack(step);
            }

            return;
        }

        _letOut |= Queued.Count - Queued.ParkedCount + _oneByOne.Count > HeldQueued.Count + _heldOneByOne.Count;

        foreach (var step in Work.Each(lifted))
        {
            if (step is { State: FlowInstanceState.NotStarted, DrawnIn: 0 } && _holds.IsReady(step))
            {
                _ = _undrawn.Add(step);
            }
        }
    }

    /// <summary>The class of <paramref name="instance"/> (<see cref="FlowWaitClasses.Of"/>), as it was made.</summary>
    private static FlowWaitClass ClassOf(FlowInstance instance) => FlowWaitClasses.Of(instance.IsAlways, instance.Step.Type);

    /// <summary>
    /// What holds <paramref name="instance"/>, one its own causes hold on nothing, before room is asked, as the walk read the
    /// classes and the hold as it began (<see cref="AskTheHeld"/>): the word of its class
    /// (<see cref="FlowClassHolds.WordOf"/>) - a hard stop or a pause under way, the always phase not begun or an issue's work
    /// beside it for an always step, a stopping run for any other -, else the hold of a plan update being planned: nothing
    /// starts outside what it covers (<see cref="InHeldScope"/>) - no ready step, no retry that was waiting, no handler and no
    /// redirect; what is in flight is not touched, and the planning step itself is inside, admitted ahead of everything else.
    /// A run a failure is ending starts its always steps alone, however it went, and plans nothing more: they never wait for a
    /// plan only the session that goes on makes. Null where neither holds it.
    /// </summary>
    /// <param name="instance">A step not started.</param>
    private string? GateOf(FlowInstance instance)
        => _classes.Holds.WordOf(ClassOf(instance)) ?? (HoldStanding is { } hold && !CoversOf(instance)(hold) ? hold.Word : null);

    /// <summary>The hold of the plan update the run is held for, as it holds the run's steps (<see cref="FlowWaitHold"/>): null where none holds, and while a failure ends the run.</summary>
    private FlowWaitHold? HoldStanding
        => _classes.Holding is null ? null : _classes.Cover;

    /// <summary>What the hold for <paramref name="planner"/> covers, and its word: the scope it plans in, and that scope's loop's every iteration. Made once as the run is held for it (<see cref="_heldCover"/>).</summary>
    private static FlowWaitHold? CoverOf(FlowInstance planner)
        => planner.DeclaredScope is { } held ? new FlowWaitHold(held.Id, held.LoopOf?.Id, FlowWaits.Hold(planner.Spelling)) : null;

    /// <summary>
    /// What a reader is told <paramref name="instance"/> waits on where its own causes say <paramref name="own"/>, as the classes
    /// and the hold stand as the last walk read them (<see cref="FlowWaitsStanding.Said"/>): for what shows the walk's words to a
    /// look at every step that waits, and for what a session's last walk fails a step for.
    /// </summary>
    private IReadOnlyList<string> Shown(FlowInstance instance, IReadOnlyList<string> own)
        => instance is { State: FlowInstanceState.NotStarted, Step.IsGroup: false }
            ? FlowWaitsStanding.Said(_classes.Holds.WordOf(ClassOf(instance)), HoldStanding, CoversOf(instance), own)
            : own;

    /// <summary>Whether a hold covers the scope <paramref name="instance"/> is declared in: one declared in none is never held by one (<see cref="FlowWaitHold.CoversStep"/>).</summary>
    private Func<FlowWaitHold, bool> CoversOf(FlowInstance instance)
        => hold => instance.DeclaredScope is null || hold.CoversStep(instance.Id, instance.Step.Type, instance.RaisedBy?.Id, _ids);

    /// <summary>
    /// <paramref name="instance"/>'s measure settled at <paramref name="at"/> with what it waits on now, <paramref name="words"/>,
    /// or - where the walk does not decide it - the queue numbered <paramref name="queue"/> it waits in: a step that has not
    /// started, its own wait, or its queue's where it was last settled waiting in one (<see cref="_looseIn"/>), split by the
    /// turns since it opened (<see cref="FlowWaitsStanding.Settled"/>); any other as its words say (<see cref="FlowStepMeasure.Waiting"/>).
    /// Null where the run has not drawn it.
    /// </summary>
    private FlowStepMeasure? Settled(FlowInstance instance, IReadOnlyList<string> words, DateTimeOffset at, int? queue = null)
        => instance.Measure is not { } measure ? null
            : instance is { State: FlowInstanceState.NotStarted, Step.IsGroup: false }
                ? _waits.Settled(measure, ClassOf(instance), CoversOf(instance), words, at, (_looseIn.TryGetValue(instance, out var was) ? LooseAs(instance, was.Queue, was.Own) : null), LooseOf(instance, queue))
            : measure.Waiting(words, at);

    /// <summary>
    /// Settles <paramref name="instance"/>'s measure as <see cref="Settled"/> does, and keeps the queue it waits in where it
    /// waits in one the walk did not decide it in, so the next settling splits its wait by that queue's turns; nothing where
    /// the run has not drawn it.
    /// </summary>
    private void SettleMeasure(FlowInstance instance, IReadOnlyList<string> words, DateTimeOffset at, int? queue = null)
    {
        if (instance.Measure is null)
        {
            return;
        }

        instance.Measure = Settled(instance, words, at, queue);

        if (queue is { } number && instance is { State: FlowInstanceState.NotStarted, Step.IsGroup: false })
        {
            _looseIn[instance] = (number, OwnTreeOf(instance));
        }
        else
        {
            _ = _looseIn.Remove(instance);
        }
    }

    /// <summary>
    /// What <paramref name="instance"/> waits on to end before it, where it is a visit a plan update raised that goes on with
    /// another member's work (<see cref="ToEndBefore"/>): that member of its scope, under its name; null for every other step.
    /// </summary>
    private static HeldOn? MemberToEndOf(FlowInstance instance)
        => instance is { RaisedByUpdate: not null, Step.Resume: { } resumed, DeclaredScope: { } scope }
            && !string.Equals(resumed, instance.Step.Name, StringComparison.Ordinal)
                ? new HeldOn(scope, resumed, Own: false)
                : null;

    /// <summary>
    /// Told as anything of <paramref name="instance"/> that drawing and ending read changed (<see cref="FlowSchedule.Turned(FlowInstance)"/>):
    /// a step not started is kept to be asked again, any other let go; one that works on an issue the run found is counted
    /// where it waits or runs, and each step in a visit of the recovery counted anew where what the visit was taken for
    /// turned; a loop's steps held on it, and every step held in its newest iteration where it decides at a step, are asked
    /// again.
    /// </summary>
    /// <param name="instance">An instance of the run.</param>
    private void HeldStepTurned(FlowInstance instance)
    {
        var waits = instance is { State: FlowInstanceState.NotStarted, Step.IsGroup: false };
        TrackHeld(instance, waits);
        FixesTurned(instance);
        SettlingTurned(instance);
        MendersTurned(instance);
        _holds.Release(instance);

        if (instance.Step.Repeat?.DecideAfter is not null
            && instance.Children.Count > 0
            && (!_loopAsked.TryGetValue(instance, out var asked) || !string.Equals(asked, instance.WaitingQuestion, StringComparison.Ordinal)))
        {
            _loopAsked[instance] = instance.WaitingQuestion;
            AskAgainWithin(instance.Children[^1]);
        }
    }

    /// <summary>
    /// Told as <paramref name="instance"/> turned: counts it as work on an issue the run found where it waits or runs
    /// (<see cref="IssueWorkOf"/>), and, where it is a visit of the recovery whose source turned to a triage that sent its
    /// issue to fix, or from one, each step in it, which reads that of the visit around it (<see cref="SettlesAnIssue"/>): a
    /// session that takes a run up places every record before it gives each visit its source, so the steps of one were
    /// counted as they were placed for no issue's. Each visit's steps are gone over once for each such turn, never as
    /// anything else of the visit turns.
    /// </summary>
    /// <param name="instance">An instance of the run.</param>
    private void SettlingTurned(FlowInstance instance)
    {
        Counted(instance);

        if (IsRecovery(instance)
            && (instance.RaisedBy is { } source && IssueSentToFix(source) is not null ? _fixesAnIssue.Add(instance) : _fixesAnIssue.Remove(instance))
            && instance.OwnScope is { } visit)
        {
            foreach (var step in Work.Each(StepsWithin(visit)))
            {
                Counted(step);
            }
        }

        void Counted(FlowInstance step)
        {
            var settles = step is { Step.IsGroup: false, IsAlways: false } && SettlesAnIssue(step);
            _holds.Mark(step, settles && step is { State: FlowInstanceState.NotStarted, WaitingQuestion: null });
            _ = settles && step.State is FlowInstanceState.Running ? _settlingRuns.Add(step) : _settlingRuns.Remove(step);
        }
    }

    /// <summary>
    /// Told as what <paramref name="scope"/> holds under <paramref name="name"/> turned: the steps held on that member are
    /// asked again; and where the scope is an iteration of a loop that decides at a step and what it decided turned, the
    /// steps the loop holds and every step held within the iteration.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="name">The member's name.</param>
    private void HeldMemberTurned(Scope scope, string name)
    {
        _holds.Release(new HeldOn(scope, name, Own: false));

        if (scope.LoopOf is { Step.Repeat.DecideAfter: not null } loop
            && (DecisionOf(loop, scope), AskedAtItsBound(loop, scope)?.WaitingQuestion) is var decided
            && (!_decidedAt.TryGetValue(scope, out var was) || was != decided))
        {
            _decidedAt[scope] = decided;
            _holds.Release(loop);
            AskAgainWithin(scope);
        }
    }

    /// <summary>Told as what a dependency named <paramref name="name"/> in <paramref name="scope"/> means to it turned: the step of that name is asked again, whatever it is held on, for one drawn may wait on a dependency anew - an issue stops that one, which was over before.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="name">The dependent's own name.</param>
    private void HeldDependencyTurned(Scope scope, string name)
    {
        _holds.Release(new HeldOn(scope, name, Own: true));
        _holds.Again(scope.Id, [name]);
    }

    /// <summary>
    /// Told as <paramref name="scope"/>, or a group it is of, changed: where what every step of it asks turned - the plan update
    /// that brings it to rest, or its work item's kind - the steps held on its ending, and every step held within it, are
    /// asked again; else nothing, for a group's every change tells its scopes.
    /// </summary>
    /// <param name="scope">The scope.</param>
    private void HeldScopeTurned(Scope scope)
    {
        var now = (scope.EndingFor, scope.WorkItemKind);

        if (_scopeAsked.TryGetValue(scope, out var was) ? was == now : now == default)
        {
            return;
        }

        _scopeAsked[scope] = now;
        _holds.Release(scope);

        // An item a plan update brings to rest mends nothing for another any more.
        _holds.Release(new MendedIn(scope));
        AskAgainWithin(scope);
    }

    /// <summary>Has every step held in <paramref name="scope"/>, or in a scope of a group nested in it at any depth, asked again.</summary>
    private void AskAgainWithin(Scope scope)
    {
        foreach (var within in ScopesWithin(scope))
        {
            _holds.Again(within.Id);
        }
    }

    /// <summary>
    /// Every step that has not started, in the one order of them (<see cref="FlowAdmissionOrder"/>), with what <paramref name="walk"/>
    /// said of those it asked and what holds each other, as a reader is told it - what holds its class or the run first
    /// (<see cref="Shown"/>): for what goes through every step that waits - a test's look at a walk, a session's last walk
    /// over what is stalled - never for a walk itself.
    /// </summary>
    /// <param name="walk">An admission walk just made.</param>
    /// <param name="shown">Whether each says what a reader is told; false for each step's own words, which its measure keeps.</param>
    private List<Admission> WholeWalk(QueueWalk walk, bool shown = true)
        => WholeWalk(walk, FlowWaitClasses.All, _holds.Held, shown);

    /// <summary>As <see cref="WholeWalk(QueueWalk, bool)"/>, of the ready steps of the classes <paramref name="kinds"/>, and the steps held under a cause <paramref name="held"/>, alone, beside those the walk decided.</summary>
    private List<Admission> WholeWalk(QueueWalk walk, IEnumerable<FlowWaitClass> kinds, IEnumerable<(FlowInstance Step, IReadOnlyList<string> Words)> held, bool shown = true)
        => [.. walk.Said.Concat(walk.Undecided(kinds)).Concat(held.Select(waiting => new Admission(waiting.Step, [], waiting.Words)))
            .Select(decision => decision.Starts || !shown ? decision : decision with { WaitsOn = Shown(decision.Instance, decision.WaitsOn) })
            .OrderBy(decision => decision.Instance, FlowAdmissionOrder.Steps)];
}
