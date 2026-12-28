using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// The ssh hosts a command reached that are to be held awake between commands, and the hold it leaves each of
/// them with as it ends.
/// </summary>
/// <remarks>
/// Each command is a process of its own, and every keepAwake it starts on a host ends with the connection that
/// started it: a personal Mac falls back asleep in the seconds before the next command, which then cannot find
/// it. A host that declares <c>holdAwakeSeconds</c> is therefore asked, as a command finishes with it, to hold
/// itself awake that long - until a command's own keepAwake takes over there, which ends the hold. Recorded as
/// each host is reached, so a host is held however the command then ended, and one that was never reached is
/// asked nothing. A hold that cannot be left is said, and fails nothing: the command's own work is done.
/// </remarks>
/// <param name="hostCommands">Asks the DssHarness on a host.</param>
/// <param name="output">Says what was left, and what could not be.</param>
/// <param name="stopsWithin">How long an ended hold takes to stop; <see cref="Execution.HoldAwakeService.PollInterval"/> unless a test says.</param>
/// <param name="clock">The clock a host's answer is waited on; the machine's own where none is given.</param>
public sealed class HoldAwakeRegistry(IHostCommandRunner hostCommands, IHarnessOutput output, TimeSpan? stopsWithin = null, TimeProvider? clock = null)
{
    /// <summary>How long a hold takes to stop once ended: it reads its state again this often.</summary>
    public TimeSpan StopsWithin { get; } = stopsWithin ?? Execution.HoldAwakeService.PollInterval;

    private readonly ConcurrentDictionary<HostId, HostReport> _reached = new();
    private readonly IHostCommandRunner _hostCommands = hostCommands;
    private readonly IHarnessOutput _output = output;
    private readonly TimeProvider? _clock = clock;

