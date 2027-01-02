using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The rules of a run's schedule written plainly: every scope asked for each of its steps in each round, every open group
/// asked whether it ended, and every step that waits weighed against all that runs. It keeps nothing between two looks, so
/// what it says can be read against the rules alone; the engine is held to it (<see cref="NothingOutOfTurn"/>). It changes
/// nothing: it says what is due next, of the run as it stands, and reads on from there once the engine did it. A round
/// looks at the whole run (<see cref="Round"/>), or at what the engine's schedule says a change may have turned alone
/// (<see cref="Turned"/>) - each look it makes there asked by the same rules - and the steps that run and wait are those the
/// engine keeps as running and not started (<see cref="FlowRunKept"/>), which the kit holds to every instance at each change
/// (<see cref="KeptLooks"/>).
/// </summary>
/// <remarks>
/// The run stands still while it is looked at, until what is due is done: so what many of its steps are asked of it - what
/// stands around a scope, the redirects it owes - is read once between two of its changes (<see cref="Reads"/>), and a look
/// at the whole run is as dear as the run is long, never as it is deep.
/// </remarks>
/// <param name="run">The run, live.</param>
internal sealed class PlainSchedule(FlowCoordinator.ScheduleView run)
{
    /// <summary>What was read of the run since it last changed.</summary>
    private Reads _reads = new();

    /// <summary>One thing due next.</summary>
    /// <param name="Kind">What it is.</param>
    /// <param name="Scope">The scope it is due in, where it is of one.</param>
    /// <param name="Step">The step due to be drawn.</param>
    /// <param name="Instance">The instance it is due to.</param>
    /// <param name="Named">The name the step drawn is held by in its scope; null where nothing new is held by it.</param>
    /// <param name="NotRun">Why the step is drawn as one that never runs; null for one drawn as its own rules say.</param>
    /// <param name="Steps">Every step the run's stop is carried to.</param>
    public sealed record Due(
        FlowTurnKind Kind,
        Scope? Scope = null,
        WorkflowStep? Step = null,
        FlowInstance? Instance = null,
        string? Named = null,
        FlowNotRunCause? NotRun = null,
        IReadOnlyList<FlowInstance>? Steps = null);

    /// <summary>
    /// What one round does, in its order: each scope there as it begins, in the order they were opened, draws what is due
    /// in it, its steps in declared order; then each group open once they have, in the order they were made, has its turn;
    /// then the redirects the run owes are made; then its stop is carried. Read one at a time: what is due after one is
    /// read of the run as that one left it.
    /// </summary>
    public IEnumerable<Due> Round() => Read(Turns(WholeScopes(), () => run.Kept.Open.ToList()));

    /// <summary>
    /// What one round does (<see cref="Round"/>) of what the engine's schedule says a change may have turned: each look its
    /// round makes next - a scope's own, a step of it - in the scopes there as the round began, and each open group its walk
    /// of the groups looks at, read on as the engine makes them (<see cref="FlowCoordinator.ScheduleView.NextLook"/>,
    /// <see cref="FlowCoordinator.ScheduleView.GroupAfter"/>). What is due of a look is asked by the rules alone; a scope or a
    /// group the schedule does not look at is due nothing here, which a round over the whole run holds once the engine is done
    /// with (<see cref="NothingOutOfTurn.End"/>). Costs what the engine's round looks at.
    /// </summary>
    public IEnumerable<Due> Turned()
    {
        var (until, walks) = (run.Scopes.Count, run.GroupWalks);
        return Read(Turns(LookedScopes(until), () => Looked(walks)));
    }

    /// <summary><paramref name="turns"/>, each read of the run as the one before it left it.</summary>
    private IEnumerable<Due> Read(IEnumerable<Due> turns)
    {
        foreach (var due in turns)
        {
            yield return due;

            // What was due is done, and the run is another for it.
            _reads = new();
        }
    }

    /// <summary>Every scope the run opened as the round began, each with every step it declares, in declared order.</summary>
    private IEnumerable<(Scope Scope, IEnumerable<WorkflowStep> Declarations)> WholeScopes()
    {
        foreach (var scope in run.Scopes.ToList())
        {
            yield return (scope, DeclarationsOf(scope));
        }
    }

    /// <summary>
    /// Each scope of those opened before <paramref name="until"/> that the engine's round looks at, as it comes to it, with
    /// the steps of it the round looks at, in declared order: read on from the engine's schedule as it stands when each is
    /// asked for, past the scope before it whatever of that one was read.
    /// </summary>
    private IEnumerable<(Scope Scope, IEnumerable<WorkflowStep> Declarations)> LookedScopes(int until)
    {
        (int Scope, int Step)? after = null;

        while (run.NextLook(after, until) is { } look)
        {
            var number = look.Key.Scope;
            yield return (look.Scope, Steps(number));
            after = (number, int.MaxValue - 1);
        }

        IEnumerable<WorkflowStep> Steps(int number)
        {
            (int Scope, int Step)? at = (number, -2);

            while (run.NextLook(at, until) is { } look && look.Key.Scope == number)
            {
                at = look.Key;

                if (look.Step is { } step)
                {
                    yield return step;
                }
            }
        }
    }

    /// <summary>Each open group the engine's walk of the groups begun after <paramref name="walks"/> of them looks at, read on as it stands when each is asked for.</summary>
    private IEnumerable<FlowInstance> Looked(int walks)
    {
        for (var group = run.GroupAfter(null, walks); group is not null; group = run.GroupAfter(group, walks))
        {
            yield return group;
        }
    }

    /// <summary>What one round does over <paramref name="looked"/>, then the open groups <paramref name="groups"/> gives as the round comes to them (<see cref="Round"/>).</summary>
    private IEnumerable<Due> Turns(IEnumerable<(Scope Scope, IEnumerable<WorkflowStep> Declarations)> looked, Func<IEnumerable<FlowInstance>> groups)
    {
        foreach (var (scope, declarations) in looked)
        {
            if (run.HardStop)
            {
                continue;
            }

            var ended = false;

            if (scope.LoopOf is { Step.Repeat.DecideAfter: not null } loop && loop.Children.Count > 0 && ReferenceEquals(loop.Children[^1], scope))
            {
                if (Decides(loop))
                {
                    yield return new(FlowTurnKind.Decided, Instance: loop);
                }

                ended = DecisionOf(loop, scope) is { EndsTheLoop: true };
            }

            if (HeldByItsLoop(scope, scope.OwnGroupInstance ?? scope.GroupInstance) is not null)
            {
                continue;
            }

            if (PlaceToLeave(scope))
            {
                yield return new(FlowTurnKind.PlaceLeft, scope);
            }

            foreach (var declaration in declarations)
            {
                // A hard stop draws nothing, whatever the round was drawing as it came: one a step's own drawing makes - a group
                // of nothing, done as it is drawn, at which the loop around it decides and asks at its bound, answered
                // abort beforehand - comes between two steps of one scope.
                if (!run.HardStop
                    && !scope.Instantiated.Contains(declaration.Name)
                    && ScopeDraws(scope, declaration)
                    && !(ended && !RunsAfterItsGroup(declaration, scope))
                    && DrawnOf(scope, declaration) is { } drawn)
                {
                    yield return drawn.NotRun is null && ItsCheckIsDrawnAgain(scope, declaration)
                        ? new(FlowTurnKind.CheckSentAgain, scope, declaration)
                        : drawn;
                }
            }
        }

        foreach (var group in groups())
        {
            if (group.State is not FlowInstanceState.Running)
            {
                continue;
            }

            var scopes = ScopesOf(group);

            if (run.Pausing && scopes.Any(scope => scope.Members.Values.Any(member => member.Failure is FlowFailure.Owed || OwesARaise(member))))
            {
                continue;
            }

            if (group.Failing is null && group.Step.Repeat is not null && Decides(group))
            {
                yield return new(FlowTurnKind.Decided, Instance: group);

                if (group is not { State: FlowInstanceState.Running, WaitingQuestion: null, Failing: null })
                {
                    // What it decided was its turn: it asks at its bound, or failed over what it could not read.
                    continue;
                }
            }

            if (Turns(group, scopes))
            {
                yield return new(FlowTurnKind.GroupTurned, Instance: group);
            }
        }

        while (!run.Pausing && !run.HardStop && RedirectToMake() is { } redirect)
        {
            yield return new(FlowTurnKind.Redirected, Instance: redirect.Handler);
        }

        if (run.Stopping && !run.HardStop && run.Kept.NotStarted.Where(step => !step.IsAlways).ToList() is { Count: > 0 } stopped)
        {
            yield return new(FlowTurnKind.StopCarried, Steps: stopped);
        }
    }

