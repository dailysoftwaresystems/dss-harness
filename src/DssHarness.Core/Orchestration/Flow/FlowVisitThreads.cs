namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Each thread of a reason step's visits that began, kept as the run goes on: the visits of one step of a work item
/// (<see cref="FlowInstance.VisitedStep"/>) - within the recovery, those for one failure or one issue apart
/// (<see cref="FlowRecoveryThread"/>) - each by its id and the agent it works in, in the order the run made them
/// (<see cref="FlowInstance.MadeAt"/>). What a visit is handed of the visits before it (<see cref="Before"/>) is a view of its
/// thread as it stands, made in one look: no list of every earlier visit is built for a round, so a step that goes on over
/// many rounds is handed them in work that grows with the rounds alone. The one owner of which visits are a visit's
/// earlier ones - the ones it hands, and whether an instance is one of them (<see cref="IsBefore"/>) - of what the session
/// keeps read of each thread (<see cref="FlowVisitsRead"/>), made anew with the engine, so a resume reads each visit once,
/// and of the agent a step that goes on with its own work keeps over every visit of its declaration (<see cref="AgentOf"/>),
/// found in one look however many visits came before. Told of each instance as it changes through the run's one door
/// (<see cref="FlowRunKept.Turned"/>) and of each the run takes back (<see cref="Forget"/>); one that began is put in its
/// thread as a visit is next handed its earlier ones, when the thread it stands in and the agent it works in are settled.
/// </summary>
/// <param name="threadOf">The thread of the recovery's work an instance stands in; null outside every visit of it.</param>
/// <param name="worksIn">The agent an instance works in; null for none.</param>
internal sealed class FlowVisitThreads(Func<FlowInstance, FlowRecoveryThread?> threadOf, Func<FlowInstance, string?> worksIn)
{
    /// <summary>Each thread, by the step of a work item and the thread of the recovery's work its visits stand in.</summary>
    private readonly Dictionary<(object Step, FlowRecoveryThread? Thread), VisitThread> _threads = [];

    /// <summary>The thread each visit put in one stands in.</summary>
    private readonly Dictionary<FlowInstance, VisitThread> _put = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The visits that made an agent (<see cref="FlowInstance.Made"/>), by the declared step they are visits of - whatever
    /// scope each stands in - and the thread of the recovery's work they stand in, in the order the run made them, each by
    /// the agent it made (<see cref="AgentOf"/>).
    /// </summary>
    private readonly Dictionary<(FlowScope.Placed Place, FlowRecoveryThread? Thread), VisitThread> _agents = [];

    /// <summary>The declaration's visits each visit put among them stands in (<see cref="_agents"/>).</summary>
    private readonly Dictionary<FlowInstance, VisitThread> _agentPut = new(ReferenceEqualityComparer.Instance);

    /// <summary>The visits that began and are not put in their thread yet, in the order they were told; one taken back since is passed by.</summary>
    private readonly List<FlowInstance> _began = [];

    /// <summary>The visits of <see cref="_began"/> still owed their place.</summary>
    private readonly HashSet<FlowInstance> _owed = new(ReferenceEqualityComparer.Instance);

    /// <summary>Told as anything of <paramref name="instance"/> changed: a reason step's visit that began is owed its place in its thread, once.</summary>
    /// <param name="instance">An instance of the run.</param>
    public void Turned(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        if (instance is { StartedAt: not null, Step.Type: "reason", DeclaredScope: not null } && !_put.ContainsKey(instance) && _owed.Add(instance))
        {
            _began.Add(instance);
        }
    }

    /// <summary>Lets go of <paramref name="gone"/>, instances the run took back: each taken out of its thread, or owed a place no more.</summary>
    /// <param name="gone">The instances.</param>
    public void Forget(IEnumerable<FlowInstance> gone)
    {
        ArgumentNullException.ThrowIfNull(gone);

        foreach (var instance in gone)
        {
            _ = _owed.Remove(instance);

            if (_put.Remove(instance, out var thread))
            {
                thread.TakeOut(instance.MadeAt);
            }

            if (_agentPut.Remove(instance, out var visits))
            {
                visits.TakeOut(instance.MadeAt);
            }
        }
    }

