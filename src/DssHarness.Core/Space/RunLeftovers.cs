using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Space;

/// <summary>A run of the repository that never ended done, and nothing works on: a person goes on with it, or gives it up.</summary>
/// <param name="Run">Its name.</param>
/// <param name="Status">How its records say it stands.</param>
/// <param name="Since">When its state was last written.</param>
/// <param name="BuiltBytes">What the builds in its agents' trees on this machine came to, as each recorded it: to count every file it keeps would be the ending run's own wait.</param>
public sealed record RunUnfinished(string Run, string Status, DateTimeOffset Since, long BuiltBytes)
{
    /// <summary>The command that gives it up.</summary>
    public string GivesUp => $"{Hosts.ToolPackage.Command} delete-orchestrator {Run}";
}

/// <summary>What the end of a run took away of what nothing uses any more, and what it left.</summary>
/// <param name="Removals">What became of each thing that was looked at.</param>
/// <param name="Unfinished">The older runs that stand unfinished.</param>
/// <param name="CutOff">Whether an interrupt ended it before it was through.</param>
public sealed record LeftoversTaken(IReadOnlyList<SpaceRemoval> Removals, IReadOnlyList<RunUnfinished> Unfinished, bool CutOff)
{
    /// <summary>The agents of the run its own steps deleted as each slice was folded in or given up, and what was built in their trees on this machine.</summary>
    public AgentsFreed? Slices { get; init; }

    /// <summary>What went, as far as it was counted.</summary>
    public long FreedBytes => Removals.Where(removal => removal.Gone).Sum(removal => removal.Item.Bytes ?? 0);

    /// <summary>It as a person reads it: what was freed, by machine, then each thing that stayed with why, then the older runs that stand unfinished.</summary>
    public IReadOnlyList<string> Lines()
        =>
        [
            .. Slices is { Agents: > 0 } slices ? [$"the run's own steps deleted {ReportText.Counted(slices.Agents, "agent")} as their work was over, with ~{DiskSpace.Size(slices.Bytes)} of builds on this machine"] : Array.Empty<string>(),
            .. Lines(Removals),
            .. CutOff ? ["the interrupt came before all that nothing uses any more was looked for: the end of the next run takes the rest"] : Array.Empty<string>(),
            .. Unfinished.Count > 0
                ? [$"{ReportText.Counted(Unfinished.Count, "older run")} of this repository stand{(Unfinished.Count == 1 ? "s" : string.Empty)} unfinished and keep{(Unfinished.Count == 1 ? "s" : string.Empty)} all it holds: "
                    + string.Join("; ", Unfinished.Select(run => $"'{run.Run}', {run.Status.ToLowerInvariant()}, last written {SpaceRules.Day(run.Since)}, ~{DiskSpace.Size(run.BuiltBytes)} of builds, given up with '{run.GivesUp}'"))]
                : Array.Empty<string>(),
        ];

    /// <summary>
    /// What became of <paramref name="removals"/>, as a person reads it: a line of all that went, one of each that stayed, and one of all that only a person may choose, by number and size:
    /// it stands there after every run until they choose, so each by its place is for <c>free-disk</c> and the documents.
    /// </summary>
    /// <param name="removals">What became of each.</param>
    public static IReadOnlyList<string> Lines(IReadOnlyList<SpaceRemoval> removals)
    {
        ArgumentNullException.ThrowIfNull(removals);

        return
        [
            .. removals.Where(removal => removal.Gone)
                .GroupBy(removal => removal.Host, StringComparer.Ordinal)
                .Select(machine => $"freed {DiskSpace.Size(machine.Sum(removal => removal.Item.Bytes ?? 0))} on {machine.Key ?? "this machine"} of what nothing uses any more: "
                    + string.Join(", ", machine.Select(removal => $"{removal.Item.What}{(removal.Item.Bytes is { } bytes ? $" ({DiskSpace.Size(bytes)})" : " (not counted)")}"))),
            .. removals.Where(removal => removal.ToBeChosen)
                .GroupBy(removal => removal.Host, StringComparer.Ordinal)
                .Select(machine => $"{ReportText.Counted(machine.Count(), "build")} no leg uses any more{(machine.Key is { } host ? $" on {host}" : string.Empty)}, {Sizes([.. machine])}; "
                    + $"'{Hosts.ToolPackage.Command} {FreeDiskService.CommandName}{(machine.Key is null ? string.Empty : " --machines all")}' shows them"),
            .. removals.Where(removal => !removal.Gone && !removal.ToBeChosen)
                .Select(removal => $"left {removal.Item.What}, '{(removal.Host is { } host ? $"{host}: " : string.Empty)}{removal.Item.Path}': {removal.Why ?? removal.Item.Why}"),
        ];
    }