    /// <summary>Records <paramref name="host"/> as reached, to be held when the command ends, where it asks for a hold.</summary>
    /// <param name="host">What measuring a host found.</param>
    public void Reached(HostReport host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host is { Host.Kind: HostKind.Ssh, HoldAwakeSeconds: > 0, KeepAwake.Count: > 0, Session: not null })
        {
            _reached[host.Host] = host;
        }
    }

    /// <summary>Asks each host this command reached that asks for a hold to hold itself awake, all at once.</summary>
    /// <param name="commandName">The command ending, which prefixes what is said.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="AggregateException">
    /// More than one host's hold met a defect of this tool: each of them, where awaiting them all would rethrow the first
    /// alone and say nothing of the rest - raised together by the one maker of several raised together
    /// (<see cref="KnownCauses.Together"/>), so the command's end reads them as every end raised beside another is. A host
    /// that refused, could not be asked, or whose stream went is said by name as a warning, and throws nothing.
    /// </exception>
    public async Task LeaveHoldsAsync(string commandName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);

        var holds = _reached.Values.Select(host => HoldAsync(commandName, host, cancellationToken)).ToList();

        try
        {
            await Task.WhenAll(holds).ConfigureAwait(false);
        }
        catch when (holds.Count(hold => hold.IsFaulted) > 1)
        {
            throw KnownCauses.Together([.. holds.Where(hold => hold.IsFaulted).SelectMany(hold => hold.Exception!.InnerExceptions)]);
        }
    }

    /// <summary>
    /// Ends the hold on the host <paramref name="connection"/> reaches, where one stands, through the DssHarness
    /// at <paramref name="toolPath"/> there, whatever its version (<see cref="HostAgentProtocol.EndOfHold"/>).
    /// </summary>
    /// <returns>Why it could not be ended, or <see langword="null"/> where the DssHarness there said it was.</returns>
    /// <param name="connection">The connection to the host.</param>
    /// <param name="toolPath">Where DssHarness is on the host.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    public async Task<string?> EndAsync(HostConnection connection, string toolPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolPath);

        try
        {
            var (finished, said, result) = await AskAsync(
                    connection,
                    toolPath,
                    HostAgentProtocol.EndOfHold,
                    ToolPackage.Command,
                    cancellationToken)
                .ConfigureAwait(false);

            return finished == HarnessExit.Success ? null
                : finished is null && HostOutages.LostUnder(result, connection) is { } lost ? throw HostOutages.LostAsking(lost)
                : Unfinished(finished, said, result, connection);
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught) && HostOutages.UnreportedIn(caught) is null)
        {
            return caught.Message.TrimEnd('.');
        }
    }

    private async Task HoldAsync(string commandName, HostReport host, CancellationToken cancellationToken)
    {
        var session = host.Session!;

        try
        {
            var (finished, said, result) = await AskAsync(
                    session.Connection,
                    session.ToolPath,
                    nonce => HostAgentProtocol.Input(new HostAgentRequest
                    {
                        Kind = HostAgentRequestKind.Hold,
                        HoldAwakeSeconds = host.HoldAwakeSeconds,
                        KeepAwake = [.. host.KeepAwake],
                        KeepAwakeEnvironment = new(host.KeepAwakeEnvironment),
                        KeepAwakeDirectories = [.. host.ProgramDirectories.All],
                        Nonce = nonce,
                    }),
                    commandName,
                    cancellationToken)
                .ConfigureAwait(false);

            if (finished == HarnessExit.Success)
            {
                _output.Detail(
                    commandName,
                    string.Create(CultureInfo.InvariantCulture, $"{host.Host}: held awake for up to {host.HoldAwakeSeconds} seconds, until a command's own keepAwake takes over"));
                return;
            }

            _output.Warn(
                commandName,
                $"{host.Host}: could not be held awake until the next command: "
                + Unfinished(finished, said, result, session.Connection));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is ProgramStartException)
        {
            // A host that refused, that could not be asked or whose stream went is that host's, said by its name; each of
            // the others is still asked, and says its own.
            _output.Warn(commandName, $"{host.Host}: could not be held awake until the next command: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>What kept a host from doing what was asked of its hold: its own refusal where it gave one.</summary>
    private static string Unfinished(int? finished, string? said, ProcessResult result, HostConnection connection)
        => said ?? (finished is { } code ? $"it exited {code}" : HostProbes.NeverFinished("the hold", result, connection));

    /// <summary>
    /// Sends the DssHarness at <paramref name="toolPath"/> the hold request <paramref name="requestFor"/> makes
    /// with a nonce of its own, and says how it finished, what it refused with, and what the transport did. Waited for to
    /// its end, and told under <paramref name="commandName"/> while it lasts: a host starts one process and answers at
    /// once, and one slow to - a link that crawls - is waited for rather than cut off.
    /// </summary>
    private async Task<(int? Finished, string? Said, ProcessResult Result)> AskAsync(
        HostConnection connection,
        string toolPath,
        Func<string, ChildInput> requestFor,
        string commandName,
        CancellationToken cancellationToken)
    {
        var nonce = HostAgentProtocol.NewNonce();
        var lines = new HostAgentLines(nonce);
        string? said = null;

        var request = requestFor(nonce);
        var result = await ProgramWait.ToItsEndAsync(
                token => _hostCommands.RunAsync(
                    connection,
                    new HostCommand
                    {
                        Program = toolPath,
                        Arguments = [HostAgentProtocol.CommandName],
                        StandardInput = request,

                        // Read line by line as it comes, for the hold's refusal; only its end is kept, for the
                        // message that says the hold never finished.
                        ErrorKept = StreamKept.Tail,
                        OnErrorLine = line =>
                        {
                            if (lines.Error(line) && FailureLine.TryRead(line, HostAgentProtocol.CommandName, out var refusal))
                            {
                                said = HostProbes.AsConfigured(refusal, connection);
                            }
                        },
                    },
                    token).SayingUnreached($"{connection.Host}: the hold", line => _output.Warn(commandName, line)),
                $"{connection.Host} to answer the hold",
                ProgramWait.Told(_output, commandName),
                _clock,
                cancellationToken)
            .ConfigureAwait(false);

        return (lines.Finished, said, result);
    }
}
