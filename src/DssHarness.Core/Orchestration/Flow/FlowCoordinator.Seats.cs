namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The seats of <c>maxOpenAgents</c> - the run's, or a use's own: each open agent takes one, save one that is paused. An agent
/// is paused where its work stands still for an older issue - nothing in it runs or is ready to, and a step in it, or in the
/// work item it was made in, is stopped by one - and where the visit of the recovery it was made in is over, for nobody works in
/// it any more. It keeps its worktree and its conversation, and leaves its seat; a step that is to run in it takes one first. A
/// seat goes to the fix a stopped step waits for, then to the paused agents whose step is to run on, in the order they were
/// paused, then to new work. No run stands still over them: where nothing runs at all and one of the first two waits for a seat,
/// the idle agent made last gives its own up (<see cref="LetASeatGo"/>). A paused agent says what it waits for in its step's own
/// record (<see cref="FlowInstance.PausedFor"/>), which a session that takes the run up reads; no count is kept beside it.
/// </summary>
public sealed partial class FlowCoordinator
{
    /// <summary>What a step waits at for a seat (<see cref="FlowHolds{TStep}"/>): the agent it works in, by name, or, for the agent of a fix still to be made, its own step's id.</summary>
    /// <param name="Of">The agent's name, or the step's id.</param>
    private readonly record struct SeatOf(string Of);

    /// <summary>How an instance bears on the seats: whether it runs, whether an issue stops it and in what words it waits for that, and whether it is a visit of the recovery that is over; with the agent it works in.</summary>
    private readonly record struct Bears(bool Runs, bool Stopped, string? Waits, bool Over, string? Agent);

    /// <summary>What each instance was last counted as, where it bears on a seat.</summary>
    private readonly Dictionary<FlowInstance, Bears> _bears = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many steps run in each agent.</summary>
    private readonly Dictionary<string, int> _runsIn = new(StringComparer.Ordinal);

    /// <summary>The steps ready to run in each agent, waiting on nothing but room.</summary>
    private readonly Dictionary<string, HashSet<FlowInstance>> _readyIn = new(StringComparer.Ordinal);

    /// <summary>The agent each step ready to run is kept under (<see cref="_readyIn"/>).</summary>
    private readonly Dictionary<FlowInstance, string> _readyUnder = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps an issue stops, by the agent each works in, and by each scope around it but the flow's top.</summary>
    private readonly Dictionary<object, FlowMadeOrder.Stored> _stoppedAt = [];

    /// <summary>The steps whose agent is open, by the scope that made it.</summary>
    private readonly Dictionary<Scope, FlowMadeOrder.Stored> _opensIn = new(ReferenceEqualityComparer.Instance);

    /// <summary>A pool of seats: that of the use whose own <c>maxOpenAgents</c> it is, or the run's, where there is none.</summary>
    private readonly record struct SeatPool(FlowScope.Placed? Use);

    /// <summary>
    /// A part of a pool's line that is held whole or not at all (<see cref="GateOf"/>): the steps of one class, inside what the hold of
    /// a plan update covers or not.
    /// </summary>
    private readonly record struct LinePart(FlowWaitClass Class, bool Inside);

    /// <summary>
    /// Where a step stands in its pool's line: the fix a stopped step waits for first, then the paused agents by when each was paused,
    /// then admission's order. Taken as it is put there, and put anew as what it reads turns.
    /// </summary>
    private readonly record struct InLine(int Rank, long PausedAt, FlowAdmissionOrder Order, FlowInstance Step) : IComparable<InLine>
    {
        /// <inheritdoc/>
        public int CompareTo(InLine other)
            => Rank.CompareTo(other.Rank) is var rank && rank != 0 ? rank
                : PausedAt.CompareTo(other.PausedAt) is var paused && paused != 0 ? paused
                : Order.CompareTo(other.Order) is var order && order != 0 ? order
                : Step.MadeAt.CompareTo(other.Step.MadeAt);
    }

    /// <summary>Those of them that hold a seat while no step runs in the agent or is ready to, by the scope: the ones to be paused as an issue comes to stop a step there (<see cref="IdleTurned"/>).</summary>
    private readonly Dictionary<Scope, FlowMadeOrder.Stored> _idleIn = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps that wait for a seat they are to have before new work (<see cref="SeatFor"/>), by the pool, each part of its line in order: a walk looks at the first of each alone.</summary>
    private readonly Dictionary<SeatPool, Dictionary<LinePart, SortedSet<InLine>>> _seatLines = [];

