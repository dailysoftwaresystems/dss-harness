using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Runs;

/// <summary>What <c>read-run-state</c> is asked.</summary>
/// <param name="StartDirectory">A directory of the tree the run ran in.</param>
/// <param name="Run">The run's id, as its first line said it.</param>
public sealed record RunStateRequest(string StartDirectory, string Run)
{
    /// <summary>The legs told of; <see langword="null"/> for every one.</summary>
    public IReadOnlyList<string>? Legs { get; init; }

    /// <summary>Whether the hosts that ran its legs are asked of their own runs of them.</summary>
    public bool Hosts { get; init; }

    /// <summary>What is read raw, one of <see cref="RunStateService.RawChoices"/>; <see langword="null"/> for the run's state.</summary>
    public string? Raw { get; init; }

    /// <summary>The phase whose log is read raw, <c>&lt;leg&gt;/&lt;phase&gt;</c>.</summary>
    public string? Phase { get; init; }

    /// <summary>Where an earlier raw reading ended, as its answer gave it.</summary>
    public string? From { get; init; }

    /// <summary>The most lines read raw; <see langword="null"/> for every one there is.</summary>
    public int? Lines { get; init; }

    /// <summary>Whether the answer is the command's document.</summary>
    public bool Json { get; init; }
}

/// <summary>
/// <c>read-run-state &lt;run&gt;</c>: what a build, test, run or mutation sweep is doing, or what it came to, while it runs and
/// after, from the records it keeps in the tree it ran in (<see cref="RunStates"/>); or one of those records raw, read on from
/// where the last reading ended. It writes nothing, and its exit code is of the reading: a run that failed is read all the same.
/// </summary>
/// <param name="contextLoader">Finds the tree the run ran in, and its layout.</param>
/// <param name="states">Reads the run.</param>
/// <param name="hosts">Asks the hosts of a run.</param>
/// <param name="fileSystem">Reads a record raw.</param>
public sealed class RunStateService(IHarnessContextLoader contextLoader, RunStates states, HostRunStates hosts, IFileSystem fileSystem) : IUseCase
{
    /// <summary>The command's name.</summary>
    public const string CommandName = "read-run-state";

    /// <summary>The raw reading of the run's own record.</summary>
    public const string RawRun = "run";

    /// <summary>The raw reading of a phase's log.</summary>
    public const string RawLog = "log";

    /// <summary>The reading of the tests each leg chose for the changes it was given.</summary>
    public const string RawAffected = "affected";

    /// <summary>What can be read raw.</summary>
    public static IReadOnlyList<string> RawChoices { get; } = [RawRun, RawLog, RawAffected];

    /// <summary>Reads what <paramref name="request"/> asks.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<CommandOutcome> ReadAsync(RunStateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Problem(request) is { } problem)
        {
            throw new HarnessException(HarnessExit.UsageError, problem);
        }

        var context = await contextLoader.LoadAsync(request.StartDirectory, cancellationToken).ConfigureAwait(false);
        var runDirectory = context.Layout.RunDirectory(request.Run);

