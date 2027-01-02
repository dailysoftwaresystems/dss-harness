using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a run keeps of its instances as it makes them and as each changes: what its own values (<c>run</c>) are read from -
/// its checks, its loops that say what they leave, its class-closure checks and routings, the steps that assumed, the steps
/// that made each agent, and how many of the run's own steps, never its always steps, are paused, ended the run or were
/// passed over - what its status is read from - the steps that run, those that ask, whether any failure ended the run and
/// which ended it for good, whether any instance is left of it and which endings owe a raise - which instances changed since the run's records
/// were last told of them (<see cref="FlowStepsSaid"/>) - and, for each question the run asks of its instances as it goes on,
/// the instances that answer it: the visits of a step and of a name in a scope, the instances of a group, what an instance raised, what a redirect
/// left, the triages of an issue, those that stop the step that raised them, those that name an instance, the fixes at work, what never started, what stands open, what ended done last, the failures in the order they ended. The one
/// owner of each, told by the instance itself as it changes (<see cref="FlowInstance.Tell"/>,
/// <see cref="FlowInstance.Reckon"/>): a read of it goes over what it is made of alone, never over every instance the run
/// made - a work item's affected tests the entries that item keeps alone (<see cref="FlowAffectedEntries.Of"/>). What admission
/// decides is not kept here: what holds each step not started is (<see cref="FlowHolds{TStep}"/>), so a walk asks again only
/// the steps whose cause turned and those asked at each walk, and looks at the ready ones by queue (<see cref="FlowQueues{T}"/>),
/// never at every step not started.
/// </summary>
internal sealed class FlowRunKept
{
    /// <summary>Each instance the run holds, with where the run made it and how it stood as it was last counted.</summary>
    private readonly Dictionary<FlowInstance, Held> _held = new(ReferenceEqualityComparer.Instance);

    private readonly FlowMadeOrder.Stored _checks = new();
    private readonly List<FlowInstance> _leaving = [];
    private readonly List<FlowInstance> _closing = [];

    private readonly FlowMadeOrder.Stored _assuming = new();
    private readonly FlowMadeOrder.Stored _running = new();
    private readonly FlowMadeOrder.Stored _open = new();
    private readonly FlowMadeOrder.Stored _asking = new();
    private readonly FlowMadeOrder.Stored _questioned = new();
    private readonly FlowMadeOrder.Stored _owing = new();
    private readonly FlowMadeOrder.Stored _unnamed = new();
    private readonly FlowMadeOrder.Stored _notStarted = new();
    private readonly FlowMadeOrder.Stored _stopped = new();
    private readonly FlowMadeOrder.Stored _passingBy = new();
    private readonly FlowMadeOrder.Stored _recoveredDone = new();
    private readonly FlowMadeOrder.Stored _alwaysWaiting = new();
    private readonly FlowMadeOrder.Stored _undrawn = new();
    private readonly FlowMadeOrder.Stored _leftAtRest = new();
    private readonly FlowMadeOrder.Stored _admissionOwed = new();
    private readonly FlowMadeOrder.Stored _owingIssues = new();
    private readonly FlowMadeOrder.Stored _lingering = new();
    private readonly FlowMadeOrder.Stored _handled = new();
    private readonly FlowMadeOrder.Stored _triages = new();

    /// <summary>Each instance whose failure ended the run for good.</summary>
    private readonly FlowMadeOrder.Stored _endedForGood = new();

    /// <summary>Each instance that changed since the run's records were last told of it.</summary>
    private readonly FlowMadeOrder.Stored _changed = new();

    /// <summary>For each agent's name: each instance that names it as the agent it makes.</summary>
    private readonly Dictionary<string, FlowMadeOrder.Stored> _makers = new(StringComparer.Ordinal);

    /// <summary>For each agent a reasoning step made as its own: each instance that made it, and those of them that have not ended past going on.</summary>
    private readonly Dictionary<string, FlowMadeOrder.Stored> _ownVisits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FlowMadeOrder.Stored> _ownVisitsGoingOn = new(StringComparer.Ordinal);

    /// <summary>For each declared step: each visit of it (<see cref="FlowInstance.IsVisitOf"/>).</summary>
    private readonly Dictionary<FlowScope.Placed, FlowMadeOrder.Stored> _visitsOf = [];

    /// <summary>
    /// For each declared step and each item of a <c>forEach</c> its visits stand in: each visit of it there - the nearest item
    /// around it (<see cref="FlowInstanceTree.ItemOrNone"/>), null for one that stands in none.
    /// </summary>
    private readonly Dictionary<(FlowScope.Placed Place, string? Item), FlowMadeOrder.Stored> _visitsInItem = [];

    /// <summary>For each declared group: each instance of it - each visit, and each item and iteration of a loop's visit, which have no scope of their own to stand in.</summary>
    private readonly Dictionary<FlowScope.Placed, FlowMadeOrder.Stored> _groupsAt = [];

    /// <summary>For each declared step: each visit of it that has not ended past going on (<see cref="FlowCoordinator.PastGoingOn"/>).</summary>
    private readonly Dictionary<FlowScope.Placed, FlowMadeOrder.Stored> _goingOn = [];

    /// <summary>For each declared reason step: each instance that made an agent of its own no deletion took.</summary>
    private readonly Dictionary<FlowScope.Placed, FlowMadeOrder.Stored> _ownAgents = [];

    /// <summary>The agents this session deleted as their work was over: the session's one holder of them, which the engine asks (<see cref="IsDeleted"/>).</summary>
    private readonly HashSet<string> _deletedAgents = new(StringComparer.Ordinal);

    /// <summary>For each scope and name: each visit the scope held under it (<see cref="FlowInstance.HeldAs"/>).</summary>
    private readonly Dictionary<(Scope Scope, string Name), FlowMadeOrder.Stored> _visitsIn = [];

    /// <summary>For each scope and declared step: each visit of that step the scope held, under whatever name it held it.</summary>
    private readonly Dictionary<(Scope Scope, FlowScope.Placed Place), FlowMadeOrder.Stored> _placedIn = [];

    /// <summary>For each instance: each it raised (<see cref="FlowInstance.RaisedBy"/>).</summary>
    private readonly Dictionary<FlowInstance, FlowMadeOrder.Stored> _raisedBy = [];
    private readonly Dictionary<FlowInstance, FlowMadeOrder.Stored> _fixingFor = [];

    /// <summary>
    /// For each instance and each attempt of it: each it raised for that attempt's ending (<see cref="FlowInstance.RaisedBy"/>,
    /// <see cref="FlowInstance.RaisedByAttempt"/>).
    /// </summary>
    private readonly Dictionary<(FlowInstance Source, int Attempt), FlowMadeOrder.Stored> _raisedFor = [];

    /// <summary>For each instance and each attempt of it: each of those that is a handler's visit or the recovery's (<see cref="AnsweringFor"/>).</summary>
    private readonly Dictionary<(FlowInstance Source, int Attempt), FlowMadeOrder.Stored> _answeringFor = [];

    /// <summary>For each plan update, by its id: each instance it raised (<see cref="FlowInstance.RaisedByUpdate"/>).</summary>
    private readonly Dictionary<string, FlowMadeOrder.Stored> _raisedByUpdate = new(StringComparer.Ordinal);

    /// <summary>For each plan update, by its id: each loop it placed work owed to the next iteration of (<see cref="FlowInstance.OwedIterationBy"/>).</summary>
    private readonly Dictionary<string, FlowMadeOrder.Stored> _owedBy = new(StringComparer.Ordinal);

    /// <summary>For each id of one a redirect followed: each instance that redirect left (<see cref="FlowInstance.LeftBy"/>).</summary>
    private readonly Dictionary<string, FlowMadeOrder.Stored> _leftBy = new(StringComparer.Ordinal);

    /// <summary>For each work item, by its id: each visit of a step, by its scope and the name it is held by there, that the engine answered for that item's folded work (<see cref="FlowInstance.AnsweredFor"/>).</summary>
    private readonly Dictionary<(Scope Scope, string Name, string Item), FlowMadeOrder.Stored> _answeredFor = [];

    /// <summary>For each instance that raised one: each triage it raised whose issue stops it (<see cref="FlowPreExistingReport.Blocks"/>).</summary>
    private readonly Dictionary<FlowInstance, FlowMadeOrder.Stored> _stopping = [];

    /// <summary>For each instance's id: each triage that ended done naming that instance's issue (<see cref="FlowCoordinator.NamedIdOf"/>), by the id its name reads as.</summary>
    private readonly Dictionary<string, FlowMadeOrder.Stored> _namers = new(StringComparer.Ordinal);

    /// <summary>For each issue, by its title at its place: each instance that holds it (<see cref="FlowInstance.Issue"/>).</summary>
    private readonly Dictionary<(string Title, string Where), FlowMadeOrder.Stored> _ofIssue = [];

    /// <summary>
    /// For each issue, by its title at its place: each instance that holds it and may hold a repeat of it
    /// (<see cref="FlowInstance.MayHoldIssue"/>; <see cref="FlowCoordinator.HoldsIssue"/> asks the rest of it).
    /// </summary>
    private readonly Dictionary<(string Title, string Where), FlowMadeOrder.Stored> _holdingIssue = [];

    /// <summary>For each issue, by its title at its place: each visit of a recovery at work that the triage holding it raised (<see cref="FixingIssue"/>).</summary>
    private readonly Dictionary<(string Title, string Where), FlowMadeOrder.Stored> _fixingIssue = [];

