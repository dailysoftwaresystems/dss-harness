namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which queue a step ready to start stands in: the steps that want the same room of all there is - the same claims on the
/// trees every step of it claims alike, the same kind of claim on a tree of its own, the same limit of the same pool, and
/// whether it runs alone. What one of them meets of that room, every one after it in the same walk meets too.
/// </summary>
/// <param name="Shared">The claims on the trees every step of the queue claims alike, each as <c>tree:kind</c>, in one order, joined.</param>
/// <param name="Own">What its steps want of a tree of their own - an agent's, a target's - where they claim one; null where none.</param>
/// <param name="Limit">The limit its steps count against; null where none.</param>
/// <param name="Pool">The use whose limit that is; null for the run's own.</param>
/// <param name="Alone">Whether its steps run alone (<see cref="WorkflowStep.Alone"/>).</param>
internal sealed record FlowQueueKey(string Shared, FlowTreeRoom? Own, FlowUseKey? Limit, object? Pool, bool Alone)
{
    /// <summary>
    /// What its steps want of a tree of their own where a step of it the walk did not decide is told per step: its steps
    /// claim one and count against a limit, so of the queue closed on that limit a step whose claim meets its own tree at
    /// its turn waits on a claim, as the place of that tree says it once for every step past it (<see cref="FlowWaitTurn.OfTree"/>,
    /// <see cref="FlowStepRecord.OwnTree"/>); null where its steps are told by the
    /// queue's word alone. The one rule of which queues' steps are so told, read by the walk that tells them and by what
    /// the schedule says of each step.
    /// </summary>
    public FlowTreeRoom? ToldPerStep => Limit is null ? null : Own;

    /// <summary>
    /// Whether its steps run alone and open an agent: while their pool has no seat, a quiet run frees none - another step's
    /// work does, a deletion's above all - so they let nothing wait for them until one is free.
    /// </summary>
    public bool AloneForASeat => Alone && Limit is FlowUseKey.MaxOpenAgents;
}

/// <summary>What one step ready to start wants of the room: its queue, the tree of its own, and every claim it takes as it starts.</summary>
/// <param name="Key">Its queue.</param>
/// <param name="Tree">The tree of its own; null where it claims none.</param>
/// <param name="Claims">What it claims as it starts.</param>
internal sealed record FlowWant(FlowQueueKey Key, string? Tree, IReadOnlyList<FlowClaim> Claims)
{
    /// <summary>What it claims of the trees every step of its queue claims alike: every claim but those of its tree of its own.</summary>
    public IReadOnlyList<FlowClaim> Shared => Tree is null ? Claims : [.. Claims.Where(claim => claim.Tree != Tree)];

    /// <summary>
    /// What a step that claims <paramref name="claims"/>, counts against <paramref name="limit"/> of <paramref name="pool"/>
    /// and runs alone or not wants: a tree is its own where it is the one tree other than the main tree it claims, at the
    /// highest of what it claims of it; every other claim stands in its queue's key by its tree's name.
    /// </summary>
    /// <param name="claims">What the step claims as it starts.</param>
    /// <param name="limit">The limit it counts against; null where none.</param>
    /// <param name="pool">The use whose limit that is; null for the run's own.</param>
    /// <param name="alone">Whether it runs alone.</param>
    public static FlowWant Of(IReadOnlyList<FlowClaim> claims, FlowUseKey? limit, object? pool, bool alone)
    {
        ArgumentNullException.ThrowIfNull(claims);

        var others = claims.Select(claim => claim.Tree).Where(tree => tree != FlowClaims.Main).Distinct(StringComparer.Ordinal).ToList();
        var tree = others is [{ } one] ? one : null;
        FlowTreeRoom? own = tree is null
            ? null
            : new FlowTreeRoom(Highest(claims.Where(claim => claim.Tree == tree))!.Value, limit is not null, Highest(claims.Where(claim => claim.Tree == FlowClaims.Main)));
        var shared = string.Join(
            '|',
            claims.Where(claim => claim.Tree != tree)
                .Select(claim => $"{claim.Tree}:{claim.Kind}")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));

        return new(new FlowQueueKey(shared, own, limit, pool, alone), tree, claims);

        static FlowClaimKind? Highest(IEnumerable<FlowClaim> of)
            => of.Select(claim => (FlowClaimKind?)claim.Kind).MaxBy(kind => FlowClaims.LevelOf(kind!.Value));
    }
}

