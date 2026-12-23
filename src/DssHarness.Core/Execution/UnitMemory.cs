using DssHarness.Core.Configuration;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Execution;

/// <summary>
/// How the memory in use on a machine holds back each unit of a leg's work that would run beside another of the leg's, by
/// the rule the machine declares: such a unit starts only while the memory is below the machine's limit, read as it asks.
/// The leg's only one is never held back - the machine took the leg by its memory already - so a leg always gets on,
/// whatever else fills the memory, and what waits here waits holding nothing of its own.
/// </summary>
/// <remarks>
/// A reading that cannot be taken changes nothing: the last one stands until the memory is read again, and memory that was
/// never read holds nothing back, as it holds back no leg.
/// </remarks>
/// <param name="gauge">Reads the memory in use.</param>
/// <param name="clock">Measures a wait.</param>
/// <param name="wait">Waits as long as it is given.</param>
/// <param name="rule">The rule the machine admits the leg by.</param>
/// <param name="tells">
/// For the unit named, what says what it waits for, and what is told the stages of its wait
/// (<see cref="AdmissionRequest.Told"/>), where anything is.
/// </param>
public sealed class UnitMemory(
    IMemoryGauge gauge,
    TimeProvider clock,
    Func<TimeSpan, CancellationToken, Task> wait,
    AdmissionRule rule,
    Func<string, (Action<string> Progress, Action<AdmissionTold>? Told)> tells)
{
    private readonly IMemoryGauge _gauge = gauge;
    private readonly TimeProvider _clock = clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait;
    private readonly AdmissionRule _rule = rule;
    private readonly Func<string, (Action<string> Progress, Action<AdmissionTold>? Told)> _tells = tells;
    private readonly Lock _reading = new();
    private MemoryReading? _last;

    /// <summary>
    /// The memory in use, read now where it can be and else as it was last read, where that is at the machine's limit or
    /// above it; <see langword="null"/> where it is below, or was never read.
    /// </summary>
    public MemoryReading? High()
    {
        lock (_reading)
        {
            _last = _gauge.Read().Reading ?? _last;

            return _last is { } last && last.Rounded >= _rule.MaxMemoryPercent ? last : null;
        }
    }

    /// <summary>The machine's limit, as a line gives it: <c>76%</c>.</summary>
    public string Limit => LegAdmission.Limit(_rule);

    /// <summary>
    /// Waits until <paramref name="unit"/> may go on, as <paramref name="goesOn"/> says: one wait, said as one, however
    /// often others of its leg's go on before it.
    /// </summary>
    /// <param name="unit">The unit that waits.</param>
    /// <param name="risen">
    /// The reading that kept it from starting, where one just did: the memory is then read again only once a pause has
    /// passed. <see langword="null"/> where it only now asks.
    /// </param>
    /// <param name="goesOn">
    /// Asked whether it goes on, of whether the memory was just read below the machine's limit: <see langword="null"/>
    /// where it does, and else what ends as it is to be asked again, whatever the memory - once none of its leg's others
    /// runs, or is about to.
    /// </param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task WaitAsync(string unit, MemoryReading? risen, Func<bool, Task?> goesOn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(goesOn);

        var (progress, told) = _tells(unit);
        var started = _clock.GetTimestamp();
        var below = false;
        long? saidAt = null;

        try
        {
            while (goesOn(below) is { } alone)
            {
                var reading = risen ?? High();

                below = reading is null;
                risen = null;

                if (reading is not { } high)
                {
                    continue;
                }

                if (saidAt is not { } said)
                {
                    told?.Invoke(new AdmissionTold(AdmissionStage.Memory));
                    progress($"waits for the memory {high.Describe()} to fall below {Limit}, or for its leg's others to end");
                    saidAt = _clock.GetTimestamp();
                }
                else if (_clock.GetElapsedTime(said) >= LegAdmission.SaidAgainEvery)
                {
                    progress($"still waits for the memory {high.Describe()} to fall below {Limit}, or for its leg's others to end, after {LedgerReport.SaidDuration(_clock.GetElapsedTime(started))}");
                    saidAt = _clock.GetTimestamp();
                }

                await PauseAsync(LegAdmission.Pause(_rule.Poll, _rule.Poll, _clock.GetElapsedTime(saidAt.Value)), alone, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (saidAt is not null)
            {
                told?.Invoke(new AdmissionTold(AdmissionStage.Ended));
            }
        }
    }

    /// <summary>Waits <paramref name="pause"/>, or until <paramref name="alone"/> ends.</summary>
    private async Task PauseAsync(TimeSpan pause, Task alone, CancellationToken cancellationToken)
    {
        using var pausing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var paused = _wait(pause, pausing.Token);

        if (await Task.WhenAny(paused, alone).ConfigureAwait(false) != paused)
        {
            await pausing.CancelAsync().ConfigureAwait(false);
        }

        try
        {
            await paused.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (pausing.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The pause alone, which the leg's others ended.
        }
    }
}