    /// <summary>
    /// The steps that wait and that no pass before this one gave its place, each with what holds it: one nothing holds is
    /// what the pass just settled frees - a write of the pass may have drawn one already, in the pass's own place
    /// (<see cref="FlowCoordinator.ScheduleView.Drawing"/>).
    /// </summary>
    public IReadOnlyList<(FlowInstance Step, IReadOnlyList<string> Holds)> Undrawn()
        => [.. run.Kept.NotStarted.Where(step => !step.Step.IsGroup && (step.DrawnIn == 0 || step.DrawnIn == run.Drawing)).Select(step => (step, HoldOf(step)))];

    /// <summary>
    /// What admission says of every step that waits: the visit a plan update raised first, then by the pass that freed it,
    /// then in declared order, then in the order they were made. One that starts runs, with all it claims, for those after
    /// it; one that meets a claim keeps all it claims from them; one that meets a full limit keeps nothing; and one that is
    /// to run alone lets none after it start until nothing runs - save while it waits for an agent's seat, which a quiet run
    /// never frees.
    /// </summary>
    /// <param name="barrier">The step that was found waiting to run alone before, and lets nothing start until it has; null where none was.</param>
    public IReadOnlyList<FlowWalked> Walk(FlowInstance? barrier) => Walk(barrier, out _);

    /// <summary>As <see cref="Walk(FlowInstance?)"/>, naming the step it leaves waiting to run alone.</summary>
    /// <param name="barrier">The step that was found waiting to run alone before.</param>
    /// <param name="next">The first that waits to run alone as this walk ends; null where none does.</param>
    public IReadOnlyList<FlowWalked> Walk(FlowInstance? barrier, out FlowInstance? next)
    {
        var before = run.Kept.Running.ToList();
        var running = run.Kept.Running.ToList();
        var taken = new Dictionary<FlowInstance, int>(ReferenceEqualityComparer.Instance);
        var held = running.SelectMany(step => step.HeldClaims)
            .Concat(run.Kept.Lingering.SelectMany(step => step.Lingering.SelectMany(lingering => lingering.Claims)))
            .Concat(Advising.Where(asked => !asked.Ended && !asked.LetsFoldsGoOn).SelectMany(asked => FlowClaims.OfAdvice(run.AdvisedTreeOf(asked.Instance), asked.Instance?.Step.Type)))
            .ToList();
        var said = new List<FlowWalked>();
        var alone = barrier is { State: FlowInstanceState.NotStarted } && HoldOf(barrier).Count == 0 && !WaitsForASeat(barrier) ? barrier : null;

        foreach (var step in run.Kept.NotStarted
            .Where(step => !step.Step.IsGroup)
            .OrderBy(step => step.RaisedByUpdate is null && step.Issue is not { Blocks: true } && !step.MendsABlocker)
            .ThenBy(step => step.DrawnIn == 0 ? long.MaxValue : step.DrawnIn)
            .ThenBy(step => step.Place.Turn))
        {
            if (HoldOf(step) is { Count: > 0 } holds)
            {
                said.Add(new(step, holds, 0));
                continue;
            }

            alone ??= step.Step.Alone == true && running.Count > 0 && !WaitsForASeat(step) ? step : null;

            if (running.Any(other => other.Step.Alone == true) || (alone is not null && (!ReferenceEquals(step, alone) || running.Count > 0)))
            {
                said.Add(new(step, [FlowWaits.Quiet], 0));
                continue;
            }

            var claims = run.ClaimsOf(step);

            if (claims.Any(claim => held.Any(claim.Conflicts)))
            {
                held.AddRange(claims);
                said.Add(new(step, [FlowWaits.Claim], 0));
                continue;
            }

            if (LimitMet(step, running, other => taken.GetValueOrDefault(other, other.Processes), out var left) is { } limit)
            {
                said.Add(new(step, [limit], 0));
                continue;
            }

            taken[step] = Math.Min(run.ProcessesAskedBy(step), left);
            running.Add(step);
            held.AddRange(claims);
            said.Add(new(step, [], taken[step]));
        }

        next = said.FirstOrDefault(one => one.Instance.Step.Alone == true && one.WaitsOn is [FlowWaits.Quiet] && !WaitsForASeat(one.Instance)).Instance;
        return said;

        bool WaitsForASeat(FlowInstance step) => LimitMet(step, before, other => other.Processes, out _) is FlowWaits.OpenAgents;
    }

    /// <summary>
    /// What of <paramref name="declaration"/> is due to be drawn in <paramref name="scope"/>; null where nothing is. What
    /// something else brings into being - an ending it handles, an issue, a send back, a plan update - is never drawn so,
    /// and an always step only in the always phase. A work item's place is drawn whole, by the wiring of its add step - one
    /// whose add step is an always one only in the always phase too.
    /// </summary>
    private Due? DrawnOf(Scope scope, WorkflowStep declaration)
    {
        if (PlaceOf(scope) is { } place && place.Has(declaration))
        {
            return (!IsAlways(place.Add, scope) || run.AlwaysPhase)
                && Reached(scope, place.Add, out var why) && (why is not null || place.ToDraw(scope).Any())
                ? new(FlowTurnKind.Drawn, scope, declaration, Named: scope.Instantiated.Contains(place.Add.Name) ? null : place.Add.Name, NotRun: why)
                : null;
        }

        return (!IsAlways(declaration, scope) || run.AlwaysPhase)
            && declaration is { On: null, Raised: null, RaisedBySendBack: false }
            && !PlansUpdates(scope, declaration)
            && Reached(scope, declaration, out var notRun)
                ? new(FlowTurnKind.Drawn, scope, declaration, Named: declaration.Name, NotRun: notRun)
                : null;
    }

