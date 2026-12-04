using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How every time a run's records hold is written and read - <c>flow.json</c>, each <c>step.json</c>,
/// <c>workflow.json</c>, <c>pre-existing-issues.json</c>, the events, <c>questions.json</c>, <c>stop.json</c>,
/// <c>inbox.json</c>, the owner and the report: UTC, <c>yyyy-MM-dd HH:mm:ss</c> (the user, 2026-10-17: "sql datetime"),
/// so a client parses one form. A time a record keeps that has not come yet is written <see langword="null"/>, never
/// left out, so every entry has the same members: each such member says so with
/// <see cref="JsonIgnoreCondition.Never"/>, which the state files' own rule of leaving nulls out would otherwise drop.
/// </summary>
public sealed class FlowTimeConverter : JsonConverter<DateTimeOffset>
{
    /// <summary>The one form a time is written in.</summary>
    public const string Form = "yyyy-MM-dd HH:mm:ss";

    /// <summary>A time in the one form, as a document that writes it by hand (the report's) writes it.</summary>
    /// <param name="at">The time.</param>
    public static string Written(DateTimeOffset at) => at.ToUniversalTime().ToString(Form, CultureInfo.InvariantCulture);

    /// <summary>Reads a time as it is written; anything else refuses, for a record is never guessed at.</summary>
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String
            && DateTimeOffset.TryParseExact(reader.GetString(), Form, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : throw new JsonException($"a time is written '{Form}' (UTC)");

    /// <summary>Writes a time in the one form.</summary>
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        => writer.WriteStringValue(Written(value));
}

/// <summary>
/// How a run's records spell the engine's own values - an instance's state, the run's status, an event's kind: each
/// list owned once, by the engine's enumeration, and a record's member held to exactly one of its names. Never a
/// number, never two names joined, never a name the engine does not have - which <see cref="Enum.TryParse{TEnum}(string?, out TEnum)"/>
/// would all let through - so a record that says something the engine cannot mean is refused, not guessed at.
/// </summary>
public static class FlowRecordNames
{
    /// <summary>Whether <paramref name="name"/> is exactly the name of one of <typeparamref name="T"/>'s values.</summary>
    /// <typeparam name="T">The engine's enumeration that owns the list.</typeparam>
    /// <param name="name">The name a record holds.</param>
    public static bool Is<T>(string? name)
        where T : struct, Enum
        => name is not null && Enum.GetNames<T>().Contains(name, StringComparer.Ordinal);

