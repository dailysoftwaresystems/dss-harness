namespace DssHarness.Core.Execution;

/// <summary>
/// Who is told of each phase a leg's work runs, as it begins and as it ends: the run's own record (<see cref="RunLog"/>), so
/// whoever asks what the run is doing knows which logs are being written, and which are done.
/// </summary>
/// <remarks>Told from the work's own tasks, several phases at once: an implementation takes calls from any thread.</remarks>
public interface IPhaseWatch
{
    /// <summary>A phase began: its log is open, its header written.</summary>
    /// <param name="request">The phase.</param>
    /// <param name="logged">Whether its log could be written; where it could not, what is at its place is no log of this phase.</param>
    /// <param name="stamped">Whether its stamp record could be made (<see cref="PhaseClock"/>), and so is this phase's.</param>
    /// <param name="from">Where in the log its program's own lines begin, below the header.</param>
    void Began(PhaseRequest request, bool logged, bool stamped, long from);

    /// <summary>A phase that began has ended, its log closed by its exit line.</summary>
    /// <param name="request">The phase.</param>
    /// <param name="exitCode">The code its program ended in; <see langword="null"/> where it was stopped.</param>
    /// <param name="stopped">The bound that stopped it, where one did.</param>
    /// <param name="took">How long it ran, by the monotonic clock.</param>
    void Ended(PhaseRequest request, int? exitCode, PhaseStop stopped, TimeSpan took);

    /// <summary>A phase that began was ended by what was raised - a stop of the run, a failure: its log may hold no exit line.</summary>
    /// <param name="request">The phase.</param>
    void Cut(PhaseRequest request);
}

/// <summary>
/// The watch each phase a leg's work starts tells, for as long as that work runs: entered by the run of the leg, read by
/// <see cref="PhaseRunner"/> for each phase. Each leg's work holds its own: legs run at once, each in a flow of its own, and
/// what one enters never reaches another's.
/// </summary>
public static class PhaseWatch
{
    private static readonly AsyncLocal<IPhaseWatch?> Ambient = new();

    /// <summary>The watch the phases started here tell; null where none is held.</summary>
    public static IPhaseWatch? Current => Ambient.Value;

    /// <summary>Holds <paramref name="watch"/> for every phase started in this flow until the answer is disposed.</summary>
    /// <param name="watch">The watch.</param>
    /// <returns>What puts back the watch held before.</returns>
    public static IDisposable Enter(IPhaseWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);

        var before = Ambient.Value;
        Ambient.Value = watch;

        return new Left(before);
    }

    private sealed class Left(IPhaseWatch? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}