    private static string Sizes(IReadOnlyList<SpaceRemoval> left)
        => (left.Count(removal => removal.Item.Bytes is null), left.Sum(removal => removal.Item.Bytes ?? 0)) switch
        {
            (0, var bytes) => DiskSpace.Size(bytes),
            (var uncounted, _) when uncounted == left.Count => "not counted",
            (var uncounted, var bytes) => $"{DiskSpace.Size(bytes)} and {uncounted} not counted",
        };

    /// <summary>It as every document holds it.</summary>
    public JsonObject ToJson() => new()
    {
        ["bytes"] = FreedBytes,
        ["agents"] = Slices is { } slices ? new JsonObject { ["count"] = slices.Agents, ["builtBytes"] = slices.Bytes } : null,
        ["cutOff"] = CutOff,
        ["removed"] = Each(gone: true),
        ["left"] = Each(gone: false),
        ["unfinishedRuns"] = new JsonArray([.. Unfinished.Select(run => new JsonObject
        {
            ["run"] = run.Run,
            ["status"] = run.Status,
            ["lastWrittenUtc"] = run.Since.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["builtBytes"] = run.BuiltBytes,
            ["givesUp"] = run.GivesUp,
        })]),
    };

    private JsonArray Each(bool gone)
        => new([.. Removals.Where(removal => removal.Gone == gone).Select(removal => new JsonObject
        {
            ["host"] = removal.Host,
            ["kind"] = removal.Item.Kind.ToString(),
            ["what"] = removal.Item.What,
            ["path"] = removal.Item.Path,
            ["bytes"] = removal.Item.Bytes,
            ["why"] = gone ? null : removal.Why ?? removal.Item.Why,
        })]);
}

/// <summary>What the deletions of a run's agents freed on this machine: one small file for each, so two that end together never write over one another.</summary>
/// <param name="Agents">How many were deleted, as far as it was kept.</param>
/// <param name="Bytes">What the builds in their trees came to, as each build recorded it: their sources, which are the smaller part, are not among them.</param>
public sealed record AgentsFreed(int Agents, long Bytes)
{
    /// <summary>
    /// What the builds in the tree of <paramref name="agent"/> came to, those of the copies its legs work in among them, right before it is
    /// deleted: read from what each build recorded as it finished, for git deletes the tree and a walk only to count it would be the
    /// slice's own wait. <see langword="null"/> where it has no tree, or a record could not be read.
    /// </summary>
    /// <param name="fileSystem">Reads the records.</param>
    /// <param name="store">Reads the agent's record.</param>
    /// <param name="layout">The repository.</param>
    /// <param name="run">The run.</param>
    /// <param name="agent">The agent.</param>
    internal static long? Built(IFileSystem fileSystem, OrchestrationStore store, HarnessLayout layout, OrchestratorLayout run, string agent)
    {
        try
        {
            if (store.ReadAgent(run, agent)?.WorktreePath(layout) is not { } tree || !fileSystem.IsDirectoryOrUnlooked(tree))
            {
                return null;
            }

            return Below(Path.Combine(tree, HarnessLayout.LegsDirectoryName)).Prepend(tree)
                .SelectMany(root => Below(Path.Combine(root, VariantKey.BuildRootName)))
                .Sum(build => BuildRecord.BytesIn(fileSystem, build) ?? 0);

            IEnumerable<string> Below(string directory) => fileSystem.IsDirectoryOrUnlooked(directory) ? fileSystem.EnumerateDirectories(directory).Where(found => !fileSystem.IsLink(found)) : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // Only a number of a line: the deletion says for itself what it cannot read.
            return null;
        }
    }

    /// <summary>Keeps that the deletion of <paramref name="agent"/> freed <paramref name="bytes"/>; not kept where the disk would not take it, for it is only a number of a line.</summary>
    /// <param name="fileSystem">Writes it.</param>
    /// <param name="run">The run.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="bytes">What the builds in its tree came to.</param>
    internal static void Keep(IFileSystem fileSystem, OrchestratorLayout run, string agent, long bytes)
    {
        try
        {
            fileSystem.CreateDirectory(run.FreedDirectory);
            fileSystem.WriteAllTextAtomic(Path.Combine(run.FreedDirectory, agent), bytes.ToString(CultureInfo.InvariantCulture), CancellationToken.None);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The sum is told without it.
        }
    }

