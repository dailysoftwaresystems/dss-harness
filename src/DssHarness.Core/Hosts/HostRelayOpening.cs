using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// What a connection to an agent asked to relay a run (<see cref="HostHeldRuns.RelayAsync(HostAgentRequest, TextReader, TextWriter, TextWriter, CancellationToken)"/>) carried,
/// read the one way for every asker: that the agent serves the run (<see cref="HostAgentProtocol.StartedLine"/>), how it
/// found it (<see cref="HostAgentProtocol.ResumedLine"/>), why it refused the request, what it said of the run's keeper
/// failing as a defect, its own words - what it waits for, an earlier run it stops - and, after the line that says how it
/// found the run, the run's own lines, each framed (<see cref="HostAgentProtocol.Framed"/>), and the line that says all of
/// them were relayed (<see cref="HostAgentProtocol.RelayedLine"/>).
/// </summary>
/// <remarks>
/// A connection that reached the agent and ended with no report lost the host, and is tried again (<see cref="Served"/>);
/// one whose agent refused the request ended on its own, and lost nothing. Nothing a stream carries before the line that says
/// how the run was found is the run's: the login shell's, the runtime's. Nor is anything after it the run's but what
/// unframes whole: a line the loss cut short, on either stream, and ssh's own words as the connection ends, which travel on
/// standard error beside the run's lines, glued onto a line cut short as often as not, are never counted, nor handed on -
/// the cause of the host lost quotes standard error's - so a request to take the run up names the lines of it read, and
/// none is passed over.
/// </remarks>
/// <param name="nonce">The run's nonce, as the request named it.</param>
internal sealed class HostRelayOpening(string nonce)
{
    private readonly string _nonce = nonce;
    private bool _outputOpen;
    private bool _errorOpen;
    private bool _served;

    // Whether the agent's started line came on standard error, and a line of its own after it there said an exception ended
    // its process.
    private bool _servedOnError;
    private bool _endedAsADefect;

    /// <summary>How the relaying agent found the run; <see langword="null"/> where it never said.</summary>
    public HostRunState? Found { get; private set; }

    /// <summary>
    /// Whether the connection reached the relaying agent: it said it serves the run, or how it found it - so one that ended
    /// before it said the run's state, while an earlier run stopped there, lost the host, and is never read as a host that
    /// ran nothing.
    /// </summary>
    public bool Reached => _served || Found is not null;

    /// <summary>
    /// Whether the relaying agent refused the request before it said the run's state, saying why (<see cref="FailureLine"/>):
    /// it ended on its own, so the connection's end lost nothing.
    /// </summary>
    public bool Refused { get; private set; }

    /// <summary>Whether the connection reached an agent that went on to serve the run, and so lost the host if it ended with no report.</summary>
    public bool Served => Reached && !Refused;

    /// <summary>
    /// What the relaying agent said of its own start, as its lines arrived, for how the connection's end is read
    /// (<see cref="HostOutages.NoReport"/>): unheard where it never served the run - never reached, or it refused the request,
    /// its own end - heard, or heard and then ended as a defect: after its started line on standard error, a line that is no
    /// line of the run's, each of which begins with its frame (<see cref="HostAgentProtocol.Framed"/>), where the runtime says
    /// an exception ended the process.
    /// </summary>
    public HostAgentStart Start
        => !Served ? HostAgentStart.Unheard : _endedAsADefect ? HostAgentStart.HeardThenEndedAsADefect : HostAgentStart.Heard;

    /// <summary>What the agent said of the run's keeper failing as a defect, where it did: before the run's state, or as its keeper ended.</summary>
    public string? Crash { get; private set; }

    /// <summary>Reads a line of standard output.</summary>
    /// <param name="line">The line.</param>
    /// <returns>
    /// Whose the line is: the run's, with its line unframed; the relayed line; or taken - the opening's, or what is no line of
    /// the run's, which on standard output nothing but the agent writes.
    /// </returns>
    public HostRelayOutput Output(string line)
    {
        if (_outputOpen)
        {
            if (HostAgentProtocol.TryUnframe(line, out var run))
            {
                return new HostRelayOutput.Run(run);
            }

            return HostAgentProtocol.IsRelayedLine(line, _nonce) ? new HostRelayOutput.Relayed() : new HostRelayOutput.Taken();
        }

        if (HostAgentProtocol.TryReadResumedLine(line, _nonce, out var state))
        {
            _outputOpen = true;
            Found ??= state;
        }
        else if (HostAgentProtocol.IsStartedLine(line, _nonce))
        {
            _served = true;
        }

        return new HostRelayOutput.Taken();
    }

