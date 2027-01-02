using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Reads what a workflow's run is doing, digested or raw, from its records.</summary>
public interface IOrchestratorStateService : IUseCase
{
    /// <summary>
    /// The state of one run: its plan and each step that runs or waits, or those asked for; or one record of it as written.
    /// Reads only: nothing of the run is written, claimed, released or swept.
    /// </summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="steps">The instances asked for, by their spellings; null or empty for each that runs or waits.</param>
    /// <param name="all">Whether every instance is asked for.</param>
    /// <param name="raw">The record read as written, one of <see cref="OrchestratorStateService.RawNames"/>; null for the state.</param>
    /// <param name="from">Where an earlier reading of the same log ended, as it answered it; null for its start.</param>
    /// <param name="lines">The most lines of a log read raw; null for every one there is.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> ReadAsync(string startDirectory, string run, IReadOnlyList<string>? steps, bool all, string? raw, string? from, int? lines, bool json, CancellationToken cancellationToken = default);
}

/// <summary>The read of a run's state (<see cref="IOrchestratorStateService"/>).</summary>
/// <param name="contextLoader">Loads the repository.</param>
/// <param name="platform">Tells how the main checkout is found.</param>
/// <param name="fileSystem">Reads the records.</param>
/// <param name="store">Reads the run's records.</param>
/// <param name="identity">Tells whether the run's engine stands.</param>
/// <param name="states">What each step is doing.</param>
/// <param name="runs">Reads the run of a step's legs.</param>
/// <param name="output">How a path is told to whoever reads the answer.</param>
/// <param name="clock">The moment the state is read.</param>
public sealed class OrchestratorStateService(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IFileSystem fileSystem,
    OrchestrationStore store,
    IProcessIdentity identity,
    FlowStepStates states,
    RunStates runs,
    IHarnessOutput output,
    TimeProvider clock) : IOrchestratorStateService
{
    /// <summary>The command that reads a run's state.</summary>
    public const string CommandName = "read-orchestrator-state";

    private const string Status = "status";
    private const string Plan = "plan";
    private const string Steps = "steps";
    private const string Events = "events";
    private const string Stream = "stream";
    private const string Affected = "affected";

    /// <summary>What <c>--raw</c> takes: a record of the run, or one of a step, which <c>--steps</c> names.</summary>
    public static IReadOnlyList<string> RawNames { get; } = [Status, Plan, Steps, Events, Stream, Affected, .. FlowStepStates.CameTo.Select(each => each.Raw)];

    /// <summary>What of <see cref="RawNames"/> is a log, which <c>--from</c> goes on with and <c>--lines</c> takes a part of: the logs, and the list of a step's chosen tests.</summary>
    public static IReadOnlyList<string> RawLogs { get; } = [Plan, Steps, Events, Stream, Affected];

    private readonly FlowRunOwner _owner = new(store, identity, clock);

    /// <inheritdoc/>
    public async Task<CommandOutcome> ReadAsync(string startDirectory, string run, IReadOnlyList<string>? steps, bool all, string? raw, string? from, int? lines, bool json, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        var named = steps ?? [];

        if ((OrchestrationRules.NameProblem(run) ?? AskedWrong(named, all, raw, from, lines)) is { } wrong)
        {
            return CommandOutcome.Usage(wrong);
        }

        var context = await MainTree.LoadAsync(contextLoader, platform, startDirectory, cancellationToken).ConfigureAwait(false);

        // As the run whose record was read, as the read of its report is: its state, then every other record as one read
        // looked at once after it, so a run deleted or made again as it was read is refused as gone, never in that run's words.
        if (store.ReadStanding(OrchestratorLayout.Of(context.Layout, run)) is not { Layout: var layout })
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        if (OrchestratorService.EngineHeld(store, _owner, layout, out var stateGone) is not { } read)
        {
            return CommandOutcome.Refused(stateGone ?? $"orchestrator '{run}' holds no '{layout.FlowFile}': no workflow runs it, so it has no state to read");
        }

        var asOf = clock.GetUtcNow();
        var (answer, gone) = store.RecordsOfTheRun(layout, () => Answered(layout, read.Flow, read.Engine, asOf, named, all, raw, from, lines, json));

        return gone is not null ? CommandOutcome.Refused(gone) : answer!;
    }

    /// <summary>What is wrong with what the command line asks, told before anything is read; null where it asks one thing.</summary>
    private static string? AskedWrong(IReadOnlyList<string> steps, bool all, string? raw, string? from, int? lines)
    {
        if (raw is null)
        {
            return from is not null || lines is not null ? $"--from and --lines are of a log read raw: give them with --raw {ReportText.Listed(RawLogs, "or")}"
                : all && steps.Count > 0 ? "--all asks for every step and --steps for some: give one of them"
                : null;
        }

        if (!RawNames.Contains(raw, StringComparer.Ordinal))
        {
            return $"--raw takes {ReportText.Listed(RawNames.Select(name => $"'{name}'"), "or")}, not '{raw}'";
        }

        return all ? "--all asks for the state of every step, and --raw for a record as written: give one of them"
            : (from is not null || lines is not null) && !RawLogs.Contains(raw, StringComparer.Ordinal) ? $"--from and --lines are of a log, and --raw {raw} is read whole"
            : lines < 1 ? "--lines takes 1 or more"
            : raw is Status or Plan or Steps && steps.Count > 0 ? $"--raw {raw} is the run's own record: --steps names none of it"
            : raw is not (Status or Plan or Steps or Events) && steps.Distinct(StringComparer.Ordinal).Count() != 1 ? $"--raw {raw} is one step's: name that one with --steps"
            : null;
    }

    private CommandOutcome Answered(OrchestratorLayout layout, FlowFile flow, FlowEngineState engine, DateTimeOffset asOf, IReadOnlyList<string> steps, bool all, string? raw, string? from, int? lines, bool json)
    {
        var ids = FlowInstanceTree.Of(flow);
        var asked = steps.Count > 0 ? FlowStepsNamed.Of(flow, ids, steps) : null;

        if (asked is { Unknown.Count: > 0 })
        {
            return CommandOutcome.Usage(asked.Refusal(flow.Run));
        }

        if (raw is not null)
        {
            var read = Raw(layout, flow, ids, raw, asked?.Held, from, lines);
            var file = output.Shown(read.File);
            var said = read.Next is { } next ? $"{ReportText.Counted(read.Lines.Count, "line")} of '{file}'; '--from {next}' reads on after {(read.More ? "them, for there is more" : "what was read")}" : $"'{file}', whole";

            return json
                ? CommandOutcome.Ok(said) with { Data = [OrchestratorStateReports.Document(said, new OrchestratorState(layout, flow, engine, asOf, ids, Plan: null, [], read), output.Shown)], Quiet = true }
                : CommandOutcome.Ok(said) with { Data = [.. (read.Text ?? read.Lines).Select(ReportText.Visible)] };
        }

        var state = new OrchestratorState(
            layout,
            flow,
            engine,
            asOf,
            ids,
            store.ReadWorkflowPlan(layout),
            states.Of(layout, flow, engine, step => asked is not null ? asked.Held.Contains(step.Instance) : all || FlowStatus.IsUnderWay(step), asOf))
        {
            Freed = Freed(layout, flow),
        };
        var summary = $"the state of run '{flow.Run}'";

        return CommandOutcome.Ok(summary) with
        {
            Data = json ? [OrchestratorStateReports.Document(summary, state, output.Shown)] : [.. OrchestratorStateReports.Lines(state, output.Shown).Select(ReportText.Visible)],
            Quiet = true,
        };
    }

    /// <summary>What the end of the run freed, where it ended and kept it: one that does not read, or that this process may not read, is only not told.</summary>
    private JsonObject? Freed(OrchestratorLayout layout, FlowFile flow)
    {
        try
        {
            return flow.Status is nameof(FlowRunStatus.Done) or nameof(FlowRunStatus.Failed) && fileSystem.IsFileOrUnlooked(layout.FreedFile)
                ? JsonDepth.ParseNode(fileSystem.ReadAllText(layout.FreedFile)) as JsonObject
                : null;
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The record <paramref name="raw"/> names, as written: a log by the one reading on of a log (<see cref="LogReadOn"/>), any other whole.</summary>
    private OrchestratorStateRaw Raw(OrchestratorLayout layout, FlowFile flow, FlowInstanceTree ids, string raw, IReadOnlySet<string>? steps, string? from, int? lines)
    {
        switch (raw)
        {
            case Status:
                return Whole(raw, layout.WorkflowStatusFile, () => $"run '{flow.Run}' keeps no '{layout.WorkflowStatusFile}'");

            case Plan:
                return Log(raw, layout.WorkflowPlanFile, from, lines, () => EntryLogHead.LogOf(fileSystem, layout.WorkflowPlanFile));

            case Steps:
                return Log(raw, layout.StepsFile, from, lines, () => EntryLogHead.LogOf(fileSystem, layout.StepsFile));

            case Events:
                var events = Log(raw, layout.EventsFile, from, lines, ask: null);

                return steps is null ? events : events with { Lines = [.. events.Lines.Where(line => TellsOf(line, steps))] };
        }

        var step = flow.Steps.First(step => steps!.Contains(step.Instance));
        var kept = layout.InstanceNamed(fileSystem, step.Instance, step.Agent);
        var directory = kept.Directory ?? throw new HarnessException(HarnessExit.Refused, kept.Behind!);

        if (raw == Stream)
        {
            var stream = Path.Combine(directory, StoredStream.FileName);

            return fileSystem.IsFileOrUnlooked(stream)
                ? Log(raw, stream, from, lines, () => StoredStream.LogOf(fileSystem, directory))
                : throw new HarnessException(HarnessExit.Refused, $"step '{ids.Spelt(step.Instance)}' keeps no '{stream}': no agent has begun it");
        }

        if (raw == Affected)
        {
            return Chosen(layout, flow, ids, step, directory, from, lines);
        }

        return Whole(
            raw,
            Path.Combine(directory, FlowStepStates.CameTo.First(each => each.Raw == raw).File),
            () =>
            {
                var keeps = states.KeepsIn(directory).Select(each => each.Raw).ToList();

                return $"step '{ids.Spelt(step.Instance)}' keeps no {raw} in '{directory}'; "
                    + (keeps.Count == 0 ? $"nor any other of {ReportText.Listed(FlowStepStates.CameTo.Select(each => each.Raw), "and")}" : $"it keeps its {ReportText.Listed(keeps, "and")}");
            });
    }

    /// <summary>The tests a step chose, by its own legs' run (<see cref="FlowStepChoices"/>) and the one reader of a choice (<see cref="AffectedChoices"/>).</summary>
    private OrchestratorStateRaw Chosen(OrchestratorLayout layout, FlowFile flow, FlowInstanceTree ids, FlowStepRecord step, string directory, string? from, int? lines)
    {
        var said = ids.Spelt(step.Instance);
        var entries = store.ReadAffectedTests(layout, FlowItems.Of(flow))?.Entries ?? [];
        var page = AffectedChoices.Read($"step '{said}'", FlowStepChoices.Of(fileSystem, runs, $"Step '{said}'", step, directory, entries), from, lines);

        return new OrchestratorStateRaw(Affected, Path.Combine(directory, OrchestratorLayout.StepLedgerFileName), page.Part.Lines, page.Part.Next) { More = page.Part.More, Text = page.Text };
    }

    private OrchestratorStateRaw Log(string raw, string file, string? from, int? lines, Func<LogId>? ask)
    {
        var read = LogReadOn.Read(fileSystem, file, from, lines, ask);
        return new OrchestratorStateRaw(raw, file, read.Lines, read.Next) { More = read.More };
    }

    /// <summary>A record its writer writes whole, as it stands; refused in the words of <paramref name="none"/> where it is not there.</summary>
    private OrchestratorStateRaw Whole(string raw, string file, Func<string> none)
    {
        try
        {
            return new OrchestratorStateRaw(raw, file, fileSystem.ReadAllText(file).TrimEnd('\n').Split('\n'), Next: null);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new HarnessException(HarnessExit.Refused, none(), gone);
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            throw KnownCauses.UnplacedInOtherWords(unread, why => $"'{file}' could not be read: {why}");
        }
    }

    /// <summary>Whether <paramref name="line"/>, an event as the run's log holds it, tells of one of <paramref name="steps"/>; a line that reads as none tells of none.</summary>
    private static bool TellsOf(string line, IReadOnlySet<string> steps)
    {
        try
        {
            return JsonDepth.ParseNode(line) is JsonObject told && told["instance"] is JsonValue value && value.TryGetValue<string>(out var instance) && steps.Contains(instance);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