    /// <summary>Where each step that waits for a seat stands (<see cref="_seatLines"/>).</summary>
    private readonly Dictionary<FlowInstance, (SeatPool Pool, LinePart Part, InLine At)> _seatLine = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the hold of a plan update covered as the lines were last parted by it; null before any hold.</summary>
    private FlowWaitHold? _lineCover;

    /// <summary>The steps whose agent is open and holds a seat, by the pool it counts in (<see cref="OpenAgents.Counted"/>).</summary>
    private readonly Dictionary<SeatPool, FlowMadeOrder.Stored> _seatedIn = [];

    /// <summary>The steps not started that make an agent for the fix of an older issue, or wait for a seat in its visit, by the triage whose issue it is: where each stands turns with whether a step waits for that fix (<see cref="CountWhoWaits"/>).</summary>
    private readonly Dictionary<FlowInstance, HashSet<FlowInstance>> _fixMakers = new(ReferenceEqualityComparer.Instance);

    /// <summary>For each issue that stops a step and may yet be fixed: the triage whose fix it goes with, itself where it goes with none.</summary>
    private readonly Dictionary<FlowInstance, FlowInstance> _waitedFor = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many of those each triage's fix is waited for by (<see cref="_waitedFor"/>): its own issue, and each that goes with it.</summary>
    private readonly Dictionary<FlowInstance, int> _waitFor = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps whose open agent may have come to stand still, or have what it waits for said anew, since they were last judged.</summary>
    private readonly HashSet<FlowInstance> _restTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps whose agent was paused, or took a seat again, since the run's events last said so (<see cref="TellTheSeats"/>).</summary>
    private readonly HashSet<FlowInstance> _seatsUntold = new(ReferenceEqualityComparer.Instance);

    /// <summary>How many agents were paused, so each knows when: the order they go on in.</summary>
    private long _paused;

    /// <summary>Told as anything of <paramref name="instance"/> changes: keeps what of it bears on the seats, and which agents are judged again for it.</summary>
    /// <param name="instance">An instance of the run.</param>
    private void SeatsTurned(FlowInstance instance)
    {
        var group = instance.Step.IsGroup;
        var stopped = !group && instance.StoppedByAnIssue;
        var now = new Bears(
            !group && instance.State == FlowInstanceState.Running,
            stopped,
            stopped ? instance.WaitsForIssues : null,
            instance.IsRecoveryVisit && VisitIsOver(instance),
            group ? null : instance.WorksIn);
        var was = _bears.GetValueOrDefault(instance);

        if (now == was)
        {
            return;
        }

        if (now == default)
        {
            _ = _bears.Remove(instance);
        }
        else
        {
            _bears[instance] = now;
        }

        if ((was.Runs, was.Agent) != (now.Runs, now.Agent))
        {
            if (was is { Runs: true, Agent: { } left } && --_runsIn[left] == 0)
            {
                _ = _runsIn.Remove(left);
                IdleTurned(_agentsOpen.HolderOf(left));
            }

            if (now is { Runs: true, Agent: { } into })
            {
                _runsIn[into] = _runsIn.GetValueOrDefault(into) + 1;
                IdleTurned(_agentsOpen.HolderOf(into));
            }
        }

        if (was.Stopped || now.Stopped)
        {
            if (was is { Stopped: true, Agent: { } worked } && (!now.Stopped || worked != now.Agent))
            {
                _ = Stops(worked, instance, stops: false);
            }

            if (now is { Stopped: true, Agent: { } works })
            {
                _ = Stops(works, instance, stops: true);
            }

            if (was.Stopped != now.Stopped)
            {
                for (var scope = instance.DeclaredScope; scope is { Parent: not null }; scope = scope.Parent)
                {
                    // The idle agents made there are paused as the first step is stopped there, and stay so, saying the group and
                    // no step of it, till a step is to run in them: none is judged for a stop that pauses it no more, nor as the
                    // last step stopped goes on.
                    if (Stops(scope, instance, now.Stopped) && now.Stopped)
                    {
                        JudgeAgain(_idleIn.GetValueOrDefault(scope));
                    }
                }

                foreach (var issue in Work.Each(_kept.Stopping(instance)))
                {
                    CountWhoWaits(issue);
                }
            }
        }

        foreach (var agent in new[] { was.Agent, now.Agent }.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            JudgeAgain(_agentsOpen.HolderOf(agent));
        }

        if (now.Over && !was.Over)
        {
            foreach (var scope in ScopesUnder(instance))
            {
                JudgeAgain(_opensIn.GetValueOrDefault(scope));
            }
        }

        // Whether that is the first stopped there, or was the last.
        bool Stops(object at, FlowInstance step, bool stops)
        {
            Work.Step();
            var any = _stoppedAt.TryGetValue(at, out var kept);

            if (stops)
            {
                (kept ??= _stoppedAt[at] = new()).Put(step);
                return !any;
            }

            kept?.TakeOut(step);
            return kept is { Count: 0 } && _stoppedAt.Remove(at);
        }
    }