    /// <summary>The value <paramref name="name"/> names; refused where it is not exactly one of <typeparamref name="T"/>'s names.</summary>
    /// <typeparam name="T">The engine's enumeration that owns the list.</typeparam>
    /// <param name="name">The name a record holds, read strictly already.</param>
    /// <exception cref="InvalidOperationException"><paramref name="name"/> is not one of the names.</exception>
    public static T Of<T>(string name)
        where T : struct, Enum
        => Is<T>(name)
            ? Enum.Parse<T>(name)
            : throw new InvalidOperationException($"'{name}' is not one of the {typeof(T).Name} names a run's records hold: {string.Join(", ", Enum.GetNames<T>())}.");
}

/// <summary>
/// One event of a run, as <c>events.jsonl</c> holds it: what changed, whole, one JSON object to a line, append-only.
/// History, never truth - the state files are the truth, and they are written before the event that tells of them.
/// </summary>
/// <param name="Seq">The event's number in the run, from 1.</param>
/// <param name="At">When it happened.</param>
/// <param name="Kind">What kind of event it is: one of <see cref="FlowChangeKind"/>'s names in camelCase (<see cref="KindOf"/>).</param>
/// <param name="Instance">The step instance it tells of; null for the run's own events.</param>
/// <param name="Step">The instance's declaration path; null where no instance is named.</param>
/// <param name="From">The state the instance stood in before it; null where none applies.</param>
/// <param name="To">The state the instance stands in now; null where none applies.</param>
/// <param name="Attempt">Which attempt of the instance's visit the event tells of; null for the run's own events.</param>
/// <param name="Detail">What the event says in words, where the kinds alone cannot.</param>
/// <param name="Session">
/// The run's session the event belongs to, from 1, one more for each session the run's engines drive: what its start wrote
/// - held, or at once before the session was driven - among it, and what was written after its end and before the next
/// session's, which the time between the two runs over (<see cref="FlowRunReport"/>); null in an event an older build wrote,
/// which named none.
/// </param>
public sealed record FlowEvent(
    int Seq,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string Kind,
    string? Instance = null,
    string? Step = null,
    string? From = null,
    string? To = null,
    int? Attempt = null,
    string? Detail = null,
    int? Session = null)
{
    /// <summary>Every kind of event a run appends: one for each kind of change the coordinator hands the records, and no other.</summary>
    public static readonly IReadOnlyList<string> Kinds = [.. Enum.GetValues<FlowChangeKind>().Select(KindOf)];

    /// <summary>The kind an event of <paramref name="change"/> is written as: its name in camelCase.</summary>
    /// <param name="change">What changed.</param>
    public static string KindOf(FlowChangeKind change)
        => Enum.IsDefined(change)
            ? JsonNamingPolicy.CamelCase.ConvertName(change.ToString())
            : throw new ArgumentOutOfRangeException(nameof(change), change, "not a change a run records");

    /// <summary>What is wrong with this event; null when nothing is.</summary>
    public string? Problem()
        => Seq < 1 ? $"its seq is {Seq.ToString(CultureInfo.InvariantCulture)}, and the first event of a run is 1"
            : !Kinds.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is not an event a run writes"
            : !FlowInstanceId.IsWellFormed(Instance ?? "step") && Instance is not null ? $"'{Instance}' is not an instance id"
            : Session is < 1 ? $"its session is {Session.Value.ToString(CultureInfo.InvariantCulture)}, and a run's first session is 1"
            : null;
}

/// <summary>
/// A step's own record, <c>step.json</c> in its directory - the run's or an agent's, as the rule places it: the full
/// record of that step, written first, so after a crash it can differ from the index only by being ahead of it.
/// </summary>
/// <param name="Instance">The instance's id, as <see cref="FlowInstanceId"/> spells it.</param>
/// <param name="Step">The declaration's path among the flow.</param>
/// <param name="Group">Whether this is a group's own record - of an expansion or of an iteration.</param>
/// <param name="State">How the instance stands: one of <see cref="FlowInstanceState"/>'s names, exactly.</param>
/// <param name="Attempt">Which attempt of this visit has run: 1 for the first, one more for each retry.</param>
/// <param name="Visit">Which visit of the step this is.</param>
/// <param name="Answers">The answers the questions of this visit were given, in the order they were given.</param>
/// <param name="WaitsOn">What the instance waits on, where it waits: a dependency, a claim, a counter, a question, the resume.</param>
/// <param name="Assumptions">
/// What the step's agents assumed where a person could have told it, of every attempt of the visit - the envelope's own
/// shape of each - read as <c>&lt;step&gt;.assumptions</c> and written into the run's own <c>run.assumptions</c>; null
/// where nothing was.
/// </param>
/// <param name="Type">The step's type; null for a group's own record.</param>
/// <param name="StartedAt">When this attempt began; written null until it has.</param>
/// <param name="FinishedAt">When the instance ended; written null until it has.</param>
/// <param name="Exit">The code the step's own work ended with; null until it has.</param>
/// <param name="Error">Why the step ended as it did, where the code alone cannot say.</param>
/// <param name="SkippedBecause">Why the flow decided not to run it, where it is Skipped.</param>
/// <param name="NotRunBecause">Why the run never reached it, where it is NotRun.</param>
/// <param name="Failure">
/// Where a failure left the run (<see cref="FlowFailure"/>): <c>passedOver</c> (the run went on over it), <c>endedRun</c>
/// (it ended the session failed, and the next session runs it again unless an answer <c>fail</c> ended it),
/// <c>owed</c> (it ended while a pause recorded what it left running, and its handlers and policy are the next
/// session's to make) or <c>takenByGroup</c> (its group took it); null for every other ending.
/// </param>
/// <param name="EndedByQuestion">The kind of the question whose <c>fail</c> answer ended this step, where one did.</param>
/// <param name="Agent">The agent the step works in - as its <c>in</c> or <c>of</c> names, made by its create-agent - where it names one.</param>
/// <param name="Made">
/// The agent the step makes - a create-agent step's, or the read-only one of its own a reason step works in: named by the
/// engine and written here, with <paramref name="Model"/>, before anything makes it, so the step run again asks for the
/// same agent; null for a step that makes none, and for one whose name is spent.
/// </param>
/// <param name="Question">The id of the question the step asks and no answer has come for; null where none is open.</param>
/// <param name="Handoff">The handoff a stop left, where one was written: who wrote it and why.</param>
/// <param name="Output">The step's output, as later steps read it; null where it wrote none.</param>
/// <param name="Item">The work item of the <c>forEach</c> this instance is one of; null outside every one.</param>
/// <param name="Index">The item's index, from 0; null outside every <c>forEach</c>.</param>
/// <param name="Iteration">The iteration of the <c>repeat</c> this instance is one of, from 1; null outside every one.</param>
/// <param name="Handlers">What the ending of this step owes and owes no longer: each handler declared beside it, and where it stands - <c>owed</c>, <c>raised</c>, <c>done</c>, <c>passed</c> or <c>left</c> (<see cref="FlowHandlerState.States"/>).</param>
/// <param name="HandledBy">The handler that took this step's failure, where one did: its name; the question whose answer accepted its ending at a bound, where it did that.</param>
/// <param name="Leftover">What a repeat that ended with its until still false says it left, as its leftover expression read it; null where the loop names none.</param>
/// <param name="RaisedBy">The instance whose ending raised this one - a handler's source; the step whose failure a visit of the recovery took, or the triage whose issue it fixes; the step that reported the issue a triage triages - null for every step the schedule starts. Only a handler is one its source's ending waits on: the source's <paramref name="Handlers"/> name it.</param>
/// <param name="Direction">The fix a person gave for the failure this instance's recovery works on, where recoveryBound was answered direct; null on every other visit.</param>
/// <param name="NotRunCause">
/// Which kind of reason the step is NotRun for, one of <see cref="FlowNotRunCause"/>'s names exactly: a resume runs one
/// NotRun because the run ended before it (<c>RunEnded</c>), and one whose failed dependency runs again, and leaves one a
/// standing failure or its group's failure blocks, and one whose agent was never made (<c>AgentNotMade</c>); null for
/// every other state.
/// </param>
/// <param name="Issue">The pre-existing issue this instance was raised to triage, whole, as the reporting step reported it; null for every step the schedule starts.</param>
/// <param name="IssuesOwed">
/// The pre-existing issues this step reported whose triage is not raised yet - a pause or a stop was under way, or the
/// record was written before the triage was - in the order reported; the next session raises them. Null where none is owed.
/// </param>
/// <param name="LeftBy">
/// The handler whose redirect sent the run back past this visit, by its instance id: a resume draws the step's next visit
/// where this one is still its newest. Null where no redirect left it.
/// </param>
/// <param name="Cause">
/// What its code alone cannot say of its ending, one of <see cref="OutcomeCause"/>'s names exactly: <c>LockHeld</c> for a
/// refusal whose only obstacle was a lock another run held, which the retry table runs again and a run that ended on it
/// counts as incomplete (21). Null for every other ending.
/// </param>
/// <param name="Model">The model the agent a create-agent step makes is made for, written with <paramref name="Made"/>; null where that is.</param>
/// <param name="Copied">
/// A leg step's: true once every leg of its attempt that works in a copy has it, and every one in the tree itself has
/// ended, so the tree is let go while the legs work on; null until then, and for every other step.
/// </param>
/// <param name="Targets">
/// A step of targets' (<see cref="WorkflowStep.WorksOnTargets"/>): each target, in the order of their names, with where it stands, how many
/// attempts its turn ran and how it ended - what a resume goes on from, at the first whose turn has not ended; null for
/// every other step, and before it starts.
/// </param>
/// <param name="RaisedByUpdate">
/// The plan update this instance was raised to plan, by its id - the visit of the step the <c>amend</c> block names; null
/// for every step an update did not raise.
/// </param>
/// <param name="Told">Each telling of the step by a plan update: the update, when, and the way it reached it; null where none did.</param>
/// <param name="EndedFor">
/// The plan update a piece of which ended this visit in order, by its id: a step in flight in an instance of the work-item
/// group the piece brought to rest, from when it was stopped, and that instance's own group record from the moment the
/// piece marked it - running while it is brought to rest, stopped once it has come to rest. Its visit is over: no session
/// runs it again, its group counts it ended, and its work is done again or taken back in the instance visited in its
/// place. Null for every other instance.
/// </param>
/// <param name="PieceOf">
/// An instance of the work-item group's own record: the plan update whose piece it carries or withdrew, by its id - one
/// made for the piece, given its item in the place of its own, joined at the check that opens a round, brought to rest
/// for it, or visited again for it; the piece is that update's entry's piece of the instance's work item. Null for every
/// other record.
/// </param>
/// <param name="AgainOf">An instance of the work-item group's own record: the instance it visits again in its place and with its agent, by its id; null where it visits none.</param>
/// <param name="Skills">
/// Every skill the step's agent was given, each once, of every attempt of the visit: its name, the place it was found, its
/// <c>SKILL.md</c>, the SHA-256 of the file and of the folder as handed over, and where the folder was put; null where it
/// was given none.
/// </param>
/// <param name="Graph">
/// What the step's codebase graph gave and what it saved: its mode, its view, what the map and the pack cost,
/// what the tool served, and what the agent still read whole; null where the step was given no graph.
/// </param>
/// <param name="AttemptBegan">
/// Where the latest attempt began in the run's own order of instances drawn, attempts begun and instances ended - one
/// count for all three, carried across sessions - so which came first is never a question of the clock; null where no
/// attempt began yet.
/// </param>
/// <param name="EndedIn">Where the instance ended in that order; null where it has not ended.</param>
/// <param name="ReportedIn">
/// A triage instance's: where the attempt that reported its issue began in that order, as it was when the triage was
/// raised - what the triage's reporter met the issue after reads, however often that step is run again later; null for
/// every other record.
/// </param>
/// <param name="Inputs">
/// The record of the scope a used workflow's members run in - a use's block, one item or iteration of one, a handler
/// that is one: what its <c>with</c> filled the used workflow's inputs with, as that session read them, which a resume
/// gives back to the scope rather than reading the with values again over what has run since. Null for every other
/// record, and for one whose with values could not be read.
/// </param>
/// <param name="Decided">
/// The record of an iteration of a repeat that decides at a step of its own (<c>decideAfter</c>): the decision read at
/// that step's ending, and the visit it was read at; null until one is read, and for every other record.
/// </param>
/// <param name="Measure">
/// What the instance's work measured, written by the engine as it runs: when it was ready, how long it waited and for
/// what, and what each of its attempts used - the model that served it, the tokens of every kind, the dollars at the
/// price of that moment. Null until the engine draws the instance, and for a step that never ran.
/// </param>
/// <param name="DrawnIn">
/// Where the pass that drew the instance stands in that same order: every step one pass of the engine frees takes the
/// one count, so a resume ranks what waits by the pass that freed it as the session before did; null until the engine
/// draws it, or where a record written before the order was kept says none.
/// </param>
/// <param name="Counted">
/// The record of a repeat a plan update was planned in: where its own bound counts from (<see cref="FlowLoopCount"/>),
/// so every session holds the loop to the same count; null for every other record, and for a loop no update was
/// planned in, whose bound counts every iteration.
/// </param>
/// <param name="Thread">
/// The record of a visit of the recovery: what it puts right (<see cref="FlowRecoveryThread"/>), decided as the visit was
/// made and written with its first record, so a resume goes on in the thread the session that made it chose - the
/// visits that go on with one diagnostician's conversation and work in its agent are the same in every session. Null
/// for every other record, and for a visit a build that kept none recorded: a resume reads its thread from the visits,
/// the duplicates and the joins that had ended when it was made.
/// </param>
/// <param name="RaisedByAttempt">
/// A handler's or a recovery's visit: the attempt of the instance <paramref name="RaisedBy"/> names whose ending raised
/// it, written with its first record - a source run again as a new attempt raises its handlers anew for that attempt's
/// ending, so which raise answers which ending is read from here. Null for every other record, and for a visit a build
/// that kept none recorded: the attempt of a handler's is read once from its source's record
/// (<see cref="FlowInstance.AttemptRaisedFor"/>) by the first resume that reads it, which writes it here before anything
/// rewrites its source's.
/// </param>
/// <param name="Reruns">
/// A visit of the recovery that ended done: what it sent the run back to as what it put right runs again - each by the id
/// of the instance it sent back, the step whose failure it took or the reporter of an issue it fixed - each written in
/// the same write as that decision, the redirect or the question the redirect asks, so a session that goes on decides
/// none of them again, whatever became of it: made, given up by a <c>stay</c>, dropped with a work item a plan update
/// brings to rest, or resetting nothing. Empty from its done record until one is decided; null for every other record,
/// and for a visit a build that kept none recorded, which decided its reruns as it ended. A handler put right is run
/// again as a new visit, whose own first record says it (<see cref="RaisedByAttempt"/>).
/// </param>
/// <param name="Retried">
/// A visit that failed whose next visit the schedule draws in its place: a group's, run again as a retry the schedule
/// opens - answered <c>retry</c>, or its failure's stop run again at a resume - and an always step's whose failure ended
/// the run, or was answered <c>retry</c>, which is settled for the always phase to decide anew. Written with the write
/// that settles its failure, so a session that takes the run up while the visit is still its scope's newest draws its new
/// visit, which the schedule had not drawn yet. Null for every other record.
/// </param>
/// <param name="CarriesOn">
/// An item's own record: the instance whose work item it carries on, or its own id, where its work item is its own.
/// It is settled once and never changes after. Where its group's visit took another's place (<paramref name="InPlaceOf"/>)
/// and which item of that visit it is can be told, it is settled as it is opened. Otherwise, in the work-item group, the
/// first piece of a plan update it is given settles it: as the instance it visits again (<paramref name="AgainOf"/>), or
/// the one a redo or an undo started from, or as itself, where it was there before that piece or was made for work the
/// plan did not have, whatever else is named so. Null where nothing settled it. Where its visit took another's place,
/// that says it cannot be told: it may carry on any item of that visit that no other is known to
/// (<see cref="FlowItems"/>). An earlier release kept none of this, and visited one again for work the plan did not have
/// too: there, whether two instances are one work item is not known, however they are named.
/// </param>
/// <param name="InPlaceOf">
/// A group's visit after the first of its name in its scope: the visit whose place it took, whose work it does again
/// whole - one retried, sent back over by a redirect, raised again for the ending it was raised for, or run again as an
/// <c>always</c> step by a session that takes the run up - or itself, where it took none, as a handler or a recovery
/// raised anew and a round a plan update added did not. Null for a first visit, for every other record, and for a visit
/// an earlier release made, which recorded none of it: there, whether it took a place is not known.
/// </param>
public sealed record FlowStepRecord(
    string Instance,
    string Step,
    bool Group,
    string State,
    int Attempt,
    int Visit,
    IReadOnlyList<FlowAnswerGiven> Answers,
    IReadOnlyList<string> WaitsOn,
    string? Type = null,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? StartedAt = null,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt = null,
    int? Exit = null,
    string? Error = null,
    string? SkippedBecause = null,
    string? NotRunBecause = null,
    string? Failure = null,
    string? EndedByQuestion = null,
    string? Agent = null,
    string? Made = null,
    string? Question = null,
    FlowHandoffRecord? Handoff = null,
    JsonNode? Output = null,
    JsonNode? Item = null,
    int? Index = null,
    int? Iteration = null,
    IReadOnlyList<Agents.AgentAssumption>? Assumptions = null,
    IReadOnlyList<FlowHandlerState>? Handlers = null,
    string? HandledBy = null,
    JsonNode? Leftover = null,
    string? RaisedBy = null,
    string? Direction = null,
    string? NotRunCause = null,
    FlowPreExistingReport? Issue = null,
    IReadOnlyList<FlowPreExistingReport>? IssuesOwed = null,
    string? LeftBy = null,
    string? Cause = null,
    string? Model = null,
    bool? Copied = null,
    IReadOnlyList<FlowTargetRecord>? Targets = null,
    string? RaisedByUpdate = null,
    IReadOnlyList<FlowStepTold>? Told = null,
    string? EndedFor = null,
    string? PieceOf = null,
    string? AgainOf = null,
    IReadOnlyList<Agents.AgentSkill>? Skills = null,
    JsonNode? Graph = null,
    long? AttemptBegan = null,
    long? EndedIn = null,
    long? ReportedIn = null,
    JsonObject? Inputs = null,
    FlowLoopDecision? Decided = null,
    FlowStepMeasure? Measure = null,
    long? DrawnIn = null,
    FlowLoopCount? Counted = null,
    FlowRecoveryThread? Thread = null,
    int? RaisedByAttempt = null,
    IReadOnlyList<string>? Reruns = null,
    bool? Retried = null,
    string? CarriesOn = null,
    string? InPlaceOf = null)
{
    /// <summary>Where a failure can leave the run, as the record names each of <see cref="FlowFailure"/>'s values.</summary>
    public static readonly IReadOnlyList<string> Failures = [.. Enum.GetValues<FlowFailure>().Select(NameOf)];

    /// <summary>How the record names <paramref name="failure"/>: its name in camelCase, <c>passedOver</c>, <c>endedRun</c>, <c>owed</c>, <c>takenByGroup</c>.</summary>
    /// <param name="failure">Where the failure left the run.</param>
    public static string NameOf(FlowFailure failure) => JsonNamingPolicy.CamelCase.ConvertName(failure.ToString());

    /// <summary>Where this record's failure left the run, read strictly; null where it names none.</summary>
    /// <exception cref="InvalidOperationException">The record names a failure that is none of <see cref="Failures"/>.</exception>
    public FlowFailure? FailureOf()
        => Failure is null ? null
            : Enum.GetValues<FlowFailure>().Where(value => string.Equals(NameOf(value), Failure, StringComparison.Ordinal)).Cast<FlowFailure?>().FirstOrDefault()
                ?? throw new InvalidOperationException($"'{Failure}' is not where a failure leaves the run: {string.Join(", ", Failures)}.");

    /// <summary>
    /// What is wrong with this record; null when nothing is. The agent it works in and the one it makes are held to the
    /// one rule of agents' names, for each names a directory of the run - the step's own, its handoff's - as a fold's
    /// record and a target's are.
    /// </summary>
    public string? Problem()
        => !FlowInstanceId.IsWellFormed(Instance) ? $"'{Instance}' is not an instance id"
            : string.IsNullOrWhiteSpace(Step) ? "it names no step"
            : Agent is not null && OrchestrationRules.NameProblem(Agent) is { } agent ? $"its agent: {agent}"
            : Made is not null && OrchestrationRules.NameProblem(Made) is { } made ? $"the agent it makes: {made}"
            : !FlowRecordNames.Is<FlowInstanceState>(State) ? $"'{State}' is not an instance state"
            : Attempt < 1 ? $"its attempt is {Attempt.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : Visit < 1 ? $"its visit is {Visit.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : Failure is { } failure && !Failures.Contains(failure, StringComparer.Ordinal) ? $"'{failure}' is not where a failure leaves the run"
            : NotRunCause is { } cause && !FlowRecordNames.Is<FlowNotRunCause>(cause) ? $"'{cause}' is not a reason a step is NotRun for"
            : Cause is { } outcome && (!FlowRecordNames.Is<OutcomeCause>(outcome) || outcome == nameof(OutcomeCause.None)) ? $"'{outcome}' is not a cause an ending is recorded with"
            : Question is not null && !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : Item is not null && Index is null ? "it holds an item without its index"
            : Answers.Any(answer => string.IsNullOrWhiteSpace(answer.Question) || string.IsNullOrWhiteSpace(answer.Answer)) ? "an answer names neither its question nor its answer"
            : Assumptions?.Contains(null) == true ? "it names an assumption as null"
            : Handlers is { Count: > 0 } && Handlers.Any(handler => handler.Problem() is not null) ? $"its handlers hold one that is not a state: {Handlers.First(handler => handler.Problem() is not null).Problem()}"
            : HandledBy is not null && !FlowInstanceId.IsWellFormed(HandledBy) && !FlowQuestionIds.IsWellFormed(HandledBy) ? $"'{HandledBy}' names neither an instance nor a question"
            : RaisedBy is not null && !FlowInstanceId.IsWellFormed(RaisedBy) ? $"'{RaisedBy}' is not an instance id"
            : RaisedByAttempt is not null && RaisedBy is null ? "it names the attempt of what raised it, and names nothing that raised it"
            : RaisedByAttempt < 1 ? $"it was raised for attempt {RaisedByAttempt.Value.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : RaisedByUpdate is not null && !FlowUpdateIds.IsId(RaisedByUpdate) ? $"'{RaisedByUpdate}' is not an update's id"
            : LeftBy is not null && !FlowInstanceId.IsWellFormed(LeftBy) ? $"'{LeftBy}' is not an instance id"
            : Told?.Any(told => !FlowUpdateIds.IsId(told.Update) || string.IsNullOrWhiteSpace(told.How)) == true ? "one it was told holds no update or no way it reached it"
            : EndedFor is not null && !FlowUpdateIds.IsId(EndedFor) ? $"it was ended for '{EndedFor}', which is not an update's id"
            : PieceOf is not null && !FlowUpdateIds.IsId(PieceOf) ? $"it carries a piece of '{PieceOf}', which is not an update's id"
            : (PieceOf ?? AgainOf) is not null && !Group ? "it carries a piece of a plan update, and only an instance of the work-item group does"
            : AgainOf is not null && !FlowInstanceId.IsWellFormed(AgainOf) ? $"it visits '{AgainOf}' again, which is not an instance id"
            : AgainOf is not null && AgainOf == Instance ? "it visits itself again"
            : AgainOf is not null && PieceOf is null ? "it visits an instance again for no piece of a plan update"
            : CarriesOn is not null && (!Group || FlowInstanceId.ItemOrNone(Instance) != Instance) ? "it says whose work item it carries on, and only an item's own record does"
            : CarriesOn is not null && (!FlowInstanceId.IsWellFormed(CarriesOn) || FlowInstanceId.ItemOrNone(CarriesOn) != CarriesOn) ? $"it carries on the work item of '{CarriesOn}', which is no item's instance"
            : CarriesOn is not null && AgainOf is not null && CarriesOn != AgainOf ? $"it visits '{AgainOf}' again, and says it carries on the work item of '{CarriesOn}'"
            : InPlaceOf is not null && (!Group || FlowInstanceId.LoopOf(Instance) is not null) ? "it says whose place it took, and only a group's visit does"
            : InPlaceOf is not null && !FlowInstanceId.IsWellFormed(InPlaceOf) ? $"it took the place of '{InPlaceOf}', which is not an instance id"
            : InPlaceOf is not null && InPlaceOf != Instance && !FlowInstanceId.IsLaterVisit(Instance, InPlaceOf) ? $"it took the place of '{InPlaceOf}', which is no earlier visit of it"
            : Handoff?.Problem() is { } handoff ? $"its handoff: {handoff}"
            : Targets?.FirstOrDefault(target => target.Problem() is not null) is { } target ? $"its target '{target.Agent}': {target.Problem()}"
            : Targets?.GroupBy(target => target.Agent, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"it names target '{twice.Key}' twice"
            : Skills?.Any(skill => skill is null || new[] { skill.Name, skill.Place, skill.File, skill.Digest, skill.FolderDigest, skill.Folder }.Any(string.IsNullOrWhiteSpace)) == true
                ? "a skill it was given names no name, place, file, digest or folder"
            : (Inputs is not null || Decided is not null) && !Group ? "it holds what only a group's own record holds: a use's inputs, or a loop's decision"
            : Decided?.Problem() is { } decided ? $"its loop's decision: {decided}"
            : Counted is not null && !Group ? "it holds where a loop's bound counts from, and only a loop's own record does"
            : Counted?.Problem() is { } counted ? $"where its bound counts from: {counted}"
            : Thread is not null && !Group ? "it holds what a visit of the recovery puts right, and only a visit's own record does"
            : Thread?.Problem() is { } thread ? $"what it puts right: {thread}"
            : Reruns is not null && (!Group || RaisedBy is null) ? "it holds what a visit of the recovery sent the run back to, and only a visit's own record does"
            : Reruns?.FirstOrDefault(rerun => !FlowInstanceId.IsWellFormed(rerun)) is { } rerun ? $"it sent the run back to '{rerun}', which is not an instance id"
            : Retried is not null && State != nameof(FlowInstanceState.Failed) ? "it says a next visit the schedule draws in its place, and only a visit that failed does"
            : Measure?.Problem() is { } measure ? $"its measure: {measure}"
            : null;
}

/// <summary>
/// Where a repeat's own bound counts from, once a plan update was planned in one of its iterations: the update opens a
/// count of its own, so the loop's bound - its <c>maxIterations</c>, or its rounds and the further ones blocking holds
/// for - is held to the iterations from the one the update was planned in, and to the iterations granted past it since,
/// never to what the loop spent before. A late update in a long run is held to the loop's own bound from where its
/// planning began, and refused by no iteration the plan spent before it; nothing is added to the bound and nothing taken
/// from it. Kept in the loop's own record; the one owner of what a loop's bound counts, for the engine and the run's
/// facts alike (<see cref="Made"/>, <see cref="Given"/>).
/// </summary>
/// <param name="Update">The plan update whose planning began the count, by its id.</param>
/// <param name="Before">The iterations the loop had made before the one the update was planned in, which the count leaves out.</param>
/// <param name="Granted">The iterations its answers and updates had granted past its bound by then, which the count leaves out too.</param>
/// <param name="AddedBy">
/// The plan updates whose added iterations were among <paramref name="Granted"/>, by id: one a later update takes back
/// before it opened (<see cref="FlowUpdateEntry.AddedWithdrawnBy"/>) is granted no more, so the count leaves it out no
/// more either. Null where none was - and in a count written before iterations were taken back, which reads as before.
/// </param>
public sealed record FlowLoopCount(string Update, int Before, int Granted, IReadOnlyList<string>? AddedBy = null)
{
    /// <summary>The iterations of <paramref name="made"/> a loop has made that its bound counts: every one, where <paramref name="count"/> is none; else those from the one its update was planned in.</summary>
    /// <param name="made">The iterations the loop has made.</param>
    /// <param name="count">Where its bound counts from; null where every iteration counts.</param>
    public static int Made(int made, FlowLoopCount? count) => made - (count?.Before ?? 0);

    /// <summary>
    /// The iterations of <paramref name="granted"/> granted past a loop's bound that its count holds: every one, where
    /// <paramref name="count"/> is none; else those granted since it began - those granted before it, less each an update
    /// added and a later one took back (<see cref="AddedBy"/>), left out.
    /// </summary>
    /// <param name="granted">The iterations its answers and updates have granted past its bound, as they stand.</param>
    /// <param name="count">Where its bound counts from; null where every iteration counts.</param>
    /// <param name="updates">The run's plan updates, whose entries say which added iteration was taken back.</param>
    public static int Given(int granted, FlowLoopCount? count, IEnumerable<FlowUpdateEntry> updates)
        => granted - (count is null ? 0 : count.Granted - count.TakenBackOf(updates));

    /// <summary>The iterations <see cref="AddedBy"/> names that a later update has taken back: granted before the count began, and granted no more.</summary>
    private int TakenBackOf(IEnumerable<FlowUpdateEntry> updates)
        => AddedBy is not { Count: > 0 } added ? 0 : updates.Count(update => update.AddedWithdrawnBy is not null && added.Contains(update.Id, StringComparer.Ordinal));

    /// <summary>What is wrong with this count; null when nothing is.</summary>
    public string? Problem()
        => !FlowUpdateIds.IsId(Update) ? $"'{Update}' is not an update's id"
            : Before < 0 || Granted < 0 ? "it counts fewer than no iterations"
            : AddedBy is not null && AddedBy.Any(added => !FlowUpdateIds.IsId(added)) ? "it names an iteration added by what is not an update's id"
            : AddedBy is not null && AddedBy.Count > Granted ? "it names more iterations added by updates than it holds granted"
            : null;
}

/// <summary>
/// What a visit of the recovery puts right - the thread its diagnostician's work goes on in, apart from where its bound
/// counts it: a step's failure, by the scope it stands in and its path among the flow; or an issue, by the scope its
/// triage stands in and the issue's own words, its title and where it is, whichever step reported it and whatever visit
/// of it this is. Decided as the visit is made, from the visits made before it, and kept in its own record
/// (<see cref="FlowStepRecord.Thread"/>), so every session reads the thread the session that made it chose, whatever a
/// duplicate or a join that ended since says of the issues an earlier visit fixed.
/// </summary>
/// <param name="Scope">The id of the scope the failed step or the triage stands in; empty at the flow's root.</param>
/// <param name="Step">A failure's: the failed step's path among the flow; null for an issue's.</param>
/// <param name="Title">An issue's: its title, as its triage holds it; null for a failure's.</param>
/// <param name="Where">An issue's: where it is, as its triage holds it; null for a failure's.</param>
public sealed record FlowRecoveryThread(string Scope, string? Step = null, string? Title = null, string? Where = null)
{
    /// <summary>The thread of the failure of the step at <paramref name="step"/> in the scope <paramref name="scope"/>.</summary>
    /// <param name="scope">The scope's id.</param>
    /// <param name="step">The step's path among the flow.</param>
    public static FlowRecoveryThread OfFailure(string scope, string step) => new(scope, Step: step);

    /// <summary>The thread of <paramref name="issue"/>, by its own words, taken in the scope <paramref name="scope"/>.</summary>
    /// <param name="scope">The scope's id.</param>
    /// <param name="issue">The issue, as its triage holds it.</param>
    public static FlowRecoveryThread OfIssue(string scope, FlowPreExistingReport issue)
    {
        ArgumentNullException.ThrowIfNull(issue);

        return new(scope, Title: issue.Title, Where: issue.Where);
    }

    /// <summary>
    /// An issue by its title and where it is, as one text: a NUL before each, which no step's path nor instance id holds,
    /// so it never names a step. The one spelling of an issue as a key, which a thread takes (<see cref="Taken"/>), and
    /// where the recovery's visits for an issue met again after its fix are counted.
    /// </summary>
    /// <param name="title">The issue's title.</param>
    /// <param name="where">Where it is.</param>
    public static string IssueText(string title, string where) => $"\0{title}\0{where}";

    /// <summary>
    /// What the thread takes, as one text: the step's path for a failure, the issue's words for an issue (<see cref="IssueText"/>)
    /// - what the claim of a diagnostician's agent and the work a check within a visit checks name it by.
    /// </summary>
    public string Taken() => Step ?? IssueText(Title ?? string.Empty, Where ?? string.Empty);

    /// <summary>What is wrong with this record; null when nothing is: it names a failure's step, or an issue's title and where it is, and never both.</summary>
    public string? Problem()
        => Step is not null && (Title is not null || Where is not null) ? "it names both a step and an issue"
            : Step is not null ? (string.IsNullOrWhiteSpace(Step) ? "it names no step" : null)
            : Title is null || Where is null ? "it names neither a step nor an issue's title and where it is"
            : null;
}

/// <summary>
/// The decision a repeat that decides at a step of its own (<c>decideAfter</c>) read for one iteration, as the
/// iteration's own record keeps it: the visit of the deciding step it was read at - a later visit of that step in the
/// same iteration is decided anew - and what it said.
/// </summary>
/// <param name="At">The deciding step's visit it was read at, by its instance id.</param>
/// <param name="To">
/// What it said: <c>goesOn</c> (the rest of the iteration runs, and its end makes the next with no second reading),
/// <c>ends</c> (the until read true), <c>endsLeaving</c> (blocking read false past the rounds, or the bound's question
/// was answered accept: the loop ends with its leftover said) or <c>asks</c> (the loop stands on its bound's question).
/// </param>
public sealed record FlowLoopDecision(string At, string To)
{
    /// <summary>The rest of the iteration runs, and its end makes the next iteration with no second reading.</summary>
    public const string GoesOn = "goesOn";

    /// <summary>The until read true: the loop ends where it decided.</summary>
    public const string Ends = "ends";

    /// <summary>The loop ends where it decided with its until still false, its leftover said.</summary>
    public const string EndsLeaving = "endsLeaving";

    /// <summary>The loop stands on its bound's question, which says what follows.</summary>
    public const string Asks = "asks";

    /// <summary>Every decision a record may hold, in the order the engine reads them.</summary>
    public static readonly IReadOnlyList<string> Outcomes = [GoesOn, Ends, EndsLeaving, Asks];

    /// <summary>Whether the decision ends the loop where it was read.</summary>
    [JsonIgnore]
    public bool EndsTheLoop => To is Ends or EndsLeaving;

    /// <summary>What is wrong with the decision; null when nothing is.</summary>
    public string? Problem()
        => !FlowInstanceId.IsWellFormed(At) ? $"'{At}' is not an instance id"
            : !Outcomes.Contains(To, StringComparer.Ordinal) ? $"'{To}' is none of {string.Join(", ", Outcomes)}"
            : null;
}

/// <summary>
/// One telling of a step by a plan update, as its own record holds it: the update, when it was told, and the way it
/// reached it - <c>a message</c> into the conversation it was in, <c>the answer</c> it was given with, or <c>a
/// prompt</c> of an attempt that began after.
/// </summary>
/// <param name="Update">The update's id.</param>
/// <param name="At">When the step was told.</param>
/// <param name="How">The way it reached it.</param>
public sealed record FlowStepTold(
    string Update,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string How)
{
    /// <summary>How a message into the conversation the step was in is said.</summary>
    public const string ByMessage = "a message";

    /// <summary>How a telling given with the answer the step waited on is said.</summary>
    public const string WithTheAnswer = "the answer";

    /// <summary>How a telling read in the prompt of an attempt that began after is said.</summary>
    public const string InAPrompt = "a prompt";
}

/// <summary>The handoff a step's record names: who wrote it and why, for the file is its own record beside the step's.</summary>
/// <param name="By">Who wrote it: <c>agent</c> or <c>engine</c>.</param>
/// <param name="Why">Why the engine wrote it, where it did; null where the agent answered.</param>
public sealed record FlowHandoffRecord(string By, string? Why = null)
{
    /// <summary>
    /// How a handoff the engine wrote begins, its first line saying so (part 04: "says so in its first line"): the one
    /// spelling the engine writes and a resume reads back, where a crash left a handoff's file beside a record that does
    /// not name it yet.
    /// </summary>
    public const string EngineMark = "Written by the engine: ";

    /// <summary>
    /// The record of a handoff whose text is <paramref name="text"/>, read from its first line: the engine's where the
    /// line carries <see cref="EngineMark"/>, why being the rest of it - as <see cref="FlowHandoff.ByEngine"/> writes it -
    /// and the agent's otherwise.
    /// </summary>
    /// <param name="text">The handoff's text, whole.</param>
    public static FlowHandoffRecord Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var first = text.Split('\n', 2)[0].TrimEnd('\r');

        return first.StartsWith(EngineMark, StringComparison.Ordinal)
            ? new FlowHandoffRecord("engine", first[EngineMark.Length..].TrimEnd('.'))
            : new FlowHandoffRecord("agent");
    }

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => By is not ("agent" or "engine") ? $"'{By}' is not who writes a handoff"
            : By == "engine" && string.IsNullOrWhiteSpace(Why) ? "a handoff the engine wrote says why"
            : null;
}

/// <summary>One handler of a step's ending, as the source's own record names where it stands.</summary>
/// <param name="Handler">The handler's name, as its declaration names it.</param>
/// <param name="State">
/// Where it stands: <c>owed</c> (the ending is written, the raise is not made yet), <c>raised</c>, <c>done</c>,
/// <c>passed</c>, or <c>left</c> (the ending it was raised for is abandoned - a redirect left its visit before it ended, a
/// plan update brought the work item it is in to rest, or the ending's question was answered <c>fail</c> or withdrawn
/// after it was raised: settled by none of its handlers, and never rebuilt by a resume).
/// </param>
public sealed record FlowHandlerState(string Handler, string State)
{
    /// <summary>Every state a handler of an ending can stand in, as the record spells them.</summary>
    public static readonly IReadOnlyList<string> States = ["owed", "raised", "done", "passed", "left"];

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Handler) ? "it names no handler"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not where a handler of an ending stands"
            : null;
}

/// <summary>A redirect the run owes and has not made yet, as <c>flow.json</c> holds it: written before the first reset, made once.</summary>
/// <param name="Handler">The handler that named it, by its instance id.</param>
/// <param name="Target">The step the run goes to, by its name.</param>
/// <param name="Steps">
/// What the redirect resets, in the order it was computed: each by the id of its visit now - or, for one not drawn yet,
/// by the id its first visit takes.
/// </param>
/// <param name="Question">The question it asks before it goes, where it would leave an agent open and none answered yet; null otherwise.</param>
/// <param name="SentBack">
/// The step a visit of the recovery sends back with it, by its instance id - what it put right runs again - which it
/// resets nothing for where an earlier redirect has left that step by the time it is made, for the step runs again by that
/// one; null for every other redirect, and for one a record an older build wrote, which is made as it was decided.
/// </param>
public sealed record FlowRedirectRecord(string Handler, string Target, IReadOnlyList<string> Steps, string? Question = null, string? SentBack = null)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => !FlowInstanceId.IsWellFormed(Handler) ? $"'{Handler}' is not an instance id"
            : string.IsNullOrWhiteSpace(Target) ? "it names no step to go to"
            : Steps.Any(id => !FlowInstanceId.IsWellFormed(id)) ? "it resets an instance its id does not name"
            : Question is not null && !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : SentBack is not null && !FlowInstanceId.IsWellFormed(SentBack) ? $"'{SentBack}', the step it sends back, is not an instance id"
            : null;
}

