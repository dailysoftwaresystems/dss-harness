using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>Creating, deleting and listing orchestrators.</summary>
public interface IOrchestratorService : IUseCase
{
    /// <summary>
    /// Creates an orchestrator: its directory under <c>.orchestrators</c>, its record, its logs, work and plans
    /// directories, and the directory its agents are kept in. Run again for one that exists, it changes only the limit
    /// and the session, and refuses a model other than the one it was created for.
    /// </summary>
    /// <param name="startDirectory">A directory in the repository.</param>
    /// <param name="name">The orchestrator's name, held to the worktree name rule.</param>
    /// <param name="model">The model the orchestrating session runs on.</param>
    /// <param name="parallel">The most agents with a worktree at once; <see cref="OrchestratorRecord.DefaultParallel"/> for a new one where none is given.</param>
    /// <param name="session">The orchestrating session's Claude session id, where it is known.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<CommandOutcome> CreateAsync(string startDirectory, string name, string model, int? parallel, string? session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an orchestrator, once none of its agents whose work is folded is live or closed and no worktree of theirs is
    /// left below its directory under the worktrees root; an agent that only reads holds nothing but records and its tree,
    /// which is removed as deleting the agent removes it, nothing folded, and goes with it whatever its state. The evidence,
    /// transcripts, steps and sessions its agents kept - each agent's, of either kind, deleted or not - and the run's own
    /// steps and report go with it only with <paramref name="deleteEvidence"/>.
    /// </summary>
    /// <param name="startDirectory">A directory in the repository.</param>
    /// <param name="name">The orchestrator's name.</param>
    /// <param name="deleteEvidence">Whether the evidence, transcripts, steps and sessions its agents kept, and the run's own steps and report, may go with it.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<CommandOutcome> DeleteAsync(string startDirectory, string name, bool deleteEvidence, CancellationToken cancellationToken = default);

