using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Application;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Runs;

/// <summary>What <c>clean</c> was asked to do.</summary>
/// <param name="Directory">The directory the command was typed in.</param>
/// <param name="LegNames">The legs named with <c>--legs</c>, or null when it was left out.</param>
/// <param name="DryRun">Whether to say what each build directory holds, and remove nothing.</param>
/// <param name="Json">Whether the ledger is wanted as data rather than as a table.</param>
/// <param name="Here">
/// The host this machine is to the machine that sent the legs here, as <see cref="LegRunRequest.Here"/>
/// says; <see langword="null"/> where this machine places them itself.
/// </param>
public sealed record CleanRequest(
    string Directory,
    IReadOnlyList<string>? LegNames,
    bool DryRun = false,
    bool Json = false,
    HostId? Here = null)
{
    /// <summary>
    /// Whether the clean removes the workers an earlier version of this tool kept beside the repository's trees, or in
    /// their <see cref="HarnessLayout.FormerMutationsDirectoryName"/> (<see cref="CleanService.FormerWorkersOption"/>), on
    /// each machine a selected leg runs on, and nothing else.
    /// </summary>
    public bool FormerWorkers { get; init; }

    /// <summary>
    /// Whether the clean removes the copies hosts keep of worktrees gone from this machine
    /// (<see cref="CleanService.GoneCopiesOption"/>), told by the tree this machine's record names, on every host the
    /// record names one on - or, where legs are named, those a named leg can run on - and nothing else.
    /// </summary>
    public bool GoneCopies { get; init; }
}

