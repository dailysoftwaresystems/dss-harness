namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Which read-only agents of the run may have become over since the run last looked for them. Each step that made one is kept
/// under what keeps its agents (<see cref="KeeperOf"/>) and is asked of again only once that keeps them no more, told by the turn
/// that made it so: an instance's own change, an ending that waits no more, a redirect owed no more, a plan update's. A look
/// (<see cref="ReadOnlyAgentsOver"/>) so costs what turned, never every step that ever made an agent - and it asks anew all that
/// decides whether an agent is over, so what is told decides when an agent is looked at and never that it is over.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>What may keep the agents of a step that made some.</summary>
    private enum AgentKeeper
    {
        /// <summary>A step that is raised, a handler or a step of the recovery: it can be raised again while the run goes on, so nothing told ever changes it.</summary>
        Raised,

        /// <summary>A step that goes on with the agent's work: never made, or a visit of it goes on.</summary>
        Resumer,

        /// <summary>A group around such a step that goes on, for a repeat may raise one yet.</summary>
        Around,

        /// <summary>A visit at the flow's top still to be drawn again (<see cref="IsToBeDrawnAgain"/>).</summary>
        DrawnAgain,

        /// <summary>A redirect owed that resets a step of the flow's top.</summary>
        Reset,

        /// <summary>An ending yet to come that may lead a handler to send the run back (<see cref="EndingMayStillCome"/>).</summary>
        Sender,

        /// <summary>A plan update whose planning goes on with the agent's work, or a round that may raise one (<see cref="PlansAreStillToCome"/>).</summary>
        Planner,
    }

    /// <summary>What may keep an agent and stop doing so, each asked as the declared step it is told by turns (<see cref="KeepsNoMore"/>).</summary>
    private static readonly AgentKeeper[] ToldKeepers = [.. Enum.GetValues<AgentKeeper>().Where(by => by is not AgentKeeper.Raised)];

    /// <summary>The steps that made agents, by what keeps them and the declared step that is told by.</summary>
    private readonly Dictionary<(AgentKeeper By, FlowScope.Placed At), List<FlowScope.Placed>> _keptBy = [];

    /// <summary>The steps that made agents and are kept under what keeps them (<see cref="_keptBy"/>).</summary>
    private readonly HashSet<FlowScope.Placed> _makersKept = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps that made agents whose own visits are over, with what kept them gone, or never asked: what the next look asks of.</summary>
    private readonly HashSet<FlowScope.Placed> _makersToAsk = new(ReferenceEqualityComparer.Instance);

    /// <summary>For each step that made agents: those whose own visits are over (<see cref="OwnVisitsAreOver"/>), which only what goes on with them keeps.</summary>
    private readonly Dictionary<FlowScope.Placed, HashSet<string>> _agentsAtRest = new(ReferenceEqualityComparer.Instance);

    /// <summary>For each group instance - an item's or an iteration's own, never its loop's: the agents whose next visit is to be drawn in it, at any depth, for they are over once it draws none.</summary>
    private readonly Dictionary<FlowInstance, HashSet<string>> _toBeDrawnIn = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether what turns is told of: from the first look on, which takes in every agent the run held by then.</summary>
    private bool _agentsLookedAt;

    /// <summary>
    /// Whether the run goes on from where it stood, so which of its steps an issue stops is read (<see cref="GoOnWhereTheRunStood"/>):
    /// till then such a step reads as over, and no agent is looked at.
    /// </summary>
    private bool _goesOnWhereItStood;

    /// <summary>Whether a look at the agents was asked for before that, which is made once it is so.</summary>
    private bool _agentsLookOwed;

    /// <summary>
    /// Every read-only agent of the run whose work is over, as an ending settles what can still go on with it: each
    /// agent a reason step of this run made as its own, where its making step has ended past going on, nothing keeps what that
    /// step made (<see cref="KeeperOf"/>), no visit is still to be drawn that goes on in it (<see cref="GoesOnInItsNextVisit"/>),
    /// and whose deletion this run has not begun already. The run going on - not pausing, not stopping - is the ground: a run that
    /// failed, was paused or was stopped leaves every agent live for the resume. What a session's start ends before it goes on from
    /// where the run stood - a step whose answer it carries out - has the look made once it does (<see cref="_goesOnWhereItStood"/>).
    /// </summary>
    private IReadOnlyList<string> ReadOnlyAgentsOver()
    {
        if (_deleteAgent is null || StartsNothing || _hardStop)
        {
            return [];
        }

        if (!_goesOnWhereItStood)
        {
            _agentsLookOwed = true;
            return [];
        }

        if (!_agentsLookedAt)
        {
            _agentsLookedAt = true;

            foreach (var made in _kept.OwnAgents.SelectMany(own => own.Agents))
            {
                WeighTheAgent(made);
            }
        }

        List<FlowInstance> over = [];

        foreach (var maker in _makersToAsk)
        {
            Core.Work.Step();

            if (_agentsAtRest.GetValueOrDefault(maker) is not { Count: > 0 } agents)
            {
                continue;
            }

            if (KeeperOf(maker) is var (by, at))
            {
                _ = _makersKept.Add(maker);

                if (!_keptBy.TryGetValue((by, at), out var kept))
                {
                    _keptBy[(by, at)] = kept = [];
                }

                kept.Add(maker);
                continue;
            }

            over.AddRange(Core.Work.Each(agents).Select(agent => _kept.OwnVisitsOf(agent).Oldest!));
            _ = _agentsAtRest.Remove(maker);
        }

        _makersToAsk.Clear();
        return [.. over.OrderBy(made => made.MadeAt).Select(made => made.Made!)];
    }

    /// <summary>
    /// What keeps the agents <paramref name="maker"/> made, whatever its own visits do, and the declared step that is told by: a step
    /// that goes on with them - itself, a group around it, what may send the run back over it - or a plan update's planning. The last
    /// declared of the steps that go on with them is asked first, and the outermost group first, for they end last. Null where nothing does.
    /// </summary>
    /// <param name="maker">The declared step that made them.</param>
    private (AgentKeeper By, FlowScope.Placed At)? KeeperOf(FlowScope.Placed maker)
    {
        foreach (var declared in Core.Work.Each(ResumersOf(maker).Reverse()))
        {
            // A raised step - a handler, or a step of the recovery - can always be raised again while the run goes
            // on, for what would stop it is a bound the run asks a person about, and a run that asks is not going
            // on: its agent is kept for the visit that goes on with its work, the recovery's diagnose resuming
            // itself across the recovery's visits among them.
            if (declared.Step.On is not null || _tree.Recovery?.Owns(declared) == true)
            {
                return (AgentKeeper.Raised, declared);
            }

            if (Keeps(AgentKeeper.Resumer, declared))
            {
                return (AgentKeeper.Resumer, declared);
            }

            FlowScope.Placed? outermost = null;

            for (var around = declared.Parent; around is not null; around = around.Parent)
            {
                Core.Work.Step();
                outermost = Keeps(AgentKeeper.Around, around) ? around : outermost;
            }

            if (outermost is not null)
            {
                return (AgentKeeper.Around, outermost);
            }

            // With no group around it going on, one of these still to be drawn again is the newest visit of what the flow's
            // top declares: the step itself, or the outermost group around it.
            var top = Outermost(declared);

            if (Keeps(AgentKeeper.DrawnAgain, top))
            {
                return (AgentKeeper.DrawnAgain, top);
            }

            if (MayBeSentBack(top))
            {
                return Keeps(AgentKeeper.Reset, top) ? (AgentKeeper.Reset, top) : (AgentKeeper.Sender, _sentBackBy[top]);
            }
        }

        return PlannedAgain(maker) ? (AgentKeeper.Planner, PlansToldBy!) : null;
    }

    /// <summary>Whether what is told by <paramref name="at"/> keeps the agents kept under it still: a few looks, however many are.</summary>
    /// <param name="by">What keeps them.</param>
    /// <param name="at">The declared step it is told by.</param>
    private bool Keeps(AgentKeeper by, FlowScope.Placed at)
        => by switch
        {
            AgentKeeper.Raised => true,
            AgentKeeper.Resumer => _kept.VisitsOf(at).Count == 0 || _kept.GoingOn(at).Count > 0,
            AgentKeeper.Around => _kept.GoingOn(at).Count > 0,
            AgentKeeper.DrawnAgain => _kept.VisitsOf(at).Newest.FirstOrDefault() is { } newest && IsToBeDrawnAgain(newest),
            AgentKeeper.Reset => _redirects.Resets(_top, at.Name),
            AgentKeeper.Sender => EndingMayStillCome(at),
            AgentKeeper.Planner => PlansAreStillToCome(),
            _ => throw new InvalidOperationException($"'{by}' keeps no agent."),
        };

    /// <summary>The declared step a plan update's turn is told by: the loop around the work items, or the step that plans where none is; null where the flow plans none.</summary>
    private FlowScope.Placed? PlansToldBy => (_workGroup is { } group ? FlowUpdateGates.LoopAround(group) : null) ?? _planner;

    /// <summary>Told that <paramref name="instance"/> turned: its own agent, the one of the visit before it, what its step kept, and what the ending that raised it did are looked at.</summary>
    /// <param name="instance">An instance of the run.</param>
    private void AgentsTurned(FlowInstance instance)
    {
        if (!_agentsLookedAt)
        {
            return;
        }

        WeighTheAgent(instance);

        if (instance.Step.Type == "reason" && instance.DeclaredScope is { } scope && _kept.VisitsIn(scope, instance.HeldAs).JustBefore(instance) is { } before)
        {
            // What the one before was kept for may be this one.
            WeighTheAgent(before);
        }

        KeepsNoMore(instance.Place);

        if (instance.RaisedBy is { } source)
        {
            // An ending owes the raise of a handler till its visit is made.
            KeepsNoMore(source.Place);
        }

        if (_toBeDrawnIn.Remove(instance, out var waiting))
        {
            foreach (var agent in Core.Work.Each(waiting))
            {
                if (_kept.OwnVisitsOf(agent).Oldest is { } made)
                {
                    WeighTheAgent(made);
                }
            }
        }
    }

    /// <summary>
    /// Told that what <paramref name="at"/> tells of may keep no agent any more: each step kept under it is to be asked of again, once
    /// what kept it does so no more. Each thing that keeps some is asked once, however many it keeps.
    /// </summary>
    /// <param name="at">The declared step it is told by.</param>
    private void KeepsNoMore(FlowScope.Placed at)
    {
        if (_keptBy.Count == 0)
        {
            return;
        }

        foreach (var by in ToldKeepers)
        {
            if (!_keptBy.TryGetValue((by, at), out var kept) || Keeps(by, at))
            {
                continue;
            }

            _ = _keptBy.Remove((by, at));

            foreach (var maker in Core.Work.Each(kept))
            {
                _ = _makersKept.Remove(maker);
                _ = _makersToAsk.Add(maker);
            }
        }
    }

    /// <summary>
    /// Looks at the agent <paramref name="made"/> made, where it is one of a reasoning step's own that no deletion took: at rest once its
    /// own visits are over (<see cref="OwnVisitsAreOver"/>), which has the next look ask what else keeps it where nothing is known to.
    /// </summary>
    /// <param name="made">An instance of the run.</param>
    private void WeighTheAgent(FlowInstance made)
    {
        if (made is not { Made: { } agent, Step.Type: "reason" } || _kept.IsDeleted(agent))
        {
            return;
        }

        Core.Work.Step();

        if (!OwnVisitsAreOver(agent, out var drawn))
        {
            _ = _agentsAtRest.GetValueOrDefault(made.Place)?.Remove(agent);

            // The visit still to be drawn is drawn no more where the group instance it is to be drawn in, or one around that, ends: told
            // by each of them, and by no other item of the loop it is in.
            for (var scope = drawn?.DeclaredScope; scope is not null; scope = scope.Parent)
            {
                Core.Work.Step();

                if ((scope.OwnGroupInstance ?? scope.GroupInstance) is not { } around)
                {
                    continue;
                }

                if (!_toBeDrawnIn.TryGetValue(around, out var waiting))
                {
                    _toBeDrawnIn[around] = waiting = new(StringComparer.Ordinal);
                }

                _ = waiting.Add(agent);
            }

            return;
        }

        if (!_agentsAtRest.TryGetValue(made.Place, out var resting))
        {
            _agentsAtRest[made.Place] = resting = new(StringComparer.Ordinal);
        }

        _ = resting.Add(agent);

        if (!_makersKept.Contains(made.Place))
        {
            _ = _makersToAsk.Add(made.Place);
        }
    }

    /// <summary>
    /// Whether every visit that made <paramref name="agent"/> its own ended past going on, and none is still to be drawn that goes on in
    /// it (<see cref="GoesOnInItsNextVisit"/>): asked of the newest alone, for the visits that share an agent follow one another.
    /// </summary>
    /// <param name="agent">An agent a reasoning step made as its own.</param>
    /// <param name="drawn">The visit the next one is still to be drawn after; null where none is.</param>
    private bool OwnVisitsAreOver(string agent, out FlowInstance? drawn)
    {
        drawn = null;

        if (_kept.OwnVisitsGoingOn(agent).Count > 0)
        {
            return false;
        }

        drawn = _kept.OwnVisitsOf(agent).Newest.FirstOrDefault() is { } newest && GoesOnInItsNextVisit(newest) ? newest : null;
        return drawn is null;
    }
}
