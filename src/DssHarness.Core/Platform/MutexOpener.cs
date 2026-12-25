using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Waiting;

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

    /// <summary>This machine: its account's home, which no variable moves, and what tells it from every other.</summary>
    private static readonly HostPlatform Here = new();

    /// <summary>Whether what keeps the files from being held was said already.</summary>
    private int _said;

    /// <summary>
    /// The directory every opener's files are kept in unless it says its own (<see cref="Locks"/>): the account's, null where the
    /// system keeps no home for it. Set by the tests alone, whose processes keep their own.
    /// </summary>
    internal static Func<string?> LocksOfTheAccount { get; set; } = () => LocksOf(Here);

    /// <summary>The directory the files of the account of <paramref name="host"/> are kept in; null where the system keeps no home for it.</summary>
    /// <param name="host">The machine: its account's home and its system.</param>
    internal static string? LocksOf(IHostPlatform host) => UserState.AccountIsolationDirectory(host) is { } account ? GitWorkRecords.LocksIn(account) : null;

    /// <summary>The directory the file each mutex is held by besides itself is kept in (<see cref="MutexFile"/>), whole; null where there is none.</summary>
    public Func<string?> Locks { get; init; } = () => LocksOfTheAccount();

    /// <summary>How that directory and its files are acted on.</summary>
    public IHeldNative Native { get; init; } = HeldDirectory.SystemNative;

    /// <summary>
    /// The file the mutex <paramref name="name"/> is held by besides itself; null on Windows, whose named mutex is one whatever the
    /// environment, and where there is no directory to keep it in, which is said (<see cref="Alone"/>).
    /// </summary>
    /// <param name="name">The mutex's name.</param>
    public MutexFile? FileOf(string name)
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }

        if (Locks() is not { } locks)
        {
            Alone("the system keeps no home for this account");
            return null;
        }

        return new MutexFile(Native, locks, MutexFile.NameOf(name, Here.MachineId.Id));
    }

    /// <summary>
    /// Says, once for this opener, that a mutex is held by itself alone (<see cref="WaitTold.Alone"/>): to the running operation's
    /// teller (<see cref="Waits.Told"/>).
    /// </summary>
    /// <param name="why">What keeps its file from being held.</param>
    public void Alone(string why)
    {
        if (Interlocked.Exchange(ref _said, 1) == 0)
        {
            Waits.Told(WaitTold.Alone(why));
        }
    }
}
