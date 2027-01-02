using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a claim of a run hands the session it begins (<see cref="FlowSessions.ClaimAsync"/>): what the session says before
/// anything else - a dead owner the claim reclaimed, or what a new run's start could not hold its checkout to - and the
/// pause or the stop asked of the run's engine that the claim handed on to this session in the run's state
/// (<see cref="FlowState.Handed"/>, <see cref="FlowRunOwner.Claim"/>), which the session hands its records, which carry it
/// until its engine acts on it, and its engine as its drive begins - with what the claim says of what it took
/// (<see cref="TakenUp"/>): taken up, closed by a done run, or a copy removed - and the owner record the claim wrote, which
/// every request handed to the session names, the claim's and its engine's poll's alike (<see cref="FlowHanded.To"/>).
/// </summary>
/// <param name="Owner">The session's owner, as its claim wrote it: this process, its start and when the claim was made.</param>
/// <param name="Said">What the session says before anything else; null where nothing.</param>
/// <param name="Held">
/// What the run's state holds of the requests asked of its engine as the claim left it written (<see cref="FlowRequestsHeld"/>):
/// the request handed on to the session, the copy of ones acted on that <c>stop.json</c> held as the state was written - which
/// the session's first poll drops once it finds the file without it - the ones a done end closed, and the ones
/// <c>stop-orchestrator --now</c> took back; for the session's records to carry (<see cref="FlowRunRecords"/>). Null where the
/// run holds no state yet.
/// </param>
/// <param name="TakenUp">
/// What is said of what the claim made of a request (<see cref="FlowRunOwner.Claim"/>): one a session before left handed on,
/// taken up by this one; what a done run's claim closed; or the copy of one that asks nothing - closed, taken back by
/// <c>stop-orchestrator --now</c> or acted on (<see cref="FlowRequestsHeld.AsksNothing"/>) - removed; null where it made none.
/// </param>
public sealed record FlowRunClaimed(RunOwner Owner, string? Said, FlowRequestsHeld? Held = null, string? TakenUp = null)
{
    /// <summary>What the session says before anything else, in order: the owner reclaimed, then what the claim made of a request.</summary>
    public IReadOnlyList<string> Lines => [.. new[] { Said, TakenUp }.OfType<string>()];

    /// <summary>The request handed on to the session (<see cref="FlowState.Handed"/>), which its engine takes as its drive begins; null where none was.</summary>
    public FlowHanded? Handed => Held?.Handed;
}

/// <summary>
/// A run a start made (<see cref="FlowSessions.CreateAsync"/>): its layout, what it is as its records name it, and the owner
/// record its claim wrote before the section was left, which its first session's requests name (<see cref="FlowRunClaimed.Owner"/>).
/// </summary>
/// <param name="Run">The run's layout.</param>
/// <param name="Context">What the run is, as its records name it.</param>
/// <param name="Owner">The run's owner, as its claim wrote it.</param>
public sealed record FlowRunMade(OrchestratorLayout Run, FlowRunContext Context, RunOwner Owner)
{
    /// <summary>The run's layout and what it is, for a caller that does not ask its owner.</summary>
    /// <param name="run">The run's layout.</param>
    /// <param name="context">What the run is.</param>
    public void Deconstruct(out OrchestratorLayout run, out FlowRunContext context)
    {
        run = Run;
        context = Context;
    }
}

/// <summary>
/// The start of a run and of every session of it: one unfinished run at a time, the run's name, its record, its first
/// status and its owner - all decided inside the one repository-wide section, so two starts can never both pass the
/// test, two can never take one name, two sessions can never both claim one run, and <c>--run</c> never takes over a
/// run that has finished or a directory that holds none.
/// </summary>
/// <remarks>
/// <para>
/// The test is one critical section for the whole repository, <see cref="AcrossRuns"/>: <see cref="OrchestrationStore.Exclusively"/>
/// will not do, since it is a section for one orchestrator's record, and two runs - two orchestrators - would take two
/// different ones and both pass. A session is refused (13) while any other run of the repository is unfinished and has
/// work in the tree: a live owner, or - paused, stopped or failed - an agent with a worktree still open, whose work is
/// folded (an agent that only reads folds nothing of its own tree, and holds no work of the tree's), or a fold in
/// its ledger not yet committed - an intent nobody settled, or a path it changed that the main tree still holds
/// otherwise than its HEAD (<see cref="FoldLedger.Uncommitted"/>), so a commit made by hand ends it as the run's own
/// does. Two would fold into one main tree, and that is as true of a run waiting on an answer
/// as of one that is running. What cannot be told of another run - an agent whose record does not read - refuses as
/// work in the tree does, by a sentence that says so: it is never read as nothing.
/// </para>
/// <para>
/// The test is made at the start of every session - a run, a resume and an answer - and leaves out the run the session
/// is for: so a resume or an answer of <c>r2</c> while <c>r1</c> holds work in the tree is refused as a second run is,
/// and no two engines ever fold into one main tree. The owner is claimed in the same section, after the test: a run
/// is never without an owner between the section and the claim, where another session's test would read it as idle.
/// </para>
/// </remarks>
/// <param name="store">Reads and writes the records, strictly.</param>
/// <param name="fileSystem">Reads the runs' directories.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="git">Reads what the main tree holds otherwise than its HEAD, which says whether a run's folds are committed.</param>
/// <param name="platform">The platform, whose spellings of a path a run's own file input is refused as an agent's read is (<see cref="FlowInputs.OpenFiles"/>).</param>
/// <param name="clock">When the run's record, its first status and its owner are written.</param>
/// <param name="ownBuilds">Told each run a session takes, so a build of one's own it runs by on hosts stays there while the run may be taken up; nothing is where left out.</param>
public sealed class FlowSessions(OrchestrationStore store, IFileSystem fileSystem, IProcessIdentity identity, IGitClient git, IHostPlatform platform, TimeProvider? clock = null, Hosts.OwnBuildUses? ownBuilds = null)
{
    /// <summary>
    /// Whether the run kept in <paramref name="directory"/> may still be taken up: one that is there and not done - paused, stopped, failed, or left by an engine that ended - and
    /// one whose state does not read, which is not told.
    /// </summary>
    /// <param name="store">Reads the run's state.</param>
    /// <param name="fileSystem">Looks for its record.</param>
    /// <param name="directory">The run's directory.</param>
    internal static bool GoesOn(OrchestrationStore store, IFileSystem fileSystem, string directory)
    {
        var run = new OrchestratorLayout(Path.GetFileName(directory), directory);
        var goesOn = false;
        Exception? unread = null;

        try
        {
            goesOn = store.ReadFlowState(run) is { } state ? state.Status != nameof(FlowRunStatus.Done) : fileSystem.IsFileOrUnlooked(run.RecordFile);
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            unread = ex;
        }

        return goesOn || unread is not null;
    }

