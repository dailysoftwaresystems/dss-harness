namespace DssHarness.Core.Hosts;

/// <summary>
/// What the agent serving a request said of its own start by the time the request ended with no report, as the one reader of
/// its connection's lines read it while they arrived (<see cref="HostAgentLines.Start"/>, <see cref="HostRelayOpening.Start"/>) -
/// never searched for again in what was kept of a stream, which is its end alone (<see cref="Processes.StreamKept.Tail"/>): a
/// request that relayed more than that after its agent's started line keeps nothing of the line. How the end is read
/// (<see cref="HostOutages.NoReport"/>, <see cref="HostOutages.NeverServed(Processes.ProcessResult, HostAgentStart, HostConnection)"/>)
/// takes this alone.
/// </summary>
public enum HostAgentStart
{
    /// <summary>Its started line never arrived: whether an agent served the request is read off how the connection ended.</summary>
    Unheard,

    /// <summary>Its started line arrived, and no line of its own after it said an exception ended its process.</summary>
    Heard,

    /// <summary>
    /// Its started line arrived, and a line of its own after it on standard error was the runtime saying an exception ended
    /// the process (<see cref="Results.DotNetStackParser.EndedTheProcess"/>): the agent failed as a defect, whatever the code
    /// the connection ended with, since nothing a host's startup files print comes after that line.
    /// </summary>
    HeardThenEndedAsADefect,
}
