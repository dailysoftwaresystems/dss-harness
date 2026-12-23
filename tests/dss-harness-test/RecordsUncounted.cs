using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records whose writes are no part of a count (<see cref="Work"/>): what a write costs is a step for each letter of the
/// path it is made at, and what the disk has it do again, so it is the machine's, where a row counts the engine's own work.
/// </summary>
/// <param name="records">The records written through.</param>
internal sealed class RecordsUncounted(IFlowRecords records) : RecordsOver(records)
{
    /// <inheritdoc/>
    public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        => Apart(() => base.Write(kind, snapshot, instance, from, to, attempt, detail));

    /// <inheritdoc/>
    public override void WriteOwed() => Apart(base.WriteOwed);

    /// <inheritdoc/>
    public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        => Apart(() => base.Question(questions, refused));

    /// <inheritdoc/>
    public override void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
        => Apart(() => base.StepAnswered(snapshot, instance, asking));

    /// <inheritdoc/>
    public override void Updates(FlowUpdatesFile updates) => Apart(() => base.Updates(updates));

    /// <inheritdoc/>
    public override void FixPlan(string name, string plan) => Apart(() => base.FixPlan(name, plan));

    /// <inheritdoc/>
    public override void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, bool beganSchema1, IReadOnlyList<string> unknownsSaid)
        => Apart(() => base.AffectedTests(ids, entries, beganSchema1, unknownsSaid));

    /// <inheritdoc/>
    public override void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
        => Apart(() => base.Stand(standing, leftSought));

    /// <inheritdoc/>
    public override void Unstand() => Apart(base.Unstand);

    /// <inheritdoc/>
    public override void Flush() => Apart(base.Flush);

    private static void Apart(Action write)
        => _ = Work.Uncounted(() =>
        {
            write();
            return true;
        });
}
