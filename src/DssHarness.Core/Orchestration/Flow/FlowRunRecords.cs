using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one who records a run on disk: everything the coordinator tells it, in the one order the run's law names - a
/// step's own files first (its output, its handoff where one was written, then its record, which names the handoff
/// only once the file is there), then the run's state in one file, then its status, then its pre-existing issues where
/// they changed, and the event that tells of it last, so a client woken by an event reads the files that tell of it
/// already written.
/// </summary>
public interface IFlowRecords
{
    /// <summary>Records one change of the run, whole.</summary>
    /// <param name="kind">What changed.</param>
    /// <param name="snapshot">The run whole, as the coordinator holds it.</param>
    /// <param name="instance">The instance the change is about, where one is.</param>
    /// <param name="from">The state the instance stood in before it, where it applies.</param>
    /// <param name="to">The state the instance stands in now, where it applies.</param>
    /// <param name="attempt">Which attempt the change tells of, where one is.</param>
    /// <param name="detail">What the change says in words, where the kinds alone cannot.</param>
    void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null);

    /// <summary>
    /// Records the run's questions and answers, whole, in the run's own file: written before the step's own record
    /// and before the event, for a client woken by either reads what was asked already on disk.
    /// </summary>
    /// <param name="questions">Every question the run raised, in the order raised, with every answer each was given.</param>
    /// <param name="refused">Every answer handed over through the inbox that the run did not take, in the order refused; null where none was.</param>
    void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused);

    /// <summary>
    /// Records the run's plan updates, whole, in the run's own file - written before anything the update changes, as
    /// a question is, so a session that meets the change again reads what became of it already on disk.
    /// </summary>
    /// <param name="updates">Every plan update the run has taken, in the order taken, with what raised it and where it stands.</param>
    void Updates(FlowUpdatesFile updates);

    /// <summary>
    /// Records the run's affected tests, whole, in the run's own file - written before the legs of the step whose units
    /// changed it run, so a pause, a stop or a crash after it loses no unit the run found.
    /// </summary>
    /// <param name="entries">Each key's units, in the order each key was first written.</param>
    void AffectedTests(IReadOnlyList<FlowAffectedTests> entries);

    /// <summary>
    /// The name the run gives the next agent it makes (<see cref="OrchestrationRules.NextAgentName"/>), over
    /// <paramref name="recorded"/> - every name its steps' records hold or the session gave - and every agent directory
    /// the run has, read under the orchestrator's own lock. A run held in memory alone has no directory, and reckons by
    /// the names it gave.
    /// </summary>
    /// <param name="recorded">Every name the run's steps hold, and every name the session gave.</param>
    string NameAgent(IReadOnlyCollection<string> recorded) => OrchestrationRules.NextAgentName(recorded);

    /// <summary>
    /// Puts every line of the run's events written since the last flush on the disk (<see cref="FlowEventLog.Flush"/>): the
    /// engine asks it once per pass, as the pass ends - before it waits on anything - and as its session ends, however it
    /// ends, so an end of the engine's process loses no line and a power loss what the last pass had not put on the disk,
    /// never a line before it (<see cref="FlowEventLog"/> says where a file system can cost more). A run held in memory
    /// alone has nothing to flush.
    /// </summary>
    void Flush()
    {
    }

    /// <summary>
    /// Writes what the engine stands on once a stop or a pause is asked of its start under way over the run's state, at once
    /// and outside any hold (<see cref="FlowStartsStanding.On(FlowFile)"/>): from then on the start refuses an answer handed to
    /// it to a question owing the recommendation it would have sought, so every reader is to name the step the engine takes
    /// for it - never the answer taken as the start seeks it, nor what the session before left the state saying. Nothing
    /// else of the state changes, and nothing is thrown at whoever asked: what cannot be written is said, and the session's
    /// next write says the standing. A run held in memory alone has no state to write it over.
    /// </summary>
    /// <param name="standing">What the engine stands on.</param>
    /// <param name="leftSought">
    /// The open questions the session before left sought, which no advisor of this engine seeks: written deferred with the
    /// state, as the start defers them (<see cref="FlowStartsStanding.On(FlowQuestionsFile, IReadOnlyCollection{string})"/>);
    /// empty once the start's own writes say what became of them.
    /// </param>
    void Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
    {
    }

    /// <summary>
    /// Puts back what the run's state and its questions said before <see cref="Stand"/> wrote over them - the stop and the
    /// pause the session before left, and each recommendation it left sought - where the start that took the standing never
    /// went on, refused or ended before its hold was made: a start that never goes on writes nothing of itself. Nothing of a
    /// file the session wrote since, which is then its own, nor where no standing was written. A run held in memory alone
    /// has nothing to put back.
    /// </summary>
    void Unstand()
    {
    }
}