    /// <summary>Told as <paramref name="holder"/>'s agent is opened or closed, takes a seat or leaves it, or comes to be worked in or no more: keeps whether it is idle in a seat (<see cref="_idleIn"/>).</summary>
    private void IdleTurned(FlowInstance? holder)
    {
        Work.Step();

        if (holder is not { Made: { } agent, DeclaredScope: { Parent: not null } scope })
        {
            return;
        }

        if (_agentsOpen.Holds(holder) && holder.PausedFor is null && !_runsIn.ContainsKey(agent) && !_readyIn.ContainsKey(agent))
        {
            (_idleIn.TryGetValue(scope, out var kept) ? kept : _idleIn[scope] = new()).Put(holder);
        }
        else if (_idleIn.TryGetValue(scope, out var held))
        {
            held.TakeOut(holder);

            if (held.Count == 0)
            {
                _ = _idleIn.Remove(scope);
            }
        }
    }

    /// <summary>Keeps each of <paramref name="holders"/>, steps whose agent is open, to be judged at the next walk (<see cref="JudgeTheSeats"/>).</summary>
    private void JudgeAgain(params IEnumerable<FlowInstance?>? holders)
    {
        foreach (var holder in Work.Each(holders?.OfType<FlowInstance>() ?? []))
        {
            _ = _restTurned.Add(holder);
        }
    }

    /// <summary>Whether <paramref name="visit"/>, of the recovery, is over for good: it ended, and no session goes on with it.</summary>
    private static bool VisitIsOver(FlowInstance visit) => FlowInstance.HasEnded(visit.State) && !MayStillGoOn(visit);

    /// <summary>Told as <paramref name="holder"/> comes to hold its agent open, or no longer does: the agents of each scope are kept, and it takes its seat or gives it back (<see cref="OpenAgents.Counted"/>).</summary>
    private void OpenTurned(FlowInstance holder, bool open)
    {
        if (holder.DeclaredScope is not { } scope)
        {
            return;
        }

        if (open)
        {
            if (!_opensIn.TryGetValue(scope, out var kept))
            {
                _opensIn[scope] = kept = new();
            }

            kept.Put(holder);
            IdleTurned(holder);
            JudgeAgain(holder);
            return;
        }

        if (_opensIn.TryGetValue(scope, out var held))
        {
            held.TakeOut(holder);

            if (held.Count == 0)
            {
                _ = _opensIn.Remove(scope);
            }
        }

        _ = _restTurned.Remove(holder);

        if (holder.PausedFor is not null)
        {
            holder.PausedFor = null;
            Seated(holder.Made);
        }

        IdleTurned(holder);
    }

    /// <summary>Has what waited for a seat of <paramref name="of"/> - an agent's name, or a step's id - asked again: it has one, or needs none.</summary>
    private void Seated(string? of)
    {
        if (of is not null)
        {
            _holds.Release(new SeatOf(of));
        }
    }

    /// <summary>Told as the agent <paramref name="holder"/> holds open takes a seat (one) or leaves it (minus one): it counts in its pool's room, and among those a standstill may have give theirs up (<see cref="LetASeatGo"/>).</summary>
    private void SeatCounted(FlowInstance holder, int by)
    {
        var pool = PoolOf(holder);
        _room.Take(FlowUseKey.MaxOpenAgents, pool.Use, by);

        if (by > 0)
        {
            (_seatedIn.TryGetValue(pool, out var seated) ? seated : _seatedIn[pool] = new()).Put(holder);
        }
        else if (_seatedIn.TryGetValue(pool, out var held))
        {
            held.TakeOut(holder);
        }

        IdleTurned(holder);
    }

