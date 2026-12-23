using System.CommandLine;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// How a command typed at a terminal is run against its interrupts: no clock of the command line's own ever ends it.
/// A command that counts its own interrupts (<see cref="PointOfNoReturn.CountsItsOwnInterrupts"/>) takes them itself;
/// every other's first interrupt cancels it, said, and it ends once its work has stopped, for as long as that takes -
/// a leg's ledger written, a child that is slow to end waited for and told - and the second is the hard stop the system
/// gives every process, which ends it where it stands (<see cref="TerminalSignals.StopAtTheFirst"/>), once each thing it
/// may leave up is said with how it is taken down (<see cref="LeftByAHardStop"/>). The one choice of it, which the command
/// line makes by.
/// </summary>
/// <remarks>
/// The command line's own handling of termination is off for every command: it cancels at the first interrupt and ends
/// the process once its clock - two seconds, by its own default - runs out, so a command still writing what it reached
/// was cut off part way with nothing said.
/// </remarks>
public static class CommandInterrupts
{
    /// <summary>
    /// Whether the command this flow of execution runs, as the command line runs it (<see cref="InvokeAsync"/>), passes a
    /// point of no return (<see cref="PointOfNoReturn.Holds"/>); false where nothing ran it so.
    /// </summary>
    private static readonly AsyncLocal<bool> PastNoReturn = new();

    /// <summary>
    /// The stop of the work of the command whose token is <paramref name="command"/> - of every wait for a program that
    /// holds a file below it, made with no stop of its own (<see cref="FileSystem.FileHolds.StoppedBy"/>): that token, which
    /// its first interrupt cancels, for a command that ends at it; and none for one that passes a point of no return,
    /// which only the hard stop ends - the system's end of the process at the second interrupt - so no wait for a holder
    /// below it ends part way at the first, a record of what it already wrote among them. The one choice, made as the
    /// command line runs the command.
    /// </summary>
    /// <param name="command">The command's own token.</param>
    internal static CancellationToken WorkStopOf(CancellationToken command) => PastNoReturn.Value ? CancellationToken.None : command;

    /// <summary>What a command that does not count its own interrupts says at the first.</summary>
    public const string StoppingLine = "interrupted: it ends once what is under way has stopped, for as long as that takes; a second interrupt ends it where it stands";

    /// <summary>What such a command says at the second, before the system ends it, of one thing it may leave up.</summary>
    /// <param name="left">The thing, as a clause, with how it is taken down (<see cref="LeftByAHardStop.Lines"/>).</param>
    public static string EndingLine(string left) => $"interrupted again: it ends where it stands, and {left}";

    /// <summary>
    /// Runs the command <paramref name="parseResult"/> parsed, as <paramref name="commandLine"/> types it: taking the
    /// terminal's interrupts for it where <paramref name="atTheTerminal"/> and it does not count its own, and none of the
    /// command line's own.
    /// </summary>
    /// <param name="parseResult">The parsed command line, with no error.</param>
    /// <param name="commandLine">The command's name, then its arguments as typed.</param>
    /// <param name="atTheTerminal">
    /// Whether the command is the process's own, typed at its terminal; false for one a host agent serves for another
    /// machine, whose interrupts are the agent's.
    /// </param>
    /// <param name="error">
    /// Where the first interrupt is said, and what the second may leave up - for a command a person types: a hidden one,
    /// which a program of this tool's starts, says nothing, its streams being its starter's.
    /// </param>
    /// <param name="cancellationToken">Stops the command as an interrupt does.</param>
    /// <returns>The command's exit code.</returns>
    public static async Task<int> InvokeAsync(
        ParseResult parseResult,
        IReadOnlyList<string> commandLine,
        bool atTheTerminal,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parseResult);
        ArgumentNullException.ThrowIfNull(commandLine);
        ArgumentNullException.ThrowIfNull(error);

        var invocation = new InvocationConfiguration { ProcessTerminationTimeout = null };

        // Read by the command's session as the stop of its work (WorkStopOf), for this command alone: the flow it runs in
        // takes it back as this method returns.
        PastNoReturn.Value = PointOfNoReturn.Holds(commandLine);

        if (!atTheTerminal || PointOfNoReturn.CountsItsOwnInterrupts(commandLine))
        {
            return await parseResult.InvokeAsync(invocation, cancellationToken).ConfigureAwait(false);
        }

        var command = commandLine.Count > 0 ? commandLine[0] : Hosts.ToolPackage.Command;
        var typed = !parseResult.CommandResult.Command.Hidden;
        using var left = new LeftByAHardStop();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var interrupts = TerminalSignals.StopAtTheFirst(stop, () => Told([StoppingLine]), () => Told(left.Lines.Select(EndingLine)));

        return await parseResult.InvokeAsync(invocation, stop.Token).ConfigureAwait(false);

        // Each line of an interrupt, for a command a person types: a hidden one says nothing.
        void Told(IEnumerable<string> lines)
        {
            if (typed)
            {
                Say(error, command, lines);
            }
        }
    }

    /// <summary>
    /// Says each line of an interrupt as every warning of the command's is said, where the terminal still takes it: once it
    /// takes none, nobody reads the rest.
    /// </summary>
    /// <param name="error">The terminal's error stream.</param>
    /// <param name="command">The command interrupted.</param>
    /// <param name="lines">What the interrupt says.</param>
    internal static void Say(TextWriter error, string command, IEnumerable<string> lines)
    {
        var events = new TextRunEvents(TextWriter.Null, error, verbose: false);

        try
        {
            foreach (var line in lines)
            {
                events.Emit(new TextLine(LineKind.Warn, command, line));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The terminal is gone, or the system aborted the write to it: nobody reads the lines, and the stop goes on.
        }
    }
}
