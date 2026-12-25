using System.CommandLine;
using System.Runtime.InteropServices;
using DssHarness.Core.Application;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Cli.Commands;

/// <summary>
/// Wires the hidden <c>DssHarness host-keeper</c>, which serves a held run apart from the connection it was asked over:
/// its streams written to the run's journal on this host, and its input read from there. Hidden because nobody types it:
/// the host agent a held run request reaches starts it, detached, and it goes on once that connection has ended - for
/// as long as the run's hold, where nobody comes back for the run.
/// </summary>
internal static class HostKeeperCommand
{
    private static readonly Argument<string> NonceArgument = new("nonce")
    {
        Description = "The held run this process serves.",
    };

    /// <summary>Builds the command.</summary>
    /// <param name="run">
    /// Runs a command line in a directory, with what the machine that asked says of it beside the line, until it
    /// finishes or the token is cancelled; supplied by the program, which holds the parser.
    /// </param>
    internal static Command Create(Func<string, string[], Dispatch, CancellationToken, Task<int>> run)
    {
        var command = new Command(
            HostAgentProtocol.KeeperCommandName,
            "Serve the held run named, its streams and its input kept on this machine for each connection that relays it.")
        {
            Hidden = true,
        };

        command.Arguments.Add(NonceArgument);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var nonce = parseResult.GetValue(NonceArgument)!;

            // Made first: whatever ends this process before it takes its run up - its session not begun, its services not
            // built, the session refusing it - is recorded where the machine that asked reads it, never read as a host lost,
            // where its journal can still take it; else nothing is recorded, and the run is found gone and started again.
            using var start = HostKeeperStart.Of(nonce, Console.Error, cancellationToken);

            // Its own standard error is read by the agent that started it, for as long as that agent relays it, and by nobody
            // after: what it says is said there - its session's lines throughout, the session taking its writers from the
            // console as it begins - and until the run is taken up kept too, for a failure it reports; while the run is served
            // the console is the run's, in its journal.
            Console.SetOut(start.Said);
            Console.SetError(start.Said);

            // Raises nothing: what the work raised ends the process in the code the one reader of an end gives it, said last on
            // its own standard error, never by the command line's own handler.
            return await start.RunAsync(() => ServeAsync(nonce, start, run, cancellationToken)).ConfigureAwait(false);
        });

        return command;
    }

    /// <summary>
    /// Serves the held run <paramref name="nonce"/> in this process: its session begun as an agent's, nobody at this end
    /// to ask or to hang up on it, and the run taken up (<see cref="HostKeeperStart.TakeUp"/>) once its service is built.
    /// </summary>
    /// <param name="nonce">The held run.</param>
    /// <param name="start">What records the keeper's defect until it takes its run up.</param>
    /// <param name="run">Runs a command line, as <see cref="Create"/> is given it.</param>
    /// <param name="cancellationToken">This process's stop.</param>
    /// <returns>The run's exit code, or the session's where it failed.</returns>
    private static async Task<int> ServeAsync(
        string nonce,
        HostKeeperStart start,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        CancellationToken cancellationToken)
    {
        // Before anything the run runs: the run goes back through the parser, and each command it starts must
        // know it was asked for by another machine, not typed here.
        CommandRunner.Serve(CommandOrigin.Agent);

        // Nor does anybody hang up on it: a command run over ssh has no terminal, and a connection that ends is
        // exactly what this process outlives.
        using var hangUp = OperatingSystem.IsWindows()
            ? null
            : PosixSignalRegistration.Create(PosixSignal.SIGHUP, context => context.Cancel = true);

        var session = ConsoleHost.Host.Begin(new SessionOptions
        {
            Command = HostAgentProtocol.KeeperCommandName,

            // Nobody is at this end to ask: the run's questions are answered by the machine that asked it.
            Prompting = false,
            Origin = CommandOrigin.Agent,
        });

        // The run's end is said in its journal, in the protocol the machine that asked reads: the session's own
        // lines would sit beside it, so its outcome is quiet and the exit code is carried.
        var kept = HarnessExit.Success;

        await using (session.ConfigureAwait(false))
        {
            var completion = await session.RunAsync(
                async (scope, token) =>
                {
                    var agent = scope.Services.GetRequiredService<HostAgentService>();

                    // From here on the keeper's service records what ends it.
                    start.TakeUp();
                    kept = await agent.KeepAsync(
                            nonce,
                            (output, error) =>
                            {
                                Console.SetOut(output);
                                Console.SetError(error);
                            },
                            run,
                            token)
                        .ConfigureAwait(false);

                    return new CommandOutcome(HarnessExit.Success, "kept") with { Quiet = true };
                },
                cancellationToken).ConfigureAwait(false);

            // A failure the service threw, or a defect, is the session's to report, as any command's is - and a defect of its
            // serving or of its way out, or its end whole in a defect's code, was recorded in the run's journal before it got
            // here, where the journal could take it, the first recorded standing where both met one; and so was a stop whose
            // record the journal refused, recorded as the keeper's defect in that record's place (HostRunRecorder.Abandon). Any
            // other failure is recorded nowhere there - a journal that could not take the keeper up, or streams that failed as
            // the run was served, among them, whose run the next agent asked for it finds gone, but where its way out then met
            // a defect, recorded so (HostAgentService.KeepAsync). An exit code the run answered with is its own.
            return completion.ExitCode != HarnessExit.Success ? completion.ExitCode : kept;
        }
    }
}
