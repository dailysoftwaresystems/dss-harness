using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Hosts;

/// <summary>How a command of this tool run on a host ended (<see cref="HostToolRun"/>).</summary>
/// <param name="ExitCode">The command's own code; <see langword="null"/> where it never reported how it finished.</param>
/// <param name="Unfinished">Why it never did, naming the host and the command; <see langword="null"/> where it did.</param>
/// <param name="Cut">
/// That the end of what it printed may be missing, naming the host, where the connection was lost as it ended: its end is told on standard error alone, which may
/// arrive where the last of its output, a stream of its own, did not. The code stands. <see langword="null"/> otherwise.
/// </param>
internal sealed record HostToolEnd(int? ExitCode, string? Unfinished, string? Cut = null);

/// <summary>
/// Runs one DssHarness command on a host that can run it (<see cref="HostReport.Session"/>), in a directory of the host's, each
/// line it writes handed on as it arrives: the one way a command of a person's, and a question of a command's own, is run there.
/// </summary>
/// <param name="hostCommands">Starts the host's DssHarness.</param>
/// <param name="output">Where a wait on the connection is said.</param>
internal sealed class HostToolRun(IHostCommandRunner hostCommands, IHarnessOutput output)
{
    /// <summary>Runs <paramref name="arguments"/> there.</summary>
    /// <param name="commandName">The command that asks, which what is said here is prefixed with.</param>
    /// <param name="report">The host, as it was inspected.</param>
    /// <param name="session">How it is reached.</param>
    /// <param name="directory">The directory it runs in, as the host is asked it.</param>
    /// <param name="arguments">The command and its arguments, as they would be typed after the tool's name.</param>
    /// <param name="onOutput">Takes each line it writes to its standard output, the host named as the configuration declares it.</param>
    /// <param name="onError">Takes each line it writes to its standard error, so named too.</param>
    /// <param name="cancellationToken">Stops the command, on the host as well as here.</param>
    public async Task<HostToolEnd> RunAsync(
        string commandName,
        HostReport report,
        HostSession session,
        string directory,
        IReadOnlyList<string> arguments,
        Action<string> onOutput,
        Action<string> onError,
        CancellationToken cancellationToken)
    {
        var nonce = HostAgentProtocol.NewNonce();

        var request = new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Run,
            Directory = directory,
            Arguments = [.. arguments],

            // As a sync's own requests carry it: a command run here is the host's work for as long as it
            // takes, and a host that sleeps part way through leaves the reader a command that never said
            // how it finished. Read from this machine's configuration, which is the one that has it.
            KeepAwake = [.. report.KeepAwake],
            KeepAwakeEnvironment = new(report.KeepAwakeEnvironment),
            KeepAwakeDirectories = [.. report.ProgramDirectories.All],
            Nonce = nonce,
        };

        var lines = new HostAgentLines(nonce);

        var result = await hostCommands.RunAsync(
            session.Connection,
            new HostCommand
            {
                Program = session.ToolPath,
                Arguments = output.IsVerbose
                    ? [HostAgentProtocol.CommandName, HostAgentProtocol.VerboseOption]
                    : [HostAgentProtocol.CommandName],

                // One line, with the input then held open while the command runs: stopping this process ends the
                // input on the host, which cancels the command there instead of leaving it running.
                StandardInput = HostAgentProtocol.Input(request),
                HoldStandardInputOpen = true,
                StandardInputBeat = HostAgentProtocol.BeatOf(request),

                // Both streams are handed on line by line as they arrive, and are as long as what the command prints:
                // the end of each is all the result keeps, for the message that says how the command ended.
                OutputKept = StreamKept.Tail,
                ErrorKept = StreamKept.Tail,
                OnOutputLine = line =>
                {
                    if (lines.Output(line))
                    {
                        onOutput(HostProbes.AsConfigured(line, session.Connection));
                    }
                },
                OnErrorLine = line =>
                {
                    if (lines.Error(line))
                    {
                        // ssh writes here too, and names the address it dialled - one the host's name resolved
                        // to - rather than the one the configuration declares.
                        onError(HostProbes.AsConfigured(line, session.Connection));
                    }
                },
            },
            cancellationToken).SayingUnreached($"{report.Host}", line => output.Warn(commandName, line)).ConfigureAwait(false);

        if (HostProbes.BeatLost(result) is { } unheard)
        {
            output.Warn(commandName, $"{report.Host}: {unheard}");
        }

        // The command's exit code comes from its completion line, never from the transport: ssh exits 255, and
        // wsl.exe with codes of its own, when the connection fails, and neither is the command's result.
        return lines.Finished is { } exitCode
            ? new HostToolEnd(
                exitCode,
                null,
                HostOutages.LostUnder(result, session.Connection) is null ? null : $"{report.Host}: the connection was lost as the command ended there, so the end of what it printed may be missing here")
            : new HostToolEnd(null, $"{report.Host}: {HostProbes.NeverFinished($"'{string.Join(' ', arguments)}'", result, session.Connection)}");
    }
}