/// <summary>
/// The run's state in one file, <c>flow.json</c>: every step instance with its state, and under <c>next</c> the steps
/// that would start now, in the order they would start. A resume, <c>list-orchestrator</c> and a front end read this
/// one file and work nothing out again.
/// </summary>
/// <param name="Schema">The file's schema; 1.</param>
/// <param name="Run">The run's name.</param>
/// <param name="Definition">The definition's name.</param>
/// <param name="DefinitionDigest">The SHA-256 of the definition as it ran, frozen in <c>definition.json</c>.</param>
/// <param name="Inputs">The values the run was started with, by input name.</param>
/// <param name="Status">How the run stands: one of <see cref="FlowRunStatus"/>'s names, exactly.</param>
/// <param name="Spent">What the run's reasoning has spent against its budget: usd, tokens and minutes, and why the dollars are not known past usd where a part's cost could not be counted.</param>
/// <param name="BudgetGranted">How many times the budget was answered <c>more</c>.</param>
/// <param name="Steps">Every step instance, in the order the run made them.</param>
/// <param name="Next">The steps that would start now, in the order they would start.</param>
/// <param name="StartedAt">When the run began: what a resume carries on with, for <c>workflow.json</c> is written for a person and never read by one.</param>
/// <param name="StartCommit">The commit the run started from; null where it started beside the tree's history.</param>
/// <param name="Branch">The branch the run started on.</param>
/// <param name="Pause">The safe pause the run is under or was ended by: cause, all, at, completedAt; null where none.</param>
/// <param name="Redirects">
/// Every redirect the run owes and has not made yet, in the order they were decided - each made in its turn - each
/// written before its first reset; null where none is owed.
/// </param>
/// <param name="Hold">
/// The plan update the run is held for, and when it was taken; null where none is under way. While it holds, nothing
/// is started outside the scope the update is planned in.
/// </param>
/// <param name="InputCopies">
/// True where the run keeps a copy of each file its own inputs of the kind <c>file</c> named, made as it was created -
/// every run this build makes - which its steps read for those inputs in every session (<see cref="FlowRunContext.InputCopies"/>);
/// left out by a run an older build made, which kept none, and whose steps read each file input as it was given.
/// </param>
/// <param name="StoppingSince">
/// When a stop was applied that the session which applied it ends with - the run's hard stop, or a stop once its pause
/// was complete - every step in flight stopped, every advice under way ended and none started after it: written as the
/// stop is applied, before anything it stops is touched - one asked of a session's start, a stop or an abort the start
/// takes, at once as it is asked, over what the session before left, for the start stands on it from then on
/// (<see cref="FlowStartsStanding"/>) - and kept by the session's end, so a reader of a live
/// engine's run tells a stop under way from a pause whose advice is still to come (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>);
/// left out where no stop was applied, and from the next session's first write on. Between, the next session's claim
/// marks the run <see cref="Starting"/>, which no reader takes a stop the session before ended with for.
/// </param>
/// <param name="Starting">
/// True while the live engine is taking the run up and takes an answer handed to it as it seeks the recommendation the
/// question owes: written by its session's claim, before the owner is (<see cref="FlowRunOwner.Claim"/>), and by every
/// write its start makes while no stop or pause is asked of it, after which it seeks no advice for such an answer and
/// refuses it - the mark written over the moment one is asked, outside the start's hold, by what the start stands on then,
/// the stop applied (<see cref="StoppingSince"/>) or the pause asked (<see cref="Pause"/>), which no write made after that
/// moment fails to say (<see cref="FlowStartsStanding"/>, <see cref="IFlowRecords.Stand"/>) - until the start's own end
/// (<see cref="FlowChangeKind.StartEnded"/>), written once it has made what it held, sought every recommendation the run
/// owes and weighed what was handed over meanwhile; left out by every write after it, by the release of a session that
/// ended before its own writes said what its engine did (<see cref="FlowRunOwner.Release"/>), and by a run an older build
/// wrote. A reader of a live engine's run takes nothing else this file says of what its engine is doing for that engine's
/// while it is true - a stop the session before it ended with, the pause it was left under, which stays the run's record
/// of where it stood - and names the start's own step for a question owing its recommendation: the start seeks it and
/// takes an answer then (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>,
/// <see cref="FlowAnswerRules.NextStepOf"/>). Like <see cref="StoppingSince"/>, it is read only beside an owner found live
/// before this file was read and still the same after: one a crash left says nothing of a run no engine holds.
/// </param>
public sealed record FlowFile(
    int Schema,
    string Run,
    string Definition,
    string DefinitionDigest,
    IReadOnlyDictionary<string, string> Inputs,
    string Status,
    FlowBudgetRecord Spent,
    int BudgetGranted,
    IReadOnlyList<FlowStepRecord> Steps,
    IReadOnlyList<string> Next,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
    string? StartCommit = null,
    string? Branch = null,
    FlowPauseRecord? Pause = null,
    IReadOnlyList<FlowRedirectRecord>? Redirects = null,
    FlowHoldRecord? Hold = null,
    bool? InputCopies = null,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset? StoppingSince = null,
    bool? Starting = null)
{
    /// <summary>
    /// The steps the file holds running that are no group's own record, by instance: once a pause is complete, the
    /// machine steps it left to finish, which the engine stays to record - the one rule <c>pause-orchestrator</c> and
    /// <c>list-orchestrator</c> both read.
    /// </summary>
    public IReadOnlyList<string> MachineStepsRunning()
        => [.. Steps.Where(step => !step.Group && step.State == nameof(FlowInstanceState.Running)).Select(step => step.Instance)];

    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => Schema != 1 ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : string.IsNullOrWhiteSpace(Definition) ? "it names no definition"
            : string.IsNullOrWhiteSpace(DefinitionDigest) ? "it names no digest of its definition"
            : !FlowRecordNames.Is<FlowRunStatus>(Status) ? $"'{Status}' is not a run status"
            : BudgetGranted < 0 ? "the budget was granted more a negative number of times"
            : Spent.ReserveMetAt is < 0 ? "its budget's reserve was met at a negative grant"
            : Spent.ReserveMetAt is { } met && met > BudgetGranted ? $"its budget's reserve was met at grant {met.ToString(CultureInfo.InvariantCulture)}, past the {BudgetGranted.ToString(CultureInfo.InvariantCulture)} it was granted"
            : Steps.Any(step => step.Problem() is { } problem) ? $"its steps hold one that is not a record: {Steps.First(step => step.Problem() is not null).Problem()}"
            : Steps.GroupBy(step => step.Instance, StringComparer.Ordinal).Any(group => group.Count() > 1) ? "it holds an instance twice"
            : Next.Any(id => Steps.All(step => !string.Equals(step.Instance, id, StringComparison.Ordinal))) ? "next names an instance the file does not hold"
            : Pause?.Problem() is { } pause ? $"its pause: {pause}"
            : Redirects?.Select(redirect => redirect.Problem()).FirstOrDefault(problem => problem is not null) is { } redirect ? $"its redirects: {redirect}"
            : Hold?.Problem() is { } hold ? $"its hold: {hold}"
            : null;
}

/// <summary>
/// The plan update a run is held for, as <c>flow.json</c> holds it: from the moment the update was taken until its plan
/// stands or its planning was given up, nothing is started outside the scope the update is planned in.
/// </summary>
/// <param name="Update">The update's id, as <c>updates.json</c> holds it.</param>
/// <param name="At">When the update was taken, and the hold began.</param>
public sealed record FlowHoldRecord(string Update, [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => !FlowUpdateIds.IsId(Update) ? $"'{Update}' is not an update's id"
            : null;
}

/// <summary>What a run's reasoning spent, as <c>flow.json</c> holds it.</summary>
/// <param name="Usd">What the reason steps cost, in United States dollars, as far as each part's cost could be counted.</param>
/// <param name="Tokens">Every token the clients reported.</param>
/// <param name="Minutes">The time reason steps ran, in minutes: two that reason at once count twice.</param>
/// <param name="Uncounted">
/// Why a part's cost could not be counted - the first such part's - so the dollars are not known past <paramref name="Usd"/>;
/// left out where every part's was, as a record written before a part could go uncounted is read.
/// </param>
/// <param name="ReserveMetAt">
/// The grant of the budget under which the run's dollars reached its reserve whatever their count says - a launch the
/// run's share ended, or a part whose cost could not be counted in a run budgeted in dollars - written with the change
/// that met it, so a resume after a crash asks as the session would have, and a grant of more recorded since goes on;
/// left out where none did, as a record written before the mark was kept is read.
/// </param>
/// <param name="Unmeasured">
/// What the run spent before its steps' measures were kept - a run a build that recorded the run's spend alone began -
/// which no instance's measure holds and the totals above carry whole; left out where every part was measured.
/// </param>
/// <param name="Advice">
/// What the advisor spent recommending on the run's own question - its budget's - which no step asked, so no instance's
/// measure holds it and the totals above carry it beside theirs; left out where none was spent, as a record written
/// before the run's own question was recommended is read.
/// </param>
public sealed record FlowBudgetRecord(double Usd, long Tokens, double Minutes, string? Uncounted = null, int? ReserveMetAt = null, FlowUnmeasuredSpend? Unmeasured = null, FlowStepAdvice? Advice = null)
{
    /// <summary>The dollars as the one fold holds them: what was counted, and why the rest is not known where it is not.</summary>
    [JsonIgnore]
    public FlowDollars Dollars => new(Usd, Uncounted);
}

/// <summary>What a run spent that no instance's measure holds, recorded before its steps were measured.</summary>
/// <param name="Usd">Its dollars, as far as each part was counted.</param>
/// <param name="Tokens">Its tokens.</param>
/// <param name="Uncounted">Why a part of it could not be counted; null where every part was.</param>
public sealed record FlowUnmeasuredSpend(double Usd, long Tokens, string? Uncounted = null);

/// <summary>The safe pause a run is under or was ended by, as <c>flow.json</c> holds it.</summary>
/// <param name="Cause">Who asked for the pause.</param>
/// <param name="All">Whether the machine steps were stopped too.</param>
/// <param name="At">When the pause began.</param>
/// <param name="CompletedAt">When the pause completed - its last handoff written and everything it left running recorded; written null while it records.</param>
/// <param name="Handoffs">Every step that handed off, in the order the handoffs were written.</param>
public sealed record FlowPauseRecord(
    string Cause,
    bool All,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<string> Handoffs,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? CompletedAt = null)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => !FlowPauseRequest.Causes.Contains(Cause, StringComparer.Ordinal) ? $"'{Cause}' is not who asks for a pause"
            : Handoffs.Any(id => !FlowInstanceId.IsWellFormed(id)) ? "a handoff names no instance"
            : null;
}