    private readonly OrchestrationStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly IProcessIdentity _identity = identity ?? throw new ArgumentNullException(nameof(identity));
    private readonly IGitClient _git = git ?? throw new ArgumentNullException(nameof(git));
    private readonly IHostPlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// The one repository-wide section: no other process decides about the repository's runs at once. The scan for
    /// unfinished runs, the choice of a run's name, the creation of its record and the claim of a run's owner are each
    /// made inside it.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="work">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">Ends a wait for another process inside the section, before the work begins.</param>
    public T AcrossRuns<T>(HarnessLayout layout, Func<T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(work);

        return _store.AcrossRuns(layout, work, cancellationToken);
    }

    /// <summary>
    /// Starts a run: inside the repository's one section, the test for another unfinished run, the name - a
    /// <paramref name="wantedName"/> that is taken refused (13, <see cref="OrchestrationReports.RunExists"/>, naming its
    /// record and the way on with that one), one whose directory is there holding no run's record refused as well, else
    /// one more than the highest <c>r&lt;N&gt;</c> there - the run's record (model <c>flow-engine</c>, parallel the
    /// workflow's open-agent bound), its first status, every step of the definition NotStarted, and its owner: this
    /// process. Before anything of the run is made, each of the run's own inputs of the kind <c>file</c> that is not empty
    /// is held to a file inside the repository an agent may read, decided as an agent's read of it is on
    /// <paramref name="inputGround"/>, and opened (<see cref="FlowInputs.OpenFiles"/>), and once its directory is
    /// made each is copied into the run's inputs (<see cref="OrchestratorLayout.InputsDirectory"/>) before its record is
    /// written; the context keeps the values as they were given. Once every refusal of the start has passed - the test for
    /// another unfinished run, the last look at a live owner, the name's, whose it still is, and each file input's - and
    /// before anything of the run is written, every run of the repository is swept (<paramref name="sweep"/>), and a start where it keeps a
    /// record because its session holds this very process is refused: the run's engine, this process, would be ended with it
    /// by the next command run from outside, which ends what the record names. Swept there, what it keeps is never older
    /// than the start: an owner seen standing before the section and gone since is swept with the rest.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="definition">The workflow, as it was read.</param>
    /// <param name="sweep">Sweeps every run of the repository, inside the section.</param>
    /// <param name="command">The command starting the run, which a refusal says to run from outside.</param>
    /// <param name="inputGround">
    /// The ground every file input of the run is decided on: an agent's read of the main checkout, as the configuration the
    /// run starts under makes it (<see cref="Agents.Policy.AgentStepGround.OfFileInputs"/>).
    /// </param>
    /// <param name="wantedName">The name <c>--run</c> gave, or null for the next r&lt;N&gt;.</param>
    /// <param name="inputs">The values the run is started with, by input name.</param>
    /// <param name="startCommit">The commit the run starts from; null where it starts beside the tree's history.</param>
    /// <param name="branch">The branch the run starts on.</param>
    /// <param name="refusal">
    /// What the run's name chosen is still held to before anything of it is written - the checkout it starts from, its
    /// pull request's base and its path budget - as a refusal's sentence; null where nothing refuses it.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the read of the main tree, before anything is written, and a file input's copy where its put in place waits on
    /// another program that holds its place - what the start had made of the run then taken back.
    /// </param>
    /// <returns>The run's layout, what the run is, as its records name it, and the owner its claim wrote.</returns>
    /// <exception cref="HarnessException">
    /// Another run of the repository is unfinished, the sweep keeps a record whose session holds this very process, the name
    /// is taken, <paramref name="refusal"/> refuses it, a file input names no file inside the repository an agent may read,
    /// or the run's places or a file input's copy could not be made - what the start had made of the run then taken back,
    /// and said, a copy and a place the system would not make in a file failure's code
    /// (<see cref="KnownCauses.UnplacedCode"/>) - or its record, its first status or its owner could not be written, taken
    /// back and said alike, by the failure's code: a place the walk could not see past among what kept any of them from being
    /// made, or a refusal carrying one, so too, in the place's own words with the place carried on
    /// (<see cref="KnownCauses.InOtherWords"/>, <see cref="HarnessException.Untold"/>).
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> stopped it; what the start had made of the run taken back, or, where it could not
    /// be, said by the stop (<see cref="StoppedLeavingException"/>).
    /// </exception>
    public async Task<FlowRunMade> CreateAsync(
        HarnessLayout layout,
        WorkflowDefinition definition,
        Func<ChildSweep> sweep,
        string command,
        Agents.Policy.AgentPolicyGround inputGround,
        string? wantedName = null,
        IReadOnlyDictionary<string, string>? inputs = null,
        string? startCommit = null,
        string? branch = null,
        Func<string, string?>? refusal = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(inputGround);

        var differing = await DifferingAsync(layout, leavingOut: null, cancellationToken).ConfigureAwait(false);

        return AcrossRuns(layout, () =>
        {
            RefuseAnotherUnfinished(layout, leavingOut: null, differing);

            // The one entry order of a command that sweeps (ChildSessions): every refusal of the start - the name's owner
            // asked by --run (New), the name held to what refuses it, whose the name still is, and each file input decided -
            // before every run of the repository is swept, so a refused start ends nothing and removes no record.
            var (name, emptied) = wantedName is { } given ? New(layout, given) : (NextName(layout), false);

            if (refusal?.Invoke(name) is { } refused)
            {
                throw new HarnessException(HarnessExit.Refused, refused);
            }

            var run = OrchestratorLayout.Of(layout, name);

            // Whose the name still is, looked at before anything of the run is made: an engine still live over a folder
            // removed or emptied by hand - said which, as the start found it - or an owner that does not read, refuses the
            // start with nothing made and nothing taken back.
            new FlowRunOwner(_store, _identity, _clock).Unowned(run, emptied);

            // The files the run's own file inputs name, opened before anything of the run is made, each decided as an agent's
            // read of it is - every agent of the run reads the copy: one that names no file inside the repository an agent
            // may read refuses the start, and the bytes the run keeps are those of the very file decided, read as opened.
            using var files = FlowInputs.OpenFiles(_fileSystem, _platform, definition, FlowInputs.Resolve(definition, inputs), inputGround);

            // Only then, before anything of the run is written: what any run's steps left running once their starter has gone.
            if (sweep().Refusal($"no run of workflow '{definition.Name}' was started", "a run started inside it would be ended with it by the next command run from outside", command) is { } holding)
            {
                throw new HarnessException(HarnessExit.Refused, holding);
            }

            // Everything the start makes of the run, taken back as one whatever of it fails, so a run is there whole or not at
            // all, and its name is free again. Its places come first: its temp, where every launch's temporary directory is
            // kept for the run's life, its artifacts, kept for the run's life and copied wherever asked, and its inputs,
            // where each file a file input names is copied before the run's record is written, so a run that has a record has
            // its copies - all taken away with the run. Then its record, its first status and its owner. One that cannot be
            // made takes back what was made before it and ends the start in that failure's code, and a stop as a copy waits on
            // a holder takes it back as well: no directory is left holding a run that never began, which a later start of that
            // name is refused over.
            try
            {
                // A folder taken over that holds the mark an old run's deletion left is the new run's once the mark is gone:
                // a new run's folder never holds another run's mark. Only a folder the start found standing empty can hold
                // one (New's LeftEmpty), so only that is asked.
                if (emptied)
                {
                    _store.RemoveLeftMark(run);
                }

                _fileSystem.CreateDirectory(run.Directory);
                _fileSystem.CreateDirectory(run.TempDirectory);
                _fileSystem.CreateDirectory(run.ArtifactsDirectory);
                _fileSystem.CreateDirectory(run.InputsDirectory);
                files.Keep(_fileSystem, run, cancellationToken);

                var record = new OrchestratorRecord
                {
                    Kind = OrchestratorRecord.KindName,
                    Name = name,
                    Model = "flow-engine",
                    Parallel = definition.MaxOpenAgents ?? definition.MaxReasoningAgents ?? 2,
                    CreatedAt = _clock.GetUtcNow(),
                };
                Written($"the record of run '{name}'", run.RecordFile, () => _store.WriteOrchestrator(run, record));
                run = run.ReadAs(record);

                var context = FlowRunContext.Of(name, definition, inputs, startCommit, branch, _clock.GetUtcNow());
                var begun = new FlowSnapshot(
                    FlowRunStatus.Running,
                    null,
                    new FlowBudgetRecord(0, 0, 0),
                    0,
                    null,
                    [],
                    [])
                {
                    // The run begins now, and holds no instance yet: its engine names every one it makes by its key.
                    Ids = new FlowInstanceTree(keyed: true),
                };
                // Its plan first - every step of the definition, none started - and its status after it, each named where it fails.
                var status = new WorkflowStatusWriter(_store, run, context);
                var now = _clock.GetUtcNow();
                Written($"the plan of run '{name}'", run.WorkflowPlanFile, () => status.WritePlan(begun, now));
                Written($"the status of run '{name}'", run.WorkflowStatusFile, () => status.Write(begun, now));

                // Claimed before the section is left: a run made here is never, for a moment, a run nobody owns. An owner that
                // cannot be written is the start's own failure, never a claim refused of a run that stands (ProcessOwner.NotWritten).
                ownBuilds?.Took(run.Directory);
                var claimed = new FlowRunOwner(_store, _identity, _clock).Claim(run, unwritten: failed => NotWritten($"the owner of run '{name}'", run.OwnerFile, failed));

                return new FlowRunMade(run, context, claimed.Owner);
            }
            catch (OperationCanceledException stopped) when (KnownCauses.Stop(stopped))
            {
                // The stop it is, whatever the copy it ended left - taken away with the run's directory - and carrying
                // what of the run could not be taken back, said after it, never left unsaid.
                throw Left(run) is { } left
                    ? new StoppedLeavingException(left, stopped.CancellationToken, stopped)
                    : new OperationCanceledException(null, stopped, stopped.CancellationToken);
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                // A copy refused, or a record not written, in its own words and code; a place of the run the system would not
                // make in the start's words and a file failure's own code (KnownCauses.UnplacedCode), never a refusal.
                throw KnownCauses.UnplacedInOtherWords(ex, why => KnownCauses.Answerable(ex)
                    ? $"{why.TrimEnd('.')}; {Unmade(run)} No run was started."
                    : $"the places of run '{name}' could not be made: {why.TrimEnd('.')}; {Unmade(run)} No run was started.");
            }
            catch (Exception ex) when (KnownCauses.Meaning(ex) is { Defect: false, Untold: not null })
            {
                // A place the walk could not see past - met making the run's places or writing its records, or carried by the
                // refusal of a copy - is never a failure of the start's own: what was made is taken back as for any, and the
                // start refused in the place's own words, the place carried on (KnownCauses.InOtherWords).
                throw KnownCauses.InOtherWords(ex, said => $"{said.TrimEnd('.')}; {Unmade(run)} No run was started.");
            }
        }, cancellationToken);
    }

