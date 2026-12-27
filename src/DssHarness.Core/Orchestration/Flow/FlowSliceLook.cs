using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What <c>list_slices</c> answers a slice's agent: every other slice at work or paused (<see cref="FlowSlices"/>), each with
/// what it is to deliver, what its steps are doing and what its agent said last - of a step no agent talks in, what the run recorded of it last -, the paths it owns and the files it changed so
/// far. All of it is what the run's records hold and what a weighing of each slice's worktree tells, read as the agent asks:
/// no model words any of it, nothing of the run is written, and no lock of it is taken.
/// </summary>
/// <param name="store">Reads the run's records.</param>
/// <param name="identity">Tells whether the run's engine stands.</param>
/// <param name="states">What each step is doing.</param>
/// <param name="changes">Which files each slice changed.</param>
/// <param name="clock">The moment the slices are read.</param>
public sealed class FlowSliceLook(OrchestrationStore store, IProcessIdentity identity, FlowStepStates states, ItemChanges changes, TimeProvider clock)
{
    private readonly FlowRunOwner _owner = new(store, identity, clock);

    /// <summary>The other slices at work, a line each and what it is doing indented under it; a line that says so where there is none.</summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step whose agent asks: its own slice is left out.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">The run's records do not read, or the run is gone.</exception>
    public async Task<IReadOnlyList<string>> LinesAsync(FlowRunPlace place, HarnessContext context, string instance, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);

        if (OrchestratorService.EngineHeld(store, _owner, layout, out var stateGone) is not { } read)
        {
            throw new HarnessException(HarnessExit.Refused, stateGone ?? $"run '{place.Run}' holds no '{layout.FlowFile}'");
        }

        var (lines, gone) = await store.RecordsOfTheRunAsync(layout, () => ReadAsync(layout, place, context, read.Flow, read.Engine, instance, cancellationToken)).ConfigureAwait(false);

        return lines ?? throw new HarnessException(HarnessExit.Refused, gone!);
    }

    private async Task<IReadOnlyList<string>> ReadAsync(OrchestratorLayout layout, FlowRunPlace place, HarnessContext context, FlowFile flow, FlowEngineState engine, string instance, CancellationToken cancellationToken)
    {
        var asOf = clock.GetUtcNow();
        var items = FlowItems.Of(flow);
        var slices = FlowSlices.Of(flow, items);
        var own = slices.Holding(instance);
        var others = slices.UnderWay.Where(slice => slice != own).ToList();

        if (others.Count == 0)
        {
            return ["no other slice is at work"];
        }

        var now = others.SelectMany(slice => slice.Now).Select(step => step.Record.Instance).ToHashSet(StringComparer.Ordinal);
        var doing = states.Of(layout, flow, engine, step => now.Contains(step.Instance), asOf).ToDictionary(state => state.Kept.Step.Instance, StringComparer.Ordinal);
        var changed = await changes.PathsAsync(place, context, [.. others.Select(slice => slice.Named.Item!)], items, cancellationToken).ConfigureAwait(false);

        return [.. others.SelectMany(slice => LinesOf(slice, doing, changed[slice.Named.Item!], asOf))];
    }

    private static IEnumerable<string> LinesOf(FlowSlice slice, Dictionary<string, FlowStepState> doing, ItemPaths changed, DateTimeOffset asOf)
    {
        yield return $"{slice.Name} ({(slice.Standing == FlowSliceStanding.Paused ? "paused" : "at work")}){(slice.Aim is { } aim ? $": {ReportText.Printable(aim)}" : string.Empty)}";

        foreach (var step in slice.Now)
        {
            var record = step.Record;
            var state = doing.GetValueOrDefault(record.Instance);

            yield return $"  step {step.Spelling}: {(FlowStatus.WaitsSaid(record) ?? record.State.ToLowerInvariant())}{(state?.For is { } span && FlowStatus.IsRunning(record) ? $" for {FlowStatus.Span(span)}" : string.Empty)}";

            if (state?.Last is { } last)
            {
                // Its first line that says something is the brief; the rest is a read of the step's state away.
                var said = last.Text.ReplaceLineEndings("\n").Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).ToList();

                if (said.Count > 0)
                {
                    yield return $"    {(last.From == FlowStepLast.Stream ? "last said" : "the run last recorded")}{(last.At is { } at ? $" {FlowStatus.Span(FlowStatus.Since(at, asOf))} ago" : string.Empty)}: {ReportText.Printable(said[0].Trim())}"
                        + (said.Count > 1 ? $" (and {ReportText.Counted(said.Count - 1, "line")} more: {AgentTools.HarnessRead}, {OrchestratorStateService.CommandName}, this step)" : string.Empty);
                }
            }
        }

        yield return $"  owns: {(slice.Owns.Count == 0 ? "its plan names no path" : string.Join(", ", slice.Owns.Select(path => ReportText.Printable(path))))}";
        yield return $"  changed so far: {(changed.Files.Count > 0 ? string.Join(", ", changed.Files.Select(file => $"{ReportText.Printable(file.Path)} ({file.Change})")) : changed.Doubts.Count > 0 ? "not known" : "nothing")}";

        foreach (var doubt in changed.Doubts)
        {
            yield return $"  not told{(doubt.Path is { } path ? $" of {ReportText.Printable(path)}" : string.Empty)}: {doubt.Why}";
        }
    }
}