    /// <summary>For each issue, by its title at its place: each visit of a recovery that ended done and that the triage holding it raised, by where it ended (<see cref="FixedIssue"/>).</summary>
    private readonly Dictionary<(string Title, string Where), FlowKeyedOrder<long>> _fixedIssue = [];

    /// <summary>The same visits, in the order the run made them (<see cref="FixedIssueMade"/>).</summary>
    private readonly Dictionary<(string Title, string Where), FlowMadeOrder.Stored> _fixedIssueMade = [];

    /// <summary>The same, for each issue and each step that raised the instance that holds it (<see cref="FlowInstance.RaisedBy"/>).</summary>
    private readonly Dictionary<(string Title, string Where, FlowInstance RaisedBy), FlowMadeOrder.Stored> _holdingIssueOf = [];

    /// <summary>Every instance of a step that holds an issue, by the issue's key, the step's name and what raised it (<see cref="OfReport"/>).</summary>
    private readonly Dictionary<(string Title, string Where, string Step, FlowInstance? RaisedBy), FlowMadeOrder.Stored> _ofReport = [];

    /// <summary>For each way a failure left the run: each instance whose failure stands so.</summary>
    private readonly Dictionary<FlowFailure, FlowMadeOrder.Stored> _failed = [];

    /// <summary>For each way a failure left the run: each instance whose failure stands so, in the order they ended, each with its spelling.</summary>
    private readonly Dictionary<FlowFailure, FlowEndedOrder> _failedByEnd = [];

    /// <summary>Each instance that failed and whose failure something took, in the order they ended, each with its spelling.</summary>
    private readonly FlowEndedOrder _handledByEnd = new();

    /// <summary>For each step as it was declared: each instance of it that ended done, in the order the run made them.</summary>
    private readonly Dictionary<WorkflowStep, FlowMadeOrder.Stored> _doneMade = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// For each scope and each declared step: each visit of that step that ended done standing in that scope, or in one within
    /// it that a look down the groups declared between the two comes to, by when it did - each kept under every such scope
    /// (<see cref="ScopesFinding"/>) as it ends done.
    /// </summary>
    private readonly Dictionary<(Scope Scope, FlowScope.Placed Place), FlowKeyedOrder<DateTimeOffset>> _doneWithin = [];

    private readonly FlowKeyedOrder<DateTimeOffset> _pushed = new();
    private readonly FlowKeyedOrder<DateTimeOffset> _started = new();

    /// <summary>For each declared check: how many of its instances have ended - done, failed, skipped or never reached.</summary>
    private readonly Dictionary<FlowScope.Placed, int> _ended = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// For each scope a handler's bound counts in and each handler's place: how many of its visits an ending raised
    /// (<see cref="FlowInstance.BoundIn"/>).
    /// </summary>
    private readonly Dictionary<(Scope Loop, FlowScope.Placed Place), int> _raisedIn = [];

    /// <summary>
    /// For each step a visit of the recovery sent back: how many take-ins raised for it have not ended
    /// (<see cref="TakingIn"/>); a step with none has no entry.
    /// </summary>
    private readonly Dictionary<FlowInstance, int> _takingIn = [];

    /// <summary>The run's steps as its records were last told of them.</summary>
    private readonly FlowStepsSaid _said;

    /// <summary>The run's instances as its engine holds them, which read the ids a triage's answer names (<see cref="FlowInstanceTree.Find"/>).</summary>
    private readonly FlowInstanceTree _ids;

    /// <summary>
    /// Told of each instance as it is taken and as anything of it changes, whether a record says it or not: the run's
    /// schedule, which looks again at what that change may have turned. Null where nothing is told.
    /// </summary>
    public Action<FlowInstance>? Turned { get; set; }

    private int _made;
    private int _endedTheRun;

    /// <summary>What a run keeps of its instances, which <paramref name="ids"/> holds.</summary>
    /// <param name="ids">The run's instances as its engine holds them.</param>
    public FlowRunKept(FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _said = new FlowStepsSaid(ids);
        _ids = ids;
    }
    private int _unended;

    /// <summary>How many of the run's own steps are paused.</summary>
    public int Paused { get; private set; }

    /// <summary>How many of the run's own steps failed where the failure ended the run (<see cref="FlowFailure.EndedRun"/>).</summary>
    public int EndedRun { get; private set; }

    /// <summary>How many of the run's own steps failed and were passed over (<see cref="FlowFailure.PassedOver"/>).</summary>
    public int PassedOver { get; private set; }

    /// <summary>Whether a failure that ended the run stands, an always step's among them (<see cref="FlowFailure.EndedRun"/>).</summary>
    public bool EndedByAFailure => _endedTheRun > 0;

    /// <summary>
    /// Every instance whose failure a person's <c>fail</c> ended the run over (<see cref="FlowInstance.EndsTheRunForGood"/>), an
    /// always step's among them, in the order the run made them: where there is one, no session runs anything more but the
    /// always steps.
    /// </summary>
    public FlowMadeOrder EndedForGood => _endedForGood;

    /// <summary>Whether any instance is itself unended (<see cref="FlowInstance.IsUnended"/>): left of the run, or ended with its failure owed.</summary>
    public bool AnyUnended => _unended > 0;

    /// <summary>Every instance of a check (<see cref="FlowChecks.IsCheck"/>), in the order the run made them.</summary>
    public FlowMadeOrder Checks => _checks;

    /// <summary>Every instance of a <c>repeat</c> that says what it leaves, in the order the run made them.</summary>
    public IReadOnlyList<FlowInstance> Leaving => _leaving;

    /// <summary>Every instance of a class-closure check or a routing of findings (<see cref="FlowClosureRecords"/>), in the order the run made them.</summary>
    public IReadOnlyList<FlowInstance> Closing => _closing;

    /// <summary>Every instance that assumed anything, in the order the run made them.</summary>
    public IEnumerable<FlowInstance> Assuming => _assuming;

    /// <summary>Every step that runs - never a group, which is only bookkeeping over its members - in the order the run made them.</summary>
    public FlowMadeOrder Running => _running;

    /// <summary>Every group that stands open, its members at work.</summary>
    public FlowMadeOrder Open => _open;

    /// <summary>Every instance paused on a question it asked, in the order the run made them.</summary>
    public FlowMadeOrder Asking => _asking;

    /// <summary>Every instance with a question of its own, however it stands (<see cref="FlowInstance.WaitingQuestion"/>).</summary>
    public FlowMadeOrder Questioned => _questioned;

    /// <summary>
    /// Every ending that owes a raise (<see cref="FlowInstance.RaisesOwed"/>), in the order the run made them: one that may owe
    /// one (<see cref="FlowInstance.MayOweARaise"/>), in a scope, with a handler its record holds owed or raised and no visit of it raised for that
    /// ending (<see cref="FlowCoordinator.RaisedForTheEnding"/>). Kept as the ending and each visit raised for it change, a
    /// handler at a time (<see cref="Owed"/>), so whether any ending owes one - asked at every change of the run - is one look,
    /// never a walk of every ending that may owe one and of what each raised.
    /// </summary>
    public FlowMadeOrder Owing => _owing;

    /// <summary>Every instance that never started and waits to, a group among them where a record says one so.</summary>
    public FlowMadeOrder NotStarted => _notStarted;

    /// <summary>
    /// Every instance a pause or a stop stopped, a group among them: what a session that goes on runs again or opens again,
    /// so its start reads them alone, never every instance the run made.
    /// </summary>
    public FlowMadeOrder Stopped => _stopped;

    /// <summary>
    /// Every ending whose record says a handler of it passed by (<see cref="FlowInstance.StandsAsAnEnding"/>): what a
    /// session's start draws passed by where no visit of it is in the scope, read alone.
    /// </summary>
    public FlowMadeOrder PassingBy => _passingBy;

    /// <summary>
    /// Every visit of the recovery raised for a failure that ended done: what a session's start goes on from to where its
    /// onSuccess sends the run, read alone.
    /// </summary>
    public FlowMadeOrder RecoveredDone => _recoveredDone;

    /// <summary>Every always step that never started and waits to (<see cref="FlowInstance.IsAlways"/>): what the always phase begins for, beside the always steps not drawn yet.</summary>
    public FlowMadeOrder AlwaysWaiting => _alwaysWaiting;

    /// <summary>Every step not started that no pass drew (<see cref="FlowInstance.DrawnIn"/>).</summary>
    public FlowMadeOrder Undrawn => _undrawn;

    /// <summary>
    /// Every instance the end of a run left NotRun (<see cref="FlowNotRunCause.RunEnded"/>), and every step no handler's that a
    /// failed dependency left so (<see cref="FlowNotRunCause.DependencyFailed"/>): what a session that goes on takes back to
    /// draw again, so its start reads them alone, never every instance the run made.
    /// </summary>
    public FlowMadeOrder LeftAtRest => _leftAtRest;

    /// <summary>Every instance whose record says its admission is owed (<see cref="FlowInstance.AdmissionOwed"/>): what a session's start admits.</summary>
    public FlowMadeOrder AdmissionOwed => _admissionOwed;

    /// <summary>Every instance that owes the triage of issues it reported (<see cref="FlowInstance.IssuesOwed"/>): what a session's start raises it for.</summary>
    public FlowMadeOrder OwingIssues => _owingIssues;

    /// <summary>Every instance a runner outlived an attempt of (<see cref="FlowInstance.Lingering"/>).</summary>
    public FlowMadeOrder Lingering => _lingering;

    /// <summary>Every instance that failed and whose failure something took (<see cref="FlowInstance.HandledBy"/>).</summary>
    public FlowMadeOrder Handled => _handled;

    /// <summary>Every triage (<see cref="FlowCoordinator.IsTriage"/>), in the order their issues were taken.</summary>
    public FlowMadeOrder Triages => _triages;

