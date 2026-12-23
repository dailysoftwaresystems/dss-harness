using System.Collections.Immutable;
using System.Globalization;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's steps as its records were last told them, in the order the run made them: the one owner of what a change says.
/// A change replaces the steps that changed and adds those made, and every other is the very one said before, so the whole
/// run is handed on by value at each change and a change costs what changed alone, never the run's length. What the run takes
/// back is dropped - save a step drawn again under its id that its earlier attempts go on in, whose record stays as it was
/// said, counted as it stands there, until the step drawn in its place is said: then the two are said in one change, the one
/// taken out and the other put after every other (<see cref="TakeBack"/>), so no write of the run's records ever holds neither.
/// What differs between any two changes is told by the steps themselves, which know in which order they were changed
/// (<see cref="RecordEntries{T}.Since"/>). With them, how many stand in each state, and in each state at each place of the
/// definition (<see cref="FlowStepTally"/>).
/// </summary>
internal sealed class FlowStepsSaid
{
    private readonly FlowStepTally _tally;

    /// <summary>The steps said, without those taken back since.</summary>
    private RecordEntries<FlowSnapshotStep> _steps = RecordEntries<FlowSnapshotStep>.None();

    /// <summary>The steps as the last change said them.</summary>
    private RecordEntries<FlowSnapshotStep> _said;

    /// <summary>The ids of the steps taken back whose records stay as they were said until the step drawn in the place of each is (<see cref="TakeBack"/>).</summary>
    private readonly HashSet<string> _keptUntilSaidAgain = new(StringComparer.Ordinal);

    /// <summary>The steps of a run whose instances <paramref name="ids"/> holds.</summary>
    /// <param name="ids">The run's instances as its engine holds them: which of them is a loop's own visit, counted at no place.</param>
    public FlowStepsSaid(FlowInstanceTree ids)
    {
        _tally = new FlowStepTally(ids);
        _said = _steps;
    }

    /// <summary>
    /// What one change says of the run's steps: the steps whole, and, for what the engine keeps by them, what of them differs
    /// from the change before it - as <see cref="FlowSnapshot.Since"/> tells the records what differs from the one last written.
    /// </summary>
    /// <param name="Steps">Every step, in the order the run made them.</param>
    /// <param name="Dropped">The id of each step the run took back, in the order it did; one made again under the same id is among <paramref name="Changed"/> too - a step whose record was kept until it was said again (<see cref="TakeBack"/>) in the change that says it again, never before.</param>
    /// <param name="Changed">Each step made or changed, as <paramref name="Steps"/> holds it, in the order the run made them.</param>
    /// <param name="Progress">Every step by its state, and their total.</param>
    /// <param name="Plan">The steps at each place of the definition, counted (<see cref="FlowStepTally.Plan"/>).</param>
    /// <param name="Recoveries">The failed steps, and what visits of the recovery are at work on (<see cref="FlowStepTally.Recoveries"/>).</param>
    public sealed record Change(
        IReadOnlyList<FlowSnapshotStep> Steps,
        IReadOnlyList<string> Dropped,
        IReadOnlyList<FlowSnapshotStep> Changed,
        WorkflowProgress Progress,
        FlowPlan Plan,
        FlowRecoveriesCounted Recoveries);

    /// <summary>How <paramref name="instance"/> was last said; null where it was not yet.</summary>
    /// <param name="instance">The instance.</param>
    public FlowSnapshotStep? Of(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        return _steps.Of(instance.Id);
    }

