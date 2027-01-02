using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records, held after every write an engine makes of them to what a reader then reads: the inputs and the steps,
/// folded from the lines of the run's step log as far as its facts name it (<see cref="OrchestrationStore.ReadFlow"/>), are
/// those of the run the engine holds (<see cref="FlowRunRecords.FlowOf"/>), and what starts next what is worked out of them -
/// which <see cref="NothingUnsaid"/> holds to what the engine would start. Every engine the kit makes with such records is held so
/// (<see cref="TestAdvice.Coordinator"/>), whatever a row stands over them (<see cref="RecordsOver"/>): each write that
/// reaches them. A step the log says as an earlier write did, for its own record waits on the run's questions, is not compared
/// until the line that puts it. The run's facts are not compared: another command of a row may have changed them since. And what the engine
/// hands each step's runner of the run's own steps (<see cref="FlowStepRun.Held"/>) is held at each asking of it
/// (<see cref="Asked"/>) to what a reader reads of them then (<see cref="FlowRunHeld.Of"/>, with the run's affected tests): the
/// state written last, or the one the engine was writing as it asked - it tells what it hands before it writes - which the
/// write after the asking holds it to. An instance the handed reading names that the records hold none of yet - one the
/// engine made and tells before it writes it, or one it made after a crash a row stages stopped what reaches the disk - is
/// such a difference too, owed to the next write, never a failure of the reading.
/// Each reading follows the log from where the one before ended (<see cref="SpeltRun.Follower"/>), so holding a run costs what
/// its writes say; the log is read whole, from its first line, as each session's drive ends, in order or not
/// (<see cref="HoldWhole"/>), so a line an earlier write left otherwise than it was read is found.
/// </summary>
/// <param name="kept">The records.</param>
internal sealed class StepsLogHeld(FlowRunRecords kept) : IFlowRecords
{
    private readonly IFlowRecords _kept = kept;

    /// <summary>What reads the run after each write.</summary>
    private readonly SpeltRun.Follower _reader = new(LayoutOf(kept));

    /// <summary>Whether a write reached the records since the log was last read whole (<see cref="HoldWhole"/>).</summary>
    private bool _written;

    /// <summary>What each write and each asking passes one at a time: no write lands between an asking and its reading of the records.</summary>
    private readonly Lock _gate = new();

    /// <summary>What a step was handed where the records said otherwise as its runner was asked, by the step's spelling: held to the next write.</summary>
    private readonly List<(FlowRunHeld Handed, string Step)> _owed = [];

    /// <summary>Whether what runs now is a step's work: its runner asked by an engine the kit looks at (<see cref="Asking"/>), and all it does from there.</summary>
    private static readonly AsyncLocal<bool> Stepping = new();

    /// <summary>Whether what runs now is a step's work, as an engine the kit looks at asked its runner (<see cref="Asking"/>): what a row counts of the steps alone.</summary>
    public static bool InAStep => Stepping.Value;

    /// <summary>How many times an engine the kit looks at asked its runner, in the work that counts them (<see cref="CountingRunsAsked"/>); null where none counts.</summary>
    private static readonly AsyncLocal<StrongBox<int>?> RunsAsked = new();

    /// <summary>
    /// Counts, from here on in this work and all it starts, each step's run or handoff an engine the kit looks at asks of its
    /// runner (<see cref="Asking"/>): a row's positive control that the steps it counts within (<see cref="InAStep"/>) were
    /// looked at at all - none is counted where an engine is given its runner as it is, and a row that counts nothing in a
    /// step then holds nothing.
    /// </summary>
    /// <returns>How many were asked so far.</returns>
    public static Func<int> CountingRunsAsked()
    {
        var asked = new StrongBox<int>();
        RunsAsked.Value = asked;
        return () => Volatile.Read(ref asked.Value);
    }

    /// <summary><paramref name="records"/> as an engine, or what a row stands over them, is given them: a run's own held so, and every other - a double, which holds its own beneath it - as it is.</summary>
    /// <param name="records">The records; null where the run has none.</param>
    [return: NotNullIfNotNull(nameof(records))]
    public static IFlowRecords? Over(IFlowRecords? records) => records is FlowRunRecords kept ? new StepsLogHeld(kept) : records;

    /// <summary>What holds <paramref name="records"/>, as an engine is given them (<see cref="Over"/>): itself, or the one a row's double stands over; null where none does.</summary>
    /// <param name="records">The records an engine is given.</param>
    public static StepsLogHeld? Beneath(IFlowRecords? records) => records as StepsLogHeld ?? (records as RecordsOver)?.StepsHeld;

    /// <summary>
    /// The look at each asking of an engine's runner (<see cref="FlowLooks.Runner"/>): what <paramref name="runner"/> is asked
    /// to run, or hand off, held first to what the records <paramref name="held"/> answers then say (<see cref="Asked"/>).
    /// </summary>
    /// <param name="runner">The engine's runner.</param>
    /// <param name="held">What holds the engine's records, once it is given them; null where none does.</param>
    public static IFlowStepRunner Asking(IFlowStepRunner runner, Func<StepsLogHeld?> held) => new AskedRunner(runner, held);