    /// <summary>Writes one record of a run being started (<see cref="CreateAsync"/>), a failure no place made raised naming it (<see cref="NotWritten"/>).</summary>
    /// <param name="record">What the record is, as the refusal names it.</param>
    /// <param name="file">Its file.</param>
    /// <param name="write">Writes it.</param>
    private static void Written(string record, string file, Action write)
    {
        try
        {
            write();
        }
        catch (Exception failed) when (KnownCauses.Unplaced(failed))
        {
            throw NotWritten(record, file, failed);
        }
    }

    /// <summary>A record of a run being started that could not be written: named with its file and why, by the failure's code, the failure kept as its cause.</summary>
    /// <param name="record">What the record is, as the refusal names it.</param>
    /// <param name="file">Its file.</param>
    /// <param name="failed">Why, no place's (<see cref="KnownCauses.Unplaced"/>).</param>
    private static HarnessException NotWritten(string record, string file, Exception failed)
        => KnownCauses.UnplacedInOtherWords(failed, why => $"{record}, '{file}', could not be written: {why}");

    /// <summary>
    /// Takes back what a start that did not get as far as a run claimed made of <paramref name="run"/> - its directory, which
    /// the start found not there or standing empty, and everything in it - and says so, as a refusal's clause after its cause: removed, or
    /// left where it could not be, naming it and what to do.
    /// </summary>
    /// <param name="run">The run the start was making.</param>
    private string Unmade(OrchestratorLayout run)
        => Left(run) is { } left ? $"{left}." : $"what the start had made of run '{run.Name}' was removed.";