    /// <summary>The pool of seats the agent <paramref name="step"/> makes or works in counts in, by where the step is declared.</summary>
    private SeatPool PoolOf(FlowInstance step) => new(GoverningOf(step, FlowUseKey.MaxOpenAgents)?.Place);

    /// <summary>
    /// What <paramref name="step"/>, which nothing else holds, takes a seat of before it starts, where it has none: the agent it
    /// works in, where that is paused, and, for one that makes an agent for a fix a stopped step waits for
    /// (<see cref="IsForAWaitedFix"/>), its own. Null for every other: a deletion closes the agent, a take-in and a step over
    /// many agents only bring the tree of one that stands still up to date, and any other step that makes an agent takes what
    /// room is left as it starts (<see cref="CounterFull"/>).
    /// </summary>
    /// <param name="step">A step not started.</param>
    /// <param name="waited">Whether a step is of a fix a stopped step waits for; null for as the run keeps it.</param>
    private SeatOf? SeatFor(FlowInstance step, Func<FlowInstance, bool>? waited = null)
        => step.Step.Type == "create-agent"
            ? !step.HasASeat && (waited ?? IsForAWaitedFix)(step) ? new SeatOf(step.Id) : null
            : step.Step.Type != "delete-agent" && !step.Step.RaisedBySendBack && step.Targets is null
                && WorksInOf(step) is { } agent && _agentsOpen.HolderOf(agent) is { PausedFor: not null }
                    ? new SeatOf(agent)
                    : null;

    /// <summary>
    /// Whether <paramref name="step"/> is of the fix of an older issue that a step it stopped waits for: the visit's own issue, or
    /// one that was found to be the same or to have its cause. Read of what the run keeps (<see cref="CountWhoWaits"/>), in one look.
    /// </summary>
    /// <param name="step">A step of the run.</param>
    private bool IsForAWaitedFix(FlowInstance step)
    {
        JudgeWhatTurned();
        Work.Step();
        return RecoveryAround(step)?.RaisedBy is { State: FlowInstanceState.Done, Issue: not null } triage && _waitFor.ContainsKey(triage);
    }

    /// <summary>As <see cref="IsForAWaitedFix"/>, read of every triage that names the visit's issue and of nothing kept: what a test holds the kept answer to.</summary>
    /// <param name="step">A step of the run.</param>
    private bool IsForAWaitedFixAnew(FlowInstance step)
        => RecoveryAround(step)?.RaisedBy is { State: FlowInstanceState.Done, Issue: not null } triage
            && NamedAround([triage]).Append(triage).Any(issue => issue.RaisedBy is { StoppedByAnIssue: true } reporter
                && UnsettledOf(reporter).Holds(issue)
                && (ReferenceEquals(issue, triage) || ReferenceEquals(FixSourceOf(issue).Source, triage)));

    /// <summary>
    /// Keeps whether a step waits for the fix of <paramref name="issue"/>, a triage's, and which fix that is: told as the step it stops
    /// comes to be stopped or no longer is (<see cref="SeatsTurned"/>), and as the issue is judged again
    /// (<see cref="JudgeWhatTurned"/>), for whether it may yet be fixed and what it goes with turn there alone. A fix's steps are asked
    /// again whether they take a seat before new work only as the first comes to wait for it, and as the last no longer does.
    /// </summary>
    private void CountWhoWaits(FlowInstance issue)
    {
        Work.Step();
        var now = issue.RaisedBy is { StoppedByAnIssue: true } reporter && _unsettled.TryGetValue(reporter, out var left) && left.Holds(issue)
            ? FixSourceOf(issue).Source ?? issue
            : null;
        var was = _waitedFor.GetValueOrDefault(issue);

        if (ReferenceEquals(now, was))
        {
            return;
        }

        if (now is null)
        {
            _ = _waitedFor.Remove(issue);
        }
        else
        {
            _waitedFor[issue] = now;
        }

        KeepWhichFixAVisitWaitsFor(issue);

        // What it comes to wait for is counted first, so a fix it waited for already is asked nothing.
        foreach (var triage in FixesOfIt(now))
        {
            var count = _waitFor.GetValueOrDefault(triage);
            _waitFor[triage] = count + 1;

            if (count == 0)
            {
                AskItsSteps(triage);
            }
        }

        foreach (var triage in FixesOfIt(was))
        {
            if (--_waitFor[triage] == 0)
            {
                _ = _waitFor.Remove(triage);
                AskItsSteps(triage);
            }
        }

        IEnumerable<FlowInstance> FixesOfIt(FlowInstance? with)
            => with is null ? [] : ReferenceEquals(with, issue) ? [issue] : [issue, with];

        void AskItsSteps(FlowInstance triage)
        {
            foreach (var step in Work.Each(_fixMakers.GetValueOrDefault(triage) ?? []))
            {
                _holds.Track(step, kept: true);
            }
        }
    }