/// <summary>
/// What a run is, as its records name it: its name, the definition it runs and the digest of the definition as it ran,
/// the values it was started with, the commit and the branch it started from, and when. A resume runs
/// <c>definition.json</c>, never the file the command read, and keeps the digest the run began with as the record of
/// it; it is refused, with a pointer to a new run, where what the repository's entry says now differs from what
/// <c>definition.json</c> says, both as this build reads them (<see cref="FlowResume.RefuseAChangedDefinition"/>).
/// </summary>
/// <param name="Run">The run's name.</param>
/// <param name="Definition">The definition, as it ran.</param>
/// <param name="DefinitionDigest">The SHA-256 of the definition as it ran, frozen in <c>definition.json</c>.</param>
/// <param name="Inputs">The values the run was started with, by input name.</param>
/// <param name="StartCommit">The commit the run started from; null where it started beside the tree's history.</param>
/// <param name="Branch">The branch the run started on.</param>
/// <param name="StartedAt">When the run began.</param>
/// <param name="InputCopies">
/// Whether the run keeps a copy of each file its own inputs of the kind <c>file</c> named, made as it was created
/// (<see cref="FlowSessions.CreateAsync"/>) - which every run this build makes does, and its records say - so its steps
/// read each such input as its copy (<see cref="FlowInputs.AsRead"/>). False for a run an older build made, which kept
/// none: its steps read each file input as it was given, as they did when it began.
/// </param>
public sealed record FlowRunContext(
    string Run,
    WorkflowDefinition Definition,
    string DefinitionDigest,
    IReadOnlyDictionary<string, string> Inputs,
    string? StartCommit,
    string? Branch,
    DateTimeOffset StartedAt,
    bool InputCopies = false)
{
    /// <summary>What a run is, from the definition it runs: its digest is of the definition as this build freezes it.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The definition, as it was read.</param>
    /// <param name="inputs">The values the run was started with, by input name.</param>
    /// <param name="startCommit">The commit the run started from; null where it started beside the tree's history.</param>
    /// <param name="branch">The branch the run started on.</param>
    /// <param name="startedAt">When the run began.</param>
    /// <param name="inputCopies">Whether the run keeps a copy of each file its own file inputs named (<see cref="InputCopies"/>).</param>
    public static FlowRunContext Of(string run, WorkflowDefinition definition, IReadOnlyDictionary<string, string>? inputs = null, string? startCommit = null, string? branch = null, DateTimeOffset? startedAt = null, bool inputCopies = false)
        => new(
            run,
            definition ?? throw new ArgumentNullException(nameof(definition)),
            DigestOf(definition),
            inputs ?? new Dictionary<string, string>(),
            startCommit,
            branch,
            startedAt ?? DateTimeOffset.UtcNow,
            inputCopies);

    /// <summary>
    /// What a run is as a resume takes it up: everything its state in one file says of it - the digest it began with,
    /// kept as the record of it and never worked out again, its values, its commit and branch, when it began, and whether it keeps its file inputs'
    /// copies, which a file an older build wrote does not say, for that build kept none - with the definition it froze.
    /// </summary>
    /// <param name="definition">The definition as it ran, read from <c>definition.json</c>.</param>
    /// <param name="file">The run's state in one file.</param>
    public static FlowRunContext Resumed(WorkflowDefinition definition, FlowFile file)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(file);

        return new(file.Run, definition, file.DefinitionDigest, file.Inputs, file.StartCommit, file.Branch, file.StartedAt, file.InputCopies == true);
    }

    /// <summary>
    /// The SHA-256 of <paramref name="definition"/> as this build freezes it: the digest a run begins with, and the one
    /// a resume compares what the repository's entry and the run's frozen definition say by, each digested by this build
    /// (<see cref="FlowResume.RefuseAChangedDefinition"/>). Where the file was read from is no part of what the definition
    /// says: the same entry read at another path - the checkout moved - digests the same.
    /// </summary>
    /// <param name="definition">The definition.</param>
    public static string DigestOf(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return DigestOf(JsonSerializer.Serialize(definition with { Path = string.Empty }, Frozen));
    }

    /// <summary>
    /// How a definition is frozen for its digest: as <c>definition.json</c> holds it, at any depth - a schema a step holds
    /// inline may nest past what the serializer writes by default, and a digest is never refused for depth alone.
    /// </summary>
    private static readonly JsonSerializerOptions Frozen = JsonDepth.Serializer(JsonStateFile.Options);

    /// <summary>The SHA-256 of the definition as this build freezes it, spelt in lower-case hex.</summary>
    /// <param name="frozen">The definition, serialized as <c>definition.json</c> holds it.</param>
    private static string DigestOf(string frozen)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(frozen)));
}