    /// <summary>
    /// Takes back what a start that did not get as far as a run claimed made of <paramref name="run"/>, as
    /// <see cref="Unmade"/> does: <see langword="null"/> where it is gone, else what was left, why and what to do, as a clause
    /// - the one wording of it, for a refusal's clause and a stop's alike. Removed inside the run's own section, in the order
    /// its deletion holds the two - the repository's, which the start is in, then the run's: a command that found the run's
    /// record there writes of it through the one door (<see cref="OrchestrationStore.IntoStanding{T}"/>), whose look and
    /// write are one entry of that section, so what it writes goes with the rest or is refused, and no folder of a run that
    /// never began comes back. A section that cannot be entered leaves all of it, said as any other reason is.
    /// </summary>
    /// <param name="run">The run the start was making.</param>
    private string? Left(OrchestratorLayout run)
    {
        try
        {
            return _store.Exclusively<string?>(run, () =>
            {
                _fileSystem.DeleteDirectory(run.Directory);
                return null;
            });
        }
        catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex))
        {
            // A place among them: what ended the start is the end it is refused by, and what is left is said beside it - an
            // emptied folder as what it is, which holds no run (OrchestrationStore.LeftEmpty), and a look at it that could not
            // tell said in the clause, never dropped.
            return Emptied(run, out var untold)
                ? $"what the start had made of run '{run.Name}' was removed, but not its folder '{run.Directory}' ({KnownCauses.Words(ex).TrimEnd('.')}): it stands empty and holds no run, so a start of that name takes it over and delete-orchestrator {run.Name} removes it"
                : $"what the start had made of run '{run.Name}', '{run.Directory}', could not be removed ({KnownCauses.Words(ex).TrimEnd('.')}"
                    + (untold is null ? string.Empty : $"; whether it stands empty could not be told: {untold.TrimEnd('.')}")
                    + "): remove it, for a run of that name is refused while it stands";
        }
    }

    /// <summary>
    /// Whether what a failed take-back left of <paramref name="run"/> stands empty (<see cref="OrchestrationStore.LeftEmpty"/>),
    /// looked at only to say it: a look that fails says it as any other folder left, and what it met - a failure no place
    /// made, or a place the walk could not see past - is handed to the clause in its own words (<see cref="KnownCauses.Words"/>),
    /// said beside the take-back's failure, never dropped.
    /// </summary>
    /// <param name="run">The run the start was making.</param>
    /// <param name="untold">What the look met, in its own words; null where it answered.</param>
    private bool Emptied(OrchestratorLayout run, out string? untold)
    {
        untold = null;

        try
        {
            return _store.LeftEmpty(run.Directory);
        }
        catch (Exception unread) when (KnownCauses.UnplacedOrPlace(unread))
        {
            untold = KnownCauses.Words(unread);
            return false;
        }
    }

    /// <summary>
    /// The start of every session of a run already made - a resume and an answer alike - inside the repository's one
    /// section, which a deletion decides in too: the run still there - one deleted since the session looked at it
    /// refused by name, with no owner written beside it - the test for another unfinished run, leaving out
    /// <paramref name="run"/>, the run's owner claimed - refused where a live one holds it, a dead one reclaimed and said -
    /// and a request no engine took handed on to the session in the run's state before its file is removed, joined with one a
    /// session before was handed and left, which is taken up and said - over a run that ended done, whose state hands nothing
    /// on, closed instead - and a copy of one that asks nothing - closed, taken back by <c>stop-orchestrator --now</c> or acted
    /// on - removed, each said for what it is (<see cref="FlowRunOwner.Claim"/>,
    /// <see cref="FlowRunClaimed.Handed"/>): never held by this process alone, so a session that ends, is refused or dies
    /// before its engine acts on it leaves it for the next claim. One that cannot be taken - it does not read, or it reads
    /// and cannot be removed - is never passed over by a session that could not apply it: the claim is refused
    /// (<see cref="HarnessExit.Refused"/>), in words that say what holds and what lets the run be claimed again
    /// (<see cref="FlowStopAsked.NotTaken"/>), no owner written - and one whose own write fails, of the run's state or of its
    /// owner, is refused as well, saying which file and what the claim had made of a request by then. Once the claim's last
    /// look at the owner has found it gone, or none, and what <c>stop.json</c> asks and the run's state have read - every
    /// refusal of the claim's but the sweep's own passed - and before the claim takes it, every run of the repository is swept
    /// (<paramref name="sweep"/>), which ends what a dead engine left before this session runs beside it, and a session
    /// where it keeps a record because its session holds this very process is refused, the owner file left as it was: a
    /// session of the run inside it would be ended with it by the next command run from outside, which ends what the
    /// record names. Swept there, what it keeps is never older than the claim - an owner seen gone inside the section
    /// cannot come back, and a live one is never claimed - so an owner the command saw standing - one an answer was handed
    /// to and waited on - and gone since is swept with the rest. The claim marks the run's state as this engine's start
    /// before it writes the owner (<see cref="FlowRunOwner.Claim"/>), so no reader of the run, finding its owner live before
    /// it reads the state - as every reader does (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>) -
    /// takes what the session before left the state saying for this engine's; a claim let go before its session wrote
    /// anything takes the mark back with it, once its owner is removed.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="run">The run the session is for.</param>
    /// <param name="sweep">Sweeps every run of the repository, inside the section.</param>
    /// <param name="command">The command beginning the session, which a refusal says to run from outside.</param>
    /// <param name="cancellationToken">Stops the read of the main tree, before anything is written.</param>
    /// <returns>
    /// What is said of a dead owner reclaimed; what the run's state holds of the requests asked of its engine as the claim
    /// left it, the request handed on to the session among it; and what the claim says of what it took - taken up, closed or
    /// a copy removed (<see cref="FlowRunClaimed.TakenUp"/>, <see cref="FlowRunOwner.Claim"/>).
    /// </returns>
    /// <exception cref="HarnessException">
    /// The run is gone, another run of the repository is unfinished, a live engine owns the run, or the sweep keeps a record
    /// whose session holds this very process (<see cref="HarnessExit.Refused"/>); the run's state does not read, so its start
    /// cannot be marked (<see cref="FlowRunOwner.Claim"/>); or a request left for an engine that ended cannot be taken
    /// (<see cref="HarnessExit.Refused"/>). Each comes before the owner is written. A place
    /// the walk could not see past that the claim meets is refused so too, in the refusal of the place, which it carries
    /// (<see cref="KnownCauses.Refusal"/>, <see cref="HarnessExit.Refused"/>) - never raised bare.
    /// </exception>
    public async Task<FlowRunClaimed> ClaimAsync(HarnessLayout layout, OrchestratorLayout run, Func<ChildSweep> sweep, string command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        try
        {
            return await ClaimHeldAsync(layout, run, sweep, command, cancellationToken).ConfigureAwait(false);
        }
        catch (UntoldPathException untold)
        {
            // A place the walk could not see past that the claim meets - the run's record or another run's, the section's
            // lock, the run's owner or its state as its start is marked, a request an engine left - refuses the claim as
            // every refusal of it does: in the refusal of the place, carried on (KnownCauses.Refusal), which each command
            // that claims a run answers as it answers any refusal of its claim - its records named, its line in the run's
            // log, and an answer it handed over said to stay in the inbox (FlowService.AnswerAsync).
            throw KnownCauses.Refusal(untold);
        }
    }

    /// <summary>The claim <see cref="ClaimAsync"/> makes, a place it meets raised bare for it to refuse the claim by.</summary>
    private async Task<FlowRunClaimed> ClaimHeldAsync(HarnessLayout layout, OrchestratorLayout run, Func<ChildSweep> sweep, string command, CancellationToken cancellationToken)
    {
        var differing = await DifferingAsync(layout, run.Name, cancellationToken).ConfigureAwait(false);

        return AcrossRuns(layout, () =>
        {
            // Read strictly, a record that does not read refusing the claim, and held to be the run the command read: one
            // deleted since, or another made by its name, is taken by no session of this one - the one owner of a run gone
            // handed the record as read and the run as the command read it, so it is read and looked at once and judged against
            // what the command read, never against a layout read as the record just read (OrchestrationStore.GoneAsRead).
            if (_store.GoneAsRead(run, _store.ReadOrchestrator(run)) is { } gone)
            {
                throw OrchestratorGoneException.Raised(gone);
            }

            RefuseAnotherUnfinished(layout, run.Name, differing);

            // Before the claim, which nothing after it undoes: a run refused below may be taken up all the same.
            ownBuilds?.Took(run.Directory);

            return new FlowRunOwner(_store, _identity, _clock).Claim(run, taking: () =>
            {
                if (sweep().Refusal($"run '{run.Name}' was not taken", "a session of the run inside it would be ended with it by the next command run from outside", command) is { } holding)
                {
                    throw new HarnessException(HarnessExit.Refused, holding);
                }
            });
        }, cancellationToken);
    }

    /// <summary>
    /// The name <c>--run</c> gave, where nothing is there by it: a run's record refused as taken
    /// (<see cref="OrchestrationStore.NameTaken"/>: one being deleted as being deleted), and a directory that holds
    /// none refused as well - save one that stands empty, what a removal left (<see cref="OrchestrationStore.LeftEmpty"/>),
    /// which is no run and which the start takes over - and whether its folder stands so, empty, rather than gone.
    /// </summary>
    private (string Name, bool Emptied) New(HarnessLayout layout, string given)
    {
        var run = OrchestratorLayout.Of(layout, given);

        // By the one owner of a name a run holds: one whose deletion has begun is refused as being deleted, never as one a
        // resume goes on with.
        if (_store.NameTaken(run) is { } taken)
        {
            throw new HarnessException(HarnessExit.Refused, taken.Refusal);
        }

        var stands = _fileSystem.KindOf(run.Directory) != PathKind.None;

        if (stands && !_store.LeftEmpty(run.Directory))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{run.Directory}' is there and holds no run's record ('{run.RecordFile}'); --run names a new run, and a run is never made over what something else left there. "
                + "Nothing was changed: remove it, or name the run otherwise.");
        }

        return (given, stands);
    }

    /// <summary>
    /// What a start of a run would be refused by here, asked before one: another unfinished run, and a name given that is
    /// taken - by the very tests <see cref="CreateAsync"/> makes inside the repository's section, which stay its last word, for
    /// another start may come between. Nothing is claimed, swept or written.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="wantedName">The name the run is to have; null for the next r&lt;N&gt;.</param>
    /// <param name="cancellationToken">Stops the read of the main tree.</param>
    /// <returns>The name the run would have, and each refusal met.</returns>
    internal async Task<(string Name, IReadOnlyList<HarnessException> Refusals)> LookAsync(HarnessLayout layout, string? wantedName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var differing = await DifferingAsync(layout, leavingOut: null, cancellationToken).ConfigureAwait(false);
        var refusals = new List<HarnessException>();
        var name = wantedName;

        Weighed(() => RefuseAnotherUnfinished(layout, leavingOut: null, differing));
        Weighed(() => name = wantedName is { } given ? New(layout, given).Name : NextName(layout));

        return (name ?? "r1", refusals);

        void Weighed(Action test)
        {
            try
            {
                test();
            }
            catch (HarnessException refused) when (KnownCauses.Answerable(refused))
            {
                refusals.Add(refused);
            }
        }
    }

    /// <summary>
    /// Which of the paths a commit owes in the ledgers of every run but <paramref name="leavingOut"/> git does not ignore
    /// and the main tree holds otherwise than its HEAD (<see cref="FoldLedger.DifferingAsync"/>), read before the repository's section, which is
    /// synchronous - and read only where such a ledger holds one, the one question it answers; null where none does, or
    /// where every ledger that might cannot be read, which the section says. A commit made between the read and the
    /// section only counts a fold uncommitted that is committed by then, never the other way round: a run that folds
    /// meanwhile has a live owner, which the section refuses.
    /// </summary>
    private async Task<IReadOnlySet<string>?> DifferingAsync(HarnessLayout layout, string? leavingOut, CancellationToken cancellationToken)
    {
        var owed = new List<string>();

        foreach (var other in _store.Orchestrators(layout).Where(other => !string.Equals(other.Name, leavingOut, StringComparison.Ordinal)))
        {
            try
            {
                owed.AddRange(FoldLedger.OwedPaths(_store.ReadFolds(other)));
            }
            catch (HarnessException caught) when (KnownCauses.Answerable(caught))
            {
                // The section reads it again, and says it cannot be read.
            }
        }

        if (owed.Count == 0)
        {
            return null;
        }

        return await FoldLedger.StandingAsync(_git, _fileSystem, layout.MainCheckoutRoot, owed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Refuses where any run but <paramref name="leavingOut"/> is unfinished and has work in the tree, or where what it
    /// holds cannot be told; <paramref name="differing"/> is what the main tree holds otherwise than its HEAD, null where
    /// it was not read.
    /// </summary>
    private void RefuseAnotherUnfinished(HarnessLayout layout, string? leavingOut, IReadOnlySet<string>? differing)
    {
        foreach (var other in _store.Orchestrators(layout))
        {
            if (string.Equals(other.Name, leavingOut, StringComparison.Ordinal))
            {
                continue;
            }

            // What the other run holds, read as one held to it (OrchestrationStore.RecordsOfTheRun): one deleted as it is
            // read - gone from the moment its deletion begins - is passed over, never its removal failing this start.
            if (_store.RecordsOfTheRun(other, () => Unfinished(other, differing)) is { Read: { } why })
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"run '{other.Name}' of this repository is unfinished ({why}): resume-orchestrator {other.Name} or answer-orchestrator {other.Name} goes on with it, delete-orchestrator {other.Name} ends it");
            }
        }
    }

    /// <summary>Why <paramref name="other"/> is unfinished and holds work in the tree, or cannot be told not to; null where it is not the run this test refuses.</summary>
    private string? Unfinished(OrchestratorLayout other, IReadOnlySet<string>? differing)
    {
        FlowState? state;
        var owner = new FlowRunOwner(_store, _identity, _clock);

        try
        {
            if (owner.Live(other) is not null)
            {
                return "running; owned by a live engine";
            }

            state = _store.ReadFlowState(other);
        }
        catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
        {
            // It may hold work in the tree, so it refuses the start too, named with why and the ways on.
            throw KnownCauses.InOtherWords(met, unread => $"whether run '{other.Name}' of this repository is unfinished cannot be told: {ReportText.Sentence(unread)} The way on: "
                + ListedUnread.WayOn(met, OrchestrationReports.Line(OrchestratorService.ListCommand, other.Name), owner.MayBeLive(other) ? null : $"{OrchestrationReports.Line(OrchestratorService.DeleteCommand, other.Name)} deletes it"));
        }

        if (state is null || state.Status is not (nameof(FlowRunStatus.Running) or nameof(FlowRunStatus.Paused) or nameof(FlowRunStatus.Stopped) or nameof(FlowRunStatus.Failed)))
        {
            return null;
        }

        var status = state.Status.ToLower(CultureInfo.InvariantCulture);
        var agents = _store.Agents(other);

        // A folder with no record names no agent, so it holds no worktree; one whose record is there and does not read may.
        if (agents.FirstOrDefault(entry => entry is { Record: null, Unrecorded: false }) is { } unreadable)
        {
            return $"{status}, and whether its agent '{unreadable.Name}' holds a worktree cannot be told: {unreadable.Problem!.TrimEnd('.')}";
        }

        // An agent that only reads holds a tree of its own, and nothing in it is ever folded: no work of the tree's is in it.
        var open = agents.Count(entry => entry.Record is { State: AgentStates.Live, Reads: false } record && record.Worktree is not null);
        int uncommitted;

        try
        {
            uncommitted = FoldLedger.Uncommitted(_store.ReadFolds(other), differing).Count;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return $"{status}, and whether its ledger holds a fold not yet committed cannot be told: {ex.Message.TrimEnd('.')}";
        }

        List<string> held = [];

        if (open > 0)
        {
            held.Add($"{open.ToString(CultureInfo.InvariantCulture)} agent{(open == 1 ? string.Empty : "s")} with worktree{(open == 1 ? string.Empty : "s")} still open");
        }

        if (uncommitted > 0)
        {
            held.Add($"{uncommitted.ToString(CultureInfo.InvariantCulture)} fold{(uncommitted == 1 ? string.Empty : "s")} in its ledger not yet committed");
        }

        return held.Count > 0 ? $"{status}; {ReportText.Clauses(held, "and")}" : null;
    }

    /// <summary>
    /// The next <c>r&lt;N&gt;</c>: one more than the highest under the orchestrators directory, so a run's name is never
    /// one in use and names grow with the runs while they are kept; a deleted run's name is given again only where no
    /// later run was made.
    /// </summary>
    private string NextName(HarnessLayout layout)
    {
        var highest = 0;

        if (_fileSystem.KindOf(layout.OrchestratorsDirectory) != PathKind.None)
        {
            foreach (var directory in _fileSystem.EnumerateDirectories(layout.OrchestratorsDirectory))
            {
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));

                if (name.Length > 1 && name[0] == 'r' && int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var taken))
                {
                    highest = Math.Max(highest, taken);
                }
            }
        }

        return $"r{(highest + 1).ToString(CultureInfo.InvariantCulture)}";
    }
}

