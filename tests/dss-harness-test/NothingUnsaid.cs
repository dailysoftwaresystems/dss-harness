using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// Holds each snapshot an engine takes of its run against the steps every change before it said, and the run read then from
/// nothing once, as the engine is done with (<see cref="FlowCoordinator.Taken"/>): every engine a row makes - through the kit
/// (<see cref="TestAdvice.Coordinator"/>), of its own, or through a <see cref="FlowService"/> it makes
/// (<see cref="FlowService.Looks"/>) - is held so, whether its run holds records or not. At every change, at the cost of what
/// it says changed: that what it says of the steps since another - the one before it, and one no write of the change after
/// was made of - makes these steps of those; that the counts are those of the steps said, and the plan <c>workflow-plan.jsonl</c>
/// says at each place a step it says stands at is the one worked out from them (<see cref="Entry"/>); that the step it is about
/// is one it holds; and that a step taken back to be drawn again in the attempt its earlier ones go on in is held as it was
/// last said until the step drawn in its place is (<see cref="FlowRunNow.DrawnAgain"/>). Once, as the engine is done with
/// (<see cref="End"/>), what its last change says against the run read from nothing: a change of a step that told nothing - the
/// snapshot saying the step as it stood before - fails the row, naming the step and what of it was left unsaid; with it, that
/// the steps every change said are those it holds, its counts and plan whole those of its steps, what a reader of the records
/// says starts next what the engine would start, and the steps it holds as drawn again those the engine took back. Where a
/// change says otherwise than its steps, the change is read whole as it is at the end, so what fails says what a whole read says.
/// </summary>
/// <param name="told">
/// What is told, at each change once it is looked at, of the ids of the steps it says were taken out, made or changed (the
/// sets the engine keeps held at that cost: <see cref="KeptLooks.Said"/>); null for nothing.
/// </param>
internal sealed class NothingUnsaid(Action<IEnumerable<string>>? told = null)
{
    /// <summary>Each step said as text, made once for as long as a run holds it.</summary>
    private readonly ConditionalWeakTable<FlowSnapshotStep, string> _texts = new();

    /// <summary>How many snapshots were looked at.</summary>
    private int _looked;

    /// <summary>The snapshot taken before, whose steps the next makes its own of by what it says changed.</summary>
    private FlowSnapshot? _before;

    /// <summary>A snapshot taken two or more changes ago: what the records last wrote where every write since failed or was dropped.</summary>
    private FlowSnapshot? _written;

    /// <summary>The last snapshot looked at, with what reads the run as it was taken: what the whole read holds as the engine is done with.</summary>
    private (FlowSnapshot Taken, Func<FlowRunNow> Read)? _last;

    /// <summary>The steps every change looked at said, one change folded on the one before.</summary>
    private Said _said = Said.None;

    /// <summary>The steps as said by <see cref="_written"/>.</summary>
    private Said _saidWritten = Said.None;

    /// <summary>The ids of the steps each change after <see cref="_written"/> said.</summary>
    private readonly HashSet<string> _sinceWritten = new(StringComparer.Ordinal);

    /// <summary>The steps said, counted by how each stands.</summary>
    private readonly FlowStepTally _tally = new();

    /// <summary>At each place of the definition, what the plan counts of the steps said that stand there.</summary>
    private readonly Dictionary<int, Counts> _counts = [];

    /// <summary>For the id of each step said: how many steps said are visits of the recovery at work on it.</summary>
    private readonly Dictionary<string, int> _worked = new(StringComparer.Ordinal);

    /// <summary>
    /// For each place a step of the run stood at in any snapshot looked at: the place, the first start and the last finish any
    /// of its steps ever had - what the plan says of a place whose steps the run took back.
    /// </summary>
    private readonly Dictionary<int, (FlowScope.Placed Place, DateTimeOffset? First, DateTimeOffset? Last)> _times = [];