    /// <summary>
    /// The visits of <paramref name="instance"/>'s thread the run made before it, oldest first, each a reason step that began,
    /// with what the session keeps read of the thread (<see cref="FlowEarlierVisits"/>) - its first visit's holding none, but
    /// what the session keeps of the thread all the same, so a part each ask of its own work changes is kept from one ask to
    /// the next (<see cref="FlowEarlierVisits.Kept"/>); <see cref="FlowEarlierVisits.None"/> where it stands in no thread yet.
    /// A view of the thread as it stands, which nothing the run does after changes.
    /// </summary>
    /// <param name="instance">A reason step's instance.</param>
    public FlowEarlierVisits Before(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        Settle();
        Work.Step();

        return _threads.TryGetValue((instance.VisitedStep, threadOf(instance)), out var thread) ? thread.Before(instance.MadeAt) : FlowEarlierVisits.None;
    }

    /// <summary>
    /// Whether <paramref name="source"/> is one of <paramref name="instance"/>'s earlier visits, as <see cref="Before"/> hands
    /// them: put in the thread <paramref name="instance"/> stands in, and made by the run before it - one look, so a list of
    /// what a visit works from leaves out what the view of its thread holds, and no visit is named twice or by neither.
    /// </summary>
    /// <param name="source">An instance a visit works from or goes on with.</param>
    /// <param name="instance">A reason step's instance.</param>
    public bool IsBefore(FlowInstance source, FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(instance);

        Settle();

        return source.MadeAt < instance.MadeAt
            && _put.TryGetValue(source, out var thread)
            && _threads.TryGetValue((instance.VisitedStep, threadOf(instance)), out var asking)
            && ReferenceEquals(thread, asking);
    }

    /// <summary>
    /// The agent the earliest visit the run made of <paramref name="instance"/>'s declared step made - whatever scope each
    /// visit stands in, and within the recovery of the visits that take the same thing (<see cref="FlowRecoveryThread"/>) -
    /// other than <paramref name="instance"/> itself: the one agent a reason step that goes on with its own work keeps over
    /// every visit of its declaration, asked as a visit starts with none of its own; null where no other visit made one.
    /// One look, however many visits came before; <paramref name="instance"/> itself is left owed its place, for the agent
    /// it makes and works in is settled only after it asks.
    /// </summary>
    /// <param name="instance">A reason step's instance, as it starts.</param>
    public string? AgentOf(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        Settle(asking: instance);
        Work.Step();

        return _agents.TryGetValue((instance.Place, threadOf(instance)), out var visits) ? visits.First : null;
    }

    /// <summary>
    /// Puts each visit owed its place in its thread, in the order the run made them, by the agent it works in as it stands
    /// now - and, where it made one, among its declaration's visits by that agent (<see cref="AgentOf"/>): each once over
    /// the run.
    /// The visit <paramref name="asking"/> stays owed its place where it was.
    /// </summary>
    /// <param name="asking">A visit that asks before the agent it works in is settled; null for none.</param>
    private void Settle(FlowInstance? asking = null)
    {
        if (_began.Count == 0)
        {
            return;
        }

        var stays = false;

        foreach (var instance in Work.Each(_began.OrderBy(began => began.MadeAt)))
        {
            if (ReferenceEquals(instance, asking))
            {
                stays = _owed.Contains(instance);
                continue;
            }

            if (!_owed.Remove(instance))
            {
                continue;
            }

            var key = (instance.VisitedStep, threadOf(instance));

            if (!_threads.TryGetValue(key, out var thread))
            {
                _threads.Add(key, thread = new VisitThread());
            }

            var visit = new FlowWorkedFrom(instance.Id, worksIn(instance));

            thread.Put(instance.MadeAt, visit);
            _put.Add(instance, thread);

            if (instance.Made is { } made)
            {
                var declared = (instance.Place, threadOf(instance));

                if (!_agents.TryGetValue(declared, out var visits))
                {
                    _agents.Add(declared, visits = new VisitThread());
                }

                visits.Put(instance.MadeAt, new FlowWorkedFrom(instance.Id, made));
                _agentPut.Add(instance, visits);
            }
        }

        _began.Clear();

        if (stays)
        {
            _began.Add(asking!);
        }
    }

