using System.Globalization;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Secrets;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What <c>read-orchestrator-state --item</c> asks of one work item.</summary>
/// <param name="Item">The item, by its whole name or its instance's spelling; null where none was named.</param>
public sealed record OrchestratorItemAsk(string? Item)
{
    /// <summary>Whether its transcript is asked.</summary>
    public bool Transcript { get; init; }

    /// <summary>Whether the transcript is followed as it is written, until the item or its run ends.</summary>
    public bool Follow { get; init; }

    /// <summary>Whether the diff of its code is asked.</summary>
    public bool Diff { get; init; }

    /// <summary>The one file whose diff is asked; null for every one.</summary>
    public string? File { get; init; }

    /// <summary>Where an earlier reading of the same transcript or diff ended; null for its start.</summary>
    public string? From { get; init; }

    /// <summary>The most lines of it read; null for every one there is.</summary>
    public int? Lines { get; init; }

    /// <summary>Each option given beside these that asks something of the whole run.</summary>
    public IReadOnlyList<string> OfTheRun { get; init; } = [];
}

/// <summary>Shows a person one work item of a run: what it is to do, what its agents say as they work, and its code so far.</summary>
public interface IOrchestratorItemService : IUseCase
{
    /// <summary>One work item of a run. Reads only: nothing of the run, a worktree or an index is written, and no lock of theirs is taken.</summary>
    /// <param name="startDirectory">The directory the command acts on.</param>
    /// <param name="run">The run.</param>
    /// <param name="ask">What is asked of which item.</param>
    /// <param name="json">Whether to answer with one JSON document.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    Task<CommandOutcome> ReadAsync(string startDirectory, string run, OrchestratorItemAsk ask, bool json, CancellationToken cancellationToken = default);
}

