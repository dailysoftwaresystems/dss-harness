using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records with a crash where a test puts one: the first write of the run's updates that <c>picks</c> chooses
/// - or the first change of a step that <c>picksStep</c> chooses, the first change whose run <c>picksRun</c> chooses, or
/// the first write of the run's questions that <c>picksQuestions</c> chooses - reaches the disk where <c>lands</c> says
/// so, and nothing after it does - the process ended there. What the engine goes on doing in memory is never written, so
/// a coordinator that takes the run up from the disk meets the run as the crash left it.
/// </summary>
/// <param name="inner">The run's records.</param>
/// <param name="picks">Chooses the write of the run's updates the process ends at.</param>
/// <param name="lands">Whether that write reaches the disk before the process ends.</param>
/// <param name="picksStep">Chooses the change of a step the process ends at, by the instance and the state it goes to; null for none.</param>
/// <param name="picksRun">Chooses the change the process ends at by the run as that change writes it whole; null for none.</param>
/// <param name="picksQuestions">Chooses the write of the run's questions the process ends at, by every question it writes; null for none.</param>
internal sealed class CrashingRecords(IFlowRecords inner, Func<FlowUpdatesFile, bool> picks, bool lands = true, Func<string?, string?, bool>? picksStep = null, Func<FlowSnapshot, bool>? picksRun = null, Func<IReadOnlyList<FlowQuestionEntry>, bool>? picksQuestions = null) : RecordsOver(inner)
{
    private bool _ended;

    /// <summary>The run's instances, as the last change written held them: what a chooser is handed names each by its spelling.</summary>
    private FlowInstanceTree _ids = OrchestrationKit.Spelt;

    /// <summary>Whether the process has ended: nothing written from here on reaches the disk.</summary>
    public bool Ended => _ended;

    /// <inheritdoc/>
    public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
    {
        if (_ended)
        {
            return;
        }

        _ids = snapshot.Ids ?? _ids;
        var picked = kind == FlowChangeKind.Step && picksStep?.Invoke(snapshot.Said(instance), to) == true || picksRun?.Invoke(snapshot.Said()) == true;

        if (!picked || lands)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }

        _ended = picked;
    }

    /// <inheritdoc/>
    public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
    {
        if (_ended)
        {
            return;
        }

        var picked = picksQuestions?.Invoke(SpeltRun.Many(questions, _ids)) == true;

        if (!picked || lands)
        {
            base.Question(questions, refused);
        }

        _ended = picked;
    }

    /// <inheritdoc/>
    public override void FixPlan(string name, string plan)
    {
        if (!_ended)
        {
            base.FixPlan(name, plan);
        }
    }

    /// <inheritdoc/>
    public override void Updates(FlowUpdatesFile updates)
    {
        if (_ended)
        {
            return;
        }

        var picked = picks(SpeltRun.Spelt(updates, _ids));

        if (!picked || lands)
        {
            base.Updates(updates);
        }

        _ended = picked;
    }

    /// <inheritdoc/>
    public override void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, bool beganSchema1, IReadOnlyList<string> unknownsSaid)
    {
        if (!_ended)
        {
            base.AffectedTests(ids, entries, beganSchema1, unknownsSaid);
        }
    }

    /// <inheritdoc/>
    public override void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
    {
        if (!_ended)
        {
            base.StepAnswered(snapshot, instance, asking);
        }
    }

    /// <inheritdoc/>
    public override void Flush()
    {
        if (!_ended)
        {
            base.Flush();
        }
    }

    /// <inheritdoc/>
    public override void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
    {
        if (!_ended)
        {
            base.Stand(standing, leftSought);
        }
    }

    /// <inheritdoc/>
    public override void Unstand()
    {
        if (!_ended)
        {
            base.Unstand();
        }
    }

    /// <inheritdoc/>
    public override (FlowTake? Taken, Exception? Unremoved) Hand(RunOwner engine) => _ended ? (null, null) : base.Hand(engine);
}