    /// <summary>
    /// Says each of <paramref name="changed"/> as <paramref name="made"/> makes it: in its place where it was said before, else
    /// after every other - one drawn in the place of a step whose record was kept until it was said again
    /// (<see cref="TakeBack"/>) after every other too, that record taken out by the same change.
    /// </summary>
    /// <param name="changed">The instances that changed since the last change, in the order the run made them.</param>
    /// <param name="made">One instance as it stands, as the records read it.</param>
    public Change Say(IReadOnlyList<FlowInstance> changed, Func<FlowInstance, FlowSnapshotStep> made)
    {
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(made);

        var said = new List<FlowSnapshotStep>(changed.Count);
        var again = new List<string>();

        foreach (var instance in changed)
        {
            var step = made(instance);

            if (_keptUntilSaidAgain.Remove(instance.Id))
            {
                again.Add(instance.Id);
            }

            if (Of(instance) is { } was)
            {
                _tally.Take(was);
            }

            _tally.Put(step);
            said.Add(step);
        }

        _steps = _steps.With(again, said);
        var (dropped, put) = _steps.Since(_said);
        _said = _steps;

        return new Change(_steps, dropped, put, _tally.Progress(null), _tally.Plan(), _tally.Recoveries);
    }

    /// <summary>
    /// Takes back each of <paramref name="gone"/> that was said, every step after it one place nearer - save one
    /// <paramref name="keptAs"/> gives a record of: a step drawn again under its id, which its earlier attempts go on in. Its
    /// record is what the run holds of those attempts until the step drawn in its place is written, so it stays as it was
    /// said, and counted, and is taken out by the change that says that step (<see cref="Say"/>): a write between the two -
    /// the last a crash leaves, or the end of a session that never drew the step again - holds the step as the stop left it,
    /// which the next session draws again, never a run that lost what its attempts began, spent and measured. One no change
    /// said yet - a session that took the run up takes it back before its first - is said as <paramref name="keptAs"/>
    /// gives it, which is what the records read it from, so the session's first write keeps it too.
    /// </summary>
    /// <param name="gone">The instances the run took back.</param>
    /// <param name="keptAs">The record of one of them that stays until the step drawn in its place is said, as it stands; null for one that goes.</param>
    public void TakeBack(IReadOnlySet<FlowInstance> gone, Func<FlowInstance, FlowSnapshotStep?> keptAs)
    {
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(keptAs);

        var back = new List<FlowSnapshotStep>();
        var unsaid = new List<FlowSnapshotStep>();

        foreach (var instance in gone)
        {
            var said = Of(instance);

            if (keptAs(instance) is { } kept)
            {
                _ = _keptUntilSaidAgain.Add(instance.Id);

                if (said is null)
                {
                    unsaid.Add(kept);
                }
            }
            else if (said is not null)
            {
                // One drawn in the place of a record kept so, taken back itself before it was said: that record goes now.
                _ = _keptUntilSaidAgain.Remove(instance.Id);
                back.Add(said);
            }
        }

        back.ForEach(_tally.Take);
        unsaid.ForEach(_tally.Put);
        _steps = _steps.With(back.Select(step => step.Instance), unsaid);
    }
}

/// <summary>
/// The run as its engine reads it from nothing at the moment a change of it is taken: what a test holds the change against
/// (<see cref="FlowCoordinator.Taken"/>). What costs the run's length is read the first time it is asked, never before, so a
/// look that asks only of the steps drawn again costs what they are.
/// </summary>
/// <param name="steps">Reads every step, each from its instance, in the order the run made them.</param>
/// <param name="next">Reads the steps that would start now, by the engine's own walk, in the order it would start them.</param>
/// <param name="drawnAgain">
/// The ids of the steps taken back to be drawn again, which their earlier attempts go on in, not drawn yet: each a step the
/// change holds as it was last said, none of <see cref="Steps"/> (<see cref="FlowStepsSaid.TakeBack"/>). The engine's own set,
/// live: asked as it stands at the moment it is asked.
/// </param>
internal sealed class FlowRunNow(Func<IReadOnlyList<FlowSnapshotStep>> steps, Func<IReadOnlyList<string>> next, IReadOnlyCollection<string> drawnAgain)
{
    private IReadOnlyList<FlowSnapshotStep>? _steps;
    private IReadOnlyList<string>? _next;

    /// <summary>Every step, each from its instance, in the order the run made them: read the first time it is asked.</summary>
    public IReadOnlyList<FlowSnapshotStep> Steps => _steps ??= steps();