        return request.Raw is not { } raw ? await StateAsync(request, context, runDirectory, cancellationToken).ConfigureAwait(false)
            : request.Hosts ? await RawThereAsync(request, context, runDirectory, cancellationToken).ConfigureAwait(false)
            : raw == RawAffected ? Affected(request, runDirectory)
            : Raw(request, raw, runDirectory);
    }

    private async Task<CommandOutcome> StateAsync(RunStateRequest request, HarnessContext context, string runDirectory, CancellationToken cancellationToken)
    {
        var state = states.Read(runDirectory, request.Legs);

        if (request.Hosts)
        {
            state = state with { Legs = await WithTheirsAsync(context, state.Legs, cancellationToken).ConfigureAwait(false) };
        }

        // A host that told nothing of its run leaves the rest told, in a code that says something of the answer is missing: that
        // of a host that did not answer, or else the one the first of them answered in.
        var untold = state.Legs.Select(leg => leg.There).OfType<HostRunAnswer>().Where(there => there.Why is not null).ToList();
        var exitCode = untold.Count == 0 ? HarnessExit.Success : untold.Any(there => there.ExitCode is null) ? HarnessExit.HostUnavailable : untold[0].ExitCode!.Value;
        var line = ReportText.Apart([RunStateReports.Line(state), .. untold.Select(there => there.Why!).Distinct(StringComparer.Ordinal)]);

        return new CommandOutcome(exitCode, line)
        {
            Data = request.Json
                ? [RunStateReports.Document(exitCode, line, RunStateReports.Node(state, path => path))]
                : [.. RunStateReports.Lines(state, path => path).Select(ReportText.Visible)],
            Quiet = true,
        };
    }

    /// <summary>Each leg with what its host answered of its own run of it, every host asked at once.</summary>
    private async Task<IReadOnlyList<LegState>> WithTheirsAsync(HarnessContext context, IReadOnlyList<LegState> legs, CancellationToken cancellationToken)
    {
        var theirs = legs.Where(leg => leg is { Host: not null, HostRun: not null, HostTree: not null }).GroupBy(leg => leg.Host!, StringComparer.Ordinal).Select(async host =>
        {
            LegState[] on = [.. host];
            var answers = await hosts
                .AskAsync(context, host.Key, [.. on.Select(leg => (leg.HostTree!, (IReadOnlyList<string>)[leg.HostRun!, "--legs", leg.Leg]))], cancellationToken)
                .ConfigureAwait(false);

            return on.Zip(answers);
        });
        var answered = (await Task.WhenAll(theirs).ConfigureAwait(false)).SelectMany(one => one).ToDictionary(one => one.First.Leg, one => one.Second, StringComparer.Ordinal);

        return [.. legs.Select(leg => answered.TryGetValue(leg.Leg, out var there) ? leg with { There = there, Untold = there.Why is { } why ? [why] : [] } : leg)];
    }

    /// <summary>The log of a phase a host ran, read raw there.</summary>
    private async Task<CommandOutcome> RawThereAsync(RunStateRequest request, HarnessContext context, string runDirectory, CancellationToken cancellationToken)
    {
        var name = request.Phase!.Split('/')[0];

        if (states.Read(runDirectory, [name]).Legs is not [{ Host: { } host, HostRun: { } run, HostTree: { } tree }])
        {
            throw new HarnessException(HarnessExit.UsageError, $"No host names a run of its own for leg '{name}': read the log here, without '--hosts'.");
        }

        IReadOnlyList<string> asked =
        [
            run, "--raw", RawLog, "--phase", request.Phase,
            .. request.From is { } from ? ["--from", from] : Array.Empty<string>(),
            .. request.Lines is { } lines ? ["--lines", lines.ToString(CultureInfo.InvariantCulture)] : Array.Empty<string>(),
        ];
        var answer = (await hosts.AskAsync(context, host, [(tree, asked)], cancellationToken).ConfigureAwait(false))[0];

        if (answer.Document?["raw"] is not JsonObject raw)
        {
            // In the host's own code and words, or as a host that did not answer.
            var exitCode = answer.ExitCode is { } its and not HarnessExit.Success ? its : HarnessExit.HostUnavailable;
            var why = answer.Why ?? $"{host} answered with no lines";

            return new CommandOutcome(exitCode, why) { Data = request.Json ? [RunStateReports.Document(exitCode, why)] : [], Quiet = true };
        }

        var said = $"{host}: {answer.Document["summary"]?.ToWords()}";

        return new CommandOutcome(HarnessExit.Success, said)
        {
            Data = request.Json
                ? [RunStateReports.Document(HarnessExit.Success, said, raw: (JsonObject)raw.Copy())]
                : [.. raw["lines"]!.AsArray().Select(line => ReportText.Visible(line!.GetValue<string>()))],
            Quiet = request.Json,
        };
    }

    /// <summary>The tests each leg chose, a page of them, whichever machine ran it: its line here holds its choice.</summary>
    private CommandOutcome Affected(RunStateRequest request, string runDirectory)
    {
        var page = AffectedChoices.Read($"run '{request.Run}'", states.Choices(runDirectory, request.Legs), request.From, request.Lines);

        return Page(request, page.Part, $"what run '{request.Run}' chose", runDirectory, json: true, page.Text);
    }

    private CommandOutcome Raw(RunStateRequest request, string raw, string runDirectory)
    {
        var file = raw == RawRun ? RunLog.FileOf(runDirectory) : states.PhaseLog(runDirectory, request.Phase!);
        var part = LogReadOn.Read(fileSystem, file, request.From, request.Lines);

        return Page(request, part, $"'{file}'", file, json: raw == RawRun, part.Lines);
    }

    /// <summary>The lines read and where the next reading begins.</summary>
    /// <param name="request">The request.</param>
    /// <param name="part">What was read.</param>
    /// <param name="of">What it was read of, as the command's line says it.</param>
    /// <param name="file">Where it is kept.</param>
    /// <param name="json">Whether its lines are JSON.</param>
    /// <param name="text">Its lines as a person reads them.</param>
    private static CommandOutcome Page(RunStateRequest request, LogPart part, string of, string file, bool json, IReadOnlyList<string> text)
    {
        var said = $"{ReportText.Counted(part.Lines.Count, "line")} of {of}, from line {part.First.ToString(CultureInfo.InvariantCulture)}"
            + $"{(part.More ? ", with more after them" : string.Empty)}: read on with --from {part.Next}";

        return new CommandOutcome(HarnessExit.Success, said)
        {
            Data = request.Json
                ? [RunStateReports.Document(HarnessExit.Success, said, raw: RunStateReports.RawNode(file, part, json))]
                : [.. text.Select(ReportText.Visible)],

            // Where the next reading begins is no line of the file: said beside them, and held by the document itself.
            Quiet = request.Json,
        };
    }

    /// <summary>What is wrong with what was asked, before anything is read; <see langword="null"/> where nothing is.</summary>
    private static string? Problem(RunStateRequest request)
    {
        if (!RunId.TryParse(request.Run, out _))
        {
            return RunStopService.NoRun(request.Run);
        }

        foreach (var leg in request.Legs ?? [])
        {
            if (LegSelection.NameProblem(leg) is { } why)
            {
                return $"'{leg}' names no leg: {why}.";
            }
        }

        return request.Raw is { } raw && !RawChoices.Contains(raw, StringComparer.Ordinal) ? $"'--raw {raw}' is none of what is read raw: {string.Join(", ", RawChoices)}."
            : request.Raw is null && (request.From is not null || request.Lines is not null) ? "'--from' and '--lines' go with '--raw'."
            : (request.Raw == RawLog) != (request.Phase is not null) ? "'--raw log' and '--phase <leg>/<phase>' go together."
            : request.Raw is RawRun or RawLog && request.Legs is not null ? "'--legs' goes with no '--raw' but affected: a phase is named by '--phase'."
            : request is { Raw: RawRun or RawAffected, Hosts: true } ? "'--hosts' goes with '--raw log', or with no '--raw'."
            : request.Lines < 1 ? "'--lines' is 1 or more."
            : null;
    }
}