    /// <summary>Keeps <paramref name="step"/> among those whose place turns with who waits for the fix it is of (<see cref="_fixMakers"/>), where <paramref name="waits"/> and it is one, till it starts or is gone.</summary>
    private void KeepAsAFixMaker(FlowInstance step, bool waits)
    {
        if (RecoveryAround(step)?.RaisedBy is not { Issue: not null } triage)
        {
            return;
        }

        if (waits && (step.Step.Type == "create-agent" || _seatLine.ContainsKey(step)))
        {
            _ = (_fixMakers.TryGetValue(triage, out var kept) ? kept : _fixMakers[triage] = new(ReferenceEqualityComparer.Instance)).Add(step);
        }
        else if (_fixMakers.TryGetValue(triage, out var held) && held.Remove(step) && held.Count == 0)
        {
            _ = _fixMakers.Remove(triage);
        }
    }

    /// <summary>Keeps <paramref name="step"/>, just asked what holds it, among those ready in their agent where <paramref name="ready"/>, and in its place among those that wait for a seat where <paramref name="seat"/>.</summary>
    private void KeepForItsSeat(FlowInstance step, bool ready, bool seat)
    {
        Work.Step();
        LeaveTheLine(step);

        if (seat)
        {
            StandInLine(step);
        }

        var agent = ready ? WorksInOf(step) : null;

        if (_readyUnder.GetValueOrDefault(step) is var was && was == agent)
        {
            return;
        }

        if (was is not null)
        {
            _ = _readyUnder.Remove(step);
            _ = _readyIn[was].Remove(step);

            if (_readyIn[was].Count == 0)
            {
                _ = _readyIn.Remove(was);
                var idle = _agentsOpen.HolderOf(was);
                IdleTurned(idle);
                JudgeAgain(idle);
            }
        }

        if (agent is not null)
        {
            _readyUnder[step] = agent;
            if (!_readyIn.TryGetValue(agent, out var kept))
            {
                _readyIn[agent] = kept = new(ReferenceEqualityComparer.Instance);
                IdleTurned(_agentsOpen.HolderOf(agent));
            }

            _ = kept.Add(step);
        }
    }

    /// <summary>Puts <paramref name="step"/>, which waits for a seat, in its place in its pool's line.</summary>
    private void StandInLine(FlowInstance step)
    {
        var (pool, part) = (PoolOf(step), new LinePart(ClassOf(step), _lineCover is { } cover && CoversOf(step)(cover)));
        var at = new InLine(
            IsForAWaitedFix(step) ? 0 : 1,
            !IsForAWaitedFix(step) && WorksInOf(step) is { } agent && _agentsOpen.HolderOf(agent) is { } holder ? holder.PausedAt : 0,
            FlowAdmissionOrder.Of(step),
            step);

        if (!_seatLines.TryGetValue(pool, out var parts))
        {
            _seatLines[pool] = parts = [];
        }

        _ = (parts.TryGetValue(part, out var line) ? line : parts[part] = []).Add(at);
        _seatLine[step] = (pool, part, at);
    }

    /// <summary>Takes <paramref name="step"/> out of its pool's line, where it stands in it.</summary>
    private void LeaveTheLine(FlowInstance step)
    {
        if (_seatLine.Remove(step, out var stood))
        {
            _ = _seatLines[stood.Pool][stood.Part].Remove(stood.At);
        }
    }

