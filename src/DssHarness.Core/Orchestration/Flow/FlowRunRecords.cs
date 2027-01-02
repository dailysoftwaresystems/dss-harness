using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one who records a run on disk: everything the coordinator tells it, in the one order the run's law names - a
/// step's own files first (its output, its handoff where one was written, then its record, which names the handoff
/// only once the file is there), then the run's state, its steps before the facts that name them, then its status, then its pre-existing issues where
/// they changed, and the event that tells of it last, so a client woken by an event reads the files that tell of it
/// already written.
/// </summary>
public interface IFlowRecords
{
    /// <summary>
    /// Records one change of the run, whole - the run's state written in the run's own section over the state as it stands
    /// there, the run's history of the requests asked of its engine joined with what that held of it
    /// (<see cref="OrchestrationStore.WriteFlowChange"/>), so a request another command closed or took back while the session
    /// ran is kept, and carried by the records from then on. A state there that does not read
    /// refuses the session's first write; a later one writes over it, and says so.
    /// </summary>
    /// <param name="kind">What changed.</param>
    /// <param name="snapshot">The run whole, as the coordinator holds it.</param>
    /// <param name="instance">The instance the change is about, where one is.</param>
    /// <param name="from">The state the instance stood in before it, where it applies.</param>
    /// <param name="to">The state the instance stands in now, where it applies.</param>
    /// <param name="attempt">Which attempt the change tells of, where one is.</param>
    /// <param name="detail">What the change says in words, where the kinds alone cannot.</param>
    void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null);

    /// <summary>
    /// <paramref name="snapshot"/> as these records can say it now, asked before each write of it: itself - save a run every
    /// step of which has ended while an answer it was given, a step's or the run's own, is held by no whole write of its
    /// questions. The disk does not hold what ended it, so the run is said paused, with no end time, never done: in its state
    /// and its status alike, and to a reader off the engine's loop. The resume carries the answer out, or asks again, and
    /// finishes the run. The one owner of that rule; records that hold nothing back say the snapshot itself.
    /// </summary>
    /// <param name="snapshot">The run whole, as the coordinator is to write it.</param>
    FlowSnapshot Standing(FlowSnapshot snapshot) => snapshot;

    /// <summary>
    /// <paramref name="status"/>, how a run no session drives stands, as these records left it on the disk: itself, save done,
    /// which is paused while an answer of the run is held by no whole write of its questions, or its log of steps still says a
    /// step that waited on one as before it - as each write said it (<see cref="Standing(FlowSnapshot)"/>).
    /// </summary>
    /// <param name="status">How the run stands, as its engine holds it.</param>
    FlowRunStatus Standing(FlowRunStatus status) => status;

    /// <summary>
    /// Writes again what a write of the session's could not write whole and none since wrote - a full disk, a place it could
    /// not see past: a step's own files, the run's questions, its plan updates, its affected tests - each as that write had
    /// it, before the session's last record. That record says in the run's log what each step came to, and a resume takes the
    /// step's own record over the log's (<see cref="FlowResume.Load"/>), so one left behind would lose the turn it was
    /// charged, or what it assumed, and a recommendation its question never said would be sought, and paid for, again. Each is
    /// a part of its own, ordered by what each rests on, in one pass over what is owed: first every step's record that says a
    /// question the disk does not hold yet (<see cref="FlowStepRecord.Asking"/>) and carries out no answer the questions hold
    /// that the disk does not, so where that record's write is whole no question lands before the record that holds what its
    /// attempt made and where a pause step's question came from; then the run's questions; then every other step's record -
    /// one that carries out such an answer among them, whatever question it says, which is in the same write - and what else
    /// is owed, so an answer is on the disk before the record that carries it out, and a process ended between the two leaves
    /// the answer, which the resume carries out once - and where the questions' write fails again, a record that carries out
    /// an answer it held is not written, owed with it still, as one is while the session runs; what they meet is raised
    /// together.
    /// </summary>
    void WriteOwed()
    {
    }

    /// <summary>
    /// Whether what a write of <paramref name="instance"/>'s own files could not write is owed still: no write of them since
    /// was whole, <see cref="WriteOwed"/> among them. What is to follow a step's record onto the disk - the entry of a plan
    /// update the record says a telling of - waits for it. Every keeper of a run's records says it for itself: one that could
    /// not write and said nothing of it would have the entry put ahead of the record.
    /// </summary>
    /// <param name="instance">The step, by its instance id.</param>
    bool Owes(string instance);

    /// <summary>
    /// Writes <paramref name="instance"/>'s own files alone, as <paramref name="snapshot"/> has them, and no change of the
    /// run: what its attempt made is in its own record - the one a resume takes over the run's log
    /// (<see cref="FlowResume.Load"/>) - before the question it asks is on the disk, that question with it
    /// (<see cref="FlowStepRecord.Asking"/>), which a resume puts there where the process ended first. Every later record of
    /// the step that waits on the question says it too until a write of the run's questions holding it is whole, as of every
    /// question the run's records were handed (<see cref="Question"/>), so one whose write failed, at once and again before
    /// the session's last record, is never lost by the record after it. The question is handed apart from the run: no
    /// snapshot of the run carries it, so no other write - the run's log of its steps, its state - can.
    /// </summary>
    /// <param name="snapshot">The run whole, the attempt's answer read.</param>
    /// <param name="instance">The step, by its instance id.</param>
    /// <param name="asking">The question the step's attempt asks, whole and open, as the run's log of questions is to hold it.</param>
    void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
    {
    }

    /// <summary>
    /// Records the run's questions and answers, handed on whole and by value, in the run's own log of them, a line of those
    /// that changed (<see cref="OrchestrationStore.WriteFlowQuestions"/>): written before the step's own record
    /// and before the event, for a client woken by either reads what was asked already on disk.
    /// </summary>
    /// <param name="questions">Every question the run raised, in the order raised, with every answer each was given.</param>
    /// <param name="refused">Every answer handed over through the inbox that the run did not take, in the order refused; null where none was.</param>
    void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused);

    /// <summary>
    /// Records the run's plan updates, handed on whole and by value, in the run's own log of them, a line of those that
    /// changed (<see cref="OrchestrationStore.WriteFlowUpdates"/>) - written before anything the update changes, as
    /// a question is, so a session that meets the change again reads what became of it already on disk.
    /// </summary>
    /// <param name="updates">Every plan update the run has taken, in the order taken, with what raised it and where it stands.</param>
    void Updates(FlowUpdatesFile updates);

    /// <summary>Writes a fix plan a question was answered with whole, among the run's own plans (<see cref="OrchestratorLayout.FixPlanFile"/>): before the question's record names it.</summary>
    /// <param name="name">The file's name.</param>
    /// <param name="plan">What it holds.</param>
    void FixPlan(string name, string plan)
    {
    }

    /// <summary>
    /// Records the run's affected tests, handed on whole and by value, in the run's own log of them, a line of what changed
    /// (<see cref="OrchestrationStore.WriteAffectedTests"/>) - written before the legs of the step whose units changed it run,
    /// so a pause, a stop or a crash after it loses no unit the run found.
    /// </summary>
    /// <param name="ids">The run's instances, as the engine holds them: each entry's work item is held to one's own instance among them.</param>
    /// <param name="entries">Each key's units, in the order each key was first written.</param>
    /// <param name="unknownsSaid">Every why the record has said which tests an entry selects is not known, for the run's whole life (<see cref="FlowAffectedTestsFile.UnknownsSaid"/>).</param>
    void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid);

    /// <summary>
    /// The name the run gives the next agent it makes - the one owner of the rule: the one that follows every name among
    /// <paramref name="names"/> - each its steps' records hold or the session gave - and every name the run's agents'
    /// directory holds, an agent's directory or a link at an agent's name alike, read under the orchestrator's own lock by
    /// the one listing of a run's agents (<see cref="OrchestratorLayout.AgentPlacesIn"/>) and taken among them: the names are
    /// listed once, for the session's first name, and after it only what stands at the next name is asked, as every reader of
    /// one agent asks it (<see cref="OrchestratorLayout.AgentPlaceAt"/>). A link at the agents' directory itself, or at the
    /// name it would give, refuses the naming, so no agent is ever made through it. A run held in memory alone has no
    /// directory, and reckons by the names it gave.
    /// </summary>
    /// <param name="names">Every name the run's steps hold and every name the session gave, the one given taken with them.</param>
    /// <exception cref="HarnessException">
    /// A link stands at the agents' directory or at the name it would give (<see cref="HarnessExit.Refused"/>), naming it and
    /// where it leads, nothing made through it; or what stands there could not be told, in that failure's code.
    /// </exception>
    string NameAgent(OrchestrationRules.AgentNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Give();
    }

    /// <summary>
    /// Records what one turn of an attempt under way spent, as the engine charged it: one line of the run's log of them
    /// (<see cref="FlowSpendLog"/>), on the disk before this returns, and nothing else of the run - its state and the step's
    /// record say it with the next change of either. A run held in memory alone keeps none.
    /// </summary>
    /// <param name="instance">The visit that holds the attempt, by its instance id.</param>
    /// <param name="attempt">The attempt.</param>
    /// <param name="turn">What the turn spent.</param>
    void Spent(string instance, int attempt, FlowTurnSpend turn)
    {
    }

    /// <summary>
    /// Ends a pass of the run's records: its plan, <c>workflow-plan.jsonl</c>, and its status, <c>workflow.json</c>, written of
    /// the newest change where they differ from the ones last written, and every line of the run's events written since the last flush put on the disk
    /// (<see cref="FlowEventLog.Flush"/>). The engine asks it once per pass, as the pass ends - before it waits on anything - and as its session ends, however it
    /// ends, so an end of the engine's process loses no line and a power loss what the last pass had not put on the disk,
    /// never a line before it (<see cref="FlowEventLog"/> says where a file system can cost more). A run held in memory
    /// alone has nothing to flush.
    /// </summary>
    void Flush()
    {
    }

    /// <summary>
    /// Writes what the engine stands on once a stop or a pause is asked of its start under way over the run's state, at once
    /// and outside any hold of the start's (<see cref="FlowStartsStanding.On(FlowState)"/>), in the run's own section where
    /// every write of the state is made (<see cref="OrchestrationStore.Rewrite"/>) - a request handed to the session, by its claim or
    /// taken by its poll, that the standing serves marked as stood on in the same write (<see cref="FlowHanded.StoodOn"/>),
    /// handed on still until the write that ends the start says the engine acted on it
    /// (<see cref="FlowRequestsHeld.WentOn"/>), so the state never says it acted on before it is: from then on the start
    /// refuses an answer handed to
    /// it to a question owing the recommendation it would have sought, so every reader is to name the step the engine takes
    /// for it - never the answer taken as the start seeks it, nor what the session before left the state saying. Nothing
    /// else of the state changes: what cannot be written for a failure no place made (<see cref="KnownCauses.Unplaced"/>) is
    /// said, and the session's next write says the standing; a place the walk could not see past, or a refusal carrying one,
    /// is raised, never said as a write that failed - to the engine, which never throws it at whoever asked the stop or the
    /// pause, an interrupt's handler or the poller, but keeps it as a place its session's way out met, said after the end
    /// the ask brings (<c>FlowCoordinator.TakeTheStartsStandingAsAsked</c>); met as the engine's own loop takes the
    /// standing, it ends the session where it stands, answered as a refusal met inside it. A run held in memory alone has no
    /// state to write it over.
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
    /// Puts back what the run's state and its questions said before <see cref="Stand"/> wrote over them - the run's standing,
    /// the stop and the pause the session before left, and each recommendation it left sought - where the start that took the
    /// standing never went on, refused or ended before its hold was made, in the run's own section
    /// (<see cref="OrchestrationStore.Rewrite"/>): a start that never goes on writes nothing of itself - a run given back done
    /// closing what the poll took of it meanwhile, said (<see cref="FlowRequestsHeld.Ended"/>). Nothing of a file the session wrote since, which is then its own,
    /// nor where no standing was written. The request handed to the session that the start stood on was never acted on, and
    /// the state holds it handed on as it did all along (<see cref="FlowHanded.StoodOn"/>): only the mark is taken off
    /// (<see cref="FlowRequestsHeld.LetStand"/>), so there is nothing to give back that a failed write could lose - whatever
    /// fails here, or an engine that died before it, the run's next claim takes it up. Where the run's state is not there any
    /// more, removed while the session owned the run, there is nothing to put back either: what was handed to the session
    /// stays these records', which hand it to the run's letting go as they close - the one that asks it again
    /// (<see cref="FlowRunOwner.Release"/>). What cannot be put back for a failure no place made is said; a place the walk
    /// could not see past, or a refusal carrying one, is raised - once both files are seen to, whatever the state met, what
    /// the questions met beside it (<see cref="KnownCauses.BesideFailure"/>) - for the engine to say beside what ended the
    /// start, which it never hides. A run held in memory alone has nothing to put back.
    /// </summary>
    void Unstand()
    {
    }

    /// <summary>
    /// The engine's poll's take of what <c>stop.json</c> asks, as durable as the claim's: inside the run's own section, the
    /// request written into the run's state as handed to this engine (<see cref="FlowState.Handed"/>, joined with one handed
    /// before, the stronger kept), in one write, and only then removed from <c>stop.json</c> - so it is never held in the
    /// process alone, and an engine that ends before it acts on it leaves it handed, for the run's next claim to take up and
    /// say. One that what the session's start stands on serves already is stood on in the same write
    /// (<see cref="FlowRequestsHeld.StoodOnBy"/>). Every write after it carries it until one says the engine acted on it
    /// (<see cref="FlowRequestsHeld.WentOn"/>). It is
    /// weighed against the run as its state stands (<see cref="FlowTaken"/>): a run that is done - its session ended so, or a
    /// session that drives the done run on - closes it (<see cref="FlowState.Closed"/>), for a done run is never paused or
    /// stopped by a request; and taken once the session has ended, an end that serves it - stopped, or paused at least as far
    /// as it asks - acted on it already; either way it is handed on to no session, and written as the copy of one that asks
    /// nothing before the file loses it (<see cref="FlowState.Acted"/>). A run whose state is not written yet leaves the
    /// request in <c>stop.json</c> for a later poll, and a run held in memory alone takes none. A failure to read it or to
    /// write the state is raised, the request left where it is. One that holds in the state is the engine's from then on,
    /// whether <c>stop.json</c> loses it or not: the state names what the file held (<see cref="FlowHanded.Unremoved"/>), a
    /// removal that fails is handed back beside it, and the next poll - or, where no session follows, the run's next claim,
    /// or <c>stop-orchestrator --now</c> - that reads the same request there again removes it without taking it a second time,
    /// as it removes the copy of one another command closed or took back in the run's state, which the poll weighs it against
    /// in its section, whether the session's records met that closure before or not.
    /// </summary>
    /// <param name="engine">The session's owner, as its claim wrote it.</param>
    /// <returns>What was taken and what the take made of it - null where nothing was - and the failure of its removal from <c>stop.json</c>, null where none failed.</returns>
    (FlowTake? Taken, Exception? Unremoved) Hand(RunOwner engine) => (null, null);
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
public sealed record FlowRunContext(
    string Run,
    WorkflowDefinition Definition,
    string DefinitionDigest,
    IReadOnlyDictionary<string, string> Inputs,
    string? StartCommit,
    string? Branch,
    DateTimeOffset StartedAt)
{
    /// <summary>What a run is, from the definition it runs: its digest is of the definition as this build freezes it.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The definition, as it was read.</param>
    /// <param name="inputs">The values the run was started with, by input name.</param>
    /// <param name="startCommit">The commit the run started from; null where it started beside the tree's history.</param>
    /// <param name="branch">The branch the run started on.</param>
    /// <param name="startedAt">When the run began.</param>
    public static FlowRunContext Of(string run, WorkflowDefinition definition, IReadOnlyDictionary<string, string>? inputs = null, string? startCommit = null, string? branch = null, DateTimeOffset? startedAt = null)
        => new(
            run,
            definition ?? throw new ArgumentNullException(nameof(definition)),
            DigestOf(definition),
            inputs ?? new Dictionary<string, string>(),
            startCommit,
            branch,
            startedAt ?? DateTimeOffset.UtcNow);

    /// <summary>
    /// What a run is as a resume takes it up: everything its state says of it - the digest it began with,
    /// kept as the record of it and never worked out again, its values, its commit and branch, and when it began - with the definition it froze.
    /// </summary>
    /// <param name="definition">The definition as it ran, read from <c>definition.json</c>.</param>
    /// <param name="file">The run's state whole.</param>
    public static FlowRunContext Resumed(WorkflowDefinition definition, FlowFile file)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(file);

        return new(file.Run, definition, file.DefinitionDigest, file.Inputs, file.StartCommit, file.Branch, file.StartedAt);
    }

    /// <summary>
    /// The SHA-256 of <paramref name="definition"/> as this build freezes it: the digest a run begins with, and the one
    /// a resume compares what the repository's entry and the run's frozen definition say by, each digested by this build
    /// (<see cref="FlowResume.RefuseAChangedDefinition"/>). Where the file was read from is no part of what the definition
    /// says: the same entry read at another path - the checkout moved - digests the same; nor are the files it was read from, as
    /// they were written (<see cref="WorkflowDefinition.FilesRead"/>).
    /// </summary>
    /// <param name="definition">The definition.</param>
    public static string DigestOf(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        // Of the definition step by step, as definition.json holds it (FrozenSteps): each step at one depth, so the text
        // digested grows with the steps alone, streamed into the hash and never held whole.
        return FileContentHash.Of(digesting => JsonSerializer.Serialize(digesting, FrozenSteps.Of(definition with { Path = string.Empty, FilesRead = null }), Frozen));
    }

    /// <summary>
    /// How a definition is frozen for its digest: as <c>definition.json</c> holds it, at any depth - a schema a step holds
    /// inline may nest past what the serializer writes by default, and a digest is never refused for depth alone.
    /// </summary>
    private static readonly JsonSerializerOptions Frozen = JsonDepth.Serializer(JsonStateFile.Options);
}