/// <summary>
/// The run's status, <c>workflow.json</c>: for a person and a client to read - every step of the definition with its
/// status, times and instances, the run's own, and the progress of it. It says nothing a resume reads and holds no
/// prompt, no output, no path outside the run and no secret.
/// </summary>
/// <param name="Schema">The file's schema; 1.</param>
/// <param name="Run">The run's name.</param>
/// <param name="Workflow">The workflow's name.</param>
/// <param name="Status">How the run stands: one of <see cref="FlowRunStatus"/>'s names, exactly, as a client switches on them.</param>
/// <param name="StartedAt">When the run began.</param>
/// <param name="UpdatedAt">When this status was written.</param>
/// <param name="Progress">Every instance of the run by its state, and their total.</param>
/// <param name="Steps">Every step of the definition, by its path, from the moment the run is created.</param>
/// <param name="FinishedAt">When the run ended; written null while it runs.</param>
/// <param name="WaitingOn">What the run waits on: the open questions' ids, or the safe pause; written null where it waits on nothing.</param>
public sealed record WorkflowStatus(
    int Schema,
    string Run,
    string Workflow,
    string Status,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    WorkflowProgress Progress,
    IReadOnlyDictionary<string, WorkflowStepStatus> Steps,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] IReadOnlyList<string>? WaitingOn = null)
{
    /// <summary>What is wrong with this status; null when nothing is.</summary>
    public string? Problem()
        => Schema != 1 ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : string.IsNullOrWhiteSpace(Workflow) ? "it names no workflow"
            : !FlowRecordNames.Is<FlowRunStatus>(Status) ? $"'{Status}' is not a run status"
            : Progress.Problem() is { } progress ? progress
            : Steps.Values.Any(step => step.Problem() is { } problem) ? Steps.Values.First(step => step.Problem() is not null).Problem()
            : null;
}

/// <summary>The run's pre-existing issues by what became of them, as <c>workflow.json</c> counts them.</summary>
/// <param name="Listed">How many the triage answered <c>list</c>: proven, and in the run's own file.</param>
/// <param name="Fixed">How many a recovery fixed at their root.</param>
/// <param name="Duplicate">How many the list already held.</param>
/// <param name="Unproven">How many no one could reproduce on the base commit: never shown to a person as a fact.</param>
public sealed record WorkflowPreExisting(int Listed, int Fixed, int Duplicate, int Unproven);

/// <summary>Every instance of the run by its state, and their total, as <c>workflow.json</c> holds it.</summary>
/// <param name="Steps">How many instances the run has made.</param>
/// <param name="NotStarted">How many have not begun.</param>
/// <param name="Running">How many are running, or between two attempts of one visit.</param>
/// <param name="Recovering">How many failed instances the recovery works on now: each whose failure a recovery visit took that has not ended.</param>
/// <param name="Paused">How many wait on a question.</param>
/// <param name="Done">How many ended as asked.</param>
/// <param name="Failed">How many ended failed.</param>
/// <param name="Skipped">How many the flow decided not to run.</param>
/// <param name="Stopped">How many a stop ended where they stood.</param>
/// <param name="NotRun">How many were never reached.</param>
/// <param name="PreExisting">The run's pre-existing issues by what became of them; null until it has one.</param>
public sealed record WorkflowProgress(
    int Steps,
    int NotStarted,
    int Running,
    int Recovering,
    int Paused,
    int Done,
    int Failed,
    int Skipped,
    int Stopped,
    int NotRun,
    WorkflowPreExisting? PreExisting = null)
{
    /// <summary>What is wrong with this progress; null when nothing is.</summary>
    public string? Problem()
        => Steps < 0 || NotStarted < 0 || Running < 0 || Recovering < 0 || Paused < 0 || Done < 0 || Failed < 0 || Skipped < 0 || Stopped < 0 || NotRun < 0
            ? "a count of instances is negative"
            : null;
}

/// <summary>One step of the definition in <c>workflow.json</c>: its own status, times and seconds - its instances' together - and each instance under its id.</summary>
/// <param name="Status">The status the run would show for the step: one of <see cref="StepStatuses"/>, exactly.</param>
/// <param name="Instances">Each instance of the step, by its id.</param>
/// <param name="StartedAt">Its instances' first start; written null until one has.</param>
/// <param name="FinishedAt">Its instances' last finish; written null until every instance has finished.</param>
/// <param name="Seconds">What the step's instances took together; written null until every instance has finished.</param>
public sealed record WorkflowStepStatus(
    string Status,
    IReadOnlyDictionary<string, WorkflowInstanceStatus> Instances,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? StartedAt = null,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Seconds = null)
{
    /// <summary>The status of a failed instance the recovery works on now: the one status a client sees that is no instance state of the engine's.</summary>
    public const string Recovering = "Recovering";

    /// <summary>The step statuses, as a client switches on them: every instance state of the engine's (<see cref="FlowInstanceState"/>), and <see cref="Recovering"/>.</summary>
    public static readonly IReadOnlyList<string> StepStatuses = [.. Enum.GetNames<FlowInstanceState>(), Recovering];

    /// <summary>What is wrong with this status; null when nothing is.</summary>
    public string? Problem()
        => !StepStatuses.Contains(Status, StringComparer.Ordinal) ? $"'{Status}' is not a step status"
            : Instances.Values.Any(instance => instance.Problem() is { } problem) ? Instances.Values.First(instance => instance.Problem() is not null).Problem()
            : null;
}

/// <summary>One instance of a step in <c>workflow.json</c>.</summary>
/// <param name="Status">How the instance stands: one of <see cref="WorkflowStepStatus.StepStatuses"/>, exactly.</param>
/// <param name="Visit">Which visit of the step this is.</param>
/// <param name="Attempt">Which attempt of this visit has run.</param>
/// <param name="Recoveries">How many times a recovery was given its failure.</param>
/// <param name="StartedAt">When this instance began; written null until it has.</param>
/// <param name="FinishedAt">When this instance ended; written null until it has.</param>
/// <param name="Seconds">What the instance took; written null until it finished.</param>
/// <param name="Recovery">The recovery it is under, where one holds it; null otherwise.</param>
public sealed record WorkflowInstanceStatus(
    string Status,
    int Visit,
    int Attempt,
    int Recoveries,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? StartedAt = null,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? FinishedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? Seconds = null,
    WorkflowRecovery? Recovery = null)
{
    /// <summary>What is wrong with this status; null when nothing is.</summary>
    public string? Problem()
        => !WorkflowStepStatus.StepStatuses.Contains(Status, StringComparer.Ordinal) ? $"'{Status}' is not a step status"
            : Visit < 1 || Attempt < 1 || Recoveries < 0 ? "a visit, an attempt or a recovery is counted from nowhere"
            : null;
}

/// <summary>
/// The recovery an instance is under, as <c>workflow.json</c> holds it: the visit the recovery is on and the most it is
/// given. Written for each instance whose status is <see cref="WorkflowStepStatus.Recovering"/>.
/// </summary>
/// <param name="Visit">Which visit of the recovery takes the instance's failure now.</param>
/// <param name="MaxVisits">The most visits the recovery is given of one step in one scope, as the definition bounds it; answers of <c>more</c> to its bound add to it.</param>
/// <param name="Course">What the recovery works on it as: <c>fix</c>, its failure put right at its root - the one course a recovery takes.</param>
public sealed record WorkflowRecovery(int Visit, int MaxVisits, string Course);

/// <summary>
/// The run's list of issues it found and left, <c>pre-existing-issues.json</c>: each proven on the base commit, with a
/// title and a description, so it is shown to the user in the end. Created empty with the run; an entry added at each
/// triage answer <c>list</c>.
/// </summary>
/// <param name="Schema">The file's schema; 1.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When this list was written.</param>
/// <param name="Issues">Each issue found, in the order they were added.</param>
public sealed record PreExistingIssuesFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<PreExistingIssue> Issues)
{
    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => Schema != 1 ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Issues.Any(issue => issue.Problem() is { } problem) ? Issues.First(issue => issue.Problem() is not null).Problem()
            : Issues.Select((issue, at) => (issue, at)).Any(pair => !string.Equals(pair.issue.Id, $"pe-{(pair.at + 1).ToString(CultureInfo.InvariantCulture)}", StringComparison.Ordinal))
                ? "ids are pe-<n>, in the order added"
            : null;
}

/// <summary>
/// The run's record of affected tests, <c>affected-tests.json</c>: the test units each test step that keeps them ran,
/// written whole and atomically, so a pause, a stop or a crash after a write loses none. Created empty with the run. A step
/// that keeps its filter's units (<c>affected</c>) keeps them under the key it names before its legs run - an entry
/// replaced each time it keeps them again, removed where the step is skipped by its <c>when</c> or runs for a work item a
/// plan update takes back - and they are names for every leg. A step whose units are its work item's changes'
/// (<c>filterFrom: changes</c> or <c>both</c>) keeps under its item what each leg chose, merged and never shrunk: a leg run
/// whole stays whole (<see cref="FlowAffectedTests.Legs"/>). <c>run.affectedTests</c> reads every name kept; a step that
/// runs the run's work items together (<c>filterFrom: items</c>) reads them leg by leg (<see cref="Together"/>). A record
/// of schema 1 - what release 0.7.2 wrote - holds names alone and is read as it is.
/// </summary>
/// <param name="Schema">The file's schema: <see cref="CurrentSchema"/>, or 1 as an earlier release wrote it.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When this record was written.</param>
/// <param name="Entries">Each entry, in the order each was first written.</param>
public sealed record FlowAffectedTestsFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<FlowAffectedTests> Entries)
{
    /// <summary>The schema this build writes; it reads 1 as well, which holds names alone.</summary>
    public const int CurrentSchema = 2;

    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => Schema is not (1 or CurrentSchema) ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1 and {CurrentSchema.ToString(CultureInfo.InvariantCulture)}"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Entries.Select(entry => entry.Problem()).FirstOrDefault(problem => problem is not null) is { } problem ? problem
            : Schema == 1 && Entries.FirstOrDefault(entry => entry.Item is not null || entry.Legs is not null || entry.Unasked || entry.Named.Count > 0 || entry.Untested.Count > 0 || entry.Nowhere.Count > 0 || entry.Ran.Count > 0) is { } later
                ? $"its schema is 1, and its entry '{later.Key}' says what only a record of schema {CurrentSchema.ToString(CultureInfo.InvariantCulture)} says"
            : Entries.GroupBy(entry => entry.Key, StringComparer.Ordinal).FirstOrDefault(key => key.Count() > 1) is { } twice
                ? $"it holds the key '{twice.Key}' twice, and a key holds one entry"
            : null;

    /// <summary>
    /// Every unit any of <paramref name="entries"/> keeps - the names every leg is given, then each leg's choice - in their
    /// order, each once: what <c>run.affectedTests</c> reads. Names alone: a leg an item ran whole is not in it, which a
    /// step that runs the run's work items together reads leg by leg (<see cref="Together"/>).
    /// </summary>
    /// <param name="entries">The entries of a record of affected tests, in their order.</param>
    public static IReadOnlyList<string> UnitsOf(IEnumerable<FlowAffectedTests> entries)
        => [.. (entries ?? throw new ArgumentNullException(nameof(entries)))
            .SelectMany(entry => entry.Everywhere.Concat((entry.Legs ?? []).SelectMany(leg => leg.Names)))
            .Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// What a step that runs the run's work items together runs, leg by leg: the one owner of how the entries of the record
    /// join. Every leg is given every entry's names for every leg (<see cref="FlowAffectedTests.Everywhere"/>) and the units
    /// of its listing each entry chose on it, each visit's joined; a leg any entry ran whole runs whole, and so does one an
    /// entry that chose leg by leg holds no choice for now - its step's leg ended before it chose, or never ran, or the
    /// newest visit of its steps owes it one (<see cref="Testing.Affected.AffectedLeg.Owed"/>) - for what that entry needs
    /// there is not known: the union of a whole leg with anything is the whole leg, more tests and never fewer. Each such
    /// leg says which entries leave it whole, and why.
    /// </summary>
    /// <param name="entries">The entries of a record of affected tests, in their order.</param>
    public static FlowAffectedTogether Together(IEnumerable<FlowAffectedTests> entries)
        => new([.. entries ?? throw new ArgumentNullException(nameof(entries))]);
}

/// <summary>
/// The run's record of affected tests read together, for a step that runs what its work items kept (<c>filterFrom:
/// items</c>): asked of each leg it runs (<see cref="Of"/>). Made by <see cref="FlowAffectedTestsFile.Together"/>.
/// </summary>
/// <param name="Entries">The record's entries, in their order.</param>
public sealed record FlowAffectedTogether(IReadOnlyList<FlowAffectedTests> Entries)
{
    /// <summary>
    /// Whether no leg could run anything: no entry names a unit for every leg, and none chose leg by leg - so whatever legs
    /// the step runs, each would run none, and the step is skipped as a filter that reads no unit is.
    /// </summary>
    public bool HoldsNothing => Entries.All(entry => entry.Everywhere.Count == 0 && entry.Legs is null);

    /// <summary>
    /// What <paramref name="leg"/> runs: every test of it, where an entry ran it whole or an entry that owes a choice leg by
    /// leg holds none for it now - its step's leg ended before it chose, ran every test as its filterWhen said, was never one
    /// of the step's legs, or the newest visit of its steps owes it one - saying which and why, each entry once in the
    /// record's order; else the units of its listing each entry chose on it - not those its runner listed for a name, which
    /// come back as the names given every leg - and every entry's names for every leg, each once in that order: two lists,
    /// for a unit's name is its listing's key and a name given every leg is its runner's filter's, two languages the test
    /// service holds apart (<see cref="Testing.Affected.AffectedTests.Kept"/>). None where nothing was kept for it.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public Testing.Affected.AffectedTogether Of(string leg)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);

        var whole = new List<string>();
        var units = new List<string>();
        var named = new List<string>();

        foreach (var entry in Entries)
        {
            named.AddRange(entry.Everywhere);

            if (entry.Legs is not { } legs)
            {
                continue;
            }

            if (legs.FirstOrDefault(chosen => string.Equals(chosen.Leg, leg, StringComparison.Ordinal)) is not { } chosen)
            {
                whole.Add($"{entry.Said} kept no choice of units on it, so what it needs there is not known");
            }
            else if (chosen.Whole)
            {
                whole.Add($"{entry.Said} ran it whole: {chosen.WholeBecause}");
            }
            else if (chosen.Owed)
            {
                whole.Add($"{entry.Said} owes it a choice for its newest changes, so what it needs there now is not known");
            }
            else
            {
                units.AddRange(chosen.Units.Where(unit => unit.Source != Testing.Affected.AffectedSources.Named).Select(unit => unit.Name));
            }
        }

        return whole.Count > 0
            ? new([], [], string.Join("; ", whole))
            : new([.. units.Distinct(StringComparer.Ordinal)], [.. named.Distinct(StringComparer.Ordinal)], null);
    }
}