/// <summary>
/// The steps of a run ready to start - nothing holds them but room - kept by the queue each stands in (<see cref="FlowQueueKey"/>),
/// each queue in admission's order, so a walk looks at the first of each queue and never at the steps behind it. Of the
/// steps that claim a tree of their own, a queue holds as walkable only the ones that tree lets start next (<see cref="FlowTree.HeadsOf"/>),
/// each with the step before it that keeps the tree where the main tree is written; and for each claim of the main tree,
/// the first step a tree bars that makes it is kept (<see cref="FirstKeep"/>), for a barred step keeps it from there. A tree's
/// part is found again as its steps or its level change - as many looks as it has queues - so a step put or taken out costs
/// the queues of its tree, never the steps that wait (<see cref="Work.Step"/>). A step its class's word holds is parked in its
/// queue (<see cref="Put"/>): it keeps its queue's number and what it wants, and stands in no queue's steps and on no tree, so
/// no walk looks at it and it bars no step. The steps a plan update's hold covers are kept in a store of their own beside the
/// run's, numbered by it (<see cref="NumberOf"/>), which the
/// walk takes while the hold stands: so the hold holds every other step whole, and none is moved as it turns.
/// </summary>
/// <typeparam name="T">A step.</typeparam>
internal sealed class FlowQueues<T>
    where T : class
{
    private readonly IComparer<T> _order;
    private readonly Func<string, FlowTreeLevel> _levelOf;
    private readonly Dictionary<FlowQueueKey, Queue> _queues = [];
    private readonly Dictionary<string, Tree> _trees = new(StringComparer.Ordinal);
    private readonly Dictionary<T, FlowWant> _wants = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FlowClaimKind, Ranked<T>> _keeps = [];

    /// <summary>The steps kept parked in their queue (<see cref="Put"/>): numbered, and in no queue's steps and on no tree.</summary>
    private readonly HashSet<T> _parked = new(ReferenceEqualityComparer.Instance);

    /// <summary>The number each queue was given as it was first met, kept as its steps come and go, so a queue keeps its number for as long as the run is driven.</summary>
    private readonly Dictionary<FlowQueueKey, int> _numbers = [];

    /// <summary>Every number given a queue.</summary>
    private readonly HashSet<int> _numbered = [];

    /// <summary>The highest number given a queue, or that the run's records named before: the next new one is past it.</summary>
    private int _last;

    /// <summary>Every step kept that keeps its tree by the main tree (<see cref="FlowTreeRoom.KeepsByTheMainTree"/>), whatever its tree, in order.</summary>
    private readonly Ranked<T> _keeping;

    /// <summary>The trees whose steps, or what runs holds of them, changed since they were last taken (<see cref="TakeTreesTurned"/>).</summary>
    private readonly HashSet<string> _treesTurned = new(StringComparer.Ordinal);

    /// <summary>The store whose numbers this one's queues take, every step of this one kept there first; null where this one gives them.</summary>
    private readonly FlowQueues<T>? _numberedBy;

    /// <summary>A store of no step.</summary>
    /// <param name="order">The order admission takes steps in: whole, and the same for a step for as long as it is held.</param>
    /// <param name="levelOf">How much of a tree is held by what runs, as the run keeps it.</param>
    /// <param name="numberedBy">
    /// The store whose numbers its queues take (<see cref="NumberOf"/>): every step put in this one is kept in that one first,
    /// so a step stands in a queue of one number in both, as the run's records name it; null where this store gives them.
    /// </param>
    public FlowQueues(IComparer<T> order, Func<string, FlowTreeLevel> levelOf, FlowQueues<T>? numberedBy = null)
    {
        _order = order;
        _levelOf = levelOf;
        _numberedBy = numberedBy;
        Alone = new(order);
        _keeping = new(order);

        foreach (var kind in Enum.GetValues<FlowClaimKind>())
        {
            _keeps[kind] = new(order);
        }
    }

    /// <summary>How many steps are kept, parked ones among them.</summary>
    public int Count => _wants.Count;

    /// <summary>How many steps are kept parked in their queue (<see cref="Put"/>).</summary>
    public int ParkedCount => _parked.Count;

    /// <summary>The queues that hold a step.</summary>
    public IReadOnlyCollection<Queue> Queues => _queues.Values;

    /// <summary>Every step kept that runs alone, in order, save those that open an agent: they stand in their queues alone (<see cref="FlowQueueKey.AloneForASeat"/>).</summary>
    public Ranked<T> Alone { get; }

    /// <summary>Every step kept, parked ones among them, in no order: for what goes through every step that waits - a test's look, a session's last walk.</summary>
    public IEnumerable<T> All => _wants.Keys;

    /// <summary>
    /// The number of the queue <paramref name="step"/> stands in (<see cref="FlowStepRecord.Queue"/>), from 1; null where it is
    /// not kept. A queue's number is given as it is first met and kept for as long as the run is driven, its steps gone or not.
    /// </summary>
    /// <param name="step">A step.</param>
    public int? NumberOf(T step) => _wants.TryGetValue(step, out var want) ? NumberOfKey(want.Key) : null;

    /// <summary>The number of the queue of <paramref name="key"/>, given by this store or by the one it takes its numbers from.</summary>
    private int NumberOfKey(FlowQueueKey key) => _numberedBy is { } numbered ? numbered._numbers[key] : _numbers[key];

    /// <summary>Has every number given a queue from now on past <paramref name="last"/>: the highest the run's records named, as a session takes the run up.</summary>
    /// <param name="last">The highest number the records named; 0 for none.</param>
    public void NumberFrom(int last) => _last = Math.Max(_last, last);

    /// <summary>Whether <paramref name="step"/> is kept parked in its queue (<see cref="Put"/>).</summary>
    /// <param name="step">A step.</param>
    public bool IsParked(T step) => _parked.Contains(step);

    /// <summary>What <paramref name="step"/> wants, as it was put; null where it is not kept.</summary>
    /// <param name="step">A step.</param>
    public FlowWant? WantOf(T step) => _wants.GetValueOrDefault(step);

    /// <summary>The queue <paramref name="step"/> stands in; null where it is not kept, or kept parked.</summary>
    /// <param name="step">A step.</param>
    public Queue? QueueOf(T step) => _wants.TryGetValue(step, out var want) && !_parked.Contains(step) ? _queues[want.Key] : null;

    /// <summary>The first step a tree bars that claims <paramref name="main"/> of the main tree, as the trees are held by what runs; null where none does.</summary>
    /// <param name="main">A claim of the main tree.</param>
    public T? FirstKeep(FlowClaimKind main) => _keeps[main].First;

    /// <summary>The first step after <paramref name="step"/> a tree bars that claims <paramref name="main"/> of the main tree, as the trees are held by what runs; null where none does.</summary>
    /// <param name="main">A claim of the main tree.</param>
    /// <param name="step">A place in the order.</param>
    public T? KeepAfter(FlowClaimKind main, T step) => _keeps[main].After(step);

    /// <summary>What <paramref name="tree"/> lets start next as what runs holds it, as last found (<see cref="FlowTree.HeadsOf"/>); null where no step kept claims it as its own.</summary>
    /// <param name="tree">A tree.</param>
    public FlowTreeHeads<T>? FoundOf(string tree)
    {
        Work.Step();
        return _trees.TryGetValue(tree, out var held) ? held.Found : null;
    }

    /// <summary>
    /// The first step kept after <paramref name="from"/> that claims <paramref name="tree"/> as its own and keeps it by the
    /// main tree (<see cref="FlowTreeRoom.KeepsByTheMainTree"/>): where the main tree is written by its turn, it waits on a
    /// claim and holds the tree for writing. Null where none does; <paramref name="from"/> null for the first of all.
    /// </summary>
    /// <param name="tree">A tree.</param>
    /// <param name="from">A place in the order; null for the first of all.</param>
    public T? KeepingAfter(string tree, T? from)
    {
        Work.Step();

        return !_trees.TryGetValue(tree, out var held) ? null
            : from is null ? held.Keeping.First
            : held.Keeping.After(from);
    }

    /// <summary>
    /// What may start next on <paramref name="tree"/> once it is held at <paramref name="level"/>, after <paramref name="from"/>:
    /// for a walk that raised it past what runs holds.
    /// </summary>
    /// <param name="tree">A tree a step kept claims as its own.</param>
    /// <param name="level">How much of it the walk holds there.</param>
    /// <param name="from">The step the walk stands at; null as it begins.</param>
    public FlowTreeHeads<T> HeadsAfter(string tree, FlowTreeLevel level, T? from)
    {
        Work.Step();

        return _trees.TryGetValue(tree, out var held)
            ? FlowTree.HeadsOf(level, [.. held.Queues.Values], [held.Keeping], _order, from)
            : new([], []);
    }

    /// <summary>Whether a step kept claims <paramref name="tree"/> as its own.</summary>
    /// <param name="tree">A tree.</param>
    public bool Claims(string tree) => _trees.ContainsKey(tree);

    /// <summary>The steps kept that claim <paramref name="tree"/> as their own, by the queue each stands in, each in order; none where no step kept does.</summary>
    /// <param name="tree">A tree.</param>
    public IEnumerable<(FlowQueueKey Key, Ranked<T> Steps)> QueuesOn(string tree)
    {
        Work.Step();
        return _trees.TryGetValue(tree, out var held) ? held.Queues.Select(queue => (queue.Key, queue.Value.Ready)) : [];
    }

    /// <summary>The first step kept after <paramref name="from"/>, whatever its tree, that keeps its tree by the main tree (<see cref="FlowTreeRoom.KeepsByTheMainTree"/>); the first of all where <paramref name="from"/> is null; null where none does.</summary>
    /// <param name="from">A place in the order; null for the first of all.</param>
    public T? KeepingAfter(T? from) => from is null ? _keeping.First : _keeping.After(from);

    /// <summary>
    /// The trees whose steps, or what runs holds of them, changed since this was last asked - a step that claims one as its
    /// own was put or let go, or its level turned - each once; none are kept after. Costs those trees.
    /// </summary>
    public IReadOnlyList<string> TakeTreesTurned()
    {
        var turned = Work.Each(_treesTurned).ToList();
        _treesTurned.Clear();
        return turned;
    }

    /// <summary>
    /// Keeps <paramref name="step"/>, ready to start, as wanting <paramref name="want"/>, in the place of what it wanted before.
    /// A queue met for the first time is given a number (<see cref="NumberOf"/>): <paramref name="named"/>, where the step's
    /// record named it as the run was taken up and no other queue has it, so the records say the queue as they said it; else
    /// the next past every number given or named; in a store numbered by another, that one's. Where it is
    /// <paramref name="parked"/> - its own causes hold it on nothing, and its class's word does - it keeps that number and what it wants, and stands in no queue's steps and
    /// on no tree: no walk looks at it, it bars no step and keeps no tree, and it costs no tree a find.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="want">What it wants.</param>
    /// <param name="named">The number of the queue the step's record named as the run was taken up; null for none.</param>
    /// <param name="parked">Whether it is parked in its queue.</param>
    public void Put(T step, FlowWant want, int? named = null, bool parked = false)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(want);
        Work.Step();
        Remove(step);
        _wants[step] = want;

        if (_numberedBy is null && !_numbers.ContainsKey(want.Key))
        {
            var number = named is { } given && given > 0 && !_numbered.Contains(given) ? given : ++_last;
            _last = Math.Max(_last, number);
            _numbers[want.Key] = number;
            _ = _numbered.Add(number);
        }

        if (parked)
        {
            _ = _parked.Add(step);
            return;
        }

        if (!_queues.TryGetValue(want.Key, out var queue))
        {
            _queues[want.Key] = queue = new Queue(want.Key, NumberOfKey(want.Key), _order);
        }

        _ = queue.Steps.Add(step);

        if (want.Key is { Alone: true, AloneForASeat: false })
        {
            _ = Alone.Add(step);
        }

        if (want.Tree is not { } name)
        {
            _ = queue.Heads.Add(step);
            return;
        }

        if (!_trees.TryGetValue(name, out var tree))
        {
            _trees[name] = tree = new Tree(_levelOf(name), _order);
        }

        if (!tree.Queues.TryGetValue(want.Key, out var steps))
        {
            tree.Queues[want.Key] = steps = new FlowTreeQueue<T>(want.Key.Own!.Value, _order);
            tree.Of[steps] = queue;
        }

        _ = steps.Ready.Add(step);

        if (steps.Room.KeepsByTheMainTree)
        {
            _ = tree.Keeping.Add(step);
            _ = _keeping.Add(step);
        }

        _ = _treesTurned.Add(name);
        Found(tree);
    }

    /// <summary>Lets <paramref name="step"/> go: it is no longer ready to start, or it is gone.</summary>
    /// <param name="step">The step.</param>
    public void Remove(T step)
    {
        Work.Step();

        if (!_wants.Remove(step, out var want) || _parked.Remove(step))
        {
            return;
        }

        var queue = _queues[want.Key];
        _ = queue.Steps.Remove(step);
        _ = Alone.Remove(step);

        if (want.Tree is { } name)
        {
            var tree = _trees[name];
            var steps = tree.Queues[want.Key];
            _ = steps.Ready.Remove(step);
            _ = tree.Keeping.Remove(step);
            _ = _keeping.Remove(step);
            _ = _treesTurned.Add(name);

            // Found again while the emptied queue still stands, so what was found of it is given back first.
            Found(tree);

            if (steps.Ready.Count == 0)
            {
                _ = tree.Queues.Remove(want.Key);
                _ = tree.Of.Remove(steps);
            }

            if (tree.Queues.Count == 0)
            {
                _ = _trees.Remove(name);
            }
        }
        else
        {
            _ = queue.Heads.Remove(step);
        }

        if (queue.Steps.Count == 0)
        {
            _ = _queues.Remove(want.Key);
        }
    }

    /// <summary>Told as what runs holds of <paramref name="tree"/> may have changed: where a step kept claims it as its own and its level is another, what it lets start is found again.</summary>
    /// <param name="tree">A tree.</param>
    public void Turned(string tree)
    {
        Work.Step();

        if (_trees.TryGetValue(tree, out var held) && _levelOf(tree) is var level && level != held.Level)
        {
            held.Level = level;
            _ = _treesTurned.Add(tree);
            Found(held);
        }
    }

    /// <summary>Finds again what <paramref name="tree"/> lets start next and where the steps it bars keep the main tree, in the place of what was found before.</summary>
    private void Found(Tree tree)
    {
        foreach (var head in tree.Found.Heads)
        {
            _ = tree.Of[head.Queue].Heads.Remove(head.Step);
        }

        foreach (var (step, main) in tree.Found.Keeps)
        {
            _ = _keeps[main].Remove(step);
        }

        tree.Found = tree.Queues.Count == 0
            ? new([], [])
            : FlowTree.HeadsOf(tree.Level, [.. tree.Queues.Values], [tree.Keeping], _order);

        foreach (var head in tree.Found.Heads)
        {
            _ = tree.Of[head.Queue].Heads.Add(head.Step, head.Behind);
        }

        foreach (var (step, main) in tree.Found.Keeps)
        {
            _ = _keeps[main].Add(step);
        }
    }

    /// <summary>
    /// The steps of one queue: all of them in order, and the ones a walk may look at - each that claims no tree of its own,
    /// and each its tree lets start next, keeping the step before it that keeps the tree where the main tree is written.
    /// </summary>
    /// <param name="key">What its steps want.</param>
    /// <param name="number">Its number (<see cref="NumberOf"/>).</param>
    /// <param name="order">The order admission takes steps in.</param>
    internal sealed class Queue(FlowQueueKey key, int number, IComparer<T> order)
    {
        /// <summary>What its steps want.</summary>
        public FlowQueueKey Key { get; } = key;

        /// <summary>Its number, which the run's records name it by (<see cref="FlowStepRecord.Queue"/>).</summary>
        public int Number { get; } = number;

        /// <summary>All its steps.</summary>
        public Ranked<T> Steps { get; } = new(order);

        /// <summary>The steps a walk may look at, each keeping the last step before it that keeps its tree where the main tree is written.</summary>
        public Ranked<T> Heads { get; } = new(order);
    }

    /// <summary>The steps kept that claim one tree as their own, by queue, and what the tree lets start.</summary>
    /// <param name="level">How much of it what runs holds.</param>
    /// <param name="order">The order admission takes steps in.</param>
    private sealed class Tree(FlowTreeLevel level, IComparer<T> order)
    {
        /// <summary>How much of it what runs holds.</summary>
        public FlowTreeLevel Level { get; set; } = level;

        /// <summary>Its steps, by the queue each stands in.</summary>
        public Dictionary<FlowQueueKey, FlowTreeQueue<T>> Queues { get; } = [];

        /// <summary>The queue each of <see cref="Queues"/> stands for.</summary>
        public Dictionary<FlowTreeQueue<T>, Queue> Of { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Its steps that keep it by the main tree (<see cref="FlowTreeRoom.KeepsByTheMainTree"/>).</summary>
        public Ranked<T> Keeping { get; } = new(order);

        /// <summary>What it lets start next, as last found.</summary>
        public FlowTreeHeads<T> Found { get; set; } = new([], []);
    }
}