    /// <summary>
    /// The first of <paramref name="pool"/>'s line that nothing but a seat holds; null where there is none: the first of each part of it
    /// that nothing holds whole, a look each, however many wait behind them or in a part that is held.
    /// </summary>
    private FlowInstance? FirstInLine(SeatPool pool)
    {
        InLine? first = null;

        foreach (var (part, line) in _seatLines[pool])
        {
            Work.Step();

            if (line.Count > 0 && _classes.Holds.WordOf(part.Class) is null && (HoldStanding is null || part.Inside)
                && line.Min is var next && (first is not { } least || next.CompareTo(least) < 0))
            {
                first = next;
            }
        }

        return first?.Step;
    }

    /// <summary>Parts the lines by what the hold of a plan update that stands covers, where they were parted by another: once as a hold comes to be placed over another scope, never as one stands or lifts.</summary>
    private void PartTheLines()
    {
        if (HoldStanding is not { } hold
            || (_lineCover is { } was && string.Equals(was.Scope, hold.Scope, StringComparison.Ordinal) && string.Equals(was.Loop, hold.Loop, StringComparison.Ordinal)))
        {
            return;
        }

        _lineCover = hold;

        foreach (var step in Work.Each(_seatLine.Keys.ToList()))
        {
            LeaveTheLine(step);
            StandInLine(step);
        }
    }

    /// <summary>Why the agent of <paramref name="holder"/> stands still, in words a person reads, where it does for an older issue, or for a visit of the recovery that is over; null where neither is.</summary>
    /// <param name="holder">A step whose agent is open.</param>
    private string? WhyItRests(FlowInstance holder)
    {
        if (RecoveryAround(holder) is { } visit && VisitIsOver(visit))
        {
            return FlowWaits.FixOver(visit.Spelling);
        }

        if (holder.Made is { } agent && _stoppedAt.GetValueOrDefault(agent)?.Oldest is { } step)
        {
            return FlowWaits.GoOn(step.Spelling, step.WaitsForIssues);
        }

        return holder.DeclaredScope is { Parent: not null } scope && _stoppedAt.ContainsKey(scope)
            ? FlowWaits.StepOf((scope.OwnGroupInstance ?? scope.GroupInstance)!.Spelling)
            : null;
    }

    /// <summary>
    /// Pauses each agent kept to be judged that stands still (<see cref="WhyItRests"/>), so its seat is free for this very walk;
    /// says anew what a paused one waits for. One a step runs in, or is ready to, stands still no more than any at work. None while
    /// something that turned of the issues is still to be settled (<see cref="SettlesFirst"/>): a step may be told stopped till then alone, as every one
    /// an issue ever stopped is as the run is taken up, and an agent paused for that would lose its seat to another.
    /// </summary>
    private void JudgeTheSeats()
    {
        if (_restTurned.Count == 0 || SettlesFirst)
        {
            return;
        }

        var turned = Work.Each(_restTurned).OrderBy(holder => holder.MadeAt).ToList();
        _restTurned.Clear();

        foreach (var holder in turned.Where(_agentsOpen.Holds))
        {
            var why = WhyItRests(holder);

            if (holder.PausedFor is not null)
            {
                holder.PausedFor = why ?? FlowWaits.ASeat;
                _weighedUntold |= _kept.Changed(holder);
            }
            else if (why is not null && holder.Made is { } agent && !_runsIn.ContainsKey(agent) && !_readyIn.ContainsKey(agent))
            {
                Pause(holder, why);
            }
        }
    }

    /// <summary>Pauses the agent of <paramref name="holder"/>: it leaves its seat, and its step's record says what it waits for.</summary>
    private void Pause(FlowInstance holder, string why)
    {
        holder.PausedFor = why;
        holder.PausedAt = ++_paused;
        _ = _seatsUntold.Add(holder);
        _agentsOpen.Counted?.Invoke(holder, -1);

        foreach (var step in Work.Each(_readyIn.GetValueOrDefault(holder.Made!)?.ToList() ?? []))
        {
            _holds.Track(step, kept: true);
        }
    }