/// <summary>A tree a run works in, as its paths are held to this machine's limit.</summary>
/// <param name="Result">Whether the longest path in it stays within the limit, with what it needs and what it may have.</param>
/// <param name="Tree">The tree.</param>
/// <param name="What">What of the run is reckoned in it, as a refusal says it after a dash.</param>
/// <param name="Counted">What the longest path's build was counted by; null where the longest is a file the tree holds, or no build is.</param>
public sealed record RunTreePaths(PathBudgetResult Result, string Tree, string What, CountedReserve? Counted);

/// <summary>
/// The path budget at a run's start: whether the longest path in each tree the workflow can make stays within this machine's path limit, with the margin to spare. Those trees are its agents'
/// worktrees, each counted with what the worktree's own check counts below it (<see cref="WorktreeRoom"/>) and with each <c>.legs/&lt;key&gt;</c> copy and each
/// <c>.m/&lt;key&gt;&lt;mark&gt;-&lt;n&gt;</c> worker its legs keep in it, as a copy's own check counts each (<see cref="CopyPathBudget"/>); the copies and workers its leg steps keep in the main
/// checkout, where they name no agent; and the copy of a commit a sweep with a <c>base</c> works in. A workflow that makes none of them is asked for none. A copy whose build
/// passes the limit fails as compile errors in files nobody touched, so it is asked before the run makes one.
/// </summary>
public static class FlowRunPaths
{
    /// <summary>Checks the longest path <paramref name="tree"/> and the copies and workers inside it make, against the margin and the limit the repository's settings declare.</summary>
    /// <param name="budget">Reckons a path against this machine's limit.</param>
    /// <param name="settings">The repository's worktree settings: the margin, and a limit of its own where it declares one.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="copied">Each variant a leg of the run builds in a copy, <c>.legs/&lt;key&gt;</c> below the tree.</param>
    /// <param name="swept">Each variant a sweep of the run keeps workers of, <c>.m/&lt;key&gt;&lt;mark&gt;-&lt;n&gt;</c> below the tree.</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    /// <param name="written">
    /// The longest path, relative to the tree, of a file the tree holds - one the repository tracks
    /// (<see cref="WorktreeRoom.ForFilesAsync"/>), or one a work item says it writes - in the tree and in every copy and
    /// worker of it, which hold the tree's files; 0 where none is said.
    /// </param>
    /// <param name="builds">What a build on this machine adds below the tree itself (<see cref="WorktreeRoom.ForBuilds"/>).</param>
    /// <param name="made">Whether the run makes the tree, and so the files it holds; where it stands already, they count in its copies alone.</param>
    /// <returns>Whether the longest path stays within the budget, and what its build was counted by.</returns>
    public static (PathBudgetResult Result, CountedReserve? Counted) Check(
        IPathBudget budget,
        WorktreeSettings settings,
        string tree,
        IReadOnlyList<VariantKey> copied,
        IReadOnlyList<VariantKey> swept,
        PathReserves reserves,
        int written = 0,
        DeepestBuild builds = default,
        bool made = true)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(copied);
        ArgumentNullException.ThrowIfNull(swept);
        ArgumentNullException.ThrowIfNull(reserves);