/// <summary>
/// One entry of the run's record of affected tests: a step's filter's units under the key it names, or a work item's
/// choice leg by leg under the item. Read as release 0.7.2 wrote it - a key, units, who and when - with what a record of
/// schema 2 adds left at its default.
/// </summary>
/// <param name="Key">
/// What the entry is kept under: the key the step that kept its filter's units names - in the shipped flow, the work item's
/// name - or, for a work item's choice, the item (<see cref="Item"/>).
/// </param>
/// <param name="Units">The units of a step's filter, given to every leg, each once, in the order its filter read them; none where it ran none, and none of a work item's choice, whose named units are <see cref="Named"/>.</param>
/// <param name="By">The instance that kept them last.</param>
/// <param name="At">When it kept them last.</param>
public sealed record FlowAffectedTests(
    string Key,
    IReadOnlyList<string> Units,
    string By,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At)
{
    /// <summary>
    /// The work item it is of - the instance that first carried it, so two items of one name never share an entry: the
    /// item whose choice it is, or the item of the step whose filter's units it keeps under the key that step filled;
    /// <see langword="null"/> for a step of no work item's, and for a filter's units a record of release 0.7.2 kept.
    /// </summary>
    public string? Item { get; init; }

    /// <summary>
    /// Whether it is a work item's choice, kept under the item itself (<see cref="Item"/>), rather than a step's filter's
    /// units kept under the key the step filled: the one owner of which of the two an entry is.
    /// </summary>
    [JsonIgnore]
    public bool Chosen => Item is { } item && string.Equals(Key, item, StringComparison.Ordinal);

    /// <summary>The item's name as the step's <c>affected</c> filled it, for a reader; never a key. <see langword="null"/> where none was given.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// The units named for the work item - by its plan, its builder, or a check - each once, in the order first named: given
    /// to every leg where the run's work items run together, beside each leg's choice, so a unit a check named after the
    /// item's last test step still runs.
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedNamed> Named { get; init; } = [];

    /// <summary>
    /// What each leg of the item's test steps chose, merged visit by visit and never shrunk - a unit once chosen stays, and a
    /// leg once run whole stays whole - each leg once, in the order first chosen, one the newest visit owes a choice marked so
    /// (<see cref="Testing.Affected.AffectedLeg.Owed"/>) until a later answer chooses on it; <c>[]</c> where the item's step
    /// chose on no leg yet - kept so as its step starts, so one that ends before it answers leaves every leg owed.
    /// <see langword="null"/> where no leg owes a choice: a step's filter's units, which are names for every leg; an item
    /// whose changes reach nothing on any leg; and an item no step has asked of yet (<see cref="Unasked"/>).
    /// </summary>
    public IReadOnlyList<Testing.Affected.AffectedLeg>? Legs { get; init; }

    /// <summary>
    /// Whether it is a work item's entry no test step of the item has asked of its changes yet: made to keep the units a check
    /// named for it (<c>KeepNamed</c>) - under <c>filterFrom: named</c>, or before the item's step asks - so it says nothing
    /// of what its changes reach. The item's first ask makes it false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unasked { get; init; }

    /// <summary>Each change of the item the graph read in full that reaches no test and meets no doubt, with what it reached, as its newest ask said: what the checks judge.</summary>
    public IReadOnlyList<Testing.Affected.AffectedUntested> Untested { get; init; } = [];

    /// <summary>
    /// The units named for the item that no leg's runner listed anything for, given them as a filter is given - named, and
    /// run nowhere - in the order named: the record and the run's report say each, never the legs' notes alone.
    /// </summary>
    public IReadOnlyList<string> Nowhere { get; init; } = [];

    /// <summary>
    /// How each unit the item's test steps chose came out in the newest of them that ran it - or each leg, where one ran it
    /// whole - with each test of it its run named red and what that step's proof made of it, the newest last: what the gate
    /// reads as the item's own result of a test it selected (<see cref="RanOf"/>). A step of the item given its filter's
    /// units keeps how each came out on each leg in the entry it keeps them in, under the key it filled. Merged by leg and
    /// unit, the newest's kept and never fewer. None in a record of schema 1, which release 0.7.2 wrote.
    /// </summary>
    public IReadOnlyList<FlowAffectedRan> Ran { get; init; } = [];

    /// <summary>Every unit it gives every leg: its filter's units, then those named for its item, each once.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Everywhere => [.. Units.Concat(Named.Select(named => named.Unit)).Distinct(StringComparer.Ordinal)];

    /// <summary>How a leg's line names it: the work item, by its name where it has one, or the key a step kept units under.</summary>
    [JsonIgnore]
    public string Said => Chosen ? ItemSaid(Item!, Name) : $"'{Key}'";

    /// <summary>
    /// Its work item's name as a step of the item filled its <c>affected</c>, for a reader: its choice's <see cref="Name"/>,
    /// or the key a step of the item kept its filter's units under, which is that fill; <see langword="null"/> for a step
    /// of no work item's, and where none was given.
    /// </summary>
    [JsonIgnore]
    public string? ItemName => Chosen ? Name : Item is null ? null : Key;

    /// <summary>How a work item is said: by its name where it has one, and the instance that first carried it.</summary>
    /// <param name="item">The item, as the run's records keep it.</param>
    /// <param name="name">Its name; null where it has none.</param>
    public static string ItemSaid(string item, string? name) => name is { Length: > 0 } ? $"work item '{name}' ({item})" : $"work item '{item}'";

    /// <summary>
    /// The units a check named for the work item of which some leg's runner listed a unit that only the name chose - no
    /// change and no doubt did - each once in the order named: what the codebase graph missed, as the check that named it
    /// judged. Held like with like: the name to the units of the leg's listing its runner listed for it
    /// (<see cref="Testing.Affected.AffectedLeg.NamedUnits"/>), and those to what chose them - never a name to a unit's name,
    /// another language for most runners. A name its runner lists nothing for ran nowhere, and is no miss; one of which
    /// that is not known is said nowhere here. None where no leg chose yet, a leg ran whole, or the newest visit owes a
    /// leg a choice, for what the graph chose there is not known. Linear: each leg's units and names read once.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> Missed
    {
        get
        {
            if (Legs is not [_, ..] legs || legs.Any(leg => leg.Whole || leg.Owed))
            {
                return [];
            }

            var missed = new HashSet<string>(StringComparer.Ordinal);

            foreach (var leg in legs)
            {
                var byNameAlone = leg.Units.Where(unit => unit.Source == Testing.Affected.AffectedSources.Named).Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);

                foreach (var named in leg.NamedUnits)
                {
                    if (named.Chose.Any(byNameAlone.Contains))
                    {
                        missed.Add(named.Unit);
                    }
                }
            }

            return [.. Named.Where(named => named.By == Testing.Affected.AffectedNamers.Check).Select(named => named.Unit).Distinct(StringComparer.Ordinal).Where(missed.Contains)];
        }
    }

    /// <summary>
    /// What it says, whole, for a reader of the run - a review of its work item, the self-audit: the units it gives every
    /// leg, and those named for its item with who named each; what each leg chose (<see cref="Testing.Affected.AffectedLeg.Describe"/>)
    /// with each doubt that added tests and why, or that its item owes a choice there or none at all; each change the graph
    /// read in full that reaches no test, with what it reached; and each unit named for the item that no leg's runner listed
    /// anything for. The one owner of how an entry reads as text.
    /// </summary>
    public string Told()
    {
        var said = new List<string>();

        if (Units.Count > 0)
        {
            said.Add($"given every leg: {string.Join(", ", Units)}");
        }

        if (Named.Count > 0)
        {
            said.Add($"named for it: {string.Join(", ", Named.Select(named => $"{named.Unit} (by {named.By})"))}");
        }

        if (Chosen)
        {
            if (Unasked)
            {
                said.Add("no test step of it has asked what its changes reach, so nothing is said of them");
            }
            else if (Legs is null)
            {
                said.Add("no leg owes it a choice: its changes reach no test and leave none in doubt");
            }
            else if (Legs.Count == 0)
            {
                said.Add("no leg's choice is kept yet, so what it needs on each is not known and each runs whole at the gate");
            }

            foreach (var leg in Legs ?? [])
            {
                said.Add(leg.Owed
                    ? $"leg '{leg.Leg}': its newest visit owes it a choice, so what it needs there now is not known and it runs whole at the gate; before, {leg.Describe()}"
                    : $"leg '{leg.Leg}': {leg.Describe()}");
                said.AddRange(leg.Doubts.Where(doubt => !doubt.Unbounded).Select(doubt => $"leg '{leg.Leg}' runs more for a doubt, {doubt.Said}"));
            }
        }

        said.AddRange(Untested.Select(untested
            => $"{untested.Change.Path}{(untested.Change.Id is { } id ? $" ({id})" : string.Empty)} reaches no test: it reached {(untested.Reached.Count == 0 ? "nothing" : string.Join(", ", untested.Reached.Select(step => step.Name)))}"));

        if (Nowhere.Count > 0)
        {
            said.Add($"named for it and run nowhere: {string.Join(", ", Nowhere)}");
        }

        return $"{Said}: {(said.Count == 0 ? "nothing kept" : string.Join("; ", said))}";
    }

    /// <summary>
    /// It with <paramref name="later"/>, a later visit's of the same entry, joined in: never smaller, and never narrower than
    /// what the later visit knows. Every unit and every name stays, each once in the order first kept; each leg the later
    /// visit chose on is joined to the newest choice (<see cref="Joined(Testing.Affected.AffectedLeg, Testing.Affected.AffectedLeg)"/>),
    /// and owes nothing; each leg it did not choose on - it owes every leg as its step starts (<c>[]</c>), and a leg that
    /// ended before it chose is missing from its answer - keeps what earlier visits chose, for the record, and is owed
    /// (<see cref="Testing.Affected.AffectedLeg.Owed"/>): the item's changes grew since, and what they need there is not
    /// known, so the run's gate runs it whole until a later answer chooses on it. Where the later visit owes no leg a
    /// choice - its item's changes reach nothing, asked of every change the item made - no leg is owed, and an entry that
    /// holds no leg's choice yet owes none either, for nothing chosen is lost. Whether it was ever asked is the asked one's;
    /// what is untested, and what ran nowhere, are the newest's; who kept it and when, the newest's. Linear in its legs.
    /// </summary>
    /// <param name="later">The same entry as a later visit keeps it.</param>
    public FlowAffectedTests With(FlowAffectedTests later)
    {
        ArgumentNullException.ThrowIfNull(later);

        IReadOnlyList<Testing.Affected.AffectedLeg>? legs = null;

        if (Legs is not null || later.Legs is not null)
        {
            var newer = new Dictionary<string, Testing.Affected.AffectedLeg>(StringComparer.Ordinal);

            foreach (var leg in later.Legs ?? [])
            {
                newer.TryAdd(leg.Leg, leg);
            }

            var earlier = new HashSet<string>(StringComparer.Ordinal);
            var joined = new List<Testing.Affected.AffectedLeg>();

            foreach (var leg in Legs ?? [])
            {
                earlier.Add(leg.Leg);
                joined.Add(newer.TryGetValue(leg.Leg, out var chosen) ? Joined(leg, chosen) : leg with { Owed = later.Legs is not null });
            }

            joined.AddRange((later.Legs ?? []).Where(leg => !earlier.Contains(leg.Leg)));
            legs = later.Legs is null && joined.Count == 0 ? null : joined;
        }

        // Each result by its leg and its unit, the later visit's read once.
        var ranLater = later.Ran.Select(ran => (ran.Leg, ran.Unit)).ToHashSet();

        return later with
        {
            Units = [.. Units.Concat(later.Units).Distinct(StringComparer.Ordinal)],
            Item = later.Item ?? Item,
            Name = later.Name ?? Name,
            Named = NamedWith(later.Named),
            Legs = legs,
            Ran = [.. Ran.Where(earlier => !ranLater.Contains((earlier.Leg, earlier.Unit))), .. later.Ran],
            Unasked = Unasked && later.Unasked,
        };
    }

    /// <summary>
    /// How <paramref name="test"/> on <paramref name="leg"/> came out in the newest of the item's test steps that ran it, as
    /// <see cref="FlowAffectedResults.RanOf"/> reads it: its results read for this one ask - a reader that asks of many tests
    /// reads them once (<see cref="Results"/>).
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="unit">The unit that holds the test; null where its run named none.</param>
    /// <param name="test">The test, as a run named it red; the leg's name where the leg itself is the one red test.</param>
    /// <param name="itself">Whether the leg itself is the one red test.</param>
    public FlowAffectedResult? RanOf(string leg, string? unit, string test, bool itself) => Results.RanOf(leg, unit, test, itself);

    /// <summary>Its results (<see cref="Ran"/>), read once: each looked up by its leg and its unit.</summary>
    [JsonIgnore]
    public FlowAffectedResults Results => new(Ran);

    /// <summary>
    /// It with <paramref name="named"/> - units a check named for its work item - joined to the units named for it, each once
    /// in the order first named, and nothing else of it changed: a check chooses no leg's units and says nothing of what the
    /// item's changes reach, so what each leg chose, what is owed, what is untested and what ran nowhere stay as they are.
    /// Who kept it and when, the check's.
    /// </summary>
    /// <param name="named">The units the check named.</param>
    /// <param name="by">The instance that named them.</param>
    /// <param name="at">When.</param>
    public FlowAffectedTests Naming(IReadOnlyList<Testing.Affected.AffectedNamed> named, string by, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentException.ThrowIfNullOrWhiteSpace(by);

        return this with { Named = NamedWith(named), By = by, At = at };
    }

    /// <summary>The units named for its item with <paramref name="later"/> joined in: each once, in the order first named.</summary>
    private IReadOnlyList<Testing.Affected.AffectedNamed> NamedWith(IReadOnlyList<Testing.Affected.AffectedNamed> later)
        => [.. Named.Concat(later).DistinctBy(named => named.Unit, StringComparer.Ordinal)];

    /// <summary>
    /// One leg's choice of an earlier visit joined to a later one's, never smaller: whole where either ran it whole - why
    /// the newest whole one ran it so, the union of a whole leg with anything being the whole leg - and otherwise every unit
    /// either chose, each once, the newest's own account of each it chose; its doubts each once; what each name named for
    /// the item chose, each name the newest's; owed no more, for the later one chose; what was listed, and the rest, the
    /// newest's.
    /// </summary>
    /// <param name="earlier">The earlier visit's choice.</param>
    /// <param name="later">The later visit's choice of the same leg.</param>
    public static Testing.Affected.AffectedLeg Joined(Testing.Affected.AffectedLeg earlier, Testing.Affected.AffectedLeg later)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(later);

        var whole = later.Whole || earlier.Whole;

        return later with
        {
            Units = [.. later.Units.Concat(earlier.Units).DistinctBy(unit => unit.Name, StringComparer.Ordinal)],
            Doubts = [.. later.Doubts.Concat(earlier.Doubts).DistinctBy(doubt => (doubt.Kind, doubt.Path, doubt.Id, doubt.Why))],
            Whole = whole,
            WholeBecause = !whole ? null : later.Whole ? later.WholeBecause : earlier.WholeBecause,
            Programs = [.. later.Programs.Concat(earlier.Programs).Distinct(StringComparer.Ordinal)],
            NamedUnits = [.. later.NamedUnits.Concat(earlier.NamedUnits).DistinctBy(named => named.Unit, StringComparer.Ordinal)],
            Owed = false,
        };
    }

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Key) ? "an entry names no key"
            : Units is null || Named is null || Untested is null || Nowhere is null || Ran is null ? $"the entry '{Key}' says what it keeps and not every list it is made of"
            : Units.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' holds a unit that is empty, or spaces alone"
            : Units.Distinct(StringComparer.Ordinal).Count() != Units.Count ? $"the entry '{Key}' holds a unit twice"
            : !FlowInstanceId.IsWellFormed(By) ? $"the entry '{Key}' names '{By}', which is not an instance id"
            : Item is not null && !FlowInstanceId.IsWellFormed(Item) ? $"the entry '{Key}' is of the work item '{Item}', which is not an instance id"
            : Named.Select(named => named is null ? $"the entry '{Key}' names a unit it says nothing of" : named.Problem()).FirstOrDefault(problem => problem is not null) is { } named ? named
            : Named.GroupBy(one => one.Unit, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"the entry '{Key}' names the unit '{same.Key}' twice"
            : Legs?.Select(leg => leg is null ? $"the entry '{Key}' holds a leg's choice it says nothing of" : leg.Problem()).FirstOrDefault(problem => problem is not null) is { } leg ? $"the entry '{Key}': {leg}"
            : Legs?.GroupBy(one => one.Leg, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } legTwice ? $"the entry '{Key}' holds leg '{legTwice.Key}''s choice twice"
            : Nowhere.Any(string.IsNullOrWhiteSpace) ? $"the entry '{Key}' says a unit that is empty ran nowhere"
            : Ran.Select(ran => ran is null ? $"the entry '{Key}' holds a result it says nothing of" : ran.Problem()).FirstOrDefault(problem => problem is not null) is { } ran ? $"the entry '{Key}': {ran}"
            : Ran.GroupBy(one => (one.Leg, one.Unit)).FirstOrDefault(twice => twice.Count() > 1) is { } ranTwice ? $"the entry '{Key}' holds the result of {FlowAffectedRan.Said(ranTwice.Key.Leg, ranTwice.Key.Unit)} twice"
            : null;
}

