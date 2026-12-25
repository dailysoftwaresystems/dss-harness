namespace DssHarness.Core.Processes;

/// <summary>
/// Tells of each failure no catch of this process's took, on any thread - which ends the process, past every catch: what a
/// held run's keeper records as its defect before the process ends (<see cref="Hosts.HostHeldRuns.RecordsDefects"/>).
/// </summary>
public interface IUnhandledFailures
{
    /// <summary>Calls <paramref name="failed"/> with what each such failure says, whole, until the watch is disposed.</summary>
    /// <param name="failed">Told what the failure says: its type, its message, and where it was thrown.</param>
    /// <returns>The watch, which ends once disposed.</returns>
    IDisposable Watch(Action<string> failed);
}

/// <summary>This process's failures no catch took (<see cref="AppDomain.UnhandledException"/>).</summary>
public sealed class UnhandledFailures : IUnhandledFailures
{
    private UnhandledFailures()
    {
    }

    /// <summary>This process's.</summary>
    public static UnhandledFailures Process { get; } = new();

    /// <inheritdoc/>
    public IDisposable Watch(Action<string> failed)
    {
        ArgumentNullException.ThrowIfNull(failed);

        UnhandledExceptionEventHandler told = (_, args) => failed(args.ExceptionObject?.ToString() ?? "a failure that said nothing of itself");
        AppDomain.CurrentDomain.UnhandledException += told;
        return new Unwatched(told);
    }

    /// <summary>Ends a watch, once.</summary>
    private sealed class Unwatched(UnhandledExceptionEventHandler told) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                AppDomain.CurrentDomain.UnhandledException -= told;
            }
        }
    }
}
