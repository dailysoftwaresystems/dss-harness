using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a commit owes, as <see cref="FoldLedger.Owed"/> reads it from the run's ledger.</summary>
/// <param name="Paths">Each path it owes, once, in the order the ledger first names it.</param>
/// <param name="Ignored">Each path its folds changed that no commit took and git ignored when last asked, once, in that order: git is asked of each again, and one it ignores no more is owed from then on (<see cref="FoldLedger.Ignored"/>).</param>
/// <param name="Unsettled">Each fold it commits that nobody settled - an intent, or a write begun that recorded nothing: what they wrote cannot be told.</param>
public sealed record FoldOwed(IReadOnlyList<FoldOwedPath> Paths, IReadOnlyList<string> Ignored, IReadOnlyList<FlowFoldEntry> Unsettled);

/// <summary>
/// One path a commit owes: what the main tree must hold there, what it held before the folds that owe it, the step whose
/// fold left it, and every fold the commit settles by it.
/// </summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes.</param>
/// <param name="Digest">What the newest settled fold that names it left there; null where it left no file - a deletion.</param>
/// <param name="Before">What the main tree held there before the oldest fold that owes it; null where it held no file.</param>
/// <param name="LeftBy">The instance of the newest fold's step, by its id, as the ledger keeps it; a message says it by its spelling (<see cref="FlowInstanceTree.Said"/>).</param>
/// <param name="Folds">Every fold of the ledger, of any step, a commit owes it of, by id: a commit that takes the path settles it for each.</param>
public sealed record FoldOwedPath(string Path, string? Digest, string? Before, string LeftBy, IReadOnlyList<string> Folds);

/// <summary>
/// The entry of the run's ledger of its folds a fold's <c>--apply</c> was intended under (<see cref="FoldLedger.IntendAsync"/>),
/// handed to the verb with its request, so that under the main tree's lock its write is made under - before it lets that
/// lock go - it records through the ledger that its write begins, and, once the write is done or has thrown part way,
/// what it left at each path.
/// </summary>
/// <param name="Ledger">The run's ledger of its folds.</param>
/// <param name="Layout">The run's orchestrator.</param>
/// <param name="Id">The entry's id.</param>
public sealed record FoldIntent(FoldLedger Ledger, OrchestratorLayout Layout, string Id)
{
    /// <summary>Records that the write begins (<see cref="FoldLedger.Writing"/>).</summary>
    /// <param name="tree">The hold of the main tree's lock the write is made under.</param>
    public void Writing(MachineWideHold tree) => Ledger.Writing(Layout, Id, tree);

    /// <summary>Writes down what the write, once it began, leaves at each path as it goes (<see cref="FoldLedger.WritesOf"/>).</summary>
    internal FoldWrites Writes() => Ledger.WritesOf(Layout, Id);

    /// <summary>Records what the write left at each path (<see cref="FoldLedger.WrittenAsync"/>).</summary>
    /// <param name="main">The main tree's root.</param>
    /// <param name="tree">The hold of the main tree's lock the write was made under, still held.</param>
    public Task WrittenAsync(string main, MachineWideHold tree) => Ledger.WrittenAsync(Layout, Id, main, tree);
}

/// <summary>
/// The one writer of the run's ledger of its folds (<see cref="FlowFoldLedgerFile"/>): a fold's intent - every path it
/// means to write with what the main tree holds there - appended before the verb is called; then, by the verb, under the
/// main tree's lock its write is made under and before it lets that lock go (<see cref="FoldIntent"/>), that its write
/// begins and what it left at each path once the write is done - so nothing reaches the main tree unrecorded, and nothing
/// a side-task writes once the fold lets go is recorded as the fold's, whether the verb's answer, a throw or a crash comes
/// after; then what became of it once the verb answered. A crash or a throw that leaves an entry unsettled is settled by
/// the step - from what the verb recorded, where it did; as found, where it never began to write; and only for a crash
/// part way through the write itself, or an intent an earlier release wrote, whose verb recorded nothing of its write,
/// from the tree, read under that lock and marked so. What each entry took of its agent's own change is kept with it,
/// written before its intent is - and so is each time that change left the agent otherwise (<see cref="Move"/>) - for
/// nothing can tell it once it is shared; what a fold cut off before that told and wrote, which its agent still holds as
/// its own, is told again, and which fold's that is is recorded as the next one's write begins
/// (<see cref="Flow.ToldAgain"/>). And a commit's staged set,
/// written before its first <c>git add</c> and marked committed - with each fold path it took - or unstaged after, or
/// left staged with the commit made of it where that commit was not the set's alone.
/// </summary>
/// <param name="store">Reads and writes the ledger, inside the run's own section.</param>
/// <param name="fileSystem">Reads what the main tree holds at each path: before a fold, once its write is done, and after a crash part way through it.</param>
/// <param name="clock">Says when each entry was written.</param>
public sealed class FoldLedger(OrchestrationStore store, IFileSystem fileSystem, TimeProvider clock)
{
    /// <summary>
    /// Appends the intent of one fold: every path <paramref name="planned"/> writes, merges, removes, and every registry
    /// file its rows change, each with the digest the main tree holds there now - written before the verb is called, and
    /// saying that its verb records its own write (<see cref="FlowFoldEntry.RecordsWrite"/>). What its agent changed
    /// itself is kept under the entry's id first (<see cref="FlowFoldEntry.Told"/>), in the same section of the run: no
    /// entry names what is not kept.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="instance">The step instance that folds.</param>
    /// <param name="attempt">Its attempt.</param>
    /// <param name="type">The step's type: <c>fold</c> or <c>delete-agent</c>.</param>
    /// <param name="agent">The agent whose work it folds.</param>
    /// <param name="planned">What its dry run named, which its apply is held to.</param>
    /// <param name="changes">What its agent changed itself, as <paramref name="planned"/> weighed it (<see cref="ItemChanges"/>).</param>
    /// <param name="ids">The run's instances, as the engine holds them: what its agent changed is kept as one of the work item it names (<see cref="FlowOwnChanges.Problem(FlowInstanceTree)"/>).</param>
    /// <param name="cancellationToken">Cancels the reads before anything is written.</param>
    /// <returns>The id of the entry written.</returns>
    public async Task<string> IntendAsync(
        OrchestratorLayout layout,
        string main,
        string instance,
        int attempt,
        string type,
        string agent,
        AgentPlanned planned,
        FlowOwnChanges changes,
        FlowInstanceTree ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(ids);

        var paths = new List<FlowFoldPath>();

        foreach (var (path, what) in PathsOf(planned))
        {
            paths.Add(new FlowFoldPath(path, what, await FileContentHash.OfFileAsync(fileSystem, Path.Combine(main, path), cancellationToken).ConfigureAwait(false)));
        }

        var written = store.UpdateFolds(layout, ledger =>
        {
            var id = FlowFoldEntry.IdOf(ledger.Folds.Count + 1);
            store.WriteOwnChanges(layout, id, changes, ids);

            return new FlowFoldChange(Folds: [new FlowFoldEntry(id, instance, attempt, type, agent, FlowFoldEntry.Intended, clock.GetUtcNow(), paths, planned.Rows, RecordsWrite: true, Told: true)]);
        });

        return written.Folds[^1].Id;
    }