    /// <summary>
    /// Whether <paramref name="declaration"/>, about to be drawn in <paramref name="scope"/>, is the work-item group whose
    /// check made its list of other work than plan updates owe the round now, so the check is drawn again first: a name whose
    /// newest owed piece is of another update than the check was handed for it - a withdrawal only where the check was handed
    /// the name or listed it - or one it was handed that is owed nothing any more.
    /// </summary>
    private bool ItsCheckIsDrawnAgain(Scope scope, WorkflowStep declaration)
    {
        if (run.WorkItems is not ({ } group, { } opener)
            || !ReferenceEquals(group.Step, declaration)
            || !ReferenceEquals(group.Parent, scope.Place)
            || scope.Members.GetValueOrDefault(opener.Name) is not { Output: JsonObject output } check
            || output["items"] is not JsonArray items)
        {
            return false;
        }

        var listed = items.Select(FlowWorkItems.NameOf).ToHashSet();
        var handed = (check.Joined ?? []).ToDictionary(one => one.Item, one => one.Update, StringComparer.Ordinal);
        var owed = run.Updates
            .Where(update => update.State is FlowUpdateStates.Done)
            .SelectMany(update => update.ThePieces.Where(piece => piece.IsOwed || piece.IsWithdrawing).Select(piece => (Name: piece.ItemName()!, Update: update.Id, piece.IsWithdrawing)))
            .GroupBy(piece => piece.Name, StringComparer.Ordinal)
            .ToDictionary(named => named.Key, named => named.Last(), StringComparer.Ordinal);

        return handed.Keys.Any(name => !owed.ContainsKey(name))
            || owed.Values.Any(piece => handed.TryGetValue(piece.Name, out var by)
                ? !string.Equals(by, piece.Update, StringComparison.Ordinal)
                : !piece.IsWithdrawing || listed.Contains(piece.Name));
    }

    /// <summary>Whether the run has reached <paramref name="declaration"/> in <paramref name="scope"/>: nothing it waits on may still free it.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="declaration">The step.</param>
    /// <param name="notRun">Why the step never runs; null where it may.</param>
    private bool Reached(Scope scope, WorkflowStep declaration, out FlowNotRunCause? notRun)
    {
        var always = IsAlways(declaration, scope);
        notRun = null;

        if (run.Pausing && !(run.AlwaysPhase && always && declaration.Type != "reason"))
        {
            return false;
        }

        if (run.Stopping && !always)
        {
            notRun = WaitsOf(declaration, scope, always: false) is null ? FlowNotRunCause.DependencyFailed : FlowNotRunCause.RunEnded;
            return true;
        }

        if (Frozen(scope, declaration.Name))
        {
            return false;
        }

        var waits = WaitsOf(declaration, scope, always);
        notRun = waits is null ? FlowNotRunCause.DependencyFailed : null;
        return waits is null or [];
    }

    /// <summary>
    /// The steps <paramref name="declaration"/> waits on in <paramref name="scope"/>; null where one failed, or never ran,
    /// so it can never run either - which is never so of an always step. A group a plan update is planned in is waited on
    /// though it ended, until what the update places is placed. An always step of a run a failure ended waits, in the always
    /// phase, on nothing but another always step and an open question: the rest of the run starts nothing more.
    /// </summary>
    private List<string>? WaitsOf(WorkflowStep declaration, Scope scope, bool always)
    {
        var waits = new List<string>();

        foreach (var name in declaration.DependsOn)
        {
            switch (scope.Members.GetValueOrDefault(name))
            {
                case null or { WaitingQuestion: not null }:
                    waits.Add(name);
                    break;
                case { IsAlways: false } when always && run.Stopping && run.AlwaysPhase:
                    break;
                case { State: FlowInstanceState.Done } stopped when stopped.StoppedByAnIssue:
                    waits.Add(name);
                    break;
                case { Step.On: not null, RaisedBy: not null } handler when Redirects.Any(redirect => ReferenceEquals(redirect.SentBack, handler)):
                    waits.Add(name);
                    break;
                case { State: FlowInstanceState.Done, Step.IsGroup: true } group when HeldScopes().Any(held => ReferenceEquals(held.OwnGroupInstance ?? held.LoopOf, group)):
                    waits.Add(name);
                    break;
                case { State: FlowInstanceState.Done or FlowInstanceState.Skipped }
                    or { State: FlowInstanceState.Failed, PassedOver: true }
                    or { State: FlowInstanceState.Failed, HandledBy: not null }:
                    break;
                case { State: FlowInstanceState.Failed or FlowInstanceState.NotRun } when always:
                    break;
                case { State: FlowInstanceState.NotRun } or { State: FlowInstanceState.Failed, FailureSettled: true }:
                    return null;
                default:
                    waits.Add(name);
                    break;
            }
        }

        return waits;
    }

    /// <summary>
    /// Whether <paramref name="loop"/>, which decides at a step of its own, reads its decision now, or has yet to make what
    /// follows from the one it read: where it ended the loop, a step of the iteration not drawn yet - save one that runs
    /// after its group, the step that plans an update, which only an update brings into being, and a handler its source's
    /// ending is still to draw (<see cref="LeftToItsSource"/>) - or one drawn that has begun nothing is still to be drawn
    /// never run.
    /// </summary>
    private bool Decides(FlowInstance loop)
    {
        if (loop is not { State: FlowInstanceState.Running, WaitingQuestion: null, Step.Repeat.DecideAfter: { } after }
            || loop.Children.Count == 0
            || loop.Children[^1] is not { GroupInstance.State: FlowInstanceState.Running } body
            || body.Members.GetValueOrDefault(after) is not { State: FlowInstanceState.Done, StoppedByAnIssue: false }
            || !ScopeDraws(body, declaration: null)
            || DecidesAnewFor(loop, body) is not null)
        {
            return false;
        }

        if (DecisionOf(loop, body) is not { } decided)
        {
            // What the deciding step's ending still owes its handlers may yet fail it: the loop reads nothing before that.
            return !OwesARaise(body.Members[after]);
        }

        return decided.To is FlowLoopDecision.Asks
            || (decided.EndsTheLoop
                && (DeclarationsOf(body).Any(step => !body.Instantiated.Contains(step.Name) && !RunsAfterItsGroup(step, body) && !PlansUpdates(body, step) && !LeftToItsSource(body, step))
                    || body.Members.Values.Any(member => !RunsAfterItsGroup(member.Step, body) && BegunNothing(member))));
    }

    /// <summary>Whether <paramref name="member"/> ended done with a handler still to be raised: under a pause, or while a handler of it at its bound asks.</summary>
    private static bool OwesARaise(FlowInstance member)
        => member.State is FlowInstanceState.Done && member.Handlers.Any(handler => handler.State == "owed");