    /// <summary>What was kept of <paramref name="run"/>.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="run">The run.</param>
    /// <exception cref="IOException">It could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static AgentsFreed Of(IFileSystem fileSystem, OrchestratorLayout run)
    {
        var each = fileSystem.IsDirectoryOrUnlooked(run.FreedDirectory)
            ? fileSystem.EnumerateFiles(run.FreedDirectory, recursive: false)
                .Select(file => long.TryParse(fileSystem.ReadAllText(file), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : (long?)null)
                .OfType<long>()
                .ToList()
            : [];

        return new AgentsFreed(each.Count, each.Sum());
    }
}

/// <summary>
/// Takes away, with nobody asked, what the runs of one repository left that nothing uses any more, on every machine they used:
/// the copies of the main tree a run that ended done kept for itself, the agents that only read and outlived such a run, the copies
/// hosts keep of trees gone from here, and what builds of variants no leg names any more left (<see cref="UnusedVariants"/>).
/// </summary>
/// <remarks>
/// <para>
/// It is told of each by this repository's own records - the runs', the marks in the copies made for them, those of the hosts' copies - and searches
/// no disk, so nothing of another repository, nor anything a person made, is ever met. It decides nothing of how a thing goes: each is
/// removed by its one owner, under the lock its users take, and one that is held, changed or cannot be looked at stays and is said.
/// </para>
/// <para>
/// A run that is not done keeps everything, for it can be gone on with, so it may be asked beside any run at work; what the next run
/// builds in - the builds, the legs' copies and the hosts' copies of trees that are here - stays warm.
/// </para>
/// </remarks>
/// <param name="contextLoader">Reads the settings as they are now.</param>
/// <param name="store">Reads the runs.</param>
/// <param name="identity">Tells whether a run's engine still runs.</param>
/// <param name="agents">Deletes an agent.</param>
/// <param name="log">The runs' logs, whose log of an agent says what kept it.</param>
/// <param name="worktrees">Finds and removes a run's copies.</param>
/// <param name="copies">Removes what hosts keep.</param>
/// <param name="unused">Takes away what is left of variants no leg names.</param>
/// <param name="fileSystem">Measures what goes.</param>
/// <param name="output">Where what a log would not take is said.</param>
/// <param name="clock">When it is now.</param>
public sealed class RunLeftovers(
    IHarnessContextLoader contextLoader,
    OrchestrationStore store,
    IProcessIdentity identity,
    IAgentService agents,
    OrchestrationLog log,
    IWorktreeService worktrees,
    IHostCopyRemover copies,
    UnusedVariants unused,
    IFileSystem fileSystem,
    IHarnessOutput output,
    TimeProvider clock)
{
    private readonly FlowRunOwner _owner = new(store, identity, clock);

    /// <summary>
    /// What <see cref="TakeAsync"/> does as the session of <paramref name="run"/> ends, kept beside the run's records for whoever reads
    /// its state later, with what its own steps freed as each slice ended.
    /// </summary>
    /// <param name="mainCheckoutRoot">The repository.</param>
    /// <param name="run">The run.</param>
    /// <param name="cancellationToken">Ends it between two things.</param>
    public async Task<LeftoversTaken> AtTheEndAsync(string mainCheckoutRoot, OrchestratorLayout run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var taken = await TakeAsync(mainCheckoutRoot, run.Name, cancellationToken).ConfigureAwait(false);

        try
        {
            taken = taken with { Slices = AgentsFreed.Of(fileSystem, run) };

            var kept = taken.ToJson();

            kept["said"] = new JsonArray([.. taken.Lines().Select(line => JsonValue.Create(line))]);
            fileSystem.WriteAllTextAtomic(run.FreedFile, kept.ToText(JsonStateFile.Options), CancellationToken.None);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            output.Warn(FlowService.RunCommand, $"what the end of run '{run.Name}' freed could not be kept in '{run.FreedFile}': {ReportText.Sentence(ex.Message)}");
        }

        return taken;
    }

    /// <summary>
    /// Frees what may go now, of every run of the repository that is done and of every variant no leg names: safe beside a run at work, and
    /// waiting for none.
    /// </summary>
    /// <param name="mainCheckoutRoot">The repository.</param>
    /// <param name="ending">The run whose session is ending, which its own process still holds; <see langword="null"/> where none is.</param>
    /// <param name="cancellationToken">Ends it between two things: what went is still answered.</param>
    /// <param name="on">The one machine to free room on, where a disk is short: <see cref="SpaceMachines.Here"/>, or a host as a record names it; every machine where left out.</param>
    /// <returns>What went and what stayed; what could not even be looked for is among what stayed, never raised.</returns>
    public async Task<LeftoversTaken> TakeAsync(string mainCheckoutRoot, string? ending, CancellationToken cancellationToken, string? on = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);

        var removals = new List<SpaceRemoval>();
        var unfinished = new List<RunUnfinished>();
        HarnessContext? context = null;

        async Task StepAsync(string what, Func<HarnessContext, Task> take)
        {
            if (context is null || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await take(context).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Said once, of the whole (LeftoversTaken.CutOff).
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is Configuration.ConfigException or Processes.ProgramStartException)
            {
                removals.Add(Left(what, ex.Message));
            }
        }

        try
        {
            context = await contextLoader.LoadAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LeftoversTaken([], [], CutOff: true);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is Configuration.ConfigException or Processes.ProgramStartException)
        {
            return new LeftoversTaken([Left("what nothing uses any more", ex.Message)], [], CutOff: false);
        }

        var done = new List<(OrchestratorLayout Layout, FlowFile Flow)>();

        await StepAsync("what the runs left", at =>
        {
            foreach (var run in store.Orchestrators(at.Layout))
            {
                Weigh(at, run, ending, done, unfinished, removals, cancellationToken);
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        if (on is null or SpaceMachines.Here)
        {
            await StepAsync("the agents that only read of runs that are done", at => AgentsAsync(at, done, removals, cancellationToken)).ConfigureAwait(false);
            await StepAsync("the copies runs that are done kept", at => RunCopiesAsync(at, done, removals, cancellationToken)).ConfigureAwait(false);
            await StepAsync("what variants no leg names any more left", async at => removals.AddRange(await unused.TakeHereAsync(at, only: null, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
        }

        if (on is not SpaceMachines.Here)
        {
            IReadOnlySet<string>? only = on is null ? null : new HashSet<string>(StringComparer.OrdinalIgnoreCase) { on };

            // The copies of trees that are gone first: a variant built in one went with it.
            await StepAsync("the copies hosts keep of trees that are gone", at => HostCopiesAsync(at, only, removals, cancellationToken)).ConfigureAwait(false);
            await StepAsync("what variants no leg names any more left on hosts", async at => removals.AddRange(await unused.TakeOnHostsAsync(at, only, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);
        }

        return new LeftoversTaken(removals, unfinished, cancellationToken.IsCancellationRequested);

        SpaceRemoval Left(string what, string why)
            => new(new SpaceItem(mainCheckoutRoot, SpaceKind.Repository, mainCheckoutRoot, what, null, null, SpaceStanding.Listed, string.Empty), Gone: false, why.TrimEnd('.'));
    }

    /// <summary>Tells a run that is done, whose leavings may go, from one that stands unfinished; one whose engine still runs, or that was made by hand, is neither.</summary>
    private void Weigh(HarnessContext context, OrchestratorLayout run, string? ending, List<(OrchestratorLayout, FlowFile)> done, List<RunUnfinished> unfinished, List<SpaceRemoval> removals, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var ends = string.Equals(run.Name, ending, StringComparison.Ordinal);

        try
        {
            if ((!ends && _owner.MayBeLive(run)) || store.ReadFlow(run) is not { } flow)
            {
                return;
            }

            if (flow.Status == nameof(FlowRunStatus.Done))
            {
                done.Add((run, flow));
            }
            else if (!ends)
            {
                var built = store.Agents(run).Sum(agent => AgentsFreed.Built(fileSystem, store, context.Layout, run, agent.Name) ?? 0);

                unfinished.Add(new RunUnfinished(run.Name, flow.Status, new DateTimeOffset(fileSystem.LastWriteTimeUtc(run.FlowFile), TimeSpan.Zero), built));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            removals.Add(new SpaceRemoval(new SpaceItem(context.Layout.MainCheckoutRoot, SpaceKind.Orchestrator, run.Directory, $"all of run '{run.Name}'", null, null, SpaceStanding.InUse, string.Empty), Gone: false, $"whether it is done is not told: {ex.Message.TrimEnd('.')}"));
        }
    }

    /// <summary>Deletes each agent that only read and that a step of a done run made for itself, where a session cut off after the run's last record left it.</summary>
    private async Task AgentsAsync(HarnessContext context, IReadOnlyList<(OrchestratorLayout Layout, FlowFile Flow)> done, List<SpaceRemoval> removals, CancellationToken cancellationToken)
    {
        foreach (var (run, flow) in done)
        {
            foreach (var agent in flow.Steps.Where(step => step.Type == "reason").Select(step => step.Made).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (store.ReadAgent(run, agent) is not { State: AgentStates.Live, Reads: true } record)
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();

                var place = record.WorktreePath(context.Layout) is { } tree && fileSystem.IsDirectoryOrUnlooked(tree) ? tree : null;
                var item = new SpaceItem(context.Layout.MainCheckoutRoot, SpaceKind.Worktree, place ?? run.Directory, $"agent '{agent}' of '{run.Name}', which only read", AgentsFreed.Built(fileSystem, store, context.Layout, run, agent), null, SpaceStanding.Listed, string.Empty);
                var deleted = await FlowService.DeleteReadingAgentAsync(store, agents, log, line => output.Warn(FlowService.RunCommand, line), context.Layout.MainCheckoutRoot, run, agent, CancellationToken.None, keepsChanged: true).ConfigureAwait(false);

                removals.Add(new SpaceRemoval(item, deleted.Succeeded, deleted.Succeeded ? null : deleted.Message.TrimEnd('.')));
            }
        }
    }

    /// <summary>
    /// Takes away each copy this tool made inside the folder of a run that is done - what its advisor read, its red tests ran
    /// again in, a sweep ran on - waiting for nobody: where a leg or a write holds the main tree, the copy is left for the next time.
    /// </summary>
    private async Task RunCopiesAsync(HarnessContext context, IReadOnlyList<(OrchestratorLayout Layout, FlowFile Flow)> done, List<SpaceRemoval> removals, CancellationToken cancellationToken)
    {
        var main = context.Layout.MainCheckoutRoot;

        foreach (var (run, copy) in done.SelectMany(run => worktrees.CopiesUnder(main, run.Layout.Directory).Select(copy => (run.Layout, copy))))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var item = new SpaceItem(main, SpaceKind.GitWorktree, copy, $"the copy '{Path.GetFileName(copy)}' of run '{run.Name}'", null, null, SpaceStanding.Listed, string.Empty);

            using var held = MainTreeWriteLock.TakeIfFree(main);

            if (held is null)
            {
                removals.Add(new SpaceRemoval(item, Gone: false, "the main tree is being worked in; the end of the next run takes it"));
                continue;
            }

            var removed = await worktrees.RemoveCopyAsync(main, copy).ConfigureAwait(false);

            // Counted by the removal as it went: nothing is walked a second time for the number.
            removals.Add(new SpaceRemoval(item with { Bytes = removed.FreedBytes }, removed.Succeeded, removed.Succeeded ? null : removed.Outcome.Message.TrimEnd('.')));
        }
    }

    /// <summary>Asks each host this machine records a copy on of a tree that is gone to remove it, side by side, each once: one that does not answer is asked again at the next run's end.</summary>
    private async Task HostCopiesAsync(HarnessContext context, IReadOnlySet<string>? only, List<SpaceRemoval> removals, CancellationToken cancellationToken)
    {
        var hosts = copies.HostsHoldingGone(context).Where(host => only?.Contains(host) != false).ToList();
        var answers = await Task.WhenAll(hosts.Select(async host =>
        {
            try
            {
                return (Host: host, Removal: await copies.RemoveGoneAsync(context, host, measureOnly: false, cancellationToken).ConfigureAwait(false), Why: (string?)null);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
            {
                return (Host: host, Removal: HostCopyRemoval.None, Why: ex.Message.TrimEnd('.'));
            }
        })).ConfigureAwait(false);

        foreach (var (host, removal, why) in answers)
        {
            removals.AddRange(removal.Removed.Select(gone => new SpaceRemoval(
                Of(gone.Copy.Path, $"its copy of '{gone.Copy.Tree}', which is gone", gone.Bytes), Gone: true, Why: null) { Host = host }));

            if (why is not null || removal.Unfinished.Count > 0)
            {
                removals.Add(new SpaceRemoval(Of("~", "copies of trees that are gone", null), Gone: false, why ?? string.Join("; ", removal.Lines.Select(line => line.TrimEnd('.')))) { Host = host });
            }
        }

        SpaceItem Of(string path, string what, long? bytes) => new(context.Layout.MainCheckoutRoot, SpaceKind.HostCopy, path, what, bytes, null, SpaceStanding.Listed, string.Empty);
    }
}