/// <summary>
/// How a unit a work item's test step chose on a leg, or was given by its filter - or the leg, where the step ran it whole -
/// came out in the newest of the item's test steps that ran it (<see cref="FlowAffectedTests.Ran"/>): what the gate reads as
/// the item's own result of a test it selected.
/// </summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Unit">The unit; null where the step ran the leg whole.</param>
/// <param name="Came">
/// How it came out: <c>passed</c>; <c>red</c>, its run having read its reports whole and named a test of it red;
/// <c>unbuilt</c>, its leg red at its build; <c>unreported</c>, its leg red with no test of it named, or with its reports
/// not read whole; <c>stopped</c>, its leg ended otherwise than passed or failed (<see cref="Testing.Affected.AgainOutcomes"/>,
/// <see cref="FlowProofOutcomes"/>).
/// </param>
/// <param name="Red">Each test of it the run named red - the leg itself, where it was the one red test - with what the step's proof made of it.</param>
/// <param name="By">The step that ran it.</param>
/// <param name="At">When the engine kept it.</param>
public sealed record FlowAffectedRan(
    string Leg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Unit,
    string Came,
    IReadOnlyList<FlowAffectedRanTest> Red,
    string By,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At)
{
    /// <summary>Every way a unit can have come out, in the order a reader is told them.</summary>
    public static IReadOnlyList<string> Outcomes { get; } =
        [Testing.Affected.AgainOutcomes.Passed, Testing.Affected.AgainOutcomes.Red, FlowProofOutcomes.Unbuilt, Testing.Affected.AgainOutcomes.Unreported, FlowProofOutcomes.Stopped];

    /// <summary>
    /// Its place in the run's record's own order, from 1: one more than every result the record held when the engine kept it,
    /// every result one step kept at once sharing it. So the newest of a work item's own results, whichever entry keeps
    /// them, is the one of the greatest place, whatever any clock said (<see cref="FlowAffectedResult.Order"/>); when it was
    /// kept (<see cref="At"/>) is for a reader alone.
    /// </summary>
    public long Order { get; init; }

    /// <summary>
    /// What <paramref name="line"/> - the line of a leg a work item's test step <paramref name="by"/> ran - ran of what the
    /// leg chose, each unit or the leg whole, and how each came out (<see cref="Of(Execution.LedgerLine, IReadOnlyList{string}, FlowProof, string)"/>);
    /// nothing where the leg chose nothing.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    /// <param name="proof">The step's proof of its red legs; null where it made none.</param>
    /// <param name="by">The step.</param>
    public static IReadOnlyList<FlowAffectedRan> Of(Execution.LedgerLine line, FlowProof? proof, string by)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.Affected is not { } chosen ? [] : Of(line, chosen.Whole ? null : [.. chosen.Units.Select(unit => unit.Name)], proof, by);
    }

    /// <summary>
    /// What <paramref name="line"/> - the line of a leg a work item's test step <paramref name="by"/> ran - ran of
    /// <paramref name="units"/>, each unit, or the leg whole where they are none, and how each came out, each test of it its
    /// run named red with what <paramref name="proof"/> made of it, where the proof ended. A unit no test its run named red
    /// is held in passed where every one of them is held in one of the units - else which of them its red tests are of is
    /// not known, and it is unreported - as the units a leg was given by name, in its runner's filter's language, may not
    /// be those its red tests are named in. The one owner of how a leg's line says what its units came to.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    /// <param name="units">
    /// The units it ran: those it chose, or, for a step given its filter's units (<c>filterFrom: named</c>), those it was given;
    /// <see langword="null"/> where it ran the leg whole.
    /// </param>
    /// <param name="proof">The step's proof of its red legs; null where it made none.</param>
    /// <param name="by">The step.</param>
    public static IReadOnlyList<FlowAffectedRan> Of(Execution.LedgerLine line, IReadOnlyList<string>? units, FlowProof? proof, string by)
    {
        ArgumentNullException.ThrowIfNull(line);

        var proved = proof is { Ended: true } ? proof.Legs.FirstOrDefault(leg => string.Equals(leg.Leg, line.Leg, StringComparison.Ordinal)) : null;
        var named = line.Red is { Unknown: null, Tests: [_, ..] } red ? red.Tests.DistinctBy(test => test.Name, StringComparer.Ordinal).ToList() : null;
        var came = line.Verdict switch
        {
            Execution.LegVerdict.Passed => Testing.Affected.AgainOutcomes.Passed,
            Execution.LegVerdict.Failed => line.Red is null ? FlowProofOutcomes.Unbuilt : named is null ? Testing.Affected.AgainOutcomes.Unreported : Testing.Affected.AgainOutcomes.Red,
            _ => FlowProofOutcomes.Stopped,
        };

        // What the proof made of each of the leg's red tests, read once.
        var verdicts = (proved?.Tests ?? []).GroupBy(each => each.Test, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().Verdict, StringComparer.Ordinal);

        FlowAffectedRanTest Proved(string test) => new(test, verdicts.GetValueOrDefault(test));

        // A leg red with no test named is its own one red test, of every unit it ran.
        IReadOnlyList<FlowAffectedRanTest> itself = line.Verdict == Execution.LegVerdict.Failed && named is null ? [Proved(line.Leg)] : [];

        if (units is null)
        {
            return [new FlowAffectedRan(line.Leg, null, came, [.. itself, .. (named ?? []).Select(test => Proved(test.Name))], by, default)];
        }

        // Each red test by the unit that holds it, read once.
        var ran = units.ToHashSet(StringComparer.Ordinal);
        var heldIn = (named ?? []).Where(test => test.Unit is not null).ToLookup(test => test.Unit!, StringComparer.Ordinal);
        var placed = named is null || named.All(test => test.Unit is { } unit && ran.Contains(unit));

        return
        [
            .. units.Distinct(StringComparer.Ordinal).Select(unit =>
            {
                var held = heldIn[unit].ToList();

                return new FlowAffectedRan(
                    line.Leg,
                    unit,
                    named is null ? came : held.Count > 0 ? Testing.Affected.AgainOutcomes.Red : placed ? Testing.Affected.AgainOutcomes.Passed : Testing.Affected.AgainOutcomes.Unreported,
                    [.. itself, .. held.Select(test => Proved(test.Name))],
                    by,
                    default);
            }),
        ];
    }

    /// <summary>How a result of <paramref name="leg"/> - of <paramref name="unit"/>, or the leg whole - is said.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="unit">The unit; null for the leg whole.</param>
    public static string Said(string leg, string? unit) => unit is null ? $"leg '{leg}' run whole" : $"unit '{unit}' on leg '{leg}'";

    /// <summary>
    /// How <paramref name="test"/>, of what it holds, came out: red, with what its proof made of it, where its run named it
    /// red; passed where its run passed, or read its reports whole and named only others red; as its run came out
    /// otherwise.
    /// </summary>
    /// <param name="test">The test, as a run named it red.</param>
    public (string Came, string? Verdict) Of(string test)
        => Red.FirstOrDefault(red => string.Equals(red.Test, test, StringComparison.Ordinal)) is { } red ? (Testing.Affected.AgainOutcomes.Red, red.Verdict)
            : Came is Testing.Affected.AgainOutcomes.Passed or Testing.Affected.AgainOutcomes.Red ? (Testing.Affected.AgainOutcomes.Passed, null)
            : (Came, null);

    /// <summary>What is wrong with this result; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a result names no leg"
            : Unit is not null && string.IsNullOrWhiteSpace(Unit) ? $"a result of leg '{Leg}' names a unit that is empty, or spaces alone"
            : !Outcomes.Contains(Came, StringComparer.Ordinal) ? $"the result of {Said(Leg, Unit)} says it came out '{Came}', which is none of {string.Join(", ", Outcomes)}"
            : Red is null || Red.Any(red => red is null || string.IsNullOrWhiteSpace(red.Test)) ? $"the result of {Said(Leg, Unit)} names a red test it says nothing of"
            : Red.FirstOrDefault(red => red.Verdict is { } verdict && !FlowProofVerdicts.All.Contains(verdict, StringComparer.Ordinal)) is { } unproved ? $"the result of {Said(Leg, Unit)} says its test '{unproved.Test}' was proved '{unproved.Verdict}', which is none of {string.Join(", ", FlowProofVerdicts.All)}"
            : !FlowInstanceId.IsWellFormed(By) ? $"the result of {Said(Leg, Unit)} names '{By}', which is not an instance id"
            : Order < 1 ? $"the result of {Said(Leg, Unit)} holds no place in the record's order: {Order}"
            : null;
}

/// <summary>How a test came out in the newest of a work item's own test steps that ran it (<see cref="FlowAffectedResults.RanOf"/>).</summary>
/// <param name="Came">How it came out (<see cref="FlowAffectedRan.Outcomes"/>).</param>
/// <param name="Verdict">What that step's proof made of it, where it was red there and the proof ended; null otherwise.</param>
/// <param name="By">That step.</param>
/// <param name="Order">
/// That result's place in the run's record's own order (<see cref="FlowAffectedRan.Order"/>): the newest of an item's results
/// kept in more than one entry is the one of the greatest, never the one a clock calls latest.
/// </param>
public sealed record FlowAffectedResult(string Came, string? Verdict, string By, long Order);

/// <summary>
/// The results one entry of the run's record of affected tests keeps (<see cref="FlowAffectedTests.Ran"/>), read once, each
/// by its leg and its unit: the one owner of how a test came out in the item's own test steps, which each test asked of
/// looks up and never reads them all again.
/// </summary>
public sealed class FlowAffectedResults
{
    /// <summary>For each leg and unit - none for the leg run whole - the newest result of it, with its place among them.</summary>
    private readonly Dictionary<(string Leg, string? Unit), (FlowAffectedRan Ran, int At)> _newest = [];

    /// <summary>Each leg's results, in the order kept.</summary>
    private readonly Dictionary<string, List<FlowAffectedRan>> _ofLeg = new(StringComparer.Ordinal);

    /// <summary>The results <paramref name="ran"/> holds, the newest last.</summary>
    /// <param name="ran">The results, as the entry keeps them.</param>
    public FlowAffectedResults(IReadOnlyList<FlowAffectedRan> ran)
    {
        ArgumentNullException.ThrowIfNull(ran);

        for (var at = 0; at < ran.Count; at++)
        {
            _newest[(ran[at].Leg, ran[at].Unit)] = (ran[at], at);

            if (!_ofLeg.TryGetValue(ran[at].Leg, out var of))
            {
                _ofLeg[ran[at].Leg] = of = [];
            }

            of.Add(ran[at]);
        }
    }

    /// <summary>
    /// How <paramref name="test"/> on <paramref name="leg"/> came out in the newest of the item's test steps that ran it,
    /// with that step: a test of <paramref name="unit"/> by the newest result of that unit, or of the leg run whole
    /// (<see cref="FlowAffectedRan.Of(string)"/>); the leg itself, where it is the one red test (<paramref name="itself"/>), passed
    /// where every result the newest step that ran the leg kept of it passed, and otherwise as the first that did not. Null
    /// where none of its test steps ran it, or kept how it came out.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="unit">The unit that holds the test; null where its run named none.</param>
    /// <param name="test">The test, as a run named it red; the leg's name where the leg itself is the one red test.</param>
    /// <param name="itself">Whether the leg itself is the one red test.</param>
    public FlowAffectedResult? RanOf(string leg, string? unit, string test, bool itself)
    {
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(test);

        if (!itself)
        {
            // The newer of the unit's own result and the leg's run whole.
            (FlowAffectedRan Ran, int At)? whole = _newest.TryGetValue((leg, null), out var ofLeg) ? ofLeg : null;
            (FlowAffectedRan Ran, int At)? ofUnit = unit is not null && _newest.TryGetValue((leg, unit), out var held) ? held : null;

            if ((ofUnit is { } one && (whole is not { } other || one.At > other.At) ? one : whole)?.Ran is not { } kept)
            {
                return null;
            }

            var (came, verdict) = kept.Of(test);
            return new FlowAffectedResult(came, verdict, kept.By, kept.Order);
        }

        if (!_ofLeg.TryGetValue(leg, out var results))
        {
            return null;
        }

        var newest = results[^1];

        foreach (var ran in results.Where(ran => string.Equals(ran.By, newest.By, StringComparison.Ordinal)))
        {
            if (ran.Red.FirstOrDefault(red => string.Equals(red.Test, test, StringComparison.Ordinal)) is { } red)
            {
                return new FlowAffectedResult(Testing.Affected.AgainOutcomes.Red, red.Verdict, newest.By, newest.Order);
            }

            if (ran.Came != Testing.Affected.AgainOutcomes.Passed)
            {
                return new FlowAffectedResult(ran.Came, null, newest.By, newest.Order);
            }
        }

        return new FlowAffectedResult(Testing.Affected.AgainOutcomes.Passed, null, newest.By, newest.Order);
    }
}

/// <summary>One test a work item's test step named red, as its entry's result keeps it (<see cref="FlowAffectedRan.Red"/>).</summary>
/// <param name="Test">The test, as its run named it; the leg's name where the leg itself was the one red test.</param>
/// <param name="Verdict">What the step's proof made of it (<see cref="FlowProofVerdicts"/>); null where its proof did not end.</param>
public sealed record FlowAffectedRanTest(string Test, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Verdict);

/// <summary>One issue the run found and left, with the proof of it.</summary>
/// <param name="Id">The issue's id: <c>pe-&lt;n&gt;</c>, in the order added.</param>
/// <param name="Title">What it is, in a line.</param>
/// <param name="Description">What it is, in the words the triage gave.</param>
/// <param name="Where">The files it is in, as the repository spells them.</param>
/// <param name="Proof">What the triage read or ran on the base commit - never what the reporting agent said.</param>
/// <param name="Why">Which of the three tests it passed none of: not related to the work, not critical, and in no step's way.</param>
/// <param name="FoundBy">The instance that found it.</param>
/// <param name="FoundAt">When it was found.</param>
public sealed record PreExistingIssue(
    string Id,
    string Title,
    string Description,
    IReadOnlyList<string> Where,
    PreExistingProof Proof,
    string Why,
    string FoundBy,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset FoundAt)
{
    /// <summary>What is wrong with this issue; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) || !Id.StartsWith("pe-", StringComparison.Ordinal) ? "its id is pe-<n>"
            : string.IsNullOrWhiteSpace(Title) ? "it names nothing in its title"
            : string.IsNullOrWhiteSpace(Description) ? "it says nothing in its description"
            : Where.Count == 0 || Where.Any(path => string.IsNullOrWhiteSpace(path)) ? "it names no file it is in"
            : Proof.Problem() is { } proof ? proof
            : string.IsNullOrWhiteSpace(Why) ? "it says not why it was left"
            : !FlowInstanceId.IsWellFormed(FoundBy) ? $"'{FoundBy}' is not an instance id"
            : null;
}

/// <summary>The proof of a pre-existing issue: what the triage read or ran on the base commit.</summary>
/// <param name="Kind">What the proof is: <c>read</c> or <c>ran</c>.</param>
/// <param name="At">The commit it was made on.</param>
/// <param name="File">The file it read; null where it ran.</param>
/// <param name="Lines">The lines it read, as a range; null where it ran.</param>
/// <param name="Quote">What the lines say, whole, however long; null where it ran.</param>
/// <param name="Command">The call it made - its tool and its input, a history read or a leg tool's - or, in a record an older tool wrote, the command it ran; null where it read.</param>
/// <param name="Output">What the call answered, whole, however long; null where it read.</param>
public sealed record PreExistingProof(string Kind, string At, string? File = null, string? Lines = null, string? Quote = null, string? Command = null, string? Output = null)
{
    /// <summary>What is wrong with this proof; null when nothing is. A quote or an output is never wrong for its length: a proof is kept whole.</summary>
    public string? Problem()
        => Kind is not ("read" or "ran") ? $"'{Kind}' is not what a proof is"
            : string.IsNullOrWhiteSpace(At) ? "it says no commit it was made on"
            : Kind == "read" && (string.IsNullOrWhiteSpace(File) || string.IsNullOrWhiteSpace(Lines) || string.IsNullOrWhiteSpace(Quote)) ? "a proof that reads names the file, the lines and what they say"
            : Kind == "ran" && (string.IsNullOrWhiteSpace(Command) || string.IsNullOrWhiteSpace(Output)) ? "a proof that runs names the call and what it answered"
            : null;
}

/// <summary>
/// The run's record of the issues its triages sent to its next round, <c>next-round.json</c>: each a defect the run
/// took from a round's work and owes its next round as a work item listed and started first, with its size, and - once a work item settled
/// it - that item. What <c>run.nextRound</c> reads: the issues no work item of the run has settled, for the rounds to
/// go on while one is left. Nothing else writes the file, and it holds nothing but the issue, its size and what settled
/// it.
/// </summary>
/// <param name="Schema">The file's schema; 1.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When this record was written.</param>
/// <param name="Issues">Each issue owed a next round, in the order added.</param>
public sealed record FlowNextRoundFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<FlowNextIssue> Issues)
{
    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => Schema != 1 ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Issues.Any(issue => issue.Problem() is { } problem) ? Issues.First(issue => issue.Problem() is not null).Problem()!
            : Issues.Select((issue, at) => (issue, at)).Any(pair => !string.Equals(pair.issue.Id, $"nx-{(pair.at + 1).ToString(CultureInfo.InvariantCulture)}", StringComparison.Ordinal))
                ? "ids are nx-<n>, in the order added"
            : null;
}

/// <summary>
/// One issue the run owes its next round, with its size: what the planner and the self-audit are told to make a work item
/// of the round, listed and started first and built beside the rest, which names it in <c>settles</c>; what every check whose items a round opens with lets an
/// item settle; and what the check that opens the round holds its items to. It is settled by the
/// work item that names it, once that item ended done with its work landed - a commit of its own made - never by one
/// that ended done with nothing landed, as an item a person skipped does.
/// </summary>
/// <param name="Id">The issue's id: <c>nx-&lt;n&gt;</c>, in the order added.</param>
/// <param name="Title">What it is, in a line.</param>
/// <param name="Description">What it is, in the words the triage gave.</param>
/// <param name="Where">The files it is in, as the repository spells them.</param>
/// <param name="Files">The files fixing it touches, as the triage sized it.</param>
/// <param name="Build">What must be built to fix it; empty where nothing must.</param>
/// <param name="MeasureFirst">What must be measured before it is fixed; empty where nothing must.</param>
/// <param name="FoundBy">The triage instance that sent it to the next round.</param>
/// <param name="FoundAt">When it was sent.</param>
public sealed record FlowNextIssue(
    string Id,
    string Title,
    string Description,
    IReadOnlyList<string> Where,
    IReadOnlyList<string> Files,
    string Build,
    IReadOnlyList<string> MeasureFirst,
    string FoundBy,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset FoundAt)
{
    /// <summary>
    /// The work item that settled it - the instance of its <c>forEach</c> item that named it in <c>settles</c> and ended
    /// done with a commit of its own made - or null while it is owed still.
    /// </summary>
    public string? SettledBy { get; init; }

    /// <summary>What the run's words and its report say became of an issue the run owes its next round, while it is owed.</summary>
    public const string OwedState = "next round";

    /// <summary>What the run's words and its report say became of an issue the run owed its next round, once a work item settled it.</summary>
    public const string SettledState = "fixed in a later round";

    /// <summary>
    /// What became of the issue, as the run's report says it: fixed in a later round, by the work item that settled it,
    /// or owed the next round still - what a run that ended with it so left.
    /// </summary>
    public string Said()
        => SettledBy is { } settled
            ? $"'{Id}' {Title}: {SettledState}, by '{settled}'"
            : $"'{Id}' {Title}: {OwedState}, not settled";

    /// <summary>
    /// Each member of the value <c>run.nextRound</c> and a round's plan check read of an issue, in order, with what it
    /// holds of the issue: a text, or a list of texts. The one owner of that value's shape - its value
    /// (<see cref="Value"/>) and the schema an expression reading it is typed by (<see cref="ValueSchema"/>) are both
    /// made from it, so neither holds a member the other does not.
    /// </summary>
    private static readonly IReadOnlyList<(string Name, Func<FlowNextIssue, string>? Text, Func<FlowNextIssue, IReadOnlyList<string>>? Texts)> ValueMembers =
    [
        ("id", issue => issue.Id, null),
        ("title", issue => issue.Title, null),
        ("description", issue => issue.Description, null),
        ("where", null, issue => issue.Where),
        ("files", null, issue => issue.Files),
        ("build", issue => issue.Build, null),
        ("measureFirst", null, issue => issue.MeasureFirst),
    ];

    /// <summary>
    /// The issue as <c>run.nextRound</c> and a round's plan check read it: its id, what it is, where it is, and its size -
    /// the files the fix touches, what must be built, and what must be measured first.
    /// </summary>
    public JsonObject Value()
        => new(ValueMembers.Select(member => KeyValuePair.Create(
            member.Name,
            member.Text is { } text ? (JsonNode?)JsonValue.Create(text(this)) : new JsonArray([.. member.Texts!(this).Select(path => (JsonNode?)path)]))));

    /// <summary>The schema of one issue's <see cref="Value"/>: a closed object holding each of its members, every one required.</summary>
    public static JsonObject ValueSchema()
        => new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray([.. ValueMembers.Select(member => (JsonNode?)member.Name)]),
            ["properties"] = new JsonObject(ValueMembers.Select(member => KeyValuePair.Create(
                member.Name,
                (JsonNode?)(member.Text is not null
                    ? new JsonObject { ["type"] = "string" }
                    : new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } })))),
        };

    /// <summary>What is wrong with this issue; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) || !Id.StartsWith("nx-", StringComparison.Ordinal) ? "its id is nx-<n>"
            : string.IsNullOrWhiteSpace(Title) ? "it names nothing in its title"
            : string.IsNullOrWhiteSpace(Description) ? "it says nothing in its description"
            : Where.Count == 0 || Where.Any(path => string.IsNullOrWhiteSpace(path)) ? "it names no file it is in"
            : Files.Count == 0 || Files.Any(path => string.IsNullOrWhiteSpace(path)) ? "its size names no file the fix touches: a next round's item is sized by its files"
            : !FlowInstanceId.IsWellFormed(FoundBy) ? $"'{FoundBy}' is not an instance id"
            : SettledBy is { } settled && !FlowInstanceId.IsWellFormed(settled) ? $"it says it was settled by '{settled}', which is not an instance id"
            : null;
}