    /// <summary>Looks at <paramref name="taken"/>, counted as no step of what a row counts.</summary>
    /// <param name="taken">The snapshot, as its records are handed it.</param>
    /// <param name="read">Reads the run as it stands now: its steps, each from its instance, what its engine would start next, and the steps it took back to draw again.</param>
    public void Look(FlowSnapshot taken, Func<FlowRunNow> read)
        => _ = DssHarness.Core.Work.Uncounted(() =>
        {
            var again = read().DrawnAgain;
            var (dropped, put) = taken.Since(_before);
            var said = Fold(_said, taken, dropped, put);

            // A step taken back to be drawn again stays as its record was last said, until the step drawn in its place is.
            if (said is null || put.Any(step => again.Contains(step.Instance) && _before?.StepOf(step.Instance) is { } was && !ReferenceEquals(was, step)))
            {
                Whole(taken, read, "what it says changed of the steps");
            }

            var places = Count(_said, said!, [.. dropped, .. put.Select(step => step.Instance)]);

            if (!Equals(_tally.Progress(taken.PreExisting), taken.Progress))
            {
                Whole(taken, read, "its counts");
            }

            foreach (var index in places)
            {
                var (place, first, last) = _times[index];

                if (!Equals(Entry(place, index, _counts[index], first, last), WorkflowStatusWriter.EntryOf(place, taken.Plan.At(index))))
                {
                    Whole(taken, read, $"its plan at place {index}");
                }
            }

            if (taken.About is { } about && !ReferenceEquals(RecordEntries<FlowSnapshotStep>.Of(taken.Recorded, about.Instance), about))
            {
                Whole(taken, read, "the step it is about");
            }

            var (droppedWritten, putWritten) = taken.Since(_written);

            var written = Fold(_saidWritten, taken, droppedWritten, putWritten);

            if (droppedWritten.Concat(putWritten.Select(step => step.Instance)).Concat(_sinceWritten).Concat(dropped).Concat(put.Select(step => step.Instance))
                .FirstOrDefault(id => written is null || !Held.Same(written.Steps.GetValueOrDefault(id), said!.Steps.GetValueOrDefault(id))) is { } differs)
            {
                Whole(taken, read, $"what it says changed since the change a write was last made of, at '{taken.Ids.Spelt(differs)}': {Held.Said(written?.Steps.GetValueOrDefault(differs))} where the changes since said {Held.Said(said!.Steps.GetValueOrDefault(differs))}");
            }

            _said = said!;
            _sinceWritten.UnionWith(dropped);
            _sinceWritten.UnionWith(put.Select(step => step.Instance));

            // Every third change is one a write was made of: the two after it, writes that were not.
            if (++_looked % 3 == 1)
            {
                (_written, _saidWritten) = (taken, said!);
                _sinceWritten.Clear();
            }

            (_before, _last) = (taken, (taken, read));
            told?.Invoke(dropped.Concat(put.Select(step => step.Instance)));
            return true;
        });

    /// <summary>
    /// Holds the engine, as it is done with, to what its last change said: every step it holds as that change said it - the
    /// steps every change said those very steps -, its counts and its plan those of its steps read from nothing, what a reader
    /// of the records says starts next what the engine would start, and the steps drawn again those it took back. Nothing
    /// where it took no snapshot.
    /// </summary>
    public void End()
    {
        if (_last is not var (taken, read))
        {
            return;
        }

        _ = DssHarness.Core.Work.Uncounted(() =>
        {
            TheWholeLook(taken, read, _before, _written);
            Assert.Equal(taken.Recorded, _said.Steps.Values.OrderBy(held => held.Place).Select(held => held.Step), ReferenceEqualityComparer.Instance);
            return true;
        });
    }

    /// <summary>
    /// Reads <paramref name="taken"/> whole, as every change once was, for a change that was seen to say otherwise than its
    /// steps: what that read fails over is what the row is told; and where it fails over nothing, that the change was seen so
    /// where a whole read sees nothing.
    /// </summary>
    /// <param name="taken">The snapshot.</param>
    /// <param name="read">Reads the run as it stands now.</param>
    /// <param name="what">What of the change was seen to differ.</param>
    private void Whole(FlowSnapshot taken, Func<FlowRunNow> read, string what)
    {
        TheWholeLook(taken, read, _before, _written);
        Assert.Fail($"a change {(taken.About is { } about ? $"of '{taken.Ids.Spelt(about.Instance)}'" : "of the run")} differed from the steps the changes before it said in {what}, and the run read whole holds it as said");
    }