    /// <summary>The steps that would start now, by the engine's own walk, in the order it would start them: read the first time it is asked.</summary>
    public IReadOnlyList<string> Next => _next ??= next();

    /// <summary>The ids of the steps taken back to be drawn again, not drawn yet, as the engine holds them at the moment they are asked.</summary>
    public IReadOnlyCollection<string> DrawnAgain { get; } = drawnAgain;
}

/// <summary>
/// The run's steps counted by how each stands, as <c>workflow.json</c> counts them (<see cref="WorkflowProgress"/>), and at each
/// place of the definition, as the run's plan, <c>workflow-plan.jsonl</c>, says them (<see cref="Plan"/>): a step counted as it is put and taken off as it
/// changes, so a run's counts follow what changed of it, and those of the steps of a whole run are counted in one pass
/// (<see cref="Of"/>, <see cref="PlanOf"/>); and the counts a change said, with a few of its steps said another way
/// (<see cref="Instead"/>). The one owner of those counts.
/// </summary>
internal sealed class FlowStepTally
{
    private readonly Dictionary<FlowInstanceState, int> _standing = [];

    /// <summary>The ids of the steps that stand failed, each with the place it is counted at; null where it is counted at none.</summary>
    private ImmutableDictionary<string, int?> _failed = FlowRecoveriesCounted.None.Failed;

    /// <summary>For the id of each instance a visit of the recovery is at work on: how many are.</summary>
    private ImmutableDictionary<string, int> _atWorkOn = FlowRecoveriesCounted.None.AtWorkOn;

    /// <summary>The run's instances, which say a loop's own visit; null where no place is counted.</summary>
    private readonly FlowInstanceTree? _ids;

    /// <summary>The place each step put is counted at, decided as it is put, so the step is taken off where it was put.</summary>
    private readonly Dictionary<string, int> _placeOf = new(StringComparer.Ordinal);

    /// <summary>The counts, as they stand, of each place whose counts changed since the plan was last said: every other's are the plan's.</summary>
    private readonly Dictionary<int, FlowPlaceCounts> _turned = [];

    /// <summary>The plan as it was last said: the counts of a place put again only where they differ.</summary>
    private FlowPlan _plan = FlowPlan.Begun();

    private int _steps;
    private int _recovering;

    /// <summary>A tally of the steps of a run whose instances <paramref name="ids"/> holds, counted at their places too; of none where it is null.</summary>
    /// <param name="ids">The run's instances as its engine holds them; null to count no place.</param>
    public FlowStepTally(FlowInstanceTree? ids = null) => _ids = ids;

    /// <summary>The counts of <paramref name="steps"/>, a run's whole, beside what became of its pre-existing issues.</summary>
    /// <param name="steps">Every step of the run.</param>
    /// <param name="preExisting">The run's pre-existing issues by what became of them; null where it has none.</param>
    public static WorkflowProgress Of(IEnumerable<FlowSnapshotStep> steps, WorkflowPreExisting? preExisting)
        => Counted(steps, null).Progress(preExisting);

    /// <summary>The counts at each place of <paramref name="steps"/>, a run's whole, whose instances <paramref name="ids"/> holds.</summary>
    /// <param name="steps">Every step of the run.</param>
    /// <param name="ids">The run's instances.</param>
    public static FlowPlan PlanOf(IEnumerable<FlowSnapshotStep> steps, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return Counted(steps, ids).Plan();
    }

    /// <summary>The failed steps of <paramref name="steps"/>, a run's whole, whose instances <paramref name="ids"/> holds, and what visits of the recovery are at work on.</summary>
    /// <param name="steps">Every step of the run.</param>
    /// <param name="ids">The run's instances.</param>
    public static FlowRecoveriesCounted RecoveriesOf(IEnumerable<FlowSnapshotStep> steps, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return Counted(steps, ids).Recoveries;
    }

