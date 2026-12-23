using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>How a host's agent counts the beat of the machine that asked, and the time between its looks at it.</summary>
public sealed record HostAgentPatience
{
    /// <summary>What a request's beat seconds are counted in: a second.</summary>
    public TimeSpan BeatUnit { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The clock the silence on a request's input is measured by: the machine's own, and another only where a test moves
    /// one by hand - measured by the machine's, a test of a beat that goes on is a race between two timers, lost
    /// whenever the machine is busy for longer than the silence it counts.
    /// </summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// How the time between two looks at that silence passes: a delay, and otherwise only where a test steps
    /// <see cref="Clock"/> itself.
    /// </summary>
    public Func<TimeSpan, CancellationToken, Task> Pause { get; init; } = Task.Delay;

    /// <summary>
    /// Told once a held run's keeper watches the run's input no more, however the watch ended: the sign that stops the run
    /// dealt with whole - recorded, said and the run's token cancelled, or whatever dealing with it raised - or the run
    /// answered first. Nothing, and otherwise only where a test's run ends of itself then, so that one its keeper failed to
    /// stop fails its row rather than running for ever.
    /// </summary>
    public Action? Unwatched { get; init; }

    /// <summary>
    /// The silence <paramref name="request"/>'s beat lets pass before the machine that asked is taken to have gone:
    /// <see cref="HostAgentProtocol.BeatsMissed"/> of its beats; <see langword="null"/> where it writes none.
    /// </summary>
    /// <param name="request">The request whose machine writes the beat.</param>
    public TimeSpan? SilenceOf(HostAgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.BeatSeconds > 0 ? BeatUnit * ((long)request.BeatSeconds * HostAgentProtocol.BeatsMissed) : null;
    }

    /// <summary>
    /// Waits until nothing has been heard for <paramref name="silence"/>, by <see cref="Clock"/>: looked at
    /// <see cref="HostAgentProtocol.SilenceLooks"/> times in that long, and at least every <see cref="Waiting.Waits.SaidEvery"/>, so the
    /// silence of a beat of any length is waited in looks that each fit a timer. The one rule of a beat fallen silent, for an
    /// agent serving a request and one relaying a held run alike.
    /// </summary>
    /// <param name="silence">The silence that tells the machine that asked has gone.</param>
    /// <param name="heard">When anything was last heard, as a timestamp of <see cref="Clock"/>.</param>
    /// <param name="watched">Ends the watch.</param>
    /// <returns>Whether the silence passed; <see langword="false"/> where <paramref name="watched"/> ended the watch first.</returns>
    public async Task<bool> SilentAsync(TimeSpan silence, Func<long> heard, CancellationToken watched)
    {
        ArgumentNullException.ThrowIfNull(heard);

        var look = Waiting.Waits.Shorter(silence / HostAgentProtocol.SilenceLooks, Waiting.Waits.SaidEvery);

        try
        {
            while (Clock.GetElapsedTime(heard()) < silence)
            {
                await Pause(look, watched).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (KnownCauses.Stop(ex) || ex is ObjectDisposedException)
        {
            return false;
        }

        return true;
    }
}

/// <summary>What a host's agent does when what it started will not stop.</summary>
public interface IHostAgentLastResort
{
    /// <summary>
    /// Ends every process this one started, each with everything it started, and says what that came to, as words that
    /// finish a sentence: what was ended, or why nothing could be. It never throws: the agent ends whatever this finds.
    /// </summary>
    Task<string> EndStartedAsync();

    /// <summary>
    /// Whether anything this process started still runs, as the process table says - never the program the table was read
    /// through (<see cref="ProcessTableReading.Reader"/>); <see langword="false"/> where the table cannot say, since nothing
    /// is then known to run - and <see cref="EndStartedAsync"/> says why it listed none.
    /// </summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    Task<bool> AnyStartedRunsAsync(CancellationToken cancellationToken);

    /// <summary>Ends this process with <paramref name="exitCode"/>: it returns only where a test stands in for it.</summary>
    /// <param name="exitCode">The code this process ends with.</param>
    void End(int exitCode);
}

/// <summary>What ending the processes an agent started came to.</summary>
/// <param name="Ended">The id of each child ended, with everything it started, in the order of their ids.</param>
/// <param name="Left">The id of each child that could not be ended.</param>
/// <param name="Unlisted">Why the children could not be told from the table; <see langword="null"/> where they could.</param>
public sealed record LastResortOutcome(IReadOnlyList<int> Ended, IReadOnlyList<int> Left, string? Unlisted)
{
    /// <summary>What it came to, as words that finish a sentence about the agent.</summary>
    public string Said
    {
        get
        {
            if (Unlisted is not null)
            {
                return $"what it started could not be listed - {Unlisted.TrimEnd('.')} - so none of it was ended";
            }

            if (Ended.Count == 0 && Left.Count == 0)
            {
                return "nothing it started was still running";
            }

            static string Ids(IReadOnlyList<int> ids) => string.Join(", ", ids.Select(id => string.Create(CultureInfo.InvariantCulture, $"pid {id}")));

            var ended = Ended.Count switch
            {
                0 => null,
                1 => $"1 process it started was ended, with what that started ({Ids(Ended)})",
                _ => string.Create(CultureInfo.InvariantCulture, $"{Ended.Count} processes it started were ended, each with what it started ({Ids(Ended)})"),
            };
            var left = Left.Count == 0 ? null : string.Create(CultureInfo.InvariantCulture, $"{Left.Count} it started could not be ended ({Ids(Left)})");

            return ReportText.Apart(new[] { ended, left }.OfType<string>());
        }
    }
}

/// <inheritdoc cref="IHostAgentLastResort"/>
/// <remarks>
/// A command cancelled here stops its children and reads what they wrote to the end, and that reading never ends where
/// something a child started keeps the pipe: a compiler's server, a daemon a build tool left behind. The machine that
/// asked has gone by then, so nothing is waiting for a tidy end, and a host held by a run nobody reads cannot be updated
/// or used.
/// </remarks>
/// <param name="processes">Reads what is running.</param>
/// <param name="platform">Says which machine this is.</param>
public sealed class HostAgentLastResort(IProcessTable processes, IHostPlatform platform) : IHostAgentLastResort
{
    /// <summary>The program Windows runs a console in, as the process table names it.</summary>
    private const string ConsoleHost = "conhost";

    private readonly IProcessTable _processes = processes;
    private readonly IHostPlatform _platform = platform;

    /// <inheritdoc/>
    /// <remarks>
    /// The process table is read to its end, however long it takes to answer: a table that never answers is the system's
    /// own fault, and the agent's own stop - which led here - stands over it.
    /// </remarks>
    public async Task<string> EndStartedAsync()
    {
        try
        {
            return (await EndStartedByAsync(_processes, _platform, Environment.ProcessId, CancellationToken.None).ConfigureAwait(false)).Said;
        }
        catch (Exception ex)
        {
            // Whatever the table raised - the program it is read through not starting among them: nothing listed is
            // nothing ended, said as that, and the agent ends all the same.
            return new LastResortOutcome([], [], ex.Message).Said;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> AnyStartedRunsAsync(CancellationToken cancellationToken)
    {
        var reading = await _processes.ReadAsync(cancellationToken).ConfigureAwait(false);

        return reading.Degraded is null && StartedBy(reading, _platform, Environment.ProcessId).Any();
    }

    /// <inheritdoc/>
    public void End(int exitCode) => Environment.Exit(exitCode);

    /// <summary>
    /// Ends every process <paramref name="parent"/> started, each with everything it started, waiting for none of them to
    /// go, and says which.
    /// </summary>
    /// <param name="processes">Reads what is running.</param>
    /// <param name="platform">Says which machine this is.</param>
    /// <param name="parent">The process whose children go.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <remarks>
    /// <para>
    /// Which processes it started is the table's own relation (<see cref="SampledProcess.ParentId"/>), decided as the table
    /// is read by the relation the walk of a tree keeps, and read here as it is, never decided again: on Linux and macOS
    /// the parent the system names now, on Windows - which goes on naming a parent that has gone - the creator made before
    /// the child, so one some earlier holder of the id started is never named its child, and left alone. No clock decides
    /// it: a start read against another, a wall clock's that stepped, or one that counts from the machine's start held
    /// against this process's own start as the runtime tells it, once read every child as older than its parent and
    /// ended none. A table that could not be read whole names no parents, and says why instead.
    /// </para>
    /// <para>
    /// Nor is the console it runs in anything it started. Windows lists that - a <c>conhost</c> - as the child of a
    /// process started with a console of its own, and ends what runs in a console once that has ended: ended here, it
    /// was counted as a process the request had started, and the agent's last words and exit code were left to whether
    /// it got to them first. One started for what the agent started is that process's child, and goes with it.
    /// </para>
    /// <para>
    /// Nor is the program the table was read through (<see cref="ProcessTableReading.Reader"/>), on any system: PowerShell
    /// on Windows and <c>ps</c> on macOS list themselves among the processes this one started, so every reading named one,
    /// and whether anything it started still runs was answered yes for as long as the agent ran. A child that has ended
    /// since the table listed it is passed over, not counted.
    /// </para>
    /// </remarks>
    internal static async Task<LastResortOutcome> EndStartedByAsync(IProcessTable processes, IHostPlatform platform, int parent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(platform);

        var reading = await processes.ReadAsync(cancellationToken).ConfigureAwait(false);

        if (reading.Degraded is { } degraded)
        {
            return new LastResortOutcome([], [], degraded);
        }

        var ended = new List<int>();
        var left = new List<int>();

        foreach (var child in StartedBy(reading, platform, parent))
        {
            try
            {
                using var process = Process.GetProcessById(child.Id);
                using var kept = new EndedProcesses(ProcessEnds.Machine);

                Containment.EndTree(process, group: false, kept);
                ended.Add(child.Id);
            }
            catch (ArgumentException)
            {
                // It ended meanwhile - the query that listed it among them.
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException)
            {
                // It cannot be signalled, or something it started cannot: said, and the rest still go.
                left.Add(child.Id);
            }
        }

        return new LastResortOutcome(ended, left, null);
    }

    /// <summary>
    /// The processes <paramref name="reading"/> lists as started by <paramref name="parent"/>, by its own relation of which
    /// started which (<see cref="SampledProcess.ParentId"/>), in the order of their ids: never the console it runs in, nor
    /// the program the reading was read through (see <see cref="EndStartedByAsync"/>).
    /// </summary>
    private static IEnumerable<SampledProcess> StartedBy(ProcessTableReading reading, IHostPlatform platform, int parent)
    {
        var itsConsole = platform.Current == PlatformId.Windows;

        return reading.Processes
            .Where(process => process.ParentId == parent && process.Id != parent && process.Id != reading.Reader)
            .Where(process => !(itsConsole && string.Equals(process.Name, ConsoleHost, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(process => process.Id);
    }
}