/// <summary>
/// One item's closure ledger, <c>closure-ledger.json</c> in its agent's directory: which rounds of review reopened each
/// of its classes, kept by the engine across the fix loop's iterations and across a resume. The <c>route-findings</c>
/// step writes it and the <c>class-closure</c> check reads it: a class reopened a second time is the check's own cause
/// for a home audit, whichever course asks for it.
/// </summary>
/// <param name="Schema">The file's schema; 1.</param>
/// <param name="Agent">The agent whose item the ledger is of.</param>
/// <param name="Classes">Each class of the item's record the run's reviews have reopened, with the routings that counted it.</param>
public sealed record FlowClosureLedgerFile(int Schema, string Agent, IReadOnlyList<FlowClosureReopens> Classes)
{
    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => Schema != 1 ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1"
            : string.IsNullOrWhiteSpace(Agent) ? "it names no agent"
            : Classes.Any(entry => entry.Problem() is { } problem) ? Classes.First(entry => entry.Problem() is not null).Problem()
            : Classes.GroupBy(entry => entry.Class, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice
                ? $"it holds the class '{twice.Key}' twice, and a class holds one entry"
            : null;

    /// <summary>
    /// The ledger with <paramref name="routing"/> counted for each of <paramref name="reopened"/>: a routing already
    /// counted for a class - the same instance run again, after a crash, a stop or a resume - adds nothing, so a round
    /// reopens a class once however often its routing runs. A class met for the first time joins after those the ledger
    /// holds, in the order given.
    /// </summary>
    /// <param name="routing">The <c>route-findings</c> instance that routed the round.</param>
    /// <param name="reopened">The classes its round reopened, by id.</param>
    public FlowClosureLedgerFile Counting(string routing, IEnumerable<string> reopened)
    {
        ArgumentNullException.ThrowIfNull(reopened);

        var classes = Classes.ToList();

        foreach (var id in reopened)
        {
            var at = classes.FindIndex(entry => string.Equals(entry.Class, id, StringComparison.Ordinal));

            if (at < 0)
            {
                classes.Add(new FlowClosureReopens(id, [routing]));
            }
            else if (!classes[at].By.Contains(routing, StringComparer.Ordinal))
            {
                classes[at] = classes[at] with { By = [.. classes[at].By, routing] };
            }
        }

        return this with { Classes = classes };
    }

    /// <summary>The classes reopened twice or more, by id: those the class-closure check asks a home audit of.</summary>
    public IReadOnlySet<string> ReopenedTwice()
        => Classes.Where(entry => FlowClosureReopens.AsksItsHomeAudit(entry.Reopens)).Select(entry => entry.Class).ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// One class of an item's record, and the routings - each a <c>route-findings</c> instance, one a round of review - that
/// found another instance of it. A class's count is how many routings name it, so the routing of one round run twice is
/// counted once.
/// </summary>
/// <param name="Class">The class, by the id the item's plan or record knows it by, compared ordinally: an id is no path.</param>
/// <param name="By">The routings that reopened it, each once, in the order they were counted.</param>
public sealed record FlowClosureReopens(string Class, IReadOnlyList<string> By)
{
    /// <summary>The reopenings at which a class is sent to its home audit instead of back to its builder: the second.</summary>
    public const int HomeAuditAt = 2;

    /// <summary>
    /// Whether a class reopened in <paramref name="reopens"/> rounds is owed its home audit: the one rule the route, the
    /// class-closure check and the report read.
    /// </summary>
    /// <param name="reopens">How many rounds of review reopened it.</param>
    public static bool AsksItsHomeAudit(int reopens) => reopens >= HomeAuditAt;

    /// <summary>How many rounds of review reopened the class, one send-back a round.</summary>
    [JsonIgnore]
    public int Reopens => By.Count;

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Class) ? "an entry names no class"
            : By.Count == 0 ? $"the class '{Class}' names no routing that reopened it"
            : By.FirstOrDefault(routing => !FlowInstanceId.IsWellFormed(routing)) is { } wrong ? $"the class '{Class}' names '{wrong}', which is not an instance id"
            : By.Distinct(StringComparer.Ordinal).Count() != By.Count ? $"the class '{Class}' names one routing twice"
            : null;
}

/// <summary>
/// What a run's class-closure checks and its routings say of its items' classes, gathered alike by the run's words
/// (<c>{run.closure}</c>, <c>{run.claims}</c>, <c>{run.hotspots}</c>, <c>{run.reopened}</c>) and by its report: of each
/// item, the newest check that ended done - the record it judged and the hotspots it named - and the newest routing that
/// ended done - how many rounds reopened each class, as the item's ledger counted them at that routing. A step is known
/// by its type, never by the shape of its output, so a plan audit's own closure member is no item's record; and an item
/// no check judged - one a person skipped - has none.
/// </summary>
public static class FlowClosureRecords
{
    /// <summary>The type of the step that judges an item's record.</summary>
    public const string CheckType = "class-closure";

    /// <summary>The type of the step that routes a review's findings and counts the item's reopenings.</summary>
    public const string RouteType = "route-findings";

    /// <summary>One step of the run as the engine and its records both hold it.</summary>
    /// <param name="Instance">Its instance id.</param>
    /// <param name="Item">What it is known to be a step of, whichever instance carries the item (<see cref="FlowItems.KnownItemOf"/>).</param>
    /// <param name="Type">Its type; null for a group.</param>
    /// <param name="Done">Whether it ended done.</param>
    /// <param name="Output">What it answered; null for none.</param>
    public readonly record struct Step(string Instance, string Item, string? Type, bool Done, JsonNode? Output);

    /// <summary>
    /// Each item's record as the newest check that judged it read it, one list of its entries an item, with the item, in
    /// the order the items' checks were first met; an item whose record names no class is left out.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    public static IReadOnlyList<(string Item, IReadOnlyList<JsonObject> Record)> RecordsOf(IEnumerable<Step> steps)
        => [.. NewestOfEach(steps, CheckType)
            .Select(check => (check.Item, Record: (IReadOnlyList<JsonObject>)[.. (check.Output["record"] as JsonArray ?? []).OfType<JsonObject>()]))
            .Where(item => item.Record.Count > 0)];