    /// <summary>
    /// Whether <paramref name="step"/> of <paramref name="scope"/>, not drawn, is a handler its source's ending is still to
    /// draw, raised or passed by: its source has not ended, or ended and owes it the raise - as a pause leaves it, for the
    /// session that goes on - or is itself a handler not drawn that is left so.
    /// </summary>
    private bool LeftToItsSource(Scope scope, WorkflowStep step)
    {
        for (var handler = step; handler.On is { } on;)
        {
            if (scope.Members.GetValueOrDefault(on.Step) is { } source)
            {
                return source.State is not (FlowInstanceState.Done or FlowInstanceState.Failed or FlowInstanceState.Skipped or FlowInstanceState.NotRun)
                    || source.Failure is FlowFailure.Owed
                    || source.Handlers.Any(held => held.State == "owed" && string.Equals(held.Handler, handler.Name, StringComparison.Ordinal));
            }

            if (DeclarationsOf(scope).FirstOrDefault(declared => string.Equals(declared.Name, on.Step, StringComparison.Ordinal)) is not { } raising)
            {
                return false;
            }

            handler = raising;
        }

        return false;
    }

    /// <summary>The decision <paramref name="loop"/> read in <paramref name="body"/>, where it stands: read at the visit its deciding step ended done by.</summary>
    private static FlowLoopDecision? DecisionOf(FlowInstance loop, Scope body)
        => loop.Step.Repeat?.DecideAfter is { } after
            && body.Decision is { } decision
            && body.Members.GetValueOrDefault(after) is { State: FlowInstanceState.Done } decider
            && string.Equals(decision.At, decider.Id, StringComparison.Ordinal)
                ? decision
                : null;

    /// <summary>Whether no step of <paramref name="instance"/> has begun, at any depth.</summary>
    private static bool BegunNothing(FlowInstance instance)
    {
        var left = new Stack<FlowInstance>([instance]);

        while (left.TryPop(out var next))
        {
            if (next.RaisedByUpdate is not null || !(next.State is FlowInstanceState.NotStarted || next is { Step.IsGroup: true, State: FlowInstanceState.Running }))
            {
                return false;
            }

            if (next.State is FlowInstanceState.NotStarted)
            {
                continue;
            }

            foreach (var member in ScopesOf(next).SelectMany(scope => scope.Members.Values))
            {
                left.Push(member);
            }
        }

        return true;
    }

    /// <summary>
    /// What a loop around <paramref name="scope"/> that asked at the decision of the iteration <paramref name="scope"/> is in has
    /// it wait on: the answer, while the question is open; the planning of the update the question was withdrawn for, which
    /// waits on nothing of that itself, nor does what its ending raised. Null where none does.
    /// </summary>
    private string? HeldByItsLoop(Scope scope, FlowInstance? instance)
    {
        for (var at = Nearest(_reads.Asking, scope, AsksInIt); at is not null; at = Nearest(_reads.Asking, at.Parent, AsksInIt))
        {
            if (AsksBeforeItsLoop(at) is { } bound)
            {
                if (instance?.RaisedByUpdate is null)
                {
                    return FlowWaits.Answer(bound);
                }

                continue;
            }

            if (at.LoopOf!.WaitingQuestion is { } question)
            {
                return FlowWaits.Answer(question);
            }

            if (!run.Stopping && DecidesAnewFor(at.LoopOf, at) is { } planner && !ComesOf(planner, instance) && ToEndBefore(planner, at) is null)
            {
                return FlowWaits.Hold(planner.Spelling);
            }
        }

        return null;

        bool AsksInIt(Scope at)
            => at.LoopOf is { } loop
                && loop.Children.Count > 0
                && ReferenceEquals(loop.Children[^1], at)
                && (AsksBeforeItsLoop(at) is not null
                    || (DecisionOf(loop, at) is { To: FlowLoopDecision.Asks }
                        && (loop.WaitingQuestion is not null || DecidesAnewFor(loop, at) is not null)));

        // The question the deciding step's handler asks at its bound, before the loop has read its decision there.
        string? AsksBeforeItsLoop(Scope at)
            => at.LoopOf is { Step.Repeat.DecideAfter: { } after } loop
                && DecisionOf(loop, at) is null
                && at.Members.GetValueOrDefault(after) is { } decider
                && OwesARaise(decider)
                    ? decider.WaitingQuestion
                    : null;
    }

    /// <summary>The step that plans the update under way in <paramref name="iteration"/>, where the question the loop asked there was withdrawn for it and the step it was asked at is still to be run again on its plan; null where there is none.</summary>
    private FlowInstance? DecidesAnewFor(FlowInstance loop, Scope iteration)
        => run.HeldPlanner is { } planner
            && ReferenceEquals(planner.DeclaredScope, iteration)
            && loop.WaitingQuestion is null
            && DecisionOf(loop, iteration) is { To: FlowLoopDecision.Asks }
            && (!run.TheThenIsDecided || Redirects.Any(redirect => ReferenceEquals(redirect.Handler, planner)))
            && run.Definition.Amend?.Then is { } then
            && ComesAfter(iteration, then, loop.Step.Repeat!.DecideAfter!)
                ? planner
                : null;

    /// <summary>Whether the step <paramref name="name"/> of <paramref name="scope"/> is <paramref name="then"/>, or depends on it, at whatever remove.</summary>
    private bool ComesAfter(Scope scope, string then, string name)
        => string.Equals(name, then, StringComparison.Ordinal)
            || DeclarationsOf(scope).FirstOrDefault(step => string.Equals(step.Name, name, StringComparison.Ordinal))?.DependsOn.Any(on => ComesAfter(scope, then, on)) == true;

    /// <summary>Whether <paramref name="instance"/> is <paramref name="source"/>, or comes of its ending: raised by it, at whatever remove, or in a group that was.</summary>
    private static bool ComesOf(FlowInstance source, FlowInstance? instance)
    {
        while (instance is not null && !ReferenceEquals(instance, source))
        {
            instance = instance.RaisedBy ?? instance.GroupOf;
        }

        return instance is not null;
    }

    /// <summary>Whether an open group has its turn: nothing of it is left to end.</summary>
    private bool Turns(FlowInstance group, IReadOnlyList<Scope> scopes)
    {
        if (group.Failing is not null)
        {
            return scopes.All(IterationEnded);
        }

        if (group.Step.ForEach is not null)
        {
            return group.Children.Count > 0 && group.Children.All(ScopeEnded) && !StandsForTheUpdate(group);
        }

        return group.Step.Repeat is not null ? LoopTurns(group) : (group.OwnScope ?? IterationOf(group)) is { } block && ScopeEnded(block);
    }

    /// <summary>
    /// Whether a loop has its turn: its last iteration ended, and it goes on, asks or ends by it. One outside the scope a plan
    /// update is planned in goes on to no iteration while the update is under way: it stands after the one it ended, unless it
    /// ends there.
    /// </summary>
    private bool LoopTurns(FlowInstance loop)
    {
        if (loop.Children.Count == 0)
        {
            return IterationOf(loop) is { } body && ScopeEnded(body);
        }

        var last = loop.Children[^1];

        if (!IterationEnded(last))
        {
            return false;
        }

        var decision = DecisionOf(loop, last);

        if (decision is { EndsTheLoop: true } or { To: FlowLoopDecision.Asks }
            || last.GroupInstance is { State: FlowInstanceState.Running }
            || run.HeldPlanner is null
            || InHeldScope(loop.DeclaredScope)
            || ReferenceEquals(loop, run.HeldPlanner.DeclaredScope?.LoopOf))
        {
            return true;
        }

        return decision is null && EndsByItsReadings(loop, last);
    }