/// <summary>
/// Writes a run's status, <c>workflow.json</c>, alone: atomically, whole, from the run's context and the coordinator's
/// snapshot - every step of the definition from the start (<see cref="FlowInstanceState.NotStarted"/>), its instances,
/// the statuses as the engine's identifiers, UTC <c>yyyy-MM-dd HH:mm:ss</c> times with <see langword="null"/> kept,
/// <c>seconds</c>, <c>progress</c> and <c>waitingOn</c>. Nothing else writes the file, and it holds no prompt, no
/// output, no path outside the run and no secret: what it says is safe to show to anyone who may see the run.
/// </summary>
public sealed class WorkflowStatusWriter
{
    private readonly OrchestrationStore _store;
    private readonly OrchestratorLayout _layout;
    private readonly FlowRunContext _context;

    /// <summary>Writes the status of <paramref name="context"/>'s run, kept as <paramref name="layout"/> spells it.</summary>
    /// <param name="store">Writes the file, atomically.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="context">What the run is.</param>
    public WorkflowStatusWriter(OrchestrationStore store, OrchestratorLayout layout, FlowRunContext context)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(context);

        _store = store;
        _layout = layout;
        _context = context;
    }

    /// <summary>Writes the run's status from <paramref name="snapshot"/>, whole, stamped now.</summary>
    /// <param name="snapshot">The run whole, as the coordinator holds it.</param>
    /// <param name="at">When this status was written.</param>
    public void Write(FlowSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _store.WriteWorkflowStatus(_layout, StatusOf(_context, snapshot, at));
    }

    /// <summary>The run's status, as <paramref name="snapshot"/> says it and <paramref name="context"/> names it.</summary>
    /// <param name="context">What the run is.</param>
    /// <param name="snapshot">The run whole.</param>
    /// <param name="at">When this status was written.</param>
    public static WorkflowStatus StatusOf(FlowRunContext context, FlowSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(snapshot);

        // The recovery's visits, each the group the recovery declares raised by the instance whose failure it took: how
        // many each instance was given, and the one at work on it now, by the engine's own rule of a visit at work
        // (FlowInstance.IsAtWork) - one a pause or a stop stopped, and one that asks a person what its failure does, among
        // them - which shows the instance Recovering.
        var visits = snapshot.Steps
            .Where(step => step.Group && string.Equals(step.Step, FlowScope.Recovery, StringComparison.Ordinal) && step.RaisedBy is not null)
            .ToList();
        var maxVisits = context.Definition.Recover?.VisitsAllowed ?? FlowRecover.MostVisits;
        var recoveries = new RecoveryView(
            visits.GroupBy(visit => visit.RaisedBy!, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal),
            visits.Where(visit => FlowInstance.IsAtWork(visit.State, visit.EndedFor, visit.Question))
                .GroupBy(visit => visit.RaisedBy!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => new WorkflowRecovery(group.Max(visit => visit.Visit), maxVisits, "fix"), StringComparer.Ordinal));

        var steps = new Dictionary<string, WorkflowStepStatus>(StringComparer.Ordinal);

        foreach (var path in FlowScope.Declared(context.Definition).Select(declared => declared.Path))
        {
            steps[path] = StepStatusOf([.. snapshot.Steps.Where(step => string.Equals(step.Step, path, StringComparison.Ordinal))], recoveries);
        }

        var waiting = new List<string>(snapshot.WaitingOn);

        if (snapshot.Pause is { } pause && (pause.CompletedAt is null || snapshot.Status is FlowRunStatus.Paused))
        {
            waiting.Insert(0, $"safe pause ({pause.Cause})");
        }

        return new WorkflowStatus(
            1,
            context.Run,
            context.Definition.Name,
            snapshot.Status.ToString(),
            context.StartedAt,
            at,
            new WorkflowProgress(
                snapshot.Steps.Count,
                snapshot.Steps.Count(step => step.State is FlowInstanceState.NotStarted),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Running),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Failed && recoveries.Current.ContainsKey(step.Instance)),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Paused),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Done),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Failed),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Skipped),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.Stopped),
                snapshot.Steps.Count(step => step.State is FlowInstanceState.NotRun),
                snapshot.PreExisting),
            steps,
            snapshot.EndedAt,
            waiting.Count == 0 ? null : waiting);
    }

    /// <summary>
    /// One step of the definition, as its instances together stand: the status the run would show for it, the first
    /// start, and the last finish and the seconds they took together once every one of them has finished - null while
    /// one has not.
    /// </summary>
    private static WorkflowStepStatus StepStatusOf(IReadOnlyList<FlowSnapshotStep> instances, RecoveryView recoveries)
    {
        var perInstance = new Dictionary<string, WorkflowInstanceStatus>(StringComparer.Ordinal);
        var shown = new List<string>();

        foreach (var instance in instances)
        {
            var recovery = instance.State is FlowInstanceState.Failed ? recoveries.Current.GetValueOrDefault(instance.Instance) : null;
            var status = recovery is null ? instance.State.ToString() : WorkflowStepStatus.Recovering;
            shown.Add(status);

            perInstance[instance.Instance] = new WorkflowInstanceStatus(
                status,
                instance.Visit,
                instance.Attempt,
                recoveries.Given.GetValueOrDefault(instance.Instance),
                instance.StartedAt,
                instance.FinishedAt,
                SecondsOf(instance.StartedAt, instance.FinishedAt),
                recovery);
        }

        var finished = instances.Count > 0 && instances.All(instance => instance.FinishedAt is not null);

        return new WorkflowStepStatus(
            shown.DefaultIfEmpty(nameof(FlowInstanceState.NotStarted)).Aggregate(Worst),
            perInstance,
            instances.Where(instance => instance.StartedAt is not null).Select(instance => instance.StartedAt).Min(),
            finished ? instances.Max(instance => instance.FinishedAt) : null,
            finished ? instances.Sum(instance => SecondsOf(instance.StartedAt, instance.FinishedAt) ?? 0) : null);
    }

    /// <summary>What the run would show for a step that holds one of each of two statuses.</summary>
    private static string Worst(string left, string right) => Rank(left) >= Rank(right) ? left : right;

    /// <summary>The order of what the run would show: what still moves first, what ended worst next, what never ran last.</summary>
    private static int Rank(string status) => status switch
    {
        nameof(FlowInstanceState.Running) => 9,
        WorkflowStepStatus.Recovering => 8,
        nameof(FlowInstanceState.Paused) => 7,
        nameof(FlowInstanceState.Stopped) => 6,
        nameof(FlowInstanceState.Failed) => 5,
        nameof(FlowInstanceState.Done) => 4,
        nameof(FlowInstanceState.Skipped) => 3,
        nameof(FlowInstanceState.NotRun) => 2,
        _ => 1,
    };

    /// <summary>What the recovery did for the run's instances: how many visits each was given, and the visit at work on each now.</summary>
    /// <param name="Given">How many visits of the recovery each instance's failure was given, by instance id.</param>
    /// <param name="Current">The recovery at work on each instance now, by instance id.</param>
    private sealed record RecoveryView(IReadOnlyDictionary<string, int> Given, IReadOnlyDictionary<string, WorkflowRecovery> Current);

    /// <summary>What an instance took, in seconds; null until it finished.</summary>
    private static long? SecondsOf(DateTimeOffset? startedAt, DateTimeOffset? finishedAt)
        => startedAt is { } began && finishedAt is { } ended ? (long)Math.Max(0, (ended - began).TotalSeconds) : null;
}