    /// <summary>Reads a line of standard error.</summary>
    /// <param name="line">The line.</param>
    /// <returns>Whose the line is: the run's, with its line unframed; the agent's own; or taken.</returns>
    public HostRelayError Error(string line)
    {
        // Read as it arrives, never searched for again in the stream's kept end, which past its length holds nothing of the
        // started line - a run relayed for long before the agent failed. The run's own lines begin with their frame, so a
        // test's crash the agent relays is never read here.
        _endedAsADefect |= _servedOnError && Results.DotNetStackParser.EndedTheProcess(line);

        if (_errorOpen)
        {
            if (HostAgentProtocol.TryUnframe(line, out var run))
            {
                return new HostRelayError.Run(run);
            }

            if (FailureLine.TryRead(line, HostAgentProtocol.KeeperCommandName, out var ended))
            {
                // The run's keeper failed as a defect as it was relayed: said by the agent, as it says it of a run it finds so.
                Crash = ended;
                return new HostRelayError.Taken();
            }

            // The agent's own words - its journal unreadable - shown; ssh's as the connection ends, which the cause of the host
            // lost quotes, neither shown nor counted.
            return HostAgentProtocol.IsAgentsOwnLine(line) ? new HostRelayError.Agents() : new HostRelayError.Taken();
        }

        if (HostAgentProtocol.TryReadResumedLine(line, _nonce, out var state))
        {
            _errorOpen = true;
            Found ??= state;
        }
        else if (HostAgentProtocol.IsStartedLine(line, _nonce))
        {
            // The relaying agent's, before the run's: not the run's own started line, which its journal holds.
            _served = true;
            _servedOnError = true;
        }
        else if (FailureLine.TryRead(line, HostAgentProtocol.KeeperCommandName, out var crashed))
        {
            Crash = crashed;
        }
        else if (FailureLine.TryRead(line, HostAgentProtocol.CommandName, out _))
        {
            // Why it refused the request: its own end, said.
            Refused = true;
            return new HostRelayError.Agents();
        }
        else if (HostAgentProtocol.IsAgentsOwnLine(line))
        {
            return new HostRelayError.Agents();
        }

        return new HostRelayError.Taken();
    }
}

/// <summary>
/// Whose a line of standard output a relaying agent's connection carried is (<see cref="HostRelayOpening.Output"/>): a type
/// per kind, so the run's own line comes with the read that says it is one - and no kind standard output never carries.
/// </summary>
internal abstract record HostRelayOutput
{
    private HostRelayOutput()
    {
    }

    /// <summary>
    /// Read for what it says, and nothing to show: the agent's marks - and, after the line that says how the run was found,
    /// a line that does not unframe whole, one the loss cut short. Nothing but the agent writes standard output: ssh's own
    /// words as the connection ends come on standard error (<see cref="HostRelayError.Taken"/>), which the cause of the host
    /// lost quotes, never on this stream.
    /// </summary>
    public sealed record Taken : HostRelayOutput;

    /// <summary>The run's own: framed, after the line that says how it was found, and handed on unframed.</summary>
    /// <param name="Line">The run's line, unframed, as its journal holds it.</param>
    public sealed record Run(string Line) : HostRelayOutput;

    /// <summary>The line that says all the run wrote was relayed (<see cref="HostAgentProtocol.RelayedLine"/>).</summary>
    public sealed record Relayed : HostRelayOutput;
}

/// <summary>
/// Whose a line of standard error a relaying agent's connection carried is (<see cref="HostRelayOpening.Error"/>): a type
/// per kind, so the run's own line comes with the read that says it is one - and no kind standard error never carries.
/// </summary>
internal abstract record HostRelayError
{
    private HostRelayError()
    {
    }

    /// <summary>
    /// Read for what it says, and nothing to show: the agent's marks, the keeper's defect, the login shell's words - and,
    /// after the line that says how the run was found, ssh's own as the connection ends, which the cause of the host lost
    /// quotes: never a line of the run's.
    /// </summary>
    public sealed record Taken : HostRelayError;

    /// <summary>Shown as it is, and never counted: the agent's own words - what it waits for, an earlier run it stops, why it refused.</summary>
    public sealed record Agents : HostRelayError;

    /// <summary>The run's own: framed, after the line that says how it was found, and handed on unframed.</summary>
    /// <param name="Line">The run's line, unframed, as its journal holds it.</param>
    public sealed record Run(string Line) : HostRelayError;
}