/// <summary>
/// Writes a run's status, <c>workflow.json</c>, and its plan, <c>workflow-plan.jsonl</c>, alone. The status atomically and
/// whole, from the run's context and the coordinator's snapshot: the run's own status, its times, <c>progress</c> and
/// <c>waitingOn</c>, of one size whatever the run. The plan as a log of what turned (<see cref="WorkflowPlan"/>): every step
/// of the definition as the first write of a session finds the log (<see cref="FlowInstanceState.NotStarted"/> before
/// anything runs), then, at each write after, the entry of each place whose counts turned since the plan last written and of
/// no other (<see cref="FlowPlan.TurnedSince"/>) - so a pass costs what it turned, never the definition's size, and never an
/// instance. The statuses as the engine's identifiers, UTC <c>yyyy-MM-dd HH:mm:ss</c> times with <see langword="null"/> kept.
/// Nothing else writes either file, and neither holds a prompt, an output, a path outside the run or a secret: what they say
/// is safe to show to anyone who may see the run.
/// </summary>
public sealed class WorkflowStatusWriter
{
    private readonly OrchestrationStore _store;
    private readonly OrchestratorLayout _layout;
    private readonly FlowRunContext _context;

    /// <summary>What the status this writer last wrote says but its time; null before it wrote one.</summary>
    private Said? _written;

    /// <summary>Every place of the definition, by its number: looked up once, as the session's first plan is written.</summary>
    private IReadOnlyList<FlowScope.Placed>? _places;

    /// <summary>The plan this writer last wrote, and the counts it was made of; null before it wrote one.</summary>
    private (FlowPlan Counts, WorkflowPlan Plan)? _plan;

    /// <summary>Writes the status of <paramref name="context"/>'s run, kept as <paramref name="layout"/> spells it.</summary>
    /// <param name="store">Writes the files.</param>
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

    /// <summary>
    /// Writes the run's plan and then its status from <paramref name="snapshot"/>, stamped <paramref name="at"/>: the plan where
    /// a count of it turned since the plan last written (<see cref="FlowStepTally.Plan"/>), the entry of each place that
    /// turned alone; the status, whole, where anything but its time differs from what this writer last wrote - the run's
    /// status, its end, its progress or what it waits on. A pass that changed none of it writes nothing.
    /// </summary>
    /// <param name="snapshot">The run whole, as the coordinator holds it.</param>
    /// <param name="at">When this status was written.</param>
    public void Write(FlowSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        WritePlan(snapshot.Plan, at);

        var said = new Said(snapshot.Status, snapshot.EndedAt, snapshot.Progress, WaitingOf(snapshot));

        if (said.Equals(_written))
        {
            return;
        }

        _store.WriteWorkflowStatus(_layout, StatusOf(_context, snapshot, at));
        _written = said;
    }

    /// <summary>
    /// Writes the run's plan alone from <paramref name="snapshot"/>, as <see cref="Write"/> does before the status: where a
    /// count of it turned since the plan last written, the entry of each place that turned alone - every place at this
    /// writer's first.
    /// </summary>
    /// <param name="snapshot">The run whole, as the coordinator holds it.</param>
    /// <param name="at">When the plan was written.</param>
    public void WritePlan(FlowSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        WritePlan(snapshot.Plan, at);
    }

    /// <summary>The run's status, as <paramref name="snapshot"/> says it and <paramref name="context"/> names it.</summary>
    /// <param name="context">What the run is.</param>
    /// <param name="snapshot">The run whole.</param>
    /// <param name="at">When this status was written.</param>
    public static WorkflowStatus StatusOf(FlowRunContext context, FlowSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(snapshot);

        return new WorkflowStatus(
            WorkflowStatus.CurrentSchema,
            context.Run,
            context.Definition.Name,
            snapshot.Status.ToString(),
            context.StartedAt,
            at,
            snapshot.EndedAt,
            snapshot.Progress,
            WaitingOf(snapshot));
    }

    /// <summary>
    /// The run's plan whole, as <paramref name="snapshot"/> counts it: every place of <paramref name="context"/>'s definition, in
    /// the order of their numbers, each from its counts - what a session's first write of the plan holds the log to.
    /// </summary>
    /// <param name="context">What the run is.</param>
    /// <param name="snapshot">The run whole.</param>
    /// <param name="at">When the plan was written.</param>
    public static WorkflowPlan PlanOf(FlowRunContext context, FlowSnapshot snapshot, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(snapshot);

        return PlanOf(context, FlowScope.Of(context.Definition).All, snapshot.Plan, at);
    }

    /// <summary>
    /// The plan's entry of <paramref name="placed"/>, made of its counts: its number, its name, where it is declared - as many
    /// entries back as <c>definition.json</c> says it - whether it is a recovery's own place, and what its instances together say.
    /// </summary>
    /// <param name="placed">The place.</param>
    /// <param name="counts">Its instances, counted.</param>
    internal static WorkflowPlanStep EntryOf(FlowScope.Placed placed, FlowPlaceCounts counts)
    {
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(counts);

        return new WorkflowPlanStep(
            placed.Index,
            placed.Name,
            placed.Parent is { } parent ? placed.Index - parent.Index : null,
            placed.IsRecovery ? FlowScope.Recovery : null,
            counts.Status,
            counts.FirstStart,
            counts.Finished,
            counts.Seconds,
            counts.Instances);
    }

    /// <summary>Every place of <paramref name="places"/>, in their order, each from what <paramref name="counts"/> holds at it.</summary>
    private static WorkflowPlan PlanOf(FlowRunContext context, IReadOnlyList<FlowScope.Placed> places, FlowPlan counts, DateTimeOffset at)
        => WorkflowPlan.Begun(context.Run).Put([.. Work.Each(places).Select(placed => EntryOf(placed, counts.At(placed.Index)))], at);

    /// <summary>
    /// Writes the plan <paramref name="counts"/> says where it turned since the plan this writer last wrote: the whole plan
    /// at the writer's first - the log holds the run to it at the cost of the definition, once a session - and after it the
    /// entry of each place that turned, at the cost of those alone; an entry that says what the one written says is not
    /// written again. Taken as written only once the store wrote it, so a write that failed is made again by the next.
    /// </summary>
    private void WritePlan(FlowPlan counts, DateTimeOffset at)
    {
        if (_plan is { } written && ReferenceEquals(written.Counts, counts))
        {
            return;
        }

        var places = _places ??= FlowScope.Of(_context.Definition).All;
        WorkflowPlan plan;

        if (_plan is not { } before)
        {
            plan = PlanOf(_context, places, counts, at);
        }
        else
        {
            List<WorkflowPlanStep> turned = [];

            foreach (var place in Work.Each(counts.TurnedSince(before.Counts)))
            {
                var entry = EntryOf(places[place], counts.At(place));

                if (!Equals(entry, before.Plan.Steps[place]))
                {
                    turned.Add(entry);
                }
            }

            if (turned.Count == 0)
            {
                _plan = (counts, before.Plan);
                return;
            }

            plan = before.Plan.Put(turned, at);
        }

        _store.WriteWorkflowPlan(_layout, plan);
        _plan = (counts, plan);
    }

    /// <summary>
    /// What the run waits on: the safe pause while it records, or that ended its session, then how many questions are open - never
    /// each, which would grow the file, and every write of it, with them: their ids are in <c>questions.jsonl</c> and in what lists
    /// them; null where nothing.
    /// </summary>
    private static IReadOnlyList<string>? WaitingOf(FlowSnapshot snapshot)
    {
        var on = new List<string>(2);

        if (snapshot.Pause is { } pause && (pause.CompletedAt is null || snapshot.Status is FlowRunStatus.Paused))
        {
            on.Add($"safe pause ({pause.Cause})");
        }

        if (snapshot.WaitingOn.Count > 0)
        {
            on.Add($"{snapshot.WaitingOn.Count.ToString(CultureInfo.InvariantCulture)} open question{(snapshot.WaitingOn.Count == 1 ? string.Empty : "s")}");
        }

        return on.Count == 0 ? null : on;
    }

    /// <summary>What a status says but its time.</summary>
    private sealed record Said(FlowRunStatus Status, DateTimeOffset? EndedAt, WorkflowProgress Progress, IReadOnlyList<string>? WaitingOn)
    {
        public bool Equals(Said? other)
            => other is not null
                && Status == other.Status
                && EndedAt == other.EndedAt
                && Progress == other.Progress
                && (WaitingOn ?? []).SequenceEqual(other.WaitingOn ?? [], StringComparer.Ordinal);

        public override int GetHashCode() => HashCode.Combine(Status, EndedAt, Progress);
    }
}