/// <summary>
/// Writes a run's pre-existing issues, <c>pre-existing-issues.json</c>, alone: created empty with the run, an entry
/// added at each triage answer <c>list</c>, always whole and atomically. Nothing else writes the file, and it holds
/// nothing but the issue and its proof - no prompt, no secret - with a quote or an output cut to 4,000 characters, the
/// cut said.
/// </summary>
public sealed class PreExistingIssuesWriter
{
    private readonly OrchestrationStore _store;
    private readonly OrchestratorLayout _layout;
    private readonly string _run;

    /// <summary>Writes the issues of <paramref name="run"/>, kept as <paramref name="layout"/> spells it.</summary>
    /// <param name="store">Writes the file, atomically.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="run">The run's name.</param>
    public PreExistingIssuesWriter(OrchestrationStore store, OrchestratorLayout layout, string run)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        _store = store;
        _layout = layout;
        _run = run;
    }

    /// <summary>Writes the run's list as it stands, whole: empty where the run holds none, which is how it is created.</summary>
    /// <param name="issues">Each issue the run found and left.</param>
    /// <param name="at">When this list was written.</param>
    public void Write(IReadOnlyList<PreExistingIssue> issues, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(issues);

        foreach (var issue in issues)
        {
            if (issue.Problem() is { } problem)
            {
                throw new InvalidOperationException($"Refusing to write an issue that does not read back: {problem}.");
            }
        }

        _store.WritePreExistingIssues(_layout, new PreExistingIssuesFile(1, _run, at, issues));
    }

    /// <summary>
    /// Adds one issue the triage answered <c>list</c> for: read whole, the entry appended, written whole - so a crash
    /// between an answer and the file never loses an entry or adds one twice.
    /// </summary>
    /// <param name="title">What it is, in a line.</param>
    /// <param name="description">What it is, in the words the triage gave.</param>
    /// <param name="where">The files it is in, as the repository spells them.</param>
    /// <param name="proof">What the triage read or ran on the base commit.</param>
    /// <param name="why">Which of the three tests it passed none of.</param>
    /// <param name="foundBy">The instance that found it.</param>
    /// <param name="foundAt">When it was found.</param>
    /// <param name="at">When this list was written.</param>
    /// <exception cref="InvalidOperationException">The run's list is not there to add to.</exception>
    public PreExistingIssue Add(
        string title,
        string description,
        IReadOnlyList<string> where,
        PreExistingProof proof,
        string why,
        string foundBy,
        DateTimeOffset foundAt,
        DateTimeOffset at)
    {
        var issues = _store.ReadPreExistingIssues(_layout)
            ?? throw new InvalidOperationException($"'{_layout.PreExistingIssuesFile}' is not there, so the issues of run '{_run}' have no list to add to.");

        var entry = new PreExistingIssue(
            $"pe-{(issues.Issues.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            title,
            description,
            where,
            proof,
            why,
            foundBy,
            foundAt);

        Write([.. issues.Issues, entry], at);
        return entry;
    }
}