    /// <summary>
    /// Holds <paramref name="taken"/> to the run read from nothing: each step it says as the step stands, those taken back to
    /// be drawn again as they were last said, its counts and plan those of the steps, what starts next what the engine would
    /// start, the step it is about one it holds, and its steps those of <paramref name="before"/> and of
    /// <paramref name="written"/> with what it says changed since each.
    /// </summary>
    /// <param name="taken">The snapshot.</param>
    /// <param name="read">Reads the run as it stands now.</param>
    /// <param name="before">The snapshot taken before it; null where none was.</param>
    /// <param name="written">The snapshot a write was last made of; null where none was.</param>
    private void TheWholeLook(FlowSnapshot taken, Func<FlowRunNow> read, FlowSnapshot? before, FlowSnapshot? written)
    {
        var now = read();
        var (whole, next) = (now.Steps, now.Next);
        var again = now.DrawnAgain.ToHashSet(StringComparer.Ordinal);
        var kept = taken.Recorded.Where(step => again.Contains(step.Instance)).ToList();
        var drawn = taken.Recorded.Where(step => !again.Contains(step.Instance)).ToList();

        // A step taken back to be drawn again stays as its record was last said, until the step drawn in its place is.
        Assert.Equal(again.Order(StringComparer.Ordinal), kept.Select(step => step.Instance).Order(StringComparer.Ordinal));
        Assert.All(kept, step => Assert.True(before?.StepOf(step.Instance) is not { } was || ReferenceEquals(was, step), $"'{taken.Ids.Spelt(step.Instance)}', taken back to be drawn again, was said anew before the step drawn in its place"));
        Assert.Equal(whole.Select(step => step.Instance), drawn.Select(step => step.Instance));

        foreach (var (said, stands) in drawn.Zip(whole))
        {
            var (was, isNow) = (_texts.GetValue(said, TextOf), TextOf(stands));
            Assert.True(was == isNow, $"a change of '{taken.Ids.Spelt(stands.Instance)}' told nothing: it was said\n{was}\nand stands\n{isNow}");
        }

        Assert.Equal(FlowStepTally.Of([.. whole, .. kept], taken.PreExisting), taken.Progress);
        PlanOfTheSteps(taken, [.. whole, .. kept]);
        Assert.Equal(next, FlowAdmissionOrder.Next(taken.Recorded.Where(step => step.State is FlowInstanceState.NotStarted).Select(step => FlowRunRecords.StepRecordOf(step, taken.Ids))));
        Assert.True(taken.About is null || taken.Recorded.Contains(taken.About, ReferenceEqualityComparer.Instance), "the step a change is about is none the run holds");

        Assert.Equal(taken.Recorded, Folded(before, taken), ReferenceEqualityComparer.Instance);
        Assert.Equal(taken.Recorded, Folded(written, taken), ReferenceEqualityComparer.Instance);
    }

    /// <summary>
    /// <paramref name="from"/> with what <paramref name="taken"/> says of its steps since (<paramref name="dropped"/>,
    /// <paramref name="put"/>): each dropped taken out, each put in its place where it has one, and after every other where it
    /// has none - each at the place its records hold it at, which says so; null where the change says another: one dropped
    /// that was none of them, one put that is not the step the change holds or stands elsewhere, or a count of steps other than
    /// the change's. One step for each step the change says.
    /// </summary>
    /// <param name="from">The steps as said before.</param>
    /// <param name="taken">The snapshot.</param>
    /// <param name="dropped">The ids it says were taken out.</param>
    /// <param name="put">The steps it says were made or changed, in order.</param>
    private static Said? Fold(Said from, FlowSnapshot taken, IReadOnlyList<string> dropped, IReadOnlyList<FlowSnapshotStep> put)
    {
        var recorded = RecordEntries<FlowSnapshotStep>.Over(taken.Recorded);
        var steps = from.Steps.ToBuilder();
        var last = from.Last;

        foreach (var id in dropped)
        {
            if (!steps.Remove(id))
            {
                return null;
            }
        }

        foreach (var step in put)
        {
            if (recorded.PlaceOf(step.Instance) is not { } place
                || !ReferenceEquals(recorded.Of(step.Instance), step)
                || (steps.TryGetValue(step.Instance, out var held) ? held.Place != place : place <= last))
            {
                return null;
            }

            steps[step.Instance] = new(place, step, steps.TryGetValue(step.Instance, out var was) ? was.Counted : taken.Ids.LoopOf(step.Instance) is null);
            last = Math.Max(last, place);
        }

        return steps.Count == taken.Recorded.Count ? new(steps.ToImmutable(), last) : null;
    }