    /// <summary>
    /// The counts <paramref name="snapshot"/> says, with each step of <paramref name="steps"/> counted as it is said instead: taken
    /// off as the snapshot holds it and put as said, or put nowhere where it is said nowhere - at the cost of those steps
    /// alone, never of the run's others.
    /// </summary>
    /// <param name="snapshot">The run whole.</param>
    /// <param name="steps">Each step said another way, as the snapshot holds it and as it is said; null where it is said nowhere.</param>
    public static (WorkflowProgress Progress, FlowPlan Plan) Instead(FlowSnapshot snapshot, IEnumerable<(FlowSnapshotStep Held, FlowSnapshotStep? Said)> steps)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(steps);

        var progress = snapshot.Progress;
        var tally = new FlowStepTally(snapshot.Ids)
        {
            _steps = progress.Steps,
            _recovering = progress.Recovering,
            _failed = snapshot.Recoveries.Failed,
            _atWorkOn = snapshot.Recoveries.AtWorkOn,
            _plan = snapshot.Plan,
        };

        foreach (var state in Enum.GetValues<FlowInstanceState>())
        {
            tally._standing[state] = progress.Of(state);
        }

        foreach (var (held, said) in steps)
        {
            if (tally.PlaceAt(held) is { } at)
            {
                tally._placeOf[held.Instance] = at;
            }

            tally.Take(held);

            if (said is not null)
            {
                tally.Put(said);
            }
        }

        return (tally.Progress(progress.PreExisting), tally.Plan());
    }

    private static FlowStepTally Counted(IEnumerable<FlowSnapshotStep> steps, FlowInstanceTree? ids)
    {
        ArgumentNullException.ThrowIfNull(steps);

        var tally = new FlowStepTally(ids);

        foreach (var step in steps)
        {
            tally.Put(step);
        }

        return tally;
    }

    /// <summary>Counts <paramref name="step"/> as it stands.</summary>
    /// <param name="step">The step.</param>
    public void Put(FlowSnapshotStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        _steps++;
        _standing[step.State] = _standing.GetValueOrDefault(step.State) + 1;

        var place = PlaceAt(step);

        if (place is { } at)
        {
            _placeOf[step.Instance] = at;
            Change(at, PlaceOf(at).Put(step));
        }

        if (step.State is FlowInstanceState.Failed && !_failed.ContainsKey(step.Instance))
        {
            _failed = _failed.Add(step.Instance, place);

            if (_atWorkOn.ContainsKey(step.Instance))
            {
                Recovering(place, 1);
            }
        }

        if (step.AtWorkOn is { } source)
        {
            var visits = _atWorkOn.GetValueOrDefault(source) + 1;
            _atWorkOn = _atWorkOn.SetItem(source, visits);

            if (visits == 1 && _failed.TryGetValue(source, out var failed))
            {
                Recovering(failed, 1);
            }
        }
    }

    /// <summary>Takes off the count of <paramref name="step"/>, as it stood when it was put.</summary>
    /// <param name="step">The step.</param>
    public void Take(FlowSnapshotStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        _steps--;
        _standing[step.State]--;

        if (_placeOf.Remove(step.Instance, out var at))
        {
            Change(at, PlaceOf(at).Take(step));
        }

        if (step.State is FlowInstanceState.Failed && _failed.TryGetValue(step.Instance, out var place))
        {
            _failed = _failed.Remove(step.Instance);

            if (_atWorkOn.ContainsKey(step.Instance))
            {
                Recovering(place, -1);
            }
        }

        if (step.AtWorkOn is { } source)
        {
            var visits = _atWorkOn[source] - 1;
            _atWorkOn = visits == 0 ? _atWorkOn.Remove(source) : _atWorkOn.SetItem(source, visits);

            if (visits == 0)
            {
                if (_failed.TryGetValue(source, out var failed))
                {
                    Recovering(failed, -1);
                }
            }
        }
    }

    /// <summary>The counts as they stand, beside what became of the run's pre-existing issues.</summary>
    /// <param name="preExisting">The run's pre-existing issues by what became of them; null where it has none.</param>
    public WorkflowProgress Progress(WorkflowPreExisting? preExisting)
        => new(
            _steps,
            Standing(FlowInstanceState.NotStarted),
            Standing(FlowInstanceState.Running),
            _recovering,
            Standing(FlowInstanceState.Paused),
            Standing(FlowInstanceState.Done),
            Standing(FlowInstanceState.Failed),
            Standing(FlowInstanceState.Skipped),
            Standing(FlowInstanceState.Stopped),
            Standing(FlowInstanceState.NotRun),
            preExisting);

    /// <summary>
    /// The counts at each place of the definition, by its number (<see cref="FlowScope.Placed.Index"/>), as they stand: the
    /// plan said before, the counts of each place that changed since put again and of no other, so a change that leaves every
    /// count as it was says the very plan said before it, and the plan tells its writer which places turned since any plan it
    /// said before (<see cref="FlowPlan.TurnedSince"/>). A place no step was ever counted at holds none
    /// (<see cref="FlowPlaceCounts.None"/>).
    /// </summary>
    public FlowPlan Plan()
    {
        foreach (var (at, counts) in _turned)
        {
            _plan = _plan.With(at, counts);
        }

        _turned.Clear();
        return _plan;
    }

    /// <summary>The failed steps as they stand, each with the place it is counted at, and what visits of the recovery are at work on: what a count that goes on from this one rests on beside its numbers (<see cref="Instead"/>).</summary>
    public FlowRecoveriesCounted Recoveries => new(_failed, _atWorkOn);

    /// <summary>
    /// The place <paramref name="step"/> is counted at; null for none: an item's or an iteration's own instance is no visit of
    /// its loop, whose own visits say how the loop stands.
    /// </summary>
    private int? PlaceAt(FlowSnapshotStep step) => _ids is null || _ids.LoopOf(step.Instance) is not null ? null : step.Place.Index;

    private int Standing(FlowInstanceState state) => _standing.GetValueOrDefault(state);

    private FlowPlaceCounts PlaceOf(int at) => _turned.GetValueOrDefault(at) ?? _plan.At(at);

    private void Change(int at, FlowPlaceCounts counts) => _turned[at] = counts;

    /// <summary>Counts <paramref name="by"/> more failed instances a visit of the recovery is at work on, at the place <paramref name="place"/> they are counted at.</summary>
    private void Recovering(int? place, int by)
    {
        _recovering += by;

        if (place is { } at)
        {
            Change(at, PlaceOf(at) with { Recovering = PlaceOf(at).Recovering + by });
        }
    }
}

