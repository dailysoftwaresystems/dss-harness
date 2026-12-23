using System.Runtime.InteropServices;

namespace DssHarness.Core.Execution;

/// <summary>
/// The process's own interrupts, taken for one command until let go: Ctrl+C everywhere, and off Windows SIGTERM and a
/// hang-up - each cancelled, so it never ends the process, and handed to the command as one interrupt, a hang-up said
/// apart. The one registration of them: for every command that counts its own interrupts
/// (<see cref="PointOfNoReturn.CountsItsOwnInterrupts"/>), a run's session and a side-task alike, by <see cref="Take"/>;
/// and for every other, by <see cref="StopAtTheFirst"/>, the first cancelling it and the second the system's hard stop.
/// </summary>
/// <remarks>
/// Windows ends a process whose console is closed whatever it answers, so the hang-up and SIGTERM are not taken there:
/// what a closed console leaves is what a crash leaves.
/// </remarks>
public sealed class TerminalSignals : IDisposable
{
    private readonly IReadOnlyList<PosixSignalRegistration> _registrations;

    private TerminalSignals(IReadOnlyList<PosixSignalRegistration> registrations) => _registrations = registrations;

    /// <summary>Takes the process's interrupts until the answer is disposed.</summary>
    /// <param name="interrupted">Told of each Ctrl+C, and off Windows of each SIGTERM.</param>
    /// <param name="hungUp">Told of each hang-up, off Windows.</param>
    public static TerminalSignals Take(Action interrupted, Action hungUp)
    {
        ArgumentNullException.ThrowIfNull(interrupted);
        ArgumentNullException.ThrowIfNull(hungUp);

        var registrations = new List<PosixSignalRegistration> { PosixSignalRegistration.Create(PosixSignal.SIGINT, Taken(interrupted)) };

        if (!OperatingSystem.IsWindows())
        {
            registrations.Add(PosixSignalRegistration.Create(PosixSignal.SIGTERM, Taken(interrupted)));
            registrations.Add(PosixSignalRegistration.Create(PosixSignal.SIGHUP, Taken(hungUp)));
        }

        return new TerminalSignals(registrations);
    }

    /// <summary>
    /// Takes the process's interrupts for a command that does not count its own, until the answer is disposed: the first -
    /// Ctrl+C, and off Windows SIGTERM - cancels <paramref name="stop"/>, after telling <paramref name="stopping"/>, and the
    /// process goes on until the command's work has stopped, however long that takes; every one after it is the hard stop
    /// the system gives any process, which ends this one where it stands, <paramref name="ending"/> told before the second
    /// does. A hang-up is left to the system as well: the terminal a line would be said to is gone.
    /// </summary>
    /// <param name="stop">Cancelled at the first interrupt: the command's own token.</param>
    /// <param name="stopping">Told of the first interrupt, before <paramref name="stop"/> is cancelled.</param>
    /// <param name="ending">Told of the second, before the system ends the process.</param>
    public static TerminalSignals StopAtTheFirst(CancellationTokenSource stop, Action stopping, Action ending)
    {
        var interrupted = StoppingAtTheFirst(stop, stopping, ending);
        var registrations = new List<PosixSignalRegistration> { PosixSignalRegistration.Create(PosixSignal.SIGINT, interrupted) };

        if (!OperatingSystem.IsWindows())
        {
            registrations.Add(PosixSignalRegistration.Create(PosixSignal.SIGTERM, interrupted));
        }

        return new TerminalSignals(registrations);
    }

    /// <summary>How each signal <see cref="StopAtTheFirst"/> takes is answered, counted over all of them.</summary>
    internal static Action<PosixSignalContext> StoppingAtTheFirst(CancellationTokenSource stop, Action stopping, Action ending)
    {
        ArgumentNullException.ThrowIfNull(stop);
        ArgumentNullException.ThrowIfNull(stopping);
        ArgumentNullException.ThrowIfNull(ending);

        var interrupts = 0;
        var said = false;

        return signal =>
        {
            var interrupt = Interlocked.Increment(ref interrupts);

            if (interrupt > 1)
            {
                // Left to the system: the process ends as an interrupt ends any process, at the second once it is told - but
                // never while the first still is, its terminal taking no line: the hard stop waits behind none.
                if (interrupt == 2 && Volatile.Read(ref said))
                {
                    ending();
                }

                return;
            }

            signal.Cancel = true;
            stopping();
            Volatile.Write(ref said, true);

            try
            {
                stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The command ended as the interrupt came: there is nothing left to stop.
            }
        };
    }

    /// <summary>Lets the process's interrupts go: from now on the process takes them as its own default.</summary>
    public void Dispose()
    {
        foreach (var registration in _registrations)
        {
            registration.Dispose();
        }
    }

    /// <summary>A signal taken as <paramref name="told"/>: the process is not ended by it.</summary>
    private static Action<PosixSignalContext> Taken(Action told)
        => signal =>
        {
            signal.Cancel = true;
            told();
        };
}