/// <summary>
/// The run's records on disk, as the coordinator hands them to it: each step's directory where the rule puts it - a
/// step that names an agent with <c>in</c> or <c>of</c> inside that agent's, every other under the run - the line the run's
/// steps changed by, the run's facts, which name that line, its issues, and its events, in that order; and its plan and its
/// status, <c>workflow-plan.jsonl</c> and <c>workflow.json</c>, as each pass ends (<see cref="Flush"/>), where they differ from
/// the ones last written. State files are
/// the truth; the events are history, and they are written last.
/// </summary>
/// <remarks>
/// A reason step that started has an agent - the one its <c>in</c> or <c>of</c> names, or the engine's own read-only agent
/// made for it, named as it starts - so its directory is inside that agent's. Before its agent is named, and for good where
/// it ended before that - skipped, or never run - its record is under the run, as a step's that no agent owns is, with none
/// of a reason step's own files: its handoff, its log of tellings, the policy it started under are each written only once it
/// started.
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
    private readonly FlowEventLog _events;

    /// <summary>What the turns of the attempts under way spend, a line for each as it is charged.</summary>
    private readonly FlowSpendLog _spend;

    /// <summary>The newest change written whose status is not yet: written as the pass ends (<see cref="Flush"/>); null where none is owed.</summary>
    private FlowSnapshot? _owed;

    /// <summary>The log of the run's steps, which this session alone writes from its first change on.</summary>
    private readonly FlowStepsLog _steps;

    /// <summary>The run as the last write of its state said it, which the next says what differs from, and how many bytes of the log said it; null before the session's first, which is held to what the log holds.</summary>
    private (FlowSnapshot Snapshot, long Through)? _written;

    /// <summary>The numbers of the origins the run's own lines of its step log say (<see cref="FlowStepsLine.Origins"/>), as of <see cref="_written"/>.</summary>
    private readonly HashSet<long> _originsSaid = [];

    /// <summary>The numbers the line last made finds said or says itself, which <see cref="_originsSaid"/> takes once the line is the run's.</summary>
    private IReadOnlyList<long> _originsSaying = [];

    /// <summary>
    /// The steps the run's log of steps says as an earlier write said them, by instance id, as of <see cref="_written"/>, each
    /// as the log says it - null where it says none: each was changed since while its own record waited on the run's questions
    /// (<see cref="CarriesOutAnUnwrittenAnswer"/>), and stands here, looked at by no line that does not put it, until it is put:
    /// as it changes so that it waits no more, or by the first line made once no write of the questions is owed, which puts
    /// every one of them whole and empties this. The run's status and its plan count each as it stands here
    /// (<see cref="AsTheDiskSays"/>).
    /// </summary>
    private ImmutableDictionary<string, FlowSnapshotStep?> _behind = NoneBehind;

    /// <summary>The steps the line last made leaves said behind, which <see cref="_behind"/> takes once the line is the run's.</summary>
    private ImmutableDictionary<string, FlowSnapshotStep?> _behindSaying = NoneBehind;

    /// <summary>No step, as <see cref="_behind"/> says none.</summary>
    private static readonly ImmutableDictionary<string, FlowSnapshotStep?> NoneBehind = ImmutableDictionary.Create<string, FlowSnapshotStep?>(StringComparer.Ordinal);

    /// <summary>The issues last written, as the engine held them: a change whose snapshot holds that very list looks at no file for it. Null before the session's first write, which is held to what the run's record says.</summary>
    private IReadOnlyList<PreExistingIssue>? _issuesWritten;

    /// <summary>The next round's issues last written, as the issues are.</summary>
    private IReadOnlyList<FlowNextIssue>? _nextRoundWritten;

    /// <summary>
    /// What the run's state said of the run - its standing, its stop and its pause - before a start's standing was first written over it
    /// (<see cref="IFlowRecords.Stand"/>), for a start that never goes on to put back (<see cref="IFlowRecords.Unstand"/>); null
    /// where none was written, and once the session writes the state, which is then its own.
    /// </summary>
    private (string Status, DateTimeOffset? StoppingSince, FlowPauseRecord? Pause)? _beforeTheStanding;

    /// <summary>
    /// Each recommendation the session before left sought, by question, as the run's questions held it before a start's
    /// standing deferred it (<see cref="IFlowRecords.Stand"/>), for a start that never goes on to put back; emptied once the
    /// session writes its questions, which are then its own.
    /// </summary>
    private readonly Dictionary<string, FlowRecommendation?> _soughtBeforeTheStanding = new(StringComparer.Ordinal);

    /// <summary>
    /// How far each step's log of tellings reads as these records last wrote it (<see cref="KeepTheTellings"/>), by instance
    /// id: where its next lines are appended, and what its record names. A step these records have not written its log of
    /// goes on from where its record named as the session took the run up (<see cref="FlowSnapshotStep.ToldKept"/>).
    /// </summary>
    private readonly Dictionary<string, FlowStepToldKept> _toldKept = new(StringComparer.Ordinal);

    /// <summary>
    /// What a write of these could not write whole (<see cref="Keep"/>), by what is written - a step's instance id, or a file
    /// of the run's - and that write, to be made again before the session's last record (<see cref="IFlowRecords.WriteOwed"/>);
    /// none of what a later write wrote.
    /// </summary>
    private readonly Dictionary<string, Action> _unwritten = new(StringComparer.Ordinal);

    /// <summary>
    /// Each question the run's records were handed that no whole write of the run's log of questions holds yet, by its id, as
    /// it was last handed: a step's attempt's, as the step's record that says it is written (<see cref="IFlowRecords.StepAnswered"/>),
    /// and every question of a write of that log that failed (<see cref="IFlowRecords.Question"/>) - the engine's own on a
    /// step that is not running among them, a failure's, a fold's, a bound's, a redirect's - all let go as a write of that log
    /// is whole, at once or made again (<see cref="IFlowRecords.WriteOwed"/>). Until then every record of a step that waits on
    /// one says it too (<see cref="FlowStepRecord.Asking"/>): the one owner of the rule that no record of a step on the disk
    /// waits on a question the disk holds nowhere, whichever write failed.
    /// </summary>
    private readonly Dictionary<string, FlowQuestionEntry> _questionsUnwritten = new(StringComparer.Ordinal);

    /// <summary>
    /// Each answer a write of the run's log of questions was handed that no whole write of it holds yet - a question of a step
    /// handed answered or withdrawn, which the last whole write did not hold so - by the step it is about, until a write of that
    /// log is whole: a record of the step that moved on from it carries it out, and waits for it (<see cref="CarriesOutAnUnwrittenAnswer"/>).
    /// </summary>
    private readonly Dictionary<string, HashSet<string>> _answersUnwritten = new(StringComparer.Ordinal);

    /// <summary>
    /// The id of every question of the run handed answered or withdrawn that no whole write of its log of questions holds so,
    /// whoever raised it - the run's own, its budget's, among them, which is of no step (<see cref="_answersUnwritten"/>) -
    /// until a write of that log is whole.
    /// </summary>
    private readonly HashSet<string> _answersOwed = new(StringComparer.Ordinal);

    /// <summary>What the last write of the run's log of questions that failed met, which a record waiting for it raises; null once a write of it is whole.</summary>
    private Exception? _questionsFailed;

    /// <summary>Each step whose own files are owed (<see cref="_unwritten"/>), by its instance id: the step as that write had it, and the question its attempt asks there.</summary>
    private readonly Dictionary<string, (FlowSnapshotStep Step, FlowQuestionEntry? Asks)> _owedSteps = new(StringComparer.Ordinal);

    /// <summary>
    /// The questions the last whole write of the run's log of them held; before the session's first, null until a write of
    /// them fails, which reads what the session before left there (<see cref="QuestionsLeft"/>).
    /// </summary>
    private RecordEntries<FlowQuestionEntry>? _questionsWhole;

    /// <summary>The run's affected tests as the last write of them was handed them, whole or not; null before the session's first.</summary>
    private RecordEntries<FlowAffectedTests>? _affectedTried;

    /// <summary>
    /// Each entry of the run's affected tests a step kept that no whole write of them holds yet, by the step and by its key, as
    /// the step kept it (<see cref="KeepingOf"/>): one another step kept over since among them, whose own record may not say it yet.
    /// </summary>
    private readonly Dictionary<string, Dictionary<string, FlowAffectedTests>> _affectedUnwritten = new(StringComparer.Ordinal);

    /// <summary>
    /// The questions the last write of the run's log of them was handed, whole or not; null before the session's first: a
    /// write that fails holds unwritten only what changed since, so it costs the changes alone.
    /// </summary>
    private RecordEntries<FlowQuestionEntry>? _questionsTried;

    /// <summary>
    /// What the last change's write met where the run's state was not written whole by it - its own write, or one before it in
    /// the change, failed - and none since was: what a write that rests on the state waits for (<see cref="WaitForTheState"/>);
    /// null while the state on disk says every change.
    /// </summary>
    private Exception? _stateFailed;

    /// <summary>
    /// How many redirects each handler owes by the last state written a record asked of (<see cref="SaysMoreOfARedirect"/>), and
    /// those that state says are owed: brought on by what turned since as the next record asks.
    /// </summary>
    private readonly Dictionary<string, int> _owing = new(StringComparer.Ordinal);
    private RecordEntries<FlowRedirectRecord> _owingOf = RecordEntries<FlowRedirectRecord>.None();
    private FlowSnapshot? _owingIn;

    /// <summary>The question each step's own record on the disk holds, open, for the run's log of them may lack it (<see cref="FlowStepRecord.Asking"/>), by the step's instance id.</summary>
    private readonly Dictionary<string, string> _askedOnRecord = new(StringComparer.Ordinal);

    /// <summary>Whether a write waits for the state (<see cref="WaitForTheState"/>): what is owed is written again as soon as a write of the state is whole.</summary>
    private bool _waitsForTheState;

    /// <summary>Whether the run's questions wait for the state: a write of them handed, while the state is owed, a question let go of its redirect (<see cref="LetsGoOfARedirect"/>).</summary>
    private bool _questionsWait;

    /// <summary>Whether the run's plan updates wait for the state: a write of them handed, while the state is owed, an entry that says what the state is to hold (<see cref="SaysWhatTheStateHolds"/>).</summary>
    private bool _updatesWait;

    /// <summary>Each plan update a write of them that failed was the first to hold, by its id, until one is whole: the visit it raised is on no disk before its entry (<see cref="CarriesOutAnUnwrittenAnswer"/>).</summary>
    private readonly HashSet<string> _updatesUnwritten = new(StringComparer.Ordinal);

    /// <summary>What the last write of the run's plan updates that failed met; null once a write of them is whole.</summary>
    private Exception? _updatesFailed;

    /// <summary>The plan updates the last write of them was handed, whole or not; null before the session's first.</summary>
    private FlowUpdatesFile? _updatesTried;

    /// <summary>
    /// The question each redirect the run was last handed owing asked last that the disk was not without, by the redirect's id:
    /// what the state says of it while the answer to that question, or the question it asks after it, is on no disk
    /// (<see cref="RedirectsOf"/>). Forgotten as the run owes that redirect no more.
    /// </summary>
    private readonly Dictionary<string, string> _redirectsAsked = new(StringComparer.Ordinal);

    /// <summary>
    /// The redirects the state is not to say as the run holds them, or that ask a question no whole write holds, by id: the ones
    /// alone the next write looks at beside those that turned (<see cref="RedirectsOf"/>).
    /// </summary>
    private readonly SortedSet<string> _redirectsWatched = new(StringComparer.Ordinal);

    /// <summary>The redirects the run owed as the last write, whole or not, was handed them, and as that write was to say them.</summary>
    private RecordEntries<FlowRedirectRecord> _redirectsHanded = RecordEntries<FlowRedirectRecord>.None();
    private RecordEntries<FlowRedirectRecord> _redirectsSaying = RecordEntries<FlowRedirectRecord>.None();

    /// <summary>The redirects the last whole write of the state said the run owes.</summary>
    private RecordEntries<FlowRedirectRecord> _redirectsSaid = RecordEntries<FlowRedirectRecord>.None();

    /// <summary>Each step whose handoff a write that failed was to write, by instance id: the step's next write writes it, so a record never names a handoff whose file was not written.</summary>
    private readonly HashSet<string> _handoffsOwed = new(StringComparer.Ordinal);

    /// <summary>Whether the run's agent directories were listed for the session's first name (<see cref="IFlowRecords.NameAgent"/>).</summary>
    private bool _agentsListed;

    /// <summary>
    /// What the run's state holds of the requests asked of its engine (<see cref="FlowRequestsHeld"/>), as the session's claim
    /// left it and every step of the session since moved it - by the one owner of the rule, never a copy of it: the pause or
    /// the stop handed to the session (<see cref="FlowState.Handed"/>) - by its claim, or by its engine's poll
    /// (<see cref="IFlowRecords.Hand"/>) - until the engine acts on it; the copy <c>stop.json</c> may hold of requests acted on
    /// (<see cref="FlowState.Acted"/>) until the file is known to have lost it; the requests a done end closed
    /// (<see cref="FlowState.Closed"/>); and the ones <c>stop-orchestrator --now</c> took back (<see cref="FlowState.TakenBack"/>)
    /// - each carried by every write of the state, the last two joined with what the state on disk holds of them at every
    /// write these records make of it, whole or in part (<see cref="Rewrite"/>, <see cref="FlowRequestsHeld.Over"/>). What a
    /// write of the run says of them (<see cref="IFlowRecords.Write"/>) - acted on, closed, or that the session's start went
    /// on or the session ended (<see cref="_wentOn"/>, <see cref="_ended"/>) - and what a poll takes
    /// (<see cref="IFlowRecords.Hand"/>), they hold only once it is written: a write that failed leaves them as the state on
    /// disk is, so what stands there is never counted acted on, closed or taken by the session alone. The standing a start
    /// takes and the mark of it (<see cref="_standing"/>, <see cref="IFlowRecords.Stand"/>) are held from the ask on, and let
    /// go as the start is given back, whether or not the state could be told: the engine stands on what it was asked either way.
    /// </summary>
    private FlowRequestsHeld _held;

    /// <summary>
    /// What the session's start stands on (<see cref="IFlowRecords.Stand"/>), which a request the engine's poll takes while it
    /// does is stood on by too (<see cref="FlowRequestsHeld.StoodOnBy"/>); null where it stands on nothing, and once the state
    /// says the start over, or the start never went on.
    /// </summary>
    private FlowStartsStanding? _standing;

    /// <summary>
    /// Whether the session's start went on: its own end is written (<see cref="FlowChangeKind.StartEnded"/>), or its
    /// session's (<see cref="FlowChangeKind.SessionEnded"/>), which only a start that went on writes - so what a write says
    /// the engine stands on it acts on (<see cref="FlowRequestsHeld.WentOn"/>). False before, for a start that never goes on
    /// acts on nothing, and once the session has ended, for the next one's start.
    /// </summary>
    private bool _wentOn;

    /// <summary>
    /// The run as the session's end left it (<see cref="FlowChangeKind.SessionEnded"/>), which a poll after it weighs what it
    /// takes against; null while the session runs, and where the state could not be told its end, which then serves nothing.
    /// </summary>
    private FlowSnapshot? _ended;

    /// <summary>Told, once the records are closed, of the requests they hold and of what their close met that is no failure no place made - a place or a defect; null for no one.</summary>
    private readonly Action<FlowRequestsHeld, Exception?>? _closing;

    /// <summary>
    /// The request the run's state hands on to this session (<see cref="FlowState.Handed"/>), as these records hold it - what
    /// its engine has still to act on; null where none is, or where a write of the session's closed or acted on it since.
    /// </summary>
    public FlowHanded? Handed => _held.Handed;

    /// <summary>One writer of the run's status, and of nothing else.</summary>
    public WorkflowStatusWriter Status => _status;

    /// <summary>
    /// Opens the run's records: the run's directory, its temp and its artifacts, and its event log, once for every
    /// change this session appends to - the log of its steps at the first of them (<see cref="FlowStepsLog"/>).
    /// At the run's start - where its state is not on disk yet - the definition is frozen and the run's
    /// issues and questions are created empty; a resume creates none of them, for a resume that found one missing has
    /// been refused already by name, never handed an empty one in its place: the definition by the session's one read of it
    /// after its claim (<see cref="FlowService"/>'s resume, handing it to the take-up), its questions, issues and affected
    /// tests by the take-up (<see cref="FlowResume.Load"/>).
    /// </summary>
    /// <param name="fileSystem">Writes the files.</param>
    /// <param name="store">Writes the records, strictly.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="context">What the run is.</param>
    /// <param name="clock">When each record is written.</param>
    /// <param name="warn">Says what the records' close could not do, as a warning; nothing says it where none is given.</param>
    /// <param name="held">
    /// What the run's state holds of the requests asked of its engine as the session's claim left it
    /// (<see cref="FlowRunClaimed.Held"/>): the request handed on, which the records carry until the engine acts on it, the
    /// copy of ones acted on, the ones closed and the ones <c>stop-orchestrator --now</c> took back - each carried by every
    /// write; null where none is held.
    /// </param>
    /// <param name="closing">
    /// Told, once the records are closed, of the requests they hold: the one handed to the session, which its engine never acted on -
    /// what the session's letting go answers it left where it cannot read the state back, and asks again where the state is
    /// not there (<see cref="FlowRunOwner.Release"/>) - and the ones a done end closed, the claim's own among them, which the
    /// session's answer says closed (<see cref="FlowRunLeaving"/>); and of what the close met that is no failure no place
    /// made (<see cref="KnownCauses.Unplaced"/>) - a place the walk could not see past met writing the plan or the status, a
    /// defect - for the session's way out to say beside whatever leaves it (<see cref="FlowRunLeaving.Closing"/>), null
    /// where it met none; null for no one, and the close then raises what it met itself, once every log is closed.
    /// </param>
    /// <param name="events">
    /// The run's events as the session's take-up read them through the store's door (<see cref="FlowResumeState.EventsRead"/>),
    /// which the log is opened on, so the session reads them once; null where none read them yet - a run's start - and they
    /// are read here, through the same door.
    /// </param>
    public FlowRunRecords(IFileSystem fileSystem, OrchestrationStore store, OrchestratorLayout layout, FlowRunContext context, TimeProvider? clock = null, Action<string>? warn = null, FlowRequestsHeld? held = null, Action<FlowRequestsHeld, Exception?>? closing = null, (IReadOnlyList<FlowEvent> Events, string? Torn)? events = null)
    {
        _held = held ?? new FlowRequestsHeld();
        _closing = closing;
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _clock = clock ?? TimeProvider.System;
        _warn = warn;
        _status = new WorkflowStatusWriter(store, layout, context);
        _steps = store.FlowSteps(layout);

        // The run's directory, its temp and its artifacts - made here again for a run an older version of this tool
        // began, whose directory holds neither - and its event log, once for every change this session appends to.
        _fileSystem.CreateDirectory(_layout.Directory);
        _fileSystem.CreateDirectory(_layout.TempDirectory);
        _fileSystem.CreateDirectory(_layout.ArtifactsDirectory);
        var starts = _fileSystem.KindOf(_layout.FlowFile) == PathKind.None;
        // Its events read once for the session, through the store's door: as the take-up read them (FlowResumeState.EventsRead),
        // else read here - a log this process could not read failing (16) in the store's words.
        _events = FlowEventLog.Open(_fileSystem, _layout.EventsFile, events ?? _store.ReadEvents(_layout));

        try
        {
            _spend = FlowSpendLog.Open(_fileSystem, _layout.SpendFile);
        }
        catch
        {
            _events.Dispose();
            throw;
        }

        if (_events.SetAside is { } setAside)
        {
            // What the open took back is said, never cut silently: the events go on after the last whole one.
            _warn?.Invoke($"'{_layout.EventsFile}' was not whole as the session opened it: {setAside}; the run's events go on after the last whole one");
        }

        if (!starts)
        {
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
            _store.WritePreExistingIssues(_layout, new PreExistingIssuesFile(1, _context.Run, _clock.GetUtcNow(), []));
        }

        // The next round's issues are created empty with it too: what run.nextRound reads has a file from the start.
        if (_store.ReadNextRound(_layout) is null)
        {
            _store.WriteNextRound(_layout, new FlowNextRoundFile(1, _context.Run, _clock.GetUtcNow(), []));
        }

        // The run's questions and answers are created empty with it too: the one owner of what every question said
        // is there to read from the start.
        if (_store.ReadFlowQuestions(_layout) is null)
        {
            _store.WriteFlowQuestions(_layout, new FlowQuestionsFile(1, _context.Run, _clock.GetUtcNow(), []));
        }

        // The run's plan updates are created empty with it as well: the one owner of what an update is is there to
        // read from the start.
        if (_store.ReadFlowUpdates(_layout) is null)
        {
            _store.WriteFlowUpdates(_layout, new FlowUpdatesFile(1, _context.Run, _clock.GetUtcNow(), []));
        }

        // And its record of affected tests: a resume reads it back whole, and never takes an empty one in its place. Only
        // whether it is there, and reads, is asked here - whose units each entry holds is the resume's to read, by the run's steps as
        // they then stand (FlowResume.Load) - so no record of the steps is read for it.
        if (!_store.HoldsAffectedTests(_layout))
        {
            _store.WriteAffectedTests(_layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, _context.Run, _clock.GetUtcNow(), []), FlowInstanceTree.Of(null));
        }
    }

    /// <inheritdoc/>
    void IFlowRecords.Stand(FlowStartsStanding standing, IReadOnlyCollection<string> leftSought)
    {
        ArgumentNullException.ThrowIfNull(standing);
        ArgumentNullException.ThrowIfNull(leftSought);

        var asked = standing.Pause is null ? "stop" : "pause";

        // A request handed to the session that the standing serves is stood on from here (FlowHanded.StoodOn), and handed on
        // still: its engine acts on it once the start goes on, which the write that ends the start says
        // (FlowRequestsHeld.WentOn) - so one that never goes on has nothing to give back. The records mark it, by its one
        // owner, and the state is written what they hold, with what the engine stands on: one account of it.
        _standing = standing;
        _held = _held.StoodOnBy(standing);

        try
        {
            if (Rewrite(flow => standing.On(flow.With(_held))) is { } found)
            {
                // What the state said before the first standing over it is what a start that never goes on puts back.
                _beforeTheStanding ??= (found.Status, found.StoppingSince, found.Pause);
            }
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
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
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            _warn?.Invoke($"'{_layout.QuestionsFile}' could not be told the {asked} asked of the engine's start defers what the session before left sought: {ex.Message.TrimEnd('.')}; the session's next write of it tells it");
        }
    }

    /// <inheritdoc/>
    void IFlowRecords.Unstand()
    {
        try
        {
            GiveBackWhatTheStateSaid();
        }
        catch (Exception met)
        {
            // Whatever kept the state from being given back, the questions are the start's to give back still.
            try
            {
                GiveBackWhatTheQuestionsSaid();
            }
            catch (Exception then)
            {
                throw KnownCauses.BesideFailure(met, then);
            }

            throw;
        }

        GiveBackWhatTheQuestionsSaid();
    }

    /// <summary>What <see cref="IFlowRecords.Unstand"/> puts back in the run's state: what it said of the engine before the start's standing, the mark of what the start stood on taken off.</summary>
    private void GiveBackWhatTheStateSaid()
    {
        var before = _beforeTheStanding;
        _beforeTheStanding = null;
        _standing = null;

        // The request the start stood on was never acted on: the state has held it handed on all along, and holds it so
        // whatever fails from here, the mark saying nothing beside no live owner - so only the mark goes, with what the
        // state says of the engine, in one write.
        _held = _held.LetStand();

        if (before is not null || _held.Handed is not null)
        {
            try
            {
                // Over a run given back done - a done run the session was to drive on, said going on while its start stood on
                // an ask - a request the poll took meanwhile is closed, as one asked of a done run is, and said. A run whose
                // state is not there any more has nothing to be given back, and what was handed to the session stays the
                // records', for the run's letting go to ask again (FlowRunOwner.Release).
                FlowStopFile? closed = null;

                _ = Rewrite(flow =>
                {
                    var given = (before is { } was ? flow with { Status = was.Status, StoppingSince = was.StoppingSince, Pause = was.Pause } : flow).With(_held);
                    closed = given.Requests.DoneCloses();
                    return given.With(given.Requests.Ended());
                });

                if (closed is not null)
                {
                    _held = _held.EndedDone();
                    _warn?.Invoke(FlowStopAsked.Closed(closed));
                }
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                // Said where the state says what the standing wrote over it; otherwise - the standing was never written, or the
                // session wrote the state since, which is then its own - only the mark stays, which says nothing.
                if (before is not null)
                {
                    _warn?.Invoke($"'{_layout.FlowFile}' could not be given back what it said of the engine before its start, which never went on, took a stop or a pause: {ex.Message.TrimEnd('.')}; it says the stop or the pause asked");
                }
            }
        }
    }

    /// <summary>What <see cref="IFlowRecords.Unstand"/> puts back in the run's questions: each recommendation the session before left sought, which the start's standing deferred.</summary>
    private void GiveBackWhatTheQuestionsSaid()
    {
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
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            _warn?.Invoke($"'{_layout.QuestionsFile}' could not be given back what it said of the recommendations the session before left sought, which a start that never went on deferred: {ex.Message.TrimEnd('.')}; it says them deferred");
        }
    }

    /// <inheritdoc/>
    void IFlowRecords.AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(unknownsSaid);
        Keep(_layout.AffectedTestsFile, () =>
        {
            var handed = RecordEntries<FlowAffectedTests>.Over(entries);

            foreach (var kept in handed.Since(_affectedTried ?? RecordEntries<FlowAffectedTests>.None()).Put)
            {
                if (!_affectedUnwritten.TryGetValue(kept.By, out var by))
                {
                    _affectedUnwritten[kept.By] = by = new(StringComparer.Ordinal);
                }

                by[kept.Key] = kept;
            }

            _affectedTried = handed;
            _store.WriteAffectedTests(_layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, _context.Run, _clock.GetUtcNow(), entries) { UnknownsSaid = unknownsSaid }, ids);
            _affectedUnwritten.Clear();
        });
    }

    /// <summary>
    /// What <paramref name="instance"/> kept in the run's record of affected tests that no whole write of that record holds:
    /// what its own record says it keeps (<see cref="FlowStepRecord.Keeping"/>) until one is whole - one another step kept
    /// over since still, for the process may end before that step's record says the later. Null where it kept none so. Each
    /// write is read by what changed since the last alone.
    /// </summary>
    /// <param name="instance">The step.</param>
    private IReadOnlyList<FlowAffectedTests>? KeepingOf(string instance)
        => _affectedUnwritten.TryGetValue(instance, out var kept) ? [.. kept.Values] : null;

    /// <inheritdoc/>
    void IFlowRecords.WriteOwed()
    {
        // By what each write rests on (GoesBeforeTheQuestions). A step's record that says a question the disk does not hold
        // yet (_questionsUnwritten) goes before the run's questions, so - where that record's write is whole - a question never
        // lands before the record that holds what its attempt made and where a pause step's question came from - a process
        // ended between the two leaves the record, whose question the resume puts where it belongs. Every other record goes
        // after them, and so does one that says such a question but carries out an answer they hold: an answer the questions
        // hold is on the disk before the record that carries it out, so a process ended between the two leaves the answer,
        // which the resume carries out once, never asked or run again - and where the questions' write fails again, a record
        // that carries out an answer it held stays owed with it (CarriesOutAnUnwrittenAnswer), raised with what it met. One
        // pass over what is owed sorts them.
        List<KeyValuePair<string, Action>> ordered = [];
        List<KeyValuePair<string, Action>> after = [];

        foreach (var each in _unwritten)
        {
            if (each.Key != _layout.QuestionsFile && _owedSteps.TryGetValue(each.Key, out var owed) && GoesBeforeTheQuestions(owed.Step, owed.Asks))
            {
                ordered.Add(each);
            }
            else if (each.Key != _layout.QuestionsFile && each.Key != _layout.UpdatesFile)
            {
                after.Add(each);
            }
        }

        // The updates before the record of the visit an entry of them raised, which waits for it.
        if (_unwritten.TryGetValue(_layout.UpdatesFile, out var updates))
        {
            ordered.Add(new(_layout.UpdatesFile, updates));
        }

        if (_unwritten.TryGetValue(_layout.QuestionsFile, out var questions))
        {
            ordered.Add(new(_layout.QuestionsFile, questions));
        }

        ordered.AddRange(after);
        EachPart.Done(ordered.Select(each => (Action)(() => Keep(each.Key, each.Value))));
    }

    /// <inheritdoc/>
    bool IFlowRecords.Owes(string instance) => _unwritten.ContainsKey(instance);

    /// <inheritdoc/>
    void IFlowRecords.StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(asking);

        if (snapshot.StepOf(instance) is { } step)
        {
            _questionsUnwritten[asking.Id] = asking;
            KeepStep(step, snapshot.Ids, asking);
        }
    }

    /// <summary>
    /// Makes one write of <paramref name="step"/>'s own files (<see cref="WriteStepFiles"/>) and keeps what is owed of it, with
    /// the step it writes and the question its attempt asks (<see cref="_owedSteps"/>), which the one rule of what is owed
    /// before the questions reads (<see cref="GoesBeforeTheQuestions"/>).
    /// </summary>
    private void KeepStep(FlowSnapshotStep step, FlowInstanceTree ids, FlowQuestionEntry? asks)
    {
        try
        {
            Keep(step.Instance, () => WriteStepFiles(step, ids, asks));
        }
        catch (Exception unwritten) when (KnownCauses.UnplacedOrPlace(unwritten))
        {
            _owedSteps[step.Instance] = (step, asks);
            throw;
        }
    }

    /// <summary>
    /// Whether the record of <paramref name="step"/> says a question no whole write of the run's questions holds yet: the
    /// one its attempt asks (<paramref name="asks"/>), or the open one it waits on that is held unwritten
    /// (<see cref="UnwrittenWaitedOn"/>).
    /// </summary>
    private bool SaysAQuestionTheDiskLacks(FlowSnapshotStep step, FlowQuestionEntry? asks) => asks is not null || UnwrittenWaitedOn(step) is not null;

    /// <summary>
    /// Whether the record of <paramref name="step"/> is written again before the run's questions when what is owed is written
    /// (<see cref="IFlowRecords.WriteOwed"/>): it says a question the disk does not hold (<see cref="SaysAQuestionTheDiskLacks"/>)
    /// and waits on no write of them - it carries out no answer they hold that the disk does not
    /// (<see cref="CarriesOutAnUnwrittenAnswer"/>). One that waits on them goes after them, whatever else it says: the
    /// question it says is in the same write of them, and written before them it would only meet again what they met.
    /// </summary>
    private bool GoesBeforeTheQuestions(FlowSnapshotStep step, FlowQuestionEntry? asks) => SaysAQuestionTheDiskLacks(step, asks) && CarriesOutAnUnwrittenAnswer(step) is null;

    /// <summary>
    /// The question <paramref name="step"/> waits on where no whole write of the run's questions holds it yet, open as it was
    /// asked - one answered since, whose answer was not carried out for its write failed, among them, without that answer,
    /// which the disk holds nowhere; null otherwise: one withdrawn is waited on by no step.
    /// </summary>
    private FlowQuestionEntry? UnwrittenWaitedOn(FlowSnapshotStep step)
        => step.Question is not { } waits || !_questionsUnwritten.TryGetValue(waits, out var unwritten) ? null
            : unwritten.State == "open" ? unwritten
            : unwritten.State == "answered" ? unwritten with { State = "open", Answers = [.. unwritten.Answers.SkipLast(1)] }
            : null;

    /// <summary>
    /// Makes one write of these and keeps what is owed of it (<see cref="_unwritten"/>): where it fails but by a defect, which
    /// a second write would only meet again, <paramref name="what"/> is owed it until a write of it is whole.
    /// </summary>
    /// <param name="what">What is written: a step's instance id, or the file.</param>
    /// <param name="write">The write, of values that no longer change.</param>
    private void Keep(string what, Action write)
    {
        try
        {
            write();
        }
        catch (Exception unwritten) when (KnownCauses.UnplacedOrPlace(unwritten))
        {
            _unwritten[what] = write;
            throw;
        }

        _ = _unwritten.Remove(what);
        _ = _owedSteps.Remove(what);
    }

    /// <inheritdoc/>
    void IFlowRecords.Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
    {
        ArgumentNullException.ThrowIfNull(questions);
        Keep(_layout.QuestionsFile, () => WriteQuestions(new FlowQuestionsFile(1, _context.Run, _clock.GetUtcNow(), questions, refused is { Count: > 0 } ? refused : null)));

        // The questions are the session's own from here on: nothing a standing deferred is put back after it.
        _soughtBeforeTheStanding.Clear();
    }

    /// <summary>
    /// Writes the run's log of questions as <paramref name="file"/> holds them. Whole, it holds every question handed, and
    /// lets go of each held unwritten (<see cref="_questionsUnwritten"/>) and of each answer held so (<see cref="_answersUnwritten"/>):
    /// no record of a step says one, or waits for one, from then on. Where it fails, every question that changed since the
    /// last write was handed (<see cref="_questionsTried"/>) and that the last whole write did not hold is held unwritten, as
    /// this write handed it, and every one of a step it handed answered or withdrawn that the last whole write did not hold
    /// so is held an answer unwritten, by its step, before the failure is raised, as is the run's own question
    /// (<see cref="_answersOwed"/>) - those held by an earlier write that failed held still - so a write that fails costs what changed since the last one alone (<see cref="RecordEntries{T}.Since"/>),
    /// never every question of the run. A place the read of what the session before left could not see past is raised beside
    /// that failure (<see cref="QuestionsLeft"/>), what is raised kept for each record that waits.
    /// </summary>
    /// <param name="file">The run's questions, whole.</param>
    private void WriteQuestions(FlowQuestionsFile file)
    {
        _questionsWait |= _stateFailed is not null && LetsGoOfARedirect(file.Questions);

        try
        {
            WaitForTheState(_questionsWait);
            _store.WriteFlowQuestions(_layout, file);
        }
        catch (Exception failed)
        {
            var handed = RecordEntries<FlowQuestionEntry>.Over(file.Questions);
            Exception? unread = null;
            _questionsWhole ??= QuestionsLeft(out unread);

            foreach (var question in handed.Since(_questionsTried ?? RecordEntries<FlowQuestionEntry>.None()).Put)
            {
                var whole = _questionsWhole?.Of(question.Id);

                if (whole is null)
                {
                    _questionsUnwritten[question.Id] = question;
                }

                if (question.State == "open" || whole?.State is not (null or "open"))
                {
                    continue;
                }

                _ = _answersOwed.Add(question.Id);

                if (question.RaisedBy?.Step is { } instance)
                {
                    if (!_answersUnwritten.TryGetValue(instance, out var answered))
                    {
                        _answersUnwritten[instance] = answered = new(StringComparer.Ordinal);
                    }

                    _ = answered.Add(question.Id);
                }
            }

            _questionsTried = handed;
            _questionsFailed = failed;

            // A place the write met is the one the read of the same log meets: said once.
            if (unread is null || KnownCauses.MeaningAmong(failed).Untold is not null)
            {
                throw;
            }

            throw _questionsFailed = KnownCauses.BesideFailure(failed, unread);
        }

        _questionsWhole = _questionsTried = RecordEntries<FlowQuestionEntry>.Over(file.Questions);
        _questionsUnwritten.Clear();
        _answersUnwritten.Clear();
        _answersOwed.Clear();
        _questionsFailed = null;
    }

    /// <summary>Writes the run's plan updates as <paramref name="updates"/> holds them, once the state they say of holds it (<see cref="WaitForTheState"/>).</summary>
    /// <param name="updates">The run's plan updates, whole.</param>
    private void WriteUpdates(FlowUpdatesFile updates)
    {
        // What changed is told of the write before, whole or not; of a session's first, by what the session before left there.
        Exception? unread = null;

        if (_updatesTried is null && _stateFailed is not null)
        {
            _updatesTried = UpdatesLeft(out unread);
        }

        _updatesWait |= _stateFailed is not null && SaysWhatTheStateHolds(updates);
        var tried = _updatesTried;
        _updatesTried = updates;

        try
        {
            WaitForTheState(_updatesWait);
            _store.WriteFlowUpdates(_layout, updates);
        }
        catch (Exception failed)
        {
            if (tried is null && unread is null)
            {
                tried = UpdatesLeft(out unread);
            }

            // An entry under way that the write before did not hold is a new one, whose raise follows it.
            _updatesUnwritten.UnionWith((tried is null ? updates.Updates : updates.PutSince(tried))
                .Where(entry => entry is { State: FlowUpdateStates.UnderWay, Step: null } || tried?.Of(entry.Id) is null)
                .Select(entry => entry.Id));
            _updatesFailed = failed;

            // A place the write met is the one the read of the same log meets: said once.
            if (unread is null || KnownCauses.MeaningAmong(failed).Untold is not null)
            {
                throw;
            }

            throw _updatesFailed = KnownCauses.BesideFailure(failed, unread);
        }

        _updatesUnwritten.Clear();
        _updatesFailed = null;
    }

    /// <summary>
    /// Holds a write that rests on the run's state while the state is owed (<see cref="_stateFailed"/>): the one owner of the
    /// rule that nothing lands on the disk as proof of what the state was to say before it does. A session keeps a write that
    /// failed and makes every later one of the change, so a file written after the state says nothing of the state having
    /// landed. Such a write is not made: it is owed, raised with what the state's write met, and made as soon as a write of the
    /// state is whole (<see cref="IFlowRecords.Write"/>) - so a process ended before then leaves the disk as one ended between
    /// the two does, which a resume reads. What rests on the state: the question a redirect asked, answered or withdrawn
    /// (<see cref="LetsGoOfARedirect"/>); a plan update that says its visit raised, its <c>then</c> decided, or its work placed
    /// (<see cref="SaysWhatTheStateHolds"/>); and a step's record that says a redirect decided, made or let go (<see cref="SaysMoreOfARedirect"/>).
    /// </summary>
    /// <param name="rests">Whether the write rests on the state.</param>
    private void WaitForTheState(bool rests)
    {
        if (rests && _stateFailed is { } failed)
        {
            _waitsForTheState = true;
            ExceptionDispatchInfo.Throw(failed);
        }
    }

    /// <summary>
    /// Whether <paramref name="questions"/> hold a question a redirect asked answered or withdrawn since the write before was
    /// handed them: read as the redirect it asks of having been written, or let go, before it - a withdrawn one whose redirect
    /// the state still owes would hold the run for ever, and an answered one whose redirect it never held reads as decided.
    /// What changed alone is looked at.
    /// </summary>
    /// <param name="questions">The run's questions, as a write of them is handed them.</param>
    private bool LetsGoOfARedirect(IReadOnlyList<FlowQuestionEntry> questions)
        => RecordEntries<FlowQuestionEntry>.Over(questions)
            .Since(_questionsTried ?? RecordEntries<FlowQuestionEntry>.None())
            .Put.Any(question => question is { Kind: "openAgents", State: not "open" });

    /// <summary>
    /// Whether <paramref name="updates"/> hold an entry, changed since the write before was handed them, that says what the
    /// state is to hold: the visit that plans it raised, whose groups in progress again the state holds and which it is
    /// written after as the last of that raise (<see cref="FlowUpdateEntry.Step"/>); its <c>then</c> decided, which the
    /// redirect in the state is; or its work placed, which the steps in it carry. An entry that names no visit says what is
    /// still to be done, and rests on nothing. What changed alone is looked at.
    /// </summary>
    /// <param name="updates">The run's plan updates, as a write of them is handed them.</param>
    private bool SaysWhatTheStateHolds(FlowUpdatesFile updates)
        => (_updatesTried is { } tried ? updates.PutSince(tried) : updates.Updates)
            .Any(entry => entry.State == FlowUpdateStates.Done
                || (entry.Then is not null && _updatesTried?.Of(entry.Id)?.Then is null)
                || (entry.Step is { } raised && _updatesTried?.Of(entry.Id)?.Step != raised));

    /// <summary>
    /// Whether the record of <paramref name="step"/> says of a redirect what the last state written does not: a handler of its
    /// ending done, whose <c>then</c> is decided as it is; of a visit of the recovery, a step more it sent the run back to; a
    /// visit a redirect left, what it owed let go before; a visit no state holds yet, which may be the one drawn in the place
    /// of a visit left; or a group in progress again that the state still says owes one. The
    /// redirect itself is the state's alone, so a record that says any of it on a disk whose state does not would lose the
    /// redirect, or leave it owed by what let go of it.
    /// </summary>
    /// <param name="step">The step, as the record of it is to say it.</param>
    private bool SaysMoreOfARedirect(FlowSnapshotStep step)
    {
        var before = _written?.Snapshot.StepOf(step.Instance);

        return DecidesARerun(step)
            || (before is null && _written is not null)
            || step.Handlers?.Any(handler => handler.State == "done" && before?.Handlers?.Contains(handler) != true) == true
            || (step.LeftBy is not null && before?.LeftBy is null)
            || (step.State is FlowInstanceState.Running && _written is { } written && Owes(written.Snapshot, step.Instance));
    }

    /// <summary>Whether <paramref name="snapshot"/>, the last written, says <paramref name="handler"/> owes a redirect: one step for each redirect that turned since it was last asked of.</summary>
    private bool Owes(FlowSnapshot snapshot, string handler)
    {
        if (ReferenceEquals(_owingIn, snapshot))
        {
            return _owing.ContainsKey(handler);
        }

        var owed = FlowRedirectRecord.Held(snapshot.Redirects);
        var (settled, put) = owed.Since(_owingOf);
        var gone = new HashSet<string>(settled, StringComparer.Ordinal);

        foreach (var past in settled.Select(id => _owingOf.Of(id)!.Handler))
        {
            if (--_owing[past] == 0)
            {
                _ = _owing.Remove(past);
            }
        }

        foreach (var redirect in put.Where(redirect => FlowRedirectRecord.IdOf(redirect.N!.Value) is var id && (gone.Contains(id) || _owingOf.Of(id) is null)))
        {
            _owing[redirect.Handler] = _owing.GetValueOrDefault(redirect.Handler) + 1;
        }

        (_owingOf, _owingIn) = (owed, snapshot);
        return _owing.ContainsKey(handler);
    }

    /// <summary>Whether <paramref name="step"/>, a visit of the recovery, sends the run back to a step more than the last state written says (<see cref="FlowSnapshotStep.Reruns"/>); false before the session's first write, whose record says what the disk held.</summary>
    /// <param name="step">The step, as the record of it is to say it.</param>
    private bool DecidesARerun(FlowSnapshotStep step)
        => step.Reruns is { Count: > 0 } reruns
            && _written is { } written
            && reruns.Count > (written.Snapshot.StepOf(step.Instance)?.Reruns?.Count ?? 0);

    /// <summary>
    /// The redirects the state is to say the run owes: those of <paramref name="snapshot"/>, save that one which asks no more, its
    /// question answered in a write of the questions that has not landed, still names that question, and one that asks again,
    /// its new question in no write that has landed, names the one it asked before, which the disk holds answered - so the
    /// state never holds a redirect asking nothing beside a question the disk holds open, and names one the disk lacks only
    /// where the redirect asked none before it that the disk holds answered (<see cref="HoldWhatTheyAsk"/>). A resume from it carries the answer out, or
    /// waits on the question. One look at each redirect that turned since the write before, and at each that write was not to
    /// say as the run holds it, or that asks a question no whole write holds: none of the others, however many are owed.
    /// </summary>
    /// <param name="snapshot">The run whole.</param>
    private RecordEntries<FlowRedirectRecord> RedirectsOf(FlowSnapshot snapshot)
    {
        var owes = FlowRedirectRecord.Held(snapshot.Redirects);
        var (settled, put) = owes.Since(_redirectsHanded);

        foreach (var id in settled)
        {
            _ = _redirectsAsked.Remove(id);
            _ = _redirectsWatched.Remove(id);
        }

        List<FlowRedirectRecord> said = [];

        foreach (var owed in put.Concat(_redirectsWatched.Select(id => owes.Of(id)!)).Distinct(ReferenceEqualityComparer.Instance).Cast<FlowRedirectRecord>().ToList())
        {
            Work.Step();
            var id = FlowRedirectRecord.IdOf(owed.N!.Value);
            var asks = owed.Question;
            var unwritten = asks is not null && _questionsUnwritten.ContainsKey(asks);

            if (asks is not null && !unwritten)
            {
                _redirectsAsked[id] = asks;
            }

            var saying = QuestionsOwed && _redirectsAsked.TryGetValue(id, out var asked)
                && (asks is not null
                    ? unwritten && _questionsWhole?.Of(asked)?.State == "answered"
                    : _answersUnwritten.TryGetValue(owed.Handler, out var answers) && answers.Contains(asked))
                    ? owed with { Question = asked }
                    : owed;

            _ = unwritten || !ReferenceEquals(saying, owed) ? _redirectsWatched.Add(id) : _redirectsWatched.Remove(id);

            if (_redirectsSaying.Of(id) is not { } before || !RecordEntries<FlowRedirectRecord>.IsWrittenAs(before, saying))
            {
                said.Add(saying);
            }
        }

        _redirectsHanded = owes;
        return _redirectsSaying = _redirectsSaying.With(settled, said);
    }

    /// <summary>
    /// Puts on the disk, before the state that names it, each question a redirect of <paramref name="redirects"/> asks that no
    /// whole write of the run's questions holds: in the own record of its handler, which waits on it
    /// (<see cref="FlowStepRecord.Asking"/>), said as it stands but for a rerun decided, which only the state's own write lets
    /// it say (<see cref="DecidesARerun"/>). Where that record cannot be written the state is not either: no state names a
    /// question the disk lacks, but one of a handler that waits on another, or whose record waits for the state itself, whose
    /// redirect the resume asks again. One look at each redirect that asks such a question, and none while every question is on the disk.
    /// </summary>
    /// <param name="redirects">The redirects the state is to say the run owes (<see cref="RedirectsOf"/>).</param>
    /// <param name="snapshot">The run whole.</param>
    private void HoldWhatTheyAsk(RecordEntries<FlowRedirectRecord> redirects, FlowSnapshot snapshot)
    {
        if (_questionsUnwritten.Count == 0)
        {
            return;
        }

        foreach (var owed in Work.Each(_redirectsWatched.Select(id => redirects.Of(id)!)))
        {
            if (owed.Question is not { } asks
                || !_questionsUnwritten.ContainsKey(asks)
                || _askedOnRecord.GetValueOrDefault(owed.Handler) == asks
                || snapshot.StepOf(owed.Handler) is not { } handler
                || handler.Question != asks)
            {
                continue;
            }

            var holding = DecidesARerun(handler) ? handler with { Reruns = _written?.Snapshot.StepOf(handler.Instance)?.Reruns ?? [] } : handler;

            if (_stateFailed is null || !SaysMoreOfARedirect(holding))
            {
                WriteStepFiles(holding, snapshot.Ids);
            }
        }
    }

    /// <summary>
    /// The questions the run's log of them holds, as the session before left it: read once, as the session's first write of
    /// them fails, so an answer that session wrote is never taken for one the disk refused. Null where they cannot be read,
    /// and every answer is then taken for one the disk may not hold: the write's own failure is what is raised, with, beside
    /// it, a place the read could not see past.
    /// </summary>
    /// <param name="unread">What the read met where it met such a place, whole; null otherwise.</param>
    private RecordEntries<FlowQuestionEntry>? QuestionsLeft(out Exception? unread)
        => Left(() => RecordEntries<FlowQuestionEntry>.Over(_store.ReadFlowQuestions(_layout)?.Questions ?? []), out unread);

    /// <summary>
    /// What <paramref name="read"/> reads of what the session before left, asked as a write of the same record fails: null
    /// where it cannot be read, a place it met handed in <paramref name="unread"/> to be raised beside that failure.
    /// </summary>
    /// <param name="read">The read.</param>
    /// <param name="unread">The place it met; null for none.</param>
    private static T? Left<T>(Func<T?> read, out Exception? unread)
        where T : class
    {
        unread = null;

        try
        {
            return read();
        }
        catch (Exception unplaced) when (KnownCauses.Unplaced(unplaced))
        {
            return null;
        }
        catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
        {
            unread = met;
            return null;
        }
    }

    /// <summary>
    /// The run's plan updates as the session before left them: read once, as the session's first write of them fails or waits
    /// for the state, so no entry the disk holds is taken for one it refused, and no step of it kept from its record. Null
    /// where they cannot be read, and every entry is then taken for one the disk may not hold.
    /// </summary>
    /// <param name="unread">The place the read met, raised beside the write's failure; null for none.</param>
    private FlowUpdatesFile? UpdatesLeft(out Exception? unread) => Left(() => _store.ReadFlowUpdates(_layout), out unread);

    /// <summary>
    /// What the run's questions' write met where a record of <paramref name="step"/> carries out an answer no whole write of
    /// them holds yet - it moved on from a question of its own handed answered or withdrawn in a write of them that failed
    /// (<see cref="_answersUnwritten"/>), the write of them owed still; null where it carries out none. Such a record waits
    /// for them: owed with them and raised with what they met, and the run's log of steps says the step as the last write said
    /// it until then (<see cref="LineOf"/>), so no record lands carrying out an answer the disk does not hold,
    /// which a resume would ask, and run the step for, again. So does the record of a visit a plan update raised whose entry no
    /// whole write of the updates holds: a visit of an update the run does not hold would be read as the raise of the next
    /// one, given that same id, which nothing would then plan.
    /// </summary>
    /// <param name="step">The step, as the record of it is to say it.</param>
    private Exception? CarriesOutAnUnwrittenAnswer(FlowSnapshotStep step)
        => step.RaisedByUpdate is { } update && _updatesUnwritten.Contains(update) ? _updatesFailed
            : QuestionsOwed
            && _answersUnwritten.TryGetValue(step.Instance, out var answered)
            && answered.Any(question => question != step.Question)
                ? _questionsFailed
                : null;

    /// <summary>Whether a write of the run's log of questions failed and none since was whole: while one is owed alone may a step's record wait for it (<see cref="CarriesOutAnUnwrittenAnswer"/>).</summary>
    private bool QuestionsOwed => _questionsFailed is not null && _unwritten.ContainsKey(_layout.QuestionsFile);

    /// <summary>Whether an answer the run was given, a step's or the run's own, is held by no whole write of its questions (<see cref="_answersOwed"/>): while one is, the run is never said done.</summary>
    private bool AnAnswerIsOwed => QuestionsOwed && _answersOwed.Count > 0;

    /// <inheritdoc/>
    FlowSnapshot IFlowRecords.Standing(FlowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return snapshot.Status is FlowRunStatus.Done && AnAnswerIsOwed ? snapshot with { Status = FlowRunStatus.Paused, EndedAt = null } : snapshot;
    }

    /// <inheritdoc/>
    FlowRunStatus IFlowRecords.Standing(FlowRunStatus status)
        => status is FlowRunStatus.Done && (AnAnswerIsOwed || !_behind.IsEmpty) ? FlowRunStatus.Paused : status;

    /// <summary>
    /// <paramref name="snapshot"/>, the one last written, as the disk says the run: each step the run's log of steps says as an
    /// earlier write said it (<see cref="_behind"/>) counted as the log says it, in the run's progress and its plan alike, every
    /// other as it stands, by the one owner of those counts (<see cref="FlowStepTally.Instead"/>), one look at each step left
    /// behind; and each question the disk still holds open, for no write that says it answered or withdrawn was whole, among
    /// those the run waits on - in the run's log of them, or, where no whole write holds it there, in the record of the step
    /// that waits on it (<see cref="UnwrittenWaitedOn"/>). The snapshot itself where the disk holds nothing back.
    /// </summary>
    /// <param name="snapshot">The run whole, as it was last written.</param>
    private FlowSnapshot AsTheDiskSays(FlowSnapshot snapshot)
    {
        if (!_behind.IsEmpty)
        {
            var (progress, plan) = FlowStepTally.Instead(
                snapshot,
                Work.Each(_behind).Select(left => (Held: snapshot.StepOf(left.Key)!, Said: left.Value)).Where(left => left.Held is not null));
            snapshot = snapshot with { Progress = progress, Plan = plan };
        }

        List<string> open = [.. _answersOwed.Where(question => _questionsWhole?.Of(question) is { } whole ? whole.State == "open" : HeldByItsStep(question))];
        return open.Count == 0 ? snapshot : snapshot with { WaitingOn = [.. open.Union(snapshot.WaitingOn, StringComparer.Ordinal)] };

        bool HeldByItsStep(string question)
            => _questionsUnwritten.GetValueOrDefault(question)?.RaisedBy?.Step is { } asking
                && snapshot.StepOf(asking) is { } step
                && UnwrittenWaitedOn(step)?.Id == question;
    }

    /// <inheritdoc/>
    void IFlowRecords.Updates(FlowUpdatesFile updates)
    {
        ArgumentNullException.ThrowIfNull(updates);
        Keep(_layout.UpdatesFile, () => WriteUpdates(updates with { Run = _context.Run, UpdatedAt = _clock.GetUtcNow() }));
    }

    /// <inheritdoc/>
    void IFlowRecords.FixPlan(string name, string plan)
    {
        var file = _layout.FixPlanFile(name);
        _fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
        _fileSystem.WriteAllTextAtomic(file, plan, CancellationToken.None);
    }

    /// <inheritdoc/>
    string IFlowRecords.NameAgent(OrchestrationRules.AgentNames names)
    {
        ArgumentNullException.ThrowIfNull(names);

        return _store.Exclusively(_layout, () =>
        {
            // By the run's one listing of its agents, a link at an agent's name holding the name too; a link at the agents'
            // directory itself refuses the naming below, so no agent is ever made through it.
            if (!_agentsListed)
            {
                var places = _layout.AgentPlacesIn(_fileSystem);

                foreach (var agent in places.Agents)
                {
                    names.Take(agent.Name);
                }

                foreach (var link in places.Links)
                {
                    names.Take(Path.GetFileName(Path.TrimEndingDirectorySeparator(link)));
                }
            }

            _agentsListed = true;

            // An agent a person made in the run since the listing holds its name by what stands at it, asked as every reader
            // of one agent asks (OrchestratorLayout.AgentPlaceAt): a link put there since is refused, nothing made through it.
            while (_layout.AgentPlaceAt(_fileSystem, names.Following).Kind != PathKind.None)
            {
                names.Take(names.Following);
            }

            return names.Give();
        });
    }

    /// <inheritdoc/>
    (FlowTake? Taken, Exception? Unremoved) IFlowRecords.Hand(RunOwner engine)
    {
        ArgumentNullException.ThrowIfNull(engine);

        return _store.IntoTheRun(_layout, () =>
        {
            var asked = _store.ReadStopFile(_layout);

            // What stop.json holds no more, the records forget: the copy the request handed on names, and the copy of
            // requests acted on (FlowRequestsHeld.Seen).
            _held = _held.Seen(asked);

            if (asked is not { } read)
            {
                return ((FlowTake?)null, (Exception?)null);
            }

            if (_held.Holds(read))
            {
                // The copy of a request taken before, which the file could not lose then: the engine holds it - or acted on it
                // since, the run's done end closed it, or stop-orchestrator --now took it back - so only the removal is made
                // again, never a second take, whether the state reads or not.
                return (null, Removed());
            }

            // Weighed against the run as its state stands on disk, holding what the records carry - one history, joined in
            // this section (FlowState.With) - by the one owner of the rule: the copy of a request another command closed or took
            // back since the records last met the state is only removed, as one the records hold is; otherwise a run that is
            // done closes it, for a done run is never paused or stopped by a request - over a session's end or in a session
            // that drives the done run on alike - and an end that serves it acted on it already; otherwise it is handed on. The
            // request read alone, never one handed before, which stands as it stood; written with the copy stop.json holds,
            // before the file loses it.
            FlowTaken? how = null;
            var copy = false;

            if (Rewrite(flow =>
            {
                var joined = flow.With(_held);

                if (joined.Holds(read))
                {
                    copy = true;
                    return flow;
                }

                var taken = joined.Weigh(read) == FlowAskedFate.Closed ? FlowTaken.Closed
                    : _ended is { } end && read.ServedBy(stop: end.StoppingSince is not null, end.Status == FlowRunStatus.Paused ? end.Pause?.All : null) ? FlowTaken.Served
                    : FlowTaken.Handed;
                how = taken;
                return flow.With(Taking(taken));
            }) is null)
            {
                return (null, null);
            }

            if (copy || how is not { } took)
            {
                return (null, Removed());
            }

            // The take, by the one step of it, over the records the write carried the history into.
            _held = Taking(took);
            return (new FlowTake(read, took, Paused: took == FlowTaken.Served && _ended!.StoppingSince is null), Removed());

            // The records once the take made this of the request - stood on, where what the session's start stands on serves it.
            FlowRequestsHeld Taking(FlowTaken made) => _held.Polled(read, made, engine).StoodOnBy(_standing);
        });
    }

    /// <summary>
    /// Removes from <c>stop.json</c> the copy the records name - of the request handed on (<see cref="FlowHanded.Unremoved"/>),
    /// or of ones acted on (<see cref="FlowActed"/>) - inside the run's own section the poll holds, and then forgets it,
    /// writing the state again at once as the file's removal leaves it (<see cref="FlowState.Seen"/>), whatever owner it
    /// names: no record is kept for a copy that is gone, and the removal's own write says so - never left to a later write of
    /// the session, which may fail or never come (a session that has ended writes nothing after its last poll; a start that
    /// never went on gives back only what it stood on).
    /// </summary>
    /// <returns>The failure of the removal, the copy named still; null where none failed.</returns>
    private Exception? Removed()
    {
        try
        {
            _store.RemoveStopFile(_layout);
        }
        catch (Exception unremoved) when (KnownCauses.Unplaced(unremoved))
        {
            return unremoved;
        }

        var named = _held.Handed?.Unremoved ?? _held.Acted?.Copy;
        _held = _held.Seen(null);

        if (named is not null)
        {
            try
            {
                _ = Rewrite(flow => flow.Seen(null));
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                _warn?.Invoke(FlowStopAsked.CopyNamed(named.What, _layout.FlowFile, _layout.StopFile, ex.Message));
            }
        }

        return null;
    }

    /// <summary>
    /// The one write these records make of part of the run's state (<see cref="OrchestrationStore.Rewrite"/>) - a standing, a
    /// poll's take, the removal of a copy, what a start that never went on puts back - and the one carrying of what it wrote
    /// into the records: the run's history of the requests, which the write joined with what the state on disk held
    /// (<see cref="FlowState.With"/>), folded into them (<see cref="FlowRequestsHeld.Over"/>), as the whole write of the state
    /// folds it (<see cref="IFlowRecords.Write"/>) - so the records and the disk read one history, the poll's copy taken before
    /// (<see cref="FlowRequestsHeld.Holds"/>) and its weighing alike: no request taken twice, no closure said twice. Nothing
    /// carried where the write failed; a run that holds no state left so.
    /// </summary>
    /// <param name="rewritten">The state as it is to be, from the state as it stands.</param>
    /// <returns>The state as it stood before; null where the run holds none.</returns>
    private FlowState? Rewrite(Func<FlowState, FlowState> rewritten)
    {
        FlowState? written = null;
        var stood = _store.Rewrite(_layout, flow => written = rewritten(flow));

        if (written is not null)
        {
            _held = _held.Over(written.Requests);
        }

        return stood;
    }

    /// <inheritdoc/>
    void IFlowRecords.Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance, string? from, string? to, int? attempt, string? detail)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // What the state this write makes holds of the requests, by their one owner. The write that ends the start - its own
        // end, or its session's, which only a start that went on writes - says the start went on, and from it on every write
        // says acted on what the start stood on and what the engine acted on since - the session's own stop applied, or the
        // pause its poll took begun (FlowRequestsHeld.WentOn): only the copy stop.json may hold of it is carried. No write
        // made before the start's end does, for that start may never go on. A done run closes what still stands, for it is
        // never paused or stopped by a request, so no write of it hands one on (FlowRequestsHeld.Ended). The records
        // themselves move only once the state is written, below: a write that failed leaves them as the state on disk is, so
        // the poll, the standing and the letting go after it weigh, join and answer what stands there - never a request
        // counted acted on, or a session counted ended, that no file says.
        var ends = kind is FlowChangeKind.StartEnded or FlowChangeKind.SessionEnded;
        var wentOn = _wentOn || ends;
        var made = FactsOf(snapshot);
        var redirects = RedirectsOf(snapshot);
        var held = made.With(wentOn ? _held.WentOn(snapshot) : _held).Requests.Ended();

        var at = _clock.GetUtcNow();
        var step = instance is null ? null : snapshot.StepOf(instance);

        // A step whose machine's hold or let-go is all that changed of it since it was last written writes no file of its own:
        // the run's log says the hold alone (HeldAlone), and the step's own record is rewritten only where the step changes.
        var own = kind is FlowChangeKind.Step or FlowChangeKind.Advised or FlowChangeKind.Handoff && step is not null && !HeldAlone(step) ? step : null;

        // Save a record that says a rerun decided, whose redirect is this write of the state's to hold, and one that waits for
        // a state owed - by what it says, or by the questions that wait for it: that record follows the state, never the
        // state held back with it.
        var follows = own is not null && (DecidesARerun(own) || (_stateFailed is not null && (SaysMoreOfARedirect(own) || (_questionsWait && CarriesOutAnUnwrittenAnswer(own) is not null))));

        if (own is not null)
        {
            // The step's own files first: its output, then its record, in the step's own directory - what its advice spent
            // among it, which is its measure's and which a resume sums from its own record. The handoff is the step's own
            // file too, written before the record that names it: a record never says a step holds a handoff its directory
            // does not, so a resume that finds one missing knows something removed it - and a crash between the two leaves
            // a file the next resume reads back by its first line.
            if (kind is FlowChangeKind.Handoff)
            {
                _ = _handoffsOwed.Add(own.Instance);
            }
        }

        FlowState written;
        string? unread;

        // Then the run's state - the line its steps changed by, and the facts that name the line - then its issues where the
        // change listed one; its status is owed to the pass's end. The state is the session's own from here on: nothing a standing wrote over is put
        // back after it. It is written in the run's own section over the state as it stands there, the run's history of its
        // requests joined with what the state on disk held of it (FlowState.Over) - a request another command closed or took
        // back since the session last wrote is kept, and the records carry it from here on. A state on disk that cannot be read
        // refuses the session's first write, which cannot tell how much of the log is the run's; a later one writes over it,
        // and says so. A write that fails leaves the snapshot last written as it was, so the next says what this one would
        // have, and what rests on the state waits for it (WaitForTheState) - the step's record that was to follow it too.
        try
        {
            if (own is not null && !follows)
            {
                KeepStep(own, snapshot.Ids, asks: null);
            }

            HoldWhatTheyAsk(redirects, snapshot);
            _behindSaying = _behind;
            (written, unread) = _store.WriteFlowChange(_layout, made.With(held), committed => LineOf(snapshot, redirects, committed), _steps, snapshot.Ids);
        }
        catch (Exception failed)
        {
            _stateFailed = failed;

            if (follows && KnownCauses.UnplacedOrPlace(failed))
            {
                EachPart.Done(() => ExceptionDispatchInfo.Throw(failed), () => KeepStep(own!, snapshot.Ids, asks: null));
            }

            throw;
        }

        _stateFailed = null;
        (_questionsWait, _updatesWait) = (false, false);

        // The state says it: what it says is what the records hold from here on.
        _written = (snapshot, _steps.Committed);
        _redirectsSaid = redirects;
        _originsSaid.UnionWith(_originsSaying);
        _behind = _behindSaying;
        _held = held.Over(written.Requests);
        _beforeTheStanding = null;

        if (ends)
        {
            // The start is over: what it stood on is acted on, and nothing a poll takes is stood on any more.
            _standing = null;
        }

        // The session went on, until its end: the next one's start is its own, and may not.
        _wentOn = wentOn && kind != FlowChangeKind.SessionEnded;

        // The session's end is what a poll after it weighs what it takes against; a session that begins - the run driven on
        // after the last poll among them - weighs nothing against an end.
        _ended = kind is FlowChangeKind.SessionBegan or FlowChangeKind.Resumed ? null
            : kind == FlowChangeKind.SessionEnded ? snapshot
            : _ended;

        if (unread is not null)
        {
            _warn?.Invoke(FlowStopAsked.HistoryUnread(_layout.FlowFile, unread));
        }

        // The status is written as the pass ends, of the newest change written: no engine reads it, so a crash leaves it a
        // pass behind at most, and the resume's first pass puts it right.
        _owed = snapshot;

        // What waited for the state is written now, by what each write rests on, then the record that follows it, and then
        // what the change listed and the event that tells of it. Each is made whatever the ones before met: the record that
        // follows the state is the first thing owed once the state is whole, so nothing that fails after it leaves the state
        // saying what that record never will.
        var waited = _waitsForTheState;
        _waitsForTheState = false;

        EachPart.Done(
            () =>
            {
                if (waited)
                {
                    ((IFlowRecords)this).WriteOwed();
                }
            },
            () =>
            {
                if (follows)
                {
                    KeepStep(own!, snapshot.Ids, asks: null);
                }
            },
            () =>
            {
                if (snapshot.Issues is { } issues && !ReferenceEquals(issues, _issuesWritten))
                {
                    _store.WritePreExistingIssues(_layout, new PreExistingIssuesFile(1, _context.Run, at, issues));
                    _issuesWritten = issues;
                }

                if (snapshot.NextRound is { } next && !ReferenceEquals(next, _nextRoundWritten))
                {
                    _store.WriteNextRound(_layout, new FlowNextRoundFile(1, _context.Run, at, next));
                    _nextRoundWritten = next;
                }

                // The event last: a client woken by it reads the files already written.
                _ = _events.Append(
                    at,
                    kind,
                    // The run's session: its engine's own, counted on from the sessions the log told of as this engine opened it.
                    _events.Sessions + snapshot.Session,
                    step?.Instance,
                    step?.Place.Name,
                    from,
                    kind is FlowChangeKind.SessionEnded ? snapshot.Status.ToString() : to,
                    step?.Attempt ?? attempt,
                    detail,
                    step?.Place.Index);
            });
    }

    /// <summary>
    /// The line that makes what the log of the run's steps holds what <paramref name="snapshot"/> says; null where nothing
    /// differs. What changed since the last write is told by the snapshots themselves (<see cref="FlowSnapshot.Since"/>), at
    /// the cost of those steps alone; the session's first write is held to the log, which the session before it, or the resume
    /// that began this one, left - and so is one after a write that failed though its facts stand, which name a line this
    /// session does not know it wrote. A step whose own record waits on the run's questions
    /// (<see cref="CarriesOutAnUnwrittenAnswer"/>) is said as the last write said it, so the log never says it ahead of its own
    /// record: asked of each step that changed alone, those said behind looked at once, as no write of the questions is owed
    /// any more (<see cref="_behind"/>).
    /// </summary>
    /// <param name="snapshot">The run whole.</param>
    /// <param name="redirects">The redirects the state is to say the run owes (<see cref="RedirectsOf"/>).</param>
    /// <param name="committed">How many bytes of the log are the run's; 0 where it holds no line yet.</param>
    private FlowStepsLine? LineOf(FlowSnapshot snapshot, RecordEntries<FlowRedirectRecord> redirects, long committed)
    {
        if (_written is not { } written || written.Through != committed)
        {
            var waiting = WaitingOnTheQuestions(snapshot).ToImmutableHashSet(StringComparer.Ordinal);

            // A step held alone is said as the write before its hold said it, and its hold after it - whatever the log holds
            // of it - so the log comes to what the snapshot says, its own file, which the hold did not rewrite, held with it.
            // A step waiting on the questions is said as the log holds it.
            var held = committed == 0 ? null : _store.ReadFlowSteps(_layout, committed);
            var alone = snapshot.Recorded.Where(step => !waiting.Contains(step.Instance) && HeldAlone(step)).ToList();
            var between = FlowStepsLine.Between(held, OwnOf(snapshot, redirects, alone, held, waiting), snapshot.At, snapshot.Waits, [.. alone.Select(step => step.Hold!)]);
            _originsSaying = [.. held?.Origins.Keys ?? [], .. (between?.Origins ?? []).Select(origin => origin.Number)];
            _behindSaying = waiting.ToImmutableDictionary(instance => instance, instance => AsHeld(snapshot.StepOf(instance)!, held?.Steps.Of(instance)), StringComparer.Ordinal);
            return between;
        }

        // What holds whole classes of the steps is said once for every step it holds: each turn since the snapshot written,
        // never a step's record for it. A step whose hold is all that changed of it since is said by its hold alone - unless
        // the log says it behind, whose hold is put whole with it. A step waiting on the questions is not said: the log holds
        // it as the last write said it.
        var (dropped, put) = snapshot.Since(written.Snapshot);
        var holds = new List<FlowStepHold>();
        var whole = new List<FlowSnapshotStep>(put.Count);
        var behind = _behind.ToBuilder();

        foreach (var step in put)
        {
            if (CarriesOutAnUnwrittenAnswer(step) is not null)
            {
                _ = behind.TryAdd(step.Instance, written.Snapshot.StepOf(step.Instance));
            }
            else if (!behind.Remove(step.Instance) && HeldAlone(step))
            {
                holds.Add(step.Hold!);
            }
            else
            {
                whole.Add(step);
            }
        }

        // A step the log says behind that did not change since waits no more only once a write of the questions is whole: the
        // first line after puts each of them whole, in its place among the steps put - one look at each, once.
        if (behind.Count > 0 && !QuestionsOwed && _updatesUnwritten.Count == 0)
        {
            foreach (var instance in Work.Each(behind.Keys))
            {
                if (snapshot.StepOf(instance) is { } step)
                {
                    whole.Add(step);
                }
            }

            behind.Clear();
            var places = RecordEntries<FlowSnapshotStep>.Over(snapshot.Recorded);
            whole.Sort((one, other) => places.PlaceOf(one.Instance)!.Value.CompareTo(places.PlaceOf(other.Instance)!.Value));
        }

        _behindSaying = behind.ToImmutable();

        var origins = FlowOrigin.Said(OriginsOf(whole), _originsSaid);
        _originsSaying = [.. origins.Select(origin => origin.Number)];
        return FlowStepsLine.Of(dropped, [.. whole.Select(step => RecordOf(step, snapshot.Ids))], snapshot.At, waits: snapshot.Waits.Since(written.Snapshot.Waits, snapshot.At), origins: origins, holds: holds, redirects: FlowRedirectsTurn.Since(redirects, _redirectsSaid));
    }

    /// <summary>
    /// <paramref name="step"/> as <paramref name="record"/>, the log's own of it, counts it: how it stands, when it began and
    /// ended, and what tells whether it is at work, as the record says them (<see cref="FlowStepTally"/>); null where the log
    /// holds none.
    /// </summary>
    /// <param name="step">The step as the snapshot says it.</param>
    /// <param name="record">Its record, as the log holds it.</param>
    private static FlowSnapshotStep? AsHeld(FlowSnapshotStep step, FlowStepRecord? record)
        => record is null ? null : step with
        {
            State = FlowRecordNames.Of<FlowInstanceState>(record.State),
            StartedAt = record.StartedAt,
            FinishedAt = record.FinishedAt,
            EndedFor = record.EndedFor,
            Question = record.Question,
        };

    /// <summary>
    /// The steps of <paramref name="snapshot"/> whose own record waits on the run's questions, by instance id: each carries out
    /// an answer no whole write of them holds (<see cref="CarriesOutAnUnwrittenAnswer"/>), so its record is owed with them. One
    /// look at each step an answer is held unwritten of: for the line held to the whole log (<see cref="LineOf"/>) alone, never
    /// for a line made of what changed.
    /// </summary>
    /// <param name="snapshot">The run whole.</param>
    private IEnumerable<string> WaitingOnTheQuestions(FlowSnapshot snapshot)
        => Work.Each(_answersUnwritten.Keys)
            .Concat(_updatesUnwritten.Count == 0 ? [] : Work.Each(snapshot.Recorded).Where(step => step.RaisedByUpdate is not null).Select(step => step.Instance))
            .Distinct(StringComparer.Ordinal)
            .Where(instance => snapshot.StepOf(instance) is { } step && CarriesOutAnUnwrittenAnswer(step) is not null);

    /// <summary>
    /// Whether <paramref name="step"/> changed by its machine's hold or let-go alone since the write these records last made
    /// (<see cref="FlowSnapshotStep.Hold"/>): the step that write said is the very one said before the hold. Such a step is
    /// written by its hold alone (<see cref="FlowStepsLine.Holds"/>), never its record whole, and no file of its own is: its
    /// record grows with every let-go, so a step held and let go n times is written in bytes linear in n. One look.
    /// </summary>
    /// <param name="step">The step as the snapshot to write says it.</param>
    private bool HeldAlone(FlowSnapshotStep step)
        => step is { Hold: not null, HeldOver: { } over }
            && over.TryGetTarget(out var before)
            && _written is { } written
            && ReferenceEquals(written.Snapshot.StepOf(step.Instance), before);

    /// <summary>
    /// The run's state whole, from the coordinator's snapshot, as a reader of the run's records reads it
    /// (<see cref="OrchestrationStore.ReadFlow"/>): its facts (<see cref="FactsOf"/>), every step's record
    /// - one that has not started with what holds its whole class or the run, and the quiet, a claim past its tree's place, or
    /// its queue's word where the admission walk did not decide it, said in it (<see cref="FlowWaitsStanding.Over(FlowStepRecord, Func{FlowWaitClass?}, Func{FlowWaitHold, bool}, Func{string, int?}, Func{long?}, DateTimeOffset)"/>) -
    /// and what starts next, worked out of them as every reader does (<see cref="FlowAdmissionOrder.Next"/>).
    /// </summary>
    /// <param name="snapshot">The run whole.</param>
    public FlowFile FlowOf(FlowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        Func<string, string, int?>? order = null;
        IReadOnlyList<FlowStepRecord> steps = [.. snapshot.Recorded.Select(step => snapshot.Waits.Over(
            RecordOf(step, snapshot.Ids),
            () => step.WaitClass,
            hold => hold.CoversStep(step.Instance, step.Type, step.RaisedBy, snapshot.Ids),
            other => (order ??= FlowAdmissionOrder.Among([.. snapshot.Recorded.Select(said => (said.Instance, FlowAdmissionOrder.Of(said)))]))(step.Instance, other),
            () => step.Recorded,
            snapshot.At))];
        return FlowFile.Of(FactsOf(snapshot), _context.Inputs, steps, FlowAdmissionOrder.Next(steps), FlowRedirectRecord.Held(snapshot.Redirects));
    }

    /// <summary>
    /// The run's state whole, from the coordinator's snapshot, each step's record its own, as the log of them keeps it: what a
    /// line is made of where it is held to the log - each step of <paramref name="alone"/>, held alone
    /// (<see cref="HeldAlone"/>), as the write before its hold said it, and each of <paramref name="waiting"/>, whose own record
    /// waits on the run's questions (<see cref="WaitingOnTheQuestions"/>), as <paramref name="held"/> says it, or not at all
    /// where it says none.
    /// </summary>
    /// <param name="snapshot">The run whole.</param>
    /// <param name="redirects">The redirects the state is to say the run owes.</param>
    /// <param name="alone">The steps held alone.</param>
    /// <param name="held">What the log holds; null where it holds no line.</param>
    /// <param name="waiting">The steps waiting on the questions, by instance id.</param>
    private FlowFile OwnOf(FlowSnapshot snapshot, RecordEntries<FlowRedirectRecord> redirects, IReadOnlyCollection<FlowSnapshotStep> alone, FlowStepsHeld? held, ImmutableHashSet<string> waiting)
    {
        var before = alone.Count == 0 ? null : new HashSet<FlowSnapshotStep>(alone, ReferenceEqualityComparer.Instance);
        IReadOnlyList<FlowStepRecord> steps = [.. snapshot.Recorded
            .Select(step => waiting.Contains(step.Instance)
                ? held?.Steps.Of(step.Instance)
                : RecordOf(before?.Contains(step) == true ? _written!.Value.Snapshot.StepOf(step.Instance)! : step, snapshot.Ids))
            .OfType<FlowStepRecord>()];
        return FlowFile.Of(FactsOf(snapshot), _context.Inputs, steps, FlowAdmissionOrder.Next(steps), redirects) with { Origins = FlowOrigin.Said(OriginsOf(snapshot.Recorded), new HashSet<long>()).ToDictionary(origin => origin.Number) };
    }

    /// <summary>Where each value <paramref name="steps"/> carry on came from.</summary>
    private static IEnumerable<FlowOrigin> OriginsOf(IEnumerable<FlowSnapshotStep> steps) => steps.SelectMany(step => step.Origins ?? []).Select(origin => origin.Origin);

    /// <summary>The run's facts, from the coordinator's snapshot: no step of it is looked at, and the log of them is named as the facts are written.</summary>
    /// <param name="snapshot">The run whole.</param>
    private FlowState FactsOf(FlowSnapshot snapshot)
        => new(
            FlowState.CurrentSchema,
            _context.Run,
            _context.Definition.Name,
            _context.DefinitionDigest,
            snapshot.Status.ToString(),
            snapshot.Spent,
            snapshot.BudgetGranted,
            _context.StartedAt,
            _context.StartCommit,
            _context.Branch,
            snapshot.Pause,
            snapshot.Hold,
            true,
            snapshot.StoppingSince,
            snapshot.Starting ? true : null,
            _held.Handed,
            _held.Closed,
            _held.Acted,
            _held.TakenBack,
            Turns: _spend.Place);

    /// <summary>
    /// One step's own record, from the coordinator's snapshot of it: in a run this build began, whose instances are keys,
    /// with its link to the instance it stands in (<see cref="FlowInstanceTree.LinkOf"/>), so a reader holds the run's
    /// instances again from their records alone.
    /// </summary>
    /// <param name="step">The step, whole.</param>
    /// <param name="ids">The run's instances, as the engine holds them.</param>
    public static FlowStepRecord StepRecordOf(FlowSnapshotStep step, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(step);

        var record = new FlowStepRecord(
            step.Instance,
            step.Place.Name,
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
            step.Output?.Copy(),
            step.Item.IsMissing ? null : step.Item.ToNode(),
            step.Index,
            step.Iteration,
            step.Assumptions is [_, ..] assumed ? [.. assumed] : null,
            step.Handlers,
            step.HandledBy,
            step.Leftover?.Copy(),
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
            step.EndedFor,
            step.PieceOf,
            step.AgainOf,
            step.Skills,
            step.Graph?.Copy(),
            step.AttemptBegan,
            step.EndedIn,
            step.ReportedIn,
            step.ReportedTreeIn,
            step.Inputs?.Copy().AsObject(),
            step.Decided,
            step.Measure,
            step.DrawnIn,
            step.Counted,
            step.Thread,
            step.RaisedByAttempt,
            step.Reruns,
            step.Retried,
            step.CarriesOn,
            step.InPlaceOf,
            step.MayCarryOn,
            step.MayCarryOnAlone,
            step.AnsweredFor)
        {
            Place = step.Place.Index,
            Turn = step.Place.Turn == step.Place.Index ? null : step.Place.Turn,
            Failing = step.Failing,
            PlansFor = step.PlansFor,
            PastTheCap = step.PastTheCap,
            AdmissionOwed = step.AdmissionOwed,
            SkippedOverItsFailure = step.SkippedOverItsFailure,
            LeavesItsIssue = step.LeavesItsIssue,
            MendsABlocker = step.MendsABlocker,
            SolvedSince = step.SolvedSince,
            WaitsCut = step.WaitsCut,
            WaitsLetGo = step.WaitsLetGo,
            Behind = step.Behind,
            ShownBefore = step.ShownBefore,
            ChecksToo = step.ChecksToo,
            Verdicts = (JsonObject?)step.Verdicts.Copy(),
            CheckedIn = step.CheckedIn,
            CheckedAlone = step.CheckedAlone,
            OwnPool = step.OwnPool,
            TookOut = step.TookOut,
            Joined = step.Joined,
            FirstAttemptBegan = step.FirstAttemptBegan,
            Origins = step.Origins?.Select(origin => new FlowOriginNamed(origin.Name, origin.Origin.Number)).ToList(),
            Queue = step.Queue,
            OwnTree = step.OwnTree,
            ToldKept = step.ToldKept,
        };

        if (!ids.Keyed)
        {
            return record;
        }

        var (parent, mark) = ids.LinkOf(step.Instance);
        return record with { Parent = parent, Mark = mark };
    }

    /// <summary>
    /// Where one step's own directory is: inside the agent it names with <c>in</c> or <c>of</c> - a reason step's once it
    /// started, for it has one from then on, that or the engine's own read-only agent made for it - and under the run for
    /// every step that names none, a reason step whose agent is not named yet, or that ended before it was, among them (<see cref="OrchestratorLayout.InstanceDirectory(IFileSystem, string, string?)"/>).
    /// </summary>
    /// <param name="step">The step, whole.</param>
    public string StepDirectoryOf(FlowSnapshotStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return _layout.InstanceDirectory(_fileSystem, step.Instance, step.Agent);
    }

    /// <inheritdoc/>
    public void Spent(string instance, int attempt, FlowTurnSpend turn)
        => _spend.Append(new FlowSpentLine(_clock.GetUtcNow(), instance, attempt, turn));

    /// <summary>
    /// Ends a pass: the run's plan and its status, <c>workflow-plan.jsonl</c> and <c>workflow.json</c>, written of the newest
    /// change where anything but its time differs from the ones last written (<see cref="WorkflowStatusWriter.Write"/>), then
    /// every line of the run's events written since
    /// the last pass put on the disk.
    /// </summary>
    public void Flush()
    {
        WriteOwedStatus();
        _events.Flush();
    }

    /// <summary>Writes the status of the newest change written since it was last written, where there is one, as the disk says the run (<see cref="AsTheDiskSays"/>).</summary>
    private void WriteOwedStatus()
    {
        if (_owed is { } owed)
        {
            _status.Write(AsTheDiskSays(owed), _clock.GetUtcNow());
            _owed = null;
        }
    }

    /// <summary>
    /// Closes the run's records: its plan and status written where a change since the last pass owes them, the log of its
    /// steps and the one of its turns' spend, whose every line is on the disk already, and its event log, every line
    /// put on the disk first and its last line whole. The close runs as
    /// a session leaves by a failure too, so it never throws what its plan, its status or its flush met over the one leaving - its
    /// code and its trace are the session's answer - and whatever either meets, every log is closed all the same: a failure
    /// no place made (<see cref="KnownCauses.Unplaced"/>) - a file's, or a refusal of the plan's write, whose log could not be
    /// read or the run's section entered - is said as a warning, for the run's state holds every change and the lines are
    /// the system's still, only a power loss before they reach the disk losing them; a place the walk could not see past, or
    /// a refusal carrying one, a defect - a status the store refuses to write, for it would not read back - and memory that ran out are handed,
    /// once every log is closed, to whoever is told of the close, for the session's way out to say beside what leaves it,
    /// neither hiding the other (<see cref="FlowRunLeaving.Closing"/>), and raised by the close itself only where no one is
    /// told. The closing of each log is heard so too: a failure no place made said, anything else handed beside what the close met
    /// before it, in the order they were met, never thrown in the place of the failure the session leaves by. A session that
    /// ends in order flushed its last pass already (<see cref="Flush"/>), whose failure it heard.
    /// </summary>
    public void Dispose()
    {
        Exception? met = null;

        try
        {
            try
            {
                WriteOwedStatus();
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                _warn?.Invoke($"the run's plan and status, {_layout.WorkflowPlanFile} and {_layout.WorkflowStatusFile}, could not be written as its records closed: {ex.Message.TrimEnd('.')}; the run's state holds every change, and the next session writes them");
            }
            catch (Exception kept)
            {
                // Whatever is no such failure - a place, a defect, memory that ran out (KnownCauses.EndsTheWork) - is the
                // session's way out's to say, as the start hands a place on: never thrown here over the failure in flight.
                met = kept;
            }

            try
            {
                _events.Flush();
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                _warn?.Invoke($"the run's events written since its last pass could not be put on the disk as its records closed: {ex.Message.TrimEnd('.')}; they are written, and only a power loss before they reach the disk would lose them");
            }
            catch (Exception kept)
            {
                met = KnownCauses.BesideFailure(met, kept);
            }
        }
        finally
        {
            try
            {
                Closed(_steps.Dispose, $"the run's step log, {_layout.StepsFile},");
            }
            finally
            {
                try
                {
                    Closed(_events.Dispose, $"the run's event log, {_layout.EventsFile},");
                }
                finally
                {
                    try
                    {
                        Closed(_spend.Dispose, $"the log of what the run's turns spent, {_layout.SpendFile},");
                    }
                    finally
                    {
                        _closing?.Invoke(_held, met);
                    }
                }
            }
        }

        if (met is not null && _closing is null)
        {
            ExceptionDispatchInfo.Throw(met);
        }

        // One log's close: a failure no place made said, anything else kept beside what the close met before it.
        void Closed(Action close, string log)
        {
            try
            {
                close();
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                _warn?.Invoke($"{log} could not be closed as the run's records closed: {ex.Message.TrimEnd('.')}; every line of it is written, and only a power loss before they reach the disk would lose them");
            }
            catch (Exception kept)
            {
                met = KnownCauses.BesideFailure(met, kept);
            }
        }
    }

    /// <summary>
    /// Writes one step's own files: its handoff where one is owed it (<see cref="_handoffsOwed"/>), its output, validated, then its record, in
    /// the step's own directory - in a run this build began, with its link alone (<see cref="FlowStepRecord.Parent"/>,
    /// <see cref="FlowStepRecord.Mark"/>), as the run's record keeps it: one length at any depth, the whole spelling made
    /// where it is said, never copied into each record, which would grow every write of a deep run's steps with their depth.
    /// Its log of tellings is looked at and cut where its record says it ends before anything of the change is written
    /// (<see cref="ToldLogOf"/>), so a log cut or removed under the session refuses the change with nothing of it written.
    /// </summary>
    /// <param name="step">The step, as the change has it.</param>
    /// <param name="ids">The run's instances, as the engine holds them.</param>
    /// <param name="asks">The question the step's attempt asks, where this is the write of its record before that question is on the disk; null for every other write.</param>
    /// <exception cref="HarnessException">The step's log of tellings does not hold what its record names (<see cref="HarnessExit.Refused"/>); nothing was written.</exception>
    private void WriteStepFiles(FlowSnapshotStep step, FlowInstanceTree ids, FlowQuestionEntry? asks = null)
    {
        // A record that carries out an answer the run's questions hold nowhere on the disk yet is written after them, never
        // before: owed with them, what their write met raised (CarriesOutAnUnwrittenAnswer).
        if (CarriesOutAnUnwrittenAnswer(step) is { } questionsFailed)
        {
            ExceptionDispatchInfo.Throw(questionsFailed);
        }

        // Nor is one that says a redirect decided, made or let go written before the state that says so of the redirect.
        WaitForTheState(_stateFailed is not null && SaysMoreOfARedirect(step));

        var directory = StepDirectoryOf(step);

        using var told = ToldLogOf(step, directory, ids);

        _fileSystem.CreateDirectory(directory);

        if (_handoffsOwed.Contains(step.Instance))
        {
            WriteHandoffFile(step);
            _ = _handoffsOwed.Remove(step.Instance);
        }

        if (step.Output is not null)
        {
            JsonStateFile.Write(_fileSystem, Path.Combine(directory, OrchestratorLayout.StepOutputFileName), step.Output, CancellationToken.None, JsonStateFile.LineOptions);
        }

        // Its tellings before its record, the lines told since its log was last written appended to it, so the record names
        // only lines that are there.
        KeepTheTellings(step.Instance, directory, told);

        // The question its attempt asks, in the one write of its record that goes before that question is on the disk
        // (IFlowRecords.StepAnswered), and in no record any other write makes of the step's snapshot.
        var record = asks is null ? RecordOf(step, ids) : RecordOf(step, ids) with { Asking = asks };

        // A step that waits on a question no whole write of the run's log of questions holds yet says it in its record
        // (_questionsUnwritten): its record never waits on a question the disk holds nowhere.
        if (record.Asking is null && UnwrittenWaitedOn(step) is { } unwritten)
        {
            record = record with { Asking = unwritten };
        }

        // What it kept that the run's record of affected tests lacks is in its own record, for the resume to keep there.
        if (KeepingOf(step.Instance) is { } keeping)
        {
            record = record with { Keeping = keeping };
        }

        _store.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), record);

        if (record.Asking is { } held)
        {
            _askedOnRecord[step.Instance] = held.Id;
        }
        else
        {
            _ = _askedOnRecord.Remove(step.Instance);
        }

        // The handoff is spent where the record says the step holds none: the file is removed once the attempt it was
        // written for has been given it, and the record is the truth of whether it holds one.
        var handoff = Path.Combine(directory, OrchestratorLayout.HandoffFileName);

        if (step.Handoff is null && _fileSystem.KindOf(handoff) == PathKind.File)
        {
            FileHolds.RemoveRecord(_fileSystem, handoff);
        }
    }

    /// <summary>
    /// One step's own record, from the coordinator's snapshot of it (<see cref="StepRecordOf"/>), naming how far its log of
    /// tellings reads as these records last wrote it: what every record these records write says of the step, its own and
    /// the run's log of its steps alike.
    /// </summary>
    private FlowStepRecord RecordOf(FlowSnapshotStep step, FlowInstanceTree ids)
        => StepRecordOf(step, ids) with { ToldKept = _toldKept.GetValueOrDefault(step.Instance) ?? step.ToldKept };

    /// <summary>
    /// What one write does to a step's log of tellings, decided once (<see cref="ToldLogOf"/>) and acted on as decided
    /// (<see cref="KeepTheTellings"/>): the log made whole of every line the step holds, or the lines past where it reads
    /// appended to it, open for them.
    /// </summary>
    /// <param name="Lines">Every line the step holds.</param>
    /// <param name="Appends">The log, open where its record says it ends, and the first line it does not hold; null where the log is made whole.</param>
    private sealed record ToldChange(IReadOnlyList<FlowStepToldLine> Lines, (AppendLog Log, int From)? Appends) : IDisposable
    {
        /// <summary>Lets go of the log, where it was opened to append to.</summary>
        public void Dispose() => Appends?.Log.Dispose();
    }

    /// <summary>
    /// What this write does to <paramref name="step"/>'s log of tellings, in <paramref name="directory"/>
    /// (<see cref="OrchestratorLayout.StepToldFileName"/>), decided here alone: nothing where no line is new, null; the log
    /// made whole where the step's record names none - told first in this session; an earlier build's, whose tellings were
    /// its own, the resume made whole (<see cref="FlowResume.Load"/>); else each line past where the log reads appended, the
    /// log opened where its record says it ends - cutting what a crash between the log's write and the record's left past
    /// it. It is opened before anything of the change is written, so a
    /// log that does not hold what its record names refuses the change with nothing of it written. The log, opened anew at
    /// each write, waits for as long as another open holds it - a program that looks at it - whatever stop came, as every
    /// record of what happened does. A log its record names that is not there - nothing made in its place, as the opening of
    /// a log its record names the bytes of keeps (<see cref="AppendLog.OpenOnceFree(IFileSystem, string, long, Action{WaitTold}, TimeProvider, CancellationToken, GivenNone)"/>) -
    /// or that no longer holds what its record names is refused as a resume refuses it (<see cref="OrchestrationStore.StepToldNotHeld"/>).
    /// </summary>
    /// <exception cref="HarnessException">The log does not hold what the step's record names (<see cref="HarnessExit.Refused"/>).</exception>
    private ToldChange? ToldLogOf(FlowSnapshotStep step, string directory, FlowInstanceTree ids)
    {
        var lines = step.Told ?? [];
        var kept = _toldKept.GetValueOrDefault(step.Instance) ?? step.ToldKept;

        if ((kept?.Lines ?? 0) >= lines.Count)
        {
            return null;
        }

        if (kept is null)
        {
            return new ToldChange(lines, Appends: null);
        }

        var file = Path.Combine(directory, OrchestratorLayout.StepToldFileName);

        try
        {
            return new ToldChange(lines, (AppendLog.OpenOnceFree(_fileSystem, file, kept.Bytes, Waits.Told, _clock, CancellationToken.None, GivenNone.Stands), kept.Lines));
        }
        catch (LogCutException cut)
        {
            throw OrchestrationStore.StepToldNotHeld(file, ids.Said(step.Instance), kept, cut.Missing);
        }
    }

    /// <summary>
    /// Writes what <see cref="ToldLogOf"/> decided of the log of tellings of the step <paramref name="instance"/>, in
    /// <paramref name="directory"/>: each line past where the log reads appended to it once, so a step told by as many
    /// updates as a run takes writes what they are, never every telling again at each write of its record; or the log made
    /// of every line the step holds, whole (<see cref="OrchestrationStore.MakeStepTold"/>). Nothing where nothing was.
    /// </summary>
    private void KeepTheTellings(string instance, string directory, ToldChange? told)
    {
        if (told is null)
        {
            return;
        }

        if (told.Appends is not var (log, from))
        {
            _toldKept[instance] = _store.MakeStepTold(directory, told.Lines);
            return;
        }

        for (var at = from; at < told.Lines.Count; at++)
        {
            log.Append(OrchestrationStore.StepToldLineOf(told.Lines[at]));
        }

        _toldKept[instance] = new FlowStepToldKept(told.Lines.Count, log.Length);
    }

    /// <summary>Writes one step's handoff, in its own directory, from the coordinator's record of it.</summary>
    private void WriteHandoffFile(FlowSnapshotStep step)
    {
        if (step.Handoff is not { } handoff)
        {
            return;
        }

        _fileSystem.WriteAllTextAtomic(Path.Combine(StepDirectoryOf(step), OrchestratorLayout.HandoffFileName), handoff.Text + "\n", CancellationToken.None);
    }
}