    /// <summary>
    /// One thread's visits, by where the run made each: held in an array that only grows at its end in place, and is made
    /// anew for any other change, so a view handed out (<see cref="Visits"/>) reads the entries it was made over for ever,
    /// on whatever thread its runner reads it.
    /// </summary>
    private sealed class VisitThread
    {
        private (int MadeAt, FlowWorkedFrom Visit)[] _held = [];
        private int _count;

        /// <summary>What the session keeps read of the thread.</summary>
        private readonly FlowVisitsRead _read = new();

        /// <summary>The agent the earliest visit is put by; null where none stands.</summary>
        public string? First => _count == 0 ? null : _held[0].Visit.Agent;

        /// <summary>Puts the visit the run made at <paramref name="madeAt"/> in its place.</summary>
        /// <param name="madeAt">Where the run made it.</param>
        /// <param name="visit">The visit, as a run names it to its step.</param>
        public void Put(int madeAt, FlowWorkedFrom visit)
        {
            var at = PlaceOf(madeAt);

            if (at == _count && _count < _held.Length)
            {
                // Past every view handed out, which reads only the entries before it.
                _held[_count++] = (madeAt, visit);
                return;
            }

            var held = new (int MadeAt, FlowWorkedFrom Visit)[Math.Max(4, at == _count ? 2 * _held.Length : _held.Length + 1)];
            Array.Copy(_held, held, at);
            held[at] = (madeAt, visit);
            Array.Copy(_held, at, held, at + 1, _count - at);
            (_held, _count) = (held, _count + 1);
        }

        /// <summary>Takes out the visit the run made at <paramref name="madeAt"/>, where it stands here.</summary>
        /// <param name="madeAt">Where the run made it.</param>
        public void TakeOut(int madeAt)
        {
            var at = PlaceOf(madeAt);

            if (at == _count || _held[at].MadeAt != madeAt)
            {
                return;
            }

            // Made anew, for a view handed out reads the entry taken out.
            var held = new (int MadeAt, FlowWorkedFrom Visit)[_held.Length];
            Array.Copy(_held, held, at);
            Array.Copy(_held, at + 1, held, at, _count - at - 1);
            (_held, _count) = (held, _count - 1);
        }

        /// <summary>The visits the run made before <paramref name="madeAt"/>, with what the session keeps read of the thread - the first visit's none.</summary>
        /// <param name="madeAt">Where the run made the visit that asks.</param>
        public FlowEarlierVisits Before(int madeAt)
            => new(_read, new Visits(_held, PlaceOf(madeAt)));

        /// <summary>How many visits the run made before <paramref name="madeAt"/>: a way down the sorted entries, one look however many stand.</summary>
        private int PlaceOf(int madeAt)
        {
            var (low, high) = (0, _count);

            while (low < high)
            {
                var middle = low + ((high - low) / 2);
                (low, high) = _held[middle].MadeAt < madeAt ? (middle + 1, high) : (low, middle);
            }

            return low;
        }
    }

    /// <summary>
    /// The first <paramref name="count"/> entries of <paramref name="held"/>, oldest first: entries that never change. Each
    /// read of one is a step (<see cref="Work.Step"/>), by its place or in turn, so a reader that goes over the visits for each
    /// round counts as the work it is.
    /// </summary>
    /// <param name="held">The thread's entries as they were when the view was made.</param>
    /// <param name="count">How many of them it reads.</param>
    private sealed class Visits((int MadeAt, FlowWorkedFrom Visit)[] held, int count) : IReadOnlyList<FlowWorkedFrom>
    {
        /// <inheritdoc/>
        public int Count => count;

        /// <inheritdoc/>
        public FlowWorkedFrom this[int index]
        {
            get
            {
                Work.Step();
                return (uint)index < (uint)count ? held[index].Visit : throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <inheritdoc/>
        public IEnumerator<FlowWorkedFrom> GetEnumerator()
        {
            for (var at = 0; at < count; at++)
            {
                Work.Step();
                yield return held[at].Visit;
            }
        }

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
