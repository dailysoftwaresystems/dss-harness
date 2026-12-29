namespace DssHarness.Core.Waiting;

/// <summary>
/// A clock whose time does not pass by itself, and which tells a wait for the time from a pause beside a work that runs: the work's own end ends that one, and the time only has it told
/// (<see cref="Waits.ForAsync"/>, <see cref="Waits.WhileMovingAsync"/>). A clock that is none has both waited as every delay is.
/// </summary>
internal interface IBesideWork
{
    /// <summary>A pause of <paramref name="pause"/> of this clock beside a work that runs.</summary>
    /// <param name="pause">How long it is, to the wait's next telling.</param>
    /// <param name="cancellationToken">Ends it, as the work has.</param>
    Task UntilAsync(TimeSpan pause, CancellationToken cancellationToken);
}
