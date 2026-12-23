namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A reason step's own earlier visits of the same work item - within a recovery, of the visits for the same failure or
/// issue - each a reason step that began, oldest first, as the engine hands them to the newest (<see cref="FlowStepRun.Earlier"/>),
/// with what they left read once for the whole thread of visits, however many rounds it goes on over
/// (<see cref="FlowVisitsRead"/>): a step that goes on with its own work reads, of the visits before it, the one it was not
/// handed read already - the one before it, as the run goes on; each once, at the first visit after a resume - and nothing
/// it read before. The tail of <see cref="FlowStepRun.WorkedFrom"/>, newest first there, and of
/// <see cref="FlowStepRun.GoesOnWith"/>, where the step's conversation goes on with its own work, each made to end with them
/// (<see cref="After"/>). The engine's visits are a view of their thread as the run keeps it (<see cref="FlowVisitThreads"/>).
/// </summary>
public sealed class FlowEarlierVisits
{
    private readonly FlowVisitsRead? _read;

    /// <summary>The visits <paramref name="visits"/>, what they left read once into <paramref name="read"/>.</summary>
    /// <param name="read">What the engine keeps read of the thread of visits, for its session.</param>
    /// <param name="visits">The visits, oldest first.</param>
    public FlowEarlierVisits(FlowVisitsRead read, IReadOnlyList<FlowWorkedFrom> visits)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(visits);