    /// <summary>Every push that ended done and said the commit it pushed, by when it ended.</summary>
    public FlowKeyedOrder<DateTimeOffset> Pushed => _pushed;

    /// <summary>Every step that began, by when it did - never a group.</summary>
    public FlowKeyedOrder<DateTimeOffset> Started => _started;

    /// <summary>Every visit of the step declared at <paramref name="place"/> (<see cref="FlowInstance.IsVisitOf"/>), whatever scope it stands in.</summary>
    /// <param name="place">The declared step.</param>
    public FlowMadeOrder VisitsOf(FlowScope.Placed place) => Of(_visitsOf, place);

    /// <summary>
    /// Every visit of the step declared at <paramref name="place"/> (<see cref="FlowInstance.IsVisitOf"/>) that stands in the
    /// item <paramref name="item"/> of a <c>forEach</c> - the nearest item around it (<see cref="FlowInstanceTree.ItemOrNone"/>)
    /// - or, where it is null, in none: a step declared inside a <c>forEach</c>'s item has its visits per item, each item's
    /// found in one look, never by going over every item's.
    /// </summary>
    /// <param name="place">The declared step.</param>
    /// <param name="item">The id of the item; null for none.</param>
    public FlowMadeOrder VisitsOf(FlowScope.Placed place, string? item) => Of(_visitsInItem, (place, item));

    /// <summary>The id of the nearest item of a <c>forEach</c> <paramref name="visit"/>, a visit the run holds, stands in, as it was read once as the run took it; null where it stands in none. One look.</summary>
    /// <param name="visit">A visit the run holds.</param>
    public string? ItemOf(FlowInstance visit) => _held[visit].Item;

    /// <summary>
    /// Every instance of the group declared at <paramref name="place"/>, whatever scope it stands in: each visit of it, and each
    /// item and iteration of a loop's visit (<see cref="FlowInstance.IsVisitOf"/> answers false for those).
    /// </summary>
    /// <param name="place">The declared group.</param>
    public FlowMadeOrder GroupsAt(FlowScope.Placed place) => Of(_groupsAt, place);

    /// <summary>Every visit of the step declared at <paramref name="place"/> that has not ended past going on (<see cref="FlowCoordinator.PastGoingOn"/>).</summary>
    /// <param name="place">The declared step.</param>
    public FlowMadeOrder GoingOn(FlowScope.Placed place) => Of(_goingOn, place);

    /// <summary>For each declared reason step that made an agent of its own: each instance of it whose agent no deletion of this session took.</summary>
    public IEnumerable<(FlowScope.Placed Maker, FlowMadeOrder Agents)> OwnAgents => _ownAgents.Select(static own => (own.Key, (FlowMadeOrder)own.Value));

    /// <summary>Every visit of a reasoning step that made <paramref name="agent"/> its own, whether a deletion took it since or not.</summary>
    /// <param name="agent">The agent's name.</param>
    public FlowMadeOrder OwnVisitsOf(string agent) => Of(_ownVisits, agent);

    /// <summary>Those of <see cref="OwnVisitsOf"/> that have not ended past going on (<see cref="FlowCoordinator.PastGoingOn"/>).</summary>
    /// <param name="agent">The agent's name.</param>
    public FlowMadeOrder OwnVisitsGoingOn(string agent) => Of(_ownVisitsGoingOn, agent);

    /// <summary>Whether this session deleted <paramref name="agent"/> as its work was over.</summary>
    /// <param name="agent">The agent's name.</param>
    public bool IsDeleted(string agent) => _deletedAgents.Contains(agent);

    /// <summary>Lets go of the instances that made <paramref name="agent"/>, an agent of a reason step's own whose work is over (<see cref="OwnAgents"/>).</summary>
    /// <param name="agent">The agent's name.</param>
    public void AgentDeleted(string agent)
    {
        _ = _deletedAgents.Add(agent);

        foreach (var made in Of(_makers, agent))
        {
            if (_ownAgents.TryGetValue(made.Place, out var own))
            {
                own.TakeOut(made);
            }
        }
    }

    /// <summary>Every visit <paramref name="scope"/> held under <paramref name="name"/>, those a later one took the place of among them.</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="name">The name it held them under (<see cref="FlowInstance.HeldAs"/>).</param>
    public FlowMadeOrder VisitsIn(Scope scope, string name) => Of(_visitsIn, (scope, name));

    /// <summary>
    /// Every visit of the step declared at <paramref name="place"/> that <paramref name="scope"/> held, under whatever name -
    /// its own, or each item's - those a later one took the place of among them: as many looks as there are of them, never
    /// one for each visit the scope holds of every other step.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="place">The declared step.</param>
    public FlowMadeOrder PlacedIn(Scope scope, FlowScope.Placed place) => Of(_placedIn, (scope, place));

    /// <summary>Every instance <paramref name="source"/> raised (<see cref="FlowInstance.RaisedBy"/>).</summary>
    /// <param name="source">The instance that raised them.</param>
    public FlowMadeOrder RaisedBy(FlowInstance source) => Of(_raisedBy, source);

    /// <summary>
    /// Every visit of a recovery at work (<see cref="FlowInstance.IsAtWork"/>) that <paramref name="source"/> raised: what a fix's part of
    /// the holds reads of its visits, never every visit the source raised, however many of them ended.
    /// </summary>
    /// <param name="source">The triage or the failed step whose fix they are.</param>
    public FlowMadeOrder FixingFor(FlowInstance source) => Of(_fixingFor, source);

    /// <summary>
    /// Every instance <paramref name="source"/> raised for the ending of its attempt <paramref name="attempt"/>
    /// (<see cref="FlowInstance.RaisedByAttempt"/>): what that ending raised alone, never what every other attempt of it did,
    /// so a look at one ending costs what it raised however many times the source was run again in place.
    /// </summary>
    /// <param name="source">The instance that raised them.</param>
    /// <param name="attempt">The attempt whose ending raised them.</param>
    public FlowMadeOrder RaisedFor(FlowInstance source, int attempt) => Of(_raisedFor, (source, attempt));

    /// <summary>
    /// Those of them (<see cref="RaisedFor"/>) that are a handler's visit or the recovery's: what is left with an ending the run leaves, read
    /// without the triages of the issues it reported, however many it did.
    /// </summary>
    /// <param name="source">The instance that raised them.</param>
    /// <param name="attempt">The attempt whose ending raised them.</param>
    public FlowMadeOrder AnsweringFor(FlowInstance source, int attempt) => Of(_answeringFor, (source, attempt));

    /// <summary>
    /// Every triage <paramref name="source"/> raised whose issue stops it (<see cref="FlowPreExistingReport.Blocks"/>), save one whose step went on for what a person had decided of it, whatever fixes it since (<see cref="FlowCoordinator.WasDecidedByAPerson"/>), and one whose wait closed a circle (<see cref="FlowCoordinator.WaitIsCut"/>) or was let go for one (<see cref="FlowInstance.WaitsLetGo"/>): what a
    /// step waits to see settled before it runs again, read without a walk of everything else it raised.
    /// </summary>
    /// <param name="source">The step that raised them.</param>
    public FlowMadeOrder Stopping(FlowInstance source) => Of(_stopping, source);

    /// <summary>
    /// Every triage that ended done naming the issue of the instance whose id is <paramref name="id"/> - joining it or
    /// repeating it (<see cref="FlowCoordinator.NamedIdOf"/>), its answer's spelling read as the id it names as it ended, as
    /// the engine reads a name (<see cref="FlowInstanceTree.Find"/>) - in the order the run made them: what names that
    /// instance, read without a walk of every triage that names another.
    /// </summary>
    /// <param name="id">The instance's id (<see cref="FlowInstance.Id"/>).</param>
    public FlowMadeOrder NamersOf(string id) => Of(_namers, id);

    /// <summary>Whether <paramref name="instance"/> is a triage the run holds that ended done naming another's issue - joining it or repeating it: one look.</summary>
    /// <param name="instance">An instance.</param>
    public bool Names(FlowInstance instance)
    {
        Work.Step();
        return _held.TryGetValue(instance, out var held) && held.Standing.Named is not null;
    }

    /// <summary>Every instance the plan update <paramref name="update"/> raised (<see cref="FlowInstance.RaisedByUpdate"/>).</summary>
    /// <param name="update">The update's id.</param>
    public FlowMadeOrder RaisedByUpdate(string update) => Of(_raisedByUpdate, update);

    /// <summary>
    /// Every loop the plan update <paramref name="update"/> placed work owed to the next iteration of
    /// (<see cref="FlowInstance.OwedIterationBy"/>): what is asked of the updates that owe work still, never every loop an
    /// update ever owed work.
    /// </summary>
    /// <param name="update">The update's id.</param>
    public FlowMadeOrder OwedBy(string update) => Of(_owedBy, update);

    /// <summary>
    /// Told by <paramref name="loop"/>, one it keeps, that the plan update <paramref name="update"/> owes its next iteration
    /// work from now on (<see cref="FlowInstance.OweAnIteration"/>): kept under that update, once, and counted as it stands now.
    /// </summary>
    /// <param name="loop">The loop.</param>
    /// <param name="update">The update's id.</param>
    public void OwesAnIteration(FlowInstance loop, string update)
    {
        ArgumentNullException.ThrowIfNull(loop);
        At(_owedBy, update).Put(loop);
        Reckoned(loop);
    }

    /// <summary>Every instance the redirect that followed <paramref name="handler"/> left (<see cref="FlowInstance.LeftBy"/>).</summary>
    /// <param name="handler">The id of the instance whose end it followed.</param>
    public FlowMadeOrder LeftBy(string handler) => Of(_leftBy, handler);

