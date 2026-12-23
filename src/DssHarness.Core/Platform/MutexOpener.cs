namespace DssHarness.Core.Platform;

/// <summary>
/// How a named mutex of this machine is opened, and the clock the waits between two tries of it are timed on
/// (<see cref="MachineWideMutex.HoldAsync(string, string, TimeSpan, MutexOpener, CancellationToken, bool)"/>): the system's
/// (<see cref="OfTheSystem"/>), or what a test stands in for it, so an open the system refuses can be met on demand.
/// </summary>
/// <param name="Create">Opens the mutex of a name.</param>
/// <param name="Clock">Times the waits between two tries of an open the system failed.</param>
internal sealed record MutexOpener(Func<string, Mutex> Create, TimeProvider Clock)
{
    /// <summary>The system's: a named mutex of this machine, its tries timed on the system's clock.</summary>
    public static MutexOpener OfTheSystem { get; } = new(name => new Mutex(initiallyOwned: false, name), TimeProvider.System);
}
