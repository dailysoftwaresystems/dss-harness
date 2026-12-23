using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>How a test waits on a running session without sleeping: by a signal the session itself gives.</summary>
internal static class FlowSettling
{
    /// <summary>
    /// Waits until the running session has read every message posted before this call, and has walked its admission
    /// after each: an answer it refuses is read in its turn, after them. A message a step's runner posts from a
    /// continuation the test runs inline - a gate made without asynchronous continuations - is posted before the
    /// gate's completion returns, and so is among them. A session that ends or goes quiet without reading it fails the
    /// row, by no clock (<see cref="FlowSessionEnds.Weighed"/>).
    /// </summary>
    /// <param name="coordinator">The coordinator whose session runs.</param>
    /// <param name="cancellationToken">The test's own token.</param>
    public static async Task SettledAsync(this FlowCoordinator coordinator, CancellationToken cancellationToken)
        => Assert.Equal(FlowHandedOver.Refused, (await coordinator.Weighed(coordinator.OfferAnswerAsync("q0", "go")).WaitAsync(cancellationToken)).How);

    /// <summary>
    /// Waits, as <see cref="SettledAsync(FlowCoordinator, CancellationToken)"/> does, until the running session has read
    /// every message posted before this call - bounded by no clock, but by the session whose work the test counts: one that
    /// ends first hands the offer back cancelled, one that has ended before the offer fails the row at once, and one that asks
    /// for a step past the work declared for it is ended there by <paramref name="counting"/>'s token, which ends the wait with
    /// it. The test's own token ends what is left.
    /// </summary>
    /// <param name="coordinator">The coordinator whose session runs.</param>
    /// <param name="counting">The runner that counts the session's work, whose token the session runs under.</param>
    public static async Task SettledAsync(this FlowCoordinator coordinator, SessionSteps counting)
        => Assert.Equal(FlowHandedOver.Refused, (await coordinator.Weighed(coordinator.OfferAnswerAsync("q0", "go")).WaitAsync(counting.Token)).How);
}
