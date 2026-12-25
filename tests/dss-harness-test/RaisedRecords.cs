using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>The record of a visit an ending raised, for a row that writes a run's records itself.</summary>
internal static class RaisedRecords
{
    /// <summary>
    /// <paramref name="visit"/> with what the engine records of a visit the ending of <paramref name="source"/> raised: its source and
    /// the attempt of it whose ending raised it, and, for a visit of the recovery, what it puts right - the source's
    /// failure, or <paramref name="issue"/> - and, where it ended done, what it sent the run back to: the step whose failure
    /// it took, and nothing for an issue. A record that leaves one of them out is in a shape no release since 0.7.0 wrote,
    /// which every reader refuses (<see cref="FlowStepRecord.OnlyOlderReleasesWrote"/>). The failed step is named as a row
    /// names every declared step, by its dotted path, which a release up to 0.7.2 wrote; <see cref="DeclaredSteps.ByPlace"/>
    /// makes of the run's records those this build writes, each by its place.
    /// </summary>
    /// <param name="visit">The visit's record, its instance named by its spelling; the recovery's is named <c>recover</c>.</param>
    /// <param name="source">The instance whose ending raised it, by its spelling.</param>
    /// <param name="issue">The issue a visit of the recovery fixes; null for one that puts a failure right.</param>
    public static FlowStepRecord RaisedFor(this FlowStepRecord visit, string source, FlowPreExistingReport? issue = null)
    {
        var raised = visit with { RaisedBy = source, RaisedByAttempt = 1 };

        if (!string.Equals(OrchestrationKit.Spelt.PathOf(visit.Instance).Split('.')[^1], "recover", StringComparison.Ordinal))
        {
            return raised;
        }

        var scope = source.LastIndexOf('.') is >= 0 and var end ? source[..end] : string.Empty;
        var done = visit.State == nameof(FlowInstanceState.Done);

        return raised with
        {
            Thread = issue is null ? new FlowRecoveryThread(scope, OrchestrationKit.Spelt.PathOf(source)) : FlowRecoveryThread.OfIssue(scope, issue),
            Reruns = !done ? null : issue is null ? [source] : [],
        };
    }
}