/// <summary>
/// What a tally's count of the failed steps a visit of the recovery is at work on rests on, by value
/// (<see cref="FlowStepTally.Recoveries"/>).
/// </summary>
/// <param name="Failed">The ids of the steps that stand failed, each with the place it is counted at; null where it is counted at none.</param>
/// <param name="AtWorkOn">For the id of each instance a visit of the recovery is at work on: how many are.</param>
internal sealed record FlowRecoveriesCounted(ImmutableDictionary<string, int?> Failed, ImmutableDictionary<string, int> AtWorkOn)
{
    /// <summary>No step failed, and no visit of the recovery at work.</summary>
    public static readonly FlowRecoveriesCounted None = new(ImmutableDictionary.Create<string, int?>(StringComparer.Ordinal), ImmutableDictionary.Create<string, int>(StringComparer.Ordinal));
}

/// <summary>
/// The steps at each place of the definition, counted (<see cref="FlowPlaceCounts"/>), by value, as the run's tally says them
/// (<see cref="FlowStepTally.Plan"/>): a place none of whose steps was ever counted holds <see cref="FlowPlaceCounts.None"/>.
/// It knows which places turned since any plan it was made of, told by the changes made since (<see cref="TurnedSince"/>), so
/// what writes the plan writes what turned and nothing else (<see cref="WorkflowStatusWriter"/>) - by the one rule of what
/// changed since a value of a record's entries (<see cref="RecordEntries{T}.Since"/>).
/// </summary>
internal sealed class FlowPlan
{
    /// <summary>The counts of each place put, in the order each place was first put.</summary>
    private readonly RecordEntries<Counted> _places;