    /// <summary>Every visit of the step named <paramref name="name"/> in <paramref name="scope"/> the engine answered for the folded work of <paramref name="item"/> (<see cref="FlowInstance.AnsweredFor"/>).</summary>
    /// <param name="scope">The scope.</param>
    /// <param name="name">The name the step is held by there.</param>
    /// <param name="item">The id of the item's instance.</param>
    public FlowMadeOrder AnsweredFor(Scope scope, string name, string item) => Of(_answeredFor, (scope, name, item));

    /// <summary>
    /// Every instance of the step <paramref name="instance"/> is of that holds its issue and was raised by what raised it -
    /// the triages one reporter raised for one issue, each again of the one before (<see cref="FlowCoordinator"/>'s
    /// <c>AgainOf</c>); none where it holds no issue. A look costs those, never every triage the issue had.
    /// </summary>
    /// <param name="instance">An instance of the run.</param>
    public FlowMadeOrder OfReport(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        return ReportOf(instance) is { } report ? Of(_ofReport, report) : FlowMadeOrder.None;
    }

    /// <summary>
    /// What <paramref name="instance"/> is found by among those of its report (<see cref="OfReport"/>): its issue, its step and what
    /// raised it; null where it holds no issue. Two of one issue that different steps reported are of two reports.
    /// </summary>
    /// <param name="instance">An instance of the run.</param>
    public static (string Title, string Where, string Step, FlowInstance? RaisedBy)? ReportOf(FlowInstance instance)
        => instance.Issue?.Key() is var (title, where) ? (title, where, instance.Step.Name, instance.RaisedBy) : null;

    /// <summary>Every instance that holds <paramref name="issue"/>: one of its key (<see cref="FlowPreExistingReport.Key"/>).</summary>
    /// <param name="issue">The issue.</param>
    public FlowMadeOrder OfIssue(FlowPreExistingReport issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return Of(_ofIssue, issue.Key());
    }