    /// <summary>
    /// Appends that the agent's own change of each of <paramref name="paths"/> is about to leave it other than by a fold
    /// of the run (<see cref="FlowOwnMove"/>), before whatever takes it writes anything: what it changed there kept under
    /// the entry's id first, where a step of the run told it.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="instance">The step instance that takes it; null for a command run by hand.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="paths">The paths, at least one.</param>
    /// <param name="told">
    /// What it changed there, as a step told it, with the run's instances as the engine holds them, which it is kept as one
    /// of the work item it names among (<see cref="FlowOwnChanges.Problem(FlowInstanceTree)"/>); null for a command run by
    /// hand, which told none, and where a step could not weigh it.
    /// </param>
    /// <returns>The id of the entry written.</returns>
    public string Move(OrchestratorLayout layout, string? instance, string agent, IReadOnlyList<string> paths, (FlowOwnChanges Changes, FlowInstanceTree Ids)? told)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(paths);

        var written = store.UpdateFolds(layout, ledger =>
        {
            var id = FlowOwnMove.IdOf(ledger.Moves.Count + 1);

            if (told is { } kept)
            {
                store.WriteOwnChanges(layout, id, kept.Changes, kept.Ids);
            }

            return new FlowFoldChange(Moves: [new FlowOwnMove(id, instance, agent, clock.GetUtcNow(), ledger.Folds is [.., var last] ? last.Id : null, paths, told is null ? null : true)]);
        });