/// <summary>
/// The run's records on disk, as the coordinator hands them to it: each step's directory where the rule puts it - a
/// step that names an agent with <c>in</c> or <c>of</c> inside that agent's, every other under the run - the run's
/// state in one file, its status, its issues, and its events, in that order. State files are the truth; the events are
/// history, and they are written last.
/// </summary>
/// <remarks>
/// A reason step that names no agent keeps its directory under the run here: the agent the engine would make for it -
/// a read-only one, named as every agent is - is not built yet, and nothing guesses a name. The rule is the rule; the
/// one step it does not yet place is named in the slice's landed entry.
/// </remarks>
public sealed class FlowRunRecords : IFlowRecords, IDisposable
{
    private readonly IFileSystem _fileSystem;
    private readonly OrchestrationStore _store;
    private readonly OrchestratorLayout _layout;
    private readonly FlowRunContext _context;
    private readonly TimeProvider _clock;
    private readonly Action<string>? _warn;
    private readonly WorkflowStatusWriter _status;
    private readonly PreExistingIssuesWriter _issues;
    private readonly FlowEventLog _events;

    /// <summary>The issues last written, so a change whose snapshot holds the same list writes no file for it.</summary>
    private IReadOnlyList<PreExistingIssue>? _issuesWritten;

    /// <summary>The next round's issues last written, as the issues are.</summary>
    private IReadOnlyList<FlowNextIssue>? _nextRoundWritten;

    /// <summary>
    /// What the run's state said of its engine - its stop and its pause - before a start's standing was first written over it
    /// (<see cref="IFlowRecords.Stand"/>), for a start that never goes on to put back (<see cref="IFlowRecords.Unstand"/>); null
    /// where none was written, and once the session writes the state, which is then its own.
    /// </summary>
    private (DateTimeOffset? StoppingSince, FlowPauseRecord? Pause)? _beforeTheStanding;

    /// <summary>
    /// Each recommendation the session before left sought, by question, as the run's questions held it before a start's
    /// standing deferred it (<see cref="IFlowRecords.Stand"/>), for a start that never goes on to put back; emptied once the
    /// session writes its questions, which are then its own.
    /// </summary>
    private readonly Dictionary<string, FlowRecommendation?> _soughtBeforeTheStanding = new(StringComparer.Ordinal);

    /// <summary>One writer of the run's status, and of nothing else.</summary>
    public WorkflowStatusWriter Status => _status;

    /// <summary>One writer of the run's pre-existing issues, and of nothing else.</summary>
    public PreExistingIssuesWriter Issues => _issues;

    /// <summary>
    /// Opens the run's records: the run's directory, its temp and its artifacts, and its event log, once for every
    /// change this session appends to.
    /// At the run's start - where its state in one file is not on disk yet - the definition is frozen and the run's
    /// issues and questions are created empty; a resume creates none of them, for a resume that found one missing has
    /// been refused already by name (<see cref="FlowResume"/>), never handed an empty one in its place.
    /// </summary>
    /// <param name="fileSystem">Writes the files.</param>
    /// <param name="store">Writes the records, strictly.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="context">What the run is.</param>
    /// <param name="clock">When each record is written.</param>
    /// <param name="warn">Says what the records' close could not do, as a warning; nothing says it where none is given.</param>
    public FlowRunRecords(IFileSystem fileSystem, OrchestrationStore store, OrchestratorLayout layout, FlowRunContext context, TimeProvider? clock = null, Action<string>? warn = null)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _clock = clock ?? TimeProvider.System;
        _warn = warn;
        _status = new WorkflowStatusWriter(store, layout, context);
        _issues = new PreExistingIssuesWriter(store, layout, context.Run);

        // The run's directory, its temp and its artifacts - made here again for a run an older version of this tool
        // began, whose directory holds neither - and its event log, once for every change this session appends to.
        _fileSystem.CreateDirectory(_layout.Directory);
        _fileSystem.CreateDirectory(_layout.TempDirectory);
        _fileSystem.CreateDirectory(_layout.ArtifactsDirectory);
        var starts = _fileSystem.KindOf(_layout.FlowFile) == PathKind.None;
        _events = FlowEventLog.Open(_fileSystem, _layout.EventsFile);