    private FlowPlan(RecordEntries<Counted> places) => _places = places;

    /// <summary>A plan of no place counted yet: the first value of another plan's than every other's.</summary>
    public static FlowPlan Begun() => new(RecordEntries<Counted>.None());

    /// <summary>Each place whose counts were ever put, in the order each was first put.</summary>
    public IEnumerable<int> Places => _places.Select(counted => counted.Place);

    /// <summary>The counts at <paramref name="place"/>; <see cref="FlowPlaceCounts.None"/> where none was ever put.</summary>
    /// <param name="place">The place's number (<see cref="FlowScope.Placed.Index"/>).</param>
    public FlowPlaceCounts At(int place) => _places.Of(Counted.IdOf(place))?.Counts ?? FlowPlaceCounts.None;

    /// <summary>This plan with <paramref name="counts"/> at <paramref name="place"/>; this very plan where it holds them there already.</summary>
    /// <param name="place">The place's number.</param>
    /// <param name="counts">Its counts.</param>
    public FlowPlan With(int place, FlowPlaceCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);
        return counts == At(place) ? this : new(_places.Put(new Counted(place, counts)));
    }

    /// <summary>
    /// Each place whose counts here may differ from <paramref name="before"/>'s, each once: told by the changes made since
    /// where this plan was made of that one, one step for each - else by the two compared place by place, a place that one
    /// holds counts at and this none among them.
    /// </summary>
    /// <param name="before">A plan said before.</param>
    public IReadOnlyList<int> TurnedSince(FlowPlan before)
    {
        ArgumentNullException.ThrowIfNull(before);
        var (takenOut, put) = _places.Since(before._places);
        return [.. takenOut.Select(id => before._places.Of(id)!.Place).Concat(put.Select(counted => counted.Place)).Distinct()];
    }

    /// <summary>The counts of one place, under its number.</summary>
    /// <param name="Place">The place's number.</param>
    /// <param name="Counts">Its counts.</param>
    private sealed record Counted(int Place, FlowPlaceCounts Counts) : IRecordEntry
    {
        /// <inheritdoc/>
        public string Id => IdOf(Place);

        /// <summary>The id the counts of <paramref name="place"/> are held under.</summary>
        /// <param name="place">The place's number.</param>
        public static string IdOf(int place) => place.ToString(CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        public bool IsWrittenAs(IRecordEntry other) => other is Counted counted && counted.Counts == Counts;
    }
}

