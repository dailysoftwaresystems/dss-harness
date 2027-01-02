using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration;

/// <summary>One agent directory's record, or why it has none that can be read.</summary>
/// <param name="Place">
/// The directory's place, as the listing found it (<see cref="OrchestratorLayout.AgentPlacesIn"/>): what whoever goes over
/// the listed agents names their records by, asked no more - so a link put at one since is that agent's problem where its
/// records are read, never the end of the listing of every other.
/// </param>
/// <param name="Record">The record; null where <paramref name="Problem"/> says why.</param>
/// <param name="Problem">Why no record could be read there; null where one was.</param>
public sealed record AgentEntry(AgentPlace Place, AgentRecord? Record, string? Problem)
{
    /// <summary>The directory's name.</summary>
    public string Name => Place.Name;

    /// <summary>
    /// Whether the directory holds no record at all, so names no agent: a crash or a full disk between the directory and its
    /// record left it, or a step whose agent was never made. It stands in the way of nothing - it is no open agent, holds no
    /// worktree, and delete-agent and delete-orchestrator take it away - where a record that is there and does not read is an
    /// agent nothing can be told of.
    /// </summary>
    public bool Unrecorded { get; init; }
}

/// <summary>
/// Why a record of the store was not read, for a reader that answers anyway and says so in its own words: why, and which
/// trouble it names - the record is there and does not read as one, or this process could not read it at all - which the
/// reader words by (<see cref="How"/>) and picks its exit by (<see cref="Exit"/>), as the store's own reads tell the two
/// apart (<see cref="OrchestrationStore.HowUnread(bool)"/>, <see cref="OrchestrationStore.ExitOf"/>).
/// </summary>
/// <param name="Why">Why, as the read gave it.</param>
/// <param name="AsOne">Whether the record is there and does not read as one; false where this process could not read it at all.</param>
public sealed record StoreUnread(string Why, bool AsOne)
{
    /// <summary>How it is said: <c>does not read</c> or <c>could not be read</c> (<see cref="OrchestrationStore.HowUnread(bool)"/>).</summary>
    public string How => OrchestrationStore.HowUnread(AsOne);

    /// <summary>The exit a reader that stops on it answers, as the store's own read would (<see cref="OrchestrationStore.ExitOf"/>).</summary>
    public int Exit => OrchestrationStore.ExitOf(AsOne);
}

/// <summary>
/// An extract found not to read that a read of the graph could not take out (<see cref="OrchestrationStore.DeleteGraphExtract"/>):
/// why, and whether it is marked for the graph's next sync to make again (<see cref="OrchestrationStore.GraphExtractsUnread"/>)
/// - which a mark that could not be written leaves to the reads alone.
/// </summary>
/// <param name="Why">Why it could not be taken out, and why it could not be marked where it was not.</param>
/// <param name="Marked">Whether it is marked for the graph's next sync to make again.</param>
public sealed record GraphExtractLeft(string Why, bool Marked)
{
    /// <summary>
    /// What a take-out did with an extract found not to read, as a read says it after the extract's <c>it</c> - the one
    /// wording of it, beside what then becomes of it (<see cref="ThenOf"/>): taken out of the graph, or why it could not be.
    /// </summary>
    /// <param name="left">What the take-out left there: null where it took the extract out.</param>
    public static string TakeOutOf(GraphExtractLeft? left)
        => left is null ? "was taken out of the graph" : $"could not be taken out of the graph: {left.Why}";

    /// <summary>
    /// What then becomes of extracts a read found untold, as it says it after why - the one wording of it: the graph's next
    /// sync makes again each not there or taken out, and each left there that is marked for it; the next read that meets one
    /// left there before then tries again to take it out - where one could not be marked, the reads alone, after which the
    /// sync makes again what it finds not there. Said of one extract or of many.
    /// </summary>
    /// <param name="untold">Each extract found untold, as its take-out left it: null where none is left there - not there, or taken out.</param>
    public static string ThenOf(IReadOnlyCollection<GraphExtractLeft?> untold)
    {
        ArgumentNullException.ThrowIfNull(untold);

        var one = untold.Count == 1;
        var them = one ? "it" : "them";
        var meets = one ? "it" : "an extract left there";

        return untold.All(left => left is null)
            ? $"the graph's next sync makes {them} again"
            : untold.All(left => left is not { Marked: false })
                ? $"the graph's next sync makes {them} again - {(one ? "it is left there" : "each left there")} marked for it - and the next read that meets {meets} before then tries again to take it out"
                : $"the next read that meets {meets} tries again to take it out, and the graph's next sync makes again what it finds not there or marked";
    }
}

/// <summary>
/// Why the index of the views of a run's codebase graph could not be kept, for one that needs none and goes on
/// (<see cref="OrchestrationStore.ViewsIndexUnkept"/>): the index is taken out, or stands as it was.
/// </summary>
/// <param name="Why">What stopped it, saying nothing of what became of the command that kept it (<see cref="HarnessException.CauseOf"/>).</param>
/// <param name="Left">Why the index's record could not be taken out either, so it stands as it was; null where it is out, as it is once its record is gone, whatever became of its journal.</param>
/// <param name="Unread">Whether a view's record that is there and does not read as one stopped it, which that view's next sync makes again.</param>
public sealed record GraphViewsIndexUnkept(string Why, string? Left, bool Unread);

/// <summary>
/// Reads and writes orchestrators' and agents' records, strictly: a record that does not read as exactly what it must be
/// is named with why, and never read as absent or guessed at - a record read "as best it can be" is how a fold ends up
/// subtracting the wrong set, and how a closed agent is folded again. Its reads take one of two shapes. Most refuse such
/// a record (<see cref="HarnessExit.Refused"/>, marked <see cref="HarnessException.Unreadable"/>) and fail one this
/// process could not read at all - the disk would not give it - saying why (<see cref="HarnessExit.FileFailed"/>,
/// unmarked): a reader that goes on without a record tells the two apart by that mark alone
/// (<see cref="HowUnread(Exception)"/>). The rest answer instead, each saying which trouble it met: the reads for a
/// reader that answers anyway - the frozen definition, the record of affected tests, a test step's proof - hand back why
/// typed by it (<see cref="StoreUnread"/>, by <see cref="ReadDefinitionOrWhy"/>, <see cref="ReadAffectedTestsOrWhy"/> and
/// <see cref="ReadProofOrWhy"/>), which their reader words (<see cref="HowUnread(bool)"/>) and picks its exit by
/// (<see cref="ExitOf"/>); the records of the codebase graph its sync makes again - its symbols and a resolver's record -
/// warn that they do not read and answer none (<see cref="ReadGraphResolved{T}(string, string)"/>); the
/// base's manifest and a view answer the refusal of one that does not read beside none, for every sync, write and read of
/// the graph that meets one to say or act on (<see cref="ReadGraphManifestOrNull"/>, <see cref="ReadGraphViewOrNull"/>); an
/// extract answers why it does not read beside none (<see cref="ReadGraphExtract"/>); a view's rebase hands its read's
/// refusal back (<see cref="RebaseGraphView"/>); and the listing of a run's agents answers each record that does not read
/// with why (<see cref="Agents"/>, <see cref="AgentEntry.Problem"/>). Each of those still fails a record this process
/// could not read at all where it answers no why of its own.
/// </summary>
/// <param name="fileSystem">Reads and writes the records.</param>
/// <param name="output">Tells a front end each record written (<see cref="RecordWritten"/>), what it is and where.</param>
/// <param name="sections">The sections the records are decided in, each named by the file this store names for it (<see cref="IRecordSections"/>).</param>
/// <param name="clock">The clock the store reads (<see cref="Clock"/>); the system's where none is given.</param>
public sealed class OrchestrationStore(IFileSystem fileSystem, IHarnessOutput output, IRecordSections sections, TimeProvider? clock = null)
{
    /// <summary>What an orchestrator's record is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string OrchestratorRecordKind = "an orchestrator's record";

    /// <summary>What the mark of an orchestrator's deletion begun is called where it cannot be read.</summary>
    public const string DeletionMarkKind = "an orchestrator's deletion mark";

    /// <summary>What an agent's record is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string AgentRecordKind = "an agent's record";

    /// <summary>
    /// What the file beside an agent's record holds, as its name says it (<see cref="BesideRecord.FileOf"/>): that the agent's
    /// own changes are kept (<see cref="AgentRecord.ChangesKept"/>), of the record and the agent's seed as they were written -
    /// named by their digests (<see cref="KeptOf"/>), so a record or a seed a release before this one rewrote, leaving the file
    /// as it was, reads as one that says nothing of them.
    /// </summary>
    public const string ChangesKeptKind = "changes-kept";

    /// <summary>What an agent's seed is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string SeedKind = "an agent's seed";

    /// <summary>What the record of an agent's applied rows is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string AppliedRowsKind = "the record of an agent's applied rows";

    /// <summary>What the record of an agent's issues is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string AgentIssuesKind = "the record of an agent's issues";

    /// <summary>What a run's state in one file is - its facts, and in a run an earlier release wrote last all of it - as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string FlowKind = "the run's state in one file";

    /// <summary>What a step's log of its tellings is called in a refusal.</summary>
    public const string StepToldKind = "what a step was told";

    /// <summary>What the log a run's steps are kept in is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string FlowStepsKind = "the log of the run's steps";

    /// <summary>What a run's status is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string WorkflowStatusKind = "the run's status";

    /// <summary>What a run's plan is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string WorkflowPlanKind = "the run's plan";

    /// <summary>What a run's pre-existing issues are, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string PreExistingIssuesKind = "the run's pre-existing issues";

    /// <summary>What a run's record of affected tests is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string AffectedTestsKind = "the run's record of affected tests";

    /// <summary>What a test step's proof of who broke its red tests is, as its refusals name it.</summary>
    public const string ProofKind = "a test step's proof of who broke its red tests";

    /// <summary>What a run's issues owed its next round are, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string NextRoundKind = "the run's issues owed its next round";

    /// <summary>What an agent's item's closure ledger is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string ClosureLedgerKind = "an item's closure ledger";

    /// <summary>What a step's own record is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string StepRecordKind = "a step's own record";

    /// <summary>What a run's owner is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string OwnerKind = "the run's owner";

    /// <summary>What a run's frozen definition is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string DefinitionKind = "the orchestrator entry as it ran";

    /// <summary>What a run's questions and answers are, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string QuestionsKind = "the run's questions and answers";

    /// <summary>What a run's plan updates are, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string UpdatesKind = "the run's plan updates";

    /// <summary>What a run's notes are, as its refusals and <see cref="RecordWritten"/> name them.</summary>
    public const string NotesKind = "the run's notes";

    /// <summary>What the run's events are, as a failure of their read names them.</summary>
    public const string EventsKind = "the run's events";

    /// <summary>What the log of what a run's turns spend is, in a refusal's words.</summary>
    public const string SpendKind = "what the run's turns spent";

    /// <summary>What another process asked of the running engine is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string StopFileKind = "what another process asked of the running engine";

    /// <summary>What a person gave from another terminal is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string InboxKind = "what a person gave from another terminal";

    /// <summary>What the run's ledger of its folds is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string FoldsKind = "the run's ledger of its folds";

    /// <summary>What an agent's own change is, as an entry of that ledger took it and as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string OwnChangesKind = "what an agent changed itself";

    /// <summary>What the log a fold's write writes itself down in is called where it cannot be read.</summary>
    public const string FoldWritesKind = "what a fold's write wrote";

    /// <summary>What a fold family step's record is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string FoldRecordKind = "a fold family step's record";

    /// <summary>What a step's working set is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string WorkingSetKind = "a step's working set";

    /// <summary>What a step's lines of its codebase graph's calls are, as their refusals name them.</summary>
    public const string GraphStepLinesKind = "a step's lines of its graph's calls";

    /// <summary>What the lines of the codebase graph's syncs are, as their refusals name them.</summary>
    public const string GraphSyncsKind = "the lines of the codebase graph's syncs";

    /// <summary>What a step's stored stream is, as its refusals name it.</summary>
    public const string StepStreamKind = "a step's stream";

    /// <summary>What the base's manifest of a run's codebase graph is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string GraphManifestKind = "the manifest of the run's codebase graph";

    /// <summary>What the journal of the base's manifest of a run's codebase graph is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string GraphJournalKind = "the journal of the manifest of the run's codebase graph";

    /// <summary>What the record of the lookups of a run's codebase graph is, as its refusals and <see cref="RecordWritten"/> name it.</summary>
    public const string GraphLookupsKind = "the record of the lookups of the run's codebase graph";

    /// <summary>What one file's extract of a run's codebase graph is, as its refusals name it.</summary>
    public const string GraphExtractKind = "a file's extract of the run's codebase graph";

    /// <summary>What the marks of the extracts of the run's graph found not to read are called where they cannot be listed.</summary>
    public const string GraphExtractsUnreadKind = "the marks of the extracts of the run's codebase graph found not to read";

    /// <summary>What the marks of a resolver's records found not to read are called (<see cref="GraphResolvedUnread"/>).</summary>
    public const string GraphResolvedUnreadKind = "the marks of a resolver's records of the run's codebase graph found not to read";

    /// <summary>The ending of an extract a take-out moved aside to weigh it, which no record names: the sweep's, where it is left.</summary>
    public const string GraphExtractAsideExtension = ".out";

    /// <summary>What an agent's view of a run's codebase graph is, as its refusals name it.</summary>
    public const string GraphViewKind = "an agent's view of the run's codebase graph";

    /// <summary>What the index of the views of a run's codebase graph is, as its refusals name it (<see cref="Codebase.CodeGraphViewsIndex"/>).</summary>
    public const string GraphViewsIndexKind = "the index of the views of the run's codebase graph";

    /// <summary>What the journal of the index of the views of a run's codebase graph is, as its refusals name it.</summary>
    public const string GraphViewsIndexJournalKind = "the journal of the index of the views of the run's codebase graph";

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly IRecordSections _sections = sections;

    /// <summary>
    /// The section of this store's that the work on this thread holds, with the stop of whoever entered it - the innermost
    /// entry's where it has one - which every read made inside it waits for a holder of its file under
    /// (<see cref="Seen{T}"/>); null outside every section.
    /// </summary>
    private readonly AsyncLocal<SectionHeld?> _within = new();

    /// <summary>
    /// The stop of every wait the store makes with no stop of its own - for a holder of a file it reads or writes (a read, a
    /// line appended, a file put whole over one that is held), to enter a section (<see cref="WhileHeld{T}"/>), for the lock
    /// of a log written inside one (<see cref="IntoStandingWithStop{T}"/>):
    /// the stop the section this thread's work holds was entered with, and else the stop of the work itself, its command's
    /// or its session's cut-off, from the one owner of it (<see cref="FileHolds.StopOf"/>). The one owner of that choice.
    /// </summary>
    private CancellationToken Stopping => FileHolds.StopOf(_within.Value?.Stop ?? CancellationToken.None);

    /// <summary>
    /// The stop the waits the store makes for work given <paramref name="cancellationToken"/> run under: the one given where it
    /// can stop, else <see cref="Stopping"/> - the stop of the section around the work, else the work's - save for a record of
    /// what happened, whose caller chose that its wait stands whatever stop came (<see cref="GivenNone.Stands"/>), as a put
    /// given none does: none. Every section's wait takes it (<see cref="WhileHeld{T}"/>), and a caller that says a stop that
    /// ended such a wait asks it here (<see cref="OrchestrationLog.Recorded"/>), never working it out again.
    /// </summary>
    /// <param name="cancellationToken">The stop the work was given; none where it was given none.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the stop <see cref="Stopping"/> says, or the holder's letting go.</param>
    internal CancellationToken StopOf(CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop)
        => cancellationToken.CanBeCanceled || givenNone == GivenNone.Stands ? cancellationToken : Stopping;

    /// <summary>A section held on this thread, the stop of its work being <paramref name="Stop"/>.</summary>
    /// <param name="Stop">Ends a wait for a holder of a file read inside the section.</param>
    private sealed record SectionHeld(CancellationToken Stop);

    /// <summary>
    /// The file system the records are read and written through: what a reader of the store asks where a step of a run is
    /// kept (<see cref="OrchestratorLayout.InstanceDirectory(IFileSystem, string, string?)"/>), on the disk the store reads.
    /// </summary>
    internal IFileSystem FileSystem => _fileSystem;

    /// <summary>
    /// The clock the store reads, taken as it is made: each wait of its for another process or program measured on it - told
    /// as a wait for what is held here is (<see cref="Waiting.WaitWatch.Held"/>) - a bind's for its place, a read's or a log's append's for a program
    /// holding the file - a record's log (<see cref="EntryLog{TFile, TLine}"/>) and the run's step log
    /// (<see cref="Flow.FlowStepsLog"/>) alike - and a section's where the store makes its sections (<see cref="MachineWideSections"/>), each given it
    /// as it is made; and the time a line of a run's steps is written at. The system's unless one is given.
    /// </summary>
    internal TimeProvider Clock { get; } = clock ?? TimeProvider.System;

    /// <summary>The store over <paramref name="fileSystem"/>, its sections the machine's own (<see cref="MachineWideSections"/>), on its clock.</summary>
    /// <param name="fileSystem">Reads and writes the records.</param>
    /// <param name="output">Tells a front end each record written, and where a wait for another process's section stands.</param>
    /// <param name="clock">The clock the store and its sections read (<see cref="Clock"/>); the system's where none is given.</param>
    public OrchestrationStore(IFileSystem fileSystem, IHarnessOutput output, TimeProvider? clock = null)
        : this(fileSystem, output, new MachineWideSections(fileSystem, output, clock), clock)
    {
    }

    /// <summary>
    /// Each graph's sync log and each step's <c>graph.jsonl</c>, by its path: syncs of different views, and a step's reads
    /// of its graph, run side by side in one process, and a log's claim refuses a second writer rather than wait, so this
    /// process's appends to one log take turns.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _syncLogs = new(StringComparer.Ordinal);

    /// <summary>
    /// Each record this store reads or writes that is kept as a log of its changes, by the log's path, with what was read of
    /// it: so a step that asks for the run's folds reads those made since one last asked.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _entryLogs = new(StringComparer.Ordinal);

    /// <summary>What this store's last write of each such record whole in hand left, by the log's path (<see cref="LastWritten{T}"/>).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _lastWritten = new(StringComparer.Ordinal);

