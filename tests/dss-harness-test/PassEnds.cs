using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's records - on the disk, or nowhere - and what is done as each pass of the engine ends, once they are flushed and
/// before the engine waits: so a row ends a step, or asks something of the run, at one exact point of every pass, on the
/// engine's own thread.
/// </summary>
/// <param name="kept">The records written through; null where the run has none.</param>
/// <param name="ended">What is done as a pass ends.</param>
/// <param name="updated">What is told the run's plan updates as each change of them is written; null for nothing.</param>
/// <param name="told">Called with what each change of the run says beside its states, where it says something.</param>
internal sealed class PassEnds(IFlowRecords? kept, Action ended, Action<FlowUpdatesFile>? updated = null, Action<string>? told = null) : RecordsOver(kept)
{
    public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
    {
        base.Write(kind, snapshot, instance, from, to, attempt, detail);

        if (detail is not null)
        {
            told?.Invoke($"    {kind}: {detail}");
        }
    }

    public override void Updates(FlowUpdatesFile updates)
    {
        base.Updates(updates);
        updated?.Invoke(updates);
    }

    public override void Flush()
    {
        base.Flush();
        ended();
    }
}
