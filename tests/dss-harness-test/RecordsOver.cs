using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records as a test stands over them, everything passed on to them: what each such double is made over, so it says
/// alone what it watches, cuts or puts in between. A run's own records are held beneath it, to what a reader reads after each
/// write that reaches them (<see cref="StepsLogHeld.Over"/>), whatever a test does of the writes above.
/// </summary>
/// <param name="records">The records written through; null where the run has none, so nothing is kept.</param>
internal abstract class RecordsOver(IFlowRecords? records) : IFlowRecords
{
    private readonly IFlowRecords? _records = StepsLogHeld.Over(records);

    /// <summary>
    /// The records of these, or beneath them, that end the process a run is in where a test puts it (<see cref="CrashingRecords"/>);
    /// null where none do. What the engine starts past that end was never started (<see cref="RunnerOfAProcess"/>).
    /// </summary>
    public CrashingRecords? Crashes => this as CrashingRecords ?? (records as RecordsOver)?.Crashes;

    /// <summary>What holds the run's own records beneath it; null where it stands over none.</summary>
    public StepsLogHeld? StepsHeld => _records as StepsLogHeld;

    /// <inheritdoc/>
    public virtual void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        => _records?.Write(kind, snapshot, instance, from, to, attempt, detail);

    /// <inheritdoc/>
    public virtual FlowSnapshot Standing(FlowSnapshot snapshot)
        => _records?.Standing(snapshot) ?? snapshot;

    /// <inheritdoc/>
    public virtual FlowRunStatus Standing(FlowRunStatus status)
        => _records?.Standing(status) ?? status;

    /// <inheritdoc/>
    public virtual void WriteOwed()
        => _records?.WriteOwed();

    /// <inheritdoc/>
    public virtual bool Owes(string instance)
        => _records?.Owes(instance) ?? false;

    /// <inheritdoc/>
    public virtual void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
        => _records?.StepAnswered(snapshot, instance, asking);

    /// <inheritdoc/>
    public virtual void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        => _records?.Question(questions, refused);

    /// <inheritdoc/>
    public virtual void Updates(FlowUpdatesFile updates)
        => _records?.Updates(updates);

    /// <inheritdoc/>
    public virtual void FixPlan(string name, string plan)
        => _records?.FixPlan(name, plan);

    /// <inheritdoc/>
    public virtual void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid)
        => _records?.AffectedTests(ids, entries, unknownsSaid);

    /// <inheritdoc/>
    public virtual string NameAgent(OrchestrationRules.AgentNames names)
        => _records?.NameAgent(names) ?? names.Give();

    /// <inheritdoc/>
    public virtual void Spent(string instance, int attempt, FlowTurnSpend turn)
        => _records?.Spent(instance, attempt, turn);

    /// <inheritdoc/>
    public virtual void Flush()
        => _records?.Flush();

    /// <inheritdoc/>
    public virtual void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
        => _records?.Stand(standing, leftSought);

    /// <inheritdoc/>
    public virtual void Unstand()
        => _records?.Unstand();

    /// <inheritdoc/>
    public virtual (FlowTake? Taken, Exception? Unremoved) Hand(RunOwner engine)
        => _records?.Hand(engine) ?? (null, null);
}