        return written.Moves[^1].Id;
    }

    /// <summary>
    /// Records, for the verb, that the write of the fold <paramref name="id"/> begins: written under
    /// <paramref name="tree"/>, the hold of the main tree's lock the write is made under, right before its first write - so
    /// an intent a crash leaves without it never began to write, and is settled as it found each path. That it began stands
    /// for good (<see cref="FlowFoldEntry.Began"/>): from here what its agent changed counts as folded, whatever its write
    /// left unwritten. With it goes what of that change a fold cut off before this one told and wrote already
    /// (<see cref="FlowFoldEntry.Again"/>): under that lock no other fold writes, and both trees are what was weighed.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The entry's id, as <see cref="IntendAsync"/> gave it.</param>
    /// <param name="tree">The hold the write is made under.</param>
    /// <exception cref="InvalidOperationException"><paramref name="tree"/> was let go.</exception>
    /// <exception cref="HarnessException">The ledger holds no such intent: the engine's fault (<see cref="HarnessExit.InternalError"/>).</exception>
    public void Writing(OrchestratorLayout layout, string id, MachineWideHold tree)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Held(tree);

        store.UpdateFolds(layout, ledger =>
        {
            var intended = Standing(ledger, id, FlowFoldEntry.Intended);
            var again = intended.Told == true ? ToldAgain.Of(store, layout, ledger, intended.Agent, () => store.ReadOwnChanges(layout, id)) : [];

            return new FlowFoldChange(Folds: [intended with { State = FlowFoldEntry.Writing, Began = intended.Told, Again = again.Count > 0 ? again : null }]);
        });
    }

    /// <summary>
    /// What the write of the fold <paramref name="id"/>, once it began (<see cref="Writing"/>), writes down of itself as it
    /// goes: the only record, once it is cut off, of what it is certain to have written.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The entry's id.</param>
    internal FoldWrites WritesOf(OrchestratorLayout layout, string id) => new(store, layout, id);

    /// <summary>
    /// Records, for the verb, what the write of the fold <paramref name="id"/> left at each path its intent names - read
    /// from the main tree under <paramref name="tree"/>, the hold the write was made under, before it is let go, once the
    /// write is done or has thrown part way: a side-task's write that waited on the hold comes after, and whatever comes
    /// after - the verb's answer, a throw, a crash - the fold is settled by what it left. Never cancelled: the write is in.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The entry's id.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="tree">The hold the write was made under, still held.</param>
    /// <exception cref="InvalidOperationException"><paramref name="tree"/> was let go: what is read outside the lock is not the fold's.</exception>
    /// <exception cref="HarnessException">The ledger holds no such write begun: the engine's fault (<see cref="HarnessExit.InternalError"/>).</exception>
    public async Task WrittenAsync(OrchestratorLayout layout, string id, string main, MachineWideHold tree)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Held(tree);

        var entry = Standing(store.ReadFolds(layout), id, FlowFoldEntry.Writing);

        Replace(layout, entry with { State = FlowFoldEntry.Written, SettledAt = clock.GetUtcNow(), Paths = await HeldAsync(main, entry.Paths).ConfigureAwait(false) });
    }

    /// <summary>
    /// Records what became of the fold <paramref name="id"/> once its verb answered <paramref name="exitCode"/> - or was
    /// stopped before its write, which a stop's 21 says - reading nothing of the tree, where a side-task's write that
    /// waited on the fold's hold may stand by now. A fold whose write was recorded (<see cref="WrittenAsync"/>) is applied
    /// (0), stopped (21) or failed otherwise - a refusal's code among them, which would hide what it wrote - with what it
    /// recorded it left; one whose verb never began to write stands as it found each path: stopped (21), refused, settling
    /// nothing, for a refusal's code (<see cref="HarnessExit.RefusesTheRun"/>), or failed otherwise. Nothing stops it: what
    /// was written is recorded whatever stops the step.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The entry's id, as <see cref="IntendAsync"/> gave it.</param>
    /// <param name="exitCode">The code the verb answered with; 21 for a verb stopped before its write.</param>
    /// <returns>The entry as it was settled.</returns>
    /// <exception cref="HarnessException">
    /// The ledger holds no such fold unsettled, or none whose verb records its write, or its verb answered with its write
    /// begun and not recorded, or went through without beginning one: each the engine's fault
    /// (<see cref="HarnessExit.InternalError"/>), the entry left for the step's next attempt to settle.
    /// </exception>
    public FlowFoldEntry Settle(OrchestratorLayout layout, string id, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var entry = store.ReadFolds(layout)?.Of(id) is { State: FlowFoldEntry.Intended or FlowFoldEntry.Written, RecordsWrite: true } found
            ? found
            : throw new HarnessException(
                HarnessExit.InternalError,
                $"the run's ledger of its folds holds no fold '{id}' whose verb records its write and answered with it recorded or never begun: what it wrote cannot be told, and the step's next attempt settles it");
        var wrote = entry.State == FlowFoldEntry.Written;

        if (!wrote && exitCode == HarnessExit.Success)
        {
            throw new HarnessException(HarnessExit.InternalError, $"fold '{id}' went through and recorded no write: what it wrote cannot be told, and the step's next attempt settles it");
        }

        var state = exitCode switch
        {
            HarnessExit.Success => FlowFoldEntry.Applied,
            HarnessExit.Incomplete => "stopped",
            _ when !wrote && HarnessExit.RefusesTheRun(exitCode) => FlowFoldEntry.Refused,
            _ => FlowFoldEntry.Failed,
        };
        var paths = wrote ? entry.Paths : state == FlowFoldEntry.Refused ? entry.Paths : Found(entry.Paths);
        var settled = entry with { State = state, SettledAt = clock.GetUtcNow(), Paths = paths };

        Replace(layout, settled);
        return settled;
    }

    /// <summary>
    /// Settles, as interrupted, every fold of <paramref name="instance"/> a crash or a throw out of its verb left unsettled:
    /// what the step reads before it folds anything again. One whose verb recorded what it left is settled by that, the
    /// tree unread, whatever a side-task wrote since; an intent whose verb records its write and never began one, as it
    /// found each path; and only what the tree alone can tell (<see cref="FlowFoldEntry.WrittenUnrecorded"/>) - a fold cut
    /// off part way through its write, which recorded that it began and nothing after, or an intent an earlier release
    /// wrote, whose verb recorded nothing of its write and may have written all of it - is read from the main tree, under
    /// the main tree's lock, so never a file a side-task's write or leg is part way through, and marked so
    /// (<see cref="FlowFoldEntry.ReadFromTree"/>): what a side-task wrote between the crash and the read cannot be told from
    /// the fold's. The lock is taken only for such a read; its callers hold none, and nothing it calls takes one.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="instance">The step instance.</param>
    /// <param name="cancellationToken">Ends the wait for the lock, each fold left as it was.</param>
    /// <returns>Each fold it settled, as it was settled.</returns>
    /// <exception cref="OperationCanceledException">The wait for the tree's lock was ended: nothing was settled.</exception>
    public async Task<IReadOnlyList<FlowFoldEntry>> SettleInterruptedAsync(OrchestratorLayout layout, string main, string instance, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var left = (store.ReadFolds(layout)?.FoldsOfSteps(instance) ?? [])
            .Where(entry => entry.State is FlowFoldEntry.Intended or FlowFoldEntry.Writing or FlowFoldEntry.Written)
            .ToList();
        var settled = new List<FlowFoldEntry>();

        using var tree = left.Any(entry => entry.WrittenUnrecorded)
            ? await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false)
            : null;

        foreach (var entry in left)
        {
            var interrupted = entry with { State = FlowFoldEntry.Interrupted, SettledAt = clock.GetUtcNow() };

            settled.Add(
                entry.State == FlowFoldEntry.Written ? interrupted
                : entry.WrittenUnrecorded ? interrupted with { Paths = await HeldAsync(main, entry.Paths).ConfigureAwait(false), ReadFromTree = true }
                : interrupted with { Paths = Found(entry.Paths) });
            Replace(layout, settled[^1]);
        }

        return settled;
    }

    /// <summary>
    /// The first fold of a run the main tree holds in part: one that ended part way through its write
    /// (<see cref="FlowFoldLedgerFile.FoldsPartWay"/>), some of whose paths the main tree holds as it did before the fold and
    /// others as the fold left them. One whose rest was written since, or whose paths were all put back, is none. Asked where the main
    /// tree is held whole, so no fold is at work. Each run's ledger is read, and of it only the folds that may be such.
    /// </summary>
    /// <param name="git">Reads what HEAD holds of the paths written.</param>
    /// <param name="layout">The repository.</param>
    /// <param name="mended">Whether a fold is the work of who asks, which is told of none it is to put right; null for nobody's.</param>
    /// <param name="unread">Told of each run whose ledger does not read, which cannot be told to hold none.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <returns>The fold; null where the main tree holds none in part.</returns>
    public async Task<FlowFoldPartWay?> PartWayAsync(
        IGitClient git,
        HarnessLayout layout,
        Func<FlowFoldPartWay, bool>? mended,
        Action<OrchestratorLayout, HarnessException> unread,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(unread);

        foreach (var run in store.Orchestrators(layout))
        {
            try
            {
                if ((await PartWayAsync(git, run, layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false)).FirstOrDefault(part => mended?.Invoke(part) != true) is { } fold)
                {
                    return fold;
                }
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                unread(run, ex);
            }
        }

        return null;
    }

    /// <summary>
    /// Every fold of <paramref name="run"/> the main tree holds in part, as <see cref="PartWayAsync(IGitClient, HarnessLayout, Func{FlowFoldPartWay, bool}, Action{OrchestratorLayout, HarnessException}, CancellationToken)"/>
    /// says, in the order intended - whatever settled it since: what its step read of the tree makes no whole of a part. One
    /// taken as it is by a person is none: its step left out by the answer to its question, or all it wrote committed by hand.
    /// Only what the fold itself left counts as written by it (<see cref="WroteThere"/>): a file taken back, or committed, and
    /// changed again since by a person or another fold is theirs, and makes no part of this one.
    /// </summary>
    /// <param name="git">Reads what HEAD holds of the paths written.</param>
    /// <param name="run">The run's orchestrator.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <returns>Each such fold.</returns>
    public async Task<IReadOnlyList<FlowFoldPartWay>> PartWayAsync(IGitClient git, OrchestratorLayout run, string main, CancellationToken cancellationToken)
    {
        var part = new List<FlowFoldPartWay>();

        foreach (var fold in store.ReadFolds(run)?.FoldsPartWay ?? [])
        {
            var unwritten = new List<string>();
            var written = new List<string>();
            var wrote = WroteThere(run, fold);

            foreach (var path in fold.Paths)
            {
                var holds = await FileContentHash.OfFileAsync(fileSystem, Path.Combine(main, path.Path), cancellationToken).ConfigureAwait(false);

                if (string.Equals(holds, path.Before, StringComparison.Ordinal))
                {
                    unwritten.Add(path.Path);
                }
                else if (wrote(path, holds))
                {
                    written.Add(path.Path);
                }
            }

            if (unwritten.Count > 0
                && written.Count > 0
                && store.ReadStepRecord(Path.Combine(run.InstanceDirectory(fileSystem, fold.Instance, fold.Agent), OrchestratorLayout.StepRecordFileName))?.State != nameof(FlowInstanceState.Skipped)
                && (await DifferingAsync(git, fileSystem, main, written, cancellationToken).ConfigureAwait(false)).Count > 0)
            {
                part.Add(new FlowFoldPartWay(run, fold, written, unwritten));
            }
        }

        return part;
    }

    /// <summary>
    /// Whether what the main tree holds at a path of <paramref name="fold"/>, which is not what it held before it, is what
    /// that fold left there. One whose verb recorded what it left is asked that. Of one cut off, what its write wrote down as
    /// it went says it, of each path it was done with and of each merge and each registry it was about to write
    /// (<see cref="FlowFoldWrite"/>): one of those it says nothing of was never written. Of a file it copies or removes, and died
    /// before it wrote down, what its agent held there says it (<see cref="FlowOwnPath.After"/>), or else what its step read there
    /// once it was cut off. Where neither tells, or the log does not read, what is there is taken for the fold's.
    /// </summary>
    /// <param name="run">The run's orchestrator.</param>
    /// <param name="fold">A fold whose write may have ended part way.</param>
    /// <returns>Asked with a path of the fold's and what the main tree holds there.</returns>
    private Func<FlowFoldPath, string?, bool> WroteThere(OrchestratorLayout run, FlowFoldEntry fold)
    {
        if (!fold.WrittenUnrecorded && fold.ReadFromTree != true)
        {
            return static (path, holds) => path.Changed == true && Same(holds, path.Left);
        }

        var writes = ToldAgain.Read(() => store.ReadFoldWrites(run, fold.Id));
        var down = ToldAgain.LeftBy(writes ?? []);
        var told = ToldAgain.ToldBy(store, run, fold.Id);
        var coming = (writes ?? []).Where(write => write.Coming == true).Select(write => (write.Path, write.Digest)).ToHashSet();

        return (path, holds) => coming.Contains((path.Path, holds))
            || (down.TryGetValue(path.Path, out var left) ? Same(holds, left)
                : !Copied(path) && writes is not null ? false
                : Copied(path) && told.TryGetValue(path.Path, out var own) ? Same(holds, own.After?.Content)
                : fold.ReadFromTree != true || Same(holds, path.Left));

        static bool Copied(FlowFoldPath path) => path.What is "written" or "deleted";

        static bool Same(string? one, string? other) => string.Equals(one, other, StringComparison.Ordinal);
    }

    /// <summary>Every path <paramref name="entries"/> changed in the main tree, each once: what a fold left otherwise than it found.</summary>
    /// <param name="entries">Settled entries of the ledger.</param>
    public static IReadOnlyList<string> Changed(IEnumerable<FlowFoldEntry> entries)
        => [.. entries.SelectMany(entry => entry.Paths).Where(path => path.Changed == true).Select(path => path.Path).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Each commit <paramref name="ledger"/> holds that was made and took a fold of a step of the work item
    /// <paramref name="instance"/> is a step of - of <paramref name="instance"/> itself, for a step of none - oldest first. A
    /// staged set, or one git refused, names none, and one made in a submodule is not said: the tree's own that records it took the same folds. A commit entry names its commit exactly where it is committed
    /// (<see cref="FlowCommitEntry.Problem"/>), which is all that is read here.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    /// <param name="items">The run's work items.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="known">Whether only a step known to be of that item counts (<see cref="FlowItems.KnownItemOf"/>), rather than each that may be (<see cref="FlowItems.ItemOf"/>).</param>
    public static IReadOnlyList<string> CommitsOf(FlowFoldLedgerFile? ledger, FlowItems items, string instance, bool known)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(instance);

        if (ledger is null)
        {
            return [];
        }

        var folds = ledger.FoldsOfWork(items.Ids, items.CarriersOf(instance, known), []);

        return [.. ledger.CommitsThatTook(folds.Select(fold => fold.Id)).Where(commit => commit.Repository is null).Select(commit => commit.Sha).OfType<string>()];
    }

    /// <summary>
    /// The settled folds of <paramref name="ledger"/> whose changed paths the run's codebase graph has not taken yet - a
    /// sync of them failed, was stopped, or was never reached for a crash or a throw: what the next sync of the folds takes.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    public static IReadOnlyList<FlowFoldEntry> Ungraphed(FlowFoldLedgerFile? ledger) => ledger?.UngraphedFolds ?? [];

    /// <summary>Records that the run's codebase graph took the paths each fold of <paramref name="ids"/> changed.</summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="ids">The folds' ids.</param>
    public void Graphed(OrchestratorLayout layout, IReadOnlyCollection<string> ids)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(ids);

        store.UpdateFolds(layout, ledger => Changing([.. ids.Distinct(StringComparer.Ordinal).Select(ledger.Of).OfType<FlowFoldEntry>().Where(fold => fold.Graphed != true).Select(fold => fold with { Graphed = true })]));
    }

    /// <summary>
    /// The folds of <paramref name="ledger"/> that hold what no commit has taken yet, in the order intended: what makes a
    /// run that stopped unfinished. An intent nobody settled is one - what it wrote cannot be told - and so is a fold a
    /// path of which a commit owes (<see cref="FlowFoldPath.Owed"/>) the main tree still holds otherwise than its HEAD
    /// does, as <paramref name="differing"/> says; a path a commit step of the run took, one git ignores, and one
    /// committed by hand since or put back as HEAD holds it, holds nothing a commit would take. Where the main tree was not
    /// read, every path a commit owes is counted, for what cannot be told is never read as committed. A write begun that
    /// recorded nothing is counted as an intent is.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    /// <param name="differing">
    /// The paths a commit owes (<see cref="OwedPaths"/>) the main tree holds otherwise than its HEAD, told by what each
    /// holds (<see cref="DifferingAsync"/>); null where it was not read.
    /// </param>
    public static IReadOnlyList<FlowFoldEntry> Uncommitted(FlowFoldLedgerFile? ledger, IReadOnlySet<string>? differing)
        => [.. (ledger?.Folds ?? []).Where(entry => entry.Unsettled
            || entry.Paths.Any(path => path.Owed && (differing is null || differing.Contains(path.Path))))];

    /// <summary>Whether <paramref name="ledger"/> holds a path a commit owes, which only the main tree can say was not committed by hand.</summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    public static bool OwesAny(FlowFoldLedgerFile? ledger) => OwedPaths(ledger).Count > 0;

    /// <summary>
    /// Every path of <paramref name="ledger"/> a commit owes (<see cref="FlowFoldPath.Owed"/>), each once, in the order the
    /// ledger first names it: what the main tree is asked of (<see cref="DifferingAsync"/>) to tell whether the run is
    /// unfinished.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    public static IReadOnlyList<string> OwedPaths(FlowFoldLedgerFile? ledger)
        => [.. (ledger?.Folds ?? []).SelectMany(entry => entry.Paths).Where(path => path.Owed).Select(path => path.Path).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// What a commit of the folds of the step instances <paramref name="upstream"/> weighs: each path one of their settled
    /// folds changed that no commit of the run took (<see cref="FlowFoldPath.Owed"/>), once, in the order the ledger first
    /// names it, with what the newest settled fold that names it, of any step, left there, so a registry two work items'
    /// folds both wrote is taken whole, as the newer left it, and settled for each, and what the oldest that owes it found
    /// there; apart from them, each path git ignored when last asked, which the commit asks again - by its name alone, so
    /// the folds before that changed it are read only once git answers otherwise; and each intent of theirs nobody settled.
    /// Nothing is read but the ledger.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    /// <param name="upstream">The instances of the <c>fold</c> and <c>delete-agent</c> steps upstream of the commit.</param>
    public static FoldOwed Owed(FlowFoldLedgerFile? ledger, IReadOnlyCollection<string> upstream)
    {
        ArgumentNullException.ThrowIfNull(upstream);

        if (ledger is null)
        {
            return new FoldOwed([], [], []);
        }

        var ours = ledger.FoldsOfSteps(upstream);
        var paths = ours.Where(entry => entry.Settled).SelectMany(entry => entry.Paths).Where(path => path.Owed).Select(path => path.Path).Distinct(StringComparer.Ordinal).ToList();

        // Of each path they owe, the folds that owe it and the newest to name it, each read once: those a commit took
        // before say nothing of it, and are not read.
        var naming = paths.ToDictionary(path => path, _ => new List<(FlowFoldEntry Fold, FlowFoldPath Path)>(), StringComparer.Ordinal);

        foreach (var entry in ledger.FoldsThatOwe(paths))
        {
            foreach (var named in entry.Paths)
            {
                if (naming.TryGetValue(named.Path, out var by))
                {
                    by.Add((entry, named));
                }
            }
        }

        return new FoldOwed([.. paths.Select(path => OwedAt(path, naming[path]))], IgnoredAmong(ours), [.. ours.Where(entry => entry.Unsettled)]);
    }

    /// <summary>What a commit owes at <paramref name="path"/>, which each of <paramref name="by"/> - every settled fold it owes it of, one at least, and the newest that names it, oldest first - says what it did to.</summary>
    private static FoldOwedPath OwedAt(string path, List<(FlowFoldEntry Fold, FlowFoldPath Path)> by)
    {
        var owing = by.Where(named => named.Path.Owed).ToList();

        return new(path, by[^1].Path.Left, owing[0].Path.Before, by[^1].Fold.Instance, [.. owing.Select(named => named.Fold.Id)]);
    }

    /// <summary>
    /// Each path a settled fold of the step instances <paramref name="upstream"/> changed that no commit of the run took
    /// and git ignored when last asked (<see cref="FlowFoldPath.Ignored"/>), once, in the order the ledger first names it:
    /// what a commit of their folds answers it left out - folded, ignored by git, never committed.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    /// <param name="upstream">The instances of the <c>fold</c> and <c>delete-agent</c> steps upstream of the commit.</param>
    public static IReadOnlyList<string> IgnoredOf(FlowFoldLedgerFile? ledger, IReadOnlyCollection<string> upstream)
    {
        ArgumentNullException.ThrowIfNull(upstream);

        return IgnoredAmong(ledger?.FoldsOfSteps(upstream) ?? []);
    }

    /// <summary>
    /// Each path one of <paramref name="folds"/>, once settled, changed that no commit of the run took and git ignored when
    /// last asked, once, in their order (<see cref="IgnoredOf"/>): read of the folds already found, so what a commit weighs
    /// (<see cref="Owed"/>) finds its steps' folds once.
    /// </summary>
    /// <param name="folds">The folds of the steps upstream of the commit, in the order intended.</param>
    private static IReadOnlyList<string> IgnoredAmong(IReadOnlyList<FlowFoldEntry> folds)
        => [
            .. folds
                .Where(entry => entry.Settled)
                .SelectMany(entry => entry.Paths)
                .Where(path => path.Uncommitted && path.Ignored == true)
                .Select(path => path.Path)
                .Distinct(StringComparer.Ordinal),
        ];

    /// <summary>
    /// Appends a commit's staged set - the paths it stages with what the main tree holds at each, the folds they settle
    /// and the HEAD it commits on - written before the first <c>git add</c>, so a crash after it leaves an index the next
    /// attempt can tell is its own.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="instance">The commit step's instance.</param>
    /// <param name="attempt">Its attempt.</param>
    /// <param name="head">The commit HEAD names; null where the branch has none yet.</param>
    /// <param name="paths">Each path it stages, with what the main tree holds there.</param>
    /// <param name="folds">The folds those paths settle, by id.</param>
    /// <param name="submodule">The submodule it is a commit of, and the branch it is made on there; null for the tree's own repository.</param>
    /// <param name="within">The commits made in submodules that it records, by id; null for none.</param>
    /// <returns>The id of the entry written.</returns>
    public string Staging(
        OrchestratorLayout layout,
        string instance,
        int attempt,
        string? head,
        IReadOnlyList<FlowCommitPath> paths,
        IReadOnlyList<string> folds,
        (string Path, string Branch)? submodule = null,
        IReadOnlyList<string>? within = null)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var written = store.UpdateFolds(layout, ledger => new FlowFoldChange(
            Commits: [new FlowCommitEntry(FlowCommitEntry.IdOf(ledger.Commits.Count + 1), instance, attempt, FlowCommitEntry.Staged, head, paths, folds, clock.GetUtcNow(), Repository: submodule?.Path, Branch: submodule?.Branch, Within: within is { Count: > 0 } ? within : null)]));

        return written.Commits[^1].Id;
    }

    /// <summary>
    /// Records that the commit <paramref name="sha"/> took the staged set <paramref name="id"/>: the entry is committed,
    /// and each of its paths is marked taken by it in every fold it names that owes it - one change of the ledger, so a
    /// crash never leaves a commit made with a fold it took still owed. A set staged before a commit the ledger holds made is
    /// kept as unstaged, and what took it as an entry of its own after that one, for the ledger's commits stand in the order
    /// git's history holds them (<see cref="NewestCommit"/>) and HEAD, which took it, stands on every one before. A commit made
    /// in a submodule marks no path: the tree holds what it took only once a commit of the tree's own records it, and that one
    /// marks them (<see cref="FlowCommitEntry.Within"/>), so a crash between the two leaves them owed.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The staged set's id, as <see cref="Staging"/> gave it.</param>
    /// <param name="sha">The commit that took its paths.</param>
    public void Committed(OrchestratorLayout layout, string id, string sha)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha);

        store.UpdateFolds(layout, ledger =>
        {
            var entry = StagedOf(ledger, id);
            var paths = entry.Paths.Concat((entry.Within ?? []).Select(ledger.CommitOf).OfType<FlowCommitEntry>().SelectMany(within => within.Paths)).Select(path => path.Path).ToHashSet(StringComparer.Ordinal);
            var late = ledger.NewestCommits(repository: entry.Repository).FirstOrDefault() is { } newest
                && OrchestrationRules.PlaceOf(newest.Id, FlowCommitEntry.IdPrefix) > OrchestrationRules.PlaceOf(id, FlowCommitEntry.IdPrefix);
            var by = late ? FlowCommitEntry.IdOf(ledger.Commits.Count + 1) : id;
            var now = clock.GetUtcNow();
            var taken = entry.Repository is not null ? [] : entry.Folds.Select(ledger.Of).OfType<FlowFoldEntry>().Where(fold => fold.Paths.Any(Takes)).ToList();

            return new FlowFoldChange(
                taken.Count == 0 ? null : [.. taken.Select(fold => fold with { Paths = [.. fold.Paths.Select(path => Takes(path) ? path with { Committed = by } : path)] })],
                [
                    .. late ? [entry with { State = FlowCommitEntry.Unstaged, SettledAt = now }] : Array.Empty<FlowCommitEntry>(),
                    entry with { Id = by, State = FlowCommitEntry.Committed, SettledAt = now, Sha = sha },
                ]);

            bool Takes(FlowFoldPath path) => path.Owed && paths.Contains(path.Path);
        });
    }

    /// <summary>
    /// The newest commit the run made in the tree's own repository, whatever made it - a commit step, or a step that wrote config.json (<see cref="OwnAsync"/>);
    /// null where it made none. The one owner of it, for a push and for what a template is told of the run's commits. Newest
    /// by git's history, never by when it was written down: each is held to the newest before it as it is written
    /// (<see cref="Committed"/>, <see cref="OwnAsync"/>), so the last one held is the one, and asking costs no walk of the history.
    /// </summary>
    /// <param name="ledger">The run's ledger; null where it holds none.</param>
    public static string? NewestCommit(FlowFoldLedgerFile? ledger) => ledger?.NewestCommits().FirstOrDefault()?.Sha;

    /// <summary>
    /// Records a commit the run made of config.json alone, which no fold brought: by the step that made it, or by the one that
    /// finds it made after a stop between the two. Nothing is written where the run's newest commit is that one, or stands on
    /// it by git's history - another step committed before it was found - for it goes wherever that one does. Asked under the
    /// main tree's lock, which every commit of the run is made under.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="git">Tells what the newest commit stands on.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="attempt">Its attempt.</param>
    /// <param name="head">The commit it was made on; null where the branch had none, or that is not known any more.</param>
    /// <param name="content">What config.json holds in it.</param>
    /// <param name="sha">The commit.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task OwnAsync(OrchestratorLayout layout, IGitClient git, string main, string instance, int attempt, string? head, byte[] content, string sha, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha);

        // One git holds no more - its branch put back, its objects gone - stands on nothing.
        if (NewestCommit(store.ReadFolds(layout)) is { } newest
            && (newest == sha
                || (await git.ResolveCommitAsync(main, newest, cancellationToken).ConfigureAwait(false) is not null
                    && await git.CountCommitsAsync(main, [sha, $"^{newest}"], cancellationToken).ConfigureAwait(false) == 0)))
        {
            return;
        }

        var digest = FileContentHash.Of(content);

        store.UpdateFolds(layout, ledger => new FlowFoldChange(
            Commits: [new FlowCommitEntry(FlowCommitEntry.IdOf(ledger.Commits.Count + 1), instance, attempt, FlowCommitEntry.Committed, head, [new FlowCommitPath(FlowCommitEntry.OwnPath, digest)], [], clock.GetUtcNow(), clock.GetUtcNow(), sha)]));
    }

    /// <summary>
    /// Records that the commit made of the staged set <paramref name="id"/> is not the set's alone - a hook staged more, or
    /// git left a path of it out (<paramref name="stray"/>) - and leaves the set staged: the commit is a person's to keep or
    /// undo, and the step's next attempt settles the set from what HEAD and the tree hold by then.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The staged set's id, as <see cref="Staging"/> gave it.</param>
    /// <param name="stray">The commit made, what it took besides the set and what of the set it did not take.</param>
    public void Strayed(OrchestratorLayout layout, string id, FlowCommitStray stray)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(stray);

        store.UpdateFolds(layout, ledger => new FlowFoldChange(Commits: [StagedOf(ledger, id) with { Strayed = stray }]));
    }

    /// <summary>Records that the staged set <paramref name="id"/> was unstaged, no commit having taken it: what it would have taken is owed still.</summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="id">The staged set's id, as <see cref="Staging"/> gave it.</param>
    public void Unstaged(OrchestratorLayout layout, string id)
    {
        ArgumentNullException.ThrowIfNull(layout);

        store.UpdateFolds(layout, ledger => new FlowFoldChange(Commits: [StagedOf(ledger, id) with { State = FlowCommitEntry.Unstaged, SettledAt = clock.GetUtcNow() }]));
    }

    /// <summary>
    /// Records what git answered of the uncommitted paths <paramref name="asked"/>: each of <paramref name="ignored"/> is
    /// marked ignored in every fold that leaves it uncommitted - no commit of the run takes it, and it holds the run
    /// unfinished no more - and each other is marked so no longer, as the rules may have changed since git was last asked.
    /// </summary>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="asked">The paths git was asked about.</param>
    /// <param name="ignored">Those git ignores.</param>
    public void Ignored(OrchestratorLayout layout, IReadOnlyCollection<string> asked, IReadOnlySet<string> ignored)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(ignored);

        var paths = asked.ToHashSet(StringComparer.Ordinal);

        // Only the folds git's answer changes are found and written; most commits are asked of paths it answers as before, and write nothing.
        store.UpdateFolds(layout, ledger => Changing(
        [
            .. ledger.FoldsMarkedOtherwise(paths.Where(ignored.Contains), paths.Where(path => !ignored.Contains(path)))
                .Select(fold => fold with { Paths = [.. fold.Paths.Select(path => Changes(path) ? path with { Ignored = ignored.Contains(path.Path) ? true : null } : path)] }),
        ]));

        bool Changes(FlowFoldPath path) => path.Uncommitted && paths.Contains(path.Path) && (path.Ignored == true) != ignored.Contains(path.Path);
    }

    /// <summary>The change that writes <paramref name="folds"/> over the entries of their ids; none where there is none to write.</summary>
    private static FlowFoldChange? Changing(IReadOnlyList<FlowFoldEntry> folds) => folds.Count == 0 ? null : new(folds);

    /// <summary>The staged set <paramref name="id"/>, which a commit settles once.</summary>
    private static FlowCommitEntry StagedOf(FlowFoldLedgerFile ledger, string id)
        => ledger.CommitOf(id) is { State: FlowCommitEntry.Staged } staged
            ? staged
            : throw new HarnessException(HarnessExit.InternalError, $"the run's ledger of its folds holds no staged commit '{id}' to settle");

    /// <summary>
    /// Which of <paramref name="paths"/> the main tree at <paramref name="main"/> holds otherwise than its HEAD does, told by
    /// what each holds: the blob git add would record for its file (<see cref="IGitClient.ListStagedIdsAsync"/> - its
    /// carriage returns kept where the index holds the path with them, as git keeps them) against the one HEAD holds at
    /// the path (<see cref="IGitClient.HeldAtAsync"/>), and no file against none - never by git's status, which does not
    /// look at a path marked assume-unchanged or skip-worktree, and would read its change as none. A path below a link is
    /// none the tree holds, and neither this nor git looks it up there. The one answer to
    /// whether HEAD holds a fold's path as the tree does: whether a run is unfinished (<see cref="Uncommitted"/>), and
    /// whether a commit step finds a path committed - by hand, or by an attempt of its own a crash cut off. Nothing is
    /// written.
    /// </summary>
    /// <param name="git">Reads HEAD, and what the files hold.</param>
    /// <param name="fileSystem">Tells which paths hold a file.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="paths">The paths asked about, relative to the tree and spelt with forward slashes.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <param name="atHead">The commit HEAD names, where the caller read it under the hold of the tree it still has; null where it did not, and it is read here.</param>
    /// <exception cref="HarnessException">git could not read HEAD, or what a file holds.</exception>
    public static async Task<IReadOnlySet<string>> DifferingAsync(
        IGitClient git,
        IFileSystem fileSystem,
        string main,
        IReadOnlyCollection<string> paths,
        CancellationToken cancellationToken,
        string? atHead = null)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(paths);

        var asked = paths.Distinct(StringComparer.Ordinal).ToList();
        var differing = new HashSet<string>(StringComparer.Ordinal);

        if (asked.Count == 0)
        {
            return differing;
        }

        var head = atHead ?? await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false);
        var tree = await TreeOfAsync(git, fileSystem, main, asked, head, cancellationToken).ConfigureAwait(false);
        var held = head is null ? null : await tree.HeldAtAsync(main, head, asked, cancellationToken).ConfigureAwait(false);
        var files = asked.Where(path => !UnfollowedFiles.IsBelowLink(fileSystem, main, path) && fileSystem.KindOf(Path.Combine(main, path)) == PathKind.File).ToList();
        var stored = await tree.ListStagedIdsAsync(main, files, cancellationToken).ConfigureAwait(false);
        var now = files.Select((path, at) => (path, at)).ToDictionary(file => file.path, file => stored[file.at], StringComparer.Ordinal);

        foreach (var path in asked)
        {
            var then = held?.GetValueOrDefault(path) ?? GitHeld.Nothing;

            if (now.TryGetValue(path, out var blob) ? !string.Equals(blob, then.Blob, StringComparison.Ordinal) : !then.IsNothing)
            {
                differing.Add(path);
            }
        }

        return differing;
    }

    /// <summary>git's questions of the tree at <paramref name="main"/>, each asked of the submodule its paths lie in: those of <paramref name="paths"/> that name one HEAD records.</summary>
    private static async Task<TreeGit> TreeOfAsync(IGitClient git, IFileSystem fileSystem, string main, IReadOnlyList<string> paths, string? head, CancellationToken cancellationToken)
        => new(git, await SubmodulesOfAsync(git, fileSystem, main, paths, head, cancellationToken).ConfigureAwait(false));

    /// <summary>Each submodule <paramref name="head"/> records, HEAD where it is null, that one of <paramref name="paths"/> lies in, and each it lies in itself: git is asked nothing where the tree names none.</summary>
    internal static async Task<IReadOnlyList<string>> SubmodulesOfAsync(IGitClient git, IFileSystem fileSystem, string main, IReadOnlyList<string> paths, string? head, CancellationToken cancellationToken)
    {
        var submodules = new AgentSubmodules(git, fileSystem);

        if (paths.Count == 0 || !submodules.NamesAny(main) || (head ?? await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false)) is not { } at)
        {
            return [];
        }

        var recorded = new TreeGit(git, [.. (await submodules.RecordedAsync(main, at, cancellationToken).ConfigureAwait(false)).Where(one => one.Missing is null).Select(one => one.Path)]);
        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            for (var within = recorded.RepositoryOf(path); within is not null && named.Add(within); within = recorded.RepositoryOf(within))
            {
            }
        }

        return [.. named.Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Which of <paramref name="owed"/>, paths folds changed and owe a commit, the main tree at <paramref name="main"/> holds otherwise than its HEAD does
    /// (<see cref="DifferingAsync"/>). A path git ignores is one no commit takes, whatever it holds, so it is none. One below a link,
    /// which the tree does not hold, is not asked of git, which may look for rules through the link.
    /// </summary>
    /// <param name="git">Reads HEAD, and what the files hold.</param>
    /// <param name="fileSystem">Tells which paths hold a file.</param>
    /// <param name="main">The main tree's root.</param>
    /// <param name="owed">The paths, of any run (<see cref="OwedPaths"/>).</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public static async Task<IReadOnlySet<string>> StandingAsync(IGitClient git, IFileSystem fileSystem, string main, IEnumerable<string> owed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);

        var asked = owed.Distinct(StringComparer.Ordinal).ToList();
        var tree = await TreeOfAsync(git, fileSystem, main, asked, null, cancellationToken).ConfigureAwait(false);
        var ignored = await tree.FindIgnoredAsync(main, [.. asked.Where(path => !UnfollowedFiles.IsBelowLink(fileSystem, main, path))], cancellationToken).ConfigureAwait(false);

        return await DifferingAsync(git, fileSystem, main, [.. asked.Where(path => !ignored.Contains(path))], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Every path <paramref name="status"/> names - both of a rename's - each once: each change status says the tree holds, staged or not.</summary>
    /// <param name="status">The main tree's status, as <see cref="IGitClient.ReadStatusAsync(string, CancellationToken)"/> reads it.</param>
    public static IReadOnlySet<string> DifferingOf(IEnumerable<GitStatusEntry> status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return GitName.PathsOf(status.SelectMany(entry => entry.Paths));
    }

    /// <summary>
    /// Every path a fold's plan writes in the main tree, each once, with what it does to it: written, merged - the arm
    /// registry among them - removed, and each registry file its rows change, a path named twice taking the first.
    /// </summary>
    private static IEnumerable<(string Path, string What)> PathsOf(AgentPlanned planned)
        => planned.Written.Select(path => (path, "written"))
            .Concat(planned.Merged.Concat(planned.ArmRegistry is { } arms ? [arms] : []).Select(path => (path, "merged")))
            .Concat(planned.Deleted.Select(path => (path, "deleted")))
            .Concat(planned.Registries.Select(path => (path, "registry")))
            .DistinctBy(change => change.path, StringComparer.Ordinal);

    /// <summary>The entry <paramref name="id"/>, which must stand <paramref name="state"/>.</summary>
    /// <exception cref="HarnessException">It does not: the engine's fault (<see cref="HarnessExit.InternalError"/>).</exception>
    private static FlowFoldEntry Standing(FlowFoldLedgerFile? ledger, string id, string state)
        => ledger?.Of(id) is { RecordsWrite: true } entry && entry.State == state
            ? entry
            : throw new HarnessException(HarnessExit.InternalError, $"the run's ledger of its folds holds no fold '{id}' standing {state} whose verb records its write");

    /// <summary>That <paramref name="tree"/> is still held: what a fold's write records, it records under the lock it was made under.</summary>
    /// <exception cref="InvalidOperationException">It was let go.</exception>
    private static void Held(MachineWideHold tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        if (tree.Released)
        {
            throw new InvalidOperationException("a fold's write is recorded under the main tree's lock it was made under, and the hold it was given was let go");
        }
    }

    /// <summary>Each of <paramref name="paths"/> as the fold found it: it wrote nothing there.</summary>
    private static IReadOnlyList<FlowFoldPath> Found(IReadOnlyList<FlowFoldPath> paths)
        => [.. paths.Select(path => Left(path, path.Before))];

    /// <summary>Each of <paramref name="paths"/> with what the main tree holds there now - its caller holding the tree's lock - and whether that is not what it held before.</summary>
    private async Task<IReadOnlyList<FlowFoldPath>> HeldAsync(string main, IReadOnlyList<FlowFoldPath> paths)
    {
        var held = new List<FlowFoldPath>();

        foreach (var path in paths)
        {
            held.Add(Left(path, await FileContentHash.OfFileAsync(fileSystem, Path.Combine(main, path.Path), CancellationToken.None).ConfigureAwait(false)));
        }

        return held;
    }

    /// <summary><paramref name="path"/> settled as holding <paramref name="digest"/>, and whether that is not what it held before.</summary>
    private static FlowFoldPath Left(FlowFoldPath path, string? digest)
        => path with { Left = digest, Changed = !string.Equals(digest, path.Before, StringComparison.Ordinal) };

    /// <summary>Writes <paramref name="entry"/> over the one of its id, inside the run's own section.</summary>
    private void Replace(OrchestratorLayout layout, FlowFoldEntry entry) => store.UpdateFolds(layout, _ => new FlowFoldChange(Folds: [entry]));
}

/// <summary>A fold of a run the main tree holds in part, its write ended part way (<see cref="FoldLedger.PartWayAsync(IGitClient, OrchestratorLayout, string, CancellationToken)"/>).</summary>
/// <param name="Run">The run.</param>
/// <param name="Fold">The fold.</param>
/// <param name="Written">Each of its paths the main tree holds as it left it, otherwise than before it.</param>
/// <param name="Unwritten">Each it holds as before it.</param>
public sealed record FlowFoldPartWay(OrchestratorLayout Run, FlowFoldEntry Fold, IReadOnlyList<string> Written, IReadOnlyList<string> Unwritten)
{
    /// <summary>The fold, and what of it is not there, as a refusal names it.</summary>
    public string Said
        => $"fold '{Fold.Id}' of agent '{Fold.Agent}' of run '{Run.Name}', whose write ended part way: {Names.All(Unwritten)} {(Unwritten.Count == 1 ? "stands" : "stand")} as before it";

    /// <summary>How it is made whole, or taken back.</summary>
    public string Ends
        => $"resume-orchestrator {Run.Name} goes on with the run, which folds the rest; to take the fold back instead, put {Names.All(Written)} back as before it";
}
