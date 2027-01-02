using System.Collections;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a scope of a run tells as it changes: which steps may be drawn in it, and which group may end, are asked again of what changed alone.</summary>
internal interface IFlowScopeWatch
{
    /// <summary>Told as what <paramref name="scope"/> holds under <paramref name="name"/> is another, or that name is drawn, or to be drawn again.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="name">The name it holds a member under.</param>
    void Turned(Scope scope, string name);

    /// <summary>Told as what is asked of every step of <paramref name="scope"/> changes: the kind of its work item, or the plan update that brings it to rest.</summary>
    /// <param name="scope">The scope.</param>
    void Turned(Scope scope);

    /// <summary>Told as <paramref name="scope"/> is given another work item (<see cref="Scope.Item"/>).</summary>
    /// <param name="scope">The scope.</param>
    void ItemTurned(Scope scope);

    /// <summary>Told as the first step of <paramref name="scope"/>, at any depth and in any visit of it, began (<see cref="Scope.Begin"/>).</summary>
    /// <param name="scope">The scope.</param>
    void Began(Scope scope);
}

/// <content>
/// Which steps a round of the schedule looks at to draw them, and which open groups to end them (<see cref="FlowSchedule"/>):
/// those a change of the run may have turned since they were last looked at, so a round costs what changed and never what
/// the run holds.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>What a dependency means to a step that names it, as it stands (<see cref="Means"/>).</summary>
    private enum Dependency
    {
        /// <summary>The step waits for it.</summary>
        Waits,

        /// <summary>It is satisfied.</summary>
        Goes,

        /// <summary>It can never be satisfied: the step never runs.</summary>
        Blocks,
    }

    /// <summary>One look the schedule's round makes: at <paramref name="Step"/>, a step of <paramref name="Scope"/> to be drawn, or at the scope itself before any step of it.</summary>
    /// <param name="Scope">The scope.</param>
    /// <param name="Key">Where the look stands among all of them: the scopes as they were opened, and in each the scope's own look, then its steps as declared.</param>
    /// <param name="Step">The step; null for the scope's own look.</param>
    private readonly record struct Look(Scope Scope, (int Scope, int Step) Key, WorkflowStep? Step);

    /// <summary>
    /// Which steps the schedule is to look at to draw them, and which open groups to end them: those a change of the run
    /// since they were last looked at may have turned, so a round costs what changed and never what the run holds. It
    /// decides nothing: whether a step is drawn and whether a group ends is asked of the run, by the rules the engine has
    /// for them, at each look - so a count that is wrong can only leave a look unmade, which the tests' holder of the
    /// schedule says (the round ended with something due), never draw or end anything out of its turn.
    /// </summary>
    /// <remarks>
    /// A step not drawn is looked at once nothing it depends on keeps it any more - by the count of those that do - or one of
    /// them can never be satisfied. One a look left undrawn for another cause waits at that cause (<see cref="Park"/>), and is
    /// looked at again once the cause turns. An open group is looked at as it changes, and once no step of a scope of its is
    /// left to draw and none is at work; one whose work is over, and that a look did not end, is looked at in each round
    /// until it ends.
    /// </remarks>
    /// <param name="run">The run it is the schedule of.</param>
    private sealed class FlowSchedule(FlowCoordinator run) : IFlowScopeWatch
    {
        /// <summary>The scope's own look, before any step of it.</summary>
        private const int Own = -1;

        private readonly Dictionary<FlowScope.Placed, Wiring> _wirings = new(ReferenceEqualityComparer.Instance);
        private readonly List<Standing> _scopes = [];
        private readonly SortedSet<(int Scope, int Step)> _due = [];

        /// <summary>The scopes, by number, whose undrawn steps are asked of (<see cref="Undrawn()"/>).</summary>
        private readonly SortedSet<int> _drawing = [];

        /// <summary>The scopes, by number, that hold a step the schedule draws not drawn yet, whatever their visit (<see cref="Standing.Undrawn"/>): what a stop looks at again (<see cref="Stopped"/>).</summary>
        private readonly SortedSet<int> _undrawnIn = [];

        /// <summary>The scopes that declare an always step that depends on another (<see cref="Standing.AlwaysNeeds"/>): what the rest of the run coming to rest for the always steps turns (<see cref="AlwaysFreed"/>).</summary>
        private readonly List<Standing> _alwaysNeed = [];

        /// <summary>
        /// The scopes, by number, that declare an always step and whose visit was live when last told (<see cref="FlowCoordinator.ScopeLive"/>):
        /// each put as it is taken, taken out as it is told its visit is over and put again as it is told it is live, so what a
        /// session's start draws again for the always steps (<see cref="AlwaysOfLiveScopes"/>) is never looked for in a scope
        /// whose visit has ended.
        /// </summary>
        private readonly SortedSet<int> _alwaysLive = [];

        /// <summary>
        /// The item scopes of the work-item group, by number, told a change since the last session's start - taken, their
        /// kind, their ending, their visit or a member turned - whose visit was live when last told: the only scopes whose
        /// place may stand drawn for a kind their item is no more (<see cref="ItemsToLook"/>).
        /// </summary>
        private readonly SortedSet<int> _itemsTold = [];
        private readonly Dictionary<object, HashSet<(int Scope, int Step)>> _parked = new(ReferenceEqualityComparer.Instance);

        private readonly FlowMadeOrder.Stored _groups = new();
        private readonly Dictionary<FlowInstance, int> _itemsAtWork = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<FlowInstance, int> _openedIn = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<FlowInstance> _besideTheHold = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<FlowInstance, Stands> _stands = new(ReferenceEqualityComparer.Instance);
        private Wiring? _top;
        private int _walk;
        private bool _turnedAgain;

        /// <summary>The cause a step waits at for the end of a pause.</summary>
        public object Phase { get; } = new();

        /// <summary>The cause an always step not drawn yet waits at for the always phase: the always steps' list (<see cref="AnyAlwaysToDraw"/>).</summary>
        public object Always { get; } = new();

        /// <summary>
        /// Whether an always step waits at <see cref="Always"/> that its scope would draw: the always phase begins for it. One
        /// drawn since, and one its scope draws no more (<see cref="FlowCoordinator.DrawsNoMore"/>), is taken off the list,
        /// waiting nowhere: a scope that draws no more never draws it in this session - a group a redirect, a failure or a
        /// stop left never runs again, its next visit a scope of its own, and an item a plan update brings to rest draws every
        /// step it never drew skipped as it comes to rest, before it draws anything again - and a scope that draws again, a
        /// group a stop left going on in the session after it, has each of its steps looked at again as its visit turns
        /// (<see cref="Turned(Scope)"/>). Each is looked at once for each time it was put there.
        /// </summary>
        public bool AnyAlwaysToDraw()
        {
            if (!_parked.TryGetValue(Always, out var waiting))
            {
                return false;
            }

            foreach (var key in Core.Work.Each(waiting.ToList()))
            {
                var at = _scopes[key.Scope];

                if (!DrawsNoMore(at.Scope, at.Wiring.Steps[key.Step], out _))
                {
                    return true;
                }

                _ = waiting.Remove(key);
            }

            return false;
        }

        /// <summary>Takes <paramref name="scope"/>, newly opened: each step of it is drawn once what it depends on frees it.</summary>
        /// <param name="scope">The scope.</param>
        public void Take(Scope scope)
        {
            Core.Work.Step();
            scope.WatchedBy(this, _scopes.Count);
            var at = new Standing(scope, WiringOf(scope));
            _scopes.Add(at);

            // What each always step depends on, read once: what the rest of the run coming to rest for them turns.
            var needs = new SortedSet<int>();
            var always = new List<int>();

            for (var step = 0; step < at.Wiring.Steps.Count; step++)
            {
                if (IsAlways(at.Wiring.Steps[step], scope))
                {
                    always.Add(step);
                    var wired = at.Wiring.Place.Contains(step) ? at.Wiring.Place[0] : step;

                    foreach (var name in Core.Work.Each(at.Wiring.Steps[wired].DependsOn))
                    {
                        if (at.Wiring.At.TryGetValue(name, out var dependency))
                        {
                            _ = needs.Add(dependency);
                        }
                    }
                }
            }

            if (needs.Count > 0)
            {
                at.AlwaysNeeds = [.. needs];
                _alwaysNeed.Add(at);
            }

            // Put whatever its visit: the visit is linked to the scope after it is taken, and tells its own turns from then on.
            if (always.Count > 0)
            {
                at.Always = [.. always];
                _ = _alwaysLive.Add(at.Number);
            }

            if (ReferenceEquals(scope.ItemAround, scope))
            {
                _ = _itemsTold.Add(at.Number);
            }

            foreach (var name in Core.Work.Each(at.Wiring.Steps.Select(step => step.Name).Concat(scope.Members.Keys).ToList()))
            {
                Turned(scope, name);
            }

            // A scope opened adds work to its group, and ends none.
            for (var step = 0; step < at.Wiring.Steps.Count; step++)
            {
                ToDraw(at, step);
            }

            OwnLook(scope);
        }

        /// <summary>
        /// Keeps what a session's start reads of <paramref name="at"/> as it is told a change: an item scope of the work-item
        /// group among those told since the last start (<see cref="ItemsToLook"/>), and, where <paramref name="always"/> - a
        /// change of what is asked of every step of it, its visit among them - a scope that declares an always step among
        /// those whose visit is live (<see cref="AlwaysOfLiveScopes"/>); each put where its visit is live and taken out where
        /// it is over, for a visit that is live again tells it. Costs one look at the set.
        /// </summary>
        /// <param name="at">The scope told.</param>
        /// <param name="always">Whether what is asked of every step of it turned, which tells whether its visit is live.</param>
        private void Told(Standing at, bool always)
        {
            var live = ScopeLive(at.Scope);

            if (ReferenceEquals(at.Scope.ItemAround, at.Scope))
            {
                _ = live ? _itemsTold.Add(at.Number) : _itemsTold.Remove(at.Number);
            }

            if (always && at.Always.Length > 0)
            {
                _ = live ? _alwaysLive.Add(at.Number) : _alwaysLive.Remove(at.Number);
            }
        }

        /// <summary>
        /// The item scopes of the work-item group told a change since the last session's start whose visit was live when last
        /// told, in the order the run opened them, each a step (<see cref="Core.Work.Each{T}(IEnumerable{T})"/>), the list let
        /// go of: what a session's start asks whether a place of stands drawn for a kind its item is no more
        /// (<see cref="FlowCoordinator.LeaveAPlaceDrawnForAnotherKind"/>). A place drawn is drawn for its item's kind as it
        /// stands, so it stands drawn for another only where the kind turned after it - or a member, its visit or its ending
        /// turned since - which each tells; costs what the run told since that start, never every scope it opened.
        /// </summary>
        public List<Scope> ItemsToLook()
        {
            var told = Core.Work.Each(_itemsTold.ToList()).Select(number => _scopes[number].Scope).ToList();
            _itemsTold.Clear();
            return told;
        }

        /// <summary>
        /// The always steps of each scope that draws its own run (<see cref="FlowCoordinator.ScopeDraws"/>), by the scopes
        /// whose visit is live and the always steps each declares, in the order the run opened them and each declares them -
        /// each a step: what a session's start draws again where an earlier session ran it. Costs the live scopes that declare
        /// an always step and those steps, never every scope the run opened nor every step each declares; a scope found
        /// with its visit over is taken out of them.
        /// </summary>
        public List<(Scope Scope, WorkflowStep Declaration)> AlwaysOfLiveScopes()
        {
            var steps = new List<(Scope Scope, WorkflowStep Declaration)>();

            foreach (var number in Core.Work.Each(_alwaysLive.ToList()))
            {
                var at = _scopes[number];

                if (!ScopeLive(at.Scope))
                {
                    _ = _alwaysLive.Remove(number);
                    continue;
                }

                if (ScopeDraws(at.Scope))
                {
                    steps.AddRange(Core.Work.Each(at.Always).Select(step => (at.Scope, at.Wiring.Steps[step])));
                }
            }

            return steps;
        }

        /// <summary>
        /// Told as a session begins, its stop, pause and phase taken back: what they kept is looked at again, and nothing
        /// else - every other look waits at a cause that tells its own turn, and every change the session's start makes of an
        /// instance or a scope tells it as it is made. Where a stop asked between sessions, not applied yet, is carried into a
        /// session whose session before ended with a failure ending the run - the run still stopping - what a stop turns is
        /// turned (<see cref="Stopped"/>); otherwise - a stop carried after a pause among them, which the session's start
        /// applies - each look that waited for a pause's end is made again
        /// (<see cref="Phase"/>). No open group is looked at for the session's start alone: one whose work is over is looked
        /// at in each round until it ends, and every other waits at what turns it - its work, as a step of it is drawn or
        /// ends, the hold of a plan update (<see cref="HeldFor"/>) - which tells its own turn (<see cref="Looked"/>); so the
        /// groups a run leaves open, each waiting on room or at work, cost no session that turns none of them. Where the
        /// session before ended in its always phase with a failure ending the run, what each always step depends on is read
        /// anew (<see cref="AlwaysFreed"/>), for it read satisfied there. The steps kept are asked again by their class's word
        /// and the hold as the next asking reads them (<see cref="FlowCoordinator.GatesTurned"/>). Costs the looks that waited
        /// and what always steps depend on - never every scope the run opened, every group it holds open nor every step it
        /// declared, so a run of many sessions costs what each session turns.
        /// </summary>
        /// <param name="alwaysTurned">Whether the session before ended in its always phase with a failure ending the run.</param>
        public void SessionBegan(bool alwaysTurned)
        {
            if (run._stopping)
            {
                Stopped();
            }
            else
            {
                Release(Phase);
            }

            if (alwaysTurned)
            {
                AlwaysFreed();
            }
        }

        /// <summary>
        /// Told as a failure begins to end the run: every step not drawn is drawn or never runs now, whatever it depends on
        /// (<see cref="FlowCoordinator.Instantiate"/>), so each is looked at in the next round, with every look that waited at a
        /// cause, and each open group, whose work may be over with them; and where the always phase began, what each always
        /// step depends on is read anew (<see cref="AlwaysFreed"/>). The steps kept are asked again by what turned of them
        /// alone - their class's word and the hold (<see cref="FlowCoordinator.GatesTurned"/>), and an always step's
        /// dependency here. Costs the steps not drawn, the looks that waited, the open groups and what always steps depend on.
        /// </summary>
        public void Stopped()
        {
            foreach (var cause in Core.Work.Each(_parked.Keys.ToList()))
            {
                Release(cause);
            }

            foreach (var number in Core.Work.Each(_undrawnIn))
            {
                var at = _scopes[number];

                foreach (var step in Core.Work.Each(at.Undrawn))
                {
                    ToDraw(at, step, whatever: true);
                }
            }

            foreach (var group in Core.Work.Each(run._kept.Open))
            {
                ToEnd(group);
            }

            if (run._alwaysPhase)
            {
                AlwaysFreed();
            }
        }

        /// <summary>
        /// Told as the always phase begins: each always step not drawn that waited for it is looked at again
        /// (<see cref="Always"/>) - none waits at <see cref="Phase"/> for it, for a reason step waits there for a pause's end,
        /// after the phase began - and where a failure ends the run, what each always step depends on is read anew
        /// (<see cref="AlwaysFreed"/>). An always step kept is asked again as its class's word turns
        /// (<see cref="FlowCoordinator.GatesTurned"/>). Costs those steps and what always steps depend on.
        /// </summary>
        public void PhaseBegan()
        {
            Release(Always);

            if (run._stopping)
            {
                AlwaysFreed();
            }
        }

        /// <summary>
        /// Reads anew what each dependency of an always step means to it, as the rest of the run comes to rest for them - the
        /// always phase begun while a failure ends the run (<see cref="FlowCoordinator.Means"/>): each always step that waited on
        /// it is counted, looked at and asked again where that turned (<see cref="Turned(Scope, string)"/>). Costs what always
        /// steps depend on, never every step.
        /// </summary>
        private void AlwaysFreed()
        {
            foreach (var at in Core.Work.Each(_alwaysNeed))
            {
                foreach (var step in Core.Work.Each(at.AlwaysNeeds))
                {
                    Turned(at.Scope, at.Wiring.Steps[step].Name);
                }
            }
        }

        /// <inheritdoc/>
        public void Turned(Scope scope, string name)
        {
            Core.Work.Step();
            run.HeldMemberTurned(scope, name);
            run.StandingTurned(scope, name);

            if (scope.Number is not { } number)
            {
                return;
            }

            var at = _scopes[number];
            Told(at, always: false);

            if (at.Wiring.At.TryGetValue(name, out var step))
            {
                var member = scope.Members.GetValueOrDefault(name);
                var now = (Step: run.Means(member, always: false), Always: run.Means(member, always: true));
                var was = at.Means[step];

                if (now != was)
                {
                    at.Means[step] = now;

                    foreach (var dependent in Core.Work.Each(at.Wiring.Dependents[step]))
                    {
                        run.HeldDependencyTurned(scope, at.Wiring.Steps[dependent].Name);
                        var always = IsAlways(at.Wiring.Steps[dependent], scope);
                        at.Count(dependent, always ? was.Always : was.Step, -1);
                        at.Count(dependent, always ? now.Always : now.Step, 1);
                        ToDraw(at, dependent);
                    }
                }

                ToDraw(at, step);
                KeepUndrawn(at, step);

                foreach (var resumed in Core.Work.Each(at.Wiring.Resumes[step]))
                {
                    // A step whose conversation another goes on with holds its group open no more once that one is drawn (ResumedInstead).
                    Work(at, at.Wiring.Steps[resumed].Name);
                }
            }

            Work(at, name);
            KeepWrittenOff(at, name);

            if (scope.LoopOf is { Step.Repeat.DecideAfter: not null } deciding)
            {
                OwnLook(scope);
                ToEnd(deciding);
            }
        }

        /// <inheritdoc/>
        public void Turned(Scope scope)
        {
            Core.Work.Step();
            run.HeldScopeTurned(scope);
            run.EndingTurned(scope);

            if (scope.Number is not { } number)
            {
                return;
            }

            var at = _scopes[number];
            Told(at, always: true);
            Release(scope);

            for (var step = 0; step < at.Wiring.Steps.Count; step++)
            {
                ToDraw(at, step);
            }

            if (scope.GroupInstance is { TakenOutByAnUpdate: true })
            {
                // What a stop had left of the item is no session's to draw any more, so its work is over.
                foreach (var name in Core.Work.Each(at.AtWork.ToList()))
                {
                    Work(at, name);
                }
            }

            OwnLook(scope);
            GroupsOf(scope);
            Drawing(at);
        }

        /// <summary>Told as anything of <paramref name="instance"/> changes: what depends on it, what is in it and the group it is in are looked at again where how it stands changed.</summary>
        /// <param name="instance">An instance of the run.</param>
        public void Turned(FlowInstance instance)
        {
            Core.Work.Step();
            var now = Stands.Of(instance);

            if (_stands.TryGetValue(instance, out var was) && was == now)
            {
                return;
            }

            _stands[instance] = now;
            run.HeldStepTurned(instance);

            if (NameHeldBy(instance) is { } name)
            {
                Turned(instance.DeclaredScope!, name);
            }

            if (!instance.Step.IsGroup)
            {
                // What waits on a step's own question - an iteration whose deciding step is asked about - is looked at again.
                Release(instance);
                return;
            }

            if (now.State is FlowInstanceState.Running && was.State is not FlowInstanceState.Running)
            {
                _openedIn[instance] = _walk;
            }

            Release(instance);
            ToEnd(instance);

            foreach (var scope in new[] { instance.OwnScope, instance.ScopeOf }.OfType<Scope>())
            {
                Turned(scope);
            }

            if (instance.Children.Count > 0 && instance.Children[^1] is { Number: not null } newest)
            {
                OwnLook(newest);
            }
        }

        /// <summary>Told as the run is held for another planning step than it was, or for none: what waited on the hold is looked at again.</summary>
        /// <param name="was">The visit of the planning step the run was held for; null where it was held for none.</param>
        /// <param name="now">The one it is held for now; null for none.</param>
        public void HeldFor(FlowInstance? was, FlowInstance? now)
        {
            run._redirects.HoldTurned();

            foreach (var group in _besideTheHold)
            {
                ToEnd(group);
            }

            _besideTheHold.Clear();

            foreach (var scope in Core.Work.Each(ScopesAround(was).Concat(ScopesAround(now)).ToList()))
            {
                foreach (var group in GroupsIn(scope))
                {
                    if (NameHeldBy(group) is { } name)
                    {
                        Turned(group.DeclaredScope!, name);
                    }
                }

                Turned(scope);
            }
        }

        /// <summary>Told as the run no longer owes <paramref name="redirect"/>: what it kept from being drawn, and the groups of the scopes it was to reset, are looked at again.</summary>
        /// <param name="redirect">A redirect made or dropped.</param>
        public void NoLongerOwed(PendingRedirect redirect)
        {
            Release(redirect);
            run._holds.Release(redirect);

            foreach (var (scope, _) in Core.Work.Each(redirect.Set))
            {
                GroupsOverIn(scope);
            }
        }

        /// <inheritdoc/>
        public void ItemTurned(Scope scope) => run.ItemTurned(scope, changed: true);

        /// <inheritdoc/>
        public void Began(Scope scope) => run.ItemTurned(scope);

        /// <summary>Lets go of <paramref name="gone"/>, instances the run took back.</summary>
        /// <param name="gone">The instances.</param>
        public void Forget(IReadOnlySet<FlowInstance> gone)
        {
            foreach (var instance in gone)
            {
                run.TrackHeld(instance, kept: false);
                run.FixesTurned(instance, gone: true);
                _ = run._settlingRuns.Remove(instance);
                _groups.TakeOut(instance);
                _ = _stands.Remove(instance);
                _ = _openedIn.Remove(instance);
                _ = _itemsAtWork.Remove(instance);
                _ = _besideTheHold.Remove(instance);
                _ = _parked.Remove(instance);
            }
        }

        /// <summary>The next look after <paramref name="after"/> in a scope opened before <paramref name="until"/>; null where none is due.</summary>
        /// <param name="after">The look before it; null for the round's first.</param>
        /// <param name="until">How many scopes the run had opened as the round began: one opened since is looked at in the next.</param>
        public Look? Next((int Scope, int Step)? after, int until)
        {
            Core.Work.Step();
            var from = after is { } last ? (last.Scope, last.Step + 1) : (0, Own);

            if (_due.Count == 0 || _due.Max.CompareTo(from) < 0)
            {
                return null;
            }

            var key = _due.GetViewBetween(from, _due.Max).Min;

            return key.Scope < until && _scopes[key.Scope] is var at
                ? new Look(at.Scope, key, key.Step == Own ? null : at.Wiring.Steps[key.Step])
                : null;
        }

        /// <summary>Takes the own look of <paramref name="scope"/> as made, and answers the key after which its first step stands.</summary>
        /// <param name="scope">The scope a round comes to.</param>
        public (int Scope, int Step) Entered(Scope scope)
        {
            var key = (scope.Number!.Value, Own);
            _ = _due.Remove(key);
            return key;
        }

        /// <summary>Takes a look as made before it is made: due again once what it looked at turns, the look's own doing among that.</summary>
        /// <param name="look">The look.</param>
        public void Made(Look look) => _ = _due.Remove(look.Key);

        /// <summary>Has a look made, which drew nothing, due again once <paramref name="cause"/>, which keeps the step from being drawn, turns.</summary>
        /// <param name="look">The look.</param>
        /// <param name="cause">What keeps it: an instance, a scope being brought to rest, a redirect owed, <see cref="Always"/> or <see cref="Phase"/>.</param>
        public void Park(Look look, object cause) => Wait(look.Key, cause);

        /// <summary>
        /// Takes every look due in <paramref name="scope"/> as made, for a loop around it holds all that is in it: due again once
        /// <paramref name="cause"/> turns, or in the next round where what holds it is said by no one instance. Answers the key
        /// after which the next scope's looks stand.
        /// </summary>
        /// <param name="scope">The scope.</param>
        /// <param name="cause">The loop that waits for an answer; null where the scope is held otherwise.</param>
        public (int Scope, int Step) HeldWhole(Scope scope, FlowInstance? cause)
        {
            var number = scope.Number!.Value;

            if (cause is not null)
            {
                foreach (var key in Core.Work.Each(_due.GetViewBetween((number, Own), (number, int.MaxValue)).ToList()))
                {
                    _ = _due.Remove(key);
                    Wait(key, cause);
                }

                Wait((number, Own), cause);
            }
            else
            {
                OwnLook(scope);
            }

            return (number, int.MaxValue - 1);
        }

        /// <summary>Begins a walk of the open groups: one opened from here on has its turn in the next.</summary>
        public void BeginTheGroups() => _walk++;

        /// <summary>How many walks of the open groups have begun (<see cref="BeginTheGroups"/>): a group opened since the last began is opened in the next.</summary>
        public int GroupWalks => _walk;

        /// <summary>The next open group to look at after <paramref name="after"/>, in the order the run made them; null where none is.</summary>
        /// <param name="after">The one before it; null for the walk's first.</param>
        public FlowInstance? NextGroup(FlowInstance? after)
        {
            var next = GroupAfter(after, _walk - 1);
            _turnedAgain = false;
            return next;
        }

        /// <summary>
        /// The next open group after <paramref name="after"/>, in the order the run made them, that the walk of the groups
        /// begun after <paramref name="walks"/> of them looks at: one opened before that walk began - the one rule of which
        /// groups a walk looks at (<see cref="NextGroup"/>). Takes nothing as looked at. Null where none is.
        /// </summary>
        /// <param name="after">The one before it; null for the walk's first.</param>
        /// <param name="walks">How many walks of the groups had begun before it (<see cref="GroupWalks"/>).</param>
        public FlowInstance? GroupAfter(FlowInstance? after, int walks)
            => (after is null ? _groups : _groups.MadeAfter(after)).FirstOrDefault(group => _openedIn.GetValueOrDefault(group) <= walks);

        /// <summary>
        /// Takes <paramref name="group"/> as looked at: looked at again in the next round where it turned and is open still, or
        /// where its work is over and something else holds it open - save the hold of a plan update, which holds every group
        /// alike, around the planning or beside it: such a group is looked at again once the hold turns (<see cref="HeldFor"/>),
        /// never at each round the hold stands, which would cost the depth of the planning at every round; and otherwise once
        /// it turns, or the last of its work is over.
        /// A work item's own instance, which its loop's visit ends with every other item (<see cref="FlowInstance.OpensItemsIn"/>),
        /// is something else's to end: once its work is over its look waits for its work to turn again, so a list's items done
        /// one by one cost a look each, never one each per round their loop stands open.
        /// </summary>
        /// <param name="group">The group.</param>
        /// <param name="turned">Whether the look did anything.</param>
        public void Looked(FlowInstance group, bool turned)
        {
            if (group.State is not FlowInstanceState.Running)
            {
                _groups.TakeOut(group);
                return;
            }

            if (turned || _turnedAgain)
            {
                return;
            }

            if (AtWork(group) || group is { Step.ForEach: not null, OpensItemsIn: null })
            {
                _groups.TakeOut(group);
            }
            else if (run._heldPlanner is not null)
            {
                _groups.TakeOut(group);
                _ = _besideTheHold.Add(group);
            }
        }

        /// <summary>Whether a step of <paramref name="group"/> is left to draw or at work: one whose end looks at the group again.</summary>
        private bool AtWork(FlowInstance group)
            => group.Step.Repeat is not null && group.Children.Count > 0 ? AtWork(group.Children[^1])
                : _itemsAtWork.GetValueOrDefault(group) > 0
                    || new[] { group.OwnScope, group.ScopeOf }.OfType<Scope>().Any(AtWork);

        /// <summary>Whether a step of <paramref name="scope"/> is left to draw or at work.</summary>
        private bool AtWork(Scope scope) => scope.Number is { } number && _scopes[number].AtWork.Count > 0;

        /// <summary>Reads anew whether <paramref name="name"/> is work of the scope not over: a step still to be drawn that holds the group open, or a member at work.</summary>
        private void Work(Standing at, string name)
        {
            var scope = at.Scope;
            var works = scope.Members.TryGetValue(name, out var member) && !WorkOver(member, scope)
                || at.Wiring.At.TryGetValue(name, out var step) && !scope.Instantiated.Contains(name) && run.HoldsItsGroupOpen(scope, at.Wiring.Steps[step]);
            var before = at.AtWork.Count;

            if (!(works ? at.AtWork.Add(name) : at.AtWork.Remove(name)))
            {
                return;
            }

            if (scope.LoopOf is { } loop && (before == 0 || at.AtWork.Count == 0))
            {
                _itemsAtWork[loop] = _itemsAtWork.GetValueOrDefault(loop) + (works ? 1 : -1);
            }

            if (at.AtWork.Count == 0)
            {
                GroupsOverIn(scope);
            }
        }

        /// <summary>
        /// The steps <paramref name="scope"/> holds written off (<see cref="IsWrittenOff"/>), as declared: kept as each
        /// turns, so what an end, or a group put in progress again, asks of them (<see cref="DrawsAgainWhatNothingBlocks"/>) costs what is written off there, never every step of the scope.
        /// </summary>
        /// <param name="scope">A scope of the run.</param>
        public IEnumerable<FlowInstance> WrittenOff(Scope scope)
            => scope.Number is { } number && _scopes[number] is { WrittenOff.Count: > 0 } at
                ? Core.Work.Each(at.WrittenOff).Select(step => scope.Members[at.Wiring.Steps[step].Name])
                : [];

        /// <summary>Reads anew whether the scope holds <paramref name="name"/> written off (<see cref="WrittenOff"/>).</summary>
        private static void KeepWrittenOff(Standing at, string name)
        {
            if (at.Wiring.At.TryGetValue(name, out var step))
            {
                _ = at.Scope.Members.GetValueOrDefault(name) is { } member && IsWrittenOff(member)
                    ? at.WrittenOff.Add(step)
                    : at.WrittenOff.Remove(step);
            }
        }

        /// <summary>
        /// Has each open group <paramref name="scope"/> is of looked at, for something that may have held it open no longer does: a loop
        /// once the work of every item or iteration of it is over, never as each is, for its look asks each of them, so one a
        /// look for each would cost the items times over.
        /// </summary>
        private void GroupsOverIn(Scope scope)
        {
            foreach (var group in GroupsIn(scope))
            {
                if (!ReferenceEquals(group, scope.LoopOf) || _itemsAtWork.GetValueOrDefault(group) == 0)
                {
                    ToEnd(group);
                }
            }
        }

        /// <summary>Has step <paramref name="step"/> of the scope looked at, where it is to be drawn and what it depends on no longer keeps it.</summary>
        /// <param name="at">The scope.</param>
        /// <param name="step">Where the step stands in it, as declared.</param>
        /// <param name="whatever">Whether it is looked at whatever it depends on.</param>
        private void ToDraw(Standing at, int step, bool whatever = false)
        {
            // The alternatives at one place of a work item's are drawn by the first step's dependencies, and as one.
            var place = at.Wiring.Place.Contains(step) ? at.Wiring.Place : null;
            var wired = place?[0] ?? step;

            if (!whatever && !run._stopping && at.Waits[wired] > 0 && at.Blocked[wired] == 0)
            {
                return;
            }

            foreach (var one in place ?? [step])
            {
                if (at.Wiring.Scheduled[one] && !at.Scope.Instantiated.Contains(at.Wiring.Steps[one].Name))
                {
                    Core.Work.Step();
                    _ = _due.Add((at.Scope.Number!.Value, one));
                }
            }
        }

        /// <summary>
        /// Each step the schedule draws that a visit of a scope has not drawn, in a scope that may draw it now: the scopes in
        /// the order the run opened them, and in each its steps as declared - those a scope whose visit is live has not drawn,
        /// and, in one whose group's visit ended, those that run after that ending. Whether the scope draws each now is its
        /// caller's to ask (<see cref="FlowCoordinator.StillToDraw"/>), for that is the run's rule. Kept as each name is drawn
        /// or to be drawn again, and as a group's visit turns: so asking whether any is left costs what it finds, never every
        /// step the run declares in every scope it opened, at each change of the run.
        /// </summary>
        public IEnumerable<(Scope Scope, WorkflowStep Declaration)> Undrawn()
        {
            foreach (var number in _drawing)
            {
                var at = _scopes[number];

                foreach (var step in at.Undrawn)
                {
                    Core.Work.Step();
                    yield return (at.Scope, at.Wiring.Steps[step]);
                }
            }
        }

        /// <summary>Reads anew whether step <paramref name="step"/> of the scope is one the schedule draws that its visit has not drawn (<see cref="Undrawn()"/>).</summary>
        /// <param name="at">The scope.</param>
        /// <param name="step">Where the step stands in it, as declared.</param>
        private void KeepUndrawn(Standing at, int step)
        {
            var undrawn = at.Wiring.Scheduled[step] && !at.Scope.Instantiated.Contains(at.Wiring.Steps[step].Name);

            var turned = undrawn ? at.Undrawn.Add(step) : at.Undrawn.Remove(step);

            if (turned && RunsAfterItsGroup(at.Wiring.Steps[step], at.Scope))
            {
                at.UndrawnAfterTheGroup += undrawn ? 1 : -1;
            }

            if (turned && undrawn)
            {
                ToCome(at, step);
            }

            _ = at.Undrawn.Count > 0 ? _undrawnIn.Add(at.Scope.Number!.Value) : _undrawnIn.Remove(at.Scope.Number!.Value);

            Drawing(at);
        }

        /// <summary>
        /// Reads anew whether the scope is one whose undrawn steps are asked of (<see cref="Undrawn()"/>): it holds one, and its
        /// visit is live (<see cref="ScopeLive"/>), or one of them runs after its group's ending. A scope it is not draws none
        /// of them, whatever else turns, until its visit or one of its steps does - each of which reads this again.
        /// </summary>
        /// <param name="at">The scope.</param>
        private void Drawing(Standing at)
        {
            var number = at.Scope.Number!.Value;

            var live = ScopeLive(at.Scope);
            var goesOn = live && !at.Live;
            at.Live = live;

            if (at.Undrawn.Count == 0 || !live && at.UndrawnAfterTheGroup == 0)
            {
                _ = _drawing.Remove(number);
            }
            else if (_drawing.Add(number) || goesOn)
            {
                foreach (var step in Core.Work.Each(at.Undrawn))
                {
                    ToCome(at, step);
                }
            }
        }

        /// <summary>Tells the run that a step of the scope is to be drawn (<see cref="FlowCoordinator.AlwaysToCome"/>).</summary>
        private void ToCome(Standing at, int step)
            => run.AlwaysToCome(at.Scope, at.Wiring.Steps[step].Name, run.PlaceOf(at.Scope, at.Wiring.Steps[step]));

        /// <summary>Has <paramref name="scope"/> itself looked at, where it is one something is read of before its steps are drawn.</summary>
        private void OwnLook(Scope scope)
        {
            if (scope.Number is { } number && (scope.LoopOf is { Step.Repeat.DecideAfter: not null } || _scopes[number].Wiring.Place.Length > 0))
            {
                _ = _due.Add((number, Own));
            }
        }

        /// <summary>Has each open group <paramref name="scope"/> is of looked at.</summary>
        private void GroupsOf(Scope scope)
        {
            foreach (var group in GroupsIn(scope))
            {
                ToEnd(group);
            }
        }

        /// <summary>Has <paramref name="group"/> looked at, where it is open.</summary>
        private void ToEnd(FlowInstance group)
        {
            if (group.State is FlowInstanceState.Running && group.Kept is not null)
            {
                _groups.Put(group);
                _turnedAgain = true;
            }
        }

        /// <summary>Has the look at <paramref name="key"/> wait at <paramref name="cause"/>.</summary>
        private void Wait((int Scope, int Step) key, object cause)
        {
            if (!_parked.TryGetValue(cause, out var waiting))
            {
                _parked[cause] = waiting = [];
            }

            _ = waiting.Add(key);
        }

        /// <summary>Has every look that waits at <paramref name="cause"/> made again.</summary>
        private void Release(object cause)
        {
            if (_parked.Remove(cause, out var waiting))
            {
                _due.UnionWith(Core.Work.Each(waiting));
            }
        }

        /// <summary>The instances <paramref name="scope"/> is the steps of: its block's, its item's or iteration's, and the loop's that is one of.</summary>
        private static IEnumerable<FlowInstance> GroupsIn(Scope scope)
            => new[] { scope.LoopOf, scope.OwnGroupInstance, scope.GroupInstance }.OfType<FlowInstance>();

        /// <summary>The scope <paramref name="planner"/> is in, and each around it.</summary>
        private static IEnumerable<Scope> ScopesAround(FlowInstance? planner)
        {
            for (var at = planner?.DeclaredScope; at is not null; at = at.Parent)
            {
                yield return at;
            }
        }

        /// <summary>How the steps of <paramref name="scope"/> depend on one another: read once for each declared group.</summary>
        private Wiring WiringOf(Scope scope)
        {
            if (scope.Place is not { } place)
            {
                return _top ??= new Wiring(run, scope);
            }

            if (!_wirings.TryGetValue(place, out var wiring))
            {
                _wirings[place] = wiring = new Wiring(run, scope);
            }

            return wiring;
        }

        /// <summary>
        /// How an instance stands, as drawing, ending, the claims of the steps that read it (<c>ClaimsOf</c>) and what holds the
        /// always steps (<c>HeldStepTurned</c>, which counts a triage that waits as work on the run's issues) read it: what is
        /// looked at again only as one of them changes.
        /// </summary>
        /// <param name="State">How it stands.</param>
        /// <param name="Question">The question it waits on; null for none.</param>
        /// <param name="Settled">Whether its failure is settled.</param>
        /// <param name="HandledBy">What took its failure; null where nothing did.</param>
        /// <param name="Failure">Where its failure left the run; null where none did.</param>
        /// <param name="Cause">Why it never ran; null where it did.</param>
        /// <param name="EndedFor">The plan update that ended it; null where none did.</param>
        /// <param name="Fails">Whether it is a group bringing its members to an end, failed.</param>
        /// <param name="Owed">How many plan updates owe its next iteration work: the list only grows, so a change of it is one of its count.</param>
        /// <param name="Decided">What the iteration it is decided at its loop's deciding step; null where nothing was read there.</param>
        /// <param name="Raises">Where the handlers of a loop's deciding step stand, for what its ending still owes them keeps the loop from deciding: the list whole, which each change of it makes anew; null for every other step.</param>
        /// <param name="Made">The agent it made, or makes; null for none.</param>
        /// <param name="WorksIn">The agent it works in; null for none stored.</param>
        /// <param name="Triages">Whether it holds the issue it triages: given as it is raised, after the run has taken it (<c>FlowCoordinator.IsTriage</c>).</param>
        /// <param name="LeftBy">The handler whose redirect left it; null where none did: a done check a redirect left stands in its visit no more.</param>
        /// <param name="Stopped">Whether an issue stops it still, so its work is not over though it ended done (<see cref="FlowInstance.StoppedByAnIssue"/>).</param>
        /// <param name="Source">
        /// What raised it - for a visit of the recovery, the triage or the failed step whose fix it is; null for one nothing
        /// raised: given as it is raised, after the run has taken it, and read by what the issues being fixed hold
        /// (<c>FlowCoordinator.SourceTurned</c>), whose holds turn from the triage to the visit as it is made.
        /// </param>
        /// <param name="SourceAttempt">
        /// The attempt of it that did (<see cref="FlowInstance.RaisedByAttempt"/>), given after it: a step that mends a red is one of a
        /// work item's only once both are known (<c>FlowCoordinator.MendersTurned</c>).
        /// </param>
        private readonly record struct Stands(
            FlowInstanceState State,
            string? Question,
            bool Settled,
            string? HandledBy,
            FlowFailure? Failure,
            FlowNotRunCause? Cause,
            string? EndedFor,
            bool Fails,
            int Owed,
            FlowLoopDecision? Decided,
            IReadOnlyList<FlowHandlerState>? Raises,
            string? Made,
            string? WorksIn,
            bool Triages,
            string? LeftBy,
            bool Stopped,
            FlowInstance? Source,
            int SourceAttempt)
        {
            /// <summary><paramref name="instance"/> as it stands now.</summary>
            /// <param name="instance">The instance.</param>
            public static Stands Of(FlowInstance instance)
                => new(
                    instance.State,
                    instance.WaitingQuestion,
                    instance.FailureSettled,
                    instance.HandledBy,
                    instance.Failure,
                    instance.NotRunCause,
                    instance.EndedFor,
                    instance.Failing is not null,
                    instance.OwedIterationBy.Count,
                    instance.ScopeOf?.Decision,
                    instance.DeclaredScope is { LoopOf.Step.Repeat.DecideAfter: { } deciding } && string.Equals(instance.Step.Name, deciding, StringComparison.Ordinal) ? instance.Handlers : null,
                    instance.Made,
                    instance.WorksIn,
                    instance.Issue is not null,
                    instance.LeftBy,
                    instance.StoppedByAnIssue,
                    instance.RaisedBy,
                    instance.RaisedByAttempt);
        }

        /// <summary>The steps of one declared group, and which of them depend on which.</summary>
        private sealed class Wiring
        {
            /// <summary>Reads the steps <paramref name="scope"/> declares.</summary>
            /// <param name="run">The run.</param>
            /// <param name="scope">A scope of the group.</param>
            public Wiring(FlowCoordinator run, Scope scope)
            {
                Steps = run.DeclarationsOf(scope);
                Scheduled = [.. Steps.Select(step => !step.IsRaised && !run.IsPlannerOf(scope, step))];

                for (var step = 0; step < Steps.Count; step++)
                {
                    _ = At.TryAdd(Steps[step].Name, step);
                }

                Dependencies = new int[Steps.Count];
                Dependents = [.. Steps.Select(step => FlowGraph.DependentsOf(run._tree, run.PlaceOf(scope, step))
                    .Select(dependent => At.GetValueOrDefault(dependent.Name, -1))
                    .Where(dependent => dependent >= 0)
                    .ToArray())];

                foreach (var dependent in Core.Work.Each(Dependents.SelectMany(dependents => dependents)))
                {
                    Dependencies[dependent]++;
                }

                Resumes = [.. Steps.Select(step => step.Resume is { } resumed && At.TryGetValue(resumed, out var at) ? new[] { at } : [])];

                Place = run.WorkItemStepsOf(scope) is { } three ? [.. new[] { three.Add, three.Change, three.Remove }.Select(step => At[step.Name]).Distinct()] : [];
            }

            /// <summary>The steps, as declared.</summary>
            public IReadOnlyList<WorkflowStep> Steps { get; }

            /// <summary>Where each step stands among them, by its name.</summary>
            public Dictionary<string, int> At { get; } = new(StringComparer.Ordinal);

            /// <summary>Whether the schedule draws each: no handler, and none an issue, a send-back or a plan update raises.</summary>
            public bool[] Scheduled { get; }

            /// <summary>The steps that depend on each directly.</summary>
            public int[][] Dependents { get; }

            /// <summary>How many steps each depends on directly.</summary>
            public int[] Dependencies { get; }

            /// <summary>For each step, the one whose conversation it goes on with, where that one is declared beside it: whose work holds the group open until this one is drawn.</summary>
            public int[][] Resumes { get; }

            /// <summary>The alternatives at the one place of a work item's, the first the one whose dependencies and <c>when</c> draw it; empty for every group that has no such place.</summary>
            public int[] Place { get; }
        }

        /// <summary>One scope of the run as its steps are drawn.</summary>
        /// <param name="scope">The scope.</param>
        /// <param name="wiring">How its steps depend on one another.</param>
        private sealed class Standing(Scope scope, Wiring wiring)
        {
            /// <summary>The scope.</summary>
            public Scope Scope { get; } = scope;

            /// <summary>How its steps depend on one another.</summary>
            public Wiring Wiring { get; } = wiring;

            /// <summary>What each step means, as it was last read, to a step that depends on it and to an always step that does.</summary>
            public (Dependency Step, Dependency Always)[] Means { get; } = new (Dependency Step, Dependency Always)[wiring.Steps.Count];

            /// <summary>How many of those each step depends on it waits for.</summary>
            public int[] Waits { get; } = [.. wiring.Dependencies];

            /// <summary>How many of those each step depends on can never be satisfied.</summary>
            public int[] Blocked { get; } = new int[wiring.Steps.Count];

            /// <summary>The names under which work of the scope is not over.</summary>
            public HashSet<string> AtWork { get; } = new(StringComparer.Ordinal);

            /// <summary>Each step the schedule draws (<see cref="Wiring.Scheduled"/>) that this visit of the scope has not drawn, by where it stands as declared.</summary>
            public SortedSet<int> Undrawn { get; } = [];

            /// <summary>Each step the scope holds written off for a failed dependency (<see cref="FlowSchedule.WrittenOff"/>), by where it stands as declared.</summary>
            public SortedSet<int> WrittenOff { get; } = [];

            /// <summary>How many of <see cref="Undrawn"/> run after the group's ending (<see cref="RunsAfterItsGroup"/>): what a scope whose group's visit ended may still draw.</summary>
            public int UndrawnAfterTheGroup { get; set; }

            /// <summary>Whether the scope's visit was live as its undrawn steps were last read (<see cref="Drawing"/>).</summary>
            public bool Live { get; set; }

            /// <summary>The steps an always step of the scope depends on, by where each stands as declared, read once as the scope is taken: what the rest of the run coming to rest for the always steps turns (<see cref="AlwaysFreed"/>).</summary>
            public int[] AlwaysNeeds { get; set; } = [];

            /// <summary>The always steps the scope declares, by where each stands as declared, read once as the scope is taken: what a session's start draws again where an earlier session ran it (<see cref="AlwaysOfLiveScopes"/>).</summary>
            public int[] Always { get; set; } = [];

            /// <summary>Where the run opened the scope among all it opened, as its schedule took it.</summary>
            public int Number { get; } = scope.Number!.Value;

            /// <summary>Counts what one dependency of <paramref name="step"/> means to it, or takes that count back.</summary>
            public void Count(int step, Dependency means, int by)
            {
                Waits[step] += means is Dependency.Waits ? by : 0;
                Blocked[step] += means is Dependency.Blocks ? by : 0;
            }
        }
    }

    /// <summary>
    /// The redirects the run owes, in the order they were decided, each found by a scope it keeps steps of from being drawn and
    /// by one it is to reset; and those of them in turn to be made (<see cref="InTurn"/>) - every one but those the hold of the
    /// plan update under way passed over (<see cref="PassOver"/>), which are in turn again, at their places in the order, once
    /// the run is held otherwise (<see cref="HoldTurned"/>).
    /// </summary>
    /// <param name="run">The run that owes them.</param>
    private sealed class OwedRedirects(FlowCoordinator run) : IReadOnlyCollection<PendingRedirect>
    {
        /// <summary>Every one, in the order decided.</summary>
        private readonly LinkedList<PendingRedirect> _all = new();

        /// <summary>Those that keep each member of a scope from being drawn, by the scope's id and the member's name - or every member, by no name - in the order decided.</summary>
        private readonly Dictionary<(string Scope, string? Name), LinkedList<PendingRedirect>> _freezing = [];
        private readonly Dictionary<Scope, int> _resetting = new(ReferenceEqualityComparer.Instance);

        /// <summary>Those each instance decided, in the order it did.</summary>
        private readonly Dictionary<FlowInstance, LinkedList<PendingRedirect>> _by = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each that asks before it goes, by the question it asks.</summary>
        private readonly Dictionary<string, PendingRedirect> _asking = new(StringComparer.Ordinal);

        /// <summary>Those in turn to be made, in the order they were decided, each with the number it was decided by.</summary>
        private readonly LinkedList<(long Decided, PendingRedirect Redirect)> _inTurn = new();

        /// <summary>Those the hold under way passed over, in the order they were decided: the order they were passed over in.</summary>
        private readonly LinkedList<(long Decided, PendingRedirect Redirect)> _passedOver = new();

        /// <summary>Where each owed one stands: in turn, or passed over; and in each list of them, so taking one out looks for it in none.</summary>
        private readonly Dictionary<PendingRedirect, (LinkedListNode<(long Decided, PendingRedirect Redirect)> Turn, List<LinkedListNode<PendingRedirect>> Listed)> _placed = new(ReferenceEqualityComparer.Instance);

        /// <summary>The number the last was decided by, going on from the greatest a session before left owed.</summary>
        private long _decided;

        /// <summary>
        /// Every one, in the order decided, as the run's records say it: put as it is decided and as what it asks turns, so a
        /// record of them costs what turned (<see cref="RecordEntries{T}.Since"/>).
        /// </summary>
        public RecordEntries<FlowRedirectRecord> Records { get; private set; } = RecordEntries<FlowRedirectRecord>.None();

        /// <summary>Says in its record what <paramref name="redirect"/> asks now.</summary>
        private void Say(PendingRedirect redirect)
        {
            redirect.Record = redirect.Record! with { Question = redirect.Asking };
            Records = Records.Put(redirect.Record);
        }

        /// <summary>
        /// Those in turn to be made, in the order they were decided - each a step (<see cref="Core.Work.Step"/>) as it is reached,
        /// and read once: one passed over as it is read (<see cref="PassOver"/>) is behind the next, which is read as it was.
        /// </summary>
        public IEnumerable<PendingRedirect> InTurn()
        {
            for (var at = _inTurn.First; at is not null;)
            {
                var next = at.Next;
                Core.Work.Step();
                yield return at.Value.Redirect;
                at = next;
            }
        }

        /// <summary>
        /// Takes <paramref name="redirect"/>, in turn, out of turn while the run is held as it is: the hold of the plan update
        /// under way keeps it from being made, and nothing but the hold's turn changes that (<see cref="HoldTurned"/>) - so the
        /// redirects made next are looked for past it, never through it again at each round of the schedule's decisions.
        /// </summary>
        /// <param name="redirect">One of them, in turn.</param>
        public void PassOver(PendingRedirect redirect)
        {
            var node = _placed[redirect].Turn;
            _inTurn.Remove(node);
            _passedOver.AddLast(node);
        }

        /// <summary>
        /// Told, through the schedule's door for the hold (<see cref="FlowSchedule.HeldFor"/>), that the run is held for
        /// another planning step than it was, or for none: each one passed over is in turn again, at its place in the order
        /// they were decided - a step for each, and one for each in turn it is put past.
        /// </summary>
        public void HoldTurned()
        {
            var into = _inTurn.First;

            for (var back = _passedOver.First; back is not null; back = _passedOver.First)
            {
                Core.Work.Step();
                _passedOver.Remove(back);

                while (into is not null && into.Value.Decided < back.Value.Decided)
                {
                    Core.Work.Step();
                    into = into.Next;
                }

                if (into is null)
                {
                    _inTurn.AddLast(back);
                }
                else
                {
                    _inTurn.AddBefore(into, back);
                }
            }
        }

        /// <summary>The first of them that keeps <paramref name="name"/> in <paramref name="scope"/> from being drawn; null where none does: one look, however many others are owed.</summary>
        /// <param name="scope">A scope of the run.</param>
        /// <param name="name">A member's name.</param>
        public PendingRedirect? Freezing(Scope scope, string name)
        {
            Core.Work.Step();
            var named = _freezing.GetValueOrDefault((scope.Id, name))?.First;
            var whole = _freezing.GetValueOrDefault((scope.Id, null))?.First;
            return named is null || (whole is not null && Decided(whole.Value) < Decided(named.Value)) ? whole?.Value : named.Value;

            long Decided(PendingRedirect redirect) => _placed[redirect].Turn.Value.Decided;
        }

        /// <summary>Every one of them that keeps <paramref name="name"/> in <paramref name="scope"/> from being drawn (<see cref="Freezing"/>).</summary>
        /// <param name="scope">A scope of the run.</param>
        /// <param name="name">A member's name.</param>
        public IReadOnlyList<PendingRedirect> Keeping(Scope scope, string name)
        {
            Core.Work.Step();
            return [.. (_freezing.GetValueOrDefault((scope.Id, name)) ?? []).Concat(_freezing.GetValueOrDefault((scope.Id, null)) ?? []).Distinct()];
        }

        /// <summary>Has <paramref name="redirect"/>, one of them, keep <paramref name="kept"/> from starting too, till it is made or given up as the rest of what it keeps.</summary>
        /// <param name="redirect">One of them.</param>
        /// <param name="kept">A scope's id with a member's name, or none for every one of it.</param>
        public void KeepsToo(PendingRedirect redirect, IEnumerable<(string Scope, string? Name)> kept)
        {
            foreach (var (scope, name) in kept)
            {
                if (redirect.Keeps(scope, name))
                {
                    Freezes(redirect, scope, name, _placed[redirect].Listed);
                    AskedAgain(scope, name is null ? null : [name]);
                }
            }
        }

        /// <summary>Files <paramref name="redirect"/> under what it keeps from being drawn.</summary>
        private void Freezes(PendingRedirect redirect, string scope, string? name, List<LinkedListNode<PendingRedirect>> listed)
        {
            if (!_freezing.TryGetValue((scope, name), out var redirects))
            {
                _freezing[(scope, name)] = redirects = [];
            }

            listed.Add(redirects.AddLast(redirect));
        }

        /// <summary>
        /// Has the steps held for a later cause in <paramref name="scope"/> asked again, which a redirect may hold now: those of
        /// <paramref name="names"/>, or any of a scope kept whole - never every step of a scope it keeps a few names of, so
        /// each redirect decided costs what it touches, however many steps wait beside them.
        /// </summary>
        private void AskedAgain(string scope, HashSet<string>? names)
        {
            if (names is null)
            {
                run._holds.Again(scope);
            }
            else
            {
                run._holds.Again(scope, names);
            }
        }

        /// <summary>Those <paramref name="handler"/> decided, in the order it did: one look, however many others are owed.</summary>
        /// <param name="handler">An instance of the run.</param>
        public IReadOnlyCollection<PendingRedirect> By(FlowInstance handler)
        {
            Core.Work.Step();
            return _by.TryGetValue(handler, out var decided) ? decided : [];
        }

        /// <summary>The one that asks <paramref name="question"/> before it goes; null where none does: one look, however many are owed.</summary>
        /// <param name="question">A question's id.</param>
        public PendingRedirect? Asking(string question)
        {
            Core.Work.Step();
            return _asking.GetValueOrDefault(question);
        }

        /// <summary>Has <paramref name="redirect"/> ask <paramref name="question"/> before it goes: the one place one owed is given its question, as <see cref="AsksNoMore"/> is where it lets go of it.</summary>
        /// <param name="redirect">One of them, asking none.</param>
        /// <param name="question">The question's id.</param>
        public void Asks(PendingRedirect redirect, string question)
        {
            redirect.Asking = question;
            _asking[question] = redirect;
            Say(redirect);
        }

        /// <summary>The steps those that a visit of the recovery decided are to send back (<see cref="PendingRedirect.SentBack"/>), each with how many are.</summary>
        private readonly Dictionary<FlowInstance, int> _sendingBack = new(ReferenceEqualityComparer.Instance);

        /// <summary>Whether one of them is to send <paramref name="step"/> back, for what stopped it was put right.</summary>
        /// <param name="step">A visit of a step.</param>
        public bool SendsBack(FlowInstance step) => _sendingBack.ContainsKey(step);

        /// <summary>How many of them are to reset each member of each scope.</summary>
        private readonly Dictionary<(Scope Scope, string Name), int> _resettingMember = [];

        /// <summary>Whether one of them is to reset the member of <paramref name="scope"/> declared as <paramref name="name"/>.</summary>
        /// <param name="scope">A scope of the run.</param>
        /// <param name="name">The name of a step it declares.</param>
        public bool Resets(Scope scope, string name)
        {
            Core.Work.Step();
            return _resettingMember.ContainsKey((scope, name));
        }

        /// <summary>Whether one of them is to reset a step of <paramref name="scope"/>.</summary>
        /// <param name="scope">A scope of the run.</param>
        public bool Reset(Scope scope)
        {
            Core.Work.Step();
            return _resetting.GetValueOrDefault(scope) > 0;
        }

        /// <inheritdoc/>
        public int Count => _all.Count;

        /// <inheritdoc/>
        public IEnumerator<PendingRedirect> GetEnumerator() => _all.GetEnumerator();

        /// <inheritdoc/>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>Takes in <paramref name="item"/>, decided after every other.</summary>
        /// <param name="item">A redirect, not among them.</param>
        public void Add(PendingRedirect item)
        {
            if (!_by.TryGetValue(item.Handler, out var decided))
            {
                _by[item.Handler] = decided = [];
            }

            List<LinkedListNode<PendingRedirect>> listed = [_all.AddLast(item), decided.AddLast(item)];
            _decided = item.Record?.N ?? _decided + 1;
            _placed.Add(item, (_inTurn.AddLast((_decided, item)), listed));
            item.Record = (item.Record ?? run.RecordOf(item)) with { N = _decided };
            Say(item);

            if (item.SentBack is { } sentBack)
            {
                _sendingBack[sentBack] = _sendingBack.GetValueOrDefault(sentBack) + 1;
            }

            if (item.Asking is { } asks)
            {
                _asking[asks] = item;
            }

            foreach (var (scope, names) in item.Frozen)
            {
                foreach (var name in names ?? (IEnumerable<string?>)[null])
                {
                    Freezes(item, scope, name, listed);
                }

                AskedAgain(scope, names);
            }

            foreach (var (scope, declaration) in item.Set)
            {
                _resetting[scope] = _resetting.GetValueOrDefault(scope) + 1;
                _resettingMember[(scope, declaration.Name)] = _resettingMember.GetValueOrDefault((scope, declaration.Name)) + 1;

                if (scope.Parent is null && run._tree.SiblingOf(declaration.Name, null) is { } reset)
                {
                    run.MayComeAgain(reset);
                }
            }

            Tell(item);
        }

        /// <summary>
        /// Has <paramref name="redirect"/>, which asked whether it goes, ask no more: it is owed, and each visit it resets
        /// stands no more from here (<see cref="FlowCoordinator.StandsNoMoreBy"/>) - told, through the schedule's door for a
        /// member's turn, as one inserted is. The one place a redirect's question is let go of.
        /// </summary>
        /// <param name="redirect">One of them.</param>
        public void AsksNoMore(PendingRedirect redirect)
        {
            if (redirect.Asking is { } asked)
            {
                _ = _asking.Remove(asked);
            }

            redirect.Asking = null;
            Say(redirect);
            Tell(redirect);
        }

        /// <summary>
        /// Tells the schedule, through its door for a member's turn, that what <paramref name="redirect"/> resets turned: owed,
        /// it is to take each out, which stands no more from here (<see cref="FlowCoordinator.StandsNoMoreBy"/>). One asking
        /// whether it goes takes nothing out yet, and is told as it asks no more (<see cref="AsksNoMore"/>).
        /// </summary>
        /// <param name="redirect">One of them, owed or asking.</param>
        private void Tell(PendingRedirect redirect)
        {
            if (redirect.Asking is not null)
            {
                return;
            }

            foreach (var (scope, declaration) in redirect.Set)
            {
                run._schedule.Turned(scope, declaration.Name);
            }
        }

        /// <summary>Takes out <paramref name="gone"/>, made or given up: a step for each scope it touches, however many others are owed. Whether it was among them.</summary>
        /// <param name="gone">A redirect.</param>
        public bool Remove(PendingRedirect gone)
        {
            if (!_placed.Remove(gone, out var placed))
            {
                return false;
            }

            Records = Records.Without(FlowRedirectRecord.IdOf(gone.Record!.N!.Value));
            placed.Turn.List!.Remove(placed.Turn);

            foreach (var node in placed.Listed)
            {
                node.List!.Remove(node);
            }

            if (_by[gone.Handler].Count == 0)
            {
                _ = _by.Remove(gone.Handler);
            }

            if (gone.Asking is { } asked)
            {
                _ = _asking.Remove(asked);
            }

            foreach (var (scope, declaration) in gone.Set)
            {
                _resetting[scope]--;

                if (--_resettingMember[(scope, declaration.Name)] == 0)
                {
                    _ = _resettingMember.Remove((scope, declaration.Name));

                    if (scope.Parent is null && run._tree.SiblingOf(declaration.Name, null) is { } reset)
                    {
                        run.KeepsNoMore(reset);
                    }
                }
            }

            if (gone.SentBack is { } sentBack && --_sendingBack[sentBack] == 0)
            {
                _ = _sendingBack.Remove(sentBack);

                if (IsRaisedHandler(sentBack))
                {
                    // What depends on the handler waited for this (Means).
                    run._schedule.Turned(sentBack.DeclaredScope!, sentBack.HeldAs);
                }
            }

            run._schedule.NoLongerOwed(gone);
            run.NoLongerOwed(gone);
            return true;
        }
    }
}
