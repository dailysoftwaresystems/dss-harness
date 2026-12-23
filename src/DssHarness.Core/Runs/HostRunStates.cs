using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>What a host answered of a run of its own.</summary>
/// <param name="ExitCode">The code its answer ended in; <see langword="null"/> where it did not answer, or in no shape this build reads.</param>
/// <param name="Document">The document <c>read-run-state</c> wrote there, where it answered with success.</param>
/// <param name="Why">Why it told nothing of the run: its own words where it answered; <see langword="null"/> where it told it.</param>
public sealed record HostRunAnswer(int? ExitCode, JsonObject? Document, string? Why);

/// <summary>
/// Reads the runs the hosts of a run ran its legs under, by the one reader of a run's state, run there
/// (<see cref="RunStateService.CommandName"/>): by the host's own process table, its own clock and its own files. Nothing of a
/// run there is attached to, acknowledged or stopped.
/// </summary>
/// <param name="inspector">Finds the host, and its DssHarness.</param>
/// <param name="hostCommands">Starts it.</param>
/// <param name="output">Where a wait on a host is said.</param>
public sealed class HostRunStates(IHostInspector inspector, IHostCommandRunner hostCommands, IHarnessOutput output)
{
    private readonly HostToolRun _tool = new(hostCommands, output);

    /// <summary>What <paramref name="host"/> answers of each run asked, each asked in turn over the one reading of the host.</summary>
    /// <param name="context">The tree the run ran in, whose configuration declares the host.</param>
    /// <param name="host">The host, as the run's record names it.</param>
    /// <param name="asked">The tree of the host's each run is in, and what is asked of it after the command's name.</param>
    /// <param name="cancellationToken">Stops the asking, there as well as here.</param>
    internal async Task<IReadOnlyList<HostRunAnswer>> AskAsync(
        HarnessContext context,
        string host,
        IReadOnlyList<(string Tree, IReadOnlyList<string> Arguments)> asked,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!HostId.TryParse(host, out var id) || !Declares(context.Config.Hosts, id))
            {
                return None($"the configuration declares no {host} any more");
            }

            var report = await inspector
                .InspectAsync(
                    context,
                    id,
                    new Dictionary<string, EmulatorConfig>(StringComparer.OrdinalIgnoreCase),
                    new Dictionary<string, DeveloperEnvironmentConfig>(StringComparer.OrdinalIgnoreCase),
                    [],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (report.Session is not { } session)
            {
                return None($"{host} cannot be asked: {report.Reason}");
            }

            var answers = new List<HostRunAnswer>();

            foreach (var (tree, arguments) in asked)
            {
                answers.Add(await AskAsync(host, report, session, tree, arguments, cancellationToken).ConfigureAwait(false));
            }

            return answers;
        }
        catch (HarnessException unasked) when (KnownCauses.Answerable(unasked))
        {
            return None($"{host} could not be asked: {unasked.Message.TrimEnd('.')}");
        }

        IReadOnlyList<HostRunAnswer> None(string why) => [.. asked.Select(_ => new HostRunAnswer(null, null, why))];
    }

    private static bool Declares(HostsConfig hosts, HostId host)
        => host.Kind switch
        {
            HostKind.Ssh => hosts.Ssh.ContainsKey(host.Name),
            HostKind.Wsl => hosts.Wsl.ContainsKey(host.Name),
            _ => false,
        };

    private async Task<HostRunAnswer> AskAsync(
        string host,
        HostReport report,
        HostSession session,
        string tree,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var said = new List<string>();
        var errors = new List<string>();
        var ended = await _tool
            .RunAsync(
                RunStateService.CommandName,
                report,
                session,
                tree,
                [RunStateService.CommandName, .. arguments, "--json"],
                said.Add,
                errors.Add,
                cancellationToken)
            .ConfigureAwait(false);

        // What answered is told by the shape of what it wrote, never by its code: a leg, a phase or a place in a log that only
        // the host can judge is refused there in the code a build without the command refuses the command in.
        return ended.Unfinished is { } unfinished ? new(null, null, unfinished)
            : Read() is { } document
                ? ended.ExitCode == HarnessExit.Success ? new(ended.ExitCode, document, null) : new(ended.ExitCode, null, Answered(document["summary"]!.GetValue<string>()))
            : ended.ExitCode is HarnessExit.Success or HarnessExit.UsageError
                ? new(null, null, $"{host} gave no answer this build reads (exit {ended.ExitCode}): its {ToolPackage.Id} is another build, which may not have '{RunStateService.CommandName}'")

            // Ended before the command had anything to say, by whatever serves it there: its last words are why.
            : new(ended.ExitCode, null, Answered(errors.LastOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? "it said nothing"));

        string Answered(string words) => $"{host} answered, exit {ended.ExitCode}: {words.Trim().TrimEnd('.')}";

        // The command's own document, as this build writes it on every exit.
        JsonObject? Read()
        {
            try
            {
                return JsonDepth.ParseNode(string.Join('\n', said)) is JsonObject document
                    && document["exitCode"] is JsonValue code
                    && code.TryGetValue<int>(out var exitCode)
                    && exitCode == ended.ExitCode
                    && document["summary"] is JsonValue summary
                    && summary.TryGetValue<string>(out _)
                    && document.ContainsKey("run")
                    && document.ContainsKey("raw")
                        ? document
                        : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
