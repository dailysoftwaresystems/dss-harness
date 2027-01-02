namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Admission's walk over the queues of the steps ready to start (<see cref="FlowQueues{T}"/>): it looks at the first step of
/// each queue, and of each tree at the steps it lets start next, never at the steps behind them that would only meet what the
/// one before them met - so a walk costs the queues, what it starts and what that touches, never every step that waits.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The steps ready to start that nothing holds but room and whose claims stand while they wait, by queue; made as first asked.</summary>
    private FlowQueues<FlowInstance>? _queued;

    /// <summary>The steps ready to start the walk asks one by one: what holds them is asked of each walk.</summary>
    private readonly HashSet<FlowInstance> _oneByOne = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What a step of targets ready to start is filed under for each agent its target is read of (<see cref="TargetOf"/>): it
    /// is asked again, and filed in its queue with the claim it makes then, as that agent opens or closes
    /// (<see cref="AgentOpenTurned"/>) - the index from each agent to the steps whose target it is read of.
    /// </summary>
    /// <param name="Agent">The agent's name.</param>
    private readonly record struct TargetOpen(string Agent);

    /// <summary>
    /// What a step of <c>others</c> whose targets are not resolved yet, and that has none open, is filed under
    /// (<see cref="TargetsOf"/>): the agent that opens next is its target, so it is asked again as any agent opens
    /// (<see cref="AgentOpenTurned"/>). One that has a target is filed under that agent (<see cref="TargetOpen"/>,
    /// <see cref="FirstTarget"/>).
    /// </summary>
    private static readonly object NoTargetOpen = new();

    /// <summary>
    /// What a step of <c>others</c> whose targets are not resolved yet is filed under for the first of them
    /// (<see cref="TargetsOf"/>): it is asked again as an agent that orders before that one opens, which is its first target
    /// from then on (<see cref="AgentOpenTurned"/>) - so what it claims as it waits is always the tree its start works in
    /// (<see cref="StartTarget"/>). One can open so: an agent is named as its create-agent step starts and opens only as that
    /// step ends done, so one that failed and was run again opens after agents named later.
    /// </summary>
    /// <param name="Agent">The agent's name.</param>
    private readonly record struct FirstTarget(string Agent);

    /// <summary>
    /// Every agent a step is filed under as its first target (<see cref="FirstTarget"/>), in the order of their names: an agent
    /// that opens finds there those that order after it, and no other. One whose steps were let go since stays until an
    /// agent before it opens, and is then let go of, so each filing costs one look more at most.
    /// </summary>
    private readonly Ranked<string> _firstTargets = new(OrchestrationRules.AgentNameOrder);

    /// <summary>The steps that would be asked one by one that their class's word holds: they wait among those, the walk asking none of them (<see cref="Queue(FlowInstance, IReadOnlyList{string}, object?, List{object}, bool, bool)"/>).</summary>
    private readonly HashSet<FlowInstance> _parkedOneByOne = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps ready to start that no pass drew yet (<see cref="Draw"/>).</summary>
    private readonly HashSet<FlowInstance> _undrawn = new(ReferenceEqualityComparer.Instance);

    /// <summary>The walk made last, whatever made it: what each record says of the steps it decided (<see cref="Snapshot"/>), and what the next one's words are told against (<see cref="QueueWalk.TurnedSince"/>); null before a session's first.</summary>
    private QueueWalk? _walked;

    /// <summary>The walk whose decisions a record told last (<see cref="Snapshot"/>): a record made with the same walk tells none of them again.</summary>
    private QueueWalk? _toldWalk;

    /// <summary>
    /// The ready steps whose words a walk may have turned since the run's records were last told (<see cref="QueueWalk.Turned"/>):
    /// each told at the next change where what it says differs from what its record says, so a step the walk does not look
    /// at says its queue's word as it stands, never one it no longer has.
    /// </summary>
    private readonly HashSet<FlowInstance> _wordsTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The steps whose measure was last settled waiting in a queue the walk did not decide them in, each with that queue's
    /// number (<see cref="QueueWalk.LooseIn"/>) and the tree of its own it claimed there (<see cref="OwnTreeOf"/>): its open
    /// wait is its queue's word as it was put, split by the turns of that word, of the quiet and of that tree's place as it
    /// closes (<see cref="FlowWaitsStanding.Settled"/>).
    /// </summary>
    private readonly Dictionary<FlowInstance, (int Queue, FlowStepOwnTree? Own)> _looseIn = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps whose record named the queue they waited in as the session took the run up, with its number: what their queue is given where it is free (<see cref="FlowQueues{T}.Put"/>).</summary>
    private readonly Dictionary<FlowInstance, int> _queuesNamed = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps ready to start, by queue, in admission's order (<see cref="FlowAdmissionOrder.Steps"/>), over the run's kept room.</summary>
    private FlowQueues<FlowInstance> Queued => _queued ??= new(FlowAdmissionOrder.Steps, _room.LevelOf);

    /// <summary>The steps of <see cref="Queued"/> that what the hold of a plan update covers declares (<see cref="_filedCover"/>), by the same queues; made as first asked.</summary>
    private FlowQueues<FlowInstance>? _heldQueued;

    /// <summary>
    /// The ready steps that the scope the hold of a plan update was last placed over covers (<see cref="_filedCover"/>), kept
    /// beside every ready step as each is filed, by the same queues and their numbers: what the walk takes while the hold
    /// stands (<see cref="WalkedQueues"/>), so the hold holds every other ready step whole and none is moved as it rises or lifts.
    /// </summary>
    private FlowQueues<FlowInstance> HeldQueued => _heldQueued ??= new(FlowAdmissionOrder.Steps, _room.LevelOf, Queued);

    /// <summary>The steps of <see cref="_oneByOne"/> that what the hold of a plan update was last placed over covers: those the walk asks one by one while it stands.</summary>
    private readonly HashSet<FlowInstance> _heldOneByOne = new(ReferenceEqualityComparer.Instance);

    /// <summary>The queues a walk takes: every ready step's, or - while the hold of a plan update stands - those of the steps it covers alone.</summary>
    private FlowQueues<FlowInstance> WalkedQueues => HoldStanding is null ? Queued : HeldQueued;

    /// <summary>The steps a walk asks one by one: every ready step's, or - while the hold of a plan update stands - those it covers alone.</summary>
    private HashSet<FlowInstance> WalkedOneByOne => HoldStanding is null ? _oneByOne : _heldOneByOne;

    /// <summary>
    /// Whether <paramref name="instance"/> is a ready step its class's word does not hold that the hold of a plan update, as
    /// it stands, holds - one it does not cover, which stands among the run's queues and not among the steps it covers.
    /// </summary>
    private bool HeldOutside(FlowInstance instance)
        => HoldStanding is not null
            && (_oneByOne.Contains(instance) ? !_heldOneByOne.Contains(instance)
                : Queued.WantOf(instance) is not null && !Queued.IsParked(instance) && HeldQueued.WantOf(instance) is null);

    /// <summary>
    /// The ready steps put in a queue - another than the one they stood in, or one at all - since the last admission walk: no
    /// walk weighed them there, so their records say so (<see cref="FlowWaits.NotWeighed"/>,
    /// <see cref="FormOf"/>), never a word of their queue no walk said of them; the next walk has each told again
    /// (<see cref="_wordsTurned"/>) and lets them go. Each filing puts a step here once. A step let out of being parked in its
    /// queue is none of these: what held it was said once for every step it held, and so is its lift, which says the same of
    /// each until the next walk (<see cref="FlowWaitsStanding.LooseWordOf"/>).
    /// </summary>
    private readonly HashSet<FlowInstance> _unweighed = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether a step was let out of being parked in its queue since the last admission walk: the run's records say no walk weighed it, so what the next finds of it is told as what it finds of one put there is (<see cref="_weighedUntold"/>).</summary>
    private bool _letOut;

    /// <summary>
    /// Whether a walk weighed a step put in its queue, or let out there, since the walk before it (<see cref="_unweighed"/>, <see cref="_letOut"/>), and no record has been
    /// made since: the run's records still say of that step that no walk weighed it, so the loop writes them before it waits
    /// (<see cref="WaitNextAsync"/>) - never leaving them saying so while the engine waits on what the walk found, a claim a
    /// runner that outlived its attempt holds among it, which no change of the run may end for as long as that runner runs.
    /// </summary>
    private bool _weighedUntold;

    /// <summary>What the run's events say of the record the loop writes before it waits where a walk weighed a step put since the walk before (<see cref="_weighedUntold"/>).</summary>
    internal const string WeighedDetail = "the admission walk weighed the steps put in their queues since the walk before";

    /// <summary>What the last walk over every ready step told of the places of trees.</summary>
    private readonly PlacesTold _placesTold = new();

    /// <summary>What the last walk over the steps the hold of a plan update covers told of the places of trees (<see cref="HeldQueued"/>).</summary>
    private readonly PlacesTold _heldPlacesTold = new();

    /// <summary>
    /// What the last walk over one of the two stores of ready steps (<see cref="WalkedQueues"/>) told of the places of trees, for
    /// the next walk over that store to ask again what may have turned since (<see cref="PlacesTurned"/>). Each store its own: a
    /// walk over the steps a hold covers finds no tree of the others, so what turned of those is asked as the hold lifts.
    /// </summary>
    private sealed class PlacesTold
    {
        /// <summary>The trees that walk marked (<see cref="QueueWalk.Marked"/>): what it held of them holds no more.</summary>
        public HashSet<string> Marked { get; } = new(StringComparer.Ordinal);

        /// <summary>The trees a walk over the other store asked since: their places are told of that one's steps.</summary>
        public HashSet<string> OfTheOther { get; } = new(StringComparer.Ordinal);

        /// <summary>Where the main tree was written in that walk (<see cref="QueueWalk.WrittenFrom"/>).</summary>
        public Bar Written { get; set; }
    }

    /// <summary>What admission decides of one step that has not started: it starts now, with the claims it takes, or what it waits on.</summary>
    /// <param name="Instance">The step.</param>
    /// <param name="Claims">The claims it takes where it starts.</param>
    /// <param name="WaitsOn">What it waits on, in the words its record says them; empty where it starts.</param>
    /// <param name="Loose">Whether the walk did not look at it, so its words are its queue's or the quiet's, not its own (<see cref="QueueWalk.WordsOf"/>), and its record names its queue, and the tree of its own it claims there, alone (<see cref="QueueWalk.LooseIn"/>).</param>
    private readonly record struct Admission(FlowInstance Instance, IReadOnlyList<FlowClaim> Claims, IReadOnlyList<string> WaitsOn, bool Loose = false)
    {
        /// <summary>Whether the step starts now.</summary>
        public bool Starts => WaitsOn.Count == 0;
    }

    /// <summary>
    /// Files <paramref name="instance"/>, just asked (<see cref="AskTheHeld"/>), where the walk finds it: ready - its own
    /// causes hold it on nothing - among the queues where nothing holds it but room and its claims stand while it waits, else
    /// among the steps asked one by one; held, in neither. One its class's word holds (<paramref name="gated"/>) stays in its
    /// queue all the same, parked there (<see cref="FlowQueues{T}.Put"/>) or among the steps asked one by one apart
    /// (<see cref="_parkedOneByOne"/>): its record names that queue and no word, for what holds it is said once for every step
    /// it holds (<see cref="FlowWaitsStanding"/>), and no walk looks at it. One the scope the hold of a plan update was last
    /// placed over covers (<paramref name="inside"/>) stands among the steps that hold covers too (<see cref="HeldQueued"/>,
    /// <see cref="_heldOneByOne"/>): while the hold stands the walk takes those alone, so it holds every other step whole,
    /// as parked, and moves none as it turns. A step that may start that no pass drew, and the hold does not hold, is kept
    /// to be drawn. Of one put in the queues, each member of a scope its claims are read
    /// of is told to <paramref name="read"/>: what it is filed under to be asked again as one of them turns. A ready step
    /// whose queue's number turned - it came to stand in another, or among those asked one by one, or in one at all - or the
    /// tree of its own it claims there (<see cref="OwnTreeOf"/>), or that was parked before a walk weighed it where it was put
    /// (<see cref="_unweighed"/>), is kept to be told at the next change, for its record says each
    /// (<see cref="_wordsTurned"/>). A step of targets stands in
    /// its queue as any step does, with the claim of the target whose turn it is now: filed under each agent that target is
    /// read of (<see cref="TargetOpen"/>, <see cref="NoTargetOpen"/>), it is asked again as one of them opens or closes, and as
    /// one that comes before them opens (<see cref="FirstTarget"/>).
    /// </summary>
    /// <param name="instance">A step not started.</param>
    /// <param name="words">What holds it of its own; empty where nothing does.</param>
    /// <param name="cause">What it was filed under; null where it is asked at each walk.</param>
    /// <param name="read">Where each member its claims are read of is told.</param>
    /// <param name="gated">Whether its class's word holds it, its own causes holding it on nothing.</param>
    /// <param name="inside">Whether it is ready, its class's word does not hold it, and the scope the hold of a plan update was last placed over covers it (<see cref="_filedCover"/>).</param>
    private void Queue(FlowInstance instance, IReadOnlyList<string> words, object? cause, List<object> read, bool gated, bool inside)
    {
        var ready = words.Count == 0;
        var was = QueueNumberOf(instance);
        var ownWas = OwnTreeOf(instance);
        var wasParked = IsParked(instance);
        var oneByOne = ready && cause is null;
        var held = !gated && !inside && HoldStanding is not null;
        Kept(_undrawn, instance, ready && !gated && !held && instance.DrawnIn == 0);
        Kept(_oneByOne, instance, oneByOne && !gated);
        Kept(_heldOneByOne, instance, oneByOne && !gated && inside);
        Kept(_parkedOneByOne, instance, oneByOne && gated);

        if (ready && cause is not null)
        {
            var limit = WaitsAtLimit(instance);
            var want = FlowWant.Of(ClaimsOf(instance, read), limit, limit is { } key ? GoverningOf(instance, key)?.Place : null, instance.Step.Alone == true);
            Queued.Put(instance, want, _queuesNamed.GetValueOrDefault(instance), parked: gated);

            if (!gated && inside)
            {
                HeldQueued.Put(instance, want);
            }
            else
            {
                HeldQueued.Remove(instance);
            }
        }
        else
        {
            Queued.Remove(instance);
            HeldQueued.Remove(instance);
        }

        _ = _queuesNamed.Remove(instance);

        // A step no walk weighed where it was put says so until the next walk has, or until it is parked. One let out of being
        // parked in the queue it stood in says it by what held it, lifted, as every step that held does.
        var parked = IsParked(instance);
        var unweighed = QueueNumberOf(instance) is { } number && !parked && (number != was || _unweighed.Contains(instance));
        _letOut |= wasParked && ready && !parked;

        if ((QueueNumberOf(instance) is { } now && (now != was || OwnTreeOf(instance) != ownWas)) || unweighed != _unweighed.Contains(instance))
        {
            _ = _wordsTurned.Add(instance);
        }

        Kept(_unweighed, instance, unweighed);

        static void Kept(HashSet<FlowInstance> set, FlowInstance instance, bool kept)
        {
            Work.Step();
            _ = kept ? set.Add(instance) : set.Remove(instance);
        }
    }

    /// <summary>
    /// Told as <paramref name="agent"/> came to be open, where <paramref name="open"/>, or no longer is: the steps of targets
    /// filed under it are asked again (<see cref="TargetOpen"/>), and - as it opens - the steps of <c>others</c> that had no
    /// target open (<see cref="NoTargetOpen"/>) and those whose first target orders after it, which it comes before
    /// (<see cref="FirstTarget"/>); never every step of targets that waits.
    /// </summary>
    /// <param name="agent">The agent's name.</param>
    /// <param name="open">Whether it came to be open.</param>
    private void AgentOpenTurned(string agent, bool open)
    {
        _holds.Release(new TargetOpen(agent));

        if (open)
        {
            _holds.Release(NoTargetOpen);

            while (_firstTargets.After(agent) is { } later)
            {
                _ = _firstTargets.Remove(later);
                _holds.Release(new FirstTarget(later));
            }
        }
    }

    /// <summary>The number of the queue a ready step stands in, parked there or not: 0 for one asked one by one; null for any other step.</summary>
    private int? QueueNumberOf(FlowInstance instance) => _oneByOne.Contains(instance) || _parkedOneByOne.Contains(instance) ? 0 : Queued.NumberOf(instance);

    /// <summary>Whether <paramref name="instance"/> is a step that what holds its class or the run holds: parked in its queue by its class's word (<see cref="Queue(FlowInstance, IReadOnlyList{string}, object?, List{object}, bool, bool)"/>), or held whole by the hold of a plan update (<see cref="HeldOutside"/>).</summary>
    private bool IsParked(FlowInstance instance) => _parkedOneByOne.Contains(instance) || Queued.IsParked(instance) || HeldOutside(instance);

    /// <summary>
    /// Where <paramref name="step"/> stands in admission's order against another step the run holds, by that one's id
    /// (<see cref="FlowLooseStep.Against"/>): null where the run holds none of it - one it took back is told by what holds
    /// the steps as one, which keeps where it stood (<see cref="FlowWaitsStanding.TookBack"/>).
    /// </summary>
    private Func<string, int?> AgainstOf(FlowInstance step)
        => other => _instances.GetValueOrDefault(other) is { } that ? FlowAdmissionOrder.Steps.Compare(step, that) : null;

    /// <summary>
    /// A step in the queue numbered <paramref name="queue"/>, as what holds it is told (<see cref="FlowLooseStep"/>): where it
    /// stands, where the run's records held it as the session took the run up (<see cref="FlowInstance.Recorded"/>), and the
    /// tree of its own it claims there now (<see cref="OwnTreeOf"/>); null where <paramref name="queue"/> is.
    /// </summary>
    private FlowLooseStep? LooseOf(FlowInstance step, int? queue) => LooseAs(step, queue, OwnTreeOf(step));

    /// <summary>As <see cref="LooseOf"/>, of a step that claimed <paramref name="own"/> as its tree of its own in that queue - none where that is null - as its measure was last settled there (<see cref="_looseIn"/>).</summary>
    private FlowLooseStep? LooseAs(FlowInstance step, int? queue, FlowStepOwnTree? own)
        => queue is { } number ? new FlowLooseStep(number, AgainstOf(step), FlowAdmissionOrder.Of(step), step.Recorded, step.Id, own) : null;

    /// <summary>
    /// The tree of its own <paramref name="step"/> claims, and what it claims of it, where it stands in a queue told per step
    /// (<see cref="FlowQueueKey.ToldPerStep"/>), parked there or not: the tree whose place says its word in the place of its
    /// queue's (<see cref="FlowWaitTurn.OfTree"/>), which its record names beside its queue; null for every other step.
    /// </summary>
    private FlowStepOwnTree? OwnTreeOf(FlowInstance step)
        => Queued.WantOf(step) is { Key.ToldPerStep: { } own, Tree: { } tree } ? FlowStepOwnTree.Of(tree, own.Claim) : null;

    /// <summary>
    /// Keeps <paramref name="instance"/> to be asked again before the next walk, or, where <paramref name="kept"/> is false,
    /// lets it go wherever a step that waits is kept (<see cref="FlowHolds{TStep}.Track"/>): it started, ended, or the run took it back.
    /// </summary>
    /// <param name="instance">A step.</param>
    /// <param name="kept">Whether it is a step that has not started.</param>
    private void TrackHeld(FlowInstance instance, bool kept)
    {
        _holds.Track(instance, kept);

        if (!kept)
        {
            Queued.Remove(instance);
            HeldQueued.Remove(instance);
            _ = _oneByOne.Remove(instance);
            _ = _heldOneByOne.Remove(instance);
            _ = _parkedOneByOne.Remove(instance);
            _ = _undrawn.Remove(instance);
            _ = _wordsTurned.Remove(instance);
            _ = _looseIn.Remove(instance);
            _ = _queuesNamed.Remove(instance);
            _ = _readyOf[(int)ClassOf(instance)].Remove(instance);
            KeepForItsSeat(instance, ready: false, seat: false);
            KeepAsAFixMaker(instance, waits: false);
            KeepAsSmall(instance, ready: false);
        }
    }

    /// <summary>
    /// The one walk admission makes, deciding nothing it does not say: of the steps that have not started that nothing holds
    /// still by a cause of its own (<see cref="FlowHolds{TStep}"/>; one that is says what holds it, and is no step of the
    /// walk), in the one order of them (<see cref="FlowAdmissionOrder"/>) - the visit a plan update raised first, then by the
    /// pass that drew it, then declaration order, then the order the run made them - held to the <c>alone</c> barrier, to the
    /// claims and to the limits, all-or-nothing, each step the walk admits counted as running for the ones after it. A step
    /// blocked on a claim reserves every claim it waits for, so no step that became ready after it takes what it waits for
    /// first: a fold or an agent's making waiting behind readers is not starved by the readers a busy run keeps starting. One
    /// blocked on a limit reserves nothing. Admission starts what it admits, the run's records list it as what starts next,
    /// and each step's record says what it waits on: all three read this walk.
    /// </summary>
    private QueueWalk AdmissionWalk()
    {
        // What holds each step is asked of the steps whose cause turned and of those asked at each walk alone: one still held
        // by what held it is no step of this walk, and stands where it stood (WholeWalk says it with the rest).
        var holds = new PassHolds(this);
        JudgeWhatTurned();
        AskTheHeld(holds);
        JudgeTheSeats();

        if (GiveSeats() is { Count: > 0 } given)
        {
            AskTheHeld(holds, walk: false);
            DrawWhatTheSeatsFreed(given);
        }

        // The quiescence barrier: an alone step found waiting for quiet stays the barrier until it starts, and while it
        // waits nothing new is admitted, so it starts when nothing runs, and nothing starts while it runs.
        var barrier = _barrier is { State: FlowInstanceState.NotStarted } waitingAlone && HoldOf(waitingAlone, holds).Count == 0 && GateOf(waitingAlone) is null ? waitingAlone : null;
        // An advice of the run's advisor holds the tree it works in until its runner ends (its asking step holds nothing
        // while it waits), as the loop knows it: until the loop has read its end (Advising.Ended), or lets it go once it has
        // read the bound's passing first (Advising.BoundFirst) - held in the run's kept room as it begins and given back
        // then (HoldTheAdvice), as what a step that runs claims is, so what the walk holds is decided by what the loop read,
        // never by when another thread ended the runner, and the walk looks at no advice.
        var room = _room.Walk();
        var walk = new QueueWalk(this, room);
        IReadOnlyList<(FlowStepOwnTree Own, bool Holds, string? From)> trees = [];
        CountedWalk(() =>
        {
            walk.Walk(barrier);

            // A walk that left every step waiting for quiet found no tree's place: they stand as told, the quiet over them.
            if (!walk.AllQuiet)
            {
                trees = PlacesTurned(walk);
            }
        });

        // What each ready step says is told against the walk before this one, whatever made it: the steps whose words may
        // have turned are kept until the next change tells them.
        walk.Turned = walk.TurnedSince(_walked);
        _wordsTurned.UnionWith(walk.Turned);

        // The steps put since the walk before are weighed now: each says what this walk found at the next change, made before
        // the loop waits where none comes first.
        _weighedUntold |= _unweighed.Count > 0 || _letOut;
        _letOut = false;
        _wordsTurned.UnionWith(_unweighed);
        _unweighed.Clear();
        _walked = walk;

        // What the steps the walk did not decide wait on is said once for all of them: each queue's word, each tree's place
        // and the quiet -
        // turned at the moment it is read, cut to the millisecond the records keep, as the classes' words are (AskTheHeld).
        _waits = _waits.Walked(FlowMomentConverter.Cut(_clock.GetUtcNow()), walk.QueueWords(), walk.AllQuiet, walk.QuietFrom?.Id, trees);
        return walk;
    }

    /// <summary>
    /// The place of each tree <paramref name="walk"/> may have turned, with each kind of claim the steps of a queue told per
    /// step (<see cref="FlowQueueKey.ToldPerStep"/>) make of it: whether a claim of that kind meets the tree at a step's turn
    /// past some step, and past which (<see cref="QueueWalk.BarOf"/>) - those past it wait on a claim, as the walk over every
    /// step says, in the place of the limit their queue was closed on: a claim of their tree met as what runs holds it, as the
    /// walk raised it before their turn, or as a step before them that waits holds it. The run's waits say each place once as
    /// it turns, for every step past it (<see cref="FlowWaitsStanding.Walked"/>), and every reader tells each step's word of it
    /// by where the step stands (<see cref="FlowWaitsStanding.LooseWordOf"/>) - so no step is told as a place turns, however
    /// many stand past it. Only the trees whose place may have turned are asked again - those the walk marked, or the one
    /// before it over the same steps, those a walk over the other store of steps asked since (<see cref="PlacesTold"/>), those whose steps or level changed, and those of a step that keeps its tree by the main tree between where
    /// the main tree was written then and now - each costing its queues; a kind no step of the tree claims any more is lifted.
    /// Costs what turned, never the steps that wait.
    /// </summary>
    private List<(FlowStepOwnTree Own, bool Holds, string? From)> PlacesTurned(QueueWalk walk)
    {
        var queued = walk.Queues;
        var (told, other) = HoldStanding is null ? (_placesTold, _heldPlacesTold) : (_heldPlacesTold, _placesTold);
        var trees = new HashSet<string>(told.Marked, StringComparer.Ordinal);

        // A tree none of the steps a hold covers claims keeps the place it was told: the steps it is of are held by the hold.
        trees.UnionWith(Work.Each(told.OfTheOther).Where(tree => HoldStanding is null || queued.Claims(tree)));
        trees.UnionWith(queued.TakeTreesTurned());
        trees.UnionWith(walk.Marked);

        foreach (var keeping in Between(told.Written, walk.WrittenFrom, queued.KeepingAfter))
        {
            _ = trees.Add(queued.WantOf(keeping)!.Tree!);
        }

        told.Written = walk.WrittenFrom;
        told.Marked.Clear();
        told.Marked.UnionWith(walk.Marked);
        told.OfTheOther.Clear();
        other.OfTheOther.UnionWith(trees);
        var turned = new List<(FlowStepOwnTree Own, bool Holds, string? From)>();

        foreach (var tree in Work.Each(trees))
        {
            var found = new Dictionary<FlowClaimKind, Bar>();

            foreach (var (key, _) in queued.QueuesOn(tree))
            {
                if (key.ToldPerStep is { } own && !found.ContainsKey(own.Claim))
                {
                    found[own.Claim] = walk.BarOf(tree, own.Claim);
                }
            }

            // A kind no step of the tree claims any more holds no step: its place is lifted, and a step that comes to claim it
            // is told by the walk after it is put, which asks its tree again.
            foreach (var kind in Enum.GetValues<FlowClaimKind>())
            {
                var bar = found.GetValueOrDefault(kind);
                turned.Add((FlowStepOwnTree.Of(tree, kind), bar.Holds, bar.From?.Id));
            }
        }

        return turned;
    }

    /// <summary>
    /// The steps of a set that stand past one of <paramref name="one"/> and <paramref name="other"/> and not past the other,
    /// in order, each taken by <paramref name="after"/> - the first after a step, or the first of all for null. Costs those
    /// steps, and one more look.
    /// </summary>
    private static IEnumerable<FlowInstance> Between(Bar one, Bar other, Func<FlowInstance?, FlowInstance?> after)
    {
        var (low, high) = Bar.Before(one, other) ? (one, other) : (other, one);

        if (!low.Holds || low.Same(high))
        {
            yield break;
        }

        for (var step = after(low.From); step is not null && !high.Passes(step); step = after(step))
        {
            yield return step;
        }
    }

    /// <summary>
    /// A place in admission's order past which something holds: every step, where it holds before them all; each step after
    /// <paramref name="From"/>; or none, where it does not hold at all (the default).
    /// </summary>
    /// <param name="Holds">Whether it holds past some place.</param>
    /// <param name="From">The step past which it holds; null for before every step.</param>
    private readonly record struct Bar(bool Holds, FlowInstance? From)
    {
        /// <summary>Whether <paramref name="step"/> stands past it.</summary>
        public bool Passes(FlowInstance step) => Holds && (From is null || FlowAdmissionOrder.Steps.Compare(step, From) > 0);

        /// <summary>Whether it and <paramref name="other"/> are one place.</summary>
        public bool Same(Bar other) => Holds == other.Holds && ReferenceEquals(From, other.From);

        /// <summary>Whether <paramref name="one"/> stands before <paramref name="other"/>, every step past the latter past the former too.</summary>
        public static bool Before(Bar one, Bar other)
            => one.Holds && (!other.Holds || one.From is null || other.From is not null && FlowAdmissionOrder.Steps.Compare(one.From, other.From) < 0);
    }

    /// <summary>
    /// Whether a step an admission walk leaves waiting waits on a claim (<see cref="QueueWalk.AnyOnAClaim"/>): for the wait
    /// over a runner that outlived its attempt, which gives its claim back as it answers - asked at each wake of that wait of
    /// the walk's decisions and queues, never of every step that waits.
    /// </summary>
    private bool AnyWaitsOnAClaim()
    {
        var any = false;
        CountedWalk(() => any = AdmissionWalk().AnyOnAClaim());
        return any;
    }

    /// <summary>Does <paramref name="work"/>, counted in operations and told to <see cref="WalkCounted"/> where a test holds one.</summary>
    private void CountedWalk(Action work)
    {
        if (WalkCounted is { } counted)
        {
            counted(Work.Counted(work, operations: true));
        }
        else
        {
            work();
        }
    }

    /// <summary>
    /// What is done with the work each admission walk takes, the asking of what holds its steps left out (<see cref="Work"/>),
    /// with the work of each look of the wait over a runner that outlived its attempt (<see cref="AnyWaitsOnAClaim"/>), its
    /// walk's own told apart, with that of each ask whether the always phase begins (<see cref="FlowSchedule.AnyAlwaysToDraw"/>),
    /// and with that of the schedule's turn as a failure begins to end the run (<see cref="FlowSchedule.Stopped"/>) and as the
    /// always phase begins (<see cref="FlowSchedule.PhaseBegan"/>) - each counted in operations, each operation of an ordered
    /// set one step (<see cref="Work.Operation"/>): nothing, save where a test holds a walk, or one of those looks or turns, to
    /// cost what it starts, the queues and what turned, never every step that waits or every step declared. Null for nothing; given as the coordinator is made, never changed after.
    /// </summary>
    internal Action<long>? WalkCounted { get; init; }

    /// <summary>
    /// One admission walk and what it said (<see cref="AdmissionWalk"/>). The ready steps are taken from a heap in admission's
    /// order: the first of each queue that claims no tree of its own, and for each that does, the step each tree lets start
    /// next (<see cref="FlowQueues{T}"/>). A queue whose step meets a claim on the trees all its steps claim alike waits whole
    /// on that claim, for every step of it after that one meets the same, and holds no more than that one did; one whose
    /// limit is full waits whole on its limit and keeps nothing, until the walk raises one of those trees so that its claim
    /// meets - the main tree, for a queue whose steps claim trees of their own - from there its next step waits on the claim
    /// and keeps it; and of such a queue with trees of their own, a step whose claim meets its own tree at its turn waits on a
    /// claim in its place, said once for every step past its tree's place (<see cref="BarOf"/>, <see cref="FlowCoordinator.PlacesTurned"/>). A tree the walk raises, or a step of whose starts, is
    /// found again from there, with the level the walk holds it at (<see cref="FlowQueues{T}.HeadsAfter"/>) - held, so no step
    /// that find lets start stands behind one that keeps the tree by the main tree, and only what runs lets start is passed
    /// over where the main tree is written (<see cref="Head"/>); the first step a
    /// tree bars that claims the main tree holds it from its turn on. An <c>alone</c> step that finds something running ends
    /// the walk; one that starts ends it after it.
    /// </summary>
    /// <remarks>
    /// The steps the walk passes over each meet what the one before them met: a step behind one of its queue that met a claim
    /// or a full limit, or one its tree bars - whose part of the tree's level the tree's heads already count, as every type
    /// that claims a tree of its own claims of the main tree at most what its kind of claim on its own lets it keep
    /// (<see cref="FlowTreeRoom"/>). A step the tree's heads count as holding it and that the walk does not look at holds it at
    /// its place only for the steps asked one by one, whose claims the room alone decides; for those the walk puts it there.
    /// </remarks>
    /// <param name="run">The engine.</param>
    /// <param name="room">The room of the walk: what runs and lingers holds and takes, and the advices.</param>
    private sealed class QueueWalk(FlowCoordinator run, FlowRoom room)
    {
        private readonly IComparer<FlowInstance> _order = FlowAdmissionOrder.Steps;
        private readonly FlowQueues<FlowInstance> _queues = run.WalkedQueues;
        private readonly HashSet<FlowInstance> _oneByOne = run.WalkedOneByOne;
        private readonly PriorityQueue<Next, Next> _next = new(Comparer<Next>.Create((one, other) =>
        {
            var order = FlowAdmissionOrder.Steps.Compare(one.Step, other.Step);
            return order != 0 ? order : one.Kind.CompareTo(other.Kind);
        }));

        private readonly Dictionary<FlowInstance, Admission> _decided = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<FlowQueues<FlowInstance>.Queue, Shut> _shut = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, List<FlowQueues<FlowInstance>.Queue>> _dormantOn = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Found> _found = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Marks> _marks = new(StringComparer.Ordinal);
        private readonly HashSet<string> _oneByOneTrees = new(StringComparer.Ordinal);
        private readonly List<FlowInstance> _aloneOneByOne = [];

        /// <summary>The queues of alone steps that open an agent whose pool has a seat for one as the walk begins.</summary>
        private readonly List<FlowQueues<FlowInstance>.Queue> _aloneSeated = [];
        private int _aloneAt;
        private FlowInstance? _alone;
        private Written? _written;
        private int _finds;

        /// <summary>What a walk takes next from its heap, the least first, and of one step in this order.</summary>
        private enum NextKind
        {
            /// <summary>A step decided whole: of a queue that claims no tree of its own, or one asked one by one.</summary>
            Step,

            /// <summary>A step a tree lets start next as what runs holds it, of a queue that claims a tree of its own.</summary>
            Kept,

            /// <summary>A step a tree lets start next as the walk holds it.</summary>
            Found,

            /// <summary>The first step a tree bars that claims the main tree: the main tree is held at that claim from its turn on.</summary>
            Keep,

            /// <summary>A step the tree's heads count as holding the tree, for the steps asked one by one.</summary>
            Holds,
        }

        /// <summary>Every step the walk decided, in order, and each asked at each walk that a cause of its own holds.</summary>
        public List<Admission> Said { get; } = [];

        /// <summary>
        /// The step the walk ended at, with the rest after it waiting for the run to be quiet - itself too where the walk did not
        /// decide it, for it waits for quiet; one that started there is decided, and says its own words. Null where the walk
        /// ended otherwise.
        /// </summary>
        public FlowInstance? QuietFrom { get; private set; }

        /// <summary>Whether every ready step the walk did not decide waits for the run to be quiet.</summary>
        public bool AllQuiet { get; private set; }

        /// <summary>The alone step the walk left waiting for quiet, the first in order: the barrier until it starts; null for none.</summary>
        public FlowInstance? Barrier { get; private set; }

        /// <summary>The ready steps whose words may differ from what the walk before this one said of them (<see cref="TurnedSince"/>); none until it is told.</summary>
        public IReadOnlyList<FlowInstance> Turned { get; set; } = [];

        /// <summary>The trees whose level the walk raised, or that it found again: those whose places past which a claim meets them (<see cref="BarOf"/>) the walk itself moved.</summary>
        public IEnumerable<string> Marked => _marks.Keys;

        /// <summary>Where the main tree came to be written in the walk: before every step, past the step whose claim raised it, or nowhere.</summary>
        public Bar WrittenFrom => _written is { } written ? new(true, written.At) : default;

        /// <summary>
        /// The place past which a claim of <paramref name="claim"/> on <paramref name="tree"/>, a tree a step claims as its own,
        /// meets it at the step's turn, as the walk over every step holds it: every step, where it was held so as the walk began;
        /// else the first turn of these - the walk raised it so; a step of a find of it that holds it for writing, or for
        /// reading where a read meets the claim, whether it starts or waits (<see cref="FlowTreeHeads{T}.Whole"/>,
        /// <see cref="FlowTreeHeads{T}.Shared"/>), as what runs holds it or as the walk found it again; once the main tree is
        /// written, the first step after that which keeps the tree by the main tree, for it waits on a claim and holds the
        /// tree for writing - and nowhere where none is. A step past it waits on a claim, whatever its limit holds.
        /// </summary>
        /// <param name="tree">The tree.</param>
        /// <param name="claim">What a step claims of it.</param>
        public Bar BarOf(string tree, FlowClaimKind claim)
        {
            var marks = _marks.GetValueOrDefault(tree);

            if (FlowClaims.Meets(claim, marks?.Start ?? room.LevelOf(tree)))
            {
                return new(true, null);
            }

            var read = FlowClaims.Meets(claim, FlowTreeLevel.Read);
            var least = Enum.GetValues<FlowTreeLevel>().First(level => FlowClaims.Meets(claim, level));
            var kept = _queues.FoundOf(tree);
            FlowInstance?[] holds =
            [
                marks?.FirstAt[(int)least],
                marks?.Whole,
                read ? marks?.Shared : null,
                kept?.Whole,
                read ? kept?.Shared : null,
                _written is { } written ? _queues.KeepingAfter(tree, written.At) : null,
            ];

            var from = holds.Aggregate((FlowInstance?)null, Earlier);
            return from is null ? default : new(true, from);
        }

        /// <summary>
        /// What the walk says <paramref name="step"/> waits on: its own words where it decided it, else - for a ready step -
        /// its queue's word or the quiet, as the run's records say them once for all its queue's steps, or a claim where it
        /// stands past the place of its tree of its own they say (<see cref="FlowWaitsStanding.LooseWordOf"/>), told after the
        /// walk; null for any other step.
        /// </summary>
        /// <param name="step">A step that has not started.</param>
        public IReadOnlyList<string>? WordsOf(FlowInstance step)
            => _decided.TryGetValue(step, out var decided) ? decided.WaitsOn
                : run.LooseOf(step, LooseIn(step)) is { } loose ? [run._waits.LooseWordOf(loose, ClassOf(step), run.CoversOf(step))]
                : null;

        /// <summary>The number of the queue <paramref name="step"/> waits in, a ready step the walk did not decide (<see cref="FlowStepRecord.Queue"/>): 0 for one asked one by one; null for any other step.</summary>
        /// <param name="step">A step that has not started.</param>
        public int? LooseIn(FlowInstance step) => _decided.ContainsKey(step) ? null : run.QueueNumberOf(step);

        /// <summary>
        /// Each queue that holds a step, by its number, with what the steps of it the walk did not decide wait on where they do
        /// not wait for quiet, as the run's records say it once for all of them (<see cref="FlowWaitsStanding.Walked"/>): its
        /// word, and the step up to which, itself among them, its steps wait on it - those after it on a claim - null where all
        /// do. Costs the queues.
        /// </summary>
        public IEnumerable<(int Queue, string Word, string? From)> QueueWords()
        {
            foreach (var queue in Work.Each(_queues.Queues))
            {
                var word = WordOf(queue);
                yield return (queue.Number, word.Word, word.ReopenedAt?.Id);
            }
        }

        /// <summary>
        /// What the steps of <paramref name="queue"/> the walk did not decide wait on, where they do not wait for quiet: where
        /// the walk opened the queue again, the word of the limit it was closed on up to the step whose claim opened it, and a
        /// claim past it, for that claim holds them; else the word of the limit the walk closed it on, else a claim: it was
        /// closed on one, or its steps were passed over behind one of it or barred by their tree.
        /// </summary>
        private QueueWord WordOf(FlowQueues<FlowInstance>.Queue queue)
            => !_shut.TryGetValue(queue, out var shut) ? new(FlowWaits.Claim)
                : shut.ReopenedAt is { } at ? new(shut.Before!, at)
                : new(shut is { Closed: true, Dormant: { } word } ? word : FlowWaits.Claim);

        /// <summary>Whether the walk closed <paramref name="queue"/>, and has not opened it again.</summary>
        private bool Closed(FlowQueues<FlowInstance>.Queue queue) => _shut.TryGetValue(queue, out var shut) && shut.Closed;

        /// <summary>Closes <paramref name="queue"/> on a claim, or on its full limit where <paramref name="dormant"/> names it - one opened again before on the claim that opened it, keeping where.</summary>
        private void Close(FlowQueues<FlowInstance>.Queue queue, string? dormant)
            => _shut[queue] = _shut.TryGetValue(queue, out var shut) && shut.ReopenedAt is not null ? shut with { Closed = true, Dormant = null } : new(Closed: true, dormant);

        /// <summary>
        /// The ready steps whose record (<see cref="WordsOf"/>, <see cref="LooseIn"/>) may differ from what <paramref name="before"/>,
        /// the walk made before this one, said of them: each either walk decided - a step decided says its own words, one the
        /// walk did not decide its queue, and the tree of its own it claims there, alone. A turn of a queue's word or of the quiet tells no step: the run's records say it
        /// once for all (<see cref="FlowWaitsStanding.Walked"/>). A step filed anew since, or whose queue's number or the tree
        /// of its own it claims there turned, is told by its filing (<see cref="FlowHolds{TStep}.TakeTurned"/>, <see cref="FlowCoordinator.Queue(FlowInstance, IReadOnlyList{string}, object?, List{object}, bool, bool)"/>), and may stand here too. A
        /// step the walk before decided that has started since, or ended, is no ready step: the run let it go as it started
        /// (<see cref="FlowCoordinator.TrackHeld"/>), and it is never kept to be told again - so what the records take of it
        /// is the same whether its ending came into the loop before this walk or after it. Costs what the two walks decided.
        /// </summary>
        /// <param name="before">The walk made before this one; null for none.</param>
        public List<FlowInstance> TurnedSince(QueueWalk? before)
        {
            var turned = new List<FlowInstance>();
            turned.AddRange(Work.Each(_decided.Keys));

            if (before is not null)
            {
                turned.AddRange(Work.Each(before._decided.Keys).Where(step => step.State is FlowInstanceState.NotStarted));
            }

            return turned;
        }

        /// <summary>The queues the walk takes (<see cref="FlowCoordinator.WalkedQueues"/>): every ready step's, or - while the hold of a plan update stands - those of the steps it covers alone.</summary>
        public FlowQueues<FlowInstance> Queues => _queues;

        /// <summary>Whether the walk decided <paramref name="step"/>, or said what a cause of its own holds it on.</summary>
        /// <param name="step">A step.</param>
        public bool Decided(FlowInstance step) => _decided.ContainsKey(step);

        /// <summary>
        /// Whether a step the walk leaves waiting waits on a claim (<see cref="FlowWaits.Claim"/>): one it decided so, a step
        /// asked one by one it did not decide that says it, or - of each queue - the first step it did not decide that says
        /// it, for every step after that one it did not decide says the same, or waits for quiet as every one after it does,
        /// or stands past where the walk opened the queue again - behind the step it decided there, which waits on a claim
        /// (<see cref="WordsOf"/>). Nor does a step past the place of its tree of its own hide there behind a queue closed on its
        /// limit: it is asked only where nothing runs, and what outlived its attempt takes no limit (<see cref="ShareOf"/>),
        /// so no process and no reasoning agent is taken, and no queue of steps that claim such a tree is closed on one. Looks at
        /// what the walk decided and at the queues, never at every step that waits.
        /// </summary>
        public bool AnyOnAClaim()
            => Work.Each(Said).Any(said => said.WaitsOn.Contains(FlowWaits.Claim))
                || Work.Each(_oneByOne).Concat(Work.Each(_queues.Queues).Select(FirstUndecided).OfType<FlowInstance>())
                    .Any(step => !_decided.ContainsKey(step) && WordsOf(step)!.Contains(FlowWaits.Claim));

        /// <summary>The first step of <paramref name="queue"/> the walk did not decide; null where it decided every one: as many looks as it decided of the queue, and one.</summary>
        private FlowInstance? FirstUndecided(FlowQueues<FlowInstance>.Queue queue)
        {
            var step = queue.Steps.First;

            while (step is not null && _decided.ContainsKey(step))
            {
                step = queue.Steps.After(step);
            }

            return step;
        }

        /// <summary>Every ready step of the classes <paramref name="kinds"/> the walk did not decide, parked ones and those the hold of a plan update holds among them, with its queue's words (<see cref="WordsOf"/>): for what goes through every step that waits. Costs the steps of those classes alone.</summary>
        /// <param name="kinds">The classes.</param>
        public IEnumerable<Admission> Undecided(IEnumerable<FlowWaitClass> kinds)
            => kinds.SelectMany(kind => Work.Each(run._readyOf[(int)kind]))
                .Where(step => !_decided.ContainsKey(step))
                .Select(step => new Admission(step, [], WordsOf(step)!, Loose: true));

        /// <summary>Walks: with <paramref name="barrier"/>, the alone step a walk before left waiting for quiet, standing.</summary>
        /// <param name="barrier">The barrier; null where none stands.</param>
        public void Walk(FlowInstance? barrier)
        {
            foreach (var held in Work.Each(run._holds.EachWalk))
            {
                if (run._holds.WordsOf(held) is { Count: > 0 } words)
                {
                    Say(held, [], words);
                }
            }

            // An alone step that waits for an agent's seat holds nothing up, however quiet the run: what frees the seat is another
            // step's work, which would wait for it as it waits for the seat. It is the barrier again once a seat is free.
            foreach (var step in Work.Each(_oneByOne))
            {
                if (step.Step.Alone == true && !WaitsForASeat(step))
                {
                    _aloneOneByOne.Add(step);
                }
            }

            foreach (var queue in _queues.Queues)
            {
                if (queue.Key.AloneForASeat && queue.Steps.First is { } first && !WaitsForASeat(first))
                {
                    _aloneSeated.Add(queue);
                }
            }

            if (barrier is not null && WaitsForASeat(barrier))
            {
                barrier = null;
            }

            _aloneOneByOne.Sort(_order);

            // A step that runs alone runs: every ready step waits for quiet.
            if (room.Alone)
            {
                AllQuiet = true;
                Barrier = NextAlone(null);
                return;
            }

            // The barrier stands: it alone is asked, and starts only where nothing runs.
            if (barrier is not null)
            {
                AllQuiet = true;
                var running = room.Running > 0;

                if (!running && (_oneByOne.Contains(barrier) || _queues.WantOf(barrier) is not null))
                {
                    _ = Decide(barrier, _oneByOne.Contains(barrier) ? run.ClaimsOf(barrier) : _queues.WantOf(barrier)!.Claims, null);
                }

                Barrier = NextAlone(null) is { } first && !running && ReferenceEquals(first, barrier) ? NextAlone(first) : NextAlone(null);
                return;
            }

            // A main tree held for writing as the walk begins - by what runs or lingers, for an advice holds no more than a
            // read of an agent's tree - is written before every step: each step that keeps its tree by the main tree waits on
            // a claim and keeps it, wherever it stands.
            if (room.LevelOf(FlowClaims.Main) == FlowTreeLevel.Write)
            {
                _written = new(null);
            }

            foreach (var queue in Work.Each(_queues.Queues))
            {
                if (queue.Key.Own is null)
                {
                    Push(NextKind.Step, queue.Steps.First, queue);
                }
                else
                {
                    Push(NextKind.Kept, Head(queue, null), queue);
                }
            }

            foreach (var step in Work.Each(_oneByOne))
            {
                Push(NextKind.Step, step, null);

                foreach (var claim in run.ClaimsOf(step))
                {
                    if (_queues.Claims(claim.Tree) && _oneByOneTrees.Add(claim.Tree) && _queues.FoundOf(claim.Tree) is { } found)
                    {
                        Holds(claim.Tree, found, null, 0);
                    }
                }
            }

            foreach (var kind in Enum.GetValues<FlowClaimKind>())
            {
                Keep(_queues.FirstKeep(kind), kind);
            }

            _alone = NextAlone(null);

            while (_next.TryDequeue(out var next, out _))
            {
                // An alone step whose turn came before this one finds something running: it waits for quiet, and so does
                // every step after it.
                while (_alone is { } alone && _order.Compare(alone, next.Step) <= 0)
                {
                    if (room.Running > 0)
                    {
                        EndAt(alone, atIt: true);
                        return;
                    }

                    _alone = NextAlone(alone);
                }

                Take(next);

                if (QuietFrom is not null)
                {
                    return;
                }
            }

            if (_alone is { } last && room.Running > 0)
            {
                EndAt(last, atIt: true);
            }
        }

        /// <summary>Ends the walk at <paramref name="step"/>: it, where <paramref name="atIt"/> - where it does not start - and every step after it wait for the run to be quiet.</summary>
        private void EndAt(FlowInstance step, bool atIt)
        {
            QuietFrom = step;
            Barrier = atIt ? step : NextAlone(step);
        }

        /// <summary>Whether <paramref name="step"/> opens an agent and its pool has no seat for it as the walk begins.</summary>
        private bool WaitsForASeat(FlowInstance step) => run.CounterFull(step, room, out _) is FlowWaits.OpenAgents;

        /// <summary>The first ready alone step after <paramref name="after"/>, of those that do not wait for an agent's seat; the first of all where it is null.</summary>
        private FlowInstance? NextAlone(FlowInstance? after)
        {
            var queued = after is null ? _queues.Alone.First : _queues.Alone.After(after);

            foreach (var queue in Work.Each(_aloneSeated))
            {
                if ((after is null ? queue.Steps.First : queue.Steps.After(after)) is { } seated && (queued is null || _order.Compare(seated, queued) < 0))
                {
                    queued = seated;
                }
            }

            while (_aloneAt < _aloneOneByOne.Count && after is not null && _order.Compare(_aloneOneByOne[_aloneAt], after) <= 0)
            {
                _aloneAt++;
            }

            var oneByOne = after is null ? _aloneOneByOne.FirstOrDefault() : _aloneAt < _aloneOneByOne.Count ? _aloneOneByOne[_aloneAt] : null;
            return queued is null ? oneByOne : oneByOne is null || _order.Compare(queued, oneByOne) < 0 ? queued : oneByOne;
        }

        /// <summary>The step a queue that claims trees of their own looks at next after <paramref name="after"/>, as what runs holds its trees: one that waits behind a step that keeps its tree where the main tree is written by then is passed over.</summary>
        private FlowInstance? Head(FlowQueues<FlowInstance>.Queue queue, FlowInstance? after)
            => _written is { } written ? queue.Heads.FirstAfter(after, written.At)
                : after is null ? queue.Heads.First
                : queue.Heads.After(after);

        /// <summary>Puts what is to be taken at <paramref name="step"/>'s turn on the heap; nothing where it is null.</summary>
        private void Push(NextKind kind, FlowInstance? step, FlowQueues<FlowInstance>.Queue? queue, string? tree = null, int find = 0, FlowClaimKind claim = default, FlowInstance? from = null)
        {
            if (step is not null)
            {
                Work.Step();
                var next = new Next(kind, step, queue, tree, find, claim, from);
                _next.Enqueue(next, next);
            }
        }

        /// <summary>Takes <paramref name="next"/> at its turn.</summary>
        private void Take(Next next)
        {
            var step = next.Step;

            switch (next.Kind)
            {
                case NextKind.Step when next.Queue is null:
                    _ = Decide(step, run.ClaimsOf(step), null);
                    break;
                case NextKind.Step:
                    if (!Closed(next.Queue!) && GoesOn(step, next.Queue!))
                    {
                        Push(NextKind.Step, next.Queue!.Steps.After(step), next.Queue);
                    }

                    break;
                case NextKind.Kept:
                    if (Closed(next.Queue!))
                    {
                        break;
                    }

                    // Where the main tree came to be written since this was put, a step behind one that keeps its tree is
                    // passed over; where its tree was found again in this walk, what it lets start is put from there.
                    if (Head(next.Queue!, next.From) is var head && !ReferenceEquals(head, step))
                    {
                        Push(NextKind.Kept, head, next.Queue, from: next.From);
                    }
                    else if (_found.ContainsKey(_queues.WantOf(step)!.Tree!) || GoesOn(step, next.Queue!))
                    {
                        Push(NextKind.Kept, Head(next.Queue!, step), next.Queue, from: step);
                    }

                    break;
                case NextKind.Found:
                    if (!Closed(next.Queue!) && _found[next.Tree!].Find == next.Find)
                    {
                        _ = Decide(step, _queues.WantOf(step)!.Claims, next.Queue);
                    }

                    break;
                case NextKind.Keep:
                    var main = new FlowClaim(FlowClaims.Main, next.Claim);

                    if (FlowClaims.LevelOf(next.Claim) <= room.LevelOf(FlowClaims.Main))
                    {
                        // Held there already: a later step that holds it so holds nothing more.
                        break;
                    }

                    if (next.Find == 0 && _found.ContainsKey(next.Tree!))
                    {
                        // Its tree was found again before its turn: the steps it bars from there are put by that find.
                        Keep(_queues.KeepAfter(next.Claim, step), next.Claim);
                    }
                    else if (next.Find == 0 || _found[next.Tree!].Find == next.Find)
                    {
                        Raise(step, [main], starts: false);
                    }

                    break;
                default:
                    if (!_decided.ContainsKey(step) && (next.Find == 0 ? !_found.ContainsKey(next.Tree!) : _found[next.Tree!].Find == next.Find))
                    {
                        var was = room.LevelOf(next.Tree!);
                        room.Hold([new FlowClaim(next.Tree!, next.Claim)]);

                        if (room.LevelOf(next.Tree!) != was)
                        {
                            Lifted(next.Tree!, was, step);
                        }
                    }

                    break;
            }
        }

        /// <summary>Decides <paramref name="step"/> of <paramref name="queue"/>, and answers whether its queue goes on after it: it started, or met a claim of its own tree alone.</summary>
        private bool GoesOn(FlowInstance step, FlowQueues<FlowInstance>.Queue queue)
            => Decide(step, _queues.WantOf(step)!.Claims, queue) || !Closed(queue);

        /// <summary>Puts <paramref name="step"/>, the first step a tree bars that claims <paramref name="main"/> of the main tree as what runs holds its tree, on the heap; nothing where it is null.</summary>
        private void Keep(FlowInstance? step, FlowClaimKind main)
            => Push(NextKind.Keep, step, null, step is null ? null : _queues.WantOf(step)!.Tree, claim: main);

        /// <summary>
        /// Decides <paramref name="step"/>, of <paramref name="queue"/> where it stands in one, at its turn: it meets a claim
        /// and keeps all it claims, meets a full limit and keeps nothing, or starts. Answers whether it started.
        /// </summary>
        private bool Decide(FlowInstance step, IReadOnlyList<FlowClaim> claims, FlowQueues<FlowInstance>.Queue? queue)
        {
            var tree = queue is { Key.Own: not null } ? _queues.WantOf(step)!.Tree : null;

            if (room.Meets(claims))
            {
                // Where it meets a claim its queue's steps all make, every one of them after it meets it too.
                if (queue is not null && room.Meets(_queues.WantOf(step)!.Shared))
                {
                    Close(queue, null);
                }

                Say(step, [], [FlowWaits.Claim]);
                Raise(step, claims, starts: false);
                return false;
            }

            if (run.CounterFull(step, room, out var left) is { } counter)
            {
                if (queue is not null)
                {
                    Close(queue, counter);

                    // Its steps wait on the limit until the walk raises a tree they all claim so that their claim meets it -
                    // the main tree, for those with a tree of their own - whatever trees of their own they claim.
                    foreach (var claimed in _queues.WantOf(step)!.Shared)
                    {
                        if (!_dormantOn.TryGetValue(claimed.Tree, out var dormant))
                        {
                            _dormantOn[claimed.Tree] = dormant = [];
                        }

                        dormant.Add(queue);
                    }
                }

                Say(step, [], [counter]);
                return false;
            }

            // Every process it may take, decided as it starts and held until it ends: never one more taken as it runs, so no
            // step that holds some waits for another.
            step.Processes = Math.Min(run.ProcessesAskedBy(step), left);
            Say(step, claims, []);
            Raise(step, claims, starts: true, own: tree);

            if (step.Step.Alone == true)
            {
                EndAt(step, atIt: false);
            }

            return true;
        }

        /// <summary>Says what the walk decided of <paramref name="step"/>.</summary>
        private void Say(FlowInstance step, IReadOnlyList<FlowClaim> claims, IReadOnlyList<string> waitsOn)
        {
            var said = new Admission(step, claims, waitsOn);
            _decided[step] = said;
            Said.Add(said);
        }

        /// <summary>
        /// Holds <paramref name="claims"/> in the walk's room at <paramref name="step"/>'s turn - and where it
        /// <paramref name="starts"/>, has it run there - and acts on each tree it raised; a step that starts on
        /// <paramref name="own"/>, its tree of its own, has that tree found again from there whatever its level.
        /// </summary>
        private void Raise(FlowInstance step, IReadOnlyList<FlowClaim> claims, bool starts, string? own = null)
        {
            var trees = claims.Select(claim => claim.Tree).Distinct(StringComparer.Ordinal).Select(tree => (Tree: tree, Was: room.LevelOf(tree))).ToList();

            if (starts)
            {
                PutInRoom(room, run.ShareOf(step, [.. claims], runs: true), 1);
            }
            else
            {
                room.Hold(claims);
            }

            foreach (var (tree, was) in trees)
            {
                if (room.LevelOf(tree) != was)
                {
                    Lifted(tree, was, step);
                    Raised(tree, step);
                }
                else if (string.Equals(tree, own, StringComparison.Ordinal))
                {
                    Touch(tree, step);
                }
            }
        }

        /// <summary>
        /// Acts on <paramref name="tree"/> raised at <paramref name="step"/>'s turn: where it is the main tree and now written,
        /// that is the place a step behind one that keeps its tree is passed over from; each queue that waits whole on its limit
        /// and whose claim now meets the tree waits on that claim from its next step; and where steps claim it as their own,
        /// it is found again from there.
        /// </summary>
        private void Raised(string tree, FlowInstance step)
        {
            if (tree == FlowClaims.Main && _written is null && room.LevelOf(tree) == FlowTreeLevel.Write)
            {
                _written = new(step);

                foreach (var oneByOne in _oneByOneTrees)
                {
                    var found = _found.GetValueOrDefault(oneByOne);
                    Push(NextKind.Holds, _queues.KeepingAfter(oneByOne, Later(found.From, step)), null, oneByOne, found.Find, claim: FlowClaimKind.Write);
                }
            }

            if (_dormantOn.TryGetValue(tree, out var dormant))
            {
                foreach (var queue in dormant)
                {
                    if (_shut.TryGetValue(queue, out var shut) && shut is { Closed: true, Dormant: { } word } && room.Meets(_queues.WantOf(queue.Steps.First!)!.Shared))
                    {
                        // Its steps up to here keep the limit's word: the claim it waits on from here holds them no more.
                        _shut[queue] = new(Closed: false, Dormant: null, ReopenedAt: step, Before: word);
                        Push(NextKind.Step, queue.Steps.After(step), queue);
                    }
                }
            }

            if (_queues.Claims(tree))
            {
                Touch(tree, step);
            }
        }

        /// <summary>Finds again what <paramref name="tree"/> lets start after <paramref name="from"/> as the walk holds it, in the place of what was found before.</summary>
        private void Touch(string tree, FlowInstance? from)
        {
            var find = ++_finds;
            var heads = _queues.HeadsAfter(tree, room.LevelOf(tree), from);
            _found[tree] = new(find, from);

            if (!_marks.TryGetValue(tree, out var marks))
            {
                _marks[tree] = marks = new(room.LevelOf(tree));
            }

            (marks.Whole, marks.Shared) = (Earlier(marks.Whole, heads.Whole), Earlier(marks.Shared, heads.Shared));

            // A find holds its tree - the walk raised it or started a step on it - and on a tree held the
            // first step of each queue that writes it keeps it from every step after it, counted or not: so no step a find
            // lets start stands behind one that keeps the tree by the main tree (FlowTreeHead.Behind), and none is passed
            // over for the main tree written.
            foreach (var head in heads.Heads)
            {
                Push(NextKind.Found, head.Step, _queues.QueueOf(head.Step), tree, find);
            }

            foreach (var (step, main) in heads.Keeps)
            {
                Push(NextKind.Keep, step, null, tree, find, claim: main);
            }

            if (_oneByOneTrees.Contains(tree))
            {
                Holds(tree, heads, from, find);
            }
        }

        /// <summary>
        /// Puts on the heap where the steps of <paramref name="tree"/> that its heads count as holding it - the first that
        /// writes it, the first that reads it, and, once the main tree is written, the first that keeps it by the main tree -
        /// hold it, for the steps asked one by one that claim it.
        /// </summary>
        private void Holds(string tree, FlowTreeHeads<FlowInstance> heads, FlowInstance? from, int find)
        {
            Push(NextKind.Holds, heads.Whole, null, tree, find, claim: FlowClaimKind.Write);
            Push(NextKind.Holds, heads.Shared, null, tree, find, claim: FlowClaimKind.Read);

            if (_written is { } written)
            {
                Push(NextKind.Holds, _queues.KeepingAfter(tree, Later(from, written.At)), null, tree, find, claim: FlowClaimKind.Write);
            }
        }

        /// <summary>Marks <paramref name="tree"/> raised from <paramref name="was"/> at <paramref name="step"/>'s turn: each level it reached there for the first time in the walk is held from that turn on.</summary>
        private void Lifted(string tree, FlowTreeLevel was, FlowInstance step)
        {
            if (!_marks.TryGetValue(tree, out var marks))
            {
                _marks[tree] = marks = new(was);
            }

            for (var level = was + 1; level <= room.LevelOf(tree); level++)
            {
                marks.FirstAt[(int)level] ??= step;
            }
        }

        /// <summary>The earlier of two places in the order, null standing after every step; null where both are.</summary>
        private FlowInstance? Earlier(FlowInstance? one, FlowInstance? other)
            => one is null ? other
                : other is null || _order.Compare(one, other) < 0 ? one
                : other;

        /// <summary>The later of two places in the order, null standing before every step; null where both are.</summary>
        private FlowInstance? Later(FlowInstance? one, FlowInstance? other)
            => one is null ? other
                : other is null || _order.Compare(one, other) > 0 ? one
                : other;

        /// <summary>One thing the walk takes at a step's turn.</summary>
        /// <param name="Kind">What it is.</param>
        /// <param name="Step">The step.</param>
        /// <param name="Queue">The queue it is of, where it is a step to decide of one.</param>
        /// <param name="Tree">The tree it was found on.</param>
        /// <param name="Find">The find of that tree it is of; 0 for what runs holds of it.</param>
        /// <param name="Claim">What it holds, where it holds a tree.</param>
        /// <param name="From">Where its queue's look at what runs lets start stood as it was put; null for the walk's start.</param>
        private readonly record struct Next(NextKind Kind, FlowInstance Step, FlowQueues<FlowInstance>.Queue? Queue, string? Tree, int Find, FlowClaimKind Claim, FlowInstance? From);

        /// <summary>
        /// A queue the walk closed: on a claim, or, where <paramref name="Dormant"/> names it, on its full limit - and, where it
        /// opened it again, from which step, and what its steps up to that one wait on. The walk opens a queue again once at
        /// most: from there its next step meets the claim that opened it, and closes it on that claim - so every step past it
        /// waits on a claim (<see cref="QueueWord"/>).
        /// </summary>
        /// <param name="Closed">Whether it is closed now.</param>
        /// <param name="Dormant">The word of the limit it waits on, where it is closed on that; null for a claim.</param>
        /// <param name="ReopenedAt">The step whose claim opened it again; null where none did.</param>
        /// <param name="Before">The word of the limit its steps up to <paramref name="ReopenedAt"/> wait on; null where it was not opened again.</param>
        private readonly record struct Shut(bool Closed, string? Dormant, FlowInstance? ReopenedAt = null, string? Before = null);

        /// <summary>What the steps of a queue the walk did not decide wait on, where they do not wait for quiet.</summary>
        /// <param name="Word">The word of those up to <paramref name="ReopenedAt"/>, itself among them, or of all where it is null; those past it wait on a claim.</param>
        /// <param name="ReopenedAt">The step whose claim opened the queue again; null where none did.</param>
        private readonly record struct QueueWord(string Word, FlowInstance? ReopenedAt = null);

        /// <summary>Where the main tree came to be written in the walk.</summary>
        /// <param name="At">The step whose claim raised it to written, the steps after it finding it so; null where it was held for writing as the walk began, before every step.</param>
        private readonly record struct Written(FlowInstance? At);

        /// <summary>What the walk did to one tree: how much of it was held as it began, the first turn it held each level at from there, and the first step of a find of it that holds it for writing and for reading.</summary>
        /// <param name="start">How much of it was held as the walk began.</param>
        private sealed class Marks(FlowTreeLevel start)
        {
            /// <summary>How much of it was held as the walk began.</summary>
            public FlowTreeLevel Start { get; } = start;

            /// <summary>Of each level, by its number, the step at whose turn the walk first held the tree at it or above; null where it did not.</summary>
            public FlowInstance?[] FirstAt { get; } = new FlowInstance?[Enum.GetValues<FlowTreeLevel>().Length];

            /// <summary>The first step of a find of it that holds it for writing, whether it starts or waits (<see cref="FlowTreeHeads{T}.Whole"/>); null for none.</summary>
            public FlowInstance? Whole { get; set; }

            /// <summary>The first step of a find of it that holds it for reading, whether it starts or waits (<see cref="FlowTreeHeads{T}.Shared"/>); null for none.</summary>
            public FlowInstance? Shared { get; set; }
        }

        /// <summary>A tree the walk found again: which find, and the step it was found from.</summary>
        /// <param name="Find">The find.</param>
        /// <param name="From">The step it was found from; null for the walk's start.</param>
        private readonly record struct Found(int Find, FlowInstance? From);
    }
}