    /// <summary>
    /// Every instance that holds <paramref name="issue"/> - one of its title at its place - and may hold a repeat of it: left
    /// of the run, or ended done. One that failed, was skipped or never ran holds nothing, and is never among them, so a
    /// look for what holds an issue costs those that may, never every triage the issue ever had.
    /// </summary>
    /// <param name="issue">The issue.</param>
    /// <param name="raisedBy">The step that raised the instance, where only one it raised holds the issue; null for any.</param>
    public FlowMadeOrder HoldingIssue(FlowPreExistingReport issue, FlowInstance? raisedBy = null)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var key = issue.Key();
        return raisedBy is null ? Of(_holdingIssue, key) : Of(_holdingIssueOf, (key.Title, key.Where, raisedBy));
    }

    /// <summary>
    /// Every visit of a recovery at work (<see cref="FlowInstance.IsAtWork"/>) raised by a triage that holds <paramref name="issue"/>: what
    /// another fix of that issue waits for, never looked for among every triage that holds it, however many do.
    /// </summary>
    /// <param name="issue">The issue, by its title at its place.</param>
    public FlowMadeOrder FixingIssue((string Title, string Where) issue) => Of(_fixingIssue, issue);

    /// <summary>
    /// Every visit of a recovery that ended done, raised by a triage that holds <paramref name="issue"/>, by where each ended
    /// in the run's own order (<see cref="FlowInstance.EndedIn"/>): whether a report met the issue after a fix of it asks the
    /// one that ended first, never every triage that holds it and every visit each raised.
    /// </summary>
    /// <param name="issue">The issue.</param>
    public FlowKeyedOrder<long> FixedIssue(FlowPreExistingReport issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return _fixedIssue.TryGetValue(issue.Key(), out var held) ? held : new();
    }

    /// <summary>The visits of <see cref="FixedIssue"/> in the order the run made them: which of them a later visit goes on from asks the one made last.</summary>
    /// <param name="issue">The issue.</param>
    public FlowMadeOrder FixedIssueMade(FlowPreExistingReport issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return Of(_fixedIssueMade, issue.Key());
    }

    /// <summary>Every instance whose failure left the run as <paramref name="failure"/> says.</summary>
    /// <param name="failure">How the failure left it.</param>
    public FlowMadeOrder Failed(FlowFailure failure) => Of(_failed, failure);

    /// <summary>
    /// Every instance whose failure left the run as <paramref name="failure"/> says, in the order they ended, each with its
    /// whole spelling, as the order stands now (<see cref="FlowEndedOrder.Now"/>): one look, however many it holds, and none of
    /// them spelt again - what a session's end says of them costs what changed since the one before.
    /// </summary>
    /// <param name="failure">How the failure left it.</param>
    public FlowEndedOrder.Taken FailedByEnd(FlowFailure failure) => _failedByEnd.TryGetValue(failure, out var held) ? held.Now : FlowEndedOrder.Taken.None;

    /// <summary>Every instance that failed and whose failure something took (<see cref="Handled"/>), in the order they ended, as <see cref="FailedByEnd"/> hands them.</summary>
    public FlowEndedOrder.Taken HandledByEnd => _handledByEnd.Now;

    /// <summary>Every instance of <paramref name="step"/> that ended done, in the order the run made them.</summary>
    /// <param name="step">The step as it was declared.</param>
    public FlowMadeOrder DoneMade(WorkflowStep step) => Of(_doneMade, step);

    /// <summary>
    /// The visit of <paramref name="step"/> made after <paramref name="since"/> that ended done last - by when it ended, then
    /// by where the run made it; null where none of those ended done. Only the visits
    /// made after <paramref name="since"/> are looked at, never every one that ended done before it, however many did.
    /// </summary>
    /// <param name="step">The step as it was declared.</param>
    /// <param name="since">The instance whose later visits of the step are considered, by the order the run made them.</param>
    public FlowInstance? DoneLastMadeAfter(WorkflowStep step, FlowInstance since)
    {
        ArgumentNullException.ThrowIfNull(since);

        FlowInstance? last = null;
        DateTimeOffset lastAt = default;

        foreach (var visit in Of(_doneMade, step).MadeAfter(since))
        {
            var at = _held[visit].Standing.DoneAt!.Value;

            if (last is null || at > lastAt || (at == lastAt && visit.MadeAt > last.MadeAt))
            {
                (last, lastAt) = (visit, at);
            }
        }

        return last;
    }

    /// <summary>
    /// Every visit of the step declared at <paramref name="place"/> that ended done standing in <paramref name="scope"/>, or in
    /// a scope within it, at any depth, that a look down the groups declared between the two comes to (as
    /// <c>FlowCoordinator.VisitsWithin</c> looks; <see cref="ScopesFinding"/>), the one that did last first - by when it ended, then by where the run made it: a reader that
    /// wants the newest that meets a test of its own looks at those past it alone, never at every visit of the step.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="place">The declared step.</param>
    public IEnumerable<FlowInstance> DoneWithin(Scope scope, FlowScope.Placed place) => _doneWithin.TryGetValue((scope, place), out var done) ? done.Newest : [];

    /// <summary>
    /// Every instance begun and not ended whose step names an agent - with its <c>in</c> or <c>of</c>, or that of the work it
    /// goes on with - and that was given none, in the order the run made them. In a definition that was checked, whose steps
    /// wait for the agent they name, such a step never ran: the agent's making failed and was passed over, and the step failed
    /// as it was drawn and asks about it.
    /// </summary>
    public IEnumerable<FlowInstance> Unnamed => _unnamed;

    /// <summary>
    /// Takes <paramref name="instance"/>, the newest the run made, as it stands: one step, and each later change of it is told
    /// by the instance itself.
    /// </summary>
    /// <param name="instance">The instance.</param>
    public void Take(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        Work.Step();

        instance.MadeAt = _made++;
        var held = new Held(Standing.Of(instance, _ids)) { Item = instance.DeclaredScope is null ? null : _ids.ItemOrNone(instance.Id) };
        _held.Add(instance, held);

        if (FlowChecks.IsCheck(instance.Step))
        {
            _checks.Put(instance);
        }

        if (instance.Step.Repeat?.Leftover is not null)
        {
            _leaving.Add(instance);
        }

        if (FlowClosureRecords.Reads(instance.Step.IsGroup ? null : instance.Step.Type))
        {
            _closing.Add(instance);
        }

        Keep(instance.Step.IsGroup ? At(_groupsAt, instance.Place) : null, instance, 1);

        if (instance.DeclaredScope is { } scope)
        {
            Keep(At(_visitsOf, instance.Place), instance, 1);
            Keep(At(_visitsInItem, (instance.Place, held.Item)), instance, 1);
            Keep(At(_visitsIn, (scope, instance.HeldAs)), instance, 1);
            Keep(At(_placedIn, (scope, instance.Place)), instance, 1);
        }

        Count(instance, held, 1);

        foreach (var update in instance.OwedIterationBy)
        {
            Keep(At(_owedBy, update), instance, 1);
        }

        _changed.Put(instance);
        instance.Kept = this;
        Turned?.Invoke(instance);
    }

    /// <summary>
    /// Lets go of <paramref name="gone"/>, instances the run took back: in one pass over what is kept. The record of one
    /// <paramref name="keptAs"/> gives one of stays until the step drawn in its place is said (<see cref="FlowStepsSaid.TakeBack"/>).
    /// </summary>
    /// <param name="gone">The instances.</param>
    /// <param name="keptAs">The record of one of them that stays until the step drawn in its place is said, as it stands; null for one that goes.</param>
    public void Forget(IReadOnlySet<FlowInstance> gone, Func<FlowInstance, FlowSnapshotStep?> keptAs)
    {
        ArgumentNullException.ThrowIfNull(gone);

        foreach (var instance in gone)
        {
            // Every instance the run takes back is one it took as it made it: one it never kept is a defect, said here.
            var held = _held[instance];
            Count(instance, held, -1);

            foreach (var update in instance.OwedIterationBy)
            {
                Keep(At(_owedBy, update), instance, -1);
            }

            Keep(instance.Step.IsGroup ? At(_groupsAt, instance.Place) : null, instance, -1);

            if (instance.DeclaredScope is { } scope)
            {
                Keep(At(_visitsOf, instance.Place), instance, -1);
                Keep(At(_visitsInItem, (instance.Place, held.Item)), instance, -1);
                Keep(At(_visitsIn, (scope, instance.HeldAs)), instance, -1);
                Keep(At(_placedIn, (scope, instance.Place)), instance, -1);
            }

            _checks.TakeOut(instance);
            _changed.TakeOut(instance);
            _ = _held.Remove(instance);
            instance.Kept = null;
        }

        _ = _leaving.RemoveAll(gone.Contains);
        _ = _closing.RemoveAll(gone.Contains);
        _said.TakeBack(gone, keptAs);
    }

    /// <summary>Told by <paramref name="instance"/>, one it keeps, as anything its record says of it changes: counted as it stands now, and said again at the next change.</summary>
    /// <param name="instance">The instance.</param>
    public void Told(FlowInstance instance)
    {
        _changed.Put(instance);
        Reckoned(instance);
    }

    /// <summary>Whether <paramref name="instance"/> told a change of its record since it was last said (<see cref="Say"/>): one look, however many it keeps.</summary>
    /// <param name="instance">The instance.</param>
    public bool Changed(FlowInstance instance) => _changed.Holds(instance);

    /// <summary>Told by <paramref name="instance"/>, one it keeps, as what no record says of it changes: counted as it stands now.</summary>
    /// <param name="instance">The instance.</param>
    public void Reckoned(FlowInstance instance)
    {
        var issue = _held[instance].Standing.Issue;
        Recount(instance);

        // A visit of the recovery, at work or done, is kept by the issue of what raised it too, so one whose issue changed
        // counts those it raised again.
        if (_held[instance].Standing.Issue != issue)
        {
            foreach (var visit in RaisedBy(instance).Where(static raised => raised.IsRecoveryVisit).ToList())
            {
                Recount(visit);
            }
        }

        Turned?.Invoke(instance);
    }

    /// <summary>Counts <paramref name="instance"/>, one it keeps, as it stands now, where that is not how it was counted.</summary>
    private void Recount(FlowInstance instance)
    {
        var held = _held[instance];
        var now = Standing.Of(instance, _ids);

        if (now != held.Standing)
        {
            Count(instance, held, -1);
            held.Standing = now;
            Count(instance, held, 1);
        }
    }

    /// <summary>
    /// Says the run's steps as they stand: each that changed since they were last said, made by <paramref name="made"/> in the
    /// order the run made them, every other as it was said - and what that says of the run (<see cref="FlowStepsSaid.Say"/>).
    /// </summary>
    /// <param name="made">One instance as it stands, as the records read it.</param>
    public FlowStepsSaid.Change Say(Func<FlowInstance, FlowSnapshotStep> made)
    {
        // What making a step settles of it - a wait closed into its measure - is said with it.
        FlowInstance[] changed = [.. _changed];
        var said = _said.Say(changed, made);

        foreach (var instance in changed)
        {
            _changed.TakeOut(instance);
        }

        return said;
    }

    /// <summary>How <paramref name="instance"/> was last said to the run's records; null where it was not yet.</summary>
    /// <param name="instance">The instance.</param>
    public FlowSnapshotStep? SaidOf(FlowInstance instance) => _said.Of(instance);

    /// <summary>Where the run made <paramref name="instance"/>, one it holds, among all it made: the earlier the lower. One look, however many it made.</summary>
    /// <param name="instance">The instance.</param>
    public int MadeAt(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        Work.Step();
        return instance.MadeAt;
    }

    /// <summary>The first instance the run made that names <paramref name="agent"/> as the agent it makes; null where none does.</summary>
    /// <param name="agent">The agent's name.</param>
    public FlowInstance? MakerOf(string agent)
        => Of(_makers, agent).Oldest;

    /// <summary>
    /// How many visits of the handler at <paramref name="place"/> an ending raised in <paramref name="loop"/>, the scope its
    /// bound counts them in (<see cref="FlowInstance.BoundIn"/>): what that bound counts, read without a walk of them.
    /// </summary>
    /// <param name="loop">The scope the handler's loop goes round in.</param>
    /// <param name="place">The handler's place.</param>
    public int RaisedIn(Scope loop, FlowScope.Placed place) => _raisedIn.GetValueOrDefault((loop, place));

    /// <summary>
    /// How many take-ins raised for <paramref name="sentBack"/> (<see cref="WorkflowStep.RaisedBySendBack"/>) have not ended
    /// (<see cref="FlowCoordinator.Ended"/>): what the redirect that sends it back waits for, counted as each is raised and
    /// as each ends, so a pass that asks costs one look, never a walk of everything the step raised.
    /// </summary>
    /// <param name="sentBack">The step a visit of the recovery sends back.</param>
    public int TakingIn(FlowInstance sentBack) => _takingIn.GetValueOrDefault(sentBack);

    /// <summary>Whether an instance of the check <paramref name="check"/> has ended: done, failed, skipped or never reached.</summary>
    /// <param name="check">The declared check.</param>
    public bool Ended(FlowScope.Placed check) => _ended.GetValueOrDefault(check) > 0;

    /// <summary>Counts <paramref name="instance"/> as <paramref name="held"/> says it stands, or takes that count back.</summary>
    private void Count(FlowInstance instance, Held held, int by)
    {
        var stands = held.Standing;

        if (!instance.IsAlways)
        {
            Paused += stands.State == FlowInstanceState.Paused ? by : 0;
            EndedRun += stands.Failure == FlowFailure.EndedRun ? by : 0;
            PassedOver += stands.Failure == FlowFailure.PassedOver ? by : 0;
        }

        _endedTheRun += stands.Failure == FlowFailure.EndedRun ? by : 0;
        _unended += stands.Unended ? by : 0;

        if (FlowInstance.HasEnded(stands.State) && FlowChecks.IsCheck(instance.Step))
        {
            _ended[instance.Place] = _ended.GetValueOrDefault(instance.Place) + by;
        }

        if (stands.Bound is { } bound)
        {
            _raisedIn[bound] = _raisedIn.GetValueOrDefault(bound) + by;
        }

        if (stands.TakesInFor is { } sentBack)
        {
            var taking = _takingIn.GetValueOrDefault(sentBack) + by;

            if (taking == 0)
            {
                _ = _takingIn.Remove(sentBack);
            }
            else
            {
                _takingIn[sentBack] = taking;
            }
        }

        Keep(stands.ForGood ? _endedForGood : null, instance, by);
        Keep(stands.Assumes ? _assuming : null, instance, by);
        Keep(stands.Runs ? _running : null, instance, by);
        Keep(stands.Asks ? _asking : null, instance, by);
        CountOwed(instance, held, by);
        Keep(stands.Unnamed ? _unnamed : null, instance, by);
        Keep(stands.State is FlowInstanceState.Running && instance.Step.IsGroup ? _open : null, instance, by);
        Keep(stands.State is FlowInstanceState.NotStarted ? _notStarted : null, instance, by);
        Keep(stands.State is FlowInstanceState.Stopped ? _stopped : null, instance, by);
        Keep(stands.PassesBy ? _passingBy : null, instance, by);
        Keep(stands.RecoveredDone ? _recoveredDone : null, instance, by);
        Keep(stands.State is FlowInstanceState.NotStarted && instance.IsAlways ? _alwaysWaiting : null, instance, by);
        Keep(stands.Undrawn ? _undrawn : null, instance, by);
        Keep(stands.LeftAtRest ? _leftAtRest : null, instance, by);
        Keep(stands.AdmissionOwed ? _admissionOwed : null, instance, by);
        Keep(stands.OwesIssues ? _owingIssues : null, instance, by);
        Keep(stands.Questioned ? _questioned : null, instance, by);
        Keep(stands.Lingers ? _lingering : null, instance, by);
        Keep(stands.Handled ? _handled : null, instance, by);
        Keep(stands.Triages ? _triages : null, instance, by);
        Keep(instance.DeclaredScope is not null && !stands.PastGoingOn ? At(_goingOn, instance.Place) : null, instance, by);
        Keep(stands.Made is { } agent ? At(_makers, agent) : null, instance, by);
        Keep(stands.Made is { } own && instance.Step.Type == "reason" && !_deletedAgents.Contains(own) ? At(_ownAgents, instance.Place) : null, instance, by);
        Keep(stands.Made is { } owned && instance.Step.Type == "reason" ? At(_ownVisits, owned) : null, instance, by);
        Keep(stands.Made is { } worked && instance.Step.Type == "reason" && !stands.PastGoingOn ? At(_ownVisitsGoingOn, worked) : null, instance, by);

        Keep(stands.RaisedBy is { } source ? At(_raisedBy, source) : null, instance, by);
        Keep(stands.Fixes && stands.RaisedBy is { } fixingFor ? At(_fixingFor, fixingFor) : null, instance, by);
        Keep(stands.RaisedBy is { } raisedFor ? At(_raisedFor, (raisedFor, stands.RaisedByAttempt)) : null, instance, by);
        Keep((instance.Step.On is not null || instance.Place.IsRecovery) && stands.RaisedBy is { } answered ? At(_answeringFor, (answered, stands.RaisedByAttempt)) : null, instance, by);
        Keep(stands.Stops && stands.RaisedBy is { } stopped ? At(_stopping, stopped) : null, instance, by);
        Keep(stands.NamedId is { } namedId ? At(_namers, namedId) : null, instance, by);
        Keep(stands.RaisedByUpdate is { } update ? At(_raisedByUpdate, update) : null, instance, by);
        Keep(stands.LeftBy is { } handler ? At(_leftBy, handler) : null, instance, by);
        Keep(stands.AnsweredFor is { } folded ? At(_answeredFor, folded) : null, instance, by);
        Keep(stands.Issue is { } issue ? At(_ofIssue, issue) : null, instance, by);
        Keep(stands.Issue is { } reported ? At(_ofReport, (reported.Title, reported.Where, instance.Step.Name, stands.RaisedBy)) : null, instance, by);
        Keep(stands.HoldsIssue && stands.Issue is { } holding ? At(_holdingIssue, holding) : null, instance, by);
        Keep(stands.FixesIssue is { } fixes ? At(_fixingIssue, fixes) : null, instance, by);
        Keep(stands.FixedIssue is { } mended ? At(_fixedIssueMade, mended) : null, instance, by);

        if (stands is { FixedIssue: { } put, RaisedEndedIn: var endedIn })
        {
            Place(At(_fixedIssue, put), endedIn, instance, by);
        }

        Keep(stands.HoldsIssue && stands.Issue is { } heldIssue && stands.RaisedBy is { } raiser ? At(_holdingIssueOf, (heldIssue.Title, heldIssue.Where, raiser)) : null, instance, by);
        Keep(stands.Failure is { } failure ? At(_failed, failure) : null, instance, by);

        if (stands.EndedAt is { } endedAt)
        {
            // Spelt once for the instance, as it is first put; every later put of it and every session's end reads that.
            var spelling = by > 0 ? held.Spelling ??= instance.Spelling : string.Empty;
            Rank(stands.Failure is { } ended ? At(_failedByEnd, ended) : null, endedAt, instance, spelling, by);
            Rank(stands.Handled ? _handledByEnd : null, endedAt, instance, spelling, by);
        }

        CountLanded(instance, stands, by);
        Place(_started, stands.StartedAt, instance, by);
        Place(_pushed, stands.PushedAt, instance, by);

        if (stands.DoneAt is not null)
        {
            Keep(At(_doneMade, instance.Step), instance, by);

            // Under the scope it stands in and each scope around it a look down the declared groups finds it from - each reader
            // of what ended done within a scope asks one.
            foreach (var around in ScopesFinding(instance))
            {
                Place(At(_doneWithin, (around, instance.Place)), stands.DoneAt, instance, by);
            }
        }
    }

    /// <summary>
    /// The scopes <paramref name="instance"/> is kept under as it ends done (<see cref="DoneWithin"/>): the one it stands in,
    /// then each around it from which a look down the groups declared between that scope's place and its own place comes
    /// to it, as <c>FlowCoordinator.VisitsWithin</c> looks - the scope that declares the group whose block, item or iteration
    /// the scope below is, where that group is declared at the place around the one the look comes down to next, and the
    /// look from that scope begins at the group: declared at the place of that scope's own group, or at the top of the
    /// definition where that scope's group is declared around none of them. A recovery's visit stands in the scope its
    /// source failed in, whose own group is declared around no place of the recovery: a look from a scope around that one
    /// never comes down to it, and none keeps it. Costs the scopes it climbs, and the places around it once at most.
    /// </summary>
    /// <param name="instance">A visit that ended done.</param>
    private static IEnumerable<Scope> ScopesFinding(FlowInstance instance)
    {
        if (instance.DeclaredScope is not { } around)
        {
            yield break;
        }

        yield return around;

        var at = instance.Place;

        while ((around.OwnGroupInstance ?? around.LoopOf) is { DeclaredScope: { } outer } owner
            && ReferenceEquals(at.Parent, owner.Place)
            && (ReferenceEquals(owner.Place.Parent, outer.Place) || owner.Place.Parent is null && !Around(outer.Place, instance.Place)))
        {
            yield return outer;
            (around, at) = (outer, owner.Place);
        }
    }

    /// <summary>Whether <paramref name="group"/> is <paramref name="place"/> or a group declared around it.</summary>
    private static bool Around(FlowScope.Placed? group, FlowScope.Placed place)
    {
        for (FlowScope.Placed? at = place; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, group))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Counts what <paramref name="instance"/> gives the endings that owe a raise (<see cref="Owing"/>), or takes it back: as an
    /// ending that may owe one, where each of its handlers stands, read anew from its record and from the visits raised for the
    /// ending of the attempt it stands in (<see cref="Owe"/>); as a visit raised for an ending, itself where it answers that
    /// ending (<see cref="FlowCoordinator.RaisedForTheEnding"/>). What is taken back is what was counted, wherever the ending
    /// stood since.
    /// </summary>
    private void CountOwed(FlowInstance instance, Held held, int by)
    {
        if (by < 0)
        {
            held.Owes?.Gone();
            held.Owes = null;
            held.CountedIn?.Raised(instance.Step.Name, -1);
            held.CountedIn = null;
            return;
        }

        if (held.Standing.Owes is not null)
        {
            held.Owes = Owe(instance);
        }

        if (held.Standing.RaisedBy is { } source && _held.TryGetValue(source, out var raiser) && raiser.Owes is { } owed && Answers(instance, source))
        {
            owed.Raised(instance.Step.Name, 1);
            held.CountedIn = owed;
        }
    }

    /// <summary>
    /// Where each handler of <paramref name="source"/>'s ending stands, read from its record and from the visits raised for the
    /// ending of the attempt it stands in: each of those visits counted in it from now on where it answers that ending, and in
    /// nothing where it does not. Costs the ending's handlers and what that attempt raised.
    /// </summary>
    /// <param name="source">An ending that may owe a raise, in a scope.</param>
    private Owed Owe(FlowInstance source)
    {
        var owed = new Owed(source, _owing);

        foreach (var handler in Work.Each(source.Handlers))
        {
            if (FlowInstance.IsUnsettled(handler))
            {
                owed.Unsettled(handler.Handler);
            }
        }

        foreach (var visit in Work.Each(RaisedFor(source, source.Attempt)))
        {
            var held = _held[visit];
            held.CountedIn = Answers(visit, source) ? owed : null;
            held.CountedIn?.Raised(visit.Step.Name, 1);
        }

        return owed;
    }

    /// <summary>Whether <paramref name="visit"/> answers the ending of the attempt <paramref name="source"/> stands in (<see cref="FlowCoordinator.RaisedForTheEnding"/>).</summary>
    private static bool Answers(FlowInstance visit, FlowInstance source)
        => source.DeclaredScope is { } scope && FlowCoordinator.RaisedForTheEnding(visit, scope, source.Attempt, source);

    /// <summary>What is kept in <paramref name="among"/> under <paramref name="key"/>; none where nothing is.</summary>
    private static FlowMadeOrder Of<TKey>(Dictionary<TKey, FlowMadeOrder.Stored> among, TKey key)
        where TKey : notnull
        => among.TryGetValue(key, out var held) ? held : FlowMadeOrder.None;

    /// <summary>What is kept in <paramref name="among"/> under <paramref name="key"/>, to be put into or taken out of.</summary>
    private static THeld At<TKey, THeld>(Dictionary<TKey, THeld> among, TKey key)
        where TKey : notnull
        where THeld : new()
    {
        if (!among.TryGetValue(key, out var held))
        {
            among[key] = held = new THeld();
        }

        return held;
    }

    /// <summary>What work a visit of the recovery, or an item of a <c>forEach</c>, landed: its folds and its commits that ended done.</summary>
    private sealed class LandedWork
    {
        /// <summary>Its folds that ended done, whose work the main tree holds.</summary>
        public readonly FlowMadeOrder.Stored Folds = new();

        /// <summary>Its commit steps that ended done having committed.</summary>
        public readonly FlowMadeOrder.Stored Commits = new();

        /// <summary>How many of a visit's items have not ended done and folded nothing yet.</summary>
        public int Unfolded;

        /// <summary>Whether the item it is of has not ended done; false for a visit's.</summary>
        public bool AtWork;

        /// <summary>What it says of itself (<see cref="LandedIn"/>), kept until a fold or a commit of it turns, so each issue of one fix reads it in a look.</summary>
        public string? Said;
    }

    /// <summary>What each visit of the recovery and each item of a <c>forEach</c> landed, by its scope.</summary>
    private readonly Dictionary<Scope, LandedWork> _landed = [];

    /// <summary>
    /// Where the work done in <paramref name="scope"/> - a visit of the recovery, or an item of a <c>forEach</c> - is and
    /// whose it is, as an issue it fixes says it: <c>in 1a2b3c4 by agent a21</c>, or <c>in the main tree by agent a21</c>
    /// while nothing committed it. Null where nothing of it landed, or an item of a visit has folded nothing yet: its fix
    /// is not whole. A look, but for the first since a fold or a commit of it.
    /// </summary>
    /// <param name="scope">The scope.</param>
    /// <param name="whole">Whether the visit ended done, so that no item of it is waited for.</param>
    /// <param name="committed">Whether it lands with a commit, as an item that settles an issue does, rather than with a fold.</param>
    public string? LandedIn(Scope scope, bool whole = false, bool committed = false)
    {
        Work.Step();

        if (!_landed.TryGetValue(scope, out var landed)
            || (committed ? landed.Commits : landed.Folds).Count == 0
            || (landed.Unfolded > 0 && !whole))
        {
            return null;
        }

        return landed.Said ??= Made(landed);

        static string Made(LandedWork landed)
        {
            List<string> commits = [.. landed.Commits.Select(FlowCoordinator.CommitMadeBy).OfType<string>().Select(AgentCommit.Short).Distinct(StringComparer.Ordinal)];
            List<string> agents = [.. landed.Folds.Select(fold => fold.WorksIn).OfType<string>().Distinct(StringComparer.Ordinal)];

            return $"in {(commits.Count == 0 ? "the main tree" : string.Join(", ", commits))}"
                + (agents.Count == 0 ? string.Empty : $" by agent{(agents.Count == 1 ? string.Empty : "s")} {string.Join(", ", agents)}");
        }
    }

    /// <summary>
    /// Counts what <paramref name="instance"/> landed - a fold, or a commit - in the visit of the recovery and the item around
    /// it, or an item at work itself; and, with it, whether that item keeps the fix of the visit it is in from being whole.
    /// </summary>
    private void CountLanded(FlowInstance instance, Standing stands, int by)
    {
        if (!stands.Folded && stands.Committed is null && stands.ItemAtWork is null)
        {
            return;
        }

        var item = stands.ItemAtWork ?? instance.DeclaredScope?.OutermostItem;
        var visit = (stands.ItemAtWork ?? instance.DeclaredScope)?.RecoveryAround;
        var ofItem = item is null ? null : At(_landed, item);
        var ofVisit = visit is null ? null : At(_landed, visit);
        var before = Unfolded(ofItem);

        if (stands.ItemAtWork is not null)
        {
            ofItem!.AtWork = by > 0;
        }

        foreach (var landed in new[] { ofItem, ofVisit }.OfType<LandedWork>())
        {
            Keep(stands.Folded ? landed.Folds : null, instance, by);
            Keep(stands.Committed is null ? null : landed.Commits, instance, by);
            landed.Said = null;
        }

        if (ofVisit is not null)
        {
            ofVisit.Unfolded += Unfolded(ofItem) - before;
        }

        static int Unfolded(LandedWork? item) => item is { AtWork: true, Folds.Count: 0 } ? 1 : 0;
    }

    /// <summary>Puts <paramref name="instance"/> into <paramref name="among"/>, or takes it out; nothing where it is kept in none.</summary>
    private static void Keep(FlowMadeOrder.Stored? among, FlowInstance instance, int by)
    {
        if (by > 0)
        {
            among?.Put(instance);
        }
        else
        {
            among?.TakeOut(instance);
        }
    }

    /// <summary>Puts <paramref name="instance"/> into <paramref name="among"/> under when it ended, with its spelling, or takes it out; nothing where it is kept in none.</summary>
    private static void Rank(FlowEndedOrder? among, DateTimeOffset at, FlowInstance instance, string spelling, int by)
    {
        if (by > 0)
        {
            among?.Put(at, instance, spelling);
        }
        else
        {
            among?.TakeOut(at, instance);
        }
    }

    /// <summary>Puts <paramref name="instance"/> into <paramref name="among"/> under <paramref name="key"/>, or takes it out; nothing where it has no key.</summary>
    private static void Place<TKey>(FlowKeyedOrder<TKey> among, TKey? key, FlowInstance instance, int by)
        where TKey : struct, IComparable<TKey>
    {
        if (key is not { } under)
        {
            return;
        }

        if (by > 0)
        {
            among.Put(under, instance);
        }
        else
        {
            among.TakeOut(under, instance);
        }
    }

    /// <summary>One instance the run holds.</summary>
    /// <param name="standing">How it stands as it is taken.</param>
    private sealed class Held(Standing standing)
    {
        /// <summary>How it stood as it was last counted.</summary>
        public Standing Standing { get; set; } = standing;

        /// <summary>The id of the nearest item of a <c>forEach</c> a visit stands in, read once as it is taken (<see cref="FlowInstanceTree.ItemOrNone"/>); null for one that stands in none, and for an instance that is no visit.</summary>
        public string? Item { get; init; }

        /// <summary>Where each handler of its ending stands, for an ending that may owe a raise in a scope; null for every other.</summary>
        public Owed? Owes { get; set; }

        /// <summary>Its whole spelling, made the first time it is kept in the order its failure ended in (<see cref="FlowEndedOrder"/>); null till then.</summary>
        public string? Spelling { get; set; }

        /// <summary>The ending's count it is counted in as a visit raised for it; null where it is counted in none.</summary>
        public Owed? CountedIn { get; set; }
    }

    /// <summary>
    /// Where the handlers of one ending that may owe a raise stand (<see cref="FlowInstance.RaisesOwed"/>): how many entries of
    /// its record hold each handler owed or raised, how many visits raised for the ending answer it for each, and how many
    /// handlers it holds so with none - the raises it owes. It stands in <see cref="Owing"/> while that is any, until it is
    /// gone: read anew as its ending changes, whose count from then on is a new one.
    /// </summary>
    /// <param name="source">The ending.</param>
    /// <param name="owing">The endings that owe a raise.</param>
    private sealed class Owed(FlowInstance source, FlowMadeOrder.Stored owing)
    {
        private readonly Dictionary<string, int> _unsettled = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _raised = new(StringComparer.Ordinal);
        private int _missing;
        private bool _gone;

        /// <summary>Counts an entry of the ending's record that holds <paramref name="handler"/> owed or raised.</summary>
        /// <param name="handler">The handler's name.</param>
        public void Unsettled(string handler)
        {
            if (Add(_unsettled, handler, 1) == 1 && _raised.GetValueOrDefault(handler) == 0)
            {
                Missing(1);
            }
        }

        /// <summary>Counts a visit of <paramref name="handler"/> raised for the ending and answering it, or takes it back.</summary>
        /// <param name="handler">The handler's name.</param>
        /// <param name="by">1 to count it, -1 to take it back.</param>
        public void Raised(string handler, int by)
        {
            var now = Add(_raised, handler, by);

            if (_unsettled.ContainsKey(handler) && now == (by > 0 ? 1 : 0))
            {
                Missing(-by);
            }
        }

        /// <summary>Lets the count go: the ending changed, and is counted anew, or no longer may owe a raise.</summary>
        public void Gone()
        {
            if (_missing > 0)
            {
                owing.TakeOut(source);
            }

            _gone = true;
        }

        /// <summary>Counts a raise owed more, or fewer; the ending stands among those that owe one while any is.</summary>
        private void Missing(int by)
        {
            if (_gone)
            {
                return;
            }

            var was = _missing;
            _missing += by;

            if (was == 0 && _missing > 0)
            {
                owing.Put(source);
            }
            else if (was > 0 && _missing == 0)
            {
                owing.TakeOut(source);
            }
        }

        /// <summary>Adds <paramref name="by"/> to the count under <paramref name="key"/>, which goes once it is none; answers it.</summary>
        private static int Add(Dictionary<string, int> counts, string key, int by)
        {
            Work.Step();
            var now = counts.GetValueOrDefault(key) + by;

            if (now == 0)
            {
                _ = counts.Remove(key);
            }
            else
            {
                counts[key] = now;
            }

            return now;
        }
    }

    /// <summary>What of an instance is counted, as it stood as it was last looked at: what is taken back as it stands otherwise.</summary>
    /// <param name="State">How it stands.</param>
    /// <param name="Failure">Where its failure left the run; null where none did.</param>
    /// <param name="ForGood">Whether that failure ended the run for good (<see cref="FlowInstance.EndsTheRunForGood"/>).</param>
    /// <param name="Made">The agent it makes; null where it names none.</param>
    /// <param name="PastGoingOn">Whether it ended past going on (<see cref="FlowCoordinator.PastGoingOn"/>).</param>
    /// <param name="Assumes">Whether it assumed anything.</param>
    /// <param name="Runs">Whether it is a step that runs.</param>
    /// <param name="Asks">Whether it is paused on a question it asked.</param>
    /// <param name="Unended">Whether it is itself unended of the run (<see cref="FlowInstance.IsUnended"/>).</param>
    /// <param name="Owes">
    /// For an ending that may owe a raise in a scope (<see cref="FlowInstance.MayOweARaise"/>), what whether it owes one is read of beside the visits raised for it
    /// (<see cref="Owing"/>): its record's handlers, its attempt, where it ended in the run's own order and its scope; null for
    /// every other.
    /// </param>
    /// <param name="Unnamed">Whether it began, has not ended, and names an agent it was given none of.</param>
    /// <param name="Undrawn">Whether it is a step not started that no pass drew.</param>
    /// <param name="LeftAtRest">Whether the end of a run left it NotRun, or a failed dependency left it so and it is no handler's (<see cref="LeftAtRest"/>).</param>
    /// <param name="AdmissionOwed">Whether its record says its admission is owed.</param>
    /// <param name="OwesIssues">Whether it owes the triage of issues it reported.</param>
    /// <param name="Questioned">Whether it has a question of its own.</param>
    /// <param name="Lingers">Whether a runner outlived an attempt of it.</param>
    /// <param name="Handled">Whether it failed and something took its failure.</param>
    /// <param name="Triages">Whether it is a triage.</param>
    /// <param name="Stops">Whether it is a triage of an issue that stops the step that reported it.</param>
    /// <param name="Fixes">Whether it is a visit of a recovery at work.</param>
    /// <param name="FixesIssue">The issue the triage that raised it holds, for a visit of a recovery at work; null for every other.</param>
    /// <param name="FixedIssue">The issue the triage that raised it holds, for a visit of a recovery that ended done; null for every other.</param>
    /// <param name="RaisedBy">The instance that raised it; null where none did.</param>
    /// <param name="RaisedByAttempt">The attempt of that instance whose ending raised it (<see cref="FlowInstance.RaisedByAttempt"/>).</param>
    /// <param name="RaisedEndedIn">For an instance an ending raised, where it ended in the run's own order, which whether it answers that ending reads; null for every other.</param>
    /// <param name="Bound">
    /// For a handler's visit an ending raised - its source known, or named by its record - the scope its bound counts it in
    /// and its place (<see cref="FlowInstance.BoundIn"/>); null for every other, and for one that went on in a later visit, which is counted for both.
    /// </param>
    /// <param name="TakesInFor">
    /// For a take-in (<see cref="WorkflowStep.RaisedBySendBack"/>) that has not ended (<see cref="FlowCoordinator.Ended"/>):
    /// the step it was raised for, whose redirect waits on it; null for every other.
    /// </param>
    /// <param name="RaisedByUpdate">The plan update that raised it; null where none did.</param>
    /// <param name="LeftBy">The id of the one whose redirect left it; null where none did.</param>
    /// <param name="AnsweredFor">The work item whose folded work the engine answered it for, by its scope and its name there; null where it did for none.</param>
    /// <param name="Issue">The issue it holds, by its title at its place; null where it holds none.</param>
    /// <param name="HoldsIssue">Whether it holds its issue and may hold a repeat of it (<see cref="FlowInstance.MayHoldIssue"/>).</param>
    /// <param name="StartedAt">When it began, for a step; null for a group and for one that never did.</param>
    /// <param name="DoneAt">When it ended done; null where it did not.</param>
    /// <param name="PushedAt">When it ended done, for a push that says the commit it pushed; null for every other.</param>
    /// <param name="Named">Where it ended in the run's own order, for a triage that named another's issue; null for every other.</param>
    /// <param name="NamedId">The id of the instance that triage's answer names (<see cref="FlowCoordinator.NamedIdOf"/>), as it read when it was counted; null for every other, and where it names none of the run's.</param>
    /// <param name="PassesBy">Whether it stands as an ending whose record says a handler of it passed by (<see cref="PassingBy"/>).</param>
    /// <param name="RecoveredDone">Whether it is a visit of the recovery raised for a failure that ended done (<see cref="RecoveredDone"/>).</param>
    /// <param name="EndedAt">
    /// For one whose failure stands or something took it, when it ended - the latest of all where it has not - which the
    /// orders of when failures ended keep it under (<see cref="FailedByEnd"/>, <see cref="HandledByEnd"/>); null for every other.
    /// </param>
    /// <param name="Folded">Whether it is a fold that ended done.</param>
    /// <param name="Committed">The commit it made, for a commit step that ended done having committed; null for every other.</param>
    /// <param name="WorksIn">The agent whose work it folded, for a fold that ended done; null for every other.</param>
    /// <param name="ItemAtWork">The item's scope, for one item of a <c>forEach</c>, in no other's, that has not ended done; null for every other.</param>
    private readonly record struct Standing(
        FlowInstanceState State,
        FlowFailure? Failure,
        bool ForGood,
        string? Made,
        bool PastGoingOn,
        bool Assumes,
        bool Runs,
        bool Asks,
        bool Unended,
        OwedOn? Owes,
        bool Unnamed,
        bool Undrawn,
        bool LeftAtRest,
        bool AdmissionOwed,
        bool OwesIssues,
        bool Questioned,
        bool Lingers,
        bool Handled,
        bool Triages,
        bool Stops,
        bool Fixes,
        (string Title, string Where)? FixesIssue,
        (string Title, string Where)? FixedIssue,
        FlowInstance? RaisedBy,
        int RaisedByAttempt,
        long? RaisedEndedIn,
        (Scope Loop, FlowScope.Placed Place)? Bound,
        FlowInstance? TakesInFor,
        string? RaisedByUpdate,
        string? LeftBy,
        (Scope Scope, string Name, string Item)? AnsweredFor,
        (string Title, string Where)? Issue,
        bool HoldsIssue,
        DateTimeOffset? StartedAt,
        DateTimeOffset? DoneAt,
        DateTimeOffset? PushedAt,
        long? Named,
        string? NamedId,
        bool PassesBy,
        bool RecoveredDone,
        DateTimeOffset? EndedAt,
        bool Folded,
        string? Committed,
        string? WorksIn,
        Scope? ItemAtWork)
    {
        /// <summary><paramref name="instance"/> as it stands now.</summary>
        /// <param name="instance">The instance.</param>
        /// <param name="ids">The run's instances, which read the id a triage's answer names.</param>
        public static Standing Of(FlowInstance instance, FlowInstanceTree ids)
        {
            var done = instance.State is FlowInstanceState.Done;
            var triages = FlowCoordinator.IsTriage(instance);
            var fixes = instance.IsRecoveryVisit && FlowInstance.IsAtWork(instance.State, instance.EndedFor, instance.WaitingQuestion);
            var names = done && triages && FlowCoordinator.CourseOf(instance) is FlowCoordinator.JoinCourse or "duplicate";
            var handled = instance.State is FlowInstanceState.Failed && instance.HandledBy is not null;

            return new(
                instance.State,
                instance.Failure,
                instance.EndedTheRunForGood,
                instance.Made,
                FlowCoordinator.PastGoingOn(instance),
                instance.Assumptions.Count > 0,
                instance.State is FlowInstanceState.Running && !instance.Step.IsGroup,
                instance.State is FlowInstanceState.Paused && instance.WaitingQuestion is not null,
                FlowInstance.IsUnended(instance.State, instance.EndedFor, instance.Failure),
                FlowInstance.MayOweARaise(instance.State, instance.Handlers) && instance.DeclaredScope is { } declared
                    ? new OwedOn(instance.Handlers, instance.Attempt, instance.EndedIn, declared)
                    : null,
                instance.WorksIn is null
                    && instance.State is not FlowInstanceState.NotStarted
                    && !FlowInstance.HasEnded(instance.State)
                    && (instance.Step.AgentStep is not null || instance.Step.Resume is not null),
                instance is { State: FlowInstanceState.NotStarted, Step.IsGroup: false, DrawnIn: 0 },
                instance is { State: FlowInstanceState.NotRun, NotRunCause: FlowNotRunCause.RunEnded }
                    or { State: FlowInstanceState.NotRun, NotRunCause: FlowNotRunCause.DependencyFailed, Step.On: null },
                instance.AdmissionOwed,
                instance.IssuesOwed.Count > 0,
                instance.WaitingQuestion is not null,
                instance.Lingering.Count > 0,
                handled,
                triages,
                triages && instance.Issue is { Blocks: true } && !FlowCoordinator.WasDecidedByAPerson(instance) && !FlowCoordinator.WaitIsCut(instance) && !instance.ItsWaitIsLetGo,
                fixes,
                fixes ? instance.RaisedBy?.Issue?.Key() : null,
                done && instance.IsRecoveryVisit && instance.RaisedBy is { } source && !FlowCoordinator.IsHandedBack(source) ? source.Issue?.Key() : null,
                instance.RaisedBy,
                instance.RaisedByAttempt,
                instance.RaisedBy is null ? null : instance.EndedIn,
                instance.BoundIn is { } loop && !instance.WentOnAnew && instance.AnsweredFor is null && (instance.RaisedBy is not null || instance.RaisedByRecord is not null) ? (loop, instance.Place) : null,
                instance.Step.RaisedBySendBack && !FlowCoordinator.Ended(instance) ? instance.RaisedBy : null,
                instance.RaisedByUpdate,
                instance.LeftBy,
                instance is { AnsweredFor: { } mender and not FlowStepRecord.ForOlderFailures, DeclaredScope: { } within } ? (within, instance.HeldAs, mender) : null,
                instance.Issue?.Key(),
                instance.Issue is not null && instance.MayHoldIssue,
                instance.Step.IsGroup ? null : instance.StartedAt,
                done ? instance.FinishedAt : null,
                done && instance.Step.Type == "push" && FlowCoordinator.PushedBy(instance) is not null ? instance.FinishedAt ?? DateTimeOffset.MinValue : null,
                names ? instance.EndedIn : null,
                names && FlowCoordinator.NamedIdOf(instance) is { } named ? ids.Find(named) : null,
                FlowInstance.StandsAsAnEnding(instance.State) && instance.Handlers.Any(held => held.State == "passed"),
                done && instance.IsRecoveryVisit,
                instance.Failure is not null || handled ? instance.FinishedAt ?? DateTimeOffset.MaxValue : null,
                done && instance.Step.Type == "fold",
                done ? FlowCoordinator.CommitMadeBy(instance) : null,
                done && instance.Step.Type == "fold" ? instance.WorksIn : null,
                !done && instance.ScopeOf is { } item && ReferenceEquals(item.OutermostItem, item) ? item : null);
        }
    }

    /// <summary>What whether an ending that may owe a raise owes one is read of, beside the visits raised for it (<see cref="Standing.Owes"/>).</summary>
    /// <param name="Handlers">Where each handler of its ending stands, as its record names it: the list itself, a new one at each change.</param>
    /// <param name="Attempt">The attempt it stands in.</param>
    /// <param name="EndedIn">Where it ended in the run's own order.</param>
    /// <param name="Scope">The scope it is declared in.</param>
    private readonly record struct OwedOn(IReadOnlyList<FlowHandlerState> Handlers, int Attempt, long EndedIn, Scope Scope);
}