/// <summary>
/// The instances of one place of the definition, counted (<see cref="FlowStepTally.Plan"/>): how many stand in each state,
/// how many of the failed ones a visit of the recovery is at work on, how many have not finished, the first start and the
/// last finish any of them ever had - which only move outwards, so a step the run takes back changes neither - and what the
/// finished ones took together, in whole seconds. What the run's plan, <c>workflow-plan.jsonl</c>, says of the place is made of it
/// (<see cref="WorkflowStatusWriter"/>).
/// </summary>
internal sealed record FlowPlaceCounts(
    int NotStarted,
    int Running,
    int Paused,
    int Done,
    int Failed,
    int Skipped,
    int Stopped,
    int NotRun,
    int Recovering,
    int Unfinished,
    DateTimeOffset? FirstStart,
    DateTimeOffset? LastFinish,
    long Seconds)
{
    /// <summary>A place none of whose instances is counted.</summary>
    public static readonly FlowPlaceCounts None = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, 0);

    /// <summary>How many instances are counted.</summary>
    public int Total => NotStarted + Running + Paused + Done + Failed + Skipped + Stopped + NotRun;

    /// <summary>
    /// What the run shows for the place: of the states its instances stand in - <see cref="WorkflowPlanStep.Recovering"/> for a
    /// failed one a recovery is at work on - the one that ranks highest; NotStarted where there is none.
    /// </summary>
    public string Status => Rank.First(Stands);

    /// <summary>The order of what the run shows for a place, highest first: what still moves, what ended worst, what never ran.</summary>
    private static readonly string[] Rank =
    [
        nameof(FlowInstanceState.Running),
        WorkflowPlanStep.Recovering,
        nameof(FlowInstanceState.Paused),
        nameof(FlowInstanceState.Stopped),
        nameof(FlowInstanceState.Failed),
        nameof(FlowInstanceState.Done),
        nameof(FlowInstanceState.Skipped),
        nameof(FlowInstanceState.NotRun),
        nameof(FlowInstanceState.NotStarted),
    ];

    /// <summary>The last finish, once every instance counted has finished; null before, and where none is counted.</summary>
    public DateTimeOffset? Finished => Total > 0 && Unfinished == 0 ? LastFinish : null;

    /// <summary>How many instances stand in each state, as the run's plan says them: a count of none left out.</summary>
    public WorkflowInstances Instances
        => new(Some(NotStarted), Some(Running), Some(Recovering), Some(Paused), Some(Done), Some(Failed), Some(Skipped), Some(Stopped), Some(NotRun));

    /// <summary>These counts with <paramref name="step"/> among them.</summary>
    /// <param name="step">The step.</param>
    public FlowPlaceCounts Put(FlowSnapshotStep step)
        => Counted(step, 1) with
        {
            FirstStart = step.StartedAt is { } started && (FirstStart is not { } first || started < first) ? started : FirstStart,
            LastFinish = step.FinishedAt is { } finished && (LastFinish is not { } last || finished > last) ? finished : LastFinish,
        };

    /// <summary>These counts with <paramref name="step"/>, as it stood when it was put, taken off: its start and its finish stay.</summary>
    /// <param name="step">The step.</param>
    public FlowPlaceCounts Take(FlowSnapshotStep step) => Counted(step, -1);

    /// <summary>What an instance took, in whole seconds; null until it finished.</summary>
    /// <param name="startedAt">When it began.</param>
    /// <param name="finishedAt">When it ended.</param>
    public static long? SecondsOf(DateTimeOffset? startedAt, DateTimeOffset? finishedAt)
        => startedAt is { } began && finishedAt is { } ended ? (long)Math.Max(0, (ended - began).TotalSeconds) : null;

    private FlowPlaceCounts Counted(FlowSnapshotStep step, int by)
    {
        var counted = step.State switch
        {
            FlowInstanceState.NotStarted => this with { NotStarted = NotStarted + by },
            FlowInstanceState.Running => this with { Running = Running + by },
            FlowInstanceState.Paused => this with { Paused = Paused + by },
            FlowInstanceState.Done => this with { Done = Done + by },
            FlowInstanceState.Failed => this with { Failed = Failed + by },
            FlowInstanceState.Skipped => this with { Skipped = Skipped + by },
            FlowInstanceState.Stopped => this with { Stopped = Stopped + by },
            FlowInstanceState.NotRun => this with { NotRun = NotRun + by },
            _ => throw new ArgumentOutOfRangeException(nameof(step), step.State, "a step stands in no state the engine names"),
        };

        return counted with
        {
            Unfinished = counted.Unfinished + (step.FinishedAt is null ? by : 0),
            Seconds = counted.Seconds + (by * (SecondsOf(step.StartedAt, step.FinishedAt) ?? 0)),
        };
    }

    /// <summary>Whether an instance counted here shows <paramref name="status"/>: a failed one a recovery is at work on shows Recovering, never Failed.</summary>
    private bool Stands(string status) => status switch
    {
        nameof(FlowInstanceState.Running) => Running > 0,
        WorkflowPlanStep.Recovering => Recovering > 0,
        nameof(FlowInstanceState.Paused) => Paused > 0,
        nameof(FlowInstanceState.Stopped) => Stopped > 0,
        nameof(FlowInstanceState.Failed) => Failed > Recovering,
        nameof(FlowInstanceState.Done) => Done > 0,
        nameof(FlowInstanceState.Skipped) => Skipped > 0,
        nameof(FlowInstanceState.NotRun) => NotRun > 0,
        _ => true,
    };

    private static int? Some(int count) => count == 0 ? null : count;
}
