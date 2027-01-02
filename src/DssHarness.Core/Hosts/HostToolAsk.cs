using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>What the DssHarness on a host answered of a command asked of it with <c>--json</c>.</summary>
/// <param name="ExitCode">The code its answer ended in; <see langword="null"/> where it did not answer, or in no shape this build reads.</param>
/// <param name="Document">The document it wrote, whatever code it ended in; <see langword="null"/> where it wrote none this build reads.</param>
/// <param name="Why">Why it did not do what was asked, in its own words where it answered; <see langword="null"/> where it succeeded.</param>
internal sealed record HostToolAnswer(int? ExitCode, JsonObject? Document, string? Why);

/// <summary>
/// Asks one command of this tool's, with <c>--json</c>, of the DssHarness on a host a repository's configuration declares, and
/// reads its document: the one owner of what such an answer is told by.
/// </summary>
/// <param name="inspector">Finds the host, and its DssHarness.</param>
/// <param name="hostCommands">Starts it.</param>
/// <param name="output">Where a wait on a host is said.</param>
/// <param name="commandName">The command.</param>
/// <param name="members">The members its document carries on every exit, beside its code and its summary.</param>
internal sealed class HostToolAsk(IHostInspector inspector, IHostCommandRunner hostCommands, IHarnessOutput output, string commandName, IReadOnlyList<string> members)
{
    private readonly HostToolRun _tool = new(hostCommands, output);

    /// <summary>What <paramref name="host"/> answers of each ask, each in turn over the one reading of the host.</summary>
    /// <param name="context">The repository whose configuration declares the host.</param>
    /// <param name="host">The host, as a record names it.</param>
    /// <param name="asked">The directory each is asked in, and what follows the command's name.</param>
    /// <param name="cancellationToken">Stops the asking, there as well as here.</param>
    public async Task<IReadOnlyList<HostToolAnswer>> AskAsync(
        HarnessContext context,
        string host,
        IReadOnlyList<(string Directory, IReadOnlyList<string> Arguments)> asked,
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

            var answers = new List<HostToolAnswer>();

            foreach (var (directory, arguments) in asked)
            {
                answers.Add(await AskAsync(host, report, session, directory, arguments, cancellationToken).ConfigureAwait(false));
            }

            return answers;
        }
        catch (HarnessException unasked) when (KnownCauses.Answerable(unasked))
        {
            return None($"{host} could not be asked: {unasked.Message.TrimEnd('.')}");
        }

        IReadOnlyList<HostToolAnswer> None(string why) => [.. asked.Select(_ => new HostToolAnswer(null, null, why))];
    }

    /// <summary>Whether <paramref name="hosts"/> declares <paramref name="host"/>.</summary>
    private static bool Declares(HostsConfig hosts, HostId host)
        => host.Kind switch
        {
            HostKind.Ssh => hosts.Ssh.ContainsKey(host.Name),
            HostKind.Wsl => hosts.Wsl.ContainsKey(host.Name),
            _ => false,
        };

    private async Task<HostToolAnswer> AskAsync(
        string host,
        HostReport report,
        HostSession session,
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var said = new List<string>();
        var errors = new List<string>();
        var ended = await _tool
            .RunAsync(commandName, report, session, directory, [commandName, .. arguments, "--json"], said.Add, errors.Add, cancellationToken)
            .ConfigureAwait(false);

        // What answered is told by the shape of what it wrote, never by its code: a leg, a phase or a place in a log that only
        // the host can judge is refused there in the code a build without the command refuses the command in.
        return ended.Unfinished is { } unfinished ? new(null, null, unfinished)
            : Read() is { } document
                ? new(ended.ExitCode, document, ended.ExitCode == HarnessExit.Success ? null : Answered(document["summary"]!.GetValue<string>()))
            : ended.Cut is { } cut
                ? new(null, null, $"{cut}, and what arrived of its answer is not the whole of it: ask again")
            : ended.ExitCode is HarnessExit.Success or HarnessExit.UsageError
                ? new(null, null, $"{host} gave no answer this build reads (exit {ended.ExitCode}): its {ToolPackage.Id} is another build, which may not have '{commandName}'")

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
                    && members.All(document.ContainsKey)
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