    /// <summary>Each home the newest check of each item named a hotspot, with its class and how often the run touched it, and the item.</summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    public static IReadOnlyList<(string Item, ClassClosureHotspot Hotspot)> HotspotsOf(IEnumerable<Step> steps)
        => [.. NewestOfEach(steps, CheckType)
            .SelectMany(check => (check.Output["hotspots"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(hotspot => (check.Item, new ClassClosureHotspot(TextOf(hotspot["class"]), TextOf(hotspot["path"]), CountOf(hotspot["touches"])))))];

    /// <summary>
    /// Each class the run's reviews reopened, with how many rounds reopened it, as the newest routing of each item that
    /// ended done answered it - the item's ledger as that routing counted it.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    public static IReadOnlyList<(string Class, int Rounds)> ReopenedOf(IEnumerable<Step> steps)
        => [.. NewestOf(steps, RouteType).SelectMany(ReopenedIn)];

    /// <summary>
    /// What each item's work did to its classes, so a repository can see whether its rounds converge: of each class of the
    /// record the item's newest check judged, the sites consolidated into its home and those deleted, the cells pinned, the
    /// neighbours measured and those not, and how many rounds its reviews sent it back - the item's ledger as its newest
    /// routing counted it - whether it carries a home audit; and how many rounds of review routed the item, each routing
    /// that ended done one round, however often it ran. In the order the items' checks were first met; an item whose record
    /// names no class is left out, as <see cref="RecordsOf"/> leaves it.
    /// </summary>
    /// <param name="steps">The run's steps, in the order they were made.</param>
    public static IReadOnlyList<FlowClosureItem> ItemsOf(IEnumerable<Step> steps)
    {
        var all = steps.ToList();
        var routed = all
            .Where(step => step.Done && string.Equals(step.Type, RouteType, StringComparison.Ordinal))
            .GroupBy(step => step.Item, StringComparer.Ordinal)
            .ToDictionary(item => item.Key, item => item.Select(step => step.Instance).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        var sentBack = NewestOfEach(all, RouteType)
            .ToDictionary(
                route => route.Item,
                route => (IReadOnlyList<(string Class, int Rounds)>)[.. ReopenedIn(route.Output)],
                StringComparer.Ordinal);

        return [.. NewestOfEach(all, CheckType)
            .Select(check => (check.Item, Record: (IReadOnlyList<ClassClosureRecord>)[.. (check.Output["record"] as JsonArray ?? []).Select(ClassClosureRecord.In).OfType<ClassClosureRecord>()]))
            .Where(item => item.Record.Count > 0)
            .Select(item => new FlowClosureItem(
                item.Item,
                routed.GetValueOrDefault(item.Item),
                [.. item.Record.Select(entry => new FlowClosureClass(
                    entry.Class,
                    entry.SitesConsolidated,
                    entry.SitesDeleted,
                    entry.CellsPinned,
                    entry.NeighboursMeasured,
                    entry.NeighboursUnmeasured,
                    sentBack.GetValueOrDefault(item.Item, []).Where(reopened => string.Equals(reopened.Class, entry.Class, StringComparison.Ordinal)).Sum(reopened => reopened.Rounds),
                    entry.HomeAudit is not null))]))];
    }

    /// <summary>The newest step of <paramref name="type"/> of each item that ended done, its output, in the order the items were first met.</summary>
    private static IEnumerable<JsonObject> NewestOf(IEnumerable<Step> steps, string type)
        => NewestOfEach(steps, type).Select(newest => newest.Output);

    /// <summary>The newest step of <paramref name="type"/> of each item that ended done, with its item, in the order the items were first met.</summary>
    private static IEnumerable<(string Item, JsonObject Output)> NewestOfEach(IEnumerable<Step> steps, string type)
        => steps
            .Where(step => step.Done && string.Equals(step.Type, type, StringComparison.Ordinal) && step.Output is JsonObject)
            .GroupBy(step => step.Item, StringComparer.Ordinal)
            .Select(item => (item.Key, (JsonObject)item.Last().Output!));

    /// <summary>Each class a routing's output says the item's reviews reopened, with how many rounds.</summary>
    private static IEnumerable<(string Class, int Rounds)> ReopenedIn(JsonObject route)
        => (route["reopened"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(entry => (TextOf(entry[FindingRoutes.ClassMember]), CountOf(entry[FindingRoutes.RoundsMember])));

    /// <summary>A JSON text's value; empty where it is none.</summary>
    private static string TextOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    /// <summary>A JSON whole number's value; 0 where it is none.</summary>
    internal static int CountOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<int>(out var count) ? count : 0;
}

/// <summary>
/// What one item's work did to its classes (<see cref="FlowClosureRecords.ItemsOf"/>): the rounds of review that routed
/// it, and each class of the record its newest check judged - said in one sentence by the run's words and the report
/// alike (<see cref="Said"/>), and kept in the report's document as <see cref="ToJson"/> writes it.
/// </summary>
/// <param name="Item">The item, by the instance that first carried it - by its own, where that cannot be told.</param>
/// <param name="ReviewRounds">How many rounds of review routed it.</param>
/// <param name="Classes">Each class of its record, in the record's order.</param>
public sealed record FlowClosureItem(string Item, int ReviewRounds, IReadOnlyList<FlowClosureClass> Classes)
{
    /// <summary>How many of its classes carry a home audit.</summary>
    public int HomeAudits => Classes.Count(@class => @class.HomeAudit);

    /// <summary>The item in one sentence: its rounds of review and home audits, and each class's counts.</summary>
    public string Said()
        => $"'{Item}': {Count(ReviewRounds)} review round(s), {Count(HomeAudits)} home audit(s), classes "
            + string.Join(", ", Classes.Select(@class => $"'{@class.Class}' ({Count(@class.SitesConsolidated)} site(s) consolidated, {Count(@class.SitesDeleted)} deleted, "
                + $"{Count(@class.CellsPinned)} cell(s) pinned, {Count(@class.NeighboursMeasured)} neighbour(s) measured, {Count(@class.NeighboursUnmeasured)} unmeasured, "
                + $"sent back {Count(@class.SendBacks)} time(s){(@class.HomeAudit ? ", home audited" : string.Empty)})"));

    /// <summary>The item as the report's document keeps it.</summary>
    public JsonObject ToJson()
        => new()
        {
            ["item"] = Item,
            ["reviewRounds"] = ReviewRounds,
            ["homeAudits"] = HomeAudits,
            ["classes"] = new JsonArray([.. Classes.Select(@class => (JsonNode?)new JsonObject
            {
                ["class"] = @class.Class,
                ["sitesConsolidated"] = @class.SitesConsolidated,
                ["sitesDeleted"] = @class.SitesDeleted,
                ["cellsPinned"] = @class.CellsPinned,
                ["neighboursMeasured"] = @class.NeighboursMeasured,
                ["neighboursUnmeasured"] = @class.NeighboursUnmeasured,
                ["sendBacks"] = @class.SendBacks,
                ["homeAudit"] = @class.HomeAudit,
            })]),
        };

    /// <summary>The item the report's document keeps in <paramref name="node"/>, as <see cref="ToJson"/> wrote it.</summary>
    /// <param name="node">One entry of the report's convergence <c>items</c>.</param>
    public static FlowClosureItem In(JsonNode? node)
        => new(
            node?["item"] is JsonValue item && item.TryGetValue<string>(out var id) ? id : string.Empty,
            FlowClosureRecords.CountOf(node?["reviewRounds"]),
            [.. (node?["classes"] as JsonArray ?? []).OfType<JsonObject>().Select(@class => new FlowClosureClass(
                @class["class"] is JsonValue named && named.TryGetValue<string>(out var name) ? name : string.Empty,
                FlowClosureRecords.CountOf(@class["sitesConsolidated"]),
                FlowClosureRecords.CountOf(@class["sitesDeleted"]),
                FlowClosureRecords.CountOf(@class["cellsPinned"]),
                FlowClosureRecords.CountOf(@class["neighboursMeasured"]),
                FlowClosureRecords.CountOf(@class["neighboursUnmeasured"]),
                FlowClosureRecords.CountOf(@class["sendBacks"]),
                @class["homeAudit"] is JsonValue audited && audited.TryGetValue<bool>(out var audit) && audit))]);

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>What one item's work did to one of its classes, as its record and its routings count it.</summary>
/// <param name="Class">The class, by its id.</param>
/// <param name="SitesConsolidated">How many of its sites now read their home.</param>
/// <param name="SitesDeleted">How many of its sites the work deleted.</param>
/// <param name="CellsPinned">How many cells of its universe the pin covers.</param>
/// <param name="NeighboursMeasured">How many of its neighbours were measured.</param>
/// <param name="NeighboursUnmeasured">How many of its neighbours were not, each with its reason.</param>
/// <param name="SendBacks">How many rounds of review sent it back.</param>
/// <param name="HomeAudit">Whether its record carries a home audit.</param>
public sealed record FlowClosureClass(string Class, int SitesConsolidated, int SitesDeleted, int CellsPinned, int NeighboursMeasured, int NeighboursUnmeasured, int SendBacks, bool HomeAudit);

/// <summary>
/// The run's live owner, <c>.orchestrators/&lt;run&gt;.owner.json</c>: the process that drives it. A live owner refuses
/// a session (13); a dead one is reclaimed and said - and what its steps started is ended at the resume before anything
/// is continued.
/// </summary>
/// <param name="Machine">The machine the engine runs on.</param>
/// <param name="ProcessId">The engine's process id.</param>
/// <param name="StartedAt">When the engine took the run.</param>
/// <param name="Stamp">What tells that engine from a later process given its id; null where this machine would not say.</param>
public sealed record RunOwner(string Machine, int ProcessId, [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt, string? Stamp = null)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Machine) ? "it names no machine"
            : ProcessId < 1 ? $"its process id is {ProcessId.ToString(CultureInfo.InvariantCulture)}"
            : null;
}

/// <summary>What one change of a run is, as the coordinator hands it to the records: which of the run's kinds it is, the instance it is about where one is, and the run whole.</summary>
public enum FlowChangeKind
{
    /// <summary>A session of the run began: the run's records are made whole where they are not there.</summary>
    SessionBegan,

    /// <summary>A session began over a run another left: what it left is taken up, and the records say so.</summary>
    Resumed,

    /// <summary>One instance changed: created, started, asked, answered or ended.</summary>
    Step,

    /// <summary>A safe pause began: recorded before anything is touched.</summary>
    PauseBegan,

    /// <summary>One reason step handed off, its handoff written in its own directory.</summary>
    Handoff,

    /// <summary>The safe pause completed: its last handoff written and everything it left running recorded.</summary>
    PauseCompleted,

    /// <summary>
    /// A stop of the steps in flight was applied - the run's hard stop, a safe pause's <c>all</c> asked once the pause
    /// had begun, or a stop once the pause was complete, which a pause that said all already records on its own: recorded
    /// as it is applied, before any step it stops is touched, so the run's state says it from then on, whatever a runner
    /// its drain waits for still does.
    /// </summary>
    StopApplied,

    /// <summary>A session ended, however it ended: in order, or by its cancellation token once it went on.</summary>
    SessionEnded,

    /// <summary>An answer was given from outside the session - taken from the inbox, or refused where its question was no longer open.</summary>
    Answer,

    /// <summary>
    /// The run's advisor answered an open question with a recommendation or left it without one, or an asking of it ended
    /// while it ran was taken, what it spent counted, or let go of: about the step that asked, whose own record is written
    /// with it, for what the advice spent is that step's measure's - and about the run where its own question asked.
    /// </summary>
    Advised,

    /// <summary>An iteration was added to a loop at its bound, for a plan update that owes it work.</summary>
    IterationAdded,

    /// <summary>
    /// A session's start is over and the session goes on: what the start held is written, every recommendation the run owes
    /// is sought and what was handed over meanwhile weighed - the start's own write, so the run's state says what the engine
    /// does from here on, never that it is starting (<see cref="FlowFile.Starting"/>), however long it then writes nothing.
    /// </summary>
    StartEnded,
}

/// <summary>
/// The run whole, as the coordinator holds it, handed to the records at every change: everything <c>flow.json</c> and
/// <c>workflow.json</c> say, and each step's own record. The records own nothing of the graph; this is the whole of
/// what they are told, and they are written from it, in the one order the run's law names. It holds the run by value -
/// nothing the engine changes after - so a write held while a session's start is, and made later, says the run exactly
/// as it stood when the change was taken.
/// </summary>
/// <param name="Status">How the run stands.</param>
/// <param name="EndedAt">When the run ended, where a session ended it; null while it runs.</param>
/// <param name="Spent">What the run's reasoning had spent against its budget when the change was taken.</param>
/// <param name="BudgetGranted">How many times the budget was answered more.</param>
/// <param name="Pause">The safe pause the run was under or was ended by when the change was taken; null where none.</param>
/// <param name="Steps">Every step instance, in the order the run made them.</param>
/// <param name="Next">The steps that would start now, in the order they would start.</param>
/// <param name="WaitingOn">The questions the run holds open, in the order they were raised.</param>
/// <param name="Redirects">Every redirect the run owes and has not made yet, in the order decided; null where none is owed.</param>
/// <param name="Hold">The plan update the run is held for, and when it was taken; null where none is under way.</param>
/// <param name="PreExisting">The run's pre-existing issues by what became of them; null until it has one.</param>
/// <param name="Issues">
/// Every pre-existing issue the run has listed, whole, where the change holds them: the records write the run's file of
/// them in this change's own order - after the run's status, before the event - where the list differs from the one
/// last written; null where the change says nothing of them.
/// </param>
/// <param name="NextRound">
/// Every issue the run owes its next round, whole, where the change holds them: the records write the run's file of
/// them as they write its listed issues; null where the change says nothing of them.
/// </param>
/// <param name="StoppingSince">When the stop the session ends with was applied - its hard stop, or a stop once its pause was complete; null where none was (<see cref="FlowFile.StoppingSince"/>).</param>
/// <param name="Starting">Whether the change was taken while the engine's start was under way and took what it was handed, no stop and no pause asked of it (<see cref="FlowFile.Starting"/>) - and, for a write a start held, still so as it is made.</param>
/// <param name="Session">
/// Which of its engine's sessions took the change, from 1: its first for what it writes before driving one, one more for
/// each it drives, and between two the one that ended - which the records name the run's session by
/// (<see cref="FlowEvent.Session"/>).
/// </param>
public sealed record FlowSnapshot(
    FlowRunStatus Status,
    DateTimeOffset? EndedAt,
    FlowBudgetRecord Spent,
    int BudgetGranted,
    FlowPauseRecord? Pause,
    IReadOnlyList<FlowSnapshotStep> Steps,
    IReadOnlyList<string> Next,
    IReadOnlyList<string> WaitingOn,
    IReadOnlyList<FlowRedirectRecord>? Redirects = null,
    FlowHoldRecord? Hold = null,
    WorkflowPreExisting? PreExisting = null,
    IReadOnlyList<PreExistingIssue>? Issues = null,
    IReadOnlyList<FlowNextIssue>? NextRound = null,
    DateTimeOffset? StoppingSince = null,
    bool Starting = false,
    int Session = 1);

/// <summary>
/// What an engine stands on once a stop or a pause is asked of its start under way - the one owner of what the run's state
/// says of the engine from that moment, written at once over the state the start found, outside its hold
/// (<see cref="IFlowRecords.Stand"/>), and by every write the session makes after it, a write the start held from before it
/// among them, until the loop's own record of the stop or the pause says it: the stop applied from the moment it was asked
/// (<see cref="FlowFile.StoppingSince"/>), after which the start seeks no advice and the engine ends its session, or the
/// pause asked then, begun and not complete (<see cref="FlowFile.Pause"/>), which defers each advice to the pause's end - and
/// never that the engine is starting (<see cref="FlowFile.Starting"/>), for from that moment the start refuses an answer
/// handed to it to a question owing the recommendation it would have sought; with it, at once, each question the session
/// before left sought is written deferred, as the start defers it, for no advisor of this engine seeks it
/// (<see cref="On(FlowQuestionsFile, IReadOnlyCollection{string})"/>). So a reader of the run's state names the step
/// the engine takes for such a question - the resume once it has gone, or the pause once it is complete
/// (<see cref="FlowAnswerRules.NextStepOf"/>) - exactly as the engine's refusal names it, whatever the session before it
/// left the state saying.
/// </summary>
/// <param name="At">When the stop or the pause was asked of the start.</param>
/// <param name="Pause">The pause asked, by its cause and whether it stops the machine steps too; null for a stop.</param>
public sealed record FlowStartsStanding(DateTimeOffset At, FlowPauseRequest? Pause)
{
    /// <summary>The pause asked, as the run's state holds it: begun as it was asked, no handoff written yet, not complete; null for a stop.</summary>
    public FlowPauseRecord? Paused => Pause is { } asked ? new FlowPauseRecord(asked.Cause, asked.All, At, [], null) : null;

    /// <summary>
    /// The run's state as the standing says it, written at once: never starting, and the stop applied - the pause the state
    /// holds kept as the run's record of where it stood, which a stop is read before - or the pause asked, in the place of a
    /// stop and of a pause that began before it, which the session before left. Everything else stands as written.
    /// </summary>
    /// <param name="flow">The run's state as it stands.</param>
    public FlowFile On(FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        return Pause is null
            ? flow with { Starting = null, StoppingSince = At }
            : flow with { Starting = null, StoppingSince = null, Pause = PauseOver(flow.Pause) };
    }

    /// <summary>
    /// A change as it is written while the standing holds: never starting, and the stop applied from the moment it was asked
    /// where the change was taken before the loop applied it - a write the start held among them - or the pause asked where
    /// the change holds none the engine began since (<see cref="FlowFile.Pause"/>). The loop begins the pause it takes up, and
    /// applies the stop, at the standing's own moment, so its own records say what the standing said.
    /// </summary>
    /// <param name="snapshot">The run as it stood when the change was taken.</param>
    public FlowSnapshot On(FlowSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return Pause is null
            ? snapshot with { Starting = false, StoppingSince = snapshot.StoppingSince ?? At }
            : snapshot with { Starting = false, Pause = PauseOver(snapshot.Pause) };
    }

    /// <summary>
    /// The run's questions as the standing says them, written at once with the state: each open one the session before left
    /// sought (<paramref name="leftSought"/>), which no advisor of this engine seeks, deferred as the start defers every advice
    /// it owes under a stop or a pause (<see cref="FlowRecommendation.Withheld"/>) - so no reader takes it for one the engine's
    /// advisor seeks now. Every other question stands as written.
    /// </summary>
    /// <param name="questions">The run's questions as they stand.</param>
    /// <param name="leftSought">The ids of the questions the session before left sought, which the start found so.</param>
    public FlowQuestionsFile On(FlowQuestionsFile questions, IReadOnlyCollection<string> leftSought)
    {
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentNullException.ThrowIfNull(leftSought);

        return questions.Questions.Any(question => Withholds(question, leftSought))
            ? questions with { Questions = [.. questions.Questions.Select(question => Withholds(question, leftSought) ? question with { Recommendation = FlowRecommendation.Withheld } : question)] }
            : questions;
    }

    /// <summary>Whether <paramref name="question"/> is one the standing defers: open, and still as the session before left it, sought.</summary>
    private static bool Withholds(FlowQuestionEntry question, IReadOnlyCollection<string> leftSought)
        => question is { State: "open", Recommendation.State: "sought" } && leftSought.Contains(question.Id);

    /// <summary>The pause the run is under once the pause is asked: one begun since it was asked - the loop's, which takes it up - else the one asked.</summary>
    private FlowPauseRecord? PauseOver(FlowPauseRecord? held)
        => held is { } own && own.At >= At ? own : Paused;
}

/// <summary>One step instance as the snapshot holds it: everything its own record and the index say of it.</summary>
/// <param name="Instance">The instance's id.</param>
/// <param name="Step">The declaration's path among the flow.</param>
/// <param name="Type">The step's type; null for a group's own record.</param>
/// <param name="Group">Whether this is a group's own record.</param>
/// <param name="State">How the instance stands.</param>
/// <param name="Attempt">Which attempt of this visit has run.</param>
/// <param name="Visit">Which visit of the step this is.</param>
/// <param name="StartedAt">When this attempt began; null until it has.</param>
/// <param name="FinishedAt">When the instance ended; null until it has.</param>
/// <param name="Exit">The code the step's own work ended with; null until it has.</param>
/// <param name="Error">Why the step ended as it did, where the code alone cannot say.</param>
/// <param name="SkippedBecause">Why the flow decided not to run it, where it is Skipped.</param>
/// <param name="NotRunBecause">Why the run never reached it, where it is NotRun.</param>
/// <param name="Failure">Where this step's failure left the run; null for every other ending.</param>
/// <param name="EndedByQuestion">The kind of the question whose fail answer ended this step, where one did.</param>
/// <param name="Agent">The agent the step works in, where it names one with in or of.</param>
/// <param name="Made">The agent the step makes, as the engine named it (<see cref="FlowStepRecord.Made"/>); null for a step that makes none.</param>
/// <param name="Question">The id of the question the step asks and no answer has come for; null where none is open.</param>
/// <param name="Handoff">The handoff a stop left, where one was written: its text, who wrote it and why.</param>
/// <param name="Output">The step's output; null where it wrote none.</param>
/// <param name="Item">The work item of the forEach this instance is one of; Missing outside every one.</param>
/// <param name="Index">The item's index; null outside every forEach.</param>
/// <param name="Iteration">The iteration of the repeat this instance is one of; null outside every one.</param>
/// <param name="Answers">The answers the questions of this visit were given, in the order they were given.</param>
/// <param name="WaitsOn">What the instance waits on, where it waits.</param>
/// <param name="Assumptions">What the step's agents assumed where a person could have told it, of every attempt of the visit; null where nothing was.</param>
/// <param name="Handlers">What the ending of this step owes and owes no longer: each handler declared beside it, and where it stands.</param>
/// <param name="HandledBy">The handler that took this step's failure, where one did; null where none did.</param>
/// <param name="Leftover">What a repeat that ended with its until still false says it left; null where the loop names none.</param>
/// <param name="RaisedBy">The instance whose ending raised this one - a handler's source, what a visit of the recovery puts right, the reporter of a triage's issue; null for every step the schedule starts.</param>
/// <param name="Direction">The fix a person gave for the failure this instance's recovery works on; null on every other visit.</param>
/// <param name="NotRunCause">Which kind of reason the step is NotRun for, where it is; null otherwise.</param>
/// <param name="Issue">The pre-existing issue this instance was raised to triage; null for every step the schedule starts.</param>
/// <param name="IssuesOwed">The pre-existing issues this step reported whose triage is not raised yet; null where none is owed.</param>
/// <param name="LeftBy">The handler whose redirect sent the run back past this visit; null where none did.</param>
/// <param name="Cause">What the code alone cannot say of its ending: a refusal over a held lock; none for every other.</param>
/// <param name="Model">The model the agent a create-agent step makes is made for; null where <paramref name="Made"/> is.</param>
/// <param name="Copied">Whether the leg step's attempt let its tree go while its legs work on, every copy made (<see cref="FlowStepRecord.Copied"/>).</param>
/// <param name="Targets">A step of targets' targets, each with where it stands (<see cref="FlowStepRecord.Targets"/>); null for every other step.</param>
/// <param name="RaisedByUpdate">The plan update this instance was raised to plan, by its id; null for every step an update did not raise.</param>
/// <param name="Told">Each telling of the step by a plan update, as its own record holds it (<see cref="FlowStepRecord.Told"/>); null where none did.</param>
/// <param name="EndedFor">The plan update a piece of which ended this visit in order (<see cref="FlowStepRecord.EndedFor"/>); null for every other instance.</param>
/// <param name="PieceOf">An instance of the work-item group's: the plan update whose piece it carries or withdrew (<see cref="FlowStepRecord.PieceOf"/>); null otherwise.</param>
/// <param name="AgainOf">An instance of the work-item group's: the instance it visits again (<see cref="FlowStepRecord.AgainOf"/>); null where it visits none.</param>
/// <param name="Skills">Every skill the step's agent was given (<see cref="FlowStepRecord.Skills"/>); null where it was given none.</param>
/// <param name="Graph">What the step's codebase graph gave and what it saved (<see cref="FlowStepRecord.Graph"/>); null where it was given none.</param>
/// <param name="AttemptBegan">Where its latest attempt began in the run's own order (<see cref="FlowStepRecord.AttemptBegan"/>); null where none began.</param>
/// <param name="EndedIn">Where it ended in that order (<see cref="FlowStepRecord.EndedIn"/>); null where it has not ended.</param>
/// <param name="ReportedIn">A triage instance's: where the attempt that reported its issue began (<see cref="FlowStepRecord.ReportedIn"/>); null for every other.</param>
/// <param name="Inputs">A use's scope's own record: what its with filled the used workflow's inputs with (<see cref="FlowStepRecord.Inputs"/>); null for every other.</param>
/// <param name="Decided">An iteration's of a repeat that says decideAfter: the decision read at its deciding step (<see cref="FlowStepRecord.Decided"/>); null for every other.</param>
/// <param name="Measure">What the instance's work measured (<see cref="FlowStepRecord.Measure"/>); null until the engine draws it.</param>
/// <param name="DrawnIn">Where the pass that drew it stands in the run's own order (<see cref="FlowStepRecord.DrawnIn"/>); null until the engine draws it.</param>
/// <param name="Counted">A repeat's that a plan update was planned in: where its bound counts from (<see cref="FlowStepRecord.Counted"/>); null for every other.</param>
/// <param name="Thread">A visit of the recovery's: what it puts right, as it was decided when the visit was made (<see cref="FlowStepRecord.Thread"/>); null for every other.</param>
/// <param name="RaisedByAttempt">A handler's or a recovery's visit: the attempt of its source whose ending raised it (<see cref="FlowStepRecord.RaisedByAttempt"/>); null for every other.</param>
/// <param name="Reruns">A visit of the recovery that ended done: what it sent the run back to, each decided once (<see cref="FlowStepRecord.Reruns"/>); null for every other.</param>
/// <param name="Retried">A visit that failed whose next visit the schedule draws in its place - a group's retry, an always step's next session (<see cref="FlowStepRecord.Retried"/>); null for every other.</param>
/// <param name="CarriesOn">An item's own: the instance whose work item it carries on, where that is settled (<see cref="FlowStepRecord.CarriesOn"/>); null otherwise.</param>
/// <param name="InPlaceOf">A group's visit after its first: the visit whose place it took, or itself (<see cref="FlowStepRecord.InPlaceOf"/>); null otherwise.</param>
public sealed record FlowSnapshotStep(
    string Instance,
    string Step,
    string? Type,
    bool Group,
    FlowInstanceState State,
    int Attempt,
    int Visit,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int? Exit,
    string? Error,
    string? SkippedBecause,
    string? NotRunBecause,
    FlowFailure? Failure,
    string? EndedByQuestion,
    string? Agent,
    string? Made,
    string? Question,
    FlowHandoff? Handoff,
    JsonNode? Output,
    FlowValue Item,
    int? Index,
    int? Iteration,
    IReadOnlyList<FlowAnswerGiven> Answers,
    IReadOnlyList<string> WaitsOn,
    IReadOnlyList<Agents.AgentAssumption>? Assumptions = null,
    IReadOnlyList<FlowHandlerState>? Handlers = null,
    string? HandledBy = null,
    JsonNode? Leftover = null,
    string? RaisedBy = null,
    string? Direction = null,
    FlowNotRunCause? NotRunCause = null,
    FlowPreExistingReport? Issue = null,
    IReadOnlyList<FlowPreExistingReport>? IssuesOwed = null,
    string? LeftBy = null,
    OutcomeCause Cause = OutcomeCause.None,
    string? Model = null,
    bool Copied = false,
    IReadOnlyList<FlowTargetRecord>? Targets = null,
    string? RaisedByUpdate = null,
    IReadOnlyList<FlowStepTold>? Told = null,
    string? EndedFor = null,
    string? PieceOf = null,
    string? AgainOf = null,
    IReadOnlyList<Agents.AgentSkill>? Skills = null,
    JsonNode? Graph = null,
    long? AttemptBegan = null,
    long? EndedIn = null,
    long? ReportedIn = null,
    JsonObject? Inputs = null,
    FlowLoopDecision? Decided = null,
    FlowStepMeasure? Measure = null,
    long? DrawnIn = null,
    FlowLoopCount? Counted = null,
    FlowRecoveryThread? Thread = null,
    int? RaisedByAttempt = null,
    IReadOnlyList<string>? Reruns = null,
    bool? Retried = null,
    string? CarriesOn = null,
    string? InPlaceOf = null);