/// <summary>The read of one work item (<see cref="IOrchestratorItemService"/>).</summary>
/// <param name="contextLoader">Loads the repository's configuration and layout.</param>
/// <param name="platform">Tells the main checkout from an agent's worktree.</param>
/// <param name="fileSystem">Reads the steps' streams.</param>
/// <param name="store">Reads the run's records.</param>
/// <param name="identity">Tells whether the run's engine stands.</param>
/// <param name="changes">Tells what the item changed itself.</param>
/// <param name="git">Words the diff of it.</param>
/// <param name="keys">The slot whose secrets the diff is masked by.</param>
/// <param name="isolation">What the mask's one maker is made with.</param>
/// <param name="output">Takes a followed transcript as it is told, and says how a path is shown.</param>
/// <param name="clock">The moment the item is read, and the pace it is followed at.</param>
public sealed class OrchestratorItemService(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IFileSystem fileSystem,
    OrchestrationStore store,
    IProcessIdentity identity,
    ItemChanges changes,
    IGitClient git,
    AgentKeyStore keys,
    IAgentIsolation isolation,
    IHarnessOutput output,
    TimeProvider clock) : IOrchestratorItemService
{
    private readonly FlowRunOwner _owner = new(store, identity, clock);
    private readonly ItemCodeReader _code = new(changes, git);

    /// <inheritdoc/>
    public async Task<CommandOutcome> ReadAsync(string startDirectory, string run, OrchestratorItemAsk ask, bool json, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);
        ArgumentNullException.ThrowIfNull(ask);

        if ((OrchestrationRules.NameProblem(run) ?? AskedWrong(ask, json)) is { } wrong)
        {
            return CommandOutcome.Usage(wrong);
        }

        var context = await MainTree.LoadAsync(contextLoader, platform, startDirectory, cancellationToken).ConfigureAwait(false);

        // A following looks again past a file another program holds, so it begins once no other program holds what it begins
        // from; a read of what stands is answered at once, held or not.
        T Begun<T>(Func<T> read) => ask.Follow ? store.ReadToChange(read) : read();

        if (Begun(() => store.ReadStanding(OrchestratorLayout.Of(context.Layout, run))) is not { Layout: var layout })
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(run));
        }

        string? stateGone = null;

        if (Begun(() => OrchestratorService.EngineHeld(store, _owner, layout, out stateGone)) is not { } read)
        {
            return CommandOutcome.Refused(stateGone ?? $"orchestrator '{run}' holds no '{layout.FlowFile}': no workflow runs it, so it has no work item to read");
        }

        var asOf = clock.GetUtcNow();
        var items = FlowItems.Of(read.Flow);
        var (named, refusal) = FlowNamedItems.Of(read.Flow, items).Find(ask.Item!);

        if (named is null)
        {
            return CommandOutcome.Usage(refusal!);
        }

        if (ask.Follow)
        {
            return await FollowAsync(layout, named, ask, cancellationToken).ConfigureAwait(false);
        }

        // Every record of the run the answer is made of is one read, looked at once after it, as the read of its state is.
        var (answer, gone) = await store.RecordsOfTheRunAsync(layout, () => AnsweredAsync(context, layout, read.Flow, read.Engine, items, named, ask, asOf, json, cancellationToken)).ConfigureAwait(false);

        return gone is not null ? CommandOutcome.Refused(gone) : answer!;
    }

    /// <summary>What is wrong with what is asked, told before anything is read; null where it asks one thing.</summary>
    private static string? AskedWrong(OrchestratorItemAsk ask, bool json)
        => ask.Item is null ? $"{(ask.Diff ? "--diff" : ask.Transcript ? "--transcript" : "--follow")} is of one work item: name it with --item"
            : ask.Item.Length == 0 ? "--item takes a work item's name"
            : ask.OfTheRun is [var other, ..] ? $"--item shows one work item, and {other} is of the whole run: give one of them"
            : ask is { Transcript: true, Diff: true } ? "--transcript asks for what a work item's agents say and --diff for its code: give one of them"
            : ask is { Follow: true, Transcript: false } ? "--follow goes on with a transcript: give it with --transcript"
            : ask.Follow && json ? "--follow tells a person each line as it is written, and --json answers one document: read a transcript on with --from instead"
            : ask is { Follow: true, Lines: not null } ? "--follow tells every line, and --lines a part of them: give one of them"
            : ask is { Transcript: false, Diff: false } && (ask.From is not null || ask.Lines is not null) ? "--from and --lines are of a work item's transcript or its diff: give them with --transcript or --diff"
            : ask.Lines < 1 ? "--lines takes 1 or more"
            : null;

    private async Task<CommandOutcome> AnsweredAsync(
        HarnessContext context,
        OrchestratorLayout layout,
        FlowFile flow,
        FlowEngineState engine,
        FlowItems items,
        FlowNamedItem named,
        OrchestratorItemAsk ask,
        DateTimeOffset asOf,
        bool json,
        CancellationToken cancellationToken)
    {
        var view = ItemViewReader.Of(flow, items, named).View();
        var report = new ItemReport(view);

        if (ask.Transcript)
        {
            report = report with { Transcript = Transcript(layout, view, engine, ask) };
        }
        else if (named.Item is { } item)
        {
            var place = new FlowRunPlace(
                context.Layout.MainCheckoutRoot,
                layout.Name,
                flow.StartCommit,
                store.ReadDefinition(layout) ?? throw new HarnessException(HarnessExit.Refused, $"'{layout.DefinitionFile}', the workflow the run runs, is not there, so what an item changed cannot be weighed"),
                flow.Branch);

            if (ask.Diff)
            {
                var mask = Agents.AgentProviders.Resolve(context.Config).Providers is { } providers ? new ReasonLaunch(fileSystem, keys, updates: null, isolation).Mask(context.Layout, providers) : null;
                var (code, diff) = await _code.DiffAsync(place, context, item, items, ItemTranscript.MadeOf(layout), ask.File, ask.From, ask.Lines, mask, cancellationToken).ConfigureAwait(false);

                report = report with { Code = code, Diff = diff };
            }
            else
            {
                report = report with { Code = await _code.FilesAsync(place, context, item, items, cancellationToken).ConfigureAwait(false) };
            }

            report = report with { Code = report.Code! with { Dropped = [.. view.Agents.Where(agent => WasDropped(layout, agent))] } };
        }

        var said = ItemViewReports.Said(flow.Run, report);
        var state = new OrchestratorState(layout, flow, engine, asOf, items.Ids, Plan: null, []) { Item = report };

        return CommandOutcome.Ok(said) with
        {
            Data = json ? [OrchestratorStateReports.Document(said, state, output.Shown)] : ItemViewReports.Lines(state, report),
            Quiet = json || report is { Transcript: null, Diff: null },
        };
    }

    /// <summary>
    /// Whether <paramref name="agent"/> was deleted, or its deletion begun, with nothing more of it folded, by its record. One
    /// that is gone or does not read is a doubt already of what the item changed (<see cref="ItemChanges"/>).
    /// </summary>
    private bool WasDropped(OrchestratorLayout layout, string agent)
    {
        try
        {
            return store.ReadAgent(layout, agent) is { Abandoned: true };
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return false;
        }
    }

    private ItemTranscriptPart Transcript(OrchestratorLayout layout, ItemView view, FlowEngineState engine, OrchestratorItemAsk ask)
    {
        if (view.Named.Item is not { } item)
        {
            return ask.From is null
                ? new ItemTranscriptPart([], Next: null, More: false)
                : throw new HarnessException(HarnessExit.UsageError, $"'{ask.From}' is no place in this work item's transcript: it has not begun, so it has none");
        }

        var transcript = ItemTranscript.Of(fileSystem, layout, item, ask.From);
        var (told, more) = transcript.Read(view.Steps.Where(step => ItemViewReader.HasBegun(step.Record)), ask.Lines, stands: FlowStatus.Stands(engine));

        return new ItemTranscriptPart(told, transcript.Cursor, more);
    }

    /// <summary>
    /// Tells the item's transcript as it is written, until the item ended (0), its run stopped, paused or ended before it did or
    /// its engine has gone (<see cref="HarnessExit.Incomplete"/>), or the person leaves (<see cref="HarnessExit.Cancelled"/>).
    /// Whether an engine stands is asked before what it recorded is read, so nothing it recorded as it went is left untold. A
    /// file of the run another program holds that moment ends nothing: it is said, and looked at again at the next look, with
    /// what was read before it told and nothing told twice.
    /// </summary>
    private async Task<CommandOutcome> FollowAsync(OrchestratorLayout layout, FlowNamedItem named, OrchestratorItemAsk ask, CancellationToken cancellationToken)
    {
        ItemFollowing? following = null;
        ItemTranscript? transcript = null;
        var holds = new HoldsSaid(new WaitWatch($"what work item '{named.Name}' says", told => output.Info(OrchestratorStateService.CommandName, told.Line()), Bound: null, clock));

        while (true)
        {
            FileHeld? held = null;
            Look? ended = null;
            string? gone = null;

            try
            {
                (ended, gone) = store.RecordsOfTheRun(layout, Looked);
            }
            catch (HarnessException met) when (KnownCauses.Unplaced(met) && FileHeld.Among(met) is not null)
            {
                held = FileHeld.Among(met);
            }

            Look Looked()
            {
                var engine = store.ReadOwner(layout) is { } owner && _owner.Stands(owner);

                if (following is null)
                {
                    following = new ItemFollowing(fileSystem, store, layout, named);
                    output.Info(OrchestratorStateService.CommandName, ItemViewReports.Following(following.Run.Run, following.Named, following.State));
                }
                else
                {
                    following.Refresh();
                }

                if (following.Named.Item is { } item)
                {
                    transcript ??= ItemTranscript.Of(fileSystem, layout, item, ask.From);
                    var settled = new HashSet<string>(StringComparer.Ordinal);
                    var (told, _) = transcript.Read(following.Open, lines: null, step => settled.Add(step.Record.Instance), met => held = met, engine);

                    following.Settle(settled);

                    foreach (var line in ItemViewReports.Transcript(told))
                    {
                        output.Data(line);
                    }
                }

                return new Look(held is not null ? null
                    : following.Ended ? CommandOutcome.Ok($"work item '{following.Named.Name}' ended: {following.State!.ToLower(CultureInfo.InvariantCulture)}")
                    : engine ? null
                    : new CommandOutcome(HarnessExit.Incomplete, ItemViewReports.LeftBehind(following.Run, following.Named)));
            }

            holds.Looked(held);

            if (gone is not null)
            {
                return CommandOutcome.Refused(gone);
            }

            if (ended?.End is { } end)
            {
                return end;
            }

            try
            {
                await Task.Delay(StopCadence.WatchEvery, clock, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                var next = transcript is null ? string.Empty : $" --from {transcript.Cursor}";

                return CommandOutcome.Failed(HarnessExit.Cancelled, $"no longer following work item '{(following?.Named ?? named).Name}', which goes on; '{ItemViewReports.TranscriptCommand(following?.Run.Run ?? layout.Name, following?.Named ?? named)} --follow{next}' goes on from here");
            }
        }
    }

    /// <summary>What one look at a followed item found.</summary>
    /// <param name="End">How the following ends; null while it goes on.</param>
    private sealed record Look(CommandOutcome? End);
}