        if (_events.SetAside is { } setAside)
        {
            // What the open took back is said, never cut silently: the events go on after the last whole one.
            _warn?.Invoke($"'{_layout.EventsFile}' was not whole as the session opened it: {setAside}; the run's events go on after the last whole one");
        }

        if (!starts)
        {
            // A resume's first change writes the run's issues only where its list differs from the file's.
            _issuesWritten = _store.ReadPreExistingIssues(_layout)?.Issues;
            _nextRoundWritten = _store.ReadNextRound(_layout)?.Issues;
            return;
        }

        // The definition is what runs: frozen at the run's start, and never the file the command read. A resume runs
        // this one, and holds the repository's entry to what it says.
        if (_store.ReadDefinition(_layout) is null)
        {
            _store.WriteDefinition(_layout, _context.Definition);
        }

        // The issues are created empty with the run, before anything can change them.
        if (_store.ReadPreExistingIssues(_layout) is null)
        {
            _issues.Write([], _clock.GetUtcNow());
            _issuesWritten = [];
        }

        // The next round's issues are created empty with it too: what run.nextRound reads has a file from the start.
        if (_store.ReadNextRound(_layout) is null)
        {
            _store.WriteNextRound(_layout, new FlowNextRoundFile(1, _context.Run, _clock.GetUtcNow(), []));
            _nextRoundWritten = [];
        }

        // The run's questions and answers are created empty with it too: the one owner of what every question said
        // is there to read from the start, and every entry it ever holds is written whole through this one record.
        if (_store.ReadFlowQuestions(_layout) is null)
        {
            _store.WriteFlowQuestions(_layout, new FlowQuestionsFile(1, _context.Run, _clock.GetUtcNow(), []));
        }

        // The run's plan updates are created empty with it as well: the one owner of what an update is is there to
        // read from the start, and every entry it ever holds is written whole through this one record.
        if (_store.ReadFlowUpdates(_layout) is null)
        {
            _store.WriteFlowUpdates(_layout, new FlowUpdatesFile(1, _context.Run, _clock.GetUtcNow(), []));
        }