    /// <summary>
    /// Gives each pool's free seats to the steps that are to have one before new work: those of a fix a stopped step waits for
    /// first, then those of the agents paused longest; a step what holds its class holds is passed by. It looks at the first in
    /// line for each seat it gives and once more, never at those that wait on. The step each was given for.
    /// </summary>
    private List<FlowInstance> GiveSeats()
    {
        var given = new List<FlowInstance>();

        if (_seatLine.Count == 0)
        {
            return given;
        }

        PartTheLines();

        foreach (var pool in _seatLines.Keys.ToList())
        {
            while (FirstInLine(pool) is { } step && SeatsFree(step) > 0)
            {
                // It is asked again what holds it, as is every other that waited for the seat it is given (Seated).
                LeaveTheLine(step);
                given.Add(step);

                if (step.Step.Type == "create-agent")
                {
                    step.HasASeat = true;
                    KeepInRoom(step);
                    Seated(step.Id);
                }
                else if (WorksInOf(step) is { } agent)
                {
                    if (_agentsOpen.HolderOf(agent) is { PausedFor: not null } holder)
                    {
                        holder.PausedFor = null;
                        _ = _seatsUntold.Add(holder);
                        _agentsOpen.Counted?.Invoke(holder, 1);
                    }

                    Seated(agent);
                }
            }
        }

        return given;
    }

    /// <summary>
    /// Draws each step a seat just given (<see cref="GiveSeats"/>) left nothing holding, in one place of their own in the run's order
    /// (<see cref="Draw"/>): never in that of the pass under way, whatever the walk that gave them is made for, so what the pass frees,
    /// and what the next one does, stands before or after them as it came. Costs the steps the seats freed.
    /// </summary>
    /// <param name="given">The step each seat was given for.</param>
    private void DrawWhatTheSeatsFreed(List<FlowInstance> given)
    {
        var pass = _drawing;
        _drawing = null;

        foreach (var step in Work.Each(given.SelectMany(step => step.Step.Type != "create-agent" && WorksInOf(step) is { } agent && _readyIn.TryGetValue(agent, out var ready) ? ready : [step]).Where(_undrawn.Contains).ToList()))
        {
            Draw(step);
        }

        _drawing = pass;
    }

    /// <summary>
    /// Has the run's records and events say of each agent that was paused, or took a seat again, that it was: as the walk that
    /// decided it was made, before anything is started or waited for by it.
    /// </summary>
    private void TellTheSeats()
    {
        if (_seatsUntold.Count == 0)
        {
            return;
        }

        var turned = Work.Each(_seatsUntold).OrderBy(holder => holder.MadeAt).ToList();
        _seatsUntold.Clear();

        foreach (var holder in turned.Where(_agentsOpen.Holds).Where(_kept.Changed))
        {
            Record(FlowChangeKind.Step, holder, detail: holder.PausedFor is { } waits
                ? $"its agent '{holder.Made}' is paused and holds no seat of maxOpenAgents: it waits for {waits}"
                : $"its agent '{holder.Made}' holds a seat of maxOpenAgents again, and goes on");
        }
    }

    /// <summary>How many seats of the pool <paramref name="step"/> counts in are free; below none where more are taken than there are.</summary>
    private int SeatsFree(FlowInstance step)
    {
        var governing = GoverningOf(step, FlowUseKey.MaxOpenAgents);
        return (governing?.Own.MaxOpenAgents ?? Limit().MaxOpenAgents) - _room.Taken(FlowUseKey.MaxOpenAgents, governing?.Place);
    }

    /// <summary>
    /// Where nothing runs at all and a step that is to have a seat before new work waits for one: has the agent made last of
    /// those that hold one in that pool give it up, for every one of them is idle then - so what was begun first is ended first,
    /// and no run stands still over the seats. It is paused as any is, and takes one again as a step of it is to run. Whether one did.
    /// </summary>
    private bool LetASeatGo()
    {
        if (_hardStop || _pausing || _seatLine.Count == 0)
        {
            return false;
        }

        PartTheLines();

        foreach (var step in _seatLines.Keys.Select(FirstInLine).OfType<FlowInstance>().OrderBy(step => step, FlowAdmissionOrder.Steps).ToList())
        {
            if (_seatedIn.GetValueOrDefault(PoolOf(step))?.Newest.FirstOrDefault() is { } idle)
            {
                Pause(idle, FlowWaits.SeatGivenUp);
                return true;
            }
        }

        return false;
    }
}