    /// <summary>Whether what <paramref name="loop"/> reads of its last iteration ends it, or fails it where it cannot be read.</summary>
    private bool EndsByItsReadings(FlowInstance loop, Scope last)
    {
        var owed = run.IterationOwed(loop);
        var repeat = loop.Step.Repeat!;
        var until = run.Holds(repeat.Until, last);

        if (until is null || (until.Value && !owed))
        {
            return true;
        }

        if (repeat.Rounds is not { } rounds || FlowLoopCount.Made(loop.Children.Count, loop.Counted) < rounds)
        {
            return false;
        }

        var blocking = run.Holds(repeat.Blocking!, last);
        return blocking is null || (!blocking.Value && !owed);
    }

    /// <summary>
    /// Whether <paramref name="iteration"/> ended, as its loop reads it. The one a plan update is planned in ends while the
    /// update is under way only where the loop judges the plan - once what the plan set going is over and nothing of the
    /// iteration is left to end - or where the plan was refused, once nothing of it works.
    /// </summary>
    private bool IterationEnded(Scope iteration)
    {
        if (run.HeldPlanner is not { } planner || iteration.LoopOf is not { } loop || !ReferenceEquals(planner.DeclaredScope, iteration))
        {
            return ScopeEnded(iteration);
        }

        var refused = run.TheThenRefuses(planner, iteration);

        return Judges(loop)
            ? (run.TheThenIsOver(planner, iteration, out var neverPassed) || (refused && neverPassed)) && NothingLeft(iteration)
            : refused && AtRest(iteration);
    }

    /// <summary>
    /// Whether <paramref name="loop"/>, whose iteration a plan update is planned in, judges the plan: none of the steps the
    /// update's work is sent to is in it.
    /// </summary>
    private bool Judges(FlowInstance loop)
        => loop.Step.Repeat is not null
            && run.Definition.Amend is { } amend
            && !new[] { amend.WhenAddScope, amend.WhenChangeScope, amend.WhenRemoveScope }.Any(step => step.StartsWith($"{loop.Place.Path}.", StringComparison.Ordinal));

    /// <summary>The iteration or the item <paramref name="instance"/> stands for; null where it stands for none.</summary>
    private static Scope? IterationOf(FlowInstance instance) => instance.ScopeOf;

    /// <summary>Whether <paramref name="scope"/> ended: nothing of it is left to end, and no plan update is planned in it, or in a scope within it.</summary>
    private bool ScopeEnded(Scope scope)
        => NothingLeft(scope) && !HeldScopes().Contains(scope);

    /// <summary>The scope the plan update under way is planned in, then each around it; none where none is under way.</summary>
    private HashSet<Scope> HeldScopes() => _reads.Held ??= [.. Around(run.HeldPlanner?.DeclaredScope)];

    /// <summary>
    /// Whether nothing of <paramref name="scope"/> is left to end: every step it declares was drawn, save those another
    /// rule draws, and each is over. One a redirect resets has something left, and so has one being brought to rest for a plan
    /// update.
    /// </summary>
    private bool NothingLeft(Scope scope)
        => EndingAround(scope) is null
            && !Redirects.Any(redirect => redirect.Set.Any(entry => ReferenceEquals(entry.Scope, scope)))
            && DeclarationsOf(scope).All(step => scope.Instantiated.Contains(step.Name)
                || RunsAfterItsGroup(step, scope)
                || PlansUpdates(scope, step)
                || step.RaisedBySendBack
                || DeclarationsOf(scope).Any(other => string.Equals(other.Resume, step.Name, StringComparison.Ordinal) && scope.Instantiated.Contains(other.Name)))
            && scope.Members.Values.All(member => Over(member, scope));

    /// <summary>
    /// Whether <paramref name="member"/> of <paramref name="scope"/> is over: it ended, waits on no answer, and nothing of it is
    /// owed to the next session, by the run's end or by a failure no one has decided yet. One that runs after its group's end
    /// keeps nothing from ending before it starts.
    /// </summary>
    private bool Over(FlowInstance member, Scope scope)
        => (member.State is FlowInstanceState.NotStarted && RunsAfterItsGroup(member.Step, scope))
            || (member.WaitingQuestion is null
                && !member.StoppedByAnIssue
                && !member.Left
                && member.Failure is not (FlowFailure.EndedRun or FlowFailure.Owed)
                && (member.NotRunCause is not FlowNotRunCause.RunEnded || scope.GroupInstance is { StoppedForAnUpdate: true } or { State: FlowInstanceState.Skipped }));