    /// <summary>
    /// Moves what is counted of the steps from those of <paramref name="was"/> to those of <paramref name="now"/>, which differ
    /// in <paramref name="ids"/> alone: each step said before taken off the counts, then each said now put on them - at its
    /// place, the steps whose recovery is at work moving with the visits that work on them. Answers the places whose plan moved.
    /// </summary>
    /// <param name="was">The steps as said before.</param>
    /// <param name="now">The steps as said now.</param>
    /// <param name="ids">The ids the change says.</param>
    private HashSet<int> Count(Said was, Said now, IReadOnlyList<string> ids)
    {
        var places = new HashSet<int>();
        var said = ids.ToHashSet(StringComparer.Ordinal);
        var (gone, come) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));

        foreach (var id in said)
        {
            _ = gone.Add(id);

            if (was.Steps.TryGetValue(id, out var held))
            {
                _tally.Take(held.Step);
                Move(held, -1, worked => gone.Contains(worked) ? null : was.Steps.GetValueOrDefault(worked));
            }
        }

        foreach (var id in said)
        {
            if (now.Steps.TryGetValue(id, out var held))
            {
                _tally.Put(held.Step);
                Move(held, 1, worked => said.Contains(worked) && !come.Contains(worked) ? null : now.Steps.GetValueOrDefault(worked));
            }

            _ = come.Add(id);
        }

        return places;

        // Taken off before the visits it worked on lose it, and put on after they gain it; a step changed in the change is asked
        // of only once it was taken off, or put on, itself - so a step that works on itself counts once.
        void Move(Held held, int by, Func<string, Held?> standing)
        {
            if (by < 0)
            {
                Place(held, by);
            }

            if (held.Step.AtWorkOn is { } target)
            {
                var before = _worked.GetValueOrDefault(target);
                _worked[target] = before + by;

                if ((before > 0) != (before + by > 0) && standing(target) is { Counted: true, Step.State: FlowInstanceState.Failed } on)
                {
                    _counts[on.Step.Place.Index].Recovering += by;
                    _ = places.Add(on.Step.Place.Index);
                }
            }

            if (by > 0)
            {
                Place(held, by);
            }
        }

        void Place(Held held, int by)
        {
            if (!held.Counted)
            {
                return;
            }

            var index = held.Step.Place.Index;

            if (by > 0)
            {
                var (_, first, last) = _times.GetValueOrDefault(index);
                _times[index] = (held.Step.Place, Earliest(first, held.Step.StartedAt), Latest(last, held.Step.FinishedAt));
            }

            (_counts.TryGetValue(index, out var counts) ? counts : _counts[index] = new()).Put(held.Step, held.Step.State is FlowInstanceState.Failed && _worked.GetValueOrDefault(held.Step.Instance) > 0, by);
            _ = places.Add(index);
        }
    }

    /// <summary>The order of what the plan shows for a place, highest first, as a person reads the status.</summary>
    private static readonly string[] Shown = ["Running", "Recovering", "Paused", "Stopped", "Failed", "Done", "Skipped", "NotRun"];

    /// <summary>
    /// Holds the plan <paramref name="taken"/> says against one worked out from <paramref name="whole"/> afresh, entry by entry
    /// (<see cref="Entry"/>): at each place a step of the run ever stood at, and none at any other.
    /// </summary>
    /// <param name="taken">The snapshot.</param>
    /// <param name="whole">The run's steps read from nothing.</param>
    private void PlanOfTheSteps(FlowSnapshot taken, IReadOnlyList<FlowSnapshotStep> whole)
    {
        var worked = whole.Select(step => step.AtWorkOn).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var at = whole.Where(step => taken.Ids.LoopOf(step.Instance) is null).ToLookup(step => step.Place.Index);

        foreach (var step in whole.Where(step => taken.Ids.LoopOf(step.Instance) is null))
        {
            var (_, first, last) = _times.GetValueOrDefault(step.Place.Index);
            _times[step.Place.Index] = (step.Place, Earliest(first, step.StartedAt), Latest(last, step.FinishedAt));
        }

        foreach (var (index, (place, first, last)) in _times)
        {
            var counts = new Counts();

            foreach (var step in at[index])
            {
                counts.Put(step, step.State is FlowInstanceState.Failed && worked.Contains(step.Instance), 1);
            }

            Assert.Equal(Entry(place, index, counts, first, last), WorkflowStatusWriter.EntryOf(place, taken.Plan.At(index)));
        }

        Assert.All(taken.Plan.Places.Where(index => !_times.ContainsKey(index)), index => Assert.Equal(FlowPlaceCounts.None, taken.Plan.At(index)));
    }

    /// <summary>
    /// What the plan shows of <paramref name="place"/>, worked out from what is counted of the instances that stand there but an
    /// item's or an iteration's own: how many stand in each state - the failed ones a visit of the recovery is at work on
    /// counted recovering -, the state that ranks highest among them, the seconds those that finished took, the first start any
    /// step of the place ever had, and the last finish once none still has to.
    /// </summary>
    /// <param name="place">The place.</param>
    /// <param name="index">Its number in the definition.</param>
    /// <param name="counts">What is counted of its steps.</param>
    /// <param name="first">The first start any of its steps ever had.</param>
    /// <param name="last">The last finish any of its steps ever had.</param>
    private static WorkflowPlanStep Entry(FlowScope.Placed place, int index, Counts counts, DateTimeOffset? first, DateTimeOffset? last)
    {
        return new(
            index,
            place.Name,
            place.Parent is { } parent ? index - parent.Index : null,
            place.IsRecovery ? FlowScope.Recovery : null,
            Shown.FirstOrDefault(state => state switch
            {
                "Recovering" => counts.Recovering > 0,
                "Failed" => counts.Of(FlowInstanceState.Failed) > counts.Recovering,
                _ => counts.Of(Enum.Parse<FlowInstanceState>(state)) > 0,
            }) ?? "NotStarted",
            first,
            counts.Steps > 0 && counts.Unfinished == 0 ? last : null,
            counts.Seconds,
            new WorkflowInstances(
                Some(FlowInstanceState.NotStarted),
                Some(FlowInstanceState.Running),
                counts.Recovering > 0 ? counts.Recovering : null,
                Some(FlowInstanceState.Paused),
                Some(FlowInstanceState.Done),
                Some(FlowInstanceState.Failed),
                Some(FlowInstanceState.Skipped),
                Some(FlowInstanceState.Stopped),
                Some(FlowInstanceState.NotRun)));

        int? Some(FlowInstanceState state) => counts.Of(state) is var count and > 0 ? count : null;
    }

    private static DateTimeOffset? Earliest(DateTimeOffset? held, DateTimeOffset? now) => held is { } a && (now is not { } b || a <= b) ? a : now;

    private static DateTimeOffset? Latest(DateTimeOffset? held, DateTimeOffset? now) => held is { } a && (now is not { } b || a >= b) ? a : now;

    /// <summary>The steps of <paramref name="written"/> with what <paramref name="taken"/> says of them since: each dropped taken out, each put in its place where it has one, and after every other where it has none.</summary>
    /// <param name="written">The snapshot last written; null where none was.</param>
    /// <param name="taken">The snapshot to write.</param>
    public static IReadOnlyList<FlowSnapshotStep> Folded(FlowSnapshot? written, FlowSnapshot taken)
    {
        var (dropped, put) = taken.Since(written);
        var gone = dropped.ToHashSet(StringComparer.Ordinal);
        Assert.Subset((written?.Recorded ?? []).Select(step => step.Instance).ToHashSet(StringComparer.Ordinal), gone);
        var steps = (written?.Recorded ?? []).Where(step => !gone.Contains(step.Instance)).ToList();
        var at = steps.Select((step, place) => (step.Instance, place)).ToDictionary(held => held.Instance, held => held.place, StringComparer.Ordinal);

        foreach (var step in put)
        {
            if (at.TryGetValue(step.Instance, out var place))
            {
                steps[place] = step;
                continue;
            }

            at.Add(step.Instance, steps.Count);
            steps.Add(step);
        }

        return steps;
    }

    /// <summary>The step as text: every member its record is made of, its work item beside them.</summary>
    /// <param name="step">The step.</param>
    public static string TextOf(FlowSnapshotStep step)
        => $"{JsonSerializer.Serialize(step with { Item = FlowValue.Missing }, Told)} of {(step.Item.IsMissing ? "no item" : step.Item.ToNode()?.ToJsonString(JsonStateFile.Options) ?? "null")}";

    /// <summary>What a step is written with: its place by its number, which is all a record of it says of where it is declared.</summary>
    private static readonly JsonSerializerOptions Told = new(JsonStateFile.Options) { Converters = { new PlaceAsItsNumber() } };

    /// <summary>Writes a declared step's place by its number in the definition.</summary>
    private sealed class PlaceAsItsNumber : System.Text.Json.Serialization.JsonConverter<FlowScope.Placed>
    {
        /// <inheritdoc/>
        public override FlowScope.Placed Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => throw new NotSupportedException("a step said is never read back");

        /// <inheritdoc/>
        public override void Write(Utf8JsonWriter writer, FlowScope.Placed value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Index);
    }

    /// <summary>The steps a run's changes said, by id, and the highest place any of them took.</summary>
    /// <param name="Steps">Each step by its id, at the place its records hold it at.</param>
    /// <param name="Last">The highest place a step said took; -1 where none was said.</param>
    private sealed record Said(ImmutableDictionary<string, Held> Steps, long Last)
    {
        /// <summary>No step said: each step put in the place of its id's, though another of its id is written the same.</summary>
        public static Said None { get; } = new(ImmutableDictionary.Create<string, Held>(StringComparer.Ordinal, ReferenceEqualityComparer.Instance), -1);
    }

    /// <summary>A step said, at its place.</summary>
    /// <param name="Place">The place its records hold it at.</param>
    /// <param name="Step">The step, as said.</param>
    /// <param name="Counted">Whether the plan counts it: it is no item's or iteration's own.</param>
    private sealed record Held(long Place, FlowSnapshotStep Step, bool Counted)
    {
        /// <summary>Whether two steps said are the one step at one place, or both none.</summary>
        public static bool Same(Held? one, Held? other) => one is null ? other is null : other is not null && one.Place == other.Place && ReferenceEquals(one.Step, other.Step);

        /// <summary>A step said, as a failure names it: none, or its place and its state.</summary>
        public static string Said(Held? held) => held is null ? "none" : $"at place {held.Place}, {held.Step.State}";
    }

    /// <summary>What the plan counts of the steps at one place.</summary>
    private sealed class Counts
    {
        private readonly Dictionary<FlowInstanceState, int> _states = [];

        /// <summary>How many steps stand there.</summary>
        public int Steps { get; private set; }

        /// <summary>How many have not finished.</summary>
        public int Unfinished { get; private set; }

        /// <summary>The seconds those that finished took.</summary>
        public long Seconds { get; private set; }

        /// <summary>How many failed ones a visit of the recovery is at work on.</summary>
        public int Recovering { get; set; }

        /// <summary>How many stand in <paramref name="state"/>.</summary>
        public int Of(FlowInstanceState state) => _states.GetValueOrDefault(state);

        /// <summary>Counts <paramref name="step"/> <paramref name="by"/> times: once on, or once off at -1.</summary>
        public void Put(FlowSnapshotStep step, bool recovering, int by)
        {
            _states[step.State] = Of(step.State) + by;
            Steps += by;
            Unfinished += step.FinishedAt is null ? by : 0;
            Seconds += by * (step.StartedAt is { } began && step.FinishedAt is { } ended ? (long)Math.Max(0, (ended - began).TotalSeconds) : 0);
            Recovering += recovering ? by : 0;
        }
    }
}