    /// <summary>
    /// The orchestrators the repository has: every directory under its orchestrators directory holding a record, each looked
    /// at by the one look at a record (<see cref="RecordKind"/>). One whose look fails is among them, for it may be one: the
    /// read of it meets what the look met, and says it as that run's own, so it never ends the look at the others - save a place
    /// the look could not see past, raised as it came.
    /// </summary>
    /// <param name="layout">The repository.</param>
    public IReadOnlyList<OrchestratorLayout> Orchestrators(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return _fileSystem.IsDirectoryOrUnlooked(layout.OrchestratorsDirectory)
            ? [.. _fileSystem.EnumerateDirectories(layout.OrchestratorsDirectory)
                .Select(directory => OrchestratorLayout.Of(layout, Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))))
                .Where(MayBeOne)
                .OrderBy(orchestrator => orchestrator.Name, StringComparer.Ordinal)]
            : [];

        bool MayBeOne(OrchestratorLayout orchestrator)
        {
            try
            {
                return RecordKind(orchestrator) == PathKind.File;
            }
            catch (Exception met) when (KnownCauses.Unplaced(met))
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="directory"/> - an orchestrator's, a run's or an agent's - stands empty, or holds nothing but the
    /// mark of a deletion begun (<see cref="OrchestratorLayout.DeletionMarkFileName"/>), which goes after the record: what a
    /// removal that could not take the folder itself left once everything in it went, its record and then the mark beside it
    /// last, so it is no
    /// orchestrator, no run and no agent. The one test every reader of such a name asks: a deletion of the orchestrator removes it, a start of a
    /// run by its name takes it over, and the agents of an orchestrator pass over it - never a dead end nothing names.
    /// </summary>
    /// <param name="directory">The folder.</param>
    public bool LeftEmpty(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return _fileSystem.KindOf(directory) == PathKind.Directory
            && !_fileSystem.EnumerateDirectories(directory).Any()
            && _fileSystem.EnumerateFiles(directory, recursive: false).All(file => string.Equals(Path.GetFileName(file), OrchestratorLayout.DeletionMarkFileName, StringComparison.Ordinal));
    }

    /// <summary>
    /// The orchestrator's record, or null where it has none. A command that goes on with the orchestrator it read takes it
    /// from <see cref="ReadStanding"/> instead, which hands back the layout read as the record too. The read of the record
    /// <c>create-orchestrator</c>, a held read, a claim, <c>create-agent</c> - inside the door of an orchestrator that stands,
    /// counting its agents under its lock - and <c>delete-orchestrator</c> take - a door reads it, as a start's or
    /// a create's look at its name does (<see cref="NameTaken"/>), through the one owner of a run gone
    /// (<see cref="GoneOrNone"/>) - so a record that does not read beside the mark of a deletion begun is said one way to all
    /// of them, by the one rule of such a record
    /// (<see cref="UnreadBesideMark"/>), through the one path every read of the record and every look at whether it is there
    /// takes (<see cref="BesideItsMark{T}"/>).
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read as one (<see cref="HarnessExit.Refused"/>), or this process could not read it at all
    /// (<see cref="HarnessExit.FileFailed"/>) - beside a mark of a deletion begun, said naming the mark, and why where it does
    /// not read either, and the way on. A mark of a deletion begun beside it that this process could not read at all is raised beside the record's failure
    /// (<see cref="HarnessExit.FileFailed"/>, naming the mark), neither hiding the other.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public OrchestratorRecord? ReadOrchestrator(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return BesideItsMark(orchestrator, () => ReadRecord(orchestrator));
    }

    /// <summary>
    /// When the orchestrator was made: as the layout says it, read as its record (<see cref="OrchestratorLayout.Made"/>), else
    /// as its record there does; null where there is none.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <exception cref="HarnessException">The record cannot be read (<see cref="ReadOrchestrator"/>).</exception>
    public DateTimeOffset? MadeAt(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return orchestrator.Made ?? ReadOrchestrator(orchestrator)?.CreatedAt;
    }

    /// <summary>
    /// <paramref name="read"/> - a look at the orchestrator's record or a read of it - run by the one rule of a record whose
    /// look or read failed beside the mark of a deletion begun: a failure no place made is raised naming the mark and the way
    /// on where the mark is down (<see cref="UnreadBesideMark"/>), and anywhere else as it came - or, where
    /// <paramref name="standing"/> is given, answered by it: a record there that does not read stands where no mark is down.
    /// The one path every read of the record and every look at whether it is there takes - <see cref="ReadOrchestrator"/>,
    /// the read of <see cref="GoneOrNone"/>, and the look at the record of <see cref="GoneOrNone"/> and
    /// <see cref="NameTaken"/> (<see cref="RecordKind"/>) - so a look this process could not make beside a mark is said as a
    /// read that could not be made is, and said once where a held read and the look after it both meet it
    /// (<see cref="KnownCauses.BesideFailure"/>).
    /// </summary>
    /// <typeparam name="T">What the look or the read answers.</typeparam>
    /// <param name="orchestrator">The orchestrator whose record is looked at or read.</param>
    /// <param name="read">The look or the read.</param>
    /// <param name="standing">What a failure answers where no mark is down; null where it goes on as it came.</param>
    private T BesideItsMark<T>(OrchestratorLayout orchestrator, Func<T> read, Func<T>? standing = null)
    {
        try
        {
            return read();
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            // Beside a mark of a deletion begun it is said by the one rule of that; anywhere else it goes on as it came, or
            // is answered as the caller reads a record that stands.
            if (UnreadBesideMark(orchestrator, unread) is { } beside)
            {
                throw beside;
            }

            if (standing is null)
            {
                throw;
            }

            return standing();
        }
    }

    /// <summary>
    /// What is at the orchestrator's record's path (<see cref="Kind"/>), looked at by the one rule of a record beside a mark
    /// (<see cref="BesideItsMark{T}"/>): a look this process could not make, beside the mark of a deletion begun, is said
    /// naming the mark and the way on.
    /// </summary>
    private PathKind RecordKind(OrchestratorLayout orchestrator)
        => BesideItsMark(orchestrator, () => Kind(orchestrator.RecordFile, OrchestratorRecordKind));

    /// <summary>The bare read of the orchestrator's record, which <see cref="ReadOrchestrator"/> and <see cref="GoneOrNone"/> take through the one path (<see cref="BesideItsMark{T}"/>).</summary>
    private OrchestratorRecord? ReadRecord(OrchestratorLayout orchestrator)
        => Read<OrchestratorRecord>(orchestrator.RecordFile, OrchestratorRecordKind, record => record.Problem(orchestrator.Name));

    /// <summary>
    /// What a record of <paramref name="orchestrator"/> whose read failed - <paramref name="unread"/>: it is there and does not
    /// read as one, or this process could not read it at all - is raised as where the mark of a deletion begun is down beside
    /// it, read with no record to tie it to (<see cref="DeletionMark"/>): the record's own failure in its own code
    /// (<see cref="HarnessExit.Refused"/> where it does not read as one, <see cref="HarnessExit.FileFailed"/> where it could not
    /// be read at all), the mark named - and why, where it does not read either - and the way on that is not refused in turn
    /// (<see cref="OrchestrationReports.RecordUnreadBesideMark"/>): whether the run stands or is being deleted cannot be told
    /// while its record does not read, so it is never said as being deleted, and every door stays closed, nothing written. A
    /// mark this process could not read at all leaves whether one is down untold: the record's failure is said with the way
    /// on that works there - this process let read the mark, then the record's own way on - and what the look at the mark
    /// met is raised beside it, neither hiding the other. Null where no mark is there: the record's failure is its own, as it
    /// came. The one rule of such a record, for every reader of it.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="unread">What the record's read raised, a failure no place made.</param>
    private Exception? UnreadBesideMark(OrchestratorLayout orchestrator, Exception unread)
    {
        DeletionBegun? mark;

        try
        {
            mark = DeletionMark(orchestrator, record: null);
        }
        catch (Exception looked) when (KnownCauses.UnplacedOrPlace(looked))
        {
            // Whether a mark is down cannot be told: the record's failure, with the way on past the mark first, and what the
            // look at the mark met - a failure of the look, or a place it could not see past - raised beside it, neither hiding
            // the other. A defect is no failure of a look, and passes through as it came.
            return KnownCauses.BesideFailure(Said(markUnseen: true, markUnread: null), looked);
        }

        return mark is null ? null : Said(markUnseen: false, mark.Unread);

        // The record's own failure, in its own code, named beside the mark by the one wording of such a record.
        Exception Said(bool markUnseen, string? markUnread)
        {
            var asOne = unread is HarnessException { Unreadable: true };
            var said = OrchestrationReports.RecordUnreadBesideMark(orchestrator, HarnessException.CauseOf(unread), asOne, markUnread, markUnseen);

            return asOne
                ? Unreadable(said, " Nothing was changed.", unread)
                : new HarnessException(KnownCauses.UnplacedCode(unread), $"{said} Nothing was changed.", unread) { Cause = said };
        }
    }

    /// <summary>
    /// The orchestrator's record with <paramref name="orchestrator"/> read as it (<see cref="OrchestratorLayout.ReadAs"/>), or
    /// null where it has none: the one read a command takes the orchestrator it goes on with from, record and layout
    /// together, so whatever it writes of it later goes through the door as the one it read, never another made since by
    /// its name (<see cref="IntoStanding{T}"/>) - no command holds a record it read beside a layout that takes whichever
    /// stands.
    /// </summary>
    /// <param name="orchestrator">The orchestrator, by its name.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read as one (<see cref="HarnessExit.Refused"/>), or this process could not read it at all
    /// (<see cref="HarnessExit.FileFailed"/>) - beside a mark of a deletion begun, said naming the mark, and why where it does
    /// not read either, and the way on (<see cref="ReadOrchestrator"/>). A mark of a deletion begun beside it that this process could not read at all is raised beside the record's failure
    /// (<see cref="HarnessExit.FileFailed"/>, naming the mark), neither hiding the other.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public OrchestratorRead? ReadStanding(OrchestratorLayout orchestrator)
        => ReadOrchestrator(orchestrator) is { } record ? new OrchestratorRead(record, orchestrator) : null;

    /// <summary>Writes the orchestrator's record.</summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="record">The record, which must be one.</param>
    public void WriteOrchestrator(OrchestratorLayout orchestrator, OrchestratorRecord record)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(record);
        Write(orchestrator.RecordFile, OrchestratorRecordKind, record, record.Problem(orchestrator.Name));
    }

    /// <summary>
    /// Puts down the mark of the orchestrator's deletion begun (<see cref="OrchestratorDeletion"/>) beside its record, which
    /// keeps the shape a released build reads - the file its removal takes after the record, last of all: from here it reads
    /// as gone (<see cref="Gone"/>). <c>delete-orchestrator</c>'s alone, inside the orchestrator's section, once it has passed
    /// every refusal and before anything of it goes - its reading agents' trees included; a mark already down for the record
    /// stands as it was put.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="record">Its record, as the deletion read it.</param>
    /// <param name="deleteEvidence">Whether the deletion was given --delete-evidence: what it decided, kept with the mark (<see cref="OrchestratorDeletion.Evidence"/>).</param>
    public void MarkDeleting(OrchestratorLayout orchestrator, OrchestratorRecord record, bool deleteEvidence)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(record);

        if (DeletionMark(orchestrator, record) is null)
        {
            var mark = new OrchestratorDeletion { Kind = OrchestratorDeletion.KindName, Name = orchestrator.Name, RecordCreatedAt = record.CreatedAt, Evidence = deleteEvidence ? true : null };
            Write(orchestrator.DeletionMarkFile, DeletionMarkKind, mark, mark.Problem(orchestrator.Name));
        }
    }

    /// <summary>
    /// The deletion begun of the orchestrator whose record is <paramref name="record"/>, as its mark says it, or null where
    /// none is down for it: none there, or one a removal stopped past left for another record made before by the name
    /// (<see cref="OrchestratorDeletion.RecordCreatedAt"/>), which marks nothing. A mark there that does not read as one is a
    /// deletion begun all the same, said with why (<see cref="DeletionBegun.Unread"/>): it cannot be told whose it is, and a
    /// run is never taken for one that stands over a mark of its deletion - so no reader writes into a run being deleted, and
    /// <c>delete-orchestrator</c> run again finishes it. A mark this process could not read at all - its look or its bytes
    /// failed - is neither: whether one is there cannot be told, so the read fails as the store's every read of a file it
    /// could not read does (<see cref="HarnessExit.FileFailed"/>, naming the mark), and every door that asks it stays
    /// closed, nothing written or removed. Where no record stands (<paramref name="record"/> null) - a folder a removal
    /// stopped at the mark left - the mark there is the deletion's being finished, read with no record to tie it to. The one
    /// read of the mark.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="record">Its record, as it was read; null where none stands, or the one there does not read: nothing to tie the mark to.</param>
    /// <exception cref="HarnessException">The mark could not be read at all (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">A place the walk to the mark could not see past, raised as it came.</exception>
    public DeletionBegun? DeletionMark(OrchestratorLayout orchestrator, OrchestratorRecord? record)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        // The store's one read of a record or why it does not read as one: a mark this process could not read at all fails
        // there, so no deletion begun is ever made of it.
        var mark = ReadOrUnread(
            orchestrator.DeletionMarkFile,
            DeletionMarkKind,
            (OrchestratorDeletion read) => read.Problem(orchestrator.Name),
            () => JsonStateFile.Read<OrchestratorDeletion>(_fileSystem, orchestrator.DeletionMarkFile),
            out var unread);

        return unread is not null ? DeletionBegun.NotReading(unread)
            : mark is not null && (record is null || mark.RecordCreatedAt == record.CreatedAt) ? DeletionBegun.Of(mark)
            : null;
    }

    /// <summary>
    /// Removes the mark of a deletion begun that a removal stopped at it left in <paramref name="orchestrator"/>'s folder,
    /// where one is there: what a new run or orchestrator made by the name does first, before anything of it is made, once its
    /// caller has found no record there - a start a folder that stands empty (<see cref="LeftEmpty"/>), create-orchestrator
    /// none read, each under the hold it makes the new one in - so a new run's folder never holds another run's mark, one
    /// that does not read included, which would read the new run as being deleted. The record is not looked at again here:
    /// whether one stands is its caller's to have decided.
    /// </summary>
    /// <param name="orchestrator">The name's layout, whose record its caller found not there.</param>
    /// <exception cref="HarnessException">Whether the mark is there could not be told (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">A place the walk to the mark could not see past, raised as it came.</exception>
    public void RemoveLeftMark(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        if (Kind(orchestrator.DeletionMarkFile, DeletionMarkKind) != PathKind.None)
        {
            Remove(orchestrator.DeletionMarkFile);
        }
    }

    /// <summary>
    /// The agent's record, or null where it has none: never read through a link at the agents' directory or at the agent's,
    /// which is refused (<see cref="OrchestratorLayout.AgentPlaceAt"/>).
    /// </summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <exception cref="HarnessException">The record cannot be read as one, or a link stands on the way to it (<see cref="HarnessExit.Refused"/>).</exception>
    public AgentRecord? ReadAgent(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        return Answered(AgentOf(orchestrator, orchestrator.AgentPlaceAt(_fileSystem, agent)), AgentRecordKind);
    }

    /// <summary>
    /// The agent's record as <see cref="ReadAgent"/> gives it, or why it cannot be read: with whether its own changes are kept
    /// as the file beside it says, where it names this record (<see cref="ChangesKeptKind"/>).
    /// </summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="place">The agent's place, as its name was asked (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</param>
    private RecordRead<AgentRecord> AgentOf(OrchestratorLayout orchestrator, AgentPlace place)
    {
        var path = place.RecordFile;

        return ReadOrWhy<AgentRecord>(
            path,
            AgentRecordKind,
            record => record.Problem(orchestrator.Name, place.Name),
            () => JsonStateFile.Read<AgentRecord>(_fileSystem, path) is { } record ? WithChangesKept(place, record) : null);
    }

    /// <summary>
    /// <paramref name="record"/>, the record of the agent at <paramref name="place"/>, with its own changes kept where the file beside it
    /// names it and the agent's seed as they stand (<see cref="KeptOf"/>); as it was read where none does. Read with the
    /// record, as one: a file beside it that does not read is a record that does not, and one this process could not read -
    /// it or the seed - one it could not read at all.
    /// </summary>
    /// <exception cref="JsonException">The file beside it does not read, said naming it.</exception>
    private AgentRecord WithChangesKept(AgentPlace place, AgentRecord record)
    {
        var path = place.RecordFile;
        var digest = DigestOf(record);
        var kept = KeptBeside(path).Where(entry => string.Equals(entry.Record, digest, StringComparison.Ordinal)).ToList();

        // The seed is read only where the record is named: an agent nothing is said of costs no read of it.
        return kept.Count > 0 && kept.Contains(new KeptOf(digest, SeedDigest(place))) ? record with { ChangesKept = true } : record;
    }

    /// <summary>What the file beside the agent's record at <paramref name="path"/> holds (<see cref="ChangesKeptKind"/>); none where nothing stands there.</summary>
    /// <exception cref="JsonException">It does not read, said naming it.</exception>
    private IReadOnlyList<KeptOf> KeptBeside(string path) => BesideRecord.Read<KeptOf>(_fileSystem, path, ChangesKeptKind);

    /// <summary><paramref name="record"/>, named by what its file holds as a release before this one reads it: the digest of it as the store writes it.</summary>
    private static string DigestOf(AgentRecord record) => FileContentHash.Of(stream => JsonStateFile.Encode(stream, record));

    /// <summary>
    /// The digest of the seed of the agent at <paramref name="place"/> as its file stands, whichever build wrote it - read through, never held
    /// whole; none where it has none.
    /// </summary>
    private string? SeedDigest(AgentPlace place)
    {
        var seed = place.SeedFile;

        if (_fileSystem.KindOf(seed) == PathKind.None)
        {
            return null;
        }

        using var stream = _fileSystem.OpenRead(seed);
        return FileContentHash.OfStream(stream);
    }

    /// <summary>
    /// One thing the file beside an agent's record says (<see cref="ChangesKeptKind"/>): that its own changes are kept as of
    /// the record and the seed it names, each by the digest of its file as written. A release before this one runs a fold, a
    /// refresh or a seed by hand without writing the record, and records nothing of what it takes - but always writes the
    /// seed, and a rebase or a closing writes the record: either is then another file, and the changes are no longer said
    /// kept.
    /// </summary>
    /// <param name="Record">The digest of the agent's record (<see cref="DigestOf"/>).</param>
    /// <param name="Seed">The digest of its seed (<see cref="SeedDigest"/>); none where it had none.</param>
    private sealed record KeptOf(string Record, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Seed = null);

    /// <summary>
    /// Writes the agent's record, and beside it, first, whether its own changes are kept (<see cref="ChangesKeptKind"/>), as
    /// of the record and the agent's seed as it stands: where they are not said to be, nothing stands there.
    /// </summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="record">The record, which must be one.</param>
    /// <exception cref="HarnessException">A link stands on the way to the agent's place (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</exception>
    public void WriteAgent(OrchestratorLayout orchestrator, AgentRecord record)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(record);

        var place = orchestrator.AgentPlaceAt(_fileSystem, record.Name);
        var path = place.RecordFile;
        Refuse(path, record.Problem(orchestrator.Name, record.Name));

        if (record.ChangesKept == true)
        {
            _fileSystem.CreateDirectory(place.Directory);
            BesideRecord.Write(_fileSystem, path, ChangesKeptKind, [new KeptOf(DigestOf(record), SeedDigest(place))], Record, Stopping);
        }
        else
        {
            BesideRecord.Remove(_fileSystem, path, ChangesKeptKind);
            Record();
        }

        void Record() => Write(path, AgentRecordKind, record, record.Problem(orchestrator.Name, record.Name));
    }

    /// <summary>
    /// Every agent directory of the orchestrator, in name order, each with its record or why it has none that reads: a
    /// failure no place made (<see cref="KnownCauses.Unplaced"/>) - a record that does not read as one, a file another
    /// process holds - said as the entry's why; a place the read met, bare or carried by a refusal, raised, naming it, never
    /// taken for an agent that has no record. A link at the agents' directory, or at an agent's in it, is no agent, wherever
    /// it leads, and nothing it leads to is read (<see cref="OrchestratorLayout.AgentPlacesIn"/>, the one listing of a run's
    /// agents). None where the agents' directory is not there - one that could not be looked at
    /// is listed, and raises what kept it (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>); one gone between the look at it
    /// and its listing - the orchestrator deleted meanwhile, which reads as gone from the moment its deletion begins
    /// (<see cref="Gone"/>) - is the file system's failure, raised, which every reader holds to the run and says as the run
    /// gone (<see cref="RecordsOfTheRun{T}"/>, <see cref="RecordsOfTheRunAsync{T}"/>): <c>list-orchestrator</c>, the ask of an
    /// orchestrator made by hand, orient and a start's look at the other runs alike.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <exception cref="UntoldPathException">Where a record's path leads cannot be told past a place, which is named.</exception>
    public IReadOnlyList<AgentEntry> Agents(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        var entries = new List<AgentEntry>();

        foreach (var place in orchestrator.AgentPlacesIn(_fileSystem).Agents)
        {
            try
            {
                // An agent's folder a removal emptied and could not take is no agent (LeftEmpty): passed over, so the next
                // deletion of its orchestrator finishes rather than being refused over what nothing names.
                if (LeftEmpty(place.Directory))
                {
                    continue;
                }

                entries.Add(ReadAgent(orchestrator, place.Name) is { } record
                    ? new AgentEntry(place, record, null)
                    : new AgentEntry(place, null, $"'{place.RecordFile}' is not there") { Unrecorded = true });
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                entries.Add(new AgentEntry(place, null, ex.Message));
            }
        }

        return entries;
    }

    /// <summary>The agent's seed, or null where it was never seeded.</summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <exception cref="HarnessException">
    /// The seed cannot be read as one, or a link stands on the way to the agent's place (<see cref="HarnessExit.Refused"/>,
    /// <see cref="OrchestratorLayout.AgentPlaceAt"/>).
    /// </exception>
    public SeedRecord? ReadSeed(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return ReadSeed(orchestrator.AgentPlaceAt(_fileSystem, agent));
    }

    /// <summary>The seed of the agent at <paramref name="place"/>, or null where it was never seeded.</summary>
    /// <param name="place">The agent's place, as its name was asked (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</param>
    /// <exception cref="HarnessException">The seed cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public SeedRecord? ReadSeed(AgentPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return Read<SeedRecord>(place.SeedFile, SeedKind, seed => seed.Problem());
    }

    /// <summary>
    /// Writes the agent's seed - and, first, where its own changes are said kept as of the seed as it stands
    /// (<see cref="KeptOf"/>), says them kept as of this one too: this build records what each of its writes takes, so its
    /// own write keeps them said kept, where a seed a release before it wrote meanwhile - which recorded nothing - leaves them
    /// unsaid. Both the seed as it stood and this one are named until the next write, so a write cut off before the seed
    /// is in place says what stands as much as one that put it there.
    /// </summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="seed">The seed, which must be one.</param>
    /// <exception cref="HarnessException">A link stands on the way to the agent's place (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</exception>
    public void WriteSeed(OrchestratorLayout orchestrator, string agent, SeedRecord seed)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(seed);

        var place = orchestrator.AgentPlaceAt(_fileSystem, agent);
        var path = place.SeedFile;
        Refuse(path, seed.Problem());

        var record = place.RecordFile;
        var was = SeedDigest(place);
        IReadOnlyList<KeptOf> kept;

        try
        {
            kept = [.. KeptBeside(record).Where(entry => string.Equals(entry.Seed, was, StringComparison.Ordinal))];
        }
        catch (JsonException)
        {
            // Said nothing of as it stands: the record's next read refuses it, naming the file beside it, as it would here.
            kept = [];
        }

        if (kept.Count > 0)
        {
            var now = FileContentHash.Of(stream => JsonStateFile.Encode(stream, seed));
            BesideRecord.Write(_fileSystem, record, ChangesKeptKind, [.. kept.Concat(kept.Select(entry => entry with { Seed = now })).Distinct()], Seed, Stopping);
        }
        else
        {
            Seed();
        }

        void Seed() => Write(path, SeedKind, seed, seed.Problem());
    }

    /// <summary>The rows the agent's folds applied, or null where none ever were.</summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read as one, or a link stands on the way to the agent's place (<see cref="HarnessExit.Refused"/>,
    /// <see cref="OrchestratorLayout.AgentPlaceAt"/>).
    /// </exception>
    public AppliedRowsRecord? ReadAppliedRows(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read<AppliedRowsRecord>(orchestrator.AgentPlaceAt(_fileSystem, agent).AppliedRowsFile, AppliedRowsKind, record => record.Problem());
    }

    /// <summary>Writes the rows the agent's folds applied.</summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="record">The record, which must be one.</param>
    /// <exception cref="HarnessException">A link stands on the way to the agent's place (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</exception>
    public void WriteAppliedRows(OrchestratorLayout orchestrator, string agent, AppliedRowsRecord record)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(record);
        Write(orchestrator.AgentPlaceAt(_fileSystem, agent).AppliedRowsFile, AppliedRowsKind, record, record.Problem());
    }

    /// <summary>The issues the agent filed, changed or closed through its issue tools, or null where it never did.</summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read as one, or a link stands on the way to the agent's place (<see cref="HarnessExit.Refused"/>,
    /// <see cref="OrchestratorLayout.AgentPlaceAt"/>).
    /// </exception>
    public AgentIssuesRecord? ReadAgentIssues(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(IssuesLog(orchestrator, agent), AgentIssuesKind);
    }

    /// <summary>Keeps what a call of the agent's said of <paramref name="issue"/>, after every one before it: a line of its log.</summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="issue">The issue's id.</param>
    /// <param name="said">What the call said.</param>
    /// <returns>Its place among the agent's calls.</returns>
    /// <exception cref="HarnessException">A link stands on the way to the agent's place (<see cref="OrchestratorLayout.AgentPlaceAt"/>), or the run is gone (<see cref="IntoTheRun{T}"/>).</exception>
    public int SayOfIssue(OrchestratorLayout orchestrator, string agent, string issue, AgentIssueSaid said)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(issue);
        ArgumentNullException.ThrowIfNull(said);

        return Change(orchestrator, IssuesLog(orchestrator, agent), AgentIssuesKind, file => new AgentIssuesChange([new(file.Said.Count + 1, issue, said)])).Said.Count;
    }

    /// <summary>Keeps that a fold of the agent's took in the first <paramref name="taken"/> of what its calls said of issues; nothing where one did already.</summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="taken">How many.</param>
    /// <exception cref="HarnessException">As <see cref="SayOfIssue"/>.</exception>
    public void TakeIssues(OrchestratorLayout orchestrator, string agent, int taken)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        _ = Change(orchestrator, IssuesLog(orchestrator, agent), AgentIssuesKind, file => taken > file.Taken ? new AgentIssuesChange([]) { Taken = taken } : null);
    }

    private EntryLog<AgentIssuesRecord, AgentIssuesChange> IssuesLog(OrchestratorLayout orchestrator, string agent)
        => LogOf<AgentIssuesRecord, AgentIssuesChange>(orchestrator.AgentPlaceAt(_fileSystem, agent).IssuesFile);

    /// <summary>
    /// Changes the agent's record as <paramref name="change"/> says, reading it and writing it with no other process doing
    /// the same to that orchestrator at once, so two commands can never each write over what the other decided - a
    /// session recorded while the agent is being closed, which would put back the live state its closing replaced - and
    /// never into an orchestrator being deleted (<see cref="IntoTheRun{T}"/>).
    /// </summary>
    /// <param name="orchestrator">Its orchestrator.</param>
    /// <param name="agent">The agent's name.</param>
    /// <param name="change">The record as it is now, to the record to write; null leaves it as it is.</param>
    /// <returns>The record as written, or as it is where <paramref name="change"/> left it.</returns>
    /// <exception cref="HarnessException">
    /// The agent has no record, or one that does not read; or its orchestrator reads as gone, its deletion begun
    /// (<see cref="HarnessExit.Refused"/>): nothing was written.
    /// </exception>
    public AgentRecord UpdateAgent(OrchestratorLayout orchestrator, string agent, Func<AgentRecord, AgentRecord?> change)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(change);

        return IntoTheRun(orchestrator, () =>
        {
            var place = orchestrator.AgentPlaceAt(_fileSystem, agent);
            var current = Answered(AgentOf(orchestrator, place), AgentRecordKind)
                ?? throw new HarnessException(HarnessExit.Refused, $"'{place.RecordFile}' is not there, so agent '{agent}' of '{orchestrator.Name}' has no record to change.");

            if (change(current) is not { } changed)
            {
                return current;
            }

            WriteAgent(orchestrator, changed);
            return changed;
        });
    }

    /// <summary>
    /// Runs <paramref name="work"/> with no other process deciding about the same orchestrator at once: counting its
    /// agents against its limit and taking a place for a new one, so two agents made together can never both take the
    /// last place.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="work">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">Ends a wait for another process's decision, before the work begins.</param>
    /// <param name="givenNone">What the wait waits until where it is given no stop (<see cref="StopOf"/>).</param>
    public T Exclusively<T>(OrchestratorLayout orchestrator, Func<T> work, CancellationToken cancellationToken = default, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return WhileHeld(orchestrator.RecordFile, work, cancellationToken, givenNone);
    }

    /// <summary>
    /// The one door of every write under a standing orchestrator's directory that is made with no live engine holding the run -
    /// a pause or a stop asked, an answer or an amendment handed over, an update recorded, a line of a log, the record of a
    /// question or an analysis, the name of a read of its codebase graph (<see cref="BeginGraphSyncs"/>):
    /// <paramref name="write"/> made inside the orchestrator's own section (<see cref="Exclusively{T}"/>), which its deletion holds as it removes it, and only where it still stands
    /// (<see cref="Gone"/>) - so nothing is written for one deleted meanwhile, and no write brings its directory back. Only
    /// <c>create-orchestrator</c> and a run's start make the directory. A record there that does not read is no orchestrator
    /// gone; one by the same name made since is another, which nothing meant for the one before is written to, where the
    /// layout says which it was read as (<see cref="OrchestratorLayout.Made"/>) - else the one that stands is taken. Entered
    /// again at once inside the section, so a batch of writes takes it once. A write made whether or not the record is there
    /// - a session's, a take-back's, an agent's record changed - goes through <see cref="IntoTheRun{T}"/>, which asks the same
    /// rule over a record that is there.
    /// </summary>
    /// <param name="orchestrator">The orchestrator, as the command read it.</param>
    /// <param name="write">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">Ends a wait for another process's decision, before anything is written.</param>
    /// <param name="givenNone">
    /// What that wait waits until where it is given no stop (<see cref="StopOf"/>): the stop of the section around it, else
    /// the work's - or, for the record of what happened (a paid call's), the holder's letting go, whatever stop came, as the
    /// put itself stands.
    /// </param>
    /// <exception cref="HarnessException">
    /// The orchestrator no longer stands (<see cref="HarnessExit.Refused"/>, <see cref="OrchestratorGoneException"/> its cause);
    /// or whether its record is there could not be told (<see cref="HarnessExit.FileFailed"/>), or the mark of a deletion begun beside it could not be read at all (<see cref="HarnessExit.FileFailed"/>, naming the
    /// mark, <see cref="DeletionMark"/>), or its record does not read, or could not be read at all, beside such a mark - its own
    /// failure, naming the mark (<see cref="ReadOrchestrator"/>), or the section not entered
    /// (<see cref="HarnessExit.Refused"/> where its lock belongs to another user, or <see cref="HarnessExit.FileFailed"/> where
    /// the system refused to open it the same way twice, a file failure the harness met): nothing was written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public T IntoStanding<T>(OrchestratorLayout orchestrator, Func<T> write, CancellationToken cancellationToken = default, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        ArgumentNullException.ThrowIfNull(write);
        return IntoStandingWithStop(orchestrator, _ => write(), cancellationToken, givenNone);
    }

    /// <summary>
    /// <see cref="IntoStanding{T}"/>, for a write that waits on something of
    /// its own inside the section - the lock of an orchestrator's log (<see cref="OrchestrationLog.Append"/>): handed the
    /// stop of the section the store entered (<see cref="Stopping"/>) - the one given, else the stop of the section around
    /// it, else the work's - so its wait ends where the wait to enter did.
    /// </summary>
    /// <param name="orchestrator">The orchestrator, as the command read it.</param>
    /// <param name="write">The reading, the decision and the writing, all synchronous, given the section's stop.</param>
    /// <param name="cancellationToken">Ends a wait for another process's decision, before anything is written.</param>
    /// <param name="givenNone">What that wait waits until where it is given no stop (<see cref="StopOf"/>).</param>
    /// <exception cref="HarnessException">
    /// The orchestrator no longer stands (<see cref="HarnessExit.Refused"/>, <see cref="OrchestratorGoneException"/> its cause);
    /// or whether its record is there could not be told (<see cref="HarnessExit.FileFailed"/>), or the mark of a deletion begun beside it could not be read at all (<see cref="HarnessExit.FileFailed"/>, naming the
    /// mark, <see cref="DeletionMark"/>), or its record does not read, or could not be read at all, beside such a mark - its own
    /// failure, naming the mark (<see cref="ReadOrchestrator"/>), or the section not entered
    /// (<see cref="HarnessExit.Refused"/> where its lock belongs to another user, or <see cref="HarnessExit.FileFailed"/> where
    /// the system refused to open it the same way twice, a file failure the harness met): nothing was written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public T IntoStandingWithStop<T>(OrchestratorLayout orchestrator, Func<CancellationToken, T> write, CancellationToken cancellationToken = default, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(write);

        return RunDoor(orchestrator, write, cancellationToken, givenNone, recordless: false);
    }

    /// <summary>
    /// The door of every write into a run's own files made whether or not its record is there - the changes of a session's
    /// facts and records, a take-back of what was asked of its engine, an inbox entry emptied, an agent's record changed:
    /// <paramref name="write"/> made inside the run's own section (<see cref="Exclusively{T}"/>), which its deletion holds as it
    /// removes it, and refused where its record is there and reads as gone (<see cref="Gone"/>: its deletion begun, or one made
    /// since by its name), so nothing is ever written into a run being deleted. Where no record is there at all it is written
    /// as before: that the record be there is <see cref="IntoStanding{T}"/>'s rule, the door of a write no live engine holds.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator, as the command read it.</param>
    /// <param name="write">The reading, the decision and the writing, all synchronous.</param>
    /// <exception cref="HarnessException">
    /// The run reads as gone (<see cref="HarnessExit.Refused"/>, <see cref="OrchestratorGoneException"/> its cause), whether
    /// its record is there could not be told (<see cref="HarnessExit.FileFailed"/>), or the mark of a deletion begun beside it could not be read at all (<see cref="HarnessExit.FileFailed"/>, naming the
    /// mark, <see cref="DeletionMark"/>), or its record does not read, or could not be read at all, beside such a mark - its own
    /// failure, naming the mark (<see cref="ReadOrchestrator"/>), or the section not entered: nothing was
    /// written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public T IntoTheRun<T>(OrchestratorLayout orchestrator, Func<T> write)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(write);
        return RunDoor(orchestrator, _ => write(), cancellationToken: default, GivenNone.TheWorksStop, recordless: true);
    }

    /// <summary>
    /// The one door of <see cref="IntoStandingWithStop{T}"/> and <see cref="IntoTheRun{T}"/>: inside the run's section, the
    /// write refused where the run reads as gone (<see cref="GoneOrNone"/>) - one whose record is not there
    /// too, unless <paramref name="recordless"/>.
    /// </summary>
    private T RunDoor<T>(OrchestratorLayout orchestrator, Func<CancellationToken, T> write, CancellationToken cancellationToken, GivenNone givenNone, bool recordless)
        => Exclusively(orchestrator, () => GoneOrNone(orchestrator, recordless) is { } gone ? throw OrchestratorGoneException.Raised(gone) : write(Stopping), cancellationToken, givenNone);

    /// <summary>
    /// <paramref name="orchestrator"/> as the one that stands now (<see cref="ReadStanding"/>), for a command that
    /// reads nothing else of its record: as it was given where no record is there, or one there does not read or could not be
    /// read for a failure no place made - which is no orchestrator another has taken the name of.
    /// </summary>
    /// <param name="orchestrator">The orchestrator, by its name.</param>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public OrchestratorLayout AsItStands(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        try
        {
            return ReadStanding(orchestrator)?.Layout ?? orchestrator;
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            return orchestrator;
        }
    }

    /// <summary>
    /// Why the orchestrator a command read no longer stands - its record is not there, its deletion has begun
    /// (<see cref="OrchestratorDeletion"/>, its mark beside its record: from the moment <c>delete-orchestrator</c> puts its mark down, once every
    /// refusal is passed and before anything of it goes, its reading agents' trees included, so no reader meets what a removal under way leaves as a run that stands), or it is one made since
    /// under the same name (<see cref="OrchestratorLayout.Made"/>) - or null where it stands: a record there that does not
    /// read, or could not be read for a failure no place made, is there, unless a mark of a deletion begun is down beside it,
    /// where whether it stands or is being deleted cannot be told: the record's own failure is raised, naming the mark
    /// (<see cref="UnreadBesideMark"/>). A mark of its deletion there that does not read is its deletion begun all the same
    /// (<see cref="DeletionMark"/>), said naming the mark and why. The one owner of an orchestrator gone, for every door and
    /// every held read.
    /// </summary>
    /// <param name="orchestrator">The orchestrator, as the command read it.</param>
    /// <exception cref="HarnessException">
    /// Whether the record is there could not be told (<see cref="HarnessExit.FileFailed"/>) - beside a mark of a deletion
    /// begun, said naming the mark and the way on (<see cref="RecordKind"/>) - or its record does not read
    /// (<see cref="HarnessExit.Refused"/>), or could not be read at all (<see cref="HarnessExit.FileFailed"/>), beside a mark of
    /// a deletion begun; or the mark beside a record that stands could not be read at all (<see cref="HarnessExit.FileFailed"/>,
    /// naming the mark, <see cref="DeletionMark"/>). A mark of a deletion begun beside it that this process could not read at all is raised beside the record's failure
    /// (<see cref="HarnessExit.FileFailed"/>, naming the mark), neither hiding the other.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public string? Gone(OrchestratorLayout orchestrator) => GoneOrNone(orchestrator, recordless: false);

    /// <summary>
    /// <see cref="Gone"/> of a run whose record the caller has just read (<see cref="ReadOrchestrator"/>,
    /// <see cref="ReadStanding"/>), judged against the run as the caller holds it: that read is the one read and the one look
    /// of the record, so only the mark of a deletion begun beside it is asked - one read and one look per run - by the same
    /// owner (<see cref="GoneOver"/>). The record is held to <paramref name="asHeld"/>, the layout the command read
    /// (<see cref="OrchestratorLayout.Made"/>), never to a layout read as that very record (<see cref="OrchestratorRead.Layout"/>,
    /// which agrees with it by construction), so a run deleted and made again by its name since the command read it is
    /// another.
    /// </summary>
    /// <param name="asHeld">The run as the caller holds it: read as the record its command read, or by its name alone where the record just read is the command's first.</param>
    /// <param name="read">Its record, as the caller just read it; null where none is there.</param>
    /// <exception cref="HarnessException">The mark beside the record could not be read at all (<see cref="HarnessExit.FileFailed"/>, naming the mark, <see cref="DeletionMark"/>).</exception>
    /// <exception cref="UntoldPathException">A place the walk to the mark could not see past, raised as it came.</exception>
    public string? GoneAsRead(OrchestratorLayout asHeld, OrchestratorRecord? read)
    {
        ArgumentNullException.ThrowIfNull(asHeld);
        return GoneOver(asHeld, read);
    }

    /// <summary>
    /// <see cref="Gone"/>, the one reading of it: where <paramref name="recordless"/>, a run whose record
    /// is not there at all is no run gone (<see cref="IntoTheRun{T}"/>). <paramref name="looked"/> is what the caller's own
    /// look at the record found, so the record is looked at once (<see cref="NameTaken"/>); null where none looked.
    /// </summary>
    private string? GoneOrNone(OrchestratorLayout orchestrator, bool recordless, PathKind? looked = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        if ((looked ?? RecordKind(orchestrator)) == PathKind.None)
        {
            return recordless ? null : OrchestrationReports.NoOrchestrator(orchestrator.Name);
        }

        // A record there that does not read, or could not be read, stands - but never over a mark of a deletion begun: there
        // whether it stands or is being deleted cannot be told, so the record's own failure is raised, naming the mark and the
        // way on, by the one path every read of the record takes (BesideItsMark), and no door writes into the run.
        var (read, stands) = BesideItsMark(orchestrator, () => (true, ReadRecord(orchestrator)), standing: () => (false, null));

        if (!read)
        {
            return null;
        }

        return GoneOver(orchestrator, stands);
    }

    /// <summary>
    /// Why the orchestrator whose record was read as <paramref name="stands"/> no longer stands - none there, its deletion
    /// begun, or one made since by its name - or null where it stands: the end of the one owner of a run gone
    /// (<see cref="GoneOrNone"/>), whoever read the record.
    /// </summary>
    /// <param name="orchestrator">The orchestrator, as the command read it.</param>
    /// <param name="stands">Its record, as read; null where none is there.</param>
    private string? GoneOver(OrchestratorLayout orchestrator, OrchestratorRecord? stands)
    {
        // The mark is read under its own rule, outside the record's: one there that does not read is a deletion begun
        // (DeletionMark), never a run that stands.
        return stands is null ? OrchestrationReports.NoOrchestrator(orchestrator.Name)
            : DeletionMark(orchestrator, stands) is { } begun ? OrchestrationReports.BeingDeleted(orchestrator, begun.Unread)
            : orchestrator.Made is { } made && stands.CreatedAt != made ? OrchestrationReports.AnotherMade(orchestrator.Name)
            : null;
    }

    /// <summary>
    /// Why a new run or orchestrator cannot be made by <paramref name="run"/>'s name, its record a file there: one whose
    /// deletion has begun reads as gone, in the words of the one owner of that (<see cref="Gone"/>), and every other is a run
    /// that exists (<see cref="OrchestrationReports.RunExists"/>); null where no record is there. The one owner of a name a
    /// run holds, for a start that names its run (<c>--run</c>) and <c>create-orchestrator</c> alike, so a name being deleted
    /// is never refused with a way on that is refused in turn.
    /// </summary>
    /// <param name="run">The name's layout.</param>
    /// <returns>The refusal, and whether it is of one being deleted - which <c>create-orchestrator</c> refuses even where it would change one that stands; null where the name is free.</returns>
    /// <exception cref="HarnessException">
    /// Whether the record is there could not be told (<see cref="HarnessExit.FileFailed"/>; beside a mark of a deletion begun, said naming the mark and the way on, <see cref="RecordKind"/>), or the mark of a deletion begun beside it could not be read at all (<see cref="HarnessExit.FileFailed"/>, naming the
    /// mark, <see cref="DeletionMark"/>), or its record does not read, or could not be read at all, beside such a mark - its own
    /// failure, naming the mark (<see cref="ReadOrchestrator"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the record could not see past, raised as it came.</exception>
    public (string Refusal, bool Going)? NameTaken(OrchestratorLayout run)
    {
        ArgumentNullException.ThrowIfNull(run);

        // Looked at once, as the one owner of a run gone looks (RecordKind): a look this process could not make is the
        // store's failure, said naming the record - and, beside a mark of a deletion begun, the mark and the way on.
        var kind = RecordKind(run);

        if (kind != PathKind.File)
        {
            return null;
        }

        return GoneOrNone(run, recordless: false, kind) is { } going ? ($"{going} Nothing was changed.", true) : (OrchestrationReports.RunExists(run), false);
    }

    /// <summary>
    /// A record of the run the command read, read where a refusal in its words would be said - its record, its definition,
    /// its state, its questions, its updates - held to that run: one that is not there, does not read, or could not be read,
    /// is the run's only where the run still stands, and over a run deleted, or made again by its name, before or as it was
    /// read it is why the run no longer stands (<see cref="Gone"/>), never another run's file refused nor a run gone
    /// said as one holding none of it; over a run that stands its refusal is raised as it came, and one not there is null. A
    /// read made of several records - every record a run's report reads - is held as one (<see cref="RecordsOfTheRun{T}"/>).
    /// The one hold of such a read, for every command that reads one before its claim, in every service: a resume, an answer,
    /// an amendment, an ask and its status, the read of its report and its analysis, and <c>list-orchestrator</c>'s reads of
    /// each run's record and state, what else it lists of the run held as one (<see cref="RecordsOfTheRunAsync{T}"/>).
    /// Its owner's reads are no record's, and stay the owner's.
    /// </summary>
    /// <typeparam name="T">The record.</typeparam>
    /// <param name="orchestrator">The run's layout, as the command read it.</param>
    /// <param name="read">The record's read; null where the run holds none.</param>
    public (T? Read, string? Gone) OfTheRun<T>(OrchestratorLayout orchestrator, Func<T?> read)
        where T : class
        => Held(orchestrator, read, whole: false);

    /// <summary>
    /// A read made of several records of the run the command read - every record its report reads, each of which may be not
    /// there, or read as none, without the read returning null - held to that run as <see cref="OfTheRun{T}"/> holds one, by
    /// one look after the whole read, whatever it returned: over a run deleted, or made again by its name, as it was read it is
    /// why the run no longer stands (<see cref="Gone"/>), never a run gone said as one holding none of its records. One
    /// look after the last read, however many records it read.
    /// </summary>
    /// <typeparam name="T">What the records are read into.</typeparam>
    /// <param name="orchestrator">The run's layout, as the command read it.</param>
    /// <param name="read">The records' read.</param>
    public (T? Read, string? Gone) RecordsOfTheRun<T>(OrchestratorLayout orchestrator, Func<T?> read)
        where T : class
        => Held(orchestrator, read, whole: true);

    /// <summary>
    /// A read made of several records of the run the command read that waits on what it asks between them - each agent of a
    /// run <c>list-orchestrator</c> lists, its worktree asked of git, then the run's questions and updates - held to that
    /// run as <see cref="RecordsOfTheRun{T}"/> holds one: one look after the whole read, whatever it returned.
    /// </summary>
    /// <typeparam name="T">What the records are read into.</typeparam>
    /// <param name="orchestrator">The run's layout, as the command read it.</param>
    /// <param name="read">The records' read.</param>
    public Task<(T? Read, string? Gone)> RecordsOfTheRunAsync<T>(OrchestratorLayout orchestrator, Func<Task<T>> read)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);
        return HeldAsync<T>(orchestrator, async () => await read().ConfigureAwait(false), whole: true);
    }

    /// <summary>The hold of <see cref="OfTheRun{T}"/> and <see cref="RecordsOfTheRun{T}"/>: <see cref="HeldAsync{T}"/>'s, over a read that waits on nothing.</summary>
    private (T? Read, string? Gone) Held<T>(OrchestratorLayout orchestrator, Func<T?> read, bool whole)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(read);

        // A read that waits on nothing hands back a task already ended, so the hold ends with it on this thread.
        return HeldAsync<T>(orchestrator, () => Task.FromResult(read()), whole).GetAwaiter().GetResult();
    }

    /// <summary>
    /// The one hold of a read of the run's records (<see cref="OfTheRun{T}"/>, <see cref="RecordsOfTheRun{T}"/>,
    /// <see cref="RecordsOfTheRunAsync{T}"/>): a refusal of the read, or a failure no place made (<see cref="KnownCauses.Unplaced"/>)
    /// - a directory or a file the read listed or opened gone from under it - over a run gone is why it went, so no reader
    /// of the run's records answers a run that went as it read on its own; over a run that stands, either is raised as it
    /// came. After the read, the run is looked at where the read found none - or, for a read made of several records,
    /// whatever it returned. The look is the one owner's (<see cref="Gone"/>), never "cannot tell": what it meets looking for
    /// the record and its deletion's mark - a place it could not see past, raised as it came, a failure no place made in a file
    /// failure's code - is raised, after the read beside what the read raised (<see cref="Beside{T}"/>), neither hiding the
    /// other; a record there that cannot be read stands, by that look's own rule, unless its deletion's mark is down.
    /// </summary>
    private async Task<(T? Read, string? Gone)> HeldAsync<T>(OrchestratorLayout orchestrator, Func<Task<T?>> read, bool whole)
        where T : class
    {
        T? held;

        try
        {
            held = await read().ConfigureAwait(false);
        }
        catch (Exception unread) when (KnownCauses.Answerable(unread) || KnownCauses.Unplaced(unread))
        {
            // Whether the run went is looked at here, never in the filter, where what the look raised would be lost: over a
            // run gone, that is why; over one that stands, what the read raised goes on as it came; a look that met something
            // raises it beside what the read raised (Beside).
            var went = Beside(unread, () => Gone(orchestrator));

            if (went is not null)
            {
                return (null, went);
            }

            throw;
        }

        return (whole || held is null) && Gone(orchestrator) is { } gone ? (null, gone) : (held, null);
    }

    /// <summary>
    /// A look at whether a run went (<see cref="Gone"/>, or a caller's own reading of it) made while <paramref name="raised"/>
    /// is in hand - a read of the run's records that failed, a claim of it refused: whatever the look raises is raised beside
    /// it (<see cref="KnownCauses.BesideFailure"/>), neither hiding the other - never the look's alone, which would drop what
    /// was already ending the command. The one owner of a look beside what was raised, for this store's hold of a read
    /// (<see cref="HeldAsync{T}"/>) and a refused claim's look in <see cref="Flow.FlowService"/>.
    /// </summary>
    /// <typeparam name="T">What the look answers.</typeparam>
    /// <param name="raised">What was raised before the look.</param>
    /// <param name="look">The look.</param>
    internal static T Beside<T>(Exception raised, Func<T> look)
    {
        ArgumentNullException.ThrowIfNull(raised);
        ArgumentNullException.ThrowIfNull(look);

        try
        {
            return look();
        }
        catch (Exception looked)
        {
            throw KnownCauses.BesideFailure(raised, looked)!;
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> with no other process deciding about the repository's runs at once: the scan for
    /// unfinished runs, the choice of a run's name and the creation of its record. <see cref="Exclusively{T}"/> will
    /// not do for these, since it is a section for one orchestrator's record, and two runs - two orchestrators -
    /// would take two different ones and both pass.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="work">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">Ends a wait for another process's decision, before the work begins.</param>
    /// <param name="givenNone">
    /// What that wait waits until where it is given no stop (<see cref="StopOf"/>): the stop of the section around it, else
    /// the work's - or, for a record of what happened (a key's spend), the holder's letting go, whatever stop came, as the
    /// record's own write stands: an appended line's wait for a holder of its file (<c>AppendLog.OpenOnceFree</c>
    /// given <see cref="GivenNone.Stands"/>), as a record put whole stands at its put.
    /// </param>
    public T AcrossRuns<T>(HarnessLayout layout, Func<T> work, CancellationToken cancellationToken = default, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(work);

        return WhileHeld(RunsSectionFile(layout), work, cancellationToken, givenNone);
    }

    /// <summary>
    /// Runs <paramref name="work"/> inside the repository's one section across its runs, as
    /// <see cref="AcrossRuns{T}(HarnessLayout, Func{T}, CancellationToken, GivenNone)"/> does, for one who holds a run's layout alone:
    /// a run's directory lies in the repository's orchestrators directory, beside the section's file, as its owner's does.
    /// </summary>
    /// <param name="run">One run of the repository.</param>
    /// <param name="work">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">Ends a wait for another process's decision, before the work begins.</param>
    public T AcrossRuns<T>(OrchestratorLayout run, Func<T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(work);

        return WhileHeld(RunsSectionFileIn(Path.GetDirectoryName(run.Directory) ?? run.Directory), work, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="work"/> with no other process inside the section of <paramref name="path"/>, through the one seam
    /// every section is held through (<see cref="IRecordSections.Within{T}"/>): every record the work reads there is read as
    /// a change of it is made from, waiting for a program that holds its file (<see cref="Seen{T}"/>) - the one door of a read
    /// inside a section, so no writer there reads past it.
    /// </summary>
    /// <param name="path">The file the section is of.</param>
    /// <param name="work">The reading, the decision and the writing, all synchronous.</param>
    /// <param name="cancellationToken">
    /// Ends the wait for the section, before the work begins, and every wait for a holder of a file the work reads there. One
    /// that cannot stop gives way to the stop of the section around this one, and outside every section to the stop of the
    /// work (<see cref="Stopping"/>): no wait to enter waits on another process's section past what its work's stop says, as
    /// no wait for a holder inside one does - save the wait of a record of what happened, as <paramref name="givenNone"/> says.
    /// </param>
    /// <param name="givenNone">
    /// What the wait to enter waits until where it is given no stop (<see cref="StopOf"/>): the stop <see cref="Stopping"/>
    /// says, or - for a record of what happened, which no stop may lose - the holder's letting go, whatever stop came; the
    /// waits inside it are <see cref="Stopping"/>'s still.
    /// </param>
    private T WhileHeld<T>(string path, Func<T> work, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        var stop = StopOf(cancellationToken, givenNone);

        return _sections.Within(
            path,
            () =>
            {
                var outer = _within.Value;
                _within.Value = new SectionHeld(stop);

                try
                {
                    return work();
                }
                finally
                {
                    _within.Value = outer;
                }
            },
            stop);
    }

    /// <summary>The file that names the repository's one section across its runs (<see cref="AcrossRuns{T}(HarnessLayout, Func{T}, CancellationToken, GivenNone)"/>).</summary>
    /// <param name="layout">The repository.</param>
    public static string RunsSectionFile(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return RunsSectionFileIn(layout.OrchestratorsDirectory);
    }

    /// <summary>The section's file in the repository's orchestrators directory <paramref name="orchestrators"/>: the one place it is named.</summary>
    /// <param name="orchestrators">The repository's orchestrators directory.</param>
    private static string RunsSectionFileIn(string orchestrators) => Path.Combine(orchestrators, ".runs");

    /// <summary>
    /// The run's state whole - its facts, its inputs, its steps and what starts next - or null where the run holds none: its
    /// facts first, then its step log as far as they name it (<see cref="Flow.FlowStepsLog.Read"/>), so what is read is the run
    /// as one write left it, whatever a session writes meanwhile. A run an earlier release wrote last holds all of it in one
    /// document, and is read as that. Each step that has not started says what it waits on whole: its own words, or what holds
    /// its whole class or the run where the log says that once for every step it holds, and - for one the admission walk did
    /// not decide, whose record names the queue it waits in - the quiet, a claim past its tree's place, or its queue's word,
    /// which the log says once for all of them (<see cref="Flow.FlowWaitsStanding.Over(RecordEntries{Flow.FlowStepRecord}, Flow.FlowInstanceTree, Func{Flow.FlowStepRecord, Flow.FlowScope.Placed?}, DateTimeOffset)"/>) -
    /// for which the run's frozen definition is read, once, where a turn the log says of a class or the hold tells of a step
    /// that has not started. Where that definition does not read, the read is never refused for it: each such step says its
    /// own words as written, or the quiet, a claim past its tree's place, or its queue's word, and that is said once (<see cref="ClassWordsUntold"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The facts or the log cannot be read as one, or the log does not hold what the facts name (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowFile? ReadFlow(OrchestratorLayout orchestrator)
        => ReadFlowAs(orchestrator, own: false).File;

    /// <summary>
    /// As <see cref="ReadFlow"/>, with what the turns of its attempts under way spent since that state was written
    /// (<see cref="Flow.FlowSpendLog.Over"/>), so the run's spend and each step's are said up to the last turn: for whoever tells
    /// how the run stands, and never for one who writes the state again.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">As <see cref="ReadFlow"/>, or the log of what its turns spent does not read, or holds less than the state counts (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowFile? ReadFlowAsSpent(OrchestratorLayout orchestrator)
    {
        if (ReadFlow(orchestrator) is not { } flow)
        {
            return null;
        }

        var file = orchestrator.SpendFile;

        return ReadOf(file, SpendKind, () =>
        {
            try
            {
                return Flow.FlowSpendLog.Over(flow, _fileSystem, file, (line, why) => Unreadable(file, SpendKind, $"line {line.ToString(CultureInfo.InvariantCulture)}: {why}"));
            }
            catch (LogCutException cut)
            {
                throw Unreadable(file, SpendKind, cut.Missing ? "it is not there, and the run's state counts lines of it" : string.Create(CultureInfo.InvariantCulture, $"no line of it ends at byte {cut.Asked}, to which the run's state counts it"));
            }
        }) ?? flow;
    }

    /// <summary>
    /// As <see cref="ReadFlow"/>, with each step's record as it is written - its own words alone, or the queue it waits in -
    /// and what holds the steps as one beside them, as the log's lines come to it, with each step's holds since the log last
    /// put it (<see cref="Flow.FlowStepsHeld.HoldsSincePut"/>), which the step's own record does not hold: what a resume takes
    /// the run up from.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">As <see cref="ReadFlow"/>.</exception>
    internal (Flow.FlowFile? File, Flow.FlowWaitsStanding Waits, IReadOnlyDictionary<string, ImmutableList<Flow.FlowStepHold>> Holds) ReadFlowAsWritten(OrchestratorLayout orchestrator)
        => ReadFlowAs(orchestrator, own: true);

    /// <summary>The run's state as <see cref="ReadFlow"/> reads it, or where <paramref name="own"/> as <see cref="ReadFlowAsWritten"/> does.</summary>
    private (Flow.FlowFile? File, Flow.FlowWaitsStanding Waits, IReadOnlyDictionary<string, ImmutableList<Flow.FlowStepHold>> Holds) ReadFlowAs(OrchestratorLayout orchestrator, bool own)
    {
        if (ReadFlowState(orchestrator) is not { } state)
        {
            return (null, Flow.FlowWaitsStanding.None, ImmutableDictionary<string, ImmutableList<Flow.FlowStepHold>>.Empty);
        }

        return FlowAs(orchestrator, state, ReadFlowSteps(orchestrator, state.Log!.Through), own);
    }

    /// <summary>
    /// The run's state whole, of its facts and what the lines of its step log they name come to: what <see cref="ReadFlow"/>
    /// answers - or, where <paramref name="own"/>, <see cref="ReadFlowAsWritten"/> - of a log read already.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="state">The run's facts, which name the log.</param>
    /// <param name="held">What the log holds as far as they name it.</param>
    /// <param name="own">Whether each step's record is answered as it is written.</param>
    /// <exception cref="HarnessException">The log is another run's, or what it holds is no state of one (<see cref="HarnessExit.Refused"/>).</exception>
    internal (Flow.FlowFile File, Flow.FlowWaitsStanding Waits, IReadOnlyDictionary<string, ImmutableList<Flow.FlowStepHold>> Holds) FlowAs(OrchestratorLayout orchestrator, Flow.FlowState state, Flow.FlowStepsHeld held, bool own)
    {
        if (held.Run != state.Run)
        {
            throw Unreadable(orchestrator.StepsFile, FlowStepsKind, $"it says it is run '{held.Run}''s, and the state that names it is run '{state.Run}''s");
        }

        var whole = Flow.FlowFile.Of(state, held.Inputs, held.Steps, Flow.FlowAdmissionOrder.Next(held.Steps), held.Redirects) with { Origins = held.Origins };
        var ids = whole.Instances();

        if (whole.StepsProblem(ids) is { } steps)
        {
            throw Unreadable(orchestrator.StepsFile, FlowStepsKind, steps);
        }

        if (whole.RedirectsProblem(ids) is { } redirects)
        {
            throw Unreadable(orchestrator.StepsFile, FlowStepsKind, redirects);
        }

        if (own || !held.Waits.Turned && !whole.Steps.Any(step => step.Queue is not null))
        {
            return (whole, held.Waits, held.HoldsSincePut);
        }

        (WorkflowDefinition? Definition, StoreUnread? Why)? definition = null;
        Flow.FlowScope.Tree? tree = null;
        var told = held.Waits.Over(held.Steps, ids.Value, record => Tree()?.PlaceOf(record), held.At);

        if (definition is { Definition: null } unread)
        {
            WarnAfterwards(Hosts.ToolPackage.Id, ClassWordsUntold(orchestrator, unread.Why));
        }

        return (Flow.FlowFile.Of(state, held.Inputs, told, Flow.FlowAdmissionOrder.Next(told), held.Redirects), held.Waits, held.HoldsSincePut);

        // The run's definition, placed: read once, the first time a step's class is asked; none where it does not read, each
        // step then told as its record says.
        Flow.FlowScope.Tree? Tree()
        {
            definition ??= ReadDefinitionOrWhy(orchestrator);
            return definition.Value.Definition is { } read ? tree ??= Flow.FlowScope.Of(read) : null;
        }
    }

    /// <summary>
    /// What a read of a run's steps says, once, where the run's definition it would tell their classes of does not read - not
    /// there, there and not reading as one, or not to be read by this process (<paramref name="why"/>): every step that has
    /// not started is told by its own words alone - one in a queue the admission walk did not decide it in by the quiet, a
    /// claim past its tree's place, or its queue's word, which hold no class - and what holds whole classes of them, which the log says, is not. The
    /// read answers all the same: a listing, the status or a report never fails for it; the analysis, which reads the
    /// definition itself, refuses in its own words.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="why">Why the definition did not read; null where it is not there.</param>
    internal static string ClassWordsUntold(OrchestratorLayout orchestrator, StoreUnread? why)
        => $"'{orchestrator.DefinitionFile}' {(why is null ? "is not there" : $"{why.How}: {why.Why}")}, so what holds whole classes of run '{orchestrator.Name}''s steps, which '{orchestrator.StepsFile}' says once for all of them, is not told of them: each step that has not started says its own words alone, or - in a queue - the quiet, a claim past its tree's place, or its queue's word";

    /// <summary>
    /// The run's inputs and steps, as the first <paramref name="through"/> bytes of its step log say them: read as every
    /// record of the store is (<see cref="Seen{T}"/>, <see cref="Looked{T}"/>), and refused where the
    /// log is not there, for the run's facts name it - one refusal whether the look for it found none, answered as none here,
    /// or it was gone by the time it was read, which its read refuses (<see cref="Flow.FlowStepsLog.Gone"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="through">How many bytes of the log are the run's.</param>
    /// <exception cref="HarnessException">The log is not there or does not hold them, or cannot be read as one (<see cref="HarnessExit.Refused"/>), or could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">Where the log's path leads cannot be told past a place, which is named.</exception>
    internal Flow.FlowStepsHeld ReadFlowSteps(OrchestratorLayout orchestrator, long through)
        => Answered(ReadOrWhy(orchestrator.StepsFile, FlowStepsKind, _ => null, () => Flow.FlowStepsLog.Read(_fileSystem, orchestrator.StepsFile, through)), FlowStepsKind)
            ?? throw Flow.FlowStepsLog.Gone(orchestrator.StepsFile);

    /// <summary>
    /// The run's facts, or null where the run holds no state: what every reader that names no step of the run reads - a
    /// claim, a pause's wait, a stop, what is taken back of one, whether a run is unfinished. Nothing of its step log is read
    /// for them. Those of a run a release up to 0.7.2 wrote last are refused by their schema (<see cref="OlderRelease"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowState? ReadFlowState(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return Answered(FlowStateOrWhy(orchestrator), FlowKind);
    }

    /// <summary>As <see cref="ReadFlowState"/>, with why the facts cannot be read where they cannot: the schema first, alone, and then the facts.</summary>
    private RecordRead<Flow.FlowState> FlowStateOrWhy(OrchestratorLayout orchestrator)
        => ReadOrWhy(
            orchestrator.FlowFile,
            FlowKind,
            state => state.Problem(),
            () => JsonStateFile.ReadOfSchema<Flow.FlowState>(
                _fileSystem,
                orchestrator.FlowFile,
                Flow.FlowState.CurrentSchema,
                schema => schema == 1 ? OlderRelease.BeganTheRun("its schema is 1") : null));

    /// <summary>The writer of the run's step log, for a session's life (<see cref="WriteFlowChange"/>): it opens the log at the session's first change, and alone writes steps from then on, until it is let go.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    internal Flow.FlowStepsLog FlowSteps(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return new Flow.FlowStepsLog(_fileSystem, orchestrator.StepsFile, Told, Clock);
    }

    /// <summary>Removes one file of the store's, once no other program's open of it forbids that (<see cref="FileHolds.RemoveRecord"/>).</summary>
    private void Remove(string path) => FileHolds.RemoveRecord(_fileSystem, path, Told, Clock);

    /// <summary>Warns <paramref name="line"/>, once every record this thread holds for a change is let go (<see cref="MachineWideFile.Afterwards"/>).</summary>
    private void WarnAfterwards(string area, string line) => MachineWideFile.Afterwards(() => _output.Warn(area, line));

    /// <summary>Says a wait for another program to let go of a record of the run.</summary>
    private void Told(Waiting.WaitTold told) => _output.Info(Hosts.ToolPackage.Id, told.Line());

    /// <summary>
    /// Writes the run's state whole, as given: a run's state made outside a session's own records, and a test's. What differs
    /// of its steps, and of the redirects it owes, from those that stand is one line of its step log (<see cref="Flow.FlowStepsLine.Between"/>), and the facts
    /// name it; where nothing does, the log is left as it is, and its writer's. Over a state that does not read the log is made
    /// anew.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="file">The state, which must be one.</param>
    /// <exception cref="DssHarness.Core.FileSystem.AppendFileHeldException">Its steps differ, and a session holds the log; nothing was written.</exception>
    public void WriteFlow(OrchestratorLayout orchestrator, Flow.FlowFile file)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(file);

        _ = WriteWhole(orchestrator, file, FlowStateOrWhy(orchestrator).Record, told: null, own: false);
    }

    /// <summary>
    /// Writes <paramref name="made"/> over <paramref name="stood"/>, the facts as they stand: the line its steps differ by, where
    /// they do, and then its facts. Returns it as it was written, with its steps as the log folds them once that line is taken
    /// (<see cref="Flow.FlowStepsHeld.After"/>) - the log's own fold where no line is written, and a log's first line's where it
    /// held none - so the place each record took there (<see cref="RecordEntries{T}.PlaceOf"/>) is the one a reader of the log
    /// tells it by: a place a step taken out of the records left stays empty, and one put again stands after every other.
    /// Where <paramref name="own"/>, each step's record says its own words, and what the log says holds whole classes of them
    /// stands; else each says all it waits on, and whatever the log says holds a class is lifted.
    /// </summary>
    private (Flow.FlowFile File, RecordEntries<Flow.FlowStepRecord> Steps) WriteWhole(OrchestratorLayout orchestrator, Flow.FlowFile made, Flow.FlowState? stood, Action<Waiting.WaitTold>? told, bool own)
    {
        // Held to what a whole state is before anything is written: its log's line is written before the facts are.
        Refuse(orchestrator.FlowFile, made.Problem());

        var through = stood?.Log?.Through ?? 0;
        var said = through == 0 ? null : ReadFlowSteps(orchestrator, through);
        var line = Flow.FlowStepsLine.Between(said, made, Clock.GetUtcNow(), own ? said?.Waits : null);

        // A line is written wherever the log held none (FlowStepsLine.First), so the log holds a fold wherever none is.
        var folded = line is null ? said!.Steps : Flow.FlowStepsHeld.After(said, line).Steps;

        if (line is null)
        {
            made = Named(through);
            WriteFlowState(orchestrator, made);
            return (made, folded);
        }

        _fileSystem.CreateDirectory(orchestrator.Directory);

        using var steps = new Flow.FlowStepsLog(_fileSystem, orchestrator.StepsFile, told, Clock);
        _ = steps.Write(through, _ => line, named => WriteFlowState(orchestrator, made = Named(named)), Stopping);
        _output.Publish(new RecordWritten(FlowStepsKind, orchestrator.StepsFile));
        return (made, folded);

        Flow.FlowFile Named(long end) => made with { Schema = Flow.FlowState.CurrentSchema, Log = new Flow.FlowStepsAt(OrchestratorLayout.StepsFileName, end), Steps = folded };
    }

    /// <summary>
    /// Writes the run's facts, as given: for a writer inside the run's own section that decided them from the state read there
    /// (<see cref="ReadFlowState"/>) - the claim, a take-back, <c>stop-orchestrator --now</c> (<see cref="Exclusively{T}"/>) -
    /// where every write of the state is made. A part of them changed is written by <see cref="Rewrite"/>, and a change a
    /// session made of its steps by <see cref="WriteFlowChange"/>, each in that section. Of a state
    /// held whole its facts alone are written: its steps are its log's.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="state">The facts, which must be a run's.</param>
    public void WriteFlowState(OrchestratorLayout orchestrator, Flow.FlowState state)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(state);

        var facts = state is Flow.FlowFile whole ? whole.Facts() : state;
        Write<object>(orchestrator.FlowFile, FlowKind, facts, facts.Problem());
    }

    /// <summary>
    /// Takes the mark of an engine's start back from the run's state where it holds it (<see cref="Flow.FlowState.Starting"/>):
    /// what a session's release does once its owner is gone (<see cref="Flow.FlowRunOwner.Release"/>). Everything else the
    /// state says stands as it stands in the run's own section, where the mark is taken back (<see cref="Rewrite"/>) - a request
    /// handed to the session among it (<see cref="Flow.FlowState.Handed"/>), and what another command closed since; a state that
    /// holds no mark, and a run that holds no state, are left as they are.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <returns>The state as it stood; null where the run holds none.</returns>
    /// <exception cref="HarnessException">
    /// The section could not be entered, or the state cannot be read as one (<see cref="HarnessExit.Refused"/>) or could not
    /// be read (<see cref="HarnessExit.FileFailed"/>); nothing was written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the state could not see past, raised as it came.</exception>
    /// <exception cref="IOException">The state could not be written: the file system's own failure, raised as it came (<see cref="KnownCauses.FileFailure"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the state: raised as it came, the same failure (<see cref="KnownCauses.FileFailure"/>).</exception>
    public Flow.FlowState? Unmark(OrchestratorLayout orchestrator)
        => Rewrite(orchestrator, flow => flow.Starting is true ? flow with { Starting = null } : flow);

    /// <summary>
    /// Writes the run's facts again as <paramref name="rewritten"/> says them from the state as it stands, inside the run's own
    /// section (<see cref="IntoTheRun{T}"/>), where every other writer of it writes - the claim, the poll, a take-back,
    /// <c>stop-orchestrator --now</c> - so nothing another command writes between the read and the write is
    /// written over: the one read and write of a change of part of it - the mark's taking back, what a start stands on once a
    /// stop or a pause is asked of it (<see cref="Flow.IFlowRecords.Stand"/>), and what it said before a start that never went
    /// on (<see cref="Flow.IFlowRecords.Unstand"/>) - nothing written where it hands the state back as it stood, and a run that
    /// holds no state left so.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="rewritten">The state as it is to be, from the state as it stands.</param>
    /// <returns>The state as it stood before; null where the run holds none.</returns>
    /// <exception cref="HarnessException">
    /// The section could not be entered, or the state cannot be read as one (<see cref="HarnessExit.Refused"/>) or could not
    /// be read (<see cref="HarnessExit.FileFailed"/>); nothing was written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the state could not see past, raised as it came.</exception>
    /// <exception cref="IOException">The state could not be written: the file system's own failure, raised as it came (<see cref="KnownCauses.FileFailure"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the state: raised as it came, the same failure (<see cref="KnownCauses.FileFailure"/>).</exception>
    public Flow.FlowState? Rewrite(OrchestratorLayout orchestrator, Func<Flow.FlowState, Flow.FlowState> rewritten)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(rewritten);

        return IntoTheRun<Flow.FlowState?>(orchestrator, () =>
        {
            if (Answered(FlowStateOrWhy(orchestrator), FlowKind) is not { } stood)
            {
                return null;
            }

            var written = rewritten(stood);

            if (!ReferenceEquals(written, stood))
            {
                WriteFlowState(orchestrator, written);
            }

            return stood;
        });
    }

    /// <summary>
    /// Writes <paramref name="made"/>, the run's state a resume reconciled, whole in hand, inside the run's own section
    /// (<see cref="IntoTheRun{T}"/>), over the state as it stands there (<see cref="Flow.FlowState.Over"/>): the run's history
    /// of the requests asked of its engine, which only grows, joined with what the state on disk held of it, so a request
    /// another command closed or took back meanwhile - a pause's or a stop's take-back, <c>stop-orchestrator --now</c> - is
    /// never written out of it. What differs of its steps is one line of its step log, and the facts name it; each step's record
    /// says its own words (<see cref="ReadFlowAsWritten"/>), and what the log says holds whole classes of
    /// them stands. A run that holds no state yet is written as made.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="made">The state as the resume made it.</param>
    /// <returns>
    /// The state written, and its steps as its log folds them once that write's line is taken (<see cref="WriteWhole"/>): the
    /// one measure of where each record stands in the run's records, which a reader of the log places it by too.
    /// </returns>
    /// <exception cref="HarnessException">
    /// The section could not be entered; whether the state is there cannot be told; or the state on disk, or its step log,
    /// cannot be read as one (<see cref="HarnessExit.Refused"/>), or could not be read - nothing was written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the state could not see past, raised as it came.</exception>
    /// <exception cref="IOException">The state could not be written: the file system's own failure, raised as it came (<see cref="KnownCauses.FileFailure"/>).</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the state: raised as it came, the same failure (<see cref="KnownCauses.FileFailure"/>).</exception>
    internal (Flow.FlowFile File, RecordEntries<Flow.FlowStepRecord> Steps) WriteFlowOver(OrchestratorLayout orchestrator, Flow.FlowFile made)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(made);

        return IntoTheRun(orchestrator, () =>
        {
            var stood = Answered(FlowStateOrWhy(orchestrator), FlowKind);
            return WriteWhole(orchestrator, made.Over(stood), stood, Told, own: true);
        });
    }

    /// <summary>
    /// Writes one change of a run its session holds, inside the run's own section (<see cref="IntoTheRun{T}"/>): the line
    /// its steps changed by, on the disk first, and then its facts, <paramref name="made"/> over those that stand there
    /// (<see cref="Flow.FlowState.Over"/>) - as <see cref="WriteFlowOver"/> joins them - which name the line: the moment the
    /// change is the run's. It costs what changed of the run, however many steps it has. A state on disk that does not read as
    /// one, or could not be read, is written over, for every write of the session must stand: what it says of the run's steps
    /// is the log's, which the session holds. The session's first alone is refused there, for it would not know how much of the
    /// log is the run's.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="made">The facts, as the session holds them.</param>
    /// <param name="line">The line, from how many bytes of the log are the run's; null where no step changed.</param>
    /// <param name="steps">The run's step log, as the session holds it (<see cref="FlowSteps"/>).</param>
    /// <param name="ids">The run's instances, which what is written names.</param>
    /// <returns>
    /// The facts written; and why those on disk could not be read, in words that follow "for" - it does not read as one, or it
    /// could not be read - where they were written over, what another command recorded there not kept; null where they were
    /// read.
    /// </returns>
    /// <exception cref="HarnessException">
    /// The section could not be entered, or whether the state is there cannot be told; at the session's first change, the
    /// state cannot be read as one, or could not be read; or the log no longer holds the run's own lines. Nothing was written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the state could not see past, raised as it came.</exception>
    /// <exception cref="IOException">The line or the facts could not be written: the file system's own failure, raised as it came (<see cref="KnownCauses.FileFailure"/>); the run stands as it stood.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the facts: raised as it came, the same failure (<see cref="KnownCauses.FileFailure"/>).</exception>
    internal (Flow.FlowState Written, string? Unread) WriteFlowChange(OrchestratorLayout orchestrator, Flow.FlowState made, Func<long, Flow.FlowStepsLine?> line, Flow.FlowStepsLog steps, Flow.FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(ids);

        return IntoTheRun<(Flow.FlowState Written, string? Unread)>(orchestrator, () =>
        {
            var stood = FlowStateOrWhy(orchestrator);
            var written = made.Over(steps.IsOpen ? stood.Record : Answered(stood, FlowKind));

            var appended = steps.Write(
                stood.Record?.Log?.Through,
                committed =>
                {
                    var said = line(committed);
                    Refuse(steps.FilePath, said?.Problem(ids));
                    return said;
                },
                through => WriteFlowState(orchestrator, written = written with { Log = new Flow.FlowStepsAt(OrchestratorLayout.StepsFileName, through) }),
                Stopping);

            if (appended)
            {
                _output.Publish(new RecordWritten(FlowStepsKind, steps.FilePath));
            }

            return (written, stood.Why is not { } why ? null : stood.AsOne ? $"it does not read as one: {why}" : $"it could not be read: {why}");
        });
    }

    /// <summary>The run's status, or null where the run holds none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The status cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public WorkflowStatus? ReadWorkflowStatus(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read<WorkflowStatus>(orchestrator.WorkflowStatusFile, WorkflowStatusKind, status => status.Problem());
    }

    /// <summary>Writes the run's status.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="status">The status, which must be one.</param>
    public void WriteWorkflowStatus(OrchestratorLayout orchestrator, WorkflowStatus status)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(status);
        Write(orchestrator.WorkflowStatusFile, WorkflowStatusKind, status, status.Problem());
    }

    /// <summary>
    /// The run's plan, or null where the run holds none: each place's last entry its log holds, read on from where this store
    /// last read it to (<see cref="WorkflowPlan"/>) - the one reading of the plan every reader goes through.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The plan cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public WorkflowPlan? ReadWorkflowPlan(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<WorkflowPlan, WorkflowPlanChange>(orchestrator.WorkflowPlanFile), WorkflowPlanKind);
    }

    /// <summary>
    /// Writes the run's plan: the entries it holds that the run's log of it does not, as one line of it (<see cref="WriteWhole"/>)
    /// - or, where the log stands and does not read as one, the log made again whole of it, told so with why: the plan is made
    /// of what the run's state holds and no engine reads it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="plan">The plan, whole, which must be one.</param>
    /// <exception cref="HarnessException">The log could not be read at all (<see cref="HarnessExit.FileFailed"/>), or the run's section refused the write.</exception>
    public void WriteWorkflowPlan(OrchestratorLayout orchestrator, WorkflowPlan plan)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(plan);
        WriteWhole(orchestrator, LogOf<WorkflowPlan, WorkflowPlanChange>(orchestrator.WorkflowPlanFile), WorkflowPlanKind, plan, derived: true);
    }

    /// <summary>The run's pre-existing issues, or null where the run holds none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public PreExistingIssuesFile? ReadPreExistingIssues(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<PreExistingIssuesFile, PreExistingIssuesChange>(orchestrator.PreExistingIssuesFile), PreExistingIssuesKind);
    }

    /// <summary>Writes the run's pre-existing issues: what they hold that the run's log of them does not, as one line of it (<see cref="WriteWhole"/>).</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="issues">The issues, whole, which must be one.</param>
    public void WritePreExistingIssues(OrchestratorLayout orchestrator, PreExistingIssuesFile issues)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(issues);
        WriteWhole(orchestrator, LogOf<PreExistingIssuesFile, PreExistingIssuesChange>(orchestrator.PreExistingIssuesFile), PreExistingIssuesKind, issues);
    }

    /// <summary>
    /// The run's record of affected tests, as its writer meant it (<see cref="FlowAffectedTestsFile.AsWritten"/>), each
    /// entry's work item one's own instance among the run's (<see cref="FlowAffectedTestsFile.ItemProblem"/>); or null where
    /// the run holds none. Every entry is looked at, for its caller asks of them all.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="items">The run's work items, as its record of its steps names them (<see cref="FlowItems.Of(FlowFile)"/>): whose units each entry a release from 0.6.21 to 0.7.2 kept holds.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowAffectedTestsFile? ReadAffectedTests(OrchestratorLayout orchestrator, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(items);
        return Answered(AffectedTestsOf(orchestrator, items), AffectedTestsKind);
    }

    /// <summary>The run's record of affected tests as <see cref="ReadAffectedTests"/> gives it, or why it cannot be read.</summary>
    private RecordRead<FlowAffectedTestsFile> AffectedTestsOf(OrchestratorLayout orchestrator, FlowItems items)
    {
        var read = ReadOrWhy(LogOf<FlowAffectedTestsFile, FlowAffectedChange>(orchestrator.AffectedTestsFile));

        return read.Record is not { } affected ? read
            : FlowAffectedTestsFile.ItemProblem(affected.Entries, items.Ids) is { } problem ? RecordRead<FlowAffectedTestsFile>.NotAsOne(read.Path, problem)
            : RecordRead<FlowAffectedTestsFile>.Of(read.Path, affected.AsWritten(items));
    }

    /// <summary>
    /// Whether the run holds a record of affected tests that reads as one by its shape alone
    /// (<see cref="FlowAffectedTestsFile.Problem()"/>): what a run's start asks before it makes an empty one, reading no
    /// record of the run's steps - where each entry's work item stands among the run's instances is its readers' to hold
    /// (<see cref="ReadAffectedTests"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public bool HoldsAffectedTests(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<FlowAffectedTestsFile, FlowAffectedChange>(orchestrator.AffectedTestsFile), AffectedTestsKind) is not null;
    }

    /// <summary>
    /// The run's record of affected tests, or the file it stands in and why it cannot be read: the record null and the second
    /// set where the file is there and does not read, or this process could not read it at all - whether it is there, or its
    /// bytes - (the why says which, <see cref="StoreUnread.AsOne"/>), both null where it is not there - for a reader that
    /// answers anyway and says so in its own words, where <see cref="ReadAffectedTests"/> refuses the whole read. Read as that
    /// one reads it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="items">The run's work items, as its record of its steps names them (<see cref="FlowItems.Of(FlowFile)"/>).</param>
    public (FlowAffectedTestsFile? Affected, (string File, StoreUnread Why)? Unread) ReadAffectedTestsOrWhy(OrchestratorLayout orchestrator, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(items);

        var read = AffectedTestsOf(orchestrator, items);
        return (read.Record, read.Why is { } why ? (read.Path, new StoreUnread(why, read.AsOne)) : null);
    }

    /// <summary>
    /// A test step's proof of who broke its red tests (<see cref="FlowProof"/>), or why it cannot be read: the proof null and
    /// the why set where the file is there and does not read, or this process could not read it at all - whether it is
    /// there, or its bytes - (the why says which, <see cref="StoreUnread.AsOne"/>), both null where it is not there - for
    /// the report, which says so and answers anyway.
    /// </summary>
    /// <param name="file">The step's <c>proof.json</c>.</param>
    public (FlowProof? Proof, StoreUnread? Why) ReadProofOrWhy(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        return ReadAnswering<FlowProof>(file, ProofKind, proof => proof.Problem(), () => JsonStateFile.Read<FlowProof>(_fileSystem, file));
    }

    /// <summary>Writes a test step's proof of who broke its red tests whole, as each run of it ends; it is not told, for the step's output names it.</summary>
    /// <param name="file">The step's <c>proof.json</c>.</param>
    /// <param name="proof">The proof, which must be one.</param>
    public void WriteProof(string file, FlowProof proof)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(proof);
        Write(file, ProofKind, proof, proof.Problem(), told: false);
    }

    /// <summary>
    /// Writes the run's record of affected tests: what it holds that the run's log of it does not, as one line of it
    /// (<see cref="WriteWhole"/>), each entry that line puts held as its readers hold it - its work item one's own instance
    /// among the run's (<see cref="FlowAffectedTestsFile.ItemProblem"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="affected">The record, which must be one.</param>
    /// <param name="ids">The run's instances, as the engine holds them.</param>
    public void WriteAffectedTests(OrchestratorLayout orchestrator, FlowAffectedTestsFile affected, Flow.FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(affected);
        ArgumentNullException.ThrowIfNull(ids);
        WriteWhole(
            orchestrator,
            LogOf<FlowAffectedTestsFile, FlowAffectedChange>(orchestrator.AffectedTestsFile),
            AffectedTestsKind,
            affected,
            line => FlowAffectedTestsFile.ItemProblem(line.Put ?? [], ids));
    }

    /// <summary>The run's issues owed its next round, or null where the run holds none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowNextRoundFile? ReadNextRound(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<FlowNextRoundFile, FlowNextRoundChange>(orchestrator.NextRoundFile), NextRoundKind);
    }

    /// <summary>Writes the run's issues owed its next round: what they hold that the run's log of them does not, as one line of it (<see cref="WriteWhole"/>).</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="next">The issues, whole, which must be one.</param>
    public void WriteNextRound(OrchestratorLayout orchestrator, FlowNextRoundFile next)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(next);
        WriteWhole(orchestrator, LogOf<FlowNextRoundFile, FlowNextRoundChange>(orchestrator.NextRoundFile), NextRoundKind, next);
    }

    /// <summary>One agent's item's closure ledger, or null where its directory holds none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent whose item the ledger is of.</param>
    /// <exception cref="HarnessException">
    /// The file cannot be read as one, or a link stands on the way to the agent's place (<see cref="HarnessExit.Refused"/>,
    /// <see cref="OrchestratorLayout.AgentPlaceAt"/>).
    /// </exception>
    public FlowClosureLedgerFile? ReadClosureLedger(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        return ReadClosureLedger(orchestrator.AgentPlaceAt(_fileSystem, agent));
    }

    /// <summary>The closure ledger of the item of the agent at <paramref name="place"/>, or null where its directory holds none.</summary>
    /// <param name="place">The agent's place, as its name was asked (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowClosureLedgerFile? ReadClosureLedger(AgentPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return Read<FlowClosureLedgerFile>(place.ClosureLedgerFile, ClosureLedgerKind, ledger => ledger.Problem());
    }

    /// <summary>Writes one agent's item's closure ledger.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent whose item the ledger is of.</param>
    /// <param name="ledger">The ledger, which must be one.</param>
    /// <exception cref="HarnessException">A link stands on the way to the agent's place (<see cref="OrchestratorLayout.AgentPlaceAt"/>).</exception>
    public void WriteClosureLedger(OrchestratorLayout orchestrator, string agent, FlowClosureLedgerFile ledger)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentNullException.ThrowIfNull(ledger);
        Write(orchestrator.AgentPlaceAt(_fileSystem, agent).ClosureLedgerFile, ClosureLedgerKind, ledger, ledger.Problem());
    }

    /// <summary>One step's own record, wherever the run keeps it, or null where the step's directory holds none.</summary>
    /// <param name="recordFile">The record's path, as <see cref="OrchestratorLayout"/> spells it.</param>
    /// <exception cref="HarnessException">The record cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowStepRecord? ReadStepRecord(string recordFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordFile);
        return Read<FlowStepRecord>(recordFile, StepRecordKind, record => record.Problem());
    }

    /// <summary>
    /// One step's own record, wherever the run keeps it, with why it cannot be where it cannot: the record null where none
    /// was read and the why null where one was or the file is not there - for a reader that names the step anyway.
    /// </summary>
    /// <param name="recordFile">The record's path, as <see cref="OrchestratorLayout"/> spells it.</param>
    public (FlowStepRecord? Record, string? Why) ReadStepRecordOrWhy(string recordFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordFile);

        var (record, why, _) = ReadOrWhy<FlowStepRecord>(recordFile, StepRecordKind, record => record.Problem(), () => JsonStateFile.Read<FlowStepRecord>(_fileSystem, recordFile));
        return (record, why);
    }

    /// <summary>
    /// The lines of one step's log of its tellings by plan updates up to where its record names (<see cref="FlowStepRecord.ToldKept"/>),
    /// each read as one that may follow those before (<see cref="FlowStepTellings.Fold"/>) - lines past that place are none of
    /// the record's; empty where the record names no log. The one reader of a step's tellings: a resume's, and every reader of a run's records.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="record">The step's record, as the run's records hold it.</param>
    /// <param name="ids">The run's instances, so a refusal names the step as a person reads it.</param>
    /// <returns>The lines, and the tellings they come to.</returns>
    /// <exception cref="HarnessException">The log does not hold what the record names (<see cref="HarnessExit.Refused"/>), or could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public (IReadOnlyList<FlowStepToldLine> Lines, IReadOnlyList<FlowStepTold> Told) ReadStepTold(OrchestratorLayout orchestrator, FlowStepRecord record, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(ids);

        if (record.ToldKept is not { } kept)
        {
            return ([], []);
        }

        var file = Path.Combine(orchestrator.InstanceDirectory(_fileSystem, record.Instance, record.Agent), OrchestratorLayout.StepToldFileName);
        List<FlowStepToldLine> lines;

        try
        {
            // Through the one door of a read: a log this process could not open is the store's own refusal, naming it.
            lines = ReadOf<List<FlowStepToldLine>>(
                file,
                StepToldKind,
                () => [.. JsonStateFile.EachOfLog<FlowStepToldLine>(_fileSystem, file, (line, why) => Unread(line, why), through: kept.Bytes).Select(read => read.Record ?? throw Unread(read.Whole.Lines + 1, "it is not whole"))]) ?? [];
        }
        catch (LogCutException cut)
        {
            throw StepToldNotHeld(file, ids.Said(record.Instance), kept, cut.Missing);
        }

        if (lines.Count != kept.Lines)
        {
            throw StepToldRefused(file, ids.Said(record.Instance), string.Create(CultureInfo.InvariantCulture, $"it holds {lines.Count} line(s), and the step's record names {kept.Lines}"));
        }

        var (told, refused) = FlowStepTellings.Fold(lines);
        return refused is { } at ? throw Unread(at.Line, at.Why) : (lines, told.Entries);

        HarnessException Unread(int line, string why)
            => StepToldRefused(file, ids.Said(record.Instance), string.Create(CultureInfo.InvariantCulture, $"line {line}: {why}"));
    }

    /// <summary>
    /// The refusal of a step's log of tellings <paramref name="file"/> that does not hold the bytes its record names
    /// (<paramref name="kept"/>) - cut short, or not there, said as which: the one wording, whether a resume reads it
    /// (<see cref="ReadStepTold"/>) or a session's write goes on appending to it (<c>FlowRunRecords.ToldLogOf</c>).
    /// </summary>
    /// <param name="file">The log.</param>
    /// <param name="said">The step, as a person reads it (<see cref="FlowInstanceTree.Said"/>).</param>
    /// <param name="kept">How far its record says it reads.</param>
    /// <param name="missing">Whether it is not there, as what opened or read it found it (<see cref="LogCutException.Missing"/>).</param>
    internal static HarnessException StepToldNotHeld(string file, string said, FlowStepToldKept kept, bool missing)
        => StepToldRefused(file, said, missing
            ? $"it is not there, and the step's record names {kept.Bytes.ToString(CultureInfo.InvariantCulture)} byte(s) of it"
            : $"it does not hold the {kept.Bytes.ToString(CultureInfo.InvariantCulture)} byte(s) the step's record names");

    /// <summary>The refusal of a step's log of tellings <paramref name="file"/> that does not read as its record names, saying <paramref name="why"/> (13).</summary>
    private static HarnessException StepToldRefused(string file, string said, string why)
        => new(HarnessExit.Refused, $"'{file}' does not read as the tellings of step '{said}': {why}; nothing was changed, and a telling is never guessed at");

    /// <summary>
    /// Makes the log of tellings of the step whose directory is <paramref name="directory"/> whole of
    /// <paramref name="lines"/> (<see cref="OrchestratorLayout.StepToldFileName"/>), replacing whatever stood there: the one
    /// making of a step's log whole - a step told first in this session, and one whose record an earlier build kept its
    /// tellings in, made whole as the resume takes the run up. Each line written once.
    /// </summary>
    /// <param name="directory">The step's own directory.</param>
    /// <param name="lines">Every line the step holds, one at least.</param>
    /// <returns>How far the log reads, as the step's record names it.</returns>
    public FlowStepToldKept MakeStepTold(string directory, IReadOnlyList<FlowStepToldLine> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentOutOfRangeException.ThrowIfZero((lines ?? throw new ArgumentNullException(nameof(lines))).Count);

        return new FlowStepToldKept(lines.Count, AppendLog.Make(_fileSystem, Path.Combine(directory, OrchestratorLayout.StepToldFileName), lines.Select(StepToldLineOf), CancellationToken.None)[^1].Bytes);
    }

    /// <summary>One line of a step's log of tellings, as it is written: one step of the work a write is.</summary>
    /// <param name="line">The line.</param>
    public static string StepToldLineOf(FlowStepToldLine line)
    {
        Work.Step();
        return JsonSerializer.Serialize(line, JsonStateFile.LineOptions);
    }

    /// <summary>Writes one step's own record, wherever the run keeps it.</summary>
    /// <param name="recordFile">The record's path, as <see cref="OrchestratorLayout"/> spells it.</param>
    /// <param name="record">The record, which must be one.</param>
    public void WriteStepRecord(string recordFile, FlowStepRecord record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordFile);
        ArgumentNullException.ThrowIfNull(record);
        Write(recordFile, StepRecordKind, record, record.Problem());
    }

    /// <summary>The run's owner, or null where none is recorded.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The owner cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public RunOwner? ReadOwner(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return ReadOwner(orchestrator.OwnerFile, OwnerKind);
    }

    /// <summary>
    /// The owner one owner file records - a run's engine, a side-task's chat - or null where none is recorded: strictly,
    /// a file that cannot be read, holds null or does not hold together refused, never read as no owner. Its system is read
    /// from the file beside it (<see cref="RecordedSystems"/>), the owner refused alike where that cannot be read, and untold
    /// where it names none.
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it: <see cref="OwnerKind"/> for a run's.</param>
    /// <exception cref="HarnessException">The owner cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public RunOwner? ReadOwner(string ownerFile, string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        return Read(
            ownerFile,
            what,
            owner => owner.Problem(),
            () => Told(JsonStateFile.Read<RunOwner>(_fileSystem, ownerFile), ownerFile));
    }

    /// <summary>
    /// <see cref="ReadOwner(string, string)"/> for a change made from what it reads - a claim, a record kept only by its
    /// owner, the owner's removal - which its caller makes under a lock of its own, none of the store's sections: read once no
    /// other program holds the file, as a read inside a section is (<see cref="Door{TRead}"/>).
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    /// <exception cref="HarnessException">The owner cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public RunOwner? ReadOwnerToChange(string ownerFile, string what)
        => ReadToChange(() => ReadOwner(ownerFile, what));

    /// <summary>
    /// What <paramref name="read"/> reads of the store's records for a change its caller makes from it outside every section -
    /// a run looked for before anything is asked of it: each record read once no other program holds its file, as a read
    /// inside a section is (<see cref="Door{TRead}"/>), each wait said. A stop of the work ends the wait, and the records are
    /// then read once more as they are, a file held then being the failure (<see cref="FileHolds.OrAtOnce"/>).
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="read">The reads.</param>
    internal T ReadToChange<T>(Func<T> read) => FileHolds.OrAtOnce(() => InAChange(read), read);

    /// <summary><paramref name="work"/> with every read of it one a change is made from: inside the section around it, else as inside one with no stop but the work's.</summary>
    private T InAChange<T>(Func<T> work)
    {
        if (_within.Value is not null)
        {
            return work();
        }

        _within.Value = new SectionHeld(CancellationToken.None);

        try
        {
            return work();
        }
        finally
        {
            _within.Value = null;
        }
    }

    /// <summary><paramref name="owner"/>, as <paramref name="ownerFile"/> holds it, told its system where the file beside it says one.</summary>
    private RunOwner? Told(RunOwner? owner, string ownerFile)
        => owner is not null && RecordedSystems.Read(_fileSystem, ownerFile).Of(owner) is { } system ? owner with { System = system } : owner;

    /// <summary>Writes the run's owner.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="owner">The owner, which must be one.</param>
    public void WriteOwner(OrchestratorLayout orchestrator, RunOwner owner)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        WriteOwner(orchestrator.OwnerFile, OwnerKind, owner);
    }

    /// <summary>Writes the owner of one owner file.</summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as the front end is told it was written: <see cref="OwnerKind"/> for a run's.</param>
    /// <param name="owner">The owner, which must be one.</param>
    public void WriteOwner(string ownerFile, string what, RunOwner owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentNullException.ThrowIfNull(owner);

        // Its system beside it first, never in it: a build before this one reads an owner file strictly.
        Refuse(ownerFile, owner.Problem());
        RecordedSystems.Write(_fileSystem, ownerFile, [owner], () => Write(ownerFile, what, owner with { System = null }, owner.Problem()), Stopping);
    }

    /// <summary>Removes the run's owner, where the run holds one.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    public void RemoveOwner(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        RemoveOwner(orchestrator.OwnerFile);
    }

    /// <summary>Removes the owner one owner file records, where it records one.</summary>
    /// <param name="ownerFile">The owner file.</param>
    public void RemoveOwner(string ownerFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerFile);

        RecordedSystems.RemoveWithRecord(_fileSystem, ownerFile, Told, Clock);
    }

    /// <summary>
    /// The orchestrator entry as it ran, frozen, or null where the run holds none (<see cref="FrozenDefinition"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The entry cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public WorkflowDefinition? ReadDefinition(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(orchestrator.DefinitionFile, DefinitionKind, _ => null, () => FrozenDefinition.Read(_fileSystem, orchestrator.DefinitionFile));
    }

    /// <summary>
    /// The orchestrator entry as it ran, frozen, or why it cannot be read: the entry null and the why set where the file
    /// is there and does not read, or this process could not read it at all - whether it is there, or its bytes - (the why
    /// says which, <see cref="StoreUnread.AsOne"/>), both null where it is not there - for a reader that answers anyway and
    /// says so in its own words, where <see cref="ReadDefinition"/> refuses the whole read. Read as that one reads it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    public (WorkflowDefinition? Definition, StoreUnread? Why) ReadDefinitionOrWhy(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return ReadAnswering(orchestrator.DefinitionFile, DefinitionKind, _ => null, () => FrozenDefinition.Read(_fileSystem, orchestrator.DefinitionFile));
    }

    /// <summary>Writes the orchestrator entry as it ran, frozen, however deep its steps nest (<see cref="FrozenDefinition.Write"/>).</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="definition">The definition, as it ran.</param>
    public void WriteDefinition(OrchestratorLayout orchestrator, WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(definition);
        Write(orchestrator.DefinitionFile, DefinitionKind, problem: null, told: true, () => FrozenDefinition.Write(_fileSystem, orchestrator.DefinitionFile, definition, Stopping));
    }

    /// <summary>Every question the run raised and every answer it was given, or null where the run holds none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowQuestionsFile? ReadFlowQuestions(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<FlowQuestionsFile, FlowQuestionsChange>(orchestrator.QuestionsFile), QuestionsKind);
    }

    /// <summary>Writes the run's questions and answers: what they hold that the run's log of them does not, as one line of it (<see cref="WriteWhole"/>).</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="file">The questions and answers, whole, which must be one.</param>
    public void WriteFlowQuestions(OrchestratorLayout orchestrator, FlowQuestionsFile file)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(file);
        WriteWhole(orchestrator, LogOf<FlowQuestionsFile, FlowQuestionsChange>(orchestrator.QuestionsFile), QuestionsKind, file);
    }

    /// <summary>
    /// Writes the run's questions again as <paramref name="rewritten"/> says them from the file as it stands - what a start
    /// stands on once a stop or a pause is asked of it defers among them (<see cref="Flow.IFlowRecords.Stand"/>), as
    /// <see cref="Rewrite"/> writes the run's state: nothing written where it hands the file back as it stood, and a run that
    /// holds none left so.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="rewritten">The questions as they are to be, from the file as it stands.</param>
    /// <returns>The questions as they stood before; null where the run holds none.</returns>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowQuestionsFile? RewriteFlowQuestions(OrchestratorLayout orchestrator, Func<FlowQuestionsFile, FlowQuestionsFile> rewritten)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(rewritten);

        if (ReadFlowQuestions(orchestrator) is not { } stood)
        {
            return null;
        }

        var written = rewritten(stood);

        if (!ReferenceEquals(written, stood))
        {
            WriteFlowQuestions(orchestrator, written);
        }

        return stood;
    }

    /// <summary>Every plan update the run has taken, or null where the run holds none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowUpdatesFile? ReadFlowUpdates(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<FlowUpdatesFile, FlowUpdatesChange>(orchestrator.UpdatesFile), UpdatesKind);
    }

    /// <summary>
    /// The run's events (<see cref="FlowEventLog.Read"/>), read through the one door of a read (<see cref="ReadOf{T}"/>): none
    /// where the log is not there, or went between the look at it and its opening; one this process could not read at all
    /// fails the read as every record of the store does, never a raw failure of the file.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <returns>Each event the log holds, and what its reader set aside, in its words.</returns>
    /// <exception cref="HarnessException">A whole line is not the run's next event (<see cref="HarnessExit.Refused"/>), or the log could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">Where the log's path leads cannot be told past a place, which is named.</exception>
    public (IReadOnlyList<FlowEvent> Events, string? Torn) ReadEvents(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        var read = ReadOf(orchestrator.EventsFile, EventsKind, () => FlowEventLog.Read(_fileSystem, orchestrator.EventsFile));
        return read.Events is null ? ([], null) : read;
    }

    /// <summary>Writes the run's plan updates: what they hold that the run's log of them does not, as one line of it (<see cref="WriteWhole"/>).</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="file">The plan updates, whole, which must be one.</param>
    public void WriteFlowUpdates(OrchestratorLayout orchestrator, FlowUpdatesFile file)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(file);
        WriteWhole(orchestrator, LogOf<FlowUpdatesFile, FlowUpdatesChange>(orchestrator.UpdatesFile), UpdatesKind, file);
    }

    /// <summary>
    /// Takes one plan update into the record of a run that stands (<see cref="IntoStanding{T}"/>), as one line of its log: read and written inside the run's own section, so
    /// two writers of it never lose an entry each other wrote, and the id - <c>u&lt;n&gt;</c>, over every update it holds -
    /// is given under the same lock, so two can never take one id. Whether a change is handed to a live engine or
    /// recorded here queued is decided by its caller in the repository's one section every session claims its run in,
    /// never by this lock.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="at">When the update was taken.</param>
    /// <param name="make">The entry, given the id the next update takes.</param>
    /// <param name="taking">
    /// What the command decides once the updates have read and the entry is one they can hold, before it is written - a run
    /// verb's sweep (<see cref="AskStopFile"/>); null where nothing is.
    /// </param>
    /// <returns>The entry as it was written.</returns>
    public FlowUpdateEntry AddUpdate(OrchestratorLayout orchestrator, DateTimeOffset at, Func<string, FlowUpdateEntry> make, Action? taking = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(make);

        return IntoStanding(orchestrator, () => Change(
            orchestrator,
            LogOf<FlowUpdatesFile, FlowUpdatesChange>(orchestrator.UpdatesFile),
            UpdatesKind,
            file =>
            {
                var entry = make(file.NextId());

                return entry.Problem() is { } problem
                    ? throw new HarnessException(HarnessExit.Refused, $"{UpdatesKind} cannot hold the update: {problem}")
                    : new FlowUpdatesChange(at, [entry]);
            },
            taking).Updates[^1]);
    }

    /// <summary>Every note sent in the run, or null where none was.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowNotesFile? ReadNotes(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<FlowNotesFile, FlowNotesChange>(orchestrator.NotesFile), NotesKind);
    }

    /// <summary>What became of each note sent in the run (<see cref="FlowNoteFate.Of"/>), from its notes and each step's own log of its tellings, each
    /// read once no other program holds its file (<see cref="ReadToChange{T}"/>), so a note given is never said to be of unknown fate for a scanner at a log.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="flow">The run's state.</param>
    public IReadOnlyList<FlowNoteFate> NotesOf(OrchestratorLayout orchestrator, FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        if (ReadToChange(() => ReadNotes(orchestrator)) is not { } notes)
        {
            return [];
        }

        var items = FlowItems.Of(flow);

        return FlowNoteFate.Of(notes, flow, items, step =>
        {
            try
            {
                return ReadToChange(() => ReadStepTold(orchestrator, step, items.Ids)).Told;
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                return null;
            }
        });
    }

    /// <summary>
    /// Takes one note into the record of a run that stands, as one line of its log: its number given, and one sent before
    /// found, inside the run's own section, so two processes that send at once never take one number nor keep one note twice.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="make">The note, given the id the next one takes.</param>
    /// <returns>The note as the record holds it, and whether it was sent before.</returns>
    public (FlowNote Note, bool Before) AddNote(OrchestratorLayout orchestrator, Func<string, FlowNote> make)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(make);

        FlowNote? note = null;
        string? before = null;

        var file = IntoStanding(orchestrator, () => Change(
            orchestrator,
            LogOf<FlowNotesFile, FlowNotesChange>(orchestrator.NotesFile),
            NotesKind,
            held =>
            {
                note = make(held.NextId());
                before = held.SentAlready(note);

                return before is null ? new FlowNotesChange([note]) : null;
            }));

        return before is null ? (note!, false) : (file.Notes.First(held => held.Id == before), true);
    }

    /// <summary>What another process asked of the running engine, or null where nothing waits to be taken.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">
    /// The file cannot be read as one (<see cref="HarnessExit.Refused"/>); or whether it is there cannot be told, or it could
    /// not be read - a file failure, an access refused among them - said in its own words (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to it could not see past, raised as it came.</exception>
    public FlowStopFile? ReadStopFile(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read<FlowStopFile>(orchestrator.StopFile, StopFileKind, file => file.Problem());
    }

    /// <summary>
    /// Asks <paramref name="asked"/> of the running engine, inside the run's own section: written where nothing is asked, and
    /// joined to a request asked there before by the one rule of two requests (<see cref="FlowStopFile.With"/>) - never
    /// written over it, so no request a person asked is dropped by another's - the asker saying what became of the other
    /// (<see cref="FlowStopAsked.Joined"/>). The run's state is read in the same section on every ask, whatever the file
    /// holds: what the file holds that the state holds already - the copy of the request handed on, of ones acted on, of ones
    /// closed, or of ones taken back by <c>stop-orchestrator --now</c> (<see cref="Flow.FlowState.Holds"/>), by identity - is
    /// no request asked: the one asked is written alone over it, a request of its own with its own identity, never joined
    /// with a copy, whose request the state holds. A request the file holds whole already, by identity
    /// (<see cref="FlowStopFile.Within"/>) - one a session's letting go asks again over the copy the engine's poll could not
    /// remove, the state that held it gone (<see cref="Flow.FlowRunOwner.Release"/>) - is asked there as it stands: nothing is
    /// written, so nothing can fail. Where the state does not read, nothing is asked: a request no reader could weigh against
    /// the state's records would stand for ever. Nothing is asked of a run that no longer stands (<see cref="IntoStanding{T}"/>).
    /// What the command decides at the ask itself - a run verb's sweep of what the run's steps left running - comes once both
    /// reads have passed and before anything is written, as a session's claim decides it (<c>FlowRunOwner.Claim</c>): an
    /// ask either read refuses has decided nothing, a sweep among it ending nothing. Every door of a run verb that reads what
    /// it then writes - this one, <see cref="AddToInbox"/>, <see cref="AddAmendmentToInbox"/> and <see cref="AddUpdate"/> -
    /// holds that one order.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="asked">The request, which must be one.</param>
    /// <param name="taking">What the command decides once both reads have passed and before anything is written; null where nothing is.</param>
    /// <returns>The request asked there before, which this one joined; null where none was, or the file held a copy.</returns>
    /// <exception cref="HarnessException">
    /// The run no longer stands (<see cref="HarnessExit.Refused"/>, <see cref="OrchestratorGoneException"/> its cause);
    /// What is asked there, or the run's state, does not read as one (<see cref="HarnessExit.Refused"/>), or could not be
    /// read - the state's failure in its own words, its cause kept as <see cref="Flow.FlowStateFailedException"/>, so the
    /// answer says it once, as the state's; or the request could not be written (<see cref="HarnessExit.FileFailed"/>),
    /// the file failure kept as its cause: nothing is written over what is there, and nothing is asked.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to it could not see past, raised as it came.</exception>
    public FlowStopFile? AskStopFile(OrchestratorLayout orchestrator, FlowStopFile asked, Action? taking = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(asked);

        return IntoStanding(orchestrator, () =>
        {
            var before = ReadStopFile(orchestrator);
            Flow.FlowState? held;

            try
            {
                held = ReadFlowState(orchestrator);
            }
            catch (Exception unread) when (KnownCauses.Unplaced(unread))
            {
                throw Flow.FlowStateFailedException.Raised(unread);
            }

            var copy = before is not null && held?.Holds(before) == true;

            // Both reads that refuse the ask have passed: what the command decides at the ask comes now, before the write.
            taking?.Invoke();

            if (copy || !asked.Within(before))
            {
                WriteStopFile(orchestrator, before is null || copy ? asked : before.With(asked));
            }

            return copy ? null : before;
        });
    }

    /// <summary>
    /// Writes <paramref name="file"/> as what <c>stop.json</c> asks, inside the run's own section its caller holds: the one
    /// write of it, and the one wording of a write that failed - nothing written over what is there.
    /// </summary>
    /// <exception cref="HarnessException">The request could not be written (<see cref="HarnessExit.FileFailed"/>), the file failure kept as its cause.</exception>
    private void WriteStopFile(OrchestratorLayout orchestrator, FlowStopFile file)
    {
        try
        {
            Write(orchestrator.StopFile, StopFileKind, file, file.Problem());
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{orchestrator.StopFile}', {StopFileKind}, could not be written: {why.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Writes <paramref name="state"/>, what a take-back records of the requests it takes, inside the run's own section its
    /// caller holds: the one such write, and the one wording of one that failed - the state's failure, raised by its one maker
    /// (<see cref="Flow.FlowStateFailedException.Raised"/>) - nothing written over what is there.
    /// </summary>
    /// <exception cref="HarnessException">The state could not be written (<see cref="HarnessExit.FileFailed"/>), its cause kept as <see cref="Flow.FlowStateFailedException"/>.</exception>
    private void Recorded(OrchestratorLayout orchestrator, Flow.FlowState state)
    {
        try
        {
            WriteFlowState(orchestrator, state);
        }
        catch (Exception unwritten) when (KnownCauses.FileFailure(unwritten))
        {
            throw Flow.FlowStateFailedException.Raised(
                KnownCauses.UnplacedInOtherWords(unwritten, why => $"'{orchestrator.FlowFile}', {FlowKind}, could not be written: {why.TrimEnd('.')}"));
        }
    }

    /// <summary>
    /// Takes back, inside the run's own section, the request a command asked (<paramref name="mine"/>) where
    /// <c>stop.json</c> holds it as asked and joined by no other's, and the run's state holds it nowhere
    /// (<see cref="FlowStopFile.HeldBy"/>) - the engine it was asked of left before taking it; over a run that holds no state,
    /// which no session ever takes up - a claim leaves what is asked of it, and a resume refuses it - its own part of what
    /// the file holds, joined with others' or not: the file rewritten holding the others' parts, each as its asker asked it,
    /// for their askers to take back as this one does (<see cref="FlowStopFile.Without"/>), and removed by the last - or
    /// whatever it holds where that asks nothing of any engine any more: closed, to be closed over a run that ended done, taken back by
    /// <c>stop-orchestrator --now</c>, or the copy of ones acted on, as the one owner of the rule weighs it against the run's
    /// state read in the same section
    /// (<see cref="Flow.FlowState.Weigh"/>); and leaves anything else there as it is - another asker's, for its asker answers
    /// for it, or the copy of the request the state holds handed on, which the run's next claim takes as that one. What it
    /// takes out over a run that ended done is closed in the state first, in the same section
    /// (<see cref="Flow.FlowState.Closing"/>), so none taken out over a done end is said nowhere, and the state it hands back
    /// says it closed; a copy the state names of one acted on asks nothing once the file has lost it, and the run's next
    /// claim drops it (<see cref="Flow.FlowState.Seen"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="mine">The request the command asked, as it wrote it.</param>
    /// <returns>What <c>stop.json</c> held, whether it was taken back - or why the file, read, could not lose it (<see cref="FlowStopFound.Unremoved"/>) - and the state as the take-back left it; null where it held nothing.</returns>
    /// <exception cref="HarnessException">
    /// The file cannot be read as one (<see cref="HarnessExit.Refused"/>); or whether it is there cannot be told, or it could
    /// not be read - a file failure - said in its own words: nothing was taken
    /// out. Or the run's state could not be read - it does
    /// not read as one, or this process could not read it - or, over a run that ended done, written to close what is taken
    /// out (<see cref="HarnessExit.FileFailed"/>, the file failure kept), each in the state's own words and its cause kept
    /// as <see cref="Flow.FlowStateFailedException"/>, so the answer says it as the state's, never as <c>stop.json</c>'s:
    /// nothing was taken out.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to it could not see past, raised as it came.</exception>
    public FlowStopFound? TakeBackStopFile(OrchestratorLayout orchestrator, FlowStopFile mine)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(mine);

        return IntoTheRun(orchestrator, () =>
        {
            if (ReadStopFile(orchestrator) is not { } found)
            {
                return null;
            }

            Flow.FlowState? flow;

            try
            {
                flow = ReadFlowState(orchestrator);
            }
            catch (Exception unread) when (KnownCauses.Unplaced(unread))
            {
                throw Flow.FlowStateFailedException.Raised(unread);
            }

            // Over a run that holds no state no session ever takes up what is asked of it: the asker takes its own part out,
            // whoever else asked beside it, and leaves the others' as each asked it (FlowStopFile.Without), for their askers.
            var weighed = flow?.Weigh(found);
            var stateless = flow is null && mine.Within(found);
            var own = Flow.FlowRequestsHeld.AsksNothing(weighed) || weighed is Flow.FlowAskedFate.Stays && mine.HeldBy(found) || stateless;
            var left = stateless ? found.Without(mine) : null;
            var after = own && weighed == Flow.FlowAskedFate.Closed ? flow!.Closing(found) : flow;

            if (!ReferenceEquals(after, flow))
            {
                Recorded(orchestrator, after!);
            }

            try
            {
                if (own && left is not null)
                {
                    WriteStopFile(orchestrator, left);
                }
                else if (own)
                {
                    RemoveStopFile(orchestrator);
                }
            }
            catch (Exception unremoved) when (KnownCauses.Unplaced(unremoved))
            {
                return new FlowStopFound(found, TakenBack: false, after, Closed: !ReferenceEquals(after, flow), Unremoved: unremoved.Message);
            }

            return new FlowStopFound(found, own, after, Closed: !ReferenceEquals(after, flow));
        });
    }

    /// <summary>
    /// Takes back, inside the run's own section, what was asked of an engine <c>stop-orchestrator --now</c> ended, which never
    /// acted on it - for <c>--now</c> ends it where it stands, keeping no pause beside it: <c>stop.json</c> read, then the
    /// run's state, and what the file asks anew and the request the state holds handed on decided by the one owner of the
    /// rule, from the records and whether the run ended done (<see cref="Flow.FlowRequestsHeld.TakenNow"/>) - over a run that
    /// ended done, whose state hands nothing on, what the file asks anew closed; else both recorded taken back - and written
    /// to the state first, then the file removed: so nothing is taken out of the file that the state does not record, and a
    /// file that could not lose it holds a copy that asks nothing, which the next poll, claim or take-back removes. What it
    /// decided is handed back for the answer to read, never to decide again, where the state's write failed too. A file that
    /// holds only a copy the state records is removed. Where the run holds no state yet - its engine ended before it wrote
    /// one - nothing is taken back, for nothing could record it taken back: the file is left as it is, and each asker's wait
    /// on it takes its own part back, as a wait whose engine left over a run that holds no state does
    /// (<see cref="TakeBackStopFile"/>) - never told an engine took it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <returns>What the file held, the state as read and as written, and the failure that stopped it, by its file.</returns>
    /// <exception cref="HarnessException">
    /// The run reads as gone - deleted, its deletion begun, or made again by its name - at its door (<see cref="IntoTheRun{T}"/>:
    /// <see cref="HarnessExit.Refused"/>, <see cref="OrchestratorGoneException"/> its cause), or the door could not tell: the mark of a deletion begun beside it could not be read at all (<see cref="HarnessExit.FileFailed"/>, naming the
    /// mark, <see cref="DeletionMark"/>), or its record does not read, or could not be read at all, beside such a mark - its own
    /// failure, naming the mark (<see cref="ReadOrchestrator"/>); <c>stop.json</c> cannot be read as
    /// one (<see cref="HarnessExit.Refused"/>), or whether it is there cannot be told, or it could not be read - a file failure
    /// (<see cref="ReadStopFile"/>): nothing was taken back.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to a file could not see past, raised as it came.</exception>
    public Flow.FlowEndedNow TakeBackNow(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return IntoTheRun(orchestrator, () =>
        {
            var found = ReadStopFile(orchestrator);
            Flow.FlowState? before;

            try
            {
                before = ReadFlowState(orchestrator);
            }
            catch (Exception unread) when (KnownCauses.Unplaced(unread))
            {
                return new Flow.FlowEndedNow(found, null, null, StateFailed: unread.Message);
            }

            Flow.FlowState? after = null;

            if (before is not null)
            {
                // The one owner of the rule decides what the file asks anew, and whether the run's done end closes it - never
                // a reader of the status beside it: the answer reads the same decision from what was read
                // (Flow.FlowEndedNow.Anew, Flow.FlowEndedNow.Closes), written or not.
                var requests = before.Requests;
                var written = before.With(requests.TakenNow(requests.Anew(found)));

                if (written != before)
                {
                    try
                    {
                        Recorded(orchestrator, written);
                    }
                    catch (HarnessException unwritten) when (KnownCauses.Answerable(unwritten) && unwritten.InnerException is Flow.FlowStateFailedException)
                    {
                        return new Flow.FlowEndedNow(found, before, null, StateFailed: unwritten.Message);
                    }

                    after = written;
                }
            }
            else
            {
                // No state records what would be taken back, so nothing is: the file left as it is, for each asker's wait (Flow.FlowStopAsked.Unrecorded).
                return new Flow.FlowEndedNow(found, null, null);
            }

            if (found is not null)
            {
                try
                {
                    RemoveStopFile(orchestrator);
                }
                catch (Exception unremoved) when (KnownCauses.Unplaced(unremoved))
                {
                    return new Flow.FlowEndedNow(found, before, after, Unremoved: unremoved.Message);
                }
            }

            return new Flow.FlowEndedNow(found, before, after);
        });
    }

    /// <summary>
    /// Removes <c>stop.json</c>, whose request was read and is taken - by the engine's poll, a claim that handed it on in the
    /// run's state (<see cref="Flow.FlowRunOwner.Claim"/>), or its asker taking it back: the one removal of it, and the one
    /// wording of a removal that failed, which says the request was read and stays where it is.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The removal failed (<see cref="HarnessExit.FileFailed"/>), the file failure kept as its cause.</exception>
    public void RemoveStopFile(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        try
        {
            Remove(orchestrator.StopFile);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{orchestrator.StopFile}', {StopFileKind}, was read but could not be removed: {why.TrimEnd('.')}");
        }
    }

    /// <summary>What a person gave from another terminal that the engine has not taken yet, or null where none is there.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public FlowInboxFile? ReadInbox(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Answered(InboxOf(orchestrator), InboxKind);
    }

    /// <summary>The inbox as <see cref="ReadInbox"/> gives it, or why it cannot be read.</summary>
    private RecordRead<FlowInboxFile> InboxOf(OrchestratorLayout orchestrator)
        => ReadOrWhy<FlowInboxFile>(orchestrator.InboxFile, InboxKind, file => file.Problem());

    /// <summary>Writes the inbox whole: what a person gave that the engine has not taken yet, plus what it has.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="file">The inbox, which must be one.</param>
    public void WriteInbox(OrchestratorLayout orchestrator, FlowInboxFile file)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(file);
        Write(orchestrator.InboxFile, InboxKind, file, file.Problem());
    }

    /// <summary>
    /// Adds an answer to the run's inbox, keeping what is there, whole: read and written inside the run's own section, so
    /// two answers handed over at once are both kept. Nothing is handed to a run that no longer stands
    /// (<see cref="IntoStanding{T}"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="answer">The answer on its way to the engine, under an id of its own.</param>
    /// <param name="taking">What the command decides once the inbox has read and before it is written (<see cref="AskStopFile"/>); null where nothing is.</param>
    public void AddToInbox(OrchestratorLayout orchestrator, FlowInboxAnswer answer, Action? taking = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(answer);

        _ = IntoStanding(orchestrator, () =>
        {
            var inbox = Answered(InboxOf(orchestrator), InboxKind) ?? new FlowInboxFile(1, []);
            taking?.Invoke();
            WriteInbox(orchestrator, inbox with { Answers = [.. inbox.Answers, answer] });
            return true;
        });
    }

    /// <summary>
    /// Adds an amendment of the request to the run's inbox, keeping what is there, whole: read and written inside the
    /// run's own section, so an amendment and an answer handed over at once are both kept. Nothing is handed to a run that no
    /// longer stands (<see cref="IntoStanding{T}"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="amendment">The amendment on its way to the engine, under an id of its own.</param>
    /// <param name="taking">What the command decides once the inbox has read and before it is written (<see cref="AskStopFile"/>); null where nothing is.</param>
    public void AddAmendmentToInbox(OrchestratorLayout orchestrator, FlowInboxAmendment amendment, Action? taking = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(amendment);

        _ = IntoStanding(orchestrator, () =>
        {
            var inbox = Answered(InboxOf(orchestrator), InboxKind) ?? new FlowInboxFile(1, []);
            taking?.Invoke();
            WriteInbox(orchestrator, inbox with { Amendments = [.. inbox.Amendments ?? [], amendment] });
            return true;
        });
    }

    /// <summary>
    /// Removes one thing a person handed over - an answer, or an amendment of the request - from the run's inbox by
    /// its id, once the engine has written it where it belongs - read and written inside the run's own section, so
    /// what was added meanwhile is kept - and the file itself where the inbox empties.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="id">The entry's id, as its entry names it.</param>
    /// <returns>Whether the inbox held the entry.</returns>
    public bool RemoveFromInbox(OrchestratorLayout orchestrator, string id)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return IntoTheRun(orchestrator, () =>
        {
            if (Answered(InboxOf(orchestrator), InboxKind) is not { } inbox
                || (inbox.Answers.All(answer => !string.Equals(answer.Id, id, StringComparison.Ordinal))
                    && (inbox.Amendments ?? []).All(amendment => !string.Equals(amendment.Id, id, StringComparison.Ordinal))))
            {
                return false;
            }

            List<FlowInboxAnswer> answers = [.. inbox.Answers.Where(answer => !string.Equals(answer.Id, id, StringComparison.Ordinal))];
            List<FlowInboxAmendment> amendments = [.. (inbox.Amendments ?? []).Where(amendment => !string.Equals(amendment.Id, id, StringComparison.Ordinal))];

            if (answers.Count == 0 && amendments.Count == 0)
            {
                Remove(orchestrator.InboxFile);
            }
            else
            {
                WriteInbox(orchestrator, inbox with { Answers = answers, Amendments = amendments });
            }

            return true;
        });
    }

    /// <summary>
    /// The run's ledger of its folds, or null where the run holds none: what its log's lines come to, of which only those
    /// appended since this store last read it are read (<see cref="EntryLog{TFile, TLine}"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The ledger cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowFoldLedgerFile? ReadFolds(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read(LogOf<Flow.FlowFoldLedgerFile, Flow.FlowFoldChange>(orchestrator.FoldsFile), FoldsKind);
    }

    /// <summary>
    /// Changes the run's ledger of its folds inside the run's own section, as one line of its log: what the ledger holds
    /// there is read, and the entries the change makes or changes are written - whole on the disk as it returns, or none of
    /// them - so two steps that fold at once each keep the other's entry.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="change">The entries made or changed, from the ledger as it stands there - an empty one where none is; null where nothing is changed, and nothing is written.</param>
    /// <returns>The ledger as it stands after.</returns>
    public Flow.FlowFoldLedgerFile UpdateFolds(OrchestratorLayout orchestrator, Func<Flow.FlowFoldLedgerFile, Flow.FlowFoldChange?> change)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(change);

        return Change(orchestrator, LogOf<Flow.FlowFoldLedgerFile, Flow.FlowFoldChange>(orchestrator.FoldsFile), FoldsKind, change);
    }

    /// <summary>
    /// What the entry <paramref name="id"/> of the run's ledger of its folds took of its agent's own change, or null where it
    /// keeps none: read by its shape, for a reader that never reads whose it is.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="id">The entry's id.</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowOwnChanges? ReadOwnChanges(OrchestratorLayout orchestrator, string id)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Read<Flow.FlowOwnChanges>(orchestrator.OwnChangesFile(id), OwnChangesKind, changes => changes.Problem());
    }

    /// <summary>
    /// What the entry <paramref name="id"/> of the run's ledger of its folds took of its agent's own change, or null where it
    /// keeps none, its owner held to a work item's own instance among the run's (<see cref="Flow.FlowOwnChanges.Problem(Flow.FlowInstanceTree)"/>):
    /// for a reader of whose it is.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="id">The entry's id.</param>
    /// <param name="ids">The run's instances, as its records hold them (<see cref="Flow.FlowItems.Ids"/>).</param>
    /// <exception cref="HarnessException">The file cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowOwnChanges? ReadOwnChanges(OrchestratorLayout orchestrator, string id, Flow.FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(ids);
        return Read<Flow.FlowOwnChanges>(orchestrator.OwnChangesFile(id), OwnChangesKind, changes => changes.Problem(ids));
    }

    /// <summary>
    /// Keeps <paramref name="changes"/> as what the entry <paramref name="id"/> of the run's ledger of its folds took of its
    /// agent's own change, written whole, held as a reader of whose it is holds it: its owner a work item's own instance
    /// among the run's (<see cref="Flow.FlowOwnChanges.Problem(Flow.FlowInstanceTree)"/>). Its caller holds the run's own
    /// section and names the entry there after (<see cref="UpdateFolds"/>), so one left by a crash between the two is no
    /// entry's, and the next entry of that id writes its own over it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="id">The entry's id.</param>
    /// <param name="changes">The change, which must read back.</param>
    /// <param name="ids">The run's instances, as the engine holds them (<see cref="Flow.FlowStepRun.Ids"/>).</param>
    public void WriteOwnChanges(OrchestratorLayout orchestrator, string id, Flow.FlowOwnChanges changes, Flow.FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(ids);
        Write(orchestrator.OwnChangesFile(id), OwnChangesKind, changes, changes.Problem(ids));
    }

    /// <summary>
    /// Opens the log the write of the fold <paramref name="id"/> writes itself down in as it goes, with nothing in it: a
    /// fold's write begins once, so a line already there is no entry's of this run's ledger.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="id">The fold's id.</param>
    internal DssHarness.Core.Agents.AppendLog OpenFoldWrites(OrchestratorLayout orchestrator, string id)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var path = orchestrator.FoldWritesFile(id);

        _fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);

        var log = DssHarness.Core.Agents.AppendLog.Open(_fileSystem, path, batched: true);

        try
        {
            log.Clear();
            return log;
        }
        catch
        {
            log.Dispose();
            throw;
        }
    }

    /// <summary>
    /// What the write of the fold <paramref name="id"/> wrote down of itself as it went, in order - what a crash tore of it
    /// set aside - or none where it wrote nothing down.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="id">The fold's id.</param>
    /// <exception cref="HarnessException">A whole line cannot be read as one (<see cref="HarnessExit.Refused"/>), or the file cannot be read.</exception>
    public IReadOnlyList<Flow.FlowFoldWrite> ReadFoldWrites(OrchestratorLayout orchestrator, string id)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return ReadLog<Flow.FlowFoldWrite>(orchestrator.FoldWritesFile(id), FoldWritesKind, write => write.Problem(), batched: true);
    }

    /// <summary>A fold family step's record, kept in its directory, or null where the directory holds none.</summary>
    /// <param name="directory">The step's directory, or its target's for a step of targets.</param>
    /// <exception cref="HarnessException">The record cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public Flow.FlowFoldRecord? ReadFoldRecord(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Read<Flow.FlowFoldRecord>(Path.Combine(directory, OrchestratorLayout.StepFoldFileName), FoldRecordKind, record => record.Problem());
    }

    /// <summary>Writes a fold family step's record whole, in its directory.</summary>
    /// <param name="directory">The step's directory, or its target's for a step of targets.</param>
    /// <param name="record">The record, which must be one.</param>
    public void WriteFoldRecord(string directory, Flow.FlowFoldRecord record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(record);
        Write(Path.Combine(directory, OrchestratorLayout.StepFoldFileName), FoldRecordKind, record, record.Problem());
    }

    /// <summary>A step's working set, kept in its directory, or null where it keeps none.</summary>
    /// <param name="directory">The step's directory.</param>
    /// <exception cref="HarnessException">The record cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public Codebase.CodebaseWorkingSet? ReadWorkingSet(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Read<Codebase.CodebaseWorkingSet>(Path.Combine(directory, OrchestratorLayout.StepWorkingSetFileName), WorkingSetKind, record => record.Problem());
    }

    /// <summary>Writes a step's working set whole, in its directory.</summary>
    /// <param name="directory">The step's directory.</param>
    /// <param name="record">The working set, which must be one.</param>
    public void WriteWorkingSet(string directory, Codebase.CodebaseWorkingSet record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(record);
        Write(Path.Combine(directory, OrchestratorLayout.StepWorkingSetFileName), WorkingSetKind, record, record.Problem());
    }

    /// <summary>Appends one line to a step's <c>graph.jsonl</c>, in its directory, whole and on the disk before it returns.</summary>
    /// <param name="directory">The step's directory.</param>
    /// <param name="line">The line, which must be one.</param>
    public void AppendGraphStepLine(string directory, Agents.Runtime.GraphStepLine line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(line);

        var path = Path.Combine(directory, OrchestratorLayout.StepGraphFileName);

        if (line.Problem() is { } problem)
        {
            throw new InvalidOperationException($"Refusing to append to '{path}' a line that would not read back: {problem}.");
        }

        _fileSystem.CreateDirectory(directory);

        lock (_syncLogs.GetOrAdd(path, _ => new object()))
        {
            using var log = DssHarness.Core.Agents.AppendLog.Open(_fileSystem, path);
            log.Append(JsonSerializer.Serialize(line, JsonStateFile.LineOptions));
        }
    }

    /// <summary>The lines of a step's <c>graph.jsonl</c>, in order - a torn last line a killed writer left set aside - or none where it keeps none.</summary>
    /// <param name="directory">The step's directory.</param>
    /// <exception cref="HarnessException">A whole line cannot be read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public IReadOnlyList<Agents.Runtime.GraphStepLine> ReadGraphStepLines(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return ReadLog<Agents.Runtime.GraphStepLine>(Path.Combine(directory, OrchestratorLayout.StepGraphFileName), GraphStepLinesKind, line => line.Problem());
    }

    /// <summary>
    /// The events of a step's stored stream (<see cref="Agents.StoredStream"/>), every attempt's in order - a torn last line
    /// a killed writer left set aside - or none where it keeps none: what its records are made from once it ends.
    /// </summary>
    /// <param name="directory">The step's directory.</param>
    /// <exception cref="HarnessException">A whole line cannot be read as an event (<see cref="HarnessExit.Refused"/>).</exception>
    public IReadOnlyList<Agents.AgentEvent> ReadStepStream(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return ReadLog<DssHarness.Core.Agents.AgentEvent>(Path.Combine(directory, DssHarness.Core.Agents.StoredStream.FileName), StepStreamKind, _ => null);
    }

    /// <summary>
    /// The events of a step's stored stream from <paramref name="from"/> on - where a reader that kept where it stopped goes
    /// on from - to its last whole line, by the one rule of whole lines (<see cref="JsonStateFile.EachOfLog"/>), a torn last
    /// line set aside, where those lines end, and the mark of the last of them, its digest taken of the bytes they were
    /// read from: what a reader that goes on with the stream reads of it, never the lines before. None where it keeps none
    /// and the reading begins at its start; one not there read from a place past its start is cut
    /// (<see cref="LogCutException"/>), as one that ends before the place. Whether the stream is still the one an earlier reading read is asked of
    /// the one owner of it (<see cref="LogId.Steady{T}"/>): the stream's id (<see cref="Agents.StoredStream.LogIdFileName"/>)
    /// asked before the lines - the id the mark answered names - and again after them, the lines read again where the two
    /// differ; a reading that goes on from <paramref name="from"/> holds the line that ends there to the one that reading
    /// marked (<see cref="LogLineMark.Check"/>) - first, so a stream removed is said gone though its id went with it - then
    /// the id asked first to the one <paramref name="last"/> names (<see cref="LogLineMark.Same"/>, exactly: none against an
    /// id is another log) - so a stream the harness made again since, whatever its
    /// lines, and one made otherwise, a line of which ends there by chance, are told from it, in constant cost.
    /// </summary>
    /// <param name="directory">The step's directory.</param>
    /// <param name="from">Where the reading begins, as an earlier reading gave it; the stream's start where none is given.</param>
    /// <param name="last">The mark of the line that ends at <paramref name="from"/>, as the earlier reading gave it; where none is given for a place past the stream's start, nothing tells the stream is the one read, and it is refused as another (<see cref="LogCutException"/>).</param>
    /// <param name="kept">
    /// Where a reader that copies the stream keeps the bytes the lines were read from, as this reading read them - in pieces,
    /// never a second open; null for a reader that keeps none, the reading then holding no more than its last line and a piece.
    /// </param>
    /// <exception cref="HarnessException">A whole line cannot be read as an event (<see cref="HarnessExit.Refused"/>); the stream could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="LogCutException">No line of the stream ends at <paramref name="from"/> - the stream not there among them - the one that does is not <paramref name="last"/>, or the stream is another log than the one <paramref name="last"/> was read in.</exception>
    public StepStreamRead ReadStepStreamFrom(string directory, LogPlace from, LogLineMark? last = null, LogBytesKept? kept = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var path = Path.Combine(directory, DssHarness.Core.Agents.StoredStream.FileName);

        return ReadOf(
                path,
                StepStreamKind,
                () => LogId.Steady(
                    () => DssHarness.Core.Agents.StoredStream.LogOf(_fileSystem, directory),
                    log =>
                    {
                        if (from.Bytes > 0)
                        {
                            var kept = last ?? throw LogCutException.Other(path, _fileSystem.StandingOf(path)?.Length ?? 0, from.Bytes);

                            // The stream itself first: one gone is gone (LogCutException.Missing), whether or not its id went with it.
                            kept.Check(_fileSystem, path, from);
                            kept.Same(path, from, log, () => _fileSystem.StandingOf(path)?.Length ?? 0);
                        }

                        // The bytes the lines are read from, as this reading reads them: the last line's alone held for its
                        // mark's digest, and every one kept only for a reader that copies the stream - in pieces, never a
                        // second open. A reading made again begins its keeping anew.
                        kept?.Clear();
                        var lastLine = new LogLastLine(from.Bytes);
                        var events = new List<DssHarness.Core.Agents.AgentEvent>();
                        var whole = from;
                        var begins = from.Bytes;

                        foreach (var read in JsonStateFile.EachOfLog<DssHarness.Core.Agents.AgentEvent>(_fileSystem, path, (line, why) => Unreadable(path, StepStreamKind, $"line {line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {why}"), from, given: piece => { lastLine.Give(piece); kept?.Give(piece); }))
                        {
                            if (read.Torn is not null)
                            {
                                break;
                            }

                            events.Add(read.Record!);
                            begins = whole.Bytes;
                            lastLine.Begins(begins);
                            whole = read.Whole;
                        }

                        kept?.Keep(whole.Bytes - from.Bytes);
                        var mark = whole == from ? last : lastLine.Mark(begins, whole.Bytes, log);
                        return new StepStreamRead(events, whole, mark) { HeldAtMost = lastLine.HeldAtMost };
                    }).Read)
            ?? new StepStreamRead([], from, last);
    }

    /// <summary>
    /// The records of a log a step's writer appends to, each whole line read as <paramref name="problem"/> says, or refused
    /// by its number; none where there is no log, or it was removed between the look and the read - a manifest's journal a
    /// whole writing cleared meanwhile - as a record that is not there is none; a log this process could not read fails the
    /// read, saying why - but one whose path leads past a place the walk could not see past is raised, naming the place, as
    /// every read of the store raises it.
    /// </summary>
    /// <exception cref="UntoldPathException">Where the log's path leads cannot be told past a place, which is named.</exception>
    private IReadOnlyList<T> ReadLog<T>(string path, string what, Func<T, string?> problem, bool batched = false)
        => ReadLogAs(path, what, problem, batched, madeAgain: false) ?? [];

    /// <summary>
    /// The records of a log as <see cref="ReadLog{T}"/> reads them - or, of a log the graph makes again where a whole line of
    /// it does not read (<paramref name="madeAgain"/>), that line told (<see cref="MadeAgain"/>) and none answered: the one
    /// reading of a log, refused or told alike by the line that does not read.
    /// </summary>
    /// <exception cref="HarnessException">A whole line does not read, and the log is none made again (<see cref="HarnessExit.Refused"/>); it could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">Where the log's path leads cannot be told past a place, which is named.</exception>
    private IReadOnlyList<T>? ReadLogAs<T>(string path, string what, Func<T, string?> problem, bool batched, bool madeAgain)
    {
        string? unread = null;

        try
        {
            return ReadOf(
                path,
                what,
                () => JsonStateFile.ReadLog<T>(
                    _fileSystem,
                    path,
                    (read, _) => problem(read),
                    (line, why) => Unreadable(path, what, unread = $"line {line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {why}"),
                    batched).Records) ?? [];
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && madeAgain && ex.Unreadable && unread is not null)
        {
            MadeAgain(path, what, unread);
            return null;
        }
    }

    /// <summary>
    /// What <paramref name="read"/> reads of the file at <paramref name="path"/>, <paramref name="what"/>, as the store
    /// reads every file (<see cref="Reading"/>), through the one door of a read (<see cref="Door{TRead}"/>): the default
    /// where no file is there; one this process could not read at all fails the read, saying why (<see cref="CouldNotRead"/>),
    /// once no other program holds it where the read is made inside a section - but one whose path leads past a place the
    /// walk could not see past is raised as it is, naming the place.
    /// </summary>
    /// <exception cref="HarnessException">It could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">Where its path leads cannot be told past a place, which is named.</exception>
    private T? ReadOf<T>(string path, string what, Func<T?> read)
    {
        var tried = Door(path, () => ValueRead<T>.Of(read), tried => FileHolds.HeldWhy(tried.Failure));
        return tried.Failure is not { } failure ? tried.Value : throw CouldNotRead(path, what, failure.Message.TrimEnd('.'), FileHolds.HeldWhy(failure) is not null);
    }

    /// <summary>What one read of a file came to: its value, or what failed it (<see cref="ReadingOrFailure"/>).</summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="Value">The value; the default where the file is not there, or the read failed.</param>
    /// <param name="Failure">Why this process could not read the file at all; null where it could.</param>
    private sealed record ValueRead<T>(T? Value, Exception? Failure)
    {
        /// <summary>One read, as <paramref name="read"/> reads.</summary>
        public static ValueRead<T> Of(Func<T?> read)
        {
            var value = ReadingOrFailure(read, out var failure);
            return new(value, failure);
        }
    }

    /// <summary>
    /// The one reading of a file of the store - every record, every log, every look at a record's head or a log's end, save
    /// the records kept as entry logs, which read themselves (<see cref="EntryLog{TFile, TLine}.Read"/>: one taken away with
    /// its run as it is read is no record there): what <paramref name="read"/> reads; the default where no file is there, or it was removed between the look and the
    /// read - a run's owner released as a stop watches for it, a manifest's journal a whole writing cleared meanwhile - as a
    /// record never written is not there - save a log said to hold bytes, by a record beside it or by what its reader read of
    /// it before, which is missed and never none (<see cref="LogLines.Opened"/>); and where this process could not read it at
    /// all, why (<paramref name="failed"/>), for its caller to fail the read by (<see cref="CouldNotRead"/>) or answer with.
    /// Anything else - a record that does not read as one, a log that is not there though it is said to hold bytes, or no line
    /// of which ends where its reader asked to go on from (<see cref="LogCutException"/>, which tells the two by
    /// <see cref="LogCutException.Missing"/>: the log is not the one the reader read before, or its record names), a path that
    /// leads past a place the walk could not see past - goes on as it came, for its caller to tell.
    /// </summary>
    private static T? Reading<T>(Func<T?> read, out string? failed)
    {
        var value = ReadingOrFailure(read, out var failure);
        failed = failure?.Message.TrimEnd('.');
        return value;
    }

    /// <summary>
    /// The same reading (<see cref="Reading"/>), where this process could not read the file at all answering what failed
    /// (<paramref name="failure"/>) - for a caller that tells, by it, a file another open holds (<see cref="RecordRead{T}.Failed"/>).
    /// </summary>
    private static T? ReadingOrFailure<T>(Func<T?> read, out Exception? failure)
    {
        failure = null;

        try
        {
            return read();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return default;
        }
        catch (Exception ex) when (ex is not LogCutException && KnownCauses.FileFailure(ex))
        {
            failure = ex;
            return default;
        }
    }

    /// <summary>
    /// The failure of a read of the file at <paramref name="path"/>, <paramref name="what"/>, which this process could not read at
    /// all, <paramref name="why"/> - marked as another program's hold and nothing else where that is so
    /// (<see cref="HarnessException.Held"/>).
    /// </summary>
    private static HarnessException CouldNotRead(string path, string what, string why, bool held = false)
    {
        var cause = $"'{path}', {what}, could not be read: {ReportText.Sentence(why)}";

        return new(ExitOf(asOne: false), $"{cause} Nothing was changed.") { Cause = cause, Held = held ? new FileHeld(path, why) : null };
    }

    /// <summary>
    /// How a reader that goes on without a record of the store says why, by the refusal of its read: <c>does not read</c>
    /// where the record is there and does not read as one - its refusal's own mark (<see cref="HarnessException.Unreadable"/>),
    /// which the store sets alone (<see cref="Unreadable(string, string, string)"/>) - and <c>could not be read</c> where
    /// this process could not read it at all (<see cref="CouldNotRead"/>), or anything else refused it - a failure of the
    /// file system's own among it: the one rule such a reader tells the two apart by, so none says of a record the disk
    /// would not give that it does not read.
    /// </summary>
    /// <param name="refused">The refusal of the read.</param>
    public static string HowUnread(Exception refused)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return HowUnread(refused is HarnessException { Unreadable: true });
    }

    /// <summary>
    /// How a record not read is said - the one wording of it: <c>does not read</c> where it is there and does not read as
    /// one, <c>could not be read</c> where this process could not read it at all.
    /// </summary>
    /// <param name="asOne">Whether the record is there and does not read as one.</param>
    public static string HowUnread(bool asOne) => asOne ? "does not read" : "could not be read";

    /// <summary>
    /// The exit a read of a record not read answers - the one rule of it: <see cref="HarnessExit.Refused"/> where it is there
    /// and does not read as one, and where this process could not read it at all - a file failure of the harness's own, never
    /// a program it ran failing - <see cref="HarnessExit.FileFailed"/>, the code such a failure ends in wherever it is met
    /// (<see cref="KnownCauses.UnplacedCode"/>).
    /// </summary>
    /// <param name="asOne">Whether the record is there and does not read as one.</param>
    public static int ExitOf(bool asOne) => asOne ? HarnessExit.Refused : HarnessExit.FileFailed;

    /// <summary>A record read whole by <see cref="Reading"/>: its value, null where the file holds null - told apart from no file, which is none.</summary>
    private sealed record Found<T>(T? Value)
        where T : class;

    /// <summary>
    /// The base's manifest of the run's codebase graph, or null where it has none: its record with each whole line of its
    /// journal taken on after it (<see cref="JournalLines.Replayed"/>), as the one owner of a record and its journal
    /// reads one (<see cref="ReadJournaled{TRecord, TLine}"/>) - read beside a writing, never waiting for it, and never older
    /// than the manifest on disk when the read began. A manifest that does not read is refused.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The manifest cannot be read as one, or as one of this build's schema (<see cref="HarnessExit.Refused"/>).</exception>
    public Codebase.CodeGraphManifest? ReadGraphManifest(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return ReadJournaled<Codebase.CodeGraphManifest, Codebase.CodeGraphManifestChange>(ManifestFiles(orchestrator), () => JsonStateFile.Read<Codebase.CodeGraphManifest>(_fileSystem, orchestrator.GraphManifestFile), madeAgain: false, out _);
    }

    /// <summary>
    /// The base's manifest of the run's codebase graph as <see cref="ReadGraphManifest"/> reads it, or null where it has none
    /// - or one that does not read, with why (<paramref name="unread"/>): the one reader of a manifest on disk that does not
    /// read, which every sync, write and read of the graph that meets one goes through, and says or acts on that why - told
    /// by its refusal's own mark (<see cref="HarnessException.Unreadable"/>), never by the exit code. One that could not be
    /// read at all is no manifest that does not read, and fails the read.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="unread">Why the manifest there does not read (<see cref="HarnessException.Unreadable"/>); null where it reads, or none is there.</param>
    public Codebase.CodeGraphManifest? ReadGraphManifestOrNull(OrchestratorLayout orchestrator, out HarnessException? unread)
    {
        unread = null;

        try
        {
            return ReadGraphManifest(orchestrator);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Unreadable)
        {
            unread = ex;
            return null;
        }
    }

    /// <summary>
    /// Whether the base's manifest on disk is <paramref name="held"/>, the one this process last wrote or read: the very
    /// writings it left or read are the last on disk (<see cref="Standing"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="held">The manifest this process holds.</param>
    /// <exception cref="HarnessException">The record's head or the journal's end could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public bool GraphManifestStands(OrchestratorLayout orchestrator, Codebase.CodeGraphManifest held)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(held);

        return Standing(ManifestFiles(orchestrator)) is { } left && Holds(left, held);
    }

    /// <summary>Whether what this process left or read of the base's manifest, <paramref name="left"/>, is <paramref name="held"/>.</summary>
    private static bool Holds(JournalLeft left, Codebase.CodeGraphManifest held)
        => left.Writing == held.Digest && left.Journal == held.Journal;

    /// <summary>Where the base's manifest's record and journal are, and what each is said as.</summary>
    private static JournaledFiles ManifestFiles(OrchestratorLayout orchestrator)
        => new(orchestrator.GraphManifestFile, GraphManifestKind, orchestrator.GraphJournalFile, GraphJournalKind);

    /// <summary>A record kept with a journal after it (<see cref="IJournaledRecord{TSelf, TLine}"/>): where its record and its journal are, and what each is said as.</summary>
    /// <param name="Record">The record's file.</param>
    /// <param name="RecordKind">What the record is, as its refusals and <see cref="RecordWritten"/> name it.</param>
    /// <param name="Journal">
    /// The journal's file: the section its writings are held under across the machine's processes is the one its writer
    /// names - the manifest's journal's for the manifest and the views' index, the record's own journal's for a resolver's
    /// record (<see cref="WriteGraphResolvedJournaled{TRecord, TLine}"/>).
    /// </param>
    /// <param name="JournalKind">What the journal is, as its refusals and <see cref="RecordWritten"/> name it.</param>
    private sealed record JournaledFiles(string Record, string RecordKind, string Journal, string JournalKind);

    /// <summary>
    /// The one reading of a record kept with a journal after it (<see cref="IJournaledRecord{TSelf, TLine}"/>), or null where it
    /// has none: its record with each whole line of its own journal taken on after it (<see cref="JournalLines.Replayed"/>)
    /// - a torn last line a killed writer left set aside. Read beside a writing, never waiting for it, and never older than
    /// the record on disk when the read began: the journal is read first, then its record. A whole writing writes the record
    /// before it clears the journal (<see cref="WriteJournaledHeld{TRecord, TLine}"/>), so the record read after the journal is either
    /// the one its lines follow - the record as it stood once they were read - or one written whole since, which holds every
    /// change they held, and whose journal's lines they are not and are never read as: the record as that writing left it.
    /// No lock is taken, and nothing is read again. What it read is handed back (<paramref name="readOf"/>) and held with the
    /// names its writings put in what was read (<see cref="_journalsLeft"/>): the record's journal, and the mark of the last
    /// whole line read, of that journal or of one a whole writing that stopped left before it, each made anew by the writing
    /// that wrote it - so what is held is never taken for a record newer than it, whichever writing came between its reads,
    /// and a journal that holds another record's lines alone stands for what was read, as one emptied since does where no
    /// line read was of the record's own journal. It is held only over what this process held of the record when the read
    /// began, compared and set at once: a writing this process left while the read ran - which holds what it wrote, newer than
    /// what was read - is never stepped back over, and what was read is then handed back alone.
    /// One that does not read - its record, a line of its journal, or the record after them - is refused, or, where it is
    /// one the graph makes again (<paramref name="madeAgain"/>), told so and answered none (<see cref="MadeAgain"/>). One whose
    /// record is not there is none before its journal is opened, so a journal no record names is never read.
    /// </summary>
    /// <param name="files">Where its record and journal are.</param>
    /// <param name="read">Reads its record, as it is written whole.</param>
    /// <param name="madeAgain">Whether one that does not read is told and taken for none, rather than refused.</param>
    /// <param name="readOf">What it read, with the names its writings put in it; null where it answers none.</param>
    /// <exception cref="HarnessException">It does not read, and is no record made again (<see cref="HarnessExit.Refused"/>); it could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private TRecord? ReadJournaled<TRecord, TLine>(JournaledFiles files, Func<TRecord?> read, bool madeAgain, out JournalLeft? readOf)
        where TRecord : class, IJournaledRecord<TRecord, TLine>
        where TLine : class, IJournalLine
    {
        readOf = null;

        // What this process held of the record as the read began: what it read is held only over that.
        _ = _journalsLeft.TryGetValue(files.Journal, out var heldBefore);

        // A record that is not there is none, its journal never opened: a journal no record names - one a taking out could not
        // remove, held by another program or one this user may not read - is read as none, never refused for.
        if (Kind(files.Record, files.RecordKind) == PathKind.None)
        {
            return null;
        }

        if (ReadLogAs<TLine>(files.Journal, files.JournalKind, _ => null, batched: false, madeAgain) is not { } lines)
        {
            return null;
        }

        if (Read(files.Record, files.RecordKind, record => record.Problem(), read, madeAgain) is not { } held)
        {
            return null;
        }

        var replayed = JournalLines.Replayed(held, lines, out var problem);

        if (problem is not null)
        {
            if (!madeAgain)
            {
                throw Unreadable(files.Record, files.RecordKind, problem);
            }

            MadeAgain(files.Record, files.RecordKind, problem);
            return null;
        }

        // The last whole line read, whatever journal it is of: a line of another - which a whole writing that stopped before
        // it cleared the journal left - is none of the record, yet the journal still ending with it holds what was read, for a
        // line is appended only under the record on disk, so none of an earlier journal ever follows a newer record. Where it
        // is of another, the record may as well have been written whole after it was read, its journal cleared: a journal that
        // holds no whole line stands for what was read too.
        var last = lines.LastOrDefault();
        readOf = new(replayed.Writing, replayed.Journal, last?.Mark, OrNone: last is not null && !string.Equals(last.Journal, replayed.Journal, StringComparison.Ordinal), Journaled: lines.Sum(line => line.Units));

        // Compared and set at once: a writing this process left since the read began holds what it wrote, newer than what was
        // read, and is kept.
        _ = heldBefore is null ? _journalsLeft.TryAdd(files.Journal, readOf) : _journalsLeft.TryUpdate(files.Journal, readOf, heldBefore);
        return replayed;
    }

    /// <summary>
    /// What this process last left or read of a record kept with a journal after it (<see cref="_journalsLeft"/>), where those
    /// very writings are the last on disk; null otherwise: the record names, at its head, the journal it named, made anew by
    /// that record's whole writing, and its journal ends with the mark of the last whole line it left or read, made anew by
    /// that line's, or holds no whole line where it held none of the record's own journal - a torn line a killed writer left
    /// after them set aside, as the read sets it aside. The journal's end is read first, then the record's head, the order
    /// <see cref="ReadJournaled{TRecord, TLine}"/> reads them in: a head that still names the journal held - made anew by one
    /// whole writing, before it was held - says no whole writing came since, so the end read before it was the journal of
    /// that very record, and the two held together when the end was read. Told by names no two writings share, never by the
    /// files' times or lengths, which two whole writings of one length within one tick of the file system's clock leave alike.
    /// </summary>
    /// <exception cref="HarnessException">The record's head or the journal's end could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private JournalLeft? Standing(JournaledFiles files)
        => _journalsLeft.TryGetValue(files.Journal, out var left)
            && left.Journal is { } journal
            && (JournalEndsAt(files, left.Line) || (left.OrNone && JournalEndsAt(files, null)))
            && string.Equals(RecordsJournal(files), journal, StringComparison.Ordinal)
            ? left
            : null;

    /// <summary>
    /// The journal the record on disk names at its head (<see cref="IJournaledRecord{TSelf, TLine}.Journal"/>), its head read
    /// alone; null where there is no record, or one that names none first.
    /// </summary>
    /// <exception cref="HarnessException">It could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private string? RecordsJournal(JournaledFiles files)
        => ReadOf(files.Record, files.RecordKind, () => JsonStateFile.FirstString(_fileSystem, files.Record, JournalLines.JournalMember));

    /// <summary>
    /// Whether the journal on disk ends its whole lines with the line of <paramref name="mark"/> (<see cref="JournalLines.EndOf"/>)
    /// - or, for none, holds no whole line: no journal there, one empty, or one of a torn line alone. Judged by its last whole
    /// line, as <see cref="ReadJournaled{TRecord, TLine}"/> reads it and the journal's next writer takes it back
    /// (<see cref="FileLines.WholeLinesEndWith"/>, by the one rule of which lines of a log are whole,
    /// <see cref="LogLines.EndOfWhole"/>): a torn line a killed writer left after it is none of the record read, so a
    /// journal ending in one stands for that record as it did before the line was torn - its torn line and the mark's bytes
    /// read back from its end, never the journal whole.
    /// </summary>
    /// <exception cref="HarnessException">It could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private bool JournalEndsAt(JournaledFiles files, string? mark)
        => ReadOf<bool?>(files.Journal, files.JournalKind, () => FileLines.WholeLinesEndWith(_fileSystem, files.Journal, mark is null ? [] : JournalLines.EndOf(mark)))
            ?? (mark is null);

    /// <summary>
    /// Writes the base's manifest of the run's codebase graph a sync made, <paramref name="made"/>, after every extract it
    /// names and after the manifest on disk as the journal's section across the machine's processes finds it, and answers
    /// the manifest written. Where the sync followed the run's own manifest (<paramref name="followed"/>) by the paths it
    /// changed (<paramref name="changed"/>), the manifest on disk is that one where this process left or read it so and those
    /// very writings are the last on disk (<see cref="GraphManifestStands"/>) - the record's head and the journal's end read,
    /// never the manifest - else as a read finds it;
    /// where another process's sync wrote it since, <paramref name="made"/> is made again over that one by those paths
    /// (<see cref="Codebase.CodeGraphManifest.Over"/>, a path both changed otherwise this sync's only where the file stands
    /// now as its entry says, <paramref name="standingOf"/>, by the rule a check holds a file to, <paramref name="since"/>),
    /// so two syncs follow each other and no line ever follows a manifest that is not the
    /// one before it. Then it is kept as the line of the journal it is (<see cref="Codebase.CodeGraphManifest.Following"/>),
    /// appended whole and on the disk before this returns - held first to the manifest on disk by the rule its read holds it
    /// to (<see cref="Codebase.CodeGraphManifest.Applied"/>), the manifest's follow rule: one its read would not take on is
    /// written whole instead, with why (<paramref name="unfollowed"/>), which the sync says - or written whole, its journal
    /// then cleared, as the one owner of a record and its journal decides (<see cref="WriteJournaledHeld{TRecord, TLine}"/>):
    /// a line left of an earlier record, where this stops between the two, is of another record's journal and never read as
    /// this one's. A
    /// sync that followed no manifest of the run's, or knows not what it changed, writes it whole, and so does one where
    /// the manifest on disk is none, does not read, or is read otherwise (<see cref="Codebase.CodeGraphManifest.ReadsAlike"/>):
    /// the last whole writing wins - one written over a manifest on disk that did not read never in silence: its read's
    /// own words are answered (<paramref name="unread"/>), which the sync says. The record of the lookups of the graph it names is taken out before
    /// the manifest is written, in the same section, unless they are kept
    /// (<paramref name="lookupsKept"/>): those of an earlier manifest of the very files written here - the graph came back to
    /// them - were linked from what its resolvers read then, and would stand for this one where the sync stops before it
    /// writes its own, or could write none. The link result an earlier release kept beside the manifest goes out with it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="made">The manifest the sync made, before it is kept as a line or written whole.</param>
    /// <param name="followed">The run's own manifest the sync made it from, where it did; null where it made it from none.</param>
    /// <param name="changed">Each path whose entry the sync changed of <paramref name="followed"/>; null where that is not known.</param>
    /// <param name="standingOf">How the file at a path relative to the tree stands now; null where no file is there.</param>
    /// <param name="since">
    /// When the process's last whole sync of the tree wrote its record, as the file system stamped it - before the sync
    /// looked at any file; null where none did.
    /// </param>
    /// <param name="unread">
    /// Why the manifest on disk did not read, as its read says it, where the sync followed one and this wrote it whole over
    /// it for that; null otherwise.
    /// </param>
    /// <param name="unfollowed">
    /// Why the line the sync's change made would not follow the manifest on disk, where this wrote the manifest whole for that
    /// (<see cref="Codebase.CodeGraphManifest.Applied"/>); null otherwise.
    /// </param>
    /// <param name="lookupsKept">
    /// Whether the lookups on disk of the graph the manifest names are the ones the sync keeps, where the manifest's files did
    /// not change and it was not linked again: their record is left there where the manifest is written as it was made.
    /// </param>
    /// <param name="held">
    /// Told the manifest written, and the one on disk it was written over where it was looked at, inside the same section: where the views that stood
    /// on the one before are moved onto it, so no other process reads a view that stands on a base the disk no longer holds.
    /// </param>
    /// <returns>The manifest written: <paramref name="made"/> kept, or made again over the one on disk.</returns>
    public Codebase.CodeGraphManifest WriteGraphManifest(OrchestratorLayout orchestrator, Codebase.CodeGraphManifest made, Codebase.CodeGraphManifest? followed, IReadOnlyCollection<string>? changed, Func<string, FileStanding?> standingOf, DateTime? since, out string? unread, out string? unfollowed, bool lookupsKept = false, Action<Codebase.CodeGraphManifest, Codebase.CodeGraphManifest?>? held = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(standingOf);

        string? refused = null;
        var (kept, written, notFollowing) = WhileHeld(
            orchestrator.GraphJournalFile,
            () =>
            {
                JournalLeft? left = null;
                var onDisk = followed is null || changed is null ? null : GraphManifestOnDisk(orchestrator, followed, out left, out refused);
                (Codebase.CodeGraphManifest Manifest, IReadOnlyCollection<string> Changed)? over = onDisk is null ? null
                    : onDisk.Digest == followed!.Digest && onDisk.Journal == followed.Journal ? (made, changed!)
                    : made.ReadsAlike(onDisk) ? made.Over(onDisk, followed, changed!, standingOf, since)
                    : null;
                var follows = over is { } merged ? merged.Manifest.Following(onDisk!, merged.Changed) : null;
                var graph = (over?.Manifest ?? made).Digest;

                if (!lookupsKept || graph != made.Digest)
                {
                    TakeOut(orchestrator.GraphLookupsFile(graph));
                }

                // What an earlier release kept the link in, which no build that keeps the lookups reads.
                TakeOut(orchestrator.GraphSymbolsFile);
                TakeOut(orchestrator.GraphSymbolsJournalFile);

                var (written, whole, unfollowedLine) = WriteJournaledHeld(
                    ManifestFiles(orchestrator),
                    left,
                    follows?.Line,
                    follows?.Manifest.Files.Count ?? 0,
                    (writing, line) =>
                    {
                        // A line is held to the manifest on disk too - the one whose digest the writing names - by the rule its read
                        // holds it to.
                        _ = onDisk!.Applied(line, out var wrong);
                        return wrong;
                    },
                    journal => (over?.Manifest ?? made) with { Journal = journal },
                    manifest => Write(orchestrator.GraphManifestFile, GraphManifestKind, manifest, manifest.Problem(), told: false));

                var manifest = whole ?? follows!.Value.Manifest;
                held?.Invoke(manifest, onDisk);
                return (manifest, written, unfollowedLine);
            },
            CancellationToken.None);

        _output.Publish(written);
        unread = refused;
        unfollowed = notFollowing;
        return kept;
    }

    /// <summary>
    /// What this process last left or read of each record kept with a journal after it - the base's manifest, the index of the
    /// views, a resolver's record of a tree - by its journal's path: what names the writing it holds (<see cref="IJournaledRecord{TSelf, TLine}.Writing"/>),
    /// its journal, the mark of the journal's last whole line it wrote or read, and what that journal holds - what tells a
    /// writing that follows it, and a process that holds it, the disk still holds it, with no read of the record
    /// (<see cref="Standing"/>), and the one count of the journal that decides whether a writing is a line
    /// (<see cref="WriteJournaledHeld{TRecord, TLine}"/>). Taken out before each writing, so one that fails leaves nothing
    /// it could be mistaken by; set by each writing, and by a read only over what it held as the read began
    /// (<see cref="ReadJournaled{TRecord, TLine}"/>).
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, JournalLeft> _journalsLeft = new(StringComparer.Ordinal);

    /// <summary>A record kept with a journal that this process wrote or read, and the names its writings put in it (<see cref="_journalsLeft"/>).</summary>
    /// <param name="Writing">What names the writing it holds (<see cref="IJournaledRecord{TSelf, TLine}.Writing"/>).</param>
    /// <param name="Journal">The name its journal's lines carry, which its record names first; null for a record no line follows.</param>
    /// <param name="Line">The mark of the journal's last whole line, of whichever journal (<see cref="IJournalLine.Mark"/>); null where it held none.</param>
    /// <param name="OrNone">
    /// Whether a journal that holds no whole line stands for it too: where the last line read was of another journal than its
    /// record's - left by a whole writing that stopped before it cleared them, or cleared since by the whole writing of the
    /// record read after them.
    /// </param>
    /// <param name="Journaled">What its journal on disk holds, each line's own and another record's alike (<see cref="IJournalLine.Units"/>).</param>
    private sealed record JournalLeft(string Writing, string? Journal, string? Line, bool OrNone = false, int Journaled = 0);

    /// <summary>
    /// The base's manifest on disk, for a sync that followed <paramref name="followed"/>, inside the journal's section: that
    /// very manifest where this process left or read it on disk and those writings are the last there
    /// (<see cref="GraphManifestStands"/>) - its record's head and its journal's end read, never the manifest, so a sync by
    /// paths writes in steps of what it changed alone - else as a read finds it; null where there is none, or where it does
    /// not read, with why as the read says it (<paramref name="unread"/>). With what this process holds of it, where those
    /// writings are the last on disk (<paramref name="left"/>, <see cref="Standing"/>).
    /// </summary>
    private Codebase.CodeGraphManifest? GraphManifestOnDisk(OrchestratorLayout orchestrator, Codebase.CodeGraphManifest followed, out JournalLeft? left, out string? unread)
    {
        unread = null;
        left = Standing(ManifestFiles(orchestrator));

        if (left is not null && Holds(left, followed))
        {
            return followed;
        }

        var read = GraphManifestRead(orchestrator, out unread);
        left = read is null ? null : Standing(ManifestFiles(orchestrator));
        return read;
    }

    /// <summary>
    /// The base's manifest on disk as a read finds it, inside the journal's section; null where there is none, or where it
    /// does not read, with why as the read says it (<paramref name="unread"/>).
    /// </summary>
    private Codebase.CodeGraphManifest? GraphManifestRead(OrchestratorLayout orchestrator, out string? unread)
    {
        unread = null;

        var read = ReadGraphManifestOrNull(orchestrator, out var refused);
        unread = refused?.Cause;
        return read;
    }

    /// <summary>
    /// The one writing of a record kept with a journal after it (<see cref="IJournaledRecord{TSelf, TLine}"/>), inside the
    /// journal's section, which alone decides whether it is a line or the record whole, counts what the journal holds and
    /// names a journal anew: <paramref name="line"/> - made of what moved since the record this process left or read on disk,
    /// where those very writings are the last there (<paramref name="left"/>, <see cref="Standing"/>) - appended to its
    /// journal where the journal holds no more than the record once it is in (<see cref="JournalLines.Takes"/>, by what this
    /// process counted of the journal, each line of another record's left there with it); else the record written whole
    /// under a journal named anew (<paramref name="whole"/>, <see cref="JournalLines.MadeName"/>) and its journal then
    /// cleared. A line is held first to what a read holds it to, so none is appended that would not read back: of the
    /// record's own journal and to its own rule (<see cref="IJournalLine.Problem"/>), a defect where it is not, refused; and
    /// to what the record asks of a line that follows it (<paramref name="follows"/>, the record's own follow rule, the one
    /// place it decides a writing), where it does not follow the record on disk - a link result's line of another manifest or
    /// linker than the result this process left there, a manifest's line its read would not take on - the record written
    /// whole instead, never refused, with why (<c>Unfollowed</c>), which the writer's caller says. Holds what it left
    /// (<see cref="_journalsLeft"/>), and answers what is told of it once the section is let go, so no front end's telling
    /// holds another process's writing, with the record written whole, where it was.
    /// </summary>
    /// <param name="files">Where the record and its journal are.</param>
    /// <param name="left">What this process left or read of the record on disk, where those writings are the last there; null where it holds none.</param>
    /// <param name="line">The line of the journal <paramref name="left"/> names, of what moved since that record; null where none is made.</param>
    /// <param name="size">How much the record holds once the line is in, which its journal holds no more of.</param>
    /// <param name="follows">
    /// What is wrong with the line as one that follows the record on disk, of the writing <paramref name="left"/> names, beside
    /// its own rule - the record's follow rule; null where the record asks nothing more.
    /// </param>
    /// <param name="whole">The record whole, under the journal named.</param>
    /// <param name="write">Writes the record whole, refused where it would not read back.</param>
    /// <exception cref="InvalidOperationException">The record made whole names another journal than the one it was made under.</exception>
    private (RecordWritten Written, TRecord? Whole, string? Unfollowed) WriteJournaledHeld<TRecord, TLine>(JournaledFiles files, JournalLeft? left, TLine? line, int size, Func<string, TLine, string?>? follows, Func<string, TRecord> whole, Action<TRecord> write)
        where TRecord : class, IJournaledRecord<TRecord, TLine>
        where TLine : class, IJournalLine
    {
        _journalsLeft.TryRemove(files.Journal, out _);
        string? unfollowed = null;

        if (line is not null && left is { Journal: { } journal } && JournalLines.Takes(left.Journaled, line.Units, size))
        {
            var wrong = !string.Equals(line.Journal, journal, StringComparison.Ordinal) ? $"it is of the journal '{line.Journal}', and the record's is '{journal}'" : line.Problem();

            // A line wrong of itself is a defect, refused; one that does not follow the record on disk is a writing the record
            // takes whole.
            unfollowed = wrong is null ? follows?.Invoke(left.Writing, line) : null;

            if (unfollowed is null)
            {
                Write(
                    files.Journal,
                    files.JournalKind,
                    wrong,
                    told: false,
                    () =>
                    {
                        using var log = DssHarness.Core.Agents.AppendLog.Open(_fileSystem, files.Journal);
                        log.Append(JsonSerializer.Serialize(line, JsonStateFile.LineOptions));
                    });

                _journalsLeft[files.Journal] = new(line.Writing, journal, line.Mark, Journaled: left.Journaled + line.Units);
                return (new RecordWritten(files.JournalKind, files.Journal), null, null);
            }
        }

        var named = JournalLines.MadeName();
        var record = whole(named);

        if (!string.Equals(record.Journal, named, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{files.RecordKind} made whole names the journal '{record.Journal}', and it was made under '{named}'");
        }

        write(record);

        if (_fileSystem.StandsAtNameOrUnlooked(files.Journal))
        {
            Remove(files.Journal);
        }

        _journalsLeft[files.Journal] = new(record.Writing, named, null);
        return (new RecordWritten(files.RecordKind, files.Record), record, unfollowed);
    }

    /// <summary>
    /// Takes a record kept with a journal out, inside its section, and what this process held of it - the one way one goes
    /// out: it is out once its record is gone, in one step, for a read answers none without one
    /// (<see cref="ReadJournaled{TRecord, TLine}"/>); its journal, taken out after it, is one no record names where it cannot
    /// be, read as none and taken out by the next whole writing. Raised only where the record could not be taken out, so it
    /// stands.
    /// </summary>
    private void TakeOutHeld(JournaledFiles files)
    {
        _journalsLeft.TryRemove(files.Journal, out _);

        if (_fileSystem.StandsAtNameOrUnlooked(files.Record))
        {
            Remove(files.Record);
        }

        try
        {
            if (_fileSystem.StandsAtNameOrUnlooked(files.Journal))
            {
                Remove(files.Journal);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The record is out: nothing reads a journal no record names, so there is nothing to say of it.
        }
    }

    /// <summary>Takes out the file at <paramref name="path"/>, where one is there.</summary>
    private void TakeOut(string path)
    {
        if (_fileSystem.StandsAtNameOrUnlooked(path))
        {
            Remove(path);
        }
    }

    /// <summary>
    /// Takes the record of the lookups of the graph of <paramref name="graph"/> out where the manifest on disk is that graph's,
    /// inside its journal's section, as one is written (<see cref="WriteGraphLookups"/>): where the
    /// manifest is linked again though no file of it changed - before its resolvers write what they keep, so a process that
    /// stops before the lookups are written again leaves none that were linked from what they kept before - and where they do not
    /// read. Where another process's sync wrote a newer manifest since, those of an older one are no reader's, and the sweep's.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="graph">The digest of the manifest.</param>
    /// <param name="naming">Files of lookups that did not read: a record that reads and names none of them stands. Null where the record goes whatever it names.</param>
    /// <returns>Whether a record of that graph is left standing, for it names none of <paramref name="naming"/>.</returns>
    public bool TakeGraphLookupsOut(OrchestratorLayout orchestrator, string graph, IReadOnlySet<string>? naming = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(graph);

        return WhileHeld(
            orchestrator.GraphJournalFile,
            () =>
            {
                if (GraphOnDiskHeld(orchestrator) != graph)
                {
                    return false;
                }

                var path = orchestrator.GraphLookupsFile(graph);

                if (naming is not null
                    && ReadOrUnread(path, GraphLookupsKind, (Codebase.GraphLookupsRecord record) => record.Problem(), () => JsonStateFile.Read<Codebase.GraphLookupsRecord>(_fileSystem, path), out _) is { } record
                    && !record.Files.Any(file => naming.Contains(file.Name)))
                {
                    return true;
                }

                TakeOut(path);
                return false;
            },
            CancellationToken.None);
    }

    /// <summary>The digest of the base's manifest on disk, inside its journal's section: the one this process left or read where its writings are the last there (<see cref="Standing"/>), nothing read of it, else as a read finds it; null where there is none, or it does not read.</summary>
    private string? GraphOnDiskHeld(OrchestratorLayout orchestrator) => Standing(ManifestFiles(orchestrator))?.Writing ?? GraphManifestRead(orchestrator, out _)?.Digest;

    /// <summary>
    /// Whether <paramref name="lookups"/>, the record of lookups this process wrote or read, is the one on disk: no other process linked the
    /// very files again since. Told by the names of the files it holds, which every writing makes anew, never by those files.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="lookups">The record held in memory.</param>
    /// <exception cref="HarnessException">The record could not be read at all (<see cref="HarnessExit.FileFailed"/>).</exception>
    internal bool GraphLookupsStand(OrchestratorLayout orchestrator, Codebase.GraphLookupsRecord lookups)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(lookups);

        var path = orchestrator.GraphLookupsFile(lookups.Made.Graph);
        var found = ReadOrUnread(path, GraphLookupsKind, (Codebase.GraphLookupsRecord record) => record.Problem(), () => JsonStateFile.Read<Codebase.GraphLookupsRecord>(_fileSystem, path), out _);
        return found is not null && found.Files.SequenceEqual(lookups.Files);
    }

    /// <summary>
    /// Writes <paramref name="lookups"/>, the record that names the files a graph's lookups are held in, after the manifest it was
    /// linked against and after those files - inside the manifest's journal's section across the machine's processes, and only
    /// where the manifest on disk is that one: the one this process left on disk, or read, where its record and journal stand as
    /// they stood then - nothing read - else as a read finds it. Where another process's sync wrote the manifest since, nothing is
    /// written: that sync writes its own after its manifest. Told once the section is let go, so no front
    /// end's telling holds another process's writing.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="lookups">The record.</param>
    /// <returns>Whether it was written: not where the manifest on disk is another, is none, or does not read.</returns>
    internal bool WriteGraphLookups(OrchestratorLayout orchestrator, Codebase.GraphLookupsRecord lookups)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(lookups);

        var path = orchestrator.GraphLookupsFile(lookups.Made.Graph);
        var written = WhileHeld(
            orchestrator.GraphJournalFile,
            () =>
            {
                if (GraphOnDiskHeld(orchestrator) != lookups.Made.Graph)
                {
                    return false;
                }

                Write(path, GraphLookupsKind, lookups, lookups.Problem(), compact: true, told: false);
                return true;
            },
            CancellationToken.None);

        if (written)
        {
            _output.Publish(new RecordWritten(GraphLookupsKind, path));
        }

        return written;
    }

    /// <summary>
    /// One file's extract, kept at <paramref name="path"/>, or null where none is there - or where one there does not read as
    /// one, with why (<paramref name="unread"/>), which the store tells no one: its caller says what becomes of it - a sync
    /// makes it again from its file, a read of the graph takes it out (<see cref="DeleteGraphExtract"/>) - which the store
    /// cannot say. One that could not be read at all - its bytes, or how it stands - fails the read, as every record of the
    /// store does (<see cref="Reading"/>). With how its file stood as it was read (<paramref name="read"/>) - none where none
    /// was there: what a take-out of one that does not read is given, so it takes out that very file alone.
    /// </summary>
    /// <remarks>
    /// What an extract holds is looked over once for the bytes it is kept as: one of the very bytes this process wrote, or read and found sound, is
    /// as sound as it was then (<see cref="_soundExtracts"/>). One of any other byte, whoever wrote it, is looked over whole.
    /// </remarks>
    /// <param name="path">The extract's file (<see cref="OrchestratorLayout.GraphExtractFile"/>).</param>
    /// <param name="unread">Why one there does not read as one; null where none is there, or it reads.</param>
    /// <param name="read">How the file stood as it was read; none where none was there.</param>
    /// <exception cref="HarnessException">It could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public Codebase.CodeGraphStoredExtract? ReadGraphExtract(string path, out string? unread, out FileStanding? read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        read = ReadOf(path, GraphExtractKind, () => _fileSystem.StandingOf(path));

        var content = string.Empty;
        var found = ReadOrUnread(path, GraphExtractKind, (Codebase.CodeGraphStoredExtract extract) => extract.Problem(), ReadOne, out unread);

        if (found is not null)
        {
            _soundExtracts.TryAdd(content, default);
        }

        return found;

        Codebase.CodeGraphStoredExtract? ReadOne()
        {
            using var hash = FileContentHash.Running();
            var extract = JsonStateFile.ReadDeflated<Codebase.CodeGraphStoredExtract>(_fileSystem, path, hash: hash);
            content = hash.Content();

            if (extract?.Extract is { } held && _soundExtracts.ContainsKey(content))
            {
                held.KnownSound(extract.Language, extract.Lines);
            }

            return extract;
        }
    }

    /// <summary>
    /// The content hash of each file of an extract this process wrote, or read and found sound: a hash, never the extract nor where it is kept, so one copied
    /// into another run's graph is known there too, and one a byte of which is otherwise is none of them.
    /// </summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _soundExtracts = new(StringComparer.Ordinal);

    /// <summary>
    /// Takes the extract <paramref name="name"/> out of the run's graph where its file stands as it did when it was read
    /// (<paramref name="read"/>): one a read of the graph found that does not read as one, which the graph's next sync,
    /// finding none there, makes again from its file. A sync that wrote one there since wrote a new file renamed over it
    /// (<see cref="WriteGraphExtract"/>), which stands otherwise and is kept: what this takes out is the very file that did
    /// not read, never another's - told by <see cref="FileStanding.StandsAs"/> as it is looked at, and again once it is
    /// moved aside in one step, where no sync writes, so one renamed over it between the look and the move is put back,
    /// never removed. One gone between - the file alone or its folder with it, the run's removal among it - is out of the
    /// graph, taken out as surely. A clean-up,
    /// never part of what the read answers - the file read is untold to it either way - so what it could not do fails no
    /// read: where the file read may still be there - how it stood as it was read is not known, for none was there as it
    /// was looked at; how it stands could not be looked at, as the store looks at every file (<see cref="Reading"/>); its
    /// move failed; or nothing confirms it is the one read, on a file system that tells no file's times - it is marked for
    /// the graph's next sync to make again (<see cref="GraphExtractsUnread"/>), which would otherwise take the file there
    /// for one present, the mark holding <paramref name="path"/>, the file it is the extract of, which the next sync by paths
    /// asks though no path it is given names it - and why is answered, telling no one, for its caller to say with the rest -
    /// and, where even the mark could not be written, why not too, unmarked (<see cref="GraphExtractLeft.Marked"/>), the reads
    /// alone then trying again. One moved aside that
    /// cannot be removed or put back is left there, named by no record, for the graph's sweep - the path holding none,
    /// which the next sync makes again - and said, naming where it is left and why, as every file left is. Each move waits
    /// while another program holds a file it renames, each wait told (<see cref="IFileSystem.ReplaceFileAsync"/>), until
    /// <paramref name="cancellationToken"/> ends that wait: what was to move is left where it was, as a move that failed
    /// leaves it - the file read there, marked; one aside that was to be put back aside, said - and what the move waited on
    /// is said with the stop, as the stop says it (<see cref="StoppedLeavingException"/>). The mark is written under the same
    /// stop, so what a stop leaves marked stands marked: a write's first put is made whatever stop was asked, and the stop
    /// ends only its wait on another program's hold, which is then said as not marked.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="name">The extract's name (<see cref="OrchestratorLayout.GraphExtractFile"/>).</param>
    /// <param name="path">The path of the file it is the extract of, relative to the tree with forward separators.</param>
    /// <param name="read">How the file stood when it was read (<see cref="ReadGraphExtract"/>); none where none was there as it was looked at.</param>
    /// <param name="cancellationToken">
    /// Ends a wait of a move, or of the mark's write, on another program's hold: the caller's stop - for a read of a graph's view as asked, the
    /// asking call's (<see cref="DssHarness.Core.Codebase.CodebaseGraphRead.AskedBy"/>).
    /// </param>
    /// <returns>Why the file read could not be taken out, and whether it is marked; null where it is out of the graph.</returns>
    /// <exception cref="UntoldPathException">Where its path leads cannot be told past a place, which is named.</exception>
    public GraphExtractLeft? DeleteGraphExtract(OrchestratorLayout orchestrator, string name, string path, FileStanding? read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var why = read is null
            ? "how it stood as it was read is not known, for no file was there as it was looked at, so nothing confirms the file there is the one read"
            : TakeOut(orchestrator.GraphExtractFile(name), read, cancellationToken);

        return why is null ? null : Marked(orchestrator.GraphExtractUnreadFile(name), why, path, cancellationToken);
    }

    /// <summary>The take-out of <see cref="DeleteGraphExtract"/>: why the file read may still be there; null where it is out of the graph.</summary>
    private string? TakeOut(string path, FileStanding read, CancellationToken cancellationToken)
    {
        var now = Reading(() => _fileSystem.StandingOf(path), out var failed);

        if (failed is not null)
        {
            return $"how it stands could not be looked at: {failed}";
        }

        if (!read.StandsAs(now))
        {
            // Nothing there, or another's - a sync wrote one there since: the file read is gone. One that stands as the
            // file read did, its times untold, may still be it, which nothing confirms.
            return now == read ? "nothing confirms the file there is the one read, for the file system tells none of its times" : null;
        }

        // Moved aside in one step, and weighed there, where no sync writes: what is removed is the very file that did not
        // read, never one a sync renamed over it between the look and the move.
        var aside = $"{path}.{Guid.NewGuid():N}{GraphExtractAsideExtension}";

        try
        {
            _fileSystem.ReplaceFileAsync(path, aside, cancellationToken).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Gone since the look - the run's removal among it: the file read is out of the graph.
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
        catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
        {
            // The caller's stop, in a wait for another program to let go of a file: nothing moved, what it waited on said.
            return $"its move aside was stopped before it was done{WaitedOn(stopped)}";
        }

        var moved = Reading(() => _fileSystem.StandingOf(aside), out failed);

        if (failed is null && read.StandsAs(moved))
        {
            try
            {
                Remove(aside);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                WarnAfterwards("graph", $"the extract '{path}', found not to read, was moved aside to '{aside}' to be taken out, and could not be removed there: {ReportText.Sentence(ex.Message)} It is out of the graph, named by no record, for the graph's sweep to remove.");
            }

            return null;
        }

        // Another's, renamed over it since the look - or one whose standing could not be looked at: put back as it was,
        // over whatever a sync wrote there since, which holds what it holds, for an extract's name is made of all it reads.
        try
        {
            _fileSystem.ReplaceFileAsync(aside, path, cancellationToken).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            LeftAside(ReportText.Sentence(ex.Message));
            return null;
        }
        catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
        {
            LeftAside(ReportText.Sentence($"Its move back was stopped before it was done{WaitedOn(stopped)}"));
            return null;
        }

        return failed is null ? null : $"how it stands could not be looked at: {failed}";

        // What a move the stop ended left undone, and what it waited on, after the words that say it was stopped.
        static string WaitedOn(Exception stopped) => StoppedLeavingException.SaidOf(stopped) is { } said ? $": {said}" : "";

        // Left aside, named by no record, for the graph's sweep: the path holds none, which the next sync makes again.
        void LeftAside(string why)
            => WarnAfterwards("graph", $"the file at '{path}', moved aside to '{aside}' as the extract found not to read there was taken out, could not be put back: {why} It is left there, named by no record, for the graph's sweep to remove; '{path}' holds none, which the graph's next sync makes again.");
    }

    /// <summary>
    /// Marks what was found not to read - an extract not taken out (<see cref="GraphExtractsUnread"/>), a resolver's record
    /// (<see cref="GraphResolvedUnread"/>) - for the graph's next sync to make again, by its <paramref name="mark"/>: why it
    /// was left, with why it could not be marked where it was not - holding <paramref name="marked"/>, what it marks, written
    /// whole or not at all; the wait of its write on another program's hold ended by <paramref name="cancellationToken"/>,
    /// the reader's stop where it hands one, which leaves it unmarked, said as a write that failed is. The one owner of such marks, as of their
    /// listing (<see cref="Marks"/>), their reading (<see cref="GraphResolvedUnread"/>) and their taking out
    /// (<see cref="TakeMarkOut"/>).
    /// </summary>
    private GraphExtractLeft Marked(string mark, string why, string marked, CancellationToken cancellationToken)
    {
        try
        {
            _fileSystem.CreateDirectory(Path.GetDirectoryName(mark)!);
            _fileSystem.WriteAtomic(mark, stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(marked)), cancellationToken);
            return new GraphExtractLeft(why, Marked: true);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex))
        {
            return new GraphExtractLeft($"{why}; nor could it be marked for the graph's next sync to make again: {ex.Message.TrimEnd('.')}", Marked: false);
        }
    }

    /// <summary>
    /// The extracts of the run's graph a read found not to read and could not take out (<see cref="DeleteGraphExtract"/>),
    /// by name, each with the path of the file it is the extract of, as its mark holds it: what a sync takes for none there,
    /// never for present, and makes again - the next sync by paths asking each such path - listed once and each mark read
    /// once, as many as were left, never by reading an extract. Empty where none is marked.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">The marks could not be listed, or one could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public IReadOnlyDictionary<string, string> GraphExtractsUnread(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return MarksHolding(orchestrator.GraphExtractsUnreadDirectory, GraphExtractsUnreadKind);
    }

    /// <summary>
    /// Each mark under <paramref name="directory"/> (<see cref="Marks"/>), by its name, with what it holds (<see cref="Marked"/>):
    /// listed once and each read once; one taken out since it was listed - what it marked made again by another process's
    /// sync - marks nothing now. Empty where none is there.
    /// </summary>
    /// <exception cref="HarnessException">The marks could not be listed, or one could not be read (<see cref="HarnessExit.FileFailed"/>), called <paramref name="kind"/>.</exception>
    private IReadOnlyDictionary<string, string> MarksHolding(string directory, string kind)
    {
        var marked = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in Work.Each(Marks(directory, kind)))
        {
            var mark = Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar));

            if (ReadOf(mark, kind, () => _fileSystem.ReadAllText(mark)) is { } of)
            {
                marked[name] = of;
            }
        }

        return marked;
    }

    /// <summary>
    /// The names of the marks under <paramref name="directory"/> (<see cref="Marked"/>), each its path below it with forward
    /// separators, listed once; empty where none is there. What a writing of a mark that stopped left beside it - the
    /// temporary of one written whole or not at all (<see cref="TemporaryBeside.Is"/>) - is no mark: it marks nothing, and goes
    /// with the next forgetting (<see cref="ForgetMarks"/>).
    /// </summary>
    /// <exception cref="HarnessException">The marks could not be listed (<see cref="HarnessExit.FileFailed"/>), called <paramref name="kind"/>.</exception>
    private IEnumerable<string> Marks(string directory, string kind) => MarkFiles(directory, kind).Where(name => !TemporaryBeside.Is(name));

    /// <summary>
    /// Takes out each file under <paramref name="directory"/>, a place of marks, that is none of the marks <paramref name="kept"/>
    /// says stay (<see cref="TakeMarkOut"/>) - a mark of what is kept no longer, and what a writing of one that stopped left -
    /// so what a place of marks holds grows with what is kept, never its history. A step a file listed.
    /// </summary>
    /// <param name="directory">The place of the marks.</param>
    /// <param name="kind">What the marks are called.</param>
    /// <param name="kept">Whether the mark of a name stays.</param>
    /// <param name="path">What the mark of a name marks, as what is told names it.</param>
    /// <exception cref="HarnessException">The marks could not be listed (<see cref="HarnessExit.FileFailed"/>).</exception>
    private void ForgetMarks(string directory, string kind, Func<string, bool> kept, Func<string, string> path)
    {
        foreach (var name in Work.Each(MarkFiles(directory, kind)))
        {
            if (TemporaryBeside.Is(name) || !kept(name))
            {
                TakeMarkOut(Path.Combine(directory, name.Replace('/', Path.DirectorySeparatorChar)), path(name));
            }
        }
    }

    /// <summary>Each file under <paramref name="directory"/>, a place of marks, by its path below it with forward separators, listed once; empty where none is there.</summary>
    /// <exception cref="HarnessException">They could not be listed (<see cref="HarnessExit.FileFailed"/>), called <paramref name="kind"/>.</exception>
    private IReadOnlySet<string> MarkFiles(string directory, string kind)
    {
        var marks = Reading(
            () => _fileSystem.IsDirectoryOrUnlooked(directory)
                ? _fileSystem.EnumerateFiles(directory, recursive: true).Select(mark => PathContainment.Forward(Path.GetRelativePath(directory, mark))).ToHashSet(StringComparer.Ordinal)
                : null,
            out var failed);

        return failed is not null ? throw CouldNotRead(directory, kind, failed) : marks ?? [];
    }

    /// <summary>
    /// Takes out the mark of the extract <paramref name="name"/> (<see cref="GraphExtractsUnread"/>), made again by a sync or
    /// named by no record: one that cannot be taken out is told, and the next sync makes it again once more.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="name">The extract's name.</param>
    public void ClearGraphExtractUnread(OrchestratorLayout orchestrator, string name)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        TakeMarkOut(orchestrator.GraphExtractUnreadFile(name), orchestrator.GraphExtractFile(name));
    }

    /// <summary>
    /// Takes out the mark of each extract of the run's graph <paramref name="kept"/> does not hold - one no record names, which
    /// the graph holds none of - and what a writing of a mark that stopped left (<see cref="ForgetMarks"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="kept">Whether a record names the extract of a name.</param>
    /// <exception cref="HarnessException">The marks could not be listed (<see cref="HarnessExit.FileFailed"/>).</exception>
    public void ForgetGraphExtractsUnread(OrchestratorLayout orchestrator, Func<string, bool> kept)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(kept);
        ForgetMarks(orchestrator.GraphExtractsUnreadDirectory, GraphExtractsUnreadKind, kept, orchestrator.GraphExtractFile);
    }

    /// <summary>
    /// Takes out <paramref name="mark"/> (<see cref="Marked"/>), the mark of what is at <paramref name="marked"/>, made again:
    /// one that cannot be taken out is told, and the next sync makes it again once more.
    /// </summary>
    private void TakeMarkOut(string mark, string marked)
    {
        try
        {
            Remove(mark);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Gone already: nothing is left to take out.
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            WarnAfterwards("graph", $"the mark of '{marked}', found not to read, could not be taken out: {ReportText.Sentence(ex.Message)} The graph's next sync makes it again once more.");
        }
    }

    /// <summary>
    /// Names this process as one with syncs or reads of the run's graph under way - the one owner of what reads or writes the
    /// graph now - for as long as the answer is held: a file of its own in <see cref="OrchestratorLayout.GraphSyncsDirectory"/>,
    /// made inside the journal's section, whose machine-wide lock it holds - so another process's sweep, which runs in that
    /// section, leaves every extract alone while it stands (<see cref="WhileNoOtherGraphSyncs"/>): a sync writes its extracts,
    /// and takes ones already there, before its record names them, and every answer - a read only's, a check's, the view a
    /// sync leaves a tool - reads the extracts its records name as it is asked. Disposing it takes the file out, in that section, then lets the lock go.
    /// An orchestrator's name is made through the one door of what is written of one that stands (<see cref="IntoStanding{T}"/>),
    /// the journal's section inside its own - held to the orchestrator the layout was read as where it says so
    /// (<see cref="OrchestratorLayout.Made"/>), else to the one that stands - so no sync or read names itself under a run
    /// deleted meanwhile, nor brings its directory back; a graph kept beside no orchestrator's record - a side-task's, a
    /// mutation check's (<see cref="OrchestratorLayout.RecordLess"/>) - has none to go through. An
    /// orchestrator's deletion is refused while a name stands (<see cref="GraphInUse"/>), so nothing a read of the graph
    /// writes as it goes on - a mark of what it found not to read - is ever written for one deleted.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">
    /// The orchestrator no longer stands (<see cref="HarnessExit.Refused"/>, <see cref="OrchestratorGoneException"/> its cause),
    /// or the name could not be made (<see cref="HarnessExit.FileFailed"/>): nothing of the graph was changed.
    /// </exception>
    public GraphSyncsUnderWay BeginGraphSyncs(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        var file = Path.Combine(orchestrator.GraphSyncsDirectory, Guid.NewGuid().ToString("N"));
        var hold = Platform.MachineWideMutex.TryHold(GraphSyncsLock(file), GraphSyncsSubject(orchestrator))
            ?? throw new InvalidOperationException("the lock of a name made new is held by none");

        try
        {
            _ = orchestrator.RecordLess ? Name() : IntoStanding(orchestrator, Name);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Said by its owner, naming where: a sync or a read that cannot name its process does not begin.
            hold.Dispose();
            var cause = $"the codebase graph of run '{orchestrator.Name}' could not name this process among its syncs under way in '{orchestrator.GraphSyncsDirectory}': {ReportText.Sentence(ex.Message)}";

            throw new HarnessException(KnownCauses.UnplacedCode(ex), $"{cause} Nothing of the graph was changed.", ex) { Cause = cause };
        }
        catch
        {
            // Anything else - an untold place among it, said by its own words - goes on as it came, the lock let go.
            hold.Dispose();
            throw;
        }

        return new GraphSyncsUnderWay(this, orchestrator, file, hold);

        int Name() => WhileHeld(orchestrator.GraphJournalFile, () =>
        {
            _fileSystem.CreateDirectory(orchestrator.GraphSyncsDirectory);
            _fileSystem.OpenToWrite(file).Dispose();
            return 0;
        }, CancellationToken.None);
    }

    /// <summary>
    /// Runs <paramref name="work"/> inside the journal's section where no process but the one <paramref name="own"/> names
    /// has a sync or a read of the run's graph under way, and answers whether it ran: one named whose lock no one holds
    /// ended without taking its name out, which is taken out here - a sync's or a read's alike. Where another's syncs or
    /// reads are under way it does not run, and is left to the next.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="own">This process's syncs and reads under way, which it holds (<see cref="BeginGraphSyncs"/>).</param>
    /// <param name="work">What runs where no other's are, inside the section.</param>
    public bool WhileNoOtherGraphSyncs(OrchestratorLayout orchestrator, GraphSyncsUnderWay own, Action work)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(work);

        return WhileHeld(orchestrator.GraphJournalFile, () =>
        {
            if (GraphInUseHeld(orchestrator, own.File))
            {
                return false;
            }

            work();
            return true;
        }, CancellationToken.None);
    }

    /// <summary>
    /// Whether a process has a sync or a read of the orchestrator's codebase graph under way (<see cref="BeginGraphSyncs"/>),
    /// one that ended without taking its name out none of them: what its deletion asks inside the orchestrator's own section,
    /// where no other names itself before it is gone, so the graph is never taken from under what reads it, nor written to
    /// once it is gone.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    public bool GraphInUse(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return WhileHeld(orchestrator.GraphJournalFile, () => GraphInUseHeld(orchestrator, own: null), CancellationToken.None);
    }

    /// <summary>Whether a process but the one <paramref name="own"/> names has one under way, inside the journal's section: a name whose lock no one holds is taken out as it is met.</summary>
    private bool GraphInUseHeld(OrchestratorLayout orchestrator, string? own)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(orchestrator.GraphSyncsDirectory))
        {
            return false;
        }

        foreach (var file in _fileSystem.EnumerateFiles(orchestrator.GraphSyncsDirectory, recursive: false).Where(file => !string.Equals(Path.GetFileName(file), Path.GetFileName(own), StringComparison.Ordinal)).ToList())
        {
            using var ended = Platform.MachineWideMutex.TryHold(GraphSyncsLock(file), GraphSyncsSubject(orchestrator));

            if (ended is null)
            {
                return true;
            }

            Remove(file);
        }

        return false;
    }

    /// <summary>The machine-wide lock the process named by <paramref name="file"/> holds while its syncs or reads are under way.</summary>
    private static string GraphSyncsLock(string file) => Platform.MachineWideMutex.NameFor("graph-syncs", [file], ignoreCase: true);

    /// <summary>What that lock is, as a refusal to open it names it.</summary>
    private static string GraphSyncsSubject(OrchestratorLayout orchestrator) => $"the syncs and reads under way of the codebase graph of '{orchestrator.Name}'";

    /// <summary>
    /// A process's syncs and reads of one run's graph under way (<see cref="BeginGraphSyncs"/>): disposing it takes its name out, inside
    /// the journal's section, then lets its lock go - one it could not take out is taken out by the next sweep, which finds
    /// its lock held by no one.
    /// </summary>
    public sealed class GraphSyncsUnderWay : IDisposable
    {
        private readonly OrchestrationStore _store;
        private readonly OrchestratorLayout _orchestrator;
        private readonly Platform.MachineWideHold _hold;
        private int _disposed;

        internal GraphSyncsUnderWay(OrchestrationStore store, OrchestratorLayout orchestrator, string file, Platform.MachineWideHold hold)
        {
            _store = store;
            _orchestrator = orchestrator;
            File = file;
            _hold = hold;
        }

        /// <summary>The file it is named by.</summary>
        internal string File { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _store.WhileHeld(_orchestrator.GraphJournalFile, () =>
                {
                    if (_store._fileSystem.StandsAtNameOrUnlooked(File))
                    {
                        _store.Remove(File);
                    }

                    return 0;
                }, CancellationToken.None);
            }
            finally
            {
                _hold.Dispose();
            }
        }
    }

    /// <summary>
    /// Writes one file's extract, on one line and deflated (<see cref="JsonStateFile.WriteDeflated"/>): to a temporary name and renamed, so a reader finds it whole or not at all.
    /// Told to no front end one by one - a first sync writes one for every file - since the manifest written after them names
    /// every one.
    /// </summary>
    /// <param name="path">The extract's file (<see cref="OrchestratorLayout.GraphExtractFile"/>).</param>
    /// <param name="extract">The extract, which must be one.</param>
    public void WriteGraphExtract(string path, Codebase.CodeGraphStoredExtract extract)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(extract);
        Write(path, GraphExtractKind, extract.Problem(), told: false, () => _soundExtracts.TryAdd(JsonStateFile.WriteDeflated(_fileSystem, path, extract, Stopping, JsonStateFile.LineOptions), default));
    }

    /// <summary>
    /// Whether the extract kept at <paramref name="path"/> is what <paramref name="extract"/> would be written as (<see cref="WriteGraphExtract"/>), told by its text alone (<see cref="JsonStateFile.HoldsDeflated"/>):
    /// what is made again of a file is what it was, whichever object holds it. False where none is there or it cannot be read: what reads it says why.
    /// </summary>
    /// <param name="path">The extract's file (<see cref="OrchestratorLayout.GraphExtractFile"/>).</param>
    /// <param name="extract">The extract.</param>
    public bool HoldsGraphExtract(string path, Codebase.CodeGraphStoredExtract extract)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(extract);

        try
        {
            return _fileSystem.IsFileOrUnlooked(path) && JsonStateFile.HoldsDeflated(_fileSystem, path, extract, JsonStateFile.LineOptions);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// A resolver's record of the run's codebase graph, kept at <paramref name="path"/>, or null where none is there - or one
    /// there does not read as one, told so (<see cref="MadeAgain"/>): the resolver asks it again. The resolver's own type, which
    /// says what is wrong with it, and what it is called where it does not read - the store names no language.
    /// </summary>
    /// <typeparam name="T">The resolver's record.</typeparam>
    /// <param name="path">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="what">What the record is, as what is told names it.</param>
    public T? ReadGraphResolved<T>(string path, string what)
        where T : class, Codebase.ICodeGraphResolvedRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        return Read(path, what, (T record) => record.Problem(), () => JsonStateFile.Read<T>(_fileSystem, path), madeAgain: true);
    }

    /// <summary>
    /// A resolver's record of the run's codebase graph, kept at <paramref name="path"/>, as <see cref="ReadGraphResolved{T}(string, string)"/>
    /// reads it - null where none is there or one there does not read - one that does not read marked for the graph's next
    /// sync to make again, under <paramref name="marks"/> by <paramref name="name"/>, holding what it marks
    /// (<paramref name="marked"/>; <see cref="Marked"/>, <see cref="GraphResolvedUnread"/>), and told so, with why it could
    /// not be marked where it was not: whichever reader meets it - a sync, a link, a read only - so the next sync makes it
    /// again though its change reaches it not.
    /// </summary>
    /// <typeparam name="T">The resolver's record.</typeparam>
    /// <param name="path">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="what">What the record is, as what is told names it.</param>
    /// <param name="marks">Where the resolver keeps the marks of its records found not to read.</param>
    /// <param name="name">
    /// The mark's name, a file directly below <paramref name="marks"/> - named as the record is, so it names one record however
    /// the file system spells what it marks, and goes whole as it is taken out.
    /// </param>
    /// <param name="marked">What the record is of, as the resolver names it: what the mark holds, and the read of the marks gives back.</param>
    /// <param name="unread">Whether one there does not read, so it was marked where it could be.</param>
    public T? ReadGraphResolved<T>(string path, string what, string marks, string name, string marked, out bool unread)
        where T : class, Codebase.ICodeGraphResolvedRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentException.ThrowIfNullOrWhiteSpace(marks);
        ArgumentException.ThrowIfNullOrWhiteSpace(marked);
        MarkName(name);

        var record = ReadOrUnread(path, what, (T read) => read.Problem(), () => JsonStateFile.Read<T>(_fileSystem, path), out var why);
        unread = why is not null;

        if (why is null)
        {
            return record;
        }

        // Written as each record of the store a sync keeps is (Write): its wait for a holder ends at the store's stop - the
        // section's, else the work's (Stopping) - which leaves it unmarked, said as a write that failed is.
        var left = Marked(Path.Combine(marks, name), why, marked, Stopping);

        if (left.Marked)
        {
            MadeAgain(path, what, why, "It is taken as none, and marked for the graph's next sync to make again.");
        }
        else
        {
            MadeAgain(path, what, left.Why, "It is taken as none: the graph's sync makes it again where it reaches it.");
        }

        return null;
    }

    /// <summary>
    /// What each of a resolver's records found not to read and marked under <paramref name="marks"/> is of, as the mark holds it
    /// (<see cref="ReadGraphResolved{T}(string, string, string, string, string, out bool)"/>), by the mark's name: what the graph's
    /// next sync makes again, listed once and each mark read once, never a record; empty where none is marked.
    /// </summary>
    /// <param name="marks">Where the resolver keeps the marks of its records found not to read.</param>
    /// <exception cref="HarnessException">The marks could not be listed, or one could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public IReadOnlyDictionary<string, string> GraphResolvedUnread(string marks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marks);

        return MarksHolding(marks, GraphResolvedUnreadKind);
    }

    /// <summary>
    /// Takes out the mark of a resolver's record (<see cref="GraphResolvedUnread"/>) named <paramref name="name"/> under
    /// <paramref name="marks"/>, the record at <paramref name="path"/> made again: one that cannot be taken out is told.
    /// </summary>
    /// <param name="marks">Where the resolver keeps the marks of its records found not to read.</param>
    /// <param name="name">The mark's name.</param>
    /// <param name="path">The record's file, as what is told names it.</param>
    public void ClearGraphResolvedUnread(string marks, string name, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marks);
        MarkName(name);
        TakeMarkOut(Path.Combine(marks, name), path);
    }

    /// <summary>
    /// Takes out each mark under <paramref name="marks"/> whose name <paramref name="kept"/> does not hold (<see cref="ForgetMarks"/>),
    /// the record it marks gone with what it was of - the resolver's one forgetting of what the tree no longer lists - and what
    /// a writing of a mark that stopped left, so the marks a sync lists grow with the tree, never its history.
    /// </summary>
    /// <param name="marks">Where the resolver keeps the marks of its records found not to read.</param>
    /// <param name="kept">The names of the marks that stay.</param>
    /// <param name="path">The record's file each mark's name marks, as what is told names it.</param>
    /// <exception cref="HarnessException">The marks could not be listed (<see cref="HarnessExit.FileFailed"/>).</exception>
    public void ForgetGraphResolvedUnread(string marks, IReadOnlySet<string> kept, Func<string, string> path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marks);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(path);

        ForgetMarks(marks, GraphResolvedUnreadKind, kept.Contains, path);
    }

    /// <summary>Refuses <paramref name="name"/> as a mark's name where it is not one file's name directly below the marks (<see cref="Marked"/>).</summary>
    private static void MarkName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (name.IndexOfAny(['/', '\\']) >= 0 || name is "." or "..")
        {
            throw new ArgumentException($"a mark is named by one name, and '{name}' is a path", nameof(name));
        }
    }

    /// <summary>Writes a resolver's record, on one line, whole or not at all; told to no front end, as an extract is not.</summary>
    /// <typeparam name="T">The resolver's record.</typeparam>
    /// <param name="path">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="what">What the record is, as a refusal names it.</param>
    /// <param name="record">The record, which must be one.</param>
    public void WriteGraphResolved<T>(string path, string what, T record)
        where T : class, Codebase.ICodeGraphResolvedRecord
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentNullException.ThrowIfNull(record);
        Write(path, what, record, record.Problem(), compact: true, told: false);
    }

    /// <summary>
    /// Writes a resolver's record as <see cref="WriteGraphResolved"/> does; where the file system refuses it - a full disk, a denied file -, takes the older one out
    /// and answers why: what is read of none is made anew, where the older would be gone on from as if nothing came since. Null where it was written.
    /// </summary>
    /// <typeparam name="T">The resolver's record.</typeparam>
    /// <param name="path">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="what">What the record is, as a refusal names it.</param>
    /// <param name="record">The record, which must be one.</param>
    /// <exception cref="IOException">It could be neither written nor taken out: what the writing met.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, refused.</exception>
    internal string? WriteGraphResolvedOrForget<T>(string path, string what, T record)
        where T : class, Codebase.ICodeGraphResolvedRecord
        => OrForgotten(() => WriteGraphResolved(path, what, record), path);

    /// <summary>Writes a resolver's record kept with a journal after it as <see cref="WriteGraphResolvedJournaled{TRecord, TLine}"/> does, and takes both out where the file system refuses it, as <see cref="WriteGraphResolvedOrForget"/> does: the writing it left, or why there is none.</summary>
    internal (JournaledWriting? Writing, string? Why) WriteGraphResolvedJournaledOrForget<TRecord, TLine>(string record, string journal, string what, int size, Func<string, TLine?>? lineOf, Func<string, TRecord> whole)
        where TRecord : class, IJournaledRecord<TRecord, TLine>
        where TLine : class, IJournalLine
    {
        JournaledWriting? writing = null;

        // The record first: a journal no record names is never read.
        var why = OrForgotten(() => writing = WriteGraphResolvedJournaled(record, journal, what, size, lineOf, whole), record, journal);

        return (writing, why);
    }

    /// <summary>Has <paramref name="write"/> done; where the file system refuses it, takes each of <paramref name="files"/> out, in order, and answers why, raising what the writing met where one of them stays.</summary>
    private string? OrForgotten(Action write, params IReadOnlyList<string> files)
    {
        try
        {
            write();
            return null;
        }
        catch (Exception unwritten) when (KnownCauses.FileFailure(unwritten))
        {
            try
            {
                foreach (var file in files.Where(_fileSystem.StandsAtNameOrUnlooked))
                {
                    Remove(file);
                }
            }
            catch (Exception kept) when (KnownCauses.FileFailure(kept))
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(unwritten).Throw();
            }

            return HarnessException.CauseOf(unwritten);
        }
    }

    /// <summary>
    /// A resolver's record kept with a journal after it (<see cref="IJournaledRecord{TSelf, TLine}"/>), at <paramref name="record"/>
    /// and <paramref name="journal"/>, as the one owner of such a record reads one (<see cref="ReadJournaled{TRecord, TLine}"/>);
    /// null where none is there - or one there does not read, told so (<see cref="MadeAgain"/>): the resolver makes it again.
    /// What the read went by is answered (<paramref name="read"/>): the writing it read, where one read, as the read hands it
    /// back - never what this process holds of the record after it, which a writing this process left meanwhile holds - or the
    /// journal the record on disk named at its head before the read began, none where no record was there or the one there
    /// names none at its head - so whether
    /// another writing came since is asked of it later, once (<see cref="GraphResolvedStill"/>).
    /// </summary>
    /// <param name="record">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="journal">Its journal's file, beside it.</param>
    /// <param name="what">What the record is, as what is told names it.</param>
    /// <param name="read">What the read went by.</param>
    internal TRecord? ReadGraphResolvedJournaled<TRecord, TLine>(string record, string journal, string what, out JournaledRead read)
        where TRecord : class, IJournaledRecord<TRecord, TLine>
        where TLine : class, IJournalLine
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(journal);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);

        // The head first: a whole writing between it and the read is either read - its writing answered - or names another
        // journal than the head did, so one that came where nothing read is never taken for what was there.
        var files = ResolvedFiles(record, journal, what);
        var head = RecordsJournal(files);
        var answer = ReadJournaled<TRecord, TLine>(files, () => JsonStateFile.Read<TRecord>(_fileSystem, record), madeAgain: true, out var readOf);
        read = readOf is not null ? new(WritingOf(readOf), null) : new(null, head);
        return answer;
    }

    /// <summary>
    /// Whether a resolver's record kept with a journal after it, at <paramref name="record"/> and <paramref name="journal"/>,
    /// is still as <paramref name="read"/> went by it: the writing it went by still the last on disk, as this process left or
    /// read it last (<see cref="GraphResolvedStanding"/>); or, where it went by none - no record there, or one that did not
    /// read - the record on disk still naming at its head the journal it named then, none where none was there. Every writer
    /// of such a record writes it whole - under a journal made anew (<see cref="JournalLines.MadeName"/>) - where it read none
    /// of it, so one that came since is told by its head alone. The one rule by which what a resolver went by of such a
    /// record - what it holds of the record it wrote, or what it read of it - is taken for the record on disk: a head and a
    /// journal's end read, whatever the record holds.
    /// </summary>
    /// <param name="record">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="journal">Its journal's file, beside it.</param>
    /// <param name="what">What the record is, as a refusal names it.</param>
    /// <param name="read">What was gone by: a writing this process left (<see cref="WriteGraphResolvedJournaled{TRecord, TLine}"/>) or read (<see cref="ReadGraphResolvedJournaled{TRecord, TLine}"/>).</param>
    /// <exception cref="HarnessException">The record's head or the journal's end could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    internal bool GraphResolvedStill(string record, string journal, string what, JournaledRead read)
    {
        ArgumentNullException.ThrowIfNull(read);

        return read.Writing is { } writing
            ? GraphResolvedStanding(record, journal, what) == writing
            : string.Equals(RecordsJournal(ResolvedFiles(record, journal, what)), read.Head, StringComparison.Ordinal);
    }

    /// <summary>
    /// Writes a resolver's record kept with a journal after it, inside the journal's section across the machine's processes:
    /// as the line <paramref name="lineOf"/> makes of the journal it is named - none where it makes none - while the journal
    /// holds no more than the record (<paramref name="size"/>, <see cref="JournalLines.Takes"/>); else whole as
    /// <paramref name="whole"/> makes it under a journal made anew (<see cref="JournalLines.MadeName"/>), its journal begun
    /// anew - as the one owner of a record and its journal decides, a line held first to what its read holds it to
    /// (<see cref="WriteJournaledHeld{TRecord, TLine}"/>). A line is asked only over the record this process left or read,
    /// those very writings the last on disk (<see cref="Standing"/>), as its writer found them (<see cref="GraphResolvedStill"/>)
    /// - a read of this process's that ran beside its writing never steps back over it (<see cref="ReadJournaled{TRecord, TLine}"/>):
    /// one asked over another's is a defect of its writer, refused with nothing written - never a whole writing over what
    /// another process wrote in its place. Told to no front end, as a resolver's record is not.
    /// </summary>
    /// <param name="record">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="journal">Its journal's file, beside it.</param>
    /// <param name="what">What the record is, as a refusal names it.</param>
    /// <param name="size">How much the record holds, which its journal holds no more of.</param>
    /// <param name="lineOf">
    /// The line of the journal named, of what moved since the record this process left or read - null where that record is
    /// written whole; none at all where the record is made anew, written whole whatever is on disk.
    /// </param>
    /// <param name="whole">The record whole, under the journal named.</param>
    /// <returns>The writing it left (<see cref="GraphResolvedStanding"/>).</returns>
    /// <exception cref="InvalidOperationException">A line is asked, and the record on disk is not the one this process left or read last; nothing was written.</exception>
    internal JournaledWriting WriteGraphResolvedJournaled<TRecord, TLine>(string record, string journal, string what, int size, Func<string, TLine?>? lineOf, Func<string, TRecord> whole)
        where TRecord : class, IJournaledRecord<TRecord, TLine>
        where TLine : class, IJournalLine
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(journal);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        ArgumentNullException.ThrowIfNull(whole);

        var files = ResolvedFiles(record, journal, what);
        return WhileHeld(
            journal,
            () =>
            {
                var left = Standing(files);

                if (lineOf is not null && left is null)
                {
                    throw new InvalidOperationException($"Refusing to write '{record}' by a line of its journal: the record on disk is not the one this process left or read last, and a line is asked only over that one; nothing was written.");
                }

                _ = WriteJournaledHeld(
                    files,
                    left,
                    left is { Journal: { } name } && lineOf is not null ? lineOf(name) : null,
                    size,
                    null,
                    whole,
                    made => Write(record, what, made, made.Problem(), compact: true, told: false));
                return WritingOf(_journalsLeft[files.Journal]);
            },
            CancellationToken.None);
    }

    /// <summary>
    /// The writing of a resolver's record kept with a journal after it, at <paramref name="record"/> and
    /// <paramref name="journal"/>, that this process left or read last, where those very writings are still the last on disk
    /// (<see cref="Standing"/>); null where they are not - another process wrote it since, or it was taken out - or this
    /// process neither left nor read one. What a resolver holds in memory of the record it wrote is taken for the record on
    /// disk only where this answers the very writing it left (<see cref="WriteGraphResolvedJournaled{TRecord, TLine}"/>).
    /// </summary>
    /// <param name="record">The record's file, under <see cref="OrchestratorLayout.GraphResolvedDirectory"/>.</param>
    /// <param name="journal">Its journal's file, beside it.</param>
    /// <param name="what">What the record is, as a refusal names it.</param>
    /// <exception cref="HarnessException">The record's head or the journal's end could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    internal JournaledWriting? GraphResolvedStanding(string record, string journal, string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(record);
        ArgumentException.ThrowIfNullOrWhiteSpace(journal);
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        return Standing(ResolvedFiles(record, journal, what)) is { } left ? WritingOf(left) : null;
    }

    /// <summary>
    /// Holds the place a resolver keeps what it binds of a tree at (<paramref name="place"/>, under
    /// <see cref="OrchestratorLayout.GraphResolvedDirectory"/>) for one bind of it, across the machine's processes - by the
    /// machine-wide lock of the place (<see cref="GraphResolvedLock"/>), as a process's syncs under way of a run's graph are held
    /// (<see cref="BeginGraphSyncs"/>): another process's bind of the place is waited for for as long as it holds it - a holder
    /// that ended holding it let go by the system - told as every wait for what is held here is (<see cref="WaitWatch.Held"/>), on the store's
    /// clock (<see cref="Clock"/>), and ended by <paramref name="cancellationToken"/>; never refused for how long another took.
    /// So two binds of one place never overlap: what one writes of the place - a tree's index, a project's record - is never
    /// written between what another wrote of it, and the last writing of a place's index on disk goes with the records
    /// written since it. What a bind's judgement read of the place before it held it is asked again once it does
    /// (<see cref="GraphResolvedStill"/>): another's bind may have come between them.
    /// </summary>
    /// <param name="place">The place the resolver keeps what it binds of the tree at.</param>
    /// <param name="cancellationToken">Ends the wait, before anything is held.</param>
    /// <returns>The hold, which lets the place go when it is disposed, from whichever thread disposes it.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended the wait; nothing is held.</exception>
    /// <exception cref="HarnessException">The lock could not be opened (<see cref="Platform.MachineWideMutex.Open(string, string)"/>); nothing is held.</exception>
    internal async Task<IDisposable> HoldGraphResolvedAsync(string place, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        var end = await Waits.ForAsync(
                token => Platform.MachineWideMutex.HoldAsync(GraphResolvedLock(place), $"the binds of '{place}'", Timeout.InfiniteTimeSpan, token),
                new WaitWatch($"another process's bind of '{place}'", Told, Bound: null, Clock) { Held = true },
                cancellationToken)
            .ConfigureAwait(false);

        // A take that held the lock as the token fired is the caller's still, to let go: the work it guards sees the token.
        return end.Value ?? throw new OperationCanceledException(cancellationToken);
    }

    /// <summary>The machine-wide lock a bind of the resolver's place <paramref name="place"/> holds (<see cref="HoldGraphResolvedAsync"/>).</summary>
    /// <param name="place">The place the resolver keeps what it binds of a tree at.</param>
    internal static string GraphResolvedLock(string place) => Platform.MachineWideMutex.NameFor("graph-resolved", [place], ignoreCase: true);

    /// <summary>
    /// One writing of a record kept with a journal after it, as this process left or read it: the journal its record names,
    /// made anew by each whole writing, and the mark of the journal's last whole line, made anew by each line - names no two
    /// writings share, so two are one only where they are the very same writing.
    /// </summary>
    /// <param name="Journal">The journal the record names.</param>
    /// <param name="Line">The mark of the journal's last whole line; null where it held none.</param>
    internal sealed record JournaledWriting(string? Journal, string? Line);

    /// <summary>
    /// What a read of a record kept with a journal after it went by (<see cref="ReadGraphResolvedJournaled{TRecord, TLine}"/>),
    /// or what a writer holds of the record it left: the writing, where one was read or left; else the journal the record on
    /// disk named at its head before the read, none where no record was there or the one there names none at its head - asked
    /// again by <see cref="GraphResolvedStill"/>.
    /// </summary>
    /// <param name="Writing">The writing read or left; null where none read.</param>
    /// <param name="Head">The journal the record on disk named at its head where no writing was read; null where none was there, or the one there names none at its head.</param>
    internal sealed record JournaledRead(JournaledWriting? Writing, string? Head);

    /// <summary>The writing <paramref name="left"/> names (<see cref="JournaledWriting"/>).</summary>
    private static JournaledWriting WritingOf(JournalLeft left) => new(left.Journal, left.Line);

    /// <summary>Where a resolver's record kept with a journal after it is, and what each is called where it is told.</summary>
    private static JournaledFiles ResolvedFiles(string record, string journal, string what) => new(record, what, journal, $"the journal of {what}");

    /// <summary>The view of the run's codebase graph of <paramref name="agent"/>'s worktree, or null where it has none.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    /// <exception cref="HarnessException">The view cannot be read as one, or as one of this build's schema (<see cref="HarnessExit.Refused"/>).</exception>
    public Codebase.CodeGraphView? ReadGraphView(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return Read<Codebase.CodeGraphView>(orchestrator.GraphViewFile(agent), GraphViewKind, view => view.Problem() ?? (view.Agent == agent ? null : $"it is the view of '{view.Agent}'"));
    }

    /// <summary>
    /// The view of the run's codebase graph of <paramref name="agent"/>'s worktree as <see cref="ReadGraphView"/> reads it, or
    /// null where it has none - or one that does not read, with why (<paramref name="unread"/>): the one reader of a view's
    /// record that does not read, which its next whole sync makes again - told by its refusal's own mark
    /// (<see cref="HarnessException.Unreadable"/>). One that could not be read at all fails the read.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="unread">Why the record there does not read (<see cref="HarnessException.Unreadable"/>); null where it reads, or none is there.</param>
    public Codebase.CodeGraphView? ReadGraphViewOrNull(OrchestratorLayout orchestrator, string agent, out HarnessException? unread)
    {
        unread = null;

        try
        {
            return ReadGraphView(orchestrator, agent);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Unreadable)
        {
            unread = ex;
            return null;
        }
    }

    /// <summary>
    /// The base's manifest and the view of <paramref name="agent"/>'s worktree as one reading, inside the journal's section, where no process
    /// writes either: a manifest is written there with the views that stood on the one before moved onto it (<see cref="WriteGraphManifest"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Ends the wait for another process's section.</param>
    /// <returns>Each, null where there is none or it does not read, and why the first of them there does not.</returns>
    internal (Codebase.CodeGraphManifest? Manifest, Codebase.CodeGraphView? View, HarnessException? Unread) ReadGraphViewOnItsBase(OrchestratorLayout orchestrator, string agent, CancellationToken cancellationToken)
        => WhileHeld(
            orchestrator.GraphJournalFile,
            () =>
            {
                var manifest = ReadGraphManifestOrNull(orchestrator, out var unread);
                var view = ReadGraphViewOrNull(orchestrator, agent, out var refused);
                return (manifest, view, unread ?? refused);
            },
            cancellationToken);

    /// <summary>
    /// Writes the view of the run's codebase graph of an agent's worktree whole, on one line, after every extract it names,
    /// inside the journal's section: over the base it stands on where that is the base's manifest on disk - told by the
    /// writings this process last left or read of it (<see cref="GraphManifestStands"/>), else a read - and otherwise rebased
    /// over the one on disk, which
    /// another process's sync wrote since (<paramref name="rebased"/>), so a view is never written back over a base the disk
    /// no longer holds. Told to no front end: the engine writes one at each of its own syncs.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="view">The view, which must be one.</param>
    /// <param name="rebased">The view as it stands over another base: what is written where the base on disk is that one.</param>
    /// <returns>The view written: <paramref name="view"/>, or the one <paramref name="rebased"/> made.</returns>
    public Codebase.CodeGraphView WriteGraphView(OrchestratorLayout orchestrator, Codebase.CodeGraphView view, Func<Codebase.CodeGraphManifest, Codebase.CodeGraphView> rebased)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(rebased);

        return WhileHeld(orchestrator.GraphJournalFile, () => WriteGraphViewHeld(orchestrator, view, rebased), CancellationToken.None);
    }

    /// <summary>
    /// Holds the view of the run's codebase graph of <paramref name="agent"/>'s worktree against another base as its record
    /// stands on disk, inside the journal's section: the record read there - so one another process's sync wrote since this
    /// process last read it is the one held, never written over with an older overlay - and handed to
    /// <paramref name="rebase"/>, which gives the view to write over the base it names with how it stands over another, or
    /// none where the record is to stand as it is; then written as <see cref="WriteGraphView"/> writes one, over the base on
    /// disk. Answers the record read - null where there is none, or none that reads, which its next whole sync makes again -
    /// the view written, null where none was, and why the record there does not read, null where it reads or is not there.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="rebase">The view to write of the record read, and how it stands over another base; null where none is to be written.</param>
    public (Codebase.CodeGraphView? Record, Codebase.CodeGraphView? Written, HarnessException? Unread) RebaseGraphView(OrchestratorLayout orchestrator, string agent, Func<Codebase.CodeGraphView, (Codebase.CodeGraphView View, Func<Codebase.CodeGraphManifest, Codebase.CodeGraphView> Rebased)?> rebase)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentNullException.ThrowIfNull(rebase);

        return WhileHeld<(Codebase.CodeGraphView?, Codebase.CodeGraphView?, HarnessException?)>(
            orchestrator.GraphJournalFile,
            () => ReadGraphViewOrNull(orchestrator, agent, out var unread) is not { } record ? (null, null, unread)
                : (record, rebase(record) is { } made ? WriteGraphViewHeld(orchestrator, made.View, made.Rebased) : null, null),
            CancellationToken.None);
    }

    /// <summary>
    /// Writes <paramref name="view"/> inside the journal's section (<see cref="WriteGraphView"/>): over the base it stands on
    /// where that is the base's manifest on disk - told by the writings this process last left or read of it
    /// (<see cref="GraphManifestStands"/>), else a read (<see cref="ReadGraphManifestOrNull"/>; one that does not read is said by the next read of the graph, and the view
    /// is written over the base it stands on meanwhile) - and otherwise as <paramref name="rebased"/> holds it over the one
    /// on disk.
    /// </summary>
    private Codebase.CodeGraphView WriteGraphViewHeld(OrchestratorLayout orchestrator, Codebase.CodeGraphView view, Func<Codebase.CodeGraphManifest, Codebase.CodeGraphView> rebased)
    {
        var onDisk = Standing(ManifestFiles(orchestrator)) is { } left && left.Writing == view.Base ? null : ReadGraphManifestOrNull(orchestrator, out _);
        var written = onDisk is not null && onDisk.Digest != view.Base ? rebased(onDisk) : view;

        if (written.Base != (onDisk?.Digest ?? view.Base))
        {
            throw new InvalidOperationException("a view rebased over the base on disk stands on it");
        }

        var (named, untaken) = WriteNamedViewHeld(orchestrator, written);

        if (untaken is not null)
        {
            WarnAfterwards("graph", ViewNotTakenOn(orchestrator, named.Agent, untaken));
        }

        return named;
    }

    /// <summary>
    /// Writes the record of a view as <paramref name="view"/> holds it, inside the journal's section, under a writing named
    /// anew (<see cref="Codebase.CodeGraphView.Writing"/>), what it names anew put into the index of the views before it is
    /// written and its writing taken on once it is - the one writer of a view's record: <see cref="WriteGraphView"/>'s, and
    /// the writing again of a record an earlier release's process wrote, which names none, as the index takes it in
    /// (<see cref="GraphViewsNamingListedHeld"/>, <see cref="MakeGraphViewsIndexWhole"/>), so the index names it from then on.
    /// Answers the record written, and why the index on disk did not take it on, null where it did (<see cref="NotTakenOnHeld"/>):
    /// each caller says it once, as what it says of the record.
    /// </summary>
    private (Codebase.CodeGraphView Written, string? Untaken) WriteNamedViewHeld(OrchestratorLayout orchestrator, Codebase.CodeGraphView view)
    {
        // Named anew by this writing, first in its record: what the index of the views takes on of it, so a record no writing
        // the index took on wrote - an earlier release's process's, or one stopped before the index took it on - is told by its
        // head alone (GraphViewsNamingListedHeld).
        var written = view with { Writing = JournalLines.MadeName() };

        // What the record names anew is put into the index before it is written, and what it names no longer taken out once
        // it is: an index that stands names more than the views' records while one is written, never less, whatever stops
        // between - a writing of this view that stopped, or failed, before the index took its record on among it: the record on
        // disk, which may be that one's, is taken on before what this one names anew is held in the place of what that named.
        var unkept = ViewsIndexUnkeptHeld(orchestrator, () =>
        {
            if (ViewsIndexKeptHeld(orchestrator)?.IsComing(written.Agent) == true && ReadGraphViewOrNull(orchestrator, written.Agent, out _) is { } stood)
            {
                KeepGraphViewNamingHeld(orchestrator, written.Agent, stood);
            }

            KeepViewsIndexHeld(orchestrator, (naming, journal) => naming.ComingOf(journal, written));
        });

        if (unkept is not null)
        {
            WarnAfterwards("graph", ViewsIndexUnkept(orchestrator, unkept));
        }

        _fileSystem.CreateDirectory(orchestrator.GraphViewsDirectory);
        Write(orchestrator.GraphViewFile(written.Agent), GraphViewKind, written, written.Problem(), compact: true, told: false);

        // The record is written: an index that could not take it on names what it names beside what it named before, and the
        // next sweep by paths reads it whole by its head - so that is answered, for the caller to say, and the view is written.
        return (written, NotTakenOnHeld(() => KeepGraphViewNamingHeld(orchestrator, written.Agent, written)));
    }

    /// <summary>
    /// Runs <paramref name="keep"/>, the index of the views taking a view's record on once it is written or read, inside the
    /// journal's section, and answers why the index on disk did not take it on - what its failure carries
    /// (<see cref="HarnessException.CauseOf"/>) - null where it did, or where no index is kept, which the next that asks makes
    /// again of every view's record (<see cref="ViewsIndexKeptHeld"/>). The one rule of whether a record was taken on, for its
    /// writer and the taking in of one the index did not name alike: never raised, for the record stands as it is, and the next
    /// sweep by paths holds it to the index by its head.
    /// </summary>
    private static string? NotTakenOnHeld(Action keep)
    {
        try
        {
            keep();
            return null;
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailure(ex))
        {
            return HarnessException.CauseOf(ex);
        }
    }

    /// <summary>
    /// What is said where the index of the views did not take on the record of <paramref name="agent"/>'s view just written,
    /// and <paramref name="why"/> (<see cref="WriteGraphView"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent whose view's record was written.</param>
    /// <param name="why">Why the index did not take it on.</param>
    internal static string ViewNotTakenOn(OrchestratorLayout orchestrator, string agent, string why)
        => $"the codebase graph's view '{agent}' of run '{orchestrator.Name}' was written, and the index of its views did not take its record on: {ReportText.Sentence(why)} No sweep takes out an extract the view names for that: the next sync by paths holds each view's record to the index, reads this one whole and takes it in.";

    /// <summary>
    /// Removes the view of the run's codebase graph of <paramref name="agent"/>'s worktree, where it has one, inside the
    /// journal's section, and what it named from the index of the views (<see cref="KeepGraphViewNamingHeld"/>) - an index
    /// that could not be kept said, never raised (<see cref="ViewsIndexUnkeptHeld"/>): the view is gone.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    public void DeleteGraphView(OrchestratorLayout orchestrator, string agent)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);

        _ = WhileHeld(
            orchestrator.GraphJournalFile,
            () =>
            {
                if (_fileSystem.StandsAtNameOrUnlooked(orchestrator.GraphViewFile(agent)))
                {
                    Remove(orchestrator.GraphViewFile(agent));
                }

                if (ViewsIndexUnkeptHeld(orchestrator, () => KeepGraphViewNamingHeld(orchestrator, agent, null)) is { } unkept)
                {
                    WarnAfterwards("graph", ViewsIndexUnkept(orchestrator, unkept));
                }

                return true;
            },
            CancellationToken.None);
    }

    /// <summary>
    /// What the views of the run's codebase graph name (<see cref="Codebase.CodeGraphViewsNaming"/>), inside the journal's
    /// section: as the index of the views holds it where one stands (<see cref="ViewsIndexHeld"/>), else made of every view's
    /// record and kept whole where one is there - so a view an earlier release wrote, which kept no index, is never taken as
    /// naming nothing.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">
    /// A view's record does not read, and nothing can be said of what the views name (<see cref="HarnessException.Unreadable"/>);
    /// or the index or a view could not be read (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    internal Codebase.CodeGraphViewsNaming GraphViewsNamingHeld(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return ViewsIndexHeld(orchestrator) ?? ViewsIndexMadeWholeHeld(orchestrator);
    }

    /// <summary>
    /// What the index of the views holds as it stands, inside the journal's section: as this process holds it where the
    /// writings it left or read of it are the last on disk (<see cref="Standing"/>) - its record's head and its journal's end
    /// read, never the index -, else as a read finds it (<see cref="ReadJournaled{TRecord, TLine}"/>); null where none is there
    /// that reads.
    /// </summary>
    /// <exception cref="HarnessException">The index could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private Codebase.CodeGraphViewsNaming? ViewsIndexHeld(OrchestratorLayout orchestrator)
    {
        var files = ViewsIndexFiles(orchestrator);

        if (Standing(files) is not null && _viewsNaming.TryGetValue(files.Journal, out var held))
        {
            return held;
        }

        _viewsNaming.TryRemove(files.Journal, out _);

        return ReadJournaled<Codebase.CodeGraphViewsIndex, Codebase.CodeGraphViewsIndexChange>(files, () => JsonStateFile.Read<Codebase.CodeGraphViewsIndex>(_fileSystem, files.Record), madeAgain: true, out _) is { } read
            ? _viewsNaming[files.Journal] = Codebase.CodeGraphViewsNaming.Of(read)
            : null;
    }

    /// <summary>
    /// What the views of the run's codebase graph name as the sweep of a sync by paths asks it, inside the journal's section:
    /// the index of the views (<see cref="GraphViewsNamingHeld"/>), each view's record the views' directory lists held to it
    /// by the writing its head names (<see cref="Codebase.CodeGraphView.Writing"/>) - its head read, never the record. One the
    /// index does not name - an earlier release's process wrote it, which keeps no index, or a writing of this build's that
    /// stopped, or failed, before the index took it on - is read and taken into the index, and its agent named in
    /// <paramref name="unnamed"/>, for the sweep to say: never taken as naming nothing. One an earlier release's process wrote
    /// names no writing, which no index can hold: it is written again as it stands under a writing of its own
    /// (<see cref="WriteNamedViewHeld"/>), so the index names it from then on, and it is read and said once, never at each
    /// sweep. Each view the index holds that the directory no longer lists is taken out of it. A step each view listed or
    /// held, beside what a record read holds. A view's record that does not read is raised (<see cref="HarnessException.Unreadable"/>):
    /// nothing can be said of what the views name, so the sweep removes nothing and says why - each record taken in before
    /// it already in <paramref name="unnamed"/>, which the sweep says all the same. What is answered names what each record
    /// taken in names, whether the index on disk took it on or not: one the index could not take on is held in the answer
    /// alone, for this sweep, and answered with why in <paramref name="unnamed"/>, for the sweep to say once, as it is.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="unnamed">
    /// Each agent whose view's record the index did not name, read and taken in, in ordinal order, with whether an earlier
    /// release's process wrote it - its record named no writing, and was written again under one - and why the index on disk
    /// did not take it on, null where it did (<see cref="TakeInHeld"/>): the list itself, set before the first is read, each
    /// put in it once it is taken in, so what was taken in before a raise is in it, and the one whose taking in raised is not.
    /// </param>
    /// <exception cref="HarnessException">
    /// A view's record does not read (<see cref="HarnessException.Unreadable"/>), or the index or a view could not be read
    /// (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    internal Codebase.CodeGraphViewsNaming GraphViewsNamingListedHeld(OrchestratorLayout orchestrator, out IReadOnlyList<(string Agent, bool Earlier, string? Untaken)> unnamed)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        var met = new List<(string Agent, bool Earlier, string? Untaken)>();
        unnamed = met;

        var naming = GraphViewsNamingHeld(orchestrator);
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var taken = new List<Codebase.CodeGraphView>();

        foreach (var agent in Work.Each(GraphViews(orchestrator)))
        {
            var file = orchestrator.GraphViewFile(agent);

            if (naming.Holds(agent, ReadOf(file, GraphViewKind, () => JsonStateFile.FirstString(_fileSystem, file, ViewWritingMember))))
            {
                listed.Add(agent);
                continue;
            }

            if (ReadGraphView(orchestrator, agent) is not { } view)
            {
                continue;
            }

            listed.Add(agent);
            var (stands, untaken) = TakeInHeld(orchestrator, view);
            taken.Add(stands);
            met.Add((agent, view.Writing is null, untaken));
        }

        foreach (var agent in Work.Each(naming.Agents.Where(agent => !listed.Contains(agent)).ToList()))
        {
            KeepGraphViewNamingHeld(orchestrator, agent, null);
        }

        var answer = GraphViewsNamingHeld(orchestrator);
        var missed = Work.Each(taken).Where(view => !answer.Holds(view.Agent, view.Writing)).ToList();

        if (missed.Count > 0)
        {
            // Taken in, and not by the index on disk: held in the answer, which is then no index this process holds for it.
            _viewsNaming.TryRemove(ViewsIndexFiles(orchestrator).Journal, out _);

            foreach (var view in Work.Each(missed))
            {
                if (answer.LineOf(JournalLines.MadeName(), view.Agent, view) is { } line)
                {
                    answer.Apply(line);
                }
            }
        }

        return answer;
    }

    /// <summary>
    /// Makes the index of the views of the run's codebase graph whole of every view's record, inside the journal's section -
    /// what a whole sync does, a step each view and each of its entries - so a view an earlier release's process wrote while
    /// the index stood, which the index does not name, is in it again: its record, which names no writing, written again as
    /// it stands under one of its own (<see cref="WriteNamedViewHeld"/>), so the index names it from then on, and its agent
    /// answered for the sync to say once. Where it cannot be made whole - a view's record that does not read, or could not be
    /// read, the views not listed, the index or such a record not written - the index is taken out and why is answered, for
    /// the sync, which needs no index, to say and go on (<see cref="ViewsIndexUnkeptHeld"/>) - whether or not a sweep meets
    /// the same after it - and the next that asks the index makes it again.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <returns>
    /// Each agent whose view's record an earlier release's process wrote, written again and taken in, in ordinal order, as
    /// <see cref="GraphViewsNamingListedHeld"/> names one, with why the index on disk did not take it on; and why the index was
    /// not made whole, null where it was.
    /// </returns>
    public (IReadOnlyList<(string Agent, bool Earlier, string? Untaken)> Unnamed, GraphViewsIndexUnkept? Unkept) MakeGraphViewsIndexWhole(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return WhileHeld<(IReadOnlyList<(string Agent, bool Earlier, string? Untaken)> Unnamed, GraphViewsIndexUnkept? Unkept)>(
            orchestrator.GraphJournalFile,
            () =>
            {
                var taken = new List<(string Agent, bool Earlier, string? Untaken)>();
                var unkept = ViewsIndexUnkeptHeld(orchestrator, () =>
                {
                    var earlier = new List<Codebase.CodeGraphView>();
                    _ = ViewsIndexMadeWholeHeld(orchestrator, earlier);

                    foreach (var view in Work.Each(earlier))
                    {
                        taken.Add((view.Agent, true, TakeInHeld(orchestrator, view).Untaken));
                    }
                });

                return (taken, unkept);
            },
            CancellationToken.None);
    }

    /// <summary>
    /// Runs <paramref name="keep"/>, a keeping of the index of the views, inside the journal's section, for one that needs no
    /// index - a view's record about to be written or taken out, a whole sync's making of it whole: where it could not be done,
    /// the index is taken out, left as it stands only where that could not be done either, and why is answered; null where
    /// it was done. Never raised: the index is the sweep's alone, which makes one that is out again of every view's record and
    /// holds each view's record to one that stands by the record's head (<see cref="GraphViewsNamingListedHeld"/>), so no
    /// extract a view names is lost for it.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="keep">The keeping.</param>
    private GraphViewsIndexUnkept? ViewsIndexUnkeptHeld(OrchestratorLayout orchestrator, Action keep)
    {
        try
        {
            keep();
            return null;
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailure(ex))
        {
            string? left = null;

            try
            {
                TakeViewsIndexOutHeld(orchestrator);
            }
            catch (Exception stood) when (KnownCauses.FileFailure(stood))
            {
                left = stood.Message.TrimEnd('.');
            }

            return new GraphViewsIndexUnkept(HarnessException.CauseOf(ex), left, ex is HarnessException { Unreadable: true });
        }
    }

    /// <summary>
    /// What is said where the index of the views of <paramref name="orchestrator"/>'s graph could not be kept, as
    /// <paramref name="unkept"/> says (<see cref="ViewsIndexUnkeptHeld"/>): what stopped it, what became of the index, and what
    /// makes it again.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="unkept">Why it was not kept.</param>
    internal static string ViewsIndexUnkept(OrchestratorLayout orchestrator, GraphViewsIndexUnkept unkept)
        => $"the index of the views of the codebase graph of '{orchestrator.Name}' could not be kept: {ReportText.Sentence(unkept.Why)} "
            + (unkept.Left is null
                ? "It was taken out, and no extract a view names is lost for it: the next that asks what the views name makes it again of every view's record."
                : $"It stands as it was, for it could not be taken out either: {ReportText.Sentence(unkept.Left)} No extract a view names is lost for it: the next that asks what the views name holds each view's record to it.")
            + (unkept.Unread ? " That view's next sync makes its record again." : string.Empty);

    /// <summary>
    /// Takes <paramref name="view"/>, a view's record the index of the views did not name, into it, inside the journal's
    /// section: one an earlier release's process wrote, which names no writing, written again as it stands under a writing of
    /// its own (<see cref="WriteNamedViewHeld"/>), else its writing and what it names taken on - each answering whether the
    /// index on disk took it on, by the one rule of that (<see cref="NotTakenOnHeld"/>), so what is said of it follows.
    /// </summary>
    /// <returns>The record as it stands on disk, naming its writing; and why the index on disk did not take it on, null where it did.</returns>
    private (Codebase.CodeGraphView View, string? Untaken) TakeInHeld(OrchestratorLayout orchestrator, Codebase.CodeGraphView view)
        => view.Writing is null ? WriteNamedViewHeld(orchestrator, view) : (view, NotTakenOnHeld(() => KeepGraphViewNamingHeld(orchestrator, view.Agent, view)));

    /// <summary>
    /// The index of the views made whole of every view's record and kept, inside the journal's section: written whole where a
    /// view is there, taken out where none is. Each record that names no writing, which an earlier release's process wrote, is
    /// put in <paramref name="earlier"/> where one is given.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="earlier">Where each record that names no writing is put; none where they are not asked.</param>
    /// <exception cref="HarnessException">A view's record does not read (<see cref="HarnessException.Unreadable"/>), or could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private Codebase.CodeGraphViewsNaming ViewsIndexMadeWholeHeld(OrchestratorLayout orchestrator, List<Codebase.CodeGraphView>? earlier = null)
    {
        var views = new List<Codebase.CodeGraphView>();

        foreach (var agent in Work.Each(GraphViews(orchestrator)))
        {
            if (ReadGraphView(orchestrator, agent) is { } view)
            {
                views.Add(view);

                if (view.Writing is null)
                {
                    earlier?.Add(view);
                }
            }
        }

        var naming = Codebase.CodeGraphViewsNaming.Of(views);

        if (views.Count > 0)
        {
            WriteViewsIndexHeld(orchestrator, null, null, naming);
        }
        else
        {
            TakeViewsIndexOutHeld(orchestrator);
        }

        return naming;
    }

    /// <summary>
    /// Keeps what <paramref name="agent"/>'s view, whose record is <paramref name="view"/> now - none where it was taken out -,
    /// holds in the index of the views, inside the journal's section, once that record is written or taken out: a line of the
    /// writing of its record and what it names anew and no longer, what was coming of it taken out (<see cref="KeepViewsIndexHeld"/>)
    /// - nothing where it holds what the index holds.
    /// </summary>
    private void KeepGraphViewNamingHeld(OrchestratorLayout orchestrator, string agent, Codebase.CodeGraphView? view)
        => KeepViewsIndexHeld(orchestrator, (naming, journal) => naming.LineOf(journal, agent, view));

    /// <summary>
    /// Keeps in the index of the views the line <paramref name="lineOf"/> makes of what the index holds, in the journal it
    /// names, inside the journal's section, as the one owner of a record and its journal decides
    /// (<see cref="WriteJournaledHeld{TRecord, TLine}"/>) - nothing where it makes none, or no index is kept
    /// (<see cref="ViewsIndexKeptHeld"/>).
    /// </summary>
    private void KeepViewsIndexHeld(OrchestratorLayout orchestrator, Func<Codebase.CodeGraphViewsNaming, string, Codebase.CodeGraphViewsIndexChange?> lineOf)
    {
        var index = ViewsIndexFiles(orchestrator);

        if (ViewsIndexKeptHeld(orchestrator) is not { } naming)
        {
            return;
        }

        var left = Standing(index);

        if (lineOf(naming, left?.Journal ?? JournalLines.MadeName()) is { } line)
        {
            naming.Apply(line);
            WriteViewsIndexHeld(orchestrator, left, line, naming);
        }
    }

    /// <summary>
    /// What the index of the views holds, inside the journal's section, as a view's writing or taking out keeps it: as it
    /// stands (<see cref="ViewsIndexHeld"/>), else begun, naming nothing, with the run's first view. Null beside any other view
    /// where none stands - one there that does not read taken out, so it is told once: the next that asks what the views name
    /// makes it of every view's record, so a view's writing reads no other view's record, whatever became of that one.
    /// </summary>
    /// <exception cref="HarnessException">The index could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    private Codebase.CodeGraphViewsNaming? ViewsIndexKeptHeld(OrchestratorLayout orchestrator)
    {
        if (ViewsIndexHeld(orchestrator) is { } standing)
        {
            return standing;
        }

        if (!AnyGraphView(orchestrator))
        {
            return Codebase.CodeGraphViewsNaming.Of([]);
        }

        TakeViewsIndexOutHeld(orchestrator);
        return null;
    }

    /// <summary>
    /// Takes the index of the views out, inside the journal's section, and what this process held of it
    /// (<see cref="TakeOutHeld"/>): the next that asks it makes it again. Raised only where its record could not be taken
    /// out, so the index stands.
    /// </summary>
    private void TakeViewsIndexOutHeld(OrchestratorLayout orchestrator)
    {
        var index = ViewsIndexFiles(orchestrator);
        _viewsNaming.TryRemove(index.Journal, out _);
        TakeOutHeld(index);
    }

    /// <summary>The member a view's record writes the name of its writing under, first (<see cref="Codebase.CodeGraphView.Writing"/>).</summary>
    private static readonly string ViewWritingMember = JsonStateFile.MemberName(nameof(Codebase.CodeGraphView.Writing));

    /// <summary>Writes the index of the views as <paramref name="naming"/> holds it: as <paramref name="line"/>, of what <paramref name="left"/> stands for, or whole (<see cref="WriteJournaledHeld{TRecord, TLine}"/>).</summary>
    private void WriteViewsIndexHeld(OrchestratorLayout orchestrator, JournalLeft? left, Codebase.CodeGraphViewsIndexChange? line, Codebase.CodeGraphViewsNaming naming)
    {
        var index = ViewsIndexFiles(orchestrator);
        _viewsNaming.TryRemove(index.Journal, out _);
        _ = WriteJournaledHeld(
            index,
            left,
            line,
            naming.Size,
            null,
            naming.Record,
            record => Write(index.Record, GraphViewsIndexKind, record, record.Problem(), compact: true, told: false));
        _viewsNaming[index.Journal] = naming;
    }

    /// <summary>Where the index of the views' record and journal are, and what each is said as.</summary>
    private static JournaledFiles ViewsIndexFiles(OrchestratorLayout orchestrator)
        => new(orchestrator.GraphViewsIndexFile, GraphViewsIndexKind, orchestrator.GraphViewsIndexJournalFile, GraphViewsIndexJournalKind);

    /// <summary>What this process holds of what the views of each run's graph name, by the index's journal's path, while what it left or read of the index stands on disk (<see cref="GraphViewsNamingHeld"/>).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Codebase.CodeGraphViewsNaming> _viewsNaming = new(StringComparer.Ordinal);

    /// <summary>The agents whose worktree the run's codebase graph has a view of, by name, in ordinal order.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    public IReadOnlyList<string> GraphViews(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return [.. GraphViewFiles(orchestrator).Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether the run's codebase graph has a view of any agent's worktree: the first listed, never all.</summary>
    private bool AnyGraphView(OrchestratorLayout orchestrator) => GraphViewFiles(orchestrator).Any();

    /// <summary>Each view's record of the run's codebase graph, as its directory lists them.</summary>
    private IEnumerable<string> GraphViewFiles(OrchestratorLayout orchestrator)
        => _fileSystem.IsDirectoryOrUnlooked(orchestrator.GraphViewsDirectory)
            ? _fileSystem.EnumerateFiles(orchestrator.GraphViewsDirectory, recursive: false).Where(file => file.EndsWith(OrchestratorLayout.GraphViewExtension, StringComparison.Ordinal))
            : [];

    /// <summary>
    /// The run's repository map's first page, of the steps whose read rules <paramref name="reads"/> names
    /// (<see cref="OrchestratorLayout.GraphMapFileOf"/>), with how many pages the map holds: the one kept, read as it
    /// is, where it is there, its count read from that first page's own last line (<see cref="Codebase.CodebaseRepositoryMap.PagesOf"/>)
    /// - what every step of it is told - so a step is offered every page it is told there is, whatever became of the
    /// map's other records; else made by <paramref name="make"/> and kept - what it was made from first, then the pages after
    /// the first, then the first page itself last, so a map.md that is there says its pages are - all under the map's own
    /// section across the machine's processes, so steps that start together keep one map and every one of them is given
    /// the same bytes. Null where none is kept and <paramref name="make"/> makes none.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="reads">The digest of the steps' read rules; null for steps no read rule narrows.</param>
    /// <param name="make">Makes the map's pages and what it was made from; null where there is nothing to make it of.</param>
    /// <param name="cancellationToken">
    /// Ends a wait for another process making the map, before anything is read or made, and every wait of the map's puts for a
    /// program that holds a file it writes, as the section's stop (<see cref="Stopping"/>): one that cannot stop gives way to
    /// the stop of the section around this one, else to the work's, a put never handed none.
    /// </param>
    public (string? Map, int Pages) MapOnce(OrchestratorLayout orchestrator, string? reads, Func<(IReadOnlyList<string> Pages, System.Text.Json.Nodes.JsonNode Meta)?> make, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(make);

        var map = orchestrator.GraphMapFileOf(reads);

        return WhileHeld<(string? Map, int Pages)>(map, () =>
        {
            if (_fileSystem.IsFileOrUnlooked(map))
            {
                var kept = _fileSystem.ReadAllText(map);
                return (kept, Codebase.CodebaseRepositoryMap.PagesOf(kept));
            }

            if (make() is not { } made)
            {
                return (null, 0);
            }

            _fileSystem.CreateDirectory(orchestrator.GraphDirectory);
            _fileSystem.WriteAllTextAtomic(orchestrator.GraphMapMetaFileOf(reads), made.Meta.ToText(JsonStateFile.Options), Stopping);

            // The pages after the first are kept before it, so a first page that is there says its pages are: no step
            // reads a map whose rest is missing. One file: a large tree's map has thousands.
            if (made.Pages.Count > 1)
            {
                _fileSystem.WriteAllTextUnflushed(orchestrator.GraphMapPagesFileOf(reads), PlacedPages([.. made.Pages.Skip(1)]), Stopping);
            }

            var first = made.Pages is [var head, ..] ? head : string.Empty;
            _fileSystem.WriteAllTextAtomic(map, first, Stopping);

            return (first, made.Pages.Count);
        }, cancellationToken);
    }

    /// <summary>The characters of a line that says where a page of a map begins in its file of pages, the line's end not counted.</summary>
    private const int PagePlace = 20;

    /// <summary>
    /// The pages after a map's first as its one file holds them: a line for each that says where its own line begins, all as
    /// long as each other, then a line for each page, a JSON string - so a page is read by its place and no other page with
    /// it. The text is ASCII whatever a page holds, as JSON escapes the rest: a character is a byte.
    /// </summary>
    private static string PlacedPages(IReadOnlyList<string> pages)
    {
        var lines = pages.Select(page => JsonValue.Create(page).ToText() + "\n").ToList();
        var text = new System.Text.StringBuilder();
        var at = (long)lines.Count * (PagePlace + 1);

        foreach (var line in lines)
        {
            text.Append(at.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(PagePlace)).Append('\n');
            at += line.Length;
        }

        return text.AppendJoin(string.Empty, lines).ToString();
    }

    /// <summary>
    /// Page <paramref name="page"/> of the run's repository map of the steps whose read rules <paramref name="reads"/>
    /// names, as the graph tool's <c>map</c> serves it: read whole from where <see cref="MapOnce"/> kept it, with how many
    /// pages the map holds - which a page past the last is refused by - and a page the disk will not give back said with
    /// why, never thrown, for the map is a cache and no read of it fails the call that asks. A page whose path leads past
    /// a place the walk could not see past is no page the disk would not give: that is raised, naming the place.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator, or a side-task's as its graph is kept.</param>
    /// <param name="reads">The digest of the steps' read rules; null for steps no read rule narrows.</param>
    /// <param name="pages">How many pages the map holds, as <see cref="MapOnce"/> gave it.</param>
    /// <param name="page">The page asked, from 1.</param>
    /// <exception cref="UntoldPathException">Where the page's path leads cannot be told past a place, which is named.</exception>
    public Agents.Runtime.GraphMapPage MapPage(OrchestratorLayout orchestrator, string? reads, int pages, int page)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        try
        {
            if (page > pages)
            {
                return new(pages, null);
            }

            if (page == 1)
            {
                return new(pages, _fileSystem.ReadAllText(orchestrator.GraphMapFileOf(reads)));
            }

            using var kept = _fileSystem.OpenRead(orchestrator.GraphMapPagesFileOf(reads));

            // Page 2 is the first of the file.
            return LineAt((long)(page - 2) * (PagePlace + 1)) is { } place
                && long.TryParse(place, System.Globalization.NumberStyles.AllowLeadingWhite, System.Globalization.CultureInfo.InvariantCulture, out var at)
                && LineAt(at) is { } line
                    ? new(pages, JsonDepth.ParseNode(line)?.GetValue<string>())
                    : Unread();

            string? LineAt(long from)
            {
                kept.Seek(from, SeekOrigin.Begin);
                using var read = new StreamReader(kept, leaveOpen: true);
                return read.ReadLine();
            }
        }
        catch (JsonException)
        {
            return Unread();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new(0, null, ex.Message.TrimEnd('.'));
        }

        Agents.Runtime.GraphMapPage Unread() => new(0, null, $"its line of '{orchestrator.GraphMapPagesFileOf(reads)}' does not read");
    }

    /// <summary>Appends one sync's line to the graph's <c>sync.jsonl</c>, whole and on the disk before it returns.</summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="line">The sync.</param>
    public void AppendGraphSync(OrchestratorLayout orchestrator, Codebase.CodeGraphSyncLine line)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(line);

        if (line.Problem() is { } problem)
        {
            throw new InvalidOperationException($"Refusing to append to '{orchestrator.GraphSyncFile}' a line that would not read back: {problem}.");
        }

        _fileSystem.CreateDirectory(orchestrator.GraphDirectory);

        lock (_syncLogs.GetOrAdd(orchestrator.GraphSyncFile, _ => new object()))
        {
            using var log = DssHarness.Core.Agents.AppendLog.Open(_fileSystem, orchestrator.GraphSyncFile);
            log.Append(JsonSerializer.Serialize(line, JsonStateFile.LineOptions));
        }
    }

    /// <summary>
    /// Writes one sync's line as the graph's whole <c>sync.jsonl</c>, in place of what it held: a checkout's own graph's
    /// (<see cref="Codebase.CheckoutGraph"/>), whose syncs go on as long as the checkout does and owe each other nothing.
    /// Written atomically, so of two processes' the last stands and neither is refused for the other.
    /// </summary>
    /// <param name="orchestrator">Where the graph is kept.</param>
    /// <param name="line">The sync.</param>
    public void WriteGraphSync(OrchestratorLayout orchestrator, Codebase.CodeGraphSyncLine line)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(line);
        _fileSystem.CreateDirectory(orchestrator.GraphDirectory);
        Write(orchestrator.GraphSyncFile, GraphSyncsKind, line, line.Problem(), compact: true, told: false);
    }

    /// <summary>
    /// The lines of the graph's <c>sync.jsonl</c>, in the order they were written - a torn last line a killed writer left set
    /// aside - or none where it keeps none: what a view owes a sync that failed is read from them
    /// (<see cref="Codebase.CodeGraphSyncLine.OwedOf"/>).
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <exception cref="HarnessException">A whole line cannot be read as one (<see cref="HarnessExit.Refused"/>), or the log could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public IReadOnlyList<Codebase.CodeGraphSyncLine> ReadGraphSyncs(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        return ReadLog<Codebase.CodeGraphSyncLine>(orchestrator.GraphSyncFile, GraphSyncsKind, line => line.Problem());
    }

    /// <summary>The log at <paramref name="path"/>, the one this store reads and writes it through.</summary>
    private EntryLog<TFile, TLine> LogOf<TFile, TLine>(string path)
        where TFile : class, ILoggedRecord<TFile, TLine>
        where TLine : class, ILoggedLine<TFile>
        => (EntryLog<TFile, TLine>)_entryLogs.GetOrAdd(
            path,
            at => new EntryLog<TFile, TLine>(_fileSystem, at, Told, Clock));

    /// <summary>The record <paramref name="log"/> keeps, or null where there is none; refused, naming it, where it does not read as one.</summary>
    /// <param name="log">The record's log.</param>
    /// <param name="what">What the record is.</param>
    private T? Read<T, TLine>(EntryLog<T, TLine> log, string what)
        where T : class, ILoggedRecord<T, TLine>
        where TLine : class, ILoggedLine<T>
        => Answered(ReadOrWhy(log), what);

    /// <summary>As <see cref="Read{T, TLine}"/>, with why the record cannot be read where it cannot, for its caller to say: through the one door of a read (<see cref="Seen{T}"/>).</summary>
    private RecordRead<T> ReadOrWhy<T, TLine>(EntryLog<T, TLine> log)
        where T : class, ILoggedRecord<T, TLine>
        where TLine : class, ILoggedLine<T>
        => Seen(log.Path, log.Read);

    /// <summary>
    /// The one door of every read of a record of the store: inside a section of the store's (<see cref="WhileHeld{T}"/>) -
    /// where a change is made from what is read - as <paramref name="read"/> answers once no other program holds its file, each
    /// wait said and ended by the stop of the work that entered the section, for a change refused over whoever looks at the
    /// file that moment would be lost, as the writing after it would be (<see cref="FileHolds.OnceFree"/>); outside every
    /// section, a read that only reads answers at once, held or not.
    /// </summary>
    /// <param name="path">The record's file, as a wait for it names it.</param>
    /// <param name="read">Reads the record, or says why it cannot be.</param>
    private RecordRead<T> Seen<T>(string path, Func<RecordRead<T>> read)
        where T : class
        => Door(path, read, answered => answered is { Held: true, Why: { } why } ? why : null);

    /// <summary>
    /// The door's rule, whatever a read answers (<see cref="Seen{T}"/>, <see cref="ReadOf{T}"/>): inside a section of the
    /// store's, <paramref name="read"/> made again for as long as <paramref name="heldBy"/> says another program holds the
    /// file, each wait said and ended by the stop of the work that entered the section (<see cref="FileHolds.OnceFree"/>);
    /// outside every section, answered at once.
    /// </summary>
    /// <param name="path">The file, as a wait for it names it.</param>
    /// <param name="read">One read of it.</param>
    /// <param name="heldBy">What another program's hold refused the read with, as the refusal says it; null where none did.</param>
    private TRead Door<TRead>(string path, Func<TRead> read, Func<TRead, string?> heldBy)
        where TRead : class
        => _within.Value is not { } held
            ? read()
            : FileHolds.OnceFree<TRead>(
                $"'{path}' to be read for a change of it",
                () =>
                {
                    var answered = read();
                    return heldBy(answered) is { } why ? FileHolds.Held<TRead>(why) : new RetryTry<TRead>.Done(answered);
                },
                Told,
                Clock,
                held.Stop,
                files: [path]);

    /// <summary>
    /// Writes one change of the record <paramref name="log"/> keeps, decided from the record as it stands, inside the run's
    /// own section (<see cref="IntoTheRun{T}"/>), and tells a front end what was written and where: how a writer
    /// that decides from the record writes it - the ledger of the folds, a plan update a command takes - so none writes over
    /// what another wrote. The owner that holds a record whole writes it by <see cref="WriteWhole"/>.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="log">The record's log.</param>
    /// <param name="what">What the record is.</param>
    /// <param name="change">The change, from the record as it stands - one before any change where the run holds none; null to write nothing.</param>
    /// <param name="taking">
    /// What the command decides once the record's read and the change's own refusal have passed and before the change is
    /// written (a run verb's sweep, <see cref="AskStopFile"/>); null where nothing is. A change that writes nothing runs none.
    /// </param>
    /// <returns>The record as it stands after.</returns>
    private T Change<T, TLine>(OrchestratorLayout orchestrator, EntryLog<T, TLine> log, string what, Func<T, TLine?> change, Action? taking = null)
        where T : class, ILoggedRecord<T, TLine>
        where TLine : class, ILoggedLine<T>
        => IntoTheRun(orchestrator, () =>
        {
            var file = Answered(ReadOrWhy(log), what) ?? T.Begun(orchestrator.Name);

            if (change(file) is not { } line)
            {
                return file;
            }

            taking?.Invoke();
            var after = log.Append(file, line, Stopping);
            _output.Publish(new RecordWritten(what, log.Path));
            return after;
        });

    /// <summary>
    /// Writes the record <paramref name="log"/> keeps as its owner holds it, whole in hand, inside the run's own section
    /// (<see cref="IntoTheRun{T}"/>), and tells a front end what was written and where: as one line of what changed, or none
    /// where nothing did; and as a log made of it where none stands, with nothing in it where it holds nothing. What changed is told
    /// by the entries themselves (<see cref="RecordEntries{T}.Since"/>) while the record stands as this store's last such
    /// write left it; where it does not - the session's first write, one another process changed it before, one that failed -
    /// what is written is what differs from the record as it stands, so nothing a write left unsaid stays so.
    /// </summary>
    /// <param name="orchestrator">The run's orchestrator.</param>
    /// <param name="log">The record's log.</param>
    /// <param name="what">What the record is.</param>
    /// <param name="whole">The record as it is to stand.</param>
    /// <param name="also">What is wrong with what is written that its writer alone can tell (<see cref="EntryLog{TFile, TLine}.Append"/>); null where the record tells all.</param>
    /// <param name="derived">
    /// Whether the record is made of what its writer holds and read by no engine - the run's plan: where its log stands and
    /// does not read as one, it is made again whole of <paramref name="whole"/>, told so with why (<see cref="MadeAgain"/>),
    /// never refused, so no session is ended over a view of what the run's state holds; one this process could not read at
    /// all fails the write either way. Every other record so is refused, for its log is the truth of what it holds.
    /// </param>
    private void WriteWhole<T, TLine>(OrchestratorLayout orchestrator, EntryLog<T, TLine> log, string what, T whole, Func<TLine, string?>? also = null, bool derived = false)
        where T : class, IOwnedRecord<T, TLine>
        where TLine : class, ILoggedLine<T>
        => IntoTheRun(orchestrator, () =>
        {
            var read = ReadOrWhy(log);
            T? stands;

            if (derived && read is { Why: { } why, AsOne: true })
            {
                MadeAgain(read.Path, what, why, "It is made again whole, of the record as its writer holds it: no engine reads it.", Hosts.ToolPackage.Id);
                stands = null;
            }
            else
            {
                stands = Answered(read, what);
            }

            T after;

            if (stands is null || !log.Stands)
            {
                after = log.Make(whole, Stopping, also);
            }
            else if (whole.Since(_lastWritten.GetValueOrDefault(log.Path) is LastWritten<T> last && ReferenceEquals(last.Stands, stands) ? last.Whole : stands) is { } line)
            {
                after = log.Append(stands, line, Stopping, also);
            }
            else
            {
                return false;
            }

            _lastWritten[log.Path] = new LastWritten<T>(after, whole);
            _output.Publish(new RecordWritten(what, log.Path));
            return true;
        });

    /// <summary>What a write of a record whole in hand left (<see cref="WriteWhole"/>).</summary>
    /// <param name="Stands">The record as its log read once it was made.</param>
    /// <param name="Whole">The same record as its owner held it, whose entries tell what changed of them since.</param>
    private sealed record LastWritten<T>(T Stands, T Whole);

    private T? Read<T>(string path, string what, Func<T, string?> problemOf)
        where T : class
        => Read(path, what, problemOf, () => JsonStateFile.Read<T>(_fileSystem, path));

    /// <summary>
    /// A record as <paramref name="read"/> reads it, or null where there is none; refused, naming it, where it does not read
    /// as one - or, of a record the graph makes again where it does not read (<paramref name="madeAgain"/>), told so and
    /// answered null (<see cref="MadeAgain"/>). One that could not be read at all fails the read either way.
    /// </summary>
    private T? Read<T>(string path, string what, Func<T, string?> problemOf, Func<T?> read, bool madeAgain = false)
        where T : class
    {
        var found = ReadOrWhy(path, what, problemOf, read);

        if (found is { Why: { } why, AsOne: true } && madeAgain)
        {
            MadeAgain(path, what, why);
            return null;
        }

        return Answered(found, what);
    }

    /// <summary>
    /// A record as <paramref name="read"/> reads it, or null where there is none - or where it does not read as one, with
    /// why (<paramref name="unread"/>), for its caller to refuse, tell or act on. One that could not be read at all fails the
    /// read: no record that does not read, and never one that is not there.
    /// </summary>
    private T? ReadOrUnread<T>(string path, string what, Func<T, string?> problemOf, Func<T?> read, out string? unread)
        where T : class
    {
        var found = ReadOrWhy(path, what, problemOf, read);
        var (record, why, asOne) = found;

        if (why is not null && !asOne)
        {
            throw CouldNotRead(path, what, why, found.Held);
        }

        unread = why;
        return why is null ? record : null;
    }

    /// <summary>
    /// Tells that a record made again where it does not read is there and does not read as one, and why: one of the run's
    /// codebase graph at <paramref name="path"/> - a resolver's record: what the graph's sync makes again
    /// where it does not read - a warning of the graph's (<paramref name="area"/>), or a record a run's writer makes of what it
    /// holds and no engine reads, the run's plan (<see cref="WriteWorkflowPlan"/>), made again whole as it is written - so a
    /// record that does not read back is a defect said, never taken in silence for one that is not there,
    /// with what becomes of it (<paramref name="becomes"/>): taken as none for the graph's sync to make again, or - a
    /// resolver's record its read marks (<see cref="ReadGraphResolved{T}(string, string, string, string, string, out bool)"/>)
    /// - marked for the next sync to make again, or made again where a sync reaches it where it could not be marked, or made
    /// again whole by its writer. The one place every such record is told; an extract is told by the graph, which says what
    /// becomes of it (<see cref="ReadGraphExtract"/>).
    /// </summary>
    private void MadeAgain(string path, string what, string why, string becomes = "It is taken as none: the graph's sync makes it again.", string area = "graph")
        => WarnAfterwards(area, $"'{path}' is {what}, and does not read as one: {why}. {becomes}");

    /// <summary>
    /// A record as <paramref name="read"/> reads it, or why it was not - the record null and the why set, typed by which
    /// trouble it names (<see cref="StoreUnread"/>), where the file is there and does not read or could not be read at all;
    /// both null where it is not there: for a reader that answers anyway and says so in its own words, by that kind.
    /// </summary>
    private (T? Record, StoreUnread? Why) ReadAnswering<T>(string path, string what, Func<T, string?> problemOf, Func<T?> read)
        where T : class
    {
        var (record, why, asOne) = ReadOrWhy(path, what, problemOf, read);
        return why is null ? (record, null) : (null, new StoreUnread(why, asOne));
    }

    /// <summary>The record <paramref name="read"/> holds, or null where there is none; refused, naming its file, where it does not read as one, and failed where this process could not read it.</summary>
    private static T? Answered<T>(RecordRead<T> read, string what)
        where T : class
        => read.Why is not { } why ? read.Record
            : read.AsOne ? throw Unreadable(read.Path, what, why)
            : throw CouldNotRead(read.Path, what, why, read.Held);

    /// <summary>A record kept whole in one document of JSON, or why it cannot be read.</summary>
    private RecordRead<T> ReadOrWhy<T>(string path, string what, Func<T, string?> problemOf)
        where T : class
        => ReadOrWhy(path, what, problemOf, () => JsonStateFile.Read<T>(_fileSystem, path));

    /// <summary>
    /// A record as <paramref name="read"/> reads it, or why it cannot be read, with which trouble the why names: the record
    /// does not read as one, or this process could not read it at all - the look at whether it is there or its bytes, one
    /// trouble either way (<see cref="Reading"/>). The one reading every record of the store is read by, whether its caller
    /// refuses the read or answers anyway and says why. A record whose path leads past a place the walk could not see past
    /// is neither: that is raised, naming the place, whoever asks.
    /// </summary>
    /// <exception cref="UntoldPathException">Where the record's path leads cannot be told past a place, which is named.</exception>
    private RecordRead<T> ReadOrWhy<T>(string path, string what, Func<T, string?> problemOf, Func<T?> read)
        where T : class
        => Seen(path, () => Looked(path, what, problemOf, read));

    /// <summary>As <c>ReadOrWhy</c>, read once, held or not: what the door of a read asks each time (<see cref="Seen{T}"/>).</summary>
    /// <exception cref="UntoldPathException">Where the record's path leads cannot be told past a place, which is named.</exception>
    private RecordRead<T> Looked<T>(string path, string what, Func<T, string?> problemOf, Func<T?> read)
        where T : class
    {
        // A record this process cannot look for is not a record that is not there: it is one this process could not read
        // at all, as one whose bytes it could not read is.
        var kind = ReadingOrFailure(() => _fileSystem.KindOf(path), out var unlooked);

        if (unlooked is not null)
        {
            return RecordRead<T>.Failed(path, unlooked);
        }

        if (kind == PathKind.None)
        {
            return RecordRead<T>.None(path);
        }

        try
        {
            // Read as every file of the store is: none where it is not there, why where it could not be read at all.
            var found = ReadingOrFailure(() => new Found<T>(read()), out var failed);

            return failed is not null ? RecordRead<T>.Failed(path, failed)
                : found is null ? RecordRead<T>.None(path)
                : found.Value is not { } record ? RecordRead<T>.NotAsOne(path, "it holds null")
                : problemOf(record) is { } problem ? RecordRead<T>.NotAsOne(path, problem)
                : RecordRead<T>.Of(path, record);
        }
        catch (BesideRecordUnreadException ex)
        {
            // A file beside the record, which reads: refused naming that file and what removing it does, never as the record.
            throw new HarnessException(HarnessExit.Refused, ex.Message, ex);
        }
        catch (JsonException ex)
        {
            // Said with where in the record it stands, so a record of many entries or legs names the one that does not read.
            return RecordRead<T>.NotAsOne(path, JsonStateFile.Placed(ex) ?? ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// Writes a record whole - indented for a person to read, or on one line where it is <paramref name="compact"/> - and,
    /// where it is <paramref name="told"/>, tells a front end what it wrote and where.
    /// </summary>
    private void Write<T>(string path, string what, T record, string? problem, bool compact = false, bool told = true)
        => Write(path, what, problem, told, () => JsonStateFile.Write(_fileSystem, path, record, Stopping, compact ? JsonStateFile.LineOptions : JsonStateFile.Options));

    /// <summary>A record written as <paramref name="write"/> writes it, refused where it would not read back.</summary>
    private void Write(string path, string what, string? problem, bool told, Action write)
    {
        Refuse(path, problem);
        write();

        if (told)
        {
            _output.Publish(new RecordWritten(what, path));
        }
    }

    /// <summary>Refuses, before anything of it is written, what would not read back: <paramref name="problem"/> is what is wrong with it, null where nothing is.</summary>
    private static void Refuse(string path, string? problem)
    {
        if (problem is not null)
        {
            throw new InvalidOperationException($"Refusing to write '{path}', which would not read back: {problem}.");
        }
    }

    /// <summary>
    /// What is at a record's path, looked at as the store reads every file (<see cref="ReadOf"/>): a record this process
    /// cannot look for is one it could not read at all, said and failed as such - but raised, naming the place, where the
    /// walk of the path met a place it could not see past.
    /// </summary>
    /// <exception cref="HarnessException">It could not be looked at (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">Where the record's path leads cannot be told past a place, which is named.</exception>
    private PathKind Kind(string path, string what) => ReadOf(path, what, () => _fileSystem.KindOf(path));

    /// <summary>
    /// The refusal of the record at <paramref name="path"/>, <paramref name="what"/>, which is there and does not read as one,
    /// <paramref name="why"/>: marked as such (<see cref="HarnessException.Unreadable"/>) where it is decided, so whoever takes
    /// a record that does not read for none tells it from any other refusal by that mark alone.
    /// </summary>
    internal static HarnessException Unreadable(string path, string what, string why)
        => Unreadable($"'{path}' is {what}, and does not read as one: {why}.", " Nothing was changed: a record is never guessed at.", met: null);

    /// <summary>
    /// The refusal of a record that does not read as one, in <paramref name="cause"/>'s words - the one maker of it: the
    /// store's own (<see cref="Unreadable(string, string, string)"/>), and a run's step log that does not hold what the run's
    /// facts say is the run's (<see cref="Flow.FlowStepsLog"/>), whose words say what became of it.
    /// </summary>
    /// <param name="cause">What is wrong with the record, as whole sentences.</param>
    /// <param name="then">What is said after it of the command it ends, from the space on; empty where nothing is.</param>
    /// <param name="met">What was met as it was read; null where nothing was raised.</param>
    internal static HarnessException Unreadable(string cause, string then, Exception? met)
        => new(ExitOf(asOne: true), cause + then, met) { Cause = cause, Unreadable = true };
}

/// <summary>What a reading of a step's stored stream from a place on gave (<see cref="OrchestrationStore.ReadStepStreamFrom"/>).</summary>
/// <param name="Events">The events read, in order.</param>
/// <param name="Whole">Where the stream's whole lines end, the last of them read: where the next reading goes on from.</param>
/// <param name="Last">
/// The mark of the line that ends at <paramref name="Whole"/>, naming the stream's id as the reading asked it before its
/// lines - the same after them - which the next reading is handed with it; null where the reading began at the stream's
/// start and read nothing.
/// </param>
/// <remarks>The bytes of the lines read go only to a reader that keeps them, as the reading reads them (<see cref="LogBytesKept"/>).</remarks>
public sealed record StepStreamRead(IReadOnlyList<DssHarness.Core.Agents.AgentEvent> Events, LogPlace Whole, LogLineMark? Last)
{
    /// <summary>The most bytes of the stream the reading held at once for its last line's mark: the measure a row holds it to.</summary>
    internal long HeldAtMost { get; init; }
}