/// <summary>
/// Removes each selected leg's build directory wherever the leg runs - this machine, a WSL distribution's
/// copy, an ssh host's copy - with the mutation workers its sweeps keep in its tree and the copies of it its legs
/// work in, or, asked for a dry run, says what each holds and the room left beside it.
/// </summary>
/// <remarks>
/// For a machine whose disk a build filled. Nothing else removes a build directory from a host's copy: a
/// build that starts from clean fills the disk again as it goes, and deleting the worktree takes its local
/// tree too. So it writes nothing on the machine it removes from before it has removed: no sync, no lock
/// entry, no run records - a leg another run holds is kept from it by the lock file being read, under the
/// mutex a run needs to write one, and never by an entry of its own. The directory is renamed aside while
/// no run can take the lock, then removed; one an earlier removal left aside is removed by the next. A host
/// whose DssHarness is behind this machine's is still brought to this build first, as it is by every
/// command that asks it anything, and that write needs room.
/// <para>
/// A leg's mutation workers are removed the same way, and first, so the room its line says is the room once they are
/// gone: its own variant's, its self-test's, and those of any variant no leg of its host and tree builds any more,
/// which nothing else would ever remove - another leg's are that leg's. Each variant's go under the lock a sweep of
/// it takes: a sweep running keeps every worker of its variant from it, and a worker a live sweep still claims is
/// kept; one whose sweep died holding it is released first, and said. A directory under a worker's name that no sync
/// made is said and left. Where a host holds no copy of the tree, it holds nothing of it to remove: the workers kept
/// there were in the copy.
/// </para>
/// <para>
/// The copies of the tree its legs work in go the same way - the leg's own variant's, and those of any variant no leg
/// builds any more - whatever the configuration says now: a copy made under a setting since changed is still the leg's.
/// Each goes under the lock a run takes on it: one a run is building in, or replacing, is kept and said, and the clean
/// of that leg is refused-locked.
/// </para>
/// <para>
/// A dry run ends as the clean would: it prints all it measured, and a leg a run holds - its build directory, a worker
/// a sweep holds, or a copy a run holds - is refused-locked in the dry run too, exit 13.
/// </para>
/// </remarks>
public sealed class CleanService(
    IHarnessContextLoader contextLoader,
    LegsService legsService,
    RunLock runLock,
    ISyncTransportFactory transports,
    RemoteLegRunner remoteLegs,
    LegExecutor legExecutor,
    ISyncService syncService,
    LocalSyncTransport localTransport,
    IProcessIdentity identity,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output,
    IRepositoryTrees trees,
    IHostCopyRemover hostCopies) : IUseCase
{
    /// <summary>The command, as it is typed and as it reports.</summary>
    public const string CommandName = "clean";

    /// <summary>The option that measures and removes nothing, passed on to a host as it was given here.</summary>
    public const string DryRunOption = "--dry-run";

    /// <summary>
    /// The option that removes the workers an earlier version of this tool kept beside the repository's trees, or in
    /// their <see cref="HarnessLayout.FormerMutationsDirectoryName"/>, and nothing else, passed on to a host as it was
    /// given here.
    /// </summary>
    public const string FormerWorkersOption = "--former-workers";

    /// <summary>
    /// The option that removes the copies hosts keep of worktrees gone from this machine, told by the tree this machine's
    /// record names, and nothing else.
    /// </summary>
    public const string GoneCopiesOption = "--gone-copies";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IHostCopyRemover _hostCopies = hostCopies;
    private readonly LegsService _legsService = legsService;
    private readonly RunLock _runLock = runLock;
    private readonly ISyncTransportFactory _transports = transports;
    private readonly RemoteLegRunner _remoteLegs = remoteLegs;
    private readonly LegExecutor _legExecutor = legExecutor;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly LocalSyncTransport _localTransport = localTransport;
    private readonly IRepositoryTrees _trees = trees;
    private readonly WorkerCopies _workers = new(syncService, localTransport, fileSystem, output, identity, CommandName);
    private readonly BuildDirectoryRemoval _removal = new(runLock, fileSystem);

    /// <summary>Removes, or measures, every selected leg's build directory, and reports the ledger.</summary>
    /// <param name="request">What the command was asked to do.</param>
    /// <param name="cancellationToken">Stops the command, here and on every host.</param>
    /// <returns>The ledger, as a table or as the document <c>--json</c> asks for.</returns>
    public async Task<CommandOutcome> RunAsync(CleanRequest request, CancellationToken cancellationToken = default)
        => (await ExecuteAsync(request, cancellationToken).ConfigureAwait(false)).ToOutcome(request.Json, _output.Shown);

    /// <summary>
    /// Removes, or measures, every selected leg's build directory, and answers what the clean reached, in the terms its
    /// caller answers in: the answer of every command that runs legs, which a step of an orchestrator run reads typed.
    /// </summary>
    /// <param name="request">What the command was asked to do.</param>
    /// <param name="cancellationToken">Stops the command, here and on every host.</param>
    /// <returns>What the clean reached; it keeps no run directory of records, so it names no run.</returns>
    public async Task<LegRunResult> ExecuteAsync(CleanRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var context = await _contextLoader.LoadAsync(request.Directory, cancellationToken).ConfigureAwait(false);

        // Each removes one thing and nothing else: asked for both, neither is the clean asked for.
        if (request.FormerWorkers && request.GoneCopies)
        {
            return Stopped(
                HarnessExit.UsageError,
                $"{FormerWorkersOption} and {GoneCopiesOption} each remove one thing and nothing else: run the clean once for each.",
                [],
                context.Config.Defaults.DurationWarningFactor,
                []);
        }

        // Driven by the record, never by the legs: a host keeps the copies a gone tree left whether or not a leg runs there.
        if (request.GoneCopies)
        {
            return await GoneCopiesAsync(context, request, cancellationToken).ConfigureAwait(false);
        }

        // What a copy of the tree needs of a host: no program starts there, so a host without the build's tools
        // still has its build directories removed.
        var report = await _legsService
            .CheckAsync(request.Directory, request.LegNames, LegWorkload.Copy, request.Here, LocalTrees.InPlace, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var placed = LegRunPlan.From(context, report, _platform, out var skipped);
        var factor = context.Config.Defaults.DurationWarningFactor;

        if (placed.Count == 0)
        {
            var nothing = LegRunPlan.NothingRuns(skipped);
            return Stopped(nothing.ExitCode, nothing.Message, skipped, factor, nothing.Details ?? []);
        }

        var ledger = new LegLedger(_output, CommandName, dispatched: request.Here is not null);

        foreach (var entry in skipped)
        {
            ledger.Record(entry);
        }

        LegExecution execution;

        // The machines whose former workers a leg of this clean has taken, each by the first leg that runs there.
        var machines = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        // Through the executor every leg-running command uses, so each leg ends with a line of its own: a host
        // that stops answering skips its own legs and no other's, and an interrupted clean still says what it
        // had removed, naming the legs it left.
        try
        {
            execution = await _legExecutor
                .RunAsync(
                    new LegExecutionRequest
                    {
                        Legs = [.. placed.Select(leg => leg.ToPlan())],
                        RunLeg = async (plan, token) => await CleanAsync(
                                context,
                                placed.Single(leg => string.Equals(leg.Name, plan.Name, StringComparison.Ordinal)),
                                request,
                                machines,
                                ledger,
                                token)
                            .ConfigureAwait(false),
                    },
                    ledger,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // As a run that builds ends where its legs raise an end: a directory already removed is gone whatever stopped
            // the rest, and said first.
            return LegRunResult.OfAnEnd(CommandName, run: null, runDirectory: null, ledger, factor, ex, _ => []);
        }

        var built = ledger.Build(factor);

        return new LegRunResult(
            CommandName,
            Run: null,
            RunDirectory: null,
            built,
            built.ExitCodeGiven(execution.Cancelled, execution.Unfinished),
            built.Summarize(execution.Cancelled, execution.Unfinished),
            execution.Cancelled,
            execution.Unfinished,
            built.Render())
        {
            // A leg a run is building is waited out, not put right: where that is what the code says, a caller that can
            // try again knows to.
            Cause = built.CauseGiven(execution.Cancelled, execution.Unfinished),
        };
    }

    /// <summary>
    /// Removes, or measures, one leg's build directory where the leg runs: on an ssh host, through the host's own clean,
    /// each try it makes of the host lost under it on the leg's line (<see cref="LegLedger.Outage"/>).
    /// </summary>
    private async Task<LegEntry> CleanAsync(
        HarnessContext context,
        PlacedLeg leg,
        CleanRequest request,
        ConcurrentDictionary<string, string> machines,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();

        if (request.FormerWorkers)
        {
            return await FormerWorkersAsync(context, leg, request, machines, cancellationToken).ConfigureAwait(false) with
            {
                Duration = Stopwatch.GetElapsedTime(started),
            };
        }

        // The lock a build of this leg takes, so a build holding it is seen, and a build about to take it is kept out.
        var building = leg.BuildLock(RunId.New(), CommandName);

        if (!leg.Dispatched)
        {
            // The workers first, so the room the build directory's removal measures is the room once all are gone, and
            // the leg's copies with them: the tree's own build directory last, for what it alone holds.
            KeptCleaned? workers = null;
            KeptCleaned? copies = null;
            LegEntry here;

            try
            {
                workers = await CleanWorkersAsync(context, leg, request.DryRun, cancellationToken).ConfigureAwait(false);
                (workers as KeptRefused)?.Refusal.Throw();

                // Looked at between each part, whatever the part before it or after it holds: a tree that keeps no leg copy has
                // none to stop between, and a stop that came as a worker went never goes on to the build directory.
                cancellationToken.ThrowIfCancellationRequested();
                copies = await CleanCopiesAsync(context, leg, request.DryRun, cancellationToken).ConfigureAwait(false);
                (copies as KeptRefused)?.Refusal.Throw();
                cancellationToken.ThrowIfCancellationRequested();
                here = CleanHere(context.Layout, leg, building, request.DryRun);
            }
            catch (Exception ex) when ((KnownCauses.RefusalBegun(ex) is not null || (cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithNothingToSay(ex)))
                && (workers is { Changed: true } || copies is { Changed: true }))
            {
                // A refusal of the run - a place that could not be told among them - met once something of the leg had gone:
                // the leg's line says what went, recorded before the refusal ends the run, as a leg that reached verdicts
                // worth keeping answers with both (LegEntry.EndsTheRun). This command's own stop met so leaves the same line,
                // which carries no refusal: the run ends interrupted, as the stop has it.
                var ended = leg.Entry(
                    LegVerdict.Stopped,
                    ReportText.Apart(new[] { workers?.Detail, copies?.Detail, RestNotCleaned }.Where(part => part is { Length: > 0 }))) with
                {
                    Space = WorkersAlone(leg.BuildDirectory).With(workers?.Holds, copies?.Holds),
                    Duration = Stopwatch.GetElapsedTime(started),
                };

                return ended.WithRefusalMet(ex);
            }

            var parts = new[] { here.Detail, workers?.Detail, copies?.Detail }.Where(part => part is { Length: > 0 }).ToList();

            // The line carries the code its verdict was reached in, by the one rule of a removal that leaves copies: a worker
            // or a copy left because whether a run holds it cannot be told is 13 where what was asked does not read, 16 where
            // the disk would not give it (file-failed), never the failed verdict's 20.
            var end = Verdicts.OfARemoval([(here.Verdict, here.ExitCode ?? Verdicts.ExitCodeFor(here.Verdict)), .. Ranked(workers), .. Ranked(copies)], interrupted: false);

            return (workers is not null || copies is not null
                ? here with
                {
                    Verdict = end.Verdict,
                    ExitCode = end.ExitCode,
                    Detail = ReportText.Apart(parts),
                    Space = (here.Space ?? WorkersAlone(leg.BuildDirectory)).With(workers?.Holds, copies?.Holds),
                }
                : here) with { Duration = Stopwatch.GetElapsedTime(started) };
        }

        // A run started on this machine that is building the leg there holds this machine's lock too, for as
        // long as it runs: asked here first - on a dry run as well, so it ends as the clean would - the host is never
        // sent a command a run of this machine's holds off.
        // So does a sweep of the leg there, in the copy of its own it is swept in, which that host's clean removes.
        if ((_runLock.HeldBy(context.Layout, building)
                ?? _runLock.HeldBy(context.Layout, LegCopies.Whole(LegCopies.PathOf(leg.HostTreeRoot, leg.Variant), CommandName, leg.Host.Host))) is { } held)
        {
            return leg.Entry(LegVerdict.RefusedLocked, held) with { Duration = Stopwatch.GetElapsedTime(started) };
        }

        // Asked before the host is sent the command: DssHarness there runs a command in the tree's copy, and
        // refuses one for a copy that is not there as a host it could not run it on.
        var transport = _transports.For(leg.Host);

        // A host holding no copy of the tree holds nothing of it to remove: the workers a sweep kept there were in the copy.
        if (!await transport.RootExistsAsync(leg.HostTreeRoot, cancellationToken).ConfigureAwait(false))
        {
            return leg.Entry(LegVerdict.Passed, $"nothing to remove: {leg.Named} holds no copy of this tree at '{leg.HostTreeRoot}'")
                with { Duration = Stopwatch.GetElapsedTime(started) };
        }

        return await _remoteLegs
            .RunAsync(
                CommandName,
                leg,
                request.DryRun ? [DryRunOption] : [],
                onOutage: outage => ledger.Outage(leg.Name, outage),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Removes, or measures, the workers an earlier version of this tool kept beside each tree of the repository on the
    /// machine <paramref name="leg"/> runs on, or in its <see cref="HarnessLayout.FormerMutationsDirectoryName"/>, once a
    /// machine, by the first leg that runs there: here, beside and in the main checkout and every worktree git records,
    /// and beside each worktree gone since that workers were left beside; on a host, asked of it from its home, beside and
    /// in its copy of the main checkout and each worktree's copy beside it, and beside each removed since. No version kept
    /// one beside a leg's copy of a tree, so none is looked for there, and those kept in one go with its tree's; where the
    /// trees cannot all be listed, those of the trees that are known go, and the leg ends saying why - failed where git
    /// could not list them, file-failed where the disk could not say. Every place of every tree is listed before any worker
    /// goes, in one removal, so where one cannot be looked in - a tree's .legs, a slot - none goes, and the leg ends naming
    /// it, in what the code it was raised in comes to by the one map of the code copies were left with
    /// (<see cref="Verdicts.OfACopyLeft"/>): file-failed for a file it met. The line carries its verdict and its code
    /// together from the removal, by the one rule of a removal that leaves copies (<see cref="WorkersRemoval.EndBeside"/>),
    /// the trees that could not be listed weighed beside the workers left - so a worker left for a refusal (13) ends the
    /// clean in 13, never in the failed verdict's 20.
    /// </summary>
    private async Task<LegEntry> FormerWorkersAsync(
        HarnessContext context,
        PlacedLeg leg,
        CleanRequest request,
        ConcurrentDictionary<string, string> machines,
        CancellationToken cancellationToken)
    {
        var first = machines.GetOrAdd(leg.Named.ToString(), leg.Name);

        if (!string.Equals(first, leg.Name, StringComparison.Ordinal))
        {
            return leg.Entry(LegVerdict.Passed, $"the workers an earlier version kept on {Said(leg)} are {(request.DryRun ? "measured" : "cleaned")} with leg '{first}'");
        }

        var removal = WorkersRemoval.None;
        var unlisted = new List<ReachedVerdict>();
        KeptSpace holds;
        string looked;

        try
        {
            if (leg.Dispatched)
            {
                // Asked of the host from its home, where its copies are kept together: every copy of the repository there
                // may be gone - an agent's, removed by a version that removed only the workers kept in it - and the
                // workers beside them still there.
                var main = HostCopies.RepositoryPathOf(context, leg.Host.Host);

                looked = $"'{main}' or a copy beside it";
                removal = await _transports
                    .For(leg.Host)
                    .RemoveFormerWorkersBesideCopiesAsync(main, request.DryRun, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                // The leg's own tree first: known where the others cannot be listed. Then each tree gone since that workers
                // were left beside. Each where its workers are, once: one tree reached by two spellings - a link along the
                // way, a separator spelt otherwise - would have its workers measured twice. All in one removal, which lists
                // every place of every tree before any worker goes.
                var found = await _trees.HereAsync(context, request.Here, cancellationToken).ConfigureAwait(false);
                var known = found.Trees.Where(tree => !tree.LegCopy).Select(tree => tree.Root).Prepend(leg.TreeRoot).DistinctBy(WorkersOf, _platform.PathComparer()).ToList();
                IReadOnlyList<string> gone;

                if (found.Unlisted is { } why)
                {
                    unlisted.Add(ReachedVerdict.Of(LegVerdict.Failed, $"not every tree beside the main checkout could be listed, so no worker beside one unlisted was looked for: {why}"));
                }

                try
                {
                    gone = [.. FormerTreesGone(context)];
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) && Verdicts.ForFailure(ex) is { } reached)
                {
                    gone = [];
                    unlisted.Add(reached with { Detail = $"the worktrees deleted since could not be looked for, so none beside them was: {ex.Message.TrimEnd('.')}" });
                }

                // Every tree that fits the line, and the rest where git keeps them all: the main checkout and each worktree.
                looked = Names.Line([.. known.Select(tree => $"'{tree}'")], "what 'git worktree list' prints");
                removal = await _localTransport
                    .RemoveFormerWorkersAsync([.. known.Concat(gone).DistinctBy(WorkersOf, _platform.PathComparer())], request.DryRun, cancellationToken)
                    .ConfigureAwait(false);
            }

            holds = request.DryRun ? removal.There(listed: unlisted.Count == 0) : KeptSpace.Gone(removal.Bytes);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            // Raised before any worker went, here and on a host alike: the removal lists every place first, and a place
            // that cannot be looked in stops it there, so it has nothing removed to say - file-failed for a file it met
            // or a list git did not give, failed for a program it ran, as the code says by the one map of the code copies were left with.
            return leg.Entry(Verdicts.OfACopyLeft(ex.ExitCode), ex.Message.TrimEnd('.')) with { Space = WorkersAlone(leg.BuildDirectory) };
        }

        // None is said to be there only where none was left either - one a sweep holds, or one not removed, is there - but
        // somebody's, which is no worker, and the removal was not stopped, which leaves those it never reached unnamed; else
        // none went, or none would.
        var said = new List<string>
        {
            removal.Removed.Count == 0
                ? !removal.Interrupted && removal.Left.All(worker => worker.As == WorkerLeftAs.Somebodys)
                    ? $"no worker an earlier version kept beside or in {looked} is there"
                    : $"no worker an earlier version kept beside or in {looked} {(request.DryRun ? "would be" : "was")} removed"
                : $"{(request.DryRun ? string.Empty : "removed ")}{ReportText.Counted(removal.Removed.Count, "worker")} an earlier version kept "
                    + $"beside or in its trees, {DiskSpace.Size(removal.Bytes)}: {string.Join(", ", removal.Removed.Select(worker => $"'{worker.Path}'"))}",
        };

        // One held, or left for another reason, may not be counted either, which its reason does not say.
        said.AddRange(removal.Left.Select(worker => worker.Holds?.Unmeasured is { } uncounted && !worker.Why.Contains(uncounted.Why, StringComparison.Ordinal)
            ? $"{worker.Told().TrimEnd('.')}, and {WorkerLeft.Uncounted(worker.Path, uncounted).Why}"
            : worker.Told()));

        if (removal.Interrupted)
        {
            said.Add(LocalSyncTransport.StoppedPartWay);
        }

        said.AddRange(unlisted.Select(left => left.Detail));

        // A place the walk could not see past ended the removal once a worker had gone: the line says which went, and the
        // place then refuses the run, as for any part of a leg's clean.
        if (removal.Untold is { } place)
        {
            var ended = leg.Entry(LegVerdict.Stopped, ReportText.Apart([.. said, RestNotCleaned])) with
            {
                Space = WorkersAlone(leg.BuildDirectory).With(holds, copies: null),
            };

            // Met on a host, it is said as that host's: the path alone reads as one of this machine's.
            return ended.WithRefusalMet(leg.Dispatched ? KnownCauses.InOtherWords(place.Raised(), why => $"{leg.Host.Host}: {why}") : place.Raised());
        }

        // The verdict and the code together from the removal, the trees that could not be listed weighed beside the workers
        // left by the one rule of a removal that leaves copies: a former worker left for a refusal is 13, never 20.
        var end = removal.EndBeside([.. unlisted.Select(left => (left.Verdict, Verdicts.ExitCodeFor(left.Verdict)))]);

        return leg.Entry(end.Verdict, ReportText.Apart(said)) with
        {
            ExitCode = end.ExitCode,
            Space = WorkersAlone(leg.BuildDirectory).With(holds, copies: null),
        };
    }

    /// <summary>
    /// Removes, or measures, the copies this machine's record holds of trees gone from this machine, driven by the record
    /// and never by the legs: every host it names such a copy on - one no declared leg runs on any more among them - or,
    /// with <c>--legs</c>, those of them a selected leg can run on. Each host has a line of its own, named as the record
    /// spells it, and its copies are dealt with as deleting their worktree would deal with them
    /// (<see cref="IHostCopyRemover.RemoveGoneAsync"/>), told by the tree the record names, never by the name a copy is kept
    /// under; a host that cannot be reached keeps its copies recorded for a later clean, and the next host is asked all
    /// the same. Every line, and the line the clean ends on, names the record.
    /// </summary>
    private async Task<LegRunResult> GoneCopiesAsync(HarnessContext context, CleanRequest request, CancellationToken cancellationToken)
    {
        var factor = context.Config.Defaults.DurationWarningFactor;
        var record = HostCopyRecord.PathOf(context.Layout);
        IReadOnlyList<string> hosts;

        try
        {
            // Resolved first, so a leg nobody declared is refused before the record is read.
            var selection = request.LegNames is null ? null : LegSelection.Resolve(context.Config, request.LegNames);

            hosts = _hostCopies.HostsHoldingGone(context);

            if (selection is not null)
            {
                var reached = selection.Legs
                    .SelectMany(leg => LegPlacement.Candidates(context.Config, leg.Leg))
                    .Select(host => host.ToString())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                hosts = [.. hosts.Where(reached.Contains)];
            }
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return Stopped(ex.ExitCode, $"{ex.Message.TrimEnd('.')}; no host was asked, and '{record}' is as it was", [], factor, []);
        }

        if (hosts.Count == 0)
        {
            var none = $"'{record}' records no copy of a worktree gone from this machine"
                + (request.LegNames is null ? string.Empty : " on a host the selected legs run on");

            return Stopped(HarnessExit.Success, none, [], factor, [none]);
        }

        var ledger = new LegLedger(_output, CommandName);
        var unfinished = new List<string>();
        var cancelled = false;

        foreach (var host in hosts)
        {
            if (cancelled || cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                unfinished.Add(host);
                continue;
            }

            var started = Stopwatch.GetTimestamp();
            var (verdict, code, detail, interrupted) = await GoneCopiesOnAsync(context, host, record, request.DryRun, cancellationToken).ConfigureAwait(false);

            // The line carries the code its host's removal ends in, which the clean's end ranks with every other host's
            // (LedgerReport.ExitCodeGiven), never one read back from the verdict: a copy left failed for a refusal is 13.
            cancelled = interrupted;
            ledger.Record(new LegEntry { Leg = host, Verdict = verdict, ExitCode = code, Detail = detail, Duration = Stopwatch.GetElapsedTime(started) });
        }

        var built = ledger.Build(factor);
        var done = request.DryRun ? "measured" : "dealt with";

        return new LegRunResult(
            CommandName,
            Run: null,
            RunDirectory: null,
            built,
            built.ExitCodeGiven(cancelled, unfinished),
            $"{done} the copies worktrees gone from this machine left on {ReportText.Counted(hosts.Count - unfinished.Count, "host")}, as '{record}' records them"
                + (cancelled ? $"; interrupted, {ReportText.Counted(unfinished.Count, "host")} not asked, their copies still recorded" : string.Empty),
            cancelled,
            unfinished,
            built.Render())
        {
            Cause = built.CauseGiven(cancelled, unfinished),
        };
    }

    /// <summary>
    /// What dealing with the copies of gone trees recorded on <paramref name="host"/> did, as its line says it: the verdict,
    /// the code the removal ends in (<see cref="HostCopyRemoval.ExitCode"/>, or the code of what refused it whole), the
    /// detail naming the record, and whether an interruption stopped it.
    /// </summary>
    private async Task<(LegVerdict Verdict, int ExitCode, string Detail, bool Interrupted)> GoneCopiesOnAsync(
        HarnessContext context,
        string host,
        string record,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        HostCopyRemoval removal;

        try
        {
            removal = await _hostCopies.RemoveGoneAsync(context, host, dryRun, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // What refused the whole removal carries only its code, weighed by the one map of the code copies were left
            // with (Verdicts.OfACopyLeft): a stop - 130, or the stopped verdict's 21 - stopped, never poisoned; a record
            // that does not read failed, which waiting never ends.
            return (Verdicts.OfACopyLeft(ex.ExitCode), ex.ExitCode, $"{ex.Message.TrimEnd('.')}, so no copy on it was {(dryRun ? "measured" : "removed")}, and '{record}' still records them", false);
        }

        var said = $"{(dryRun ? "measured" : "dealt with")} {ReportText.Counted(removal.Lines.Count, "copy")} worktrees gone from this machine left there, "
            + $"as '{record}' records them: {ReportText.Apart(removal.Lines)}";

        if (removal.Interrupted)
        {
            said += "; stopped before every copy was asked about, and those not asked about stay recorded";
        }

        if (removal.ClaimLeft is { } claim)
        {
            said += $"; {claim.Message.TrimEnd('.')}";
        }

        // The host's line is what became of its copies by the one rule of a removal that leaves copies (HostCopyRemoval.Verdict).
        return (removal.Verdict, removal.ExitCode, said, removal.Interrupted);
    }

    /// <summary>
    /// Where the workers an earlier version kept beside <paramref name="tree"/> are, with the links to the directory they
    /// are in followed: the one place two spellings of the tree name alike. The tree itself is not followed, since what
    /// was kept beside a link is beside the link. Spelt as given where those links lead round to themselves; but where
    /// they lead past a place the walk could not see past - a link that could not be read or followed among them
    /// (<see cref="UntoldPathException"/>) - raised before any worker goes, and the clean refused
    /// naming the place: no worker is removed by a spelling that may lead anywhere.
    /// </summary>
    private string WorkersOf(string tree)
    {
        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree));

        try
        {
            return Path.GetDirectoryName(whole) is { Length: > 0 } parent ? Path.Combine(_fileSystem.ResolveLinks(parent), Path.GetFileName(whole)) : whole;
        }
        catch (IOException)
        {
            return whole;
        }
    }

    /// <summary>
    /// The worktrees of the repository on this machine that are gone, beside which an earlier version kept workers that
    /// are still there: in the worktrees root or a directory of it, which hold the repository's worktrees alone.
    /// </summary>
    /// <exception cref="IOException">The worktrees root, or a directory of it, could not be looked in.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, for want of leave.</exception>
    private IEnumerable<string> FormerTreesGone(HarnessContext context)
    {
        var root = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);

        return _fileSystem.IsDirectoryOrUnlooked(root)
            ? [.. new[] { root }.Concat(_fileSystem.EnumerateDirectories(root)).SelectMany(directory => _localTransport.FormerWorkerTrees(directory, _ => true))]
            : [];
    }

    /// <summary>The machine a leg runs on, as a line says it.</summary>
    private static string Said(PlacedLeg leg) => leg.Named.Kind == HostKind.Local ? "this machine" : leg.Named.ToString();

    /// <summary>
    /// The space of a leg whose build directory was not measured - a link, locked, or not removable - which says its
    /// mutation workers alone: nothing of the directory at <paramref name="directory"/>, and no room.
    /// </summary>
    private static BuildSpace WorkersAlone(string directory) => new(directory, 0, Removed: false, Disk: null);

    /// <summary>What the line of a leg says last whose clean a refusal of the run, or this command's own stop, ended once something of it had gone.</summary>
    private const string RestNotCleaned = "the rest of the leg's clean was not done, as what ended the command stopped it there";

    /// <summary>Removes, or measures, the build directory of a leg that runs on this machine.</summary>
    private LegEntry CleanHere(HarnessLayout layout, PlacedLeg leg, LockRequest building, bool dryRun)
    {
        var directory = leg.BuildDirectory;

        // What the removal did, whole or part way: everything said of what went is read from it, and the disk asked nothing.
        BuildDirectoryRemoved? removal = null;

        try
        {
            // Where it points is somebody's decision - a variant built on another disk - and removing the link
            // alone would free nothing and have the next build fill this disk instead.
            if (_fileSystem.IsLink(directory))
            {
                return leg.Entry(LegVerdict.Failed, $"'{directory}' is a link, so nothing was removed: what it holds is wherever it points, and yours to remove");
            }

            if (dryRun)
            {
                var holds = _fileSystem.DirectorySize(directory);
                var asides = _removal.LeftAside(directory);
                var left = asides.Sum(_fileSystem.DirectorySize);
                var room = DiskSpace.Measure(_fileSystem, directory);

                var said = _fileSystem.IsDirectoryOrUnlooked(directory) ? $"{DiskSpace.Size(holds)} in '{directory}'" : $"nothing at '{directory}'";

                if (left > 0)
                {
                    said += $", and {DiskSpace.Size(left)} {(asides.Count == 1 ? "a removal" : "removals")} that did not finish left at "
                        + string.Join(", ", asides.Select(found => $"'{found}'"));
                }

                said += $"; {Said(room)}";

                var space = new BuildSpace(directory, holds + left, Removed: false, room.Space);

                // Asked, and nothing moved: a dry run ends as the clean would, so a leg a run is building is
                // refused-locked here too, with what the directory holds still said and still in its space.
                return _runLock.HeldBy(layout, building) is { } buildingHeld
                    ? leg.Entry(LegVerdict.RefusedLocked, $"{buildingHeld} {said}") with { Space = space }
                    : leg.Entry(LegVerdict.Passed, said) with { Space = space };
            }

            removal = _removal.Remove(layout, layout.RepositoryRoot, directory, building);
            removal.Met?.Throw();

            if (removal.HeldBy is { } holder)
            {
                return leg.Entry(
                    LegVerdict.RefusedLocked,
                    removal.Bytes > 0 ? $"{holder} What earlier removals of it had left aside was removed: {DiskSpace.Size(removal.Bytes)}." : holder) with
                {
                    Space = SpaceOf(removal),
                };
            }

            var after = DiskSpace.Measure(_fileSystem, directory);

            return leg.Entry(LegVerdict.Passed, $"{Done(removal)}; {Said(after)}") with
            {
                Space = new BuildSpace(directory, removal.Bytes, Removed: removal.DirectoryGone, after.Space),
            };
        }
        catch (Exception ex) when (removal is { Changed: true } && KnownCauses.RefusalBegun(ex) is not null)
        {
            // A refusal of the run - a place that could not be told among them - met once something of the directory, or of
            // what an earlier removal had left aside, had gone or been moved aside to go: said on the leg's line, recorded
            // before the refusal ends the run (LegEntry.EndsTheRun). Met before anything of it went, it is raised as it came.
            var ended = leg.Entry(LegVerdict.Stopped, ReportText.Apart([.. Went(removal), RestNotCleaned])) with
            {
                Space = SpaceOf(removal) ?? WorkersAlone(directory),
            };

            return ended.WithRefusalMet(ex);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && Verdicts.ForFailure(ex) is { } reached)
        {
            // The directory, or the room where it is, could not be measured or removed: the leg ends in what that failure
            // comes to (Verdicts.ForFailure) - file-failed, never failed, which is a wrapped command's - saying so, with
            // what went before it and where what is left lies. An untold place never comes here: FileFailure lets it
            // through, raised naming the place.
            return leg.Entry(
                reached.Verdict,
                ReportText.Apart([$"'{directory}' could not be {(dryRun ? "measured" : "removed")}: {ex.Message.TrimEnd('.')}", .. PartWay(removal)])) with
            {
                Space = SpaceOf(removal),
            };
        }

        string Done(BuildDirectoryRemoved gone)
            => gone.DirectoryGone
                ? $"removed {DiskSpace.Size(gone.Bytes)} from '{directory}'"
                : ReportText.Apart([$"nothing to remove at '{directory}'", .. PartWay(gone)]);

        IEnumerable<string> PartWay(BuildDirectoryRemoved? gone) => gone?.PartWay(directory, "the next clean of this leg") ?? [];

        // What went, whatever ended the leg's clean: all of it, where the removal met no end itself.
        IEnumerable<string> Went(BuildDirectoryRemoved gone)
            => gone switch
            {
                { Met: null, HeldBy: null } => [Done(gone)],
                { Moved: true } => [$"'{directory}' could not be removed whole", .. PartWay(gone)],
                _ => PartWay(gone),
            };

        // What it freed, where it freed anything: the directory is said removed only where it went itself, never for what an
        // earlier removal had left aside, which goes from beside a directory a run is building in too.
        BuildSpace? SpaceOf(BuildDirectoryRemoved? gone) => gone is { Removed: true } ? new(directory, gone.Bytes, Removed: gone.DirectoryGone, Disk: null) : null;
    }

    /// <summary>
    /// What a clean did with one kind of the copies a leg's tree keeps where there were any - its mutation workers, or the
    /// copies its legs work in: ended (<see cref="KeptEnded"/>), or met a refusal of the run part way
    /// (<see cref="KeptRefused"/>), never both, and what went either way.
    /// </summary>
    /// <param name="Detail">What was done, and what was left and why, as the leg's line says it.</param>
    /// <param name="Holds">What was removed of them - none where every one there was kept - or, in a dry run, what is there.</param>
    private abstract record KeptCleaned(string Detail, KeptSpace Holds)
    {
        /// <summary>Whether anything of them went, or was moved aside to go: what a line of the leg must say whatever ends its clean.</summary>
        public bool Changed { get; init; }
    }

    /// <summary>One kind of the copies dealt with to its end.</summary>
    /// <param name="End">
    /// What it ends in, its verdict and the code that was reached in one value, by the one rule of a removal that leaves
    /// copies (<see cref="Ended"/>): passed, with no code, where every copy the clean removes went - a directory under a
    /// copy's name that no sync made is somebody's, and keeps nothing; for a copy whether a run holds cannot be told, the
    /// code of what kept it from being told, 13 where what was asked does not read. The code may be the verdict's own, which
    /// the leg's line does not carry (<see cref="Verdicts.CodeCarried"/>).
    /// </param>
    /// <param name="Detail">What was done, and what was left and why, as the leg's line says it.</param>
    /// <param name="Holds">What was removed of them, or, in a dry run, what is there.</param>
    private sealed record KeptEnded(RemovalEnd End, string Detail, KeptSpace Holds) : KeptCleaned(Detail, Holds);

    /// <summary>One kind of the copies whose removal a refusal of the run ended part way.</summary>
    /// <param name="Refusal">
    /// The refusal - a place that could not be told among them - as it was met, kept so that what had gone by then is said
    /// (<see cref="KeptCleaned.Changed"/>) before it ends the run.
    /// </param>
    /// <param name="Detail">What had been done by then, as the leg's line says it.</param>
    /// <param name="Bytes">What had been removed of them by then.</param>
    private sealed record KeptRefused(ExceptionDispatchInfo Refusal, string Detail, long Bytes) : KeptCleaned(Detail, KeptSpace.Gone(Bytes));

    /// <summary>
    /// One kind of the copies where they could not be listed: none were removed, and what is there, which is what a dry run
    /// gives, is not known - nor how many of them there are.
    /// </summary>
    private static KeptEnded Unlisted(KeptNames names, ReachedVerdict reached, Exception met, bool dryRun)
        => new(Ended([], reached.Verdict, held: false), $"{names.Whose} could not be listed: {met.Message.TrimEnd('.')}", dryRun ? KeptSpace.Unlisted : KeptSpace.Gone(0));

    /// <summary>What an earlier removal left aside, as a dry run weighs it, once: what it holds, or that it would be left, and why.</summary>
    /// <param name="Bytes">What it holds, where that was counted.</param>
    /// <param name="Left">Why it was not.</param>
    private sealed record AsideWeighed(long? Bytes, WorkerLeft? Left);

    /// <summary>Weighs <paramref name="aside"/>, by itself: one that cannot be is its own problem, and the rest are weighed still.</summary>
    private AsideWeighed Weighed(string aside)
    {
        try
        {
            return new(_fileSystem.DirectorySize(aside), Left: null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new(Bytes: null, WorkerLeft.Aside(aside, measuring: true, ex));
        }
    }

    /// <summary>How a clean's line says <paramref name="left"/>, what an earlier removal left aside and this one could not weigh or take.</summary>
    private static string AsideLeft(WorkerLeft left) => left.Told().TrimEnd('.');

    /// <summary>
    /// What a dry run says one kind of the copies came to, ended as the clean would end: what they hold with what an earlier
    /// removal left aside, or how many of the two could not be counted, each of those named with why.
    /// </summary>
    /// <param name="held">Each a run or a sweep holds, as the line says it.</param>
    /// <param name="untold">Each the clean would leave for its own problem, and how the line says it.</param>
    /// <param name="found">Every one found, whoever made it.</param>
    /// <param name="asides">What an earlier removal of them left aside.</param>
    /// <param name="sizes">How the line says what those hold that are there, given what is counted of what was left aside.</param>
    private KeptEnded Measured(
        IReadOnlyList<string> held,
        IReadOnlyList<(WorkerLeft Left, string Said)> untold,
        IReadOnlyList<HostCopyFound> found,
        IReadOnlyList<string> asides,
        Func<IReadOnlyList<long>, string> sizes)
    {
        var weighed = asides.Select(Weighed).ToList();
        var failed = weighed.Select(aside => aside.Left).OfType<WorkerLeft>().ToList();

        return new KeptEnded(
            Ended([.. untold.Select(one => one.Left), .. failed], failure: null, held.Count > 0),
            ReportText.Apart(
                held
                    .Concat(untold.Select(one => one.Said))
                    .Concat(failed.Select(AsideLeft))
                    .Append(sizes([.. weighed.Select(aside => aside.Bytes).OfType<long>()]))
                    .Where(part => part.Length > 0)),
            KeptSpace.There([.. found.Select(copy => copy.Bytes), .. weighed.Select(aside => aside.Bytes)]));
    }

    /// <summary>How a dry run's line says what the copies it names in <paramref name="each"/> hold, and <paramref name="asides"/>, what was counted of what was left aside.</summary>
    /// <param name="one">One of the copies, as they are counted.</param>
    /// <param name="each">What each copy there holds, as the line says it.</param>
    /// <param name="asides">What each left aside that could be counted holds.</param>
    /// <returns>The words; none where no copy is there and nothing left aside was counted, which its own words say.</returns>
    private static string Sizes(string one, IReadOnlyList<string> each, IReadOnlyList<long> asides)
    {
        IReadOnlyList<string> said = asides.Count == 0 ? each : [.. each, $"{DiskSpace.Size(asides.Sum())} a removal that did not finish left aside"];

        return each.Count > 0 ? $"{ReportText.Counted(each.Count, one)}: {string.Join(", ", said)}"
            : said.Count > 0 ? $"no {one}, and {said[0]}"
            : string.Empty;
    }

    /// <summary>How a leg's line names one kind of the copies its tree keeps.</summary>
    /// <param name="Whose">All of them, as a removal that could not finish names them.</param>
    /// <param name="One">One of them, as they are counted.</param>
    /// <param name="Earlier">Those an earlier removal of them left aside.</param>
    private sealed record KeptNames(string Whose, string One, string Earlier)
    {
        /// <summary>The leg's mutation workers.</summary>
        public static KeptNames Workers { get; } = new("its mutation workers", "mutation worker", "its mutation workers");

        /// <summary>The copies of its tree its legs work in.</summary>
        public static KeptNames Copies { get; } = new("the copies of its tree its legs work in", "leg copy", "the copies of its tree");
    }

    /// <summary>What the removal of one kind of the copies has come to, as it goes.</summary>
    private sealed class KeptGoing
    {
        /// <summary>Each copy moved aside, its path and how the line says it, to be removed there once no lock is held.</summary>
        public List<(string Path, string Shown)> Moved { get; } = [];

        /// <summary>Each copy a run or a sweep holds, left, as the line says it.</summary>
        public List<string> Held { get; } = [];

        /// <summary>Each copy left for its own problem - whether a run holds it cannot be told, or it could not be counted - or moved aside and left there, and how the line says it.</summary>
        public List<(WorkerLeft Left, string Said)> Untold { get; } = [];
    }

    /// <summary>
    /// Removes one kind of the copies a leg's tree keeps, and says what it did whichever way it ended: what an earlier
    /// removal left aside first, then each copy <paramref name="move"/> moves aside, under whatever lock holds it. The one
    /// end of a removal of copies a clean makes: what is aside and cannot be removed is left, named with why, the others
    /// still removed; any other file failure ends that kind in what it comes to, the rest of the leg still cleaned; and a
    /// refusal of the run is answered beside what had gone.
    /// </summary>
    /// <param name="root">The tree they are kept in, which nothing of the removal is followed out of.</param>
    /// <param name="names">How the line names them.</param>
    /// <param name="asides">What an earlier removal of them left aside.</param>
    /// <param name="somebodys">Each directory under one's name that no sync made, left, as the line says it.</param>
    /// <param name="move">Moves each copy nothing holds aside, and says each it leaves.</param>
    private KeptCleaned RemoveKept(string root, KeptNames names, IReadOnlyList<string> asides, IReadOnlyList<string> somebodys, Action<KeptGoing> move)
    {
        var going = new KeptGoing();
        var removed = 0L;
        var asidesGone = 0;
        var gone = new List<string>();
        var asidesLeft = 0;
        ReachedVerdict? failure = null;
        ExceptionDispatchInfo? refused = null;

        // Whether what is aside went, each by itself.
        bool Took(string aside)
        {
            try
            {
                removed += Remove(root, aside);
                return true;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                var kept = WorkerLeft.Aside(aside, measuring: false, ex);

                going.Untold.Add((kept, AsideLeft(kept)));
                asidesLeft++;
                return false;
            }
        }

        try
        {
            // Removed first, and outside any lock: nothing works in a copy an earlier removal moved aside.
            foreach (var aside in asides)
            {
                asidesGone += Took(aside) ? 1 : 0;
            }

            move(going);

            foreach (var (path, shown) in going.Moved)
            {
                if (Took(RemovalAside.Of(path)))
                {
                    gone.Add(shown);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && Verdicts.ForFailure(ex) is { } reached)
        {
            failure = reached with { Detail = ex.Message.TrimEnd('.') };
        }
        catch (Exception ex) when (KnownCauses.RefusalBegun(ex) is not null)
        {
            refused = ExceptionDispatchInfo.Capture(ex);
        }

        // Said whichever way the removal ended: a failure naming none of what went, or a refusal of the run, would leave
        // nobody knowing what the clean freed, nor which copies a run or a sweep kept.
        var said = new List<string>();

        if (failure is not null)
        {
            said.Add($"{names.Whose} could not all be removed: {failure.Detail}");
        }

        if (gone.Count > 0)
        {
            said.Add(
                $"removed {ReportText.Counted(gone.Count, names.One)}, {DiskSpace.Size(removed)}"
                + (asidesGone > 0 ? " with what an earlier removal of them left aside" : string.Empty)
                + $": {string.Join(", ", gone)}");
        }
        else if (asidesGone > 0)
        {
            said.Add($"removed what an earlier removal of {names.Earlier} left aside: {DiskSpace.Size(removed)}");
        }

        if (failure is not null || refused is not null || asidesLeft > 0)
        {
            said.Add("what is left of any moved aside is removed by the next clean of this leg");
        }

        var detail = ReportText.Apart([.. said, .. going.Held, .. going.Untold.Select(one => one.Said), .. somebodys]);
        KeptCleaned kept = refused is null
            ? new KeptEnded(Ended(going.Untold.Select(one => one.Left), failure?.Verdict, going.Held.Count > 0), detail, KeptSpace.Gone(removed))
            : new KeptRefused(refused, detail, removed);

        return kept with { Changed = asidesGone > 0 || going.Moved.Count > 0 };
    }

    /// <summary>
    /// What one part of a leg's clean - its workers or its copies - ends in, by the one rule of a removal that leaves copies
    /// (<see cref="Verdicts.OfARemoval"/>): each copy left for its own problem by its verdict and code
    /// (<see cref="WorkerLeft.Ranked"/>), what failed the removal of the rest, and the copies a run holds, each by its
    /// verdict's own code.
    /// </summary>
    /// <param name="untold">Each copy left for its own problem, what is aside among them.</param>
    /// <param name="failure">What failed the removal of the rest, where something did.</param>
    /// <param name="held">Whether a run holds any of them.</param>
    private static RemovalEnd Ended(IEnumerable<WorkerLeft> untold, LegVerdict? failure, bool held)
        => Verdicts.OfARemoval(
            [
                .. untold.Select(left => left.Ranked()),
                .. new[] { failure ?? LegVerdict.Passed, held ? LegVerdict.RefusedLocked : LegVerdict.Passed }.Select(verdict => (verdict, Verdicts.ExitCodeFor(verdict))),
            ],
            interrupted: false);

    /// <summary>
    /// A part of a leg's clean, by its verdict and the code it was reached in, as the leg's line ranks it with the others:
    /// none where there was nothing of it to clean, nor where every copy of it went, which ends the leg in nothing.
    /// </summary>
    private static IEnumerable<(LegVerdict Verdict, int ExitCode)> Ranked(KeptCleaned? part)
        => part is KeptEnded { End: { ExitCode: { } code } end } ? [(end.Verdict, code)] : [];

    /// <summary>
    /// Removes, or measures, the mutation workers a leg on this machine keeps in its tree - its own variant's, its
    /// self-test's, and those of any variant no leg of its host and tree builds any more - each variant's under the lock
    /// a sweep of it takes: what was done, or <see langword="null"/> where there is none of them.
    /// </summary>
    private async Task<KeptCleaned?> CleanWorkersAsync(HarnessContext context, PlacedLeg leg, bool dryRun, CancellationToken cancellationToken)
    {
        var own = leg.Variant.CopyKey;
        var others = OtherLegsKeys(context.Config, leg);

        // Its own, and those nothing else would ever remove: another leg's are left for that leg's clean.
        bool Cleaned(string family) => WorkerFamily.Named(leg.HostTreeRoot, family) is { } named && !others.Contains(named.Key);

        IReadOnlyList<WorkerCopy> workers;
        IReadOnlyList<string> asides;

        try
        {
            asides = _localTransport.AsidesInSlot(leg.HostTreeRoot, HarnessLayout.MutationsDirectoryName, name => MutationWorkers.Named(name) is { } worker && Cleaned(worker.Family));
            workers = await _workers.ListInTreeAsync(leg.HostTreeRoot, Cleaned, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && Verdicts.ForFailure(ex) is { } reached)
        {
            return Unlisted(KeptNames.Workers, reached, ex, dryRun);
        }

        if (workers.Count == 0 && asides.Count == 0)
        {
            return null;
        }

        // Which variant each key no leg here builds is, as the builds of its workers recorded it, read before anything of
        // them goes: a key alone names nothing a reader knows.
        var variants = VariantsOf(workers.Where(worker => !string.Equals(worker.Family.Key, own, StringComparison.Ordinal)));

        string NoLegs(string key) => variants.GetValueOrDefault(key) is { } variant ? $"of {variant}, which no leg here builds" : "of a variant no leg here builds";
        string Shown(WorkerCopy worker) => variants.GetValueOrDefault(worker.Family.Key) is { } variant ? $"'{worker.Path}' ({variant})" : $"'{worker.Path}'";

        // A directory under a worker's name that no sync made is somebody's: said, and never removed.
        var made = workers.Where(worker => worker.Made).ToList();
        var left = workers
            .Where(worker => !worker.Made)
            .Select(worker => $"'{worker.Path}' is named as worker {worker.Number}, and was left: {WorktreeReports.Origin(worker.Found)}")
            .ToList();

        if (dryRun)
        {
            // Asked, and nothing moved: each variant a sweep of it holds the lock of, and each worker of any other a live
            // sweep claims, is said as the clean would say it, and makes the leg refused-locked; each worker whether a
            // sweep holds cannot be told is said as the clean would leave it, in the code of what kept it from being told -
            // with each size still measured, so what a clean would leave is still told.
            var held = new List<string>();
            var told = new List<(WorkerLeft Left, string Said)>();

            foreach (var swept in made.GroupBy(worker => worker.Family.Key, StringComparer.Ordinal))
            {
                var family = WorkerFamily.Of(leg.HostTreeRoot, swept.Key);
                var holder = _runLock.HeldBy(context.Layout, MutationWorkers.SweepLock(leg.Host.Host, family, RunId.New(), CommandName));

                if (holder is not null)
                {
                    held.Add(string.Equals(swept.Key, own, StringComparison.Ordinal)
                        ? $"its mutation workers were left, as a sweep of the leg holds them: {holder}"
                        : $"the mutation workers keyed '{swept.Key}', {NoLegs(swept.Key)}, were left, as a sweep holds them: {holder}");

                    // The clean asks a worker's claim only while nothing holds its variant's lock: asked here all the
                    // same, a claim that does not read would end the dry run in a code the clean never ends in.
                    continue;
                }

                foreach (var worker in swept)
                {
                    if (_workers.Keeping(worker) is { } keeping)
                    {
                        if (keeping.As == WorkerLeftAs.Held)
                        {
                            held.Add(Claimed(worker, keeping));
                        }
                        else
                        {
                            told.Add((keeping, LeftUntold(worker, keeping)));
                        }
                    }
                }
            }

            return Measured(held, told, [.. workers.Select(worker => worker.Found)], asides, left => MeasuredWorkers(workers, left, Shown));
        }

        return RemoveKept(context.Layout.RepositoryRoot, KeptNames.Workers, asides, left, going =>
        {
            foreach (var worker in made)
            {
                _workers.ReleaseAbandoned(worker.Path);
            }

            // Each variant's workers, its self-test's with them, under the lock a sweep of that variant takes.
            foreach (var swept in made.GroupBy(worker => worker.Family.Key, StringComparer.Ordinal))
            {
                var family = WorkerFamily.Of(leg.HostTreeRoot, swept.Key);
                var holder = _runLock.HeldBy(context.Layout, MutationWorkers.SweepLock(leg.Host.Host, family, RunId.New(), CommandName), () =>
                {
                    foreach (var worker in swept)
                    {
                        if (_workers.Keeping(worker) is { } keeping)
                        {
                            // A sweep's, or its own problem: left, and the rest still removed.
                            if (keeping.As == WorkerLeftAs.Held)
                            {
                                going.Held.Add(Claimed(worker, keeping));
                            }
                            else
                            {
                                going.Untold.Add((keeping, LeftUntold(worker, keeping)));
                            }
                        }
                        else if (_fileSystem.StandsAtNameOrUnlooked(worker.Path))
                        {
                            // Still there: another leg of this command, cleaning the same tree, may have taken one no leg builds.
                            UnfollowedFiles.Move(_fileSystem, context.Layout.RepositoryRoot, worker.Path, RemovalAside.Of(worker.Path), replace: false);
                            going.Moved.Add((worker.Path, Shown(worker)));
                        }
                    }
                });

                if (holder is not null)
                {
                    going.Held.Add(string.Equals(swept.Key, own, StringComparison.Ordinal)
                        ? $"its mutation workers were left, as a sweep of the leg holds them: {holder}"
                        : $"the mutation workers keyed '{swept.Key}', {NoLegs(swept.Key)}, were left, as a sweep holds them: {holder}");
                }
            }
        });
    }

    /// <summary>How a clean's line says <paramref name="worker"/>, left because a sweep still running claims it, in a dry run and a removal alike.</summary>
    private static string Claimed(WorkerCopy worker, WorkerLeft left) => $"worker {worker.Number}, '{worker.Path}', is claimed by a sweep still running: {left.Why}";

    /// <summary>
    /// How a clean's line says <paramref name="worker"/>, left because whether a sweep holds it cannot be told
    /// (<see cref="WorkerLeft.Untold"/>) or its files could not be counted (<see cref="WorkerLeft.Uncounted"/>): its number,
    /// then what kept it from being told or counted, naming it, in a dry run and a removal alike.
    /// </summary>
    private static string LeftUntold(WorkerCopy worker, WorkerLeft left) => $"worker {worker.Number} was left: {left.Told().TrimEnd('.')}";

    /// <summary>
    /// Removes, or measures, the copies of its tree the legs of <paramref name="leg"/>'s host and tree work in - its own
    /// variant's, and those of any variant no leg builds any more - whatever the configuration says now: a copy made under
    /// a setting since changed is still the leg's. Each goes under the lock a run takes on it, so one a run is building in,
    /// or replacing, is kept and said; one whether a run holds cannot be told - its own lock, or the record beside that, does
    /// not read - is left alone in the code of what kept it from being told (<see cref="WorkerLeft.Untold"/>), as is one whose
    /// files could not be counted, in the code of what kept that (<see cref="WorkerLeft.Uncounted"/>), the copies before it said and the rest still cleaned, as every removal of copies kept in a tree leaves one. The repository's
    /// own lock file that cannot be read is every run's, and ends the clean (<see cref="LegCopies.Asked"/>).
    /// </summary>
    private async Task<KeptCleaned?> CleanCopiesAsync(HarnessContext context, PlacedLeg leg, bool dryRun, CancellationToken cancellationToken)
    {
        var others = OtherLegsKeys(context.Config, leg);

        // Its own, and those nothing else would ever remove: another leg's are that leg's to clean.
        bool Cleaned(string name) => LegCopies.IsKey(name) && !others.Contains(name);

        IReadOnlyList<HostCopyFound> copies;
        IReadOnlyList<string> asides;

        try
        {
            asides = _localTransport.AsidesInSlot(leg.HostTreeRoot, HarnessLayout.LegsDirectoryName, Cleaned);
            copies = await _localTransport.ListInSlotAsync(leg.HostTreeRoot, HarnessLayout.LegsDirectoryName, Cleaned, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && Verdicts.ForFailure(ex) is { } reached)
        {
            return Unlisted(KeptNames.Copies, reached, ex, dryRun);
        }

        if (copies.Count == 0 && asides.Count == 0)
        {
            return null;
        }

        // A directory under a copy's name that no sync made is somebody's: said, and never removed.
        var made = copies.Where(copy => copy.Origin == CopyOrigin.Made).ToList();
        var left = copies
            .Where(copy => copy.Origin != CopyOrigin.Made)
            .Select(copy => $"'{copy.Path}' is named as a copy its legs work in, and was left: {WorktreeReports.Origin(copy)}")
            .ToList();

        if (dryRun)
        {
            // Asked, and nothing moved: each copy a run holds is said as the clean would say it; each whether a run
            // holds cannot be told as the clean would leave it.
            var held = new List<string>();
            var told = new List<(WorkerLeft Left, string Said)>();

            foreach (var keeping in LegCopies.Asked(_runLock, context.Layout, made, CommandName).OfType<WorkerLeft>())
            {
                if (keeping.As == WorkerLeftAs.Held)
                {
                    held.Add(CopyHeld(keeping));
                }
                else
                {
                    told.Add((keeping, CopyLeftUntold(keeping)));
                }
            }

            return Measured(held, told, copies, asides, left => MeasuredCopies(made, left, copies.Where(copy => copy.Origin != CopyOrigin.Made)));
        }

        return RemoveKept(context.Layout.RepositoryRoot, KeptNames.Copies, asides, left, going =>
        {
            // Each copy under the lock a run takes on it, all asked in one question and moved in its one window: one a run holds is
            // kept, saying who; one whether a run holds cannot be told, or whose files could not be counted, is left in the code of
            // what kept it from being, and the rest still go.
            LegCopies.Asked(_runLock, context.Layout, made, CommandName, (at, keeping) =>
            {
                var copy = made[at];

                if (keeping is { As: WorkerLeftAs.Held })
                {
                    going.Held.Add(CopyHeld(keeping));
                }
                else if (keeping is not null)
                {
                    going.Untold.Add((keeping, CopyLeftUntold(keeping)));
                }
                else if (_fileSystem.StandsAtNameOrUnlooked(copy.Path))
                {
                    // Still there: another leg of this command, cleaning the same tree, may have taken one no leg builds.
                    UnfollowedFiles.Move(_fileSystem, context.Layout.RepositoryRoot, copy.Path, RemovalAside.Of(copy.Path), replace: false);
                    going.Moved.Add((copy.Path, $"'{copy.Path}'"));
                }
            });
        });
    }

    /// <summary>How a clean's line says a leg copy left because a run still running holds it, in a dry run and a removal alike.</summary>
    private static string CopyHeld(WorkerLeft left) => $"its copy '{left.Path}' was left, as a run holds it: {left.Why}";

    /// <summary>
    /// How a clean's line says a leg copy left because whether a run holds it cannot be told (<see cref="WorkerLeft.Untold"/>)
    /// or its files could not be counted (<see cref="WorkerLeft.Uncounted"/>): what kept it from being told or counted, naming
    /// it, in a dry run and a removal alike.
    /// </summary>
    private static string CopyLeftUntold(WorkerLeft left) => $"its copy was left: {left.Told().TrimEnd('.')}";

    /// <summary>What a dry run says of the leg's copies: what each holds, and what an earlier removal left aside.</summary>
    private static string MeasuredCopies(IEnumerable<HostCopyFound> made, IReadOnlyList<long> asides, IEnumerable<HostCopyFound> somebodys)
        => Sizes(
            KeptNames.Copies.One,
            [
                .. made.Select(copy => $"{WorktreeReports.Held(copy)} in '{copy.Path}'"),
                .. somebodys.Select(copy => $"{WorktreeReports.Held(copy)} in '{copy.Path}', which a clean leaves: {WorktreeReports.Origin(copy)}"),
            ],
            asides);

    /// <summary>
    /// Removes <paramref name="directory"/>, and says what it held: counted only once it is gone, so one that could not
    /// be removed is never among what a clean says it freed - it is still there, for the next clean to count.
    /// </summary>
    private long Remove(string root, string directory) => BuildDirectoryRemoval.Delete(_fileSystem, root, directory);


    /// <summary>
    /// The variants the other legs configured for <paramref name="leg"/>'s host and tree build, by the keys their
    /// workers are named by: whose mutation workers in that tree are theirs to clean, and never this leg's.
    /// </summary>
    private static IReadOnlySet<string> OtherLegsKeys(HarnessConfig config, PlacedLeg leg)
        => config.Legs.Values
            .Where(other => string.Equals(other.Wsl, leg.Leg.Wsl, StringComparison.Ordinal)
                && string.Equals(other.Ssh, leg.Leg.Ssh, StringComparison.Ordinal)
                && string.Equals(other.Worktree, leg.Leg.Worktree, StringComparison.Ordinal))
            .Select(other => VariantKey.For(config, other, other.Os).CopyKey)
            .Where(key => !string.Equals(key, leg.Variant.CopyKey, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// What a dry run says of the leg's workers: what each holds, each where it is as <paramref name="shown"/> says it, and
    /// what an earlier removal left aside.
    /// </summary>
    private static string MeasuredWorkers(IReadOnlyList<WorkerCopy> workers, IReadOnlyList<long> asides, Func<WorkerCopy, string> shown)
        => Sizes(
            KeptNames.Workers.One,
            [
                .. workers.Select(worker => worker.Made
                    ? $"{WorktreeReports.Held(worker.Found)} in {shown(worker)}"
                    : $"{WorktreeReports.Held(worker.Found)} in {shown(worker)}, which a clean leaves: {WorktreeReports.Origin(worker.Found)}"),
            ],
            asides);

    /// <summary>
    /// The variant the builds of <paramref name="workers"/> recorded (<see cref="BuildRecord.Variant"/>), by their family's
    /// key: the first a worker of the key recorded, or none where none did - a worker made and never built, or one whose
    /// record cannot be read.
    /// </summary>
    private Dictionary<string, string?> VariantsOf(IEnumerable<WorkerCopy> workers)
        => workers
            .GroupBy(worker => worker.Family.Key, StringComparer.Ordinal)
            .ToDictionary(
                family => family.Key,
                family => family.Select(worker => BuildRecord.VariantIn(_fileSystem, worker.Family.BuildDirectoryOf(worker.Number))).FirstOrDefault(variant => variant is not null),
                StringComparer.Ordinal);

    /// <summary>The room on a build directory's filesystem as a clean's line says it: what is free there, or why that could not be measured.</summary>
    /// <param name="room">The room, as it was read.</param>
    private static string Said(RoomReading.Told room)
        => room.IsMeasured(out var disk, out var why) ? disk.Describe() : $"the room on its filesystem could not be measured: {why}";

    /// <summary>
    /// What the command ends with when something other than its legs ended it, with the legs that had a line
    /// by then, by the one maker of a stopped run's result (<see cref="LegRunResult.Ended"/>); asked for data, the ledger is
    /// still the whole of standard output (<see cref="LegRunResult.ToOutcome"/>).
    /// </summary>
    private static LegRunResult Stopped(
        int exitCode,
        string message,
        IReadOnlyList<LegEntry> entries,
        double factor,
        IReadOnlyList<string> details)
        => LegRunResult.Ended(CommandName, run: null, runDirectory: null, LedgerReport.From(entries, factor), exitCode, message, unfinished: [], details);
}