        // The longest thing kept inside the tree, below it: a file it holds, the build a leg of this
        // machine makes in the tree itself, or a copy a leg works in or a mutation worker - each with its build directory
        // below it, its variant's own or the worker's build/<key>, and the build below that, or the file, which a copy
        // holds as the tree does.
        var deepest = builds;

        if (made)
        {
            Longer(written, null);
        }

        foreach (var variant in copied)
        {
            var copy = LegCopies.PathOf(tree, variant);

            Inside(copy, variant.DirectoryUnder(copy), variant);
        }

        foreach (var variant in swept)
        {
            var workers = MutationWorkers.Of(tree, variant);

            Inside(workers.PathOf(1), workers.BuildDirectoryOf(1), variant);
        }

        return (budget.Check(tree, deepest.Length, settings.PathBudgetMargin, settings.PathLimit), deepest.Counted);

        // What a copy or a worker inside the tree adds below it: its own path, and the deeper of its build directory with
        // the build below that and the file, which it holds as the tree does.
        void Inside(string copy, string buildDirectory, VariantKey variant)
        {
            var above = copy.Length - Path.TrimEndingDirectorySeparator(tree).Length;

            Longer(above + written, null);

            if (variant.Buildable)
            {
                var counted = reserves.For(variant);

                Longer(above + CopyPathBudget.BuildBelow(copy, buildDirectory, counted?.Length ?? 0), counted);
            }
        }