    /// <inheritdoc/>
    public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
    {
        lock (_gate)
        {
            Written(() => _kept.Write(kind, snapshot, instance, from, to, attempt, detail));
            _written = true;

            // Read through a store of the disk, whatever stands before it in the row, and counted as no step of what one counts.
            var (read, holds) = DssHarness.Core.Work.Uncounted(() => (TextOf(_reader.Now(), BehindOf(kept).ContainsKey), TextOf(kept.FlowOf(snapshot), BehindOf(kept).ContainsKey)));

            Assert.True(string.Equals(holds, read, StringComparison.Ordinal), $"after a write of a {kind} of '{instance}' the run's records are read as\n{read}\nand its engine holds\n{holds}");
        }
    }

    /// <summary>
    /// Holds the log read whole, from its first line, to what the readings after each write came to, as a session's drive ends -
    /// in order, cut off by a row, or by a defect, which writes no last record (<see cref="TestAdvice.Looks"/>) - where a write
    /// reached the records since it was last held.
    /// </summary>
    public void HoldWhole()
    {
        lock (_gate)
        {
            if (!_written)
            {
                return;
            }

            _written = false;
            var (followed, whole) = DssHarness.Core.Work.Uncounted(() => (TextOf(_reader.Now()), TextOf(SpeltRun.StateOf(LayoutOf(kept)))));

            Assert.True(string.Equals(followed, whole, StringComparison.Ordinal), $"as the session ended the run's records read whole say\n{whole}\nand each write read as it was made said\n{followed}");
        }
    }

    /// <summary>
    /// Holds what <paramref name="run"/> is handed of the run's own steps as its runner is asked to the records as a reader
    /// reads them now; where they say otherwise, the engine is writing what it told as it asked, and the write after holds it.
    /// </summary>
    /// <param name="run">The step's run, as the runner is asked it.</param>
    public void Asked(FlowStepRun run)
    {
        lock (_gate)
        {
            var handed = run.Held;

            if (DssHarness.Core.Work.Uncounted(() => Differs(handed)) is not null)
            {
                _owed.Add((handed, run.Spelling));
            }
        }
    }

    /// <summary>
    /// Makes one write, then holds what each step was handed that the records said otherwise of as its runner was asked to
    /// them as they read now. A write that fails lands nothing to hold them to, so they are let go with it.
    /// </summary>
    private void Written(Action write)
    {
        try
        {
            write();
        }
        catch (Exception)
        {
            _owed.Clear();
            throw;
        }

        foreach (var (handed, step) in _owed)
        {
            var differs = DssHarness.Core.Work.Uncounted(() => Differs(handed));

            Assert.True(differs is null, $"the runner of '{step}' was handed of the run's steps what neither the records it was asked beside nor the write after say: {differs}");
        }

        _owed.Clear();
    }

    /// <summary>Null where <paramref name="handed"/> says of the run's steps what a reader reads of the records now; else both, in words.</summary>
    private string? Differs(FlowRunHeld handed)
    {
        var layout = LayoutOf(kept);

        if (_reader.Now() is not { } flow)
        {
            return "the records hold no state that reads";
        }

        var definition = ContextOf(kept).Definition;
        var (was, read) = (Said(handed, flow, definition), Said(SpeltRun.HeldOf(layout, flow, definition), flow, definition));

        return string.Equals(was, read, StringComparison.Ordinal) ? null : $"handed\n{was}\nread\n{read}";
    }

    /// <summary>
    /// All <paramref name="held"/> answers of the steps, agents and items <paramref name="flow"/> names, in words: of each step
    /// its item, the item it is known by, what carries it - a set, in no order its joins keep (FlowItems.CarriersOf) - the units its item keeps and the newest visit of its declared
    /// step in its scope; of each agent its owner, its work, whether it was made, and what it left red; and the run's graph.
    /// An instance <paramref name="held"/> names that <paramref name="flow"/> holds none of - one the engine made and tells
    /// before it writes it - is said by the spelling <paramref name="held"/>'s own instances give it, as one the records hold
    /// none of: a difference the write after holds to, never a failure of the reading.
    /// </summary>
    /// <param name="held">What a run holds of its steps.</param>
    /// <param name="flow">A run's record, whose names are asked.</param>
    /// <param name="definition">The workflow the run runs.</param>
    public static string Said(FlowRunHeld held, FlowFile flow, WorkflowDefinition definition)
    {
        var tree = FlowScope.Of(definition);
        var ids = FlowInstanceTree.Of(flow);

        return string.Join(
            "; ",
            flow.Steps.Select(step => $"{ids.Spelt(step.Instance)} is of {Spelt(held.Items.ItemOf(step.Instance))}, known {Spelt(held.Items.KnownItemOf(step.Instance))}, carried by {string.Join(' ', held.Items.CarriersOf(step.Instance).Select(Spelt).Order(StringComparer.Ordinal))}, keeps {(held.Items.ItemOf(step.Instance) is { } item ? string.Join(' ', held.Affected.Of(item, held.Items).Select(entry => ids.Said(entry.Key))) : "none")}, newest {(tree.PlaceOf(step) is { } place && held.NewestBegun(place, ids.MemberOf(step.Instance).Scope) is { } newest ? $"{Spelt(newest.Instance)} in {newest.Agent}" : "none")}")
                .Concat(flow.Steps.SelectMany(step => new[] { step.Agent, step.Made }).OfType<string>().Distinct(StringComparer.Ordinal).Select(agent => $"{agent} owned by {Spelt(held.Items.OwnerOf(agent))}, of {string.Join(' ', held.Items.Working(agent).Select(Spelt))}, made {held.Items.Made(agent)}, red {string.Join(' ', held.NewestRedLegsOf(agent).Select(leg => leg.Leg))}"))
                .Append(held.NewestGraphing is { } graphing ? $"graph {graphing.Place.Path} by {Spelt(graphing.Record.Instance)}, {graphing.Record.State}" : "no graph")
                .Append(held.Graphed ? "graphed" : "not made"));

        string Spelt(string? instance)
            => instance is null ? "none"
                : ids.Reads(instance) ? ids.Spelt(instance)
                : $"'{held.Items.Ids.Said(instance)}', of none the records hold";
    }