    /// <summary>Lists the orchestrators, or the one named, with their agents and where each stands; a run's own lines from <c>flow.json</c> and <c>steps.jsonl</c> beside them.</summary>
    /// <param name="startDirectory">A directory in the repository.</param>
    /// <param name="name">The orchestrator to list, or null for all of them.</param>
    /// <param name="steps">Whether to list each step instance of a run, with its state, its visit, its attempt, its agent and its own directory.</param>
    /// <param name="questions">Whether to list every question a run raised and what became of it.</param>
    /// <param name="json">Whether to answer with one JSON document rather than lines.</param>
    /// <param name="cancellationToken">Stops it.</param>
    Task<CommandOutcome> ListAsync(string startDirectory, string? name, bool steps, bool questions, bool json, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates an orchestrator, as the request says: the answer carries <see cref="OrchestratorCreated"/> facts, and the
    /// request may ask that a record of that name being taken refuses it, which a run's start of its own record does.
    /// </summary>
    Task<UseCaseResult<OrchestratorCreated>> CreateAsync(OrchestratorCreateRequest request, CancellationToken cancellationToken = default);

    /// <summary>Deletes an orchestrator, as the request says: the answer carries <see cref="OrchestratorDeleted"/> facts.</summary>
    Task<UseCaseResult<OrchestratorDeleted>> DeleteAsync(OrchestratorDeleteRequest request, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IOrchestratorService"/>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="gitClient">Asks git whether the orchestrators directory is ignored.</param>
/// <param name="fileSystem">Makes and removes the orchestrator's directories.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Where the worktree inspection says what it saw.</param>
/// <param name="worktrees">The worktrees there are, for the listing.</param>
/// <param name="hostCopies">Reads which copies hosts keep of the trees of its agents that only read, before anything of a deletion is written.</param>
/// <param name="store">The records.</param>
/// <param name="log">The logs.</param>
/// <param name="sessions">Ends what an orchestrator's steps left running once their starter has gone - a contained child's session, a leg's process group - in every command over it, once every refusal it gives has passed, right before its first write.</param>
/// <param name="identity">How the liveness of a run's engine is told, through the run's one owner of it (<see cref="Flow.FlowRunOwner"/>).</param>
/// <param name="clock">When an orchestrator is created.</param>
public sealed class OrchestratorService(
    IHarnessContextLoader contextLoader,
    IGitClient gitClient,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IHarnessOutput output,
    IWorktreeService worktrees,
    IHostCopyRemover hostCopies,
    OrchestrationStore store,
    OrchestrationLog log,
    ChildSessions sessions,
    Execution.IProcessIdentity identity,
    TimeProvider clock) : IOrchestratorService
{
    private readonly AgentsWork _work = new(fileSystem, gitClient, store, identity);

    /// <summary>The command that creates one.</summary>
    public const string CreateCommand = "create-orchestrator";

    /// <summary>The command that deletes one.</summary>
    public const string DeleteCommand = "delete-orchestrator";

    /// <summary>The command that lists them.</summary>
    public const string ListCommand = "list-orchestrator";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly IWorktreeService _worktrees = worktrees;
    private readonly IHostCopyRemover _hostCopies = hostCopies;
    private readonly OrchestrationStore _store = store;
    private readonly OrchestrationLog _log = log;
    private readonly ChildSessions _sessions = sessions;
    private readonly Flow.FlowRunOwner _owner = new(store, identity, clock);
    private readonly TimeProvider _clock = clock;

    public Task<CommandOutcome> CreateAsync(
        string startDirectory,
        string name,
        string model,
        int? parallel,
        string? session,
        CancellationToken cancellationToken = default)
        => CreateAsync(startDirectory, name, model, parallel, session, mustBeNew: false, cancellationToken);

    /// <summary>
    /// Creates an orchestrator, or - where one of that name is there and <paramref name="mustBeNew"/> is not asked -
    /// changes its limit and its session; where it is asked, a name that is taken is refused, naming its record, and
    /// nothing is changed.
    /// </summary>
    private async Task<CommandOutcome> CreateAsync(
        string startDirectory,
        string name,
        string model,
        int? parallel,
        string? session,
        bool mustBeNew,
        CancellationToken cancellationToken)
    {
        if ((OrchestrationRules.NameProblem(name)
            ?? OrchestrationRules.ModelProblem(model)
            ?? OrchestrationRules.SessionProblem(session)
            ?? OrchestrationRules.ParallelProblem(parallel)) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = context.Layout;

        if (!WorktreeName.Validate(name, context.Config.Worktrees.MaxNameLength).TryGetName(out _, out var length))
        {
            return CommandOutcome.Usage(length);
        }

        var orchestrator = OrchestratorLayout.Of(layout, name);

        // Everything an orchestrator keeps is machine-local: a record, a log, a transcript committed by `git add -A` would
        // travel to every clone. init keeps the directory in git and everything made in it out.
        if (await SlotIgnored.RefusalAsync(_gitClient, layout.MainCheckoutRoot, orchestrator.RelativeRecordFile, $"what orchestrator '{name}' keeps", cancellationToken).ConfigureAwait(false) is { } unignored)
        {
            return CommandOutcome.Refused($"{unignored} Nothing was created.");
        }

        var group = WorktreeAddress.Plain(name).PathUnder(layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root));
        var now = _clock.GetUtcNow();

        return _store.Exclusively(orchestrator, () =>
        {
            // The one entry order of a command that sweeps (ChildSessions): the record read, the name's owner asked - which
            // reads the mark of a deletion begun beside it - and every refusal the command gives returned, and only then what
            // its steps left running once their starter has gone swept, so every refusal's "Nothing was changed." holds; and
            // before anything else of the orchestrator is read or written.
            var existing = _store.ReadOrchestrator(orchestrator);

            if (existing is not null)
            {
                // Decided under the same hold as the creation, so no other command can take the name between the two, by the
                // one owner of a name a run holds (OrchestrationStore.NameTaken): one whose deletion has begun is refused
                // whether or not it must be new - its record is not written again, the mark of its deletion beside it
                // (agent.json.deleting), removed after it, and only the deletion run again finishes it.
                if (_store.NameTaken(orchestrator) is { } owned && (mustBeNew || owned.Going))
                {
                    return CommandOutcome.Refused(owned.Refusal);
                }

                if (ModelRefusal(existing, model) is { } otherModel)
                {
                    return CommandOutcome.Refused(otherModel);
                }

                _ = _sessions.SweepAsync(orchestrator, CreateCommand).GetAwaiter().GetResult();
                return Change(orchestrator, existing, parallel, session);
            }

            // Plain worktrees and orchestrators share the names under the root: the directory named for this one is
            // where its agents' worktrees are made.
            if (_fileSystem.IsDirectoryOrUnlooked(group) && (WorktreeInspector.HoldsOwnGit(_fileSystem, group) || !_fileSystem.IsEmpty(group)))
            {
                return CommandOutcome.Refused(
                    $"'{group}' is {(WorktreeInspector.HoldsOwnGit(_fileSystem, group) ? "a worktree" : "a directory holding files no orchestrator made")}, and "
                    + $"an orchestrator's agents' worktrees are made there: delete it, or name the orchestrator otherwise. Nothing was created.");
            }

            _ = _sessions.SweepAsync(orchestrator, CreateCommand).GetAwaiter().GetResult();

            // A folder that holds the mark an old orchestrator's deletion left, and no record - none was read above, under
            // this hold - is the new one's once the mark is gone: a new orchestrator's folder never holds another's mark.
            _store.RemoveLeftMark(orchestrator);

            var record = new OrchestratorRecord
            {
                Kind = OrchestratorRecord.KindName,
                Name = name,
                Model = model,
                CreatedAt = now,
                Parallel = parallel ?? OrchestratorRecord.DefaultParallel,
                Session = session,
            };

            foreach (var directory in new[] { orchestrator.LogsDirectory, orchestrator.WorkRoot, orchestrator.OwnPlansDirectory, orchestrator.AgentsDirectory, orchestrator.TempDirectory, orchestrator.ArtifactsDirectory })
            {
                _fileSystem.CreateDirectory(directory);
            }

            _store.WriteOrchestrator(orchestrator, record);

            var outcome = CommandOutcome.Ok(
                $"created orchestrator '{name}'",
                [$"record {orchestrator.RecordFile}", $"plans {orchestrator.OwnPlansDirectory}", $"at most {ReportText.Counted(record.Parallel, "agent")} with a worktree at once"])
                with { Facts = new OrchestratorCreated(name, Existed: false, record.Parallel, session) };

            return _log.Record(orchestrator, name, CreateCommand, outcome);
        });
    }

    /// <summary>
    /// The refusal of running create-orchestrator again for another model than the one it was created for, or null where
    /// <paramref name="model"/> is that one: asked before the command sweeps, as every refusal of it is.
    /// </summary>
    private static string? ModelRefusal(OrchestratorRecord existing, string model)
        => string.Equals(existing.Model, model, StringComparison.Ordinal)
            ? null
            : $"Orchestrator '{existing.Name}' was created for model '{existing.Model}', not '{model}'. Run again with --model {existing.Model}, "
                + "which changes only its limit and its session. Nothing was changed.";

    /// <summary>What running create-orchestrator again for its own model does: changes the limit and the session, and nothing else.</summary>
    private CommandOutcome Change(OrchestratorLayout orchestrator, OrchestratorRecord existing, int? parallel, string? session)
    {
        var changed = existing with { Parallel = parallel ?? existing.Parallel, Session = session ?? existing.Session };

        if (changed == existing)
        {
            return CommandOutcome.Ok($"orchestrator '{existing.Name}' is already as asked", [$"record {orchestrator.RecordFile}"])
                with { Facts = new OrchestratorCreated(existing.Name, Existed: true, changed.Parallel, changed.Session) };
        }

        _store.WriteOrchestrator(orchestrator, changed);

        var said = new List<string>();

        if (changed.Parallel != existing.Parallel)
        {
            said.Add($"allows at most {ReportText.Counted(changed.Parallel, "agent")} with a worktree at once, where it allowed {existing.Parallel}");
        }

        if (changed.Session != existing.Session)
        {
            said.Add($"records session {changed.Session}");
        }

        return _log.Record(orchestrator, existing.Name, CreateCommand, CommandOutcome.Ok($"orchestrator '{existing.Name}' now {ReportText.Clauses(said, "and")}", [$"record {orchestrator.RecordFile}"])
            with { Facts = new OrchestratorCreated(existing.Name, Existed: true, changed.Parallel, changed.Session) });
    }

    public async Task<CommandOutcome> DeleteAsync(
        string startDirectory,
        string name,
        bool deleteEvidence,
        CancellationToken cancellationToken = default)
    {
        if (OrchestrationRules.NameProblem(name) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = context.Layout;
        var orchestrator = OrchestratorLayout.Of(layout, name);
        var worktreesDirectory = layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);
        var group = WorktreeAddress.Plain(name).PathUnder(worktreesDirectory);

        // The orchestrator's own directory, asked at its name before anything is read, marked or swept through it - a first
        // deletion and one run again over its mark alike: what a link there leads to is none of the orchestrator's, wherever
        // it leads, another orchestrator's directory among it.
        if (WorktreeInspector.IsLinkAt(_fileSystem, orchestrator.Directory))
        {
            return CommandOutcome.Refused(
                $"Orchestrator '{name}' was not deleted: '{orchestrator.Directory}', its directory, is {WorktreeInspector.SaidLink(_fileSystem, orchestrator.Directory)}, and nothing a link leads to is taken for its own. "
                + "Nothing was changed; removing the link itself takes the name away, and nothing it leads to.");
        }

        // What a link there leads to is another name's, another orchestrator's agents' worktrees among it: asked before
        // anything below it is.
        if (WorktreeInspector.IsLinkAt(_fileSystem, group))
        {
            return CommandOutcome.Refused(
                $"Orchestrator '{name}' was not deleted: '{group}', the directory of its agents' worktrees, is {WorktreeInspector.SaidLink(_fileSystem, group)}, and nothing a link leads to is taken for its own. "
                + $"Nothing was changed; '{ToolPackage.Command} {WorktreeService.DeleteCommand} {name} --force' removes the link alone.");
        }

        // git's list of worktrees, asked before the orchestrator is held: what is below its directory under the root. A list
        // git cannot give is raised, never read as no worktree below.
        var below = _fileSystem.IsDirectoryOrUnlooked(group)
            ? await new WorktreeInspector(_gitClient, _fileSystem, _platform, _output).FindWorktreesBelowAsync(layout.MainCheckoutRoot, worktreesDirectory, group, orchestrators: true, cancellationToken).ConfigureAwait(false)
            : WorktreesBelow.None;

        // Decided and done with no other command deciding about this orchestrator meanwhile: an agent made beside this
        // deletion would be made into a directory being removed. Inside the repository's one section too, taken before
        // the orchestrator's own - as a session's claim of a run takes it - so no claim comes between the look at the
        // run's owner and the run's removal: a session never goes on over records being deleted.
        // Whether the evidence goes, as the deletion decided it: this one's --delete-evidence, or what a deletion that began and
        // stopped part way decided, kept with its mark (OrchestratorDeletion.Evidence) - the facts say it.
        var evidenceGoes = deleteEvidence;

        // When the run was made, which names the folder what its agents downloaded is kept in.
        DateTimeOffset? made = null;

        // The copies hosts keep and git's records of its worktrees, read once for every reader whose tree goes, however many, and
        // again only once written since - save that each removal reads the copies' record once it holds those it takes.
        var records = new RemovalRecords();
        var outcome = _store.AcrossRuns(layout, () => _store.Exclusively(orchestrator, () =>
        {
            // A folder that stands empty is what a deletion that could not take it left (OrchestrationStore.LeftEmpty): no
            // orchestrator and no run, removed below once no live engine owns the name; any other without a record is none.
            var record = _store.ReadOrchestrator(orchestrator);
            var recorded = record is not null;
            var leftEmpty = !recorded && _store.LeftEmpty(orchestrator.Directory);

            if (!recorded && !leftEmpty)
            {
                return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(name));
            }

            // The mark of a deletion begun, read once, before anything is asked or changed: tied to the record that stands, or
            // - in a folder left empty, where none stands - the mark of the deletion being finished. One this process could
            // not read at all fails here, as the record's read does above, and nothing has changed.
            var begun = _store.DeletionMark(orchestrator, record);
            made = record?.CreatedAt ?? begun?.Mark?.RecordCreatedAt;

            // What its steps left running once their starter has gone is swept by the one entry order of a command that
            // sweeps (ChildSessions): once every refusal the deletion gives has passed, right before the removal (Swept), so
            // every refusal's "Nothing was changed." holds.

            // A run's engine that is live owns the run: only it records what its steps left running, and the deletion
            // does not take the run from under it. Whether it is live is the run's one owner's to tell; an owner whose
            // engine has gone - a crash, stop-orchestrator --now - goes with the run.
            if (_owner.Live(orchestrator) is { } held)
            {
                return Refused(
                    $"Orchestrator '{name}' was not deleted: a live engine owns the run ({_owner.Named(held)}). "
                    + $"{OrchestrationReports.Line(Flow.FlowService.PauseCommand, name)} pauses it and "
                    + $"{OrchestrationReports.Line(Flow.FlowService.StopCommand, name)} ends it, and once the engine is gone the run can be deleted. Nothing was changed.");
            }

            // What such a folder holds is the mark of the deletion being finished, where it holds one that reads - no record
            // stands to tie it to: what it decided of the evidence is what went. One there that does not read is said, as the
            // finish beside a record says it.
            if (leftEmpty)
            {
                evidenceGoes = begun?.EvidenceGoes(deleteEvidence) ?? deleteEvidence;
                return RemoveLeft(orchestrator, name, begun?.Unread, deleteEvidence);
            }

            var agents = _store.Agents(orchestrator);

            // A deletion that began here and stopped part way put its mark down (OrchestrationStore.MarkDeleting) once it had
            // passed every refusal, before anything went: what it decided stands, and the removal is finished, nothing asked
            // again - the trees of its live agents that only read included, there or gone already, whatever else stands there,
            // which that deletion refused before its mark.
            if (begun is { Mark: not null })
            {
                evidenceGoes = begun.EvidenceGoes(deleteEvidence);

                var reading = OrchestrationRules.TreesBelow(name, agents, below.Worktrees).Readers;

                if (CopiesUnread(reading) is { } untold)
                {
                    return CommandOutcome.Failed(
                        untold.Code,
                        $"Orchestrator '{name}' is not deleted yet: {untold.Why} Its record is kept, so "
                        + $"{OrchestrationReports.Line(DeleteCommand, name, evidenceGoes ? "--delete-evidence" : string.Empty)} run again finishes it.");
                }

                if (Swept() is { } heldByThis)
                {
                    return Refused(heldByThis);
                }

                return Removed(orchestrator, record!, name, evidenceGoes, reading, layout.MainCheckoutRoot, worktreesDirectory, records, trees => CommandOutcome.Ok(
                    $"deleted orchestrator '{name}'",
                    [.. trees, $"removed {orchestrator.Directory}, whose deletion had begun and stopped part way"]));
            }

            // A mark there that does not read is a deletion begun all the same, but neither whose it is nor what it decided
            // can be told: its finish asks every refusal a first deletion asks - one that began passed them before its mark
            // went down, so it passes them again, and a run that stands is never removed over a mark nothing can read - and
            // this one's flag decides the evidence, under the same guard; the finish says the mark did not read, and each
            // refusal the way on past the mark (Refused).

            // A folder with no record names no agent - a crash or a full disk between the folder and its record left it, or a
            // step whose agent was never made - so it stands in no way: what it keeps is asked below with every agent's, and it goes
            // with the orchestrator, said. A record that is there and does not read stays refused.
            if (agents.FirstOrDefault(agent => agent is { Record: null, Unrecorded: false }) is { } unreadable)
            {
                return Refused(
                    $"Orchestrator '{name}' was not deleted: what its agent '{unreadable.Name}' is cannot be told - {ReportText.Sentence(unreadable.Problem!)} "
                    + "Nothing was changed.");
            }

            // An agent that only reads holds nothing but records and its tree, scratch nothing folds: it does not stand in
            // the way, and goes with the orchestrator, its tree removed below. What it kept of the steps that ran as it and
            // of its sessions is counted below with every agent's, under the guard --delete-evidence gives. What git lists
            // below is refused on its own below, so the open agents are asked of the records alone.
            var open = OrchestrationRules.OpenAgents(name, agents, []);

            if (open.Count > 0)
            {
                return Refused(
                    $"Orchestrator '{name}' was not deleted: its agent(s) {string.Join(", ", open.Select(agent => $"'{agent}'"))} are not deleted yet. "
                    + $"Delete each with {OrchestrationReports.DeleteAgentLine(name, "<agent>")}. Nothing was changed.");
            }

            // Its live agents that only read, whose trees go with it, there below or gone already; every other tree below is refused.
            var (readers, left) = OrchestrationRules.TreesBelow(name, agents, below.Worktrees);

            if (left.Count > 0)
            {
                return Refused(
                    $"Orchestrator '{name}' was not deleted: worktrees are left below '{group}' - {Names.Line(left, "git worktree list")}. Delete each with "
                    + $"{OrchestrationReports.Line(WorktreeService.DeleteCommand, "<address>")} first. Nothing was changed.");
            }

            // A worktree git records elsewhere, as after the checkout was moved by hand, holds its work still.
            if (below.Moved.Count > 0)
            {
                return Refused($"Orchestrator '{name}' was not deleted: {below.SaidMoved(layout.MainCheckoutRoot)}. Nothing was changed.");
            }

            // Nothing here can tell what such a directory holds, whatever it is named: it is a person's to look in and delete.
            if (below.Unrecorded.Count > 0)
            {
                return Refused(
                    $"Orchestrator '{name}' was not deleted: {WorktreeInspector.SaidUnrecorded(below.Unrecorded)}. Nothing was changed.");
            }

            var kept = Kept(agents);

            if (kept.Any && !deleteEvidence)
            {
                return Refused(KeptRefusal(kept));
            }

            // A read of the run's codebase graph - query-codebase-graph - holds it until its answer is made, and names itself
            // inside the section this one is in: none begins between this look and the removal.
            if (_store.GraphInUse(orchestrator))
            {
                return Refused(
                    $"Orchestrator '{name}' was not deleted: another command reads its codebase graph in '{orchestrator.GraphDirectory}'. Run this again once that has ended. Nothing was changed.");
            }

            // The records of its steps' children that its sweep would leave as they are, nothing they name ever ended from
            // here - one that does not read, one whose owner is another system's or machine's, one this system ends nothing
            // of - are read without acting before any session is ended (ChildSessions.Leaving), and go only with
            // --delete-evidence, as everything else the run keeps does: a refusal over one leaves everything as it was.
            var leaving = _sessions.Leaving(orchestrator);

            if (leaving.Count > 0 && !deleteEvidence)
            {
                return Refused(LeftRefusal(leaving));
            }

            if (CopiesUnread(readers) is { } unread)
            {
                return Refused($"Orchestrator '{name}' was not deleted: {unread.Why} Nothing was changed.", unread.Code);
            }

            if (Swept() is { } holding)
            {
                return Refused(holding);
            }

            return Removed(orchestrator, record!, name, deleteEvidence, readers, layout.MainCheckoutRoot, worktreesDirectory, records, trees =>
            {
                // Every agent left is deleted, or only reads and was not, or is a folder no record names: each is counted as what it is.
                var deleted = agents.Count(agent => agent.Record is { State: AgentStates.Deleted });
                var unrecorded = agents.Where(agent => agent.Unrecorded).Select(agent => $"'{agent.Name}'").ToList();
                var reading = agents.Count - deleted - unrecorded.Count;
                string[] went =
                [
                    .. deleted == 0 ? [] : new[] { ReportText.Counted(deleted, "deleted agent") },
                    .. reading == 0 ? [] : new[] { $"{ReportText.Counted(reading, "agent")} that only read, not deleted" },
                ];

                return CommandOutcome.Ok(
                    $"deleted orchestrator '{name}'",
                    [
                        .. trees,
                        begun?.Unread is not { } unread
                            ? $"removed {orchestrator.Directory}"
                            : $"removed {orchestrator.Directory}, whose deletion had begun and stopped part way - {MarkUnread(orchestrator, unread, deleteEvidence)}",
                        .. went.Length == 0 ? [] : new[] { $"with the history of {ReportText.Listed(went, "and")}" },
                        .. unrecorded.Count == 0 ? [] : new[] { $"and {ReportText.Counted(unrecorded.Count, "agent folder")} with no record of an agent: {string.Join(", ", unrecorded)}" },
                        .. kept.Any ? new[] { $"and {kept.Said()}" } : [],
                        .. leaving.Count == 0 ? [] : new[] { LeftWent(leaving) },
                    ]);
            });

            // What its steps left running once their starter has gone, swept right before the removal, inside the section, once
            // every refusal the deletion gives has passed: a record whose owner has gone is swept with the rest, and one kept
            // because its session holds this very process would go with the orchestrator's directory, and what it holds run
            // on with nothing left to end it - the deletion is refused, for one run from outside it; null where none is kept.
            // A folder left empty holds no step's directory, so its removal has nothing to sweep. A record that cannot be
            // removed is said to go with the directory when the deletion removes it - or, where the sweep keeps one that holds
            // this very process and the deletion is refused over a run no deletion began, to wait for the next command over
            // the run; over a mark down only the deletion run again removes it, so it goes with the directory then
            // (ChildSessions.SweepDeletingAsync).
            string? Swept()
                => _sessions.SweepDeletingAsync(orchestrator, DeleteCommand, markDown: begun is not null).GetAwaiter().GetResult()
                    .Refusal($"Orchestrator '{name}' was not deleted", "its record would go with the orchestrator, leaving what it holds running with nothing left to end it", DeleteCommand);

            // Which copies hosts keep of each reader's tree, read before anything goes - the mark of the deletion too - as
            // deleting the agent reads them (AgentService.HostCopiesOf): where they cannot be told, its tree would go and leave
            // them, so nothing does. The first that cannot be, and why, in the code of what was met; null where each can.
            (int Code, string Why)? CopiesUnread(IReadOnlyList<AgentRecord> reading)
            {
                foreach (var reader in reading)
                {
                    if (AgentService.HostCopiesOf(_hostCopies, context, reader, WorktreeAddress.Nested(name, reader.Name).PathUnder(worktreesDirectory), records).Unread is { } met)
                    {
                        return (met.ExitCode, $"which copies hosts keep of the tree of its agent '{reader.Name}', which only reads, cannot be told - {ReportText.Sentence(met.Message)}");
                    }
                }

                return null;
            }

            // A refusal of this deletion, or what it met before it changed anything, in its code: over a mark that does not
            // read, beside a record that reads, with the way on past it, which every other command reads as a deletion begun
            // (OrchestratorService.MarkUnreadRefusal).
            CommandOutcome Refused(string refusal, int code = HarnessExit.Refused)
                => CommandOutcome.Failed(code, recorded && begun?.Unread is { } markUnread ? MarkUnreadRefusal(orchestrator, refusal, markUnread) : refusal);
        }));

        if (!outcome.Succeeded)
        {
            return outcome;
        }

        // What the orchestrator keeps that --delete-evidence guards, each agent's and the run's own: what a deletion asks the
        // flag for - a first one, and the finish of one whose mark does not read, which asks what a first one asks.
        KeptFiles Kept(IReadOnlyList<AgentEntry> agents)
        {
            // What an agent kept is its evidence and its Claude transcripts, and the steps that ran as it and its
            // conversations with an API client - a step's stored stream is its transcript - whatever its kind and state.
            var kept = agents
                .Select(agent => AgentKept.Of(_fileSystem, orchestrator, agent.Place))
                .Where(agent => agent.Any)
                .ToList();

            // A run's own records are kept records as its agents' evidence and transcripts are: the steps under the
            // run, the steps and the sessions inside each agent's directory - a deleted agent's included, since its
            // directory stays - and the report; never what a step's children lead (AgentKept.StepFiles), which the sweep reads - what it
            // would leave of those is asked apart (ChildSessions.Leaving). A deleted agent's are counted above where its directory still names
            // it; the run's own steps and its report are counted here, apart from its agents'.
            // Told by whether the run's state is there, never by what it says: a run whose records this build refuses to read
            // is deleted all the same.
            if (_fileSystem.KindOf(orchestrator.FlowFile) != PathKind.None)
            {
                var report = (_fileSystem.KindOf(orchestrator.ReportFile) == PathKind.File ? 1 : 0)
                    + (_fileSystem.KindOf(orchestrator.ReportJsonFile) == PathKind.File ? 1 : 0);
                var steps = AgentKept.StepFiles(_fileSystem, orchestrator.StepsDirectory);

                return new(steps > 0 || report > 0 ? new RunKept(steps, report) : null, kept);
            }

            return new(Run: null, kept);
        }

        string KeptRefusal(KeptFiles kept)
            => $"Orchestrator '{name}' was not deleted, because it keeps {kept.Said()}. "
                + "Copy out what you need, or pass --delete-evidence to delete them with it. Nothing was changed.";

        // The records its sweep would leave, each named with what leaves it (ChildSessions.Leaving): what they keep is what a
        // person looks into, and only --delete-evidence lets them go.
        string LeftRefusal(IReadOnlyList<LeftChildRecord> left)
            => $"Orchestrator '{name}' was not deleted, because its steps keep {LeftCounted(left)} that its sweep leaves untouched: "
                + $"{LeftChildRecord.Named(left)}. Pass --delete-evidence to delete each with the orchestrator. Nothing was changed.";

        // What went with the orchestrator under --delete-evidence of what its sweep left, each by its path.
        static string LeftWent(IReadOnlyList<LeftChildRecord> left)
            => $"and {LeftCounted(left)} its sweep left untouched: {string.Join(", ", left.Select(record => $"'{record.File}'"))}";

        static string LeftCounted(IReadOnlyList<LeftChildRecord> left)
            => $"{ReportText.Counted(left.Count, "record")} of a step's child's session or process group";

        // The copies of commits a run's steps make in its directory - a sweep's, on the bytes an item's fold landed as - are
        // repositories of their own whose commits a ref of the main checkout's keeps alive: one a run cut off before taking it away left has gone with the
        // run's directory, and its ref is taken away with it - git's record of it, where an earlier version made it - by the one owner of a copy's removal. The orchestrator is
        // gone by then: a place the harness cannot look into met here is said beside its deletion, never in its stead.
        var facts = new OrchestratorDeleted(name, evidenceGoes);
        var tidied = new List<string>(outcome.Details ?? []);
        UntoldPathException? met = null;

        // A copy whose taking away stopped part way at such a place is said among the lines, the place beside them; the
        // first place met is the one said.
        try
        {
            var copies = await _worktrees.RemoveCopiesUnderAsync(layout.MainCheckoutRoot, orchestrator.Directory).ConfigureAwait(false);

            tidied.AddRange(copies.Lines);
            met = copies.Untold;

            // And what the legs its steps ran in such a copy left of it on hosts.
            tidied.AddRange(await _worktrees.RemoveCopiesOnHostsAsync(context, orchestrator.Directory, records, cancellationToken).ConfigureAwait(false));
            tidied.AddRange(RemoveEmptyGroup(group));

            // What the run's agents downloaded is left where it is, and named: a person may want it.
            if (made is { } at)
            {
                var downloads = RunDownloads.OfRun(layout.MainCheckoutRoot, name, at);

                try
                {
                    if (downloads.KeptAtDeletion(_fileSystem))
                    {
                        facts = facts with { DownloadsKept = downloads.Directory };
                        tidied.Add($"kept {downloads.Directory}, what its agents downloaded");
                    }
                }
                catch (Exception unread) when (KnownCauses.FileFailure(unread))
                {
                    facts = facts with { DownloadsKept = downloads.Directory };
                    tidied.Add($"kept {downloads.Directory}, what its agents downloaded, not looked into whole: {ReportText.Sentence(unread.Message)}");
                }
            }
        }
        catch (UntoldPathException untold)
        {
            met ??= untold;
        }

        var done = outcome with { Facts = facts };

        return met is null ? done with { Details = tidied } : KnownCauses.AfterWhole(done with { Details = tidied }, met);
    }

    /// <inheritdoc cref="IOrchestratorService.CreateAsync(OrchestratorCreateRequest, CancellationToken)"/>
    /// <remarks>
    /// Where the request's <see cref="OrchestratorCreateRequest.MustBeNew"/> is set, a name that is taken is refused
    /// (<see cref="HarnessExit.Refused"/>), naming its record, and nothing is changed: a run's start creating its own
    /// record never writes over one someone else made.
    /// </remarks>
    public async Task<UseCaseResult<OrchestratorCreated>> CreateAsync(OrchestratorCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<OrchestratorCreated>.From(
            await CreateAsync(request.StartDirectory, request.Name, request.Model, request.Parallel, request.Session, request.MustBeNew, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc cref="IOrchestratorService.DeleteAsync(OrchestratorDeleteRequest, CancellationToken)"/>
    public async Task<UseCaseResult<OrchestratorDeleted>> DeleteAsync(OrchestratorDeleteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return UseCaseResult<OrchestratorDeleted>.From(
            await DeleteAsync(request.StartDirectory, request.Name, request.DeleteEvidence, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The removal of the orchestrator <c>delete-orchestrator</c> decided on, answered. The mark of its deletion begun goes
    /// down first, beside its record (agent.json.deleting, removed after it; <see cref="OrchestrationStore.MarkDeleting"/>), once every refusal is passed and before
    /// anything goes, so from then on it reads as gone to every reader of its name (<see cref="OrchestrationStore.Gone"/>);
    /// then the trees of its live agents that only read go, each as deleting the agent removes it - the one owner of how such a
    /// tree goes (<see cref="AgentService.RemoveReadingTreeAsync"/>), one gone already too, so what a deletion stopped part way
    /// left of it, a copy a host keeps among it, is cleared or said by the one run again - each of them asked whatever stopped
    /// another, what each said kept, and the deletion ended once by the stop that ranks first (<see cref="Verdicts.OfARemoval"/>) -
    /// and then, only where none stopped, everything it keeps (<see cref="Remove"/>).
    /// What <paramref name="done"/> says where it is whole, each link that went as itself named after it; where it stopped part way, the stop in its own code, with the line
    /// that finishes it - its folder said to stand empty where its record went, else its record kept, so the deletion run
    /// again finishes it, nothing asked again where the mark went down.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="record">Its record, as the deletion read it.</param>
    /// <param name="name">Its name.</param>
    /// <param name="deleteEvidence">
    /// Whether the evidence goes, as the deletion decided it: kept with the mark, and said again in the line that finishes it.
    /// </param>
    /// <param name="readers">Its live agents that only read, as its records name them, the tree of each there or gone already.</param>
    /// <param name="mainCheckoutRoot">The main checkout, whose git the trees are removed in.</param>
    /// <param name="worktreesDirectory">The worktrees root, the trees' addresses under it.</param>
    /// <param name="records">
    /// The copies hosts keep and git's records of its worktrees, each read once for all the readers, and again once it was written
    /// since (<see cref="RemovalRecords"/>).
    /// </param>
    /// <param name="done">The answer of a removal made whole, given what the removal of the readers' trees said, said first.</param>
    private CommandOutcome Removed(
        OrchestratorLayout orchestrator,
        OrchestratorRecord record,
        string name,
        bool deleteEvidence,
        IReadOnlyList<AgentRecord> readers,
        string mainCheckoutRoot,
        string worktreesDirectory,
        RemovalRecords records,
        Func<IReadOnlyList<string>, CommandOutcome> done)
    {
        var finishing = OrchestrationReports.Line(DeleteCommand, name, deleteEvidence ? "--delete-evidence" : string.Empty);
        var trees = new List<string>();
        var metOnceDone = new List<Exception>();

        try
        {
            _store.MarkDeleting(orchestrator, record, deleteEvidence);
        }
        catch (Exception unmarked) when (KnownCauses.FileFailureOrUntoldPlace(unmarked))
        {
            var unwritten = KnownCauses.PartWay(unmarked, HarnessExit.Incomplete);
            return unwritten.Outcome($"Orchestrator '{name}' is not deleted yet: {ReportText.Sentence(unwritten.Why)} Its record is kept, so {finishing} run again finishes it.", []);
        }

        // Every one of them asked, whatever stopped another: a copy a sweep holds of one, or a host that is away, keeps no other's
        // tree, and what is left is named whole, once.
        var stops = readers.Select(TreeStop).OfType<(string Name, string Said, KnownCauses.PartWayOf Stop)>().ToList();

        if (stops.Count > 0)
        {
            // Ended by the one of them that ranks first, as a removal that leaves several copies is (Verdicts.OfARemoval): one a
            // place the walk could not see past stopped, in the code it ends in, the place carried on, before one that is incomplete.
            var first = Verdicts.OfARemoval([.. stops.Select(each => (Verdicts.OfACopyLeft(each.Stop.ExitCode), each.Stop.ExitCode))], interrupted: false).KeptAt!.Value;
            var others = stops.Where((_, at) => at != first).Select(each => $"'{each.Name}'").ToList();

            return stops[first].Stop.Outcome(
                $"Orchestrator '{name}' is not deleted yet: {stops[first].Said} "
                + (others.Count == 0 ? string.Empty : $"The removal of the {(others.Count == 1 ? "tree" : "trees")} of {string.Join(", ", others)} did not finish either, as the lines beneath say. ")
                + $"Its record is kept, the mark beside it ({OrchestratorLayout.DeletionMarkFileName}) saying it is being deleted, so "
                + $"{finishing} run again once that is dealt with finishes it.",
                [.. trees]);
        }

        var links = new List<string>();

        if (Remove(new HarnessLayout(mainCheckoutRoot, mainCheckoutRoot), orchestrator, out var emptied, links) is not { } stopped)
        {
            // Each link at its agents' directory, or at an agent's in it, named among what went: as itself, never what it led to.
            // What giving back the holds of a tree's removal met once the tree was gone is said beside the whole deletion, once.
            var whole = metOnceDone.Count == 0 ? done(trees) : KnownCauses.MetOnTheWayOut(done(trees), KnownCauses.Together(metOnceDone));
            return links.Count == 0
                ? whole
                : whole with { Details = [.. whole.Details ?? [], .. links.Select(link => $"removed '{link}', a link, as itself: nothing it leads to was listed or removed")] };
        }

        var partWay = KnownCauses.PartWay(stopped, HarnessExit.Incomplete);

        // Stopped once its record went - the last of all found by its name but the mark beside it (agent.json.deleting), removed
        // after it - its folder stands empty: no orchestrator,
        // which the deletion run again removes (RemoveLeft); before, its record is kept, and run again it finishes.
        return partWay.Outcome(
            $"Orchestrator '{name}' is not deleted yet: {ReportText.Sentence(partWay.Why)} "
            + (emptied
                ? $"Its folder '{orchestrator.Directory}' stands empty, holding no record, so {OrchestrationReports.Line(DeleteCommand, name)} run again removes it."
                : $"Its record is kept, so {finishing} run again finishes it."),
            [.. trees]);

        // What stops the deletion of the tree of one of them, its lines said with the rest, or null where nothing of it is left.
        (string Name, string Said, KnownCauses.PartWayOf Stop)? TreeStop(AgentRecord reader)
        {
            var address = WorktreeAddress.Nested(name, reader.Name);
            var tree = address.PathUnder(worktreesDirectory);

            try
            {
                var removal = AgentService.RemoveReadingTreeAsync(_worktrees, mainCheckoutRoot, reader, records: records).GetAwaiter().GetResult();

                // One of which nothing was left anywhere had nothing removed, so nothing is said of it.
                if (!removal.NothingLeft)
                {
                    trees.Add(AgentService.RemovalLine(removal, address));
                    trees.AddRange((removal.Outcome.Details ?? []).Select(detail => $"  {detail}"));
                }

                if (removal.MetOnceDone is { } met)
                {
                    metOnceDone.Add(met);
                }

                // A removal a place the walk could not see past stopped part way ends the deletion in the removal answer's own
                // code (13 where the place alone stopped it), the place carried on, whatever the directory's look answers - by
                // the one owner of the code a removal of an agent's tree ends a deletion with, as deleting the agent ends: the
                // orchestrator's words first, naming the tree, then the removal's own message, which says the stop and how to
                // finish it - so the stop's words that owner sets beside what is left are not said again. One that refused or
                // failed leaves the deletion incomplete, for the mark was written before it (AgentService.RemovalEnd): the run
                // reads as gone, and the deletion run again finishes it.
                // Said to be still there only where it was seen there (AgentService.TreeLeft).
                var (stands, left) = AgentService.TreeLeft(_fileSystem, tree, removal);

                if (AgentService.StoppedBy(removal, left is null ? [] : [left], begun: true, removal.Unforgotten) is not { } ended)
                {
                    return null;
                }

                // Each thing left beside what the removal itself answered, on a line of its tree's: the summary says one tree's
                // end alone, and the removal's words in it say none of them - so none is ever left unnamed.
                trees.AddRange(ended.Left.Select(clause => $"{WorktreeService.DeleteCommand} {address.Name}: {clause}"));

                return (reader.Name, Stays(stands, AgentService.RemovalUnfinished(removal) ? removal.Outcome.Message : ended.Stop.Why), ended.Stop);
            }
            catch (Exception met) when (AgentService.Unfinished(met))
            {
                // Raised once the mark was down, and the trees before it gone: said part way, beside what each of them said, as
                // deleting the agent says what its removal raises, and the rest asked all the same. Whether the tree stands is
                // looked at as for a removal that answered, so one gone is never said to be there in part; and one that could not
                // be looked at says why after what was raised, which says nothing of the look (AgentService.TreeLeft).
                var stop = KnownCauses.PartWay(met, HarnessExit.Incomplete);
                var (stands, left) = AgentService.TreeLeft(_fileSystem, tree, removal: null);
                var why = stands is null && left is not null ? $"{stop.Why.TrimEnd('.')}; {left}" : stop.Why;

                trees.Add($"{WorktreeService.DeleteCommand} {address.Name}: {why}");
                return (reader.Name, Stays(stands, why), stop);
            }

            // A tree seen gone is never said to stand, nor to be there in part: what stopped the deletion is what else is kept of it;
            // and one that could not be looked at is said to be neither.
            string Stays(bool? stands, string why)
                => $"the tree of its agent '{reader.Name}', which only reads, "
                    + (stands switch
                    {
                        true => $"is still at '{tree}'",
                        false => $"is gone from '{tree}', and what else is kept of it did not all go",
                        null => $"may still be at '{tree}', which could not be looked at",
                    })
                    + $" - {ReportText.Sentence(why)}";
        }
    }

    /// <summary>
    /// Removes everything the orchestrator keeps, every record last of all that is found by its name but the mark beside the
    /// orchestrator's (agent.json.deleting), removed after it - each agent's after
    /// everything else of that agent, the orchestrator's after its agents and after a run's owner, which sits beside its
    /// folder, and the mark of its deletion begun after the orchestrator's record - so that a removal stopped part way leaves only what still reads: the orchestrator is still there to delete
    /// again, each agent left is one whose record says what it is, and a folder emptied that could not be taken stands empty,
    /// which every reader of its name takes for what it is (<see cref="OrchestrationStore.LeftEmpty"/>) - never a directory
    /// nothing names. The mark of its deletion begun is down by then (<see cref="Removed"/>), so it reads as gone to every
    /// reader of its name, and a removal stopped part way leaves it so. A link at the agents' directory, or at an agent's in
    /// it, is no agent (<see cref="OrchestratorLayout.AgentPlacesIn"/>): it goes as itself, wherever it leads, and nothing it
    /// leads to is listed or removed, one put there while another agent went among them. What stopped it - a file failure, or a place the walk
    /// could not see past, for the deletion to end through the one owner of a stop part way
    /// (<see cref="KnownCauses.PartWay(Exception, int)"/>) - or null.
    /// </summary>
    /// <param name="layout">The repository, whose record of agents' work keeps what the run's folds owe a commit still.</param>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="emptied">Whether its record went, so that only its emptied folder can stand.</param>
    /// <param name="links">Each link that went as itself, for the answer to name.</param>
    private Exception? Remove(HarnessLayout layout, OrchestratorLayout orchestrator, out bool emptied, List<string> links)
    {
        emptied = false;

        try
        {
            // Its ledger goes with it: what it folded into the main checkout is agents' work until a commit takes it all the same.
            _work.Keep(layout, orchestrator, CancellationToken.None);

            foreach (var directory in _fileSystem.EnumerateDirectories(orchestrator.Directory).Where(directory => !Same(directory, orchestrator.AgentsDirectory)))
            {
                _fileSystem.DeleteDirectory(directory);
            }

            // The agents' directory, and each agent's in it, as the one listing of a run's agents asks each at its name: a link
            // there is no agent, wherever it leads, so it goes as itself and nothing it leads to is listed or removed. A look
            // that fails is raised, stopping the removal part way; a file there goes with the orchestrator's own, emptied next.
            var places = orchestrator.AgentPlacesIn(_fileSystem);

            foreach (var link in places.AllLinks)
            {
                _fileSystem.DeleteDirectory(link);
                links.Add(link);
            }

            // Each asked again right before it is emptied: a link put at one while another went is taken as itself too, never
            // emptied through.
            foreach (var agent in places.Agents)
            {
                if (agent.LinkNow(_fileSystem) is { } put)
                {
                    _fileSystem.DeleteDirectory(put);
                    links.Add(put);

                    if (Same(put, orchestrator.AgentsDirectory))
                    {
                        break;
                    }

                    continue;
                }

                EmptyKeepingRecordLast(agent.Directory, agent.RecordFile, mark: null);
                _fileSystem.DeleteDirectory(agent.Directory);
            }

            if (places.Directory is { } agents)
            {
                _fileSystem.DeleteDirectory(agents);
            }

            // The owner file sits beside the directory, not in it: a run's goes with the run, before its record.
            _store.RemoveOwner(orchestrator);
            EmptyKeepingRecordLast(orchestrator.Directory, orchestrator.RecordFile, orchestrator.DeletionMarkFile);
            emptied = true;

            // The mark after the record, the last of all: a stop between leaves a folder holding nothing but the mark, which
            // stands empty to every reader of its name (OrchestrationStore.LeftEmpty).
            FileHolds.RemoveRecord(_fileSystem, orchestrator.DeletionMarkFile);
            _fileSystem.DeleteDirectory(orchestrator.Directory);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return ex;
        }
    }

    /// <summary>
    /// <c>delete-orchestrator</c> over a folder that stands empty (<see cref="OrchestrationStore.LeftEmpty"/>) - what a
    /// deletion that could not take it left: removed, with a run's owner an older removal left beside it once its engine is
    /// gone, and said - a mark it holds that does not read said with it (<see cref="MarkUnread"/>); one that still cannot be
    /// removed is said as a stop part way, which run again finishes.
    /// </summary>
    /// <param name="orchestrator">The name's layout.</param>
    /// <param name="name">The name.</param>
    /// <param name="unread">Why the mark the folder holds does not read; null where it reads, or none is there.</param>
    /// <param name="deleteEvidence">Whether this deletion was given --delete-evidence.</param>
    private CommandOutcome RemoveLeft(OrchestratorLayout orchestrator, string name, string? unread, bool deleteEvidence)
    {
        try
        {
            _owner.RemoveGone(orchestrator);
            _fileSystem.DeleteDirectory(orchestrator.Directory);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            var partWay = KnownCauses.PartWay(ex, HarnessExit.Incomplete);

            return partWay.Outcome(
                $"Orchestrator '{name}' is not deleted yet: {ReportText.Sentence(partWay.Why)} Its folder '{orchestrator.Directory}' stands empty, holding no record, so "
                + $"{OrchestrationReports.Line(DeleteCommand, name)} run again removes it.",
                []);
        }

        var removed = $"removed {orchestrator.Directory}, which stood empty: what a deletion that could not remove it left, no orchestrator and no run";
        return CommandOutcome.Ok($"deleted orchestrator '{name}'", [unread is null ? removed : $"{removed} - {MarkUnread(orchestrator, unread, deleteEvidence)}"]);
    }

    /// <summary>
    /// What the finish of a deletion says of its mark that does not read: the file and why, and that this deletion's own
    /// --delete-evidence decided the evidence, as the mark cannot say what the one that began decided. The one wording, for a
    /// finish beside the record and one of a folder holding only the mark.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="unread">Why its mark does not read.</param>
    /// <param name="deleteEvidence">Whether this deletion was given --delete-evidence.</param>
    private static string MarkUnread(OrchestratorLayout orchestrator, string unread, bool deleteEvidence)
        => $"its mark '{orchestrator.DeletionMarkFile}' did not read ({unread}), so "
            + (deleteEvidence ? "the evidence went as this deletion's --delete-evidence decided" : "this deletion, not given --delete-evidence, found no evidence kept");

    /// <summary>
    /// A refusal of a deletion asked over a run whose mark does not read (<see cref="DeletionBegun.Unread"/>), with the way on
    /// past the mark: every other command reads such a run as being deleted, so a way on the refusal names through another -
    /// delete-agent, pause-orchestrator - is refused in turn. The mark's file and why are said, and that, where no deletion
    /// of the run began, removing that file reopens the run. The one wording, beside <see cref="MarkUnread"/>, for every
    /// refusal the finish over such a mark asks.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="refusal">The refusal, as a first deletion says it.</param>
    /// <param name="unread">Why its mark does not read.</param>
    internal static string MarkUnreadRefusal(OrchestratorLayout orchestrator, string refusal, string unread)
        => $"{refusal} The mark of a deletion begun beside its record, '{orchestrator.DeletionMarkFile}', does not read ({unread}), so every other "
            + "command reads the run as being deleted: where no deletion of the run began, removing that file reopens the run.";

    /// <summary>
    /// Removes everything in <paramref name="directory"/>, <paramref name="record"/> last, but the mark of a deletion begun
    /// (<paramref name="mark"/>), left for its caller to remove after the record - so the record never stands unmarked once
    /// the mark is down - and leaves the directory, empty but for it.
    /// </summary>
    private void EmptyKeepingRecordLast(string directory, string record, string? mark)
    {
        foreach (var child in _fileSystem.EnumerateDirectories(directory))
        {
            _fileSystem.DeleteDirectory(child);
        }

        foreach (var file in _fileSystem.EnumerateFiles(directory, recursive: false).Where(file => !Same(file, record) && (mark is null || !Same(file, mark))))
        {
            FileHolds.RemoveRecord(_fileSystem, file);
        }

        FileHolds.RemoveRecord(_fileSystem, record);
    }

    /// <summary>
    /// Removes the directory named for a deleted orchestrator under the worktrees root, where it is left empty; one that
    /// cannot be removed, or looked in to tell whether it is empty, is said as which - beside the deletion, never in
    /// place of it: the orchestrator is gone either way. A place the walk cannot see past is raised, for the deletion to
    /// say beside it (<see cref="KnownCauses.AfterWhole"/>).
    /// </summary>
    private IEnumerable<string> RemoveEmptyGroup(string group)
    {
        try
        {
            if (!_fileSystem.IsDirectoryOrUnlooked(group) || !_fileSystem.IsEmpty(group))
            {
                return [];
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [$"its directory under the worktrees root, '{group}', is left: whether it is empty could not be told - {ex.Message.TrimEnd('.')}"];
        }

        try
        {
            _fileSystem.DeleteDirectory(group);
            return [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [$"its directory under the worktrees root, '{group}', is empty and could not be removed: {ex.Message.TrimEnd('.')}"];
        }
    }

    private bool Same(string one, string other) => PathContainment.AreSame(one, other, _platform.PathComparison);

    public async Task<CommandOutcome> ListAsync(
        string startDirectory,
        string? name,
        bool steps,
        bool questions,
        bool json,
        CancellationToken cancellationToken = default)
    {
        if (name is not null && OrchestrationRules.NameProblem(name) is { } shape)
        {
            return CommandOutcome.Usage(shape);
        }

        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = context.Layout;
        // The one named is listed as it was read (OrchestrationStore.ReadStanding): another made by its name since is not it.
        var byName = name is null ? null : OrchestratorLayout.Of(layout, name);
        var named = byName is null ? null : _store.ReadStanding(byName);

        if (name is not null && named is null)
        {
            return CommandOutcome.Refused(OrchestrationReports.NoOrchestrator(name));
        }

        // The one entry order of a command that sweeps (ChildSessions): each run listed read whole - its record, the one owner
        // of a run gone asked (OrchestrationStore.Gone), which reads the mark of a deletion begun beside it, its state and its
        // owner, its agents, their worktrees, its questions and its updates - before any run is swept, so a listing a read or a
        // look fails, or the run named refuses as gone, ends nothing and removes no record, as its "Nothing was changed."
        // says. One pass: each run's record read once, held to the run listed - one gone as it is read passed over by a
        // listing of every run - and looked at once; the one named as it was read above. One whose records do not read is named
        // with why by a listing of every run, never the end of the others' (ListedUnread); the listing of it by name is
        // refused with it.
        var standing = new List<OrchestratorRead>();
        var unread = new List<ListedUnread>();

        if (byName is not null && named is not null)
        {
            if (_store.GoneAsRead(byName, named.Record) is { } namedGone)
            {
                return CommandOutcome.Refused(namedGone);
            }

            standing.Add(named);
        }
        else
        {
            foreach (var listedAt in _store.Orchestrators(layout))
            {
                try
                {
                    if (_store.OfTheRun(listedAt, () => _store.ReadStanding(listedAt)).Read is { } read && _store.GoneAsRead(listedAt, read.Record) is null)
                    {
                        standing.Add(read);
                    }
                }
                catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
                {
                    unread.Add(ListedUnread.Of(listedAt.Name, listedAt.Directory, met, OrchestrationReports.Line(ListCommand, listedAt.Name), deletes: null));
                }
            }
        }

        // The listed worktrees read once, by the run whose agent each is: each run takes its own by its name, so the listing
        // costs the runs and the worktrees, never their product.
        var listed = WorktreeAddress.AgentsByOrchestrator(await _worktrees.ListAsync(layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false), worktree => worktree.Name);
        var inventory = new List<OrchestratorInventory>();
        var swept = new List<OrchestratorLayout>();

        foreach (var read in standing)
        {
            // Each run is read held to the run listed: one gone as it is listed is passed over by a listing of every run, and
            // refuses the listing of it by name as gone, never in that run's words. Its record was read once above, with its
            // layout read as it (OrchestrationStore.ReadStanding), and every later read of the run goes by that layout: its
            // state and what its engine is doing (EngineHeld), then its agents, their worktrees, its questions and its updates
            // as one read with one look after it (OrchestrationStore.RecordsOfTheRunAsync), so a run deleted and made again by
            // its name as any of them is read - the new run holding a state, questions and updates of its own - is gone to that
            // look, never the old run's record listed beside what the new one holds.
            var (record, orchestrator) = (read.Record, read.Layout);
            ListedRun? run;
            string? runGone;

            try
            {
                var engine = EngineHeld(_store, _owner, orchestrator, out var stateGone);
                (run, runGone) = stateGone is not null
                    ? (null, stateGone)
                    : await _store.RecordsOfTheRunAsync(orchestrator, () => ListedAsync(context, orchestrator, engine, steps, cancellationToken)).ConfigureAwait(false);
            }
            catch (Exception met) when (name is null && KnownCauses.UnplacedOrPlace(met))
            {
                unread.Add(ListedUnread.Of(orchestrator.Name, orchestrator.Directory, met, OrchestrationReports.Line(ListCommand, orchestrator.Name), _owner.MayBeLive(orchestrator) ? null : $"{OrchestrationReports.Line(DeleteCommand, orchestrator.Name)} deletes it"));
                continue;
            }

            if (runGone is not null)
            {
                if (name is not null)
                {
                    return CommandOutcome.Refused(runGone);
                }

                continue;
            }

            var trees = listed[orchestrator.Name];

            swept.Add(orchestrator);
            inventory.Add(new OrchestratorInventory(
                orchestrator,
                record,
                run!.Inventories,
                OrchestrationRules.WithNoAgent(run.Agents, trees),
                OrchestrationRules.OpenAgents(run.Agents, trees.Select(tree => tree.Agent)),
                Run: run.Run,
                AgentLinks: run.Links));
        }

        // Only then, every run listed read and nothing of the answer left to read: what the steps of each run listed left
        // running once their starter has gone - a run passed over, or one that does not read, is never swept. Nothing the listing says is read of what
        // the sweep changes.
        await _sessions.SweepAsync(swept, ListCommand).ConfigureAwait(false);

        return OrchestrationReports.List(inventory, questions, json, unread);
    }

    /// <summary>What <c>list-orchestrator</c> lists of a run beside its record: its agents, each as the listing reports it, and the run's state with its questions and updates.</summary>
    /// <param name="Agents">Every agent directory of the run, each with its record or why it has none that reads.</param>
    /// <param name="Inventories">Each agent as the listing reports it.</param>
    /// <param name="Run">The run's state, what its engine is doing, its questions and its updates; null where it holds no state, an orchestrator made by hand.</param>
    /// <param name="Links">Each link at the run's agents' directory or at an agent's name in it, with its refusal: no agent, nothing looked at through it.</param>
    private sealed record ListedRun(IReadOnlyList<AgentEntry> Agents, IReadOnlyList<AgentInventory> Inventories, FlowRunInventory? Run, IReadOnlyList<AgentLinkNamed> Links);

    /// <summary>
    /// What a listed run holds beside its record and its state: its agents and their worktrees, and - where it holds a
    /// state - its questions and its updates, each read bare, for the one read of them all is held to the run listed
    /// (<see cref="OrchestrationStore.RecordsOfTheRunAsync{T}"/>).
    /// </summary>
    /// <param name="context">The repository's context.</param>
    /// <param name="orchestrator">The run, as the listing read it.</param>
    /// <param name="engine">The run's state and what its engine is doing, as the listing read them; null where it holds no state.</param>
    /// <param name="steps">Whether each step instance is listed with its directory.</param>
    /// <param name="cancellationToken">Stops the questions asked of git.</param>
    private async Task<ListedRun> ListedAsync(HarnessContext context, OrchestratorLayout orchestrator, (Flow.FlowFile Flow, FlowEngineState Engine)? engine, bool steps, CancellationToken cancellationToken)
    {
        var agents = _store.Agents(orchestrator);
        var inventories = new List<AgentInventory>();

        foreach (var agent in agents)
        {
            inventories.Add(await InventoryAsync(context, orchestrator, agent, cancellationToken).ConfigureAwait(false));
        }

        return new ListedRun(
            agents,
            inventories,
            engine is not { } read
                ? null
                : new FlowRunInventory(
                    read.Flow,
                    _store.ReadFlowQuestions(orchestrator),
                    read.Engine,
                    _store.ReadFlowUpdates(orchestrator),
                    steps ? [.. read.Flow.Steps.Select(step => FlowRunStepKept.Of(step, orchestrator.InstanceNamed(_fileSystem, step.Instance, step.Agent)))] : null),
            [.. orchestrator.AgentPlacesIn(_fileSystem).AllLinks.Select(link => new AgentLinkNamed(link, AgentPlace.ThroughALink(orchestrator, _fileSystem, link).Message))]);
    }

    /// <summary>
    /// The run's state and what its engine is doing, as a command that holds its reads of the run's records to the run it
    /// read takes them (<see cref="EngineOf(OrchestrationStore, Flow.FlowRunOwner, OrchestratorLayout)"/>): the state held
    /// to the run read as its other records are (<see cref="OrchestrationStore.OfTheRun{T}"/>) - one not there, or that does
    /// not read, over a run gone since is why the run no longer stands, in <paramref name="gone"/>, and nothing is answered -
    /// and the owner's reads the owner's, raised as they came. The one hold of it, for every service: an ask and its status,
    /// the read of a run's report and its analysis, and <c>list-orchestrator</c> - what the run spent said up to its last turn
    /// (<see cref="OrchestrationStore.ReadFlowAsSpent"/>).
    /// </summary>
    /// <param name="store">Reads the run's owner and its state.</param>
    /// <param name="owner">Tells whether a recorded owner still stands.</param>
    /// <param name="orchestrator">The run's layout, as the command read it.</param>
    /// <param name="gone">Why the run no longer stands, where its state's read found it gone; null otherwise.</param>
    /// <returns>The run's state and what its engine is doing; null where a run that stands holds no state, or where it is gone.</returns>
    /// <exception cref="HarnessException">The owner cannot be read as one, or the state over a run that stands (<see cref="HarnessExit.Refused"/>).</exception>
    internal static (Flow.FlowFile Flow, FlowEngineState Engine)? EngineHeld(OrchestrationStore store, Flow.FlowRunOwner owner, OrchestratorLayout orchestrator, out string? gone)
    {
        ArgumentNullException.ThrowIfNull(store);

        string? went = null;
        var read = EngineOf(store, owner, orchestrator, () =>
        {
            var (flow, stateGone) = store.OfTheRun(orchestrator, () => store.ReadFlowAsSpent(orchestrator));
            went ??= stateGone;
            return flow;
        });

        gone = went;
        return went is null ? read : null;
    }

    /// <summary>
    /// The one rule of what a run's engine is doing, as <c>list-orchestrator</c>, a run's own facts and its report read it,
    /// with the run's state it judged: no owner recorded; a live one starting - from its claim until its start's own end is
    /// written, while the start takes what is handed to it (<see cref="Flow.FlowState.Starting"/>), so nothing the session
    /// before it left the run's state saying, a stop it ended with or the pause it was left under, is read as this engine's;
    /// running the run; pausing, its handoffs being written; recording the machine steps a completed pause left running;
    /// stopping, a stop it applied - its hard stop, or a stop once its pause was complete - ending its session
    /// (<see cref="Flow.FlowState.StoppingSince"/>); or gone - an owner recorded whose process has ended. The one path every
    /// reader of a run's engine takes, for the order of the reads is the rule's too: the owner is read first, then the run's
    /// state, then the owner again, and the state is judged only beside the owner that stood across its read - read again
    /// where the owner changed between. A session's claim marks the state starting before it writes the owner, and its
    /// release removes the owner before it takes the mark back (<see cref="Flow.FlowRunOwner"/>), so a state read beside an owner
    /// found live before it and still after is that owner's - never the past session's state with the next session's live
    /// owner, nor a state its release took the mark back from with the owner it had just removed.
    /// </summary>
    /// <param name="store">Reads the run's owner and its state.</param>
    /// <param name="owner">Tells whether a recorded owner still stands.</param>
    /// <param name="orchestrator">The run.</param>
    /// <returns>The run's state and what its engine is doing; null where the run holds no state.</returns>
    /// <exception cref="HarnessException">The owner or the state cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    internal static (Flow.FlowFile Flow, FlowEngineState Engine)? EngineOf(OrchestrationStore store, Flow.FlowRunOwner owner, OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(store);
        return EngineOf(store, owner, orchestrator, () => store.ReadFlow(orchestrator));
    }

    /// <summary>
    /// The one rule of what a run's engine is doing (<see cref="EngineOf(OrchestrationStore, Flow.FlowRunOwner, OrchestratorLayout)"/>),
    /// the run's state read by <paramref name="readFlow"/>: the one hold of it gives its own read (<see cref="EngineHeld"/>),
    /// and the owner's reads stay the owner's.
    /// </summary>
    /// <param name="store">Reads the run's owner.</param>
    /// <param name="owner">Tells whether a recorded owner still stands.</param>
    /// <param name="orchestrator">The run.</param>
    /// <param name="readFlow">Reads the run's state; null where it holds none.</param>
    /// <returns>The run's state and what its engine is doing; null where the run holds no state.</returns>
    /// <exception cref="HarnessException">The owner or the state cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    private static (Flow.FlowFile Flow, FlowEngineState Engine)? EngineOf(OrchestrationStore store, Flow.FlowRunOwner owner, OrchestratorLayout orchestrator, Func<Flow.FlowFile?> readFlow)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(readFlow);

        var held = store.ReadOwner(orchestrator);

        while (true)
        {
            var flow = readFlow();
            var after = store.ReadOwner(orchestrator);

            if (Equals(held, after))
            {
                return flow is null ? null : (flow, Judged(owner, held, flow));
            }

            // The owner changed while the state was read - a claim, or a release - so the state may be the other's: it is
            // read again beside the owner as it is now.
            held = after;
        }
    }

    /// <summary>What the run's engine is doing, from its owner and the state read beside it (<see cref="EngineOf(OrchestrationStore, Flow.FlowRunOwner, OrchestratorLayout)"/>).</summary>
    private static FlowEngineState Judged(Flow.FlowRunOwner owner, Flow.RunOwner? held, Flow.FlowFile flow)
    {
        if (held is null)
        {
            return FlowEngineState.NoEngine;
        }

        if (!owner.Stands(held))
        {
            return new FlowEngineState(FlowEngineState.Gone, owner.Named(held), []);
        }

        // A live owner whose start is under way has written none of what the run's state says of its engine: that is the
        // session before it's - a stop it ended with, the pause it was left under - and this engine is taking the run up.
        if (flow.Starting is true)
        {
            return new FlowEngineState(FlowEngineState.Starting, owner.Named(held), []);
        }

        // A stop the live engine applied is what it does from then on, whatever pause the run is under: it ends its
        // session with it. Once a pause is complete, what its record still holds as running is what the pause left to
        // finish: the machine steps, the only ones a pause lets run on.
        if (flow.StoppingSince is not null)
        {
            return new FlowEngineState(FlowEngineState.Stopping, owner.Named(held), []);
        }

        return flow.Pause switch
        {
            { CompletedAt: null } => new FlowEngineState(FlowEngineState.Pausing, owner.Named(held), []),
            { CompletedAt: not null } => new FlowEngineState(FlowEngineState.Recording, owner.Named(held), flow.MachineStepsRunning()),
            _ => new FlowEngineState(FlowEngineState.Running, owner.Named(held), []),
        };
    }

    /// <summary>
    /// One agent as the listing reports it: where its worktree is, from its own record - the worktrees root it was made
    /// under - and whether anything is there, asked of that path; for a record that does not read, the configured root.
    /// An agent that only reads has a tree of its own too; one whose record an older tool wrote names none, so it names
    /// none either. A live agent's worktree that is there is asked of git as every agent command asks it
    /// (<see cref="AgentWorktrees.StandingAsync"/>), and why it cannot be worked on is said where it cannot - one whose place
    /// cannot be told among them: a live agent is never said to stand at a worktree git cannot open.
    /// </summary>
    private async Task<AgentInventory> InventoryAsync(HarnessContext context, OrchestratorLayout orchestrator, AgentEntry agent, CancellationToken cancellationToken)
    {
        var layout = context.Layout;
        var path = agent.Record is { Reads: true } reading
            ? reading.WorktreePath(layout)
            : agent.Record?.WorktreePath(layout) ?? WorktreeAddress.Nested(orchestrator.Name, agent.Name).PathUnder(layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root));
        var exists = path is not null && WorktreeExists(path);
        string? problem = null;

        if (exists && agent.Record is { State: AgentStates.Live } live)
        {
            try
            {
                var standing = await AgentWorktrees.StandingAsync(
                    _fileSystem,
                    new WorktreeInspector(_gitClient, _fileSystem, _platform, _output),
                    layout.MainCheckoutRoot,
                    live,
                    path!,
                    cancellationToken).ConfigureAwait(false);

                problem = standing.Kind is AgentWorktrees.Standing.Registered or AgentWorktrees.Standing.Gone ? null : standing.Why;
            }
            catch (UntoldPathException untold)
            {
                // Refused to a verb on the agent, in these words, and here the one agent's problem: never the end of the
                // listing of every other.
                problem = KnownCauses.Meaning(untold).Message;
            }
        }

        return new AgentInventory(agent, exists, path, Evidence(agent.Place), AgentKept.Files(_fileSystem, orchestrator.TranscriptsDirectory(agent.Name)))
        {
            WorktreeProblem = problem,
        };
    }

    /// <summary>Whether anything is at an agent's worktree path; a path that cannot be looked at is said to be there, never gone.</summary>
    private bool WorktreeExists(string path)
    {
        try
        {
            return _fileSystem.KindOf(path) != PathKind.None;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return true;
        }
    }

    /// <summary>The keepings of the evidence of the agent at <paramref name="place"/>, each as its records name it.</summary>
    private IReadOnlyList<string> Evidence(AgentPlace place)
        => _fileSystem.IsDirectoryOrUnlooked(place.EvidenceDirectory)
            ? [.. _fileSystem.EnumerateDirectories(place.EvidenceDirectory)
                .Select(directory => OrchestratorLayout.KeptEvidence(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))))
                .Order(StringComparer.Ordinal)]
            : [];

    /// <summary>The files a run keeps of its own that delete-orchestrator deletes only with --delete-evidence: never an agent's.</summary>
    /// <param name="Steps">The files of its own steps.</param>
    /// <param name="Report">Its report files.</param>
    private sealed record RunKept(int Steps, int Report);

    /// <summary>
    /// Everything an orchestrator keeps that delete-orchestrator deletes only with --delete-evidence: the run's own steps and
    /// report, and each agent's files, said apart.
    /// </summary>
    /// <param name="Run">What the run keeps of its own; null where it keeps none, or holds no run.</param>
    /// <param name="Agents">The agents that keep any, each with what it keeps.</param>
    private sealed record KeptFiles(RunKept? Run, IReadOnlyList<AgentKept> Agents)
    {
        /// <summary>Whether anything is kept.</summary>
        public bool Any => Run is not null || Agents.Count > 0;

        /// <summary>
        /// What is kept, the one wording of the refusal and the detail: the run's own steps and report apart from its
        /// agents', and the agents by name. An agent's evidence and transcripts are always named, as they always were; its
        /// steps and sessions only where there are any, so an orchestrator whose agents kept none of those says what it
        /// always said; the run's steps and report each where there are any.
        /// </summary>
        public string Said()
        {
            string[] run = Run is not { } own
                ? []
                : [.. own.Steps == 0 ? [] : new[] { ReportText.Counted(own.Steps, "step file") }, .. own.Report == 0 ? [] : new[] { ReportText.Counted(own.Report, "report file") }];
            string[] said =
            [
                .. run.Length == 0 ? [] : new[] { $"{ReportText.Listed(run, "and")} of the run's own steps and report" },
                .. Agents.Count == 0 ? [] : new[] { $"{AgentKept.Said(Agents)} of its agents {string.Join(", ", Agents.Select(agent => $"'{agent.Name}'"))}" },
            ];

            return string.Join(", and ", said);
        }
    }


}

/// <summary>One orchestrator, as list-orchestrator reports it.</summary>
/// <param name="Layout">Where it is kept.</param>
/// <param name="Record">Its record.</param>
/// <param name="Agents">Its agents.</param>
/// <param name="WorktreesWithoutAgent">Worktrees below its directory that no agent of it records.</param>
/// <param name="Open">The agents that count against its limit (<see cref="OrchestrationRules.OpenAgents(IEnumerable{AgentEntry}, IEnumerable{string})"/>).</param>
/// <param name="Run">What it is as a run - the flow's own lines from <c>flow.json</c> and <c>steps.jsonl</c> - where it holds one.</param>
/// <param name="AgentLinks">Each link at its agents' directory or at an agent's name in it, which is no agent and nothing is looked at through (<see cref="OrchestratorLayout.AgentPlacesIn"/>); null for none.</param>
public sealed record OrchestratorInventory(
    OrchestratorLayout Layout,
    OrchestratorRecord Record,
    IReadOnlyList<AgentInventory> Agents,
    IReadOnlyList<WorktreeListing> WorktreesWithoutAgent,
    IReadOnlyList<string> Open,
    FlowRunInventory? Run = null,
    IReadOnlyList<AgentLinkNamed>? AgentLinks = null);

/// <summary>A link among a run's agents, as a listing names it: no agent, nothing looked at through it.</summary>
/// <param name="Path">The link: the agents' directory, or an agent's name in it.</param>
/// <param name="Why">Its refusal, naming it and where it leads, as every command on one agent by its name says it (<see cref="AgentPlace.ThroughALink"/>).</param>
public sealed record AgentLinkNamed(string Path, string Why);

/// <summary>
/// One run as list-orchestrator reports it, read from <c>flow.json</c> and <c>steps.jsonl</c>: what runs next is read out of its
/// steps by the one owner of the order the engine starts them in, so a person, a resume and a front end see one answer.
/// </summary>
/// <param name="Flow">The run's state whole.</param>
/// <param name="Questions">The run's questions and answers, where it holds them.</param>
/// <param name="Engine">What the run's engine is doing.</param>
/// <param name="Updates">The run's plan updates, where it holds them.</param>
/// <param name="Steps">
/// Each step of the run, in the run's order, with where it is kept, as the run's layout found it when the run was read
/// (<see cref="OrchestratorLayout.InstanceNamed"/>), or as behind a link that stands on the way to its agent's place; null where the run was
/// read without them - and a listing names the steps exactly where they are here, one fact.
/// </param>
public sealed record FlowRunInventory(Flow.FlowFile Flow, Flow.FlowQuestionsFile? Questions, FlowEngineState Engine, Flow.FlowUpdatesFile? Updates = null, IReadOnlyList<FlowRunStepKept>? Steps = null)
{
    /// <summary>The run's status, lower-case, as the listing says it.</summary>
    public string Status => Flow.Status.ToLower(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// One step of a run as a listing of its steps names it: its own record in the run's state, and where it is kept - or, where a
/// link stands on the way to its agent's place, that link's refusal, nothing looked at through it
/// (<see cref="OrchestratorLayout.InstanceNamed"/>).
/// </summary>
/// <param name="Step">The step's record in <c>steps.jsonl</c>.</param>
/// <param name="Directory">Its own directory, as the run's layout found it; null where a link stands on the way to it.</param>
/// <param name="Behind">The refusal of the link that stands on the way to its agent's place, naming it and where it leads; null where none does.</param>
public sealed record FlowRunStepKept(Flow.FlowStepRecord Step, string? Directory, string? Behind = null)
{
    /// <summary>The step <paramref name="step"/>, kept where <paramref name="named"/> says.</summary>
    /// <param name="step">The step's record in <c>steps.jsonl</c>.</param>
    /// <param name="named">Where it is kept, as a reader that only names it says it.</param>
    public static FlowRunStepKept Of(Flow.FlowStepRecord step, StepNamed named)
    {
        ArgumentNullException.ThrowIfNull(named);
        return new(step, named.Directory, named.Behind);
    }
}

/// <summary>What a run's engine is doing, as <c>list-orchestrator</c> says it.</summary>
/// <param name="State">One of <see cref="None"/>, <see cref="Starting"/>, <see cref="Running"/>, <see cref="Pausing"/>, <see cref="Recording"/>, <see cref="Stopping"/> and <see cref="Gone"/>.</param>
/// <param name="Process">The engine's process as a line names it; null where none is recorded.</param>
/// <param name="LeftRunning">The machine steps a completed pause left running, which the engine stays to record; empty in every other state.</param>
public sealed record FlowEngineState(string State, string? Process, IReadOnlyList<string> LeftRunning)
{
    /// <summary>No engine is recorded: the run is between sessions.</summary>
    public const string None = "none";

    /// <summary>No engine recorded, as a command that found none running the run names it.</summary>
    public static FlowEngineState NoEngine { get; } = new(None, null, []);

    /// <summary>
    /// A live engine is taking the run up: from its session's claim until its start's own end is written, while no stop or
    /// pause is asked of it, it seeks every recommendation the run owes and weighs an answer to a question owing one only
    /// then, which takes it - and nothing the session before it left the run's state saying is this engine's.
    /// </summary>
    public const string Starting = "starting";

    /// <summary>A live engine drives the run.</summary>
    public const string Running = "running";

    /// <summary>A live engine is pausing the run: its handoffs are being written.</summary>
    public const string Pausing = "pausing";

    /// <summary>The pause is complete, and the live engine stays only to record the machine steps it left running.</summary>
    public const string Recording = "recording";

    /// <summary>
    /// The live engine applied a stop - the run's hard stop, or a stop once its pause was complete - and ends its session
    /// with it: what is in flight stopped, every advice ended and none started, so the resume goes on with the run once
    /// the engine has gone.
    /// </summary>
    public const string Stopping = "stopping";

    /// <summary>An engine is recorded whose process has ended: what a crash or <c>stop-orchestrator --now</c> leaves, reclaimed by the next session.</summary>
    public const string Gone = "gone";

    /// <summary>The engine in words, as the listing's line says it.</summary>
    public string Said => State switch
    {
        None => "no engine",
        Gone => $"its engine ({Process}) is gone",
        Recording => $"its engine ({Process}) is recording {LeftRunning.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} machine step{(LeftRunning.Count == 1 ? string.Empty : "s")}{(LeftRunning.Count == 0 ? string.Empty : $": {string.Join(", ", LeftRunning)}")}",
        _ => $"its engine ({Process}) is {State}",
    };
}

/// <summary>One agent, as list-orchestrator reports it.</summary>
/// <param name="Entry">Its directory's record, or why it has none that reads.</param>
/// <param name="WorktreeExists">Whether anything is at its worktree's path.</param>
/// <param name="WorktreePath">Where its worktree is, or was: under the worktrees root it was made under; null for an agent that only reads whose record an older tool wrote, naming no tree.</param>
/// <param name="Evidence">The evidence directories kept for it, relative to its directory.</param>
/// <param name="Transcripts">How many transcript files are kept for it.</param>
public sealed record AgentInventory(
    AgentEntry Entry,
    bool WorktreeExists,
    string? WorktreePath,
    IReadOnlyList<string> Evidence,
    int Transcripts)
{
    /// <summary>Its place, as the listing found it: where each of its records is.</summary>
    public AgentPlace Place => Entry.Place;

    /// <summary>Why a live agent's worktree, which is there, cannot be worked on as it stands; null where it can, or where nothing is there.</summary>
    public string? WorktreeProblem { get; init; }
}

/// <summary>The context every orchestrator command works in: the main checkout's, whichever tree it was started in.</summary>
internal static class MainTree
{
    /// <summary>
    /// The main checkout's context: orchestrators, their agents' worktrees, and the configuration naming the worktrees
    /// root all belong to it, and an agent's worktree has a configuration of its own, which may say otherwise.
    /// </summary>
    public static async Task<HarnessContext> LoadAsync(IHarnessContextLoader loader, IHostPlatform platform, string startDirectory, CancellationToken cancellationToken)
    {
        var context = await loader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);

        return context.Layout.IsWorktree(platform)
            ? await loader.LoadAsync(context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false)
            : context;
    }
}