        void Longer(int length, CountedReserve? counted)
        {
            if (length > deepest.Length)
            {
                deepest = new DeepestBuild(length, counted);
            }
        }
    }

    /// <summary>What a run of <paramref name="definition"/> is refused with at its start where a tree it can make passes the path budget; null where each stays within it.</summary>
    /// <param name="budget">Reckons a path against this machine's limit.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The workflow, as it was read.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    /// <param name="written">The longest path, relative to the tree, of a file the tree holds; 0 where none is said (<see cref="Check"/>).</param>
    /// <param name="submodule">The longest git directory of a submodule the tree holds, from the repository's (<see cref="WorktreeRoom.TooLongForGit"/>); null where it holds none.</param>
    /// <returns>What a refusal says where a path is too long; null where each fits.</returns>
    public static string? RefusalAtStart(IPathBudget budget, HarnessContext context, string run, WorkflowDefinition definition, string platformKey, PathReserves reserves, int written = 0, string? submodule = null)
        => TooLongAtStart(budget, context, run, definition, platformKey, reserves, written, submodule) is { } over
            ? $"run '{run}' of '{definition.Name}' would work in paths too long for this machine - {over.What}: {over.Why} Nothing was made."
            : null;

    /// <summary>
    /// What the path budget says of a run of <paramref name="definition"/> of whose trees one passes it, with what its build was counted by and
    /// what would let it fit (<see cref="PathReserves.Mend"/>); null where each stays within it. What a run's
    /// start is refused by, a plan's item is held to, and init says of a repository whose path is too long already.
    /// </summary>
    /// <param name="budget">Reckons a path against this machine's limit.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The workflow, as it was read.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    /// <param name="written">The longest path, relative to the tree, of a file the tree holds; 0 where none is said (<see cref="Check"/>).</param>
    /// <param name="submodule">The longest git directory of a submodule the tree holds, from the repository's (<see cref="WorktreeRoom.TooLongForGit"/>); null where it holds none.</param>
    /// <returns>Which of the run's trees it is, and why it is too long.</returns>
    public static (string What, string Why)? TooLongAtStart(IPathBudget budget, HarnessContext context, string run, WorkflowDefinition definition, string platformKey, PathReserves reserves, int written = 0, string? submodule = null)
    {
        if (AtStart(budget, context, run, definition, platformKey, reserves, written) is not { Result.IsWithinBudget: false } over)
        {
            return BorrowsTooLong(context, run, definition, platformKey, submodule) is { } unfollowed
                ? ("the deepest of its agents' worktrees and of the copies it makes of a tree", unfollowed)
                : null;
        }

        return (over.What, over.Result.Describe(over.Tree)
            + PathReserves.Mend(over.Result, over.Counted, reserve => AtStart(budget, context, run, definition, platformKey, reserves.With(reserve), written)!.Result));
    }

    /// <summary>
    /// The path budget of a run of <paramref name="definition"/> at its start: that of the tree of its which needs the longest path; null where the workflow can make none. Its agents' worktrees
    /// are named by the longest name it gives an agent (<see cref="OrchestrationRules.LongestGeneratedAgentName"/>), and the variants are those of every leg this machine runs that a leg step of
    /// the run may name - every leg a step names through its <c>legs</c>, leg sets read out, and every declared leg where one names none - copied where the leg
    /// works in a copy there (<see cref="LegTrees.InLocalCopy"/>), and swept where a <c>check-mutations</c> step names them, the repository declares mutation arms and a sweep can read the build.
    /// </summary>
    /// <param name="budget">Reckons a path against this machine's limit.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The workflow, as it was read.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    /// <param name="written">The longest path, relative to the tree, of a file the tree holds; 0 where none is said (<see cref="Check"/>).</param>
    public static RunTreePaths? AtStart(IPathBudget budget, HarnessContext context, string run, WorkflowDefinition definition, string platformKey, PathReserves reserves, int written = 0)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        var config = context.Config;
        var settings = config.Worktrees;
        var most = new FlowInstanceCaps(definition).MostAgents();

        // An agent asks for legs itself as its steps do, in its own tree, so every copy the run's legs work in is counted there; a sweep is no
        // agent's to ask for, and only the one that names an agent keeps workers in its tree.
        var copied = new List<VariantKey>();
        var swept = new List<VariantKey>();
        var (copiedInMain, sweptInMain, sweptOfCommit) = (new List<VariantKey>(), new List<VariantKey>(), new List<VariantKey>());

        foreach (var step in WorkflowFiles.Steps(definition).Select(entry => entry.Step).Where(step => step.Type is { } type && WorkflowStepTypes.LegSteps.Contains(type)))
        {
            foreach (var (leg, variant, inCopy) in BuiltHere(step, context, platformKey))
            {
                if (inCopy)
                {
                    copied.Add(variant);

                    if (step is { In: null, Base: null })
                    {
                        copiedInMain.Add(variant);
                    }
                }

                // Only what a sweep really builds: none where the repository declares no arms, nor of a leg whose build no sweep can read.
                if (step.Type == "check-mutations"
                    && config.Mutations.Registry is not null
                    && MutationService.Unsweepable(config, [new SelectedLeg(variant.DirectoryName, leg)]).Count == 0)
                {
                    (step.Base is not null ? sweptOfCommit : step.In is not null ? swept : sweptInMain).Add(variant);
                }
            }
        }

        var trees = new List<RunTreePaths>();

        if (most > 0)
        {
            Reckon(
                LongestAgentTree(context, run, most),
                "the deepest of its agents' worktrees with the copies and workers its leg steps keep inside it",
                copied,
                swept,
                WorktreeRoom.ForBuilds(config, platformKey, reserves),
                made: true);
        }

        if (copiedInMain.Count + sweptInMain.Count > 0)
        {
            Reckon(
                context.Layout.MainCheckoutRoot,
                "the main checkout with the copies and workers its leg steps keep inside it",
                copiedInMain,
                sweptInMain,
                DeepestBuild.None,
                made: false);
        }

        if (sweptOfCommit.Count > 0)
        {
            Reckon(
                OrchestratorLayout.Of(context.Layout, run).SweepCopy(run),
                "the copy of a commit a sweep of its works in with the workers kept inside it",
                [],
                sweptOfCommit,
                DeepestBuild.None,
                made: true);
        }

        return trees.MaxBy(tree => tree.Result.RequiredLength);

        void Reckon(string tree, string what, IReadOnlyList<VariantKey> copies, IReadOnlyList<VariantKey> sweeps, DeepestBuild builds, bool made)
        {
            var (result, counted) = Check(budget, settings, tree, copies, sweeps, reserves, written, builds, made);

            trees.Add(new RunTreePaths(result, tree, what, counted));
        }
    }

    /// <summary>
    /// What a run of <paramref name="definition"/> says at its start of each copy whose builds would pass the path budget though the run goes on without them: the copy its red tests are run again in, and
    /// the worktree its advisor tests in. Neither refuses the start, for no step of the work needs it: such a red test is left untold (<see cref="RedProof"/>) and the advisor answers without the tests.
    /// </summary>
    /// <param name="budget">Reckons a path against this machine's limit.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The workflow, as it was read.</param>
    /// <param name="platformKey">This machine's operating system, as a leg names one.</param>
    /// <param name="reserves">How long a path below its build directory each variant's build is counted to make.</param>
    /// <param name="written">The longest path, relative to the tree, of a file the tree holds; 0 where none is said (<see cref="Check"/>).</param>
    /// <returns>A sentence for each, naming the copy and its length; empty where each fits.</returns>
    public static IReadOnlyList<string> WarningsAtStart(IPathBudget budget, HarnessContext context, string run, WorkflowDefinition definition, string platformKey, PathReserves reserves, int written = 0)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        var config = context.Config;
        var layout = OrchestratorLayout.Of(context.Layout, run);
        var steps = WorkflowFiles.Steps(definition).Select(static entry => entry.Step).ToList();
        var tests = steps.Where(static step => step.Type == "test").ToList();
        var said = new List<string>();

        if (tests.Count > 0)
        {
            var copies = new List<string> { layout.RerunCopy(agent: null) };

            if (new FlowInstanceCaps(definition).MostAgents() is > 0 and var most)
            {
                copies.Add(layout.RerunCopy(Path.GetFileName(LongestAgentTree(context, run, most))));
            }

            Tell(copies.MaxBy(static copy => copy.Length)!, tests, "the copy its red tests are run again in", "such a test is left untold, and its step ends red");
        }

        if (definition.Advisor is not null)
        {
            Tell(layout.AdvisorTests(OrchestratorLayout.AskingAtOnce), steps, "the worktree its advisor runs tests in", "the advisor is told why and answers without them");
        }

        return said;

        void Tell(string tree, IReadOnlyList<WorkflowStep> by, string what, string otherwise)
        {
            var copied = by.Where(static step => step.Type is { } type && WorkflowStepTypes.LegSteps.Contains(type))
                .SelectMany(step => BuiltHere(step, context, platformKey))
                .Where(static built => built.InCopy)
                .Select(static built => built.Variant)
                .Distinct()
                .ToList();
            var (over, counted) = Reckoned(reserves);

            if (!over.IsWithinBudget)
            {
                said.Add($"run '{run}' of '{definition.Name}' goes on, but {what} is too deep for a build on this machine: {over.Describe(tree)}{PathReserves.Mend(over, counted, reserve => Reckoned(reserves.With(reserve)).Result)} Until it fits, {otherwise}.");
            }

            (PathBudgetResult Result, CountedReserve? Counted) Reckoned(PathReserves counting)
                => Check(budget, config.Worktrees, tree, copied, [], counting, written, WorktreeRoom.ForBuilds(config, platformKey, counting));
        }
    }

    /// <summary>The worktree with the longest name of a run that makes at most <paramref name="most"/> agents.</summary>
    private static string LongestAgentTree(HarnessContext context, string run, long most)
    {
        var digits = OrchestrationRules.LongestGeneratedAgentName(most, run) - OrchestrationRules.GeneratedAgentPrefix.Length;
        var root = WorktreeAddress.Plain(run).PathUnder(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root));

        return Path.Combine(root, OrchestrationRules.GeneratedAgentPrefix + new string('9', digits));
    }

    /// <summary>
    /// Why git could not follow what the trees of a run of <paramref name="definition"/> borrow of the main checkout (<see cref="WorktreeRoom.TooLongForGit"/>), each counted where a step can make it: its
    /// agents' worktrees; the copy a test step's red tests are run again in, an agent's or the main checkout's; the advisor's copies, for any question of a run, whose workflow names one; and the copy of a
    /// commit a sweep with a <c>base</c> works in. Null where git follows each, and where the run can make none.
    /// </summary>
    private static string? BorrowsTooLong(HarnessContext context, string run, WorkflowDefinition definition, string platformKey, string? submodule)
    {
        var layout = OrchestratorLayout.Of(context.Layout, run);
        var steps = WorkflowFiles.Steps(definition).Select(static entry => entry.Step).ToList();
        var trees = new List<string>();

        if (new FlowInstanceCaps(definition).MostAgents() is > 0 and var most)
        {
            var tree = LongestAgentTree(context, run, most);

            trees.Add(tree);

            if (steps.Exists(static step => step.Type == "test"))
            {
                trees.Add(layout.RerunCopy(Path.GetFileName(tree)));
            }
        }

        if (steps.Exists(static step => step is { Type: "test", In: null }))
        {
            trees.Add(layout.RerunCopy(agent: null));
        }

        if (definition.Advisor is not null)
        {
            trees.AddRange(layout.LongestAdvisorCopies);
        }

        if (steps.Exists(static step => step is { Type: "check-mutations", Base: not null }))
        {
            trees.Add(layout.SweepCopy(run));
        }

        return trees.Count == 0 ? null : WorktreeRoom.TooLongForGit(platformKey, context.Layout.MainCheckoutRoot, trees, submodule);
    }

    /// <summary>Each leg <paramref name="step"/> may name that this machine builds, with its variant and whether it works in a copy of its tree (<see cref="LegTrees.InLocalCopy"/>).</summary>
    private static IEnumerable<(LegConfig Leg, VariantKey Variant, bool InCopy)> BuiltHere(WorkflowStep step, HarnessContext context, string platformKey)
        => LegsOf(step, context.Config)
            .Where(leg => LegTrees.BuildsHere(leg, platformKey))
            .Select(leg => (leg, VariantKey.For(context.Config, leg, platformKey), LegTrees.InLocalCopy(context, leg, here: null, LocalTrees.AsConfigured)));

    /// <summary>The legs <paramref name="step"/> may name: those its <c>legs</c> names, leg sets read out; every declared leg where it names none.</summary>
    private static IEnumerable<LegConfig> LegsOf(WorkflowStep step, HarnessConfig config)
    {
        if (step.Legs.Count == 0)
        {
            return config.Legs.Values;
        }

        return step.Legs
            .SelectMany(name => config.LegSets.TryGetValue(name, out var set) ? set : [name])
            .Distinct(StringComparer.Ordinal)
            .Where(config.Legs.ContainsKey)
            .Select(name => config.Legs[name]);
    }
}