    /// <inheritdoc/>
    public FlowSnapshot Standing(FlowSnapshot snapshot) => _kept.Standing(snapshot);

    /// <inheritdoc/>
    public FlowRunStatus Standing(FlowRunStatus status) => _kept.Standing(status);

    /// <inheritdoc/>
    public void WriteOwed() => _kept.WriteOwed();

    /// <inheritdoc/>
    public bool Owes(string instance) => _kept.Owes(instance);

    /// <inheritdoc/>
    public void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking) => _kept.StepAnswered(snapshot, instance, asking);

    /// <inheritdoc/>
    public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused) => _kept.Question(questions, refused);

    /// <inheritdoc/>
    public void Updates(FlowUpdatesFile updates) => _kept.Updates(updates);

    /// <inheritdoc/>
    public void FixPlan(string name, string plan) => _kept.FixPlan(name, plan);

    /// <inheritdoc/>
    public void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid)
    {
        lock (_gate)
        {
            Written(() => _kept.AffectedTests(ids, entries, unknownsSaid));
        }
    }

    /// <inheritdoc/>
    public string NameAgent(OrchestrationRules.AgentNames names) => _kept.NameAgent(names);

    /// <inheritdoc/>
    public void Spent(string instance, int attempt, FlowTurnSpend turn) => _kept.Spent(instance, attempt, turn);

    /// <inheritdoc/>
    public void Flush() => _kept.Flush();

    /// <inheritdoc/>
    public void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought) => _kept.Stand(standing, leftSought);

    /// <inheritdoc/>
    public void Unstand() => _kept.Unstand();

    /// <inheritdoc/>
    public (FlowTake? Taken, Exception? Unremoved) Hand(RunOwner engine) => _kept.Hand(engine);

    /// <summary>What a state says beside its facts, as text: its inputs, every step, each on a line of its own, and what starts next.</summary>
    /// <param name="state">The state; null where the run holds none that reads.</param>
    /// <param name="but">Whether a step is left out, by its instance id; null for none.</param>
    public static string TextOf(FlowFile? state, Func<string, bool>? but = null)
        => state is null
            ? "no state that reads"
            : string.Join(
                '\n',
                [
                    JsonSerializer.Serialize(state.Inputs, JsonStateFile.LineOptions),
                    .. state.Steps.Where(step => but?.Invoke(step.Instance) != true).Select(step => JsonSerializer.Serialize(step, JsonStateFile.LineOptions)),
                    $"next: {string.Join(", ", state.Next)}",
                ]);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_layout")]
    private static extern ref OrchestratorLayout LayoutOf(FlowRunRecords records);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_behind")]
    private static extern ref ImmutableDictionary<string, FlowSnapshotStep?> BehindOf(FlowRunRecords records);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_context")]
    private static extern ref FlowRunContext ContextOf(FlowRunRecords records);

    /// <summary>
    /// An engine's runner, each step it is asked to run and each handoff held first (<see cref="Asked"/>) by what holds the
    /// engine's records, where one does, then worked as a step's work (<see cref="InAStep"/>) - which ends with it, for the
    /// engine that asked goes on as it was.
    /// </summary>
    private sealed class AskedRunner(IFlowStepRunner runner, Func<StepsLogHeld?> held) : WrappedRunner(runner)
    {
        public override async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Counted();
            held()?.Asked(run);
            Stepping.Value = true;
            return await base.RunAsync(run, cancellationToken).ConfigureAwait(false);
        }

        public override async Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Counted();
            held()?.Asked(run);
            Stepping.Value = true;
            return await base.HandoffAsync(run, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Counts the asking, where the work counts them (<see cref="CountingRunsAsked"/>).</summary>
        private static void Counted()
        {
            if (RunsAsked.Value is { } asked)
            {
                _ = Interlocked.Increment(ref asked.Value);
            }
        }
    }
}