        _read = read;
        Visits = visits;
    }

    /// <summary>
    /// No earlier visit, and no thread of visits to keep anything for: every step but a reason step, which is handed its
    /// thread's view, its first visit's holding none (<see cref="FlowVisitThreads.Before"/>). It keeps nothing: each ask of a
    /// part begins from what it holds before any ask (<see cref="Kept"/>).
    /// </summary>
    public static FlowEarlierVisits None { get; } = new();

    private FlowEarlierVisits() => Visits = [];

    /// <summary>The visits, oldest first.</summary>
    public IReadOnlyList<FlowWorkedFrom> Visits { get; }

    /// <summary>
    /// <paramref name="head"/>, then these visits - newest last where <paramref name="newestLast"/>, else newest first - read
    /// through the visits as they stand, never copied: what a step works from (<see cref="FlowStepRun.WorkedFrom"/>) or goes
    /// on with (<see cref="FlowStepRun.GoesOnWith"/>), made in work that grows with <paramref name="head"/> alone, however many
    /// visits came before. The one way sources end with the visits (<see cref="EndOf"/>).
    /// </summary>
    /// <param name="head">The sources before the visits, none of them one of the visits.</param>
    /// <param name="newestLast">Whether the visits follow newest last, or newest first.</param>
    public IReadOnlyList<FlowWorkedFrom> After(IReadOnlyList<FlowWorkedFrom> head, bool newestLast)
    {
        ArgumentNullException.ThrowIfNull(head);
        return Visits.Count == 0 ? head : new Sources(head, this, newestLast);
    }

    /// <summary>
    /// How many of <paramref name="sources"/>' last entries are these visits: all of them, where the sources were made to end
    /// with them in the order asked - newest last where <paramref name="newestLast"/>, else newest first (<see cref="After"/>);
    /// null where they were not. None where there is no visit, which every list ends with. One look, however many visits
    /// there are.
    /// </summary>
    /// <param name="sources">The sources, as the engine handed them.</param>
    /// <param name="newestLast">Whether they hold the visits newest last (<see cref="FlowStepRun.GoesOnWith"/>) or newest first (<see cref="FlowStepRun.WorkedFrom"/>).</param>
    public int? EndOf(IReadOnlyList<FlowWorkedFrom> sources, bool newestLast)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return Visits.Count == 0 || (sources is Sources made && ReferenceEquals(made.Earlier, this) && made.NewestLast == newestLast) ? Visits.Count : null;
    }

    /// <summary>
    /// What <paramref name="part"/> of the visits holds, read once for the thread: the visits it holds already read before,
    /// and those after them added in their order, all at once (<paramref name="added"/>). Begun again from
    /// <paramref name="none"/> where the visits are no more those it was read of - one the run took back.
    /// </summary>
    /// <typeparam name="T">What the part holds.</typeparam>
    /// <param name="part">The part's name: what is read, and under which rules.</param>
    /// <param name="none">What it holds of no visit.</param>
    /// <param name="added">What it holds with the visits given added after those it holds, oldest first.</param>
    public T Read<T>(string part, T none, Func<T, IReadOnlyList<FlowWorkedFrom>, T> added)
        where T : class
        => _read is null ? none : _read.Read(part, Visits, none, added);

    /// <summary>
    /// What <paramref name="part"/> of the visits holds after this ask: what it held for them - <paramref name="none"/>
    /// where it holds nothing yet, or the visits are no more those it was held for, one the run took back - changed by
    /// <paramref name="next"/>, and kept for the next ask. For a part each visit changes whether or not the visits grew
    /// since the ask before (<see cref="Read"/> adds only the visits after those it was read of). <see cref="None"/> keeps
    /// nothing: each of its asks is <paramref name="next"/> of <paramref name="none"/>.
    /// </summary>
    /// <typeparam name="T">What the part holds.</typeparam>
    /// <param name="part">The part's name: what is kept, and under which rules.</param>
    /// <param name="none">What it holds before any ask.</param>
    /// <param name="next">What it holds after this ask, from what it held.</param>
    public T Kept<T>(string part, T none, Func<T, T> next)
        where T : class
        => _read is null ? next(none) : _read.Kept(part, Visits, none, next);

    /// <summary>Sources that end with the visits (<see cref="After"/>).</summary>
    /// <param name="head">The sources before the visits.</param>
    /// <param name="earlier">The visits.</param>
    /// <param name="newestLast">Whether the visits follow newest last, or newest first.</param>
    private sealed class Sources(IReadOnlyList<FlowWorkedFrom> head, FlowEarlierVisits earlier, bool newestLast) : IReadOnlyList<FlowWorkedFrom>
    {
        /// <summary>The visits the sources end with.</summary>
        public FlowEarlierVisits Earlier => earlier;

        /// <summary>Whether the visits follow newest last.</summary>
        public bool NewestLast => newestLast;

        /// <inheritdoc/>
        public int Count => head.Count + earlier.Visits.Count;

        /// <inheritdoc/>
        public FlowWorkedFrom this[int index]
            => (uint)index >= (uint)Count ? throw new ArgumentOutOfRangeException(nameof(index))
                : index < head.Count ? head[index]
                : earlier.Visits[newestLast ? index - head.Count : Count - 1 - index];

        /// <inheritdoc/>
        public IEnumerator<FlowWorkedFrom> GetEnumerator()
        {
            for (var at = 0; at < Count; at++)
            {
                yield return this[at];
            }
        }

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>
/// What the engine keeps read of one thread of a reason step's visits for its session, part by part
/// (<see cref="FlowEarlierVisits.Read"/>): each part the visits it was read of - by how many, and the last - and what it
/// holds of them, so a visit adds the ones after them and reads none again - or, for a part each visit changes, what the
/// ask before left (<see cref="FlowEarlierVisits.Kept"/>). Every visit of a thread runs after the one
/// before ended; a lock holds two asks of one part apart all the same. Made anew for each session, so a resume reads each
/// visit once.
/// </summary>
public sealed class FlowVisitsRead
{
    private readonly object _lock = new();
    private readonly Dictionary<string, Part> _parts = new(StringComparer.Ordinal);

    /// <inheritdoc cref="FlowEarlierVisits.Read"/>
    /// <param name="part">The part's name.</param>
    /// <param name="visits">The visits, oldest first.</param>
    /// <param name="none">What it holds of no visit.</param>
    /// <param name="added">What it holds with the visits given added.</param>
    internal T Read<T>(string part, IReadOnlyList<FlowWorkedFrom> visits, T none, Func<T, IReadOnlyList<FlowWorkedFrom>, T> added)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(part);
        ArgumentNullException.ThrowIfNull(visits);
        ArgumentNullException.ThrowIfNull(none);
        ArgumentNullException.ThrowIfNull(added);

        lock (_lock)
        {
            var held = HeldOf(part, visits, none);

            if (held.Item1 < visits.Count)
            {
                // The visits after those read, by their places: none before them is gone over.
                held = (visits.Count, added(held.Item2, [.. Work.Each(Enumerable.Range(held.Item1, visits.Count - held.Item1).Select(at => visits[at]))]));
                _parts[part] = new Part(visits.Count, visits[^1], held.Item2);
            }

            return held.Item2;
        }
    }

    /// <inheritdoc cref="FlowEarlierVisits.Kept"/>
    /// <param name="part">The part's name.</param>
    /// <param name="visits">The visits, oldest first.</param>
    /// <param name="none">What it holds before any ask.</param>
    /// <param name="next">What it holds after this ask, from what it held.</param>
    internal T Kept<T>(string part, IReadOnlyList<FlowWorkedFrom> visits, T none, Func<T, T> next)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(part);
        ArgumentNullException.ThrowIfNull(visits);
        ArgumentNullException.ThrowIfNull(none);
        ArgumentNullException.ThrowIfNull(next);

        lock (_lock)
        {
            var kept = next(HeldOf(part, visits, none).Holds);
            _parts[part] = new Part(visits.Count, visits.Count == 0 ? null : visits[^1], kept);
            return kept;
        }
    }

    /// <summary>
    /// What <paramref name="part"/> holds for <paramref name="visits"/>, and how many visits it was read of: what was kept of
    /// them where they still begin with those it was kept for, else <paramref name="none"/> of no visit. Visits only grow at
    /// their end while the run goes on: the last one read standing where it stood says the ones before it stand as they did,
    /// for each is made once and a visit the run took back moves every one after.
    /// </summary>
    private (int Count, T Holds) HeldOf<T>(string part, IReadOnlyList<FlowWorkedFrom> visits, T none)
        where T : class
        => _parts.GetValueOrDefault(part) is { } read && read.Count <= visits.Count && (read.Count == 0 || visits[read.Count - 1] == read.Last) && read.Holds is T holds
            ? (read.Count, holds)
            : (0, none);

    /// <summary>What one part was read of, and holds.</summary>
    /// <param name="Count">How many visits it was read of.</param>
    /// <param name="Last">The last of them.</param>
    /// <param name="Holds">What it holds of them.</param>
    private sealed record Part(int Count, FlowWorkedFrom? Last, object Holds);
}