    /// <summary>Whether nothing of <paramref name="iteration"/> works, at any depth: what a plan update stopped, and the work items it keeps open, stand as they are.</summary>
    private bool AtRest(Scope iteration)
    {
        var left = new Stack<Scope>([iteration]);

        while (left.TryPop(out var scope))
        {
            foreach (var member in scope.Members.Values.Where(member => !member.StoppedForAnUpdate && !StandsForTheUpdate(member)))
            {
                if (!Over(member, scope))
                {
                    return false;
                }

                if (member.Step.IsGroup)
                {
                    foreach (var inner in ScopesOf(member))
                    {
                        left.Push(inner);
                    }
                }
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="group"/> is the group of work items, every item of it ended, that a plan update under way keeps open for what it may add.</summary>
    private bool StandsForTheUpdate(FlowInstance group)
        => run.HeldPlanner is not null
            && run.Definition.Amend is { } amend
            && group is { Step.IsGroup: true, State: FlowInstanceState.Running, Failing: null }
            && string.Equals(group.Place.Path, FlowScope.ScopeOf(amend.WhenAddScope), StringComparison.Ordinal)
            && group.Children.Count > 0
            && group.Children.All(ScopeEnded);

    /// <summary>
    /// The redirect made next: the first the run owes, once nothing it resets runs, nor what was raised for the ending of one of those, and what its source did in the main tree
    /// is taken in. One that asks holds all behind it, as one that waits does; one that resets anything outside the scope a plan update is
    /// planned in waits for the update and holds none.
    /// </summary>
    private FlowCoordinator.Redirect? RedirectToMake()
    {
        foreach (var redirect in Redirects)
        {
            if (redirect.Asks)
            {
                return null;
            }

            if (run.HeldPlanner is { } planner && !ReferenceEquals(redirect.Handler, planner) && !redirect.Set.All(entry => InHeldScope(entry.Scope)))
            {
                continue;
            }

            // A step that makes a plan is raised again beside whatever is at work: another plan under its name is another question's.
            var quiet = redirect.SentBack is { PlansFor: not null } || redirect.Set
                .Select(entry => entry.Scope.Members.GetValueOrDefault(entry.Declaration.Name))
                .OfType<FlowInstance>()
                .Concat(redirect.Left)
                .SelectMany(instance => instance.Step.IsGroup ? ScopesOf(instance).SelectMany(StepsWithin) : [instance])
                .All(step => step.Step.IsGroup || step.State is not FlowInstanceState.Running);

            return quiet && (redirect.SentBack is { } source ? run.Kept.RaisedBy(source).Where(visit => visit.Step.RaisedBySendBack) : []).All(IsOver) ? redirect : null;
        }

        return null;
    }

    /// <summary>Whether a step another's ending raised has ended, its own failure decided.</summary>
    private static bool IsOver(FlowInstance raised)
        => raised.State is FlowInstanceState.Done or FlowInstanceState.Skipped
            || raised is { State: FlowInstanceState.Failed, FailureSettled: true, Failure: not FlowFailure.EndedRun };

    /// <summary>What holds a step that waits, whatever room the run has; empty where nothing does.</summary>
    private IReadOnlyList<string> HoldOf(FlowInstance step)
    {
        if (run.HardStop || (run.Pausing && !(run.AlwaysPhase && step.IsAlways && step.Step.Type != "reason")))
        {
            return [FlowWaits.Resume];
        }

        if (step.IsAlways && !run.AlwaysPhase)
        {
            return [FlowWaits.Always];
        }

        if (step.IsAlways && (_reads.IssueWork ??= run.Kept.Running.Concat(run.Kept.NotStarted).Any(other => other is { Step.IsGroup: false, IsAlways: false }
            && SettlesAnIssue(other)
            && (other.State is FlowInstanceState.Running || (other.WaitingQuestion is null && HoldOf(other).Count == 0)))))
        {
            return [FlowWaits.IssueWork];
        }

        if (run.Stopping && !step.IsAlways)
        {
            return [FlowWaits.Stop];
        }

        if (Advising.Any(asked => !asked.Ended && ReferenceEquals(asked.Instance, step)))
        {
            return [FlowWaits.Advice];
        }

        if (step.DeclaredScope is not { } scope)
        {
            return [];
        }

        // A take-in stands by the step it is made for, which runs again once it has ended.
        if (run.HeldPlanner is { } planner && !run.Stopping && !InHeldScope(step.Step.RaisedBySendBack ? step.RaisedBy!.DeclaredScope : scope))
        {
            return [FlowWaits.Hold(planner.Spelling)];
        }

        if (ToEndBefore(step, scope) is { } first)
        {
            return [first];
        }

        var wired = PlaceOf(scope) is { } place && place.Has(step.Step) ? place.Add : step.Step;

        if (Frozen(scope, wired.Name))
        {
            return [FlowWaits.Redirect];
        }

        if (EndingAround(scope) is { } ending)
        {
            return [FlowWaits.EndedForUpdate(ending)];
        }

        if (HeldByItsLoop(scope, step) is { } held)
        {
            return [held];
        }

        return WaitsOf(wired, scope, step.IsAlways) is { Count: > 0 } waits ? waits
            : run.WaitsForTheIssues(step) && run.IssuesUndecidedAnew ? [FlowWaits.IssuesDecided]
            : step is { CheckedIn: { } by, Verdict: null } && run.At(by) is { Left: true, Verdicts: null } visit ? [FlowWaits.CheckedIn(visit.Spelling)]
            : run.StillToJoin(step) is { } joining ? [FlowWaits.MendedTogether(joining.Spelling)]
            : run.WaitsForTheDisagreements(step) && run.DisagreementsOpenAnew is { Count: > 0 } asked ? [.. asked.Select(FlowWaits.Answer)]
            : HeldByAFix(scope) is { Count: > 0 } fixes ? fixes
            : HeldByAFoldPartWay(step) is { } fold ? [FlowWaits.RestOfFold(fold.Spelling)]
            : run.MenderWaitedForAnew(step) is { } mended ? [mended]
            : run.WaitsForTheDisk(step) is { } shortOf ? [shortOf]
            : run.NeedsASeat(step) ? [FlowWaits.OpenAgents]
            : [];
    }

    /// <summary>
    /// The fold's step <paramref name="step"/> waits for: one that takes the main tree as it stands waits for the first fold a
    /// session before was cut off in, until its step has ended - while that runs, or waits for an answer, or nothing holds it, or what
    /// its failure raised is at work. An agent's making that hands it nothing takes none, and neither the steps of such folds nor
    /// those that put one's failure right wait for one.
    /// </summary>
    private FlowInstance? HeldByAFoldPartWay(FlowInstance step)
    {
        if (run.FoldsPartWay is not { Count: > 0 } parts
            || step is { Step: { Type: "create-agent", Empty: true } }
            || parts.Contains(step, ReferenceEqualityComparer.Instance)
            || Raising(step).Any(raised => parts.Any(fold => ReferenceEquals(raised.Place, fold.Place) && ReferenceEquals(raised.DeclaredScope, fold.DeclaredScope)))
            || !run.ClaimsOf(step).Any(claim => claim.Tree == FlowClaims.Main))
        {
            return null;
        }

        return parts.FirstOrDefault(fold => (fold.State is FlowInstanceState.Failed && run.Kept.RaisedBy(fold).Any(raised => raised.State is FlowInstanceState.NotStarted or FlowInstanceState.Running or FlowInstanceState.Paused))
            || fold.State is not (FlowInstanceState.Done or FlowInstanceState.Skipped or FlowInstanceState.Failed or FlowInstanceState.NotRun)
            && (fold.State is FlowInstanceState.Running || HoldOf(fold) is var holds && (holds.Count == 0 || (fold.WaitingQuestion is not null && !AreOfItsClass(holds)))));

        // The steps whose endings raised the groups a step stands in.
        static IEnumerable<FlowInstance> Raising(FlowInstance at)
            => Around(at.DeclaredScope).Select(scope => (scope.OwnGroupInstance ?? scope.LoopOf)?.RaisedBy).OfType<FlowInstance>();

        // The run's own words, which hold a step whatever it waits for itself.
        bool AreOfItsClass(IReadOnlyList<string> holds)
            => holds is [FlowWaits.Resume or FlowWaits.Always or FlowWaits.IssueWork or FlowWaits.Stop]
                || (run.HeldPlanner is { } planner && holds is [var word] && word == FlowWaits.Hold(planner.Spelling));
    }

    /// <summary>The step a planning step raised by an update goes on with, as what it waits on, until that one has ended - one in flight, or that the schedule is still to draw; null for every other step.</summary>
    private string? ToEndBefore(FlowInstance step, Scope scope)
    {
        if (step is not { RaisedByUpdate: not null, Step.Resume: { } resumed }
            || string.Equals(resumed, step.Step.Name, StringComparison.Ordinal)
            || DeclarationsOf(scope).FirstOrDefault(declaration => string.Equals(declaration.Name, resumed, StringComparison.Ordinal)) is not { } goesOnWith)
        {
            return null;
        }

        if (scope.Members.GetValueOrDefault(resumed) is { State: FlowInstanceState.NotStarted or FlowInstanceState.Running or FlowInstanceState.Paused } first)
        {
            return FlowWaits.Resumes(first.Spelling);
        }

        // Still to be drawn by the schedule, it runs before the step that goes on with it.
        return !scope.Instantiated.Contains(resumed)
            && goesOnWith is { On: null, Raised: null, RaisedBySendBack: false }
            && !IsAlways(goesOnWith, scope)
            && ScopeDraws(scope, goesOnWith)
                ? FlowWaits.Resumes(run.SpeltNext(scope, resumed))
                : null;
    }

    /// <summary>The issues being fixed that the work item around <paramref name="scope"/> waits for: none once a step of the item has begun, in any visit of it.</summary>
    private IReadOnlyList<string> HeldByAFix(Scope scope)
    {
        var item = Around(scope)
            .TakeWhile(at => at.OwnGroupInstance?.Step.Name != FlowScope.Recovery)
            .FirstOrDefault(at => PlaceOf(at) is not null);

        if (item is null || (_reads.IssueHolds ??= run.IssueHolds).Count == 0 || item.Began)
        {
            return [];
        }

        var owned = item.Item.IsMissing ? null : item.Item.ToNode();

        return
        [
            .. _reads.IssueHolds
                .Select(hold => (Hold: hold, Met: hold.Meets(owned)))
                .Where(held => held.Met.Any)
                .Select(held => FlowWaits.Fix(held.Hold.Title, run.Spelt(held.Hold.Fixer), held.Met.Paths, held.Met.Needed)),
        ];
    }

    /// <summary>Whether <paramref name="step"/> triages an issue, or is of the recovery taken to fix one.</summary>
    private static bool SettlesAnIssue(FlowInstance step)
        => step is { Step.Raised: WorkflowStep.RaisedByPreExisting, Issue: not null }
            || Around(step.DeclaredScope).Any(scope => scope.OwnGroupInstance is { Step.Name: FlowScope.Recovery, RaisedBy: { State: not FlowInstanceState.Failed, Issue: not null } });

    /// <summary>
    /// The limit <paramref name="step"/> meets, with the steps that run counted against it: those the same use governs,
    /// each as many as it has processes where processes are counted. Null where it has room.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="running">The steps that run.</param>
    /// <param name="processes">How many processes each of them has.</param>
    /// <param name="left">How many more the limit has room for.</param>
    private string? LimitMet(FlowInstance step, IReadOnlyList<FlowInstance> running, Func<FlowInstance, int> processes, out int left)
    {
        var (word, key) = step.Step.Type switch
        {
            // One another's visit answered for already asks no agent, so it neither waits for a seat nor takes one.
            "reason" when step.Verdict is null => (FlowWaits.ReasoningAgents, FlowUseKey.MaxReasoningAgents),
            "create-agent" => (FlowWaits.OpenAgents, FlowUseKey.MaxOpenAgents),
            { } type when WorkflowStepTypes.LegSteps.Contains(type) => (FlowWaits.ParallelProcesses, FlowUseKey.MaxParallelProcesses),
            _ => (null, default),
        };

        if (word is null || step.HasASeat)
        {
            left = int.MaxValue;
            return null;
        }

        var governing = run.GoverningOf(step, key);

        left = key switch
        {
            FlowUseKey.MaxReasoningAgents => (governing is null ? run.Limits.MaxReasoningAgents : governing.Own.MaxReasoningAgents!.Value)
                - running.Count(other => other is { Step.Type: "reason", Verdict: null } && IsOfItsPool(other)),
            FlowUseKey.MaxOpenAgents => (governing is null ? run.Limits.MaxOpenAgents : governing.Own.MaxOpenAgents!.Value)
                - running.Count(other => other.Step.Type == "create-agent" && IsOfItsPool(other))
                - run.Created.Count(other => other is { HasASeat: true, State: FlowInstanceState.NotStarted } && IsOfItsPool(other))
                - run.AgentsOpen.Count(holder => holder.PausedFor is null && IsOfItsPool(holder)),
            _ => (governing is null ? run.Limits.MaxParallelProcesses : governing.Own.MaxParallelProcesses!.Value)
                - running.Where(other => other.Step.Type is { } type && WorkflowStepTypes.LegSteps.Contains(type) && IsOfItsPool(other)).Sum(processes),
        };

        return left <= 0 ? word : null;

        bool IsOfItsPool(FlowInstance other)
            => ReferenceEquals(run.GoverningOf(other, key)?.Place, governing?.Place);
    }

    /// <summary>Whether <paramref name="scope"/> draws <paramref name="declaration"/>: while its group is open, and once it ended done or failed the always steps that run after it; never while it is brought to rest for a plan update.</summary>
    private bool ScopeDraws(Scope scope, WorkflowStep? declaration)
        => EndingAround(scope) is null
            && (scope.Parent is null
                || (scope.OwnGroupInstance ?? scope.GroupInstance)?.State switch
                {
                    FlowInstanceState.Running or FlowInstanceState.Paused => true,
                    FlowInstanceState.Done or FlowInstanceState.Failed => declaration is not null && RunsAfterItsGroup(declaration, scope),
                    _ => false,
                });

    /// <summary>The plan update <paramref name="scope"/>, or one around it, is brought to rest for; null where none is.</summary>
    private string? EndingAround(Scope scope)
        => Nearest(_reads.Ending, scope, at => at.EndingFor is not null)?.EndingFor!.Value.Update;

    /// <summary>Whether a redirect the run owes keeps <paramref name="name"/> from starting in <paramref name="scope"/>.</summary>
    private bool Frozen(Scope scope, string name)
        => Redirects.Any(redirect => redirect.Frozen.TryGetValue(scope.Id, out var names) && names?.Contains(name) != false);

    /// <summary>Whether <paramref name="scope"/> is the one the plan update under way is planned in or another iteration of that one's loop, or within one of them.</summary>
    private bool InHeldScope(Scope? scope)
        => run.HeldPlanner?.DeclaredScope is { } held
            && Nearest(_reads.InHeld, scope, at => ReferenceEquals(at, held) || (held.LoopOf is not null && ReferenceEquals(at.LoopOf, held.LoopOf))) is not null;

    /// <summary>Whether <paramref name="declaration"/> is the step that plans plan updates.</summary>
    private bool PlansUpdates(Scope scope, WorkflowStep declaration)
        => run.Definition.Amend is { } amend
            && string.Equals(scope.Place is { } place ? $"{place.Path}.{declaration.Name}" : declaration.Name, amend.Step, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="declaration"/> runs in the always phase: it, or a group around it, says so.</summary>
    private bool IsAlways(WorkflowStep declaration, Scope scope)
        => declaration.Always == true || Nearest(_reads.Always, scope, at => at.Group?.Always == true) is not null;

    /// <summary>Whether <paramref name="declaration"/> runs once its group has ended: it is always, and the group is not.</summary>
    private bool RunsAfterItsGroup(WorkflowStep declaration, Scope scope)
        => scope is { Parent: { } around, Group: { } group } && IsAlways(declaration, scope) && !IsAlways(group, around);

    /// <summary>The steps declared in <paramref name="scope"/>, in declared order.</summary>
    private IReadOnlyList<WorkflowStep> DeclarationsOf(Scope scope)
        => scope.Group?.Steps ?? (scope.Parent is null ? run.Definition.Steps : []);

    /// <summary>The redirects the run owes, read once between two of its changes.</summary>
    private IReadOnlyList<FlowCoordinator.Redirect> Redirects => _reads.Redirects ??= run.Redirects;

    /// <summary>The askings of the run's advisor, as they stood when first read: one may end at any moment.</summary>
    private IReadOnlyList<(FlowInstance? Instance, bool Ended, bool LetsFoldsGoOn)> Advising => _reads.Advising ??= run.Advising;

    /// <summary>
    /// The first of <paramref name="scope"/> and those around it which <paramref name="has"/> holds of; null where it holds of
    /// none. Each scope is asked once between two changes of the run, however many below it ask: a step of the work it is
    /// made of (<see cref="DssHarness.Core.Work"/>).
    /// </summary>
    /// <param name="kept">What was found for the scopes asked already.</param>
    /// <param name="scope">The scope; null for none.</param>
    /// <param name="has">What is looked for.</param>
    private static Scope? Nearest(Dictionary<Scope, Scope?> kept, Scope? scope, Func<Scope, bool> has)
    {
        Scope? found = null;
        var at = scope;

        while (at is not null && !kept.TryGetValue(at, out found))
        {
            DssHarness.Core.Work.Step();

            if (has(at))
            {
                found = at;
                kept.Add(at, at);
                break;
            }

            at = at.Parent;
        }

        for (var below = scope; below is not null && !ReferenceEquals(below, at); below = below.Parent)
        {
            kept.Add(below, found);
        }

        return found;
    }

    /// <summary><paramref name="scope"/>, then each around it.</summary>
    private static IEnumerable<Scope> Around(Scope? scope)
    {
        for (var at = scope; at is not null; at = at.Parent)
        {
            yield return at;
        }
    }

    /// <summary>The scopes <paramref name="group"/> opened: a block's own, then each item's or iteration's in order.</summary>
    private static IReadOnlyList<Scope> ScopesOf(FlowInstance group)
        => group.OwnScope is { } own ? [own, .. group.Children] : group.Children;

    /// <summary>Every step <paramref name="scope"/> holds, at any depth.</summary>
    private static IEnumerable<FlowInstance> StepsWithin(Scope scope)
    {
        var scopes = new Stack<Scope>([scope]);

        while (scopes.TryPop(out var at))
        {
            foreach (var member in at.Members.Values)
            {
                yield return member;

                foreach (var inner in member.Step.IsGroup ? ScopesOf(member) : [])
                {
                    scopes.Push(inner);
                }
            }
        }
    }

    /// <summary>The place of <paramref name="scope"/>, an item of the group of work items a plan update changes; null for every other scope.</summary>
    private Place? PlaceOf(Scope scope)
    {
        if (run.Definition.Amend is not { } amend
            || scope.Group?.ForEach is null
            || !string.Equals(scope.Place!.Path, FlowScope.ScopeOf(amend.WhenAddScope), StringComparison.Ordinal))
        {
            return null;
        }

        return Named(amend.WhenAddScope) is { } add && Named(amend.WhenChangeScope) is { } change && Named(amend.WhenRemoveScope) is { } remove
            ? new(add, change, remove)
            : null;

        WorkflowStep? Named(string path)
            => DeclarationsOf(scope).FirstOrDefault(step => string.Equals(step.Name, path[(path.LastIndexOf('.') + 1)..], StringComparison.Ordinal));
    }

    /// <summary>Whether <paramref name="scope"/> leaves the place drawn in it: its item is of another kind now, and no step of the place has begun.</summary>
    private bool PlaceToLeave(Scope scope)
        => PlaceOf(scope) is { } place
            && ScopeDraws(scope, declaration: null)
            && scope.Members.GetValueOrDefault(place.Add.Name) is { } carried
            && !ReferenceEquals(carried.Step, place.Carrier(scope))
            && !place.All.Any(step => scope.Members.GetValueOrDefault(step.Name) is { StartedAt: not null });

    /// <summary>What was read of the run between two of its changes: each thing once, as it is first asked.</summary>
    private sealed class Reads
    {
        /// <summary>The redirects the run owes.</summary>
        public IReadOnlyList<FlowCoordinator.Redirect>? Redirects { get; set; }

        /// <summary>The askings of the run's advisor.</summary>
        public IReadOnlyList<(FlowInstance? Instance, bool Ended, bool LetsFoldsGoOn)>? Advising { get; set; }

        /// <summary>The scope the plan update under way is planned in, with each around it.</summary>
        public HashSet<Scope>? Held { get; set; }

        /// <summary>What each issue being fixed holds.</summary>
        public IReadOnlyList<FlowIssueHold>? IssueHolds { get; set; }

        /// <summary>Whether a step that settles an issue runs, or may start.</summary>
        public bool? IssueWork { get; set; }

        /// <summary>For each scope asked, the nearest brought to rest for a plan update.</summary>
        public Dictionary<Scope, Scope?> Ending { get; } = [];

        /// <summary>For each scope asked, the nearest iteration whose loop stands on a question its decision asked.</summary>
        public Dictionary<Scope, Scope?> Asking { get; } = [];

        /// <summary>For each scope asked, the nearest of a group that says it runs in the always phase.</summary>
        public Dictionary<Scope, Scope?> Always { get; } = [];

        /// <summary>For each scope asked, the one the plan update under way is planned in, where it is within it.</summary>
        public Dictionary<Scope, Scope?> InHeld { get; } = [];
    }

    /// <summary>The place of a work item: the steps that add, change and take back its work, one of which carries it.</summary>
    /// <param name="Add">The step that adds it.</param>
    /// <param name="Change">The step that does it again, changed.</param>
    /// <param name="Remove">The step that takes it back.</param>
    private sealed record Place(WorkflowStep Add, WorkflowStep Change, WorkflowStep Remove)
    {
        /// <summary>The three, the add step first.</summary>
        public IReadOnlyList<WorkflowStep> All => [Add, Change, Remove];

        /// <summary>Whether <paramref name="step"/> is one of the three.</summary>
        public bool Has(WorkflowStep step) => All.Any(one => ReferenceEquals(one, step));

        /// <summary>The step that carries the item of <paramref name="scope"/>, by its kind.</summary>
        public WorkflowStep Carrier(Scope scope)
            => scope.WorkItemKind switch
            {
                FlowUpdatePieceKinds.Changed => Change,
                FlowUpdatePieceKinds.Removed => Remove,
                _ => Add,
            };

        /// <summary>What of the place is drawn: the step that carries it, where nothing is held by the add step's name, and each other but the add step that is not drawn yet.</summary>
        public IEnumerable<WorkflowStep> ToDraw(Scope scope)
        {
            var carrier = Carrier(scope);
            var drawn = scope.Instantiated.Contains(Add.Name);

            return All.Where(step => ReferenceEquals(step, carrier) ? !drawn : !ReferenceEquals(step, Add) && (!drawn || !scope.Instantiated.Contains(step.Name)));
        }
    }
}