        // And its record of affected tests: a resume reads it back whole, and never takes an empty one in its place.
        if (_store.ReadAffectedTests(_layout) is null)
        {
            _store.WriteAffectedTests(_layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, _context.Run, _clock.GetUtcNow(), []));
        }
    }

    /// <inheritdoc/>
    void IFlowRecords.Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
    {
        ArgumentNullException.ThrowIfNull(standing);
        ArgumentNullException.ThrowIfNull(leftSought);

        var asked = standing.Pause is null ? "stop" : "pause";

        try
        {
            if (_store.Rewrite(_layout, standing.On) is { } found)
            {
                // What the state said before the first standing over it is what a start that never goes on puts back.
                _beforeTheStanding ??= (found.StoppingSince, found.Pause);
            }
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"'{_layout.FlowFile}' could not be told the {asked} asked of the engine's start: {ex.Message.TrimEnd('.')}; the session's next write tells it");
        }

        if (leftSought.Count == 0)
        {
            return;
        }

        try
        {
            if (_store.RewriteFlowQuestions(_layout, questions => standing.On(questions, leftSought)) is { } found)
            {
                // Each recommendation the session before left sought, as it left it, for a start that never goes on.
                foreach (var question in found.Questions.Where(question => leftSought.Contains(question.Id) && !_soughtBeforeTheStanding.ContainsKey(question.Id)))
                {
                    _soughtBeforeTheStanding[question.Id] = question.Recommendation;
                }
            }
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"'{_layout.QuestionsFile}' could not be told the {asked} asked of the engine's start defers what the session before left sought: {ex.Message.TrimEnd('.')}; the session's next write of it tells it");
        }
    }

    /// <inheritdoc/>
    void IFlowRecords.Unstand()
    {
        if (_beforeTheStanding is { } before)
        {
            _beforeTheStanding = null;

            try
            {
                _ = _store.Rewrite(_layout, flow => flow with { StoppingSince = before.StoppingSince, Pause = before.Pause });
            }
            catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
            {
                _warn?.Invoke($"'{_layout.FlowFile}' could not be given back what it said of the engine before its start, which never went on, took a stop or a pause: {ex.Message.TrimEnd('.')}; it says the stop or the pause asked");
            }
        }

        if (_soughtBeforeTheStanding.Count == 0)
        {
            return;
        }

        var sought = new Dictionary<string, FlowRecommendation?>(_soughtBeforeTheStanding, StringComparer.Ordinal);
        _soughtBeforeTheStanding.Clear();

        try
        {
            _ = _store.RewriteFlowQuestions(_layout, questions => questions with
            {
                Questions = [.. questions.Questions.Select(question => sought.TryGetValue(question.Id, out var was) ? question with { Recommendation = was } : question)],
            });
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"'{_layout.QuestionsFile}' could not be given back what it said of the recommendations the session before left sought, which a start that never went on deferred: {ex.Message.TrimEnd('.')}; it says them deferred");
        }
    }

    /// <inheritdoc/>
    void IFlowRecords.AffectedTests(IReadOnlyList<FlowAffectedTests> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _store.WriteAffectedTests(_layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, _context.Run, _clock.GetUtcNow(), entries));
    }

    /// <inheritdoc/>
    void IFlowRecords.Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
    {
        ArgumentNullException.ThrowIfNull(questions);
        _store.WriteFlowQuestions(_layout, new FlowQuestionsFile(1, _context.Run, _clock.GetUtcNow(), questions, refused is { Count: > 0 } ? refused : null));

        // The questions are the session's own from here on: nothing a standing deferred is put back after it.
        _soughtBeforeTheStanding.Clear();
    }

    /// <inheritdoc/>
    void IFlowRecords.Updates(FlowUpdatesFile updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        _store.WriteFlowUpdates(_layout, updates with { Run = _context.Run, UpdatedAt = _clock.GetUtcNow() });
    }

    /// <inheritdoc/>
    string IFlowRecords.NameAgent(IReadOnlyCollection<string> recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);

        return _store.Exclusively(_layout, () => OrchestrationRules.NextAgentName(
        [
            .. recorded,
            .. _fileSystem.DirectoryExists(_layout.AgentsDirectory)
                ? _fileSystem.EnumerateDirectories(_layout.AgentsDirectory).Select(directory => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)))
                : [],
        ]));
    }

    /// <inheritdoc/>
    void IFlowRecords.Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance, string? from, string? to, int? attempt, string? detail)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var at = _clock.GetUtcNow();
        var step = instance is null ? null : snapshot.Steps.FirstOrDefault(held => string.Equals(held.Instance, instance, StringComparison.Ordinal));

        if (kind is FlowChangeKind.Step or FlowChangeKind.Advised && step is not null)
        {
            // The step's own files first: its output, then its record, in the step's own directory - what its advice spent
            // among it, which is its measure's and which a resume sums from its own record.
            WriteStepFiles(step);
        }

        if (kind is FlowChangeKind.Handoff && step is not null)
        {
            // The handoff is the step's own file too, written before the record that names it: a record never says a
            // step holds a handoff its directory does not, so a resume that finds one missing knows something removed
            // it - and a crash between the two leaves a file the next resume reads back by its first line.
            WriteHandoffFile(step);
            WriteStepFiles(step);
        }

        // Then the run's state in one file, then its status, then its issues where the change listed one. The state is the
        // session's own from here on: nothing a standing wrote over is put back after it.
        _store.WriteFlow(_layout, FlowOf(snapshot));
        _beforeTheStanding = null;
        _status.Write(snapshot, at);

        if (snapshot.Issues is { } issues && (_issuesWritten is null || !issues.SequenceEqual(_issuesWritten)))
        {
            _issues.Write(issues, at);
            _issuesWritten = [.. issues];
        }

        if (snapshot.NextRound is { } next && (_nextRoundWritten is null || !next.SequenceEqual(_nextRoundWritten)))
        {
            _store.WriteNextRound(_layout, new FlowNextRoundFile(1, _context.Run, at, next));
            _nextRoundWritten = [.. next];
        }

        // Then the event that tells of it, last: a client woken by it reads the files already written.
        _ = _events.Append(
            at,
            kind,
            step?.Instance,
            step?.Step,
            from,
            kind is FlowChangeKind.SessionEnded ? snapshot.Status.ToString() : to,
            step?.Attempt ?? attempt,
            detail,
            // The run's session: its engine's own, counted on from the sessions the log told of as this engine opened it.
            _events.Sessions + snapshot.Session);
    }

    /// <summary>The run's state in one file, from the coordinator's snapshot.</summary>
    /// <param name="snapshot">The run whole.</param>
    public FlowFile FlowOf(FlowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return new FlowFile(
            1,
            _context.Run,
            _context.Definition.Name,
            _context.DefinitionDigest,
            _context.Inputs,
            snapshot.Status.ToString(),
            snapshot.Spent,
            snapshot.BudgetGranted,
            [.. snapshot.Steps.Select(StepRecordOf)],
            [.. snapshot.Next],
            _context.StartedAt,
            _context.StartCommit,
            _context.Branch,
            snapshot.Pause,
            snapshot.Redirects,
            snapshot.Hold,
            _context.InputCopies ? true : null,
            snapshot.StoppingSince,
            snapshot.Starting ? true : null);
    }

    /// <summary>One step's own record, from the coordinator's snapshot of it.</summary>
    /// <param name="step">The step, whole.</param>
    public FlowStepRecord StepRecordOf(FlowSnapshotStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return new FlowStepRecord(
            step.Instance,
            step.Step,
            step.Group,
            step.State.ToString(),
            step.Attempt,
            step.Visit,
            step.Answers,
            step.WaitsOn,
            step.Type,
            step.StartedAt,
            step.FinishedAt,
            step.Exit,
            step.Error,
            step.SkippedBecause,
            step.NotRunBecause,
            step.Failure is { } failure ? FlowStepRecord.NameOf(failure) : null,
            step.EndedByQuestion,
            step.Agent,
            step.Made,
            step.Question,
            step.Handoff is { } handoff ? new FlowHandoffRecord(handoff.By, handoff.Why) : null,
            step.Output?.DeepClone(),
            step.Item.IsMissing ? null : step.Item.ToNode(),
            step.Index,
            step.Iteration,
            step.Assumptions is [_, ..] assumed ? [.. assumed] : null,
            step.Handlers,
            step.HandledBy,
            step.Leftover?.DeepClone(),
            step.RaisedBy,
            step.Direction,
            step.NotRunCause?.ToString(),
            step.Issue,
            step.IssuesOwed,
            step.LeftBy,
            step.Cause is OutcomeCause.None ? null : step.Cause.ToString(),
            step.Model,
            step.Copied ? true : null,
            step.Targets,
            step.RaisedByUpdate,
            step.Told,
            step.EndedFor,
            step.PieceOf,
            step.AgainOf,
            step.Skills,
            step.Graph?.DeepClone(),
            step.AttemptBegan,
            step.EndedIn,
            step.ReportedIn,
            step.Inputs?.DeepClone().AsObject(),
            step.Decided,
            step.Measure,
            step.DrawnIn,
            step.Counted,
            step.Thread,
            step.RaisedByAttempt,
            step.Reruns,
            step.Retried,
            step.CarriesOn,
            step.InPlaceOf);
    }

    /// <summary>
    /// Where one step's own directory is: inside the agent it names with <c>in</c> or <c>of</c> - for a reason step
    /// too, where it names one - and under the run for every step that names none (<see cref="OrchestratorLayout.InstanceDirectory"/>).
    /// </summary>
    /// <param name="step">The step, whole.</param>
    public string StepDirectoryOf(FlowSnapshotStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return _layout.InstanceDirectory(step.Instance, step.Agent);
    }

    /// <inheritdoc/>
    public void Flush() => _events.Flush();

    /// <summary>
    /// Closes the run's records: its event log, every line put on the disk first and its last line whole. The close runs as
    /// a session leaves by a failure too, so it never throws a flush's failure over the one leaving - its code and its trace
    /// are the session's answer - and says it as a warning instead: the lines are the system's still, and only a power loss
    /// before they reach the disk would lose them. A session that ends in order flushed its last pass already
    /// (<see cref="Flush"/>), whose failure it heard.
    /// </summary>
    public void Dispose()
    {
        try
        {
            _events.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"the run's events written since its last pass could not be put on the disk as its records closed: {ex.Message.TrimEnd('.')}; they are written, and only a power loss before they reach the disk would lose them");
        }
        finally
        {
            _events.Dispose();
        }
    }

    /// <summary>Writes one step's own files: its output, validated, then its record, in the step's own directory.</summary>
    private void WriteStepFiles(FlowSnapshotStep step)
    {
        var directory = StepDirectoryOf(step);

        _fileSystem.CreateDirectory(directory);

        if (step.Output is not null)
        {
            JsonStateFile.Write(_fileSystem, Path.Combine(directory, OrchestratorLayout.StepOutputFileName), step.Output);
        }

        _store.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), StepRecordOf(step));

        // The handoff is spent where the record says the step holds none: the file is removed once the attempt it was
        // written for has been given it, and the record is the truth of whether it holds one.
        var handoff = Path.Combine(directory, OrchestratorLayout.HandoffFileName);

        if (step.Handoff is null && _fileSystem.KindOf(handoff) == PathKind.File)
        {
            _fileSystem.DeleteFile(handoff);
        }
    }

    /// <summary>Writes one step's handoff, in its own directory, from the coordinator's record of it.</summary>
    private void WriteHandoffFile(FlowSnapshotStep step)
    {
        if (step.Handoff is not { } handoff)
        {
            return;
        }

        var directory = StepDirectoryOf(step);

        _fileSystem.CreateDirectory(directory);
        _fileSystem.WriteAllTextAtomic(Path.Combine(directory, OrchestratorLayout.HandoffFileName), handoff.Text + "\n");
    }
}
