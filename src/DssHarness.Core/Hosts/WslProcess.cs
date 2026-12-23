using System.Globalization;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>A process of a host's.</summary>
/// <param name="Id">Its id there.</param>
/// <param name="Stamp">
/// What tells it from another later given its id, as the host reads it (<see cref="Execution.IProcessIdentity.Current"/>);
/// <see langword="null"/> where the host could not read it.
/// </param>
public sealed record HostProcess(int Id, string? Stamp = null);

/// <summary>Whether a process of a WSL distribution has ended, for who lost what it started there.</summary>
internal static class WslProcess
{
    private const string Gone = "gone";

    /// <summary>
    /// Whether <paramref name="process"/> has ended in the distribution <paramref name="connection"/> reaches, and where
    /// that cannot be told, why. Nothing runs in a distribution that is not running, which is asked nothing: asking it
    /// would start it. Where WSL does not list which run, as it may not where none does, the distribution is asked all the
    /// same: one that had stopped says that its process has gone.
    /// </summary>
    /// <param name="hostCommands">Asks WSL, and the distribution.</param>
    /// <param name="connection">How the distribution is reached.</param>
    /// <param name="process">The process.</param>
    /// <param name="says">Told what a program that asked left running.</param>
    /// <param name="cancellationToken">Stops asking.</param>
    public static async Task<(bool Ended, string? Untold)> EndedAsync(
        IHostCommandRunner hostCommands,
        HostConnection connection,
        HostProcess process,
        Action<string> says,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hostCommands);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(process);

        var id = process.Id.ToString(CultureInfo.InvariantCulture);

        // The boot's id, and then the process's own status, or that nothing carries its id. Asked of the distribution's
        // kernel, and not of the tool there, which another version may have replaced since.
        var asks = $"cat {ProcStat.BootIdPath} && if [ -e /proc/{id} ]; then cat /proc/{id}/stat; else echo {Gone}; fi";

        try
        {
            var listed = await hostCommands.ListRunningWslDistributionsAsync(cancellationToken).SayingUnreached("WSL listing the distributions running", says).ConfigureAwait(false);

            if (listed.Succeeded
                && WslPageCache.Running(listed.StandardOutput) is { } running
                && connection.Distribution is { } distribution
                && !running.Contains(distribution))
            {
                return (true, null);
            }

            var read = await hostCommands
                .RunAsync(connection, new HostCommand { Program = "sh", Arguments = ["-c", asks], StandardInput = string.Empty }, cancellationToken)
                .SayingUnreached($"{connection.Host}: asking whether process {id} runs", says)
                .ConfigureAwait(false);

            // A distribution that is there no more took all that ran in it along.
            return HostProbes.IsMissingDistribution(read.StandardOutput + read.StandardError) ? (true, null)
                : Ended(read.StandardOutput, process) is { } ended ? (ended, null)
                : (false, HostProbes.Failure($"{connection.Host} did not say whether process {id} runs there", read, connection));
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Whether <paramref name="said"/> - the boot's id, and on the next line a process's status or that none is there -
    /// says that <paramref name="process"/> has ended: nothing carries its id, or another does that started at another
    /// time, or in another boot. <see langword="null"/> where it says neither, as one cut short does.
    /// </summary>
    /// <param name="said">What the distribution printed.</param>
    /// <param name="process">The process asked about.</param>
    internal static bool? Ended(string said, HostProcess process)
    {
        var lines = LineSplitter.LinesOf(said).Select(line => line.Trim()).ToList();

        if (lines is not [var boot, { Length: > 0 } status] || !Guid.TryParse(boot, out _))
        {
            return null;
        }

        return status == Gone ? true
            : ProcStat.Stamp(status, boot) is not { } stamp ? null
            : process.Stamp is { } recorded && !string.Equals(stamp, recorded, StringComparison.Ordinal);
    }
}
